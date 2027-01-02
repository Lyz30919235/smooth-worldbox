using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless fast-path filter for BatchActors.u5_curTileAction().
    /// Phase 0 profiling showed 99.6%-99.9% of actors in c_main_tile_action are either
    /// early-skipped (_update_done / airborne / flying) or standing on harmless ground tiles.
    /// Zero thread-pool overhead, zero mutation of skipped actors, and exact fallback to
    /// Actor.u5_curTileAction() for the remaining 0.1%-0.4% in exact vanilla order.
    /// </summary>
    public static class ActorTileActionFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static long FastCalls;
        public static long SkippedNoop;
        public static long FallbackHits;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(BatchActors).GetMethod(
                "u5_curTileAction",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionActorU5 = typeof(Actor).GetMethod("u5_curTileAction", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionIsFlying = typeof(Actor).GetMethod("isFlying", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionIgnoresBlocks = typeof(Actor).GetMethod("ignoresBlocks", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionIsWaterCreature = typeof(Actor).GetMethod("isWaterCreature", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionDieBoat = typeof(Actor).GetMethod("checkDieOnGroundBoat", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionIsOnFire = typeof(WorldTile).GetMethod("isOnFire", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionSetFireData = typeof(WorldTile).GetMethod("setFireData", AllInstance, null, new[] { typeof(bool) }, null);
            MethodInfo companionHasBuilding = typeof(WorldTile).GetMethod("hasBuilding", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo companionAddFire = typeof(WorldBehaviourActionFire).GetMethod("addFire", AllStatic, null, new[] { typeof(WorldTile) }, null);
            MethodInfo companionRemoveFire = typeof(WorldBehaviourActionFire).GetMethod("removeFire", AllStatic, null, new[] { typeof(WorldTile) }, null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyActorTileActionFast,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionActorU5,
                    companionIsFlying,
                    companionIgnoresBlocks,
                    companionIsWaterCreature,
                    companionDieBoat,
                    companionIsOnFire,
                    companionSetFireData,
                    companionHasBuilding,
                    companionAddFire,
                    companionRemoveFire
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(ActorTileActionFastPilot), nameof(U5CurTileActionPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableActorTileActionFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            // Stateless fast path.
        }

        /// <summary>
        /// Pure read-only predicate: returns true ONLY when Actor.u5_curTileAction()
        /// is guaranteed to perform zero mutations and return immediately.
        /// </summary>
        internal static bool IsGuaranteedNoop(
            Actor a,
            bool anyFire,
            int[] zoneFires,
            int zoneFiresLen,
            bool[] fires,
            int firesLen)
        {
            if (a == null || a._update_done || a.position_height > 0f || a._flying)
            {
                return true;
            }

            WorldTile tile = a.current_tile;
            if (tile == null)
            {
                return false;
            }

            TileTypeBase type = tile.cur_tile_type;
            if (type == null || type.block || !type.ground || type.damage_units)
            {
                return false;
            }

            if (anyFire)
            {
                TileZone z = tile.zone;
                if (z == null || (uint)z.id >= (uint)zoneFiresLen || zoneFires[z.id] > 0)
                {
                    int tid = tile.data.tile_id;
                    if ((uint)tid >= (uint)firesLen || fires[tid])
                    {
                        return false;
                    }
                }
            }

            ActorAsset asset = a.asset;
            if (asset == null || asset.is_boat)
            {
                return false;
            }

            bool waterCreature = asset.force_ocean_creature
                || (a.subspecies != null && a.subspecies.has_trait_water_creature);
            if (waterCreature && !asset.force_land_creature)
            {
                return false;
            }

            Building bld = tile.building;
            if (bld != null && bld.asset != null && bld.asset.has_step_action)
            {
                return false;
            }

            return true;
        }

        private static bool U5CurTileActionPrefix(BatchActors __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotActorTileActionFast,
                    ModSettings.EffectiveActorTileActionFast))
            {
                return true;
            }

            try
            {
                if (!__instance.check(__instance._cur_container) || World.world.isPaused())
                {
                    return false;
                }

                Actor[] array = __instance._array;
                int count = __instance._count;
                if (count <= 0 || array == null)
                {
                    return false;
                }

                bool anyFire = WorldBehaviourActionFire._tiles != null && WorldBehaviourActionFire._tiles.Count > 0;
                int[] zoneFires = anyFire ? WorldBehaviourActionFire._fires : null;
                int zoneFiresLen = zoneFires != null ? zoneFires.Length : 0;
                bool[] fires = anyFire ? World.world.tile_manager?.fires : null;
                int firesLen = fires != null ? fires.Length : 0;

                long skipped = 0;
                long hits = 0;

                for (int i = 0; i < count; i++)
                {
                    Actor a = array[i];
                    if (a == null || a._update_done || a.position_height > 0f || a._flying)
                    {
                        skipped++;
                        continue;
                    }

                    WorldTile tile = a.current_tile;
                    if (tile != null)
                    {
                        TileTypeBase type = tile.cur_tile_type;
                        if (type != null && !type.block && type.ground && !type.damage_units)
                        {
                            bool onFire = false;
                            if (anyFire)
                            {
                                TileZone z = tile.zone;
                                if (z == null || (uint)z.id >= (uint)zoneFiresLen || zoneFires[z.id] > 0)
                                {
                                    int tid = tile.data.tile_id;
                                    if ((uint)tid >= (uint)firesLen || fires[tid])
                                    {
                                        onFire = true;
                                    }
                                }
                            }

                            if (!onFire)
                            {
                                ActorAsset asset = a.asset;
                                if (asset != null && !asset.is_boat)
                                {
                                    bool waterCreature = asset.force_ocean_creature
                                        || (a.subspecies != null && a.subspecies.has_trait_water_creature);
                                    if (!waterCreature || asset.force_land_creature)
                                    {
                                        Building bld = tile.building;
                                        if (bld == null || bld.asset == null || !bld.asset.has_step_action)
                                        {
                                            skipped++;
                                            continue;
                                        }
                                    }
                                }
                            }
                        }
                    }

                    hits++;
                    a.u5_curTileAction();
                }

                Interlocked.Increment(ref FastCalls);
                if (skipped > 0) Interlocked.Add(ref SkippedNoop, skipped);
                if (hits > 0) Interlocked.Add(ref FallbackHits, hits);
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyActorTileActionFast, ex);
                return true;
            }
        }
    }
}
