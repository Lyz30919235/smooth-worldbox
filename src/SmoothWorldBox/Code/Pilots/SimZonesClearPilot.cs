using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Parallelizes the independent per-tile and per-chunk container clearing passes
    /// in SimObjectsZones.clearTileUnits and SimObjectsZones.clearChunkObjects.
    /// Tracks ChunkObjectContainer sync generation so reset(false) skips pure-building
    /// chunks and skips clearing/rebuilding identical kingdoms/_hash_kingdoms collections.
    /// </summary>
    public static class SimZonesClearPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int MinParallelChunks = 256;

        // Shared sync-generation tracking with SimZonesUnitsPilot (zero extra Harmony patches).
        internal static MapChunk[] TrackedChunksRef;
        internal static int[] ChunkSyncGen = Array.Empty<int>();
        internal static int CurrentSyncGen = 1;

        public static long TileParallelRuns;
        public static long TileSerialFallbacks;
        public static double LastTileClearMs;

        public static long ChunkParallelRuns;
        public static long ChunkSerialFallbacks;
        public static long FastSyncedChunkClears;
        public static double LastChunkClearMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo targetClearTiles = typeof(SimObjectsZones).GetMethod(
                "clearTileUnits",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo targetClearChunks = typeof(SimObjectsZones).GetMethod(
                "clearChunkObjects",
                AllInstance,
                null,
                new[] { typeof(bool) },
                null);

            MethodInfo companionTileClear = typeof(WorldTile).GetMethod(
                "clearUnits",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionChunkClear = typeof(MapChunk).GetMethod(
                "clearObjects",
                AllInstance,
                null,
                new[] { typeof(bool) },
                null);
            MethodInfo companionContainerReset = typeof(ChunkObjectContainer).GetMethod(
                "reset",
                AllInstance,
                null,
                new[] { typeof(bool) },
                null);

            HarmonyMethod tilesPrefix = new HarmonyMethod(typeof(SimZonesClearPilot), nameof(ClearTileUnitsPrefix));
            HarmonyMethod chunksPrefix = new HarmonyMethod(typeof(SimZonesClearPilot), nameof(ClearChunkObjectsPrefix));

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeySimZonesClear,
                Targets = new MethodBase[] { targetClearTiles, targetClearChunks },
                Companions = new MethodBase[]
                {
                    companionTileClear,
                    companionChunkClear,
                    companionContainerReset
                },
                Specs = new[]
                {
                    new PatchSpec { Target = targetClearTiles, Prefix = tilesPrefix },
                    new PatchSpec { Target = targetClearChunks, Prefix = chunksPrefix }
                },
                IsUserEnabled = () => ModSettings.EnableSimZonesClear,
                OnHotDegraded = InvalidateChunkSync
            });
        }

        internal static void InvalidateChunkSync()
        {
            CurrentSyncGen++;
            if (CurrentSyncGen == int.MaxValue || CurrentSyncGen <= 0)
            {
                Array.Clear(ChunkSyncGen, 0, ChunkSyncGen.Length);
                CurrentSyncGen = 1;
            }
            TrackedChunksRef = null;
        }

        internal static bool IsChunkSynced(MapChunk[] chunks, int chunkId)
        {
            return ReferenceEquals(chunks, TrackedChunksRef)
                && (uint)chunkId < (uint)ChunkSyncGen.Length
                && ChunkSyncGen[chunkId] == CurrentSyncGen;
        }

        private static bool ClearTileUnitsPrefix(SimObjectsZones __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSimZonesClear,
                    ModSettings.EffectiveSimZonesClear))
            {
                return true;
            }

            try
            {
                List<WorldTile> tiles = __instance._to_clear_tiles;
                int count = tiles.Count;
                int workers = ResolveWorkerCount(count, 512);
                if (count < ModSettings.MinParallelClearTiles || workers <= 1)
                {
                    TileSerialFallbacks++;
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();
                ParallelOptions options = World.world.parallel_options;

                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    for (int i = start; i < end; i++)
                    {
                        tiles[i].clearUnits();
                    }
                });

                tiles.Clear();
                LastTileClearMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                TileParallelRuns++;
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySimZonesClear, ex);
                return true;
            }
        }

        private static bool ClearChunkObjectsPrefix(bool pForceClearBuildings, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSimZonesClear,
                    ModSettings.EffectiveSimZonesClear))
            {
                InvalidateChunkSync();
                return true;
            }

            try
            {
                MapChunk[] chunks = World.world?.map_chunk_manager?.chunks;
                if (chunks == null)
                {
                    InvalidateChunkSync();
                    return true;
                }

                int count = chunks.Length;
                int units = World.world?.units != null ? World.world.units.Count : 0;
                int buildings = World.world?.buildings != null ? World.world.buildings.Count : 0;
                int workers = ResolveWorkerCount(count, 64);

                bool belowThreshold = pForceClearBuildings
                    ? (units < ModSettings.MinParallelClearTiles && buildings < 4096)
                    : (units < ModSettings.MinParallelClearTiles);

                if (pForceClearBuildings || !ReferenceEquals(chunks, TrackedChunksRef) || ChunkSyncGen.Length < count)
                {
                    if (ChunkSyncGen.Length < count)
                    {
                        ChunkSyncGen = new int[count];
                    }
                    CurrentSyncGen++;
                    if (CurrentSyncGen == int.MaxValue || CurrentSyncGen <= 0)
                    {
                        Array.Clear(ChunkSyncGen, 0, ChunkSyncGen.Length);
                        CurrentSyncGen = 1;
                    }
                    TrackedChunksRef = chunks;
                }

                if (count < MinParallelChunks || belowThreshold || workers <= 1)
                {
                    if (!pForceClearBuildings)
                    {
                        InvalidateChunkSync();
                    }
                    ChunkSerialFallbacks++;
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();
                ParallelOptions options = World.world.parallel_options;
                int syncGen = CurrentSyncGen;
                int[] syncArr = ChunkSyncGen;

                if (pForceClearBuildings)
                {
                    Parallel.For(0, workers, options, w =>
                    {
                        int start = (int)((long)w * count / workers);
                        int end = (int)((long)(w + 1) * count / workers);
                        for (int i = start; i < end; i++)
                        {
                            MapChunk chunk = chunks[i];
                            int cid = chunk.id;
                            if (!chunk.objects.isEmpty())
                            {
                                chunk.clearObjects(true);
                            }
                            if ((uint)cid < (uint)syncArr.Length)
                            {
                                syncArr[cid] = 0;
                            }
                        }
                    });
                }
                else
                {
                    long fastCleared = 0;
                    Parallel.For(0, workers, options, w =>
                    {
                        int start = (int)((long)w * count / workers);
                        int end = (int)((long)(w + 1) * count / workers);
                        long localFast = 0;
                        for (int i = start; i < end; i++)
                        {
                            MapChunk chunk = chunks[i];
                            int cid = chunk.id;
                            ChunkObjectContainer obj = chunk.objects;
                            bool validCid = (uint)cid < (uint)syncArr.Length;

                            // Must check buildings_dirty FIRST: vanilla MapChunk.clearObjects(false)
                            // calls objects.reset(buildings_dirty) and clears _temp_tiles/_new_hashes.
                            if (chunk.buildings_dirty)
                            {
                                if (!obj.isEmpty())
                                {
                                    chunk.clearObjects(false);
                                }
                                if (validCid)
                                {
                                    syncArr[cid] = 0;
                                }
                                continue;
                            }

                            if (obj._total_units == 0)
                            {
                                if (chunk._temp_tiles.Count > 0) chunk._temp_tiles.Clear();
                                if (chunk._new_hashes.Count > 0) chunk._new_hashes.Clear();
                                continue;
                            }

                            if (validCid && syncArr[cid] == syncGen)
                            {
                                // Mathematical identity: after first full reset(false), kingdoms & _hash_kingdoms
                                // stay strictly equal to _dict_buildings.Keys until the next reset(true)/Dispose().
                                foreach (List<Actor> list in obj._dict_units.Values)
                                {
                                    if (list.Count > 0)
                                    {
                                        list.Clear();
                                    }
                                }
                                obj.units_all.Clear();
                                obj._total_units = 0;
                                if (chunk._temp_tiles.Count > 0) chunk._temp_tiles.Clear();
                                if (chunk._new_hashes.Count > 0) chunk._new_hashes.Clear();
                                localFast++;
                            }
                            else
                            {
                                chunk.clearObjects(false);
                                if (validCid)
                                {
                                    syncArr[cid] = syncGen;
                                }
                            }
                        }
                        if (localFast > 0)
                        {
                            System.Threading.Interlocked.Add(ref fastCleared, localFast);
                        }
                    });
                    FastSyncedChunkClears += fastCleared;
                }

                LastChunkClearMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                ChunkParallelRuns++;
                return false;
            }
            catch (Exception ex)
            {
                InvalidateChunkSync();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySimZonesClear, ex);
                return true;
            }
        }

        private static int ResolveWorkerCount(int workItems, int minPerWorker)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, workItems / minPerWorker);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
