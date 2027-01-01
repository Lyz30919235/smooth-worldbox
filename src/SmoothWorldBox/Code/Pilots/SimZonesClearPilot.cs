using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Parallelizes the independent per-tile and per-chunk container clearing passes
    /// in SimObjectsZones.clearTileUnits and SimObjectsZones.clearChunkObjects.
    /// </summary>
    public static class SimZonesClearPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int MinParallelChunks = 256;

        public static long TileParallelRuns;
        public static long TileSerialFallbacks;
        public static double LastTileClearMs;

        public static long ChunkParallelRuns;
        public static long ChunkSerialFallbacks;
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
                IsUserEnabled = () => ModSettings.EnableSimZonesClear
            });
        }

        private static bool ClearTileUnitsPrefix(SimObjectsZones __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeySimZonesClear,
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
                    Interlocked.Increment(ref TileSerialFallbacks);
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
                Interlocked.Increment(ref TileParallelRuns);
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

            if (!FeatureCircuitBreaker.IsRunnable(
                    FeatureCircuitBreaker.KeySimZonesClear,
                    ModSettings.EffectiveSimZonesClear))
            {
                return true;
            }

            try
            {
                MapChunk[] chunks = World.world?.map_chunk_manager?.chunks;
                if (chunks == null)
                {
                    return true;
                }

                int count = chunks.Length;
                int units = World.world?.units != null ? World.world.units.Count : 0;
                int buildings = World.world?.buildings != null ? World.world.buildings.Count : 0;
                int workers = ResolveWorkerCount(count, 64);

                bool belowThreshold = pForceClearBuildings
                    ? (units < ModSettings.MinParallelClearTiles && buildings < 4096)
                    : (units < ModSettings.MinParallelClearTiles);

                if (count < MinParallelChunks || belowThreshold || workers <= 1)
                {
                    Interlocked.Increment(ref ChunkSerialFallbacks);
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
                        MapChunk chunk = chunks[i];
                        if (!chunk.objects.isEmpty())
                        {
                            chunk.clearObjects(pForceClearBuildings);
                        }
                    }
                });

                LastChunkClearMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ChunkParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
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
