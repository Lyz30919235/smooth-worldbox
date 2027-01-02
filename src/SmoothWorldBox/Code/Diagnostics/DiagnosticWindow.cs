using System;
using System.Collections.Generic;
using System.Threading;
using SmoothWorldBox.Core;
using SmoothWorldBox.Pilots;
using SmoothWorldBox.UI;
using UnityEngine;

namespace SmoothWorldBox.Diagnostics
{
    public static class DiagnosticWindow
    {
        private static readonly string[] BenchGroups = { "actors", "game_total", "sim_zones", "quantum_sprites", "buildings", "chunks" };

        private static bool _visible;
        private static Rect _windowRect = new Rect(24f, 64f, 540f, 440f);
        private static int _tabIndex;
        private static int _groupIndex;
        private static Vector2 _scrollPos;
        private static string _statusBanner = string.Empty;
        private static float _statusBannerTimer;

        public static bool IsVisible => _visible;

        public static void Initialize()
        {
            _visible = false;
            _tabIndex = 0;
            _groupIndex = 0;
            _statusBanner = string.Empty;
            _statusBannerTimer = 0f;
        }

        public static void Toggle()
        {
            _visible = !_visible;
            if (_visible)
            {
                PerfCollector.AcquireBench();
            }
            else
            {
                PerfCollector.ReleaseBench();
            }
        }

        public static void OnGUI()
        {
            if (!_visible)
            {
                return;
            }

            if (_statusBannerTimer > 0f)
            {
                _statusBannerTimer -= Time.unscaledDeltaTime;
                if (_statusBannerTimer <= 0f)
                {
                    _statusBanner = string.Empty;
                }
            }

            bool zh = ModSettings.UseChineseUI;
            string title = zh
                ? "SmoothWorldBox v0.8.0 白箱诊断 (F10 关闭)"
                : "SmoothWorldBox v0.8.0 Diagnostics (F10 Close)";
            _windowRect = GUI.Window(91042, _windowRect, DrawWindowContents, title);
        }

        private static void DrawWindowContents(int windowId)
        {
            bool zh = ModSettings.UseChineseUI;
            GUILayout.BeginHorizontal();
            if (GUILayout.Toggle(_tabIndex == 0, zh ? "总览" : "Overview", "Button")) _tabIndex = 0;
            if (GUILayout.Toggle(_tabIndex == 1, zh ? "热点 Top-N" : "Hotspots", "Button")) _tabIndex = 1;
            if (GUILayout.Toggle(_tabIndex == 2, zh ? "试点与冲突" : "Pilots & Conflicts", "Button")) _tabIndex = 2;
            if (GUILayout.Toggle(_tabIndex == 3, zh ? "A/B/A 压测" : "Benchmark", "Button")) _tabIndex = 3;
            if (GUILayout.Button(zh ? "EN" : "中文", GUILayout.Width(48f)))
            {
                ModSettings.UseChineseUI = !ModSettings.UseChineseUI;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            switch (_tabIndex)
            {
                case 0:
                    DrawOverviewTab(zh);
                    break;
                case 1:
                    DrawHotspotsTab(zh);
                    break;
                case 2:
                    DrawPilotsTab(zh);
                    break;
                case 3:
                    DrawBenchmarkTab(zh);
                    break;
            }

            GUILayout.EndScrollView();

            if (!string.IsNullOrEmpty(_statusBanner))
            {
                GUILayout.Label(_statusBanner);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(zh ? "复制诊断报告" : "Copy Report"))
            {
                GUIUtility.systemCopyBuffer = PerfCollector.BuildReportText();
                _statusBanner = zh ? "已复制到剪贴板。" : "Report copied to clipboard.";
                _statusBannerTimer = 3f;
            }
            if (GUILayout.Button(zh ? "打开使用说明" : "User Guide", GUILayout.Width(108f)))
            {
                GuideLauncher.OpenUserGuide(out string msgZh, out string msgEn);
                _statusBanner = zh ? msgZh : msgEn;
                _statusBannerTimer = 4f;
            }
            if (GUILayout.Button(zh ? "关闭 (F10)" : "Close (F10)", GUILayout.Width(96f)))
            {
                Toggle();
            }
            GUILayout.EndHorizontal();

            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width, 22f));
        }

        private static void DrawOverviewTab(bool zh)
        {
            int actors = PerfCollector.GetActorCount();
            int buildings = PerfCollector.GetBuildingCount();
            double actorsMs = PerfCollector.GetBenchAverageMs("actors", "game_total");
            double usPerActor = actors > 0 ? actorsMs * 1000.0 / actors : 0.0;
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;

            GUILayout.Label($"{(zh ? "游戏版本" : "Game Version")}: {(string.IsNullOrEmpty(Config.versionCodeText) ? "(empty)" : Config.versionCodeText)} | Unity {Application.unityVersion}");
            GUILayout.Label($"{(zh ? "CPU 逻辑核数" : "CPU Cores")}: {Environment.ProcessorCount} | MaxDegreeOfParallelism: {maxDegree}");
            GUILayout.Label($"{(zh ? "实体规模" : "Entities")}: Actors={actors}, Buildings={buildings}");
            GUILayout.Label($"{(zh ? "帧时间" : "Frame Time")}: Avg={PerfCollector.AvgFrameMs:F2} ms ({PerfCollector.AvgFps:F1} FPS) | P95={PerfCollector.P95FrameMs:F2} ms | P99={PerfCollector.P99FrameMs:F2} ms");
            GUILayout.Label($"{(zh ? "Actors 模拟" : "Actors Step")}: {actorsMs:F3} ms ({usPerActor:F2} us/actor/tick)");

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 原版并行开关 ---" : "--- Vanilla Parallel Flags ---");
            GUILayout.Label($"ParallelJobsUpdater={DebugConfig.isOn(DebugOption.ParallelJobsUpdater)} | ParallelChunks={DebugConfig.isOn(DebugOption.ParallelChunks)} | ChunkBatches={DebugConfig.isOn(DebugOption.ChunkBatches)} (BatchSize={ParallelHelper.DEBUG_BATCH_SIZE})");

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 并行遥测（补齐原版 Bench 盲区） ---" : "--- Parallel Telemetry ---");
            ParallelTelemetrySnapshot at = PerfCollector.GetTelemetry("actors");
            ParallelTelemetrySnapshot bt = PerfCollector.GetTelemetry("buildings");
            GUILayout.Label($"[actors] wall={at.LastParallelWallMs:F3} ms | apply={at.LastApplyResultsMs:F3} ms | batches={at.LastBatchCount} | par={at.ParallelRuns} | serial={at.SerialFallbackRuns}");
            GUILayout.Label($"[buildings] wall={bt.LastParallelWallMs:F3} ms | apply={bt.LastApplyResultsMs:F3} ms | batches={bt.LastBatchCount} | par={bt.ParallelRuns} | serial={bt.SerialFallbackRuns}");
            GUILayout.Label($"[region_path_cache] hits={Interlocked.Read(ref PerfCollector.RegionCacheHits)} | misses={Interlocked.Read(ref PerfCollector.RegionCacheMisses)} | evictions={Interlocked.Read(ref PerfCollector.RegionCacheEvictions)}");
            GUILayout.Label($"[meta_dirty_buildings] city={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityParallelRuns)} ({MetaDirtyBuildingsParallel.LastCityWallMs:F3}ms) | wild={Interlocked.Read(ref MetaDirtyBuildingsParallel.WildParallelRuns)} ({MetaDirtyBuildingsParallel.LastWildWallMs:F3}ms)");
            GUILayout.Label($"[meta_units_houses] houses={Interlocked.Read(ref MetaUnitsAndHousesParallel.HousesParallelRuns)} ({MetaUnitsAndHousesParallel.LastHousesWallMs:F3}ms) | prep={Interlocked.Read(ref MetaUnitsAndHousesParallel.PrepParallelRuns)} ({MetaUnitsAndHousesParallel.LastPrepWallMs:F3}ms)");
            GUILayout.Label($"[sim_zones_buildings] fast={Interlocked.Read(ref SimZonesBuildingsPilot.DirtyChunkFastRuns)} | par={Interlocked.Read(ref SimZonesBuildingsPilot.ParallelRuns)} ({SimZonesBuildingsPilot.LastWallMs:F3}ms, dirty={SimZonesBuildingsPilot.LastDirtyChunks}, bld={SimZonesBuildingsPilot.LastProcessedBuildings})");
            GUILayout.Label($"[sim_zones_units] par={Interlocked.Read(ref SimZonesUnitsPilot.ParallelRuns)} ({SimZonesUnitsPilot.LastWallMs:F3}ms, units={SimZonesUnitsPilot.LastUnitsProcessed}, fb={Interlocked.Read(ref SimZonesUnitsPilot.SerialFallbacks)})");
            GUILayout.Label($"[sim_zones_clear] tiles={Interlocked.Read(ref SimZonesClearPilot.TileParallelRuns)} ({SimZonesClearPilot.LastTileClearMs:F3}ms) | chunks={Interlocked.Read(ref SimZonesClearPilot.ChunkParallelRuns)} ({SimZonesClearPilot.LastChunkClearMs:F3}ms)");
            GUILayout.Label($"[sim_zones_islands] par={Interlocked.Read(ref SimZonesIslandsPilot.ParallelRuns)} ({SimZonesIslandsPilot.LastWallMs:F3}ms, fb={Interlocked.Read(ref SimZonesIslandsPilot.SerialFallbacks)})");
            GUILayout.Label($"[map_edges_redraw] par={Interlocked.Read(ref MapEdgesRedrawPilot.ParallelRuns)} ({MapEdgesRedrawPilot.LastWallMs:F3}ms, chunks={MapEdgesRedrawPilot.LastChunkCount}) | ser={Interlocked.Read(ref MapEdgesRedrawPilot.SerialRuns)} | skip={Interlocked.Read(ref MapEdgesRedrawPilot.EmptySkips)}");
            GUILayout.Label($"[map_unit_layer] par={Interlocked.Read(ref MapUnitLayerPilot.ParallelRuns)} ({MapUnitLayerPilot.LastWallMs:F3}ms, actors={MapUnitLayerPilot.LastActorsProcessed})");
            GUILayout.Label($"[qs_family_icons] par={Interlocked.Read(ref QuantumFamilyIconsPilot.ParallelRuns)} ({QuantumFamilyIconsPilot.LastWallMs:F3}ms, vis={QuantumFamilyIconsPilot.LastVisibleCount})");
            GUILayout.Label($"[qs_favorite_items] par={Interlocked.Read(ref QuantumFavoriteItemsPilot.ParallelRuns)} ({QuantumFavoriteItemsPilot.LastWallMs:F3}ms, fav={QuantumFavoriteItemsPilot.LastFavoriteCount})");
            GUILayout.Label($"[actors_fill_visible] par={Interlocked.Read(ref ActorsFillVisiblePilot.ParallelRuns)} ({ActorsFillVisiblePilot.LastWallMs:F3}ms, vis={ActorsFillVisiblePilot.LastVisibleCount})");
            GUILayout.Label($"[fav_switcher_scan] itemPar={Interlocked.Read(ref FavSwitcherScanPilot.ItemParallelRuns)} ({FavSwitcherScanPilot.LastItemWallMs:F3}ms) | unitPar={Interlocked.Read(ref FavSwitcherScanPilot.UnitParallelRuns)}");
            GUILayout.Label($"[meta_history_collect] par={Interlocked.Read(ref MetaHistoryCollectPilot.ParallelRuns)} ({MetaHistoryCollectPilot.LastTotalMs:F3}ms, homeFix={MetaHistoryCollectPilot.LastHomeChecksMain})");
            GUILayout.Label($"[enemies_finder_fast] calls={Interlocked.Read(ref EnemiesFinderFastPilot.FastCalls)} | hits={Interlocked.Read(ref EnemiesFinderFastPilot.FastHits)} | misses={Interlocked.Read(ref EnemiesFinderFastPilot.FastMisses)}");
            GUILayout.Label($"[adaptive_fps] on={ModSettings.EnableAdaptiveFps} | boosted={AdaptiveFpsPilot.IsBoosted} | fps={AdaptiveFpsPilot.CurrentAppliedFps} | ema={AdaptiveFpsPilot.EmaFrameMs:F1}ms");
        }

        private static void DrawHotspotsTab(bool zh)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(zh ? "统计组：" : "Group:", GUILayout.Width(58f));
            for (int i = 0; i < BenchGroups.Length; i++)
            {
                if (GUILayout.Toggle(_groupIndex == i, BenchGroups[i], "Button"))
                {
                    _groupIndex = i;
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            List<BenchEntrySnapshot> entries = PerfCollector.GetTopEntries(BenchGroups[_groupIndex], 20);
            if (entries.Count == 0)
            {
                GUILayout.Label(zh ? "尚无采样数据（请确保游戏已载入世界并取消暂停）。" : "No samples yet. Load a world and unpause.");
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                BenchEntrySnapshot e = entries[i];
                GUILayout.Label($"{i + 1,2}. {e.Id,-28} avg={e.AvgMs,6:F3} ms  last={e.LatestMs,6:F3} ms  n={e.AvgCount}");
            }
        }

        private static void DrawPilotsTab(bool zh)
        {
            GUILayout.Label(zh ? "--- 功能状态与冲突自检 ---" : "--- Feature Status & Conflict Guard ---");
            FeatureRecord[] records = FeatureCircuitBreaker.GetSnapshot();
            for (int i = 0; i < records.Length; i++)
            {
                FeatureRecord r = records[i];
                string name = zh ? r.DisplayNameZh : r.DisplayNameEn;
                GUILayout.Label($"• {name}: [{r.Status}] (patches={r.AppliedPatchCount}, trips={r.TripCount})");
                if (!string.IsNullOrEmpty(r.ConflictDetails))
                {
                    GUILayout.Label("   Conflict: " + r.ConflictDetails);
                }
                if (!string.IsNullOrEmpty(r.LastError))
                {
                    GUILayout.Label("   LastError: " + r.LastError);
                }
            }

            GUILayout.Space(8f);
            GUILayout.Label(zh ? "--- 热开关与参数 ---" : "--- Live Toggles & Parameters ---");

            ModSettings.EnableAdaptiveParallel = GUILayout.Toggle(
                ModSettings.EnableAdaptiveParallel,
                zh ? "启用自适应并行调度（低批次数回退串行）" : "Enable Adaptive Parallel Scheduler");
            GUILayout.Label($"{(zh ? "最小并行批次数" : "Min Parallel Batches")}: {ModSettings.MinParallelBatches}");
            ModSettings.MinParallelBatches = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelBatches, 1f, 32f));

            GUILayout.Label($"{(zh ? "最大并行线程数（0=自动）" : "Max Parallel Threads (0=Auto)")}: {ModSettings.MaxParallelThreads}");
            ModSettings.MaxParallelThreads = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MaxParallelThreads, 0f, Mathf.Max(1, Environment.ProcessorCount)));

            GUILayout.Space(4f);
            ModSettings.EnableChunkBatches = GUILayout.Toggle(
                ModSettings.EnableChunkBatches,
                zh ? "开启原版 DebugOption.ChunkBatches" : "Enable Vanilla DebugOption.ChunkBatches");
            GUILayout.Label($"{(zh ? "区块批处理大小 (DEBUG_BATCH_SIZE)" : "Chunk Batch Size (DEBUG_BATCH_SIZE)")}: {ModSettings.ChunkBatchSize}");
            ModSettings.ChunkBatchSize = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.ChunkBatchSize, 4f, 1024f));

            GUILayout.Space(4f);
            ModSettings.EnableRegionPathCache = GUILayout.Toggle(
                ModSettings.EnableRegionPathCache,
                zh ? "启用区域寻路零分配缓存" : "Enable RegionPath Zero-Alloc Cache");
            GUILayout.Label($"{(zh ? "区域寻路缓存上限" : "RegionPath Cache Capacity")}: {ModSettings.RegionPathCacheCapacity}");
            ModSettings.RegionPathCacheCapacity = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.RegionPathCacheCapacity, 512f, 16384f));

            GUILayout.Space(4f);
            ModSettings.EnableMetaDirtyBuildings = GUILayout.Toggle(
                ModSettings.EnableMetaDirtyBuildings,
                zh ? "启用元对象脏建筑并行重建（City + Wild）" : "Enable Parallel Meta Dirty Buildings (City + Wild)");
            GUILayout.Label($"{(zh ? "并行城市最小阈值" : "Min Parallel Cities")}: {ModSettings.MinParallelCities}");
            ModSettings.MinParallelCities = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelCities, 2f, 32f));

            GUILayout.Space(4f);
            ModSettings.EnableMetaUnitsAndHouses = GUILayout.Toggle(
                ModSettings.EnableMetaUnitsAndHouses,
                zh ? "启用元对象单位与住房并行检查" : "Enable Parallel Meta Units & Houses Checks");
            GUILayout.Label($"{(zh ? "并行最小人口阈值" : "Min Parallel Meta Actors")}: {ModSettings.MinParallelMetaActors}");
            ModSettings.MinParallelMetaActors = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelMetaActors, 256f, 8192f));

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 空间索引子路径 (SimZones 1:1 开关) ---" : "--- SimZones Sub-Paths (1:1 Toggles) ---");

            ModSettings.EnableSimZonesBuildings = GUILayout.Toggle(
                ModSettings.EnableSimZonesBuildings,
                zh ? "空间索引脏区块建筑重建 (sim_zones_buildings)" : "SimZones Dirty-Chunk Buildings (sim_zones_buildings)");
            GUILayout.Label($"{(zh ? "脏区块并行最小阈值" : "Min Parallel Dirty Chunks")}: {ModSettings.MinParallelDirtyChunks}");
            ModSettings.MinParallelDirtyChunks = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelDirtyChunks, 4f, 256f));

            GUILayout.Space(4f);
            ModSettings.EnableSimZonesUnits = GUILayout.Toggle(
                ModSettings.EnableSimZonesUnits,
                zh ? "空间索引单位分区并行重建 (sim_zones_units)" : "SimZones Partitioned Parallel Units (sim_zones_units)");
            GUILayout.Label($"{(zh ? "空间索引并行最小人口阈值" : "Min Parallel SimZones Units")}: {ModSettings.MinParallelSimUnits}");
            ModSettings.MinParallelSimUnits = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelSimUnits, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableSimZonesClear = GUILayout.Toggle(
                ModSettings.EnableSimZonesClear,
                zh ? "空间索引格子/区块并行清理 (sim_zones_clear)" : "SimZones Parallel Tile & Chunk Clear (sim_zones_clear)");
            GUILayout.Label($"{(zh ? "并行清理最小格子阈值" : "Min Parallel Clear Tiles")}: {ModSettings.MinParallelClearTiles}");
            ModSettings.MinParallelClearTiles = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelClearTiles, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableSimZonesIslands = GUILayout.Toggle(
                ModSettings.EnableSimZonesIslands,
                zh ? "空间索引岛屿单位并行重算 (sim_zones_islands)" : "SimZones Parallel Island Actors (sim_zones_islands)");

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 渲染准备层子路径 (RenderingPrep 1:1 开关) ---" : "--- Rendering Prep Sub-Paths (1:1 Toggles) ---");

            ModSettings.EnableMapEdgesRedraw = GUILayout.Toggle(
                ModSettings.EnableMapEdgesRedraw,
                zh ? "小地图边缘重绘加速 (map_edges_redraw)" : "Minimap Edges Redraw (map_edges_redraw)");
            GUILayout.Label($"{(zh ? "边缘并行最小区块阈值" : "Min Parallel Edge Chunks")}: {ModSettings.MinParallelEdgeChunks}");
            ModSettings.MinParallelEdgeChunks = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelEdgeChunks, 4f, 256f));

            GUILayout.Space(4f);
            ModSettings.EnableMapUnitLayer = GUILayout.Toggle(
                ModSettings.EnableMapUnitLayer,
                zh ? "小地图单位层像素并行 (map_unit_layer)" : "Minimap Unit Layer Parallel (map_unit_layer)");
            GUILayout.Label($"{(zh ? "单位层并行最小人口阈值" : "Min Parallel UnitLayer Actors")}: {ModSettings.MinParallelUnitLayerActors}");
            ModSettings.MinParallelUnitLayerActors = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelUnitLayerActors, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableQsFamilyIcons = GUILayout.Toggle(
                ModSettings.EnableQsFamilyIcons,
                zh ? "家族物种图标并行预筛 (qs_family_icons)" : "Family Species Icons Filter (qs_family_icons)");
            GUILayout.Label($"{(zh ? "家族图标并行最小数量" : "Min Parallel Families")}: {ModSettings.MinParallelFamilies}");
            ModSettings.MinParallelFamilies = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelFamilies, 64f, 4096f));

            GUILayout.Space(4f);
            ModSettings.EnableQsFavoriteItems = GUILayout.Toggle(
                ModSettings.EnableQsFavoriteItems,
                zh ? "收藏物品图标并行预筛 (qs_favorite_items)" : "Favorite Items Filter (qs_favorite_items)");
            GUILayout.Label($"{(zh ? "收藏物品并行最小数量" : "Min Parallel Favorite Items")}: {ModSettings.MinParallelFavoriteItems}");
            ModSettings.MinParallelFavoriteItems = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelFavoriteItems, 128f, 8192f));

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 世界循环无损加速 (WorldTick 1:1 开关) ---" : "--- Lossless World Tick (WorldTick 1:1 Toggles) ---");

            ModSettings.EnableActorsFillVisible = GUILayout.Toggle(
                ModSettings.EnableActorsFillVisible,
                zh ? "可见单位列表并行构建 (actors_fill_visible)" : "Parallel Visible Actors (actors_fill_visible)");
            GUILayout.Label($"{(zh ? "可见列表并行最小人口阈值" : "Min Parallel Visible Actors")}: {ModSettings.MinParallelVisibleActors}");
            ModSettings.MinParallelVisibleActors = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelVisibleActors, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableFavSwitcherScan = GUILayout.Toggle(
                ModSettings.EnableFavSwitcherScan,
                zh ? "收藏按钮图标并行早停扫描 (fav_switcher_scan)" : "Favorite Switcher Scan (fav_switcher_scan)");
            GUILayout.Label($"{(zh ? "收藏扫描并行最小数量" : "Min Parallel Fav Scan")}: {ModSettings.MinParallelFavScan}");
            ModSettings.MinParallelFavScan = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelFavScan, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableMetaHistory = GUILayout.Toggle(
                ModSettings.EnableMetaHistory,
                zh ? "年度元对象历史单遍并行 (meta_history_collect)" : "Meta History Single-Pass (meta_history_collect)");
            GUILayout.Label($"{(zh ? "历史采集最小人口阈值" : "Min Parallel History Units")}: {ModSettings.MinParallelHistoryUnits}");
            ModSettings.MinParallelHistoryUnits = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.MinParallelHistoryUnits, 256f, 8192f));

            GUILayout.Space(4f);
            ModSettings.EnableEnemiesFinderFast = GUILayout.Toggle(
                ModSettings.EnableEnemiesFinderFast,
                zh ? "索敌空间缓存快速路径 (enemies_finder_fast)" : "EnemiesFinder Fast Cache (enemies_finder_fast)");

            GUILayout.Space(6f);
            GUILayout.Label(zh ? "--- 自适应帧率控制 (默认关闭) ---" : "--- Adaptive Frame Pacing (Default Off) ---");

            ModSettings.EnableAdaptiveFps = GUILayout.Toggle(
                ModSettings.EnableAdaptiveFps,
                zh ? "自适应帧率解锁 (adaptive_fps_unlock)" : "Adaptive FPS Unlock (adaptive_fps_unlock)");
            GUILayout.Label($"{(zh ? "自适应目标高刷上限" : "Adaptive Target High FPS")}: {ModSettings.AdaptiveFpsTarget}");
            ModSettings.AdaptiveFpsTarget = Mathf.RoundToInt(GUILayout.HorizontalSlider(ModSettings.AdaptiveFpsTarget, 60f, 240f));
        }

        private static void DrawBenchmarkTab(bool zh)
        {
            GUILayout.Label(zh
                ? "A/B/A 自动压测：A1(原版基线) -> B(当前启用试点) -> A2(恢复原版)\n每阶段预热 1.5s，采样 10s；期间自动延后 AutoSave。"
                : "A/B/A Benchmark: A1(Vanilla) -> B(Enabled Pilots) -> A2(Vanilla)\n1.5s warmup + 10s measure per phase; AutoSave postponed.");

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUI.enabled = !BenchmarkRunner.IsRunning;
            if (GUILayout.Button(zh ? "开始 A/B/A 压测" : "Start A/B/A Benchmark"))
            {
                BenchmarkRunner.Start();
            }
            GUI.enabled = BenchmarkRunner.IsRunning;
            if (GUILayout.Button(zh ? "取消" : "Cancel", GUILayout.Width(80f)))
            {
                BenchmarkRunner.Cancel();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label($"{(zh ? "当前阶段" : "Phase")}: {BenchmarkRunner.Phase} ({BenchmarkRunner.PhaseProgress * 100f:F0}%)");

            if (!string.IsNullOrEmpty(BenchmarkRunner.LastSummary))
            {
                GUILayout.Space(6f);
                GUILayout.Label(zh ? "--- 压测结果 ---" : "--- Benchmark Summary ---");
                GUILayout.TextArea(BenchmarkRunner.LastSummary, GUILayout.MinHeight(120f));
            }
        }
    }
}
