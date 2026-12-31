using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SmoothWorldBox.Core
{
    public sealed class HarmonyGuard
    {
        public const string HarmonyId = "smooth_worldbox.harmony";

        private readonly Harmony _harmony;

        public HarmonyGuard()
        {
            _harmony = new Harmony(HarmonyId);
        }

        public void InspectConflicts(MethodBase target, out List<string> blockingOwners, out List<string> postfixOwners)
        {
            blockingOwners = new List<string>();
            postfixOwners = new List<string>();
            if (target == null)
            {
                return;
            }

            Patches patchInfo = Harmony.GetPatchInfo(target);
            if (patchInfo == null)
            {
                return;
            }

            AddExternalOwners(patchInfo.Prefixes, blockingOwners, "Prefix");
            AddExternalOwners(patchInfo.Transpilers, blockingOwners, "Transpiler");
            AddExternalOwners(patchInfo.Postfixes, postfixOwners, "Postfix");
        }

        public bool HasAnyExternalPatches(string featureKey, params MethodBase[] companionMethods)
        {
            if (companionMethods == null || companionMethods.Length == 0)
            {
                return false;
            }

            List<string> found = new List<string>();
            for (int i = 0; i < companionMethods.Length; i++)
            {
                MethodBase method = companionMethods[i];
                if (method == null)
                {
                    FeatureCircuitBreaker.Trip(
                        featureKey,
                        new MissingMethodException($"Companion method #{i} was null during Harmony conflict scan."));
                    return true;
                }

                InspectConflicts(method, out List<string> blocking, out List<string> postfixes);
                if (blocking.Count > 0 || postfixes.Count > 0)
                {
                    List<string> all = new List<string>(blocking.Count + postfixes.Count);
                    all.AddRange(blocking);
                    all.AddRange(postfixes);
                    string label = $"{method.DeclaringType?.FullName}.{method.Name} <- {string.Join(", ", all)}";
                    found.Add(label);
                }
            }

            if (found.Count > 0)
            {
                FeatureCircuitBreaker.MarkConflict(featureKey, string.Join("; ", found));
                return true;
            }

            return false;
        }

        public bool CanPatchTargetsSafely(string featureKey, params MethodBase[] targets)
        {
            if (targets == null || targets.Length == 0)
            {
                return false;
            }

            List<string> conflicts = new List<string>();
            for (int i = 0; i < targets.Length; i++)
            {
                MethodBase target = targets[i];
                if (target == null)
                {
                    FeatureCircuitBreaker.Trip(
                        featureKey,
                        new MissingMethodException($"Target method #{i} was null during pre-flight conflict scan."));
                    return false;
                }

                InspectConflicts(target, out List<string> blockingOwners, out _);
                if (blockingOwners.Count > 0)
                {
                    string methodLabel = $"{target.DeclaringType?.FullName}.{target.Name}";
                    conflicts.Add($"{methodLabel} <- {string.Join(", ", blockingOwners)}");
                }
            }

            if (conflicts.Count > 0)
            {
                FeatureCircuitBreaker.MarkConflict(featureKey, string.Join("; ", conflicts));
                return false;
            }

            return true;
        }

        public bool TryPatchSafely(
            string featureKey,
            MethodBase target,
            HarmonyMethod prefix = null,
            HarmonyMethod postfix = null)
        {
            if (target == null)
            {
                FeatureCircuitBreaker.Trip(featureKey, new MissingMethodException("Target method was null during patch registration."));
                return false;
            }

            try
            {
                InspectConflicts(target, out List<string> blockingOwners, out List<string> postfixOwners);
                if (blockingOwners.Count > 0)
                {
                    string methodLabel = $"{target.DeclaringType?.FullName}.{target.Name}";
                    FeatureCircuitBreaker.MarkConflict(featureKey, $"{methodLabel} <- {string.Join(", ", blockingOwners)}");
                    return false;
                }

                if (postfixOwners.Count > 0)
                {
                    SmoothWorldBoxMod.LogInfo($"[HarmonyGuard] Non-blocking postfix(es) detected on {target.DeclaringType?.Name}.{target.Name}: {string.Join(", ", postfixOwners)}");
                }

                _harmony.Patch(target, prefix: prefix, postfix: postfix);
                FeatureCircuitBreaker.IncrementPatchCount(featureKey);
                return true;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(featureKey, ex);
                return false;
            }
        }

        public void UnpatchAll()
        {
            try
            {
                _harmony.UnpatchSelf();
            }
            catch (Exception ex)
            {
                SmoothWorldBoxMod.LogWarning($"[HarmonyGuard] UnpatchSelf warning: {ex.Message}");
            }
        }

        private static void AddExternalOwners(IList<Patch> patches, List<string> dest, string kind)
        {
            if (patches == null)
            {
                return;
            }

            for (int i = 0; i < patches.Count; i++)
            {
                Patch p = patches[i];
                if (p == null || p.owner == HarmonyId)
                {
                    continue;
                }

                string label = $"{p.owner} ({kind})";
                if (!dest.Contains(label))
                {
                    dest.Add(label);
                }
            }
        }
    }
}
