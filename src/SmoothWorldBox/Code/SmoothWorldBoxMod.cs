using NeoModLoader.api;
using SmoothWorldBox.Core;
using SmoothWorldBox.Diagnostics;
using SmoothWorldBox.Pilots;
using SmoothWorldBox.UI;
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
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeySimZonesBuildings,
                "SimZones Dirty-Chunk Buildings",
                "空间索引脏区块建筑重建");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeySimZonesUnits,
                "SimZones Partitioned Parallel Units",
                "空间索引单位分区并行重建");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeySimZonesClear,
                "SimZones Parallel Tile & Chunk Clear",
                "空间索引格子/区块并行清理");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeySimZonesIslands,
                "SimZones Parallel Island Actors",
                "空间索引岛屿单位并行重算");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMapEdgesRedraw,
                "Map Edges Redraw (Skip Empty + Parallel)",
                "小地图边缘重绘加速（跳过空上传+并行）");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMapUnitLayer,
                "Minimap Unit Layer Parallel",
                "小地图单位层像素并行计算");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyQsFamilyIcons,
                "QuantumSprite Family Icons Parallel Filter",
                "家族物种图标并行预筛");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyQsFavoriteItems,
                "QuantumSprite Favorite Items Parallel Filter",
                "收藏物品图标并行预筛");

            string folderPath = GetDeclaration()?.FolderPath;
            ModSettings.LoadFrom(GetConfig());
            GuideLauncher.Initialize(folderPath);
            PerfCollector.Initialize();
            BenchmarkRunner.Initialize();
            DiagnosticWindow.Initialize();
            AutoBenchmarkRunner.Initialize(folderPath);

            _harmonyGuard = new HarmonyGuard();
            LogInfo("SmoothWorldBox v0.4 initialized (waiting for PostInit conflict scan).");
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
            SimZonesBuildingsPilot.RegisterPatches(_harmonyGuard);
            SimZonesUnitsPilot.RegisterPatches(_harmonyGuard);
            SimZonesClearPilot.RegisterPatches(_harmonyGuard);
            SimZonesIslandsPilot.RegisterPatches(_harmonyGuard);
            MapEdgesRedrawPilot.RegisterPatches(_harmonyGuard);
            MapUnitLayerPilot.RegisterPatches(_harmonyGuard);
            QuantumFamilyIconsPilot.RegisterPatches(_harmonyGuard);
            QuantumFavoriteItemsPilot.RegisterPatches(_harmonyGuard);
            ConfigGuideButton.Install();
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
            SimZonesBuildingsPilot.ClearScratch();
            SimZonesUnitsPilot.ClearScratch();
            SimZonesIslandsPilot.ClearScratch();
            MapEdgesRedrawPilot.ClearScratch();
            MapUnitLayerPilot.ClearScratch();
            QuantumFamilyIconsPilot.ClearScratch();
            QuantumFavoriteItemsPilot.ClearScratch();
            PerfCollector.Shutdown();
            ConfigGuideButton.Uninstall();
            _harmonyGuard?.UnpatchAll();
        }

        internal static void SyncPilotStates()
        {
            AdaptiveParallelScheduler.SyncMaxDegreeOfParallelism();
            ChunkBatchesPilot.Sync();

            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyAdaptiveParallel,
                ModSettings.EnableAdaptiveParallel ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyChunkBatches,
                ModSettings.EnableChunkBatches ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyRegionPathCache,
                ModSettings.EnableRegionPathCache ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaDirtyBuildings,
                ModSettings.EnableMetaDirtyBuildings ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaUnitsAndHouses,
                ModSettings.EnableMetaUnitsAndHouses ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeySimZonesBuildings,
                ModSettings.EnableSimZonesBuildings ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeySimZonesUnits,
                ModSettings.EnableSimZonesUnits ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeySimZonesClear,
                ModSettings.EnableSimZonesClear ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeySimZonesIslands,
                ModSettings.EnableSimZonesIslands ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMapEdgesRedraw,
                ModSettings.EnableMapEdgesRedraw ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMapUnitLayer,
                ModSettings.EnableMapUnitLayer ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyQsFamilyIcons,
                ModSettings.EnableQsFamilyIcons ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyQsFavoriteItems,
                ModSettings.EnableQsFavoriteItems ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
        }
    }
}
