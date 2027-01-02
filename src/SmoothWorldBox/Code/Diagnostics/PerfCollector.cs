using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using SmoothWorldBox.Core;
using SmoothWorldBox.Pilots;
using UnityEngine;

namespace SmoothWorldBox.Diagnostics
{
    public struct BenchEntrySnapshot
    {
        public string Id;
        public double AvgMs;
        public double LatestMs;
        public long AvgCount;
    }

    public struct ParallelTelemetrySnapshot
    {
        public double LastParallelWallMs;
        public double LastApplyResultsMs;
        public int LastBatchCount;
        public long ParallelRuns;
        public long SerialFallbackRuns;
    }

    public static class PerfCollector
    {
        private const int FrameBufferSize = 180;

        private static readonly float[] FrameMsBuffer = new float[FrameBufferSize];
        private static readonly float[] SortScratch = new float[FrameBufferSize];
        private static int _frameIndex;
        private static int _frameCount;

        private static int _benchRefCount;
        private static bool _benchSavedPriorState;

        private static double _actorsParallelWallMs;
        private static double _actorsApplyResultsMs;
        private static int _actorsLastBatchCount;
        private static long _actorsParallelRuns;
        private static long _actorsSerialFallbackRuns;

        private static double _buildingsParallelWallMs;
        private static double _buildingsApplyResultsMs;
        private static int _buildingsLastBatchCount;
        private static long _buildingsParallelRuns;
        private static long _buildingsSerialFallbackRuns;

        public static float AvgFrameMs { get; private set; }
        public static float P95FrameMs { get; private set; }
        public static float P99FrameMs { get; private set; }
        public static float AvgFps => AvgFrameMs > 0.001f ? 1000f / AvgFrameMs : 0f;

        public static long RegionCacheHits;
        public static long RegionCacheMisses;
        public static long RegionCacheEvictions;

        public static void Initialize()
        {
            _frameIndex = 0;
            _frameCount = 0;
            _benchRefCount = 0;
            _benchSavedPriorState = false;
            AvgFrameMs = 0f;
            P95FrameMs = 0f;
            P99FrameMs = 0f;
        }

        public static void Shutdown()
        {
            if (_benchRefCount > 0)
            {
                Bench.bench_enabled = _benchSavedPriorState;
                _benchRefCount = 0;
            }
        }

        public static void AcquireBench()
        {
            if (_benchRefCount == 0)
            {
                _benchSavedPriorState = Bench.bench_enabled;
                Bench.bench_enabled = true;
            }
            _benchRefCount++;
        }

        public static void ReleaseBench()
        {
            if (_benchRefCount <= 0)
            {
                return;
            }

            _benchRefCount--;
            if (_benchRefCount == 0)
            {
                Bench.bench_enabled = _benchSavedPriorState;
            }
        }

        public static void OnUpdate()
        {
            float dtMs = Time.unscaledDeltaTime * 1000f;
            if (dtMs <= 0f || dtMs > 5000f)
            {
                return;
            }

            FrameMsBuffer[_frameIndex] = dtMs;
            _frameIndex = (_frameIndex + 1) % FrameBufferSize;
            if (_frameCount < FrameBufferSize)
            {
                _frameCount++;
            }

            if (_frameIndex % 15 == 0 || _frameCount < 15)
            {
                RecomputeFramePercentiles();
            }
        }

        public static void RecordJobManagerTelemetry(
            string benchmarkId,
            double parallelWallMs,
            double applyResultsMs,
            int batchCount,
            bool usedParallel)
        {
            if (benchmarkId == "actors")
            {
                _actorsParallelWallMs = parallelWallMs;
                _actorsApplyResultsMs = applyResultsMs;
                _actorsLastBatchCount = batchCount;
                if (usedParallel)
                    Interlocked.Increment(ref _actorsParallelRuns);
                else
                    Interlocked.Increment(ref _actorsSerialFallbackRuns);
            }
            else if (benchmarkId == "buildings")
            {
                _buildingsParallelWallMs = parallelWallMs;
                _buildingsApplyResultsMs = applyResultsMs;
                _buildingsLastBatchCount = batchCount;
                if (usedParallel)
                    Interlocked.Increment(ref _buildingsParallelRuns);
                else
                    Interlocked.Increment(ref _buildingsSerialFallbackRuns);
            }
        }

        public static ParallelTelemetrySnapshot GetTelemetry(string benchmarkId)
        {
            if (benchmarkId == "actors")
            {
                return new ParallelTelemetrySnapshot
                {
                    LastParallelWallMs = _actorsParallelWallMs,
                    LastApplyResultsMs = _actorsApplyResultsMs,
                    LastBatchCount = _actorsLastBatchCount,
                    ParallelRuns = Interlocked.Read(ref _actorsParallelRuns),
                    SerialFallbackRuns = Interlocked.Read(ref _actorsSerialFallbackRuns)
                };
            }

            return new ParallelTelemetrySnapshot
            {
                LastParallelWallMs = _buildingsParallelWallMs,
                LastApplyResultsMs = _buildingsApplyResultsMs,
                LastBatchCount = _buildingsLastBatchCount,
                ParallelRuns = Interlocked.Read(ref _buildingsParallelRuns),
                SerialFallbackRuns = Interlocked.Read(ref _buildingsSerialFallbackRuns)
            };
        }

        public static int GetActorCount()
        {
            return World.world?.units != null ? World.world.units.Count : 0;
        }

        public static int GetBuildingCount()
        {
            return World.world?.buildings != null ? World.world.buildings.Count : 0;
        }

        public static double GetBenchAverageMs(string id, string groupId)
        {
            double sec = Bench.getBenchResultAsDouble(id, groupId, pAverage: true);
            return sec < 0.0 ? 0.0 : sec * 1000.0;
        }

        public static double GetBenchLatestMs(string id, string groupId)
        {
            double sec = Bench.getBenchResultAsDouble(id, groupId, pAverage: false);
            return sec < 0.0 ? 0.0 : sec * 1000.0;
        }

        public static List<BenchEntrySnapshot> GetTopEntries(string groupId, int limit)
        {
            List<BenchEntrySnapshot> list = new List<BenchEntrySnapshot>();
            if (Bench.dict == null || !Bench.dict.TryGetValue(groupId, out BenchmarkGroup group) || group?.dict_data == null)
            {
                return list;
            }

            foreach (KeyValuePair<string, ToolBenchmarkData> kv in group.dict_data)
            {
                ToolBenchmarkData data = kv.Value;
                if (data == null)
                {
                    continue;
                }

                double avgMs = data.getAverage() * 1000.0;
                double latestMs = data.latest_result * 1000.0;
                if (avgMs <= 0.0001 && latestMs <= 0.0001)
                {
                    continue;
                }

                list.Add(new BenchEntrySnapshot
                {
                    Id = kv.Key,
                    AvgMs = avgMs,
                    LatestMs = latestMs,
                    AvgCount = data.getAverageCount()
                });
            }

            list.Sort((a, b) => b.AvgMs.CompareTo(a.AvgMs));
            if (list.Count > limit)
            {
                list.RemoveRange(limit, list.Count - limit);
            }
            return list;
        }

        public static string BuildReportText()
        {
            StringBuilder sb = new StringBuilder(4096);
            sb.AppendLine("=== SmoothWorldBox v0.9.0 Diagnostic Report ===");
            sb.AppendLine($"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Game Version: {(string.IsNullOrEmpty(Config.versionCodeText) ? "(empty)" : Config.versionCodeText)} | Unity: {Application.unityVersion}");
            sb.AppendLine($"CPU Cores: {Environment.ProcessorCount} | ParallelOptions.MaxDegree: {(World.world?.parallel_options != null ? World.world.parallel_options.MaxDegreeOfParallelism.ToString() : "n/a")}");
            sb.AppendLine($"DebugOption: ParallelJobsUpdater={DebugConfig.isOn(DebugOption.ParallelJobsUpdater)}, ParallelChunks={DebugConfig.isOn(DebugOption.ParallelChunks)}, ChunkBatches={DebugConfig.isOn(DebugOption.ChunkBatches)}, DEBUG_BATCH_SIZE={ParallelHelper.DEBUG_BATCH_SIZE}");

            int actors = GetActorCount();
            int buildings = GetBuildingCount();
            double actorsMs = GetBenchAverageMs("actors", "game_total");
            double usPerActor = actors > 0 ? (actorsMs * 1000.0 / actors) : 0.0;
            string speedLabel = Config.time_scale_asset != null
                ? $"{Config.time_scale_asset.id} (ticks={Config.time_scale_asset.ticks}, mult={Config.time_scale_asset.multiplier})"
                : "n/a";
            sb.AppendLine($"TimeScale: {speedLabel} | Paused: {Config.paused}");
            sb.AppendLine($"World: Actors={actors}, Buildings={buildings}");
            int mapW = MapBox.width;
            int mapH = MapBox.height;
            int chunkCount = World.world?.map_chunk_manager?.chunks != null ? World.world.map_chunk_manager.chunks.Length : 0;
            sb.AppendLine($"MapSize: {mapW}x{mapH} (chunks={chunkCount})");
            sb.AppendLine($"Frame: Avg={AvgFrameMs:F2} ms ({AvgFps:F1} FPS), P95={P95FrameMs:F2} ms, P99={P99FrameMs:F2} ms");
            sb.AppendLine($"Actors step: {actorsMs:F3} ms ({usPerActor:F2} us/actor/tick)");

            ParallelTelemetrySnapshot at = GetTelemetry("actors");
            ParallelTelemetrySnapshot bt = GetTelemetry("buildings");
            sb.AppendLine($"Telemetry [actors]: parallelWall={at.LastParallelWallMs:F3} ms, apply={at.LastApplyResultsMs:F3} ms, batches={at.LastBatchCount}, parallelRuns={at.ParallelRuns}, serialFallback={at.SerialFallbackRuns}");
            sb.AppendLine($"Telemetry [buildings]: parallelWall={bt.LastParallelWallMs:F3} ms, apply={bt.LastApplyResultsMs:F3} ms, batches={bt.LastBatchCount}, parallelRuns={bt.ParallelRuns}, serialFallback={bt.SerialFallbackRuns}");
            sb.AppendLine($"RegionPathCache: hits={Interlocked.Read(ref RegionCacheHits)}, misses={Interlocked.Read(ref RegionCacheMisses)}, evictions={Interlocked.Read(ref RegionCacheEvictions)}");
            sb.AppendLine($"MetaDirtyBuildings: cityInc={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityIncrementalRuns)} (cities={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityIncrementalCitiesProcessed)}), cityFullFb={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityFullFallbackRuns)}, cityPar={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityParallelRuns)} (last={MetaDirtyBuildingsParallel.LastCityWallMs:F3}ms, fixes={Interlocked.Read(ref MetaDirtyBuildingsParallel.CityDeferredKingdomFixes)}, fb={Interlocked.Read(ref MetaDirtyBuildingsParallel.CitySerialFallbacks)}), wildPar={Interlocked.Read(ref MetaDirtyBuildingsParallel.WildParallelRuns)} (last={MetaDirtyBuildingsParallel.LastWildWallMs:F3}ms, fb={Interlocked.Read(ref MetaDirtyBuildingsParallel.WildSerialFallbacks)})");
            sb.AppendLine($"MetaUnitsAndHouses: housesPar={Interlocked.Read(ref MetaUnitsAndHousesParallel.HousesParallelRuns)} (last={MetaUnitsAndHousesParallel.LastHousesWallMs:F3}ms, fb={Interlocked.Read(ref MetaUnitsAndHousesParallel.HousesSerialFallbacks)}), prepPar={Interlocked.Read(ref MetaUnitsAndHousesParallel.PrepParallelRuns)} (last={MetaUnitsAndHousesParallel.LastPrepWallMs:F3}ms, fb={Interlocked.Read(ref MetaUnitsAndHousesParallel.PrepSerialFallbacks)})");
            sb.AppendLine($"SimZonesBuildings: fast={Interlocked.Read(ref SimZonesBuildingsPilot.DirtyChunkFastRuns)}, par={Interlocked.Read(ref SimZonesBuildingsPilot.ParallelRuns)} (last={SimZonesBuildingsPilot.LastWallMs:F3}ms, dirtyChunks={SimZonesBuildingsPilot.LastDirtyChunks}, bld={SimZonesBuildingsPilot.LastProcessedBuildings})");
            sb.AppendLine($"SimZonesUnits: par={Interlocked.Read(ref SimZonesUnitsPilot.ParallelRuns)} (last={SimZonesUnitsPilot.LastWallMs:F3}ms, units={SimZonesUnitsPilot.LastUnitsProcessed}, fb={Interlocked.Read(ref SimZonesUnitsPilot.SerialFallbacks)})");
            sb.AppendLine($"SimZonesClear: tilesPar={Interlocked.Read(ref SimZonesClearPilot.TileParallelRuns)} (last={SimZonesClearPilot.LastTileClearMs:F3}ms, fb={Interlocked.Read(ref SimZonesClearPilot.TileSerialFallbacks)}), chunksPar={Interlocked.Read(ref SimZonesClearPilot.ChunkParallelRuns)} (last={SimZonesClearPilot.LastChunkClearMs:F3}ms, fb={Interlocked.Read(ref SimZonesClearPilot.ChunkSerialFallbacks)})");
            sb.AppendLine($"SimZonesIslands: par={Interlocked.Read(ref SimZonesIslandsPilot.ParallelRuns)} (last={SimZonesIslandsPilot.LastWallMs:F3}ms, fb={Interlocked.Read(ref SimZonesIslandsPilot.SerialFallbacks)})");
            sb.AppendLine($"MapEdgesRedraw: inc={Interlocked.Read(ref MapEdgesRedrawPilot.IncrementalTileRuns)}, par={Interlocked.Read(ref MapEdgesRedrawPilot.ParallelRuns)} (last={MapEdgesRedrawPilot.LastWallMs:F3}ms, chunks={MapEdgesRedrawPilot.LastChunkCount}), serial={Interlocked.Read(ref MapEdgesRedrawPilot.SerialRuns)}, emptySkip={Interlocked.Read(ref MapEdgesRedrawPilot.EmptySkips)}, up=[zero:{Interlocked.Read(ref MapEdgesRedrawPilot.ZeroChangeSkips)}, sparse:{Interlocked.Read(ref MapEdgesRedrawPilot.SparseUploads)}, rect:{Interlocked.Read(ref MapEdgesRedrawPilot.SubRectUploads)}, full:{Interlocked.Read(ref MapEdgesRedrawPilot.FullUploads)}]");
            sb.AppendLine($"MapUnitLayer: par={Interlocked.Read(ref MapUnitLayerPilot.ParallelRuns)} (last={MapUnitLayerPilot.LastWallMs:F3}ms, actors={MapUnitLayerPilot.LastActorsProcessed}, fb={Interlocked.Read(ref MapUnitLayerPilot.SerialFallbacks)})");
            sb.AppendLine($"QsFamilyIcons: par={Interlocked.Read(ref QuantumFamilyIconsPilot.ParallelRuns)} (last={QuantumFamilyIconsPilot.LastWallMs:F3}ms, visible={QuantumFamilyIconsPilot.LastVisibleCount}, fb={Interlocked.Read(ref QuantumFamilyIconsPilot.SerialFallbacks)})");
            sb.AppendLine($"QsFavoriteItems: par={Interlocked.Read(ref QuantumFavoriteItemsPilot.ParallelRuns)} (last={QuantumFavoriteItemsPilot.LastWallMs:F3}ms, fav={QuantumFavoriteItemsPilot.LastFavoriteCount}, fb={Interlocked.Read(ref QuantumFavoriteItemsPilot.SerialFallbacks)})");
            sb.AppendLine($"ActorsFillVisible: par={Interlocked.Read(ref ActorsFillVisiblePilot.ParallelRuns)} (last={ActorsFillVisiblePilot.LastWallMs:F3}ms, actors={ActorsFillVisiblePilot.LastActorsProcessed}, vis={ActorsFillVisiblePilot.LastVisibleCount}, fb={Interlocked.Read(ref ActorsFillVisiblePilot.SerialFallbacks)})");
            sb.AppendLine($"FavSwitcherScan: itemPar={Interlocked.Read(ref FavSwitcherScanPilot.ItemParallelRuns)} (ser={Interlocked.Read(ref FavSwitcherScanPilot.ItemSerialRuns)}, last={FavSwitcherScanPilot.LastItemWallMs:F3}ms), unitPar={Interlocked.Read(ref FavSwitcherScanPilot.UnitParallelRuns)} (ser={Interlocked.Read(ref FavSwitcherScanPilot.UnitSerialRuns)}, last={FavSwitcherScanPilot.LastUnitWallMs:F3}ms)");
            sb.AppendLine($"MetaHistoryCollect: par={Interlocked.Read(ref MetaHistoryCollectPilot.ParallelRuns)} (last={MetaHistoryCollectPilot.LastTotalMs:F3}ms, homeFixes={MetaHistoryCollectPilot.LastHomeChecksMain}, fb={Interlocked.Read(ref MetaHistoryCollectPilot.SerialFallbacks)})");
            sb.AppendLine($"EnemiesFinderFast: calls={Interlocked.Read(ref EnemiesFinderFastPilot.FastCalls)}, hits={Interlocked.Read(ref EnemiesFinderFastPilot.FastHits)}, misses={Interlocked.Read(ref EnemiesFinderFastPilot.FastMisses)}, lastClear={EnemiesFinderFastPilot.LastClearMs:F3}ms");
            sb.AppendLine($"ActorTileActionFast: calls={Interlocked.Read(ref ActorTileActionFastPilot.FastCalls)}, skip={Interlocked.Read(ref ActorTileActionFastPilot.SkippedNoop)}, hits={Interlocked.Read(ref ActorTileActionFastPilot.FallbackHits)}");
            sb.AppendLine($"StatusUpdateFast: single={Interlocked.Read(ref StatusUpdateFastPilot.SinglePassRuns)}, par={Interlocked.Read(ref StatusUpdateFastPilot.ParallelRuns)}, skipDead={Interlocked.Read(ref StatusUpdateFastPilot.CheckDeadSkipped)}, lastCnt={Interlocked.Read(ref StatusUpdateFastPilot.LastCount)}");
            sb.AppendLine($"BuildingComponentsFast: calls={Interlocked.Read(ref BuildingComponentsFastPilot.FastCalls)}, emptySkip={Interlocked.Read(ref BuildingComponentsFastPilot.EmptyBatchSkips)}, rebuilds={Interlocked.Read(ref BuildingComponentsFastPilot.CacheRebuilds)}, sleepSkip={Interlocked.Read(ref BuildingComponentsFastPilot.SleepingSkippedOnRebuild)}, dispatched={Interlocked.Read(ref BuildingComponentsFastPilot.ActiveDispatched)}, wake={Interlocked.Read(ref BuildingComponentsFastPilot.WakeEvents)}");
            sb.AppendLine($"SmoothMovementFast: calls={Interlocked.Read(ref SmoothMovementFastPilot.FastCalls)}, interp={Interlocked.Read(ref SmoothMovementFastPilot.FastInterpCount)}, crossFb={Interlocked.Read(ref SmoothMovementFastPilot.CrossFallbackCount)}, skip={Interlocked.Read(ref SmoothMovementFastPilot.SkippedCount)}");
            sb.AppendLine($"MetaDirtyUnitsFast: calls={Interlocked.Read(ref MetaDirtyUnitsFastPilot.FastCalls)}, zeroSkip={Interlocked.Read(ref MetaDirtyUnitsFastPilot.ZeroDirtySkips)}, par={Interlocked.Read(ref MetaDirtyUnitsFastPilot.ParallelRuns)}, ser={Interlocked.Read(ref MetaDirtyUnitsFastPilot.SerialRuns)}, mgrs={Interlocked.Read(ref MetaDirtyUnitsFastPilot.TotalDirtyMgrsProcessed)}, last={MetaDirtyUnitsFastPilot.LastWallMs:F3}ms");
            sb.AppendLine($"MapLayersFast: zeroSkip={Interlocked.Read(ref MapLayersFastPilot.ZeroChangeSkips)}, sparse={Interlocked.Read(ref MapLayersFastPilot.SparseUploads)}, rect={Interlocked.Read(ref MapLayersFastPilot.SubRectUploads)}, full={Interlocked.Read(ref MapLayersFastPilot.FullUploads)}");
            sb.AppendLine($"MinimapDirtyUpload: calls={Interlocked.Read(ref MinimapDirtyUploadPilot.Calls)}, zeroSkip={Interlocked.Read(ref MinimapDirtyUploadPilot.ZeroChangeSkips)}, sparse={Interlocked.Read(ref MinimapDirtyUploadPilot.SparseUploads)}, rect={Interlocked.Read(ref MinimapDirtyUploadPilot.SubRectUploads)}, full={Interlocked.Read(ref MinimapDirtyUploadPilot.FullUploads)}");
            sb.AppendLine($"SimZonesClearSync: chunkPar={SimZonesClearPilot.ChunkParallelRuns}, fastSynced={SimZonesClearPilot.FastSyncedChunkClears}");
            sb.AppendLine($"MapUnitLayerRaw: par={MapUnitLayerPilot.ParallelRuns}, serialInc={MapUnitLayerPilot.SerialIncrementalRuns}, rawUp={MapUnitLayerPilot.RawDirtyUploads}, zeroSkip={MapUnitLayerPilot.ZeroDiffSkips}, full={MapUnitLayerPilot.FullUploads}");
            sb.AppendLine($"MapLayersFastRaw: rawSparse={MapLayersFastPilot.RawSparseUploads}, sparse={MapLayersFastPilot.SparseUploads}, subRect={MapLayersFastPilot.SubRectUploads}, zeroSkip={MapLayersFastPilot.ZeroChangeSkips}, full={MapLayersFastPilot.FullUploads}");
            sb.AppendLine($"MetaDestroyFast: housesPar={MetaUnitsAndHousesParallel.HousesParallelRuns}, unitsDestroyFast={MetaUnitsAndHousesParallel.UnitsDestroyFastRuns}, bldgsDestroyFast={MetaUnitsAndHousesParallel.BuildingsDestroyFastRuns}");
            sb.AppendLine($"AdaptiveFps: enabled={ModSettings.EnableAdaptiveFps}, target={ModSettings.AdaptiveFpsTarget}, boosted={AdaptiveFpsPilot.IsBoosted}, applied={AdaptiveFpsPilot.CurrentAppliedFps}, ema={AdaptiveFpsPilot.EmaFrameMs:F2}ms");

            sb.AppendLine("--- Features & Conflict Status ---");
            FeatureRecord[] features = FeatureCircuitBreaker.GetSnapshot();
            for (int i = 0; i < features.Length; i++)
            {
                FeatureRecord f = features[i];
                sb.AppendLine($"- {f.Key}: {f.Status} (patches={f.AppliedPatchCount}, trips={f.TripCount}) {f.ConflictDetails} {f.LastError}".TrimEnd());
            }

            AppendTopSection(sb, "game_total", 30);
            AppendTopSection(sb, "sim_zones", 15);
            AppendTopSection(sb, "quantum_sprites", 10);
            AppendTopSection(sb, "actors", 35);
            AppendTopSection(sb, "buildings", 10);
            AppendTopSection(sb, "chunks", 10);
            AppendTopSection(sb, "world_beh", 35);

            if (!string.IsNullOrEmpty(BenchmarkRunner.BaselineHotspotsText))
            {
                sb.AppendLine(BenchmarkRunner.BaselineHotspotsText);
            }

            if (!string.IsNullOrEmpty(BenchmarkRunner.PilotsHotspotsText))
            {
                sb.AppendLine(BenchmarkRunner.PilotsHotspotsText);
            }

            if (BenchmarkRunner.LastSummary != null)
            {
                sb.AppendLine("--- Latest A/B/A Benchmark ---");
                sb.AppendLine(BenchmarkRunner.LastSummary);
            }

            return sb.ToString();
        }

        public static string BuildHotspotsSnapshotText(string header)
        {
            StringBuilder sb = new StringBuilder(2048);
            sb.AppendLine($"=== {header} ===");
            sb.AppendLine($"Actors={GetActorCount()}, Buildings={GetBuildingCount()}");
            AppendTopSection(sb, "game_total", 30);
            AppendTopSection(sb, "sim_zones", 15);
            AppendTopSection(sb, "quantum_sprites", 10);
            AppendTopSection(sb, "actors", 35);
            AppendTopSection(sb, "buildings", 10);
            AppendTopSection(sb, "chunks", 10);
            AppendTopSection(sb, "world_beh", 35);
            return sb.ToString();
        }

        private static void AppendTopSection(StringBuilder sb, string groupId, int limit)
        {
            sb.AppendLine($"--- Top {limit} [{groupId}] ---");
            List<BenchEntrySnapshot> entries = GetTopEntries(groupId, limit);
            if (entries.Count == 0)
            {
                sb.AppendLine("(no samples yet)");
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                BenchEntrySnapshot e = entries[i];
                sb.AppendLine($"{i + 1,2}. {e.Id,-32} avg={e.AvgMs,7:F3} ms  latest={e.LatestMs,7:F3} ms  cnt={e.AvgCount}");
            }
        }

        private static void RecomputeFramePercentiles()
        {
            if (_frameCount == 0)
            {
                return;
            }

            float sum = 0f;
            for (int i = 0; i < _frameCount; i++)
            {
                float v = FrameMsBuffer[i];
                SortScratch[i] = v;
                sum += v;
            }

            AvgFrameMs = sum / _frameCount;
            Array.Sort(SortScratch, 0, _frameCount);
            P95FrameMs = SortScratch[Mathf.Clamp((int)((_frameCount - 1) * 0.95f), 0, _frameCount - 1)];
            P99FrameMs = SortScratch[Mathf.Clamp((int)((_frameCount - 1) * 0.99f), 0, _frameCount - 1)];
        }
    }
}
