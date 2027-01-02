using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Accelerates WorldLayerEdges.redraw() with zero gameplay mod conflicts:
    ///   1. Skips redundant GPU texture uploads (SetPixels32 + Apply) when no chunks are dirty.
    ///   2. Fast incremental 3*N tile redraw when dirtyChunks matches World.world.tiles_dirty exactly (<=256 tiles).
    ///   3. Parallelizes redrawTile() across disjoint chunk.tiles arrays when chunk count meets threshold.
    ///   4. Uploads only changed pixels (zero-change skip / sparse <=64 / sub-rect <=25% / Apply(false)).
    /// </summary>
    public static class MapEdgesRedrawPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int IncrementalTileLimit = 256;
        private const int SparseThreshold = 64;

        private static MapChunk[] _chunksScratch = new MapChunk[128];
        private static readonly HashSet<MapChunk> DirtyCheckScratch = new HashSet<MapChunk>();
        private static readonly HashSet<WorldTile> TileScratch = new HashSet<WorldTile>();
        private static readonly List<WorldTile> ChangedTiles = new List<WorldTile>(64);
        private static readonly Color32[] OnePixel = new Color32[1];
        private static Color32[] _rectScratch;
        private static List<WorldTile>[] _workerChanged = Array.Empty<List<WorldTile>>();

        public static long EmptySkips;
        public static long IncrementalTileRuns;
        public static long SerialRuns;
        public static long ParallelRuns;
        public static long ZeroChangeSkips;
        public static long SparseUploads;
        public static long SubRectUploads;
        public static long FullUploads;
        public static double LastWallMs;
        public static int LastChunkCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(WorldLayerEdges).GetMethod(
                "redraw",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionAddDirty = typeof(WorldLayerEdges).GetMethod(
                "addDirtyChunk",
                AllInstance,
                null,
                new[] { typeof(MapChunk) },
                null);
            MethodInfo companionRedrawTile = typeof(WorldLayerEdges).GetMethod(
                "redrawTile",
                AllInstance,
                null,
                new[] { typeof(WorldTile) },
                null);
            MethodInfo companionClear = typeof(WorldLayerEdges).GetMethod(
                "clear",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionUpdatePixels = typeof(MapLayer).GetMethod(
                "updatePixels",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMapEdgesRedraw,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionAddDirty,
                    companionRedrawTile,
                    companionClear,
                    companionUpdatePixels
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(MapEdgesRedrawPilot), nameof(RedrawPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableMapEdgesRedraw,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            if (_chunksScratch != null)
            {
                Array.Clear(_chunksScratch, 0, _chunksScratch.Length);
            }
            DirtyCheckScratch.Clear();
            TileScratch.Clear();
            ChangedTiles.Clear();
            _rectScratch = null;
            for (int i = 0; i < _workerChanged.Length; i++)
            {
                _workerChanged[i]?.Clear();
            }
        }

        private static bool ColorsEqual(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        private static void UploadChangedPixels(MapLayer layer, int minX, int minY, int maxX, int maxY)
        {
            int changedCount = ChangedTiles.Count;
            if (changedCount == 0)
            {
                Interlocked.Increment(ref ZeroChangeSkips);
                return;
            }

            Texture2D tex = layer.texture;
            Color32[] pixels = layer.pixels;
            int w = layer.textureWidth;
            int h = layer.textureHeight;

            if (tex == null || pixels == null || w <= 0 || h <= 0 || pixels.Length < (long)w * h)
            {
                layer.updatePixels();
                Interlocked.Increment(ref FullUploads);
                return;
            }

            if (tex.mipmapCount <= 1)
            {
                if (changedCount <= SparseThreshold)
                {
                    for (int i = 0; i < changedCount; i++)
                    {
                        WorldTile t = ChangedTiles[i];
                        int x = t.x;
                        int y = t.y;
                        int id = t.data.tile_id;
                        if ((uint)x < (uint)w && (uint)y < (uint)h && (uint)id < (uint)pixels.Length)
                        {
                            OnePixel[0] = pixels[id];
                            tex.SetPixels32(x, y, 1, 1, OnePixel);
                        }
                    }
                    tex.Apply(false);
                    Interlocked.Increment(ref SparseUploads);
                    return;
                }

                if (minX >= 0 && minY >= 0 && maxX < w && maxY < h && maxX >= minX && maxY >= minY)
                {
                    int bw = maxX - minX + 1;
                    int bh = maxY - minY + 1;
                    long rectPixels = (long)bw * bh;
                    long totalPixels = (long)w * h;

                    if (rectPixels > 0 && rectPixels <= totalPixels / 4)
                    {
                        int reqLen = (int)rectPixels;
                        if (_rectScratch == null || _rectScratch.Length != reqLen)
                        {
                            _rectScratch = new Color32[reqLen];
                        }

                        Color32[] buf = _rectScratch;
                        for (int row = 0; row < bh; row++)
                        {
                            int srcOffset = (minY + row) * w + minX;
                            Array.Copy(pixels, srcOffset, buf, row * bw, bw);
                        }

                        tex.SetPixels32(minX, minY, bw, bh, buf);
                        tex.Apply(false);
                        Interlocked.Increment(ref SubRectUploads);
                        return;
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            Interlocked.Increment(ref FullUploads);
        }

        private static bool TryIncrementalTileRedraw(
            WorldLayerEdges instance,
            HashSet<MapChunk> dirtyChunks,
            Color32[] pixels,
            long startTicks)
        {
            HashSet<WorldTile> tilesDirty = World.world?.tiles_dirty;
            if (tilesDirty == null || tilesDirty.Count == 0 || tilesDirty.Count > IncrementalTileLimit)
            {
                return false;
            }

            DirtyCheckScratch.Clear();
            foreach (WorldTile t in tilesDirty)
            {
                if (t?.chunk != null)
                {
                    DirtyCheckScratch.Add(t.chunk);
                }
            }

            if (DirtyCheckScratch.Count != dirtyChunks.Count || !DirtyCheckScratch.SetEquals(dirtyChunks))
            {
                DirtyCheckScratch.Clear();
                return false;
            }
            DirtyCheckScratch.Clear();

            TileScratch.Clear();
            foreach (WorldTile t in tilesDirty)
            {
                if (t == null)
                {
                    continue;
                }
                TileScratch.Add(t);
                if (t.tile_up != null) TileScratch.Add(t.tile_up);
                if (t.tile_down != null) TileScratch.Add(t.tile_down);
            }

            dirtyChunks.Clear();

            int pLen = pixels.Length;
            ChangedTiles.Clear();
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

            foreach (WorldTile tile in TileScratch)
            {
                int tileId = tile.data.tile_id;
                if ((uint)tileId >= (uint)pLen)
                {
                    continue;
                }

                Color32 next = ComputeEdgeColor(tile);
                if (!ColorsEqual(pixels[tileId], next))
                {
                    pixels[tileId] = next;
                    ChangedTiles.Add(tile);
                    int x = tile.x;
                    int y = tile.y;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }

            TileScratch.Clear();
            UploadChangedPixels(instance, minX, minY, maxX, maxY);
            ChangedTiles.Clear();

            LastChunkCount = 0;
            LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
            Interlocked.Increment(ref IncrementalTileRuns);
            return true;
        }

        private static bool RedrawPrefix(WorldLayerEdges __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotMapEdgesRedraw,
                    ModSettings.EffectiveMapEdgesRedraw))
            {
                return true;
            }

            try
            {
                HashSet<MapChunk> dirtyChunks = __instance._dirty_chunks;
                HashSet<MapChunk> chunksToRedraw = __instance._chunks_to_redraw;
                if (dirtyChunks == null || chunksToRedraw == null)
                {
                    return true;
                }

                if (dirtyChunks.Count == 0 && chunksToRedraw.Count == 0)
                {
                    LastChunkCount = 0;
                    LastWallMs = 0.0;
                    Interlocked.Increment(ref EmptySkips);
                    return false;
                }

                Color32[] pixels = __instance.pixels;
                if (pixels == null)
                {
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                // Fast incremental 3*N tile redraw when dirtyChunks matches World.world.tiles_dirty exactly.
                if (chunksToRedraw.Count == 0 && dirtyChunks.Count > 0)
                {
                    if (TryIncrementalTileRedraw(__instance, dirtyChunks, pixels, startTicks))
                    {
                        return false;
                    }
                }

                chunksToRedraw.UnionWith(dirtyChunks);
                foreach (MapChunk dirty in dirtyChunks)
                {
                    chunksToRedraw.UnionWith(dirty.neighbours_all);
                }
                dirtyChunks.Clear();

                int count = chunksToRedraw.Count;
                LastChunkCount = count;
                if (count == 0)
                {
                    LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref EmptySkips);
                    return false;
                }

                int workers = ResolveWorkerCount(count);
                ChangedTiles.Clear();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                if (count < ModSettings.MinParallelEdgeChunks || workers <= 1)
                {
                    foreach (MapChunk chunk in chunksToRedraw)
                    {
                        RedrawChunkTrack(chunk, pixels, ChangedTiles, ref minX, ref minY, ref maxX, ref maxY);
                    }
                    chunksToRedraw.Clear();
                    UploadChangedPixels(__instance, minX, minY, maxX, maxY);
                    ChangedTiles.Clear();
                    LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref SerialRuns);
                    return false;
                }

                if (_chunksScratch.Length < count)
                {
                    _chunksScratch = new MapChunk[Math.Max(count, _chunksScratch.Length * 2)];
                }

                EnsureWorkerChangedBuffers(workers);
                chunksToRedraw.CopyTo(_chunksScratch, 0);

                MapChunk[] arr = _chunksScratch;
                List<WorldTile>[] perWorker = _workerChanged;
                ParallelOptions options = World.world.parallel_options;
                Parallel.For(0, workers, options, w =>
                {
                    List<WorldTile> local = perWorker[w];
                    local.Clear();
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        RedrawChunkWorker(arr[i], pixels, local);
                    }
                });

                for (int w = 0; w < workers; w++)
                {
                    List<WorldTile> local = perWorker[w];
                    int lc = local.Count;
                    for (int i = 0; i < lc; i++)
                    {
                        WorldTile t = local[i];
                        ChangedTiles.Add(t);
                        int x = t.x;
                        int y = t.y;
                        if (x < minX) minX = x;
                        if (y < minY) minY = y;
                        if (x > maxX) maxX = x;
                        if (y > maxY) maxY = y;
                    }
                    local.Clear();
                }

                Array.Clear(arr, 0, count);
                chunksToRedraw.Clear();
                UploadChangedPixels(__instance, minX, minY, maxX, maxY);
                ChangedTiles.Clear();

                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapEdgesRedraw, ex);
                return true;
            }
        }

        private static void EnsureWorkerChangedBuffers(int workers)
        {
            if (_workerChanged.Length < workers)
            {
                int oldLen = _workerChanged.Length;
                Array.Resize(ref _workerChanged, workers);
                for (int i = oldLen; i < workers; i++)
                {
                    _workerChanged[i] = new List<WorldTile>(64);
                }
            }
        }

        internal static Color32 ComputeEdgeColor(WorldTile tile)
        {
            TileTypeBase tileType = tile.Type;
            if (!tileType.check_edge || tileType.wall)
            {
                return Toolbox.clear;
            }

            WorldTile tileDown = tile.tile_down;
            if (tileDown != null && !tileDown.Type.wall)
            {
                TileTypeBase downType = tileDown.Type;
                if (tileType.edge_hills && !downType.rocks)
                {
                    return TileTypeBase.edge_color_hills;
                }
                if (tileType.edge_mountains && downType.edge_hills)
                {
                    return TileTypeBase.edge_color_mountain;
                }
                if (tileType.rocks && !downType.rocks)
                {
                    return TileTypeBase.edge_color_mountain;
                }
                if (!downType.ocean && !tileType.ocean && downType != tileType && downType.height_min < tileType.height_min)
                {
                    return Toolbox.edge_alpha;
                }
            }

            WorldTile tileUp = tile.tile_up;
            if (tileUp == null)
            {
                return Toolbox.clear;
            }

            TileTypeBase upType = tileUp.Type;
            if (upType.wall)
            {
                return upType.edge_color;
            }
            if (tileType.ocean && upType.ocean && upType.height_min > tileType.height_min)
            {
                return Toolbox.edge_alpha;
            }
            if (upType.ground && !upType.can_be_filled_with_ocean)
            {
                if (tileType.layer_type == TileLayerType.Ocean)
                {
                    return TileTypeBase.edge_color_ocean;
                }
                if (tileType.can_be_filled_with_ocean && !tileType.explodable)
                {
                    return TileTypeBase.edge_color_no_ocean;
                }
            }

            return Toolbox.clear;
        }

        private static void RedrawChunkTrack(
            MapChunk chunk,
            Color32[] pixels,
            List<WorldTile> changed,
            ref int minX,
            ref int minY,
            ref int maxX,
            ref int maxY)
        {
            WorldTile[] tiles = chunk.tiles;
            int len = tiles.Length;
            int pLen = pixels.Length;

            for (int i = 0; i < len; i++)
            {
                WorldTile tile = tiles[i];
                if (tile == null)
                {
                    continue;
                }
                int tileId = tile.data.tile_id;
                if ((uint)tileId >= (uint)pLen)
                {
                    continue;
                }

                Color32 next = ComputeEdgeColor(tile);
                if (!ColorsEqual(pixels[tileId], next))
                {
                    pixels[tileId] = next;
                    changed.Add(tile);
                    int x = tile.x;
                    int y = tile.y;
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }
            }
        }

        private static void RedrawChunkWorker(MapChunk chunk, Color32[] pixels, List<WorldTile> localChanged)
        {
            WorldTile[] tiles = chunk.tiles;
            int len = tiles.Length;
            int pLen = pixels.Length;

            for (int i = 0; i < len; i++)
            {
                WorldTile tile = tiles[i];
                if (tile == null)
                {
                    continue;
                }
                int tileId = tile.data.tile_id;
                if ((uint)tileId >= (uint)pLen)
                {
                    continue;
                }

                Color32 next = ComputeEdgeColor(tile);
                if (!ColorsEqual(pixels[tileId], next))
                {
                    pixels[tileId] = next;
                    localChanged.Add(tile);
                }
            }
        }

        private static int ResolveWorkerCount(int chunkCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, chunkCount / 8);
            return Math.Max(1, Math.Min(Math.Min(cores, 8), maxByWork));
        }
    }
}
