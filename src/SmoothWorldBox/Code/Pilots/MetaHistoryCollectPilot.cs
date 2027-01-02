using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using SmoothWorldBox.Core;
using db;
using db.tables;

namespace SmoothWorldBox.Pilots
{
    /// <summary>
    /// Lossless single-pass + parallel yearly history collector replacing the redundant
    /// multi-pass unit traversals inside MapBox.updateMetaHistory().
    /// Phase 0 profiling showed yearly history collection spiked 96.91 ms in one frame
    /// (WarManager 32.73 ms, CityManager 10.31 ms, KingdomManager 8.31 ms, ReligionManager 8.31 ms,
    /// AllianceManager 6.78 ms, Subspecies 3.98 ms, Culture 3.36 ms, Family 2.17 ms, Language 2.03 ms).
    ///
    /// Safety invariants:
    /// - Never calls Actor.hasHouse() / getHomeBuilding() on workers (checkHomeBuilding() mutates
    ///   _home_building and happiness!). Any actors with invalid homes are collected read-only and
    ///   sanitized via actor.checkHomeBuilding() on the main thread before parallel aggregation.
    /// - Uses thread-local HashSet&lt;Family&gt; instead of non-thread-safe static MetaObject._family_counter.
    /// - Validates every manager's HistoryMetaDataAsset.collector is the unmodified vanilla single delegate;
    ///   any modded collector falls back cleanly to vanilla startCollectHistoryData().
    /// - Commits all DBInserter.insertData(table, type_id) calls strictly on the main thread in exact
    ///   vanilla manager and object enumeration order.
    /// </summary>
    public static class MetaHistoryCollectPilot
    {
        private const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private struct ActorUnitAgg
        {
            public int Adults;
            public int Children;
            public int Males;
            public int Females;
            public int Sick;
            public int Hungry;
            public int Starving;
            public int Happy;
            public int Homeless;
            public int Housed;
            public int Kings;
            public int Leaders;
            public int Money;
            public int Families;
        }

        private sealed class KingdomHistCache
        {
            public int Population;
            public int Boats;
            public int Warriors;
            public int Zones;
            public int Buildings;
            public int Cities;
            public int Food;
            public ActorUnitAgg Agg;
        }

        [ThreadStatic]
        private static HashSet<Family> _tlsFamilies;

        private static HashSet<Family> GetTlsFamilies()
        {
            if (_tlsFamilies == null)
            {
                _tlsFamilies = new HashSet<Family>(32);
            }
            else
            {
                _tlsFamilies.Clear();
            }
            return _tlsFamilies;
        }

        public static long ParallelRuns;
        public static long SerialFallbacks;
        public static double LastTotalMs;
        public static int LastHomeChecksMain;

        public static void RegisterPatches(HarmonyGuard guard)
        {
            MethodInfo target = typeof(MapBox).GetMethod(
                "updateMetaHistory",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);

            MethodInfo compDbInsert = typeof(DBInserter).GetMethod(
                "insertData",
                AllStatic,
                null,
                new[] { typeof(HistoryTable), typeof(string) },
                null);
            MethodInfo compWorldStart = typeof(WorldObject).GetMethod(
                "startCollectHistoryData",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo compCheckHome = typeof(Actor).GetMethod(
                "checkHomeBuilding",
                AllInstance,
                null,
                Type.EmptyTypes,
                null);
            MethodInfo compIsAlive = typeof(Actor).GetMethod(
                "isAlive",
                AllInstance | BindingFlags.FlattenHierarchy,
                null,
                Type.EmptyTypes,
                null);

            guard.RegisterFeaturePlan(new FeaturePatchPlan
            {
                FeatureKey = FeatureCircuitBreaker.KeyMetaHistory,
                Targets = new MethodBase[] { target },
                Companions = new MethodBase[]
                {
                    compDbInsert,
                    compWorldStart,
                    compCheckHome,
                    compIsAlive
                },
                Specs = new[]
                {
                    new PatchSpec
                    {
                        Target = target,
                        Prefix = new HarmonyMethod(typeof(MetaHistoryCollectPilot), nameof(UpdateMetaHistoryPrefix))
                    }
                },
                IsUserEnabled = () => ModSettings.EnableMetaHistory
            });
        }

        private static bool UpdateMetaHistoryPrefix(MapBox __instance, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false;
            }

            if (!FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotMetaHistory,
                    ModSettings.EffectiveMetaHistory))
            {
                return true;
            }

            try
            {
                if (!Config.graphs || Config.disable_db || Date.getCurrentMonth() != 12)
                {
                    return false;
                }

                int currentYear = Date.getCurrentYear();
                if (currentYear == __instance.map_stats.history_current_year)
                {
                    return false;
                }

                int totalUnits = __instance.units != null ? __instance.units.Count : 0;
                if (totalUnits < ModSettings.MinParallelHistoryUnits)
                {
                    Interlocked.Increment(ref SerialFallbacks);
                    return true;
                }

                long t0 = Stopwatch.GetTimestamp();
                __instance.map_stats.history_current_year = currentYear;

                // Sanitize invalid homes on the main thread BEFORE any worker reads actor._home_building.
                LastHomeChecksMain = SanitizeInvalidHomesMainThread(__instance.units);

                // Pre-aggregate kingdom stats once so Kingdom, Alliance, and War share them.
                bool dirtyCities = __instance.kingdoms != null && __instance.kingdoms.hasDirtyCities();
                Dictionary<Kingdom, KingdomHistCache> kingdomCache = null;

                if (CanOptimizeManager("kingdom") || CanOptimizeManager("alliance") || CanOptimizeManager("war"))
                {
                    kingdomCache = BuildKingdomCache(__instance.kingdoms, __instance.cities, dirtyCities);
                }

                float hungryLevel = SimGlobals.m.nutrition_level_hungry;

                List<BaseSystemManager> managers = __instance.list_all_sim_managers;
                for (int i = 0; i < managers.Count; i++)
                {
                    BaseSystemManager mgr = managers[i];
                    if (mgr == null)
                    {
                        continue;
                    }

                    if (mgr is CityManager cm && CanOptimizeManager(cm.type_id))
                    {
                        CollectCities(cm, currentYear, hungryLevel);
                    }
                    else if (mgr is KingdomManager km && CanOptimizeManager(km.type_id) && kingdomCache != null)
                    {
                        CollectKingdoms(km, currentYear, kingdomCache);
                    }
                    else if (mgr is AllianceManager am && CanOptimizeManager(am.type_id) && kingdomCache != null)
                    {
                        CollectAlliances(am, currentYear, kingdomCache);
                    }
                    else if (mgr is WarManager wm && CanOptimizeManager(wm.type_id) && kingdomCache != null)
                    {
                        CollectWars(wm, currentYear, kingdomCache);
                    }
                    else if (mgr is CultureManager culm && CanOptimizeManager(culm.type_id))
                    {
                        CollectCultures(culm, currentYear, hungryLevel);
                    }
                    else if (mgr is LanguageManager lm && CanOptimizeManager(lm.type_id))
                    {
                        CollectLanguages(lm, currentYear, hungryLevel);
                    }
                    else if (mgr is ReligionManager rm && CanOptimizeManager(rm.type_id))
                    {
                        CollectReligions(rm, currentYear, hungryLevel);
                    }
                    else if (mgr is SubspeciesManager sm && CanOptimizeManager(sm.type_id))
                    {
                        CollectSubspecies(sm, currentYear, hungryLevel);
                    }
                    else if (mgr is FamilyManager fm && CanOptimizeManager(fm.type_id))
                    {
                        CollectFamilies(fm, currentYear, hungryLevel);
                    }
                    else if (mgr is ClanManager clm && CanOptimizeManager(clm.type_id))
                    {
                        CollectClans(clm, currentYear, hungryLevel);
                    }
                    else if (mgr is ArmyManager arm && CanOptimizeManager(arm.type_id))
                    {
                        CollectArmies(arm, currentYear);
                    }
                    else
                    {
                        mgr.startCollectHistoryData();
                    }
                }

                __instance.world_object.startCollectHistoryData();

                for (int i = 0; i < managers.Count; i++)
                {
                    managers[i]?.clearLastYearStats();
                }
                __instance.world_object.clearLastYearStats();

                LastTotalMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                Interlocked.Increment(ref ParallelRuns);
                return false;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyMetaHistory, ex);
                return true;
            }
        }

        private static bool CanOptimizeManager(string typeId)
        {
            if (string.IsNullOrEmpty(typeId))
            {
                return false;
            }

            HistoryMetaDataAsset asset = AssetManager.history_meta_data_library?.get(typeId);
            if (asset == null || asset.collector == null)
            {
                return false;
            }

            Delegate[] inv = asset.collector.GetInvocationList();
            if (inv.Length != 1)
            {
                return false;
            }

            Type decl = inv[0].Method?.DeclaringType;
            if (decl == null)
            {
                return false;
            }

            // Ensure it is an unmodified vanilla HistoryMetaDataLibrary closure.
            return decl == typeof(HistoryMetaDataLibrary)
                || (decl.DeclaringType == typeof(HistoryMetaDataLibrary));
        }

        private static int SanitizeInvalidHomesMainThread(ActorManager units)
        {
            if (units == null)
            {
                return 0;
            }

            List<Actor> list = units.getSimpleList();
            int count = list.Count;
            if (count == 0)
            {
                return 0;
            }

            int fixedCount = 0;
            for (int i = 0; i < count; i++)
            {
                Actor a = list[i];
                Building home = a._home_building;
                if (home != null)
                {
                    if (!home.isUsable() || home.isAbandoned() || (home.asset.city_building && home.city != a.city))
                    {
                        a.checkHomeBuilding();
                        fixedCount++;
                    }
                }
            }
            return fixedCount;
        }

        private static bool ActorHasValidHomeReadOnly(Actor a)
        {
            Building home = a._home_building;
            if (home == null)
            {
                return false;
            }
            if (!home.isUsable() || home.isAbandoned())
            {
                return false;
            }
            if (home.asset.city_building && home.city != a.city)
            {
                return false;
            }
            return true;
        }

        private static Dictionary<Kingdom, KingdomHistCache> BuildKingdomCache(
            KingdomManager km,
            CityManager cm,
            bool dirtyCities)
        {
            if (km == null)
            {
                return null;
            }

            km.checkLists();
            List<Kingdom> kingdoms = km.list;
            int kCount = kingdoms.Count;
            Dictionary<Kingdom, KingdomHistCache> dict = new Dictionary<Kingdom, KingdomHistCache>(kCount);
            if (kCount == 0)
            {
                return dict;
            }

            KingdomHistCache[] caches = new KingdomHistCache[kCount];
            for (int i = 0; i < kCount; i++)
            {
                caches[i] = new KingdomHistCache();
            }

            float hungryLevel = SimGlobals.m.nutrition_level_hungry;
            List<City> allCities = null;
            if (dirtyCities && cm != null)
            {
                cm.checkLists();
                allCities = cm.list;
            }

            ParallelOptions opts = World.world.parallel_options;
            Parallel.For(0, kCount, opts, i =>
            {
                Kingdom k = kingdoms[i];
                KingdomHistCache c = caches[i];
                HashSet<Family> famSet = GetTlsFamilies();

                // Aggregate cities
                int cityCount = 0;
                int zones = 0;
                int buildings = 0;
                int boats = 0;
                int warriors = 0;
                int food = 0;
                int cityPopSum = 0;

                if (!dirtyCities)
                {
                    List<City> cities = k.cities;
                    cityCount = cities.Count;
                    for (int ci = 0; ci < cityCount; ci++)
                    {
                        City city = cities[ci];
                        zones += city.zones.Count;
                        buildings += city.buildings.Count;
                        boats += city._boats.Count;
                        warriors += city.countWarriors();
                        food += city._current_total_food;
                        cityPopSum += city.units.Count;
                    }
                }
                else if (allCities != null)
                {
                    for (int ci = 0; ci < allCities.Count; ci++)
                    {
                        City city = allCities[ci];
                        if (!city.isRekt() && city.kingdom == k)
                        {
                            cityCount++;
                            zones += city.zones.Count;
                            buildings += city.buildings.Count;
                            boats += city._boats.Count;
                            warriors += city.countWarriors();
                            food += city._current_total_food;
                            cityPopSum += city.units.Count;
                        }
                    }
                }

                c.Cities = cityCount;
                c.Zones = zones;
                c.Buildings = buildings;
                c.Boats = boats;
                c.Warriors = warriors;
                c.Food = food;

                // Single-pass over Kingdom.units with exact Kingdom.getUnits() predicate:
                // unit.isAlive() && !unit.asset.is_boat && unit.kingdom == k
                List<Actor> units = k.units;
                int filteredPop = 0;
                ActorUnitAgg agg = default;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    if (!a.isAlive() || a.asset.is_boat || a.kingdom != k)
                    {
                        continue;
                    }

                    filteredPop++;
                    AccumulateActorAll(a, hungryLevel, famSet, ref agg, checkIsBoat: false, checkIsAlive: false);
                }

                if (!k._has_boats)
                {
                    c.Population = units.Count;
                }
                else if (cityPopSum + boats == units.Count)
                {
                    c.Population = cityPopSum;
                }
                else
                {
                    c.Population = filteredPop;
                }

                agg.Families = famSet.Count;
                c.Agg = agg;
            });

            for (int i = 0; i < kCount; i++)
            {
                dict[kingdoms[i]] = caches[i];
            }
            return dict;
        }

        private static void CollectKingdoms(KingdomManager km, int year, Dictionary<Kingdom, KingdomHistCache> cache)
        {
            List<Kingdom> list = km.list;
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                Kingdom k = list[i];
                KingdomHistCache c = cache[k];
                KingdomYearly1 row = new KingdomYearly1
                {
                    id = k.getID(),
                    timestamp = year,
                    population = c.Population,
                    adults = c.Agg.Adults,
                    children = c.Agg.Children,
                    boats = c.Boats,
                    army = c.Warriors,
                    sick = c.Agg.Sick,
                    hungry = c.Agg.Hungry,
                    starving = c.Agg.Starving,
                    happy = c.Agg.Happy,
                    deaths = k.getTotalDeaths(),
                    births = k.getTotalBirths(),
                    kills = k.getTotalKills(),
                    joined = k.getTotalJoined(),
                    left = k.getTotalLeft(),
                    moved = k.getTotalMoved(),
                    migrated = k.getTotalMigrated(),
                    territory = c.Zones,
                    buildings = c.Buildings,
                    homeless = c.Agg.Homeless,
                    housed = c.Agg.Housed,
                    food = c.Food,
                    families = c.Agg.Families,
                    males = c.Agg.Males,
                    females = c.Agg.Females,
                    cities = c.Cities,
                    renown = k.getRenown(),
                    money = c.Agg.Money,
                    deaths_eaten = k.getDeaths(AttackType.Eaten),
                    deaths_hunger = k.getDeaths(AttackType.Starvation),
                    deaths_natural = k.getDeaths(AttackType.Age),
                    deaths_plague = k.getDeaths(AttackType.Plague),
                    deaths_poison = k.getDeaths(AttackType.Poison),
                    deaths_infection = k.getDeaths(AttackType.Infection),
                    deaths_tumor = k.getDeaths(AttackType.Tumor),
                    deaths_acid = k.getDeaths(AttackType.Acid),
                    deaths_fire = k.getDeaths(AttackType.Fire),
                    deaths_divine = k.getDeaths(AttackType.Divine),
                    deaths_weapon = k.getDeaths(AttackType.Weapon),
                    deaths_gravity = k.getDeaths(AttackType.Gravity),
                    deaths_drowning = k.getDeaths(AttackType.Drowning),
                    deaths_water = k.getDeaths(AttackType.Water),
                    deaths_explosion = k.getDeaths(AttackType.Explosion),
                    deaths_other = k.getDeaths(AttackType.Other),
                    metamorphosis = k.getDeaths(AttackType.Metamorphosis),
                    evolutions = k.getEvolutions()
                };
                DBInserter.insertData(row, km.type_id);
            }
        }

        private static void CollectAlliances(AllianceManager am, int year, Dictionary<Kingdom, KingdomHistCache> kingdomCache)
        {
            am.checkLists();
            List<Alliance> list = am.list;
            for (int i = 0; i < list.Count; i++)
            {
                Alliance alliance = list[i];
                int pop = 0, adults = 0, children = 0, army = 0, sick = 0, hungry = 0, starving = 0;
                int happy = 0, territory = 0, buildings = 0, homeless = 0, housed = 0, families = 0, males = 0, females = 0, cities = 0, money = 0;

                List<Kingdom> ks = alliance.kingdoms_list;
                for (int ki = 0; ki < ks.Count; ki++)
                {
                    Kingdom k = ks[ki];
                    if (kingdomCache.TryGetValue(k, out KingdomHistCache c))
                    {
                        pop += c.Population;
                        adults += c.Agg.Adults;
                        children += c.Agg.Children;
                        army += c.Warriors;
                        sick += c.Agg.Sick;
                        hungry += c.Agg.Hungry;
                        starving += c.Agg.Starving;
                        happy += c.Agg.Happy;
                        territory += c.Zones;
                        buildings += c.Buildings;
                        homeless += c.Agg.Homeless;
                        housed += c.Agg.Housed;
                        // Match vanilla Alliance.countFamilies() semantics (sums per-kingdom distinct families without cross-kingdom dedup).
                        families += c.Agg.Families;
                        males += c.Agg.Males;
                        females += c.Agg.Females;
                        cities += c.Cities;
                        money += c.Agg.Money;
                    }
                    else
                    {
                        pop += k.getPopulationPeople();
                        adults += k.countAdults();
                        children += k.countChildren();
                        army += k.countTotalWarriors();
                        sick += k.countSick();
                        hungry += k.countHungry();
                        starving += k.countStarving();
                        happy += k.countHappyUnits();
                        territory += k.countZones();
                        buildings += k.countBuildings();
                        homeless += k.countHomeless();
                        housed += k.countHoused();
                        families += k.countFamilies();
                        males += k.countMales();
                        females += k.countFemales();
                        cities += k.countCities();
                        money += k.countTotalMoney();
                    }
                }

                AllianceYearly1 row = new AllianceYearly1
                {
                    id = alliance.getID(),
                    timestamp = year,
                    population = pop,
                    adults = adults,
                    children = children,
                    army = army,
                    sick = sick,
                    hungry = hungry,
                    starving = starving,
                    happy = happy,
                    deaths = alliance.getTotalDeaths(),
                    kills = alliance.getTotalKills(),
                    births = alliance.getTotalBirths(),
                    territory = territory,
                    buildings = buildings,
                    homeless = homeless,
                    housed = housed,
                    families = families,
                    males = males,
                    females = females,
                    kingdoms = alliance.countKingdoms(),
                    cities = cities,
                    renown = alliance.getRenown(),
                    money = money
                };
                DBInserter.insertData(row, am.type_id);
            }
        }

        private static void CollectWars(WarManager wm, int year, Dictionary<Kingdom, KingdomHistCache> kingdomCache)
        {
            wm.checkLists();
            List<War> list = wm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            WarYearly1[] rows = new WarYearly1[count];
            for (int i = 0; i < count; i++)
            {
                War war = list[i];
                int attPop = 0, attArmy = 0, attMoney = 0, attCities = 0;
                int defPop = 0, defArmy = 0, defMoney = 0, defCities = 0;

                bool ended = war.hasEnded();
                IEnumerable<Kingdom> attackers = ended ? war.getAllAttackers() : war.getAttackers();
                foreach (Kingdom k in attackers)
                {
                    if (k != null && kingdomCache.TryGetValue(k, out KingdomHistCache c))
                    {
                        attPop += c.Population;
                        attArmy += c.Warriors;
                        attMoney += c.Agg.Money;
                        attCities += c.Cities;
                    }
                    else if (k != null)
                    {
                        attPop += k.getPopulationPeople();
                        attArmy += k.countTotalWarriors();
                        attMoney += k.countTotalMoney();
                        attCities += k.countCities();
                    }
                }

                IEnumerable<Kingdom> defenders = ended ? war.getAllDefenders() : war.getDefenders();
                foreach (Kingdom k in defenders)
                {
                    if (k != null && kingdomCache.TryGetValue(k, out KingdomHistCache c))
                    {
                        defPop += c.Population;
                        defArmy += c.Warriors;
                        defMoney += c.Agg.Money;
                        defCities += c.Cities;
                    }
                    else if (k != null)
                    {
                        defPop += k.getPopulationPeople();
                        defArmy += k.countTotalWarriors();
                        defMoney += k.countTotalMoney();
                        defCities += k.countCities();
                    }
                }

                rows[i] = new WarYearly1
                {
                    id = war.getID(),
                    timestamp = year,
                    population = attPop + defPop,
                    army = attArmy + defArmy,
                    renown = war.getRenown(),
                    kingdoms = war.countKingdoms(),
                    cities = attCities + defCities,
                    deaths = war.getTotalDeaths(),
                    population_attackers = attPop,
                    population_defenders = defPop,
                    army_attackers = attArmy,
                    army_defenders = defArmy,
                    deaths_attackers = war.getDeadAttackers(),
                    deaths_defenders = war.getDeadDefenders(),
                    money_attackers = attMoney,
                    money_defenders = defMoney
                };
            }

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], wm.type_id);
            }
        }

        private static void CollectCities(CityManager cm, int year, float hungryLevel)
        {
            cm.checkLists();
            List<City> list = cm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            CityYearly1[] rows = new CityYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                City city = list[i];
                HashSet<Family> famSet = GetTlsFamilies();
                ActorUnitAgg agg = default;
                List<Actor> units = city.units;
                for (int u = 0; u < units.Count; u++)
                {
                    AccumulateActorAll(units[u], hungryLevel, famSet, ref agg, checkIsBoat: true, checkIsAlive: true);
                }

                int gold = 0, wood = 0, stone = 0, commonMetals = 0;
                if (city.hasStorages())
                {
                    List<Building> storages = city.storages;
                    for (int s = 0; s < storages.Count; s++)
                    {
                        Building st = storages[s];
                        if (st.isUsable())
                        {
                            gold += st.getResourcesAmount("gold");
                            wood += st.getResourcesAmount("wood");
                            stone += st.getResourcesAmount("stone");
                            commonMetals += st.getResourcesAmount("common_metals");
                        }
                    }
                }

                rows[i] = new CityYearly1
                {
                    id = city.getID(),
                    timestamp = year,
                    population = units.Count,
                    adults = agg.Adults,
                    children = agg.Children,
                    boats = city.countBoats(),
                    army = city.countWarriors(),
                    families = famSet.Count,
                    males = agg.Males,
                    females = agg.Females,
                    sick = agg.Sick,
                    loyalty = city.getCachedLoyalty(),
                    hungry = agg.Hungry,
                    starving = agg.Starving,
                    happy = agg.Happy,
                    deaths = city.getTotalDeaths(),
                    births = city.getTotalBirths(),
                    joined = city.getTotalJoined(),
                    left = city.getTotalLeft(),
                    moved = city.getTotalMoved(),
                    migrated = city.getTotalMigrated(),
                    territory = city.countZones(),
                    buildings = city.countBuildings(),
                    homeless = agg.Homeless,
                    housed = agg.Housed,
                    renown = city.getRenown(),
                    money = agg.Money,
                    food = city.getTotalFood(),
                    gold = gold,
                    wood = wood,
                    stone = stone,
                    common_metals = commonMetals,
                    items = city.data.equipment.countItems(),
                    deaths_eaten = city.getDeaths(AttackType.Eaten),
                    deaths_hunger = city.getDeaths(AttackType.Starvation),
                    deaths_natural = city.getDeaths(AttackType.Age),
                    deaths_plague = city.getDeaths(AttackType.Plague),
                    deaths_poison = city.getDeaths(AttackType.Poison),
                    deaths_infection = city.getDeaths(AttackType.Infection),
                    deaths_tumor = city.getDeaths(AttackType.Tumor),
                    deaths_acid = city.getDeaths(AttackType.Acid),
                    deaths_fire = city.getDeaths(AttackType.Fire),
                    deaths_divine = city.getDeaths(AttackType.Divine),
                    deaths_weapon = city.getDeaths(AttackType.Weapon),
                    deaths_gravity = city.getDeaths(AttackType.Gravity),
                    deaths_drowning = city.getDeaths(AttackType.Drowning),
                    deaths_water = city.getDeaths(AttackType.Water),
                    deaths_explosion = city.getDeaths(AttackType.Explosion),
                    deaths_other = city.getDeaths(AttackType.Other),
                    metamorphosis = city.getDeaths(AttackType.Metamorphosis),
                    evolutions = city.getEvolutions()
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], cm.type_id);
            }
        }

        private static void CollectReligions(ReligionManager rm, int year, float hungryLevel)
        {
            rm.checkLists();
            List<Religion> list = rm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            ReligionYearly1[] rows = new ReligionYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Religion r = list[i];
                ActorUnitAgg agg = default;
                List<Actor> units = r.units;
                for (int u = 0; u < units.Count; u++)
                {
                    AccumulateActorAll(units[u], hungryLevel, null, ref agg, checkIsBoat: true, checkIsAlive: true);
                }

                rows[i] = new ReligionYearly1
                {
                    id = r.getID(),
                    timestamp = year,
                    population = units.Count,
                    kingdoms = r.countKingdoms(),
                    cities = r.countCities(),
                    sick = agg.Sick,
                    happy = agg.Happy,
                    hungry = agg.Hungry,
                    starving = agg.Starving,
                    deaths = r.getTotalDeaths(),
                    births = r.getTotalBirths(),
                    kills = r.getTotalKills(),
                    adults = agg.Adults,
                    children = agg.Children,
                    males = agg.Males,
                    females = agg.Females,
                    homeless = agg.Homeless,
                    housed = agg.Housed,
                    kings = agg.Kings,
                    leaders = agg.Leaders,
                    renown = r.getRenown(),
                    money = agg.Money,
                    evolutions = r.getEvolutions()
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], rm.type_id);
            }
        }

        private static void CollectCultures(CultureManager cm, int year, float hungryLevel)
        {
            cm.checkLists();
            List<Culture> list = cm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            CultureYearly1[] rows = new CultureYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Culture c = list[i];
                int adults = 0, children = 0, kings = 0, leaders = 0, money = 0;
                List<Actor> units = c.units;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    bool alive = a.isAlive();
                    if (alive)
                    {
                        money += a.money;
                        if (!a.asset.is_boat)
                        {
                            if (a.isAdult()) adults++;
                            if (a.isBaby()) children++;
                        }
                    }
                    if (a.isKing()) kings++;
                    if (a.isCityLeader()) leaders++;
                }

                rows[i] = new CultureYearly1
                {
                    id = c.getID(),
                    timestamp = year,
                    population = units.Count,
                    cities = c.countCities(),
                    kingdoms = c.countKingdoms(),
                    births = c.getTotalBirths(),
                    deaths = c.getTotalDeaths(),
                    kills = c.getTotalKills(),
                    adults = adults,
                    children = children,
                    kings = kings,
                    leaders = leaders,
                    renown = c.getRenown(),
                    money = money
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], cm.type_id);
            }
        }

        private static void CollectLanguages(LanguageManager lm, int year, float hungryLevel)
        {
            lm.checkLists();
            List<Language> list = lm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            LanguageYearly1[] rows = new LanguageYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Language l = list[i];
                int adults = 0, children = 0, money = 0;
                List<Actor> units = l.units;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    if (a.isAlive())
                    {
                        money += a.money;
                        if (!a.asset.is_boat)
                        {
                            if (a.isAdult()) adults++;
                            if (a.isBaby()) children++;
                        }
                    }
                }

                rows[i] = new LanguageYearly1
                {
                    id = l.getID(),
                    timestamp = year,
                    population = units.Count,
                    adults = adults,
                    children = children,
                    kingdoms = l.countKingdoms(),
                    cities = l.countCities(),
                    books = l.books.count(),
                    books_written = l.countWrittenBooks(),
                    speakers_new = l.getSpeakersNew(),
                    speakers_lost = l.getSpeakersLost(),
                    speakers_converted = l.getSpeakersConverted(),
                    deaths = l.getTotalDeaths(),
                    kills = l.getTotalKills(),
                    renown = l.getRenown(),
                    money = money
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], lm.type_id);
            }
        }

        private static void CollectSubspecies(SubspeciesManager sm, int year, float hungryLevel)
        {
            sm.checkLists();
            List<Subspecies> list = sm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            SubspeciesYearly1[] rows = new SubspeciesYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Subspecies s = list[i];
                int adults = 0, children = 0, money = 0;
                List<Actor> units = s.units;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    if (a.isAlive())
                    {
                        money += a.money;
                        if (!a.asset.is_boat)
                        {
                            if (a.isAdult()) adults++;
                            if (a.isBaby()) children++;
                        }
                    }
                }

                rows[i] = new SubspeciesYearly1
                {
                    id = s.getID(),
                    timestamp = year,
                    population = units.Count,
                    adults = adults,
                    children = children,
                    deaths = s.getTotalDeaths(),
                    births = s.getTotalBirths(),
                    kills = s.getTotalKills(),
                    renown = s.getRenown(),
                    money = money,
                    deaths_eaten = s.getDeaths(AttackType.Eaten),
                    deaths_hunger = s.getDeaths(AttackType.Starvation),
                    deaths_natural = s.getDeaths(AttackType.Age),
                    deaths_plague = s.getDeaths(AttackType.Plague),
                    deaths_poison = s.getDeaths(AttackType.Poison),
                    deaths_infection = s.getDeaths(AttackType.Infection),
                    deaths_tumor = s.getDeaths(AttackType.Tumor),
                    deaths_acid = s.getDeaths(AttackType.Acid),
                    deaths_fire = s.getDeaths(AttackType.Fire),
                    deaths_divine = s.getDeaths(AttackType.Divine),
                    deaths_weapon = s.getDeaths(AttackType.Weapon),
                    deaths_gravity = s.getDeaths(AttackType.Gravity),
                    deaths_drowning = s.getDeaths(AttackType.Drowning),
                    deaths_water = s.getDeaths(AttackType.Water),
                    deaths_explosion = s.getDeaths(AttackType.Explosion),
                    deaths_other = s.getDeaths(AttackType.Other),
                    metamorphosis = s.getDeaths(AttackType.Metamorphosis),
                    evolutions = s.getEvolutions()
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], sm.type_id);
            }
        }

        private static void CollectFamilies(FamilyManager fm, int year, float hungryLevel)
        {
            fm.checkLists();
            List<Family> list = fm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            FamilyYearly1[] rows = new FamilyYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Family f = list[i];
                int adults = 0, children = 0, money = 0;
                List<Actor> units = f.units;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    if (a.isAlive())
                    {
                        money += a.money;
                        if (!a.asset.is_boat)
                        {
                            if (a.isAdult()) adults++;
                            if (a.isBaby()) children++;
                        }
                    }
                }

                rows[i] = new FamilyYearly1
                {
                    id = f.getID(),
                    timestamp = year,
                    population = units.Count,
                    adults = adults,
                    children = children,
                    births = f.getTotalBirths(),
                    deaths = f.getTotalDeaths(),
                    kills = f.getTotalKills(),
                    money = money
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], fm.type_id);
            }
        }

        private static void CollectClans(ClanManager cm, int year, float hungryLevel)
        {
            cm.checkLists();
            List<Clan> list = cm.list;
            int count = list.Count;
            if (count == 0)
            {
                return;
            }

            ClanYearly1[] rows = new ClanYearly1[count];
            Parallel.For(0, count, World.world.parallel_options, i =>
            {
                Clan cl = list[i];
                int adults = 0, children = 0, kings = 0, leaders = 0, money = 0;
                List<Actor> units = cl.units;
                for (int u = 0; u < units.Count; u++)
                {
                    Actor a = units[u];
                    if (a.isAlive())
                    {
                        money += a.money;
                        if (!a.asset.is_boat)
                        {
                            if (a.isAdult()) adults++;
                            if (a.isBaby()) children++;
                        }
                    }
                    if (a.isKing()) kings++;
                    if (a.isCityLeader()) leaders++;
                }

                rows[i] = new ClanYearly1
                {
                    id = cl.getID(),
                    timestamp = year,
                    population = units.Count,
                    adults = adults,
                    children = children,
                    births = cl.getTotalBirths(),
                    deaths = cl.getTotalDeaths(),
                    kills = cl.getTotalKills(),
                    kings = kings,
                    leaders = leaders,
                    renown = cl.getRenown(),
                    money = money,
                    deaths_eaten = cl.getDeaths(AttackType.Eaten),
                    deaths_hunger = cl.getDeaths(AttackType.Starvation),
                    deaths_natural = cl.getDeaths(AttackType.Age),
                    deaths_plague = cl.getDeaths(AttackType.Plague),
                    deaths_poison = cl.getDeaths(AttackType.Poison),
                    deaths_infection = cl.getDeaths(AttackType.Infection),
                    deaths_tumor = cl.getDeaths(AttackType.Tumor),
                    deaths_acid = cl.getDeaths(AttackType.Acid),
                    deaths_fire = cl.getDeaths(AttackType.Fire),
                    deaths_divine = cl.getDeaths(AttackType.Divine),
                    deaths_weapon = cl.getDeaths(AttackType.Weapon),
                    deaths_gravity = cl.getDeaths(AttackType.Gravity),
                    deaths_drowning = cl.getDeaths(AttackType.Drowning),
                    deaths_water = cl.getDeaths(AttackType.Water),
                    deaths_explosion = cl.getDeaths(AttackType.Explosion),
                    deaths_other = cl.getDeaths(AttackType.Other),
                    metamorphosis = cl.getDeaths(AttackType.Metamorphosis),
                    evolutions = cl.getEvolutions()
                };
            });

            for (int i = 0; i < count; i++)
            {
                DBInserter.insertData(rows[i], cm.type_id);
            }
        }

        private static void CollectArmies(ArmyManager am, int year)
        {
            am.checkLists();
            List<Army> list = am.list;
            for (int i = 0; i < list.Count; i++)
            {
                Army a = list[i];
                ArmyYearly1 row = new ArmyYearly1
                {
                    id = a.getID(),
                    timestamp = year,
                    population = a.countUnits(),
                    deaths = a.getTotalDeaths(),
                    kills = a.getTotalKills()
                };
                DBInserter.insertData(row, am.type_id);
            }
        }

        private static void AccumulateActorAll(
            Actor a,
            float hungryLevel,
            HashSet<Family> famSet,
            ref ActorUnitAgg agg,
            bool checkIsBoat,
            bool checkIsAlive)
        {
            bool alive = !checkIsAlive || a.isAlive();
            bool notBoat = !checkIsBoat || !a.asset.is_boat;

            if (alive)
            {
                agg.Money += a.money;
                if (a.isSexMale()) agg.Males++;
                if (a.isSexFemale()) agg.Females++;
                if (notBoat)
                {
                    if (a.isAdult()) agg.Adults++;
                    if (a.isBaby()) agg.Children++;
                }
            }

            if (notBoat)
            {
                if (a.isHappy()) agg.Happy++;
                if (ActorHasValidHomeReadOnly(a)) agg.Housed++;
                else agg.Homeless++;
            }

            if (a.isSick()) agg.Sick++;
            if (a.needsFood())
            {
                int maxNut = a.getMaxNutrition();
                if ((float)a.data.nutrition / maxNut <= hungryLevel)
                {
                    agg.Hungry++;
                }
            }
            if (a.data.nutrition == 0) agg.Starving++;
            if (a.isKing()) agg.Kings++;
            if (a.isCityLeader()) agg.Leaders++;
            if (famSet != null && a.hasFamily())
            {
                famSet.Add(a.family);
            }
        }
    }
}
