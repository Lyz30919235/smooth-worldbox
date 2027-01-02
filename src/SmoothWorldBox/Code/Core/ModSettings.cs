using System;
using NeoModLoader.api;

namespace SmoothWorldBox.Core
{
    public static class ModSettings
    {
        public static bool UseChineseUI = true;

        public static bool EnableAdaptiveParallel = true;
        public static int MinParallelBatches = 4;
        public static int MaxParallelThreads = 0;

        public static bool EnableChunkBatches = false;
        public static int ChunkBatchSize = 128;

        public static bool EnableRegionPathCache = true;
        public static int RegionPathCacheCapacity = 4096;

        public static bool EnableMetaDirtyBuildings = true;
        public static int MinParallelCities = 4;

        public static bool EnableMetaUnitsAndHouses = true;
        public static int MinParallelMetaActors = 1024;

        public static bool EnableSimZonesBuildings = true;
        public static int MinParallelDirtyChunks = 32;

        public static bool EnableSimZonesUnits = true;
        public static int MinParallelSimUnits = 1024;

        public static bool EnableSimZonesClear = true;
        public static int MinParallelClearTiles = 1024;

        public static bool EnableSimZonesIslands = true;

        public static bool EnableMapEdgesRedraw = true;
        public static int MinParallelEdgeChunks = 16;

        public static bool EnableMapUnitLayer = true;
        public static int MinParallelUnitLayerActors = 1024;

        public static bool EnableQsFamilyIcons = true;
        public static int MinParallelFamilies = 256;

        public static bool EnableQsFavoriteItems = true;
        public static int MinParallelFavoriteItems = 512;

        public static bool EnableActorsFillVisible = true;
        public static int MinParallelVisibleActors = 1024;

        public static bool EnableFavSwitcherScan = true;
        public static int MinParallelFavScan = 1024;

        public static bool EnableMetaHistory = true;
        public static int MinParallelHistoryUnits = 1024;

        public static bool EnableEnemiesFinderFast = true;

        public static bool EnableActorTileActionFast = true;

        public static bool EnableStatusUpdateFast = true;
        public static int MinParallelStatuses = 1024;

        public static bool EnableBuildingsComponentsFast = true;

        public static bool EnableSmoothMovementFast = true;

        public static bool EnableMetaDirtyUnitsFast = true;
        public static int MinParallelDirtyUnitsActors = 1024;

        public static bool EnableMapLayersFast = true;

        public static bool EnableMinimapDirtyUpload = true;

        public static bool EnableAdaptiveFps = false;
        public static int AdaptiveFpsTarget = 120;

        // Temporary override used strictly by BenchmarkRunner A/B/A phases.
        public static bool BenchmarkOverrideActive;
        public static bool BenchmarkPilotsEnabled;

        public static bool EffectiveAdaptiveParallel =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableAdaptiveParallel) : EnableAdaptiveParallel;

        public static bool EffectiveChunkBatches =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableChunkBatches) : EnableChunkBatches;

        public static bool EffectiveRegionPathCache =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableRegionPathCache) : EnableRegionPathCache;

        public static bool EffectiveMetaDirtyBuildings =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMetaDirtyBuildings) : EnableMetaDirtyBuildings;

        public static bool EffectiveMetaUnitsAndHouses =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMetaUnitsAndHouses) : EnableMetaUnitsAndHouses;

        public static bool EffectiveSimZonesBuildings =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableSimZonesBuildings) : EnableSimZonesBuildings;

        public static bool EffectiveSimZonesUnits =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableSimZonesUnits) : EnableSimZonesUnits;

        public static bool EffectiveSimZonesClear =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableSimZonesClear) : EnableSimZonesClear;

        public static bool EffectiveSimZonesIslands =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableSimZonesIslands) : EnableSimZonesIslands;

        public static bool EffectiveMapEdgesRedraw =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMapEdgesRedraw) : EnableMapEdgesRedraw;

        public static bool EffectiveMapUnitLayer =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMapUnitLayer) : EnableMapUnitLayer;

        public static bool EffectiveQsFamilyIcons =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableQsFamilyIcons) : EnableQsFamilyIcons;

        public static bool EffectiveQsFavoriteItems =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableQsFavoriteItems) : EnableQsFavoriteItems;

        public static bool EffectiveActorsFillVisible =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableActorsFillVisible) : EnableActorsFillVisible;

        public static bool EffectiveFavSwitcherScan =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableFavSwitcherScan) : EnableFavSwitcherScan;

        public static bool EffectiveMetaHistory =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMetaHistory) : EnableMetaHistory;

        public static bool EffectiveEnemiesFinderFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableEnemiesFinderFast) : EnableEnemiesFinderFast;

        public static bool EffectiveActorTileActionFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableActorTileActionFast) : EnableActorTileActionFast;

        public static bool EffectiveStatusUpdateFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableStatusUpdateFast) : EnableStatusUpdateFast;

        public static bool EffectiveBuildingsComponentsFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableBuildingsComponentsFast) : EnableBuildingsComponentsFast;

        public static bool EffectiveSmoothMovementFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableSmoothMovementFast) : EnableSmoothMovementFast;

        public static bool EffectiveMetaDirtyUnitsFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMetaDirtyUnitsFast) : EnableMetaDirtyUnitsFast;

        public static bool EffectiveMapLayersFast =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMapLayersFast) : EnableMapLayersFast;

        public static bool EffectiveMinimapDirtyUpload =>
            BenchmarkOverrideActive ? (BenchmarkPilotsEnabled && EnableMinimapDirtyUpload) : EnableMinimapDirtyUpload;

        public static void LoadFrom(ModConfig config)
        {
            if (config == null)
            {
                return;
            }

            UseChineseUI = ReadBool(config, "Diagnostics", "swb_use_chinese_ui", UseChineseUI);

            EnableAdaptiveParallel = ReadBool(config, "Pilots", "swb_enable_adaptive_parallel", EnableAdaptiveParallel);
            MinParallelBatches = ClampInt(ReadInt(config, "Pilots", "swb_min_parallel_batches", MinParallelBatches), 1, 32);
            MaxParallelThreads = ClampInt(ReadInt(config, "Pilots", "swb_max_parallel_threads", MaxParallelThreads), 0, Math.Max(1, Environment.ProcessorCount));

            EnableChunkBatches = ReadBool(config, "Pilots", "swb_enable_chunk_batches", EnableChunkBatches);
            ChunkBatchSize = ClampInt(ReadInt(config, "Pilots", "swb_chunk_batch_size", ChunkBatchSize), 4, 1024);

            EnableRegionPathCache = ReadBool(config, "Pilots", "swb_enable_region_path_cache", EnableRegionPathCache);
            RegionPathCacheCapacity = ClampInt(ReadInt(config, "Pilots", "swb_region_path_cache_cap", RegionPathCacheCapacity), 512, 16384);

            EnableMetaDirtyBuildings = ReadBool(config, "Pilots", "swb_enable_meta_dirty_buildings", EnableMetaDirtyBuildings);
            MinParallelCities = ClampInt(ReadInt(config, "Pilots", "swb_min_parallel_cities", MinParallelCities), 2, 32);

            EnableMetaUnitsAndHouses = ReadBool(config, "Pilots", "swb_enable_meta_units_and_houses", EnableMetaUnitsAndHouses);
            MinParallelMetaActors = ClampInt(ReadInt(config, "Pilots", "swb_min_parallel_meta_actors", MinParallelMetaActors), 256, 8192);

            EnableSimZonesBuildings = ReadBool(config, "SimZones", "swb_enable_sim_zones_buildings", EnableSimZonesBuildings);
            MinParallelDirtyChunks = ClampInt(ReadInt(config, "SimZones", "swb_min_parallel_dirty_chunks", MinParallelDirtyChunks), 4, 256);

            EnableSimZonesUnits = ReadBool(config, "SimZones", "swb_enable_sim_zones_units", EnableSimZonesUnits);
            MinParallelSimUnits = ClampInt(ReadInt(config, "SimZones", "swb_min_parallel_sim_units", MinParallelSimUnits), 256, 8192);

            EnableSimZonesClear = ReadBool(config, "SimZones", "swb_enable_sim_zones_clear", EnableSimZonesClear);
            MinParallelClearTiles = ClampInt(ReadInt(config, "SimZones", "swb_min_parallel_clear_tiles", MinParallelClearTiles), 256, 8192);

            EnableSimZonesIslands = ReadBool(config, "SimZones", "swb_enable_sim_zones_islands", EnableSimZonesIslands);

            EnableMapEdgesRedraw = ReadBool(config, "RenderingPrep", "swb_enable_map_edges_redraw", EnableMapEdgesRedraw);
            MinParallelEdgeChunks = ClampInt(ReadInt(config, "RenderingPrep", "swb_min_parallel_edge_chunks", MinParallelEdgeChunks), 4, 256);

            EnableMapUnitLayer = ReadBool(config, "RenderingPrep", "swb_enable_map_unit_layer", EnableMapUnitLayer);
            MinParallelUnitLayerActors = ClampInt(ReadInt(config, "RenderingPrep", "swb_min_parallel_unit_layer_actors", MinParallelUnitLayerActors), 256, 8192);

            EnableQsFamilyIcons = ReadBool(config, "RenderingPrep", "swb_enable_qs_family_icons", EnableQsFamilyIcons);
            MinParallelFamilies = ClampInt(ReadInt(config, "RenderingPrep", "swb_min_parallel_families", MinParallelFamilies), 64, 4096);

            EnableQsFavoriteItems = ReadBool(config, "RenderingPrep", "swb_enable_qs_favorite_items", EnableQsFavoriteItems);
            MinParallelFavoriteItems = ClampInt(ReadInt(config, "RenderingPrep", "swb_min_parallel_favorite_items", MinParallelFavoriteItems), 128, 8192);

            EnableActorsFillVisible = ReadBool(config, "WorldTick", "swb_enable_actors_fill_visible", EnableActorsFillVisible);
            MinParallelVisibleActors = ClampInt(ReadInt(config, "WorldTick", "swb_min_parallel_visible_actors", MinParallelVisibleActors), 256, 8192);

            EnableFavSwitcherScan = ReadBool(config, "WorldTick", "swb_enable_fav_switcher_scan", EnableFavSwitcherScan);
            MinParallelFavScan = ClampInt(ReadInt(config, "WorldTick", "swb_min_parallel_fav_scan", MinParallelFavScan), 256, 8192);

            EnableMetaHistory = ReadBool(config, "WorldTick", "swb_enable_meta_history", EnableMetaHistory);
            MinParallelHistoryUnits = ClampInt(ReadInt(config, "WorldTick", "swb_min_parallel_history_units", MinParallelHistoryUnits), 256, 8192);

            EnableEnemiesFinderFast = ReadBool(config, "WorldTick", "swb_enable_enemies_finder_fast", EnableEnemiesFinderFast);

            EnableActorTileActionFast = ReadBool(config, "WorldTick", "swb_enable_actor_tile_action_fast", EnableActorTileActionFast);

            EnableStatusUpdateFast = ReadBool(config, "WorldTick", "swb_enable_status_update_fast", EnableStatusUpdateFast);
            MinParallelStatuses = ClampInt(ReadInt(config, "WorldTick", "swb_min_parallel_statuses", MinParallelStatuses), 256, 8192);

            EnableBuildingsComponentsFast = ReadBool(config, "WorldTick", "swb_enable_buildings_components_fast", EnableBuildingsComponentsFast);

            EnableSmoothMovementFast = ReadBool(config, "WorldTick", "swb_enable_smooth_movement_fast", EnableSmoothMovementFast);
            EnableMetaDirtyUnitsFast = ReadBool(config, "WorldTick", "swb_enable_meta_dirty_units_fast", EnableMetaDirtyUnitsFast);
            MinParallelDirtyUnitsActors = ClampInt(ReadInt(config, "WorldTick", "swb_min_parallel_dirty_units_actors", MinParallelDirtyUnitsActors), 256, 8192);
            EnableMapLayersFast = ReadBool(config, "RenderingPrep", "swb_enable_map_layers_fast", EnableMapLayersFast);
            EnableMinimapDirtyUpload = ReadBool(config, "RenderingPrep", "swb_enable_minimap_dirty_upload", EnableMinimapDirtyUpload);

            EnableAdaptiveFps = ReadBool(config, "FramePacing", "swb_enable_adaptive_fps", EnableAdaptiveFps);
            AdaptiveFpsTarget = ClampInt(ReadInt(config, "FramePacing", "swb_adaptive_fps_target", AdaptiveFpsTarget), 60, 240);
        }

        public static void OnUseChineseUiChanged(bool value) => UseChineseUI = value;
        public static void OnAdaptiveParallelChanged(bool value) => EnableAdaptiveParallel = value;
        public static void OnMinParallelBatchesChanged(int value) => MinParallelBatches = ClampInt(value, 1, 32);
        public static void OnMaxParallelThreadsChanged(int value) => MaxParallelThreads = ClampInt(value, 0, Math.Max(1, Environment.ProcessorCount));
        public static void OnChunkBatchesChanged(bool value) => EnableChunkBatches = value;
        public static void OnChunkBatchSizeChanged(int value) => ChunkBatchSize = ClampInt(value, 4, 1024);
        public static void OnRegionPathCacheChanged(bool value) => EnableRegionPathCache = value;
        public static void OnRegionPathCacheCapChanged(int value) => RegionPathCacheCapacity = ClampInt(value, 512, 16384);
        public static void OnMetaDirtyBuildingsChanged(bool value) => EnableMetaDirtyBuildings = value;
        public static void OnMinParallelCitiesChanged(int value) => MinParallelCities = ClampInt(value, 2, 32);
        public static void OnMetaUnitsAndHousesChanged(bool value) => EnableMetaUnitsAndHouses = value;
        public static void OnMinParallelMetaActorsChanged(int value) => MinParallelMetaActors = ClampInt(value, 256, 8192);
        public static void OnSimZonesBuildingsChanged(bool value) => EnableSimZonesBuildings = value;
        public static void OnMinParallelDirtyChunksChanged(int value) => MinParallelDirtyChunks = ClampInt(value, 4, 256);
        public static void OnSimZonesUnitsChanged(bool value) => EnableSimZonesUnits = value;
        public static void OnMinParallelSimUnitsChanged(int value) => MinParallelSimUnits = ClampInt(value, 256, 8192);
        public static void OnSimZonesClearChanged(bool value) => EnableSimZonesClear = value;
        public static void OnMinParallelClearTilesChanged(int value) => MinParallelClearTiles = ClampInt(value, 256, 8192);
        public static void OnSimZonesIslandsChanged(bool value) => EnableSimZonesIslands = value;
        public static void OnMapEdgesRedrawChanged(bool value) => EnableMapEdgesRedraw = value;
        public static void OnMinParallelEdgeChunksChanged(int value) => MinParallelEdgeChunks = ClampInt(value, 4, 256);
        public static void OnMapUnitLayerChanged(bool value) => EnableMapUnitLayer = value;
        public static void OnMinParallelUnitLayerActorsChanged(int value) => MinParallelUnitLayerActors = ClampInt(value, 256, 8192);
        public static void OnQsFamilyIconsChanged(bool value) => EnableQsFamilyIcons = value;
        public static void OnMinParallelFamiliesChanged(int value) => MinParallelFamilies = ClampInt(value, 64, 4096);
        public static void OnQsFavoriteItemsChanged(bool value) => EnableQsFavoriteItems = value;
        public static void OnMinParallelFavoriteItemsChanged(int value) => MinParallelFavoriteItems = ClampInt(value, 128, 8192);
        public static void OnActorsFillVisibleChanged(bool value) => EnableActorsFillVisible = value;
        public static void OnMinParallelVisibleActorsChanged(int value) => MinParallelVisibleActors = ClampInt(value, 256, 8192);
        public static void OnFavSwitcherScanChanged(bool value) => EnableFavSwitcherScan = value;
        public static void OnMinParallelFavScanChanged(int value) => MinParallelFavScan = ClampInt(value, 256, 8192);
        public static void OnMetaHistoryChanged(bool value) => EnableMetaHistory = value;
        public static void OnMinParallelHistoryUnitsChanged(int value) => MinParallelHistoryUnits = ClampInt(value, 256, 8192);
        public static void OnEnemiesFinderFastChanged(bool value) => EnableEnemiesFinderFast = value;
        public static void OnActorTileActionFastChanged(bool value) => EnableActorTileActionFast = value;
        public static void OnStatusUpdateFastChanged(bool value) => EnableStatusUpdateFast = value;
        public static void OnMinParallelStatusesChanged(int value) => MinParallelStatuses = ClampInt(value, 256, 8192);
        public static void OnBuildingsComponentsFastChanged(bool value) => EnableBuildingsComponentsFast = value;
        public static void OnSmoothMovementFastChanged(bool value) => EnableSmoothMovementFast = value;
        public static void OnMetaDirtyUnitsFastChanged(bool value) => EnableMetaDirtyUnitsFast = value;
        public static void OnMinParallelDirtyUnitsActorsChanged(int value) => MinParallelDirtyUnitsActors = ClampInt(value, 256, 8192);
        public static void OnMapLayersFastChanged(bool value) => EnableMapLayersFast = value;
        public static void OnMinimapDirtyUploadChanged(bool value) => EnableMinimapDirtyUpload = value;
        public static void OnAdaptiveFpsChanged(bool value) => EnableAdaptiveFps = value;
        public static void OnAdaptiveFpsTargetChanged(int value) => AdaptiveFpsTarget = ClampInt(value, 60, 240);

        public static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static bool ReadBool(ModConfig config, string group, string id, bool fallback)
        {
            try
            {
                if (config[group] != null && config[group].TryGetValue(id, out ModConfigItem item) && item != null)
                {
                    return item.BoolVal;
                }
            }
            catch
            {
                // Keep fallback on missing group or malformed user config.
            }
            return fallback;
        }

        private static int ReadInt(ModConfig config, string group, string id, int fallback)
        {
            try
            {
                if (config[group] != null && config[group].TryGetValue(id, out ModConfigItem item) && item != null)
                {
                    return item.IntVal;
                }
            }
            catch
            {
                // Keep fallback on missing group or malformed user config.
            }
            return fallback;
        }
    }
}
