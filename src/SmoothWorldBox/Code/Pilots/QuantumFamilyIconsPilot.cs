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
    /// Parallelizes the read-only visibility filter inside QuantumSpriteLibrary.drawFamilySpeciesIcons.
    /// Family.getActorAsset() (lazy cache), ActorAsset.getSpriteIcon(), and drawQuantumSprite()
    /// are strictly kept on the main thread in exact vanilla iteration order.
    /// </summary>
    public static class QuantumFamilyIconsPilot
    {
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private struct VisibleFamilyEntry
        {
            public Family Family;
            public Actor Actor;
        }

        private static List<VisibleFamilyEntry>[] _workerResults = Array.Empty<List<VisibleFamilyEntry>>();

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastWallMs;
        public static int LastVisibleCount;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(QuantumSpriteLibrary).GetMethod(
                "drawFamilySpeciesIcons",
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

            MethodInfo companionGetActorAsset = typeof(Family).GetMethod(
                "getActorAsset",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo companionIsAlive = typeof(NanoObject).GetMethod(
                "isAlive",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyQsFamilyIcons,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    companionDraw,
                    companionGetActorAsset,
                    companionIsAlive
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(QuantumFamilyIconsPilot), nameof(DrawFamilySpeciesIconsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableQsFamilyIcons,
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

        private static bool DrawFamilySpeciesIconsPrefix(QuantumSpriteAsset pAsset, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotQsFamilyIcons,
                    ModSettings.EffectiveQsFamilyIcons))
            {
                return true;
            }

            try
            {
                if (!PlayerConfig.optionBoolEnabled("map_species_families"))
                {
                    return false;
                }

                FamilyManager familyManager = World.world?.families;
                if (familyManager == null)
                {
                    return true;
                }
                familyManager.checkLists();
                List<Family> families = familyManager.list;
                if (families == null)
                {
                    return true;
                }

                int count = families.Count;
                int workers = ResolveWorkerCount(count);
                if (count < ModSettings.MinParallelFamilies || workers <= 1)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long startTicks = Stopwatch.GetTimestamp();
                EnsureWorkerLists(workers);
                List<VisibleFamilyEntry>[] results = _workerResults;
                ParallelOptions options = World.world.parallel_options;

                Parallel.For(0, workers, options, w =>
                {
                    int start = (int)((long)w * count / workers);
                    int end = (int)((long)(w + 1) * count / workers);
                    List<VisibleFamilyEntry> local = results[w];
                    local.Clear();

                    for (int i = start; i < end; i++)
                    {
                        Family family = families[i];
                        if (family == null || !family.isAlive())
                        {
                            continue;
                        }

                        List<Actor> units = family.units;
                        if (units == null || units.Count == 0)
                        {
                            continue;
                        }

                        Actor actor = units[0];
                        if (actor != null && actor.isAlive() && actor.current_tile != null && actor.current_tile.zone.visible)
                        {
                            local.Add(new VisibleFamilyEntry { Family = family, Actor = actor });
                        }
                    }
                });

                int visible = 0;
                for (int w = 0; w < workers; w++)
                {
                    List<VisibleFamilyEntry> local = results[w];
                    for (int i = 0; i < local.Count; i++)
                    {
                        VisibleFamilyEntry entry = local[i];
                        ActorAsset actorAsset = entry.Family.getActorAsset();
                        Sprite icon = actorAsset.getSpriteIcon();
                        QuantumSprite sprite = QuantumSpriteLibrary.drawQuantumSprite(
                            pAsset,
                            entry.Actor.current_tile.zone.centerTile.posV3);
                        sprite.setSprite(icon);
                        visible++;
                    }
                    local.Clear();
                }

                LastVisibleCount = visible;
                LastWallMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                ClearScratch();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyQsFamilyIcons, ex);
                return true;
            }
        }

        private static void EnsureWorkerLists(int workers)
        {
            if (_workerResults.Length < workers)
            {
                List<VisibleFamilyEntry>[] next = new List<VisibleFamilyEntry>[workers];
                for (int i = 0; i < _workerResults.Length; i++) next[i] = _workerResults[i];
                for (int i = _workerResults.Length; i < workers; i++) next[i] = new List<VisibleFamilyEntry>(64);
                _workerResults = next;
            }
        }

        private static int ResolveWorkerCount(int familyCount)
        {
            int maxDegree = World.world?.parallel_options != null
                ? World.world.parallel_options.MaxDegreeOfParallelism
                : -1;
            int cores = maxDegree > 0
                ? Math.Min(maxDegree, Environment.ProcessorCount)
                : Environment.ProcessorCount;
            int maxByWork = Math.Max(1, familyCount / 128);
            return Math.Max(1, Math.Min(cores, maxByWork));
        }
    }
}
