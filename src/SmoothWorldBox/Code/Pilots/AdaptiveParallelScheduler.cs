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

        public static void SyncMaxDegreeOfParallelism()
        {
            if (World.world?.parallel_options == null)
            {
                return;
            }

            try
            {
                bool useCustom = FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeyAdaptiveParallel,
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

            HarmonyMethod prefix = new HarmonyMethod(typeof(AdaptiveParallelScheduler), nameof(Prefix_UpdateBaseJobsParallel));

            bool sharedStub = false;
            if (actorsMethod != null && buildingsMethod != null)
            {
                try
                {
                    sharedStub = actorsMethod.MethodHandle.GetFunctionPointer() == buildingsMethod.MethodHandle.GetFunctionPointer();
                }
                catch
                {
                    sharedStub = false;
                }
            }

            if (sharedStub)
            {
                SmoothWorldBoxMod.LogInfo("[AdaptiveParallel] Mono generic sharing detected; patching shared updateBaseJobsParallel once.");
                guard.RegisterFeaturePlan(new FeaturePatchPlan
                {
                    FeatureKey = FeatureCircuitBreaker.KeyAdaptiveParallel,
                    Targets = new MethodBase[] { actorsMethod },
                    Specs = new[] { new PatchSpec { Target = actorsMethod, Prefix = prefix } },
                    IsUserEnabled = () => ModSettings.EnableAdaptiveParallel
                });
            }
            else
            {
                guard.RegisterFeaturePlan(new FeaturePatchPlan
                {
                    FeatureKey = FeatureCircuitBreaker.KeyAdaptiveParallel,
                    Targets = new MethodBase[] { actorsMethod, buildingsMethod },
                    Specs = new[]
                    {
                        new PatchSpec { Target = actorsMethod, Prefix = prefix },
                        new PatchSpec { Target = buildingsMethod, Prefix = prefix }
                    },
                    IsUserEnabled = () => ModSettings.EnableAdaptiveParallel
                });
            }
        }

        private static bool Prefix_UpdateBaseJobsParallel(object __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (FeatureCircuitBreaker.IsDegradedOrTripped(FeatureCircuitBreaker.KeyAdaptiveParallel))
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

            bool adaptiveActive = FeatureCircuitBreaker.IsRunnable(
                FeatureCircuitBreaker.KeyAdaptiveParallel,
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
