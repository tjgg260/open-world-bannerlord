using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipControl;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Ships on the rivers (RIVERS_DESIGN.md S5, 6.4 and 7), behind battle_settings river_ships=1. The navigable reaches
    /// are carved to sea level and filled by the global water; RiverLanes says where a ship can go.
    /// <list type="bullet">
    /// <item><b>Current:</b> every live ship on a lane drifts downstream: a force pulling its along-river speed towards
    /// the current (<see cref="CurrentMid"/> m/s mid-channel, less near the banks and in the estuary), so going upstream
    /// is slow and downstream fast (oars matter in rivers).</item>
    /// <item><b>Calm water:</b> while the player is on a river the water strength drops to
    /// <see cref="RiverWaterStrength"/> (the river battle scenes' 0.6-0.8), and comes back at the mouth.</item>
    /// <item><b>River pilot</b> (Ctrl+R at the helm on a river): the ship's AI steers it along the lane, upstream or
    /// downstream as it is heading, waypoint by waypoint, to the head of navigation or out of the mouth; Ctrl+R again,
    /// leaving the river or arriving gives the helm back.</item>
    /// <item><b>Heads of navigation:</b> nearing one, the player is told why the river ends (a bridge, or the bed
    /// rising), and what can be done there (go ashore, Ctrl+B; haul the ship past, Ctrl+G); a deep-draught hull is warned
    /// off the shallow lanes (RIVERS 7.2).</item>
    /// <item><b>AI fleets</b>: NavalPartyMirror's ships steer through <see cref="RiverLanes.Waypoint"/> (river trade and
    /// lords' fleets sail the lanes instead of straight at their parties over the banks).</item>
    /// <item><b>Embarking</b> on a river bank (ShoreLaunch / NavalShore): the ship is put on the lane, along the river,
    /// heading downstream; portage starts where the lanes end.</item>
    /// </list>
    /// Not yet: kinematic visual ships for fleets above the heads (RIVERS 7.3), shallow-hull gating on the campaign map.
    /// </summary>
    public class RiverShips : MissionLogic
    {
        public static float CurrentMid = 1.1f, RiverWaterStrength = 0.7f, HeadWarnRange = 140f;

        private NavalShipsLogic _ships;
        private float _t, _next;
        private float _strengthBefore = -1f;
        private MissionShip _piloted;
        private RiverLanes.Node _pilotGoal;
        private readonly HashSet<int> _warned = new HashSet<int>();

        public static RiverShips Instance => Mission.Current?.GetMissionBehavior<RiverShips>();
        public static bool On => BattleSettings.RiverShips;
        public bool OnRiver { get; private set; }
        public bool Piloting => _piloted != null;
        public int Pushed { get; private set; }
        public float LastDrift { get; private set; }
        public int HeadWarnings { get; private set; }
        public string LastWarning { get; private set; } = "";
        public int PilotWaypoints { get; private set; }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On)
            {
                if (_strengthBefore >= 0f) Calm(false);
                if (_piloted != null) StopPilot("river ships are off");
                return;
            }
            _ships = _ships ?? Mission.GetMissionBehavior<NavalShipsLogic>();
            if (_ships == null) return;
            try
            {
                Current();
                Keys();
                if (_t < _next) return;
                _next = _t + 0.5f;
                Player();
                Pilot();
            }
            catch (Exception e)
            {
                Log.Info($"river ships: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 5f;
            }
        }

        // ---------------------------------------------------------------- current

        private void Current()
        {
            string scene = Mission.SceneName;
            foreach (MissionShip ship in _ships.AllShips)
            {
                if (ship.IsSinking || ship.Physics == null) continue;
                Vec2 at = ship.GlobalFrame.origin.AsVec2;
                RiverLanes.Node n = RiverLanes.On(scene, at, 10f);
                if (n == null) continue;
                Vec2 down = n.Downstream;
                // Strongest mid-channel, half at the banks; an estuary (a wide mouth) is slack.
                float off = (at - n.At).Length / Math.Max(1f, n.Width * 0.5f);
                float speed = CurrentMid * (1f - 0.5f * Math.Min(1f, off)) * (n.Mouth || n.Width > 180f ? 0.4f : 1f);
                Vec3 v = ship.Physics.LinearVelocity;
                float along = v.x * down.x + v.y * down.y;
                float pull = (speed - along) * ship.Physics.Mass * 0.25f;   // ~4 s to take up the current
                if (Math.Abs(pull) < 1f) continue;
                Vec3 force = new Vec3(down.x * pull, down.y * pull, 0f);
                ship.Physics.ApplyForceToDynamicBody(in force);
                Pushed++;
                LastDrift = speed;
            }
        }

        // ---------------------------------------------------------------- the player

        private MissionShip PlayerShip()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return null;
            return _ships.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
        }

        private void Player()
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            string scene = Mission.SceneName;
            MissionShip mine = PlayerShip();
            Vec2 at = mine != null ? mine.GlobalFrame.origin.AsVec2 : me.Position.AsVec2;
            RiverLanes.Node n = RiverLanes.On(scene, at, 25f);
            bool onRiver = n != null && !n.Mouth && mine != null;
            if (onRiver != OnRiver) Calm(onRiver);
            OnRiver = onRiver;
            if (mine == null || n == null) return;
            // Heads of navigation ahead.
            Vec2 fwd = mine.GlobalFrame.rotation.f.AsVec2.Normalized();
            foreach (RiverLanes.Node h in RiverLanes.Nodes(scene).Where(x => x.Head && (x.At - at).Length < HeadWarnRange))
            {
                if (!_warned.Add(h.Id)) continue;
                if (Vec2.DotProduct((h.At - at).Normalized(), fwd) < 0.2f) { _warned.Remove(h.Id); continue; }
                string near = LogNearest(h.At);
                LastWarning = h.HeadBridge
                    ? $"The bridge at {near} ends navigation. Go ashore here (Ctrl+B) or haul the ship past it (Ctrl+G)."
                    : h.HeadFall
                    ? $"Falls ahead at {near}: no ship passes them. Go ashore (Ctrl+B) or haul the ship past (Ctrl+G)."
                    : $"The river grows too shallow upstream of {near}. Go ashore (Ctrl+B) or haul the ship on (Ctrl+G).";
                HeadWarnings++;
                Say(LastWarning);
            }
            // A deep hull nearing the shallow lanes.
            if (n.Up.Any(u => u.Shallow) && mine.ShipOrigin?.Hull != null && !mine.ShipOrigin.Hull.CanNavigateShallowWater && _warned.Add(-n.Id - 1))
                Say($"Shoals ahead: the {mine.ShipOrigin.Hull.Name} draws too much water for the river beyond.");
        }

        private static string LogNearest(Vec2 scene)
        {
            var s = TaleWorlds.CampaignSystem.Settlements.Settlement.All.Where(x => x.IsTown || x.IsCastle || x.IsVillage)
                .OrderBy(x => (LivingWorld.MapToScene(x.Position.ToVec2()) - scene).LengthSquared).FirstOrDefault();
            return s?.Name?.ToString() ?? "the bridge";
        }

        private void Calm(bool river)
        {
            Scene scene = Mission.Scene;
            try
            {
                if (river)
                {
                    if (_strengthBefore < 0f) _strengthBefore = scene.GetWaterStrength();
                    scene.SetWaterStrength(Math.Min(_strengthBefore, RiverWaterStrength));
                }
                else if (_strengthBefore >= 0f)
                {
                    scene.SetWaterStrength(_strengthBefore);
                    _strengthBefore = -1f;
                }
            }
            catch (Exception e)
            {
                Log.Info("river ships: water strength: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- the river pilot

        private void Keys()
        {
            if (Mission.MainAgent == null || Mission.Mode == MissionMode.Conversation) return;
            bool ctrl = Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl);
            if (ctrl && Input.IsKeyPressed(InputKey.R))
            {
                if (_piloted != null) StopPilot("you take the helm");
                else Say(StartPilot() ?? "The pilot takes the helm.");
            }
        }

        /// <summary>The ship's AI steers along the river (null when it started, else why not).</summary>
        public string StartPilot()
        {
            MissionShip mine = PlayerShip();
            if (mine == null) return "You are not aboard a ship.";
            string scene = Mission.SceneName;
            Vec2 at = mine.GlobalFrame.origin.AsVec2;
            RiverLanes.Node n = RiverLanes.On(scene, at, 25f);
            if (n == null) return "There is no river channel here to follow.";
            Vec2 fwd = mine.GlobalFrame.rotation.f.AsVec2.Normalized();
            bool downstream = Vec2.DotProduct(fwd, n.Downstream) >= 0f;
            _pilotGoal = downstream ? RiverLanes.MouthOf(n) : HeadUpstream(n, fwd);
            if (_pilotGoal == null) return "The pilot can't see where this channel leads.";
            mine.SetController(ShipControllerType.AI, true);
            _piloted = mine;
            Log.Info($"river ships: the pilot steers {(downstream ? "downstream to the mouth" : "upstream to the head")} at ({_pilotGoal.At.x:F0},{_pilotGoal.At.y:F0})");
            return null;
        }

        /// <summary>Upstream along the branch most in line with the heading, to its head.</summary>
        private static RiverLanes.Node HeadUpstream(RiverLanes.Node n, Vec2 fwd)
        {
            var seen = new HashSet<RiverLanes.Node>();
            Vec2 dir = fwd;
            while (n != null && seen.Add(n))
            {
                RiverLanes.Node next = n.Up.OrderByDescending(u => Vec2.DotProduct((u.At - n.At).Normalized(), dir)).FirstOrDefault();
                if (next == null) return n;
                dir = (next.At - n.At).Normalized();
                n = next;
            }
            return n;
        }

        private void Pilot()
        {
            if (_piloted == null) return;
            if (_piloted.IsSinking || !_piloted.GetIsAgentOnShip(Mission.MainAgent)) { StopPilot("the pilot is gone"); return; }
            Vec2 at = _piloted.GlobalFrame.origin.AsVec2;
            if ((at - _pilotGoal.At).Length < 40f) { StopPilot(_pilotGoal.Mouth ? "the river opens into the sea: the helm is yours" : "as far as the river goes: the helm is yours"); return; }
            if (RiverLanes.On(Mission.SceneName, at, 60f) == null) { StopPilot("off the channel: the helm is yours"); return; }
            Vec2 wp = RiverLanes.Waypoint(Mission.SceneName, at, _pilotGoal.At, 110f);
            if (_piloted.IsAIControlled) _piloted.AIController.SetTargetPosition(in wp, false);
            PilotWaypoints++;
        }

        public void StopPilot(string why)
        {
            if (_piloted != null && !_piloted.IsSinking)
            {
                try { _piloted.SetController(ShipControllerType.Player, true); } catch (Exception e) { Log.Info("river ships: helm back: " + e.Message); }
            }
            _piloted = null;
            _pilotGoal = null;
            Say(char.ToUpper(why[0]) + why.Substring(1) + ".");
        }

        protected override void OnEndMission()
        {
            _piloted = null;
            if (_strengthBefore >= 0f) Calm(false);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
