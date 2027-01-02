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
        private const float PostStartupRecheckDelay = 1.0f;
        private const float RuntimeRecheckInterval = 1.5f;

        private HarmonyGuard _harmonyGuard;
        private bool _patchesApplied;
        private bool _postStartupRecheckDone;
        private bool _wasLoading;
        private float _startupElapsed;
        private int _startupFrames;
        private float _runtimeRecheckTimer;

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
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyActorsFillVisible,
                "Actors Fill Visible Parallel",
                "可见单位列表并行构建");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyFavSwitcherScan,
                "Favorite Switcher Early-Exit Scan",
                "收藏按钮图标并行早停扫描");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMetaHistory,
                "Meta History Single-Pass Parallel",
                "年度元对象历史单遍并行采集");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyEnemiesFinderFast,
                "EnemiesFinder Fast Cache Path",
                "索敌空间缓存快速路径");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyActorTileActionFast,
                "Actor Tile Action Fast Filter",
                "单位地形交互无损快筛");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyStatusUpdateFast,
                "Status Update Fused/Parallel Path",
                "状态更新融合与并行预筛");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyBuildingsComponentsFast,
                "Building Components Sparse Cache",
                "建筑组件稀疏活跃缓存");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeySmoothMovementFast,
                "Smooth Movement Inline Fast Path",
                "平滑移动无锁内联快路径");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMetaDirtyUnitsFast,
                "Meta Dirty Units Parallel Fast",
                "元对象脏单位并行快筛");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMapLayersFast,
                "Aux MapLayers Dirty Texture Upload",
                "辅助地图图层脏像素局部上传");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyMinimapDirtyUpload,
                "Minimap Dirty Pixel Upload",
                "小地图主层脏像素局部上传");
            FeatureCircuitBreaker.Register(
                FeatureCircuitBreaker.KeyAdaptiveFps,
                "Adaptive Frame Rate Unlock (Opt-In)",
                "自适应帧率解锁（可选）");

            string folderPath = GetDeclaration()?.FolderPath;
            ModSettings.LoadFrom(GetConfig());
            GuideLauncher.Initialize(folderPath);
            PerfCollector.Initialize();
            BenchmarkRunner.Initialize();
            DiagnosticWindow.Initialize();
            AutoBenchmarkRunner.Initialize(folderPath);

            _harmonyGuard = new HarmonyGuard();
            LogInfo("SmoothWorldBox v0.8.0 initialized (waiting for PostInit conflict scan).");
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
            ActorsFillVisiblePilot.RegisterPatches(_harmonyGuard);
            FavSwitcherScanPilot.RegisterPatches(_harmonyGuard);
            MetaHistoryCollectPilot.RegisterPatches(_harmonyGuard);
            EnemiesFinderFastPilot.RegisterPatches(_harmonyGuard);
            ActorTileActionFastPilot.RegisterPatches(_harmonyGuard);
            StatusUpdateFastPilot.RegisterPatches(_harmonyGuard);
            BuildingComponentsFastPilot.RegisterPatches(_harmonyGuard);
            SmoothMovementFastPilot.RegisterPatches(_harmonyGuard);
            MetaDirtyUnitsFastPilot.RegisterPatches(_harmonyGuard);
            MapLayersFastPilot.RegisterPatches(_harmonyGuard);
            MinimapDirtyUploadPilot.RegisterPatches(_harmonyGuard);
            AdaptiveFpsPilot.RegisterPatches(_harmonyGuard);
            ConfigGuideButton.Install();
            SyncPilotStates();

            LogFeatureSnapshot();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F10))
            {
                DiagnosticWindow.Toggle();
            }

            if (_patchesApplied && _harmonyGuard != null)
            {
                float dt = Time.unscaledDeltaTime;
                if (dt > 0f && dt < 5f)
                {
                    _startupElapsed += dt;
                    _runtimeRecheckTimer += dt;
                }
                _startupFrames++;

                bool loading = false;
                try
                {
                    loading = SmoothLoader.isLoading();
                }
                catch
                {
                    loading = false;
                }

                if (!_postStartupRecheckDone && !loading && (_startupFrames >= 2 && _startupElapsed >= PostStartupRecheckDelay))
                {
                    _postStartupRecheckDone = true;
                    _runtimeRecheckTimer = 0f;
                    int changed = _harmonyGuard.ReevaluateAll("PostStartup");
                    if (changed > 0)
                    {
                        LogInfo($"[HarmonyGuard] PostStartup re-check updated {changed} feature(s).");
                        LogFeatureSnapshot();
                    }
                    else
                    {
                        LogInfo("[HarmonyGuard] PostStartup re-check completed (no state changes).");
                    }
                }
                else if (_postStartupRecheckDone && _wasLoading && !loading)
                {
                    _runtimeRecheckTimer = 0f;
                    int changed = _harmonyGuard.ReevaluateAll("PostLoad");
                    if (changed > 0)
                    {
                        LogInfo($"[HarmonyGuard] PostLoad re-check updated {changed} feature(s).");
                    }
                }
                else if (_postStartupRecheckDone && !loading && _runtimeRecheckTimer >= RuntimeRecheckInterval)
                {
                    _runtimeRecheckTimer = 0f;
                    int changed = _harmonyGuard.ReevaluateAll("RuntimeCheck");
                    if (changed > 0)
                    {
                        LogInfo($"[HarmonyGuard] RuntimeCheck updated {changed} feature(s).");
                    }
                }

                _wasLoading = loading;
            }

            SyncPilotStates();
            AdaptiveFpsPilot.OnUpdate();
            PerfCollector.OnUpdate();
            BenchmarkRunner.OnUpdate();
            AutoBenchmarkRunner.OnUpdate();
        }

        private static void LogFeatureSnapshot()
        {
            FeatureRecord[] records = FeatureCircuitBreaker.GetSnapshot();
            for (int i = 0; i < records.Length; i++)
            {
                FeatureRecord r = records[i];
                LogInfo($"Feature [{r.Key}]: {r.Status} (patches={r.AppliedPatchCount})");
            }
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
            ActorsFillVisiblePilot.ClearScratch();
            EnemiesFinderFastPilot.ClearScratch();
            ActorTileActionFastPilot.ClearScratch();
            StatusUpdateFastPilot.ClearScratch();
            BuildingComponentsFastPilot.ClearScratch();
            SmoothMovementFastPilot.ClearScratch();
            MetaDirtyUnitsFastPilot.ClearScratch();
            MapLayersFastPilot.ClearScratch();
            MinimapDirtyUploadPilot.ClearScratch();
            AdaptiveFpsPilot.RestoreVanillaFrameRate();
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
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyActorsFillVisible,
                ModSettings.EnableActorsFillVisible ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyFavSwitcherScan,
                ModSettings.EnableFavSwitcherScan ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaHistory,
                ModSettings.EnableMetaHistory ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyEnemiesFinderFast,
                ModSettings.EnableEnemiesFinderFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyActorTileActionFast,
                ModSettings.EnableActorTileActionFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyStatusUpdateFast,
                ModSettings.EnableStatusUpdateFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyBuildingsComponentsFast,
                ModSettings.EnableBuildingsComponentsFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeySmoothMovementFast,
                ModSettings.EnableSmoothMovementFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMetaDirtyUnitsFast,
                ModSettings.EnableMetaDirtyUnitsFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMapLayersFast,
                ModSettings.EnableMapLayersFast ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyMinimapDirtyUpload,
                ModSettings.EnableMinimapDirtyUpload ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyAdaptiveFps,
                ModSettings.EnableAdaptiveFps ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
        }
    }
}
