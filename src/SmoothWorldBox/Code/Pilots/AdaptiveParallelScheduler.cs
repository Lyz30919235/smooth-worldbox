using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using SmoothWorldBox.Diagnostics;

namespace SmoothWorldBox.Pilots
{
    public static class AdaptiveParallelScheduler
    {
        private static int _lastAppliedMaxDegree = int.MinValue;
        public static long PrepareFastCalls;

        public static void SyncMaxDegreeOfParallelism()
        {
            if (World.world?.parallel_options == null)
            {
                return;
            }

            try
            {
                bool useCustom = FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotAdaptiveParallel,
                    ModSettings.EffectiveAdaptiveParallel);
                int desired = -1;
                if (useCustom && ModSettings.MaxParallelThreads > 0)
                {
                    desired = ModSettings.ClampInt(ModSettings.MaxParallelThreads, 1, Math.Max(1, Environment.ProcessorCount));
                }

                if (_lastAppliedMaxDegree != desired)
                {
                    World.world.parallel_options.MaxDegreeOfParallelism = desired;
                    _lastAppliedMaxDegree = desired;
                }
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyAdaptiveParallel, ex);
            }
        }

        public static void RegisterPatches(HarmonyGuard guard)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo actorsMethod = typeof(JobManagerBase<BatchActors, Actor>)
                .GetMethod("updateBaseJobsParallel", flags, null, new[] { typeof(float) }, null);
            MethodInfo buildingsMethod = typeof(JobManagerBase<BatchBuildings, Building>)
                .GetMethod("updateBaseJobsParallel", flags, null, new[] { typeof(float) }, null);

            MethodInfo actorsPrepare = typeof(Batch<Actor>).GetMethod("prepare", flags, null, Type.EmptyTypes, null);
            MethodInfo buildingsPrepare = typeof(Batch<Building>).GetMethod("prepare", flags, null, Type.EmptyTypes, null);

            HarmonyMethod prefix = new HarmonyMethod(typeof(AdaptiveParallelScheduler), nameof(Prefix_UpdateBaseJobsParallel));
            HarmonyMethod preparePrefix = new HarmonyMethod(typeof(AdaptiveParallelScheduler), nameof(Prefix_BatchPrepare));

            bool sharedUpdate = false;
            if (actorsMethod != null && buildingsMethod != null)
            {
                try
                {
                    sharedUpdate = actorsMethod.MethodHandle.GetFunctionPointer() == buildingsMethod.MethodHandle.GetFunctionPointer();
                }
                catch
                {
                    sharedUpdate = false;
                }
            }

            bool sharedPrepare = false;
            if (actorsPrepare != null && buildingsPrepare != null)
            {
                try
                {
                    sharedPrepare = actorsPrepare.MethodHandle.GetFunctionPointer() == buildingsPrepare.MethodHandle.GetFunctionPointer();
                }
                catch
                {
                    sharedPrepare = false;
                }
            }

            List<MethodBase> targets = new List<MethodBase>(4);
            List<PatchSpec> specs = new List<PatchSpec>(4);

            if (actorsMethod != null)
            {
                targets.Add(actorsMethod);
                specs.Add(new PatchSpec { Target = actorsMethod, Prefix = prefix });
            }
            if (!sharedUpdate && buildingsMethod != null)
            {
                targets.Add(buildingsMethod);
                specs.Add(new PatchSpec { Target = buildingsMethod, Prefix = prefix });
            }
            else if (sharedUpdate)
            {
                SmoothWorldBoxMod.LogInfo("[AdaptiveParallel] Mono generic sharing detected; patching shared updateBaseJobsParallel once.");
            }

            if (actorsPrepare != null)
            {
                targets.Add(actorsPrepare);
                specs.Add(new PatchSpec { Target = actorsPrepare, Prefix = preparePrefix });
            }
            if (!sharedPrepare && buildingsPrepare != null)
            {
                targets.Add(buildingsPrepare);
                specs.Add(new PatchSpec { Target = buildingsPrepare, Prefix = preparePrefix });
            }
            else if (sharedPrepare)
            {
                SmoothWorldBoxMod.LogInfo("[AdaptiveParallel] Mono generic sharing detected; patching shared Batch<T>.prepare once.");
            }

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyAdaptiveParallel,
                Targets = targets.ToArray(),
                Specs = specs.ToArray(),
                IsUserEnabled = () => ModSettings.EnableAdaptiveParallel
            });
        }

        private static bool Prefix_BatchPrepare(object __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotAdaptiveParallel,
                    ModSettings.EffectiveAdaptiveParallel))
            {
                return true;
            }

            try
            {
                // Skip redundant checkSimpleListDirty() in Batch<T>.prepare():
                // batch jobs read getFastSimpleArray(), and getSimpleList() syncs lazily when called.
                // MUST keep calling checkAddRemove() for DiplomacyOverhaul SimZones.cs compatibility.
                if (__instance is Batch<Actor> ba)
                {
                    List<ObjectContainer<Actor>> containers = ba.containers;
                    int c = containers.Count;
                    for (int i = 0; i < c; i++)
                    {
                        containers[i].checkAddRemove();
                    }
                    return false;
                }

                if (__instance is Batch<Building> bb)
                {
                    List<ObjectContainer<Building>> containers = bb.containers;
                    int c = containers.Count;
                    for (int i = 0; i < c; i++)
                    {
                        containers[i].checkAddRemove();
                    }
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyAdaptiveParallel, ex);
                return true;
            }
        }

        private static bool Prefix_UpdateBaseJobsParallel(object __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (FeatureCircuitBreaker.IsDegradedOrTrippedFast(FeatureCircuitBreaker.SlotAdaptiveParallel))
            {
                return true;
            }

            try
            {
                if (__instance is JobManagerBase<BatchActors, Actor> actorManager)
                {
                    RunManaged(actorManager, pElapsed);
                    return false;
                }

                if (__instance is JobManagerBase<BatchBuildings, Building> buildingManager)
                {
                    RunManaged(buildingManager, pElapsed);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyAdaptiveParallel, ex);
                return true;
            }
        }

        private static void RunManaged<TBatch, T>(JobManagerBase<TBatch, T> manager, float pElapsed)
            where TBatch : Batch<T>, new()
        {
            List<TBatch> activeBatches = manager._batches_active;
            int batchCount = activeBatches.Count;
            string benchId = manager.benchmark_id;

            manager.clearParallelResults();
            Bench.bench("update_jobs_parallel", benchId);

            bool adaptiveActive = FeatureCircuitBreaker.IsRunnableFast(
                FeatureCircuitBreaker.SlotAdaptiveParallel,
                ModSettings.EffectiveAdaptiveParallel);
            bool shouldRunParallel = Config.parallel_jobs_updater
                && (!adaptiveActive || batchCount >= ModSettings.MinParallelBatches);

            long t0 = Stopwatch.GetTimestamp();
            if (shouldRunParallel)
            {
                Parallel.ForEach(activeBatches, World.world.parallel_options, delegate(TBatch pBatch)
                {
                    pBatch.updateJobsParallel(pElapsed);
                });
            }
            else
            {
                for (int i = 0; i < batchCount; i++)
                {
                    activeBatches[i].updateJobsParallel(pElapsed);
                }
            }
            long t1 = Stopwatch.GetTimestamp();
            Bench.benchEnd("update_jobs_parallel", benchId, pSaveCounter: false, 0L);

            long t2 = Stopwatch.GetTimestamp();
            manager.applyParallelResults();
            long t3 = Stopwatch.GetTimestamp();

            double tickToMs = 1000.0 / Stopwatch.Frequency;
            PerfCollector.RecordJobManagerTelemetry(
                benchId,
                (t1 - t0) * tickToMs,
                (t3 - t2) * tickToMs,
                batchCount,
                shouldRunParallel);
        }
    }
}
