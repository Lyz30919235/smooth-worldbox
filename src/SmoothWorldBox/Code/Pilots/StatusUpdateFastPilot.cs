using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Two-tier lossless accelerator for StatusManager.update(float):
    /// - Below MinParallelStatuses: single-pass fused loop (inline update + inline anim + skip
    ///   redundant checkDead reverse scan when zero statuses finished and no callbacks ran).
    /// - At/above MinParallelStatuses: lock-free parallel timer/default-anim update and prefilter,
    ///   followed by exact ordered main-thread commit for callbacks/expirations/custom delegates
    ///   and exact reverse-order checkDead removal.
    /// Fully compatible with custom StatusAssets added by third-party mods.
    /// </summary>
    public static class StatusUpdateFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MethodInfo _defaultGetSpritesMethod;
        private static bool _defaultSpritesMethodInitialized;

        private static int[] _deadIndices = Array.Empty<int>();
        private static List<int>[] _workerMainBufs = Array.Empty<List<int>>();
        private static List<int>[] _workerDeadBufs = Array.Empty<List<int>>();
        private static readonly List<int> _extraMainFinished = new List<int>(64);

        public static long SinglePassRuns;
        public static long ParallelRuns;
        public static long CheckDeadSkipped;
        public static long LastCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(StatusManager).GetMethod(
                "update",
                AllInstance,
                null,
                new[] { typeof(float) },
                null);

            MethodInfo compUpdateStatuses = typeof(StatusManager).GetMethod("updateStatuses", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compCheckDead = typeof(StatusManager).GetMethod("checkDead", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo compRemoveObj = typeof(StatusManager).GetMethod("removeObject", AllInstance, null, new[] { typeof(Status) }, null);
            MethodInfo compStatusUpdate = typeof(Status).GetMethod("update", AllInstance, null, new[] { typeof(float), typeof(float) }, null);
            MethodInfo compStatusAction = typeof(Status).GetMethod("updateActionTimer", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compStatusAnim = typeof(Status).GetMethod("updateAnimationFrame", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo compStatusFinish = typeof(Status).GetMethod("finish", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo compSimRemove = typeof(BaseSimObject).GetMethod("removeFinishedStatusEffect", AllInstance, null, new[] { typeof(Status) }, null);
            MethodInfo compBaseUpdate = typeof(SystemManager<Status, StatusData>).GetMethod("update", AllInstance, null, new[] { typeof(float) }, null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyStatusUpdateFast,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    compUpdateStatuses,
                    compCheckDead,
                    compRemoveObj,
                    compStatusUpdate,
                    compStatusAction,
                    compStatusAnim,
                    compStatusFinish,
                    compSimRemove,
                    compBaseUpdate
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(StatusUpdateFastPilot), nameof(StatusUpdatePrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableStatusUpdateFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            _extraMainFinished.Clear();
            if (_workerMainBufs != null)
            {
                for (int i = 0; i < _workerMainBufs.Length; i++)
                {
                    _workerMainBufs[i]?.Clear();
                }
            }
            if (_workerDeadBufs != null)
            {
                for (int i = 0; i < _workerDeadBufs.Length; i++)
                {
                    _workerDeadBufs[i]?.Clear();
                }
            }
        }

        private static MethodInfo GetDefaultSpritesMethod()
        {
            if (!_defaultSpritesMethodInitialized)
            {
                try
                {
                    StatusAsset probe = new StatusAsset();
                    _defaultGetSpritesMethod = probe.get_sprites_count?.Method;
                }
                catch
                {
                    _defaultGetSpritesMethod = null;
                }
                _defaultSpritesMethodInitialized = true;
            }
            return _defaultGetSpritesMethod;
        }

        private static bool CanFastReadSpritesCount(StatusAsset asset, MethodInfo defaultMethod)
        {
            return defaultMethod != null
                && asset != null
                && asset.get_sprites_count != null
                && asset.get_sprites_count.Method == defaultMethod
                && asset.sprite_list != null;
        }

        private static bool StatusUpdatePrefix(StatusManager __instance, float pElapsed, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotStatusUpdateFast,
                    ModSettings.EffectiveStatusUpdateFast))
            {
                return true;
            }

            try
            {
                List<Status> list = __instance.list;
                if (list == null)
                {
                    return false;
                }

                int count = list.Count;
                LastCount = count;
                if (count == 0)
                {
                    Interlocked.Increment(ref CheckDeadSkipped);
                    return false;
                }

                float pWorldTime = (float)World.world.getCurWorldTime();
                double worldTimeD = (double)pWorldTime;
                bool paused = World.world.isPaused();
                MethodInfo defaultSpritesMethod = GetDefaultSpritesMethod();

                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelStatuses || workers <= 1)
                {
                    RunSinglePass(__instance, list, count, pElapsed, worldTimeD, paused, defaultSpritesMethod);
                    Interlocked.Increment(ref SinglePassRuns);
                }
                else
                {
                    RunParallelPass(__instance, list, count, workers, pElapsed, pWorldTime, worldTimeD, paused, defaultSpritesMethod);
                    Interlocked.Increment(ref ParallelRuns);
                }

                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyStatusUpdateFast, ex);
                return true;
            }
        }

        internal static void RunSinglePass(
            StatusManager manager,
            List<Status> list,
            int count,
            float pElapsed,
            double worldTimeD,
            bool paused,
            MethodInfo defaultSpritesMethod)
        {
            if (_deadIndices.Length < count)
            {
                _deadIndices = new int[Math.Max(count, Math.Max(64, _deadIndices.Length * 2))];
            }

            int[] deadIndices = _deadIndices;
            int deadCount = 0;
            bool anyCallback = false;

            for (int i = 0; i < count; i++)
            {
                Status s = list[i];
                if (s == null)
                {
                    continue;
                }

                if (s._finished)
                {
                    deadIndices[deadCount++] = i;
                    continue;
                }

                StatusAsset a = s._asset;
                if (!paused)
                {
                    if (s._has_action)
                    {
                        if (s._action_timer > 0f)
                        {
                            s._action_timer -= pElapsed;
                        }
                        else
                        {
                            s._action_timer = a.action_interval;
                            BaseSimObject sim = s._sim_object;
                            if (sim != null && sim.isAlive())
                            {
                                WorldAction act = a.action;
                                if (act != null)
                                {
                                    anyCallback = true;
                                    act.Invoke(sim, sim.current_tile);
                                }
                            }
                        }
                    }

                    if (worldTimeD >= s._end_time)
                    {
                        s._finished = true;
                        deadIndices[deadCount++] = i;
                        BaseSimObject sim = s._sim_object;
                        if (sim != null && sim.isAlive())
                        {
                            WorldAction af = a.action_finish;
                            if (af != null)
                            {
                                anyCallback = true;
                                af.Invoke(sim, sim.current_tile);
                            }
                        }
                    }
                }

                if ((!paused || (a != null && a.is_animated_in_pause)) && s._is_animated)
                {
                    s._anim_timer -= pElapsed;
                    if (s._anim_timer <= 0f)
                    {
                        int num = CanFastReadSpritesCount(a, defaultSpritesMethod)
                            ? a.sprite_list.Length
                            : s.get_sprites_count;
                        s._anim_timer = s._anim_time_between_frames;
                        s._anim_frame++;
                        if (s._anim_frame >= num)
                        {
                            s._anim_frame = (a != null && a.loop) ? 0 : (num - 1);
                        }
                    }
                }
            }

            if (anyCallback)
            {
                // A callback may have finished other statuses; perform exact full reverse scan.
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Status s = list[i];
                    if (s != null && s.is_finished)
                    {
                        manager.removeObject(s);
                    }
                }
            }
            else if (deadCount > 0)
            {
                for (int d = deadCount - 1; d >= 0; d--)
                {
                    Status s = list[deadIndices[d]];
                    if (s != null && s.is_finished)
                    {
                        manager.removeObject(s);
                    }
                }
            }
            else
            {
                Interlocked.Increment(ref CheckDeadSkipped);
            }
        }

        internal static void RunParallelPass(
            StatusManager manager,
            List<Status> list,
            int count,
            int workers,
            float pElapsed,
            float pWorldTime,
            double worldTimeD,
            bool paused,
            MethodInfo defaultSpritesMethod)
        {
            EnsureWorkerBuffers(workers);
            List<int>[] mainBufs = _workerMainBufs;
            List<int>[] deadBufs = _workerDeadBufs;
            ParallelOptions options = World.world.parallel_options;

            // Phase 1: lock-free parallel update of pure-timer/default-anim entries & prefilter main-thread items.
            Parallel.For(0, workers, options, w =>
            {
                int start = (int)((long)w * count / workers);
                int end = (int)((long)(w + 1) * count / workers);
                List<int> mainBuf = mainBufs[w];
                List<int> deadBuf = deadBufs[w];
                mainBuf.Clear();
                deadBuf.Clear();

                for (int i = start; i < end; i++)
                {
                    Status s = list[i];
                    if (s == null)
                    {
                        continue;
                    }

                    if (s._finished)
                    {
                        deadBuf.Add(i);
                        continue;
                    }

                    StatusAsset a = s._asset;
                    bool needMain = false;

                    if (!paused)
                    {
                        if (s._has_action && s._action_timer <= 0f)
                        {
                            needMain = true;
                        }
                        if (worldTimeD >= s._end_time)
                        {
                            needMain = true;
                        }
                    }

                    if (!needMain && (!paused || (a != null && a.is_animated_in_pause)) && s._is_animated)
                    {
                        if (s._anim_timer <= pElapsed && !CanFastReadSpritesCount(a, defaultSpritesMethod))
                        {
                            needMain = true;
                        }
                    }

                    if (needMain)
                    {
                        mainBuf.Add(i);
                        continue;
                    }

                    // Safe private-field updates for this Status instance only.
                    if (!paused && s._has_action)
                    {
                        s._action_timer -= pElapsed;
                    }

                    if ((!paused || (a != null && a.is_animated_in_pause)) && s._is_animated)
                    {
                        s._anim_timer -= pElapsed;
                        if (s._anim_timer <= 0f)
                        {
                            int num = a.sprite_list.Length;
                            s._anim_timer = s._anim_time_between_frames;
                            s._anim_frame++;
                            if (s._anim_frame >= num)
                            {
                                s._anim_frame = a.loop ? 0 : (num - 1);
                            }
                        }
                    }
                }
            });

            // Phase 2: main-thread commit in exact vanilla forward order (0..count-1).
            bool anyCallback = false;
            bool anyNewDead = false;
            _extraMainFinished.Clear();

            for (int w = 0; w < workers; w++)
            {
                List<int> mainBuf = mainBufs[w];
                for (int k = 0; k < mainBuf.Count; k++)
                {
                    int idx = mainBuf[k];
                    Status s = list[idx];
                    if (s == null || s._finished)
                    {
                        continue;
                    }

                    StatusAsset a = s._asset;
                    if (!paused)
                    {
                        if (s._has_action && s._action_timer <= 0f && a?.action != null)
                        {
                            anyCallback = true;
                        }
                        if (worldTimeD >= s._end_time && a?.action_finish != null)
                        {
                            anyCallback = true;
                        }
                        s.update(pElapsed, pWorldTime);
                        if (s._finished)
                        {
                            anyNewDead = true;
                            _extraMainFinished.Add(idx);
                        }
                    }

                    if (!paused || (a != null && a.is_animated_in_pause))
                    {
                        s.updateAnimationFrame(pElapsed);
                    }
                }
            }

            // Phase 3: exact reverse-order checkDead removal.
            if (anyCallback)
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Status s = list[i];
                    if (s != null && s.is_finished)
                    {
                        manager.removeObject(s);
                    }
                }
                return;
            }

            bool anyPreDead = false;
            for (int w = 0; w < workers; w++)
            {
                if (deadBufs[w].Count > 0)
                {
                    anyPreDead = true;
                    break;
                }
            }

            if (!anyPreDead && !anyNewDead)
            {
                Interlocked.Increment(ref CheckDeadSkipped);
                return;
            }

            if (!anyNewDead)
            {
                for (int w = workers - 1; w >= 0; w--)
                {
                    List<int> deadBuf = deadBufs[w];
                    for (int k = deadBuf.Count - 1; k >= 0; k--)
                    {
                        Status s = list[deadBuf[k]];
                        if (s != null && s.is_finished)
                        {
                            manager.removeObject(s);
                        }
                    }
                }
            }
            else if (!anyPreDead)
            {
                for (int k = _extraMainFinished.Count - 1; k >= 0; k--)
                {
                    Status s = list[_extraMainFinished[k]];
                    if (s != null && s.is_finished)
                    {
                        manager.removeObject(s);
                    }
                }
            }
            else
            {
                // Merge two sorted ascending index lists (deadBufs + _extraMainFinished) in reverse.
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    Status s = list[i];
                    if (s != null && s.is_finished)
                    {
                        manager.removeObject(s);
                    }
                }
            }
        }

        private static void EnsureWorkerBuffers(int workers)
        {
            if (_workerMainBufs.Length < workers)
            {
                int oldLen = _workerMainBufs.Length;
                Array.Resize(ref _workerMainBufs, workers);
                Array.Resize(ref _workerDeadBufs, workers);
                for (int i = oldLen; i < workers; i++)
                {
                    _workerMainBufs[i] = new List<int>(64);
                    _workerDeadBufs[i] = new List<int>(16);
                }
            }
        }

        private static int ResolveWorkerCount(int statusCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, statusCount / 256);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
