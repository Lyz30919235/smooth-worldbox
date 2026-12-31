using NeoModLoader.api;
using SmoothWorldBox.Core;
using SmoothWorldBox.Diagnostics;
using SmoothWorldBox.Pilots;
using UnityEngine;

namespace SmoothWorldBox
{
    public class SmoothWorldBoxMod : BasicMod<SmoothWorldBoxMod>
    {
        private HarmonyGuard _harmonyGuard;
        private bool _patchesApplied;

        protected override void OnModLoad()
        {
            FeatureCircuitBreaker.Clear();
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyAdaptiveParallel,
                "Adaptive Parallel Scheduler",
                "自适应并行调度");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyChunkBatches,
                "Vanilla ChunkBatches Pilot",
                "原版 ChunkBatches 分批开关");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyRegionPathCache,
                "RegionPath Zero-Alloc Cache",
                "区域寻路零分配缓存");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMetaDirtyBuildings,
                "Parallel Meta Dirty Buildings",
                "元对象脏建筑并行重建");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMetaUnitsAndHouses,
                "Parallel Meta Units & Houses",
                "元对象单位/住房并行检查");

            ModSettings.LoadFrom(GetConfig());
            PerfCollector.Initialize();
            BenchmarkRunner.Initialize();
            DiagnosticWindow.Initialize();
            AutoBenchmarkRunner.Initialize(GetDeclaration()?.FolderPath);

            _harmonyGuard = new HarmonyGuard();
            LogInfo("SmoothWorldBox v0.2 initialized (waiting for PostInit conflict scan).");
        }

        public override void PostInit()
        {
            base.PostInit();
            if (_patchesApplied)
            {
                return;
            }

            _patchesApplied = true;
            ChunkBatchesPilot.CaptureDefaults();

            AdaptiveParallelScheduler.RegisterPatches(_harmonyGuard);
            RegionPathCacheOptimizer.RegisterPatches(_harmonyGuard);
            MetaDirtyBuildingsParallel.RegisterPatches(_harmonyGuard);
            MetaUnitsAndHousesParallel.RegisterPatches(_harmonyGuard);
            SyncPilotStates();

            FeatureRecord[] records = FeatureCircuitBreaker.GetSnapshot();
            for (int i = 0; i < records.Length; i++)
            {
                FeatureRecord r = records[i];
                LogInfo($"Feature [{r.Key}]: {r.Status} (patches={r.AppliedPatchCount})");
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F10))
            {
                DiagnosticWindow.Toggle();
            }

            SyncPilotStates();
            PerfCollector.OnUpdate();
            BenchmarkRunner.OnUpdate();
            AutoBenchmarkRunner.OnUpdate();
        }

        private void OnGUI()
        {
            DiagnosticWindow.OnGUI();
        }

        private void OnDestroy()
        {
            AutoBenchmarkRunner.Shutdown();
            BenchmarkRunner.Cancel();
            ChunkBatchesPilot.RestoreDefaults();
            MetaDirtyBuildingsParallel.ClearScratch();
            MetaUnitsAndHousesParallel.ClearScratch();
            PerfCollector.Shutdown();
            _harmonyGuard?.UnpatchAll();
        }

        private static void SyncPilotStates()
        {
            AdaptiveParallelScheduler.SyncMaxDegreeOfParallelism();
            ChunkBatchesPilot.Sync();

            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyAdaptiveParallel,
                ModSettings.EffectiveAdaptiveParallel ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyChunkBatches,
                ModSettings.EffectiveChunkBatches ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyRegionPathCache,
                ModSettings.EffectiveRegionPathCache ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaDirtyBuildings,
                ModSettings.EffectiveMetaDirtyBuildings ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaUnitsAndHouses,
                ModSettings.EffectiveMetaUnitsAndHouses ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
        }
    }
}
