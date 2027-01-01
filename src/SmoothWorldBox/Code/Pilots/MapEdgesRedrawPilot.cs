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
    ///   2. Parallelizes redrawTile() across disjoint chunk.tiles arrays when chunk count meets threshold.
    /// </summary>
    public static class MapEdgesRedrawPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MapChunk[] _chunksScratch = new MapChunk[128];

        public static long EmptySkips;
        public static long SerialRuns;
        public static long ParallelRuns;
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
        }

        private static bool RedrawPrefix(WorldLayerEdges __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeyMapEdgesRedraw,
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

                long startTicks = Stopwatch.GetTimestamp();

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

                Color32[] pixels = __instance.pixels;
                if (pixels == null)
                {
                    return true;
                }

                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelEdgeChunks || workers <= 1)
                {
                    foreach (MapChunk chunk in chunksToRedraw)
                    {
                        RedrawChunk(chunk, pixels);
                    }
                    chunksToRedraw.Clear();
                    __instance.updatePixels();
                    LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref SerialRuns);
                    return false;
                }

                if (_chunksScratch.Length < count)
                {
                    _chunksScratch = new MapChunk[Math.Max(count, _chunksScratch.Length * 2)];
                }

                chunksToRedraw.CopyTo(_chunksScratch, 0);

                MapChunk[] arr = _chunksScratch;
                ParallelOptions options = World.world.parallel_options;
                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        RedrawChunk(arr[i], pixels);
                    }
                });

                Array.Clear(arr, 0, count);
                chunksToRedraw.Clear();
                __instance.updatePixels();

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

        private static void RedrawChunk(MapChunk chunk, Color32[] pixels)
        {
            WorldTile[] tiles = chunk.tiles;
            int len = tiles.Length;
            Color32 clear = Toolbox.clear;

            for (int i = 0; i < len; i++)
            {
                WorldTile tile = tiles[i];
                if (tile == null)
                {
                    continue;
                }
                int tileId = tile.data.tile_id;
                if ((uint)tileId >= (uint)pixels.Length)
                {
                    continue;
                }
                pixels[tileId] = clear;

                TileTypeBase tileType = tile.Type;
                if (!tileType.check_edge || tileType.wall)
                {
                    continue;
                }

                WorldTile tileDown = tile.tile_down;
                if (tileDown != null && !tileDown.Type.wall)
                {
                    TileTypeBase downType = tileDown.Type;
                    if (tileType.edge_hills && !downType.rocks)
                    {
                        pixels[tileId] = TileTypeBase.edge_color_hills;
                        continue;
                    }
                    if (tileType.edge_mountains && downType.edge_hills)
                    {
                        pixels[tileId] = TileTypeBase.edge_color_mountain;
                        continue;
                    }
                    if (tileType.rocks && !downType.rocks)
                    {
                        pixels[tileId] = TileTypeBase.edge_color_mountain;
                        continue;
                    }
                    if (!downType.ocean && !tileType.ocean && downType != tileType && downType.height_min < tileType.height_min)
                    {
                        pixels[tileId] = Toolbox.edge_alpha;
                        continue;
                    }
                }

                WorldTile tileUp = tile.tile_up;
                if (tileUp == null)
                {
                    continue;
                }

                TileTypeBase upType = tileUp.Type;
                if (upType.wall)
                {
                    pixels[tileId] = upType.edge_color;
                }
                else if (tileType.ocean && upType.ocean && upType.height_min > tileType.height_min)
                {
                    pixels[tileId] = Toolbox.edge_alpha;
                }
                else if (upType.ground && !upType.can_be_filled_with_ocean)
                {
                    if (tileType.layer_type == TileLayerType.Ocean)
                    {
                        pixels[tileId] = TileTypeBase.edge_color_ocean;
                    }
                    else if (tileType.can_be_filled_with_ocean && !tileType.explodable)
                    {
                        pixels[tileId] = TileTypeBase.edge_color_no_ocean;
                    }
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
