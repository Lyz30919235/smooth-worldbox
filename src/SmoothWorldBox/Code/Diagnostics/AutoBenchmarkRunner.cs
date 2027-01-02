using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Diagnostics
{
    public static class AutoBenchmarkRunner
    {
        private enum AutoState
        {
            Inactive,
            WaitingForStartup,
            TriggerLoad,
            WaitingForLoad,
            SpawnUnitsIfNeeded,
            DoPerfProbeInit,
            DoPerfProbeWaitOff,
            DoPerfProbeWaitOn,
            DoPerfForceOffWait,
            StartBenchmark,
            RunningBenchmark,
            Quitting,
            Done
        }

        private const string TriggerFileName = "autorun_benchmark.json";
        private const string DisarmedFileName = "autorun_benchmark.last.json";
        private const float GlobalTimeoutSeconds = 300f;

        private static AutoState _state = AutoState.Inactive;
        private static string _modFolder;
        private static string _outputFileName = "last_benchmark_report.txt";
        private static string _experimentLabel = string.Empty;
        private static int _slot = 6;
        private static int _speed = 5;
        private static int _rounds = 1;
        private static int _currentRound;
        private static float _warmupSeconds = 1.5f;
        private static float _measureSeconds = 8.0f;
        private static bool _hasAdaptiveParallelOverride;
        private static bool _adaptiveParallelOverride;
        private static bool _hasChunkBatchesOverride;
        private static bool _chunkBatchesOverride;
        private static bool _hasRegionPathCacheOverride;
        private static bool _regionPathCacheOverride;
        private static bool _hasMetaDirtyBuildingsOverride;
        private static bool _metaDirtyBuildingsOverride;
        private static bool _hasMetaUnitsAndHousesOverride;
        private static bool _metaUnitsAndHousesOverride;
        private static bool _hasSimZonesBuildingsOverride;
        private static bool _simZonesBuildingsOverride;
        private static bool _hasSimZonesUnitsOverride;
        private static bool _simZonesUnitsOverride;
        private static bool _hasSimZonesClearOverride;
        private static bool _simZonesClearOverride;
        private static bool _hasSimZonesIslandsOverride;
        private static bool _simZonesIslandsOverride;
        private static bool _hasMapEdgesRedrawOverride;
        private static bool _mapEdgesRedrawOverride;
        private static bool _hasMapUnitLayerOverride;
        private static bool _mapUnitLayerOverride;
        private static bool _hasQsFamilyIconsOverride;
        private static bool _qsFamilyIconsOverride;
        private static bool _hasQsFavoriteItemsOverride;
        private static bool _qsFavoriteItemsOverride;
        private static bool _hasActorsFillVisibleOverride;
        private static bool _actorsFillVisibleOverride;
        private static bool _hasFavSwitcherScanOverride;
        private static bool _favSwitcherScanOverride;
        private static bool _hasMetaHistoryOverride;
        private static bool _metaHistoryOverride;
        private static bool _hasEnemiesFinderFastOverride;
        private static bool _enemiesFinderFastOverride;
        private static bool _hasActorTileActionFastOverride;
        private static bool _actorTileActionFastOverride;
        private static bool _hasStatusUpdateFastOverride;
        private static bool _statusUpdateFastOverride;
        private static bool _hasBuildingsComponentsFastOverride;
        private static bool _buildingsComponentsFastOverride;
        private static bool _hasSmoothMovementFastOverride;
        private static bool _smoothMovementFastOverride;
        private static bool _hasMetaDirtyUnitsFastOverride;
        private static bool _metaDirtyUnitsFastOverride;
        private static bool _hasMapLayersFastOverride;
        private static bool _mapLayersFastOverride;
        private static bool _hasMinimapDirtyUploadOverride;
        private static bool _minimapDirtyUploadOverride;
        private static bool _hasAdaptiveFpsOverride;
        private static bool _adaptiveFpsOverride;
        private static string _generateMapSize = string.Empty;
        private static int _spawnUnits;
        private static bool _testDoPerfToggle;
        private static bool _forceDoPerfOff;
        private static bool _doPerfForceApplied;
        private static bool _doPerfOrigSaved;
        private static bool _doPerfOrigVal = true;
        private static bool _quitAfter = true;

        private static readonly StringBuilder MultiRoundLog = new StringBuilder(2048);
        private static readonly StringBuilder ProbeLog = new StringBuilder(2048);
        private static float _globalTimer;
        private static float _stateTimer;
        private static bool _savedAutosavesFlag = true;
        private static bool _autosavesDisabled;
        private static bool _savedUserSettings;
        private static bool _origAdaptiveParallel;
        private static bool _origChunkBatches;
        private static bool _origRegionPathCache;
        private static bool _origMetaDirtyBuildings;
        private static bool _origMetaUnitsAndHouses;
        private static bool _origSimZonesBuildings;
        private static bool _origSimZonesUnits;
        private static bool _origSimZonesClear;
        private static bool _origSimZonesIslands;
        private static bool _origMapEdgesRedraw;
        private static bool _origMapUnitLayer;
        private static bool _origQsFamilyIcons;
        private static bool _origQsFavoriteItems;
        private static bool _origActorsFillVisible;
        private static bool _origFavSwitcherScan;
        private static bool _origMetaHistory;
        private static bool _origEnemiesFinderFast;
        private static bool _origActorTileActionFast;
        private static bool _origStatusUpdateFast;
        private static bool _origBuildingsComponentsFast;
        private static bool _origSmoothMovementFast;
        private static bool _origMetaDirtyUnitsFast;
        private static bool _origMapLayersFast;
        private static bool _origMinimapDirtyUpload;
        private static bool _origAdaptiveFps;

        public static bool IsActive =>
            _state != AutoState.Inactive && _state != AutoState.Done;

        public static void Initialize(string modFolderPath)
        {
            _state = AutoState.Inactive;
            _modFolder = modFolderPath;
            _experimentLabel = string.Empty;
            _rounds = 1;
            _currentRound = 0;
            _globalTimer = 0f;
            _stateTimer = 0f;
            _hasAdaptiveParallelOverride = false;
            _hasChunkBatchesOverride = false;
            _hasRegionPathCacheOverride = false;
            _hasMetaDirtyBuildingsOverride = false;
            _hasMetaUnitsAndHousesOverride = false;
            _hasSimZonesBuildingsOverride = false;
            _hasSimZonesUnitsOverride = false;
            _hasSimZonesClearOverride = false;
            _hasSimZonesIslandsOverride = false;
            _hasMapEdgesRedrawOverride = false;
            _hasMapUnitLayerOverride = false;
            _hasQsFamilyIconsOverride = false;
            _hasQsFavoriteItemsOverride = false;
            _hasActorsFillVisibleOverride = false;
            _hasFavSwitcherScanOverride = false;
            _hasMetaHistoryOverride = false;
            _hasEnemiesFinderFastOverride = false;
            _hasActorTileActionFastOverride = false;
            _hasStatusUpdateFastOverride = false;
            _hasBuildingsComponentsFastOverride = false;
            _hasSmoothMovementFastOverride = false;
            _hasMetaDirtyUnitsFastOverride = false;
            _hasMapLayersFastOverride = false;
            _hasMinimapDirtyUploadOverride = false;
            _hasAdaptiveFpsOverride = false;
            _generateMapSize = string.Empty;
            _spawnUnits = 0;
            _testDoPerfToggle = false;
            _forceDoPerfOff = false;
            _doPerfForceApplied = false;
            _doPerfOrigSaved = false;
            _doPerfOrigVal = true;
            _autosavesDisabled = false;
            _savedUserSettings = false;
            MultiRoundLog.Clear();
            ProbeLog.Clear();

            if (string.IsNullOrEmpty(modFolderPath))
            {
                return;
            }

            string triggerPath = Path.Combine(modFolderPath, TriggerFileName);
            if (!File.Exists(triggerPath))
            {
                return;
            }

            string json;
            try
            {
                json = File.ReadAllText(triggerPath, Encoding.UTF8);
                // Immediately disarm so subsequent normal launches are completely unaffected.
                string disarmedPath = Path.Combine(modFolderPath, DisarmedFileName);
                if (File.Exists(disarmedPath))
                {
                    File.Delete(disarmedPath);
                }
                File.Move(triggerPath, disarmedPath);
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogError($"[AutoBench] Failed to read/disarm trigger file: {ex.Message}");
                return;
            }

            ParseFlatJson(json);

            Config.disable_startup_window = true;
            Config.disable_tutorial = true;
            _savedAutosavesFlag = Config.autosaves;
            Config.autosaves = false;
            _autosavesDisabled = true;

            _state = AutoState.WaitingForStartup;
            SmoothWorldBoxMod.LogInfo($"[AutoBench] Armed read-only benchmark: label='{_experimentLabel}', slot={_slot}, speed=x{_speed}, rounds={_rounds}, warmup={_warmupSeconds:F1}s, measure={_measureSeconds:F1}s, quitAfter={_quitAfter}.");
        }

        public static void OnUpdate()
        {
            if (_state == AutoState.Inactive || _state == AutoState.Done)
            {
                return;
            }

            try
            {
                float dt = Time.unscaledDeltaTime;
                _globalTimer += dt;
                _stateTimer += dt;

                // Strictly read-only save guard for the entire auto-benchmark session.
                Config.autosaves = false;
                if (AutoSaveManager._time < 999f)
                {
                    AutoSaveManager._time = 999f;
                }

                if (_state != AutoState.Quitting && _globalTimer > GlobalTimeoutSeconds)
                {
                    WriteReportAndFinish($"ERROR: AutoBenchmark global timeout after {GlobalTimeoutSeconds:F0}s in state {_state}.");
                    return;
                }

                switch (_state)
                {
                    case AutoState.WaitingForStartup:
                        if (_stateTimer >= 2.0f
                            && World.world != null
                            && World.world.save_manager != null
                            && !SmoothLoader.isLoading())
                        {
                            SetState(AutoState.TriggerLoad);
                        }
                        break;

                    case AutoState.TriggerLoad:
                        ScrollWindow.hideAllEvent();
                        if (!string.IsNullOrEmpty(_generateMapSize))
                        {
                            SmoothWorldBoxMod.LogInfo($"[AutoBench] Generating temporary read-only world size='{_generateMapSize}' (SaveGuard active)...");
                            Config.customMapSize = _generateMapSize;
                            World.world.generateNewMap();
                            SetState(AutoState.WaitingForLoad);
                            break;
                        }
                        if (!SaveManager.slotExists(_slot))
                        {
                            WriteReportAndFinish($"ERROR: Save slot {_slot} does not exist.");
                            return;
                        }
                        string path = SaveManager.getSlotSavePath(_slot);
                        SmoothWorldBoxMod.LogInfo($"[AutoBench] Loading save slot {_slot} (read-only)...");
                        World.world.save_manager.loadWorld(path);
                        SetState(AutoState.WaitingForLoad);
                        break;

                    case AutoState.WaitingForLoad:
                        bool isTempGen = !string.IsNullOrEmpty(_generateMapSize);
                        float loadTimeout = isTempGen ? 180f : 60f;
                        bool ready = !SmoothLoader.isLoading() && _stateTimer >= 3.0f && (isTempGen ? (MapBox.width > 0 && MapBox.height > 0) : PerfCollector.GetActorCount() > 0);
                        if (ready)
                        {
                            SetState(isTempGen && _spawnUnits > 0 ? AutoState.SpawnUnitsIfNeeded : (_testDoPerfToggle ? AutoState.DoPerfProbeInit : (_forceDoPerfOff ? AutoState.DoPerfForceOffWait : AutoState.StartBenchmark)));
                        }
                        else if (_stateTimer > loadTimeout)
                        {
                            WriteReportAndFinish($"ERROR: Timed out waiting for world ready after {loadTimeout:F0}s (size={MapBox.width}x{MapBox.height}, actors={PerfCollector.GetActorCount()}).");
                        }
                        break;

                    case AutoState.SpawnUnitsIfNeeded:
                        SpawnTestUnits(_spawnUnits);
                        SetState(_testDoPerfToggle ? AutoState.DoPerfProbeInit : (_forceDoPerfOff ? AutoState.DoPerfForceOffWait : AutoState.StartBenchmark));
                        break;

                    case AutoState.DoPerfProbeInit:
                        RecordProbeSnapshot("Phase 1 (DO Perf=ON / Initial)");
                        if (TrySetDoPerfInMemory(false))
                        {
                            SetState(AutoState.DoPerfProbeWaitOff);
                        }
                        else
                        {
                            ProbeLog.AppendLine("ERROR: Could not locate DiplomacyOverhaul Perf settings via reflection.");
                            SetState(AutoState.StartBenchmark);
                        }
                        break;

                    case AutoState.DoPerfProbeWaitOff:
                        if (_stateTimer >= 2.5f)
                        {
                            RecordProbeSnapshot("Phase 2 (DO Perf=OFF -> Expected Dynamic Recovery)");
                            TrySetDoPerfInMemory(true);
                            SetState(AutoState.DoPerfProbeWaitOn);
                        }
                        break;

                    case AutoState.DoPerfProbeWaitOn:
                        if (_stateTimer >= 2.5f)
                        {
                            RecordProbeSnapshot("Phase 3 (DO Perf=ON -> Expected Hot Unpatch)");
                            if (_forceDoPerfOff)
                            {
                                TrySetDoPerfInMemory(false);
                                SetState(AutoState.DoPerfForceOffWait);
                            }
                            else
                            {
                                SetState(AutoState.StartBenchmark);
                            }
                        }
                        break;

                    case AutoState.DoPerfForceOffWait:
                        if (!_doPerfForceApplied)
                        {
                            _doPerfForceApplied = true;
                            TrySetDoPerfInMemory(false);
                        }
                        if (_stateTimer >= 2.5f)
                        {
                            RecordProbeSnapshot("Pre-Bench (DO Perf=OFF forced in memory)");
                            SetState(AutoState.StartBenchmark);
                        }
                        break;

                    case AutoState.StartBenchmark:
                        ScrollWindow.hideAllEvent();
                        if (!_savedUserSettings)
                        {
                            _origAdaptiveParallel = ModSettings.EnableAdaptiveParallel;
                            _origChunkBatches = ModSettings.EnableChunkBatches;
                            _origRegionPathCache = ModSettings.EnableRegionPathCache;
                            _origMetaDirtyBuildings = ModSettings.EnableMetaDirtyBuildings;
                            _origMetaUnitsAndHouses = ModSettings.EnableMetaUnitsAndHouses;
                            _origSimZonesBuildings = ModSettings.EnableSimZonesBuildings;
                            _origSimZonesUnits = ModSettings.EnableSimZonesUnits;
                            _origSimZonesClear = ModSettings.EnableSimZonesClear;
                            _origSimZonesIslands = ModSettings.EnableSimZonesIslands;
                            _origMapEdgesRedraw = ModSettings.EnableMapEdgesRedraw;
                            _origMapUnitLayer = ModSettings.EnableMapUnitLayer;
                            _origQsFamilyIcons = ModSettings.EnableQsFamilyIcons;
                            _origQsFavoriteItems = ModSettings.EnableQsFavoriteItems;
                            _origActorsFillVisible = ModSettings.EnableActorsFillVisible;
                            _origFavSwitcherScan = ModSettings.EnableFavSwitcherScan;
                            _origMetaHistory = ModSettings.EnableMetaHistory;
                            _origEnemiesFinderFast = ModSettings.EnableEnemiesFinderFast;
                            _origActorTileActionFast = ModSettings.EnableActorTileActionFast;
                            _origStatusUpdateFast = ModSettings.EnableStatusUpdateFast;
                            _origBuildingsComponentsFast = ModSettings.EnableBuildingsComponentsFast;
                            _origSmoothMovementFast = ModSettings.EnableSmoothMovementFast;
                            _origMetaDirtyUnitsFast = ModSettings.EnableMetaDirtyUnitsFast;
                            _origMapLayersFast = ModSettings.EnableMapLayersFast;
                            _origMinimapDirtyUpload = ModSettings.EnableMinimapDirtyUpload;
                            _origAdaptiveFps = ModSettings.EnableAdaptiveFps;
                            _savedUserSettings = true;
                        }
                        if (_hasAdaptiveParallelOverride)
                            ModSettings.EnableAdaptiveParallel = _adaptiveParallelOverride;
                        if (_hasChunkBatchesOverride)
                            ModSettings.EnableChunkBatches = _chunkBatchesOverride;
                        if (_hasRegionPathCacheOverride)
                            ModSettings.EnableRegionPathCache = _regionPathCacheOverride;
                        if (_hasMetaDirtyBuildingsOverride)
                            ModSettings.EnableMetaDirtyBuildings = _metaDirtyBuildingsOverride;
                        if (_hasMetaUnitsAndHousesOverride)
                            ModSettings.EnableMetaUnitsAndHouses = _metaUnitsAndHousesOverride;
                        if (_hasSimZonesBuildingsOverride)
                            ModSettings.EnableSimZonesBuildings = _simZonesBuildingsOverride;
                        if (_hasSimZonesUnitsOverride)
                            ModSettings.EnableSimZonesUnits = _simZonesUnitsOverride;
                        if (_hasSimZonesClearOverride)
                            ModSettings.EnableSimZonesClear = _simZonesClearOverride;
                        if (_hasSimZonesIslandsOverride)
                            ModSettings.EnableSimZonesIslands = _simZonesIslandsOverride;
                        if (_hasMapEdgesRedrawOverride)
                            ModSettings.EnableMapEdgesRedraw = _mapEdgesRedrawOverride;
                        if (_hasMapUnitLayerOverride)
                            ModSettings.EnableMapUnitLayer = _mapUnitLayerOverride;
                        if (_hasQsFamilyIconsOverride)
                            ModSettings.EnableQsFamilyIcons = _qsFamilyIconsOverride;
                        if (_hasQsFavoriteItemsOverride)
                            ModSettings.EnableQsFavoriteItems = _qsFavoriteItemsOverride;
                        if (_hasActorsFillVisibleOverride)
                            ModSettings.EnableActorsFillVisible = _actorsFillVisibleOverride;
                        if (_hasFavSwitcherScanOverride)
                            ModSettings.EnableFavSwitcherScan = _favSwitcherScanOverride;
                        if (_hasMetaHistoryOverride)
                            ModSettings.EnableMetaHistory = _metaHistoryOverride;
                        if (_hasEnemiesFinderFastOverride)
                            ModSettings.EnableEnemiesFinderFast = _enemiesFinderFastOverride;
                        if (_hasActorTileActionFastOverride)
                            ModSettings.EnableActorTileActionFast = _actorTileActionFastOverride;
                        if (_hasStatusUpdateFastOverride)
                            ModSettings.EnableStatusUpdateFast = _statusUpdateFastOverride;
                        if (_hasBuildingsComponentsFastOverride)
                            ModSettings.EnableBuildingsComponentsFast = _buildingsComponentsFastOverride;
                        if (_hasSmoothMovementFastOverride)
                            ModSettings.EnableSmoothMovementFast = _smoothMovementFastOverride;
                        if (_hasMetaDirtyUnitsFastOverride)
                            ModSettings.EnableMetaDirtyUnitsFast = _metaDirtyUnitsFastOverride;
                        if (_hasMapLayersFastOverride)
                            ModSettings.EnableMapLayersFast = _mapLayersFastOverride;
                        if (_hasMinimapDirtyUploadOverride)
                            ModSettings.EnableMinimapDirtyUpload = _minimapDirtyUploadOverride;
                        if (_hasAdaptiveFpsOverride)
                            ModSettings.EnableAdaptiveFps = _adaptiveFpsOverride;
                        SmoothWorldBoxMod.SyncPilotStates();

                        ApplyWorldSpeed(_speed);
                        Config.paused = false;
                        _currentRound++;
                        SmoothWorldBoxMod.LogInfo($"[AutoBench] Starting A/B/A benchmark round {_currentRound}/{_rounds} (label='{_experimentLabel}', actors={PerfCollector.GetActorCount()}, buildings={PerfCollector.GetBuildingCount()})...");
                        BenchmarkRunner.Start(_warmupSeconds, _measureSeconds);
                        SetState(AutoState.RunningBenchmark);
                        break;

                    case AutoState.RunningBenchmark:
                        ScrollWindow.hideAllEvent();
                        Config.paused = false;
                        if (BenchmarkRunner.Phase == BenchmarkPhase.Completed)
                        {
                            MultiRoundLog.AppendLine($"--- Round {_currentRound}/{_rounds} ---");
                            MultiRoundLog.AppendLine(BenchmarkRunner.LastSummary ?? "(none)");
                            if (_currentRound < _rounds)
                            {
                                BenchmarkRunner.Cancel();
                                SetState(AutoState.StartBenchmark);
                            }
                            else
                            {
                                WriteReportAndFinish(null);
                            }
                        }
                        break;

                    case AutoState.Quitting:
                        if (_stateTimer >= 0.8f)
                        {
                            RestoreDoPerfInMemory();
                            RestoreAutosaveFlag();
                            RestoreUserSettings();
                            _state = AutoState.Done;
                            if (_quitAfter)
                            {
                                SmoothWorldBoxMod.LogInfo("[AutoBench] Exiting WorldBox after completing benchmark.");
                                Application.Quit();
                            }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogError($"[AutoBench] Exception in state {_state}: {ex}");
                WriteReportAndFinish($"ERROR: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public static void Shutdown()
        {
            RestoreDoPerfInMemory();
            RestoreAutosaveFlag();
            RestoreUserSettings();
        }

        private static void SpawnTestUnits(int targetCount)
        {
            try
            {
                string[] species = { "human", "orc", "elf", "dwarf" };
                WorldTile[] tiles = World.world.tiles_list;
                if (tiles == null || tiles.Length == 0)
                {
                    return;
                }

                // Collect a sample of land tiles spread across the map.
                int step = Math.Max(1, tiles.Length / 4096);
                System.Collections.Generic.List<WorldTile> land = new System.Collections.Generic.List<WorldTile>(1024);
                for (int i = 0; i < tiles.Length; i += step)
                {
                    WorldTile t = tiles[i];
                    if (t != null && t.Type != null && t.Type.ground && !t.Type.ocean && !t.Type.lava && !t.Type.block)
                    {
                        land.Add(t);
                    }
                }

                if (land.Count == 0)
                {
                    ProbeLog.AppendLine("SpawnTestUnits: no suitable land tiles found.");
                    return;
                }

                int spawned = 0;
                for (int i = 0; i < targetCount; i++)
                {
                    WorldTile t = land[(i * 7 + (i / 16)) % land.Count];
                    string sp = species[(i / 16) % species.Length];
                    Actor a = World.world.units.spawnNewUnit(sp, t, pSpawnSound: false, pMiracleSpawn: false, pSpawnHeight: 0f);
                    if (a != null)
                    {
                        spawned++;
                    }
                }

                ProbeLog.AppendLine($"SpawnTestUnits: size={MapBox.width}x{MapBox.height}, chunks={World.world.map_chunk_manager?.chunks?.Length ?? 0}, landSamples={land.Count}, spawned={spawned}/{targetCount}");
                SmoothWorldBoxMod.LogInfo($"[AutoBench] Spawned {spawned}/{targetCount} units on temporary map {MapBox.width}x{MapBox.height}.");
            }
            catch (Exception ex)
            {
                ProbeLog.AppendLine($"SpawnTestUnits ERROR: {ex.GetType().Name}: {ex.Message}");
                SmoothWorldBoxMod.LogError($"[AutoBench] SpawnTestUnits failed: {ex.Message}");
            }
        }

        private static bool TrySetDoPerfInMemory(bool enabled)
        {
            try
            {
                System.Reflection.Assembly doAsm = null;
                System.Reflection.Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    if (loaded[i].GetType("DiplomacyOverhaul.Perf.Perf", false) != null)
                    {
                        doAsm = loaded[i];
                        break;
                    }
                }
                if (doAsm == null)
                {
                    return false;
                }

                Type settingsType = doAsm.GetType("DiplomacyOverhaul.Settings", false);
                Type perfType = doAsm.GetType("DiplomacyOverhaul.Perf.Perf", false);
                if (settingsType == null || perfType == null)
                {
                    return false;
                }

                System.Reflection.FieldInfo cacheField = settingsType.GetField("_cache", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var cache = cacheField?.GetValue(null) as System.Collections.Generic.Dictionary<string, bool>;
                if (cache == null)
                {
                    return false;
                }

                if (!_doPerfOrigSaved)
                {
                    System.Reflection.PropertyInfo prop = settingsType.GetProperty("PerfEnabled", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                    _doPerfOrigVal = prop != null && (bool)prop.GetValue(null, null);
                    _doPerfOrigSaved = true;
                }

                cache["vd_perf_enabled"] = enabled;
                System.Reflection.MethodInfo refresh = perfType.GetMethod("Refresh", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
                refresh?.Invoke(null, null);
                SmoothWorldBoxMod.LogInfo($"[AutoBench] Set DiplomacyOverhaul vd_perf_enabled={enabled} in memory (zero disk write).");
                return true;
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[AutoBench] TrySetDoPerfInMemory({enabled}) failed: {ex.Message}");
                return false;
            }
        }

        private static void RestoreDoPerfInMemory()
        {
            if (_doPerfOrigSaved)
            {
                TrySetDoPerfInMemory(_doPerfOrigVal);
                _doPerfOrigSaved = false;
            }
        }

        private static void RecordProbeSnapshot(string label)
        {
            FeatureRecord[] snapshot = FeatureCircuitBreaker.GetSnapshot();
            int active = 0;
            int degraded = 0;
            int tripped = 0;
            ProbeLog.AppendLine($"--- {label} ---");
            for (int i = 0; i < snapshot.Length; i++)
            {
                FeatureRecord f = snapshot[i];
                if (f.Status == FeatureStatus.Active) active++;
                else if (f.Status == FeatureStatus.DegradedByConflict) degraded++;
                else if (f.Status == FeatureStatus.TrippedByException) tripped++;
                ProbeLog.AppendLine($"  {f.Key}: {f.Status} (patches={f.AppliedPatchCount}, trips={f.TripCount})");
            }
            ProbeLog.AppendLine($"  Summary: Active={active}, Degraded={degraded}, Tripped={tripped}");
        }

        private static void RestoreUserSettings()
        {
            if (_savedUserSettings)
            {
                ModSettings.EnableAdaptiveParallel = _origAdaptiveParallel;
                ModSettings.EnableChunkBatches = _origChunkBatches;
                ModSettings.EnableRegionPathCache = _origRegionPathCache;
                ModSettings.EnableMetaDirtyBuildings = _origMetaDirtyBuildings;
                ModSettings.EnableMetaUnitsAndHouses = _origMetaUnitsAndHouses;
                ModSettings.EnableSimZonesBuildings = _origSimZonesBuildings;
                ModSettings.EnableSimZonesUnits = _origSimZonesUnits;
                ModSettings.EnableSimZonesClear = _origSimZonesClear;
                ModSettings.EnableSimZonesIslands = _origSimZonesIslands;
                ModSettings.EnableMapEdgesRedraw = _origMapEdgesRedraw;
                ModSettings.EnableMapUnitLayer = _origMapUnitLayer;
                ModSettings.EnableQsFamilyIcons = _origQsFamilyIcons;
                ModSettings.EnableQsFavoriteItems = _origQsFavoriteItems;
                ModSettings.EnableActorsFillVisible = _origActorsFillVisible;
                ModSettings.EnableFavSwitcherScan = _origFavSwitcherScan;
                ModSettings.EnableMetaHistory = _origMetaHistory;
                ModSettings.EnableEnemiesFinderFast = _origEnemiesFinderFast;
                ModSettings.EnableActorTileActionFast = _origActorTileActionFast;
                ModSettings.EnableStatusUpdateFast = _origStatusUpdateFast;
                ModSettings.EnableBuildingsComponentsFast = _origBuildingsComponentsFast;
                ModSettings.EnableSmoothMovementFast = _origSmoothMovementFast;
                ModSettings.EnableMetaDirtyUnitsFast = _origMetaDirtyUnitsFast;
                ModSettings.EnableMapLayersFast = _origMapLayersFast;
                ModSettings.EnableMinimapDirtyUpload = _origMinimapDirtyUpload;
                ModSettings.EnableAdaptiveFps = _origAdaptiveFps;
                _savedUserSettings = false;
                SmoothWorldBoxMod.SyncPilotStates();
            }
        }

        private static void RestoreAutosaveFlag()
        {
            if (_autosavesDisabled)
            {
                Config.autosaves = _savedAutosavesFlag;
                _autosavesDisabled = false;
            }
        }

        private static void SetState(AutoState next)
        {
            _state = next;
            _stateTimer = 0f;
        }

        private static void WriteReportAndFinish(string errorLine)
        {
            try
            {
                StringBuilder sb = new StringBuilder(4096);
                if (!string.IsNullOrEmpty(errorLine))
                {
                    sb.AppendLine(errorLine);
                    sb.AppendLine();
                }
                if (!string.IsNullOrEmpty(_experimentLabel))
                {
                    sb.AppendLine($"Experiment: {_experimentLabel}");
                }
                sb.AppendLine($"Config Overrides: adaptive={ModSettings.EnableAdaptiveParallel}, chunkBatches={ModSettings.EnableChunkBatches}, regionCache={ModSettings.EnableRegionPathCache}, metaDirtyBuildings={ModSettings.EnableMetaDirtyBuildings}, metaUnitsAndHouses={ModSettings.EnableMetaUnitsAndHouses}, simZonesBuildings={ModSettings.EnableSimZonesBuildings}, simZonesUnits={ModSettings.EnableSimZonesUnits}, simZonesClear={ModSettings.EnableSimZonesClear}, simZonesIslands={ModSettings.EnableSimZonesIslands}, mapEdges={ModSettings.EnableMapEdgesRedraw}, mapUnitLayer={ModSettings.EnableMapUnitLayer}, qsFamily={ModSettings.EnableQsFamilyIcons}, qsFavItems={ModSettings.EnableQsFavoriteItems}, actorsFillVis={ModSettings.EnableActorsFillVisible}, favScan={ModSettings.EnableFavSwitcherScan}, metaHist={ModSettings.EnableMetaHistory}, enemiesFast={ModSettings.EnableEnemiesFinderFast}, tileActFast={ModSettings.EnableActorTileActionFast}, statusFast={ModSettings.EnableStatusUpdateFast}, bldCompFast={ModSettings.EnableBuildingsComponentsFast}, smoothMove={ModSettings.EnableSmoothMovementFast}, dirtyUnitsFast={ModSettings.EnableMetaDirtyUnitsFast}, mapLayersFast={ModSettings.EnableMapLayersFast}, minimapUp={ModSettings.EnableMinimapDirtyUpload}, adaptiveFps={ModSettings.EnableAdaptiveFps}");
                if (ProbeLog.Length > 0)
                {
                    sb.AppendLine("=== Dynamic Probe / Temp Map Log ===");
                    sb.Append(ProbeLog.ToString());
                }
                if (MultiRoundLog.Length > 0)
                {
                    sb.AppendLine("=== Multi-Round A/B/A Results ===");
                    sb.Append(MultiRoundLog.ToString());
                }
                sb.Append(PerfCollector.BuildReportText());

                string outPath = Path.Combine(_modFolder, _outputFileName);
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                SmoothWorldBoxMod.LogInfo($"[AutoBench] Report written to {_outputFileName} ({sb.Length} chars).");
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogError($"[AutoBench] Failed to write report file: {ex.Message}");
            }

            BenchmarkRunner.Cancel();
            SetState(AutoState.Quitting);
        }

        private static void ApplyWorldSpeed(int targetSpeed)
        {
            try
            {
                if (AssetManager.time_scales != null && AssetManager.time_scales.list != null)
                {
                    WorldTimeScaleAsset best = null;
                    for (int i = 0; i < AssetManager.time_scales.list.Count; i++)
                    {
                        WorldTimeScaleAsset asset = AssetManager.time_scales.list[i];
                        if (asset == null)
                        {
                            continue;
                        }
                        if (asset.ticks == targetSpeed || Mathf.Approximately(asset.multiplier, targetSpeed))
                        {
                            best = asset;
                            break;
                        }
                    }

                    if (best != null)
                    {
                        Config.setWorldSpeed(best);
                        SmoothWorldBoxMod.LogInfo($"[AutoBench] Applied speed asset '{best.id}' (ticks={best.ticks}, mult={best.multiplier}).");
                        return;
                    }
                }

                Config.setWorldSpeed("x" + targetSpeed);
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[AutoBench] Could not apply target speed x{targetSpeed}: {ex.Message}");
            }
        }

        private static void ParseFlatJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return;
            }

            if (TryReadInt(json, "slot", out int slot) && slot >= 1)
                _slot = slot;
            if (TryReadInt(json, "speed", out int speed) && speed >= 1)
                _speed = speed;
            if (TryReadInt(json, "rounds", out int rounds) && rounds >= 1 && rounds <= 5)
                _rounds = rounds;
            if (TryReadFloat(json, "warmupSeconds", out float warmup) && warmup >= 0.5f)
                _warmupSeconds = warmup;
            if (TryReadFloat(json, "measureSeconds", out float measure) && measure >= 2f)
                _measureSeconds = measure;
            if (TryReadBool(json, "enableAdaptiveParallel", out bool ap))
            {
                _hasAdaptiveParallelOverride = true;
                _adaptiveParallelOverride = ap;
            }
            if (TryReadBool(json, "enableChunkBatches", out bool cb))
            {
                _hasChunkBatchesOverride = true;
                _chunkBatchesOverride = cb;
            }
            if (TryReadBool(json, "enableRegionPathCache", out bool rpc))
            {
                _hasRegionPathCacheOverride = true;
                _regionPathCacheOverride = rpc;
            }
            if (TryReadBool(json, "enableMetaDirtyBuildings", out bool mdb))
            {
                _hasMetaDirtyBuildingsOverride = true;
                _metaDirtyBuildingsOverride = mdb;
            }
            if (TryReadBool(json, "enableMetaUnitsAndHouses", out bool muh))
            {
                _hasMetaUnitsAndHousesOverride = true;
                _metaUnitsAndHousesOverride = muh;
            }
            if (TryReadBool(json, "enableSimZonesBuildings", out bool szb))
            {
                _hasSimZonesBuildingsOverride = true;
                _simZonesBuildingsOverride = szb;
            }
            if (TryReadBool(json, "enableSimZonesUnits", out bool szu))
            {
                _hasSimZonesUnitsOverride = true;
                _simZonesUnitsOverride = szu;
            }
            if (TryReadBool(json, "enableSimZonesClear", out bool szc))
            {
                _hasSimZonesClearOverride = true;
                _simZonesClearOverride = szc;
            }
            if (TryReadBool(json, "enableSimZonesIslands", out bool szi))
            {
                _hasSimZonesIslandsOverride = true;
                _simZonesIslandsOverride = szi;
            }
            if (TryReadBool(json, "enableMapEdgesRedraw", out bool mer))
            {
                _hasMapEdgesRedrawOverride = true;
                _mapEdgesRedrawOverride = mer;
            }
            if (TryReadBool(json, "enableMapUnitLayer", out bool mul))
            {
                _hasMapUnitLayerOverride = true;
                _mapUnitLayerOverride = mul;
            }
            if (TryReadBool(json, "enableQsFamilyIcons", out bool qfi))
            {
                _hasQsFamilyIconsOverride = true;
                _qsFamilyIconsOverride = qfi;
            }
            if (TryReadBool(json, "enableQsFavoriteItems", out bool qfv))
            {
                _hasQsFavoriteItemsOverride = true;
                _qsFavoriteItemsOverride = qfv;
            }
            if (TryReadBool(json, "enableActorsFillVisible", out bool afv))
            {
                _hasActorsFillVisibleOverride = true;
                _actorsFillVisibleOverride = afv;
            }
            if (TryReadBool(json, "enableFavSwitcherScan", out bool fss))
            {
                _hasFavSwitcherScanOverride = true;
                _favSwitcherScanOverride = fss;
            }
            if (TryReadBool(json, "enableMetaHistory", out bool mh))
            {
                _hasMetaHistoryOverride = true;
                _metaHistoryOverride = mh;
            }
            if (TryReadBool(json, "enableEnemiesFinderFast", out bool eff))
            {
                _hasEnemiesFinderFastOverride = true;
                _enemiesFinderFastOverride = eff;
            }
            if (TryReadBool(json, "enableActorTileActionFast", out bool ataf))
            {
                _hasActorTileActionFastOverride = true;
                _actorTileActionFastOverride = ataf;
            }
            if (TryReadBool(json, "enableStatusUpdateFast", out bool suf))
            {
                _hasStatusUpdateFastOverride = true;
                _statusUpdateFastOverride = suf;
            }
            if (TryReadBool(json, "enableBuildingsComponentsFast", out bool bcf))
            {
                _hasBuildingsComponentsFastOverride = true;
                _buildingsComponentsFastOverride = bcf;
            }
            if (TryReadBool(json, "enableSmoothMovementFast", out bool smf))
            {
                _hasSmoothMovementFastOverride = true;
                _smoothMovementFastOverride = smf;
            }
            if (TryReadBool(json, "enableMetaDirtyUnitsFast", out bool mduf))
            {
                _hasMetaDirtyUnitsFastOverride = true;
                _metaDirtyUnitsFastOverride = mduf;
            }
            if (TryReadBool(json, "enableMapLayersFast", out bool mlf))
            {
                _hasMapLayersFastOverride = true;
                _mapLayersFastOverride = mlf;
            }
            if (TryReadBool(json, "enableMinimapDirtyUpload", out bool mdu))
            {
                _hasMinimapDirtyUploadOverride = true;
                _minimapDirtyUploadOverride = mdu;
            }
            if (TryReadBool(json, "enableAdaptiveFps", out bool afps))
            {
                _hasAdaptiveFpsOverride = true;
                _adaptiveFpsOverride = afps;
            }
            if (TryReadString(json, "generateMapSize", out string genSize) && !string.IsNullOrWhiteSpace(genSize))
                _generateMapSize = genSize.Trim();
            if (TryReadInt(json, "spawnUnits", out int spawnUnits) && spawnUnits > 0)
                _spawnUnits = spawnUnits;
            if (TryReadBool(json, "testDoPerfToggle", out bool testToggle))
                _testDoPerfToggle = testToggle;
            if (TryReadBool(json, "forceDoPerfOff", out bool forceOff))
                _forceDoPerfOff = forceOff;
            if (TryReadBool(json, "quitAfter", out bool qa))
                _quitAfter = qa;
            if (TryReadString(json, "label", out string label) && !string.IsNullOrWhiteSpace(label))
                _experimentLabel = label.Trim();
            if (TryReadString(json, "outputFileName", out string outName) && !string.IsNullOrWhiteSpace(outName))
            {
                // Ensure report stays strictly inside the mod directory.
                _outputFileName = Path.GetFileName(outName.Trim());
            }
        }

        private static bool TryReadInt(string json, string key, out int value)
        {
            Match m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*(-?\\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return true;
            value = 0;
            return false;
        }

        private static bool TryReadFloat(string json, string key, out float value)
        {
            Match m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
            if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return true;
            value = 0f;
            return false;
        }

        private static bool TryReadBool(string json, string key, out bool value)
        {
            Match m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            if (m.Success && bool.TryParse(m.Groups[1].Value, out value))
                return true;
            value = false;
            return false;
        }

        private static bool TryReadString(string json, string key, out string value)
        {
            Match m = Regex.Match(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*\"([^\"]+)\"");
            if (m.Success)
            {
                value = m.Groups[1].Value;
                return true;
            }
            value = null;
            return false;
        }
    }
}
