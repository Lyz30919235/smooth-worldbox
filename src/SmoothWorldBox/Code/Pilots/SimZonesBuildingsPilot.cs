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
    /// Replaces O(all_buildings) scan in SimObjectsZones.checkBuildings with an exact
    /// dirty-chunk traversal over chunk.zones -> zone.buildings_all, optionally parallelized
    /// when many chunks are dirty at once (e.g. fullClear / mass map rebuild).
    /// </summary>
    public static class SimZonesBuildingsPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MapChunk[] _dirtyChunksScratch = new MapChunk[64];
        private static List<Building>[] _workerDocks = Array.Empty<List<Building>>();

        public static long DirtyChunkFastRuns;
        public static long ParallelRuns;
        public static double LastWallMs;
        public static int LastDirtyChunks;
        public static int LastProcessedBuildings;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(SimObjectsZones).GetMethod(
                "checkBuildings",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionSetDirty = typeof(SimObjectsZones).GetMethod(
                "setBuildingsDirty",
                AllInstance,
                null,
                new[] { typeof(MapChunk) },
                null);
            MethodInfo companionAddBuilding = typeof(ChunkObjectContainer).GetMethod(
                "addBuilding",
                AllInstance,
                null,
                new[] { typeof(Building) },
                null);
            MethodInfo companionAddDock = typeof(TileIsland).GetMethod(
                "addDock",
                AllInstance,
                null,
                new[] { typeof(Building) },
                null);
            MethodInfo companionIsUsable = typeof(Building).GetMethod(
                "isUsable",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionZoneAdd = typeof(TileZone).GetMethod(
                "addBuildingMain",
                AllInstance,
                null,
                new[] { typeof(Building) },
                null);
            MethodInfo companionZoneRemove = typeof(TileZone).GetMethod(
                "removeBuildingMain",
                AllInstance,
                null,
                new[] { typeof(Building) },
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeySimZonesBuildings,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionSetDirty,
                    companionAddBuilding,
                    companionAddDock,
                    companionIsUsable,
                    companionZoneAdd,
                    companionZoneRemove
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(SimZonesBuildingsPilot), nameof(CheckBuildingsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableSimZonesBuildings,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            if (_dirtyChunksScratch != null)
            {
                Array.Clear(_dirtyChunksScratch, 0, _dirtyChunksScratch.Length);
            }
            for (int i = 0; i < _workerDocks.Length; i++)
            {
                _workerDocks[i]?.Clear();
            }
        }

        private static bool CheckBuildingsPrefix(bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSimZonesBuildings,
                    ModSettings.EffectiveSimZonesBuildings))
            {
                return true;
            }

            try
            {
                MapChunk[] chunks = World.world?.map_chunk_manager?.chunks;
                if (chunks == null || chunks.Length == 0)
                {
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                int chunkLen = chunks.Length;
                if (_dirtyChunksScratch.Length < chunkLen)
                {
                    _dirtyChunksScratch = new MapChunk[chunkLen];
                }

                int dirtyCount = 0;
                for (int i = 0; i < chunkLen; i++)
                {
                    MapChunk chunk = chunks[i];
                    if (chunk != null && chunk.buildings_dirty)
                    {
                        _dirtyChunksScratch[dirtyCount++] = chunk;
                    }
                }

                if (dirtyCount == 0)
                {
                    LastDirtyChunks = 0;
                    LastProcessedBuildings = 0;
                    LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                    Interlocked.Increment(ref DirtyChunkFastRuns);
                    return false;
                }

                int workerCount = ResolveWorkerCount(dirtyCount);
                int processedBuildings = 0;

                if (dirtyCount < ModSettings.MinParallelDirtyChunks || workerCount <= 1)
                {
                    for (int i = 0; i < dirtyCount; i++)
                    {
                        MapChunk chunk = _dirtyChunksScratch[i];
                        _dirtyChunksScratch[i] = null;
                        processedBuildings += ProcessDirtyChunkSerial(chunk);
                    }
                    Interlocked.Increment(ref DirtyChunkFastRuns);
                }
                else
                {
                    EnsureWorkerDocks(workerCount);
                    int localProcessed = 0;
                    ParallelOptions options = World.world.parallel_options;

                    Parallel.For(0, workerCount, options, workerIndex =>
                    {
                        int start = (int)((long)workerIndex * dirtyCount / workerCount);
                        int end = (int)((long)(workerIndex + 1) * dirtyCount / workerCount);
                        List<Building> docks = _workerDocks[workerIndex];
                        docks.Clear();
                        int count = 0;

                        for (int i = start; i < end; i++)
                        {
                            MapChunk chunk = _dirtyChunksScratch[i];
                            List<TileZone> zones = chunk.zones;
                            ChunkObjectContainer objects = chunk.objects;
                            for (int z = 0; z < zones.Count; z++)
                            {
                                foreach (Building building in zones[z].buildings_all)
                                {
                                    if (!building.isUsable() || building.chunk != chunk)
                                    {
                                        continue;
                                    }
                                    if (building.isCiv()
                                        && building.asset.docks
                                        && building.component_docks != null)
                                    {
                                        // Defer hasOceanTiles() to the main thread: vanilla recalculateOceanTiles()
                                        // mutates tiles_ocean and calls startDestroyBuilding() when ocean count == 0.
                                        docks.Add(building);
                                    }
                                    objects.addBuilding(building);
                                    count++;
                                }
                            }
                        }

                        if (count > 0)
                        {
                            Interlocked.Add(ref localProcessed, count);
                        }
                    });

                    Array.Clear(_dirtyChunksScratch, 0, dirtyCount);
                    processedBuildings = localProcessed;

                    for (int w = 0; w < workerCount; w++)
                    {
                        List<Building> docks = _workerDocks[w];
                        for (int d = 0; d < docks.Count; d++)
                        {
                            Building dock = docks[d];
                            if (dock.component_docks.hasOceanTiles())
                            {
                                dock.component_docks.tiles_ocean[0].region.island.addDock(dock);
                            }
                        }
                        docks.Clear();
                    }

                    Interlocked.Increment(ref ParallelRuns);
                }

                LastDirtyChunks = dirtyCount;
                LastProcessedBuildings = processedBuildings;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySimZonesBuildings, ex);
                return true;
            }
        }

        private static int ProcessDirtyChunkSerial(MapChunk chunk)
        {
            int count = 0;
            List<TileZone> zones = chunk.zones;
            ChunkObjectContainer objects = chunk.objects;
            for (int z = 0; z < zones.Count; z++)
            {
                foreach (Building building in zones[z].buildings_all)
                {
                    if (!building.isUsable() || building.chunk != chunk)
                    {
                        continue;
                    }
                    if (building.isCiv()
                        && building.asset.docks
                        && building.component_docks != null
                        && building.component_docks.hasOceanTiles())
                    {
                        building.component_docks.tiles_ocean[0].region.island.addDock(building);
                    }
                    objects.addBuilding(building);
                    count++;
                }
            }
            return count;
        }

        private static void EnsureWorkerDocks(int workerCount)
        {
            if (_workerDocks.Length < workerCount)
            {
                List<Building>[] next = new List<Building>[workerCount];
                for (int i = 0; i < _workerDocks.Length; i++)
                {
                    next[i] = _workerDocks[i];
                }
                for (int i = _workerDocks.Length; i < workerCount; i++)
                {
                    next[i] = new List<Building>(16);
                }
                _workerDocks = next;
            }
        }

        private static int ResolveWorkerCount(int workItems)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, workItems / 8);
            return Math.Max(1, Math.Min(Math.Min(cores, 8), maxByWork));
        }
    }
}
