using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Disjoint per-dirty-manager parallel optimizer for MapBox.checkDirtyUnits().
    /// Keeps vanilla's multi-core parallelism across independent meta managers (zero lock contention),
    /// while eliminating:
    ///   1. HashSet/List GetEnumerator() boxing across full meta lists (direct List&lt;T&gt; indexing);
    ///   2. 7,500+ random MetaObject.isDirtyUnits() heap dereferences when only 1-2 objects are dirty
    ///      (using ReferenceEquals fast checks — families average 1.5 / 1,130 = 0.1% dirty!);
    ///   3. Redundant full-list passes in finishDirtyUnits() (sparse unDirty on dirty list only);
    ///   4. Dual-pass IEnumerator Subspecies.cacheCounters() (fused single-pass direct-index loop).
    /// Defers PlotManager.cancelPlot() + plot unDirty to the main thread after Parallel.For.
    /// </summary>
    public static class MetaDirtyUnitsFastPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private const int BitSubspecies = 0;
        private const int BitFamilies = 1;
        private const int BitArmies = 2;
        private const int BitClans = 3;
        private const int BitPlots = 4;
        private const int BitLanguages = 5;
        private const int BitCultures = 6;
        private const int BitReligions = 7;
        private const int BitCities = 8;
        private const int BitKingdoms = 9;
        private const int BitWild = 10;

        // Each manager owns its own disjoint list (never mutated concurrently across workers).
        private static readonly List<Subspecies> DirtySubspecies = new List<Subspecies>(8);
        private static readonly List<Family> DirtyFamilies = new List<Family>(16);
        private static readonly List<Army> DirtyArmies = new List<Army>(8);
        private static readonly List<Clan> DirtyClans = new List<Clan>(8);
        private static readonly List<Plot> DirtyPlots = new List<Plot>(4);
        private static readonly List<Language> DirtyLanguages = new List<Language>(8);
        private static readonly List<Culture> DirtyCultures = new List<Culture>(8);
        private static readonly List<Religion> DirtyReligions = new List<Religion>(8);
        private static readonly List<City> DirtyCities = new List<City>(8);
        private static readonly List<Kingdom> DirtyKingdoms = new List<Kingdom>(8);
        private static readonly List<Kingdom> DirtyWild = new List<Kingdom>(8);
        private static readonly int[] ActiveMgrIds = new int[11];

        public static long FastCalls;
        public static long ZeroDirtySkips;
        public static long ParallelRuns;
        public static long SerialRuns;
        public static long TotalDirtyMgrsProcessed;
        public static double LastWallMs;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(MapBox).GetMethod("checkDirtyUnits", AllInstance, null, Type.EmptyTypes, null);

            MethodBase[] companions =
            {
                typeof(SubspeciesManager).GetMethod("beginChecksUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(SubspeciesManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(SubspeciesManager).GetMethod("finishDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(SubspeciesManager).GetMethod("cacheCounters", AllInstance, null, Type.EmptyTypes, null),
                typeof(FamilyManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(ArmyManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(ClanManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(PlotManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(PlotManager).GetMethod("cancelPlot", AllInstance, null, new[] { typeof(Plot) }, null),
                typeof(LanguageManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(CultureManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(ReligionManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(CityManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(KingdomManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(WildKingdomsManager).GetMethod("updateDirtyUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(City).GetMethod("listUnit", AllInstance, null, new[] { typeof(Actor) }, null),
                typeof(City).GetMethod("clearListUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(Kingdom).GetMethod("listUnit", AllInstance, null, new[] { typeof(Actor) }, null),
                typeof(Kingdom).GetMethod("clearListUnits", AllInstance, null, Type.EmptyTypes, null),
                typeof(Clan).GetMethod("listUnit", AllInstance, null, new[] { typeof(Actor) }, null)
            };

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMetaDirtyUnitsFast,
                Targets = new MethodBase[] { target },
                Companions = companions,
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(MetaDirtyUnitsFastPilot), nameof(CheckDirtyUnitsPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableMetaDirtyUnitsFast,
                OnHotDegraded = ClearScratch
            });
        }

        public static void ClearScratch()
        {
            ClearDirtyLists();
        }

        private static void ClearDirtyLists()
        {
            DirtySubspecies.Clear();
            DirtyFamilies.Clear();
            DirtyArmies.Clear();
            DirtyClans.Clear();
            DirtyPlots.Clear();
            DirtyLanguages.Clear();
            DirtyCultures.Clear();
            DirtyReligions.Clear();
            DirtyCities.Clear();
            DirtyKingdoms.Clear();
            DirtyWild.Clear();
        }

        internal static bool ExecuteDisjointParallel(MapBox world, out int dirtyMgrCount, out bool usedParallel)
        {
            dirtyMgrCount = 0;
            usedParallel = false;

            List<BaseSystemManager> mgrs = world._list_meta_main_managers;
            if (mgrs == null)
            {
                return false;
            }

            SubspeciesManager mSub = world.subspecies;
            FamilyManager mFam = world.families;
            ArmyManager mArmy = world.armies;
            ClanManager mClan = world.clans;
            PlotManager mPlot = world.plots;
            LanguageManager mLang = world.languages;
            CultureManager mCult = world.cultures;
            ReligionManager mRel = world.religions;
            CityManager mCity = world.cities;
            KingdomManager mKing = world.kingdoms;
            WildKingdomsManager mWild = world.kingdoms_wild;

            int activeCount = 0;
            int dirtyMask = 0;
            for (int i = 0; i < mgrs.Count; i++)
            {
                BaseSystemManager m = mgrs[i];
                if (m == null || !m.isUnitsDirty())
                {
                    continue;
                }

                int id;
                if (ReferenceEquals(m, mSub)) id = BitSubspecies;
                else if (ReferenceEquals(m, mFam)) id = BitFamilies;
                else if (ReferenceEquals(m, mArmy)) id = BitArmies;
                else if (ReferenceEquals(m, mClan)) id = BitClans;
                else if (ReferenceEquals(m, mPlot)) id = BitPlots;
                else if (ReferenceEquals(m, mLang)) id = BitLanguages;
                else if (ReferenceEquals(m, mCult)) id = BitCultures;
                else if (ReferenceEquals(m, mRel)) id = BitReligions;
                else if (ReferenceEquals(m, mCity)) id = BitCities;
                else if (ReferenceEquals(m, mKing)) id = BitKingdoms;
                else if (ReferenceEquals(m, mWild)) id = BitWild;
                else
                {
                    // Unknown custom manager marked dirty -> safe fallback to vanilla.
                    return false;
                }

                int bit = 1 << id;
                if ((dirtyMask & bit) == 0)
                {
                    dirtyMask |= bit;
                    ActiveMgrIds[activeCount++] = id;
                }
            }

            dirtyMgrCount = activeCount;
            if (activeCount == 0)
            {
                Interlocked.Increment(ref ZeroDirtySkips);
                return true;
            }

            try
            {
                int aliveCount = world.units.units_only_alive.Count;
                bool usePar = activeCount >= 2 && aliveCount >= ModSettings.MinParallelDirtyUnitsActors;
                usedParallel = usePar;

                if (usePar)
                {
                    Interlocked.Increment(ref ParallelRuns);
                    Parallel.For(0, activeCount, world.parallel_options, i =>
                    {
                        RunSingleManager(ActiveMgrIds[i], world);
                    });
                }
                else
                {
                    Interlocked.Increment(ref SerialRuns);
                    for (int i = 0; i < activeCount; i++)
                    {
                        RunSingleManager(ActiveMgrIds[i], world);
                    }
                }

                // Defer PlotManager.cancelPlot + plot unDirty strictly to main thread after Parallel.For.
                if ((dirtyMask & (1 << BitPlots)) != 0)
                {
                    for (int i = 0; i < DirtyPlots.Count; i++)
                    {
                        Plot p = DirtyPlots[i];
                        if (p.isActive() && p.isDirtyUnits() && p.units.Count == 0)
                        {
                            mPlot.cancelPlot(p);
                        }
                    }
                    mPlot._dirty_units = false;
                    UnDirtyList<Plot, PlotData>(DirtyPlots);
                }

                return true;
            }
            finally
            {
                ClearDirtyLists();
            }
        }

        private static void RunSingleManager(int id, MapBox world)
        {
            switch (id)
            {
                case BitSubspecies:
                {
                    SubspeciesManager mgr = world.subspecies;
                    int dc = CollectAndClear<Subspecies, SubspeciesData>(mgr.list, DirtySubspecies);
                    List<Actor> dying = world.units.units_only_dying;
                    for (int i = 0; i < dying.Count; i++)
                    {
                        Subspecies ds = dying[i].subspecies;
                        if (ds != null) ds.preserveAlive();
                    }
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Subspecies d0 = DirtySubspecies[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.subspecies, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Subspecies d0 = DirtySubspecies[0];
                            Subspecies d1 = DirtySubspecies[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Subspecies v = a.subspecies;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Subspecies v = a.subspecies;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Subspecies, SubspeciesData>(DirtySubspecies);
                    // Fused single-pass direct-index cacheCounters().
                    List<Subspecies> subList = mgr.list;
                    for (int i = 0; i < subList.Count; i++)
                    {
                        Subspecies s = subList[i];
                        List<Actor> uList = s.units;
                        int uc = uList.Count;
                        int females = 0;
                        int males = 0;
                        for (int j = 0; j < uc; j++)
                        {
                            Actor u = uList[j];
                            if (u.isAlive())
                            {
                                ActorSex sex = u.data.sex;
                                if (sex == ActorSex.Female) females++;
                                else if (sex == ActorSex.Male) males++;
                            }
                        }
                        s._cached_females = females;
                        s._cached_males = males;
                    }
                    break;
                }
                case BitFamilies:
                {
                    FamilyManager mgr = world.families;
                    int dc = CollectAndClear<Family, FamilyData>(mgr.list, DirtyFamilies);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Family d0 = DirtyFamilies[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.family, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Family d0 = DirtyFamilies[0];
                            Family d1 = DirtyFamilies[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Family v = a.family;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Family v = a.family;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Family, FamilyData>(DirtyFamilies);
                    break;
                }
                case BitArmies:
                {
                    ArmyManager mgr = world.armies;
                    int dc = CollectAndClear<Army, ArmyData>(mgr.list, DirtyArmies);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Army d0 = DirtyArmies[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.army, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Army d0 = DirtyArmies[0];
                            Army d1 = DirtyArmies[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Army v = a.army;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Army v = a.army;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Army, ArmyData>(DirtyArmies);
                    break;
                }
                case BitClans:
                {
                    ClanManager mgr = world.clans;
                    int dc = CollectAndClear<Clan, ClanData>(mgr.list, DirtyClans);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Clan d0 = DirtyClans[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.clan, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Clan d0 = DirtyClans[0];
                            Clan d1 = DirtyClans[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Clan v = a.clan;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Clan v = a.clan;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Clan, ClanData>(DirtyClans);
                    break;
                }
                case BitPlots:
                {
                    PlotManager mgr = world.plots;
                    int dc = CollectAndClear<Plot, PlotData>(mgr.list, DirtyPlots);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Plot d0 = DirtyPlots[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.plot, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Plot d0 = DirtyPlots[0];
                            Plot d1 = DirtyPlots[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Plot v = a.plot;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Plot v = a.plot;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    // cancelPlot + unDirty deferred to main thread after Parallel.For.
                    break;
                }
                case BitLanguages:
                {
                    LanguageManager mgr = world.languages;
                    int dc = CollectAndClear<Language, LanguageData>(mgr.list, DirtyLanguages);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Language d0 = DirtyLanguages[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.language, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Language d0 = DirtyLanguages[0];
                            Language d1 = DirtyLanguages[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Language v = a.language;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Language v = a.language;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Language, LanguageData>(DirtyLanguages);
                    break;
                }
                case BitCultures:
                {
                    CultureManager mgr = world.cultures;
                    int dc = CollectAndClear<Culture, CultureData>(mgr.list, DirtyCultures);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Culture d0 = DirtyCultures[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.culture, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Culture d0 = DirtyCultures[0];
                            Culture d1 = DirtyCultures[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Culture v = a.culture;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Culture v = a.culture;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Culture, CultureData>(DirtyCultures);
                    break;
                }
                case BitReligions:
                {
                    ReligionManager mgr = world.religions;
                    int dc = CollectAndClear<Religion, ReligionData>(mgr.list, DirtyReligions);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            Religion d0 = DirtyReligions[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.religion, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Religion d0 = DirtyReligions[0];
                            Religion d1 = DirtyReligions[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Religion v = a.religion;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                Religion v = a.religion;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Religion, ReligionData>(DirtyReligions);
                    break;
                }
                case BitCities:
                {
                    CityManager mgr = world.cities;
                    int dc = CollectAndClear<City, CityData>(mgr.list, DirtyCities);
                    if (dc > 0)
                    {
                        List<Actor> alive = world.units.units_only_alive;
                        int ac = alive.Count;
                        if (dc == 1)
                        {
                            City d0 = DirtyCities[0];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                if (ReferenceEquals(a.city, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            City d0 = DirtyCities[0];
                            City d1 = DirtyCities[1];
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                City v = a.city;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < ac; i++)
                            {
                                Actor a = alive[i];
                                City v = a.city;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<City, CityData>(DirtyCities);
                    break;
                }
                case BitKingdoms:
                {
                    KingdomManager mgr = world.kingdoms;
                    int dc = CollectAndClear<Kingdom, KingdomData>(mgr.list, DirtyKingdoms);
                    List<Actor> dying = world.units.units_only_dying;
                    for (int i = 0; i < dying.Count; i++)
                    {
                        Kingdom dk = dying[i].kingdom;
                        if (dk != null) dk.preserveAlive();
                    }
                    if (dc > 0)
                    {
                        List<Actor> civ = world.units.units_only_civ;
                        int cc = civ.Count;
                        if (dc == 1)
                        {
                            Kingdom d0 = DirtyKingdoms[0];
                            for (int i = 0; i < cc; i++)
                            {
                                Actor a = civ[i];
                                if (ReferenceEquals(a.kingdom, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Kingdom d0 = DirtyKingdoms[0];
                            Kingdom d1 = DirtyKingdoms[1];
                            for (int i = 0; i < cc; i++)
                            {
                                Actor a = civ[i];
                                Kingdom v = a.kingdom;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < cc; i++)
                            {
                                Actor a = civ[i];
                                Kingdom v = a.kingdom;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Kingdom, KingdomData>(DirtyKingdoms);
                    break;
                }
                case BitWild:
                {
                    WildKingdomsManager mgr = world.kingdoms_wild;
                    int dc = CollectAndClear<Kingdom, KingdomData>(mgr.list, DirtyWild);
                    if (dc > 0)
                    {
                        List<Actor> wild = world.units.units_only_wild;
                        int wc = wild.Count;
                        if (dc == 1)
                        {
                            Kingdom d0 = DirtyWild[0];
                            for (int i = 0; i < wc; i++)
                            {
                                Actor a = wild[i];
                                if (ReferenceEquals(a.kingdom, d0)) d0.listUnit(a);
                            }
                        }
                        else if (dc == 2)
                        {
                            Kingdom d0 = DirtyWild[0];
                            Kingdom d1 = DirtyWild[1];
                            for (int i = 0; i < wc; i++)
                            {
                                Actor a = wild[i];
                                Kingdom v = a.kingdom;
                                if (ReferenceEquals(v, d0) || ReferenceEquals(v, d1)) v.listUnit(a);
                            }
                        }
                        else
                        {
                            for (int i = 0; i < wc; i++)
                            {
                                Actor a = wild[i];
                                Kingdom v = a.kingdom;
                                if (v != null && v.isDirtyUnits()) v.listUnit(a);
                            }
                        }
                    }
                    mgr._dirty_units = false;
                    UnDirtyList<Kingdom, KingdomData>(DirtyWild);
                    break;
                }
            }
        }

        private static int CollectAndClear<T, TData>(List<T> list, List<T> dirtyDest)
            where T : MetaObject<TData>, new()
            where TData : MetaObjectData, new()
        {
            dirtyDest.Clear();
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                T item = list[i];
                if (item.isDirtyUnits())
                {
                    item.clearListUnits();
                    dirtyDest.Add(item);
                }
            }
            return dirtyDest.Count;
        }

        private static void UnDirtyList<T, TData>(List<T> dirtyList)
            where T : MetaObject<TData>, new()
            where TData : MetaObjectData, new()
        {
            int count = dirtyList.Count;
            for (int i = 0; i < count; i++)
            {
                T item = dirtyList[i];
                if (item.isDirtyUnits())
                {
                    item.unDirty();
                }
            }
        }

        private static bool CheckDirtyUnitsPrefix(MapBox __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotMetaDirtyUnitsFast,
                    ModSettings.EffectiveMetaDirtyUnitsFast))
            {
                return true;
            }

            try
            {
                long ts = Stopwatch.GetTimestamp();
                bool handled = ExecuteDisjointParallel(__instance, out int dirtyMgrCount, out _);
                if (!handled)
                {
                    return true;
                }

                LastWallMs = (Stopwatch.GetTimestamp() - ts) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref FastCalls);
                if (dirtyMgrCount > 0) Interlocked.Add(ref TotalDirtyMgrsProcessed, dirtyMgrCount);
                return false;
            }
            catch (Exception ex)
            {
                ClearDirtyLists();
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaDirtyUnitsFast, ex);
                return true;
            }
        }
    }
}
