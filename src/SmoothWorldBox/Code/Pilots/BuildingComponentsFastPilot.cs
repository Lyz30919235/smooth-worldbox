using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Zero-thread-overhead sparse active-component dispatcher for BatchBuildings.updateComponents().
    /// Phase 0 profiling proved 1536x1536 (116k buildings, 515 batches) spent 4.296 ms/f in
    /// update_components solely scanning 7,241 FULL_IDLE BuildingFruitGrowth bushes calling
    /// HashSet&lt;string&gt;.Contains("has_resources").
    /// Maintains a per-batch ordered active cache that sleeps FULL_IDLE fruit bushes and no-op
    /// Beehive components, wakes immediately on setHaveResourcesToCollect/reset/state changes,
    /// inlines Wheat and BuildingSmokeEffect (hoisting Time.deltaTime), and dispatches all
    /// other/multi/custom-mod components untouched in exact vanilla order.
    /// </summary>
    public static class BuildingComponentsFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const byte KindGeneric = 0;
        private const byte KindWheat = 1;
        private const byte KindFruit = 2;
        private const byte KindSmoke = 3;

        private struct ActiveSlot
        {
            public Building B;
            public BaseBuildingComponent Comp;
            public byte Kind;
        }

        private sealed class BatchCompCache
        {
            public BatchBuildings Batch;
            public ObjectContainer<Building> Container;
            public bool Dirty = true;
            public int LastCount = -1;
            public Building[] LastArrayRef;
            public ActiveSlot[] Slots = Array.Empty<ActiveSlot>();
            public int ActiveCount;
            public bool HasSmoke;
        }

        private static BatchCompCache[] _caches = Array.Empty<BatchCompCache>();

        public static long FastCalls;
        public static long EmptyBatchSkips;
        public static long CacheRebuilds;
        public static long ActiveDispatched;
        public static long SleepingSkippedOnRebuild;
        public static long WakeEvents;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo targetUpdate = typeof(BatchBuildings).GetMethod("updateComponents", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo targetSetRes = typeof(Building).GetMethod("setHaveResourcesToCollect", AllInstance, null, new[] { typeof(bool) }, null);
            MethodInfo targetFruitReset = typeof(BuildingFruitGrowth).GetMethod("reset", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo targetSetState = typeof(Building).GetMethod("setState", AllInstance, null, new[] { typeof(BuildingState) }, null);
            MethodInfo targetSetAnim = typeof(Building).GetMethod("setAnimationState", AllInstance, null, new[] { typeof(BuildingAnimationState) }, null);
            MethodInfo targetClear = typeof(BuildingManager).GetMethod("clear", AllInstance, null, Type.EmptyTypes, null);

            MethodInfo compBldUpdate = typeof(Building).GetMethod("updateComponents", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compIsUsable = typeof(Building).GetMethod("isUsable", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo compHasRes = typeof(Building).GetMethod("hasResourcesToCollect", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo compFruitUpdate = typeof(BuildingFruitGrowth).GetMethod("update", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compWheatUpdate = typeof(Wheat).GetMethod("update", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compSmokeUpdate = typeof(BuildingSmokeEffect).GetMethod("update", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compBeehiveUpdate = typeof(Beehive).GetMethod("update", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compAddFlag = typeof(BaseSystemData).GetMethod("addFlag", AllInstance, null, new[] { typeof(string) }, null);
            MethodInfo compRemoveFlag = typeof(BaseSystemData).GetMethod("removeFlag", AllInstance, null, new[] { typeof(string) }, null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyBuildingsComponentsFast,
                Targets = new MethodBase[]
                {
                    targetUpdate,
                    targetSetRes,
                    targetFruitReset,
                    targetSetState,
                    targetSetAnim,
                    targetClear
                },
                Companions = new MethodBase[]
                {
                    compBldUpdate,
                    compIsUsable,
                    compHasRes,
                    compFruitUpdate,
                    compWheatUpdate,
                    compSmokeUpdate,
                    compBeehiveUpdate,
                    compAddFlag,
                    compRemoveFlag
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = targetUpdate,
                        Prefix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(UpdateComponentsPrefix))
                    },
                    new PatchSpec
                    {
                        Target = targetSetRes,
                        Postfix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(SetHaveResourcesPostfix))
                    },
                    new PatchSpec
                    {
                        Target = targetFruitReset,
                        Postfix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(FruitResetPostfix))
                    },
                    new PatchSpec
                    {
                        Target = targetSetState,
                        Postfix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(SetStatePostfix))
                    },
                    new PatchSpec
                    {
                        Target = targetSetAnim,
                        Postfix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(SetAnimStatePostfix))
                    },
                    new PatchSpec
                    {
                        Target = targetClear,
                        Postfix = new HarmonyMethod(typeof(BuildingComponentsFastPilot), nameof(BuildingManagerClearPostfix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableBuildingsComponentsFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            BatchCompCache[] arr = _caches;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    BatchCompCache c = arr[i];
                    if (c != null)
                    {
                        c.Dirty = true;
                        c.ActiveCount = 0;
                        c.LastCount = -1;
                        c.LastArrayRef = null;
                        c.Batch = null;
                        c.Container = null;
                        if (c.Slots != null && c.Slots.Length > 0)
                        {
                            Array.Clear(c.Slots, 0, c.Slots.Length);
                        }
                    }
                }
            }
        }

        private static void MarkBuildingBatchDirty(Building b)
        {
            if (b == null)
            {
                return;
            }
            BatchBuildings batch = b.batch;
            if (batch == null)
            {
                return;
            }
            int id = batch.batch_id;
            BatchCompCache[] caches = _caches;
            if ((uint)id < (uint)caches.Length)
            {
                BatchCompCache cache = caches[id];
                if (cache != null)
                {
                    cache.Dirty = true;
                    Interlocked.Increment(ref WakeEvents);
                }
            }
        }

        private static void SetHaveResourcesPostfix(Building __instance)
        {
            if (__instance != null && __instance.component_fruit_growth != null)
            {
                MarkBuildingBatchDirty(__instance);
            }
        }

        private static void FruitResetPostfix(BuildingFruitGrowth __instance)
        {
            if (__instance != null)
            {
                MarkBuildingBatchDirty(__instance.building);
            }
        }

        private static void SetStatePostfix(Building __instance)
        {
            if (__instance != null && __instance.components_list != null)
            {
                MarkBuildingBatchDirty(__instance);
            }
        }

        private static void SetAnimStatePostfix(Building __instance)
        {
            if (__instance != null && __instance.components_list != null)
            {
                MarkBuildingBatchDirty(__instance);
            }
        }

        private static void BuildingManagerClearPostfix()
        {
            ClearScratch();
        }

        private static BatchCompCache GetOrCreateCache(BatchBuildings batch, ObjectContainer<Building> container)
        {
            int id = batch.batch_id;
            if (id < 0)
            {
                return null;
            }

            if (id >= _caches.Length)
            {
                int newLen = Math.Max(id + 1, Math.Max(128, _caches.Length * 2));
                Array.Resize(ref _caches, newLen);
            }

            BatchCompCache cache = _caches[id];
            if (cache == null)
            {
                cache = new BatchCompCache
                {
                    Batch = batch,
                    Container = container,
                    Dirty = true
                };
                _caches[id] = cache;
            }
            else if (!ReferenceEquals(cache.Batch, batch) || !ReferenceEquals(cache.Container, container))
            {
                cache.Batch = batch;
                cache.Container = container;
                cache.Dirty = true;
                cache.LastCount = -1;
                cache.LastArrayRef = null;
                cache.ActiveCount = 0;
                cache.HasSmoke = false;
            }

            return cache;
        }

        private static void RebuildCache(BatchCompCache cache, Building[] arr, int cnt)
        {
            if (cache.Slots.Length < cnt)
            {
                cache.Slots = new ActiveSlot[Math.Max(cnt, Math.Max(16, cache.Slots.Length * 2))];
            }

            ActiveSlot[] slots = cache.Slots;
            int outCount = 0;
            bool hasSmoke = false;
            int skippedSleeping = 0;

            for (int i = 0; i < cnt; i++)
            {
                Building b = arr[i];
                if (b == null || !b.isUsable())
                {
                    continue;
                }

                ListPool<BaseBuildingComponent> comps = b.components_list;
                if (comps == null)
                {
                    continue;
                }

                int cc = comps.Count;
                if (cc == 0)
                {
                    continue;
                }

                if (cc == 1)
                {
                    BaseBuildingComponent comp = comps[0];
                    if (comp == null)
                    {
                        continue;
                    }

                    if (ReferenceEquals(comp, b.component_fruit_growth))
                    {
                        if (b.isNormal() && b.hasResourcesToCollect())
                        {
                            skippedSleeping++;
                            continue;
                        }
                        slots[outCount++] = new ActiveSlot { B = b, Comp = comp, Kind = KindFruit };
                        continue;
                    }

                    if (comp.GetType() == typeof(Beehive))
                    {
                        skippedSleeping++;
                        continue;
                    }

                    if (ReferenceEquals(comp, b.component_wheat))
                    {
                        slots[outCount++] = new ActiveSlot { B = b, Comp = comp, Kind = KindWheat };
                        continue;
                    }

                    if (comp.GetType() == typeof(BuildingSmokeEffect))
                    {
                        hasSmoke = true;
                        slots[outCount++] = new ActiveSlot { B = b, Comp = comp, Kind = KindSmoke };
                        continue;
                    }
                }

                slots[outCount++] = new ActiveSlot { B = b, Comp = null, Kind = KindGeneric };
            }

            if (outCount < cache.ActiveCount)
            {
                Array.Clear(slots, outCount, cache.ActiveCount - outCount);
            }

            cache.ActiveCount = outCount;
            cache.HasSmoke = hasSmoke;
            cache.Dirty = false;
            cache.LastCount = cnt;
            cache.LastArrayRef = arr;

            Interlocked.Increment(ref CacheRebuilds);
            if (skippedSleeping > 0)
            {
                Interlocked.Add(ref SleepingSkippedOnRebuild, skippedSleeping);
            }
        }

        private static bool UpdateComponentsPrefix(BatchBuildings __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotBuildingsComponentsFast,
                    ModSettings.EffectiveBuildingsComponentsFast))
            {
                return true;
            }

            try
            {
                ObjectContainer<Building> c = __instance._cur_container;
                if (c == null || (c.Count == 0 && !c.isDirtyContainer()))
                {
                    return false;
                }

                bool containerChanged = false;
                if (c.isDirtyContainer())
                {
                    c.checkAddRemove();
                    containerChanged = true;
                }

                int cnt = c.Count;
                if (cnt == 0)
                {
                    return false;
                }

                BatchCompCache cache = GetOrCreateCache(__instance, c);
                if (cache == null)
                {
                    return true;
                }

                if (containerChanged)
                {
                    cache.Dirty = true;
                }

                if (World.world.isPaused())
                {
                    return false;
                }

                Interlocked.Increment(ref FastCalls);

                bool arrayDirty = c._dirty_array;
                Building[] arr = c._array;
                if (!cache.Dirty && !arrayDirty && cache.LastCount == cnt && ReferenceEquals(cache.LastArrayRef, arr))
                {
                    if (cache.ActiveCount == 0)
                    {
                        Interlocked.Increment(ref EmptyBatchSkips);
                        return false;
                    }
                }
                else
                {
                    arr = c.getFastSimpleArray();
                    __instance._array = arr;
                    __instance._count = cnt;
                    RebuildCache(cache, arr, cnt);
                    if (cache.ActiveCount == 0)
                    {
                        Interlocked.Increment(ref EmptyBatchSkips);
                        return false;
                    }
                }

                float elapsed = __instance._elapsed;
                float frameDt = cache.HasSmoke ? Time.deltaTime : 0f;
                ActiveSlot[] slots = cache.Slots;
                int activeCount = cache.ActiveCount;

                for (int i = 0; i < activeCount; i++)
                {
                    ActiveSlot slot = slots[i];
                    Building b = slot.B;
                    if (b == null || !b.isUsable())
                    {
                        cache.Dirty = true;
                        continue;
                    }

                    switch (slot.Kind)
                    {
                        case KindWheat:
                        {
                            Wheat w = (Wheat)slot.Comp;
                            b.data.grow_time += elapsed;
                            if (w._current_level != w._max_level)
                            {
                                float need = b.asset.growth_time * (float)(w._current_level + 1);
                                if (!(b.data.grow_time < need))
                                {
                                    w.grow();
                                }
                            }
                            break;
                        }
                        case KindFruit:
                        {
                            ((BuildingFruitGrowth)slot.Comp).update(elapsed);
                            break;
                        }
                        case KindSmoke:
                        {
                            BuildingSmokeEffect s = (BuildingSmokeEffect)slot.Comp;
                            if (b.asset.smoke && !b.isUnderConstruction())
                            {
                                if (s.smokeTimer > 0f)
                                {
                                    s.smokeTimer -= frameDt;
                                }
                                else
                                {
                                    s.smokeTimer = b.asset.smoke_interval;
                                    World.world.particles_smoke.spawn(s.centerTopVec.x, s.centerTopVec.y, pRemoveCooldown: true);
                                }
                            }
                            break;
                        }
                        default:
                        {
                            b.updateComponents(elapsed);
                            break;
                        }
                    }
                }

                Interlocked.Add(ref ActiveDispatched, activeCount);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyBuildingsComponentsFast, ex);
                return true;
            }
        }

        internal static bool DebugIsBuildingActiveInCache(Building b)
        {
            if (b == null || b.batch == null) return false;
            int id = b.batch.batch_id;
            if ((uint)id >= (uint)_caches.Length) return false;
            BatchCompCache cache = _caches[id];
            if (cache == null) return false;
            for (int i = 0; i < cache.ActiveCount; i++)
            {
                if (ReferenceEquals(cache.Slots[i].B, b)) return true;
            }
            return false;
        }
    }
}
