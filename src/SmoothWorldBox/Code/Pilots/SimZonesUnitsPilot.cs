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
    /// Parallelizes SimObjectsZones.checkUnits using lock-free chunk-modulo partitioning:
    ///   Phase 1 (parallel): scan actor slices, bucket (actor, tile, chunk) by (chunk.id & mask),
    ///                       and pre-filter rare conquest/danger candidates using pure read-only fields.
    ///   Phase 2 (parallel): worker p exclusively writes tile.addUnit + chunk.objects.addActor
    ///                       for all chunks in partition p, preserving exact vanilla insertion order.
    ///   Phase 3 (main):     append _to_clear_tiles and commit updateConquest / danger_zones (isEnemy).
    /// </summary>
    public static class SimZonesUnitsPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private struct ActorTileEntry
        {
            public Actor Actor;
            public WorldTile Tile;
            public MapChunk Chunk;

            public ActorTileEntry(Actor actor, WorldTile tile, MapChunk chunk)
            {
                Actor = actor;
                Tile = tile;
                Chunk = chunk;
            }
        }

        private struct ConquestEntry
        {
            public City City;
            public Actor Actor;

            public ConquestEntry(City city, Actor actor)
            {
                City = city;
                Actor = actor;
            }
        }

        private struct DangerEntry
        {
            public City City;
            public Kingdom Kingdom;
            public TileZone Zone;

            public DangerEntry(City city, Kingdom kingdom, TileZone zone)
            {
                City = city;
                Kingdom = kingdom;
                Zone = zone;
            }
        }

        private sealed class FastBuffer<T>
        {
            public T[] Items;
            public int Count;

            public FastBuffer(int initialCapacity)
            {
                Items = new T[initialCapacity];
                Count = 0;
            }

            public void Add(T item)
            {
                int idx = Count;
                if (idx == Items.Length)
                {
                    Array.Resize(ref Items, Items.Length * 2);
                }
                Items[idx] = item;
                Count = idx + 1;
            }

            public void ClearAndZero()
            {
                if (Count > 0)
                {
                    Array.Clear(Items, 0, Count);
                    Count = 0;
                }
            }
        }

        private static int _allocatedWorkers;
        private static FastBuffer<ActorTileEntry>[] _buckets = Array.Empty<FastBuffer<ActorTileEntry>>();
        private static FastBuffer<WorldTile>[] _localClearTiles = Array.Empty<FastBuffer<WorldTile>>();
        private static FastBuffer<ConquestEntry>[] _conquests = Array.Empty<FastBuffer<ConquestEntry>>();
        private static FastBuffer<DangerEntry>[] _dangers = Array.Empty<FastBuffer<DangerEntry>>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;
        public static int LastUnitsProcessed;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(SimObjectsZones).GetMethod(
                "checkUnits",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionAddUnit = typeof(SimObjectsZones).GetMethod(
                "addUnit",
                AllInstance,
                null,
                new[] { typeof(Actor), typeof(WorldTile) },
                null);
            MethodInfo companionTileAddUnit = typeof(WorldTile).GetMethod(
                "addUnit",
                AllInstance,
                null,
                new[] { typeof(Actor) },
                null);
            MethodInfo companionChunkAddActor = typeof(ChunkObjectContainer).GetMethod(
                "addActor",
                AllInstance,
                null,
                new[] { typeof(Actor) },
                null);
            MethodInfo companionUpdateConquest = typeof(City).GetMethod(
                "updateConquest",
                AllInstance,
                null,
                new[] { typeof(Actor) },
                null);
            MethodInfo companionIsAlive = typeof(Actor).GetMethod(
                "isAlive",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsInside = typeof(Actor).GetMethod(
                "isInsideSomething",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeySimZonesUnits,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionAddUnit,
                    companionTileAddUnit,
                    companionChunkAddActor,
                    companionUpdateConquest,
                    companionIsAlive,
                    companionIsInside
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(SimZonesUnitsPilot), nameof(CheckUnitsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableSimZonesUnits,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            for (int i = 0; i < _buckets.Length; i++) _buckets[i]?.ClearAndZero();
            for (int i = 0; i < _localClearTiles.Length; i++) _localClearTiles[i]?.ClearAndZero();
            for (int i = 0; i < _conquests.Length; i++) _conquests[i]?.ClearAndZero();
            for (int i = 0; i < _dangers.Length; i++) _dangers[i]?.ClearAndZero();
        }

        private static bool CheckUnitsPrefix(SimObjectsZones __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSimZonesUnits,
                    ModSettings.EffectiveSimZonesUnits))
            {
                return true;
            }

            try
            {
                List<Actor> simpleList = World.world?.units?.getSimpleList();
                if (simpleList == null)
                {
                    return true;
                }

                int count = simpleList.Count;
                int workers = ResolvePowerOfTwoWorkers(count);
                if (count < ModSettings.MinParallelSimUnits || workers < 2)
                {
                    SerialFallbacks++;
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();
                EnsureScratch(workers);

                int mask = workers - 1;
                bool peacefulMonsters = WorldLawLibrary.world_law_peaceful_monsters.isEnabled();
                ParallelOptions options = World.world.parallel_options;
                MapChunk[] chunksRef = World.world?.map_chunk_manager?.chunks;

                // Phase 1: Parallel read-only scan, chunk-partition scatter, and conquest/danger pre-filter.
                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    int rowBase = w * workers;

                    for (int p = 0; p < workers; p++)
                    {
                        _buckets[rowBase + p].Count = 0;
                    }
                    FastBuffer<ConquestEntry> localConquests = _conquests[w];
                    FastBuffer<DangerEntry> localDangers = _dangers[w];
                    localConquests.Count = 0;
                    localDangers.Count = 0;

                    for (int i = start; i < end; i++)
                    {
                        Actor actor = simpleList[i];
                        if (!actor.isAlive())
                        {
                            continue;
                        }

                        WorldTile tile = actor.current_tile;
                        MapChunk chunk = tile != null ? tile.chunk : null;
                        if (chunk == null)
                        {
                            continue;
                        }
                        int partition = (int)((uint)chunk.id & (uint)mask);
                        _buckets[rowBase + partition].Add(new ActorTileEntry(actor, tile, chunk));

                        City zoneCity = tile.zone_city;
                        if (zoneCity != null && !actor.isInsideSomething())
                        {
                            Kingdom kingdom = actor.kingdom;
                            bool canCapture = actor.profession_asset.can_capture;
                            if (canCapture)
                            {
                                localConquests.Add(new ConquestEntry(zoneCity, actor));
                            }
                            if ((canCapture || !kingdom.isCiv())
                                && kingdom != zoneCity.kingdom
                                && kingdom.asset.count_as_danger
                                && (!kingdom.isMobs() || !peacefulMonsters))
                            {
                                localDangers.Add(new DangerEntry(zoneCity, kingdom, tile.zone));
                            }
                        }
                    }
                });

                // Phase 2: Lock-free parallel writes per disjoint chunk partition (preserving vanilla actor order).
                Parallel.For(0, workers, options, p =>
                {
                    FastBuffer<WorldTile> clearTiles = _localClearTiles[p];
                    clearTiles.Count = 0;

                    ChunkObjectContainer lastObj = null;
                    long lastKingdomId = long.MinValue;
                    List<Actor> lastUnitList = null;

                    for (int w = 0; w < workers; w++)
                    {
                        FastBuffer<ActorTileEntry> bucket = _buckets[w * workers + p];
                        ActorTileEntry[] items = bucket.Items;
                        int bCount = bucket.Count;

                        for (int i = 0; i < bCount; i++)
                        {
                            ActorTileEntry entry = items[i];
                            WorldTile tile = entry.Tile;
                            Actor actor = entry.Actor;
                            if (!tile.hasUnits())
                            {
                                clearTiles.Add(tile);
                            }
                            tile.addUnit(actor);

                            ChunkObjectContainer obj = entry.Chunk.objects;
                            long kid = actor.kingdom.id;
                            if (ReferenceEquals(obj, lastObj) && kid == lastKingdomId && lastUnitList != null)
                            {
                                lastUnitList.Add(actor);
                                obj._total_units++;
                                obj.units_all.Add(actor);
                            }
                            else if (SimZonesClearPilot.IsChunkSynced(chunksRef, entry.Chunk.id)
                                && obj._dict_units.TryGetValue(kid, out List<Actor> unitList))
                            {
                                unitList.Add(actor);
                                obj._total_units++;
                                obj.units_all.Add(actor);
                                lastObj = obj;
                                lastKingdomId = kid;
                                lastUnitList = unitList;
                            }
                            else
                            {
                                obj.addActor(actor);
                                lastObj = null;
                                lastUnitList = null;
                            }
                        }

                        // Parallel zeroing keeps dead Actor/Tile refs out of static scratch between ticks.
                        bucket.ClearAndZero();
                    }
                });

                // Phase 3: Main-thread commit for _to_clear_tiles, updateConquest, and danger_zones (isEnemy).
                List<WorldTile> targetClearTiles = __instance._to_clear_tiles;
                int extraClear = 0;
                for (int p = 0; p < workers; p++)
                {
                    extraClear += _localClearTiles[p].Count;
                }
                int neededCapacity = targetClearTiles.Count + extraClear;
                if (targetClearTiles.Capacity < neededCapacity)
                {
                    targetClearTiles.Capacity = neededCapacity;
                }

                for (int p = 0; p < workers; p++)
                {
                    FastBuffer<WorldTile> src = _localClearTiles[p];
                    WorldTile[] items = src.Items;
                    int sCount = src.Count;
                    for (int i = 0; i < sCount; i++)
                    {
                        targetClearTiles.Add(items[i]);
                    }
                    src.ClearAndZero();
                }

                for (int w = 0; w < workers; w++)
                {
                    FastBuffer<ConquestEntry> cq = _conquests[w];
                    ConquestEntry[] cqItems = cq.Items;
                    int cqCount = cq.Count;
                    for (int i = 0; i < cqCount; i++)
                    {
                        cqItems[i].City.updateConquest(cqItems[i].Actor);
                    }
                    cq.ClearAndZero();

                    FastBuffer<DangerEntry> dg = _dangers[w];
                    DangerEntry[] dgItems = dg.Items;
                    int dgCount = dg.Count;
                    for (int i = 0; i < dgCount; i++)
                    {
                        DangerEntry d = dgItems[i];
                        if (!d.City.danger_zones.Contains(d.Zone) && d.Kingdom.isEnemy(d.City.kingdom))
                        {
                            d.City.danger_zones.Add(d.Zone);
                        }
                    }
                    dg.ClearAndZero();
                }

                LastUnitsProcessed = count;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                ParallelRuns++;
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySimZonesUnits, ex);
                return true;
            }
        }

        private static void EnsureScratch(int workers)
        {
            if (_allocatedWorkers >= workers)
            {
                return;
            }

            _allocatedWorkers = workers;
            _buckets = new FastBuffer<ActorTileEntry>[workers * workers];
            for (int i = 0; i < _buckets.Length; i++)
            {
                _buckets[i] = new FastBuffer<ActorTileEntry>(256);
            }

            _localClearTiles = new FastBuffer<WorldTile>[workers];
            _conquests = new FastBuffer<ConquestEntry>[workers];
            _dangers = new FastBuffer<DangerEntry>[workers];
            for (int i = 0; i < workers; i++)
            {
                _localClearTiles[i] = new FastBuffer<WorldTile>(1024);
                _conquests[i] = new FastBuffer<ConquestEntry>(128);
                _dangers[i] = new FastBuffer<DangerEntry>(32);
            }
        }

        private static int ResolvePowerOfTwoWorkers(int actorCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int cap = Math.Min(cores, Math.Max(1, actorCount / 512));
            if (cap >= 8) return 8;
            if (cap >= 4) return 4;
            if (cap >= 2) return 2;
            return 1;
        }
    }
}
