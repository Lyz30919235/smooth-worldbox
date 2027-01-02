using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using life.taxi;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    public static class MetaUnitsAndHousesParallel
    {
        private const int ActorBatchSize = 512;
        private const int ResidentBucketCount = 8;
        private const int ResidentBucketMask = ResidentBucketCount - 1;

        private struct ValidResidentEntry
        {
            public HashSet<long> Residents;
            public long ActorId;
        }

        private struct ValidBoatEntry
        {
            public Docks Dock;
            public Actor Boat;
        }

        private sealed class HouseBatchResult
        {
            public readonly List<Actor> InvalidHome = new List<Actor>(16);
            public readonly List<ValidResidentEntry>[] ResidentBuckets = CreateResidentBuckets();
            public readonly List<ValidBoatEntry> ValidBoats = new List<ValidBoatEntry>(8);
            public readonly List<Actor> InvalidInside = new List<Actor>(8);

            private static List<ValidResidentEntry>[] CreateResidentBuckets()
            {
                List<ValidResidentEntry>[] arr = new List<ValidResidentEntry>[ResidentBucketCount];
                for (int i = 0; i < ResidentBucketCount; i++)
                {
                    arr[i] = new List<ValidResidentEntry>(64);
                }
                return arr;
            }

            public void Clear()
            {
                InvalidHome.Clear();
                for (int i = 0; i < ResidentBucketCount; i++)
                {
                    ResidentBuckets[i].Clear();
                }
                ValidBoats.Clear();
                InvalidInside.Clear();
            }
        }

        private sealed class PrepBatchResult
        {
            public readonly List<Actor> Wild = new List<Actor>(128);
            public readonly List<Actor> Civ = new List<Actor>(512);
            public readonly List<Actor> Alive = new List<Actor>(512);
            public readonly List<Actor> Dying = new List<Actor>(16);

            public void Clear()
            {
                Wild.Clear();
                Civ.Clear();
                Alive.Clear();
                Dying.Clear();
            }
        }

        private sealed class DestroyBatchResult
        {
            public readonly List<Actor> Actors = new List<Actor>(16);

            public void Clear()
            {
                Actors.Clear();
            }
        }

        private static HouseBatchResult[] _houseBatches = Array.Empty<HouseBatchResult>();
        private static readonly List<Building>[] _occupiedBuckets = CreateBuildingBuckets();
        private static PrepBatchResult[] _prepBatches = Array.Empty<PrepBatchResult>();
        private static DestroyBatchResult[] _destroyBatches = Array.Empty<DestroyBatchResult>();

        private static List<Building>[] CreateBuildingBuckets()
        {
            List<Building>[] arr = new List<Building>[ResidentBucketCount];
            for (int i = 0; i < ResidentBucketCount; i++)
            {
                arr[i] = new List<Building>(256);
            }
            return arr;
        }

        public static long HousesParallelRuns;
        public static long HousesSerialFallbacks;
        public static double LastHousesWallMs;

        public static long PrepParallelRuns;
        public static long PrepSerialFallbacks;
        public static double LastPrepWallMs;

        public static long UnitsDestroyFastRuns;
        public static long BuildingsDestroyFastRuns;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags hierarchyFlags = flags | BindingFlags.FlattenHierarchy;

            MethodInfo checkEventHouses = typeof(MapBox).GetMethod("checkEventHouses", flags, null, Type.EmptyTypes, null);
            MethodInfo prepareForMetaChecks = typeof(ActorManager).GetMethod("prepareForMetaChecks", flags, null, Type.EmptyTypes, null);
            MethodInfo checkEventUnitsDestroy = typeof(MapBox).GetMethod("checkEventUnitsDestroy", flags, null, Type.EmptyTypes, null);
            MethodInfo checkEventBuildingsDestroy = typeof(MapBox).GetMethod("checkEventBuildingsDestroy", flags, null, Type.EmptyTypes, null);

            MethodInfo checkHomeBuilding = typeof(Actor).GetMethod("checkHomeBuilding", flags, null, Type.EmptyTypes, null);
            MethodInfo clearHomeBuilding = typeof(Actor).GetMethod("clearHomeBuilding", flags, null, Type.EmptyTypes, null);
            MethodInfo exitBuilding = typeof(Actor).GetMethod("exitBuilding", flags, null, Type.EmptyTypes, null);
            MethodInfo actorIsAlive = typeof(Actor).GetMethod("isAlive", hierarchyFlags, null, Type.EmptyTypes, null);
            MethodInfo buildingIsUsable = typeof(Building).GetMethod("isUsable", flags, null, Type.EmptyTypes, null);
            MethodInfo buildingIsAbandoned = typeof(Building).GetMethod("isAbandoned", flags, null, Type.EmptyTypes, null);
            MethodInfo buildingIsAlive = typeof(Building).GetMethod("isAlive", hierarchyFlags, null, Type.EmptyTypes, null);

            MethodInfo housesPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(CheckEventHousesPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo prepPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(PrepareForMetaChecksPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo unitsDestroyPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(CheckEventUnitsDestroyPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo bldgsDestroyPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(CheckEventBuildingsDestroyPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMetaUnitsAndHouses,
                Targets = new MethodBase[] { checkEventHouses, prepareForMetaChecks, checkEventUnitsDestroy, checkEventBuildingsDestroy },
                Companions = new MethodBase[]
                {
                    checkHomeBuilding,
                    clearHomeBuilding,
                    exitBuilding,
                    actorIsAlive,
                    buildingIsUsable,
                    buildingIsAbandoned,
                    buildingIsAlive
                },
                Specs = new[]
                {
                    new PatchSpec { Target = checkEventHouses, Prefix = new HarmonyMethod(housesPrefix) },
                    new PatchSpec { Target = prepareForMetaChecks, Prefix = new HarmonyMethod(prepPrefix) },
                    new PatchSpec { Target = checkEventUnitsDestroy, Prefix = new HarmonyMethod(unitsDestroyPrefix) },
                    new PatchSpec { Target = checkEventBuildingsDestroy, Prefix = new HarmonyMethod(bldgsDestroyPrefix) }
                },
                IsUserEnabled = () => ModSettings.EnableMetaUnitsAndHouses,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            for (int i = 0; i < _houseBatches.Length; i++)
            {
                _houseBatches[i]?.Clear();
            }
            for (int i = 0; i < ResidentBucketCount; i++)
            {
                _occupiedBuckets[i].Clear();
            }
            for (int i = 0; i < _prepBatches.Length; i++)
            {
                _prepBatches[i]?.Clear();
            }
            for (int i = 0; i < _destroyBatches.Length; i++)
            {
                _destroyBatches[i]?.Clear();
            }
        }

        private static bool CheckEventHousesPrefix(MapBox __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
            }

            if (__instance == null || __instance.buildings == null)
            {
                return true;
            }

            if (!__instance.buildings.event_houses)
            {
                return false;
            }

            if (__instance.units == null || __instance.parallel_options == null)
            {
                return true;
            }

            try
            {
                List<Actor> simpleList = __instance.units.getSimpleList();
                int count = simpleList.Count;
                if (count < ModSettings.MinParallelMetaActors)
                {
                    HousesSerialFallbacks++;
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();

                // Partition occupied buildings by object hash so each bucket clears residents lock-free in Pass 2.
                for (int b = 0; b < ResidentBucketCount; b++)
                {
                    _occupiedBuckets[b].Clear();
                }

                foreach (Building occupied_building in __instance.buildings.occupied_buildings)
                {
                    if (occupied_building.asset.docks)
                    {
                        occupied_building.component_docks.clearBoatCounter();
                    }
                    int bucket = RuntimeHelpers.GetHashCode(occupied_building) & ResidentBucketMask;
                    _occupiedBuckets[bucket].Add(occupied_building);
                }

                int batchCount = (count + ActorBatchSize - 1) / ActorBatchSize;
                EnsureHouseBatches(batchCount);
                HouseBatchResult[] batches = _houseBatches;
                ParallelOptions options = __instance.parallel_options;

                // Pass 1: Parallel actor scan and hash-bucketed resident scatter.
                Parallel.For(0, batchCount, options, bIdx =>
                {
                    int beg = bIdx * ActorBatchSize;
                    int end = beg + ActorBatchSize;
                    if (end > count)
                    {
                        end = count;
                    }

                    HouseBatchResult res = batches[bIdx];
                    res.Clear();

                    for (int i = beg; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        if (actor == null)
                        {
                            continue;
                        }

                        Building home = actor._home_building;
                        if (home != null)
                        {
                            BuildingAsset homeAsset = home.asset;
                            if (!home.isUsable()
                                || home.isAbandoned()
                                || (homeAsset != null && homeAsset.city_building && home.city != actor.city))
                            {
                                res.InvalidHome.Add(actor);
                            }
                            else if (homeAsset != null && homeAsset.docks)
                            {
                                if (home.component_docks != null)
                                {
                                    res.ValidBoats.Add(new ValidBoatEntry
                                    {
                                        Dock = home.component_docks,
                                        Boat = actor
                                    });
                                }
                            }
                            else if (home.residents != null && actor.data != null)
                            {
                                int bucket = RuntimeHelpers.GetHashCode(home) & ResidentBucketMask;
                                res.ResidentBuckets[bucket].Add(new ValidResidentEntry
                                {
                                    Residents = home.residents,
                                    ActorId = actor.data.id
                                });
                            }
                        }

                        Building inside = actor.inside_building;
                        if (inside != null && (!inside.isUsable() || inside.isAbandoned()))
                        {
                            res.InvalidInside.Add(actor);
                        }
                    }
                });

                // Pass 2: Lock-free parallel Clear() + exact-order Add() per disjoint building hash bucket.
                Parallel.For(0, ResidentBucketCount, options, bucket =>
                {
                    List<Building> occList = _occupiedBuckets[bucket];
                    int occCount = occList.Count;
                    for (int i = 0; i < occCount; i++)
                    {
                        occList[i].residents.Clear();
                    }
                    occList.Clear();

                    for (int bIdx = 0; bIdx < batchCount; bIdx++)
                    {
                        List<ValidResidentEntry> vr = batches[bIdx].ResidentBuckets[bucket];
                        int vrCount = vr.Count;
                        for (int i = 0; i < vrCount; i++)
                        {
                            ValidResidentEntry entry = vr[i];
                            entry.Residents.Add(entry.ActorId);
                        }
                        vr.Clear();
                    }
                });

                // Pass 3: Rare main-thread side effects in exact vanilla actor order.
                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    HouseBatchResult res = batches[bIdx];

                    List<Actor> invHome = res.InvalidHome;
                    int invHomeCount = invHome.Count;
                    for (int i = 0; i < invHomeCount; i++)
                    {
                        Actor a = invHome[i];
                        a.clearHomeBuilding();
                        a.changeHappiness("just_lost_house");
                    }
                    invHome.Clear();

                    List<ValidBoatEntry> validBoats = res.ValidBoats;
                    int vbCount = validBoats.Count;
                    for (int i = 0; i < vbCount; i++)
                    {
                        ValidBoatEntry entry = validBoats[i];
                        entry.Dock.increaseBoatCounter(entry.Boat);
                    }
                    validBoats.Clear();

                    List<Actor> invInside = res.InvalidInside;
                    int invInsideCount = invInside.Count;
                    for (int i = 0; i < invInsideCount; i++)
                    {
                        Actor a = invInside[i];
                        a.exitBuilding();
                        a.cancelAllBeh();
                    }
                    invInside.Clear();
                }

                __instance.buildings.event_houses = false;

                long t1 = Stopwatch.GetTimestamp();
                LastHousesWallMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                HousesParallelRuns++;

                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, root);
                ClearScratch();
                return true;
            }
        }

        private static bool CheckEventUnitsDestroyPrefix(MapBox __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
            }

            if (__instance == null || __instance.units == null)
            {
                return true;
            }

            if (!__instance.units.event_destroy)
            {
                return false;
            }

            try
            {
                List<Actor> simpleList = __instance.units.getSimpleList();
                int count = simpleList.Count;
                __instance.units.event_destroy = false;

                if (count < ModSettings.MinParallelMetaActors || __instance.parallel_options == null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        Actor unit = simpleList[i];
                        if (unit.beh_actor_target != null && !unit.beh_actor_target.isAlive())
                        {
                            unit.beh_actor_target = null;
                        }
                        if (unit.attackedBy != null && !unit.attackedBy.isAlive())
                        {
                            unit.attackedBy = null;
                        }
                        if (unit.hasLover() && !unit.lover.isAlive())
                        {
                            unit.lover.lover = null;
                            unit.lover = null;
                        }
                    }
                    TaxiManager.removeDeadUnits();
                    UnitsDestroyFastRuns++;
                    return false;
                }

                int batchCount = (count + ActorBatchSize - 1) / ActorBatchSize;
                EnsureDestroyBatches(batchCount);
                DestroyBatchResult[] batches = _destroyBatches;

                Parallel.For(0, batchCount, __instance.parallel_options, bIdx =>
                {
                    int beg = bIdx * ActorBatchSize;
                    int end = beg + ActorBatchSize;
                    if (end > count) end = count;

                    DestroyBatchResult res = batches[bIdx];
                    res.Clear();

                    for (int i = beg; i < end; i++)
                    {
                        Actor unit = simpleList[i];
                        if ((unit.beh_actor_target != null && !unit.beh_actor_target.isAlive())
                            || (unit.attackedBy != null && !unit.attackedBy.isAlive())
                            || (unit.hasLover() && !unit.lover.isAlive()))
                        {
                            res.Actors.Add(unit);
                        }
                    }
                });

                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    List<Actor> list = batches[bIdx].Actors;
                    int c = list.Count;
                    for (int i = 0; i < c; i++)
                    {
                        Actor unit = list[i];
                        if (unit.beh_actor_target != null && !unit.beh_actor_target.isAlive())
                        {
                            unit.beh_actor_target = null;
                        }
                        if (unit.attackedBy != null && !unit.attackedBy.isAlive())
                        {
                            unit.attackedBy = null;
                        }
                        if (unit.hasLover() && !unit.lover.isAlive())
                        {
                            unit.lover.lover = null;
                            unit.lover = null;
                        }
                    }
                    list.Clear();
                }

                TaxiManager.removeDeadUnits();
                UnitsDestroyFastRuns++;
                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, root);
                ClearScratch();
                return true;
            }
        }

        private static bool CheckEventBuildingsDestroyPrefix(MapBox __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
            }

            if (__instance == null || __instance.buildings == null || __instance.units == null)
            {
                return true;
            }

            if (!__instance.buildings.event_destroy)
            {
                return false;
            }

            try
            {
                List<Actor> simpleList = __instance.units.getSimpleList();
                int count = simpleList.Count;

                if (count < ModSettings.MinParallelMetaActors || __instance.parallel_options == null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        Actor actor = simpleList[i];
                        if (actor.beh_building_target != null && !actor.beh_building_target.isAlive())
                        {
                            actor.beh_building_target = null;
                        }
                        if (actor.attackedBy != null && !actor.attackedBy.isAlive())
                        {
                            actor.attackedBy = null;
                        }
                    }
                    __instance.buildings.event_destroy = false;
                    BuildingsDestroyFastRuns++;
                    return false;
                }

                int batchCount = (count + ActorBatchSize - 1) / ActorBatchSize;
                EnsureDestroyBatches(batchCount);
                DestroyBatchResult[] batches = _destroyBatches;

                Parallel.For(0, batchCount, __instance.parallel_options, bIdx =>
                {
                    int beg = bIdx * ActorBatchSize;
                    int end = beg + ActorBatchSize;
                    if (end > count) end = count;

                    DestroyBatchResult res = batches[bIdx];
                    res.Clear();

                    for (int i = beg; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        if ((actor.beh_building_target != null && !actor.beh_building_target.isAlive())
                            || (actor.attackedBy != null && !actor.attackedBy.isAlive()))
                        {
                            res.Actors.Add(actor);
                        }
                    }
                });

                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    List<Actor> list = batches[bIdx].Actors;
                    int c = list.Count;
                    for (int i = 0; i < c; i++)
                    {
                        Actor actor = list[i];
                        if (actor.beh_building_target != null && !actor.beh_building_target.isAlive())
                        {
                            actor.beh_building_target = null;
                        }
                        if (actor.attackedBy != null && !actor.attackedBy.isAlive())
                        {
                            actor.attackedBy = null;
                        }
                    }
                    list.Clear();
                }

                __instance.buildings.event_destroy = false;
                BuildingsDestroyFastRuns++;
                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, root);
                ClearScratch();
                return true;
            }
        }

        private static bool PrepareForMetaChecksPrefix(ActorManager __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
            }

            if (__instance == null || World.world == null || World.world.parallel_options == null)
            {
                return true;
            }

            try
            {
                List<Actor> simpleList = __instance.getSimpleList();
                int count = simpleList.Count;
                if (count < ModSettings.MinParallelMetaActors)
                {
                    PrepSerialFallbacks++;
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();

                int batchCount = (count + ActorBatchSize - 1) / ActorBatchSize;
                EnsurePrepBatches(batchCount);
                PrepBatchResult[] batches = _prepBatches;

                Parallel.For(0, batchCount, World.world.parallel_options, bIdx =>
                {
                    int beg = bIdx * ActorBatchSize;
                    int end = beg + ActorBatchSize;
                    if (end > count)
                    {
                        end = count;
                    }

                    PrepBatchResult res = batches[bIdx];
                    res.Clear();

                    for (int i = beg; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        if (actor == null)
                        {
                            continue;
                        }

                        if (actor.isAlive())
                        {
                            Kingdom k = actor.kingdom;
                            if (k != null && k.wild)
                            {
                                res.Wild.Add(actor);
                            }
                            else
                            {
                                res.Civ.Add(actor);
                            }
                            res.Alive.Add(actor);
                        }
                        else
                        {
                            res.Dying.Add(actor);
                        }
                    }
                });

                int totalWild = 0;
                int totalCiv = 0;
                int totalAlive = 0;
                int totalDying = 0;
                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    PrepBatchResult res = batches[bIdx];
                    totalWild += res.Wild.Count;
                    totalCiv += res.Civ.Count;
                    totalAlive += res.Alive.Count;
                    totalDying += res.Dying.Count;
                }

                List<Actor> wild = __instance.units_only_wild;
                List<Actor> civ = __instance.units_only_civ;
                List<Actor> alive = __instance.units_only_alive;
                List<Actor> dying = __instance.units_only_dying;

                wild.Clear();
                civ.Clear();
                alive.Clear();
                dying.Clear();

                if (wild.Capacity < totalWild) wild.Capacity = totalWild;
                if (civ.Capacity < totalCiv) civ.Capacity = totalCiv;
                if (alive.Capacity < totalAlive) alive.Capacity = totalAlive;
                if (dying.Capacity < totalDying) dying.Capacity = totalDying;

                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    PrepBatchResult res = batches[bIdx];
                    if (res.Wild.Count > 0) wild.AddRange(res.Wild);
                    if (res.Civ.Count > 0) civ.AddRange(res.Civ);
                    if (res.Alive.Count > 0) alive.AddRange(res.Alive);
                    if (res.Dying.Count > 0) dying.AddRange(res.Dying);
                    res.Clear();
                }

                __instance.have_dying_units = totalDying > 0;

                long t1 = Stopwatch.GetTimestamp();
                LastPrepWallMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                PrepParallelRuns++;

                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, root);
                ClearScratch();
                return true;
            }
        }

        private static void EnsureHouseBatches(int batchCount)
        {
            if (_houseBatches.Length < batchCount)
            {
                int oldLen = _houseBatches.Length;
                int newLen = Math.Max(batchCount, Math.Max(16, oldLen * 2));
                Array.Resize(ref _houseBatches, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _houseBatches[i] = new HouseBatchResult();
                }
            }
        }

        private static void EnsurePrepBatches(int batchCount)
        {
            if (_prepBatches.Length < batchCount)
            {
                int oldLen = _prepBatches.Length;
                int newLen = Math.Max(batchCount, Math.Max(16, oldLen * 2));
                Array.Resize(ref _prepBatches, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _prepBatches[i] = new PrepBatchResult();
                }
            }
        }

        private static void EnsureDestroyBatches(int batchCount)
        {
            if (_destroyBatches.Length < batchCount)
            {
                int oldLen = _destroyBatches.Length;
                int newLen = Math.Max(batchCount, Math.Max(16, oldLen * 2));
                Array.Resize(ref _destroyBatches, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _destroyBatches[i] = new DestroyBatchResult();
                }
            }
        }
    }
}
