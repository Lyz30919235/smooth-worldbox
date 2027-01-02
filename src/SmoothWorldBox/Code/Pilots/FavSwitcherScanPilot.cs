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
    /// <summary>
    /// Accelerates FavoriteItemSpriteSwitcher.hasAny() and FavoriteUnitSpriteSwitcher.hasAny()
    /// called every active frame from MapBox.checkAnyMetaAddedRemoved() -> SpriteSwitcher.checkAllStates().
    /// Phase 0 profiling showed FavoriteItemSpriteSwitcher.hasAny() accounts for ~80% of
    /// check_anything_changed (0.436 ms/f) when 0 items are favorited across 8,500+ items.
    /// Zero hooks on switchFavorite() so third-party direct data.favorite mutations stay 100% compatible.
    /// </summary>
    public static class FavSwitcherScanPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static long ItemParallelRuns;
        public static long ItemSerialRuns;
        public static long UnitParallelRuns;
        public static long UnitSerialRuns;
        public static double LastItemWallMs;
        public static double LastUnitWallMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo targetItem = typeof(FavoriteItemSpriteSwitcher).GetMethod(
                "hasAny",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo targetUnit = typeof(FavoriteUnitSpriteSwitcher).GetMethod(
                "hasAny",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionCheckAll = typeof(SpriteSwitcher).GetMethod(
                "checkAllStates",
                AllStatic,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionCheckState = typeof(SpriteSwitcher).GetMethod(
                "checkState",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionItemIsFav = typeof(CoreSystemObject<ItemData>).GetMethod(
                "isFavorite",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionActorIsFav = typeof(Actor).GetMethod(
                "isFavorite",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            HarmonyMethod itemPrefix = new HarmonyMethod(typeof(FavSwitcherScanPilot), nameof(FavoriteItemHasAnyPrefix));
            HarmonyMethod unitPrefix = new HarmonyMethod(typeof(FavSwitcherScanPilot), nameof(FavoriteUnitHasAnyPrefix));

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyFavSwitcherScan,
                Targets = new MethodBase[] { targetItem, targetUnit },
                Companions = new MethodBase[]
                {
                    companionCheckAll,
                    companionCheckState,
                    companionItemIsFav,
                    companionActorIsFav
                },
                Specs = new[]
                {
                    new PatchSpec { Target = targetItem, Prefix = itemPrefix },
                    new PatchSpec { Target = targetUnit, Prefix = unitPrefix }
                },
                IsUserEnabled = () => ModSettings.EnableFavSwitcherScan
            });
        }

        private static bool FavoriteItemHasAnyPrefix(ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotFavSwitcherScan,
                    ModSettings.EffectiveFavSwitcherScan))
            {
                return true;
            }

            try
            {
                ItemManager itemManager = World.world?.items;
                if (itemManager == null)
                {
                    return true;
                }

                itemManager.checkLists();
                List<Item> list = itemManager.list;
                if (list == null)
                {
                    return true;
                }

                int count = list.Count;
                if (count == 0)
                {
                    __result = false;
                    return false;
                }

                long t0 = Stopwatch.GetTimestamp();
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelFavScan || workers <= 1)
                {
                    bool found = false;
                    for (int i = 0; i < count; i++)
                    {
                        Item item = list[i];
                        if (item != null && item.isFavorite())
                        {
                            found = true;
                            break;
                        }
                    }
                    __result = found;
                    LastItemWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref ItemSerialRuns);
                    return false;
                }

                volatile_bool_holder foundHolder = default;
                ParallelOptions options = World.world.parallel_options;
                Parallel.For(0, workers, options, w =>
                {
                    if (Volatile.Read(ref foundHolder.Value) != 0)
                    {
                        return;
                    }
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        if ((i & 63) == 0 && Volatile.Read(ref foundHolder.Value) != 0)
                        {
                            return;
                        }
                        Item item = list[i];
                        if (item != null && item.isFavorite())
                        {
                            Volatile.Write(ref foundHolder.Value, 1);
                            return;
                        }
                    }
                });

                __result = Volatile.Read(ref foundHolder.Value) != 0;
                LastItemWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ItemParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyFavSwitcherScan, ex);
                return true;
            }
        }

        private static bool FavoriteUnitHasAnyPrefix(ref bool __result, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotFavSwitcherScan,
                    ModSettings.EffectiveFavSwitcherScan))
            {
                return true;
            }

            try
            {
                ActorManager unitManager = World.world?.units;
                if (unitManager == null)
                {
                    return true;
                }

                int count = unitManager.Count;
                if (count == 0)
                {
                    __result = false;
                    return false;
                }

                unitManager.prepareArray();
                Actor[] arr = unitManager.getSimpleArray();
                if (arr == null || arr.Length < count)
                {
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelFavScan || workers <= 1)
                {
                    bool found = false;
                    for (int i = 0; i < count; i++)
                    {
                        Actor actor = arr[i];
                        if (actor != null && actor.isFavorite())
                        {
                            found = true;
                            break;
                        }
                    }
                    __result = found;
                    LastUnitWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref UnitSerialRuns);
                    return false;
                }

                // Fast check first 256 elements serially so worlds with favorites hit immediately
                // without spawning a parallel task.
                int probeLimit = Math.Min(count, 256);
                for (int i = 0; i < probeLimit; i++)
                {
                    Actor actor = arr[i];
                    if (actor != null && actor.isFavorite())
                    {
                        __result = true;
                        LastUnitWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                        Interlocked.Increment(ref UnitSerialRuns);
                        return false;
                    }
                }

                int remaining = count - probeLimit;
                int remWorkers = ResolveWorkerCount(remaining);
                if (remaining < ModSettings.MinParallelFavScan || remWorkers <= 1)
                {
                    bool found = false;
                    for (int i = probeLimit; i < count; i++)
                    {
                        Actor actor = arr[i];
                        if (actor != null && actor.isFavorite())
                        {
                            found = true;
                            break;
                        }
                    }
                    __result = found;
                    LastUnitWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref UnitSerialRuns);
                    return false;
                }

                volatile_bool_holder foundHolder = default;
                ParallelOptions options = World.world.parallel_options;
                Parallel.For(0, remWorkers, options, w =>
                {
                    if (Volatile.Read(ref foundHolder.Value) != 0)
                    {
                        return;
                    }
                    int start = probeLimit + (int)((long)w * remaining / remWorkers);
                    int end = probeLimit + (int)((long)(w + 1) * remaining / remWorkers);
                    for (int i = start; i < end; i++)
                    {
                        if ((i & 63) == 0 && Volatile.Read(ref foundHolder.Value) != 0)
                        {
                            return;
                        }
                        Actor actor = arr[i];
                        if (actor != null && actor.isFavorite())
                        {
                            Volatile.Write(ref foundHolder.Value, 1);
                            return;
                        }
                    }
                });

                __result = Volatile.Read(ref foundHolder.Value) != 0;
                LastUnitWallMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref UnitParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyFavSwitcherScan, ex);
                return true;
            }
        }

        private struct volatile_bool_holder
        {
            public int Value;
        }

        private static int ResolveWorkerCount(int count)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, count / 512);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
