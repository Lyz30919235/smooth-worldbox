using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SmoothWorldBox.Core
{
    public sealed class PatchSpec
    {
        public MethodBase Target;
        public HarmonyMethod Prefix;
        public HarmonyMethod Postfix;
    }

    public sealed class FeaturePatchPlan
    {
        public string FeatureKey;
        public MethodBase[] Targets;
        public MethodBase[] Companions;
        public PatchSpec[] Specs;
        public Func<string> CustomConflictCheck;
        public Func<bool> IsUserEnabled;
        public Action OnHotDegraded;
    }

    public sealed class HarmonyGuard
    {
        public const string HarmonyId = "smooth_worldbox.harmony";
        private const string DiplomacyOverhaulOwner = "lapis0x0.diplomacy_overhaul";
        private const string DiplomacyOverhaulPerfNs = "DiplomacyOverhaul.Perf";

        private struct AppliedPatchEntry
        {
            public MethodBase Target;
            public MethodInfo PatchMethod;
        }

        private static readonly Dictionary<string, string> DiplomacyPerfOptMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "CityBuildings_Update", "city_buildings_partial" },
            { "CityBuildings_SetDirty", "city_buildings_partial" },
            { "CityBuildings_ZoneSystem", "city_buildings_partial" },
            { "CityBuildings_ZoneCity", "city_buildings_partial" },
            { "CityBuildings_CityStatus", "city_buildings_partial" },
            { "CityBuildings_CityKingdom", "city_buildings_partial" },
            { "CityBuildings_State", "city_buildings_partial" },
            { "CityBuildings_AnimationState", "city_buildings_partial" },
            { "CityBuildings_Kill", "city_buildings_partial" },
            { "WildBuildings_Skip", "wild_buildings_lazy" },
            { "WildBuildings_RuinRats", "wild_buildings_lazy" },
            { "WildBuildings_CreepDecay", "wild_buildings_lazy" },
            { "WildBuildings_ExtremeEnvironment", "wild_buildings_lazy" },
            { "SimZones_CheckBuildings", "sim_zones_buildings" },
            { "SimZones_Flush", "sim_zones_buildings" },
            { "Edges_Redraw", "edges_incremental" },
            { "EnemySearch_Find", "enemy_search_noalloc" },
            { "EnemySearch_Chunk", "enemy_search_noalloc" },
            { "Favorites_ItemButton", "favorites_cache" },
            { "Favorites_UnitButton", "favorites_cache" },
            { "Favorites_ItemIcons", "favorites_cache" },
            { "Favorites_Switch", "favorites_cache" },
            { "Throttle_FamilyIcons", "visual_throttle" },
            { "Throttle_Borders", "visual_throttle" },
            { "Throttle_Panel", "visual_throttle" }
        };

        private static Assembly _cachedDoPerfAsm;
        private static Type _cachedDoOptType;
        private static FieldInfo _cachedDoVerifyField;
        private static readonly Dictionary<string, FieldInfo> _cachedDoOptFields = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);

        private readonly Harmony _harmony;
        private readonly List<FeaturePatchPlan> _plans = new List<FeaturePatchPlan>(20);
        private readonly Dictionary<string, List<AppliedPatchEntry>> _appliedByFeature = new Dictionary<string, List<AppliedPatchEntry>>(StringComparer.Ordinal);
        private readonly HashSet<string> _loggedPostfixNotices = new HashSet<string>(StringComparer.Ordinal);

        public HarmonyGuard()
        {
            _harmony = new Harmony(HarmonyId);
        }

        public void RegisterFeaturePlan(FeaturePatchPlan plan)
        {
            if (plan == null || string.IsNullOrEmpty(plan.FeatureKey))
            {
                return;
            }

            _plans.Add(plan);
            EvaluatePlan(plan, "PostInit");
        }

        public int ReevaluateAll(string triggerReason)
        {
            int transitions = 0;
            for (int i = 0; i < _plans.Count; i++)
            {
                if (EvaluatePlan(_plans[i], triggerReason))
                {
                    transitions++;
                }
            }
            return transitions;
        }

        private bool EvaluatePlan(FeaturePatchPlan plan, string triggerReason)
        {
            string key = plan.FeatureKey;
            if (FeatureCircuitBreaker.IsTripped(key))
            {
                return false;
            }

            bool wasDegraded = FeatureCircuitBreaker.IsDegraded(key);
            bool hadApplied = HasAppliedPatches(key);
            bool hasSpecs = plan.Specs != null && plan.Specs.Length > 0;

            if (plan.Companions != null)
            {
                for (int i = 0; i < plan.Companions.Length; i++)
                {
                    if (plan.Companions[i] == null)
                    {
                        UnpatchFeature(key);
                        plan.OnHotDegraded?.Invoke();
                        FeatureCircuitBreaker.Trip(
                            key,
                            new MissingMethodException($"Companion method #{i} was null during Harmony conflict scan ({triggerReason})."));
                        return true;
                    }
                }
            }

            if (plan.Targets != null)
            {
                for (int i = 0; i < plan.Targets.Length; i++)
                {
                    if (plan.Targets[i] == null)
                    {
                        UnpatchFeature(key);
                        plan.OnHotDegraded?.Invoke();
                        FeatureCircuitBreaker.Trip(
                            key,
                            new MissingMethodException($"Target method #{i} was null during pre-flight conflict scan ({triggerReason})."));
                        return true;
                    }
                }
            }

            List<string> conflicts = new List<string>();

            if (plan.CustomConflictCheck != null)
            {
                string customReason = plan.CustomConflictCheck();
                if (!string.IsNullOrEmpty(customReason))
                {
                    conflicts.Add(customReason);
                }
            }

            if (plan.Companions != null)
            {
                for (int i = 0; i < plan.Companions.Length; i++)
                {
                    MethodBase method = plan.Companions[i];
                    InspectConflicts(method, out List<string> blocking, out List<string> postfixes);
                    if (blocking.Count > 0 || postfixes.Count > 0)
                    {
                        List<string> all = new List<string>(blocking.Count + postfixes.Count);
                        all.AddRange(blocking);
                        all.AddRange(postfixes);
                        conflicts.Add($"{method.DeclaringType?.FullName}.{method.Name} <- {string.Join(", ", all)}");
                    }
                }
            }

            if (plan.Targets != null)
            {
                for (int i = 0; i < plan.Targets.Length; i++)
                {
                    MethodBase target = plan.Targets[i];
                    InspectConflicts(target, out List<string> blockingOwners, out List<string> postfixOwners);
                    if (blockingOwners.Count > 0)
                    {
                        conflicts.Add($"{target.DeclaringType?.FullName}.{target.Name} <- {string.Join(", ", blockingOwners)}");
                    }
                    else if (postfixOwners.Count > 0 && !hadApplied && !wasDegraded)
                    {
                        string noticeKey = $"{key}:{target.DeclaringType?.FullName}.{target.Name}:{string.Join(",", postfixOwners)}";
                        if (_loggedPostfixNotices.Add(noticeKey))
                        {
                            SmoothWorldBoxMod.LogInfo($"[HarmonyGuard] Non-blocking postfix(es) detected on {target.DeclaringType?.Name}.{target.Name}: {string.Join(", ", postfixOwners)}");
                        }
                    }
                }
            }

            if (conflicts.Count > 0)
            {
                string details = string.Join("; ", conflicts);
                if (hadApplied)
                {
                    UnpatchFeature(key);
                    plan.OnHotDegraded?.Invoke();
                    FeatureCircuitBreaker.MarkConflict(key, details);
                    SmoothWorldBoxMod.LogWarning($"[HarmonyGuard] Dynamic conflict detected on '{key}' ({triggerReason}), hot-unpatched -> DegradedByConflict (patches=0): {details}");
                    return true;
                }

                if (!wasDegraded)
                {
                    plan.OnHotDegraded?.Invoke();
                }
                FeatureCircuitBreaker.SetAppliedPatchCount(key, 0);
                FeatureCircuitBreaker.MarkConflict(key, details);
                return !wasDegraded;
            }

            // Zero active conflicts.
            if (wasDegraded || (hasSpecs && !hadApplied))
            {
                if (hasSpecs && !ApplyPlanPatches(plan))
                {
                    return true;
                }

                bool userEnabled = plan.IsUserEnabled == null || plan.IsUserEnabled();
                if (wasDegraded)
                {
                    FeatureCircuitBreaker.ClearConflict(key, userEnabled);
                    int count = GetAppliedPatchCount(key);
                    SmoothWorldBoxMod.LogInfo($"[HarmonyGuard] Dynamic recovery on '{key}' ({triggerReason}): re-patched -> {(userEnabled ? FeatureStatus.Active : FeatureStatus.DisabledByUser)} (patches={count}).");
                }
                return true;
            }

            return false;
        }

        private bool ApplyPlanPatches(FeaturePatchPlan plan)
        {
            string key = plan.FeatureKey;
            List<AppliedPatchEntry> applied = GetOrCreateAppliedList(key);
            applied.Clear();

            try
            {
                int specCount = plan.Specs != null ? plan.Specs.Length : 0;
                for (int i = 0; i < specCount; i++)
                {
                    PatchSpec spec = plan.Specs[i];
                    if (spec == null || spec.Target == null)
                    {
                        throw new MissingMethodException($"PatchSpec #{i} target was null during patch registration.");
                    }

                    _harmony.Patch(spec.Target, prefix: spec.Prefix, postfix: spec.Postfix);
                    if (spec.Prefix?.method != null)
                    {
                        applied.Add(new AppliedPatchEntry { Target = spec.Target, PatchMethod = spec.Prefix.method });
                    }
                    if (spec.Postfix?.method != null)
                    {
                        applied.Add(new AppliedPatchEntry { Target = spec.Target, PatchMethod = spec.Postfix.method });
                    }
                }

                FeatureCircuitBreaker.SetAppliedPatchCount(key, applied.Count);
                return true;
            }
            catch (Exception ex)
            {
                UnpatchFeature(key);
                plan.OnHotDegraded?.Invoke();
                FeatureCircuitBreaker.Trip(key, ex);
                return false;
            }
        }

        private void UnpatchFeature(string featureKey)
        {
            if (!_appliedByFeature.TryGetValue(featureKey, out List<AppliedPatchEntry> applied) || applied.Count == 0)
            {
                FeatureCircuitBreaker.SetAppliedPatchCount(featureKey, 0);
                return;
            }

            for (int i = applied.Count - 1; i >= 0; i--)
            {
                AppliedPatchEntry entry = applied[i];
                try
                {
                    if (entry.Target != null && entry.PatchMethod != null)
                    {
                        _harmony.Unpatch(entry.Target, entry.PatchMethod);
                    }
                }
                catch (Exception ex)
                {
                    SmoothWorldBoxMod.LogWarning($"[HarmonyGuard] Unpatch warning for '{featureKey}' on {entry.Target?.Name}: {ex.Message}");
                }
            }

            applied.Clear();
            FeatureCircuitBreaker.SetAppliedPatchCount(featureKey, 0);
        }

        private bool HasAppliedPatches(string featureKey)
        {
            return _appliedByFeature.TryGetValue(featureKey, out List<AppliedPatchEntry> applied)
                && applied.Count > 0;
        }

        private int GetAppliedPatchCount(string featureKey)
        {
            return _appliedByFeature.TryGetValue(featureKey, out List<AppliedPatchEntry> applied)
                ? applied.Count
                : 0;
        }

        private List<AppliedPatchEntry> GetOrCreateAppliedList(string featureKey)
        {
            if (!_appliedByFeature.TryGetValue(featureKey, out List<AppliedPatchEntry> list))
            {
                list = new List<AppliedPatchEntry>(4);
                _appliedByFeature[featureKey] = list;
            }
            return list;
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
                _appliedByFeature.Clear();
                _plans.Clear();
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

                if (IsDisabledSoftTogglePatch(p))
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

        /// <summary>
        /// Fail-safe detection for known soft-toggle pass-through patches (currently DiplomacyOverhaul.Perf).
        /// Returns true ONLY when the exact patch class is whitelisted, Opt.verify is false, and the matching
        /// Opt.* static bool flag is explicitly false. Any reflection error or unknown owner returns false.
        /// </summary>
        private static bool IsDisabledSoftTogglePatch(Patch p)
        {
            try
            {
                if (!string.Equals(p.owner, DiplomacyOverhaulOwner, StringComparison.Ordinal))
                {
                    return false;
                }

                Type decl = p.PatchMethod?.DeclaringType;
                if (decl == null || !string.Equals(decl.Namespace, DiplomacyOverhaulPerfNs, StringComparison.Ordinal))
                {
                    return false;
                }

                if (!DiplomacyPerfOptMap.TryGetValue(decl.Name, out string optFieldName))
                {
                    return false;
                }

                Assembly asm = decl.Assembly;
                if (!ReferenceEquals(asm, _cachedDoPerfAsm))
                {
                    _cachedDoPerfAsm = asm;
                    _cachedDoOptType = asm.GetType("DiplomacyOverhaul.Perf.Opt", false);
                    _cachedDoVerifyField = _cachedDoOptType?.GetField("verify", BindingFlags.Public | BindingFlags.Static);
                    _cachedDoOptFields.Clear();
                }

                if (_cachedDoOptType == null || _cachedDoVerifyField == null)
                {
                    return false;
                }

                if ((bool)_cachedDoVerifyField.GetValue(null))
                {
                    return false;
                }

                if (!_cachedDoOptFields.TryGetValue(optFieldName, out FieldInfo optField))
                {
                    optField = _cachedDoOptType.GetField(optFieldName, BindingFlags.Public | BindingFlags.Static);
                    _cachedDoOptFields[optFieldName] = optField;
                }

                if (optField == null || optField.FieldType != typeof(bool))
                {
                    return false;
                }

                return !(bool)optField.GetValue(null);
            }
            catch
            {
                return false;
            }
        }
    }
}
