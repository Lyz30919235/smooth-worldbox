using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using UnityEngine;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Parallelizes the read-only favorite scan inside QuantumSpriteLibrary.drawFavoriteItemsMap.
    /// Zero invasive hooks on Item.switchFavorite() so direct data.favorite mutations by other mods
    /// remain 100% consistent. All Unity sprite/QuantumSprite calls stay on the main thread.
    /// </summary>
    public static class QuantumFavoriteItemsPilot
    {
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private struct FavoriteItemEntry
        {
            public Item Item;
            public Actor Actor;
        }

        private static List<FavoriteItemEntry>[] _workerResults = Array.Empty<List<FavoriteItemEntry>>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;
        public static int LastFavoriteCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(QuantumSpriteLibrary).GetMethod(
                "drawFavoriteItemsMap",
                AllStatic,
                null,
                new[] { typeof(QuantumSpriteAsset) },
                null);

            MethodInfo companionDraw = typeof(QuantumSpriteLibrary).GetMethod(
                "drawQuantumSprite",
                AllStatic,
                null,
                new[]
                {
                    typeof(QuantumSpriteAsset), typeof(Vector3), typeof(WorldTile),
                    typeof(Kingdom), typeof(City), typeof(BattleContainer),
                    typeof(float), typeof(bool), typeof(float)
                },
                null);
            MethodInfo companionIsFavorite = typeof(CoreSystemObject<ItemData>).GetMethod(
                "isFavorite",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionGetActor = typeof(Item).GetMethod(
                "getActor",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyQsFavoriteItems,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionDraw,
                    companionIsFavorite,
                    companionGetActor
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(QuantumFavoriteItemsPilot), nameof(DrawFavoriteItemsMapPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableQsFavoriteItems,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            for (int i = 0; i < _workerResults.Length; i++)
            {
                _workerResults[i]?.Clear();
            }
        }

        private static bool DrawFavoriteItemsMapPrefix(QuantumSpriteAsset pAsset, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotQsFavoriteItems,
                    ModSettings.EffectiveQsFavoriteItems))
            {
                return true;
            }

            try
            {
                if (!PlayerConfig.optionBoolEnabled("marks_favorite_items"))
                {
                    return false;
                }

                ItemManager itemManager = World.world?.items;
                if (itemManager == null)
                {
                    return true;
                }
                itemManager.checkLists();
                List<Item> items = itemManager.list;
                if (items == null)
                {
                    return true;
                }

                int count = items.Count;
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelFavoriteItems || workers <= 1)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();
                EnsureWorkerLists(workers);
                List<FavoriteItemEntry>[] results = _workerResults;
                ParallelOptions options = World.world.parallel_options;

                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    List<FavoriteItemEntry> local = results[w];
                    local.Clear();

                    for (int i = start; i < end; i++)
                    {
                        Item item = items[i];
                        if (item != null && item.isFavorite())
                        {
                            Actor actor = item.getActor();
                            if (actor != null && actor.isAlive() && actor.current_tile != null && actor.current_tile.zone.visible)
                            {
                                local.Add(new FavoriteItemEntry { Item = item, Actor = actor });
                            }
                        }
                    }
                });

                int favorites = 0;
                for (int w = 0; w < workers; w++)
                {
                    List<FavoriteItemEntry> local = results[w];
                    for (int i = 0; i < local.Count; i++)
                    {
                        FavoriteItemEntry entry = local[i];
                        Actor actor = entry.Actor;
                        Vector3 pos = actor.current_position;
                        pos.y += 1f;
                        QuantumSprite sprite = QuantumSpriteLibrary.drawQuantumSprite(
                            pAsset,
                            pos,
                            null,
                            actor.kingdom,
                            actor.city);
                        sprite.setSprite(entry.Item.getSprite());
                        favorites++;
                    }
                    local.Clear();
                }

                LastFavoriteCount = favorites;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyQsFavoriteItems, ex);
                return true;
            }
        }

        private static void EnsureWorkerLists(int workers)
        {
            if (_workerResults.Length < workers)
            {
                List<FavoriteItemEntry>[] next = new List<FavoriteItemEntry>[workers];
                for (int i = 0; i < _workerResults.Length; i++) next[i] = _workerResults[i];
                for (int i = _workerResults.Length; i < workers; i++) next[i] = new List<FavoriteItemEntry>(16);
                _workerResults = next;
            }
        }

        private static int ResolveWorkerCount(int itemCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, itemCount / 256);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
