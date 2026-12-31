using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    public static class MetaUnitsAndHousesParallel
    {
        private const int ActorBatchSize = 512;

        private sealed class HouseBatchResult
        {
            public readonly List<Actor> InvalidHome = new List<Actor>(16);
            public readonly List<Actor> ValidHome = new List<Actor>(256);
            public readonly List<Actor> InvalidInside = new List<Actor>(8);

            public void Clear()
            {
                InvalidHome.Clear();
                ValidHome.Clear();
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

        private static HouseBatchResult[] _houseBatches = Array.Empty<HouseBatchResult>();
        private static PrepBatchResult[] _prepBatches = Array.Empty<PrepBatchResult>();
        private static BaseSystemManager[] _dirtyManagersScratch = new BaseSystemManager[16];

        public static long HousesParallelRuns;
        public static long HousesSerialFallbacks;
        public static double LastHousesWallMs;

        public static long PrepParallelRuns;
        public static long PrepSerialFallbacks;
        public static double LastPrepWallMs;

        public static long DirtyUnitsParallelRuns;
        public static long DirtyUnitsSerialRuns;
        public static double LastDirtyUnitsWallMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            MethodInfo checkEventHouses = typeof(MapBox).GetMethod("checkEventHouses", flags, null, Type.EmptyTypes, null);
            MethodInfo prepareForMetaChecks = typeof(ActorManager).GetMethod("prepareForMetaChecks", flags, null, Type.EmptyTypes, null);
            MethodInfo checkDirtyUnits = typeof(MapBox).GetMethod("checkDirtyUnits", flags, null, Type.EmptyTypes, null);

            MethodInfo checkHomeBuilding = typeof(Actor).GetMethod("checkHomeBuilding", flags, null, Type.EmptyTypes, null);
            MethodInfo clearHomeBuilding = typeof(Actor).GetMethod("clearHomeBuilding", flags, null, Type.EmptyTypes, null);
            MethodInfo exitBuilding = typeof(Actor).GetMethod("exitBuilding", flags, null, Type.EmptyTypes, null);

            if (guard.HasAnyExternalPatches(
                FeatureCircuitBreaker.KeyMetaUnitsAndHouses,
                checkHomeBuilding,
                clearHomeBuilding,
                exitBuilding))
            {
                return;
            }

            MethodInfo housesPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(CheckEventHousesPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo prepPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(PrepareForMetaChecksPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo dirtyUnitsPrefix = typeof(MetaUnitsAndHousesParallel).GetMethod(
                nameof(CheckDirtyUnitsPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);

            guard.TryPatchSafely(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, checkEventHouses, prefix: new HarmonyMethod(housesPrefix));
            if (!FeatureCircuitBreaker.IsDegradedOrTripped(FeatureCircuitBreaker.KeyMetaUnitsAndHouses))
            {
                guard.TryPatchSafely(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, prepareForMetaChecks, prefix: new HarmonyMethod(prepPrefix));
            }
            if (!FeatureCircuitBreaker.IsDegradedOrTripped(FeatureCircuitBreaker.KeyMetaUnitsAndHouses))
            {
                guard.TryPatchSafely(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, checkDirtyUnits, prefix: new HarmonyMethod(dirtyUnitsPrefix));
            }
        }

        public static void ClearScratch()
        {
            for (int i = 0; i < _houseBatches.Length; i++)
            {
                _houseBatches[i]?.Clear();
            }
            for (int i = 0; i < _prepBatches.Length; i++)
            {
                _prepBatches[i]?.Clear();
            }
            Array.Clear(_dirtyManagersScratch, 0, _dirtyManagersScratch.Length);
        }

        private static bool CheckEventHousesPrefix(MapBox __instance)
        {
            if (__instance == null || __instance.buildings == null)
            {
                return true;
            }

            if (!__instance.buildings.event_houses)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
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
                    Interlocked.Increment(ref HousesSerialFallbacks);
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();

                foreach (Building occupied_building in __instance.buildings.occupied_buildings)
                {
                    occupied_building.residents.Clear();
                    if (occupied_building.asset.docks)
                    {
                        occupied_building.component_docks.clearBoatCounter();
                    }
                }

                int batchCount = (count + ActorBatchSize - 1) / ActorBatchSize;
                EnsureHouseBatches(batchCount);
                HouseBatchResult[] batches = _houseBatches;

                Parallel.For(0, batchCount, __instance.parallel_options, bIdx =>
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
                            if (!home.isUsable()
                                || home.isAbandoned()
                                || (home.asset.city_building && home.city != actor.city))
                            {
                                res.InvalidHome.Add(actor);
                            }
                            else
                            {
                                res.ValidHome.Add(actor);
                            }
                        }

                        Building inside = actor.inside_building;
                        if (inside != null && (!inside.isUsable() || inside.isAbandoned()))
                        {
                            res.InvalidInside.Add(actor);
                        }
                    }
                });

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

                    List<Actor> valHome = res.ValidHome;
                    int valHomeCount = valHome.Count;
                    for (int i = 0; i < valHomeCount; i++)
                    {
                        Actor a = valHome[i];
                        Building home = a._home_building;
                        if (home != null)
                        {
                            if (home.asset.docks)
                            {
                                home.component_docks.increaseBoatCounter(a);
                            }
                            else
                            {
                                home.residents.Add(a.data.id);
                            }
                        }
                    }
                    valHome.Clear();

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
                Interlocked.Increment(ref HousesParallelRuns);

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

        private static bool PrepareForMetaChecksPrefix(ActorManager __instance)
        {
            if (!FeatureCircuitBreaker.IsRunnable(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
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
                    Interlocked.Increment(ref PrepSerialFallbacks);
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
                            if (actor.kingdom.wild)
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
                Interlocked.Increment(ref PrepParallelRuns);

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

        private static bool CheckDirtyUnitsPrefix(MapBox __instance)
        {
            if (!FeatureCircuitBreaker.IsRunnable(FeatureCircuitBreaker.KeyMetaUnitsAndHouses, ModSettings.EffectiveMetaUnitsAndHouses))
            {
                return true;
            }

            if (__instance == null || __instance._list_meta_main_managers == null || __instance.parallel_options == null)
            {
                return true;
            }

            try
            {
                List<BaseSystemManager> managers = __instance._list_meta_main_managers;
                int managerCount = managers.Count;
                if (_dirtyManagersScratch.Length < managerCount)
                {
                    _dirtyManagersScratch = new BaseSystemManager[managerCount];
                }

                int dirtyCount = 0;
                for (int i = 0; i < managerCount; i++)
                {
                    BaseSystemManager mgr = managers[i];
                    if (mgr != null && mgr.isUnitsDirty())
                    {
                        _dirtyManagersScratch[dirtyCount++] = mgr;
                    }
                }

                if (dirtyCount == 0)
                {
                    return false;
                }

                long t0 = Stopwatch.GetTimestamp();

                if (dirtyCount == 1)
                {
                    _dirtyManagersScratch[0].parallelDirtyUnitsCheck();
                    _dirtyManagersScratch[0] = null;
                    Interlocked.Increment(ref DirtyUnitsSerialRuns);
                }
                else
                {
                    BaseSystemManager[] dirtyArr = _dirtyManagersScratch;
                    Parallel.For(0, dirtyCount, __instance.parallel_options, i =>
                    {
                        dirtyArr[i].parallelDirtyUnitsCheck();
                    });
                    Array.Clear(dirtyArr, 0, dirtyCount);
                    Interlocked.Increment(ref DirtyUnitsParallelRuns);
                }

                long t1 = Stopwatch.GetTimestamp();
                LastDirtyUnitsWallMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;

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
    }
}
