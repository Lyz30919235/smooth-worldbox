using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless GPU dirty-pixel texture upload optimizer for MapBox.redrawMiniMap().
    /// Phase 0 profiling showed WorldLayer.updatePixels uploads the full texture on every dirty frame:
    ///   - 1536x1536: 0.489 ms/f full upload, yet 97.9% of frames change <=64 pixels (10.7% zero-change).
    ///   - 512x512:   99.0%-99.3% of frames change <=64 pixels (avg 13.4-13.6 pixels).
    /// Uses zero-change skip, sparse SetPixels32(x,y,1,1) for <=64 changed tiles, sub-rect upload when
    /// bounding box <=25% of texture area, and Apply(false) otherwise (strictly gated on mipmapCount<=1).
    /// Intentionally does NOT include WorldLayerEdges.redraw in Companions so it stays Active alongside
    /// DiplomacyOverhaul's edges_incremental optimization.
    /// </summary>
    public static class MinimapDirtyUploadPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int SparseThreshold = 64;

        private static readonly Color32[] OnePixel = new Color32[1];
        private static readonly List<WorldTile> ChangedTiles = new List<WorldTile>(64);
        private static Color32[] _rectScratch;

        public static long Calls;
        public static long ZeroChangeSkips;
        public static long SparseUploads;
        public static long SubRectUploads;
        public static long FullUploads;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(MapBox).GetMethod(
                "redrawMiniMap",
                AllInstance,
                null,
                new[] { typeof(bool) },
                null);

            MethodBase[] companions =
            {
                typeof(MapBox).GetMethod("updateDirtyTile", AllInstance, null, new[] { typeof(WorldTile) }, null),
                typeof(MapLayer).GetMethod("updatePixels", AllInstance, null, Type.EmptyTypes, null),
                typeof(WorldTile).GetMethod("getColor", AllInstance, null, Type.EmptyTypes, null),
                typeof(Building).GetMethod("getColorForMinimap", AllInstance, null, new[] { typeof(WorldTile) }, null),
                typeof(MapBox).GetMethod("setTileDirty", AllInstance, null, new[] { typeof(WorldTile) }, null),
                typeof(MapBox).GetMethod("allTilesDirty", AllInstance, null, Type.EmptyTypes, null)
            };

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMinimapDirtyUpload,
                Targets = new MethodBase[] { target },
                Companions = companions,
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(MinimapDirtyUploadPilot), nameof(RedrawMiniMapPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableMinimapDirtyUpload,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            ChangedTiles.Clear();
            _rectScratch = null;
        }

        private static bool ColorsEqual(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        internal static void UploadChangedPixels(MapLayer layer, int minX, int minY, int maxX, int maxY)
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

        private static bool RedrawMiniMapPrefix(MapBox __instance, bool pForce, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotMinimapDirtyUpload,
                    ModSettings.EffectiveMinimapDirtyUpload))
            {
                return true;
            }

            bool edgesInvoked = false;
            try
            {
                if (!DebugConfig.isOn(DebugOption.SystemRedrawMap) || !(MapBox.isRenderMiniMap() || pForce))
                {
                    return false;
                }

                HashSet<WorldTile> dirty = __instance.tiles_dirty;
                WorldLayer wl = __instance.world_layer;
                if (dirty == null || wl == null || wl.pixels == null || __instance.world_layer_edges == null)
                {
                    return true;
                }

                __instance.dirty_tiles_last = dirty.Count;
                Color32[] pixels = wl.pixels;
                int pLen = pixels.Length;

                ChangedTiles.Clear();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                foreach (WorldTile tile in dirty)
                {
                    if (tile == null)
                    {
                        continue;
                    }

                    Color32 next;
                    if (tile.hasBuilding())
                    {
                        Color32 bcol = tile.building.getColorForMinimap(tile);
                        next = (bcol.r != 0 || bcol.g != 0 || bcol.b != 0 || bcol.a != 0)
                            ? bcol
                            : tile.getColor();
                    }
                    else
                    {
                        next = tile.getColor();
                    }

                    int id = tile.data.tile_id;
                    if ((uint)id < (uint)pLen && !ColorsEqual(pixels[id], next))
                    {
                        pixels[id] = next;
                        ChangedTiles.Add(tile);
                        int x = tile.x;
                        int y = tile.y;
                        if (x < minX) minX = x;
                        if (y < minY) minY = y;
                        if (x > maxX) maxX = x;
                        if (y > maxY) maxY = y;
                    }
                }

                // Preserve exact vanilla ordering: edges.redraw() reads tiles_dirty before Clear().
                edgesInvoked = true;
                __instance.world_layer_edges.redraw();
                dirty.Clear();

                UploadChangedPixels(wl, minX, minY, maxX, maxY);
                ChangedTiles.Clear();
                Interlocked.Increment(ref Calls);
                return false;
            }
            catch (Exception ex)
            {
                ChangedTiles.Clear();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMinimapDirtyUpload, ex);
                if (edgesInvoked)
                {
                    // Avoid double-running edges.redraw() or corrupting state mid-frame.
                    try
                    {
                        __instance.tiles_dirty?.Clear();
                        __instance.world_layer?.updatePixels();
                    }
                    catch
                    {
                        // Ignore secondary fallback errors.
                    }
                    return false;
                }
                return true;
            }
        }
    }
}
