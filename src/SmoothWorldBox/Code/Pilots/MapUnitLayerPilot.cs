using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using Unity.Collections;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Parallelizes per-actor pixel color evaluation and performs exact dirty-pixel diffing
    /// with zero-copy GetRawTextureData&lt;Color32&gt;() partial GPU upload inside UnitLayer.UpdateDirty(float).
    /// Also removes the &lt;1024 actor fallback blind spot on large maps (&gt;= 65536 pixels) so
    /// 1536x1536 maps never needlessly copy 9.4 MB RGBA32 textures every 0.1s.
    /// </summary>
    public static class MapUnitLayerPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int LargeMapPixelThreshold = 65536;

        private struct UnitPixelEntry
        {
            public WorldTile Tile;
            public int TileId;
            public Color32 Color;
            public byte Flags; // 1 = AddPrev, 2 = WriteColor, 4 = NeedsMainColor
        }

        private static UnitPixelEntry[] _entries = Array.Empty<UnitPixelEntry>();
        private static int[] _tileStamp = Array.Empty<int>();
        private static int[] _changedIds = Array.Empty<int>();
        private static int _gen;
        private static Color32[] _lastPixelsRef;
        private static Texture2D _lastTexRef;
        private static bool _hasSyncedBaseline;
        private static bool _hadPrevDrawn;

        public static long ParallelRuns;
        public static long SerialIncrementalRuns;
        public static long SerialFallbacks;
        public static long ZeroDiffSkips;
        public static long RawDirtyUploads;
        public static long FullUploads;
        public static double LastWallMs;
        public static int LastActorsProcessed;
        public static int LastChangedPixels;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(UnitLayer).GetMethod(
                "UpdateDirty",
                AllInstance,
                null,
                new[] { typeof(float) },
                null);

            MethodInfo companionClear = typeof(UnitLayer).GetMethod(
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
            MethodInfo companionIsAlive = typeof(Actor).GetMethod(
                "isAlive",
                AllInstance | BindingFlags.FlattenHierarchy,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsSapient = typeof(Actor).GetMethod(
                "isSapient",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsKingdomCiv = typeof(Actor).GetMethod(
                "isKingdomCiv",
                AllInstance | BindingFlags.FlattenHierarchy,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionHasCulture = typeof(Actor).GetMethod(
                "hasCulture",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionHasClan = typeof(Actor).GetMethod(
                "hasClan",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMapUnitLayer,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionClear,
                    companionUpdatePixels,
                    companionIsAlive,
                    companionIsSapient,
                    companionIsKingdomCiv,
                    companionHasCulture,
                    companionHasClan
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(MapUnitLayerPilot), nameof(UpdateDirtyPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableMapUnitLayer,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            if (_entries != null && _entries.Length > 0)
            {
                Array.Clear(_entries, 0, _entries.Length);
            }
            _tileStamp = Array.Empty<int>();
            _changedIds = Array.Empty<int>();
            _gen = 0;
            _lastPixelsRef = null;
            _lastTexRef = null;
            _hasSyncedBaseline = false;
            _hadPrevDrawn = false;
        }

        internal static void ResetBaselineForTest()
        {
            _hasSyncedBaseline = false;
            _hadPrevDrawn = false;
            _lastPixelsRef = null;
            _lastTexRef = null;
        }

        private static bool ColorEquals(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        private static void EnsureScratchLengths(int pixelLen)
        {
            if (_tileStamp.Length < pixelLen)
            {
                _tileStamp = new int[pixelLen];
                _gen = 0;
            }
            if (_changedIds.Length < 4096)
            {
                _changedIds = new int[4096];
            }
        }

        private static void RecordChangedId(int tileId, ref int changedCount)
        {
            if (changedCount >= _changedIds.Length)
            {
                Array.Resize(ref _changedIds, Math.Max(_changedIds.Length * 2, changedCount + 256));
            }
            _changedIds[changedCount++] = tileId;
        }

        private static bool UpdateDirtyPrefix(UnitLayer __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotMapUnitLayer,
                    ModSettings.EffectiveMapUnitLayer))
            {
                return true;
            }

            try
            {
                if (MapBox.isRenderGameplay())
                {
                    __instance.timer = 0f;
                    return false;
                }

                if (__instance.timer > 0f)
                {
                    __instance.timer -= pElapsed;
                    return false;
                }

                List<Actor> simpleList = World.world?.units?.getSimpleList();
                Color32[] pixels = __instance.pixels;
                if (simpleList == null || pixels == null)
                {
                    return true;
                }

                int count = simpleList.Count;
                int pixelLen = pixels.Length;
                int workers = ResolveWorkerCount(count);
                bool useParallel = count >= ModSettings.MinParallelUnitLayerActors && workers > 1;
                if (!useParallel && pixelLen < LargeMapPixelThreshold)
                {
                    SerialFallbacks++;
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                __instance.timer = __instance.interval;
                List<WorldTile> prevTiles = __instance.prevTiles;
                Color32 colorClear = __instance._color_clear;
                Color32 deadColor = __instance.dead;
                Texture2D tex = __instance.texture;

                // Detect world switch, texture replacement, or UnitLayer.clear() reset.
                bool needsFullSync = !_hasSyncedBaseline
                    || !ReferenceEquals(_lastPixelsRef, pixels)
                    || !ReferenceEquals(_lastTexRef, tex)
                    || (prevTiles.Count == 0 && _hadPrevDrawn);

                _lastPixelsRef = pixels;
                _lastTexRef = tex;

                EnsureScratchLengths(pixelLen);
                _gen++;
                if (_gen == int.MaxValue || _gen <= 0)
                {
                    Array.Clear(_tileStamp, 0, _tileStamp.Length);
                    _gen = 1;
                }
                int stampGen = _gen;
                int[] tileStamp = _tileStamp;

                bool marksBoats = PlayerConfig.optionBoolEnabled("marks_boats");
                bool showCulture = Zones.showCultureZones();
                if (World.world.isAnyPowerSelected() && !Zones.isPowerForceMapMode())
                {
                    showCulture = false;
                }
                bool showClan = Zones.showClanZones();
                bool showAlliance = Zones.showAllianceZones();
                AllianceManager alliances = showAlliance ? World.world.alliances : null;

                // Save old prevTiles snapshot count and clear only after marking new entries,
                // OR mark new colors in-order while tracking exact changed tile IDs against pixels[].
                int oldPrevCount = prevTiles.Count;
                int changedCount = 0;

                // Copy previous tile IDs onto stamp? Even simpler and exact for overlapping actors:
                // 1) For every tile in old prevTiles, record it in _oldClearIds and set a bit?
                // Even cleaner: compute final pixel value for every tile touched this frame!
                // Wait: if we snapshot old color per old/new tile into a small list before clearing,
                // we get exact final-vs-initial pixel diff even when 5 actors stand on the same tile.
                if (useParallel)
                {
                    PrewarmColors(showCulture, showClan, showAlliance);

                    if (_entries.Length < count)
                    {
                        _entries = new UnitPixelEntry[Math.Max(count, _entries.Length * 2)];
                    }

                    UnitPixelEntry[] entries = _entries;
                    ParallelOptions options = World.world.parallel_options;

                    Parallel.For(0, workers, options, w =>
                    {
                        int start = (int)((long)w * count / workers);
                        int end = (int)((long)(w + 1) * count / workers);
                        for (int i = start; i < end; i++)
                        {
                            Actor actor = simpleList[i];
                            ActorAsset asset = actor.asset;
                            if (asset.visible_on_minimap || !asset.color.HasValue || actor.is_inside_building)
                            {
                                entries[i] = default;
                                continue;
                            }

                            WorldTile tile = actor.current_tile;
                            if (tile == null)
                            {
                                entries[i] = default;
                                continue;
                            }
                            int tileId = tile.data.tile_id;
                            if ((uint)tileId >= (uint)pixelLen)
                            {
                                entries[i] = default;
                                continue;
                            }
                            if (!actor.isAlive())
                            {
                                entries[i] = new UnitPixelEntry { Tile = tile, TileId = tileId, Color = deadColor, Flags = 3 };
                                continue;
                            }

                            if (showCulture)
                            {
                                if (actor.hasCulture())
                                {
                                    ColorAsset ca = actor.culture._cached_color;
                                    entries[i] = ca != null
                                        ? new UnitPixelEntry { Tile = tile, TileId = tileId, Color = ca.getColorUnit32(), Flags = 3 }
                                        : new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 5 };
                                }
                                else
                                {
                                    entries[i] = new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 1 };
                                }
                                continue;
                            }

                            if (showClan)
                            {
                                if (actor.hasClan())
                                {
                                    ColorAsset ca = actor.clan._cached_color;
                                    entries[i] = ca != null
                                        ? new UnitPixelEntry { Tile = tile, TileId = tileId, Color = ca.getColorUnit32(), Flags = 3 }
                                        : new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 5 };
                                }
                                else
                                {
                                    entries[i] = new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 1 };
                                }
                                continue;
                            }

                            if (showAlliance)
                            {
                                Alliance alliance = alliances.get(actor.kingdom.data.allianceID);
                                if (alliance != null)
                                {
                                    ColorAsset ca = alliance._cached_color;
                                    entries[i] = ca != null
                                        ? new UnitPixelEntry { Tile = tile, TileId = tileId, Color = ca.getColorUnit32(), Flags = 3 }
                                        : new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 5 };
                                    continue;
                                }
                            }

                            if ((asset.is_boat || actor.isSapient()) && actor.hasKingdom() && actor.isKingdomCiv())
                            {
                                if (!marksBoats || !asset.draw_boat_mark)
                                {
                                    ColorAsset ca = actor.kingdom._cached_color;
                                    entries[i] = ca != null
                                        ? new UnitPixelEntry { Tile = tile, TileId = tileId, Color = ca.getColorUnit32(), Flags = 3 }
                                        : new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 5 };
                                }
                                else
                                {
                                    entries[i] = new UnitPixelEntry { Tile = tile, TileId = tileId, Flags = 1 };
                                }
                            }
                            else
                            {
                                entries[i] = new UnitPixelEntry { Tile = tile, TileId = tileId, Color = asset.color.Value, Flags = 3 };
                            }
                        }
                    });

                    // Mark every old prevTile as touched (track its ID once so GPU raw array gets updated)
                    // and clear it to colorClear in pixels[]. Wait: to detect zero-diff accurately for
                    // stationary units we compare against an old-color stamp only if needed; here clearing
                    // into pixels[] and checking against the raw GPU texture OR tracking old color avoids
                    // false uploads for stationary units!
                    bool canUseRaw = !needsFullSync
                        && tex != null
                        && tex.format == TextureFormat.RGBA32
                        && tex.mipmapCount <= 1
                        && tex.isReadable;

                    NativeArray<Color32> raw = default;
                    bool hasRaw = false;
                    if (canUseRaw)
                    {
                        raw = tex.GetRawTextureData<Color32>();
                        hasRaw = raw.Length == pixelLen;
                    }

                    // 1) Record cleared old prevTiles into pixels[].
                    for (int i = 0; i < oldPrevCount; i++)
                    {
                        WorldTile pt = prevTiles[i];
                        if (pt != null)
                        {
                            int tid = pt.data.tile_id;
                            if ((uint)tid < (uint)pixelLen)
                            {
                                pixels[tid] = colorClear;
                                if (tileStamp[tid] != stampGen)
                                {
                                    tileStamp[tid] = stampGen;
                                    RecordChangedId(tid, ref changedCount);
                                }
                            }
                        }
                    }

                    prevTiles.Clear();
                    if (prevTiles.Capacity < count)
                    {
                        prevTiles.Capacity = count;
                    }

                    // 2) Apply new entries in exact vanilla order.
                    for (int i = 0; i < count; i++)
                    {
                        byte flags = entries[i].Flags;
                        if (flags == 0)
                        {
                            continue;
                        }

                        WorldTile tile = entries[i].Tile;
                        int tileId = entries[i].TileId;
                        if (tile != null && (uint)tileId < (uint)pixelLen)
                        {
                            prevTiles.Add(tile);
                            if ((flags & 2) != 0)
                            {
                                pixels[tileId] = entries[i].Color;
                            }
                            else if ((flags & 4) != 0)
                            {
                                pixels[tileId] = ResolveColorMainThread(simpleList[i], showCulture, showClan, showAlliance);
                            }
                            if (tileStamp[tileId] != stampGen)
                            {
                                tileStamp[tileId] = stampGen;
                                RecordChangedId(tileId, ref changedCount);
                            }
                        }
                        entries[i].Tile = null;
                    }

                    _hadPrevDrawn = prevTiles.Count > 0;
                    CommitGpuUpload(__instance, tex, pixels, hasRaw, raw, changedCount);
                    ParallelRuns++;
                }
                else
                {
                    bool canUseRaw = !needsFullSync
                        && tex != null
                        && tex.format == TextureFormat.RGBA32
                        && tex.mipmapCount <= 1
                        && tex.isReadable;

                    NativeArray<Color32> raw = default;
                    bool hasRaw = false;
                    if (canUseRaw)
                    {
                        raw = tex.GetRawTextureData<Color32>();
                        hasRaw = raw.Length == pixelLen;
                    }

                    for (int i = 0; i < oldPrevCount; i++)
                    {
                        WorldTile pt = prevTiles[i];
                        if (pt != null)
                        {
                            int tid = pt.data.tile_id;
                            if ((uint)tid < (uint)pixelLen)
                            {
                                pixels[tid] = colorClear;
                                if (tileStamp[tid] != stampGen)
                                {
                                    tileStamp[tid] = stampGen;
                                    RecordChangedId(tid, ref changedCount);
                                }
                            }
                        }
                    }

                    prevTiles.Clear();

                    for (int j = 0; j < count; j++)
                    {
                        Actor actor = simpleList[j];
                        ActorAsset asset = actor.asset;
                        if (asset.visible_on_minimap || !asset.color.HasValue || actor.is_inside_building)
                        {
                            continue;
                        }

                        WorldTile tile = actor.current_tile;
                        if (tile == null)
                        {
                            continue;
                        }
                        int tileId = tile.data.tile_id;
                        if ((uint)tileId >= (uint)pixelLen)
                        {
                            continue;
                        }

                        prevTiles.Add(tile);
                        if (!actor.isAlive())
                        {
                            pixels[tileId] = deadColor;
                        }
                        else if (showCulture)
                        {
                            if (actor.hasCulture())
                            {
                                pixels[tileId] = actor.culture.getColor().getColorUnit32();
                            }
                        }
                        else if (showClan)
                        {
                            if (actor.hasClan())
                            {
                                pixels[tileId] = actor.clan.getColor().getColorUnit32();
                            }
                        }
                        else if (showAlliance)
                        {
                            Alliance alliance = alliances.get(actor.kingdom.data.allianceID);
                            if (alliance != null)
                            {
                                pixels[tileId] = alliance.getColor().getColorUnit32();
                            }
                            else if ((asset.is_boat || actor.isSapient()) && actor.hasKingdom() && actor.isKingdomCiv())
                            {
                                if (!marksBoats || !asset.draw_boat_mark)
                                {
                                    pixels[tileId] = actor.kingdom.getColor().getColorUnit32();
                                }
                            }
                            else
                            {
                                pixels[tileId] = asset.color.Value;
                            }
                        }
                        else if ((asset.is_boat || actor.isSapient()) && actor.hasKingdom() && actor.isKingdomCiv())
                        {
                            if (!marksBoats || !asset.draw_boat_mark)
                            {
                                pixels[tileId] = actor.kingdom.getColor().getColorUnit32();
                            }
                        }
                        else
                        {
                            pixels[tileId] = asset.color.Value;
                        }

                        if (tileStamp[tileId] != stampGen)
                        {
                            tileStamp[tileId] = stampGen;
                            RecordChangedId(tileId, ref changedCount);
                        }
                    }

                    _hadPrevDrawn = prevTiles.Count > 0;
                    CommitGpuUpload(__instance, tex, pixels, hasRaw, raw, changedCount);
                    SerialIncrementalRuns++;
                }

                LastActorsProcessed = count;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapUnitLayer, ex);
                return true;
            }
        }

        private static void CommitGpuUpload(
            UnitLayer layer,
            Texture2D tex,
            Color32[] pixels,
            bool hasRaw,
            NativeArray<Color32> raw,
            int touchedCount)
        {
            if (hasRaw && tex != null)
            {
                int actualChanged = 0;
                int[] ids = _changedIds;
                for (int i = 0; i < touchedCount; i++)
                {
                    int id = ids[i];
                    Color32 next = pixels[id];
                    if (!ColorEquals(raw[id], next))
                    {
                        raw[id] = next;
                        actualChanged++;
                    }
                }

                LastChangedPixels = actualChanged;
                if (actualChanged == 0)
                {
                    ZeroDiffSkips++;
                    return;
                }

                tex.Apply(false);
                RawDirtyUploads++;
                return;
            }

            layer.updatePixels();
            _hasSyncedBaseline = true;
            LastChangedPixels = touchedCount;
            FullUploads++;
        }

        private static void PrewarmColors(bool showCulture, bool showClan, bool showAlliance)
        {
            if (showCulture && World.world.cultures != null)
            {
                List<Culture> list = World.world.cultures.list;
                for (int i = 0; i < list.Count; i++) list[i]?.getColor();
            }
            if (showClan && World.world.clans != null)
            {
                List<Clan> list = World.world.clans.list;
                for (int i = 0; i < list.Count; i++) list[i]?.getColor();
            }
            if (showAlliance && World.world.alliances != null)
            {
                List<Alliance> list = World.world.alliances.list;
                for (int i = 0; i < list.Count; i++) list[i]?.getColor();
            }
            if (World.world.kingdoms != null)
            {
                List<Kingdom> list = World.world.kingdoms.list;
                for (int i = 0; i < list.Count; i++) list[i]?.getColor();
            }
        }

        private static Color32 ResolveColorMainThread(Actor actor, bool showCulture, bool showClan, bool showAlliance)
        {
            if (showCulture && actor.hasCulture())
            {
                return actor.culture.getColor().getColorUnit32();
            }
            if (showClan && actor.hasClan())
            {
                return actor.clan.getColor().getColorUnit32();
            }
            if (showAlliance)
            {
                Alliance alliance = World.world.alliances.get(actor.kingdom.data.allianceID);
                if (alliance != null)
                {
                    return alliance.getColor().getColorUnit32();
                }
            }
            return actor.kingdom.getColor().getColorUnit32();
        }

        private static int ResolveWorkerCount(int actorCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, actorCount / 512);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
