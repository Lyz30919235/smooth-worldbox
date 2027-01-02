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

        // Lock-free fast runnable slot IDs for hot per-frame / per-batch pilots.
        public const int SlotAdaptiveParallel = 0;
        public const int SlotChunkBatches = 1;
        public const int SlotRegionPathCache = 2;
        public const int SlotMetaDirtyBuildings = 3;
        public const int SlotMetaUnitsAndHouses = 4;
        public const int SlotSimZonesBuildings = 5;
        public const int SlotSimZonesUnits = 6;
        public const int SlotSimZonesClear = 7;
        public const int SlotSimZonesIslands = 8;
        public const int SlotMapEdgesRedraw = 9;
        public const int SlotMapUnitLayer = 10;
        public const int SlotQsFamilyIcons = 11;
        public const int SlotQsFavoriteItems = 12;
        public const int SlotActorsFillVisible = 13;
        public const int SlotFavSwitcherScan = 14;
        public const int SlotMetaHistory = 15;
        public const int SlotEnemiesFinderFast = 16;
        public const int SlotActorTileActionFast = 17;
        public const int SlotStatusUpdateFast = 18;
        public const int SlotBuildingsComponentsFast = 19;
        public const int SlotSmoothMovementFast = 20;
        public const int SlotMetaDirtyUnitsFast = 21;
        public const int SlotMapLayersFast = 22;
        public const int SlotMinimapDirtyUpload = 23;
        public const int SlotAdaptiveFps = 24;
        private const int SlotCapacity = 64;

        private static readonly object SyncLock = new object();
        private static readonly Dictionary<string, FeatureRecord> Records = new Dictionary<string, FeatureRecord>();
        private static readonly List<FeatureRecord> OrderedRecords = new List<FeatureRecord>();
        private static readonly Dictionary<string, int> KeyToSlot = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly bool[] FastRunnable = new bool[SlotCapacity];
        private static int _nextDynamicSlot = 25;

        private static int GetOrAssignSlotLocked(string key)
        {
            if (KeyToSlot.TryGetValue(key, out int existing))
            {
                return existing;
            }

            int slot = ResolveStaticSlot(key);
            if (slot < 0)
            {
                slot = _nextDynamicSlot < SlotCapacity ? _nextDynamicSlot++ : -1;
            }
            if (slot >= 0)
            {
                KeyToSlot[key] = slot;
            }
            return slot;
        }

        private static int ResolveStaticSlot(string key)
        {
            switch (key)
            {
                case KeyAdaptiveParallel: return SlotAdaptiveParallel;
                case KeyChunkBatches: return SlotChunkBatches;
                case KeyRegionPathCache: return SlotRegionPathCache;
                case KeyMetaDirtyBuildings: return SlotMetaDirtyBuildings;
                case KeyMetaUnitsAndHouses: return SlotMetaUnitsAndHouses;
                case KeySimZonesBuildings: return SlotSimZonesBuildings;
                case KeySimZonesUnits: return SlotSimZonesUnits;
                case KeySimZonesClear: return SlotSimZonesClear;
                case KeySimZonesIslands: return SlotSimZonesIslands;
                case KeyMapEdgesRedraw: return SlotMapEdgesRedraw;
                case KeyMapUnitLayer: return SlotMapUnitLayer;
                case KeyQsFamilyIcons: return SlotQsFamilyIcons;
                case KeyQsFavoriteItems: return SlotQsFavoriteItems;
                case KeyActorsFillVisible: return SlotActorsFillVisible;
                case KeyFavSwitcherScan: return SlotFavSwitcherScan;
                case KeyMetaHistory: return SlotMetaHistory;
                case KeyEnemiesFinderFast: return SlotEnemiesFinderFast;
                case KeyActorTileActionFast: return SlotActorTileActionFast;
                case KeyStatusUpdateFast: return SlotStatusUpdateFast;
                case KeyBuildingsComponentsFast: return SlotBuildingsComponentsFast;
                case KeySmoothMovementFast: return SlotSmoothMovementFast;
                case KeyMetaDirtyUnitsFast: return SlotMetaDirtyUnitsFast;
                case KeyMapLayersFast: return SlotMapLayersFast;
                case KeyMinimapDirtyUpload: return SlotMinimapDirtyUpload;
                case KeyAdaptiveFps: return SlotAdaptiveFps;
                default: return -1;
            }
        }

        private static void UpdateFastRunnableLocked(string key, FeatureStatus status)
        {
            if (KeyToSlot.TryGetValue(key, out int slot) && (uint)slot < (uint)FastRunnable.Length)
            {
                bool runnable = status != FeatureStatus.DegradedByConflict
                    && status != FeatureStatus.TrippedByException;
                System.Threading.Volatile.Write(ref FastRunnable[slot], runnable);
            }
        }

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
                GetOrAssignSlotLocked(key);
                UpdateFastRunnableLocked(key, rec.Status);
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
                UpdateFastRunnableLocked(key, rec.Status);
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
                        UpdateFastRunnableLocked(key, rec.Status);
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
                    UpdateFastRunnableLocked(key, rec.Status);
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
                    UpdateFastRunnableLocked(key, rec.Status);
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
                    UpdateFastRunnableLocked(key, rec.Status);
                    shouldLog = true;
                }
            }

            if (shouldLog)
            {
                SmoothWorldBoxMod.LogError($"[CircuitBreaker] Feature '{key}' tripped and fell back to vanilla: {message}");
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static bool IsRunnableFast(int slotId, bool userEnabled)
        {
            return userEnabled
                && (uint)slotId < (uint)FastRunnable.Length
                && System.Threading.Volatile.Read(ref FastRunnable[slotId]);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static bool IsDegradedOrTrippedFast(int slotId)
        {
            return (uint)slotId >= (uint)FastRunnable.Length
                || !System.Threading.Volatile.Read(ref FastRunnable[slotId]);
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
                    UpdateFastRunnableLocked(key, rec.Status);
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
                KeyToSlot.Clear();
                _nextDynamicSlot = 25;
                for (int i = 0; i < FastRunnable.Length; i++)
                {
                    System.Threading.Volatile.Write(ref FastRunnable[i], false);
                }
            }
        }
    }
}
