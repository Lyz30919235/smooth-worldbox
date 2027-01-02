using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine.Pool;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless, single-threaded fast path for EnemiesFinder (does NOT touch Actor.b3_findEnemyTarget
    /// or combat AI). Phase 0 profiling showed EnemiesFinder.findEnemiesFrom runs 188.2 times/frame
    /// (0.959 ms/f, 74.4% of b3_findEnemyTarget), with findInChunk taking 77.8% and boxed AddRange
    /// taking 12.6%. Replaces dictionary hot-path lookups with a flat chunk-id slot array for default
    /// sight range, per-frame kingdomId->isEnemy caching, cached peaceful-monsters flag, and zero-boxing
    /// Add loops. Preserves Randy.randomChance(0.8f) order, EnemiesFinder.counter_reused, and exact
    /// EnemyFinderData.list contents and order.
    /// </summary>
    public static class EnemiesFinderFastPilot
    {
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class FastContainer
        {
            public Kingdom Kingdom;
            public bool ForceLookAll;
            public bool IsMob;
            public EnemyFinderData[] DefaultSlots = Array.Empty<EnemyFinderData>();
            public readonly List<int> DirtyDefaultSlots = new List<int>(64);
            public readonly Dictionary<long, EnemyFinderData> OtherRangeDict = new Dictionary<long, EnemyFinderData>(8);
            public readonly Dictionary<long, sbyte> EnemyCache = new Dictionary<long, sbyte>(32);

            public void EnsureSlotCapacity(int chunkCount)
            {
                if (DefaultSlots.Length < chunkCount)
                {
                    DefaultSlots = new EnemyFinderData[Math.Max(chunkCount, 1024)];
                }
            }

            public void Clear()
            {
                for (int i = 0; i < DirtyDefaultSlots.Count; i++)
                {
                    int idx = DirtyDefaultSlots[i];
                    EnemyFinderData data = DefaultSlots[idx];
                    if (data != null)
                    {
                        data.reset();
                        UnsafeGenericPool<EnemyFinderData>.Release(data);
                        DefaultSlots[idx] = null;
                    }
                }
                DirtyDefaultSlots.Clear();

                if (OtherRangeDict.Count > 0)
                {
                    foreach (EnemyFinderData data in OtherRangeDict.Values)
                    {
                        data.reset();
                        UnsafeGenericPool<EnemyFinderData>.Release(data);
                    }
                    OtherRangeDict.Clear();
                }

                EnemyCache.Clear();
            }

            public void Dispose(bool releaseLargeSlots = false)
            {
                Clear();
                if (releaseLargeSlots && DefaultSlots.Length > 2048)
                {
                    DefaultSlots = Array.Empty<EnemyFinderData>();
                }
                Kingdom = null;
            }
        }

        private static readonly List<FastContainer> ActiveContainers = new List<FastContainer>(16);
        private static readonly Dictionary<Kingdom, FastContainer> ContainerMap = new Dictionary<Kingdom, FastContainer>(16);
        private static readonly Stack<FastContainer> ContainerPool = new Stack<FastContainer>(16);

        private static bool _frameCached;
        private static bool _peacefulMonsters;
        private static int _defaultRange;
        private static int _chunkCount;

        public static long FastCalls;
        public static long FastHits;
        public static long FastMisses;
        public static double LastClearMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo targetFind = typeof(EnemiesFinder).GetMethod(
                "findEnemiesFrom",
                AllStatic,
                null,
                new[] { typeof(WorldTile), typeof(Kingdom), typeof(int) },
                null);
            MethodInfo targetClear = typeof(EnemiesFinder).GetMethod(
                "clear",
                AllStatic,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo targetDispose = typeof(EnemiesFinder).GetMethod(
                "disposeAll",
                AllStatic,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo compGetContainer = typeof(EnemiesFinder).GetMethod("getCacheContainer", AllStatic, null, new[] { typeof(Kingdom) }, null);
            MethodInfo compGetData = typeof(EnemyFinderContainer).GetMethod("getData", AllInstance, null, new[] { typeof(MapChunk), typeof(int) }, null);
            MethodInfo compCheckRange = typeof(EnemyFinderContainer).GetMethod("checkRange", AllInstance, null, new[] { typeof(EnemyFinderData), typeof(MapChunk), typeof(int), typeof(int) }, null);
            MethodInfo compFindChunk = typeof(EnemyFinderContainer).GetMethod("findEnemiesOfKingdomInChunk", AllStatic, null, new[] { typeof(EnemyFinderData), typeof(MapChunk), typeof(Kingdom) }, null);
            MethodInfo compAddActors = typeof(EnemyFinderData).GetMethod("addEnemyList", AllInstance, null, new[] { typeof(List<Actor>) }, null);
            MethodInfo compAddBlds = typeof(EnemyFinderData).GetMethod("addEnemyList", AllInstance, null, new[] { typeof(List<Building>) }, null);
            MethodInfo compIsEnemy = typeof(Kingdom).GetMethod("isEnemy", AllInstance, null, new[] { typeof(Kingdom) }, null);
            MethodInfo compGetCivWild = typeof(KingdomManager).GetMethod("getCivOrWildViaID", AllInstance, null, new[] { typeof(long) }, null);
            MethodInfo compFindTarget = typeof(BaseSimObject).GetMethod("findEnemyObjectTarget", AllInstance, null, new[] { typeof(bool) }, null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyEnemiesFinderFast,
                Targets = new MethodBase[] { targetFind, targetClear, targetDispose },
                Companions = new MethodBase[]
                {
                    compGetContainer,
                    compGetData,
                    compCheckRange,
                    compFindChunk,
                    compAddActors,
                    compAddBlds,
                    compIsEnemy,
                    compGetCivWild,
                    compFindTarget
                },
                Specs = new[]
                {
                    new PatchSpec { Target = targetFind, Prefix = new HarmonyMethod(typeof(EnemiesFinderFastPilot), nameof(FindEnemiesFromPrefix)) },
                    new PatchSpec { Target = targetClear, Prefix = new HarmonyMethod(typeof(EnemiesFinderFastPilot), nameof(ClearPrefix)) },
                    new PatchSpec { Target = targetDispose, Prefix = new HarmonyMethod(typeof(EnemiesFinderFastPilot), nameof(DisposeAllPrefix)) }
                },
                IsUserEnabled = () => ModSettings.EnableEnemiesFinderFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            ClearScratchInternal(releaseLargeSlots: true);
        }

        private static void ClearScratchInternal(bool releaseLargeSlots)
        {
            for (int i = 0; i < ActiveContainers.Count; i++)
            {
                FastContainer fc = ActiveContainers[i];
                fc.Dispose(releaseLargeSlots);
                ContainerPool.Push(fc);
            }
            ActiveContainers.Clear();
            ContainerMap.Clear();
            _frameCached = false;
        }

        private static bool ClearPrefix(bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (ActiveContainers.Count == 0 && !FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotEnemiesFinderFast,
                    ModSettings.EffectiveEnemiesFinderFast))
            {
                return true;
            }

            try
            {
                long t0 = Stopwatch.GetTimestamp();
                EnemiesFinder.counter_reused = 0;
                ClearScratchInternal(releaseLargeSlots: false);

                // Keep vanilla _cache_data clean if anything wrote to it directly.
                if (EnemiesFinder._cache_data.Count > 0)
                {
                    foreach (EnemyFinderContainer value in EnemiesFinder._cache_data.Values)
                    {
                        value.clear();
                        UnsafeGenericPool<EnemyFinderContainer>.Release(value);
                    }
                    EnemiesFinder._cache_data.Clear();
                }

                LastClearMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                return false;
            }
            catch (Exception ex)
            {
                ClearScratchInternal(releaseLargeSlots: true);
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyEnemiesFinderFast, ex);
                return true;
            }
        }

        private static bool DisposeAllPrefix(bool __runOriginal)
        {
            ClearScratchInternal(releaseLargeSlots: true);
            return __runOriginal;
        }

        private static bool FindEnemiesFromPrefix(WorldTile pTile, Kingdom pKingdom, int pChunkRange, ref EnemyFinderData __result, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotEnemiesFinderFast,
                    ModSettings.EffectiveEnemiesFinderFast))
            {
                return true;
            }

            if (pTile == null || pTile.chunk == null || pKingdom == null)
            {
                return true;
            }

            try
            {
                if (!_frameCached)
                {
                    _peacefulMonsters = WorldLawLibrary.world_law_peaceful_monsters.isEnabled();
                    _defaultRange = SimGlobals.m.unit_chunk_sight_range;
                    MapChunk[] chunks = World.world.map_chunk_manager.chunks;
                    _chunkCount = chunks != null ? chunks.Length : 0;
                    _frameCached = true;
                }

                int range = pChunkRange == -1 ? _defaultRange : pChunkRange;
                FastContainer container = GetOrCreateContainer(pKingdom);
                MapChunk chunk = pTile.chunk;
                int chunkId = chunk.id;

                Interlocked.Increment(ref FastCalls);

                EnemyFinderData value;
                if (range == _defaultRange && chunkId >= 0 && chunkId < _chunkCount)
                {
                    container.EnsureSlotCapacity(_chunkCount);
                    value = container.DefaultSlots[chunkId];
                    if (value != null)
                    {
                        EnemiesFinder.counter_reused++;
                        Interlocked.Increment(ref FastHits);
                        __result = value;
                        return false;
                    }

                    Interlocked.Increment(ref FastMisses);
                    value = UnsafeGenericPool<EnemyFinderData>.Get();
                    container.DefaultSlots[chunkId] = value;
                    container.DirtyDefaultSlots.Add(chunkId);
                }
                else
                {
                    long key = ((long)chunkId << 20) | ((uint)range & 0xFFFFFu);
                    if (container.OtherRangeDict.TryGetValue(key, out value))
                    {
                        EnemiesFinder.counter_reused++;
                        Interlocked.Increment(ref FastHits);
                        __result = value;
                        return false;
                    }

                    Interlocked.Increment(ref FastMisses);
                    value = UnsafeGenericPool<EnemyFinderData>.Get();
                    container.OtherRangeDict.Add(key, value);
                }

                if (!container.ForceLookAll)
                {
                    if (range == 0)
                    {
                        FindInChunkFast(value, chunk, container);
                        __result = value;
                        return false;
                    }
                    if (Randy.randomChance(0.8f))
                    {
                        FindInChunkFast(value, chunk, container);
                    }
                }

                if (value.list.Count == 0)
                {
                    MapChunkManager chunkMgr = World.world.map_chunk_manager;
                    int cx = chunk.x;
                    int cy = chunk.y;
                    for (int r = 0; r <= range; r++)
                    {
                        if (r == 0)
                        {
                            FindInChunkFast(value, chunk, container);
                        }
                        else
                        {
                            int neg = -r;
                            for (int i = neg; i <= r; i++)
                            {
                                bool edgeX = i == neg || i == r;
                                int px = cx + i;
                                for (int j = neg; j <= r; j++)
                                {
                                    if (edgeX || j == neg || j == r)
                                    {
                                        MapChunk mc = chunkMgr.get(px, cy + j);
                                        if (mc != null)
                                        {
                                            FindInChunkFast(value, mc, container);
                                        }
                                    }
                                }
                            }
                        }

                        if (value.list.Count != 0 && !container.ForceLookAll)
                        {
                            break;
                        }
                    }
                }

                __result = value;
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyEnemiesFinderFast, ex);
                return true;
            }
        }

        private static FastContainer GetOrCreateContainer(Kingdom pKingdom)
        {
            // Fast linear scan for tiny kingdom count (typically <= 8 active kingdoms per frame).
            int activeCount = ActiveContainers.Count;
            if (activeCount <= 12)
            {
                for (int i = 0; i < activeCount; i++)
                {
                    FastContainer fc = ActiveContainers[i];
                    if (ReferenceEquals(fc.Kingdom, pKingdom))
                    {
                        return fc;
                    }
                }
            }
            else if (ContainerMap.TryGetValue(pKingdom, out FastContainer existing))
            {
                return existing;
            }

            FastContainer created = ContainerPool.Count > 0 ? ContainerPool.Pop() : new FastContainer();
            created.Kingdom = pKingdom;
            created.ForceLookAll = pKingdom.asset.force_look_all_chunks;
            created.IsMob = pKingdom.asset.mobs;
            ActiveContainers.Add(created);
            ContainerMap[pKingdom] = created;
            return created;
        }

        private static void FindInChunkFast(EnemyFinderData pData, MapChunk pChunk, FastContainer container)
        {
            ChunkObjectContainer obj = pChunk.objects;
            List<long> kingdoms = obj.kingdoms;
            int kCount = kingdoms.Count;
            if (kCount == 0)
            {
                return;
            }

            bool peaceful = _peacefulMonsters;
            if (container.IsMob && peaceful)
            {
                return;
            }

            Dictionary<long, sbyte> enemyCache = container.EnemyCache;
            List<BaseSimObject> dst = pData.list;
            Kingdom mainKingdom = container.Kingdom;
            KingdomManager kMgr = World.world.kingdoms;

            for (int i = 0; i < kCount; i++)
            {
                long id = kingdoms[i];
                if (!enemyCache.TryGetValue(id, out sbyte status))
                {
                    Kingdom other = kMgr.getCivOrWildViaID(id);
                    if (other != null && (!peaceful || !other.asset.mobs) && mainKingdom.isEnemy(other))
                    {
                        status = 1;
                    }
                    else
                    {
                        status = -1;
                    }
                    enemyCache[id] = status;
                }

                if (status > 0)
                {
                    List<Actor> units = obj._dict_units[id];
                    int uCnt = units.Count;
                    if (uCnt > 0)
                    {
                        int need = dst.Count + uCnt;
                        if (dst.Capacity < need)
                        {
                            dst.Capacity = Math.Max(need, dst.Capacity * 2);
                        }
                        for (int u = 0; u < uCnt; u++)
                        {
                            dst.Add(units[u]);
                        }
                    }

                    List<Building> blds = obj._dict_buildings[id];
                    int bCnt = blds.Count;
                    if (bCnt > 0)
                    {
                        int need = dst.Count + bCnt;
                        if (dst.Capacity < need)
                        {
                            dst.Capacity = Math.Max(need, dst.Capacity * 2);
                        }
                        for (int b = 0; b < bCnt; b++)
                        {
                            dst.Add(blds[b]);
                        }
                    }
                }
            }
        }
    }
}
