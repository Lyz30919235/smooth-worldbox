using System;
using System.Collections.Generic;
using System.Text;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Diagnostics
{
    public enum BenchmarkPhase
    {
        Idle,
        A1Warmup,
        A1Measure,
        BWarmup,
        BMeasure,
        A2Warmup,
        A2Measure,
        Completed
    }

    public sealed class PhaseResult
    {
        public string Name;
        public float AvgFrameMs;
        public float P95FrameMs;
        public float P99FrameMs;
        public double AvgActorsMs;
        public double AvgBuildingsMs;
        public double AvgMetaDirtyObjectsMs;
        public double AvgMetaDirtyUnitsMs;
        public double AvgMetaHousesMs;
        public double AvgMetaPrepMs;
        public double AvgMetaChainMs => AvgMetaDirtyObjectsMs + AvgMetaDirtyUnitsMs + AvgMetaHousesMs + AvgMetaPrepMs;
        public double AvgSimZonesMs;
        public double AvgSimCheckUnitsMs;
        public double AvgSimCheckBuildingsMs;
        public double AvgSimClearTilesMs;
        public double AvgSimClearChunksMs;
        public double AvgSimIslandsMs;
        public double AvgRedrawMiniMapMs;
        public double AvgMapLayersDrawMs;
        public double AvgQuantumSpritesMs;
        public double AvgQsFamilyIconsMs;
        public double AvgQsFavoriteItemsMs;
        public double AvgActorsFillVisibleMs;
        public double AvgCheckAnythingChangedMs;
        public double AvgUpdateMetaHistoryMs;
        public double AvgBldUpdateComponentsMs;
        public double AvgU5CurTileActionMs;
        public double AvgStatusesMs;
        public double AvgB3FindEnemyMs;
        public double AvgU10SmoothMoveMs;
        public double AvgMapLayersMs;
        public double AvgWorldBehMs;
        public double AvgActorsCount;
        public double AvgBuildingsCount;
        public double UsPerActorPerTick;
        public int SampleFrames;
    }

    public static class BenchmarkRunner
    {
        public const float DefaultWarmupSeconds = 1.5f;
        public const float DefaultMeasureSeconds = 10.0f;

        private static float _warmupSeconds = DefaultWarmupSeconds;
        private static float _measureSeconds = DefaultMeasureSeconds;
        private static readonly List<float> CurrentFrames = new List<float>(1024);
        private static double _sumActorsMs;
        private static double _sumBuildingsMs;
        private static double _sumMetaDirtyObjectsMs;
        private static double _sumMetaDirtyUnitsMs;
        private static double _sumMetaHousesMs;
        private static double _sumMetaPrepMs;
        private static double _sumSimZonesMs;
        private static double _sumSimCheckUnitsMs;
        private static double _sumSimCheckBuildingsMs;
        private static double _sumSimClearTilesMs;
        private static double _sumSimClearChunksMs;
        private static double _sumSimIslandsMs;
        private static double _sumRedrawMiniMapMs;
        private static double _sumMapLayersDrawMs;
        private static double _sumQuantumSpritesMs;
        private static double _sumQsFamilyIconsMs;
        private static double _sumQsFavoriteItemsMs;
        private static double _sumActorsFillVisibleMs;
        private static double _sumCheckAnythingChangedMs;
        private static double _sumUpdateMetaHistoryMs;
        private static double _sumBldUpdateComponentsMs;
        private static double _sumU5CurTileActionMs;
        private static double _sumStatusesMs;
        private static double _sumB3FindEnemyMs;
        private static double _sumU10SmoothMoveMs;
        private static double _sumMapLayersMs;
        private static double _sumWorldBehMs;
        private static double _sumActorsCount;
        private static double _sumBuildingsCount;
        private static int _metricSamples;
        private static float _phaseTimer;
        private static bool _benchAcquired;

        public static BenchmarkPhase Phase { get; private set; } = BenchmarkPhase.Idle;
        public static float PhaseProgress => GetPhaseDuration(Phase) > 0f ? Mathf.Clamp01(_phaseTimer / GetPhaseDuration(Phase)) : 0f;
        public static PhaseResult ResultA1 { get; private set; }
        public static PhaseResult ResultB { get; private set; }
        public static PhaseResult ResultA2 { get; private set; }
        public static string LastSummary { get; private set; }
        public static string BaselineHotspotsText { get; private set; }
        public static string PilotsHotspotsText { get; private set; }

        public static bool IsRunning =>
            Phase != BenchmarkPhase.Idle && Phase != BenchmarkPhase.Completed;

        public static void Initialize()
        {
            Phase = BenchmarkPhase.Idle;
            _phaseTimer = 0f;
            _benchAcquired = false;
            _warmupSeconds = DefaultWarmupSeconds;
            _measureSeconds = DefaultMeasureSeconds;
            BaselineHotspotsText = null;
            PilotsHotspotsText = null;
            ClearAccumulators();
        }

        public static void Start()
        {
            Start(DefaultWarmupSeconds, DefaultMeasureSeconds);
        }

        public static void Start(float warmupSeconds, float measureSeconds)
        {
            if (IsRunning)
            {
                return;
            }

            _warmupSeconds = Mathf.Max(0.5f, warmupSeconds);
            _measureSeconds = Mathf.Max(2.0f, measureSeconds);
            ResultA1 = null;
            ResultB = null;
            ResultA2 = null;
            LastSummary = null;
            BaselineHotspotsText = null;
            PilotsHotspotsText = null;
            ClearAccumulators();

            if (!_benchAcquired)
            {
                PerfCollector.AcquireBench();
                _benchAcquired = true;
            }

            EnterPhase(BenchmarkPhase.A1Warmup);
            SmoothWorldBoxMod.LogInfo("[Benchmark] Started A/B/A benchmark (SaveGuard active).");
        }

        public static void Cancel()
        {
            if (!IsRunning && !_benchAcquired)
            {
                return;
            }

            ModSettings.BenchmarkOverrideActive = false;
            ModSettings.BenchmarkPilotsEnabled = false;
            SmoothWorldBoxMod.SyncPilotStates();
            if (_benchAcquired)
            {
                PerfCollector.ReleaseBench();
                _benchAcquired = false;
            }

            Phase = BenchmarkPhase.Idle;
            _phaseTimer = 0f;
            ClearAccumulators();
        }

        public static void OnUpdate()
        {
            if (!IsRunning)
            {
                return;
            }

            // SaveGuard: postpone vanilla AutoSaveManager countdown without patching SaveManager.
            if (AutoSaveManager._time < 60f)
            {
                AutoSaveManager._time = 60f;
            }

            float dt = Time.unscaledDeltaTime;
            _phaseTimer += dt;

            if (IsMeasurePhase(Phase))
            {
                float ms = dt * 1000f;
                if (ms > 0f && ms < 5000f)
                {
                    CurrentFrames.Add(ms);
                }

                _sumActorsMs += PerfCollector.GetBenchLatestMs("actors", "game_total");
                _sumBuildingsMs += PerfCollector.GetBenchLatestMs("buildings", "game_total");
                _sumMetaDirtyObjectsMs += PerfCollector.GetBenchLatestMs("check_dirty_meta_objects", "game_total");
                _sumMetaDirtyUnitsMs += PerfCollector.GetBenchLatestMs("check_dirty_meta_units", "game_total");
                _sumMetaHousesMs += PerfCollector.GetBenchLatestMs("check_references_houses", "game_total");
                _sumMetaPrepMs += PerfCollector.GetBenchLatestMs("prepare_for_meta_checks", "game_total");
                _sumSimZonesMs += PerfCollector.GetBenchLatestMs("sim_zones", "game_total");
                _sumSimCheckUnitsMs += PerfCollector.GetBenchLatestMs("checkUnits", "sim_zones");
                _sumSimCheckBuildingsMs += PerfCollector.GetBenchLatestMs("checkBuildings", "sim_zones");
                _sumSimClearTilesMs += PerfCollector.GetBenchLatestMs("clear_tiles", "sim_zones");
                _sumSimClearChunksMs += PerfCollector.GetBenchLatestMs("clear_chunks", "sim_zones");
                _sumSimIslandsMs += PerfCollector.GetBenchLatestMs("islands.recalcActors", "sim_zones");
                _sumRedrawMiniMapMs += PerfCollector.GetBenchLatestMs("redraw_mini_map", "game_total");
                _sumMapLayersDrawMs += PerfCollector.GetBenchLatestMs("map_layers_draw", "game_total");
                _sumQuantumSpritesMs += PerfCollector.GetBenchLatestMs("quantum_sprites", "game_total");
                _sumQsFamilyIconsMs += PerfCollector.GetBenchLatestMs("family_species_icons", "quantum_sprites");
                _sumQsFavoriteItemsMs += PerfCollector.GetBenchLatestMs("favorites_items", "quantum_sprites");
                _sumActorsFillVisibleMs += PerfCollector.GetBenchLatestMs("actors_fill_visible", "game_total");
                _sumCheckAnythingChangedMs += PerfCollector.GetBenchLatestMs("check_anything_changed", "game_total");
                _sumUpdateMetaHistoryMs += PerfCollector.GetBenchLatestMs("update_meta_history", "game_total");
                _sumBldUpdateComponentsMs += PerfCollector.GetBenchLatestMs("update_components", "buildings");
                _sumU5CurTileActionMs += PerfCollector.GetBenchLatestMs("u5_curTileAction", "actors");
                _sumStatusesMs += PerfCollector.GetBenchLatestMs("stasuses", "game_total");
                _sumB3FindEnemyMs += PerfCollector.GetBenchLatestMs("b3_findEnemyTarget", "actors");
                _sumU10SmoothMoveMs += PerfCollector.GetBenchLatestMs("u10_checkSmoothMovement", "actors");
                _sumMapLayersMs += PerfCollector.GetBenchLatestMs("map_layers", "game_total");
                _sumWorldBehMs += PerfCollector.GetBenchLatestMs("world_beh", "game_total");
                _sumActorsCount += PerfCollector.GetActorCount();
                _sumBuildingsCount += PerfCollector.GetBuildingCount();
                _metricSamples++;
            }

            if (_phaseTimer < GetPhaseDuration(Phase))
            {
                return;
            }

            AdvancePhase();
        }

        private static void AdvancePhase()
        {
            switch (Phase)
            {
                case BenchmarkPhase.A1Warmup:
                    EnterPhase(BenchmarkPhase.A1Measure);
                    break;
                case BenchmarkPhase.A1Measure:
                    ResultA1 = FinalizePhase("A1 (Vanilla)");
                    BaselineHotspotsText = PerfCollector.BuildHotspotsSnapshotText("A1 Vanilla Baseline Hotspots");
                    EnterPhase(BenchmarkPhase.BWarmup);
                    break;
                case BenchmarkPhase.BWarmup:
                    EnterPhase(BenchmarkPhase.BMeasure);
                    break;
                case BenchmarkPhase.BMeasure:
                    ResultB = FinalizePhase("B (Pilots)");
                    PilotsHotspotsText = PerfCollector.BuildHotspotsSnapshotText("B Pilots Active Hotspots");
                    EnterPhase(BenchmarkPhase.A2Warmup);
                    break;
                case BenchmarkPhase.A2Warmup:
                    EnterPhase(BenchmarkPhase.A2Measure);
                    break;
                case BenchmarkPhase.A2Measure:
                    ResultA2 = FinalizePhase("A2 (Vanilla)");
                    CompleteBenchmark();
                    break;
            }
        }

        private static void EnterPhase(BenchmarkPhase next)
        {
            Phase = next;
            _phaseTimer = 0f;
            ClearAccumulators();

            bool isB = next == BenchmarkPhase.BWarmup || next == BenchmarkPhase.BMeasure;
            ModSettings.BenchmarkOverrideActive = true;
            ModSettings.BenchmarkPilotsEnabled = isB;
            SmoothWorldBoxMod.SyncPilotStates();
        }

        private static void CompleteBenchmark()
        {
            ModSettings.BenchmarkOverrideActive = false;
            ModSettings.BenchmarkPilotsEnabled = false;
            SmoothWorldBoxMod.SyncPilotStates();
            if (_benchAcquired)
            {
                PerfCollector.ReleaseBench();
                _benchAcquired = false;
            }

            Phase = BenchmarkPhase.Completed;
            _phaseTimer = 0f;
            LastSummary = BuildSummary();
            SmoothWorldBoxMod.LogInfo("[Benchmark] Completed:\n" + LastSummary);
        }

        private static PhaseResult FinalizePhase(string name)
        {
            PhaseResult res = new PhaseResult
            {
                Name = name,
                SampleFrames = CurrentFrames.Count
            };

            if (CurrentFrames.Count > 0)
            {
                float sum = 0f;
                for (int i = 0; i < CurrentFrames.Count; i++)
                {
                    sum += CurrentFrames[i];
                }
                res.AvgFrameMs = sum / CurrentFrames.Count;
                CurrentFrames.Sort();
                res.P95FrameMs = CurrentFrames[Mathf.Clamp((int)((CurrentFrames.Count - 1) * 0.95f), 0, CurrentFrames.Count - 1)];
                res.P99FrameMs = CurrentFrames[Mathf.Clamp((int)((CurrentFrames.Count - 1) * 0.99f), 0, CurrentFrames.Count - 1)];
            }

            if (_metricSamples > 0)
            {
                res.AvgActorsMs = _sumActorsMs / _metricSamples;
                res.AvgBuildingsMs = _sumBuildingsMs / _metricSamples;
                res.AvgMetaDirtyObjectsMs = _sumMetaDirtyObjectsMs / _metricSamples;
                res.AvgMetaDirtyUnitsMs = _sumMetaDirtyUnitsMs / _metricSamples;
                res.AvgMetaHousesMs = _sumMetaHousesMs / _metricSamples;
                res.AvgMetaPrepMs = _sumMetaPrepMs / _metricSamples;
                res.AvgSimZonesMs = _sumSimZonesMs / _metricSamples;
                res.AvgSimCheckUnitsMs = _sumSimCheckUnitsMs / _metricSamples;
                res.AvgSimCheckBuildingsMs = _sumSimCheckBuildingsMs / _metricSamples;
                res.AvgSimClearTilesMs = _sumSimClearTilesMs / _metricSamples;
                res.AvgSimClearChunksMs = _sumSimClearChunksMs / _metricSamples;
                res.AvgSimIslandsMs = _sumSimIslandsMs / _metricSamples;
                res.AvgRedrawMiniMapMs = _sumRedrawMiniMapMs / _metricSamples;
                res.AvgMapLayersDrawMs = _sumMapLayersDrawMs / _metricSamples;
                res.AvgQuantumSpritesMs = _sumQuantumSpritesMs / _metricSamples;
                res.AvgQsFamilyIconsMs = _sumQsFamilyIconsMs / _metricSamples;
                res.AvgQsFavoriteItemsMs = _sumQsFavoriteItemsMs / _metricSamples;
                res.AvgActorsFillVisibleMs = _sumActorsFillVisibleMs / _metricSamples;
                res.AvgCheckAnythingChangedMs = _sumCheckAnythingChangedMs / _metricSamples;
                res.AvgUpdateMetaHistoryMs = _sumUpdateMetaHistoryMs / _metricSamples;
                res.AvgBldUpdateComponentsMs = _sumBldUpdateComponentsMs / _metricSamples;
                res.AvgU5CurTileActionMs = _sumU5CurTileActionMs / _metricSamples;
                res.AvgStatusesMs = _sumStatusesMs / _metricSamples;
                res.AvgB3FindEnemyMs = _sumB3FindEnemyMs / _metricSamples;
                res.AvgU10SmoothMoveMs = _sumU10SmoothMoveMs / _metricSamples;
                res.AvgMapLayersMs = _sumMapLayersMs / _metricSamples;
                res.AvgWorldBehMs = _sumWorldBehMs / _metricSamples;
                res.AvgActorsCount = _sumActorsCount / _metricSamples;
                res.AvgBuildingsCount = _sumBuildingsCount / _metricSamples;
                res.UsPerActorPerTick = res.AvgActorsCount > 0.5
                    ? (res.AvgActorsMs * 1000.0 / res.AvgActorsCount)
                    : 0.0;
            }

            return res;
        }

        private static string BuildSummary()
        {
            if (ResultA1 == null || ResultB == null || ResultA2 == null)
            {
                return "(incomplete)";
            }

            double baseFrame = (ResultA1.AvgFrameMs + ResultA2.AvgFrameMs) * 0.5;
            double baseActors = (ResultA1.AvgActorsMs + ResultA2.AvgActorsMs) * 0.5;
            double baseNorm = (ResultA1.UsPerActorPerTick + ResultA2.UsPerActorPerTick) * 0.5;
            double baseMetaTotal = (ResultA1.AvgMetaChainMs + ResultA2.AvgMetaChainMs) * 0.5;
            double baseMetaObj = (ResultA1.AvgMetaDirtyObjectsMs + ResultA2.AvgMetaDirtyObjectsMs) * 0.5;
            double baseMetaUnits = (ResultA1.AvgMetaDirtyUnitsMs + ResultA2.AvgMetaDirtyUnitsMs) * 0.5;
            double baseMetaHouses = (ResultA1.AvgMetaHousesMs + ResultA2.AvgMetaHousesMs) * 0.5;
            double baseMetaPrep = (ResultA1.AvgMetaPrepMs + ResultA2.AvgMetaPrepMs) * 0.5;
            double baseSimZones = (ResultA1.AvgSimZonesMs + ResultA2.AvgSimZonesMs) * 0.5;
            double baseSimUnits = (ResultA1.AvgSimCheckUnitsMs + ResultA2.AvgSimCheckUnitsMs) * 0.5;
            double baseSimBld = (ResultA1.AvgSimCheckBuildingsMs + ResultA2.AvgSimCheckBuildingsMs) * 0.5;
            double baseSimTiles = (ResultA1.AvgSimClearTilesMs + ResultA2.AvgSimClearTilesMs) * 0.5;
            double baseSimChunks = (ResultA1.AvgSimClearChunksMs + ResultA2.AvgSimClearChunksMs) * 0.5;
            double baseSimIslands = (ResultA1.AvgSimIslandsMs + ResultA2.AvgSimIslandsMs) * 0.5;
            double baseRedraw = (ResultA1.AvgRedrawMiniMapMs + ResultA2.AvgRedrawMiniMapMs) * 0.5;
            double baseLayers = (ResultA1.AvgMapLayersDrawMs + ResultA2.AvgMapLayersDrawMs) * 0.5;
            double baseQs = (ResultA1.AvgQuantumSpritesMs + ResultA2.AvgQuantumSpritesMs) * 0.5;
            double baseQsFam = (ResultA1.AvgQsFamilyIconsMs + ResultA2.AvgQsFamilyIconsMs) * 0.5;
            double baseQsFav = (ResultA1.AvgQsFavoriteItemsMs + ResultA2.AvgQsFavoriteItemsMs) * 0.5;
            double baseFv = (ResultA1.AvgActorsFillVisibleMs + ResultA2.AvgActorsFillVisibleMs) * 0.5;
            double baseCac = (ResultA1.AvgCheckAnythingChangedMs + ResultA2.AvgCheckAnythingChangedMs) * 0.5;
            double baseHist = (ResultA1.AvgUpdateMetaHistoryMs + ResultA2.AvgUpdateMetaHistoryMs) * 0.5;
            double baseBComp = (ResultA1.AvgBldUpdateComponentsMs + ResultA2.AvgBldUpdateComponentsMs) * 0.5;
            double baseU5 = (ResultA1.AvgU5CurTileActionMs + ResultA2.AvgU5CurTileActionMs) * 0.5;
            double baseStat = (ResultA1.AvgStatusesMs + ResultA2.AvgStatusesMs) * 0.5;
            double baseB3 = (ResultA1.AvgB3FindEnemyMs + ResultA2.AvgB3FindEnemyMs) * 0.5;
            double baseU10 = (ResultA1.AvgU10SmoothMoveMs + ResultA2.AvgU10SmoothMoveMs) * 0.5;
            double baseML = (ResultA1.AvgMapLayersMs + ResultA2.AvgMapLayersMs) * 0.5;
            double baseWB = (ResultA1.AvgWorldBehMs + ResultA2.AvgWorldBehMs) * 0.5;

            double frameDelta = baseFrame > 0.0001 ? ((ResultB.AvgFrameMs - baseFrame) / baseFrame) * 100.0 : 0.0;
            double actorsDelta = baseActors > 0.0001 ? ((ResultB.AvgActorsMs - baseActors) / baseActors) * 100.0 : 0.0;
            double normDelta = baseNorm > 0.0001 ? ((ResultB.UsPerActorPerTick - baseNorm) / baseNorm) * 100.0 : 0.0;
            double metaTotalDelta = baseMetaTotal > 0.0001 ? ((ResultB.AvgMetaChainMs - baseMetaTotal) / baseMetaTotal) * 100.0 : 0.0;
            double metaObjDelta = baseMetaObj > 0.0001 ? ((ResultB.AvgMetaDirtyObjectsMs - baseMetaObj) / baseMetaObj) * 100.0 : 0.0;
            double metaUnitsDelta = baseMetaUnits > 0.0001 ? ((ResultB.AvgMetaDirtyUnitsMs - baseMetaUnits) / baseMetaUnits) * 100.0 : 0.0;
            double metaHousesDelta = baseMetaHouses > 0.0001 ? ((ResultB.AvgMetaHousesMs - baseMetaHouses) / baseMetaHouses) * 100.0 : 0.0;
            double metaPrepDelta = baseMetaPrep > 0.0001 ? ((ResultB.AvgMetaPrepMs - baseMetaPrep) / baseMetaPrep) * 100.0 : 0.0;
            double simZonesDelta = baseSimZones > 0.0001 ? ((ResultB.AvgSimZonesMs - baseSimZones) / baseSimZones) * 100.0 : 0.0;
            double simUnitsDelta = baseSimUnits > 0.0001 ? ((ResultB.AvgSimCheckUnitsMs - baseSimUnits) / baseSimUnits) * 100.0 : 0.0;
            double simBldDelta = baseSimBld > 0.0001 ? ((ResultB.AvgSimCheckBuildingsMs - baseSimBld) / baseSimBld) * 100.0 : 0.0;
            double simTilesDelta = baseSimTiles > 0.0001 ? ((ResultB.AvgSimClearTilesMs - baseSimTiles) / baseSimTiles) * 100.0 : 0.0;
            double simChunksDelta = baseSimChunks > 0.0001 ? ((ResultB.AvgSimClearChunksMs - baseSimChunks) / baseSimChunks) * 100.0 : 0.0;
            double simIslandsDelta = baseSimIslands > 0.0001 ? ((ResultB.AvgSimIslandsMs - baseSimIslands) / baseSimIslands) * 100.0 : 0.0;
            double redrawDelta = baseRedraw > 0.0001 ? ((ResultB.AvgRedrawMiniMapMs - baseRedraw) / baseRedraw) * 100.0 : 0.0;
            double layersDelta = baseLayers > 0.0001 ? ((ResultB.AvgMapLayersDrawMs - baseLayers) / baseLayers) * 100.0 : 0.0;
            double qsDelta = baseQs > 0.0001 ? ((ResultB.AvgQuantumSpritesMs - baseQs) / baseQs) * 100.0 : 0.0;
            double qsFamDelta = baseQsFam > 0.0001 ? ((ResultB.AvgQsFamilyIconsMs - baseQsFam) / baseQsFam) * 100.0 : 0.0;
            double qsFavDelta = baseQsFav > 0.0001 ? ((ResultB.AvgQsFavoriteItemsMs - baseQsFav) / baseQsFav) * 100.0 : 0.0;
            double fvDelta = baseFv > 0.0001 ? ((ResultB.AvgActorsFillVisibleMs - baseFv) / baseFv) * 100.0 : 0.0;
            double cacDelta = baseCac > 0.0001 ? ((ResultB.AvgCheckAnythingChangedMs - baseCac) / baseCac) * 100.0 : 0.0;
            double histDelta = baseHist > 0.0001 ? ((ResultB.AvgUpdateMetaHistoryMs - baseHist) / baseHist) * 100.0 : 0.0;
            double bCompDelta = baseBComp > 0.0001 ? ((ResultB.AvgBldUpdateComponentsMs - baseBComp) / baseBComp) * 100.0 : 0.0;
            double u5Delta = baseU5 > 0.0001 ? ((ResultB.AvgU5CurTileActionMs - baseU5) / baseU5) * 100.0 : 0.0;
            double statDelta = baseStat > 0.0001 ? ((ResultB.AvgStatusesMs - baseStat) / baseStat) * 100.0 : 0.0;
            double b3Delta = baseB3 > 0.0001 ? ((ResultB.AvgB3FindEnemyMs - baseB3) / baseB3) * 100.0 : 0.0;
            double u10Delta = baseU10 > 0.0001 ? ((ResultB.AvgU10SmoothMoveMs - baseU10) / baseU10) * 100.0 : 0.0;
            double mlDelta = baseML > 0.0001 ? ((ResultB.AvgMapLayersMs - baseML) / baseML) * 100.0 : 0.0;
            double wbDelta = baseWB > 0.0001 ? ((ResultB.AvgWorldBehMs - baseWB) / baseWB) * 100.0 : 0.0;

            double minPop = Math.Min(ResultA1.AvgActorsCount, Math.Min(ResultB.AvgActorsCount, ResultA2.AvgActorsCount));
            double maxPop = Math.Max(ResultA1.AvgActorsCount, Math.Max(ResultB.AvgActorsCount, ResultA2.AvgActorsCount));
            bool popDriftWarn = maxPop > 10.0 && (maxPop - minPop) / maxPop > 0.10;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"A1: frame={ResultA1.AvgFrameMs:F2}ms (P95={ResultA1.P95FrameMs:F2}), actors={ResultA1.AvgActorsMs:F3}ms, metaChain={ResultA1.AvgMetaChainMs:F3}ms [obj={ResultA1.AvgMetaDirtyObjectsMs:F3}, units={ResultA1.AvgMetaDirtyUnitsMs:F3}, houses={ResultA1.AvgMetaHousesMs:F3}, prep={ResultA1.AvgMetaPrepMs:F3}], simZones={ResultA1.AvgSimZonesMs:F3}ms/f [units={ResultA1.AvgSimCheckUnitsMs:F2}, bld={ResultA1.AvgSimCheckBuildingsMs:F2}, tiles={ResultA1.AvgSimClearTilesMs:F2}, chunks={ResultA1.AvgSimClearChunksMs:F2}, isl={ResultA1.AvgSimIslandsMs:F2}], render=[minimap={ResultA1.AvgRedrawMiniMapMs:F3}, layers={ResultA1.AvgMapLayersDrawMs:F3}, qs={ResultA1.AvgQuantumSpritesMs:F3} (fam={ResultA1.AvgQsFamilyIconsMs:F3}, fav={ResultA1.AvgQsFavoriteItemsMs:F3})], pop={ResultA1.AvgActorsCount:F0}, bld={ResultA1.AvgBuildingsCount:F0}, norm={ResultA1.UsPerActorPerTick:F2}us/actor");
            sb.AppendLine($"B : frame={ResultB.AvgFrameMs:F2}ms (P95={ResultB.P95FrameMs:F2}), actors={ResultB.AvgActorsMs:F3}ms, metaChain={ResultB.AvgMetaChainMs:F3}ms [obj={ResultB.AvgMetaDirtyObjectsMs:F3}, units={ResultB.AvgMetaDirtyUnitsMs:F3}, houses={ResultB.AvgMetaHousesMs:F3}, prep={ResultB.AvgMetaPrepMs:F3}], simZones={ResultB.AvgSimZonesMs:F3}ms/f [units={ResultB.AvgSimCheckUnitsMs:F2}, bld={ResultB.AvgSimCheckBuildingsMs:F2}, tiles={ResultB.AvgSimClearTilesMs:F2}, chunks={ResultB.AvgSimClearChunksMs:F2}, isl={ResultB.AvgSimIslandsMs:F2}], render=[minimap={ResultB.AvgRedrawMiniMapMs:F3}, layers={ResultB.AvgMapLayersDrawMs:F3}, qs={ResultB.AvgQuantumSpritesMs:F3} (fam={ResultB.AvgQsFamilyIconsMs:F3}, fav={ResultB.AvgQsFavoriteItemsMs:F3})], pop={ResultB.AvgActorsCount:F0}, bld={ResultB.AvgBuildingsCount:F0}, norm={ResultB.UsPerActorPerTick:F2}us/actor");
            sb.AppendLine($"A2: frame={ResultA2.AvgFrameMs:F2}ms (P95={ResultA2.P95FrameMs:F2}), actors={ResultA2.AvgActorsMs:F3}ms, metaChain={ResultA2.AvgMetaChainMs:F3}ms [obj={ResultA2.AvgMetaDirtyObjectsMs:F3}, units={ResultA2.AvgMetaDirtyUnitsMs:F3}, houses={ResultA2.AvgMetaHousesMs:F3}, prep={ResultA2.AvgMetaPrepMs:F3}], simZones={ResultA2.AvgSimZonesMs:F3}ms/f [units={ResultA2.AvgSimCheckUnitsMs:F2}, bld={ResultA2.AvgSimCheckBuildingsMs:F2}, tiles={ResultA2.AvgSimClearTilesMs:F2}, chunks={ResultA2.AvgSimClearChunksMs:F2}, isl={ResultA2.AvgSimIslandsMs:F2}], render=[minimap={ResultA2.AvgRedrawMiniMapMs:F3}, layers={ResultA2.AvgMapLayersDrawMs:F3}, qs={ResultA2.AvgQuantumSpritesMs:F3} (fam={ResultA2.AvgQsFamilyIconsMs:F3}, fav={ResultA2.AvgQsFavoriteItemsMs:F3})], pop={ResultA2.AvgActorsCount:F0}, bld={ResultA2.AvgBuildingsCount:F0}, norm={ResultA2.UsPerActorPerTick:F2}us/actor");
            sb.AppendLine($"Delta B vs avg(A1,A2): frame={frameDelta:+0.0;-0.0;0.0}% ({ResultB.AvgFrameMs - baseFrame:+0.00;-0.00;0.00}ms), actors={actorsDelta:+0.0;-0.0;0.0}%, norm={normDelta:+0.0;-0.0;0.0}%");
            sb.AppendLine($"Delta MetaChain: total={metaTotalDelta:+0.0;-0.0;0.0}% ({ResultB.AvgMetaChainMs - baseMetaTotal:+0.000;-0.000;0.000}ms) | obj={metaObjDelta:+0.0;-0.0;0.0}%, units={metaUnitsDelta:+0.0;-0.0;0.0}%, houses={metaHousesDelta:+0.0;-0.0;0.0}%, prep={metaPrepDelta:+0.0;-0.0;0.0}%");
            sb.AppendLine($"Delta SimZones: total={simZonesDelta:+0.0;-0.0;0.0}% ({ResultB.AvgSimZonesMs - baseSimZones:+0.000;-0.000;0.000}ms/f) | units={simUnitsDelta:+0.0;-0.0;0.0}%, bld={simBldDelta:+0.0;-0.0;0.0}%, tiles={simTilesDelta:+0.0;-0.0;0.0}%, chunks={simChunksDelta:+0.0;-0.0;0.0}%, isl={simIslandsDelta:+0.0;-0.0;0.0}%");
            sb.AppendLine($"Delta RenderPrep: minimap={redrawDelta:+0.0;-0.0;0.0}% ({ResultB.AvgRedrawMiniMapMs - baseRedraw:+0.000;-0.000;0.000}ms/f), layers={layersDelta:+0.0;-0.0;0.0}% ({ResultB.AvgMapLayersDrawMs - baseLayers:+0.000;-0.000;0.000}ms/f), qs={qsDelta:+0.0;-0.0;0.0}% ({ResultB.AvgQuantumSpritesMs - baseQs:+0.000;-0.000;0.000}ms/f) | fam={qsFamDelta:+0.0;-0.0;0.0}% ({ResultB.AvgQsFamilyIconsMs - baseQsFam:+0.000;-0.000;0.000}ms/f), fav={qsFavDelta:+0.0;-0.0;0.0}% ({ResultB.AvgQsFavoriteItemsMs - baseQsFav:+0.000;-0.000;0.000}ms/f)");
            sb.AppendLine($"WorldTick [A1/B/A2]: fv={ResultA1.AvgActorsFillVisibleMs:F3}/{ResultB.AvgActorsFillVisibleMs:F3}/{ResultA2.AvgActorsFillVisibleMs:F3}, cac={ResultA1.AvgCheckAnythingChangedMs:F3}/{ResultB.AvgCheckAnythingChangedMs:F3}/{ResultA2.AvgCheckAnythingChangedMs:F3}, hist={ResultA1.AvgUpdateMetaHistoryMs:F3}/{ResultB.AvgUpdateMetaHistoryMs:F3}/{ResultA2.AvgUpdateMetaHistoryMs:F3}, bComp={ResultA1.AvgBldUpdateComponentsMs:F3}/{ResultB.AvgBldUpdateComponentsMs:F3}/{ResultA2.AvgBldUpdateComponentsMs:F3}, u5={ResultA1.AvgU5CurTileActionMs:F3}/{ResultB.AvgU5CurTileActionMs:F3}/{ResultA2.AvgU5CurTileActionMs:F3}, stat={ResultA1.AvgStatusesMs:F3}/{ResultB.AvgStatusesMs:F3}/{ResultA2.AvgStatusesMs:F3}, b3={ResultA1.AvgB3FindEnemyMs:F3}/{ResultB.AvgB3FindEnemyMs:F3}/{ResultA2.AvgB3FindEnemyMs:F3}");
            sb.AppendLine($"Delta WorldTick: fv={fvDelta:+0.0;-0.0;0.0}% ({ResultB.AvgActorsFillVisibleMs - baseFv:+0.000;-0.000;0.000}ms/f), cac={cacDelta:+0.0;-0.0;0.0}% ({ResultB.AvgCheckAnythingChangedMs - baseCac:+0.000;-0.000;0.000}ms/f), hist={histDelta:+0.0;-0.0;0.0}% ({ResultB.AvgUpdateMetaHistoryMs - baseHist:+0.000;-0.000;0.000}ms/f), bComp={bCompDelta:+0.0;-0.0;0.0}% ({ResultB.AvgBldUpdateComponentsMs - baseBComp:+0.000;-0.000;0.000}ms/f), u5={u5Delta:+0.0;-0.0;0.0}% ({ResultB.AvgU5CurTileActionMs - baseU5:+0.000;-0.000;0.000}ms/f), stat={statDelta:+0.0;-0.0;0.0}% ({ResultB.AvgStatusesMs - baseStat:+0.000;-0.000;0.000}ms/f), b3={b3Delta:+0.0;-0.0;0.0}% ({ResultB.AvgB3FindEnemyMs - baseB3:+0.000;-0.000;0.000}ms/f)");
            sb.AppendLine($"V07 [A1/B/A2]: u10={ResultA1.AvgU10SmoothMoveMs:F3}/{ResultB.AvgU10SmoothMoveMs:F3}/{ResultA2.AvgU10SmoothMoveMs:F3}, mapL={ResultA1.AvgMapLayersMs:F3}/{ResultB.AvgMapLayersMs:F3}/{ResultA2.AvgMapLayersMs:F3}, worldBeh={ResultA1.AvgWorldBehMs:F3}/{ResultB.AvgWorldBehMs:F3}/{ResultA2.AvgWorldBehMs:F3}");
            sb.AppendLine($"Delta V07: u10={u10Delta:+0.0;-0.0;0.0}% ({ResultB.AvgU10SmoothMoveMs - baseU10:+0.000;-0.000;0.000}ms/f), mapL={mlDelta:+0.0;-0.0;0.0}% ({ResultB.AvgMapLayersMs - baseML:+0.000;-0.000;0.000}ms/f), worldBeh={wbDelta:+0.0;-0.0;0.0}% ({ResultB.AvgWorldBehMs - baseWB:+0.000;-0.000;0.000}ms/f)");
            if (popDriftWarn)
            {
                sb.AppendLine("WARNING: Population drifted >10% across phases; rely primarily on normalized us/actor metric.");
            }
            return sb.ToString();
        }

        private static bool IsMeasurePhase(BenchmarkPhase p)
        {
            return p == BenchmarkPhase.A1Measure
                || p == BenchmarkPhase.BMeasure
                || p == BenchmarkPhase.A2Measure;
        }

        private static float GetPhaseDuration(BenchmarkPhase p)
        {
            switch (p)
            {
                case BenchmarkPhase.A1Warmup:
                case BenchmarkPhase.BWarmup:
                case BenchmarkPhase.A2Warmup:
                    return _warmupSeconds;
                case BenchmarkPhase.A1Measure:
                case BenchmarkPhase.BMeasure:
                case BenchmarkPhase.A2Measure:
                    return _measureSeconds;
                default:
                    return 0f;
            }
        }

        private static void ClearAccumulators()
        {
            CurrentFrames.Clear();
            _sumActorsMs = 0.0;
            _sumBuildingsMs = 0.0;
            _sumMetaDirtyObjectsMs = 0.0;
            _sumMetaDirtyUnitsMs = 0.0;
            _sumMetaHousesMs = 0.0;
            _sumMetaPrepMs = 0.0;
            _sumSimZonesMs = 0.0;
            _sumSimCheckUnitsMs = 0.0;
            _sumSimCheckBuildingsMs = 0.0;
            _sumSimClearTilesMs = 0.0;
            _sumSimClearChunksMs = 0.0;
            _sumSimIslandsMs = 0.0;
            _sumRedrawMiniMapMs = 0.0;
            _sumMapLayersDrawMs = 0.0;
            _sumQuantumSpritesMs = 0.0;
            _sumQsFamilyIconsMs = 0.0;
            _sumQsFavoriteItemsMs = 0.0;
            _sumActorsFillVisibleMs = 0.0;
            _sumCheckAnythingChangedMs = 0.0;
            _sumUpdateMetaHistoryMs = 0.0;
            _sumBldUpdateComponentsMs = 0.0;
            _sumU5CurTileActionMs = 0.0;
            _sumStatusesMs = 0.0;
            _sumB3FindEnemyMs = 0.0;
            _sumU10SmoothMoveMs = 0.0;
            _sumMapLayersMs = 0.0;
            _sumWorldBehMs = 0.0;
            _sumActorsCount = 0.0;
            _sumBuildingsCount = 0.0;
            _metricSamples = 0;
        }
    }
}
