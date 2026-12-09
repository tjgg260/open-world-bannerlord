using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// Native's access rules for a settlement's rooms, kept in the world (the user, 2026-10-21: "keep the restrictions from
    /// vanilla ... there should be guards that prevent your entry").
    /// <list type="bullet">
    /// <item>The rules are native's own (the menus' checks): the lord's hall by SettlementAccessModel.CanMainHeroEnterLordsHall
    /// (an outsider below clan tier 3, a criminal: a bribe; at war: no), the dungeon by CanMainHeroEnterDungeon, every
    /// other room by CanMainHeroAccessLocation. A bribe once paid (BribeGuardsAction) opens the keep or the dungeon for
    /// that settlement, as native's BribeCalculationModel counts it.</item>
    /// <item>Both ways in ask it: the door's "Enter" (InteriorLoader.Enter) and walking through the doorway (PortalDoors):
    /// refused, the player stays outside and the door's guard talks to them -- native's guard talk, the bribe one of its
    /// answers (DoorGuardTalk); with no guard there, a notice (and a bribe an inquiry).</item>
    /// <item>Guards: before a lord's hall or dungeon the player may not enter stand two guards as native makes them (men
    /// of the garrison in battle gear, DoorGuards.Guard), shoulder to shoulder across the doorway, for as long as the
    /// visit lasts and the door is closed to the player; let in (a bribe, a new rank), they step aside.</item>
    /// </list>
    /// </summary>
    public static class InteriorAccess
    {
        public struct Verdict
        {
            public bool Allowed;
            public int Bribe;                 // > 0: the guards would let the player in for this
            public string Reason;
        }

        public static int Refusals, BribesPaid;
        public static string LastVerdict = "";
        private static float _lastAsked = -100f;

        /// <summary>Native's verdict on the player going into a room of the settlement now.</summary>
        public static Verdict Check(string settlementId, string location)
        {
            Settlement s = Settlement.Find(settlementId);
            if (s == null || Campaign.Current == null) return new Verdict { Allowed = true };
            if (!BattleSettings.InteriorAccess) return new Verdict { Allowed = true };
            SettlementAccessModel model = Campaign.Current.Models.SettlementAccessModel;
            BribeCalculationModel bribes = Campaign.Current.Models.BribeCalculationModel;
            try
            {
                if (location == "lordshall" || location == "prison")
                {
                    SettlementAccessModel.AccessDetails d;
                    if (location == "lordshall") model.CanMainHeroEnterLordsHall(s, out d);
                    else model.CanMainHeroEnterDungeon(s, out d);
                    if (location == "lordshall" && BattleSettings.ShownHallRelation)
                    {
                        Verdict? byLord = HallByRelation(s, d);
                        if (byLord.HasValue) return byLord.Value;
                    }
                    if (d.AccessLevel == SettlementAccessModel.AccessLevel.FullAccess) return new Verdict { Allowed = true };
                    if (d.AccessLevel == SettlementAccessModel.AccessLevel.LimitedAccess && d.LimitedAccessSolution == SettlementAccessModel.LimitedAccessSolution.Bribe)
                    {
                        bool paid = location == "lordshall" ? bribes.IsBribeNotNeededToEnterKeep(s) : bribes.IsBribeNotNeededToEnterDungeon(s);
                        if (paid) return new Verdict { Allowed = true };
                        int amount = location == "lordshall" ? bribes.GetBribeToEnterLordsHall(s) : bribes.GetBribeToEnterDungeon(s);
                        return amount <= 0 ? new Verdict { Allowed = true } : new Verdict { Allowed = false, Bribe = amount, Reason = Why(d.AccessLimitationReason, location) };
                    }
                    return new Verdict { Allowed = false, Reason = Why(d.AccessLimitationReason, location) };
                }
                bool can = model.CanMainHeroAccessLocation(s, location, out bool disable, out TextObject text);
                return can && !disable ? new Verdict { Allowed = true } : new Verdict { Allowed = false, Reason = text?.ToString() ?? "You may not go in." };
            }
            catch (Exception e)
            {
                Log.Info($"interiors: access to {settlementId} {location}: {e.GetType().Name}: {e.Message} -- let in");
                return new Verdict { Allowed = true };
            }
        }

        public static int HallWelcomes, HallColds;
        private static string _coldLord, _coldWords;

        /// <summary>R-163 B3 shown_hall_relation (Logic/ShownInWorldRules.Hall): the lord's feelings at his hall door, read live. A friend (30+)
        /// is let past native's clan-tier bar; an enemy (-40 or worse) pays the guard where native would open (the paid bribe is
        /// Settlement.BribePaid, as native counts it). Null: native's verdict stands. No allocation once the words are made.</summary>
        private static Verdict? HallByRelation(Settlement s, SettlementAccessModel.AccessDetails d)
        {
            Hero me = Hero.MainHero;
            Hero lord = s.OwnerClan?.Leader;
            if (me == null || lord == null || lord == me || s.OwnerClan == Clan.PlayerClan) return null;
            IFaction realm = s.MapFaction;
            bool hostile = realm != null && me.MapFaction != null && realm.IsAtWarWith(me.MapFaction);
            bool criminal = d.AccessLimitationReason == SettlementAccessModel.AccessLimitationReason.CrimeRating || (realm != null && realm.MainHeroCrimeRating > 30f);
            bool full = d.AccessLevel == SettlementAccessModel.AccessLevel.FullAccess;
            bool tierOnly = !full && d.AccessLimitationReason == SettlementAccessModel.AccessLimitationReason.ClanTier;
            float rel = me.GetRelation(lord);
            Logic.ShownInWorldRules.HallCall call = Logic.ShownInWorldRules.Hall(full, tierOnly, hostile, criminal, rel);
            if (call == Logic.ShownInWorldRules.HallCall.Welcome) { HallWelcomes++; return new Verdict { Allowed = true }; }
            if (call != Logic.ShownInWorldRules.HallCall.Cold) return null;
            int bribe = Logic.ShownInWorldRules.ColdBribe(s.Town?.Prosperity ?? 0f, rel);
            if (s.BribePaid >= bribe) return new Verdict { Allowed = true };
            if (_coldLord != lord.StringId)
            {
                _coldLord = lord.StringId;
                _coldWords = Logic.ShownInWorldRules.HallWords(call, lord.Name?.ToString());
            }
            HallColds++;
            return new Verdict { Allowed = false, Bribe = bribe, Reason = _coldWords };
        }

        private static string Why(SettlementAccessModel.AccessLimitationReason r, string location)
        {
            string room = location == "lordshall" ? "the lord's hall" : "the dungeon";
            switch (r)
            {
                case SettlementAccessModel.AccessLimitationReason.ClanTier: return $"The guards say {room} is not open to someone of your standing.";
                case SettlementAccessModel.AccessLimitationReason.CrimeRating: return $"The guards know your face: {room} is closed to you.";
                case SettlementAccessModel.AccessLimitationReason.HostileFaction: return $"The guards will not let an enemy into {room}.";
                case SettlementAccessModel.AccessLimitationReason.Disguised: return $"The guards will not let a stranger in disguise into {room}.";
                case SettlementAccessModel.AccessLimitationReason.LocationEmpty: return $"The guards say there is no one in {room} to see you.";
                default: return $"The guards bar the way into {room}.";
            }
        }

        /// <summary>The player asks to go in (a door's Enter, a doorway crossing): true when let in. Refused, the guards say
        /// why (once every few seconds), and a bribe they would take is offered; paid, the next try goes through.</summary>
        public static bool TryPass(string settlementId, string location)
        {
            Verdict v = Check(settlementId, location);
            LastVerdict = $"{settlementId} {location}: {(v.Allowed ? "let in" : v.Reason + (v.Bribe > 0 ? $" (bribe {v.Bribe})" : ""))}";
            if (v.Allowed) return true;
            Refusals++;
            float now = Mission.Current?.CurrentTime ?? 0f;
            if (now - _lastAsked < 4f) return false;
            _lastAsked = now;
            Log.Info($"interiors: refused -- {LastVerdict}");
            Settlement s = Settlement.Find(settlementId);
            if (v.Bribe > 0 && s != null && BattleSettings.CastleBribeAuto && Hero.MainHero.Gold >= v.Bribe)
            {
                Pay(s, location, v.Bribe);
                return true;
            }
            // The door's guards answer, as native's castle_guard / prison_guard talk (DoorGuardTalk): the bribe is a line
            // of it. Only with no guard at the door the refusal is a notice (and a bribe an inquiry).
            if (DoorGuards.Instance != null && DoorGuards.Instance.Talk(location)) return false;
            if (v.Bribe <= 0 || s == null)
            {
                MBInformationManager.AddQuickInformation(new TextObject("{=!}" + v.Reason));
                return false;
            }
            string room = location == "lordshall" ? "the lord's hall" : "the dungeon";
            InformationManager.ShowInquiry(new InquiryData(s.Name.ToString(),
                $"{v.Reason} A {v.Bribe} denar bribe would see you into {room}.",
                Hero.MainHero.Gold >= v.Bribe, true, "Pay the bribe", "Leave",
                () => { if (Hero.MainHero.Gold >= v.Bribe) Pay(s, location, v.Bribe); }, null));
            return false;
        }

        internal static void Pay(Settlement s, string location, int bribe)
        {
            TaleWorlds.CampaignSystem.Actions.BribeGuardsAction.Apply(s, bribe);
            BribesPaid++;
            Log.Info($"interiors: {bribe} denars to {s.Name}'s guards for the {location}");
            DoorGuards.Instance?.Recheck();
        }
    }

    /// <summary>The guards before the lord's hall and dungeon doors the player may not go through (InteriorAccess). Two of
    /// the settlement's guards a door, at the doorway facing out; they step aside when the door opens to the player,
    /// and go when the visit ends. Ticked by SettlementPeople.</summary>
    public sealed class DoorGuards
    {
        public static DoorGuards Instance { get; private set; }

        private sealed class Post
        {
            public string Location;
            public Vec3 Door;
            public Vec2 Out;
            public readonly List<Agent> Men = new List<Agent>();
            public bool Barring;
        }

        private readonly Mission _mission;
        private readonly Settlement _visit;
        private readonly Dictionary<string, Post> _posts = new Dictionary<string, Post>();
        private float _next;
        public int Posted { get; private set; }

        /// <summary>Tests: the guards standing before a room's door, and whether they bar it.</summary>
        public (int Men, bool Barring) PostOf(string location) =>
            _posts.TryGetValue(location, out Post p) ? (p.Men.Count(a => a != null && a.IsActive()), p.Barring) : (0, false);

        public DoorGuards(Mission mission, Settlement visit)
        {
            _mission = mission;
            _visit = visit;
            Instance = this;
        }

        /// <summary>Once a second: a post for each guarded door the player may not go through; guards step aside or back.</summary>
        public void Tick(float now)
        {
            if (now < _next || !BattleSettings.InteriorAccess) return;
            _next = now + 1f;
            foreach (string location in new[] { "lordshall", "prison" })
            {
                (Vec3 door, Vec2 outward)? f = Interiors.DoorFrame(_visit.StringId, location);
                if (f == null) continue;
                if (CrashTrail.On) CrashTrail.Step($"door guards: {location} (room loading {Interiors.IsLoading(_visit.StringId, location)})");
                bool barred = !InteriorAccess.Check(_visit.StringId, location).Allowed;
                if (!_posts.TryGetValue(location, out Post p))
                {
                    if (!barred) continue;
                    // (Posted unseen: out of the player's view or beyond 200 m -- not popping in before him.)
                    Agent me = Mission.Current?.MainAgent;
                    if (!Alive.AlivePeople.Hidden(f.Value.door) && me != null && (me.Position - f.Value.door).Length < 40f) continue;
                    p = _posts[location] = new Post { Location = location, Door = f.Value.door, Out = f.Value.outward };
                    if (CrashTrail.On) CrashTrail.Step($"door guards: posting two at the {location} door");
                    Man(p);
                    if (CrashTrail.On) CrashTrail.Step($"door guards: {location} posted");
                }
                if (p.Barring != barred) Stand(p, barred);
            }
        }

        public void Recheck() => _next = 0f;

        public Settlement Visit => _visit;

        /// <summary>The room whose door this agent guards, or null.</summary>
        public string LocationOf(Agent a) => a == null ? null : _posts.Values.FirstOrDefault(p => p.Men.Contains(a))?.Location;

        /// <summary>The player walked into a barred door (InteriorAccess.TryPass): its nearer guard speaks to them (the
        /// native guard talk, DoorGuardTalk). False when no guard of it stands within 8 m or a talk cannot start.</summary>
        public bool Talk(string location)
        {
            Agent me = _mission.MainAgent;
            if (me == null || !_posts.TryGetValue(location, out Post p)) return false;
            Agent g = p.Men.Where(a => a != null && a.IsActive()).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
            if (g == null || (g.Position - me.Position).Length > 8f) return false;
            return Conversation.OpenWorldConversations.Instance?.StartTalk(g) == true;
        }

        /// <summary>A guard as native's GuardsCampaignBehavior makes one: a man of the settlement's garrison (by level, as
        /// native weighs them; the culture's Guard / PrisonGuard without one), in his battle gear with no shield or missile
        /// weapons and a spear in hand, the owner clan's banner, the "_settlement" body and the "_guard" stance. (Built from
        /// the culture's guard with only CivilianEquipment(false), he stood in a white tunic: playtest 2026-10-21.)</summary>
        private AgentBuildData Guard(Post p, Vec3 at, out Monster monster, out CharacterObject troop)
        {
            CultureObject c = _visit.Culture;
            troop = null;
            if (p.Location != "prison")
            {
                var men = _visit.Town?.GarrisonParty?.MemberRoster?.GetTroopRoster()?.Where(e => e.Character != null && !e.Character.IsHero && e.Number > 0).ToList();
                if (men != null && men.Count > 0)
                {
                    float total = men.Sum(e => (float)Math.Max(1, e.Character.Level)), pick = MBRandom.RandomFloat * total;
                    foreach (var e in men) { pick -= Math.Max(1, e.Character.Level); if (pick <= 0f) { troop = e.Character; break; } }
                    troop = troop ?? men[men.Count - 1].Character;
                }
            }
            troop = troop ?? (p.Location == "prison" ? (c?.PrisonGuard ?? c?.Guard) : (c?.Guard ?? c?.PrisonGuard));
            monster = null;
            if (troop == null) return null;
            Equipment eq = Equipment.GetRandomEquipmentElements(troop, false, Equipment.EquipmentType.Battle);
            bool polearm = false;
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                ItemObject item = eq[i].Item;
                if (item == null) continue;
                switch (item.ItemType)
                {
                    case ItemObject.ItemTypeEnum.Shield:
                    case ItemObject.ItemTypeEnum.Bow:
                    case ItemObject.ItemTypeEnum.Arrows:
                    case ItemObject.ItemTypeEnum.Crossbow:
                    case ItemObject.ItemTypeEnum.Bolts:
                    case ItemObject.ItemTypeEnum.Thrown:
                        eq[i] = EquipmentElement.Invalid;
                        break;
                    case ItemObject.ItemTypeEnum.Polearm:
                        polearm = true;
                        break;
                }
            }
            if (!polearm)
            {
                ItemObject spear = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>(c?.StringId == "battania" ? "northern_spear_2_t3" : "western_spear_3_t3");
                if (spear != null)
                {
                    // In the first hand slot (what he holds), whatever was there moved to a free one.
                    EquipmentIndex free = EquipmentIndex.None;
                    for (EquipmentIndex i = EquipmentIndex.Weapon1; i < EquipmentIndex.NumAllWeaponSlots && free == EquipmentIndex.None; i++)
                        if (eq[i].Item == null) free = i;
                    if (free != EquipmentIndex.None) eq[free] = eq[EquipmentIndex.WeaponItemBeginSlot];
                    eq[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(spear);
                }
            }
            eq[EquipmentIndex.Horse] = EquipmentElement.Invalid;
            eq[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
            monster = TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(troop.Race, "_settlement");
            Banner banner = _visit.OwnerClan?.Banner;
            return new AgentBuildData(troop).TroopOrigin(new SimpleAgentOrigin(troop, -1, banner)).Equipment(eq).Monster(monster).Banner(banner)
                .Team(Team.Invalid).InitialPosition(in at).InitialDirection(p.Out).NoHorses(true).Controller(AgentControllerType.AI);
        }

        private void Man(Post p)
        {
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    bool trail = CrashTrail.On;
                    if (trail) CrashTrail.Step($"door guards: guard {i}: his place");
                    Vec3 at = Spot(p, i, true);
                    if (trail) CrashTrail.Step($"door guards: guard {i}: at ({at.x:F1},{at.y:F1},{at.z:F1}), his gear");
                    AgentBuildData data = Guard(p, at, out Monster monster, out CharacterObject troop);
                    if (data == null) return;
                    if (trail) CrashTrail.Step($"door guards: guard {i}: spawn {troop?.StringId}, monster {monster?.StringId}");
                    Agent a = _mission.SpawnAgent(data);
                    if (a == null) continue;
                    if (trail) CrashTrail.Step($"door guards: guard {i}: his stance");
                    string stance = ActionSetCode.GenerateActionSetNameWithSuffix(monster, troop.IsFemale, "_guard");
                    AnimationSystemData anim = monster.FillAnimationSystemData(MBGlobals.GetActionSet(stance), troop.GetStepSize(), false);
                    a.SetActionSet(ref anim);
                    a.SetMaximumSpeedLimit(1.2f, false);
                    if (trail) CrashTrail.Step($"door guards: guard {i}: posted");
                    p.Men.Add(a);
                    Posted++;
                }
                catch (Exception e)
                {
                    Log.Info($"interiors: a guard for {_visit.Name}'s {p.Location}: {e.GetType().Name}: {e.Message}");
                }
            }
            p.Barring = true;
            Log.Info($"interiors: {p.Men.Count} guards before {_visit.Name}'s {p.Location} door ({InteriorAccess.Check(_visit.StringId, p.Location).Reason})");
        }

        /// <summary>A guard's place: barring, shoulder to shoulder across the doorway 0.8 m out, 1.1 m apart -- the
        /// doorway's width filled, no gap for the player (at 0.9 m apart and 1.1 m out the player walked round them on the
        /// steps: playtest 2026-10-21); aside, against the wall 2.5 m either side of the door.</summary>
        private static Vec3 Spot(Post p, int i, bool barring)
        {
            Vec2 side = new Vec2(-p.Out.y, p.Out.x);
            Vec2 at = p.Door.AsVec2 + p.Out * 0.8f + side * ((i == 0 ? -1f : 1f) * (barring ? 0.55f : 2.5f));
            Scene scene = Mission.Current.Scene;
            Vec3 g = new Vec3(at.x, at.y, p.Door.z + 1f);
            float z = scene.GetGroundHeightAtPosition(g);
            // (region one 2026-11-07: a prison guard stood 1.63 m under the terrain at Sargot's door -- with the dungeon in its
            // building the ground cast found something below the street. Look 3 saw guards 1.6 and 2.3 m under a platform.) The
            // navmesh by the door's own floor first; else the cast if it is near that floor; else the floor; never under the terrain.
            float nz = new WorldPosition(scene, new Vec3(at.x, at.y, p.Door.z + 0.5f)).GetNavMeshZ();
            if (!float.IsNaN(nz) && Math.Abs(nz - p.Door.z) < 2f) z = nz;
            else if (z < -1e5f || Math.Abs(z - p.Door.z) > 1.5f) z = p.Door.z;
            float t = scene.GetTerrainHeight(at, true);
            if (z < t) z = t;
            return new Vec3(at.x, at.y, z);
        }

        private void Stand(Post p, bool barring)
        {
            p.Barring = barring;
            for (int i = 0; i < p.Men.Count; i++)
            {
                Agent a = p.Men[i];
                if (a == null || !a.IsActive()) continue;
                var wp = new WorldPosition(_mission.Scene, Spot(p, i, barring));
                a.SetScriptedPositionAndDirection(ref wp, p.Out.RotationInRadians, false);
            }
            Log.Info($"interiors: {_visit.Name}'s {p.Location} guards {(barring ? "bar the door" : "step aside")}");
        }

        /// <summary>The visit is over: the guards go.</summary>
        public void Clear()
        {
            foreach (Post p in _posts.Values)
                foreach (Agent a in p.Men)
                    if (a != null && a.IsActive()) a.FadeOut(true, false);
            _posts.Clear();
            if (Instance == this) Instance = null;
        }
    }
}
