using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Raids
{
    /// <summary>
    /// Village raids in place (VANILLA_COMPLETENESS VC2; battle_settings vc2_raids, off by default until the smoke
    /// test). The native flow is kept whole -- VillageHostileActionCampaignBehavior's menus ("village_hostile_action",
    /// "raid_village_resist" / "_no_resist", the "encounter" menu, "raiding_village", "village_player_raid_ended"),
    /// BeHostileAction's relation, crime and war, RaidEventComponent's hit points, hearth, gold and loot -- only its
    /// pictures are physical:
    /// <list type="bullet">
    /// <item>the way in: <see cref="VillageHandler"/> ("Threaten the village" with a weapon drawn) runs the visit menu's
    /// native "hostile_action" option, so the hostile-action menu shows over the world;</item>
    /// <item>the militia fight: the raid MapEvent is fought in place by OpenWorldBattles (its defenders stand at the
    /// village's own spots, <see cref="DefenderSpot"/>); the land-raid mission opener is kept off the world
    /// (<see cref="RaidPatches"/>);</item>
    /// <item>the looting (the raid MapEvent with no defenders left, <see cref="Owns"/>): the native wait menu
    /// "raiding_village" stays unseen and time runs at walking pace (battle_settings raid_physical); the player's men
    /// loot the houses in small groups, one more house burns for every native 0.05 hit-point chunk (at most
    /// <see cref="MaxFires"/>), a smoke column stands over the village, villagers run indoors (Townsfolk); the wait key
    /// (') shows the native wait menu, which skips time; walking <see cref="LeaveMetres"/> from the village centre is the
    /// menu's "End Raiding";</item>
    /// <item>AI raids near the player: their looters walk from house to house and the fires follow the hit points;
    /// "Defend the village" on a looter (<see cref="DefendHandler"/>), or striking one, is the native join
    /// (EncounterManager.StartPartyEncounter: the "join_encounter" menu over the world); the fight is in place;</item>
    /// <item>forced supplies and volunteers: native (the same menu); the villagers run indoors.</item>
    /// </list>
    /// Fires go out once out of sight after the raid; burnt ruins and rebuilding stay the wishlist's VillageScars.
    /// </summary>
    public class RaidPresence : MissionLogic
    {
        public static bool Enabled => BattleSettings.Vc2Raids;
        public static RaidPresence Instance => Mission.Current?.GetMissionBehavior<RaidPresence>();

        public const string RaidMenu = "raiding_village";
        public const InputKey WaitKey = InputKey.Apostrophe;   // (') -- no native mission, map or panel hotkey and none of ours uses it; H is the map's ask-where-you-are
        public const float LeaveMetres = 200f, ShowMetres = 600f, DefendMetres = 150f;
        public const int MaxFires = 8, MaxLooters = 12, MaxAiLooters = 8, GroupSize = 3;
        public const string FirePrefab = "outdoor_fire_large", SmokePrefab = "battleground_smoke_far";

        /// <summary>Menus of the hostile actions: the village's people are alarmed while one is up.</summary>
        private static readonly HashSet<string> HostileMenus = new HashSet<string>
        {
            "village_hostile_action", "raid_village_resist", "raid_village_no_resist", "force_supplies_resist", "force_supplies_no_resist",
            "force_volunteers_resist", "force_volunteers_no_resist", "force_supplies_village", "force_volunteers_village", RaidMenu,
        };

        private sealed class Village
        {
            public Settlement Settlement;
            public Vec2 Centre = Vec2.Invalid;
            public List<Vec3> Houses, Spots;
            /// <summary>The houses a man can walk to from the village's gate (looters go to these; all of them burn).</summary>
            public List<Vec3> Reach;
            /// <summary>How far from the centre calls the player's raid off: the village's outer houses and 60 m.</summary>
            public float Leave = LeaveMetres;
            public readonly List<(GameEntity Fire, Vec3 At)> Fires = new List<(GameEntity, Vec3)>();
            public GameEntity Smoke;
            public float AlarmedUntil;
        }

        private sealed class Looter
        {
            public Vec3 Target = Vec3.Invalid;   // the point last ordered
            public float IssuedAt;
            public Agent Agent;
            public int Group;
            public Vec3 House = Vec3.Invalid;    // the house he is at (raid_loot_pose: he faces it)
            public float NextPose, PoseUntil;
        }

        private sealed class AiRaid
        {
            public MapEvent Event;
            public MobileParty Party;
            public Village Village;
            public readonly List<Looter> Looters = new List<Looter>();
            public float LeavingSince = -1f;
            public int Id;
        }

        private readonly Dictionary<Settlement, Village> _villages = new Dictionary<Settlement, Village>();
        private readonly List<Looter> _looters = new List<Looter>();
        private readonly Dictionary<int, (Vec3 House, float Until)> _groups = new Dictionary<int, (Vec3, float)>();
        private readonly Dictionary<MapEvent, AiRaid> _aiRaids = new Dictionary<MapEvent, AiRaid>();
        private readonly Random _rng = new Random();
        private static bool _showWait;
        private MapEvent _playerRaid;
        private int _tenth = -1;
        private float _t, _timer;
        private bool _fireFailed;
        private bool _leaveArmed, _toldLeader;   // the walk-away counts only once the player has been inside the radius
        private Action[] _steps;

        // ---------------------------------------------------------------- what tests read
        public int Raids { get; private set; }
        public int FiresLit { get; private set; }
        public int FiresOut { get; private set; }
        public int LootersSent { get; private set; }
        public int AiLootersSpawned { get; private set; }
        public int AiRaidsShown { get; private set; }
        public int Defends { get; private set; }
        public int CalledOff { get; private set; }
        public int WaitToggles { get; private set; }
        public float Progress { get; private set; }
        public string LastDefend { get; private set; } = "";
        public bool PlayerRaiding => _playerRaid != null;
        public static bool WaitShown => _showWait;

        /// <summary>One of an AI raid's shown looters (a blow on him is the native join, not a crime: Law.Crime).</summary>
        public bool IsAiLooter(Agent a) => a != null && _aiRaids.Values.Any(r => r.Looters.Any(l => l.Agent == a));

        public int Burning(Settlement s) => _villages.TryGetValue(s, out Village v) ? v.Fires.Count : 0;
        public int AiLooters => _aiRaids.Values.Sum(r => r.Looters.Count(l => l.Agent.IsActive()));
        public IEnumerable<Agent> AiLooterAgents => _aiRaids.Values.SelectMany(r => r.Looters).Where(l => l.Agent.IsActive()).Select(l => l.Agent);
        public int PlayerLooters => _looters.Count(l => l.Agent.IsActive());

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // ---------------------------------------------------------------- hooks for the shared seams

        /// <summary>OpenWorldBattles: a village MapEvent whose defenders are all down (the raid's looting, a forced
        /// supply or volunteer levy after the fight) is not a fight: native hands it on (encounter menu, raid wait).</summary>
        public static bool Owns(MapEvent ev) =>
            Enabled && ev != null && !ev.IsFinalized && (ev.IsRaid || ev.IsForcingSupplies || ev.IsForcingVolunteers) &&
            ev.MapEventSettlement != null && ev.MapEventSettlement.IsVillage && ev.DefenderSide.TroopCount == 0;

        /// <summary>SettlementPresence.IsHiddenVisitMenu: the raid's wait menu is unseen (and does not skip time) while the
        /// raid is walked; the wait key shows it.</summary>
        public static bool HidesMenu(MenuContext menu) =>
            Enabled && BattleSettings.RaidPhysical && !_showWait && menu?.GameMenu?.StringId == RaidMenu;

        /// <summary>CampRest: the wait key belongs to the raid while one is walked.</summary>
        public static bool TakesWaitKey => Enabled && Instance?._playerRaid != null;

        /// <summary>Townsfolk: a village whose people keep indoors (raided, being raided, forced, threatened).</summary>
        public static bool Emptied(string settlementId)
        {
            if (!Enabled) return false;
            Settlement s = Settlement.Find(settlementId);
            if (s?.Village == null) return false;
            if (s.Village.VillageState != TaleWorlds.CampaignSystem.Settlements.Village.VillageStates.Normal) return true;
            RaidPresence p = Instance;
            return p != null && p._villages.TryGetValue(s, out Village v) && v.AlarmedUntil > p._t;
        }

        /// <summary>OpenWorldBattles.SpawnPoint: the i-th defender of a raid fight at the village's own spots.</summary>
        public static bool DefenderSpot(MapEvent ev, int i, out Vec2 at)
        {
            at = Vec2.Invalid;
            RaidPresence p = Instance;
            if (!Enabled || p == null || ev?.MapEventSettlement?.IsVillage != true) return false;
            Village v = p.VillageOf(ev.MapEventSettlement);
            if (v.Spots == null || v.Spots.Count == 0) return false;
            Vec3 spot = v.Spots[i % v.Spots.Count];
            float ring = 1.5f * (i / v.Spots.Count);
            float ang = i * 2.39996f;
            at = spot.AsVec2 + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * ring;
            return true;
        }

        /// <summary>The wait key (tests call it): shows or hides the native raid wait, which skips time.</summary>
        public void ShowWait(bool show)
        {
            if (_showWait == show) return;
            _showWait = show;
            WaitToggles++;
            Log.Info($"raids: the raid's wait menu {(show ? "shown -- time skips" : "hidden -- walking time")}");
            Say(show ? "You wait while your men plunder the village." : "You walk among your men.");
        }

        private static readonly MethodInfo SurrenderPossible = typeof(EncounterGameMenuBehavior).GetMethod("ConsiderVillageSurrenderPossibility", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo NoResistRaid = typeof(EncounterGameMenuBehavior).GetMethod("game_menu_village_raid_no_resist_on_consequence", BindingFlags.Instance | BindingFlags.NonPublic);
        public static int Surrendered { get; private set; }

        /// <summary>OpenWorldBattles.StartBattles, before the in-place fight: native's UpdateVillageHostileActionEncounter does this on
        /// the map (it returns at once unless the active state is MapState, which the world is not): a village that would give in to
        /// the player's raid -- ConsiderVillageSurrenderPossibility, native's own test -- is not fought. Its militia leave the event and
        /// the no-resist consequence opens the raid menu, as on the map. Native's private methods, called by reflection; any
        /// difference in them and the village is fought as before.</summary>
        public static bool Surrenders(MapEvent ev)
        {
            if (!Enabled || ev == null || ev.IsFinalized || !ev.IsRaid || ev.PlayerSide != BattleSideEnum.Attacker || ev.MapEventSettlement?.IsVillage != true) return false;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId != "encounter" || Settlement.CurrentSettlement == null || ev.DefenderSide.LeaderParty?.IsSettlement != true || ev.DefenderSide.TroopCount == 0) return false;
            if (SurrenderPossible == null || NoResistRaid == null) return false;
            try
            {
                var behavior = Campaign.Current.GetCampaignBehavior<EncounterGameMenuBehavior>();
                if (behavior == null || !(bool)SurrenderPossible.Invoke(behavior, null)) return false;
                for (int i = ev.DefenderSide.Parties.Count - 1; i >= 0; i--)
                    if (ev.DefenderSide.Parties[i].Party.IsMobile) ev.DefenderSide.Parties[i].Party.MapEventSide = null;
                NoResistRaid.Invoke(behavior, new object[] { new MenuCallbackArgs(menu, null) });
            }
            catch (Exception e)
            {
                Log.Info($"raids: the village's surrender failed: {e.InnerException?.Message ?? e.Message}");
                return false;
            }
            Surrendered++;
            Log.Info($"raids: {ev.MapEventSettlement.Name} gives in without a fight (native's no-resist) -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            return true;
        }

        // ---------------------------------------------------------------- the tick

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            _t += dt;
            if (_playerRaid != null && Input.IsKeyPressed(WaitKey)) ShowWait(!_showWait);
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            long perfStart = Perf.Start();
            try
            {
                // Each step on its own: a throw in one (a village that cannot be read) must not stall the player's raid.
                if (_steps == null) _steps = new Action[] { TickAlarm, TickPlayerRaid, TickAiRaids, TickFires, LootPoses };
                foreach (Action step in _steps)
                {
                    try { step(); }
                    catch (Exception e) { Log.Info($"raids: {step.Method.Name} failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); _timer = 5f; }
                }
            }
            finally
            {
                Perf.Add(GetType().Name, perfStart);
            }
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            // Striking a raider's looter is joining the village's side (the native join, as the prompt).
            if (!Enabled || affectorAgent == null || affectorAgent != Mission.MainAgent || affectedAgent == null) return;
            try
            {
                AiRaid r = _aiRaids.Values.FirstOrDefault(x => x.Looters.Any(l => l.Agent == affectedAgent));
                if (r != null) Defend(affectedAgent, out _);
            }
            catch (Exception e) { Log.Info($"raids: a strike's defence failed: {e.GetType().Name}: {e.Message}"); }
        }

        protected override void OnEndMission()
        {
            foreach (Village v in _villages.Values) Extinguish(v, all: true);
            _showWait = false;
            base.OnEndMission();
        }

        /// <summary>A hostile-action menu up in a village: its people are alarmed (they run indoors) for two minutes.</summary>
        private void TickAlarm()
        {
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Settlement s = Settlement.CurrentSettlement ?? MobileParty.MainParty.MapEvent?.MapEventSettlement;
            if (menu?.GameMenu == null || s?.Village == null || !HostileMenus.Contains(menu.GameMenu.StringId)) return;
            Village v = VillageOf(s);
            if (v.AlarmedUntil < _t) Log.Info($"raids: {s.Name} alarmed ({menu.GameMenu.StringId}) -- its people run indoors");
            v.AlarmedUntil = _t + 120f;
        }

        // ---------------------------------------------------------------- the player's raid

        private void TickPlayerRaid()
        {
            MapEvent ev = MobileParty.MainParty.MapEvent;
            bool raiding = ev != null && ev.IsRaid && ev.PlayerSide == BattleSideEnum.Attacker && ev.MapEventSettlement?.IsVillage == true &&
                           ev.DefenderSide.TroopCount == 0 && !OpenWorldCampaignContext.InPlayerFight;
            // The looting begins with native's raid menu (the encounter's "Plunder the village", or no defenders to
            // beat): after a militia fight the encounter menu is up first, its choice still to make (integration run
            // 2026-10-18: the walk began under it, the choice was never made and its shown menu held the time).
            if (raiding && _playerRaid == null && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != RaidMenu) raiding = false;
            if (!raiding)
            {
                if (_playerRaid != null) EndPlayerRaid();
                return;
            }
            Settlement s = ev.MapEventSettlement;
            Village v = VillageOf(s);
            if (_playerRaid != ev)
            {
                _playerRaid = ev;
                _tenth = -1;
                Raids++;
                v.AlarmedUntil = _t + 120f;
                Log.Info($"raids: the player raids {s.Name} in place (hit points {s.SettlementHitPoints:F2}, hearth {s.Village.Hearth:F0}, " +
                         $"{v.Houses.Count} houses, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"} {(HidesMenu(Campaign.Current.CurrentMenuContext) ? "unseen" : "shown")})");
                Say($"Your men fall on {s.Name}. ['] wait while they plunder it; go {v.Leave:F0} m from it to call the raid off.");
            }
            Progress = MathF.Clamp(1f - s.SettlementHitPoints, 0f, 1f);
            int tenth = (int)(Progress * 10f);
            if (tenth != _tenth)
            {
                _tenth = tenth;
                if (tenth > 0) Say($"Raiding {s.Name}: {tenth * 10}%");
            }
            Agent me = Mission.MainAgent;
            float off = me != null && v.Centre.IsValid ? (me.Position.AsVec2 - v.Centre).Length : 0f;
            if (me != null && off < v.Leave) _leaveArmed = true;   // (the raid may open with the player out beyond it)
            if (_leaveArmed && off > v.Leave)
            {
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == RaidMenu && NativeMenuOption.Available(menu, "raiding_village_end") && NativeMenuOption.Run(menu, "raiding_village_end", out string why))
                {
                    CalledOff++;
                    Say($"You call off the raid on {s.Name}.");
                    Log.Info($"raids: walked {v.Leave:F0} m from {s.Name} -- the raid called off at {Progress:P0}");
                    EndPlayerRaid();
                    return;
                }
                if (!_toldLeader) { _toldLeader = true; Say($"Your army's leader decides when the raid on {s.Name} ends. [{WaitKey}] shows the raid."); }
            }
            SendLooters(v);
            Burn(v, Progress, _looters);
        }

        private void EndPlayerRaid()
        {
            Settlement s = _playerRaid?.MapEventSettlement;
            foreach (Looter l in _looters) Release(l.Agent);
            _looters.Clear();
            _groups.Clear();
            if (_showWait) ShowWait(false);
            Log.Info($"raids: the player's raid on {s?.Name?.ToString() ?? "?"} over -- {Progress:P0}, village {s?.Village?.VillageState}, " +
                     $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, fires {(s != null ? Burning(s) : 0)}");
            _playerRaid = null;
            _leaveArmed = _toldLeader = false;
        }

        /// <summary>The player's men (the column, PartyPresence) loot in groups of <see cref="GroupSize"/>: each group
        /// walks to a house, stays 20-40 s and moves on.</summary>
        private void SendLooters(Village v)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null || v.Reach.Count == 0) return;
            _looters.RemoveAll(l => !l.Agent.IsActive());
            var men = pp.PlayerMen.Where(a => !Party.Scouts.IsScout(a)).ToList();
            int want = Math.Min(MaxLooters, men.Count * 2 / 3);
            foreach (Agent a in men)
            {
                if (_looters.Count >= want) break;
                if (_looters.Any(l => l.Agent == a)) continue;
                _looters.Add(new Looter { Agent = a, Group = _looters.Count / GroupSize });
                LootersSent++;
            }
            Retarget(_looters, v, 1.4f, 0);
        }

        private void Retarget(List<Looter> looters, Village v, float walk, int keyBase)
        {
            for (int i = 0; i < looters.Count; i++)
            {
                Looter l = looters[i];
                if (!l.Agent.IsActive()) continue;
                int key = keyBase + l.Group;
                if (!_groups.TryGetValue(key, out var g) || _t > g.Until)
                {
                    g = (v.Reach[_rng.Next(v.Reach.Count)], _t + 20f + (float)_rng.NextDouble() * 20f);
                    _groups[key] = g;
                }
                Vec3 at = g.House + new Vec3(((i % GroupSize) - 1) * 1.6f, 1.5f, 0f);
                if (l.Target.IsValid && (l.Target - at).LengthSquared < 0.01f && _t - l.IssuedAt < 5f) continue;   // (the same house: no new path)
                l.Target = at;
                l.House = g.House;
                l.IssuedAt = _t;
                Go(l.Agent, at, walk);
            }
        }

        // ---------------------------------------------------------------- AI raids near the player

        private void TickAiRaids()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = me.Position.AsVec2;
            var live = new HashSet<MapEvent>(Campaign.Current.MapEventManager.MapEvents);
            foreach (MapEvent ev in live)
            {
                if (_aiRaids.ContainsKey(ev) || ev.IsFinalized || !ev.IsRaid || ev.IsPlayerMapEvent || ev.MapEventSettlement?.IsVillage != true || ev.DefenderSide.TroopCount > 0) continue;
                Settlement vs = ev.MapEventSettlement;
                Village known = null;
                Vec2 c0 = _villages.TryGetValue(vs, out known) ? known.Centre : CentreOf(vs);
                if (!c0.IsValid || (c0 - here).Length > ShowMetres) continue;   // (VillageOf's path searches only for a village in sight)
                Village v = known ?? VillageOf(vs);
                MobileParty raider = ev.AttackerSide.LeaderParty?.MobileParty;
                if (raider == null) continue;
                var r = new AiRaid { Event = ev, Party = raider, Village = v, Id = AiRaidsShown };
                _aiRaids[ev] = r;
                AiRaidsShown++;
                v.AlarmedUntil = _t + 120f;
                SpawnAiLooters(r);
                Log.Info($"raids: {raider.Name} raiding {v.Settlement.Name} near the player -- {r.Looters.Count} looters shown, hit points {v.Settlement.SettlementHitPoints:F2}");
            }
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            foreach (AiRaid r in _aiRaids.Values.ToList())
            {
                r.Looters.RemoveAll(l => !l.Agent.IsActive());
                MapEvent ev = r.Event;
                bool alive = live.Contains(ev) && !ev.IsFinalized;
                if (alive && ev.IsPlayerMapEvent && !(ev.PlayerSide == BattleSideEnum.Attacker && ev.DefenderSide.TroopCount == 0))   // (joined as a raider: they loot on)
                {
                    // The player joined (Defend): the fight takes the looters where they stand.
                    if (!OpenWorldCampaignContext.InPlayerFight) continue;
                    var agents = r.Looters.Select(l => l.Agent).Where(a => a.IsActive()).ToList();
                    foreach (Agent a in agents) Release(a);   // (as PartyPresence.TakeMen: no walk cap, no house target in a fight)
                    bool taken = battles != null && agents.Count > 0 && battles.Adopt(r.Party, agents);
                    if (!taken) foreach (Agent a in agents) a.FadeOut(false, true);
                    Log.Info($"raids: {agents.Count} looters of {r.Party.Name} {(taken ? "taken into the fight" : "faded (the fight did not take them)")}");
                    r.Looters.Clear();
                    _aiRaids.Remove(ev);
                    continue;
                }
                bool looting = alive && ev.DefenderSide.TroopCount == 0 && r.Village.Centre.IsValid && (r.Village.Centre - here).Length < ShowMetres * 1.3f;
                if (looting)
                {
                    Retarget(r.Looters, r.Village, 1.2f, 1000 * (1 + r.Id));
                    Burn(r.Village, MathF.Clamp(1f - r.Village.Settlement.SettlementHitPoints, 0f, 1f), r.Looters);
                    continue;
                }
                // Over, out of range, or fighting again: the looters walk off and go once out of sight.
                if (r.LeavingSince < 0f)
                {
                    r.LeavingSince = _t;
                    // (A raid from the sea: back down to the beach below their ship, Naval/SeaRaids; else away from the village.)
                    bool sea = Naval.NavalFlags.RaidBeaches.TryGetValue(ev, out Vec3 beach);
                    foreach (Looter l in r.Looters) Go(l.Agent, sea ? beach : l.Agent.Position + (l.Agent.Position - r.Village.Centre.ToVec3(l.Agent.Position.z)).NormalizedCopy() * 150f, -1f);
                }
                Party.PartyPresence pp = Party.PartyPresence.Instance;
                foreach (Looter l in r.Looters)
                {
                    if (pp == null || pp.Hidden(l.Agent.Position) || _t - r.LeavingSince > 40f) l.Agent.FadeOut(false, true);
                }
                r.Looters.RemoveAll(l => !l.Agent.IsActive());
                if (r.Looters.Count == 0) _aiRaids.Remove(ev);
            }
        }

        private void SpawnAiLooters(AiRaid r)
        {
            Village v = r.Village;
            if (v.Reach.Count == 0) return;
            var troops = new List<CharacterObject>();
            foreach (TroopRosterElement e in r.Party.MemberRoster.GetTroopRoster())
            {
                if (e.Character.IsHero) continue;
                for (int k = 0; k < e.Number - e.WoundedNumber && troops.Count < MaxAiLooters; k++) troops.Add(e.Character);
                if (troops.Count >= MaxAiLooters) break;
            }
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            for (int i = 0; i < troops.Count; i++)
            {
                Vec3 house = v.Reach[_rng.Next(v.Reach.Count)];
                // Out of sight where possible (they were there before the player looked).
                Vec3 at = house;
                for (int k = 0; k < 6; k++)
                {
                    Vec3 h = v.Reach[_rng.Next(v.Reach.Count)];
                    if (pp == null || pp.Hidden(h)) { at = h; break; }
                }
                if (!OnNavmesh(at.AsVec2 + new Vec2(1.5f, 1.5f), out Vec3 pos)) continue;
                CharacterObject c = troops[i];
                Vec2 dir = new Vec2(0f, 1f);
                try
                {
                    var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, r.Party.Party.Banner, default)).InitialPosition(in pos).InitialDirection(in dir)
                        .Controller(AgentControllerType.AI).NoHorses(true);   // no team: a party's walker (PartyPresence.Spawn)
                    IFaction fac = r.Party.MapFaction;
                    if (fac != null) data.ClothingColor1(fac.Color).ClothingColor2(fac.Color2);
                    global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, r.Party.Party);   // troop_livery (R-102)
                    Agent a = Mission.SpawnAgent(data);
                    a.SetAutomaticTargetSelection(false);
                    a.SetWatchState(Agent.WatchState.Patrolling);
                    r.Looters.Add(new Looter { Agent = a, Group = i / GroupSize });
                    AiLootersSpawned++;
                }
                catch (Exception e)
                {
                    Log.Info($"raids: a looter of {r.Party.Name} not spawned: {e.GetType().Name}: {e.Message}");
                    break;
                }
            }
        }

        /// <summary>OpenWorldBattles.AdoptPresent: a raider party's looters go into its battle where they stand (no walk cap, no house).</summary>
        public static List<Agent> TakeMen(MobileParty party)
        {
            var men = new List<Agent>();
            RaidPresence p = Instance;
            if (p == null || party == null) return men;
            foreach (AiRaid r in p._aiRaids.Values)
            {
                if (r.Party != party) continue;
                foreach (Looter l in r.Looters) if (l.Agent.IsActive()) { Release(l.Agent); men.Add(l.Agent); }
                r.Looters.Clear();
            }
            return men;
        }

        /// <summary>DefendHandler and striking a looter: the native join of the raid on the village's side (the
        /// "join_encounter" menu over the world; "Help the defenders" starts the in-place fight).</summary>
        public bool Defend(Agent looter, out string why)
        {
            why = null;
            AiRaid r = _aiRaids.Values.FirstOrDefault(x => x.Looters.Any(l => l.Agent == looter));
            if (r == null) { why = "not a raider"; return false; }
            if (!CanDefend(r, out why)) return false;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, r.Party.Party);
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"raids: defending {r.Village.Settlement.Name} failed: {e}");
                return false;
            }
            Defends++;
            LastDefend = $"{r.Village.Settlement.Name} against {r.Party.Name}: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, " +
                         $"encounter {(PlayerEncounter.Current != null ? "open" : "none")}";
            Log.Info($"raids: the player comes to defend {LastDefend}");
            return true;
        }

        /// <summary>Whether the player may come to this village's defence now: at war with the raiders, near the village,
        /// nothing else going on.</summary>
        public bool CanDefend(Agent looter, out string why)
        {
            AiRaid r = _aiRaids.Values.FirstOrDefault(x => x.Looters.Any(l => l.Agent == looter));
            why = r == null ? "not a raider" : null;
            return r != null && CanDefend(r, out why);
        }

        private bool CanDefend(AiRaid r, out string why)
        {
            why = null;
            MobileParty me = MobileParty.MainParty;
            if (r.Event.IsFinalized || r.Event.IsPlayerMapEvent) why = "the raid is over";
            else if (r.Party.MapFaction == null || me.MapFaction == null || !r.Party.MapFaction.IsAtWarWith(me.MapFaction)) why = $"you are not at war with {r.Party.Name}";
            else if (me.MapEvent != null || PlayerEncounter.Current != null || OpenWorldCampaignContext.InPlayerFight) why = "not now";
            else if (me.IsCurrentlyAtSea) why = "land first";
            else if (me.Army != null && me.Army.LeaderParty != me) why = "your army's leader decides";
            else if (Mission.MainAgent == null || !r.Village.Centre.IsValid || (Mission.MainAgent.Position.AsVec2 - r.Village.Centre).Length > DefendMetres + 100f) why = "too far from the village";
            return why == null;
        }

        // ---------------------------------------------------------------- fires

        /// <summary>One more house burns for every native 0.05 hit-point chunk the raid has taken (RaidEventComponent's
        /// chunk), the nearest unburnt one to a looter; a smoke column stands over the village while it burns.</summary>
        private void Burn(Village v, float progress, List<Looter> who)
        {
            if (v.Houses.Count == 0 || _fireFailed) return;
            int want = Math.Min(Math.Min(MaxFires, v.Houses.Count), (int)(progress / 0.05f));
            while (v.Fires.Count < want)
            {
                Vec3 near = who.FirstOrDefault(l => l.Agent.IsActive())?.Agent.Position ?? v.Centre.ToVec3(v.Houses[0].z);
                Vec3? next = null;
                float best = float.MaxValue;
                foreach (Vec3 h in v.Houses)
                {
                    if (v.Fires.Any(f => (f.At - h).LengthSquared < 4f)) continue;
                    float d = (h - near).LengthSquared;
                    if (d < best) { best = d; next = h; }
                }
                if (next == null) break;
                GameEntity fire = Place(FirePrefab, next.Value);
                if (fire == null) { _fireFailed = true; break; }
                v.Fires.Add((fire, next.Value));
                FiresLit++;
            }
            if (v.Smoke == null && v.Fires.Count > 0) v.Smoke = Place(SmokePrefab, v.Centre.ToVec3(v.Houses[0].z));
        }

        /// <summary>After the raid (the village no longer being raided): each fire goes out once out of sight.</summary>
        /// <summary>Looting (raid_loot_pose): a looter at his house's doorstep, standing, bends to the ground for the loot -- native's pick-up clips
        /// (act_pick_up_from_ground, the left and right side ones, the pick-up-down) -- for two and a half seconds every five to ten, facing the house.</summary>
        private void LootPoses()
        {
            if (!BattleSettings.RaidLootPose) return;
            foreach (Looter l in _looters.Concat(_aiRaids.Values.SelectMany(r => r.Looters)).ToList())
            {
                Agent a = l.Agent;
                if (a == null || !a.IsActive() || !l.Target.IsValid) continue;
                if (l.PoseUntil > 0f)
                {
                    if (_t < l.PoseUntil) continue;
                    a.SetActionChannel(0, ActionIndexCache.act_none, true);
                    l.PoseUntil = 0f;
                    l.NextPose = _t + 5f + (float)_rng.NextDouble() * 5f;
                    continue;
                }
                if (l.NextPose <= 0f) { l.NextPose = _t + 2f + (float)_rng.NextDouble() * 4f; continue; }
                if (_t < l.NextPose) continue;
                if ((a.Position.AsVec2 - l.Target.AsVec2).Length > 2.5f || a.MovementVelocity.LengthSquared > 0.4f) { l.NextPose = _t + 2f; continue; }
                if (l.House.IsValid)
                {
                    Vec3 look = l.House - a.Position;
                    look.z = 0f;
                    if (look.LengthSquared > 0.05f) a.LookDirection = look.NormalizedCopy();
                }
                Alive.TownLife.Pose(a, "act_pick_up_from_ground", "act_pick_up_from_left_side", "act_pick_up_from_right_side", "act_pickup_down_begin");
                l.PoseUntil = _t + 2.5f;
                Poses++;
            }
        }

        public int Poses { get; private set; }

        private void TickFires()
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            foreach (Village v in _villages.Values)
            {
                if (v.Fires.Count == 0 && v.Smoke == null) continue;
                bool raided = v.Settlement.Village?.VillageState == TaleWorlds.CampaignSystem.Settlements.Village.VillageStates.BeingRaided;
                float dist = Mission.MainAgent != null ? (Mission.MainAgent.Position.AsVec2 - v.Centre).Length : 0f;
                if (raided && dist < ShowMetres * 1.3f) continue;   // (out there VillageScars' smoke stands for it; Burn relights when it is shown again)
                Extinguish(v, all: pp == null || Mission.MainAgent == null || dist > ShowMetres);
            }
        }

        private void Extinguish(Village v, bool all)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            for (int i = v.Fires.Count - 1; i >= 0; i--)
            {
                if (!all && pp != null && !pp.Hidden(v.Fires[i].At)) continue;
                try { v.Fires[i].Fire.Remove(0); } catch (Exception) { }
                v.Fires.RemoveAt(i);
                FiresOut++;
            }
            if (v.Smoke != null && v.Fires.Count == 0)
            {
                try { v.Smoke.Remove(0); } catch (Exception) { }
                v.Smoke = null;
            }
        }

        private GameEntity Place(string prefab, Vec3 at)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = new Vec3(at.x, at.y, Math.Max(at.z, Mission.Scene.GetTerrainHeight(at.AsVec2, true)));
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                if (e == null) Log.Info($"raids: prefab {prefab} not found -- no fires");
                return e;
            }
            catch (Exception e)
            {
                Log.Info($"raids: prefab {prefab} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        // ---------------------------------------------------------------- helpers

        private static Vec2 CentreOf(Settlement s) =>
            SettlementPresence.Instance != null && SettlementPresence.Instance.GateOf(s, out Vec2 c, out _) ? c : LivingWorld.MapToScene(s.Position.ToVec2());

        private Village VillageOf(Settlement s)
        {
            if (_villages.TryGetValue(s, out Village v)) return v;
            v = new Village { Settlement = s };
            v.Centre = CentreOf(s);
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            v.Houses = loader?.PropPositions(s.StringId, IsHouse) ?? new List<Vec3>();
            v.Spots = loader?.PropPositions(s.StringId, n => n.StartsWith("sp_npc_") || n == "sp_notables_parent") ?? new List<Vec3>();
            // Only what a man can walk to from the gate (a planned path, not a navmesh face alone): at Forin the fighters
            // stood on faces nobody could reach -- 75 against 75 with no blow, a defence with none (integration runs
            // 2026-10-18/19). The spots kept are the reachable points themselves; with none, the battle's own placement.
            int spots0 = v.Spots.Count;
            Vec2 gate = Vec2.Invalid;
            if (SettlementPresence.Instance != null && SettlementPresence.Instance.GateOf(s, out _, out Vec2 g0)) gate = g0;
            if (gate.IsValid && OnNavmesh(gate, out Vec3 gp))
            {
                var from = new WorldPosition(Mission.Scene, gp);
                List<Vec3> Walkable(List<Vec3> xs) => xs.Select(x => OnNavmesh(x.AsVec2, out Vec3 q) && Reachable(ref from, q) ? q : Vec3.Invalid)
                                                      .Where(q => q.IsValid).ToList();
                v.Spots = Walkable(v.Spots);
                v.Reach = Walkable(v.Houses);
            }
            else v.Reach = v.Houses.ToList();
            if (v.Houses.Count > 0 && v.Centre.IsValid) v.Leave = Math.Max(LeaveMetres, v.Houses.Max(h => (h.AsVec2 - v.Centre).Length) + 60f);
            _villages[s] = v;
            Log.Info($"raids: {s.Name}: {v.Houses.Count} houses to loot and burn ({v.Reach.Count} reachable), {v.Spots.Count} of {spots0} spots for its defenders reachable");
            return v;
        }

        /// <summary>Buildings by prefab name (a stand-in until the builder's burn kit marks them).</summary>
        internal static bool IsHouse(string prefab) =>
            !prefab.StartsWith("sp_") && !prefab.Contains("fence") && !prefab.Contains("basement") &&
            (prefab.Contains("house") || prefab.StartsWith("hut_") || prefab.Contains("barn") || prefab.Contains("shed") || prefab.Contains("storage"));

        private void Go(Agent a, Vec3 to, float speed)
        {
            if (!OnNavmesh(to.AsVec2, out Vec3 pos)) return;
            a.SetMaximumSpeedLimit(speed, false);
            var wp = new WorldPosition(Mission.Scene, pos);
            a.SetScriptedPosition(ref wp, false);
        }

        private static void Release(Agent a)
        {
            if (a == null || !a.IsActive()) return;
            a.DisableScriptedMovement();
            a.SetMaximumSpeedLimit(-1f, false);
        }

        private bool Reachable(ref WorldPosition from, Vec3 to)
        {
            var wp = new WorldPosition(Mission.Scene, to);
            return Mission.Scene.GetPathDistanceBetweenPositions(ref from, ref wp, 0.3f, out float d) && d < 3000f;
        }

        private bool OnNavmesh(Vec2 p, out Vec3 pos)
        {
            foreach (float r in new[] { 0f, 3f, 6f, 10f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    Vec2 q = p + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.3f);
                    Mission.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid())
                    {
                        pos = g;
                        return true;
                    }
                }
            }
            pos = Vec3.Zero;
            return false;
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
