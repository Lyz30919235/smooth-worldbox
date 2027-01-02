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
        private const int MinWildParallelBuildings = 1024;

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

        private static readonly HashSet<City> DirtyCities = new HashSet<City>();
        private static readonly List<City> DirtyCitiesScratch = new List<City>(32);
        private static bool _cityFullDirty = true;

        public static long CityIncrementalRuns;
        public static long CityIncrementalCitiesProcessed;
        public static long CityFullFallbackRuns;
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

            MethodInfo citySetDirty = typeof(CityManager).GetMethod("setDirtyBuildings", flags, null, new[] { typeof(City) }, null);
            MethodInfo zoneSetCity = typeof(TileZone).GetMethod("setCity", flags, null, new[] { typeof(City) }, null);
            MethodInfo citySetKingdom = typeof(City).GetMethod("setKingdom", flags, null, new[] { typeof(Kingdom), typeof(bool) }, null);
            MethodInfo buildingSetState = typeof(Building).GetMethod("setState", flags, null, new[] { typeof(BuildingState) }, null);
            MethodInfo buildingSetAnimState = typeof(Building).GetMethod("setAnimationState", flags, null, new[] { typeof(BuildingAnimationState) }, null);
            MethodInfo buildingKill = typeof(Building).GetMethod("kill", flags, null, Type.EmptyTypes, null);
            MethodInfo buildingAddBook = typeof(Building).GetMethod("addBook", flags, null, new[] { typeof(Book) }, null);
            MethodInfo cityAddObject = typeof(CityManager).GetMethod("addObject", flags, null, new[] { typeof(City) }, null);
            MethodInfo cityRemoveObject = typeof(CityManager).GetMethod("removeObject", flags, null, new[] { typeof(City) }, null);
            MethodInfo cityLoadCities = typeof(CityManager).GetMethod("loadCities", flags, null, new[] { typeof(SavedMap) }, null);
            MethodInfo cityClear = typeof(CityManager).GetMethod("clear", hierarchyFlags, null, Type.EmptyTypes, null);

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

            List<MethodBase> targets = new List<MethodBase>
            {
                cityUpdate,
                wildUpdate,
                citySetDirty,
                zoneSetCity,
                citySetKingdom,
                buildingSetState,
                buildingSetAnimState,
                buildingKill,
                buildingAddBook,
                cityAddObject,
                cityRemoveObject,
                cityLoadCities
            };
            List<PatchSpec> specs = new List<PatchSpec>
            {
                new PatchSpec { Target = cityUpdate, Prefix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CityUpdateDirtyBuildingsPrefix)) },
                new PatchSpec { Target = wildUpdate, Prefix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(WildUpdateDirtyBuildingsPrefix)) },
                new PatchSpec { Target = citySetDirty, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CitySetDirtyPostfix)) },
                new PatchSpec { Target = zoneSetCity, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(ZoneSetCityPostfix)) },
                new PatchSpec { Target = citySetKingdom, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CitySetKingdomPostfix)) },
                new PatchSpec { Target = buildingSetState, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(BuildingDirtyPostfix)) },
                new PatchSpec { Target = buildingSetAnimState, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(BuildingDirtyPostfix)) },
                new PatchSpec { Target = buildingKill, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(BuildingDirtyPostfix)) },
                new PatchSpec { Target = buildingAddBook, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(BuildingDirtyPostfix)) },
                new PatchSpec { Target = cityAddObject, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CityFullDirtyPostfix)) },
                new PatchSpec { Target = cityRemoveObject, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CityFullDirtyPostfix)) },
                new PatchSpec { Target = cityLoadCities, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CityFullDirtyPostfix)) }
            };
            if (cityClear != null && cityClear.DeclaringType == typeof(CityManager))
            {
                targets.Add(cityClear);
                specs.Add(new PatchSpec { Target = cityClear, Postfix = new HarmonyMethod(typeof(MetaDirtyBuildingsParallel), nameof(CityFullDirtyPostfix)) });
            }

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMetaDirtyBuildings,
                Targets = targets.ToArray(),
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
                Specs = specs.ToArray(),
                IsUserEnabled = () => ModSettings.EnableMetaDirtyBuildings,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            _cityFullDirty = true;
            DirtyCities.Clear();
            DirtyCitiesScratch.Clear();
            for (int i = 0; i < _deferredPerCity.Length; i++)
            {
                _deferredPerCity[i]?.Clear();
            }
            for (int i = 0; i < _wildBuckets.Length; i++)
            {
                _wildBuckets[i]?.ClearReferences();
            }
        }

        internal static void MarkFullDirtyForTest()
        {
            _cityFullDirty = true;
            DirtyCities.Clear();
        }

        internal static void MarkCityDirtyForTest(City city)
        {
            if (city == null) _cityFullDirty = true;
            else DirtyCities.Add(city);
        }

        internal static void ResetDirtyTrackingAfterFullSync()
        {
            _cityFullDirty = false;
            DirtyCities.Clear();
        }

        private static void CitySetDirtyPostfix(City pCity)
        {
            if (pCity == null)
            {
                _cityFullDirty = true;
            }
            else
            {
                DirtyCities.Add(pCity);
            }
        }

        private static void ZoneSetCityPostfix(City pCity)
        {
            if (pCity != null)
            {
                DirtyCities.Add(pCity);
            }
        }

        private static void CitySetKingdomPostfix(City __instance)
        {
            if (__instance != null)
            {
                DirtyCities.Add(__instance);
            }
        }

        private static void CityFullDirtyPostfix()
        {
            _cityFullDirty = true;
        }

        private static void BuildingDirtyPostfix(Building __instance)
        {
            if (__instance == null || __instance.asset == null || !__instance.asset.city_building)
            {
                return;
            }

            City c = __instance.city;
            if (c != null)
            {
                DirtyCities.Add(c);
            }

            TileZone z = __instance.current_tile?.zone;
            if (z?.city != null)
            {
                DirtyCities.Add(z.city);
            }

            List<TileZone> zones = __instance.zones;
            if (zones != null)
            {
                int zc = zones.Count;
                for (int i = 0; i < zc; i++)
                {
                    City zCity = zones[i]?.city;
                    if (zCity != null)
                    {
                        DirtyCities.Add(zCity);
                    }
                }
            }
        }

        private static void RebuildSingleCitySerial(City city, ref long fixes)
        {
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
                            item.setKingdomCiv(kingdom);
                            fixes++;
                        }
                        city.listBuilding(item);
                    }
                }
            }
        }

        private static void RebuildCitiesParallel(List<City> targetCities, ref long fixes)
        {
            int count = targetCities.Count;
            EnsureDeferredBuffers(count);
            List<DeferredKingdomCiv>[] deferredArr = _deferredPerCity;

            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                City city = targetCities[i];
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

            for (int i = 0; i < count; i++)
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
        }

        private static bool CityUpdateDirtyBuildingsPrefix(CityManager __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaDirtyBuildings, ModSettings.EffectiveMetaDirtyBuildings))
            {
                // Ensure the first rebuild after re-enabling performs a clean full sync.
                _cityFullDirty = true;
                DirtyCities.Clear();
                return true;
            }

            if (__instance == null || World.world == null || World.world.parallel_options == null)
            {
                _cityFullDirty = true;
                DirtyCities.Clear();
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
                long t0 = Stopwatch.GetTimestamp();
                long fixes = 0;

                // Incremental dirty-city path when fewer than half of all cities are dirty.
                if (!_cityFullDirty && DirtyCities.Count > 0 && DirtyCities.Count * 2 < cityCount)
                {
                    DirtyCitiesScratch.Clear();
                    foreach (City c in DirtyCities)
                    {
                        if (c != null && c.isAlive())
                        {
                            DirtyCitiesScratch.Add(c);
                        }
                    }
                    DirtyCities.Clear();

                    int dirtyCount = DirtyCitiesScratch.Count;
                    if (dirtyCount > 0)
                    {
                        if (dirtyCount < ModSettings.MinParallelCities)
                        {
                            for (int i = 0; i < dirtyCount; i++)
                            {
                                RebuildSingleCitySerial(DirtyCitiesScratch[i], ref fixes);
                            }
                        }
                        else
                        {
                            RebuildCitiesParallel(DirtyCitiesScratch, ref fixes);
                        }
                        DirtyCitiesScratch.Clear();

                        LastCityWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                        Interlocked.Increment(ref CityIncrementalRuns);
                        Interlocked.Add(ref CityIncrementalCitiesProcessed, dirtyCount);
                        if (fixes > 0)
                        {
                            Interlocked.Add(ref CityDeferredKingdomFixes, fixes);
                        }
                        return false;
                    }
                    // Rare case where all marked cities died before check; fall back to full rebuild.
                }

                _cityFullDirty = false;
                DirtyCities.Clear();
                Interlocked.Increment(ref CityFullFallbackRuns);

                if (cityCount < ModSettings.MinParallelCities)
                {
                    Interlocked.Increment(ref CitySerialFallbacks);
                    return true;
                }

                RebuildCitiesParallel(cities, ref fixes);

                LastCityWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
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

            if (!FeatureCircuitBreaker.IsRunnableFast(FeatureCircuitBreaker.SlotMetaDirtyBuildings, ModSettings.EffectiveMetaDirtyBuildings))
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
                if (totalBuildings < MinWildParallelBuildings)
                {
                    Interlocked.Increment(ref WildSerialFallbacks);
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();

                __instance.clearAllBuildingLists();

                int maxDegree = World.world.parallel_options.MaxDegreeOfParallelism;
                int cores = maxDegree > 0 ? Math.Min(maxDegree, Environment.ProcessorCount) : Environment.ProcessorCount;
                int workers = Math.Max(1, Math.Min(Math.Min(cores, 8), totalBuildings / MinWildParallelBuildings));
                if (workers <= 1)
                {
                    workers = 2;
                }

                EnsureWildBuckets(workers);
                WildBatchBucket[] buckets = _wildBuckets;

                Parallel.For(0, workers, World.world.parallel_options, w =>
                {
                    int beg = (int)((long)w * totalBuildings / workers);
                    int end = (int)((long)(w + 1) * totalBuildings / workers);

                    WildBatchBucket bucket = buckets[w];
                    bucket.Reset();

                    Kingdom lastKingdom = null;
                    List<Building> lastList = null;

                    for (int i = beg; i < end; i++)
                    {
                        Building b = buildingsList[i];
                        if (b == null || !b._alive)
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

                for (int w = 0; w < workers; w++)
                {
                    WildBatchBucket bucket = buckets[w];
                    int active = bucket.ActiveCount;
                    for (int kIdx = 0; kIdx < active; kIdx++)
                    {
                        List<Building> src = bucket.Lists[kIdx];
                        int addCount = src.Count;
                        if (addCount > 0)
                        {
                            List<Building> dest = bucket.Kingdoms[kIdx].buildings;
                            int needed = dest.Count + addCount;
                            if (dest.Capacity < needed)
                            {
                                dest.Capacity = Math.Max(needed, dest.Capacity * 2);
                            }
                            dest.AddRange(src);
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

        private static void EnsureWildBuckets(int workerCount)
        {
            if (_wildBuckets.Length < workerCount)
            {
                int oldLen = _wildBuckets.Length;
                int newLen = Math.Max(workerCount, Math.Max(8, oldLen * 2));
                Array.Resize(ref _wildBuckets, newLen);
                for (int i = oldLen; i < newLen; i++)
                {
                    _wildBuckets[i] = new WildBatchBucket();
                }
            }
        }
    }
}
