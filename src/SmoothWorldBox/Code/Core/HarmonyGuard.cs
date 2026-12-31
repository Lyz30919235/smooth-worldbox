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
