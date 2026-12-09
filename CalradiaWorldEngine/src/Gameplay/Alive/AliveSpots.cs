using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using SandBox;
using SandBox.CampaignBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>One row of native_spots_&lt;world&gt;.tsv: a spawn point of a settlement's native scene, with the spot
    /// prefab it belongs to (Set) and its own name (Name; the same for a single-point spot).</summary>
    internal sealed class Spot
    {
        public string Settlement, Set, Name;
        public Vec3 At;
        public Vec2 Facing;
        public int Index;   // the row's number in the table (seeds the calendar's draws)
        public string District = "";   // a city's district the spot belongs to (the optional tenth column; People/Districts)
        public bool OnTerrain;   // a countryside work spot seated on the terrain (worksite_ground): its props are settled by worksite_slope
    }

    /// <summary>The world's spot table, read once in the background (tools/world/settlement_spots.py writes it), by
    /// settlement; and each settlement's centre and reach.</summary>
    internal static class AliveSpots
    {
        private static Task<Dictionary<string, List<Spot>>> _table;
        private static string _scene;
        private static readonly Dictionary<string, (Vec2 Centre, float Reach)> Extent = new Dictionary<string, (Vec2, float)>();

        /// <summary>The table, or null while it is still being read.</summary>
        public static Dictionary<string, List<Spot>> Table(Mission m)
        {
            if (_table == null || _scene != m.SceneName)
            {
                _scene = m.SceneName;
                Extent.Clear();
                string path = System.IO.Path.Combine(WorldData.Root, $"native_spots_{m.SceneName}.tsv");
                _table = File.Exists(path) ? Task.Run(() => Read(path)) : Task.FromResult(new Dictionary<string, List<Spot>>());
                if (!File.Exists(path)) Log.Info($"alive: no native_spots_{m.SceneName}.tsv -- nobody works");
            }
            return _table.IsCompleted && !_table.IsFaulted ? _table.Result : null;
        }

        private static Dictionary<string, List<Spot>> Read(string path)
        {
            var inv = CultureInfo.InvariantCulture;
            var table = new Dictionary<string, List<Spot>>();
            int n = 0;
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 9) continue;
                if (!table.TryGetValue(f[0], out List<Spot> list)) table[f[0]] = list = new List<Spot>();
                list.Add(new Spot
                {
                    Settlement = f[0],
                    At = new Vec3(float.Parse(f[1], inv), float.Parse(f[2], inv), float.Parse(f[3], inv)),
                    Facing = new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)),
                    Set = f[7],
                    Name = f[8],
                    District = f.Length > 9 ? f[9] : "",
                    Index = n++,
                });
            }
            Log.Info($"alive: {n} native spots in {table.Count} settlements; {table.Values.Sum(l => l.Count(s => s.Set == s.Name && WorkCalendar.IsWork(s.Set)))} work spots");
            return table;
        }

        /// <summary>A settlement's centre (the mean of its spots) and reach (its farthest spot from there).</summary>
        public static (Vec2 Centre, float Reach) Of(string id, List<Spot> spots)
        {
            if (Extent.TryGetValue(id, out var e)) return e;
            Vec2 c = Vec2.Zero;
            foreach (Spot s in spots) c += s.At.AsVec2;
            c *= 1f / Math.Max(1, spots.Count);
            float reach = spots.Select(s => (s.At.AsVec2 - c).Length).DefaultIfEmpty(0f).Max();
            return Extent[id] = (c, reach);
        }
    }

    /// <summary>The settlement's own people for work and play: a native villager's or townsman's monster and action set
    /// (CommonTownsfolkCampaignBehavior's), civilian clothes, no weapons, and a CampaignAgentComponent with an
    /// AgentNavigator -- an AnimationPoint attaches its hand items through the navigator, and a paired point throws
    /// without one (ALIVE_WORLD 2.3).</summary>
    internal static class AlivePeople
    {
        private static readonly Random Rng = new Random(11);

        /// <summary>D159: children spawned, and those whose body still came out grown (age 14 or over; the test word reads them).</summary>
        internal static int ChildrenSpawned, ChildrenGrown;
        internal static float YoungestChild = 99f, OldestChild;

        /// <summary>D159: give a child native's body and age (CommonTownsfolkCampaignBehavior.CreateMaleChild via LocationCharacter:
        /// the character's body for a seed, and an age from AgeModel "Child"); without them Mission.SpawnAgent builds the body from
        /// the template's adult face key (ChildAges.cs).</summary>
        internal static AgentBuildData AsChild(AgentBuildData data, CharacterObject c)
        {
            int min = 0, max = 0;
            try { Campaign.Current?.Models?.AgeModel?.GetAgeLimitForLocation(c, out min, out max, "Child"); }
            catch (Exception e) { Log.Info("alive: the age model's child ages failed: " + e.Message); }
            int age = ChildAges.Pick(min, max, Rng.NextDouble());
            data.BodyProperties(c.GetBodyProperties(c.Equipment, Rng.Next())).Age(age);
            return data;
        }

        internal static void CountChild(Agent a)
        {
            ChildrenSpawned++;
            float age = a.Age;
            if (age >= ChildAges.GrownAt) ChildrenGrown++;
            if (age < YoungestChild) YoungestChild = age;
            if (age > OldestChild) OldestChild = age;
        }

        /// <summary>The people the life systems made (outdoors or not), with the system and method that made them (the crowd budget counts them).</summary>
        internal static readonly List<(Agent Agent, string Source)> Extras = new List<(Agent, string)>();
        internal static readonly bool WorldStateExtras = WorldStatics.Register("AlivePeople.Extras", Extras);

        public enum Kind { Adult, Child, Carrier, Herder, Plain }   // Plain: the default (warrior) action set: kneels, arguments

        /// <summary>country: the culture's villagers even for a town (field_work_villagers: a town's furlongs and work sites, whose
        /// townsmen in monk robes and long tunics knelt at the bush-cutting spots as a stiff block of cloth, vc9 shots 20261127_072142).</summary>
        public static CharacterObject Pick(Settlement s, Kind kind, bool male, out bool female, bool country = false)
        {
            CultureObject c = s?.Culture ?? Hero.MainHero.Culture;
            female = !male && Rng.Next(3) == 0;
            if (kind == Kind.Child) female = !male && Rng.Next(2) == 0;
            if (kind == Kind.Herder || kind == Kind.Carrier && !BattleSettings.CarryLoads) female = false;   // (carry_loads: women carry too, native's woman loads)
            bool village = s == null || s.IsVillage || country;
            switch (kind)
            {
                case Kind.Child:
                    return village ? (female ? c.VillagerFemaleChild : c.VillagerMaleChild) : (female ? c.TownswomanChild : c.TownsmanChild);
                default:
                    return village ? (female ? c.VillageWoman : c.Villager) : (female ? c.Townswoman : c.Townsman);
            }
        }

        /// <summary>One of the settlement's people at a point, facing dir: an adult, a child, a carrier (a prop on the main
        /// hand with the native carrying walk, CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem) or a
        /// shepherd (the native staff walk with a practice spear for a crook).</summary>
        /// <remarks>load (carry_loads): the carrier's prefab, e.g. <see cref="CarryLoads.ForWorkshop"/> or <see cref="CarryLoads.Sack"/>; null draws a
        /// street load for a man or a woman. With carry_loads off every carrier is a man with the rolled bed, as before.</remarks>
        public static Agent Spawn(Mission m, Settlement s, Kind kind, Vec3 at, Vec2 dir, bool male = false, bool country = false, string load = null,
            [CallerFilePath] string file = "", [CallerMemberName] string member = "")
        {
            CharacterObject c = Pick(s, kind, male, out bool female, country);
            if (c == null) return null;
            try
            {
                Monster monster;
                string actionSet;
                string carry = null;
                ItemObject held = null;
                switch (kind)
                {
                    case Kind.Child:
                        monster = TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(c.Race, "_child");
                        actionSet = ActionSetCode.GenerateActionSetNameWithSuffix(monster, c.IsFemale, "_child");
                        break;
                    case Kind.Carrier:
                    case Kind.Herder:
                        // (A load on the shoulder; the shepherd's crook is a practice spear in the native staff walk.)
                        string item = kind == Kind.Carrier ? "_to_carry_bed_convolute_g" : "practice_spear_t1";
                        bool asWoman = false;
                        if (kind == Kind.Carrier && BattleSettings.CarryLoads)
                        {
                            // (carry_loads: native's loads and walks, CarryLoads; a load whose prefab or walk is missing keeps the rolled bed.)
                            string want = load ?? CarryLoads.Street(c.IsFemale, Rng.Next());
                            string wantSet = GameEntity.PrefabExists(want)
                                ? ActionSetCode.GenerateActionSetNameWithSuffix(TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(c.Race, "_settlement"), c.IsFemale,
                                      CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem(want, c.Race, c.IsFemale, out Monster _))
                                : null;
                            if (wantSet != null && MBGlobals.GetActionSet(wantSet).IsValid) { item = want; asWoman = c.IsFemale; CarryLoads.Count(want); }
                            else CarryLoads.FellBack++;
                        }
                        string suffix = CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem(item, c.Race, false, out monster);
                        actionSet = ActionSetCode.GenerateActionSetNameWithSuffix(monster, asWoman, suffix);
                        if (kind == Kind.Carrier) carry = item;
                        else held = Game.Current.ObjectManager.GetObject<ItemObject>(item);
                        break;
                    case Kind.Plain:
                        monster = TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(c.Race);
                        actionSet = null;
                        break;
                    default:
                        var pair = c.IsFemale ? CommonTownsfolkCampaignBehavior.GetRandomTownsWomanActionSetAndMonster(c.Race)
                                              : CommonTownsfolkCampaignBehavior.GetRandomTownsManActionSetAndMonster(c.Race);
                        actionSet = pair.Item1;
                        monster = pair.Item2;
                        break;
                }
                Equipment clothes = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                if (held != null) clothes[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(held);
                Vec2 d = dir.LengthSquared > 0.01f ? dir.Normalized() : new Vec2(0f, 1f);
                var data = new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(m.PlayerTeam)).TroopOrigin(new SideOrigin(c)).Equipment(clothes).Monster(monster)
                    .InitialPosition(in at).InitialDirection(in d).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                if (kind == Kind.Child) AsChild(data, c);
                Agent a = m.SpawnAgent(data);
                if (a == null) return null;
                if (kind == Kind.Child) CountChild(a);
                if (PopIn.PopLog.On) PopIn.PopLog.Came(file.EndsWith("WorkLife.cs", StringComparison.OrdinalIgnoreCase) ? "field gang" : "townsfolk", a);   // (the pop-in gate)
                if (actionSet != null)
                {
                    AnimationSystemData anim = monster.FillAnimationSystemData(MBGlobals.GetActionSet(actionSet), c.GetStepSize(), false);
                    a.SetActionSet(ref anim);
                }
                AgentNavigator nav = NavigatorOf(a);
                if (carry != null) nav?.SetPrefabVisibility(monster.MainHandItemBoneIndex, carry, true);
                if (held != null) a.TryToWieldWeaponInSlot(EquipmentIndex.WeaponItemBeginSlot, Agent.WeaponWieldActionType.InstantAfterPickUp, true);
                a.SetMaximumSpeedLimit(kind == Kind.Child ? -1f : 1.3f, false);
                Extras.Add((a, System.IO.Path.GetFileNameWithoutExtension(file) + "." + member));
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"alive: spawning a {kind} of {s?.Name} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>The agent's navigator, made if it has none (a CampaignAgentComponent with an AgentNavigator).</summary>
        public static AgentNavigator NavigatorOf(Agent a)
        {
            var comp = a.GetComponent<CampaignAgentComponent>();
            if (comp == null)
            {
                comp = new CampaignAgentComponent(a);
                a.AddComponent(comp);
            }
            return comp.AgentNavigator ?? comp.CreateAgentNavigator();
        }

        /// <summary>A point on the ground under p (the navmesh's height where there is one).</summary>
        public static Vec3 Ground(Mission m, Vec3 p)
        {
            float h = m.Scene.GetTerrainHeight(p.AsVec2, true);
            return new Vec3(p.x, p.y, h > p.z + 3f ? h : p.z + 0.05f);
        }

        /// <summary>Whether something there may appear or vanish unseen (PartyPresence's rule: out of view, or beyond 200 m).</summary>
        public static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p) ?? true;
    }
}
