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
    public static class MetaDirtyBuildingsParallel
    {
        private const int WildBatchSize = 1024;

        private struct DeferredKingdomCiv
        {
            public Building Building;
            public Kingdom Kingdom;
        }

        private sealed class WildBatchBucket
        {
            public readonly List<Kingdom> Kingdoms = new List<Kingdom>(16);
            public readonly List<List<Building>> Lists = new List<List<Building>>(16);
            public int ActiveCount;

            public void Reset()
            {
                for (int i = 0; i < ActiveCount; i++)
                {
                    Lists[i].Clear();
                }
                ActiveCount = 0;
            }

            public List<Building> GetOrAddList(Kingdom kingdom)
            {
                for (int i = 0; i < ActiveCount; i++)
                {
                    if (ReferenceEquals(Kingdoms[i], kingdom))
                    {
                        return Lists[i];
                    }
                }

                int idx = ActiveCount++;
                if (idx < Kingdoms.Count)
                {
                    Kingdoms[idx] = kingdom;
                    Lists[idx].Clear();
                    return Lists[idx];
                }

                Kingdoms.Add(kingdom);
                List<Building> list = new List<Building>(256);
                Lists.Add(list);
                return list;
            }

            public void ClearReferences()
            {
                for (int i = 0; i < Lists.Count; i++)
                {
                    Lists[i].Clear();
                }
                for (int i = 0; i < Kingdoms.Count; i++)
                {
                    Kingdoms[i] = null;
                }
                ActiveCount = 0;
            }
        }

        private static List<DeferredKingdomCiv>[] _deferredPerCity = Array.Empty<List<DeferredKingdomCiv>>();
        private static WildBatchBucket[] _wildBuckets = Array.Empty<WildBatchBucket>();

        public static long CityParallelRuns;
        public static long CitySerialFallbacks;
        public static long CityDeferredKingdomFixes;
        public static double LastCityWallMs;

        public static long WildParallelRuns;
        public static long WildSerialFallbacks;
        public static double LastWildWallMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags hierarchyFlags = flags | BindingFlags.FlattenHierarchy;

            MethodInfo cityUpdate = typeof(CityManager).GetMethod("updateDirtyBuildings", flags, null, Type.EmptyTypes, null);
            MethodInfo wildUpdate = typeof(WildKingdomsManager).GetMethod("updateDirtyBuildings", flags, null, Type.EmptyTypes, null);

            MethodInfo cityBeginChecks = typeof(CityManager).GetMethod("beginChecksBuildings", flags, null, Type.EmptyTypes, null);
            MethodInfo wildBeginChecks = typeof(WildKingdomsManager).GetMethod("beginChecksBuildings", flags, null, Type.EmptyTypes, null);
            MethodInfo cityClearAll = typeof(CityManager).GetMethod("clearAllBuildingLists", flags, null, Type.EmptyTypes, null);
            MethodInfo cityListBuilding = typeof(City).GetMethod("listBuilding", flags, null, new[] { typeof(Building) }, null);
            MethodInfo cityClearList = typeof(City).GetMethod("clearBuildingList", flags, null, Type.EmptyTypes, null);
            MethodInfo citySetDictType = typeof(City).GetMethod("setBuildingDictType", flags, null, new[] { typeof(Building) }, null);
            MethodInfo citySetDictId = typeof(City).GetMethod("setBuildingDictID", flags, null, new[] { typeof(Building) }, null);
            MethodInfo buildingSetKingdomCiv = typeof(Building).GetMethod("setKingdomCiv", flags, null, new[] { typeof(Kingdom) }, null);
            MethodInfo buildingSetKingdom = typeof(Building).GetMethod("setKingdom", flags, null, new[] { typeof(Kingdom) }, null);
            MethodInfo buildingIsUsable = typeof(Building).GetMethod("isUsable", flags, null, Type.EmptyTypes, null);
            MethodInfo buildingIsAlive = typeof(Building).GetMethod("isAlive", hierarchyFlags, null, Type.EmptyTypes, null);
            MethodInfo kingdomListBuilding = typeof(Kingdom).GetMethod("listBuilding", flags, null, new[] { typeof(Building) }, null);
            MethodInfo kingdomClearList = typeof(Kingdom).GetMethod("clearBuildingList", flags, null, Type.EmptyTypes, null);

            MethodInfo cityPrefix = typeof(MetaDirtyBuildingsParallel).GetMethod(
                nameof(CityUpdateDirtyBuildingsPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo wildPrefix = typeof(MetaDirtyBuildingsParallel).GetMethod(
                nameof(WildUpdateDirtyBuildingsPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMetaDirtyBuildings,
                Targets = new MethodBase[] { cityUpdate, wildUpdate },
                Companions = new MethodBase[]
                {
                    cityBeginChecks,
                    wildBeginChecks,
                    cityClearAll,
                    cityListBuilding,
                    cityClearList,
                    citySetDictType,
                    citySetDictId,
                    buildingSetKingdomCiv,
                    buildingSetKingdom,
                    buildingIsUsable,
                    buildingIsAlive,
                    kingdomListBuilding,
                    kingdomClearList
                },
                Specs = new[]
                {
                    new PatchSpec { Target = cityUpdate, Prefix = new HarmonyMethod(cityPrefix) },
                    new PatchSpec { Target = wildUpdate, Prefix = new HarmonyMethod(wildPrefix) }
                },
                IsUserEnabled = () => ModSettings.EnableMetaDirtyBuildings,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            for (int i = 0; i < _deferredPerCity.Length; i++)
            {
                _deferredPerCity[i]?.Clear();
            }
            for (int i = 0; i < _wildBuckets.Length; i++)
            {
                _wildBuckets[i]?.ClearReferences();
            }
        }

        private static bool CityUpdateDirtyBuildingsPrefix(CityManager __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(FeatureCircuitBreaker.KeyMetaDirtyBuildings, ModSettings.EffectiveMetaDirtyBuildings))
            {
                return true;
            }

            if (__instance == null || World.world == null || World.world.parallel_options == null)
            {
                return true;
            }

            try
            {
                if (__instance._dirty_list)
                {
                    __instance.checkLists();
                }

                List<City> cities = __instance.list;
                int cityCount = cities.Count;
                if (cityCount < ModSettings.MinParallelCities)
                {
                    Interlocked.Increment(ref CitySerialFallbacks);
                    return true;
                }

                EnsureDeferredBuffers(cityCount);
                List<DeferredKingdomCiv>[] deferredArr = _deferredPerCity;

                long t0 = Stopwatch.GetTimestamp();

                Parallel.For(0, cityCount, World.world.parallel_options, i =>
                {
                    City city = cities[i];
                    List<DeferredKingdomCiv> deferred = deferredArr[i];
                    deferred.Clear();
                    if (city == null)
                    {
                        return;
                    }

                    city.clearBuildingList();
                    Kingdom kingdom = city.kingdom;
                    List<TileZone> zones = city.zones;
                    if (zones == null)
                    {
                        return;
                    }
                    int zoneCount = zones.Count;

                    for (int z = 0; z < zoneCount; z++)
                    {
                        TileZone zone = zones[z];
                        if (zone == null)
                        {
                            continue;
                        }

                        HashSet<Building> buildingsAll = zone.buildings_all;
                        if (buildingsAll == null || buildingsAll.Count == 0)
                        {
                            continue;
                        }

                        foreach (Building item in buildingsAll)
                        {
                            if (item != null && item.asset != null && item.asset.city_building && item.isUsable())
                            {
                                if (item.kingdom != kingdom || !item.hasKingdom())
                                {
                                    deferred.Add(new DeferredKingdomCiv
                                    {
                                        Building = item,
                                        Kingdom = kingdom
                                    });
                                }
                                city.listBuilding(item);
                            }
                        }
                    }
                });

                long fixes = 0;
                for (int i = 0; i < cityCount; i++)
                {
                    List<DeferredKingdomCiv> deferred = deferredArr[i];
                    int dCount = deferred.Count;
                    for (int d = 0; d < dCount; d++)
                    {
                        DeferredKingdomCiv entry = deferred[d];
                        entry.Building.setKingdomCiv(entry.Kingdom);
                        fixes++;
                    }
                    deferred.Clear();
                }

                long t1 = Stopwatch.GetTimestamp();
                LastCityWallMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref CityParallelRuns);
                if (fixes > 0)
                {
                    Interlocked.Add(ref CityDeferredKingdomFixes, fixes);
                }

                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaDirtyBuildings, root);
                ClearScratch();
                return true;
            }
        }

        private static bool WildUpdateDirtyBuildingsPrefix(WildKingdomsManager __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(FeatureCircuitBreaker.KeyMetaDirtyBuildings, ModSettings.EffectiveMetaDirtyBuildings))
            {
                return true;
            }

            if (__instance == null || World.world == null || World.world.buildings == null || World.world.parallel_options == null)
            {
                return true;
            }

            try
            {
                BuildingManager bm = World.world.buildings;
                // Use getSimpleList() (backed directly by _container._hashSet) so iteration count
                // matches vanilla foreach(Building in World.world.buildings) exactly and never reads
                // stale trailing slots if dict.Count diverges from _container._hashSet.Count.
                List<Building> buildingsList = bm.getSimpleList();
                int totalBuildings = buildingsList != null ? buildingsList.Count : 0;
                if (totalBuildings < WildBatchSize)
                {
                    Interlocked.Increment(ref WildSerialFallbacks);
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();

                __instance.clearAllBuildingLists();

                int batchCount = (totalBuildings + WildBatchSize - 1) / WildBatchSize;
                EnsureWildBuckets(batchCount);
                WildBatchBucket[] buckets = _wildBuckets;

                Parallel.For(0, batchCount, World.world.parallel_options, bIdx =>
                {
                    int beg = bIdx * WildBatchSize;
                    int end = beg + WildBatchSize;
                    if (end > totalBuildings)
                    {
                        end = totalBuildings;
                    }

                    WildBatchBucket bucket = buckets[bIdx];
                    bucket.Reset();

                    Kingdom lastKingdom = null;
                    List<Building> lastList = null;

                    for (int i = beg; i < end; i++)
                    {
                        Building b = buildingsList[i];
                        if (b == null || !b.isAlive())
                        {
                            continue;
                        }

                        Kingdom k = b.kingdom;
                        if (k == null || !k.wild)
                        {
                            continue;
                        }

                        if (ReferenceEquals(k, lastKingdom))
                        {
                            lastList.Add(b);
                        }
                        else
                        {
                            lastKingdom = k;
                            lastList = bucket.GetOrAddList(k);
                            lastList.Add(b);
                        }
                    }
                });

                for (int bIdx = 0; bIdx < batchCount; bIdx++)
                {
                    WildBatchBucket bucket = buckets[bIdx];
                    int active = bucket.ActiveCount;
                    for (int kIdx = 0; kIdx < active; kIdx++)
                    {
                        List<Building> src = bucket.Lists[kIdx];
                        if (src.Count > 0)
                        {
                            bucket.Kingdoms[kIdx].buildings.AddRange(src);
                            src.Clear();
                        }
                        bucket.Kingdoms[kIdx] = null;
                    }
                    bucket.ActiveCount = 0;
                }

                long t1 = Stopwatch.GetTimestamp();
                LastWildWallMs = (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref WildParallelRuns);

                return false;
            }
            catch (Exception ex)
            {
                Exception root = ex is AggregateException ae && ae.InnerException != null ? ae.InnerException : ex;
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaDirtyBuildings, root);
                ClearScratch();
                return true;
            }
        }

        private static void EnsureDeferredBuffers(int cityCount)
        {
            if (_deferredPerCity.Length < cityCount)
            {
                int oldLen = _deferredPerCity.Length;
                int newLen = Math.Max(cityCount, Math.Max(16, oldLen * 2));
                Array.Resize(ref _deferredPerCity, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _deferredPerCity[i] = new List<DeferredKingdomCiv>(4);
                }
            }
        }

        private static void EnsureWildBuckets(int batchCount)
        {
            if (_wildBuckets.Length < batchCount)
            {
                int oldLen = _wildBuckets.Length;
                int newLen = Math.Max(batchCount, Math.Max(16, oldLen * 2));
                Array.Resize(ref _wildBuckets, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _wildBuckets[i] = new WildBatchBucket();
                }
            }
        }
    }
}
