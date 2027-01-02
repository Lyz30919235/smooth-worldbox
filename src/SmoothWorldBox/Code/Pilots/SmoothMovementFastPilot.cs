using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless zero-thread-pool inline fast path for BatchActors.u10_checkSmoothMovement().
    /// Phase 0 profiling proved 90.5%-91.1% of moving actors on Slot 6 are pure position
    /// interpolation without crossing tiles, and 99.8% share the default always-true check_flip
    /// delegate. Tile-crossing actors (5.2%) and calibration cases (3.8%-4.4%) delegate verbatim
    /// to vanilla Actor methods so TidesAndCities (Actor.moveTo / findCurrentTile) stays 100% intact.
    /// </summary>
    public static class SmoothMovementFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static MethodInfo _defaultCheckFlipMethod;
        private static bool _defaultFlipLookedUp;
        private static readonly Dictionary<ActorAsset, byte> AssetFlipModeCache = new Dictionary<ActorAsset, byte>(128);

        public static long FastCalls;
        public static long FastInterpCount;
        public static long CrossFallbackCount;
        public static long SkippedCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(BatchActors).GetMethod(
                "u10_checkSmoothMovement",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo cActorU10 = typeof(Actor).GetMethod("u10_checkSmoothMovement", AllInstance, null, new[] { typeof(float) }, null);
            MethodInfo cUpdateMovement = typeof(Actor).GetMethod("updateMovement", AllInstance, null, new[] { typeof(float), typeof(float) }, null);
            MethodInfo cCalibrate = typeof(Actor).GetMethod("checkCalibrateTargetPosition", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo cCheckFlip = typeof(Actor).GetMethod("checkFlip", AllInstance, null, Type.EmptyTypes, null);
            MethodInfo cSetFlip = typeof(Actor).GetMethod("setFlip", AllInstance, null, new[] { typeof(bool) }, null);
            MethodInfo cGetDelta = typeof(Actor).GetMethod("getMovementDelta", AllInstance, null, new[] { typeof(float), typeof(float) }, null);
            MethodInfo cHasRange = typeof(Actor).GetMethod("hasRangeAttack", AllInstance, null, Type.EmptyTypes, null);

            // Intentionally omit Actor.moveTo / updatePathMovement / findCurrentTile from Companions:
            // all tile-crossing actors delegate verbatim to vanilla Actor.updateMovement(elapsed).
            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeySmoothMovementFast,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    cActorU10,
                    cUpdateMovement,
                    cCalibrate,
                    cCheckFlip,
                    cSetFlip,
                    cGetDelta,
                    cHasRange
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(SmoothMovementFastPilot), nameof(U10Prefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableSmoothMovementFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            _defaultCheckFlipMethod = null;
            _defaultFlipLookedUp = false;
            AssetFlipModeCache.Clear();
        }

        private static byte ResolveAssetFlipMode(ActorAsset asset, MethodInfo defaultFlip)
        {
            if (AssetFlipModeCache.TryGetValue(asset, out byte mode))
            {
                return mode;
            }

            WorldAction cf = asset.check_flip;
            if (cf == null)
            {
                mode = 2; // custom / null path -> vanilla checkFlip()
            }
            else if (defaultFlip != null && ReferenceEquals(cf.Method, defaultFlip))
            {
                mode = 1; // default always-true flip
            }
            else
            {
                mode = 2;
            }

            AssetFlipModeCache[asset] = mode;
            return mode;
        }

        private static MethodInfo GetDefaultCheckFlipMethod()
        {
            if (!_defaultFlipLookedUp)
            {
                ActorAsset human = AssetManager.actor_library?.get("human");
                if (human?.check_flip != null)
                {
                    _defaultCheckFlipMethod = human.check_flip.Method;
                    _defaultFlipLookedUp = true;
                }
            }
            return _defaultCheckFlipMethod;
        }

        /// <summary>
        /// Runs the exact fast-path logic for one actor (used by both live Prefix and equivalence probe).
        /// Returns true if handled via pure inline interpolation, false if delegated to vanilla updateMovement.
        /// </summary>
        internal static bool ProcessActorFast(Actor a, float elapsed, bool notSonic, MethodInfo defaultFlip, out bool skipped)
        {
            if (a._update_done || a.is_immovable)
            {
                skipped = true;
                return false;
            }

            skipped = false;
            if (notSonic && a.beh_actor_target != null && !a.hasRangeAttack() && a.ai?.action != null && a.ai.action.calibrate_target_position)
            {
                a.checkCalibrateTargetPosition();
            }

            Vector2 cur = a.current_position;
            Vector2 nxt = a.next_step_position;
            float tx = nxt.x - cur.x;
            float ty = nxt.y - cur.y;
            float sqDist = tx * tx + ty * ty;

            float delta = a._current_combined_movement_speed * elapsed;
            if (delta < 0f)
            {
                delta = 0f;
            }

            float sqDelta = delta * delta;
            if (sqDist < sqDelta * 0.999f)
            {
                a.updateMovement(elapsed);
                return false;
            }

            float dist = (float)Math.Sqrt(sqDist);
            if (dist < delta)
            {
                a.updateMovement(elapsed);
                return false;
            }

            ActorAsset asset = a.asset;
            if (asset.can_flip)
            {
                if (ResolveAssetFlipMode(asset, defaultFlip) == 1)
                {
                    a.flip = cur.x < nxt.x;
                }
                else if (a.checkFlip())
                {
                    a.setFlip(cur.x < nxt.x);
                }
            }

            if (dist == 0f || dist <= delta)
            {
                a.current_position = nxt;
            }
            else
            {
                a.current_position = new Vector2(
                    cur.x + tx / dist * delta,
                    cur.y + ty / dist * delta);
            }

            return true;
        }

        private static bool U10Prefix(BatchActors __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotSmoothMovementFast,
                    ModSettings.EffectiveSmoothMovementFast))
            {
                return true;
            }

            try
            {
                if (!__instance.check(__instance._cur_container) || World.world.isPaused())
                {
                    return false;
                }

                Actor[] array = __instance._array;
                int count = __instance._count;
                if (count <= 0 || array == null)
                {
                    return false;
                }

                float elapsed = __instance._elapsed;
                bool notSonic = !Config.time_scale_asset.sonic;
                MethodInfo defaultFlip = GetDefaultCheckFlipMethod();

                long fastInterp = 0;
                long crossHits = 0;
                long skipped = 0;
                ActorAsset lastAsset = null;
                byte lastFlipMode = 0;

                for (int i = 0; i < count; i++)
                {
                    Actor a = array[i];
                    if (a._update_done || a.is_immovable)
                    {
                        skipped++;
                        continue;
                    }

                    if (notSonic && a.beh_actor_target != null && !a.hasRangeAttack() && a.ai?.action != null && a.ai.action.calibrate_target_position)
                    {
                        a.checkCalibrateTargetPosition();
                    }

                    Vector2 cur = a.current_position;
                    Vector2 nxt = a.next_step_position;
                    float tx = nxt.x - cur.x;
                    float ty = nxt.y - cur.y;
                    float sqDist = tx * tx + ty * ty;

                    float delta = a._current_combined_movement_speed * elapsed;
                    if (delta < 0f)
                    {
                        delta = 0f;
                    }

                    float sqDelta = delta * delta;
                    if (sqDist < sqDelta * 0.999f)
                    {
                        crossHits++;
                        a.updateMovement(elapsed);
                        continue;
                    }

                    float dist = (float)Math.Sqrt(sqDist);
                    if (dist < delta)
                    {
                        crossHits++;
                        a.updateMovement(elapsed);
                        continue;
                    }

                    ActorAsset asset = a.asset;
                    if (asset.can_flip)
                    {
                        byte mode;
                        if (ReferenceEquals(asset, lastAsset))
                        {
                            mode = lastFlipMode;
                        }
                        else
                        {
                            mode = ResolveAssetFlipMode(asset, defaultFlip);
                            lastAsset = asset;
                            lastFlipMode = mode;
                        }

                        if (mode == 1)
                        {
                            a.flip = cur.x < nxt.x;
                        }
                        else if (a.checkFlip())
                        {
                            a.setFlip(cur.x < nxt.x);
                        }
                    }

                    if (dist == 0f || dist <= delta)
                    {
                        a.current_position = nxt;
                    }
                    else
                    {
                        a.current_position = new Vector2(
                            cur.x + tx / dist * delta,
                            cur.y + ty / dist * delta);
                    }

                    fastInterp++;
                }

                FastCalls++;
                if (fastInterp > 0) FastInterpCount += fastInterp;
                if (crossHits > 0) CrossFallbackCount += crossHits;
                if (skipped > 0) SkippedCount += skipped;
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeySmoothMovementFast, ex);
                return true;
            }
        }
    }
}
