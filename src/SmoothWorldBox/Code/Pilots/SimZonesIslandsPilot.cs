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
    /// Parallelizes the 3-hop pointer chase (actor -> current_tile -> region -> island)
    /// in IslandsCalculator.recalcActors, then appends actors to island.actors on the main thread
    /// in exact vanilla iteration order.
    /// </summary>
    public static class SimZonesIslandsPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static TileIsland[] _resolvedIslands = Array.Empty<TileIsland>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(IslandsCalculator).GetMethod(
                "recalcActors",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionIsAlive = typeof(Actor).GetMethod(
                "isAlive",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeySimZonesIslands,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[] { companionIsAlive },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(SimZonesIslandsPilot), nameof(RecalcActorsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableSimZonesIslands,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            if (_resolvedIslands != null && _resolvedIslands.Length > 0)
            {
                Array.Clear(_resolvedIslands, 0, _resolvedIslands.Length);
            }
        }

        private static bool RecalcActorsPrefix(IslandsCalculator __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeySimZonesIslands,
                    ModSettings.EffectiveSimZonesIslands))
            {
                return true;
            }

            try
            {
                List<Actor> simpleList = World.world?.units?.getSimpleList();
                ListPool<TileIsland> islands = __instance.islands;
                if (simpleList == null || islands == null)
                {
                    return true;
                }

                int count = simpleList.Count;
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelSimUnits || workers <= 1)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                for (int i = 0; i < islands.Count; i++)
                {
                    islands[i].actors.Clear();
                }

                if (_resolvedIslands.Length < count)
                {
                    _resolvedIslands = new TileIsland[Math.Max(count, _resolvedIslands.Length * 2)];
                }

                TileIsland[] resolved = _resolvedIslands;
                ParallelOptions options = World.world.parallel_options;

                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        TileIsland isl = null;
                        if (actor.isAlive())
                        {
                            WorldTile tile = actor.current_tile;
                            MapRegion region = tile != null ? tile.region : null;
                            isl = region != null ? region.island : null;
                        }
                        resolved[i] = isl;
                    }
                });

                for (int i = 0; i < count; i++)
                {
                    TileIsland isl = resolved[i];
                    if (isl != null)
                    {
                        isl.actors.Add(simpleList[i]);
                        resolved[i] = null;
                    }
                }

                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySimZonesIslands, ex);
                return true;
            }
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
