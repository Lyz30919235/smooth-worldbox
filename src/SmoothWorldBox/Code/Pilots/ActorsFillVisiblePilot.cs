using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using ai.behaviours;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Two-pass lock-free parallelization of ActorManager.fillVisibleObjects().
    /// All checks inside fillVisibleObjects() are pure field reads with zero Unity API calls
    /// and zero side effects. Phase 1 computes an 8-bit mask per actor and per-block counts;
    /// main thread runs prefix sums; Phase 3 scatters actors into disjoint slices of all 8
    /// ActorVisibleDataArray buffers in exact vanilla order.
    /// </summary>
    public static class ActorsFillVisiblePilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const int ListCount = 8;
        private const byte MaskAvatar = 1 << 0;
        private const byte MaskFavorite = 1 << 1;
        private const byte MaskVisible = 1 << 2;
        private const byte MaskAlive = 1 << 3;
        private const byte MaskBanner = 1 << 4;
        private const byte MaskStatus = 1 << 5;
        private const byte MaskJustAte = 1 << 6;
        private const byte MaskSocialize = 1 << 7;

        private static byte[] _masks = Array.Empty<byte>();
        private static int[] _blockCounts = Array.Empty<int>();
        private static int[] _blockOffsets = Array.Empty<int>();
        private static Actor[] _controlledCopy = Array.Empty<Actor>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;
        public static int LastActorsProcessed;
        public static int LastVisibleCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(ActorManager).GetMethod(
                "fillVisibleObjects",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo companionPrepareLists = typeof(ActorManager).GetMethod(
                "prepareLists",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionClearLists = typeof(ActorManager).GetMethod(
                "clearLists",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsFavorite = typeof(Actor).GetMethod(
                "isFavorite",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsLying = typeof(Actor).GetMethod(
                "isLying",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsAttackReady = typeof(Actor).GetMethod(
                "isAttackReady",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionHasStatus = typeof(BaseSimObject).GetMethod(
                "hasAnyStatusEffectToRender",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionControlling = typeof(ControllableUnit).GetMethod(
                "isControllingUnit",
                AllStatic,
                null,
                new[] { typeof(Actor) },
                null);
            MethodInfo companionGetMonthsSince = typeof(Date).GetMethod(
                "getMonthsSince",
                AllStatic,
                null,
                new[] { typeof(double) },
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyActorsFillVisible,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionPrepareLists,
                    companionClearLists,
                    companionIsFavorite,
                    companionIsLying,
                    companionIsAttackReady,
                    companionHasStatus,
                    companionControlling,
                    companionGetMonthsSince
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(ActorsFillVisiblePilot), nameof(FillVisibleObjectsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableActorsFillVisible,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            if (_controlledCopy != null && _controlledCopy.Length > 0)
            {
                Array.Clear(_controlledCopy, 0, _controlledCopy.Length);
            }
        }

        private static bool FillVisibleObjectsPrefix(ActorManager __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotActorsFillVisible,
                    ModSettings.EffectiveActorsFillVisible))
            {
                return true;
            }

            try
            {
                int count = __instance.Count;
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelVisibleActors || workers <= 1)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();

                __instance.prepareArray();
                Actor[] simpleArray = __instance.getSimpleArray();
                bool renderGameplay = MapBox.isRenderGameplay();
                double curWorldTime = World.world.getCurWorldTime();

                int controlledCount = 0;
                if (ControllableUnit.isControllingUnit())
                {
                    var controlledSet = ControllableUnit._units;
                    if (controlledSet != null && controlledSet.Count > 0)
                    {
                        controlledCount = controlledSet.Count;
                        if (_controlledCopy.Length < controlledCount)
                        {
                            _controlledCopy = new Actor[Math.Max(controlledCount, 8)];
                        }
                        int idx = 0;
                        foreach (Actor ca in controlledSet)
                        {
                            _controlledCopy[idx++] = ca;
                        }
                    }
                }

                Actor[] controlledCopy = _controlledCopy;
                EnsureBuffers(count, workers);
                byte[] masks = _masks;
                int[] blockCounts = _blockCounts;
                int[] blockOffsets = _blockOffsets;
                ParallelOptions options = World.world.parallel_options;

                // Pass 1: evaluate 8-bit membership mask and per-block counts (pure read-only).
                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    int c0 = 0, c1 = 0, c2 = 0, c3 = 0, c4 = 0, c5 = 0, c6 = 0, c7 = 0;

                    for (int i = start; i < end; i++)
                    {
                        Actor actor = simpleArray[i];
                        ActorAsset asset = actor.asset;
                        WorldTile curTile = actor.current_tile;
                        TileZone zone = curTile != null ? curTile.zone : null;
                        if (zone == null)
                        {
                            masks[i] = 0;
                            continue;
                        }
                        byte m = 0;

                        if (asset.has_avatar_prefab)
                        {
                            m |= MaskAvatar;
                            c0++;
                        }

                        if (actor.isFavorite() && !asset.hide_favorite_icon && zone.visible)
                        {
                            bool isControlled = false;
                            if (controlledCount > 0)
                            {
                                for (int k = 0; k < controlledCount; k++)
                                {
                                    if (ReferenceEquals(controlledCopy[k], actor))
                                    {
                                        isControlled = true;
                                        break;
                                    }
                                }
                            }
                            if (!isControlled)
                            {
                                m |= MaskFavorite;
                                c1++;
                            }
                        }

                        if (zone.visible && renderGameplay && actor.is_visible)
                        {
                            m |= MaskVisible;
                            c2++;

                            if (actor.isAlive())
                            {
                                m |= MaskAlive;
                                c3++;

                                if (actor.is_army_captain)
                                {
                                    m |= MaskBanner;
                                    c4++;
                                }

                                if (asset.render_status_effects && actor.hasAnyStatusEffectToRender())
                                {
                                    m |= MaskStatus;
                                    c5++;
                                }

                                if (actor.timestamp_session_ate_food > 0.0)
                                {
                                    m |= MaskJustAte;
                                    c6++;
                                }

                                BehaviourActionActor action = actor.ai.action;
                                if (action != null && action.socialize)
                                {
                                    m |= MaskSocialize;
                                    c7++;
                                }
                                else if (actor.is_forced_socialize_icon
                                    && !actor.is_moving
                                    && !actor.isLying()
                                    && actor.isAttackReady()
                                    && (int)((curWorldTime - actor.is_forced_socialize_timestamp) / 5.0) < 1)
                                {
                                    m |= MaskSocialize;
                                    c7++;
                                }
                            }
                        }

                        masks[i] = m;
                    }

                    int b = w * ListCount;
                    blockCounts[b + 0] = c0;
                    blockCounts[b + 1] = c1;
                    blockCounts[b + 2] = c2;
                    blockCounts[b + 3] = c3;
                    blockCounts[b + 4] = c4;
                    blockCounts[b + 5] = c5;
                    blockCounts[b + 6] = c6;
                    blockCounts[b + 7] = c7;
                });

                // Pass 2: compute exact prefix sums on main thread and set final counts.
                ActorVisibleDataArray arrAvatar = __instance.visible_units_avatars;
                ActorVisibleDataArray arrFav = __instance.visible_units_with_favorite;
                ActorVisibleDataArray arrVis = __instance.visible_units;
                ActorVisibleDataArray arrAlive = __instance.visible_units_alive;
                ActorVisibleDataArray arrBanner = __instance.visible_units_with_banner;
                ActorVisibleDataArray arrStatus = __instance.visible_units_with_status;
                ActorVisibleDataArray arrAte = __instance.visible_units_just_ate;
                ActorVisibleDataArray arrSoc = __instance.visible_units_socialize;

                int t0 = arrAvatar.count;
                int t1 = arrFav.count;
                int t2 = 0;
                int t3 = 0;
                int t4 = arrBanner.count;
                int t5 = arrStatus.count;
                int t6 = arrAte.count;
                int t7 = arrSoc.count;

                for (int w = 0; w < workers; w++)
                {
                    int b = w * ListCount;
                    blockOffsets[b + 0] = t0; t0 += blockCounts[b + 0];
                    blockOffsets[b + 1] = t1; t1 += blockCounts[b + 1];
                    blockOffsets[b + 2] = t2; t2 += blockCounts[b + 2];
                    blockOffsets[b + 3] = t3; t3 += blockCounts[b + 3];
                    blockOffsets[b + 4] = t4; t4 += blockCounts[b + 4];
                    blockOffsets[b + 5] = t5; t5 += blockCounts[b + 5];
                    blockOffsets[b + 6] = t6; t6 += blockCounts[b + 6];
                    blockOffsets[b + 7] = t7; t7 += blockCounts[b + 7];
                }

                arrAvatar.count = t0;
                arrFav.count = t1;
                arrVis.count = t2;
                arrAlive.count = t3;
                arrBanner.count = t4;
                arrStatus.count = t5;
                arrAte.count = t6;
                arrSoc.count = t7;

                Actor[] d0 = arrAvatar.array;
                Actor[] d1 = arrFav.array;
                Actor[] d2 = arrVis.array;
                Actor[] d3 = arrAlive.array;
                Actor[] d4 = arrBanner.array;
                Actor[] d5 = arrStatus.array;
                Actor[] d6 = arrAte.array;
                Actor[] d7 = arrSoc.array;

                // Pass 3: lock-free scatter into disjoint slices (preserves exact vanilla ordering).
                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    int b = w * ListCount;
                    int o0 = blockOffsets[b + 0];
                    int o1 = blockOffsets[b + 1];
                    int o2 = blockOffsets[b + 2];
                    int o3 = blockOffsets[b + 3];
                    int o4 = blockOffsets[b + 4];
                    int o5 = blockOffsets[b + 5];
                    int o6 = blockOffsets[b + 6];
                    int o7 = blockOffsets[b + 7];

                    for (int i = start; i < end; i++)
                    {
                        byte m = masks[i];
                        if (m == 0)
                        {
                            continue;
                        }

                        Actor actor = simpleArray[i];
                        if ((m & MaskAvatar) != 0) d0[o0++] = actor;
                        if ((m & MaskFavorite) != 0) d1[o1++] = actor;
                        if ((m & MaskVisible) != 0) d2[o2++] = actor;
                        if ((m & MaskAlive) != 0) d3[o3++] = actor;
                        if ((m & MaskBanner) != 0) d4[o4++] = actor;
                        if ((m & MaskStatus) != 0) d5[o5++] = actor;
                        if ((m & MaskJustAte) != 0) d6[o6++] = actor;
                        if ((m & MaskSocialize) != 0) d7[o7++] = actor;
                    }
                });

                if (controlledCount > 0)
                {
                    Array.Clear(controlledCopy, 0, controlledCount);
                }

                LastActorsProcessed = count;
                LastVisibleCount = t2;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyActorsFillVisible, ex);
                return true;
            }
        }

        private static void EnsureBuffers(int actorCount, int workers)
        {
            if (_masks.Length < actorCount)
            {
                _masks = new byte[Math.Max(actorCount, _masks.Length * 2)];
            }
            int need = workers * ListCount;
            if (_blockCounts.Length < need)
            {
                _blockCounts = new int[need];
                _blockOffsets = new int[need];
            }
        }

        private static int ResolveWorkerCount(int actorCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, actorCount / 512);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
