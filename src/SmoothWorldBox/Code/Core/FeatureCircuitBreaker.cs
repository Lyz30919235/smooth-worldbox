using System;
using System.Collections.Generic;

namespace SmoothWorldBox.Core
{
    public enum FeatureStatus
    {
        Inactive,
        Active,
        DisabledByUser,
        DegradedByConflict,
        TrippedByException
    }

    public sealed class FeatureRecord
    {
        public string Key;
        public string DisplayNameEn;
        public string DisplayNameZh;
        public FeatureStatus Status;
        public string ConflictDetails;
        public string LastError;
        public int TripCount;
        public int AppliedPatchCount;
    }

    public static class FeatureCircuitBreaker
    {
        public const string KeyAdaptiveParallel = "adaptive_parallel";
        public const string KeyChunkBatches = "chunk_batches";
        public const string KeyRegionPathCache = "region_path_cache";
        public const string KeyMetaDirtyBuildings = "meta_dirty_buildings";
        public const string KeyMetaUnitsAndHouses = "meta_units_and_houses";
        public const string KeySimZonesBuildings = "sim_zones_buildings";
        public const string KeySimZonesUnits = "sim_zones_units";
        public const string KeySimZonesClear = "sim_zones_clear";
        public const string KeySimZonesIslands = "sim_zones_islands";
        public const string KeyMapEdgesRedraw = "map_edges_redraw";
        public const string KeyMapUnitLayer = "map_unit_layer";
        public const string KeyQsFamilyIcons = "qs_family_icons";
        public const string KeyQsFavoriteItems = "qs_favorite_items";
        public const string KeyActorsFillVisible = "actors_fill_visible";
        public const string KeyFavSwitcherScan = "fav_switcher_scan";
        public const string KeyMetaHistory = "meta_history_collect";
        public const string KeyEnemiesFinderFast = "enemies_finder_fast";
        public const string KeyActorTileActionFast = "actor_tile_action_fast";
        public const string KeyStatusUpdateFast = "status_update_fast";
        public const string KeyBuildingsComponentsFast = "buildings_components_fast";
        public const string KeySmoothMovementFast = "smooth_movement_fast";
        public const string KeyMetaDirtyUnitsFast = "meta_dirty_units_fast";
        public const string KeyMapLayersFast = "map_layers_fast";
        public const string KeyMinimapDirtyUpload = "minimap_dirty_upload";
        public const string KeyAdaptiveFps = "adaptive_fps_unlock";

        private static readonly object SyncLock = new object();
        private static readonly Dictionary<string, FeatureRecord> Records = new Dictionary<string, FeatureRecord>();
        private static readonly List<FeatureRecord> OrderedRecords = new List<FeatureRecord>();

        public static void Register(string key, string displayNameEn, string displayNameZh)
        {
            lock (SyncLock)
            {
                if (Records.ContainsKey(key))
                {
                    return;
                }

                FeatureRecord rec = new FeatureRecord
                {
                    Key = key,
                    DisplayNameEn = displayNameEn,
                    DisplayNameZh = displayNameZh,
                    Status = FeatureStatus.Inactive,
                    ConflictDetails = string.Empty,
                    LastError = string.Empty
                };
                Records[key] = rec;
                OrderedRecords.Add(rec);
            }
        }

        public static void SetStatus(string key, FeatureStatus status)
        {
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return;
                }

                // Never overwrite a conflict degradation or exception trip automatically.
                if (rec.Status == FeatureStatus.DegradedByConflict || rec.Status == FeatureStatus.TrippedByException)
                {
                    return;
                }

                rec.Status = status;
            }
        }

        public static void IncrementPatchCount(string key)
        {
            lock (SyncLock)
            {
                if (Records.TryGetValue(key, out FeatureRecord rec))
                {
                    rec.AppliedPatchCount++;
                    if (rec.Status == FeatureStatus.Inactive)
                    {
                        rec.Status = FeatureStatus.Active;
                    }
                }
            }
        }

        public static void SetAppliedPatchCount(string key, int count)
        {
            lock (SyncLock)
            {
                if (Records.TryGetValue(key, out FeatureRecord rec))
                {
                    rec.AppliedPatchCount = count < 0 ? 0 : count;
                }
            }
        }

        public static void MarkConflict(string key, string conflictDetails)
        {
            bool shouldLog = false;
            string details = conflictDetails ?? string.Empty;
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return;
                }

                if (rec.Status != FeatureStatus.DegradedByConflict || !string.Equals(rec.ConflictDetails, details, StringComparison.Ordinal))
                {
                    rec.Status = FeatureStatus.DegradedByConflict;
                    rec.ConflictDetails = details;
                    shouldLog = true;
                }
            }

            if (shouldLog)
            {
                SmoothWorldBoxMod.LogWarning($"[HarmonyGuard] Feature '{key}' degraded to vanilla due to conflict: {details}");
            }
        }

        public static void ClearConflict(string key, bool userEnabled)
        {
            FeatureStatus restored = FeatureStatus.Inactive;
            int patchCount = 0;
            bool changed = false;
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return;
                }

                if (rec.Status == FeatureStatus.DegradedByConflict)
                {
                    rec.ConflictDetails = string.Empty;
                    rec.Status = userEnabled ? FeatureStatus.Active : FeatureStatus.DisabledByUser;
                    restored = rec.Status;
                    patchCount = rec.AppliedPatchCount;
                    changed = true;
                }
            }

            if (changed)
            {
                SmoothWorldBoxMod.LogInfo($"[HarmonyGuard] Conflict cleared for '{key}', restored to {restored} (patches={patchCount}).");
            }
        }

        public static void Trip(string key, Exception ex)
        {
            bool shouldLog = false;
            string message = ex == null ? "Unknown exception" : $"{ex.GetType().Name}: {ex.Message}";
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return;
                }

                rec.TripCount++;
                rec.LastError = message;
                if (rec.Status != FeatureStatus.TrippedByException)
                {
                    rec.Status = FeatureStatus.TrippedByException;
                    shouldLog = true;
                }
            }

            if (shouldLog)
            {
                SmoothWorldBoxMod.LogError($"[CircuitBreaker] Feature '{key}' tripped and fell back to vanilla: {message}");
            }
        }

        public static bool IsRunnable(string key, bool userEnabled)
        {
            if (!userEnabled)
            {
                return false;
            }

            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return false;
                }

                return rec.Status != FeatureStatus.DegradedByConflict
                    && rec.Status != FeatureStatus.TrippedByException;
            }
        }

        public static bool IsDegradedOrTripped(string key)
        {
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return false;
                }

                return rec.Status == FeatureStatus.DegradedByConflict
                    || rec.Status == FeatureStatus.TrippedByException;
            }
        }

        public static bool IsDegraded(string key)
        {
            lock (SyncLock)
            {
                return Records.TryGetValue(key, out FeatureRecord rec)
                    && rec.Status == FeatureStatus.DegradedByConflict;
            }
        }

        public static bool IsTripped(string key)
        {
            lock (SyncLock)
            {
                return Records.TryGetValue(key, out FeatureRecord rec)
                    && rec.Status == FeatureStatus.TrippedByException;
            }
        }

        public static void ResetTripped(string key)
        {
            lock (SyncLock)
            {
                if (!Records.TryGetValue(key, out FeatureRecord rec))
                {
                    return;
                }

                if (rec.Status == FeatureStatus.TrippedByException)
                {
                    rec.Status = rec.AppliedPatchCount > 0 ? FeatureStatus.Active : FeatureStatus.Inactive;
                    rec.LastError = string.Empty;
                }
            }
        }

        public static FeatureRecord[] GetSnapshot()
        {
            lock (SyncLock)
            {
                FeatureRecord[] copy = new FeatureRecord[OrderedRecords.Count];
                for (int i = 0; i < OrderedRecords.Count; i++)
                {
                    FeatureRecord src = OrderedRecords[i];
                    copy[i] = new FeatureRecord
                    {
                        Key = src.Key,
                        DisplayNameEn = src.DisplayNameEn,
                        DisplayNameZh = src.DisplayNameZh,
                        Status = src.Status,
                        ConflictDetails = src.ConflictDetails,
                        LastError = src.LastError,
                        TripCount = src.TripCount,
                        AppliedPatchCount = src.AppliedPatchCount
                    };
                }
                return copy;
            }
        }

        public static void Clear()
        {
            lock (SyncLock)
            {
                Records.Clear();
                OrderedRecords.Clear();
            }
        }
    }
}
