using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipControl;
using NavalDLC.Missions.ShipInput;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// "livingnew &lt;settlement&gt; 1 12 navalspike": a War Sails ship in the open world, unattended. Finds deep water
    /// near the player, spawns one of the main party's ships there (a new one when the party has none), puts the hero at
    /// the helm and sails it from code for a minute (sails, rudder), then spawns an AI ship (another party's ship) that
    /// follows, then puts a crew aboard to row. Records speed, heading, pitch/roll, water height under the ship, frame
    /// time per phase and memory per ship into naval_spike_result.txt; screenshots in &lt;module&gt;\screens\naval_*.png.
    /// AutoTestLiving ends the run at ~145 s, so every phase fits before that.
    /// </summary>
    public class NavalSpikeTest : MissionLogic
    {
        private readonly List<string> _results = new List<string>();
        private readonly Stopwatch _frame = new Stopwatch();
        private readonly Dictionary<string, List<float>> _frames = new Dictionary<string, List<float>>();
        private string _phase = "start";
        private float _t, _nextLog;
        private int _failures;
        private int _step;
        private NavalShipsLogic _ships;
        private NavalAgentsLogic _agents;
        private MissionShip _mine, _ai;
        private Vec2 _sea, _heading;
        private bool _seaFound;
        private readonly List<float> _waterAtShip = new List<float>();
        private readonly List<float> _rolls = new List<float>();
        private readonly List<float> _pitches = new List<float>();
        private readonly List<float> _speeds = new List<float>();
        private long _memBefore;

        public override void OnMissionTick(float dt)
        {
            if (_frame.IsRunning)
            {
                float ms = (float)_frame.Elapsed.TotalMilliseconds;
                if (!_frames.TryGetValue(_phase, out List<float> list)) _frames[_phase] = list = new List<float>();
                list.Add(ms);
            }
            _frame.Restart();
            _t += dt;
            try
            {
                Tick(dt);
            }
            catch (Exception e)
            {
                // Steps advance before they run, so a failed step (say, the crew) still leaves the later ones and the
                // summary; without a ship there is nothing left to test.
                if (_failures++ < 5) Record($"t={_t:F1} step {_step} FAILED: {e}");
                if (_mine == null) _step = 99;
                if (_failures == 5) Record("  (further failures not recorded)");
            }
        }

        private void Tick(float dt)
        {
            Agent me = Mission.MainAgent;
            if (_step == 0 && _t > 5f && me != null)
            {
                _step = 1;
                Setup(me);
            }
            else if (_step == 1 && _t > 12f)
            {
                _step = 2;
                SpawnMine();
            }
            else if (_step == 2 && _t > 19f)
            {
                _step = 3;
                Board(me);
            }
            else if (_step == 3 && _t > 22f)
            {
                _step = 4;
                _phase = "sailing";
                Record($"t={_t:F0} sailing: {Describe(_mine)}");
            }
            else if (_step == 4 && _t > 82f)
            {
                _step = 5;
                SpawnAi();
            }
            else if (_step == 5 && _t > 100f)
            {
                _step = 6;
                SpawnFleet();
            }
            else if (_step == 6 && _t > 116f)
            {
                _step = 7;
                Crew();
            }
            else if (_step == 7 && _t > 140f)
            {
                _step = 8;
                Summary();
            }
            if (_step >= 4 && _step < 8 && _mine != null) Drive();
            if (_ai != null && _step < 8 && _t > _nextAiOrder)
            {
                _nextAiOrder = _t + 5f;
                // Keep station 80 m off the player's starboard bow.
                MatrixFrame f = _mine.GlobalFrame;
                Vec2 fwd = f.rotation.f.AsVec2.Normalized();
                Vec2 target = f.origin.AsVec2 + fwd * 250f + fwd.RightVec() * 80f;
                if (_ai.IsAIControlled) _ai.AIController.SetTargetPosition(in target);
            }
            if (_mine != null && _step >= 3 && _step < 8)
            {
                Sample();
                if (_t > _nextLog)
                {
                    _nextLog = _t + 2f;
                    Record($"t={_t:F0} [{_phase}] mine: {Describe(_mine)}" + (_ai != null ? $" | ai: {Describe(_ai)}, {(_ai.GlobalFrame.origin - _mine.GlobalFrame.origin).Length:F0} m away" : ""));
                }
            }
            if (_step >= 3 && _t > 24f && _t < 25f) Shot("naval_boarded");
            if (_step >= 4 && _t > 50f && _t < 51f) Shot("naval_sailing");
            if (_step >= 5 && _t > 92f && _t < 93f) Shot("naval_ai_ship");
            if (_step >= 6 && _t > 110f && _t < 111f) Shot("naval_fleet");
            if (_step >= 7 && _t > 134f && _t < 135f) Shot("naval_crew");
        }

        private float _nextAiOrder;

        private void Setup(Agent me)
        {
            _phase = "land";
            _ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            _agents = Mission.GetMissionBehavior<NavalAgentsLogic>();
            // NavalAgentsLogic keeps per-team data built at EarlyStart; the open world's teams come later (OpenWorldBattles.AfterStart).
            _agents.UpdateTeamAgentsData();
            Mission.SetCloseProximityWaveSoundsEnabled(true);
            Scene scene = Mission.Scene;
            Record($"naval spike: scene {Mission.SceneName}, flat water level {scene.GetWaterLevel():F2}, water strength {scene.GetWaterStrength():F2}, " +
                   $"wind {scene.GetGlobalWindVelocity()} (strength vector {scene.GetGlobalWindStrengthVector()}), teams {Mission.Teams.Count}, player at {me.Position}");
            _seaFound = FindSea(Mission.Scene, me.Position.AsVec2, out _sea, out _heading);
            Record(_seaFound
                ? $"  deep water found at ({_sea.x:F0},{_sea.y:F0}), {(_sea - me.Position.AsVec2).Length:F0} m from the player; heading to open sea {_heading}"
                : "  NO deep water within 6 km of the player");
            if (!_seaFound) _step = 99;
            float level = scene.GetWaterLevelAtPosition(_sea, true, false);
            Record($"  water there: renderer level {level:F2}, flat {scene.GetWaterLevel():F2}, terrain {scene.GetTerrainHeight(_sea, true):F1}");
            _memBefore = Mem();
        }

        /// <summary>Deep water (6 m) nearest <paramref name="from"/>, measured against the local water surface (WorldWater:
        /// a river reach's or harbour's plane above the sea, else the sea), so a river port finds its river;
        /// seaLevelOnly: against the sea level alone (the rule before 2026-10-20, kept for the port audit's comparison).</summary>
        internal static bool FindSea(Scene scene, Vec2 from, out Vec2 sea, out Vec2 heading, float maxRadius = 6000f, bool seaLevelOnly = false)
        {
            float level = scene.GetWaterLevel();
            float Water(Vec2 p) => seaLevelOnly ? level : WorldWater.LevelAt(scene, p);
            bool Deep(Vec2 p) => Water(p) - scene.GetTerrainHeight(p, true) > 6f;
            for (float r = 60f; r < maxRadius; r += 30f)
            {
                int n = Math.Max(8, (int)(2f * MathF.PI * r / 30f));
                for (int i = 0; i < n; i++)
                {
                    float a = 2f * MathF.PI * i / n;
                    Vec2 p = from + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                    if (!Deep(p)) continue;
                    bool ok = true;
                    for (int k = 0; k < 8 && ok; k++)
                    {
                        float b = 2f * MathF.PI * k / 8f;
                        ok = Deep(p + new Vec2(MathF.Cos(b), MathF.Sin(b)) * 40f);
                    }
                    if (!ok) continue;
                    sea = p;
                    // The direction with the most water 400 m out: away from the coast.
                    float best = float.MinValue;
                    heading = new Vec2(1f, 0f);
                    for (int k = 0; k < 16; k++)
                    {
                        float b = 2f * MathF.PI * k / 16f;
                        Vec2 d = new Vec2(MathF.Cos(b), MathF.Sin(b));
                        float depth = 0f;
                        for (int s = 1; s <= 4; s++) depth += Math.Min(30f, Water(p + d * (100f * s)) - scene.GetTerrainHeight(p + d * (100f * s), true));
                        if (depth > best) { best = depth; heading = d; }
                    }
                    return true;
                }
            }
            sea = from;
            heading = new Vec2(1f, 0f);
            return false;
        }

        private static ShipHull PickHull()
        {
            List<ShipHull> hulls = MBObjectManager.Instance.GetObjectTypeList<ShipHull>().Where(h => !string.IsNullOrEmpty(h.MissionShipObjectId)).ToList();
            return hulls.FirstOrDefault(h => h.StringId.Contains("nord") && h.Type == ShipHull.ShipType.Medium) ?? hulls.FirstOrDefault(h => h.Type == ShipHull.ShipType.Medium) ?? hulls.FirstOrDefault();
        }

        private void SpawnMine()
        {
            _phase = "spawn";
            Ship ship = MobileParty.MainParty.Ships.FirstOrDefault();
            if (ship == null)
            {
                ShipHull hull = PickHull();
                Record($"  main party has no ship; hulls with a mission ship: {string.Join(", ", MBObjectManager.Instance.GetObjectTypeList<ShipHull>().Where(h => !string.IsNullOrEmpty(h.MissionShipObjectId)).Select(h => $"{h.StringId}({h.Type},{h.TotalCrewCapacity} crew)"))}");
                ship = new Ship(hull);
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, ship);
            }
            Record($"t={_t:F0} spawning the main party's {ship.Name} (hull {ship.ShipHull.StringId}, mission ship {((IShipOrigin)ship).OriginShipId}, crew {ship.TotalCrewCapacity}, hp {ship.HitPoints:F0})");
            long mem0 = Mem();
            MatrixFrame frame = Frame(_sea, _heading);
            _mine = NavalWorldLogic.Spawn(_ships, ship, frame, Mission.PlayerTeam, true, out long spawnMs);
            Record($"  spawned in {spawnMs} ms (deployment finished: {_mine.IsDeployed}) at {_mine.GlobalFrame.origin}, private memory +{(Mem() - mem0) / 1048576.0:F0} MB right after; {Describe(_mine)}; " +
                   $"oars {_mine.ShipOarMachines.Count}, sails {_mine.Sails.Count}, helm {(_mine.ShipControllerMachine != null ? "yes" : "NO")}, controller {_mine.Controller?.ControllerType}");
            _memAfterMine = 0;
            _phase = "land+ship";
            _memCheckAt = _t + 5f;
        }

        private long _memAfterMine, _memAfterAi;
        private float _memCheckAt;

        private static MatrixFrame Frame(Vec2 at, Vec2 heading)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(at.x, at.y, Mission.Current.Scene.GetWaterLevelAtPosition(at, true, false));
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return f;
        }

        private void Board(Agent me)
        {
            _memAfterMine = Mem();
            Record($"t={_t:F0} memory 7 s after the first ship: private {(_memAfterMine - _memBefore) / 1048576.0:+0;-0} MB over before it (managed heap {GC.GetTotalMemory(false) / 1048576} MB)");
            _phase = "boarding";
            StandingPoint helm = _mine.ShipControllerMachine?.PilotStandingPoint;
            Vec3 at = helm != null ? helm.GameEntity.GlobalPosition : _mine.GetCaptainSpawnGlobalFrame().origin;
            if (me.MountAgent != null || !me.IsActive())
            {
                // A rider can't take the helm: the hero comes aboard on foot (a new agent; the horse stays ashore).
                CharacterObject hero = Hero.MainHero.CharacterObject;
                Vec2 dir = _heading;
                Vec3 pos = at + new Vec3(0f, 0f, 0.3f);
                me.FadeOut(true, true);
                var data = new AgentBuildData(hero).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.Player).NoHorses(true);
                me = Mission.SpawnAgent(data);
                me.WieldInitialWeapons();
                Record("  hero was mounted: respawned on foot at the helm");
            }
            else
            {
                me.TeleportToPosition(at + new Vec3(0f, 0f, 0.3f));
            }
            _mine.SetAnchor(false);
            // The party embarks: at sea on the campaign map from here (OpenWorldPlayer then writes sea positions).
            MobileParty.MainParty.SetSailAtPosition(new CampaignVec2(LivingWorld.SceneToMap(_mine.GlobalFrame.origin.AsVec2), false));
            Record($"  party embarked: at sea {MobileParty.MainParty.IsCurrentlyAtSea}, map {MobileParty.MainParty.Position.ToVec2()}, on land {MobileParty.MainParty.Position.IsOnLand}");
            if (helm != null)
            {
                me.HandleStartUsingAction(helm, -1);
            }
            try { _agents.AddAgentToShip(me, _mine); } catch (Exception e) { Record("  AddAgentToShip(hero) failed: " + e.Message); }
            Record($"  hero at {me.Position} on the ship: {_mine.GetIsAgentOnShip(me)}, using {me.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}; controller now {_mine.Controller?.ControllerType}; " +
                   $"helm pilot is the hero: {_mine.ShipControllerMachine?.PilotAgent == me}; deployment finished {Mission.IsDeploymentFinished}, mode {Mission.Mode}, formation AI-controlled {_mine.Formation?.IsAIControlled}");
            _boardedAgent = me;
        }

        private Agent _boardedAgent;

        /// <summary>Scripted helm: sails full the whole minute; rudder straight 15 s, right 15 s, left 15 s, straight.
        /// Rowers forward too (they only pull when there is a crew at the oars).</summary>
        private void Drive()
        {
            if (!_mine.IsPlayerControlled)
            {
                Agent hero = Mission.MainAgent;
                Record($"t={_t:F0} before direct control: helm pilot is the hero {_mine.ShipControllerMachine?.PilotAgent == hero} (pilot {_mine.ShipControllerMachine?.PilotAgent?.Name}), " +
                       $"hero using {hero?.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}, deployment finished {Mission.IsDeploymentFinished}, formation AI-controlled {_mine.Formation?.IsAIControlled}");
                // The helm wasn't taken (the hero isn't at the pilot point): drive it directly, as the helm would.
                _mine.SetController(ShipControllerType.Player, false);
                Record($"t={_t:F0} helm not in the hero's hands (using {_boardedAgent?.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}); ship put under direct player control");
            }
            float s = _t - 22f;
            float rudder = s < 15f ? 0f : s < 30f ? 0.6f : s < 45f ? -0.6f : 0f;
            SailInput sail = SailInput.Full;
            RowerLongitudinalInput rowers = RowerLongitudinalInput.Forward;
            if (_step >= 7)
            {
                sail = SailInput.Raised;   // crew phase: oars only
                rudder = 0f;
            }
            var input = new ShipInputRecord(RowerLateralInput.None, rowers, RowerLongitudinalInput.None, rudder, sail);
            _mine.PlayerController.SetInput(in input);
        }

        private void SpawnAi()
        {
            _phase = "spawn ai";
            MobileParty owner = MobileParty.All.FirstOrDefault(p => p != MobileParty.MainParty && p.IsActive && p.Ships.Count > 0 && p.LeaderHero != null)
                                ?? MobileParty.All.FirstOrDefault(p => p != MobileParty.MainParty && p.Ships.Count > 0);
            Ship ship = owner?.Ships.FirstOrDefault() ?? new Ship(PickHull());
            // MissionShip.InitForMission takes its formation from Mission.GetTeam(side): for enemies, PlayerEnemyTeam (null in
            // the open world outside battles; then the player's team).
            Team team = Mission.PlayerEnemyTeam ?? Mission.PlayerTeam;
            MatrixFrame f = _mine.GlobalFrame;
            Vec2 fwd = f.rotation.f.AsVec2.Normalized();
            Vec2 at = f.origin.AsVec2 + fwd.RightVec() * 120f + fwd * 60f;
            long mem0 = Mem();
            MatrixFrame frame = Frame(at, fwd);
            _ai = NavalWorldLogic.Spawn(_ships, ship, frame, team, false, out long aiMs);
            // An AI ship without crew only uses its oars (DecideControl picks sails only when the ship order enforces them):
            // force the sails so it can keep up under wind alone.
            _ai.SetCustomSailSetting(true, SailInput.Full);
            Record($"t={_t:F0} AI ship: {owner?.Name.ToString() ?? "(new)"}'s {ship.Name} (hull {ship.ShipHull.StringId}) on team {team.TeamSide}, spawned in {aiMs} ms, " +
                   $"private memory +{(Mem() - mem0) / 1048576.0:F0} MB right after; controller {_ai.Controller?.ControllerType}");
            _phase = "sailing+ai";
        }

        private readonly List<MissionShip> _fleet = new List<MissionShip>();
        private long _memBeforeFleet, _memAfterFleet;
        private float _fleetMemAt;

        /// <summary>The marginal cost of a ship: 4 more of the AI ship's hull (already loaded, so no first-load hitch),
        /// anchored in a line astern of the AI ship. Memory right before and 10 s after; frames before and after.</summary>
        private void SpawnFleet()
        {
            _memAfterAi = Mem();
            Record($"t={_t:F0} memory 18 s after the AI ship: private {(_memAfterAi - _memAfterMine) / 1048576.0:+0;-0} MB over before it");
            _phase = "spawn fleet";
            _memBeforeFleet = Mem();
            MatrixFrame f = _ai.GlobalFrame;
            Vec2 fwd = f.rotation.f.AsVec2.Normalized();
            // Where a spawn's seconds go: the bare prefab (no scripts) against the whole ship.
            string prefab = MBObjectManager.Instance.GetObject<MissionShipObject>(_ai.ShipOrigin.OriginShipId)?.Prefab;
            if (prefab != null)
            {
                var probe = Stopwatch.StartNew();
                GameEntity bare = GameEntity.Instantiate(Mission.Scene, prefab, Frame(f.origin.AsVec2 - fwd * 400f, fwd), false);
                long bareMs = probe.ElapsedMilliseconds;
                Mission.Scene.RemoveEntity(bare, 0);
                Record($"  bare prefab {prefab} (no scripts) instantiated in {bareMs} ms");
            }
            var times = new List<long>();
            for (int i = 1; i <= 4; i++)
            {
                MatrixFrame frame = Frame(f.origin.AsVec2 - fwd * (60f * i) + fwd.RightVec() * 40f, fwd);
                _fleet.Add(NavalWorldLogic.Spawn(_ships, new Ship(_ai.ShipOrigin.Hull), frame, _ai.Team, true, out long ms));
                times.Add(ms);
            }
            Record($"  4 more {_ai.ShipOrigin.Hull.StringId} spawned (anchored): {string.Join(", ", times)} ms each; private memory +{(Mem() - _memBeforeFleet) / 1048576.0:F0} MB right after; ships now {_ships.AllShips.Count}");
            _phase = "sailing+5 ships";
            _fleetMemAt = _t + 10f;
        }

        private void Crew()
        {
            _phase = "crew";
            CharacterObject troop = MobileParty.MainParty.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).Select(e => e.Character).FirstOrDefault()
                                    ?? CharacterObject.PlayerCharacter.Culture.BasicTroop;
            int n = Math.Min(Math.Max(_mine.ShipOarMachines.Count, 8), 24);
            Formation formation = _mine.Formation;
            int spawned = 0;
            for (int i = 0; i < n; i++)
            {
                if (!_mine.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = _mine.GetNextOuterInnerSpawnGlobalFrame();
                Vec2 dir = at.rotation.f.AsVec2.Normalized();
                Vec3 pos = at.origin;
                var data = new AgentBuildData(troop).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(troop, -1, null, default))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                Agent a = Mission.SpawnAgent(data);
                // Formation members need the human AI component (battles get it from AgentHumanAILogic, which the open
                // world doesn't have); joining a formation without it throws inside Agent.set_Formation.
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.Formation = formation;
                _agents.AddAgentToShip(a, _mine);
                spawned++;
            }
            _mine.ShipOrder.FormationJoinShip(formation);
            _mine.SetShipOrderActive(true);
            Record($"  {spawned} x {troop.Name} spawned on deck ({_mine.ShipOarMachines.Count} oars), formation {formation.FormationIndex} joined the ship; sails raised, rowing forward");
        }

        private void Sample()
        {
            MatrixFrame f = _mine.GlobalFrame;
            _waterAtShip.Add(Mission.Scene.GetWaterLevelAtPosition(f.origin.AsVec2, true, false));
            _rolls.Add(MathF.Asin(MathF.Clamp(f.rotation.s.z, -1f, 1f)) * 57.3f);
            _pitches.Add(MathF.Asin(MathF.Clamp(f.rotation.f.z, -1f, 1f)) * 57.3f);
            if (_phase == "sailing") _speeds.Add(_mine.Physics.LinearVelocity.Length);
            if (_memCheckAt > 0f && _t > _memCheckAt) _memCheckAt = 0f;
            if (_fleetMemAt > 0f && _t > _fleetMemAt)
            {
                _fleetMemAt = 0f;
                _memAfterFleet = Mem();
                Record($"t={_t:F0} memory 10 s after the 4 extra ships: private {(_memAfterFleet - _memBeforeFleet) / 1048576.0:+0;-0} MB ({(_memAfterFleet - _memBeforeFleet) / 4.0 / 1048576.0:F0} MB a ship)");
            }
        }

        private string Describe(MissionShip s)
        {
            MatrixFrame f = s.GlobalFrame;
            Vec2 fwd = f.rotation.f.AsVec2;
            float heading = (float)(Math.Atan2(fwd.x, fwd.y) * 57.2958);   // compass: 0 = +y (north), 90 = +x
            float water = Mission.Scene.GetWaterLevelAtPosition(f.origin.AsVec2, true, false);
            int rowing = s.ShipOarMachines.Count(o => o.PilotAgent != null);
            Agent hero = Mission.MainAgent;
            string heroAt = s == _mine && hero != null ? $" | hero {(hero.Position - f.origin).Length:F1} m from the hull origin, z {hero.Position.z:F1}, on ship {s.GetIsAgentOnShip(hero)}" : "";
            return $"pos ({f.origin.x:F0},{f.origin.y:F0},{f.origin.z:F2}) water {water:F2} speed {s.Physics.LinearVelocity.Length:F2} m/s heading {(heading + 360f) % 360f:F0} " +
                   $"roll {MathF.Asin(MathF.Clamp(f.rotation.s.z, -1f, 1f)) * 57.3f:F1} pitch {MathF.Asin(MathF.Clamp(f.rotation.f.z, -1f, 1f)) * 57.3f:F1} " +
                   $"sail {s.SailTargetSetting:F1} rudder {s.VisualRudderRotationPercentage:F2} oars manned {rowing} sinking {s.Physics.NavalSinkingState} ctrl {s.Controller?.ControllerType}{heroAt}";
        }

        private void Summary()
        {
            _phase = "end";
            Record("SUMMARY");
            foreach (KeyValuePair<string, List<float>> kv in _frames)
            {
                List<float> ok = kv.Value.Where(v => v < 300f).OrderBy(v => v).ToList();
                if (ok.Count == 0) continue;
                Record($"  frames [{kv.Key}]: {kv.Value.Count} frames, mean {ok.Average():F1} ms, median {ok[ok.Count / 2]:F1}, p95 {ok[(int)(ok.Count * 0.95f)]:F1}, " +
                       $"max {kv.Value.Max():F0} ms ({kv.Value.Count - ok.Count} over 300 ms left out)");
            }
            if (_speeds.Count > 0) Record($"  speed under sail: mean {_speeds.Average():F2} m/s, max {_speeds.Max():F2} m/s");
            if (_waterAtShip.Count > 0)
                Record($"  water height at the ship: {_waterAtShip.Min():F2}..{_waterAtShip.Max():F2} (waves {_waterAtShip.Max() - _waterAtShip.Min():F2} m); " +
                       $"roll {_rolls.Min():F1}..{_rolls.Max():F1} deg, pitch {_pitches.Min():F1}..{_pitches.Max():F1} deg");
            Record($"  memory: first ship {(_memAfterMine - _memBefore) / 1048576.0:+0;-0} MB, AI ship {(_memAfterAi - _memAfterMine) / 1048576.0:+0;-0} MB (both include settlement streaming), " +
                   $"4 extra ships of a loaded hull {(_memAfterFleet - _memBeforeFleet) / 1048576.0:+0;-0} MB; private now {Mem() / 1048576} MB");
            Record($"  ships alive {_ships.AllShips.Count}, player-controlled ship {(_ships.PlayerControlledShip != null ? "yes" : "no")}");
            Record($"  main party at the end: at sea {MobileParty.MainParty.IsCurrentlyAtSea}, map event {MobileParty.MainParty.MapEvent?.EventType.ToString() ?? "none"}");
        }

        private static long Mem()
        {
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64;
        }

        private readonly HashSet<string> _shots = new HashSet<string>();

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
            Log.Info("naval spike: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "naval_spike_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
