using System;
using System.Reflection;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Optional (default-OFF) adaptive frame rate unlocker.
    /// Unlocks Application.targetFrameRate to target high refresh rate under light load
    /// and smoothly falls back to 60 FPS under heavy simulation load to avoid CPU contention.
    /// Automatically degrades if OneHundredTwentyFPS_NML or an external PlayerConfig.setVsync patch is detected.
    /// </summary>
    public static class AdaptiveFpsPilot
    {
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private const float LightLoadEmaMs = 13.5f;
        private const float HeavyLoadEmaMs = 19.0f;
        private const int LightLoadPopLimit = 4000;
        private const float PromoteHoldSeconds = 1.5f;
        private const float DemoteHoldSeconds = 1.0f;

        private static float _emaFrameMs = 16.67f;
        private static float _promoteTimer;
        private static float _demoteTimer;
        private static bool _boosted;
        private static bool _wasEnabled;

        public static int CurrentAppliedFps { get; private set; } = 60;
        public static bool IsBoosted => _boosted;
        public static float EmaFrameMs => _emaFrameMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo setVsync = typeof(PlayerConfig).GetMethod(
                "setVsync",
                AllStatic,
                null,
                new[] { typeof(bool) },
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyAdaptiveFps,
                Targets = Array.Empty<MethodBase>(),
                Companions = new MethodBase[] { setVsync },
                Specs = Array.Empty<PatchSpec>(),
                CustomConflictCheck = DetectCompetingFpsAssembly,
                IsUserEnabled = () => ModSettings.EnableAdaptiveFps,
                OnHotDegraded = RestoreVanillaFrameRate
            });

            FeatureCircuitBreaker.SetStatus(
                FeatureCircuitBreaker.KeyAdaptiveFps,
                ModSettings.EnableAdaptiveFps ? FeatureStatus.Active : FeatureStatus.DisabledByUser);
        }

        private static string DetectCompetingFpsAssembly()
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                string asmName = loaded[i]?.GetName()?.Name;
                if (string.IsNullOrEmpty(asmName))
                {
                    continue;
                }

                if (asmName.IndexOf("OneHundredTwentyFPS", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return $"External FPS mod assembly detected: {asmName}";
                }
            }

            return null;
        }

        public static void OnUpdate()
        {
            bool runnable = FeatureCircuitBreaker.IsRunnableFast(
                FeatureCircuitBreaker.SlotAdaptiveFps,
                ModSettings.EnableAdaptiveFps);

            if (!runnable)
            {
                if (_wasEnabled)
                {
                    RestoreVanillaFrameRate();
                    _wasEnabled = false;
                }
                return;
            }

            _wasEnabled = true;

            // Respect vanilla VSync and 30 FPS lock.
            if (QualitySettings.vSyncCount > 0 || Config.fps_lock_30)
            {
                _boosted = false;
                _promoteTimer = 0f;
                _demoteTimer = 0f;
                CurrentAppliedFps = Application.targetFrameRate;
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f || dt > 1f)
            {
                return;
            }

            float ms = dt * 1000f;
            _emaFrameMs = _emaFrameMs * 0.90f + ms * 0.10f;
            int pop = World.world?.units != null ? World.world.units.Count : 0;
            int targetHigh = ModSettings.ClampInt(ModSettings.AdaptiveFpsTarget, 60, 240);

            if (!_boosted)
            {
                if (_emaFrameMs < LightLoadEmaMs && pop < LightLoadPopLimit && targetHigh > 60)
                {
                    _promoteTimer += dt;
                    _demoteTimer = 0f;
                    if (_promoteTimer >= PromoteHoldSeconds)
                    {
                        _boosted = true;
                        _promoteTimer = 0f;
                        ApplyTargetFps(targetHigh);
                    }
                }
                else
                {
                    _promoteTimer = 0f;
                    if (Application.targetFrameRate != 60)
                    {
                        ApplyTargetFps(60);
                    }
                }
            }
            else
            {
                if (_emaFrameMs > HeavyLoadEmaMs || pop >= LightLoadPopLimit || targetHigh <= 60)
                {
                    _demoteTimer += dt;
                    _promoteTimer = 0f;
                    if (_demoteTimer >= DemoteHoldSeconds || targetHigh <= 60)
                    {
                        _boosted = false;
                        _demoteTimer = 0f;
                        ApplyTargetFps(60);
                    }
                }
                else
                {
                    _demoteTimer = 0f;
                    if (Application.targetFrameRate != targetHigh)
                    {
                        ApplyTargetFps(targetHigh);
                    }
                }
            }
        }

        public static void RestoreVanillaFrameRate()
        {
            _boosted = false;
            _promoteTimer = 0f;
            _demoteTimer = 0f;
            try
            {
                bool vsync = PlayerConfig.optionBoolEnabled("vsync");
                PlayerConfig.setVsync(vsync);
                CurrentAppliedFps = Application.targetFrameRate;
            }
            catch
            {
                // Best-effort restore during shutdown.
            }
        }

        private static void ApplyTargetFps(int fps)
        {
            Application.targetFrameRate = fps;
            CurrentAppliedFps = fps;
        }
    }
}
