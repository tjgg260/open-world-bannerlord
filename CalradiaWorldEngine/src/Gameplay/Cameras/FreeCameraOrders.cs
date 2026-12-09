using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Cameras
{
    /// <summary>
    /// RTS-style orders from the free camera (battle_settings free_camera_orders; WISHLIST_SOCIETY_WAR §12, "RTS orders from the free
    /// camera"). Enter turns the free camera (<see cref="WorldCameraView"/>) into a command view: the cursor is shown and the mouse looks
    /// only while the middle button is held (W/A/S/D, Space, C and Shift fly as ever). In the command view
    /// <list type="bullet">
    /// <item>left click picks the formation of the man of yours under the cursor (Ctrl adds or removes one; a click on the open ground
    /// clears the pick), Q picks every formation;</item>
    /// <item>right click on the ground sends the picked formations there (native's Move order), on an enemy sends them to charge his
    /// formation (native's Charge on a formation); a flag stands where they were sent for a few seconds;</item>
    /// <item>Z: follow me, X: hold where they stand, V: charge, N: retreat -- the picked formations' native orders, through the
    /// player's own OrderController, so PartyOrders keeps them (an order given outside a fight stays until another is given).</item>
    /// </list>
    /// Native's own order flag looks from the player's eye with a ray of the camera's reach cut to 30 m (OrderFlag.GetCollidedEntity,
    /// MissionScreen.ScreenPointToWorldRay), so the native order bar cannot aim from a camera that has flown away; this layer casts its own
    /// ray from the free camera and uses none of the native order keys (F1-F9, D0-D8, Backspace). Picked men are outlined. The ray goes
    /// through agents first (Mission.RayCastForClosestAgent), then the world.
    /// </summary>
    public sealed class FreeCameraOrders : MissionView
    {
        public static FreeCameraOrders Instance => Mission.Current?.GetMissionBehavior<FreeCameraOrders>();

        public static InputKey CommandKey = InputKey.Enter, SelectAllKey = InputKey.Q, FollowKey = InputKey.Z, HoldKey = InputKey.X, ChargeKey = InputKey.V, RetreatKey = InputKey.N;
        private const uint PickedContour = 0xFFE0C040;
        private const int MaxOutlined = 250;
        private const float RayLength = 6000f, FlagSeconds = 5f, OutlineEvery = 0.5f;

        private readonly HashSet<Agent> _lit = new HashSet<Agent>();
        private GameEntity _flag;
        private float _flagUntil, _outlineIn;
        private bool _wasCommanding;

        public int OrdersGiven { get; private set; }
        public string LastOrder { get; private set; } = "";
        public int PickedFormations => OrderController()?.SelectedFormations.Count ?? 0;

        private static OrderController OrderController() => Mission.Current?.PlayerTeam?.PlayerOrderController;

        private static bool MenuUp() =>
            TaleWorlds.CampaignSystem.Campaign.Current?.ConversationManager?.IsConversationInProgress == true || TaleWorlds.CampaignSystem.Campaign.Current?.CurrentMenuContext != null;

        public override void OnMissionScreenTick(float dt)
        {
            base.OnMissionScreenTick(dt);
            try { Tick(dt); }
            catch (Exception e) { Log.Info($"camera orders: tick failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Tick(float dt)
        {
            WorldCameraView view = WorldCameraView.Instance;
            bool on = BattleSettings.FreeCameraOrders && view != null && view.IsFree && !MenuUp() && MissionScreen != null && !MissionScreen.IsPhotoModeEnabled;
            IInputContext input = MissionScreen?.SceneLayer?.Input;
            if (!on || input == null)
            {
                if (_wasCommanding) { if (view != null) view.Commanding = false; Stop(); }
                return;
            }
            if (input.IsKeyPressed(CommandKey))
            {
                view.Commanding = !view.Commanding;
                if (view.Commanding) Tell($"Command view: left click picks a formation (Ctrl adds, [{SelectAllKey}] all), right click sends it or attacks; [{FollowKey}] follow, [{HoldKey}] hold, [{ChargeKey}] charge, [{RetreatKey}] retreat; the middle button looks; [{CommandKey}] leaves.");
                else { Tell("Command view closed."); Stop(); }
            }
            _wasCommanding = view.Commanding;
            if (!view.Commanding) return;
            OrderController oc = OrderController();
            if (oc == null || Mission.MainAgent == null) return;
            if (_flag != null && Mission.Current.CurrentTime > _flagUntil) HideFlag();
            if ((_outlineIn -= dt) <= 0f) { _outlineIn = OutlineEvery; Outline(oc); }
            if (input.IsKeyPressed(SelectAllKey)) SelectAll(oc);
            if (input.IsKeyPressed(FollowKey)) Command(oc, OrderType.FollowMe, "follow you");
            if (input.IsKeyPressed(HoldKey)) Command(oc, OrderType.StandYourGround, "hold their ground");
            if (input.IsKeyPressed(ChargeKey)) Command(oc, OrderType.Charge, "charge");
            if (input.IsKeyPressed(RetreatKey)) Command(oc, OrderType.Retreat, "retreat");
            bool ctrl = input.IsKeyDown(InputKey.LeftControl) || input.IsKeyDown(InputKey.RightControl);
            if (input.IsKeyPressed(InputKey.LeftMouseButton)) LeftClick(oc, view, ctrl);
            else if (input.IsKeyPressed(InputKey.RightMouseButton)) RightClick(oc, view);
        }

        // ---------------------------------------------------------------- picking under the cursor

        /// <summary>The cursor's ray from the free camera, as far as <see cref="RayLength"/>.</summary>
        private bool Ray(WorldCameraView view, out Vec3 begin, out Vec3 end, out Vec3 dir)
        {
            begin = end = Vec3.Invalid;
            dir = Vec3.Zero;
            Camera cam = view.Cam;
            if (cam == null || MissionScreen?.SceneView == null) return false;
            Vec2 viewport = MissionScreen.SceneView.ScreenPointToViewportPoint(MissionScreen.SceneLayer.Input.GetMousePositionRanged());
            cam.ViewportPointToWorldRay(ref begin, ref end, viewport);
            dir = end - begin;
            if (dir.Normalize() < 0.001f) return false;
            end = begin + dir * RayLength;
            return true;
        }

        /// <summary>What is under the cursor: the man (if no solid thing stands in front of him) and the point of the world.</summary>
        private bool Pick(WorldCameraView view, out Agent agent, out Vec3 point)
        {
            agent = null;
            point = Vec3.Invalid;
            if (!Ray(view, out Vec3 begin, out Vec3 end, out Vec3 dir)) return false;
            Scene scene = Mission.Current.Scene;
            bool world = scene.RayCastForClosestEntityOrTerrain(begin, end, out float worldDistance, out Vec3 hit, out WeakGameEntity _, 0.3f, BodyFlags.CommonFocusRayCastExcludeFlags | BodyFlags.BodyOwnerFlora);
            agent = Mission.Current.RayCastForClosestAgent(begin, end, -1, 0.45f, out float agentDistance);
            if (agent != null && (!agent.IsActive() || !agent.IsHuman && agent.RiderAgent == null)) agent = null;
            if (agent != null && agent.RiderAgent != null) agent = agent.RiderAgent;   // (a horse picks its rider)
            if (agent != null && world && agentDistance > worldDistance + 0.5f) agent = null;
            if (world) point = hit;
            else if (agent != null) point = agent.Position;
            return point.IsValid;
        }

        private static bool Mine(Agent a, OrderController oc) => a != null && a.Formation != null && a.Team == Mission.Current.PlayerTeam && oc.IsFormationSelectable(a.Formation);
        private static bool Hostile(Agent a) => a != null && a.Formation != null && a.Team != null && a.Team.IsEnemyOf(Mission.Current.PlayerTeam);

        private void LeftClick(OrderController oc, WorldCameraView view, bool ctrl)
        {
            if (!Pick(view, out Agent agent, out _)) return;
            if (Mine(agent, oc))
            {
                Formation f = agent.Formation;
                bool picked = oc.SelectedFormations.Contains(f);
                if (!ctrl) oc.ClearSelectedFormations();
                if (picked && ctrl) oc.DeselectFormation(f);
                else if (!oc.SelectedFormations.Contains(f)) oc.SelectFormation(f);
            }
            else if (!ctrl) oc.ClearSelectedFormations();
            Outline(oc);
            Tell(Summary(oc));
        }

        public void SelectAll(OrderController oc)
        {
            oc.SelectAllFormations();
            Outline(oc);
            Tell(Summary(oc));
        }

        private static string Summary(OrderController oc)
        {
            if (oc.SelectedFormations.Count == 0) return "No formation picked.";
            return "Picked: " + string.Join(", ", oc.SelectedFormations.Select(f => $"{f.RepresentativeClass} {f.CountOfUnits}"));
        }

        // ---------------------------------------------------------------- the orders

        private void RightClick(OrderController oc, WorldCameraView view)
        {
            if (oc.SelectedFormations.Count == 0) { Tell($"Pick a formation first (left click one of your men, [{SelectAllKey}] for all)."); return; }
            if (!Pick(view, out Agent agent, out Vec3 point)) return;
            if (Hostile(agent))
            {
                oc.SetOrderWithFormation(OrderType.Charge, agent.Formation);
                Done($"charge {agent.Formation.RepresentativeClass} of {agent.Team?.Side}", agent.Position);
                return;
            }
            GiveMove(oc, point);
        }

        /// <summary>The picked formations sent to a point (native's Move order); a flag stands there.</summary>
        public void GiveMove(OrderController oc, Vec3 point)
        {
            Scene scene = Mission.Current.Scene;
            point.z = scene.GetTerrainHeight(point.AsVec2, true);
            oc.SetOrderWithPosition(OrderType.Move, new WorldPosition(scene, UIntPtr.Zero, point, false));
            Done("move there", point);
        }

        private void Command(OrderController oc, OrderType type, string what)
        {
            if (oc.SelectedFormations.Count == 0) { Tell($"Pick a formation first (left click one of your men, [{SelectAllKey}] for all)."); return; }
            oc.SetOrder(type);
            Done(what, Vec3.Invalid);
        }

        private void Done(string what, Vec3 flagAt)
        {
            OrdersGiven++;
            OrderController oc = OrderController();
            LastOrder = $"{string.Join(", ", oc.SelectedFormations.Select(f => f.RepresentativeClass.ToString()))}: {what}";
            Tell("Ordered " + LastOrder);
            Log.Info("camera orders: " + LastOrder);
            if (flagAt.IsValid) ShowFlag(flagAt);
        }

        // ---------------------------------------------------------------- markers

        private void ShowFlag(Vec3 at)
        {
            try
            {
                if (_flag == null)
                {
                    _flag = GameEntity.CreateEmpty(Mission.Current.Scene);
                    _flag.EntityFlags |= EntityFlags.NotAffectedBySeason;
                    _flag.AddComponent(MetaMesh.GetCopy("order_flag_a"));
                }
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.ApplyScaleLocal(10f);
                f.origin = at;
                _flag.SetGlobalFrame(f);
                _flag.SetVisibilityExcludeParents(true);
                _flagUntil = Mission.Current.CurrentTime + FlagSeconds;
            }
            catch (Exception e) { Log.Info($"camera orders: the flag would not stand: {e.GetType().Name}: {e.Message}"); }
        }

        private void HideFlag()
        {
            try { _flag?.SetVisibilityExcludeParents(false); } catch (Exception) { }
        }

        /// <summary>The picked formations' men outlined (at most <see cref="MaxOutlined"/>); the others put back.</summary>
        private void Outline(OrderController oc)
        {
            var want = new HashSet<Agent>();
            foreach (Formation f in oc.SelectedFormations)
            {
                foreach (Agent a in f.GetUnitsWithoutDetachedOnes())
                {
                    if (a != null && a.IsActive() && want.Count < MaxOutlined) want.Add(a);
                }
            }
            foreach (Agent a in _lit.Where(x => !want.Contains(x)).ToList()) { Contour(a, null); _lit.Remove(a); }
            foreach (Agent a in want) if (_lit.Add(a)) Contour(a, PickedContour);
        }

        private static void Contour(Agent a, uint? color)
        {
            try { if (a != null && a.IsActive()) a.AgentVisuals?.SetContourColor(color, true); }
            catch (Exception) { }
        }

        private void Stop()
        {
            _wasCommanding = false;
            foreach (Agent a in _lit.ToList()) Contour(a, null);
            _lit.Clear();
            HideFlag();
        }

        private static void Tell(string text) => InformationManager.DisplayMessage(new InformationMessage(text));

        public override void OnMissionScreenFinalize()
        {
            Stop();
            try { _flag?.Remove(0); } catch (Exception) { }
            _flag = null;
            base.OnMissionScreenFinalize();
        }
    }
}
