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
    /// Parallelizes per-actor pixel color evaluation inside UnitLayer.UpdateDirty(float).
    /// All MetaObject.getColor() lazy caches are read on the main thread if uncached,
    /// and prevTiles/pixels[]/updatePixels() are committed sequentially on the main thread
    /// to preserve bit-exact vanilla rendering order and zero Unity thread violations.
    /// </summary>
    public static class MapUnitLayerPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private struct UnitPixelEntry
        {
            public WorldTile Tile;
            public int TileId;
            public Color32 Color;
            public byte Flags; // 1 = AddPrev, 2 = WriteColor, 4 = NeedsMainColor
        }

        private static UnitPixelEntry[] _entries = Array.Empty<UnitPixelEntry>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;
        public static int LastActorsProcessed;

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
        }

        private static bool UpdateDirtyPrefix(UnitLayer __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeyMapUnitLayer,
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
                if (simpleList == null)
                {
                    return true;
                }

                int count = simpleList.Count;
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelUnitLayerActors || workers <= 1)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                __instance.timer = __instance.interval;
                Color32[] pixels = __instance.pixels;
                List<WorldTile> prevTiles = __instance.prevTiles;
                Color32 colorClear = __instance._color_clear;
                Color32 deadColor = __instance.dead;

                for (int i = 0; i < prevTiles.Count; i++)
                {
                    WorldTile pt = prevTiles[i];
                    if (pt != null && (uint)pt.data.tile_id < (uint)pixels.Length)
                    {
                        pixels[pt.data.tile_id] = colorClear;
                    }
                }
                prevTiles.Clear();

                bool marksBoats = PlayerConfig.optionBoolEnabled("marks_boats");
                bool showCulture = Zones.showCultureZones();
                if (World.world.isAnyPowerSelected() && !Zones.isPowerForceMapMode())
                {
                    showCulture = false;
                }
                bool showClan = Zones.showClanZones();
                bool showAlliance = Zones.showAllianceZones();

                // Warm MetaObject._cached_color on main thread to avoid lazy-init races in workers.
                PrewarmColors(showCulture, showClan, showAlliance);

                if (_entries.Length < count)
                {
                    _entries = new UnitPixelEntry[Math.Max(count, _entries.Length * 2)];
                }

                UnitPixelEntry[] entries = _entries;
                AllianceManager alliances = showAlliance ? World.world.alliances : null;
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
                        if ((uint)tileId >= (uint)pixels.Length)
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

                if (prevTiles.Capacity < count)
                {
                    prevTiles.Capacity = count;
                }

                for (int i = 0; i < count; i++)
                {
                    byte flags = entries[i].Flags;
                    if (flags == 0)
                    {
                        continue;
                    }

                    WorldTile tile = entries[i].Tile;
                    int tileId = entries[i].TileId;
                    if (tile != null && (uint)tileId < (uint)pixels.Length)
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
                    }
                    entries[i].Tile = null;
                }

                __instance.updatePixels();

                LastActorsProcessed = count;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMapUnitLayer, ex);
                return true;
            }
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
