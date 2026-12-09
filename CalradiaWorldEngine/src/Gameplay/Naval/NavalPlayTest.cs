using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NavalDLC.Missions;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// "livingnew town_EN1 1 12 navalplay": the Phase 3 steps in one unattended run.
    /// 1. Steering view: the DLC's ship control view is on the screen (built with it, GameplayHost.CampaignWorldViews).
    /// 2. Port: the main party gets a ship if it has none, anchored at the nearest port; the hero walks to the port
    ///    (teleported to its gate); the port shows moored visual ships, the player's among them.
    /// 3. Boarding: the player's moored ship is boarded with the party (NavalBoarding): live ship, hero at the helm, deck
    ///    crew from the roster at the oars, the party at sea. Then 25 s of sailing out (sails and oars, from code).
    /// 4. Parties at sea: NavalPartyMirror shows them as ships. If none is near, the nearest is brought 500 m ahead.
    /// naval_play_result.txt; screenshots naval_port, naval_boarded_party, naval_sailing_out, naval_mirror.
    /// </summary>
    public class NavalPlayTest : MissionLogic
    {
        private readonly List<string> _results = new List<string>();
        public IReadOnlyList<string> Results => _results;
        public bool Done => _step >= 5;
        public bool Boarded => _ship != null;
        public float SailedMetres => _ship != null ? (_ship.GlobalFrame.origin - _startAt).AsVec2.Length : 0f;
        private float _t, _nextLog;
        private bool _aiOrdered, _sailSet;
        private float _aiOrderNext, _boardedAt = -1f, _nextDiag;
        private bool _seaChecked, _rudderFlipped, _shoveSaid;
        private float _shoveMax;
        private Vec2 _seaTarget;
        private string _seaWhere = "";
        private float _rudderSign = 1f, _rudderCheckAt, _rudderLastErr, _rudderLastRudder;
        private int _step, _failures;

        /// <summary>Test only: while set, the DLC's steering view does not write the player's keys into the player ship's input
        /// (MissionShipControlView.HandleShipControls skipped), so the test's own "forward, full sail" reaches the ship as a
        /// player's W key would. Without it a ship whose helm the hero holds lies still in an unattended run (11-10 boardon3 /
        /// boardon6: 9-10 m).</summary>
        public static bool Driving;
        private static bool _drivePatched;
        private static bool SkipSteeringKeys() => !Driving;

        private void PatchDrive()
        {
            if (_drivePatched) return;
            _drivePatched = true;
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(NavalDLC.View.MissionViews.MissionShipControlView), "HandleShipControls");
                new HarmonyLib.Harmony("cwe.navalplay.drive").Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(NavalPlayTest), nameof(SkipSteeringKeys)));
                Record("  the test drives: the steering view's key input is skipped while the test sails");
            }
            catch (Exception e) { Record($"  the test drive patch failed: {e.GetType().Name}: {e.Message}"); }
        }

        protected override void OnEndMission() => Driving = false;
        private Settlement _port;
        private MissionShip _ship;
        private MobileParty _brought;
        private Vec3 _startAt;
        private readonly HashSet<string> _shots = new HashSet<string>();

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Tick();
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Record($"t={_t:F1} step {_step} FAILED: {e}");
            }
        }

        private void Tick()
        {
            Agent me = Mission.MainAgent;
            if (_step == 0 && _t > 6f && me != null)
            {
                _step = 1;
                NavalWorldLogic.EnsureTeamData(Mission.GetMissionBehavior<NavalDLC.Missions.MissionLogics.NavalAgentsLogic>());
                var view = Mission.MissionBehaviors.OfType<NavalDLC.View.MissionViews.MissionShipControlView>().FirstOrDefault();
                Record($"steering view: {(view != null ? view.GetType().Name + " on the mission screen" : "MISSING")}");
                _port = Settlement.All.Where(s => s.HasPort)
                    .OrderBy(s => (LivingWorld.MapToScene(s.PortPosition.ToVec2()) - me.Position.AsVec2).LengthSquared).First();
                if (MobileParty.MainParty.Ships.Count == 0)
                {
                    ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship");
                    ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(hull));
                }
                // A new campaign's party is the hero alone: 20 recruits, so there is a crew to take aboard.
                if (MobileParty.MainParty.MemberRoster.TotalRegulars < 10)
                    MobileParty.MainParty.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 20);
                MobileParty.MainParty.Anchor.Settlement = _port;
                Vec2 gate = LivingWorld.MapToScene(_port.GatePosition.ToVec2());
                Vec2 portAt = LivingWorld.MapToScene(_port.PortPosition.ToVec2());
                me.TeleportToPosition(new Vec3(gate.x, gate.y, Mission.Scene.GetTerrainHeight(gate, true) + 0.5f));
                NavalPortStreamer.Instance?.Refresh(_port);
                Record($"port: {_port.Name}, port {(portAt - gate).Length:F0} m from its gate; the party has {MobileParty.MainParty.Ships.Count} ship(s), " +
                       $"anchored there {MobileParty.MainParty.Anchor.IsAtSettlement(_port)}; troops {MobileParty.MainParty.MemberRoster.TotalManCount}");
            }
            else if (_step == 1 && _t > 12f)
            {
                _step = 2;
                var moored = NavalPortStreamer.Instance?.All.Where(m => m.Port == _port).ToList() ?? new List<NavalPortStreamer.Moored>();
                foreach (var m in moored)
                {
                    float water = Mission.Scene.GetWaterLevelAtPosition(m.Frame.origin.AsVec2, true, false);
                    Record($"  moored: {m.Ship.Name} ({m.Ship.ShipHull.StringId}){(m.PlayerFleet ? " [your fleet]" : " [shipyard]")} at " +
                           $"({m.Frame.origin.x:F0},{m.Frame.origin.y:F0}) z {m.Entity?.GlobalPosition.z:F2}, water {water:F2}, {(m.Frame.origin.AsVec2 - me.Position.AsVec2).Length:F0} m from the hero");
                }
                Record($"port check: {moored.Count} moored ships shown at {_port.Name} ({moored.Count(m => m.PlayerFleet)} of yours); ports shown in all {NavalPortStreamer.Instance?.Shown}");
                Shot("naval_port");
            }
            else if (_step == 2 && _t > 16f)
            {
                _step = 3;
                var mine = NavalPortStreamer.Instance?.All.FirstOrDefault(m => m.Port == _port && m.PlayerFleet);
                if (mine == null) { Record("boarding: NO moored ship of yours to board"); _step = 5; return; }
                int column = Party.PartyPresence.Instance?.PlayerShown ?? 0;
                PatchDrive();
                Driving = true;
                _ship = NavalBoarding.Board(mine, out string report);
                _startAt = _ship.GlobalFrame.origin;
                _boardedAt = _t;
                _nextDiag = _t;
                if (NavalBoarding.LastClear.Length > 0) Record($"  clearance: {NavalBoarding.LastClear}");
                // The spawn spot (11-11, the user: "starting the ships too close to the dock so they're actually inside the pier"):
                // the hull's footprint where she was spawned, against every body and the ground.
                if (NavalBoarding.LastClearHits > 0)
                    Record($"FAIL the spawn spot: the live ship starts inside something -- {NavalBoarding.LastClearHits} of {NavalBoarding.LastClearSamples} footprint samples met a body or ground");
                else if (NavalBoarding.LastClearHits == 0)
                    Record($"ok   the spawn spot: the hull's footprint is clear ({NavalBoarding.LastClearSamples} samples)");
                _nextLog = _t + 1f;   // (the first aboard check a second after boarding, not in the boarding's own tick)
                var view = Mission.MissionBehaviors.OfType<NavalDLC.View.MissionViews.MissionShipControlView>().FirstOrDefault();
                Record($"boarding: {report}; your column walking before: {column}; steering view has the helm: {view?.ControllerMachine != null}");
            }
            else if (_step == 3 && _t > 45f)
            {
                _step = 4;
                Record($"sailed out: {(_ship.GlobalFrame.origin - _startAt).AsVec2.Length:F0} m in ~29 s; party at sea {MobileParty.MainParty.IsCurrentlyAtSea}, " +
                       $"map {MobileParty.MainParty.Position.ToVec2()}; column walking now {Party.PartyPresence.Instance?.PlayerShown ?? 0}");
                Shot("naval_sailing_out");
                BringPartyIfNone();
            }
            else if (_step == 4 && _t > 90f)
            {
                _step = 5;
                var mirror = NavalPartyMirror.Instance;
                Record($"mirror check: {mirror?.Live} parties at sea shown as ships (spawned {mirror?.Spawned}, removed {mirror?.Removed}, caught up {mirror?.CaughtUp})");
                foreach (string r in mirror?.Report() ?? Enumerable.Empty<string>()) Record("    " + r);
                Driving = false;
                Record("NAVAL PLAY DONE");
            }
            if (_step == 3 && _ship != null)
            {
                if (!_seaChecked)
                {
                    // Where to sail: the nearest deep water 60 m+ out, then 200 m on seaward (else 300 m along her heading).
                    _seaChecked = true;
                    _seaTarget = _startAt.AsVec2 + _ship.GlobalFrame.rotation.f.AsVec2.Normalized() * 300f;
                    _seaWhere = "300 m along her heading";
                    if (NavalSpikeTest.FindSea(Mission.Scene, _startAt.AsVec2, out Vec2 sea, out Vec2 seaward, 1500f))
                    {
                        _seaTarget = sea + seaward * 200f;
                        _seaWhere = $"open sea ({(_seaTarget - _startAt.AsVec2).Length:F0} m out)";
                    }
                    Record($"  the test sails for {_seaWhere} ({_seaTarget.x:F0},{_seaTarget.y:F0})");
                }
                if (_ship.IsPlayerControlled)
                {
                    // Steered for the open sea (11-11: straight along the berth's heading a player-held ship stopped at 33 m
                    // in n1): rudder from the heading error; the rudder's sign is checked every 3 s and flipped once if the
                    // error grows while she is turned (the view's own sign: D = +1).
                    Vec2 fwd = _ship.GlobalFrame.rotation.f.AsVec2.Normalized();
                    Vec2 to = (_seaTarget - _ship.GlobalFrame.origin.AsVec2).Normalized();
                    float errDeg = MathF.Atan2(fwd.x * to.y - fwd.y * to.x, fwd.x * to.x + fwd.y * to.y) * 57.29578f;
                    // Gently (seaton4, 18:47: a hard rudder the wrong way for 25 s held her to 1.3 m/s and 17 m): straight for the
                    // first 6 s to gather way, no rudder within 25 degrees of the course, else half rudder; the sign is checked
                    // only while she makes way (a ship barely moving barely turns).
                    float rudder = _t - _boardedAt < 6f || MathF.Abs(errDeg) < 25f ? 0f : -0.5f * MathF.Sign(errDeg) * _rudderSign;
                    bool underWay = _ship.Physics.LinearVelocity.AsVec2.Length > 0.8f;
                    if (_t >= _rudderCheckAt)
                    {
                        if (_rudderCheckAt > 0f && underWay && !_rudderFlipped && MathF.Abs(_rudderLastRudder) >= 0.3f && MathF.Abs(errDeg) > MathF.Abs(_rudderLastErr) + 2f)
                        {
                            _rudderSign = -_rudderSign;
                            _rudderFlipped = true;
                            Record($"  the rudder's sign flipped (heading error {_rudderLastErr:F0} -> {errDeg:F0} deg while turned)");
                        }
                        _rudderCheckAt = _t + 3f;
                        _rudderLastErr = errDeg;
                        _rudderLastRudder = rudder;
                    }
                    // Forward with the double tap as well (a player's W pressed twice and held): the input processor passes it on
                    // as its own thrust (ShipInputProcessor: rowerThrustDoubleTap). seaton4 / pieron5 rowed on plain forward at
                    // 1.0-1.3 m/s and made 17 m in the 29 s the test measures.
                    var input = new ShipInputRecord(RowerLateralInput.None, RowerLongitudinalInput.Forward, RowerLongitudinalInput.Forward, rudder, SailInput.Full);
                    _ship.PlayerController.SetInput(in input);
                    // With the hero at the helm the DLC's steering view sets this ship's input from the player's keys every
                    // frame (none in a test), over the line above (11-10 boardon3: 9 m, then still). The view keeps its sail
                    // setting as a player's sail key does: full sail through the view, so the ship sails as a player's would.
                    if (!_sailSet)
                    {
                        var steer = Mission.MissionBehaviors.OfType<NavalDLC.View.MissionViews.MissionShipControlView>().FirstOrDefault();
                        if (steer != null)
                        {
                            steer.SetSailInput(SailInput.Full);
                            _sailSet = true;
                            Record("  the steering view: sail set to full (as the player's sail key)");
                        }
                    }
                }
                else if (_ship.ShipOrder != null && (!_aiOrdered || (_t > _aiOrderNext && _ship.Physics.LinearVelocity.Length < 0.5f)))
                {
                    // An AI-held ship gets under way too (11-10: the boarding check needs a ship that moves; in two of six
                    // runs the controller stayed AI and the ship never left the berth): 300 m on along its heading. Given
                    // again every 5 s while she lies still (boardon4: the helm went back to the AI at t=22 and the first order
                    // was gone).
                    _aiOrdered = true;
                    _aiOrderNext = _t + 5f;
                    // Open sea, not the berth's heading (clearon1, 21:39: 300 m along the berth's heading, the AI rowed 13 m
                    // and stopped -- that point may lie on land).
                    Vec2 ahead = _seaTarget;
                    _ship.ShipOrder.SetShipMovementOrder(in ahead);
                    Record($"  the ship is AI-held: a movement order to {_seaWhere} ({ahead.x:F0},{ahead.y:F0})");
                }
                if (_t > 20f && _t < 21f) { Shot("naval_boarded_party"); Record($"  at the screenshot (on deck): {NavalWorldLogic.CameraLine()}"); }
            }
            // The first 30 s after boarding, every second: the hull (speed, heel), the hero (height over the water, the deck test,
            // at the helm, in the water) and who holds the ship.
            if (_ship != null && _boardedAt >= 0f && _t - _boardedAt <= 30f && _t >= _nextDiag)
            {
                _nextDiag = _t + 1f;
                Vec3 v = _ship.Physics.LinearVelocity;
                // A shove at spawn: speed in the first 3 s with no oar manned (11-10: 2-4.7 m/s, then a heel of up to 74 degrees).
                // (horizontal: seaton4's 2.8 m/s was the hull settling on the water, 0.3 m/s across it)
                if (_t - _boardedAt <= 3.5f && _ship.ShipOarMachines.Count(o => o.PilotAgent != null) == 0) _shoveMax = Math.Max(_shoveMax, v.AsVec2.Length);
                if (!_shoveSaid && _t - _boardedAt > 3.5f)
                {
                    _shoveSaid = true;
                    Record(_shoveMax > 1.5f ? $"FAIL shoved at spawn: {_shoveMax:F1} m/s in the first 3 s with no oar manned"
                                            : $"ok   no shove at spawn ({_shoveMax:F1} m/s at most in the first 3 s with no oar manned)");
                }
                MatrixFrame sf = _ship.GlobalFrame;
                float roll = MathF.Asin(MathF.Clamp(sf.rotation.s.z, -1f, 1f)) * 57.29578f;
                float pitch = MathF.Asin(MathF.Clamp(sf.rotation.f.z, -1f, 1f)) * 57.29578f;
                string hero = me == null ? "no hero" :
                    $"hero {me.Position.z - WorldWater.SurfaceAt(Mission.Scene, me.Position.AsVec2):+0.00;-0.00} m over the water, deck test {_ship.GetIsAgentOnShip(me)}, " +
                    $"at the helm {NavalBoarding.AtHelm(_ship, me)}, in water {me.IsInWater()}, {(me.Position - sf.origin).AsVec2.Length:F1} m from the hull's centre";
                Record($"  s={_t - _boardedAt:F0} ship {v.AsVec2.Length:F1} m/s ({v.x:F1},{v.y:F1}), heel {roll:F0} pitch {pitch:F0}, sailed {SailedMetres:F0} m; {hero}; " +
                       $"ctrl {_ship.Controller?.ControllerType}, formation AI {_ship.Formation?.IsAIControlled}");
            }
            if ((_step == 3 || _step == 4) && _ship != null && _t > _nextLog)
            {
                _nextLog = _t + 5f;
                int rowing = _ship.ShipOarMachines.Count(o => o.PilotAgent != null);
                Record($"  waterline: {NavalWorldLogic.Waterline(_ship)}");
                StandingPoint helmPoint = _ship.ShipControllerMachine?.PilotStandingPoint;
                string helmAt = me != null && helmPoint != null
                    ? $"{(me.Position - helmPoint.GameEntity.GlobalPosition).AsVec2.Length:F1} m from the helm, using it {me.CurrentlyUsedGameObject == helmPoint}"
                    : "helm -";
                Record($"t={_t:F0} ship {_ship.Physics.LinearVelocity.Length:F1} m/s, {rowing} oars manned, ctrl {_ship.Controller?.ControllerType}, " +
                       $"hero on board {_ship.GetIsAgentOnShip(me) || NavalBoarding.AtHelm(_ship, me)} (deck test {_ship.GetIsAgentOnShip(me)}), {helmAt}, sailed {SailedMetres:F0} m; mirrored ships {NavalPartyMirror.Instance?.Live}");
            }
            if (_step == 4 && _t > 70f && _t < 71f) Shot("naval_mirror");
        }

        /// <summary>No party at sea within reach: the nearest one at sea is moved (on the campaign map) 500 m ahead of
        /// the player's ship, where the water is deep, so the mirror has something to show.</summary>
        private void BringPartyIfNone()
        {
            Vec2 at = _ship.GlobalFrame.origin.AsVec2;
            var near = MobileParty.All.Where(p => p.IsActive && p != MobileParty.MainParty && p.IsCurrentlyAtSea && p.MapEvent == null && p.Ships.Count > 0)
                .Select(p => (p, d: (LivingWorld.MapToScene(p.Position.ToVec2()) - at).Length)).OrderBy(x => x.d).ToList();
            Record($"parties at sea in the campaign: {near.Count}; within {NavalPartyMirror.LiveRadius:F0} m: {near.Count(x => x.d < NavalPartyMirror.LiveRadius)}");
            if (near.Count == 0 || near[0].d < NavalPartyMirror.LiveRadius) return;
            Vec2 fwd = _ship.GlobalFrame.rotation.f.AsVec2.Normalized();
            Vec2 p0 = at + fwd * 500f;
            if (!NavalSpikeTest.FindSea(Mission.Scene, p0, out Vec2 sea, out _, 800f)) { Record("  no deep water ahead to bring a party to"); return; }
            _brought = near[0].p;
            _brought.Position = new CampaignVec2(LivingWorld.SceneToMap(sea), false);
            Record($"  brought {_brought.Name} ({_brought.Ships.Count} ships) from {near[0].d:F0} m to ({sea.x:F0},{sea.y:F0}), {(sea - at).Length:F0} m from the player's ship");
        }

        private void Shot(string tag)
        {
            if (!_shots.Add(tag)) return;
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, tag + ".png"));
            }
            catch (Exception)
            {
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("naval play: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "naval_play_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
