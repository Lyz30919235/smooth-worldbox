using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Parallelizes the 3-hop pointer chase (actor -> current_tile -> region -> island)
    /// and per-worker island bucketing in IslandsCalculator.recalcActors, then appends
    /// each bucket via AddRange on the main thread in exact vanilla iteration order.
    /// </summary>
    public static class SimZonesIslandsPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class WorkerIslandBuckets
        {
            public readonly Dictionary<TileIsland, List<Actor>> Map = new Dictionary<TileIsland, List<Actor>>(32);
            public readonly List<TileIsland> Islands = new List<TileIsland>(32);
            public readonly List<List<Actor>> Lists = new List<List<Actor>>(32);
            private TileIsland _lastIsland;
            private List<Actor> _lastList;

            public void Reset()
            {
                for (int i = 0; i < Lists.Count; i++)
                {
                    Lists[i].Clear();
                }
                Islands.Clear();
                Map.Clear();
                _lastIsland = null;
                _lastList = null;
            }

            public void Add(TileIsland isl, Actor actor)
            {
                if (ReferenceEquals(isl, _lastIsland) && _lastList != null)
                {
                    _lastList.Add(actor);
                    return;
                }

                if (!Map.TryGetValue(isl, out List<Actor> list))
                {
                    int idx = Islands.Count;
                    if (idx < Lists.Count)
                    {
                        list = Lists[idx];
                        list.Clear();
                    }
                    else
                    {
                        list = new List<Actor>(128);
                        Lists.Add(list);
                    }
                    Islands.Add(isl);
                    Map[isl] = list;
                }

                _lastIsland = isl;
                _lastList = list;
                list.Add(actor);
            }
        }

        private static WorkerIslandBuckets[] _workerBuckets = Array.Empty<WorkerIslandBuckets>();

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
            for (int i = 0; i < _workerBuckets.Length; i++)
            {
                _workerBuckets[i]?.Reset();
            }
        }

        private static void EnsureBuckets(int workers)
        {
            if (_workerBuckets.Length < workers)
            {
                int oldLen = _workerBuckets.Length;
                Array.Resize(ref _workerBuckets, workers);
                for (int i = oldLen; i < workers; i++)
                {
                    _workerBuckets[i] = new WorkerIslandBuckets();
                }
            }
        }

        private static bool RecalcActorsPrefix(IslandsCalculator __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSimZonesIslands,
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
                    SerialFallbacks++;
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                for (int i = 0; i < islands.Count; i++)
                {
                    islands[i].actors.Clear();
                }

                EnsureBuckets(workers);
                WorkerIslandBuckets[] buckets = _workerBuckets;
                ParallelOptions options = World.world.parallel_options;

                Parallel.For(0, workers, options, w =>
                {
                    WorkerIslandBuckets wb = buckets[w];
                    wb.Reset();

                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        if (actor.isAlive())
                        {
                            WorldTile tile = actor.current_tile;
                            MapRegion region = tile != null ? tile.region : null;
                            TileIsland isl = region != null ? region.island : null;
                            if (isl != null)
                            {
                                wb.Add(isl, actor);
                            }
                        }
                    }
                });

                // Pre-size island lists and append worker buckets in exact ascending worker order.
                for (int w = 0; w < workers; w++)
                {
                    WorkerIslandBuckets wb = buckets[w];
                    List<TileIsland> wIslands = wb.Islands;
                    int ic = wIslands.Count;
                    for (int i = 0; i < ic; i++)
                    {
                        List<Actor> src = wb.Lists[i];
                        if (src.Count > 0)
                        {
                            wIslands[i].actors.AddRange(src);
                        }
                    }
                    wb.Reset();
                }

                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                ParallelRuns++;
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
