using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// "livingnew town_EN1 1 portal [sweep:&lt;id&gt;,...] [doors:tavern,lordshall,prison] [shots]": the seamless-door test.
    /// For each settlement and door: the player walks (under AI control) from 6 m out through the doorway, 4 m into the
    /// room, back out through the exit door and 4 m away; then a townsman walks in and out the same way. Records,
    /// around each crossing: the worst frame (0.5 s before to 1 s after), the largest jump of the drawn camera between
    /// two frames (through the door's map M -- a seamless crossing has none), and a screenshot pair (the last frame
    /// before, the first after). Passes when every crossing happens, no frame reaches 50 ms and no camera jump
    /// exceeds 0.5 m.
    /// </summary>
    public class AutoTestPortal : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private readonly List<string> _results = new List<string>();
        private readonly Queue<(string What, Func<bool> Step)> _steps = new Queue<(string, Func<bool>)>();
        private float _t, _stepT;
        private bool _built, _done;
        private int _fails, _crossings, _aiCrossings;
        private readonly System.Diagnostics.Stopwatch _frame = new System.Diagnostics.Stopwatch();
        private readonly List<(float T, double Ms)> _frames = new List<(float, double)>();
        private readonly List<string> _summary = new List<string>();
        private double _worstCrossFrame, _worstJump;

        // Camera tracking: the drawn camera's position each frame, and the pair to map it through.
        private Vec3 _lastCam = Vec3.Invalid;
        private double _jump;
        private float _jumpAt;
        private bool _tracking;

        private PortalDoors Portals => PortalDoors.Current;

        public override void OnBehaviorInitialize()
        {
            foreach (TaleWorlds.Core.Equipment eq in new[] { Hero.MainHero?.BattleEquipment, Hero.MainHero?.CivilianEquipment })
            {
                if (eq == null) continue;
                eq[TaleWorlds.Core.EquipmentIndex.Horse] = TaleWorlds.Core.EquipmentElement.Invalid;
                eq[TaleWorlds.Core.EquipmentIndex.HorseHarness] = TaleWorlds.Core.EquipmentElement.Invalid;
            }
        }

        public override void OnMissionTick(float dt)
        {
            double ms = _frame.IsRunning ? _frame.Elapsed.TotalMilliseconds : 0;
            _frame.Restart();
            _t += dt;
            _stepT += dt;
            // A screenshot costs its frame ~1 s (PNG encoding): those frames are reported apart, not judged.
            if (_shotFrames > 0) { _shotFrames--; ms = -ms; }
            _frames.Add((_t, ms));
            if (_frames.Count > 600) _frames.RemoveRange(0, 100);
            TrackCamera();
            if (!_done) Steer(dt);
            if (_done) return;
            HangSampler.Beat("portal test");
            Tests.PopupCloser.CloseOne();
            if (!_built)
            {
                if (_t < 15f || Mission.MainAgent == null || Campaign.Current == null || Interiors.Loader == null) return;
                if (Portals == null) { Fail("portal doors are off"); Finish(); return; }
                Build();
                _built = true;
            }
            if (_t > 3000f) { Fail("test ran out of time"); Finish(); return; }
            if (_steps.Count == 0) { Finish(); return; }
            (string what, Func<bool> step) = _steps.Peek();
            bool ok;
            try { ok = step(); }
            catch (Exception e) { Fail($"{what}: {e.GetType().Name}: {e.Message}"); ok = true; }
            if (ok) { _steps.Dequeue(); _stepT = 0f; }
        }

        private static MissionScreen Screen() => TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen;

        /// <summary>The drawn camera's step since the last frame, the smallest of: straight, or through the active door
        /// either way (the camera itself passing the plane is not a jump).</summary>
        private void TrackCamera()
        {
            MissionScreen ms = Screen();
            if (ms?.CombatCamera == null) return;
            Vec3 c = ms.CombatCamera.Frame.origin;
            PortalDoors.Pair p = Portals?.Active;
            if (_tracking && _lastCam.IsValid && _shotFrames == 0)
            {
                double d = (c - _lastCam).Length;
                if (p != null) d = Math.Min(d, Math.Min((c - p.In(_lastCam)).Length, (c - p.Out(_lastCam)).Length));
                if (d > _jump) { _jump = d; _jumpAt = _t; }
            }
            _lastCam = c;
        }

        private void Build()
        {
            TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Never);
            var locs = Interiors.Loader.AllLocations.Where(l => l.HasDoor).GroupBy(l => l.Settlement).ToDictionary(g => g.Key, g => g.ToList());
            var targets = new List<string> { AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1" };
            string sweep = Arg("sweep:");
            if (sweep != null && sweep != "none") targets.AddRange(sweep.Split(',').Where(s => s.Length > 0));
            string[] doors = (Arg("doors:") ?? "tavern,lordshall,prison").Split(',');
            Record($"portal test: {string.Join(", ", targets)}; doors {string.Join(", ", doors)}");
            foreach (string s in targets)
            {
                if (!locs.TryGetValue(s, out var ls)) { Record($"  {s}: no interiors"); continue; }
                Plan(s, ls.Where(l => doors.Contains(l.Location)).OrderBy(l => InteriorLoader.OrderOf(l.Location)).ToList());
            }
            IEnumerator<float> cleanup = null;
            float wait = 0f;
            _steps.Enqueue(("test autosaves deleted", () =>
            {
                cleanup ??= People.AutoTestPeople.DeleteTestSaves(Record).GetEnumerator();
                if (_stepT < wait) return false;
                if (!cleanup.MoveNext()) return true;
                wait = _stepT + cleanup.Current;
                return false;
            }));
        }

        private string Arg(string prefix) => AutoTest.Arguments.Where(a => a.StartsWith(prefix)).Select(a => a.Substring(prefix.Length)).FirstOrDefault();

        private void Plan(string s, List<InteriorLocation> doors)
        {
            float start = 0f;
            _steps.Enqueue(($"{s}: travel", () =>
            {
                var st = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(s);
                Vec2 gate = st != null ? LivingWorld.MapToScene(st.GatePosition.ToVec2()) : doors[0].Door.AsVec2;
                if ((Mission.MainAgent.Position.AsVec2 - doors[0].Door.AsVec2).Length > 600f)
                    Mission.MainAgent.TeleportToPosition(new Vec3(gate.x, gate.y, Mission.Scene.GetTerrainHeight(gate, true) + 0.3f));
                start = _t;
                return true;
            }));
            _steps.Enqueue(($"{s}: settlement and interiors stream in", () =>
            {
                NativeSettlementLoader sl = Mission.GetMissionBehavior<NativeSettlementLoader>();
                bool streamed = sl == null || (sl.StreamComplete(s) || !sl.Streamed) && sl.NavLoaded(s);
                if (streamed && _stepT > 1f && (Mission.MainAgent.Position.AsVec2 - doors[0].Door.AsVec2).Length > 10f) StandAt(doors[0].Door - doors[0].DoorForward * 6f, doors[0].DoorForward);
                bool ready = streamed && doors.All(l => Interiors.IsReady(s, l.Location));
                if (!ready && _stepT < 300f) return false;
                if (!ready) { Fail($"{s}: not ready after 300 s"); return true; }
                Record($"{s}: settlement and interiors ready after {_t - start:F0} s");
                return true;
            }));
            foreach (InteriorLocation l in doors) PlanDoor(s, l);
        }

        private void PlanDoor(string s, InteriorLocation l)
        {
            string tag = $"{s} {l.Location}";
            PortalDoors.Pair p = null;
            int crossedAt = 0;
            float crossT = 0f;
            bool shotBefore = false, atDoor = false;
            var line = new List<string>();
            _steps.Enqueue(($"{tag}: at the door", () =>
            {
                if (!atDoor) { atDoor = true; Portals.Focus = l; StandAt(l.Door - l.DoorForward * 6f, l.DoorForward); }
                p = Portals.Active;
                if (p == null || p.Pocket.Location != l)
                {
                    if (_stepT < 10f) return false;
                    Fail($"{tag}: no portal at the door");
                    return true;
                }
                // 6 m in front of the doorway, facing it.
                if (_stepT < 0.5f) return false;
                StandAt(p.E.origin - p.E.rotation.f * 6f, p.E.rotation.f);
                return true;
            }));
            _steps.Enqueue(($"{tag}: approach", () =>
            {
                if (p == null) return true;
                if (_stepT < 2.5f) return false;
                Shot($"{s}_{l.Location}_1_approach");
                Record($"{tag}: doorway view {(Portals.ViewEnabled ? "live" : "off")}, looks: from outside {p.LookE}, from inside {p.LookI}" +
                       $"{(DoorwayLooks.SelfLit ? " (self-lit)" : " (LIT: no self_illumination)")}, leaf open {p.Open:F2}; faces: outside {p.FaceE}, inside {p.FaceI}");
                if (p.LookE == "" || p.LookE == "dark" && !Portals.ViewEnabled) Fail($"{tag}: the doorway shows nothing ({(p.LookE == "" ? "no quad" : "dark")})");
                if (PortalDoors.LiveOn)
                {
                    Record($"{tag}: live window: {Portals.LiveRebuilds} re-projections so far ({Portals.LastLive})");
                    if (Portals.LiveRebuilds == 0) Fail($"{tag}: the live window never re-projected the doorway");
                }
                return true;
            }));
            Walk(tag + ": walk in", () => p, true, (crossedT, worst, jump) => line.Add($"in: worst frame {worst:F0} ms, camera jump {jump:F2} m"));
            bool goneIn = false, goneOut = false;
            _steps.Enqueue(($"{tag}: inside", () =>
            {
                if (p == null) return true;
                if (!goneIn) { goneIn = true; GoTo(p.I.origin - p.I.rotation.f * 4f); }
                if (_stepT < 3f) return false;
                Agent me = Mission.MainAgent;
                bool inside = Interiors.IsInside && Interiors.Loader.Inside == p.Pocket;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, me.Position + new Vec3(0f, 0f, 0.3f), true);
                Record($"{tag}: inside {inside}, on navmesh {face.IsValid()}, {(me.Position - p.I.origin).Length:F1} m from the exit doorway");
                if (!inside) Fail($"{tag}: not inside after walking in");
                Shot($"{s}_{l.Location}_4_inside");
                // Turn round to face the exit doorway: its view shows the town.
                StandAt(me.Position, p.I.rotation.f, teleport: false);
                return true;
            }));
            _steps.Enqueue(($"{tag}: the way out", () =>
            {
                if (p == null) return true;
                if (_stepT < 1.5f) return false;
                Shot($"{s}_{l.Location}_5_exit_view");
                return true;
            }));
            Walk(tag + ": walk out", () => p, false, (crossedT, worst, jump) => line.Add($"out: worst frame {worst:F0} ms, camera jump {jump:F2} m"));
            _steps.Enqueue(($"{tag}: outside", () =>
            {
                if (p == null) return true;
                if (!goneOut) { goneOut = true; GoTo(p.E.origin - p.E.rotation.f * 4f); }
                if (_stepT < 3f) return false;
                if (Interiors.IsInside) Fail($"{tag}: still inside after walking out");
                _walkTo = null;
                Mission.MainAgent.MovementInputVector = Vec2.Zero;
                Mission.MainAgent.Controller = AgentControllerType.Player;
                return true;
            }));
            // An AI townsman through the same door, in and out.
            Agent walker = null;
            bool aiIn = false, aiOut = false, aiOutSent = false;
            _steps.Enqueue(($"{tag}: townsman walks in", () =>
            {
                if (p == null) return true;
                if (walker == null)
                {
                    walker = SpawnTownsman(p.E.origin - p.E.rotation.f * 5f + p.E.rotation.s * 1.2f, p.E.rotation.f);
                    if (walker == null) { Fail($"{tag}: no townsman"); return true; }
                    Portals.WalkThrough(walker, s, l.Location, true, p.I.origin - p.I.rotation.f * 3f, a => aiIn = true);
                    return false;
                }
                if (!aiIn && _stepT < 25f) return false;
                if (!aiIn) { Fail($"{tag}: the townsman did not get through the door in 25 s"); return true; }
                _aiCrossings++;
                Record($"{tag}: townsman walked in ({_stepT:F1} s)");
                return true;
            }));
            _steps.Enqueue(($"{tag}: townsman walks out", () =>
            {
                if (p == null || walker == null || !aiIn) return true;
                if (_stepT < 2f) return false;
                if (!aiOutSent) { aiOutSent = true; Portals.WalkThrough(walker, s, l.Location, false, p.E.origin - p.E.rotation.f * 4f, a => aiOut = true); }
                if (!aiOut && _stepT < 25f) return false;
                if (!aiOut) Fail($"{tag}: the townsman did not get out in 25 s");
                else { _aiCrossings++; Record($"{tag}: townsman walked out ({_stepT:F1} s), {(walker.Position - p.E.origin).Length:F1} m from the doorway"); }
                walker.FadeOut(true, false);
                _summary.Add($"{tag}: {string.Join("; ", line)}; townsman in {aiIn}, out {aiOut}");
                return true;
            }));
        }

        /// <summary>The player walks (AI-driven) through the doorway: records the crossing.</summary>
        private void Walk(string what, Func<PortalDoors.Pair> pair, bool inward, Action<float, double, double> report)
        {
            int before = 0;
            float crossT = -1f;
            bool shotBefore = false, shotAfter = false, started = false;
            _steps.Enqueue((what, () =>
            {
                PortalDoors.Pair p = pair();
                if (p == null) return true;
                MatrixFrame plane = inward ? p.E : p.I;
                if (!started)
                {
                    started = true;
                    before = Portals.Crossings;
                    crossT = -1f;
                    _jump = 0;
                    _tracking = true;
                    GoTo(plane.origin + plane.rotation.f * 0.7f);
                    return false;
                }
                float y = plane.TransformToLocal(Mission.MainAgent.Position).y;
                if (crossT < 0f && Portals.Crossings == before)
                {
                    if (y > -0.25f && !shotBefore) { shotBefore = true; Shot($"{Tag(p)}_{(inward ? "2" : "6")}_{(inward ? "in" : "out")}_before"); }
                    if (_stepT < 20f) return false;
                    Fail($"{what}: no crossing in 20 s (still {-y:F2} m from the plane)");
                    _tracking = false;
                    return true;
                }
                if (crossT < 0f)
                {
                    crossT = _t;
                    _crossings++;
                    if (!shotAfter) { shotAfter = true; Shot($"{Tag(p)}_{(inward ? "3" : "7")}_{(inward ? "in" : "out")}_after"); }
                    // Keep walking on the other side.
                    MatrixFrame other = inward ? p.I : p.E;
                    GoTo(other.origin - other.rotation.f * 4f);
                }
                if (_t < crossT + 1.2f) return false;
                if (_t < crossT + 1.3f) Shot($"{Tag(p)}_{(inward ? "3b" : "7b")}_{(inward ? "in" : "out")}_1s");
                double worst = _frames.Where(f => f.T >= crossT - 0.5f && f.T <= crossT + 1.0f).Select(f => f.Ms).DefaultIfEmpty(0).Max();
                _tracking = false;
                _worstCrossFrame = Math.Max(_worstCrossFrame, worst);
                _worstJump = Math.Max(_worstJump, _jump);
                Record($"{what}: crossed ({Portals.LastCross}, {Portals.LastCrossMs:F2} ms); worst frame {worst:F0} ms (0.5 s before to 1 s after), drawn camera's largest step {_jump:F2} m ({_jumpAt - crossT:+0.00;-0.00} s from the crossing), remapped frames so far {Portals.RemappedFrames}, lighting switched {Portals.LastLightSwitchAfter:F2} s after (as the camera came through)");
                if (worst >= 50.0) Fail($"{what}: a {worst:F0} ms frame at the crossing");
                if (_jump > 0.5) Fail($"{what}: the camera jumped {_jump:F2} m");
                report(crossT, worst, _jump);
                return true;
            }));
        }

        private static string Tag(PortalDoors.Pair p) => p.Pocket.Location.Settlement + "_" + p.Pocket.Location.Location;

        // The player walks to _walkTo as if the forward key were held, facing it (steps of its own if that does not move
        // them: the player's agent has no AI to follow a scripted position).
        private Vec3? _walkTo;
        private float _walkCheck;
        private Vec3 _walkFrom;
        private bool _stepping = true;      // input does not move the player's agent from a script (tried: AI scripted position, null controller + input vector)

        private void GoTo(Vec3 at)
        {
            _walkTo = at;
            _walkCheck = 0f;
            _walkFrom = Mission.MainAgent.Position;
        }

        private void Steer(float dt)
        {
            Agent me = Mission.MainAgent;
            if (_walkTo == null || me == null) return;
            if (Math.Abs(_walkTo.Value.z - me.Position.z) > 50f) return;   // just through a door: the target is on the other side
            Vec2 d = _walkTo.Value.AsVec2 - me.Position.AsVec2;
            if (d.Length < 0.3f) { _walkTo = null; me.MovementInputVector = Vec2.Zero; PortalDoors.TestPush = false; return; }
            Vec2 dir = d.Normalized();
            me.LookDirection = new Vec3(dir.x, dir.y, -0.05f).NormalizedCopy();
            MissionScreen ms = Screen();
            if (ms != null) ms.CameraBearing = new Vec3(dir.x, dir.y, 0f).RotationZ;
            if (!_stepping)
            {
                if (me.Controller != AgentControllerType.None) me.Controller = AgentControllerType.None;
                me.MovementInputVector = new Vec2(0f, 1f);
                _walkCheck += dt;
                if (_walkCheck > 1.5f)
                {
                    if ((me.Position - _walkFrom).Length < 0.5f) { _stepping = true; Record("  (the player does not walk on input here: stepping it)"); }
                    _walkCheck = 0f;
                    _walkFrom = me.Position;
                }
                return;
            }
            PortalDoors.TestPush = true;   // as the forward key would (the stuck-in-the-doorway rule reads it)
            Vec3 next = me.Position + new Vec3(dir.x, dir.y, 0f) * Math.Min(1.4f * Math.Min(dt, 0.04f), d.Length);
            float z = new WorldPosition(Mission.Scene, next + new Vec3(0f, 0f, 0.6f)).GetNavMeshZ();
            if (!float.IsNaN(z) && Math.Abs(z - me.Position.z) < 2f) next.z = z;   // steps (a dungeon door)
            me.TeleportToPosition(next);
        }

        /// <summary>The player at a spot (on its navmesh), looking along dir, the camera behind them.</summary>
        private void StandAt(Vec3 at, Vec3 dir, bool teleport = true)
        {
            Agent me = Mission.MainAgent;
            if (teleport)
            {
                float z = new WorldPosition(Mission.Scene, at + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                me.TeleportToPosition(new Vec3(at.x, at.y, float.IsNaN(z) ? at.z : z + 0.05f));
            }
            Vec2 d = dir.AsVec2.Normalized();
            me.LookDirection = new Vec3(d.x, d.y, 0f);
            me.SetMovementDirection(d);
            MissionScreen ms = Screen();
            if (ms != null)
            {
                ms.CameraBearing = new Vec3(d.x, d.y, 0f).RotationZ;
                typeof(MissionScreen).GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(ms, new object[] { -0.12f });
            }
        }

        private Agent SpawnTownsman(Vec3 at, Vec3 facing)
        {
            try
            {
                BasicCharacterObject c = (BasicCharacterObject)Hero.MainHero?.Culture?.Townsman ?? Mission.MainAgent.Character;
                float z = new WorldPosition(Mission.Scene, at + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                Vec3 pos = new Vec3(at.x, at.y, float.IsNaN(z) ? at.z : z + 0.1f);
                Vec2 dir = facing.AsVec2.Normalized();
                var data = new AgentBuildData(c).Team(Mission.PlayerTeam).TroopOrigin(new SideOrigin(c)).InitialPosition(in pos)
                    .InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                return Mission.SpawnAgent(data);
            }
            catch (Exception e)
            {
                Record($"  townsman spawn failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        private void Fail(string why)
        {
            _fails++;
            Record("  FAIL: " + why);
        }

        private void Finish()
        {
            _done = true;
            if (Mission.MainAgent != null) Mission.MainAgent.Controller = AgentControllerType.Player;
            Record("---- summary");
            foreach (string s in _summary) Record("  " + s);
            Record($"player crossings {_crossings}, townsman crossings {_aiCrossings}, failures {_fails}, worst frame at a crossing {_worstCrossFrame:F0} ms, " +
                   $"largest camera step {_worstJump:F2} m; private {NativeSettlementLoader.PrivateMb()} MB");
            Record(_fails == 0 && _crossings > 0 ? "PORTAL PASS" : "PORTAL FAIL");
            Record("AUTOTEST DONE");
            Patches.GameplayPatches.AllowEndOpenWorld = true;
            Utilities.QuitGame();
        }

        private readonly HashSet<string> _shots = new HashSet<string>();
        private int _shotFrames;

        private void Shot(string tag)
        {
            if (!AutoTest.Arguments.Contains("shots") || !_shots.Add(tag)) return;
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, "portal_" + tag + ".png"));
                _shotFrames = 6;   // a screenshot's frame takes ~1 s: the camera then catches up in the next frames (not a crossing's jump)
            }
            catch (Exception)
            {
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
