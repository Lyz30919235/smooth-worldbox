using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SmoothWorldBox.Core;
using Unity.Collections;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless GPU texture upload optimizer for auxiliary MapLayers:
    /// PixelFlashEffects, LavaLayer, BurnedTilesLayer, and FireLayer.
    /// Phase 0 profiling showed:
    ///   - 1536x1536: PixelFlashEffects uploads 9.4 MB RGBA32 textures every 0.01s (0.378 ms/f, 92.6% of draw!).
    ///   - 512x512: LavaLayer uploads unconditionally EVERY frame (437/437 frames, 0.080-0.090 ms/f).
    /// All Texture2DStorage textures have mipChain=false. Skips zero-diff uploads, uses sparse
    /// SetPixels32(x, y, 1, 1, ...) for <=64 changed tiles, sub-rect uploads for small bounding boxes,
    /// and Apply(false) otherwise. Intentionally does NOT patch MapLayer.updatePixels so map_edges_redraw
    /// and map_unit_layer coexist with zero self-conflict.
    /// </summary>
    public static class MapLayersFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int SparseThreshold = 64;

        private static readonly Color32[] OnePixel = new Color32[1];
        private static readonly List<WorldTile> ChangedTiles = new List<WorldTile>(64);
        private static Color32[] _rectScratch;

        public static long ZeroChangeSkips;
        public static long SparseUploads;
        public static long SubRectUploads;
        public static long RawSparseUploads;
        public static long FullUploads;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo tFlash = typeof(PixelFlashEffects).GetMethod("UpdateDirty", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo tLava = typeof(LavaLayer).GetMethod("updateLava", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo tBurned = typeof(BurnedTilesLayer).GetMethod("UpdateDirty", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo tFire = typeof(FireLayer).GetMethod("UpdateDirty", AllInstance, null, new[] { typeof(float) }, null);

            // Scan MapLayer.updatePixels as a Companion ONLY (never patch it!).
            MethodBase[] companions =
            {
                typeof(MapLayer).GetMethod("updatePixels", AllInstance, null, Type.EmptyTypes, null),
                typeof(PixelFlashEffects).GetMethod("flashPixel", AllInstance, null, new[] { typeof(WorldTile), typeof(int), typeof(ColorType) }, null),
                typeof(BurnedTilesLayer).GetMethod("setTileDirty", AllInstance, null, new[] { typeof(WorldTile) }, null),
                typeof(FireLayer).GetMethod("setTileDirty", AllInstance, null, new[] { typeof(WorldTile) }, null),
                typeof(LavaLayer).GetMethod("drawLavaPixel", AllInstance, null, new[] { typeof(TileType) }, null)
            };

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMapLayersFast,
                Targets = new MethodBase[] { tFlash, tLava, tBurned, tFire },
                Companions = companions,
                Specs = new[]
                {
                    new PatchSpec { Target = tFlash, Prefix = new HarmonyMethod(typeof(MapLayersFastPilot), nameof(FlashPrefix)) },
                    new PatchSpec { Target = tLava, Prefix = new HarmonyMethod(typeof(MapLayersFastPilot), nameof(LavaPrefix)) },
                    new PatchSpec { Target = tBurned, Prefix = new HarmonyMethod(typeof(MapLayersFastPilot), nameof(BurnedPrefix)) },
                    new PatchSpec { Target = tFire, Prefix = new HarmonyMethod(typeof(MapLayersFastPilot), nameof(FirePrefix)) }
                },
                IsUserEnabled = () => ModSettings.EnableMapLayersFast,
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

        private static void TrackTile(WorldTile tile, ref int minX, ref int minY, ref int maxX, ref int maxY)
        {
            ChangedTiles.Add(tile);
            int x = tile.x;
            int y = tile.y;
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }

        internal static bool TryUploadRawDirtyIds(Texture2D tex, Color32[] pixels, int[] dirtyIds, int dirtyCount)
        {
            if (tex == null || pixels == null || dirtyIds == null || dirtyCount <= 0)
            {
                return false;
            }

            if (tex.format != TextureFormat.RGBA32 || tex.mipmapCount > 1 || !tex.isReadable)
            {
                return false;
            }

            NativeArray<Color32> raw = tex.GetRawTextureData<Color32>();
            int rawLen = raw.Length;
            int pLen = pixels.Length;
            if (rawLen != pLen)
            {
                return false;
            }

            for (int i = 0; i < dirtyCount; i++)
            {
                int id = dirtyIds[i];
                if ((uint)id < (uint)rawLen)
                {
                    raw[id] = pixels[id];
                }
            }

            tex.Apply(false);
            return true;
        }

        internal static void UploadChangedTiles(MapLayer layer, int minX, int minY, int maxX, int maxY)
        {
            int changedCount = ChangedTiles.Count;
            if (changedCount == 0)
            {
                ZeroChangeSkips++;
                return;
            }

            Texture2D tex = layer.texture;
            Color32[] pixels = layer.pixels;
            int w = layer.textureWidth;
            int h = layer.textureHeight;

            if (tex == null || pixels == null || w <= 0 || h <= 0 || pixels.Length < (long)w * h)
            {
                layer.updatePixels();
                FullUploads++;
                return;
            }

            // Unity Texture2D.SetPixels32 / GetRawTextureData with mipChain=false supports exact sparse & sub-rect uploads.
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
                    SparseUploads++;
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
                        SubRectUploads++;
                        return;
                    }
                }

                if (tex.format == TextureFormat.RGBA32 && tex.isReadable)
                {
                    NativeArray<Color32> raw = tex.GetRawTextureData<Color32>();
                    int rawLen = raw.Length;
                    if (rawLen == pixels.Length)
                    {
                        for (int i = 0; i < changedCount; i++)
                        {
                            int id = ChangedTiles[i].data.tile_id;
                            if ((uint)id < (uint)rawLen)
                            {
                                raw[id] = pixels[id];
                            }
                        }
                        tex.Apply(false);
                        RawSparseUploads++;
                        return;
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            FullUploads++;
        }

        private static bool FlashPrefix(PixelFlashEffects __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMapLayersFast, ModSettings.EffectiveMapLayersFast))
                return true;

            try
            {
                if (__instance._timer > 0f)
                {
                    __instance._timer -= World.world.delta_time;
                    return false;
                }

                __instance._timer = 0.01f;
                HashSetWorldTile ptu = __instance.pixels_to_update;
                if (ptu.Count <= 0)
                {
                    return false;
                }

                Color32[] pixels = __instance.pixels;
                int pLen = pixels.Length;
                List<WorldTile> toRemove = __instance.toRemove;
                toRemove.Clear();
                ChangedTiles.Clear();

                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                foreach (WorldTile tile in ptu)
                {
                    int state = tile.flash_state;
                    if (state < 0)
                    {
                        toRemove.Add(tile);
                        continue;
                    }

                    int id = tile.data.tile_id;
                    if ((uint)id < (uint)pLen)
                    {
                        Color32 next = tile.color_array.colors[state];
                        if (!ColorsEqual(pixels[id], next))
                        {
                            pixels[id] = next;
                            TrackTile(tile, ref minX, ref minY, ref maxX, ref maxY);
                        }
                    }
                    tile.flash_state = state - 1;
                }

                int remCount = toRemove.Count;
                for (int i = 0; i < remCount; i++)
                {
                    ptu.Remove(toRemove[i]);
                }

                UploadChangedTiles(__instance, minX, minY, maxX, maxY);
                ChangedTiles.Clear();
                return false;
            }
            catch (Exception ex)
            {
                ChangedTiles.Clear();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapLayersFast, ex);
                return true;
            }
        }

        private static bool LavaPrefix(LavaLayer __instance, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMapLayersFast, ModSettings.EffectiveMapLayersFast))
                return true;

            try
            {
                Color32[] pixels = __instance.pixels;
                int pLen = pixels.Length;
                List<WorldTile> toClear = __instance._to_clear;
                bool hasLava = WorldBehaviourActionLava.hasLava();

                ChangedTiles.Clear();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                TileType l0 = TileLibrary.lava0;
                TileType l1 = TileLibrary.lava1;
                TileType l2 = TileLibrary.lava2;
                TileType l3 = TileLibrary.lava3;

                // Only clear tiles that are no longer lava (avoids clearing & re-setting unchanged lava pixels!).
                int clearCount = toClear.Count;
                if (clearCount > 0)
                {
                    Color32 clearCol = Toolbox.clear;
                    for (int i = 0; i < clearCount; i++)
                    {
                        WorldTile t = toClear[i];
                        TileTypeBase tt = t.cur_tile_type;
                        if (tt == l0 || tt == l1 || tt == l2 || tt == l3)
                        {
                            continue;
                        }
                        int id = t.data.tile_id;
                        if ((uint)id < (uint)pLen && !ColorsEqual(pixels[id], clearCol))
                        {
                            pixels[id] = clearCol;
                            TrackTile(t, ref minX, ref minY, ref maxX, ref maxY);
                        }
                    }
                    toClear.Clear();
                }

                if (hasLava)
                {
                    DrawLavaType(l0, pixels, pLen, toClear, ref minX, ref minY, ref maxX, ref maxY);
                    DrawLavaType(l1, pixels, pLen, toClear, ref minX, ref minY, ref maxX, ref maxY);
                    DrawLavaType(l2, pixels, pLen, toClear, ref minX, ref minY, ref maxX, ref maxY);
                    DrawLavaType(l3, pixels, pLen, toClear, ref minX, ref minY, ref maxX, ref maxY);
                }

                UploadChangedTiles(__instance, minX, minY, maxX, maxY);
                ChangedTiles.Clear();
                return false;
            }
            catch (Exception ex)
            {
                ChangedTiles.Clear();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapLayersFast, ex);
                return true;
            }
        }

        private static void DrawLavaType(
            TileType pType,
            Color32[] pixels,
            int pLen,
            List<WorldTile> toClear,
            ref int minX,
            ref int minY,
            ref int maxX,
            ref int maxY)
        {
            if (pType.hashset.Count == 0)
            {
                return;
            }

            Color32 targetCol = pType.color;
            foreach (WorldTile t in pType.hashset)
            {
                toClear.Add(t);
                int id = t.data.tile_id;
                if ((uint)id < (uint)pLen && !ColorsEqual(pixels[id], targetCol))
                {
                    pixels[id] = targetCol;
                    TrackTile(t, ref minX, ref minY, ref maxX, ref maxY);
                }
            }
        }

        private static bool BurnedPrefix(BurnedTilesLayer __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMapLayersFast, ModSettings.EffectiveMapLayersFast))
                return true;

            try
            {
                HashSetWorldTile ptu = __instance.pixels_to_update;
                if (ptu.Count <= 0)
                {
                    return false;
                }

                Color32[] pixels = __instance.pixels;
                int pLen = pixels.Length;
                List<Color32> colors = __instance.colors;
                Color32 clearCol = Toolbox.clear;

                ChangedTiles.Clear();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                foreach (WorldTile tile in ptu)
                {
                    int id = tile.data.tile_id;
                    if ((uint)id < (uint)pLen)
                    {
                        Color32 next = tile.burned_stages > 0 ? colors[tile.burned_stages - 1] : clearCol;
                        if (!ColorsEqual(pixels[id], next))
                        {
                            pixels[id] = next;
                            TrackTile(tile, ref minX, ref minY, ref maxX, ref maxY);
                        }
                    }
                }

                ptu.Clear();
                UploadChangedTiles(__instance, minX, minY, maxX, maxY);
                ChangedTiles.Clear();
                return false;
            }
            catch (Exception ex)
            {
                ChangedTiles.Clear();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapLayersFast, ex);
                return true;
            }
        }

        private static bool FirePrefix(FireLayer __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMapLayersFast, ModSettings.EffectiveMapLayersFast))
                return true;

            try
            {
                HashSetWorldTile ptu = __instance.pixels_to_update;
                if (ptu.Count <= 0)
                {
                    return false;
                }

                Color32[] pixels = __instance.pixels;
                int pLen = pixels.Length;
                Color baseColor = Toolbox.color_fire;
                Color32 clearCol = Toolbox.clear;
                float fireStopTime = SimGlobals.m.fire_stop_time;

                ChangedTiles.Clear();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

                foreach (WorldTile tile in ptu)
                {
                    int id = tile.data.tile_id;
                    if ((uint)id < (uint)pLen)
                    {
                        Color32 next;
                        if (tile.isOnFire())
                        {
                            float elapsedSince = World.world.getWorldTimeElapsedSince(tile.data.fire_timestamp);
                            baseColor.a = 0.5f + (1f - elapsedSince / fireStopTime);
                            next = baseColor;
                        }
                        else
                        {
                            next = clearCol;
                        }

                        if (!ColorsEqual(pixels[id], next))
                        {
                            pixels[id] = next;
                            TrackTile(tile, ref minX, ref minY, ref maxX, ref maxY);
                        }
                    }
                }

                ptu.Clear();
                UploadChangedTiles(__instance, minX, minY, maxX, maxY);
                ChangedTiles.Clear();
                return false;
            }
            catch (Exception ex)
            {
                ChangedTiles.Clear();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapLayersFast, ex);
                return true;
            }
        }
    }
}
