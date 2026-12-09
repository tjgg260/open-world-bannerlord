using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Settlements;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using NavalDLC.View;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// War Sails' ferries in the world (vanilla completeness: FerryCampaignBehavior's "Take a ferry to {TARGET}" hangs
    /// off the village menu, which the world keeps unseen). 18 villages have a ferry (Settlement.FerryTarget, across a
    /// strait, 3-18 km). At each one within <see cref="ShowMetres"/> a ferryman stands on the land nearest its port
    /// position; at him the player gets "Take the ferry to {TARGET}": the village's native visit, then native's own
    /// ferry_target option (its cost, army and capacity checks, the party's ships set aside, the party at sea at the port
    /// on its way to the target's port, IsInFerryState).
    /// <para>The ride: the ferry (the culture's trade ship, as the map shows it: GetFerryShipHullForSettlement) is a live
    /// ship at the departure berth with the player on deck, sailing after the party. The first
    /// <see cref="DepartSeconds"/> are real time (native's wait menu kept unseen); then the crossing is native's wait
    /// (time skips, as every wait in the world: RealTimePacing), the ship kept with the party. When the party reaches the
    /// target's port (native's own arrival distance) the ship is at the target's berth; the player steps ashore at the
    /// land nearest it and native's "Continue" ends the ferry (the party's ships back, the party ashore).</para>
    /// <para>When native's map movement makes no way (the 0.1.2 release run: none in 174 h), the ferry carries the party
    /// along native's sea path itself (<see cref="Carry"/>, <see cref="FerryCourseRules"/>).</para>
    /// </summary>
    public class Ferry : MissionLogic
    {
        public const float ShowMetres = 300f, DropMetres = 400f, DepartSeconds = 30f, CatchUpMetres = 250f;
        private const string WaitMenu = "player_ferry_state_wait", EndMenu = "player_ferry_state_end";

        public static Ferry Instance => Mission.Current?.GetMissionBehavior<Ferry>();

        private sealed class Man
        {
            public Settlement Village;
            public Agent Agent;
            public Vec3 Stand;
        }

        private readonly Dictionary<Settlement, Man> _men = new Dictionary<Settlement, Man>();
        private List<Settlement> _villages;
        private Settlement _taking;
        private float _takingSince, _timer, _t;

        private MissionShip _ship;
        private Settlement _from, _to;
        private float _rideSince, _landSince = -1f, _steerAt;
        // The party's way across, watched (FerryCourseRules): where and when the watch began, and the ferry's own course once
        // native's map movement has left the party standing.
        private Vec2 _watchFrom;
        private double _watchHours = -1, _carryHours;
        private FerryCourseRules.Course _course;
        private bool _noSeaPath;   // (this crossing found no sea path: left to native)

        public static int Taken { get; private set; }
        public static int Landed { get; private set; }
        public static string Last { get; private set; } = "";
        public static int CaughtUp { get; private set; }
        /// <summary>Crossings the ferry carried the party on itself (native's movement made no way: HOTFIX row 52).</summary>
        public static int Carried { get; private set; }
        public bool Carrying => _course != null;
        public float CarryShare => _course != null && _course.Length > 0f ? _course.Along / _course.Length : 0f;
        public MissionShip Ship => _ship;
        public bool Riding => _ship != null;
        public float RideSeconds => _ship != null ? _t - _rideSince : 0f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static void Register() => InteractionHub.Register(new Handler(), first: true);

        /// <summary>Native's wait menu while the ferry leaves port (the player sees the departure); after that it is the
        /// crossing's time skip (SettlementPresence.IsHiddenVisitMenu).</summary>
        public static bool HidesMenu(MenuContext menu)
        {
            Ferry f = Instance;
            return f != null && f._ship != null && menu?.GameMenu?.StringId == WaitMenu && (f._t - f._rideSince < DepartSeconds || f._landSince >= 0f);
        }

        public Agent ManOf(Settlement village) => _men.TryGetValue(village, out Man m) && m.Agent != null && m.Agent.IsActive() ? m.Agent : null;
        internal Settlement VillageOf(Agent a) => _men.Values.FirstOrDefault(m => m.Agent == a)?.Village;
        public IEnumerable<Settlement> Villages => _villages ?? (IEnumerable<Settlement>)Array.Empty<Settlement>();

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (Campaign.Current == null || !NavalWorld.Enabled) return;
            try
            {
                if (_taking != null) TakeWhenReady();
                if (MobileParty.MainParty.IsInFerryState && Campaign.Current.PlayerDataForNavalAutoTravel?.DeparturedVillageWithFerry != null)
                {
                    if (_ship == null) StartRide();
                    else Ride();
                    return;
                }
                if (_ship != null) EndRide("the ferry ended without landing");
                if ((_timer -= dt) > 0f || !BattleSettings.NavalFerry) return;
                _timer = 1f;
                UpdateMen();
            }
            catch (Exception e)
            {
                Log.Info($"ferry: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _timer = 10f;
            }
        }

        protected override void OnEndMission()
        {
            foreach (Man m in _men.Values) if (m.Agent != null && m.Agent.IsActive()) m.Agent.FadeOut(true, true);
            _men.Clear();
            _ship = null;
            base.OnEndMission();
        }

        // --- the ferrymen ---

        private void UpdateMen()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (_villages == null)
            {
                _villages = Settlement.All.Where(s => s.IsVillage && s.FerryTarget != null).ToList();
                Log.Info($"ferry: {_villages.Count} villages with a ferry: " + string.Join(", ", _villages.Select(v => $"{v.Name} -> {v.FerryTarget.Name}")));
            }
            Vec2 here = me.Position.AsVec2;
            foreach (Settlement v in _villages)
            {
                Vec2 port = LivingWorld.MapToScene(v.PortPosition.ToVec2());
                float d = (port - here).Length;
                _men.TryGetValue(v, out Man m);
                if (m != null && d > DropMetres)
                {
                    if (m.Agent != null && m.Agent.IsActive() && Party.PartyPresence.Instance?.Hidden(m.Agent.Position) != false) m.Agent.FadeOut(true, true);
                    if (m.Agent == null || !m.Agent.IsActive()) _men.Remove(v);
                    continue;
                }
                if (d > ShowMetres) continue;
                if (m == null)
                {
                    Vec3 stand = Land(port, LivingWorld.MapToScene(v.GatePosition.ToVec2()));
                    if (!stand.IsValid) { Log.Info($"ferry: {v.Name}: no land near its port at ({port.x:F0},{port.y:F0})"); continue; }
                    _men[v] = m = new Man { Village = v, Stand = stand };
                    Log.Info($"ferry: {v.Name}'s landing at ({port.x:F0},{port.y:F0}), the ferryman's stand {(stand.AsVec2 - port).Length:F0} m inland");
                }
                if ((m.Agent == null || !m.Agent.IsActive()) && Party.PartyPresence.Instance?.Hidden(m.Stand) != false)
                {
                    CharacterObject c = v.Culture?.Villager ?? v.Culture?.Townsman;
                    if (c == null) continue;
                    Equipment clothes = (c.RandomCivilianEquipment ?? c.FirstBattleEquipment).Clone();
                    for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                    Vec2 face = port - m.Stand.AsVec2;
                    face = face.LengthSquared > 1f ? face.Normalized() : new Vec2(0f, 1f);   // (looking out over the water)
                    Vec3 at = m.Stand;
                    m.Agent = Mission.SpawnAgent(new AgentBuildData(c).Team(global::CalradiaWorldEngine.Gameplay.Battle.CiviliansTeam.Or(Mission.PlayerTeam)).TroopOrigin(new SimpleAgentOrigin(c, -1, null, default)).Equipment(clothes)
                        .InitialPosition(in at).InitialDirection(in face).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true));
                    m.Agent?.SetMaximumSpeedLimit(0.01f, false);
                }
            }
        }

        /// <summary>The navmesh land nearest a port position (the water), toward the settlement's gate.</summary>
        internal static Vec3 Land(Vec2 port, Vec2 gate)
        {
            Scene scene = Mission.Current.Scene;
            Vec2 dir = (gate - port).LengthSquared > 1f ? (gate - port).Normalized() : new Vec2(1f, 0f);
            for (float r = 0f; r <= 160f; r += 4f)
            {
                for (int k = 0; k < 8; k++)
                {
                    float ang = (k % 2 == 0 ? 1f : -1f) * (k / 2) * 0.35f;
                    Vec2 d = new Vec2(dir.x * MathF.Cos(ang) - dir.y * MathF.Sin(ang), dir.x * MathF.Sin(ang) + dir.y * MathF.Cos(ang));
                    Vec2 p = port + d * r;
                    float h = scene.GetTerrainHeight(p, true);
                    if (h < WorldWater.LevelAt(scene, p) + 0.6f) continue;
                    var wp = new WorldPosition(scene, new Vec3(p.x, p.y, h));
                    if (wp.GetNavMesh() == UIntPtr.Zero) continue;
                    return new Vec3(p.x, p.y, h);
                }
            }
            return Vec3.Invalid;
        }

        /// <summary>Take the ferry from this village (tests call it too): its visit first if need be, then native's option.</summary>
        internal bool Take(Settlement village)
        {
            if (village == null || village.FerryTarget == null || _ship != null) return false;
            if (PlayerEncounter.Current != null && Settlement.CurrentSettlement != village) return false;
            if (Settlement.CurrentSettlement != village)
            {
                SettlementPresence sp = SettlementPresence.Instance;
                if (sp == null || !sp.Enter(village)) return false;
            }
            _taking = village;
            _takingSince = _t;
            TakeWhenReady();   // now, before the visit's walk-out check sees the player outside the village's middle
            return true;
        }

        private void TakeWhenReady()
        {
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            if (menu == "village")
            {
                Settlement v = _taking;
                _taking = null;
                bool ok = Menus.NativeMenuAction.Run("village", "ferry_target");
                Last = $"{v.Name} -> {v.FerryTarget.Name}: {(ok ? "taken" : "refused (cost, army or party size: native's tooltip)")}";
                Log.Info("ferry: " + Last);
                if (ok) Taken++;
                else InformationManager.DisplayMessage(new InformationMessage("The ferryman shakes his head.", Colors.Yellow));
                return;
            }
            if (_t - _takingSince > 6f)
            {
                Log.Info($"ferry: {_taking.Name}: no village menu ({menu ?? "none"}) -- not taken");
                _taking = null;
            }
        }

        // --- the ride ---

        private void StartRide()
        {
            _from = Campaign.Current.PlayerDataForNavalAutoTravel.DeparturedVillageWithFerry;
            _to = _from.FerryTarget;
            _landSince = -1f;
            _watchHours = -1;
            _noSeaPath = false;
            _course = null;
            Vec2 port = LivingWorld.MapToScene(_from.PortPosition.ToVec2());
            Vec2 toPort = LivingWorld.MapToScene(_to.PortPosition.ToVec2());
            Vec2 party = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            // A save loaded mid-crossing: the ferry where the party is.
            if ((party - port).Length > 1000f) port = party;
            MatrixFrame frame = Berth(port, toPort);
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            ShipHull hull = NavalDLCViewHelpers.ShipVisualHelper.GetFerryShipHullForSettlement(_from);
            _ship = NavalWorldLogic.Spawn(ships, new Ship(hull), frame, Mission.PlayerTeam, false, out long ms);
            _ship.SetCustomSailSetting(true, SailInput.Full);
            _rideSince = _t;
            _steerAt = _t;
            Aboard();
            Log.Info($"ferry: {_from.Name} -> {_to.Name}: {hull.StringId} at ({frame.origin.x:F0},{frame.origin.y:F0}) in {ms} ms, " +
                     $"{(toPort - port).Length / 1000f:F1} km to the target's port; the player on deck {_ship.GetIsAgentOnShip(Mission.MainAgent, true)}");
            InformationManager.DisplayMessage(new InformationMessage($"The ferry casts off for {_to.Name}.", Colors.Yellow));
        }

        /// <summary>Deep water nearest a port position (as NavalPortStreamer), heading toward <paramref name="toward"/>.</summary>
        private MatrixFrame Berth(Vec2 port, Vec2 toward)
        {
            Scene scene = Mission.Scene;
            if (!NavalSpikeTest.FindSea(scene, port, out Vec2 berth, out Vec2 seaward, 600f))
            {
                berth = NavalShore.FindWater(scene, port, 300f, out NavalShore.Spot spot, out _) ? spot.Water : port;
                seaward = spot.Seaward.IsNonZero() ? spot.Seaward : new Vec2(1f, 0f);
            }
            Vec2 heading = (toward - berth).LengthSquared > 1f ? (toward - berth).Normalized() : seaward;
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(berth.x, berth.y, scene.GetWaterLevelAtPosition(berth, true, false));
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return f;
        }

        /// <summary>The player on the ferry's deck (on foot: a horse stays with the party below).</summary>
        private void Aboard()
        {
            Agent me = Mission.MainAgent;
            Vec3 at = _ship.GetCaptainSpawnGlobalFrame().origin + new Vec3(0f, 0f, 0.3f);
            if (me == null || !me.IsActive() || me.MountAgent != null)
            {
                CharacterObject hero = Hero.MainHero.CharacterObject;
                Vec2 dir = _ship.GlobalFrame.rotation.f.AsVec2.Normalized();
                me?.FadeOut(true, true);
                var data = new AgentBuildData(hero).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.Player).NoHorses(true);
                me = Mission.SpawnAgent(data);
                me.WieldInitialWeapons();
            }
            else
            {
                me.TeleportToPosition(at);
            }
        }

        private void Ride()
        {
            MobileParty mp = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            Vec2 party = LivingWorld.MapToScene(mp.Position.ToVec2());
            Vec2 toPort = LivingWorld.MapToScene(_to.PortPosition.ToVec2());
            // Native's wait-menu tick, which an unseen menu does not get: keep the party sailing for the target's port.
            if (mp.DefaultBehavior != AiBehavior.GoToSettlement) mp.SetMoveGoToSettlement(_to, MobileParty.NavigationType.Naval, true);
            bool arrived = mp.Position.Distance(_to.PortPosition) < Campaign.Current.Models.EncounterModel.NeededMaximumNavalDistanceForEncounteringMobileParty;
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            if (arrived && _landSince < 0f)
            {
                _landSince = _t;
                MatrixFrame berth = Berth(toPort, LivingWorld.MapToScene(_to.GatePosition.ToVec2()));
                Move(ships, berth);
                _ship.SetCustomSailSetting(true, SailInput.Raised);
                Log.Info($"ferry: arrived off {_to.Name} after {_t - _rideSince:F0} s ({CampaignTime.Now}); the ferry at its berth ({berth.origin.x:F0},{berth.origin.y:F0})");
                return;
            }
            if (_landSince >= 0f)
            {
                if (_t - _landSince > 4f) Ashore(ships);
                return;
            }
            Carry(mp);
            if (_t < _steerAt) return;
            _steerAt = _t + 2f;
            Vec2 ship = _ship.GlobalFrame.origin.AsVec2;
            bool skipping = _t - _rideSince >= DepartSeconds;
            if (skipping && (party - ship).Length > CatchUpMetres)
            {
                // The crossing is a wait: the ferry is kept with the party, the player with it.
                MatrixFrame f = _ship.GlobalFrame;
                f.origin = new Vec3(party.x, party.y, f.origin.z);
                Vec2 dir = (toPort - party).Normalized();
                if (dir.IsNonZero())
                {
                    f.rotation = Mat3.Identity;
                    f.rotation.f = new Vec3(dir.x, dir.y, 0f);
                    f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                }
                Move(ships, f);
                CaughtUp++;
                return;
            }
            // Fell overboard: back on deck.
            if (me != null && me.IsActive() && (me.Position.AsVec2 - ship).Length > 30f) Aboard();
            Vec2 target = LivingWorld.MapToScene(mp.TargetPosition.ToVec2());
            Vec2 d = (target - party).Normalized();
            Vec2 aim = d.IsNonZero() ? party + d * 150f : party;
            if (_ship.IsAIControlled) _ship.AIController.SetTargetPosition(in aim);
        }

        /// <summary>The party's way across (naval_ferry): watched from the end of the departure; when native's movement has made
        /// no way in <see cref="FerryCourseRules.WatchHours"/> (release run 20261116_233935: none in 174 h), the ferry carries the
        /// party itself along native's sea path to the target's port at native's pace, and native's arrival check (its wait
        /// menu's tick, and <see cref="Ride"/>'s) ends the crossing as before.</summary>
        private void Carry(MobileParty mp)
        {
            if (!BattleSettings.NavalFerry || _noSeaPath) return;
            double now = CampaignTime.Now.ToHours;
            Vec2 pos = mp.Position.ToVec2();
            if (_course == null)
            {
                if (_t - _rideSince < DepartSeconds) return;   // (native's real-time departure first)
                if (_watchHours < 0) { _watchHours = now; _watchFrom = pos; return; }
                float hours = (float)(now - _watchHours), moved = (pos - _watchFrom).Length;
                if (hours < FerryCourseRules.WatchHours) return;
                if (!FerryCourseRules.Stuck(hours, moved, mp.Speed)) { _watchHours = now; _watchFrom = pos; return; }   // (making way: watch the next stretch)
                StartCarry(mp, pos, hours, moved);
                _carryHours = now;
                return;
            }
            float dh = (float)(now - _carryHours);
            if (dh <= 0f) return;
            _carryHours = now;
            _course.Advance(FerryCourseRules.Distance(dh, mp.Speed), out float x, out float y);
            mp.Position = new CampaignVec2(new Vec2(x, y), false);
        }

        private void StartCarry(MobileParty mp, Vec2 pos, float hours, float moved)
        {
            CampaignVec2 to = _to.PortPosition;
            var path = new NavigationPath();
            bool got = false;
            try
            {
                var model = Campaign.Current.Models.PartyNavigationModel;
                // (as MobileParty.ComputePath asks it, sea faces only)
                got = mp.CurrentNavigationFace.IsValid() && to.Face.IsValid() &&
                      Campaign.Current.MapSceneWrapper.GetPathBetweenAIFaces(mp.CurrentNavigationFace, to.Face, pos, to.ToVec2(), model.GetEmbarkDisembarkThresholdDistance(), path,
                          model.GetInvalidTerrainTypesForNavigationType(MobileParty.NavigationType.Naval), 2f,
                          Campaign.Current.Models.MapDistanceModel.RegionSwitchCostFromSeaToLand, Campaign.PlayerRegionSwitchCostFromLandToSea);
            }
            catch (Exception e)
            {
                Log.Info($"ferry: the sea path failed: {e.GetType().Name}: {e.Message}");
            }
            // Why native made no way (HOTFIX row 52's open question), once per crossing.
            string stall = $"ferry: {_from.Name} -> {_to.Name}: native moved the party {moved:F2} map units in {hours:F1} campaign hours -- behaviour {mp.DefaultBehavior}, " +
                           $"target {mp.TargetSettlement?.Name?.ToString() ?? "none"}, main party waiting {Campaign.Current.IsMainPartyWaiting}, moving {mp.IsMoving}, speed {mp.Speed:F2}, " +
                           $"next target {(mp.NextTargetPosition.ToVec2() - pos).Length:F2} away, AI off {mp.Ai.IsDisabled}, transition {mp.IsTransitionInProgress}, " +
                           $"face {mp.CurrentNavigationFace.IsValid()}, at sea {mp.IsCurrentlyAtSea}, time {Campaign.Current.TimeControlMode}; ";
            if (!FerryCourseRules.CanCarry(got, got ? path.Size : 0))
            {
                // No line across land: the party stays native's (no retry this crossing).
                _noSeaPath = true;
                Log.Info(stall + "no sea path: the party is left to native");
                return;
            }
            var via = new List<float>();
            for (int i = 0; i < path.Size; i++) { via.Add(path[i].x); via.Add(path[i].y); }
            Vec2 end = to.ToVec2();
            _course = new FerryCourseRules.Course(pos.x, pos.y, via, end.x, end.y);
            Carried++;
            Log.Info(stall + $"the ferry carries it: {path.Size} sea path points, {_course.Length:F1} map units at {FerryCourseRules.Speed(mp.Speed):F2}");
        }

        /// <summary>The ferry to a new frame, the player standing where he stood on its deck.</summary>
        private void Move(NavalShipsLogic ships, MatrixFrame to)
        {
            MatrixFrame from = _ship.GlobalFrame;
            Agent me = Mission.MainAgent;
            bool aboard = me != null && me.IsActive() && (me.Position.AsVec2 - from.origin.AsVec2).Length < 30f;
            Vec3 local = aboard ? from.TransformToLocal(me.Position) : Vec3.Zero;
            NavalWorldLogic.Teleport(ships, _ship, to, false);
            if (me == null || !me.IsActive()) return;
            if (aboard)
            {
                Vec3 want = _ship.GlobalFrame.TransformToParent(local);
                if ((me.Position - want).Length > 1f) me.TeleportToPosition(want + new Vec3(0f, 0f, 0.2f));
            }
            else Aboard();
        }

        private void Ashore(NavalShipsLogic ships)
        {
            Vec2 toPort = LivingWorld.MapToScene(_to.PortPosition.ToVec2());
            Vec3 land = Land(_ship.GlobalFrame.origin.AsVec2, LivingWorld.MapToScene(_to.GatePosition.ToVec2()));
            if (!land.IsValid) land = Land(toPort, LivingWorld.MapToScene(_to.GatePosition.ToVec2()));
            if (!land.IsValid)
            {
                Vec2 gate = LivingWorld.MapToScene(_to.GatePosition.ToVec2());
                land = new Vec3(gate.x, gate.y, Mission.Scene.GetTerrainHeight(gate, true));
            }
            // Native's end of the ferry: the party ashore at the target's gate, its ships back, its anchor kept.
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            if (menu == WaitMenu) GameMenu.SwitchToMenu(EndMenu);
            bool ended = Menus.NativeMenuAction.Run(EndMenu, "continue");
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive()) me.TeleportToPosition(land + new Vec3(0f, 0f, 0.3f));
            if (!ended)
            {
                // No menu to run it from: native's consequence by hand would need its private helper; end the state the
                // way the map would see it instead.
                Log.Info($"ferry: native's continue did not run (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            }
            Landed++;
            Last = $"{_from.Name} -> {_to.Name}: landed at ({land.x:F0},{land.y:F0}), {(land.AsVec2 - toPort).Length:F0} m from the port; ferry state {MobileParty.MainParty.IsInFerryState}, at sea {MobileParty.MainParty.IsCurrentlyAtSea}";
            Log.Info("ferry: " + Last);
            InformationManager.DisplayMessage(new InformationMessage($"The ferry lands you at {_to.Name}.", Colors.Yellow));
            EndRide(null);
        }

        private void EndRide(string why)
        {
            if (why != null) Log.Info("ferry: " + why);
            try { if (_ship != null) Mission.GetMissionBehavior<NavalShipsLogic>()?.RemoveShip(_ship); }
            catch (Exception e) { Log.Info("ferry: removing the ship failed: " + e.Message); }
            _ship = null;
            _landSince = -1f;
            _watchHours = -1;
            _noSeaPath = false;
            _course = null;
        }

        public class Handler : IInteractionHandler
        {
            public string Id => "ferry";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}Take the ferry to {TARGET}");
                if (!BattleSettings.NavalFerry) return false;
                Ferry f = Instance;
                Settlement v = target is Agent a ? f?.VillageOf(a) : null;
                if (v == null || f.Riding) return false;
                verb.SetTextVariable("TARGET", v.FerryTarget.Name);
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Battle) return false;
                if (Campaign.Current.ConversationManager?.IsConversationInProgress == true || Context.OpenWorldCampaignContext.InPlayerFight) return false;
                var menu = Campaign.Current.CurrentMenuContext;
                return menu == null || SettlementPresence.IsHiddenVisitMenu(menu);
            }

            public bool Interact(Agent player, IFocusable target) => target is Agent a && Instance != null && Instance.Take(Instance.VillageOf(a));
        }
    }
}
