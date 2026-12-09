using System;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.World;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Cameras
{
    /// <summary>
    /// The world's cameras beyond the native third person (WISHLIST_SOCIETY_WAR §12; battle_settings.txt world_camera=1).
    /// <list type="bullet">
    /// <item><b>First person</b> is native (R toggles it); first_person_start=1 starts the world in it (decision 12.1:
    /// third person by default).</item>
    /// <item><b>Photo mode</b> is native too: GameplayHost adds ViewCreator.CreatePhotoModeView() to the world's views
    /// (photo_mode=1), entered from the escape menu; it pauses the engine, so campaign time and streaming stop with
    /// it.</item>
    /// <item><b>The free camera</b> (free_camera_key, Page Up: the torch keeps Home): MissionScreen.CustomCamera, flown with W/A/S/D,
    /// Space / C up and down, Shift for speed, the mouse to look; free_camera_slow_key (Page Down) toggles slow motion (a mission time-speed request, 0.25: native slow motion). The player
    /// stands where they are (no control) and the campaign goes on. Decisions 12.2 and 12.3, as first built: tied to the player, at
    /// most free_camera_range m away (1500; the world streamed round the player, so further would be pop-in), and only
    /// for watching -- not in your own fight (it closed when one began). Now:
    /// free_camera_streaming -- the camera carries the streaming: <see cref="FrameGovernor"/>'s one anchor (settlements, terrain, flora, water,
    /// roads, far shells) follows it, and PartyPresence shows the parties near it with real men (<see cref="Eye"/>, like a scout), so it
    /// may fly free_camera_far_range m (6000) from the player; beside a settlement the player stands in the reach is cut so that settlement stays
    /// inside its 1300 m unload radius. free_camera_orders -- <see cref="FreeCameraOrders"/>: Enter turns the camera into a command view (a cursor;
    /// the middle button looks), left click picks a formation, right click sends it. free_camera_in_fights -- the camera may open in your own
    /// fight with orders on (your man then fights on under the AI of his formation).
    /// With camera_paths: . (period) saves a keyframe where the camera is, / plays the path through them (eased, <see cref="LegSeconds"/> a
    /// leg; / again stops it), , (comma) clears them -- a flight for a picture or a film.</item>
    /// </list>
    /// </summary>
    public sealed class WorldCameraView : MissionView
    {
        public static WorldCameraView Instance => Mission.Current?.GetMissionBehavior<WorldCameraView>();

        public static InputKey ToggleKey = InputKey.PageUp, SlowKey = InputKey.PageDown;
        public static InputKey AddKeyframeKey = InputKey.Period, PlayKey = InputKey.Slash, ClearKey = InputKey.Comma;   // (F5-F9 and Backspace are native's order keys)
        private const float BaseSpeed = 8f, FastFactor = 5f, LookPerPixel = 0.0025f, LegSeconds = 6f;
        private const int SlowMotionRequest = 7701;

        private TaleWorlds.Engine.Camera _cam;
        private Vec3 _pos;
        private float _bearing, _elevation;
        private AgentControllerType _controllerBefore = AgentControllerType.Player;
        private bool _started;
        private readonly System.Collections.Generic.List<(Vec3 Pos, float Bearing, float Elevation)> _path = new System.Collections.Generic.List<(Vec3, float, float)>();
        private bool _playing;
        private float _playAt;

        public int Keyframes => _path.Count;
        public bool Playing => _playing;

        public bool IsFree => _cam != null;
        /// <summary>The free camera as a command view (<see cref="FreeCameraOrders"/>): the cursor is shown, and the mouse looks only while the middle button is held.</summary>
        public bool Commanding { get; internal set; }
        internal TaleWorlds.Engine.Camera Cam => _cam;
        /// <summary>Where the camera is while it carries the streaming (free_camera_streaming), else invalid: PartyPresence shows the parties near it.</summary>
        public static Vec2 Eye { get; private set; } = Vec2.Invalid;
        public bool SlowMotion { get; private set; }
        public Vec3 Position => _pos;
        public float Range => BattleSettings.FreeCameraStreaming ? BattleSettings.FreeCameraFarRange : BattleSettings.FreeCameraRange;
        /// <summary>A settlement the player stands in unloads 1300 m from the stream anchor: the camera stays inside this much of its centre.</summary>
        private const float StayLoaded = 1050f;
        public int Opened { get; private set; }
        public string LastRefusal { get; private set; } = "";
        /// <summary>Tests: a fixed move (m/s, world axes) in place of the keys while the free camera is on.</summary>
        internal Vec3? TestVelocity;

        public float DistanceFromPlayer => Mission.MainAgent == null ? 0f : (_pos - Mission.MainAgent.Position).Length;

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            try
            {
                if (!_started && Mission.MainAgent != null)
                {
                    _started = true;
                    InputKey t = Key(BattleSettings.FreeCameraKey), s = Key(BattleSettings.FreeCameraSlowKey);
                    if (t != InputKey.Invalid) ToggleKey = t;
                    if (s != InputKey.Invalid) SlowKey = s;
                    if (BattleSettings.FirstPersonStart) { Mission.CameraIsFirstPerson = true; Log.Info("camera: the world starts in first person"); }
                }
                IInputContext input = MissionScreen?.SceneLayer?.Input;
                bool typing = Campaign() || MissionScreen == null || MissionScreen.IsPhotoModeEnabled;
                if (!typing && input != null && input.IsKeyPressed(ToggleKey)) SetFree(!IsFree);
                if (!IsFree) return;
                if (Mission.MainAgent == null || !Mission.MainAgent.IsActive()) { SetFree(false, "no player"); return; }
                if (Interiors.Interiors.IsInside) { SetFree(false, "indoors"); return; }
                if (OpenWorldCampaignContext.InPlayerFight)
                {
                    if (!FightsAllowed) { SetFree(false, "a fight began"); return; }
                    KeepPlayerAt(AgentControllerType.AI);   // the man fights on under his formation's AI
                }
                else KeepPlayerAt(AgentControllerType.None);
                if (Commanding) MissionScreen.SceneLayer.InputRestrictions.SetMouseVisibility(true);   // (MissionScreen sets it false each frame, before the views tick)
                FrameGovernor.ExtraLead = BattleSettings.FreeCameraStreaming ? Reach() + 60f : 0f;
                Eye = BattleSettings.FreeCameraStreaming ? _pos.AsVec2 : Vec2.Invalid;
                if (input != null && input.IsKeyPressed(SlowKey)) SetSlowMotion(!SlowMotion);
                if (BattleSettings.CameraPaths && input != null) Paths(input);
                if (_playing) Play(dt); else Fly(input, dt);
            }
            catch (Exception e) { Log.Info($"camera: tick failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The camera may open in a fight (free_camera_in_fights, with orders on: the view is a commander's).</summary>
        private static bool FightsAllowed => BattleSettings.FreeCameraInFights && BattleSettings.FreeCameraOrders;

        private void KeepPlayerAt(AgentControllerType want)
        {
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && me.Controller != want) me.Controller = want;
        }

        private static InputKey Key(string name) =>
            !string.IsNullOrWhiteSpace(name) && Enum.TryParse(name.Trim(), true, out InputKey k) ? k : InputKey.Invalid;

        // ---------------------------------------------------------------- keyframed paths

        private void Paths(IInputContext input)
        {
            if (input.IsKeyPressed(AddKeyframeKey))
            {
                if (_playing) return;
                _path.Add((_pos, _bearing, _elevation));
                InformationManager.DisplayMessage(new InformationMessage($"Camera keyframe {_path.Count} saved. [{PlayKey}] plays the path, [{ClearKey}] clears it."));
            }
            else if (input.IsKeyPressed(ClearKey) && _path.Count > 0)
            {
                _path.Clear();
                _playing = false;
                InformationManager.DisplayMessage(new InformationMessage("Camera path cleared."));
            }
            else if (input.IsKeyPressed(PlayKey))
            {
                if (_playing) { _playing = false; InformationManager.DisplayMessage(new InformationMessage("Camera path stopped.")); }
                else if (_path.Count < 2) InformationManager.DisplayMessage(new InformationMessage($"A path needs two keyframes: fly there and press [{AddKeyframeKey}]."));
                else { _playing = true; _playAt = 0f; InformationManager.DisplayMessage(new InformationMessage($"Camera path: {_path.Count} keyframes.")); }
            }
        }

        /// <summary>The path played: eased between keyframes (real time, so slow motion does not slow the film), the bearing by the shorter way.</summary>
        private void Play(float dt)
        {
            float real = SlowMotion ? dt / Math.Max(0.01f, Mission.Scene.TimeSpeed) : dt;
            _playAt += Math.Min(real, 0.1f) / LegSeconds;
            int legs = _path.Count - 1;
            if (_playAt >= legs)
            {
                var last = _path[legs];
                _pos = last.Pos; _bearing = last.Bearing; _elevation = last.Elevation;
                _playing = false;
                Apply();
                InformationManager.DisplayMessage(new InformationMessage("Camera path over."));
                return;
            }
            int i = (int)_playAt;
            float f = _playAt - i;
            f = f * f * (3f - 2f * f);   // smoothstep: each leg starts and ends at rest
            var a = _path[i]; var b = _path[i + 1];
            _pos = a.Pos + (b.Pos - a.Pos) * f;
            float db = b.Bearing - a.Bearing;
            while (db > MathF.PI) db -= 2f * MathF.PI;
            while (db < -MathF.PI) db += 2f * MathF.PI;
            _bearing = a.Bearing + db * f;
            _elevation = a.Elevation + (b.Elevation - a.Elevation) * f;
            Clamp();
            Apply();
        }

        private static bool Campaign() => TaleWorlds.CampaignSystem.Campaign.Current?.ConversationManager?.IsConversationInProgress == true ||
                                           TaleWorlds.CampaignSystem.Campaign.Current?.CurrentMenuContext != null;

        /// <summary>The free camera on or off. Refused in the player's own fight (decision 12.3: for watching).</summary>
        public bool SetFree(bool on, string why = null)
        {
            if (on == IsFree) return true;
            if (on)
            {
                if ((OpenWorldCampaignContext.InPlayerFight && !FightsAllowed) || Mission.MainAgent == null || MissionScreen == null || Interiors.Interiors.IsInside)
                {
                    LastRefusal = OpenWorldCampaignContext.InPlayerFight && !FightsAllowed ? "not in your own fight" : Interiors.Interiors.IsInside ? "not indoors" : "no player";
                    InformationManager.DisplayMessage(new InformationMessage($"The free camera is for watching: {LastRefusal}."));
                    return false;
                }
                MatrixFrame f = MissionScreen.CombatCamera?.Frame ?? Mission.MainAgent.Frame;
                _pos = f.origin;
                Vec3 look = -f.rotation.u;
                _bearing = new Vec3(look.x, look.y, 0f).RotationZ;
                _elevation = MathF.Asin(MathF.Clamp(look.z, -1f, 1f));
                _cam = TaleWorlds.Engine.Camera.CreateCamera();
                _cam.SetFovVertical(65f * MathF.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
                Apply();
                MissionScreen.CustomCamera = _cam;
                Agent me = Mission.MainAgent;
                _controllerBefore = me.Controller;
                me.Controller = OpenWorldCampaignContext.InPlayerFight ? AgentControllerType.AI : AgentControllerType.None;   // the player stands; WASD flies the camera
                Opened++;
                Log.Info("camera: free camera on");
            }
            else
            {
                if (MissionScreen != null && MissionScreen.CustomCamera == _cam) MissionScreen.CustomCamera = null;
                _cam = null;
                Commanding = false;
                FrameGovernor.ExtraLead = 0f;
                Eye = Vec2.Invalid;
                SetSlowMotion(false);
                _playing = false;
                Agent me = Mission.MainAgent;
                if (me != null && me.IsActive() && me.Controller == AgentControllerType.None) me.Controller = _controllerBefore;
                Log.Info($"camera: free camera off{(why != null ? " (" + why + ")" : "")}");
            }
            return true;
        }

        public void SetSlowMotion(bool on)
        {
            if (on == SlowMotion) return;
            SlowMotion = on;
            // The mission sets Scene.TimeSpeed from its time-speed requests every tick (a direct write is undone).
            if (on) Mission.AddTimeSpeedRequest(new Mission.TimeSpeedRequest(0.25f, SlowMotionRequest));
            else Mission.RemoveTimeSpeedRequest(SlowMotionRequest);
        }

        /// <summary>Tests: put the free camera at a spot (clamped as flying would be).</summary>
        internal void MoveTo(Vec3 at)
        {
            _pos = at;
            Clamp();
            Apply();
        }

        private void Fly(IInputContext input, float dt)
        {
            Vec3 v;
            if (TestVelocity.HasValue) v = TestVelocity.Value;
            else
            {
                if (input == null) return;
                if (!Commanding || input.IsKeyDown(InputKey.MiddleMouseButton))   // (a command view looks only while the middle button is held: the cursor is free)
                {
                    _bearing -= input.GetMouseMoveX() * LookPerPixel;
                    _elevation = MathF.Clamp(_elevation - input.GetMouseMoveY() * LookPerPixel, -1.45f, 1.45f);
                }
                Vec2 fwd = new Vec2(-MathF.Sin(_bearing), MathF.Cos(_bearing));
                Vec2 right = new Vec2(fwd.y, -fwd.x);
                Vec2 m = Vec2.Zero;
                if (input.IsKeyDown(InputKey.W)) m += fwd;
                if (input.IsKeyDown(InputKey.S)) m -= fwd;
                if (input.IsKeyDown(InputKey.D)) m += right;
                if (input.IsKeyDown(InputKey.A)) m -= right;
                float up = (input.IsKeyDown(InputKey.Space) ? 1f : 0f) - (input.IsKeyDown(InputKey.C) ? 1f : 0f);
                float speed = BaseSpeed * (input.IsKeyDown(InputKey.LeftShift) ? FastFactor : 1f);
                v = new Vec3(m.x, m.y, up) * speed;
            }
            // Real time: slow motion slows the world, not the camera.
            float real = SlowMotion ? dt / Math.Max(0.01f, Mission.Scene.TimeSpeed) : dt;
            _pos += v * Math.Min(real, 0.1f);
            Clamp();
            Apply();
        }

        /// <summary>How far from the player the camera may be: the range, and beside a settlement the player stands in, as far as keeps that
        /// settlement loaded (its pieces unload 1300 m from the stream anchor, which is the camera while it carries the streaming).</summary>
        private float Reach()
        {
            float cap = Range;
            Agent me = Mission.MainAgent;
            if (me == null || !BattleSettings.FreeCameraStreaming) return cap;
            Vec2 at = me.Position.AsVec2;
            Place near = WorldPlaces.Nearest(at, q => q.Kind != "hideout");
            if (near != null)
            {
                float d0 = (near.Centre - at).Length;
                if (d0 < near.Radius + 250f) cap = Math.Min(cap, Math.Max(120f, StayLoaded - d0));
            }
            return cap;
        }

        /// <summary>Within Reach of the player and above the ground.</summary>
        private void Clamp()
        {
            Agent me = Mission.MainAgent;
            if (me != null)
            {
                float reach = Reach();
                Vec3 off = _pos - me.Position;
                if (off.Length > reach) _pos = me.Position + off.NormalizedCopy() * reach;
            }
            float ground = Mission.Scene.GetTerrainHeight(_pos.AsVec2, true);
            if (_pos.z < ground + 0.5f) _pos.z = ground + 0.5f;
        }

        private void Apply()
        {
            if (_cam == null) return;
            MatrixFrame f = TaleWorlds.Engine.Camera.ConstructCameraFromPositionElevationBearing(_pos, _elevation, _bearing);
            _cam.Frame = f;
        }

        public override void OnMissionScreenFinalize()
        {
            SetFree(false, "the world closed");
            FrameGovernor.ExtraLead = 0f;
            Eye = Vec2.Invalid;
            base.OnMissionScreenFinalize();
        }
    }
}
