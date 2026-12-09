using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    /// <summary>
    /// Seamless doors (GAMEPLAY_PLAN Phase 1 item 2b): a settlement's door and its interior's exit door are one
    /// doorway. Each is a portal plane a hand's breadth in front of the door's surface (where a walker can reach); the
    /// rigid map M (exterior plane -> interior plane, turned half round) carries anything that crosses one plane to the
    /// other: the player, AI walkers, and the third-person camera.
    /// - Crossing is an instant move by M in the same frame (position, look, the camera's bearing and its smoothed
    ///   target), so the picture does not jump.
    /// - The doorway shows the other side (DoorwayLooks): from the street a still of the room, captured once per interior
    ///   scene from the view the live doorway would draw (CaptureStill), or a warm lit gradient until there is one; from
    ///   the room, daylight in step with the hour. Both glow by themselves (self-illumination), unlit by the street.
    ///   The live view (a second SceneView of the world scene from M * (camera) with an off-axis frustum whose near plane
    ///   is the far portal's plane, into a render target on the quad) crashes the game and stays off (live_view=0).
    /// - While the camera trails behind a player who has just crossed, it is still on the old side: it is drawn from
    ///   the matching spot on the new side (the doorway then shows the player), and its collision is off until it has
    ///   crossed too.
    /// The pocket of a door the player is near is shown (it is hidden otherwise). Tunables: portal.txt in the module.
    /// </summary>
    public class PortalDoors : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        internal static PortalDoors Current;

        /// <summary>A door and its interior's exit door: portal planes E (outside) and I (inside). Each plane frame's
        /// origin is the aperture's bottom centre on the floor, f points through the door (into the building / out of
        /// the room), u up.</summary>
        internal sealed class Pair
        {
            public InteriorLoader.Pocket Pocket;
            public MatrixFrame E, I;
            public float W, H;
            public float SurfaceE, SurfaceI;       // how far behind each plane the door's surface is (m)
            public GameEntity QuadE, QuadI, Leaf;
            public Mesh MeshE, MeshI;
            public string LookE = "", LookI = "";  // what each doorway shows (logs, tests)
            public DoorFace FaceE, FaceI;          // where each doorway's picture goes (the door's own face, measured)
            public MatrixFrame FaceFrameE, FaceFrameI;   // the planes the faces were measured from (the pictures stay there
                                                         // when a stuck crossing moves a crossing plane)
            public bool LearnedE, LearnedI;        // a crossing plane moved to where the player was stopped
            public float GlowE, GlowI;             // self-illumination strengths (re-applied after a live rebuild)
            public uint ColorE = 0xFFFFFFFFu, ColorI = 0xFFFFFFFFu;
            public Vec3 LiveEyeE = Vec3.Invalid, LiveEyeI = Vec3.Invalid;   // the eye each picture was last projected for
            public float Open;                     // the leaf: 0 shut .. 1 open
            public Vec3 LeafMin, LeafMax;          // the leaf prefab's own bounds (measured once, unturned)
            public bool Sounded, Logged;
            public bool OutHidden;                 // its outside picture and leaf hidden: shut (the native door shows) or barred
            public string Key => Pocket.Location.Settlement + "/" + Pocket.Location.Location;

            public Vec3 In(Vec3 p) => I.TransformToParent(Flip(E.TransformToLocal(p)));
            public Vec3 Out(Vec3 p) => E.TransformToParent(Flip(I.TransformToLocal(p)));
            public MatrixFrame In(MatrixFrame f) => I.TransformToParent(Flip(E.TransformToLocal(f)));
            public MatrixFrame Out(MatrixFrame f) => E.TransformToParent(Flip(I.TransformToLocal(f)));
            public Vec3 InDir(Vec3 d) => I.rotation.TransformToParent(Flip(E.rotation.TransformToLocal(d)));
            public Vec3 OutDir(Vec3 d) => E.rotation.TransformToParent(Flip(I.rotation.TransformToLocal(d)));
            /// <summary>The yaw M adds (radians): the camera's bearing turns by this much going in.</summary>
            public float InYaw => MBMath.WrapAngle((-I.rotation.f).AsVec2.RotationInRadians - E.rotation.f.AsVec2.RotationInRadians);
        }

        private static Vec3 Flip(Vec3 v) => new Vec3(-v.x, -v.y, v.z);

        private static MatrixFrame Flip(MatrixFrame f)
        {
            f.origin = Flip(f.origin);
            f.rotation.s = Flip(f.rotation.s);
            f.rotation.f = Flip(f.rotation.f);
            f.rotation.u = Flip(f.rotation.u);
            return f;
        }

        // ---- tunables (portal.txt: key=value lines) ----
        private static float Clearance = 0.42f, ApertureW = 1.5f, ApertureH = 2.4f, ActiveRadius = 25f, ViewFar = 80f;
        private static int RtWidth = 640, RtHeight = 1024, RenderOrder = -100;
        // The live doorway view (a second view of the world scene into a render target) crashed the game in both forms
        // tried (a SceneView, a TableauView) within a frame of its first render: off until that is solved; the doorway
        // is dark (GAMEPLAY_PLAN 2b, the fallback).
        // The leaf (an added door that swings open) is off: the room's picture on the door's face is the open door.
        private static bool LiveView = false, ViewShadows = true, ViewPostfx = true, Leaf = false;
        private static string LeafPrefab = "hut_door_a";
        private static string ViewMode = "tableau";
        // portal.txt view_scene: "world" (the mission scene, as tried) or "empty" (a fresh scene of its own, as native
        // tableaus use: the discriminator for the crash at Native+0x43FF2D, where render prep's per-view set-up 0x3F2390
        // builds a pass from [view+0x58], null for a tableau of the world scene).
        private static string ViewScene = "world";
        private static Scene _ownScene;
        // view_scene=pocket: the active door's room pieces copied into that scene (no physics, no scripts), a few a frame.
        private InteriorLoader.Pocket _ownFor;
        private readonly Queue<GameEntity> _ownQueue = new Queue<GameEntity>();
        private readonly List<GameEntity> _ownCopies = new List<GameEntity>();

        private void FillOwnScene(InteriorLoader.Pocket pocket)
        {
            if (ViewScene != "pocket" || pocket == null || pocket == _ownFor) return;
            Scene own = TableauScene();
            foreach (GameEntity e in _ownCopies) { try { e.Remove(0); } catch (Exception) { } }
            _ownCopies.Clear();
            _ownQueue.Clear();
            _ownFor = pocket;
            foreach (GameEntity e in pocket.Pieces) if (e != null) _ownQueue.Enqueue(e);
            InteriorLighting.ApplyLook(own, pocket.Scene);
            Log.Info($"portal doors: the doorway scene takes {pocket.Location.Settlement}/{pocket.Location.Location}'s {_ownQueue.Count} pieces");
        }

        private void CopyOwnPieces()
        {
            if (_ownQueue.Count == 0 || _ownScene == null) return;
            var w = System.Diagnostics.Stopwatch.StartNew();
            int n = 0;
            while (_ownQueue.Count > 0 && (n == 0 || w.Elapsed.TotalMilliseconds < 3.0))
            {
                GameEntity src = _ownQueue.Dequeue();
                GameEntity copy = GameEntity.CopyFrom(_ownScene, src, false, false);
                if (copy == null) continue;
                copy.SetGlobalFrame(src.GetGlobalFrame());
                copy.SetVisibilityExcludeParents(true);
                _ownCopies.Add(copy);
                n++;
            }
            if (_ownQueue.Count == 0) Log.Info($"portal doors: the doorway scene holds {_ownCopies.Count} pieces");
        }

        private Scene TableauScene()
        {
            if (ViewScene != "empty" && ViewScene != "pocket") return Mission.Scene;
            if (_ownScene == null)
            {
                _ownScene = Scene.CreateNewScene(false, false, DecalAtlasGroup.All, "cwe_portal_scene");
                _ownScene.SetAtmosphereWithName("TOD_12_00_SemiCloudy");
                Log.Info($"portal doors: the doorway view renders a scene of its own (view_scene={ViewScene})");
            }
            return _ownScene;
        }     // "tableau" (TableauView.AddTableau, as the map conversation) or "sceneview"
        /// <summary>The doorway view's point-light shadow resolution (portal.txt pointlight_scale; the engine's own is 1).
        /// Never 0: render prep (0x1B919E) then makes no point-light shadow atlas for the view but still sets up the
        /// scene's point-light shadow view (scene+0x388) with it, and the pass set-up reads the missing atlas
        /// (0x3F26FE -> 0x43FF2D, read 0x1C) -- the live doorway crash of every run since 2026-10-15 (the interior's
        /// lights cast shadows). Clamped to 0.05 and up.</summary>
        private static float PointlightScale = 0.25f;
        private static string QuadShader = "";   // "" keeps the default material's own shader ("no_shading" froze the game)
        private static bool Quads = true;
        private static float NavMargin = 0.45f;   // a walker stops ~0.3 m short of where the navmesh probe still finds a face
        // The doorway's look without the live view (DoorwayLooks): "still" (the room's captured still, else the warm
        // gradient), "warm" (the gradient only), "dark" (the old black). Glows are self-illumination strengths.
        private static string Doorway = "still";
        private static float StillGlow = 1.0f, WarmGlow = 0.8f, DayGlow = 0.5f, NightGlow = 0.05f, StillVignette = 0.55f;
        private static float StillEyeBack = 3.0f, StillEyeHeight = 1.65f, StillSettle = 1.5f;
        // The picture lies on the door's own face (DoorFace: measured with a grid of rays), covering the native door
        // shut in the building's mesh; face=0 puts it back on a plain rectangle at the portal plane.
        private static bool Faces = true;
        private static float FaceCell = 0.08f, FaceStep = 0.03f;
        // The invisible _barrier_passage_* bodies stop the player before the door (town_EN1's dungeon: 1.1 m short):
        // the plane goes BarrierMargin in front of them.
        private static float BarrierMargin = 0.55f;
        // After a crossing the native camera snaps in when its wall collision comes back: eased by CameraEaseStep m a
        // frame for CameraEaseSeconds, and the first CameraTraceFrames frames logged.
        private static float CameraEaseStep = 0.2f, CameraEaseSeconds = 1.5f;
        // The live window (doorway_live=1): each frame the camera has moved LiveStep m, the active doorway's picture is
        // re-projected as if it hung LiveDepth m behind the door (the room's far wall) -- it slides against the door's
        // edges as the viewer moves, as a real room would; the street seen from inside as if DayDepth m out (the
        // horizon stays at eye height). The still's fire and candles flicker by LiveFlicker.
        private static bool LiveWindow = false;   // portal.txt doorway_live=1
        private static float LiveDepth = 4f, DayDepth = 30f, LiveStep = 0.03f, LiveRange = 20f, LiveFlicker = 0.05f;
        public int LiveRebuilds { get; private set; }
        public static bool LiveOn => LiveWindow;
        public string LastLive { get; private set; } = "";
        private static int CameraTraceFrames = 45;
        // A doorway something stops the player short of (town_EN1's dungeon: 0.57 m before the plane, not the passage's
        // barrier -- that begins at the passage): pushing into it within StuckReach m, facing it, without moving for
        // StuckSeconds crosses all the same.
        // Progress is measured towards the plane only: a player sliding along a jamb or a flush door's wall while he
        // pushes moved more than 3 cm a frame sideways and never counted as stopped (town_EN1's lord's hall: 0.29 m
        // short for 20 s, portal run 20261022_164244). Sideways he may be StuckSide m off the doorway's middle.
        private static float StuckReach = 1.2f, StuckSeconds = 0.35f, StuckSide = 0.5f;
        /// <summary>Tests: the scripted walk pushes forward (the player's input vector is the controller's).</summary>
        internal static bool TestPush;
        private float _stuckFor;
        private float _stuckY = float.NaN;   // the nearest to the plane the player got while pushing
        public int StuckCrossings { get; private set; }

        private InteriorLoader _loader;
        private readonly Dictionary<string, Pair> _pairs = new Dictionary<string, Pair>();
        internal IEnumerable<Pair> Pairs => _pairs.Values;   // (tests)
        private Pair _active;                      // the door the player is at (or in)
        private float _prevLocalY = float.NaN;     // the player's side of the active plane last tick
        private bool _prevInside;
        private float _cameraFree;                 // seconds left with the camera's collision off (just crossed)
        private bool _lightSwitch;                 // the lighting changes once the camera is through too
        private InteriorScene _lightPending;       // ... to this interior's (null: back to the world's)

        // The doorway view.
        private Texture _rt;
        private SceneView _view;
        private Camera _cam;
        private Material _material;
        private bool _viewOn;

        /// <summary>Stats for tests and logs.</summary>
        public int Crossings { get; private set; }
        public double LastCrossMs { get; private set; }
        public string LastCross { get; private set; }
        public bool ViewEnabled => _viewOn;
        public bool CameraRemapped { get; private set; }
        public int RemappedFrames { get; private set; }
        internal Pair Active => _active;
        /// <summary>Tests: this door is the active one whenever the player is near it.</summary>
        internal InteriorLocation Focus;

        /// <summary>Agents walking through a door (AI): where they are going on the other side.</summary>
        private sealed class Walker
        {
            public Agent Agent;
            public Pair Pair;
            public bool Inward;
            public Vec3 After;
            public float LastY = float.NaN;
            public bool Crossed;
            public Action<Agent> Done;
        }

        private readonly List<Walker> _walkers = new List<Walker>();
        // Pockets shown for a walker (no door of the player's showing them), and when a walker last used each: hidden
        // again a minute after the last one, unless a door or the player has them by then.
        private readonly Dictionary<InteriorLoader.Pocket, float> _walkerShown = new Dictionary<InteriorLoader.Pocket, float>();

        private void SweepWalkerPockets()
        {
            if (_walkerShown.Count == 0) return;
            float now = Mission.CurrentTime;
            foreach (var kv in _walkerShown.ToList())
            {
                InteriorLoader.Pocket pk = kv.Key;
                if (_walkers.Any(w => w.Pair.Pocket == pk)) { _walkerShown[pk] = now; continue; }
                if (now - kv.Value < 60f) continue;
                _walkerShown.Remove(pk);
                if (pk.Shown && _active?.Pocket != pk && _loader.Inside != pk) _loader.SetShown(pk, false);
            }
        }

        public static void Register(Mission mission)
        {
            ReadSettings();
            if (!Enabled) return;
            mission.AddMissionBehavior(new PortalDoors());
            Patch();
        }

        public static bool Enabled { get; private set; } = true;

        private static void ReadSettings()
        {
            string file = Path.Combine(ModulePaths.Own, "portal.txt");
            if (!File.Exists(file)) return;
            foreach (string raw in File.ReadAllLines(file))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq < 0) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                float f = float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ? x : float.NaN;
                bool b = v == "1" || v == "true" || v == "on";
                switch (k)
                {
                    case "enabled": Enabled = b; break;
                    case "clearance": if (!float.IsNaN(f)) Clearance = f; break;
                    case "width": if (!float.IsNaN(f)) ApertureW = f; break;
                    case "height": if (!float.IsNaN(f)) ApertureH = f; break;
                    case "radius": if (!float.IsNaN(f)) ActiveRadius = f; break;
                    case "far": if (!float.IsNaN(f)) ViewFar = f; break;
                    case "rt_width": if (!float.IsNaN(f)) RtWidth = (int)f; break;
                    case "rt_height": if (!float.IsNaN(f)) RtHeight = (int)f; break;
                    case "render_order": if (!float.IsNaN(f)) RenderOrder = (int)f; break;
                    case "live_view": LiveView = b; break;
                    case "shadows": ViewShadows = b; break;
                    case "postfx": ViewPostfx = b; break;
                    case "leaf": Leaf = b; break;
                    case "leaf_prefab": LeafPrefab = v; break;
                    case "view_mode": ViewMode = v; break;
                    case "view_scene": ViewScene = v; break;
                    case "pointlight_scale": if (!float.IsNaN(f)) PointlightScale = Math.Max(0.05f, f); break;
                    case "shader": QuadShader = v == "default" ? "" : v; break;
                    case "quads": Quads = b; break;
                    case "nav_margin": if (!float.IsNaN(f)) NavMargin = f; break;
                    case "doorway": Doorway = v; break;
                    case "still_glow": if (!float.IsNaN(f)) StillGlow = f; break;
                    case "warm_glow": if (!float.IsNaN(f)) WarmGlow = f; break;
                    case "day_glow": if (!float.IsNaN(f)) DayGlow = f; break;
                    case "night_glow": if (!float.IsNaN(f)) NightGlow = f; break;
                    case "still_vignette": if (!float.IsNaN(f)) StillVignette = f; break;
                    case "still_eye_back": if (!float.IsNaN(f)) StillEyeBack = f; break;
                    case "still_eye_height": if (!float.IsNaN(f)) StillEyeHeight = f; break;
                    case "still_settle": if (!float.IsNaN(f)) StillSettle = f; break;
                    case "face": Faces = b; break;
                    case "face_cell": if (!float.IsNaN(f)) FaceCell = f; break;
                    case "face_step": if (!float.IsNaN(f)) FaceStep = f; break;
                    case "barrier_margin": if (!float.IsNaN(f)) BarrierMargin = f; break;
                    case "camera_ease_step": if (!float.IsNaN(f)) CameraEaseStep = f; break;
                    case "camera_ease_seconds": if (!float.IsNaN(f)) CameraEaseSeconds = f; break;
                    case "camera_trace": if (!float.IsNaN(f)) CameraTraceFrames = (int)f; break;
                    case "stuck_reach": if (!float.IsNaN(f)) StuckReach = f; break;
                    case "stuck_seconds": if (!float.IsNaN(f)) StuckSeconds = f; break;
                    case "doorway_live": LiveWindow = b; break;
                    case "live_depth": if (!float.IsNaN(f)) LiveDepth = f; break;
                    case "live_day_depth": if (!float.IsNaN(f)) DayDepth = f; break;
                    case "live_step": if (!float.IsNaN(f)) LiveStep = f; break;
                    case "live_range": if (!float.IsNaN(f)) LiveRange = f; break;
                    case "live_flicker": if (!float.IsNaN(f)) LiveFlicker = f; break;
                }
            }
        }

        public override void AfterStart()
        {
            Current = this;
            _loader = Mission.GetMissionBehavior<InteriorLoader>();
            Log.Info($"portal doors: on (clearance {Clearance:F2} m, aperture {ApertureW:F1} x {ApertureH:F1} m, live view {(LiveView ? $"{RtWidth}x{RtHeight}, shadows {ViewShadows}, postfx {ViewPostfx}" : $"off: doorway {Doorway}")})");
        }

        protected override void OnEndMission() => Shutdown();

        public override void OnRemoveBehavior()
        {
            Shutdown();
            base.OnRemoveBehavior();
        }

        private void Shutdown()
        {
            if (Current == this) Current = null;
            EndCapture(false, "the mission ended");
            DoorwayLooks.Clear();
            try
            {
                _view?.SetEnable(false);
                _view?.ClearAll(false, false);
                if (_tableau != null)
                {
                    _tableau.SetContinuousRendering(false);
                    _tableau.SetDeleteAfterRendering(true);
                }
                else _rt?.Release();
            }
            catch (Exception)
            {
            }
            _view = null;
            _rt = null;
        }

        public override void OnMissionTick(float dt)
        {
            if (_loader == null || Interiors.Loader != _loader) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e) { Log.Info($"portal doors: tick failed: {e.GetType().Name}: {e.Message} at {e.StackTrace?.Replace("\r", "").Replace("\n", " | ")}"); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Tick(float dt)
        {
            Agent me = Mission.MainAgent;
            if (_cameraFree > 0f) _cameraFree -= dt;
            CaptureTick(dt);
            CopyOwnPieces();
            WalkersStep();
            if (me == null || !me.IsActive()) return;
            InteriorLoader.Pocket inside = _loader.Inside;

            // Which door: the one the player is in, else the nearest ready one within ActiveRadius.
            Pair want = null;
            if (inside != null) want = PairOf(inside);
            else if (Focus != null && _loader.FindPocket(Focus.Settlement, Focus.Location) is InteriorLoader.Pocket fp && fp.Ready && !fp.InBuilding &&
                     (Focus.Door.AsVec2 - me.Position.AsVec2).Length < ActiveRadius) want = PairOf(fp);
            else
            {
                float best = ActiveRadius;
                foreach (InteriorLoader.Pocket pk in _loader.Pockets)
                {
                    if (!pk.Ready || pk.InBuilding || !pk.Location.HasDoor || pk.Scene.Exit == null) continue;   // (a room in its building: the door's step, InBuildings)
                    float d = (pk.Location.Door.AsVec2 - me.Position.AsVec2).Length;
                    if (d < best && Math.Abs(pk.Location.Door.z - me.Position.z) < 6f) { best = d; want = PairOf(pk); }
                }
            }
            if (want != _active) Activate(want);
            if (_lightSwitch && (_active == null || _sinceCross.Elapsed.TotalSeconds > 3)) SwitchLight();
            if (_active == null) return;
            if ((_dayCheck -= dt) <= 0f) { _dayCheck = 2f; Daylight(_active); SweepWalkerPockets(); }

            // The leaf swings open as the player comes near (and shuts behind them once they are well away).
            float near = inside != null ? -_active.I.TransformToLocal(me.Position).y : -_active.E.TransformToLocal(me.Position).y;
            // A door the player may not go through (InteriorAccess) stays shut, and its doorway takes him nowhere.
            bool barred = inside == null && !InteriorAccess.Check(_active.Pocket.Location.Settlement, _active.Pocket.Location.Location).Allowed;
            float target = near < 4.5f && !barred ? 1f : 0f;
            // Shut (the player beyond 4.5 m, the leaf closed) or barred, the doorway shows the settlement's own door: no
            // picture of the room and no leaf of ours over it. Shown from 25 m (the active door's range) they came and
            // went over the native doors as the nearest door changed walking past -- "buildings pop in and out" -- and
            // the lord's hall was seen through its closed door past the guards barring it (playtest 2026-10-21). Now the
            // leaf and the room behind it appear only as the door swings open.
            bool hideOut = barred || (inside == null && target <= 0f && _active.Open <= 0f);
            if (hideOut != _active.OutHidden)
            {
                _active.OutHidden = hideOut;
                _active.QuadE?.SetVisibilityExcludeParents(!hideOut);
                _active.Leaf?.SetVisibilityExcludeParents(!hideOut);
            }
            Vec3 sound = (inside != null ? _active.I : _active.E).origin + new Vec3(0f, 0f, 1.2f);
            if (target > 0f && !_active.Sounded)
            {
                _active.Sounded = true;
                SoundManager.StartOneShotEvent("event:/mission/movement/foley/door_open", in sound);
            }
            float was = _active.Open;
            _active.Open = MathF.Clamp(_active.Open + (target > _active.Open ? dt * 1.6f : -dt * 0.8f), 0f, 1f);
            if (was > 0f && _active.Open <= 0f && target <= 0f)
            {
                _active.Sounded = false;
                SoundManager.StartOneShotEvent("event:/mission/movement/foley/door_close", in sound);
            }
            PlaceLeaf(_active);

            // The player crossing a plane.
            bool isIn = inside == _active.Pocket;
            float y = isIn ? _active.I.TransformToLocal(me.Position).y : _active.E.TransformToLocal(me.Position).y;
            Vec3 local = isIn ? _active.I.TransformToLocal(me.Position) : _active.E.TransformToLocal(me.Position);
            bool within = Math.Abs(local.x) < _active.W * 0.5f + 0.1f && local.z > -1.2f && local.z < 1.6f;
            // Back through the door just after coming through needs a real step (a drift at the plane is not one).
            bool settled = _sinceCross.Elapsed.TotalSeconds > 0.4 || !_sinceCross.IsRunning || _prevLocalY < -0.1f;
            // Stopped short, pushing into the doorway: through all the same.
            MatrixFrame stuckPlane = isIn ? _active.I : _active.E;
            bool pushing = (TestPush || me.MovementInputVector.y > 0.5f) && Vec2.DotProduct(me.LookDirection.AsVec2.Normalized(), stuckPlane.rotation.f.AsVec2) > 0.5f;
            bool stuck = false;
            bool nearAxis = Math.Abs(local.x) < _active.W * 0.5f + StuckSide && local.z > -1.2f && local.z < 1.6f;
            if (nearAxis && settled && y < 0f && y > -StuckReach && pushing)
            {
                if (float.IsNaN(_stuckY) || y > _stuckY + 0.03f) { _stuckY = y; _stuckFor = 0f; }
                else if ((_stuckFor += dt) >= StuckSeconds) stuck = true;
            }
            else { _stuckFor = 0f; _stuckY = float.NaN; }
            if (stuck)
            {
                StuckCrossings++;
                // The crossing plane comes back to where the player was stopped (5 cm behind them), so this crossing and
                // every later one at this door map without a gap (a jump of the gap's length otherwise).
                float back = y - 0.05f;
                if (isIn) { _active.I = Shifted(_active.I, back); _active.LearnedI = true; }
                else { _active.E = Shifted(_active.E, back); _active.LearnedE = true; }
                Log.Info($"portal doors: stopped {-y:F2} m short of {_active.Key}'s {(isIn ? "exit" : "street")} doorway, pushing: its crossing plane moved {-back:F2} m back, through");
                _stuckFor = 0f;
                _stuckY = float.NaN;
                within = true;   // (pushing near the doorway's middle: through, even a step to the side of it)
                _prevLocalY = -0.01f;
                y = 0f;
            }
            if (_prevInside == isIn && !float.IsNaN(_prevLocalY) && _prevLocalY < 0f && y >= 0f && within && settled &&
                (isIn || InteriorAccess.TryPass(_active.Pocket.Location.Settlement, _active.Pocket.Location.Location)))
            {
                Cross(me, _active, !isIn);
                isIn = !isIn;
                y = isIn ? _active.I.TransformToLocal(me.Position).y : _active.E.TransformToLocal(me.Position).y;
            }
            _prevLocalY = y;
            _prevInside = isIn;
        }

        // ---- doors ---------------------------------------------------------------------------------------------

        private Pair PairOf(InteriorLoader.Pocket pk)
        {
            string key = pk.Location.Settlement + "/" + pk.Location.Location + "/" + pk.Scene.Name;
            if (_pairs.TryGetValue(key, out Pair p) && p.Pocket == pk) return p;
            if (BattleSettings.PortalPairsRelease) ReleaseStalePairs();
            p = Build(pk);
            if (p != null) _pairs[key] = p;
            return p;
        }

        /// <summary>portal_pairs_release: the doors whose room was unloaded (the town left) lose their doorway quads and leaf,
        /// and their pair (which held the old room's whole pocket); a visit again builds new ones. Before, every visit's
        /// pairs were replaced in the dictionary with their entities left hidden in the world scene.</summary>
        private void ReleaseStalePairs()
        {
            var live = new HashSet<InteriorLoader.Pocket>(_loader.Pockets);
            foreach (string key in _pairs.Keys.ToList())
            {
                Pair p = _pairs[key];
                if (live.Contains(p.Pocket) || p == _active || _walkers.Any(w => w.Pair == p)) continue;
                foreach (GameEntity e in new[] { p.QuadE, p.QuadI, p.Leaf }) { try { if (e != null && e.Scene != null) e.Remove(0); } catch (Exception) { } }
                p.QuadE = p.QuadI = p.Leaf = null;
                p.MeshE = p.MeshI = null;
                _pairs.Remove(key);
            }
        }

        /// <summary>The portal planes of a door: each a Clearance in front of whatever blocks a walker going through
        /// the passage (the door's surface), at the navmesh's height.</summary>
        private Pair Build(InteriorLoader.Pocket pk)
        {
            InteriorLocation l = pk.Location;
            InteriorMarker exit = pk.Scene.Exit;
            if (exit == null || !l.HasDoor) return null;
            bool wasShown = pk.Shown;
            if (!wasShown) _loader.SetShown(pk, true);       // bodies of hidden pieces may not answer rays
            Vec3 fE = new Vec3(l.DoorForward.x, l.DoorForward.y, 0f).NormalizedCopy();
            Vec3 fI = pk.Frame.rotation.TransformToParent(new Vec3(-MathF.Sin(exit.RotZ), MathF.Cos(exit.RotZ), 0f));
            fI = new Vec3(fI.x, fI.y, 0f).NormalizedCopy();
            Vec3 oI = pk.Frame.TransformToParent(exit.Local);
            float sE = Surface(l.Door, fE), sI = Surface(oI, fI);
            float rE = NavReach(l.Door, fE, sE), rI = NavReach(oI, fI, sI);
            float bE = BarrierDepth(l.Door, fE), bI = BarrierDepth(oI, fI);
            var p = new Pair
            {
                Pocket = pk,
                E = PlaneFrame(l.Door, fE, Math.Min(Math.Min(sE - Clearance, rE - NavMargin), bE - BarrierMargin)),
                I = PlaneFrame(oI, fI, Math.Min(Math.Min(sI - Clearance, rI - NavMargin), bI - BarrierMargin)),
                W = ApertureW,
                H = ApertureH,
                SurfaceE = Clearance,
                SurfaceI = Clearance,
            };
            p.FaceFrameE = p.E;
            p.FaceFrameI = p.I;
            var faceWatch = System.Diagnostics.Stopwatch.StartNew();
            p.FaceE = MeasureFace(p.E, p.W, p.H);
            p.FaceI = MeasureFace(p.I, p.W, p.H);
            if (!wasShown && _loader.Inside != pk) _loader.SetShown(pk, false);
            Log.Info($"portal doors: {p.Key} faces in {faceWatch.Elapsed.TotalMilliseconds:F0} ms -- outside {p.FaceE}; inside {p.FaceI}");
            Log.Info($"portal doors: {p.Key} ({pk.Scene.Name}): door surface {sE:F2} m beyond the passage outside (navmesh to {rE:F2}, barrier at {(bE < 9f ? bE.ToString("F2") : "none")}), " +
                     $"{sI:F2} m inside (navmesh to {rI:F2}, barrier at {(bI < 9f ? bI.ToString("F2") : "none")}); " +
                     $"planes at ({p.E.origin.x:F1},{p.E.origin.y:F1},{p.E.origin.z:F1}) and ({p.I.origin.x:F1},{p.I.origin.y:F1},{p.I.origin.z:F1}), turn {p.InYaw * 180f / MathF.PI:F0} deg");
            return p;
        }

        /// <summary>The distance along f from o to the nearest thing a walker would bump into in the doorway (rays at
        /// three heights and three offsets), or Clearance if nothing is within 2.5 m (an open archway).</summary>
        private float Surface(Vec3 o, Vec3 f)
        {
            Vec3 right = new Vec3(f.y, -f.x, 0f);
            float best = float.MaxValue;
            foreach (float h in new[] { 0.6f, 1.1f, 1.7f })
            {
                foreach (float lat in new[] { -0.45f, 0f, 0.45f })
                {
                    Vec3 from = o + new Vec3(0f, 0f, h) + right * lat - f * 0.8f;
                    Vec3 to = from + f * 3.3f;
                    if (Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForAgent | BodyFlags.OnlyCollideWithRaycast))
                        best = Math.Min(best, dist - 0.8f);
                }
            }
            if (best == float.MaxValue) return Clearance;
            return Math.Max(best, Clearance - 0.6f);
        }

        /// <summary>Where along f from o the passage's invisible barrier begins (a _barrier_* body: the player's agent
        /// stops at it; the door rays start inside it, so they miss it), or 10 if there is none. Rays from 3 m out.</summary>
        private float BarrierDepth(Vec3 o, Vec3 f)
        {
            Vec3 right = new Vec3(f.y, -f.x, 0f);
            float best = 10f;
            foreach (float h in new[] { 0.5f, 1.0f, 1.5f })
            {
                foreach (float lat in new[] { -0.3f, 0f, 0.3f })
                {
                    Vec3 from = o + new Vec3(0f, 0f, h) + right * lat - f * 3f;
                    Vec3 to = from + f * 4f;
                    if (!Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, out WeakGameEntity hit, 0.01f, BodyFlags.None)) continue;
                    if (IsBarrier(hit)) best = Math.Min(best, dist - 3f);
                }
            }
            return best;
        }

        private static bool IsBarrier(WeakGameEntity e)
        {
            for (int i = 0; i < 4 && e.IsValid; i++, e = e.Parent)
            {
                string n = e.Name ?? "";
                if (n.IndexOf("barrier", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if ((e.BodyFlag & (BodyFlags.Barrier | BodyFlags.Barrier3D)) != 0) return true;
            }
            return false;
        }

        /// <summary>Where a doorway's picture goes: the face of the door shut in the building's mesh, seen from the
        /// portal plane. A grid of rays (FaceCell apart, 4.8 x 5.2 m) along the plane's f; the face is the cells joined to
        /// the doorway's centre whose depth steps by under FaceStep from cell to cell (a door leaf is flat; its frame,
        /// jambs and arch stand out). A face that runs off the grid (a door flush with its wall), a small one, or none (an
        /// open archway) gives the plain rectangle at the plane.</summary>
        internal sealed class DoorFace
        {
            public bool Measured;                 // false: the plain rectangle
            public bool AtDepth;                  // the plain rectangle, but on the door (a flush door: Depth is its surface)
            // Where the picture lies: 8 cm in front of the door, over its ring and studs (at 2 cm the tavern's exit door
            // showed its ring through the daylight: playtest 2026-10-21).
            public float Y => Measured || AtDepth ? Depth - 0.08f : 0.01f;
            public float X0, X1, Z0, Z1;          // in the plane's frame (x along s, z up)
            public float Depth;                   // how far behind the plane the face is
            public float Cell;
            public List<(int Row, int From, int To)> Runs = new List<(int, int, int)>();
            public int GridX0;                    // grid column of x = 0
            public string Why = "";
            public float W => X1 - X0;
            public float H => Z1 - Z0;
            public override string ToString() => Measured
                ? $"the door's face {W:F2} x {H:F2} m, {Depth:F2} m behind the plane, {Runs.Count} runs"
                : $"rectangle ({Why})";
        }

        private DoorFace MeasureFace(MatrixFrame plane, float w, float h)
        {
            var face = new DoorFace { X0 = -w / 2, X1 = w / 2, Z0 = 0f, Z1 = h, Depth = -0.01f, Cell = FaceCell };
            if (!Faces) { face.Why = "face=0"; return face; }
            float c = FaceCell;
            int nx = (int)(4.8f / c) + 1, nz = (int)(5.2f / c) + 1, cx = nx / 2;
            face.GridX0 = cx;
            var d = new float[nx, nz];
            Vec3 f = plane.rotation.f;
            for (int i = 0; i < nx; i++)
                for (int k = 0; k < nz; k++)
                {
                    Vec3 from = plane.TransformToParent(new Vec3((i - cx) * c, -0.3f, 0.04f + k * c));
                    d[i, k] = Mission.Scene.RayCastForClosestEntityOrTerrain(from, from + f * 3.3f, out float dist, 0.01f,
                        BodyFlags.CommonCollisionExcludeFlagsForAgent | BodyFlags.OnlyCollideWithRaycast | BodyFlags.Barrier | BodyFlags.Barrier3D)
                        ? dist - 0.3f : float.NaN;
                }
            // The seed: the doorway's middle at chest height.
            int si = cx, sk = (int)((1.2f - 0.04f) / c);
            if (float.IsNaN(d[si, sk]) || d[si, sk] > 2.5f) { face.Why = "open: nothing at the doorway's middle"; return face; }
            var inFace = new bool[nx, nz];
            var queue = new Queue<(int, int)>();
            queue.Enqueue((si, sk));
            inFace[si, sk] = true;
            float seed = d[si, sk];
            bool spilled = false;
            int count = 0, minI = si, maxI = si, minK = sk, maxK = sk;
            while (queue.Count > 0)
            {
                (int i, int k) = queue.Dequeue();
                count++;
                minI = Math.Min(minI, i); maxI = Math.Max(maxI, i); minK = Math.Min(minK, k); maxK = Math.Max(maxK, k);
                if (i == 0 || i == nx - 1 || k == nz - 1) spilled = true;
                foreach ((int di, int dk) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int a = i + di, b = k + dk;
                    if (a < 0 || b < 0 || a >= nx || b >= nz || inFace[a, b] || float.IsNaN(d[a, b])) continue;
                    if (Math.Abs(d[a, b] - d[i, k]) > FaceStep || Math.Abs(d[a, b] - seed) > 0.25f) continue;
                    inFace[a, b] = true;
                    queue.Enqueue((a, b));
                }
            }
            if (spilled)
            {
                // A door flush with its wall: the plain rectangle, but on the door itself (not hanging at the plane).
                face.Why = "the face runs into the wall (a flush door): the rectangle on the door";
                face.AtDepth = seed < 1.6f;
                face.Depth = seed;
                return face;
            }
            if (count * c * c < 1.2f) { face.Why = $"small ({count * c * c:F2} m2)"; return face; }
            float sum = 0f;
            for (int i = minI; i <= maxI; i++)
                for (int k = minK; k <= maxK; k++)
                    if (inFace[i, k]) sum += d[i, k];
            face.Measured = true;
            face.Depth = sum / count;
            face.X0 = (minI - cx - 0.5f) * c;
            face.X1 = (maxI - cx + 0.5f) * c;
            face.Z0 = Math.Max(0f, 0.04f + (minK - 0.5f) * c);
            face.Z1 = 0.04f + (maxK + 0.5f) * c;
            for (int k = minK; k <= maxK; k++)
            {
                int run = -1;
                for (int i = minI; i <= maxI + 1; i++)
                {
                    bool on = i <= maxI && inFace[i, k];
                    if (on && run < 0) run = i;
                    else if (!on && run >= 0) { face.Runs.Add((k, run, i - 1)); run = -1; }
                }
            }
            return face;
        }

        /// <summary>How far along f from o the navmesh reaches (AI walkers stay on it), up to the door's surface.</summary>
        private float NavReach(Vec3 o, Vec3 f, float surface)
        {
            float reach = -1f;
            for (float d = -1f; d <= surface + 0.05f; d += 0.05f)
            {
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, o + f * d + new Vec3(0f, 0f, 0.4f), true);
                if (face.IsValid()) reach = d;
                else if (reach > -1f) break;
            }
            return reach < -0.9f ? surface : reach;
        }

        private static MatrixFrame Shifted(MatrixFrame plane, float along)
        {
            plane.origin += plane.rotation.f * along;
            return plane;
        }

        private MatrixFrame PlaneFrame(Vec3 o, Vec3 f, float along)
        {
            Vec3 at = o + f * along;
            float nz = new WorldPosition(Mission.Scene, at + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
            at.z = float.IsNaN(nz) || Math.Abs(nz - o.z) > 1.5f ? o.z : nz;
            var m = MatrixFrame.Identity;
            m.origin = at;
            m.rotation.f = f;
            m.rotation.u = new Vec3(0f, 0f, 1f);
            m.rotation.s = new Vec3(f.y, -f.x, 0f);
            return m;
        }

        private void Activate(Pair p)
        {
            if (_active != null)
            {
                SetDoorVisible(_active, false);
                if (_loader.Inside != _active.Pocket && _active.Pocket.Shown && !_walkers.Any(w => w.Pair.Pocket == _active.Pocket))
                    _loader.SetShown(_active.Pocket, false);
                _active.Sounded = false;
                _active.Open = 0f;
            }
            _active = p;
            _prevLocalY = float.NaN;
            if (p == null)
            {
                EnableView(false);
                return;
            }
            if (!p.Pocket.Shown) _loader.SetShown(p.Pocket, true);
            EnsureView();
            FillOwnScene(p.Pocket);
            EnsureQuads(p);
            SetDoorVisible(p, true);
            Log.Info($"portal doors: at {p.Key}");
        }

        private void SetDoorVisible(Pair p, bool on)
        {
            p.OutHidden = false;    // (the tick hides a shut or barred door's picture again)
            p.QuadE?.SetVisibilityExcludeParents(on);
            p.QuadI?.SetVisibilityExcludeParents(on);
            p.Leaf?.SetVisibilityExcludeParents(on);
        }

        // ---- crossing ---------------------------------------------------------------------------------------------

        private void Cross(Agent me, Pair p, bool inward)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            Vec3 from = me.Position;
            Vec3 to = inward ? p.In(from) : p.Out(from);
            // 8 cm on past the far plane, so standing at the doorway does not flip back and forth.
            MatrixFrame farPlane = inward ? p.I : p.E;
            float past = farPlane.TransformToLocal(to).y;
            if (past > -0.08f) to -= farPlane.rotation.f * (past + 0.08f);
            Vec3 look = inward ? p.InDir(me.LookDirection) : p.OutDir(me.LookDirection);
            Vec2 move = (inward ? p.InDir(me.GetMovementDirection().ToVec3()) : p.OutDir(me.GetMovementDirection().ToVec3())).AsVec2;
            float yaw = inward ? p.InYaw : -p.InYaw;
            me.TeleportToPosition(to);
            me.LookDirection = look;
            if (move.LengthSquared > 1e-4f) me.SetMovementDirection(move.Normalized());
            MapCamera(p, inward, yaw);
            // The scene's lighting is one for every view: it changes once the camera itself is through (until then the
            // camera still draws the side the player came from).
            if (inward) _loader.CrossedIn(p.Pocket, light: false);
            else _loader.CrossedOut(light: false);
            _lightPending = inward ? p.Pocket.Scene : null;
            _lightSwitch = true;
            _cameraFree = 4f;
            _sinceCross.Restart();
            _easeDist = -1f;
            _easeOff = Vec3.Invalid;   // (the crossing turns the camera with the player: a new start)
            _traceLeft = CameraTraceFrames;
            Crossings++;
            LastCrossMs = w.Elapsed.TotalMilliseconds;
            LastCross = $"{p.Key} {(inward ? "in" : "out")}";
            Log.Info($"portal doors: crossed {(inward ? "into" : "out of")} {p.Key} in {LastCrossMs:F2} ms -- ({from.x:F2},{from.y:F2},{from.z:F2}) -> ({to.x:F2},{to.y:F2},{to.z:F2}), turned {yaw * 180f / MathF.PI:F0} deg");
        }

        private static FieldInfo _fTarget, _fSpeed, _fSpecialTarget, _fSpecialCurrent;

        /// <summary>The camera's own state goes through the door with the player: its bearing turns by M's yaw and its
        /// smoothed target (and speed) is carried by M, so it does not sweep 400 m through the sky.</summary>
        private static void MapCamera(Pair p, bool inward, float yaw)
        {
            MissionScreen ms = Screen();
            if (ms == null) return;
            ms.CameraBearing = MBMath.WrapAngle(ms.CameraBearing + yaw);
            Type t = typeof(MissionScreen);
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            _fTarget = _fTarget ?? t.GetField("_cameraTarget", F);
            _fSpeed = _fSpeed ?? t.GetField("_cameraSpeed", F);
            _fSpecialTarget = _fSpecialTarget ?? t.GetField("_cameraSpecialTargetPositionToAdd", F);
            _fSpecialCurrent = _fSpecialCurrent ?? t.GetField("_cameraSpecialCurrentPositionToAdd", F);
            if (_fTarget != null)
            {
                var v = (Vec3)_fTarget.GetValue(ms);
                if (v.IsValid) _fTarget.SetValue(ms, inward ? p.In(v) : p.Out(v));
            }
            foreach (FieldInfo f in new[] { _fSpeed, _fSpecialTarget, _fSpecialCurrent })
            {
                if (f == null) continue;
                var v = (Vec3)f.GetValue(ms);
                f.SetValue(ms, inward ? p.InDir(v) : p.OutDir(v));
            }
            MatrixFrame cf = ms.CombatCamera.Frame;
            ms.CombatCamera.Frame = inward ? p.In(cf) : p.Out(cf);
        }

        private static MissionScreen Screen() => TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen;

        // ---- AI walkers -------------------------------------------------------------------------------------------

        /// <summary>Walks an agent through a door: to the door's plane, across it by M, then on to <paramref name="after"/>
        /// on the other side (which may be null: it stops just through the door).</summary>
        public bool WalkThrough(Agent a, string settlement, string location, bool inward, Vec3? after = null, Action<Agent> done = null)
        {
            InteriorLoader.Pocket pk = _loader?.FindPocket(settlement, location);
            if (a == null || pk == null || !pk.Ready) return false;
            Pair p = PairOf(pk);
            if (p == null) return false;
            MatrixFrame plane = inward ? p.E : p.I;
            if (!inward && !pk.Shown) { _loader.SetShown(pk, true); _walkerShown[pk] = Mission.CurrentTime; }   // walking out of a pocket: its navmesh under him
            Vec3 goal = plane.origin + plane.rotation.f * (NavMargin + 0.05f);   // the navmesh's edge: arriving short of it would stop before the plane
            var wp = new WorldPosition(Mission.Scene, UIntPtr.Zero, goal, false);
            a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
            Vec3 other = inward ? p.I.origin - p.I.rotation.f * 3f : p.E.origin - p.E.rotation.f * 3f;
            _walkers.RemoveAll(x => x.Agent == a);
            _walkers.Add(new Walker { Agent = a, Pair = p, Inward = inward, After = after ?? other, Done = done });
            return true;
        }

        public bool Walking(Agent a) => _walkers.Any(w => w.Agent == a && !w.Crossed);

        private void WalkersStep()
        {
            for (int i = _walkers.Count - 1; i >= 0; i--)
            {
                Walker w = _walkers[i];
                if (w.Agent == null || !w.Agent.IsActive()) { _walkers.RemoveAt(i); continue; }
                MatrixFrame plane = w.Inward ? w.Pair.E : w.Pair.I;
                Vec3 local = plane.TransformToLocal(w.Agent.Position);
                if (!float.IsNaN(w.LastY) && w.LastY < 0f && local.y >= 0f && Math.Abs(local.x) < w.Pair.W * 0.5f + 0.3f)
                {
                    // Into a pocket no door shows now: shown first, its navmesh under it (a hidden pocket's is parked far
                    // off: the townsman of portal run 20261022_164244 went into the hidden lord's hall and stood on
                    // nothing, never to walk out).
                    if (w.Inward && !w.Pair.Pocket.Shown) { _loader.SetShown(w.Pair.Pocket, true); _walkerShown[w.Pair.Pocket] = Mission.CurrentTime; }
                    else if (w.Inward && _walkerShown.ContainsKey(w.Pair.Pocket)) _walkerShown[w.Pair.Pocket] = Mission.CurrentTime;
                    Vec3 to = w.Inward ? w.Pair.In(w.Agent.Position) : w.Pair.Out(w.Agent.Position);
                    Vec3 look = w.Inward ? w.Pair.InDir(w.Agent.LookDirection) : w.Pair.OutDir(w.Agent.LookDirection);
                    w.Agent.TeleportToPosition(to);
                    w.Agent.LookDirection = look;
                    var wp = new WorldPosition(Mission.Scene, UIntPtr.Zero, w.After, false);
                    w.Agent.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                    w.Crossed = true;
                    Log.Info($"portal doors: agent {w.Agent.Name} crossed {(w.Inward ? "into" : "out of")} {w.Pair.Key}");
                    _walkers.RemoveAt(i);
                    w.Done?.Invoke(w.Agent);
                    continue;
                }
                w.LastY = local.y;
            }
        }

        // ---- the doorway view -------------------------------------------------------------------------------------

        private TableauView _tableau;
        private static Texture _depth;
        private int _callbacks;

        /// <summary>Diagnostics: the native view's pointer and the fields render prep's per-view set-up (0x3F2390) reads --
        /// +0x50 (byte), +0x58 (the depth target), +0xB9 (byte).</summary>
        private static string ViewFields(View v)
        {
            if (v == null) return "(no view)";
            try
            {
                IntPtr p = new IntPtr((long)v.Pointer.ToUInt64());
                return $"view {p.ToInt64():X}: +0x50 {System.Runtime.InteropServices.Marshal.ReadByte(p + 0x50)}, +0x58 {System.Runtime.InteropServices.Marshal.ReadIntPtr(p + 0x58).ToInt64():X}, +0xB9 {System.Runtime.InteropServices.Marshal.ReadByte(p + 0xB9)}";
            }
            catch (Exception e) { return "(read failed: " + e.Message + ")"; }
        }

        private void EnsureView()
        {
            if (_view != null || _rt != null || !LiveView) return;
            if (ViewMode == "tableau")
            {
                try
                {
                    _cam = Camera.CreateCamera();
                    _rt = TableauView.AddTableau("cwe_portal_rt", PortalRender, TableauScene(), RtWidth, RtHeight);
                    // The depth target before the first render (not only in the callback), and the view's fields logged:
                    // render prep reads [view+0x58] (the depth target) and crashed on null with it set in the callback.
                    if (_depth == null) _depth = Texture.CreateDepthTarget("cwe_portal_depth", RtWidth, RtHeight);
                    TableauView v0 = _rt?.TableauView;
                    if (v0 != null && _depth != null) v0.SetDepthTarget(_depth);
                    Log.Info("portal doors: tableau view after AddTableau " + ViewFields(v0));
                    Log.Info($"portal doors: doorway tableau added ({RtWidth}x{RtHeight}, shadows {ViewShadows}, postfx {ViewPostfx})");
                }
                catch (Exception e)
                {
                    Log.Info($"portal doors: doorway tableau failed ({e.GetType().Name}: {e.Message}) -- dark doorways");
                    _rt = null;
                    LiveView = false;
                }
                return;
            }
            try
            {
                _rt = Texture.CreateRenderTarget("cwe_portal_rt", RtWidth, RtHeight, false, false, false, true);
                _cam = Camera.CreateCamera();
                _view = SceneView.CreateSceneView();
                _view.SetScene(Mission.Scene);
                _view.SetRenderTarget(_rt);
                _view.SetAutoDepthTargetCreation(true);
                _view.SetSceneUsesShadows(ViewShadows);
                _view.SetRenderWithPostfx(ViewPostfx);
                _view.SetSceneUsesSkybox(true);
                _view.SetPointlightResolutionMultiplier(PointlightScale);
                _view.SetClearColor(0xFF000000u);
                _view.SetRenderOrder(RenderOrder);
                _view.SetCamera(_cam);
                _view.SetEnable(false);
                Log.Info($"portal doors: doorway view created ({RtWidth}x{RtHeight}, render order {RenderOrder})");
            }
            catch (Exception e)
            {
                Log.Info($"portal doors: doorway view failed ({e.GetType().Name}: {e.Message}) -- dark doorways");
                _view = null;
                LiveView = false;
            }
        }

        /// <summary>The tableau's render callback (as MapConversationTableau's): sets the view up and keeps it rendering.</summary>
        private void PortalRender(Texture sender, EventArgs e)
        {
            TableauView tv = sender.TableauView;
            if (tv == null) return;
            if (Current != this || Mission == null || Mission.Scene == null)
            {
                tv.SetContinuousRendering(false);
                tv.SetDeleteAfterRendering(true);
                return;
            }
            bool first = _tableau == null;
            _tableau = tv;
            // As native's tableaus (MapConversationTableau): the scene's postfx system first. Without it render prep builds
            // the view's postfx pass from a null object (Native+0x43FF2D via 0x3F2390 -> 0x43FEF0, [view+0x58]) -- the
            // live doorway's crash, with the world scene and with a scene of its own alike.
            Scene ts = TableauScene();
            ts.EnsurePostfxSystem();
            if (first) ts.ForceLoadResources(true);
            // The view's depth target ([view+0x58], View.SetDepthTarget 0x516B00): render prep's per-view set-up (0x3F2390)
            // builds its passes from it and our tableau had none -- the null read at Native+0x43FF2D.
            if (_depth == null)
            {
                _depth = Texture.CreateDepthTarget("cwe_portal_depth", RtWidth, RtHeight);
                Log.Info($"portal doors: doorway depth target {(_depth != null ? "made" : "NOT made")} ({RtWidth}x{RtHeight})");
            }
            if (_depth != null) tv.SetDepthTarget(_depth);
            if (_callbacks++ < 3) Log.Info($"portal doors: tableau callback {_callbacks}: " + ViewFields(tv));
            tv.SetRenderWithPostfx(ViewPostfx);
            if (ViewPostfx) tv.SetPostfxConfigParams(unchecked((int)0xFFFFFBFFu));
            tv.SetCamera(_cam);
            tv.SetScene(TableauScene());
            tv.SetSceneUsesSkybox(true);
            tv.SetSceneUsesShadows(ViewShadows);
            tv.SetSceneUsesContour(false);
            tv.SetPointlightResolutionMultiplier(PointlightScale);
            tv.SetDeleteAfterRendering(false);
            tv.SetContinuousRendering(true);
            tv.SetClearColor(0xFF000000u);
            tv.SetClearGbuffer(true);
            tv.DoNotClear(false);
            tv.SetDoNotRenderThisFrame(!_viewOn);
            if (first) Log.Info("portal doors: doorway tableau rendering");
        }

        private Material DoorwayMaterial()
        {
            if (_material != null) return _material;
            Material baseMat = Material.GetDefaultMaterial();
            Material m = baseMat.CreateCopy();
            Shader s = QuadShader.Length > 0 ? Shader.GetFromResource(QuadShader) : null;
            if (s != null) m.SetShader(s);
            if (_rt != null) m.SetTexture(Material.MBTextureType.DiffuseMap, _rt);
            _material = m;
            Log.Info($"portal doors: doorway material {(s != null ? QuadShader : "default shader")}, {(_rt != null ? "live" : "dark")}");
            return m;
        }

        private void EnsureQuads(Pair p)
        {
            if (p.QuadE == null && Quads)
            {
                // From the street: the room.
                Texture look = null;
                float glow = 0f;
                if (_rt == null && Doorway != "dark")
                {
                    look = Doorway == "still" ? DoorwayLooks.Still(p.Pocket.Scene.Name) : null;
                    if (look != null) { p.LookE = "still " + p.Pocket.Scene.Name; glow = StillGlow; }
                    else { look = DoorwayLooks.Warm; p.LookE = "warm"; glow = WarmGlow; }
                }
                else p.LookE = _rt != null ? "live" : "dark";
                p.QuadE = Quad(p.FaceFrameE, p.FaceE, look, glow, out p.MeshE);
                p.GlowE = glow;
                p.ColorE = p.MeshE?.Color ?? 0xFFFFFFFFu;
                p.LiveEyeE = Vec3.Invalid;
            }
            if (p.QuadI == null && Quads)
            {
                // From the room: the street.
                Texture look = _rt == null && Doorway != "dark" ? DoorwayLooks.Daylight : null;
                p.LookI = look != null ? "daylight" : _rt != null ? "live" : "dark";
                p.QuadI = Quad(p.FaceFrameI, p.FaceI, look, DayGlow, out p.MeshI);
                p.GlowI = DayGlow;
                p.LiveEyeI = Vec3.Invalid;
                Daylight(p);
            }
            if (p.Leaf == null && Leaf) p.Leaf = MakeLeaf(p);
            if (p.QuadE != null && p.QuadI != null && !p.Logged)
            {
                p.Logged = true;
                Log.Info($"portal doors: {p.Key} doorways: from outside {p.LookE}, from inside {p.LookI}{(DoorwayLooks.SelfLit ? "" : " (lit, not self-lit)")}");
            }
        }

        private float _dayCheck;

        /// <summary>The street seen from the room, in step with the hour: full daylight by day, a dim blue at night, warm
        /// at dawn and dusk.</summary>
        private static void Daylight(Pair p)
        {
            if (p?.MeshI == null || p.LookI != "daylight") return;
            float hour = 12f;
            try { if (TaleWorlds.CampaignSystem.Campaign.Current != null) hour = (float)TaleWorlds.CampaignSystem.CampaignTime.Now.CurrentHourInDay; }
            catch (Exception) { }
            float Smooth(float a, float b, float x) { float t = MathF.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
            float day = Smooth(4.5f, 7.5f, hour) * (1f - Smooth(17.5f, 20.5f, hour));
            float dusk = MathF.Max(0f, 1f - Math.Abs(day - 0.5f) * 2f);   // 1 halfway through dawn or dusk
            float r = 0.32f + 0.68f * day, g = 0.38f + 0.62f * day - 0.18f * dusk, b = 0.62f + 0.38f * day - 0.35f * dusk;
            uint C(float x) => (uint)MathF.Clamp(x * 255f, 0f, 255f);
            p.MeshI.Color = p.ColorI = 0xFF000000u | (C(r) << 16) | (C(g) << 8) | C(b);
            p.GlowI = NightGlow + (DayGlow - NightGlow) * day;
            if (DoorwayLooks.SelfLit) p.MeshI.SetVectorArgument(0f, 0f, 0f, p.GlowI);
        }

        /// <summary>A doorway quad 1 cm beyond its plane (so the far side's view, whose near plane is that plane, never
        /// draws it), uv (0,0) at the viewer's top left. With a look: its self-lit material, glowing by glow.</summary>
        private GameEntity Quad(MatrixFrame plane, DoorFace face, Texture look, float glow, out Mesh made)
        {
            Mesh mesh = Mesh.CreateMesh(true);
            UIntPtr lk = mesh.LockEditDataWrite();
            WriteFace(mesh, lk, face, (x, z) => new Vec2((x - face.X0) / face.W, (face.Z1 - z) / face.H));
            if (look != null)
            {
                mesh.SetMaterial(DoorwayLooks.MaterialFor(look));
                // Self-lit: the glow carries the picture (flicker off: x, y, z = 0). Lit fallback: the picture, dimmed.
                if (DoorwayLooks.SelfLit) { mesh.SetVectorArgument(0f, 0f, 0f, glow); mesh.Color = 0xFFFFFFFFu; }
                else mesh.Color = 0xFFB0A090u;
            }
            else
            {
                mesh.SetMaterial(DoorwayMaterial());
                if (_rt == null) mesh.Color = 0xFF000000u;
            }
            made = mesh;
            mesh.CullingMode = MBMeshCullingMode.None;
            mesh.ComputeTangents();
            mesh.RecomputeBoundingBox();
            mesh.UnlockEditDataWrite(lk);
            GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
            e.SetGlobalFrame(plane);
            e.AddMesh(mesh);
            e.SetVisibilityExcludeParents(false);
            return e;
        }

        /// <summary>The picture's strips: on a measured face 8 cm in front of it, one strip per run of cells (the door's
        /// own outline, arch and all); otherwise the plain rectangle 1 cm beyond the plane. uv(x, z) in the plane's frame.</summary>
        private static void WriteFace(Mesh mesh, UIntPtr lk, DoorFace face, Func<float, float, Vec2> uv)
        {
            Vec3 n = new Vec3(0f, -1f, 0f);
            float y = face.Y;
            void Rect(float x0, float x1, float z0, float z1)
            {
                int tl = mesh.AddFaceCorner(new Vec3(x0, y, z1), n, uv(x0, z1), uint.MaxValue, lk);
                int tr = mesh.AddFaceCorner(new Vec3(x1, y, z1), n, uv(x1, z1), uint.MaxValue, lk);
                int bl = mesh.AddFaceCorner(new Vec3(x0, y, z0), n, uv(x0, z0), uint.MaxValue, lk);
                int br = mesh.AddFaceCorner(new Vec3(x1, y, z0), n, uv(x1, z0), uint.MaxValue, lk);
                mesh.AddFace(tl, bl, br, lk);
                mesh.AddFace(tl, br, tr, lk);
            }
            if (face.Measured)
            {
                float c = face.Cell;
                foreach ((int row, int from, int to) in face.Runs)
                {
                    float z0 = Math.Max(face.Z0, 0.04f + (row - 0.5f) * c), z1 = Math.Min(face.Z1, 0.04f + (row + 0.5f) * c);
                    Rect((from - face.GridX0 - 0.5f) * c, (to - face.GridX0 + 0.5f) * c, z0, z1);
                }
            }
            else Rect(face.X0, face.X1, face.Z0, face.Z1);
        }

        // ---- the live window ----------------------------------------------------------------------------------------

        /// <summary>The live window (doorway_live): re-project the doorway the camera looks at for the camera's eye, as if
        /// its picture hung depth m behind the door's face. The still was captured from a viewer StillEyeBack m in front of
        /// the plane, in line with the face's middle, through the face: from that viewer the picture lies on the face as
        /// built; from anywhere else a point on the face shows what the ray from the eye through it meets at the picture's
        /// depth -- an affine map of the face (central projection between parallel planes), so per-vertex uvs are exact.
        /// The mesh is rewritten in place (ClearMesh, the same strips, new uvs) at most once per LiveStep m of eye
        /// movement, within LiveRange m of the door and in front of it.</summary>
        private void Relive(Pair p, bool inside, Vec3 eyeWorld)
        {
            if (!LiveWindow || p == null || _capture != null) return;
            Mesh mesh = inside ? p.MeshI : p.MeshE;
            DoorFace face = inside ? p.FaceI : p.FaceE;
            string look = inside ? p.LookI : p.LookE;
            if (mesh == null || face == null || look == "dark" || look == "live" || look == "") return;
            MatrixFrame plane = inside ? p.FaceFrameI : p.FaceFrameE;
            Vec3 e = plane.TransformToLocal(eyeWorld);
            float faceY = face.Y;
            float dE = faceY - e.y;
            if (dE < 0.15f || dE > LiveRange) return;
            Vec3 last = inside ? p.LiveEyeI : p.LiveEyeE;
            if (last.IsValid && (last - e).LengthSquared < LiveStep * LiveStep) return;
            if (inside) p.LiveEyeI = e; else p.LiveEyeE = e;
            float depth = Math.Max(0.2f, inside ? DayDepth : LiveDepth);
            // The capture's viewer (CaptureCamera): StillEyeBack in front of the plane, at the face's middle, eye height.
            float cx = (face.X0 + face.X1) / 2f;
            var v0 = new Vec3(cx, -StillEyeBack, Math.Min(StillEyeHeight, face.Z1 - 0.2f));
            float d0 = faceY - v0.y, k0 = (d0 + depth) / d0, k = (dE + depth) / dE;
            Vec2 Uv(float x, float z)
            {
                // The ray eye -> (x, faceY, z) at the picture's depth, back through the capture viewer onto the face.
                float qx = e.x + (x - e.x) * k, qz = e.z + (z - e.z) * k;
                float fx = v0.x + (qx - v0.x) / k0, fz = v0.z + (qz - v0.z) / k0;
                return new Vec2(MathF.Clamp((fx - face.X0) / face.W, 0.002f, 0.998f), MathF.Clamp((face.Z1 - fz) / face.H, 0.002f, 0.998f));
            }
            try
            {
                Material m = mesh.GetMaterial();
                mesh.ClearMesh();
                UIntPtr lk = mesh.LockEditDataWrite();
                WriteFace(mesh, lk, face, Uv);
                if (m != null) mesh.SetMaterial(m);
                mesh.ComputeTangents();
                mesh.RecomputeBoundingBox();
                mesh.UnlockEditDataWrite(lk);
                mesh.Color = inside ? p.ColorI : p.ColorE;
                if (DoorwayLooks.SelfLit) mesh.SetVectorArgument(0f, 0f, 0f, inside ? p.GlowI : p.GlowE);
                LiveRebuilds++;
                LastLive = $"{p.Key} {(inside ? "inside" : "outside")}: eye ({e.x:F2}, {dE:F2} m out, {e.z:F2}), depth {depth:F1} m";
            }
            catch (Exception ex)
            {
                LiveWindow = false;
                Log.Info($"portal doors: the live window failed ({ex.GetType().Name}: {ex.Message}) -- off");
            }
        }

        /// <summary>The still's fire and candles: the picture's brightness wavers a few percent (three incommensurate
        /// sines, 3-4 Hz), only for stills seen from the street.</summary>
        private void Flicker(Pair p)
        {
            if (!LiveWindow || LiveFlicker <= 0f || p?.MeshE == null || !p.LookE.StartsWith("still")) return;
            float t = Mission.CurrentTime;
            float w = 1f + LiveFlicker * (MathF.Sin(t * 7.3f) + 0.6f * MathF.Sin(t * 13.1f + 1f) + 0.4f * MathF.Sin(t * 23.7f + 2f)) / 2f;
            uint c = p.ColorE;
            uint S(int shift) => (uint)MathF.Clamp(((c >> shift) & 0xFF) * w, 0f, 255f);
            p.MeshE.Color = 0xFF000000u | (S(16) << 16) | (S(8) << 8) | S(0);
        }

        /// <summary>A door leaf (a native door prefab without its body) covering the outside doorway, hinged at its
        /// left edge; it swings out towards the player.</summary>
        private GameEntity MakeLeaf(Pair p)
        {
            try
            {
                GameEntity e = GameEntity.Instantiate(Mission.Scene, LeafPrefab, MatrixFrame.Identity);
                if (e == null) return null;
                e.SetGlobalFrame(MatrixFrame.Identity);
                e.RemovePhysics();
                foreach (GameEntity c in e.GetChildren()) c.RemovePhysics();
                p.LeafMin = e.GetBoundingBoxMin();
                p.LeafMax = e.GetBoundingBoxMax();
                Log.Info($"portal doors: leaf {LeafPrefab} bounds {p.LeafMin} .. {p.LeafMax}");
                return e;
            }
            catch (Exception ex)
            {
                Log.Info($"portal doors: leaf {LeafPrefab} failed: {ex.Message}");
                Leaf = false;
                return null;
            }
        }

        private void PlaceLeaf(Pair p)
        {
            if (p.Leaf == null) return;
            // The leaf hangs in the outside doorway (seen from inside through the exit doorway's view).
            MatrixFrame plane = p.E;
            // Hinge at the viewer's left edge, 2 cm in front of the doorway quad; open = turned 100 deg towards the viewer.
            var hinge = MatrixFrame.Identity;
            hinge.origin = plane.TransformToParent(new Vec3(-p.W / 2, -0.01f, 0f));
            hinge.rotation = plane.rotation;
            hinge.rotation.RotateAboutUp(-p.Open * 1.75f);
            Vec3 min = p.LeafMin, max = p.LeafMax;
            float lw = Math.Max(0.1f, max.x - min.x), lh = Math.Max(0.1f, max.z - min.z);
            float sx = p.W / lw, sz = p.H / lh;
            var leaf = MatrixFrame.Identity;
            leaf.rotation = hinge.rotation;
            // Its left edge on the hinge, its foot on the floor, its middle 3 cm in front of the doorway.
            leaf.origin = hinge.origin - hinge.rotation.s * (min.x * sx) - hinge.rotation.u * (min.z * sz)
                          - hinge.rotation.f * ((min.y + max.y) * 0.5f + 0.03f);
            leaf.rotation.s *= sx;
            leaf.rotation.u *= sz;
            p.Leaf.SetGlobalFrame(leaf);
        }

        private void SwitchLight()
        {
            _lightSwitch = false;
            // Only if the player is still where the crossing put them: a door's Leave or Ctrl+E in the seconds before
            // the switch (InteriorLoader.Exit / Enter, which set the lighting themselves) made a late switch light the
            // open world as the interior (InteriorLighting.Active stuck on, the sky director frozen) or wipe the
            // interior's lighting while the player was inside.
            InteriorLoader.Pocket inside = _loader?.Inside;
            if (_lightPending != null) { if (inside != null && inside.Scene == _lightPending) InteriorLighting.Apply(Mission.Scene, _lightPending); }
            else if (inside == null) InteriorLighting.Restore(Mission.Scene);
            LastLightSwitchAfter = (float)_sinceCross.Elapsed.TotalSeconds;
        }

        private readonly System.Diagnostics.Stopwatch _sinceCross = new System.Diagnostics.Stopwatch();
        public float LastLightSwitchAfter { get; private set; }

        private void EnableView(bool on)
        {
            if (_tableau != null)
            {
                if (on != _viewOn) _tableau.SetDoNotRenderThisFrame(!on);
                _viewOn = on;
                return;
            }
            if (_view == null) { _viewOn = on && _rt != null; return; }
            if (on != _viewOn) _view.SetEnable(on);
            _viewOn = on;
        }

        /// <summary>After the mission screen has placed its camera: if the camera is beyond the active door's plane
        /// (the player crossed and it trails behind), draw from the matching spot on the other side; then aim the
        /// doorway view.</summary>
        private void AfterCamera(MissionScreen ms)
        {
            if (_capture != null && ms.CombatCamera != null) { CaptureCamera(ms); return; }
            Pair p = _active;
            CameraRemapped = false;
            if (p == null || ms.CombatCamera == null) { EnableView(false); return; }
            Camera cam = ms.CombatCamera;
            MatrixFrame f = cam.Frame;
            EaseCamera(ms, cam, ref f);
            bool inside = _loader.Inside == p.Pocket;
            MatrixFrame plane = inside ? p.I : p.E;
            Vec3 lc = plane.TransformToLocal(f.origin);
            if (lc.y > 0f && lc.y < 6f && Math.Abs(lc.x) < 4f && lc.z > -2f && lc.z < p.H + 4f)
            {
                MatrixFrame g = inside ? p.Out(f) : p.In(f);
                cam.Frame = g;
                ms.SceneView.SetCamera(cam);
                Vec3 listener = Mission.MainAgent != null ? Mission.MainAgent.GetEyeGlobalPosition() : g.origin;
                if (Mission.MainAgent != null) listener = inside ? listener : listener;   // the listener stays at the player
                Mission.SetCameraFrame(ref g, 65f / Math.Max(1f, ms.CameraViewAngle), ref listener);
                f = g;
                CameraRemapped = true;
                RemappedFrames++;
            }
            else
            {
                // It has come through too: walls again once it is clear of the doorway (the door's own wall would
                // otherwise pull it in at once).
                if (_cameraFree > 0f && lc.y < -1.2f) _cameraFree = 0f;
                if (_lightSwitch) SwitchLight();
            }
            // The live window: the doorway on the camera's side, for this frame's eye.
            {
                bool camIn = (f.origin - p.I.origin).LengthSquared < (f.origin - p.E.origin).LengthSquared;
                Relive(p, camIn, f.origin);
                if (!camIn) Flicker(p);
            }
            if (_view == null && _rt == null) return;
            // The doorway the camera looks at: the inside one if the camera is in the pocket, else the outside one.
            bool camInside = (f.origin - p.I.origin).LengthSquared < (f.origin - p.E.origin).LengthSquared;
            MatrixFrame near = camInside ? p.I : p.E, far = camInside ? p.E : p.I;
            Vec3 l = near.TransformToLocal(f.origin);
            if (l.y > -0.03f || l.y < -ActiveRadius)
            {
                EnableView(false);
                return;
            }
            Vec3 eye = camInside ? p.Out(f.origin) : p.In(f.origin);
            AimDoorwayCamera(_cam, far, eye, p.W, p.H);
            if (_view != null) _view.SetCamera(_cam);
            else if (_tableau != null) { _tableau.SetCamera(_cam); _tableau.SetDoNotRenderThisFrame(false); }
            EnableView(true);
        }

        private float _easeDist = -1f;
        private Vec3 _easeOff = Vec3.Invalid;
        private int _traceLeft;

        /// <summary>For CameraEaseSeconds after a crossing: the camera may come in towards its target (the player) by at
        /// most CameraEaseStep a frame -- the native camera snaps in at once when its wall collision comes back on, which
        /// reads as a jump (0.86 m at town_EN1's tavern). The first frames are logged (the camera, its distance, the
        /// player, collision on or off) to tell which.</summary>
        private void EaseCamera(MissionScreen ms, Camera cam, ref MatrixFrame f)
        {
            if (!_sinceCross.IsRunning || _sinceCross.Elapsed.TotalSeconds > CameraEaseSeconds || _fTarget == null) { _easeDist = -1f; _easeOff = Vec3.Invalid; return; }
            if (!(_fTarget.GetValue(ms) is Vec3 target) || !target.IsValid) return;
            Vec3 off = f.origin - target;
            float dist = off.Length, drawn = dist;
            // The camera's place around the player moves at most CameraEaseStep a frame, in or sideways: besides the
            // collision snap, native's camera corrected its bearing ~27 degrees in one frame after town_EN1's tavern
            // crossing (0.86 m sideways at 1.82 m, +0.04 s: portal run 2026-10-21).
            if (_easeOff.IsValid && (off - _easeOff).Length > CameraEaseStep && dist > 0.05f)
            {
                Vec3 step = off - _easeOff;
                Vec3 eased = _easeOff + step * (CameraEaseStep / step.Length);
                f.origin = target + eased;
                drawn = eased.Length;
                off = eased;
                cam.Frame = f;
                ms.SceneView.SetCamera(cam);
            }
            _easeOff = off;
            if (_traceLeft > 0)
            {
                _traceLeft--;
                Agent me = Mission.MainAgent;
                Log.Info($"portal doors: camera +{_sinceCross.Elapsed.TotalSeconds:F3} s: distance {dist:F2} m (drawn {drawn:F2}), at ({f.origin.x:F2},{f.origin.y:F2},{f.origin.z:F2}), " +
                         $"player ({me?.Position.x:F2},{me?.Position.y:F2},{me?.Position.z:F2}), collision {(_cameraFree > 0f ? "off" : "on")}");
            }
            _easeDist = drawn;
        }

        /// <summary>An off-axis frustum through the far portal's aperture: looking straight along -plane.f, near plane
        /// on the portal plane, left/right/bottom/top its edges -- the image maps 1:1 onto the doorway quad.</summary>
        private static void AimDoorwayCamera(Camera cam, MatrixFrame plane, Vec3 eye, float w, float h, float cx = 0f, float z0 = 0f)
        {
            Vec3 back = plane.rotation.f;                    // the camera looks along -u = -plane.f
            Vec3 up = new Vec3(0f, 0f, 1f);
            Vec3 right = Vec3.CrossProduct(up, back);
            var frame = MatrixFrame.Identity;
            frame.origin = eye;
            frame.rotation.s = right;
            frame.rotation.f = up;
            frame.rotation.u = back;
            cam.Frame = frame;
            Vec3 d = plane.origin - eye;
            float dn = Vec3.DotProduct(d, -back);
            float k = Vec3.DotProduct(d, plane.rotation.s);  // aperture centre along the plane's s (= -right)
            float left = -w / 2 - k - cx, rightEdge = w / 2 - k - cx;   // cx: the aperture's middle along the plane's s
            float bottom = d.z + z0, top = d.z + z0 + h;
            cam.SetViewVolume(true, left, rightEdge, bottom, top, Math.Max(0.01f, dn), ViewFar);
        }

        // ---- doorway stills ---------------------------------------------------------------------------------------

        /// <summary>A still being captured: the main camera looks through the exit door's aperture from the spot a
        /// viewer would stand outside (StillEyeBack m out, StillEyeHeight up), mapped into the pocket by M -- the live
        /// doorway's own frustum, so the whole screen is the aperture -- with the HUD and the player hidden; after
        /// StillSettle s (the exposure settles) a screenshot, then DoorwayLooks.MakeStill.</summary>
        private sealed class StillCapture
        {
            public Pair Pair;
            public string Scene, Raw, Still;
            public float T, ShotAt = -1f;
            public int FramesAfterShot;
            public Action<bool, string> Done;
            public readonly List<ScreenLayer> Hidden = new List<ScreenLayer>();
            public Agent HiddenAgent;
        }

        private StillCapture _capture;
        public bool Capturing => _capture != null;
        public int StillsCaptured { get; private set; }

        /// <summary>Tests: capture the still of the interior the player is in (from its street door's view). done gets
        /// (ok, what happened) once the still is written (or not).</summary>
        internal bool CaptureStill(Action<bool, string> done)
        {
            if (_capture != null || _loader?.Inside == null) return false;
            Pair p = PairOf(_loader.Inside);
            if (p == null) return false;
            if (_active != p) Activate(p);
            string scene = p.Pocket.Scene.Name;
            _capture = new StillCapture
            {
                Pair = p, Scene = scene, Done = done,
                Raw = Path.Combine(DoorwayLooks.WriteDir, "raw_" + scene + ".png"),
                Still = Path.Combine(DoorwayLooks.WriteDir, DoorwayLooks.StillFile(scene)),
            };
            try
            {
                Directory.CreateDirectory(DoorwayLooks.WriteDir);
                if (File.Exists(_capture.Raw)) File.Delete(_capture.Raw);
                if (ScreenManager.TopScreen is ScreenBase screen)
                {
                    MethodInfo off = AccessTools.Method(typeof(ScreenLayer), "HandleDeactivate");
                    var layers = screen.Layers.ToList();
                    // The global layers too: the campaign's message log (bottom left) is one.
                    if (AccessTools.Field(typeof(ScreenManager), "_globalLayers")?.GetValue(null) is System.Collections.IEnumerable globals)
                        foreach (object g in globals)
                            if (AccessTools.Property(g.GetType(), "Layer")?.GetValue(g) is ScreenLayer gl) layers.Add(gl);
                    foreach (ScreenLayer l in layers)
                    {
                        if (!l.IsActive || l is TaleWorlds.Engine.Screens.SceneLayer) continue;
                        off?.Invoke(l, null);
                        _capture.Hidden.Add(l);
                    }
                }
                Agent me = Mission.MainAgent;
                if (me?.AgentVisuals != null) { me.AgentVisuals.SetVisible(false); _capture.HiddenAgent = me; }
            }
            catch (Exception e) { Log.Info($"portal doors: still capture setup: {e.GetType().Name}: {e.Message}"); }
            Log.Info($"portal doors: capturing the still of {scene} ({p.Key}), {_capture.Hidden.Count} screen layers hidden");
            return true;
        }

        private void CaptureCamera(MissionScreen ms)
        {
            Pair p = _capture.Pair;
            Camera cam = ms.CombatCamera;
            // The view through the street door's face (mapped onto the exit plane), so the still fits the face it goes
            // on: from a viewer StillEyeBack m out, in line with the face's middle.
            DoorFace fe = p.FaceE ?? new DoorFace { X0 = -p.W / 2, X1 = p.W / 2, Z0 = 0f, Z1 = p.H };
            Vec3 viewer = p.E.TransformToParent(new Vec3((fe.X0 + fe.X1) / 2f, -StillEyeBack, Math.Min(StillEyeHeight, fe.Z1 - 0.2f)));
            // E's x maps to -x on I (M turns half round), its depth to the same depth behind I.
            var through = MatrixFrame.Identity;
            through.rotation = p.I.rotation;
            through.origin = p.I.TransformToParent(new Vec3(0f, fe.Measured || fe.AtDepth ? -fe.Depth : 0f, 0f));
            AimDoorwayCamera(cam, through, p.In(viewer), fe.W, fe.H, -(fe.X0 + fe.X1) / 2f, fe.Z0);
            ms.SceneView.SetCamera(cam);
            MatrixFrame f = cam.Frame;
            Vec3 listener = f.origin;
            Mission.SetCameraFrame(ref f, 1f, ref listener);
        }

        private void CaptureTick(float dt)
        {
            StillCapture c = _capture;
            if (c == null) return;
            c.T += dt;
            if (_loader.Inside != c.Pair.Pocket) { EndCapture(false, "left the interior during the capture"); return; }
            if (c.ShotAt < 0f)
            {
                if (c.T < StillSettle) return;
                Utilities.TakeScreenshotAsPng(c.Raw);
                c.ShotAt = c.T;
                return;
            }
            // The screenshot is written with a later frame: keep the view until the file is there and readable.
            c.FramesAfterShot++;
            if (c.FramesAfterShot < 3) return;
            bool ready = false;
            try { if (File.Exists(c.Raw)) using (File.Open(c.Raw, FileMode.Open, FileAccess.Read, FileShare.None)) ready = true; }
            catch (IOException) { }
            if (!ready)
            {
                if (c.T - c.ShotAt > 15f) EndCapture(false, "no screenshot after 15 s");
                return;
            }
            string what;
            bool ok;
            try
            {
                (float mean, float spread) = DoorwayLooks.MakeStill(c.Raw, c.Still, StillVignette);
                File.Delete(c.Raw);
                ok = spread >= 3f;
                if (!ok) File.Delete(c.Still);   // the warm gradient rather than a blank
                what = ok ? $"{Path.GetFileName(c.Still)} written (mean {mean:F0}, spread {spread:F0})"
                          : $"the still came out flat (mean {mean:F0}, spread {spread:F1}): the camera in a wall or the room culled -- try a smaller still_eye_back";
                if (ok) StillsCaptured++;
                // This door shows it from now on.
                if (ok && c.Pair.QuadE != null && Doorway == "still")
                {
                    c.Pair.QuadE.Remove(0);
                    c.Pair.QuadE = null;
                    c.Pair.MeshE = null;
                    c.Pair.Logged = false;
                }
            }
            catch (Exception e) { ok = false; what = $"the still failed: {e.GetType().Name}: {e.Message}"; }
            EndCapture(ok, what);
            if (ok && _active != null) { EnsureQuads(_active); SetDoorVisible(_active, true); }
        }

        private void EndCapture(bool ok, string what)
        {
            StillCapture c = _capture;
            if (c == null) return;
            _capture = null;
            try
            {
                MethodInfo on = AccessTools.Method(typeof(ScreenLayer), "HandleActivate");
                foreach (ScreenLayer l in c.Hidden) if (!l.IsFinalized && !l.IsActive) on?.Invoke(l, null);
                if (c.HiddenAgent != null && c.HiddenAgent.IsActive()) c.HiddenAgent.AgentVisuals?.SetVisible(true);
            }
            catch (Exception e) { Log.Info($"portal doors: still capture restore: {e.GetType().Name}: {e.Message}"); }
            Log.Info($"portal doors: still of {c.Scene}: {what}");
            try { c.Done?.Invoke(ok, what); }
            catch (Exception e) { Log.Info($"portal doors: still callback: {e.Message}"); }
        }

        // ---- loader hooks and patches -----------------------------------------------------------------------------

        private static bool _patched;

        private static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            _patched = true;
            try
            {
                MethodInfo upd = typeof(MissionScreen).GetMethod("UpdateCamera", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(float) }, null);
                GameplayHost.Harmony.Patch(upd, postfix: new HarmonyMethod(typeof(PortalDoors).GetMethod(nameof(UpdateCameraPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                MethodInfo box = typeof(Scene).GetMethod(nameof(Scene.BoxCastOnlyForCamera));
                GameplayHost.Harmony.Patch(box, prefix: new HarmonyMethod(typeof(PortalDoors).GetMethod(nameof(BoxCastPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                Log.Info("portal doors: MissionScreen.UpdateCamera (postfix) and Scene.BoxCastOnlyForCamera (prefix) patched");
            }
            catch (Exception e)
            {
                Log.Info($"portal doors: patching failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void UpdateCameraPostfix(MissionScreen __instance)
        {
            PortalDoors pd = Current;
            if (pd == null) return;
            try { pd.AfterCamera(__instance); }
            catch (Exception e) { Log.Info($"portal doors: camera failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Just after a crossing the camera is still behind the door (on the old side): it may not bump into the
        /// door's wall, or it would jump to the player's back.</summary>
        private static bool BoxCastPrefix(ref bool __result, ref float collisionDistance)
        {
            PortalDoors pd = Current;
            if (pd == null || pd._cameraFree <= 0f) return true;
            __result = false;
            collisionDistance = float.MaxValue;
            return false;
        }
    }
}
