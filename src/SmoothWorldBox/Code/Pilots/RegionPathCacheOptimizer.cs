using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using SmoothWorldBox.Core;
using SmoothWorldBox.Diagnostics;

namespace SmoothWorldBox.Pilots
{
    public static class RegionPathCacheOptimizer
    {
        private sealed class FastRegionPathCache
        {
            public readonly Dictionary<long, List<MapRegion>> Map = new Dictionary<long, List<MapRegion>>(1024);
            public readonly Queue<long> Order = new Queue<long>(1024);

            public bool TryGet(long key, out List<MapRegion> path)
            {
                return Map.TryGetValue(key, out path);
            }

            public void Put(long key, List<MapRegion> path, int capacity)
            {
                if (Map.ContainsKey(key))
                {
                    Map[key] = path;
                    return;
                }

                while (Map.Count >= capacity && Order.Count > 0)
                {
                    long oldest = Order.Dequeue();
                    if (Map.Remove(oldest))
                    {
                        Interlocked.Increment(ref PerfCollector.RegionCacheEvictions);
                    }
                }

                Map[key] = path;
                Order.Enqueue(key);
            }

            public void Clear()
            {
                Map.Clear();
                Order.Clear();
            }
        }

        private static readonly ConditionalWeakTable<RegionPathFinder, FastRegionPathCache> Caches =
            new ConditionalWeakTable<RegionPathFinder, FastRegionPathCache>();

        public static void RegisterPatches(HarmonyGuard guard)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo getGlobalPath = typeof(RegionPathFinder).GetMethod(
                "getGlobalPath",
                flags,
                null,
                new[] { typeof(WorldTile), typeof(WorldTile), typeof(bool) },
                null);
            MethodInfo clearCache = typeof(RegionPathFinder).GetMethod(
                "clearCache",
                flags,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo startWave = typeof(RegionPathFinder).GetMethod(
                "startWave",
                flags,
                null,
                new[] { typeof(MapRegion) },
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyRegionPathCache,
                Targets = new MethodBase[] { getGlobalPath, clearCache },
                Companions = new MethodBase[] { startWave },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = getGlobalPath,
                        Prefix = new HarmonyMethod(typeof(RegionPathCacheOptimizer), nameof(Prefix_GetGlobalPath))
                    },
                    new PatchSpec
                    {
                        Target = clearCache,
                        Prefix = new HarmonyMethod(typeof(RegionPathCacheOptimizer), nameof(Prefix_ClearCache))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableRegionPathCache
            });
        }

        private static void Prefix_ClearCache(RegionPathFinder __instance)
        {
            try
            {
                if (__instance != null && Caches.TryGetValue(__instance, out FastRegionPathCache cache))
                {
                    cache.Clear();
                }
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyRegionPathCache, ex);
            }
        }

        private static bool Prefix_GetGlobalPath(
            RegionPathFinder __instance,
            WorldTile pFrom,
            WorldTile pTarget,
            bool pBoat,
            ref PathFinderResult __result,
            bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotRegionPathCache,
                    ModSettings.EffectiveRegionPathCache))
            {
                return true;
            }

            try
            {
                __instance.last_globalPath = null;
                if (pFrom == pTarget)
                {
                    __result = PathFinderResult.SamePlace;
                    return false;
                }
                if (pFrom.region == pTarget.region && pFrom.region.tiles.Count == 256)
                {
                    __result = PathFinderResult.SamePlace;
                    return false;
                }
                if (pFrom.region == pTarget.region)
                {
                    __result = PathFinderResult.PathFound;
                    return false;
                }
                if (pFrom.region.island != pTarget.region.island)
                {
                    __result = PathFinderResult.DifferentIslands;
                    return false;
                }

                __instance.tileStart = pFrom;
                __instance.tileTarget = pTarget;

                bool useCache = DebugConfig.isOn(DebugOption.UseCacheForRegionPath);
                long key = ((long)pFrom.region.id << 32) | (uint)pTarget.region.id;
                FastRegionPathCache cache = Caches.GetOrCreateValue(__instance);

                if (useCache && cache.TryGet(key, out List<MapRegion> cached))
                {
                    __instance.last_globalPath = cached;
                    Interlocked.Increment(ref PerfCollector.RegionCacheHits);
                    __result = PathFinderResult.PathFound;
                    return false;
                }

                Interlocked.Increment(ref PerfCollector.RegionCacheMisses);
                List<MapRegion> computed = new List<MapRegion>();
                __instance.last_globalPath = computed;
                __instance.startWave(pTarget.region);
                if (useCache)
                {
                    cache.Put(key, computed, ModSettings.RegionPathCacheCapacity);
                }

                __result = PathFinderResult.PathFound;
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyRegionPathCache, ex);
                return true;
            }
        }
    }
}
