using System;
using System.Linq;
using Helpers;
using NavalDLC.Missions;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Engine;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// At sea on the map means aboard in the world. Native routes put the party at sea without a ship under the
    /// player: the port menu's "Set sail" (SetSailAtPosition at the port position, Harbour), a save made at sea
    /// (LivingWorld spawns the hero at the party's position, in the water). When the party has been at sea for
    /// <see cref="GraceSeconds"/> with its ships, outside a battle and the ferry, and the player is on no live ship, the
    /// player boards the party's flagship (NavalBoarding.BoardAt: live ship, the helm, the deck crew) in the deep water
    /// nearest them -- the port's berth after "Set sail".
    /// <para>A world opened at sea (a save made aboard): the hero does not spawn at all until there is a deck
    /// (<see cref="QueueHero"/>, from OpenWorldPlayer) -- on the first tick the ship comes where the save left it, on the
    /// saved heading, and the hero with it. On the sea floor, off the navmesh, he cost a whole-world face search.</para>
    /// <para>The last ship lost at sea (naval_raft; War Sails' RaftStateCampaignBehavior): native moves the party along a
    /// map path until a transition lands it, which never comes with the party's position written from the player. So the
    /// party is left alone while adrift (NavalFlags.Adrift); native's "player_raft_state" menu runs as it is; once its wait
    /// menu has been up <see cref="RaftSeconds"/> the player is put on the nearest land and the party disembarks there, and
    /// native's menu goes on to "player_raft_state_end".</para>
    /// <para>The fleet key at sea (naval_fleet_screen): the screen the map bar opens (ManageFleetNavigationElement, whose own
    /// permission refuses inside any mission).</para>
    /// </summary>
    public class NavalAtSea : MissionLogic
    {
        public const float GraceSeconds = 2f;
        public static float RaftSeconds = 12f;
        private float _t, _next, _since = -1f, _heroNext, _raftNext, _raftMenuSince = -1f, _raftSince = -1f;
        private static Vec2? _heroAt;
        private static Vec2 _heroFacing;

        public static int Boarded { get; private set; }
        public static string Last { get; private set; } = "";
        /// <summary>Tests: what the queued spawn at sea did, and how many times the fleet screen opened.</summary>
        public static string LastHeroSpawn { get; private set; } = "";
        public static int FleetOpened { get; private set; }
        public static int RaftLandings { get; private set; }
        public static int ShipsSwapped { get; private set; }
        public static string LastRaft { get; private set; } = "";

        /// <summary>OpenWorldPlayer, a spawn while the party is at sea: true = wait for a deck, this logic spawns the hero.</summary>
        public static bool QueueHero(Vec2 at, Vec2 facing)
        {
            if (!BattleSettings.NavalAtSeaBoard || Mission.Current?.GetMissionBehavior<NavalAtSea>() == null) return false;
            _heroAt = at;
            _heroFacing = facing;
            return true;
        }

        /// <summary>A save made now: the ship under the player (for OpenWorldSaveBehavior).</summary>
        public static bool ShipUnderPlayer(Mission world, out Vec2 at, out Vec2 heading)
        {
            at = Vec2.Invalid;
            heading = Vec2.Invalid;
            Agent me = world?.MainAgent;
            var ships = world?.GetMissionBehavior<NavalShipsLogic>();
            if (me == null || !me.IsActive() || ships == null || MobileParty.MainParty?.IsCurrentlyAtSea != true) return false;
            MissionShip ship = ships.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
            if (ship == null) return false;
            at = ship.GlobalFrame.origin.AsVec2;
            heading = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
            return true;
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Tests: a party left at sea is put ashore -- where the player stands if on no live ship, else as the
        /// player would go (GoAshore) or on the nearest land -- so a step starts from land; what was done, or null.</summary>
        public static string Ashore()
        {
            MobileParty mp = MobileParty.MainParty;
            Agent me = Mission.Current?.MainAgent;
            if (mp == null || !mp.IsCurrentlyAtSea || mp.IsInFerryState || me == null || !me.IsActive()) return null;
            var ships = Mission.Current.GetMissionBehavior<NavalShipsLogic>();
            if (ships != null && ships.AllShips.Any(s => !s.IsSinking && s.GetIsAgentOnShip(me)))
            {
                // Aboard (a step before ended at sea): ashore as the player would (Ctrl+B), else on the nearest land.
                string why = "no ShoreLaunch";
                if (ShoreLaunch.Instance != null && ShoreLaunch.Instance.GoAshore(false, out why)) return $"the party was at sea aboard: went ashore ({why})";
                if (!NavalShore.FindLand(Mission.Current.Scene, me.Position.AsVec2, 1500f, out Vec3 land, out CampaignVec2 landMap))
                    return $"the party is at sea aboard and no land within 1.5 km ({why})";
                if (me.IsUsingGameObject) me.StopUsingGameObject(true);
                me.TeleportToPosition(land);
                mp.DisembarkToPosition(landMap);
                return $"the party was at sea aboard ({why}): put ashore {(land.AsVec2 - me.Position.AsVec2).Length:F0} m away (at sea {mp.IsCurrentlyAtSea})";
            }
            mp.DisembarkToPosition(new CampaignVec2(LivingWorld.SceneToMap(me.Position.AsVec2), true));
            return $"the party was at sea with the player ashore: disembarked there (at sea {mp.IsCurrentlyAtSea})";
        }

        protected override void OnEndMission()
        {
            _heroAt = null;
            NavalFlags.Adrift = false;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_heroAt.HasValue)
            {
                if (_t < _heroNext) return;
                _heroNext = _t + 1f;
                try { SpawnQueued(); }
                catch (Exception e) { Log.Info($"naval at sea: the spawn on deck: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
                return;
            }
            FleetKey();
            if (_t >= _raftNext)
            {
                _raftNext = _t + 0.5f;
                try { Raft(); }
                catch (Exception e)
                {
                    Log.Info($"naval at sea: the raft state: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                    _raftNext = _t + 10f;
                }
            }
            if (_t < _next || !BattleSettings.NavalAtSeaBoard) return;
            _next = _t + 0.5f;
            try { Check(); }
            catch (Exception e)
            {
                Log.Info($"naval at sea: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _next = _t + 10f;
            }
        }

        private void Check()
        {
            MobileParty mp = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            bool adrift = Campaign.Current != null && mp != null && mp.IsCurrentlyAtSea && !mp.IsInFerryState && mp.MapEvent == null && mp.CurrentSettlement == null &&
                          mp.Ships.Count > 0 && me != null && me.IsActive() && !PlayerCaptivity.IsCaptive && Mission.Mode != MissionMode.Conversation &&
                          ShoreLaunch.Instance?.Waiting != true && !PortageBehavior.Hauling;
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            if (adrift && ships != null)
            {
                MissionShip under = ships.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
                // naval_helm_seat: the seated pilot at his helm is aboard, whatever the deck test says (NavalBoarding.AtHelm).
                if (under == null && BattleSettings.NavalHelmSeat) under = ships.AllShips.FirstOrDefault(s => !s.IsSinking && NavalBoarding.AtHelm(s, me));
                if (under != null)
                {
                    adrift = false;
                    if (under.Team == Mission.PlayerTeam && under.ShipOrigin is Ship origin && origin.Owner != PartyBase.MainParty && NavalFight.Instance?.Active != true &&
                        PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null) ShipGone(ships, under);
                }
            }
            if (!adrift) { _since = -1f; return; }
            if (_since < 0f) { _since = _t; return; }
            if (_t - _since < GraceSeconds) return;
            _since = -1f;

            Vec2 from = me.Position.AsVec2;
            if (!FrameNear(Mission.Scene, from, out MatrixFrame frame, out CampaignVec2 map))
            {
                Last = $"at sea with no ship under the player at ({from.x:F0},{from.y:F0}), and no deep water within 1.5 km";
                Log.Info("naval at sea: " + Last);
                _next = _t + 10f;
                return;
            }
            Ship flag = PartyBase.MainParty.FlagShip ?? mp.Ships.First();
            // The flagship may stand moored at the port as a visual ship: that one goes, the live one comes.
            var ports = NavalPortStreamer.Instance;
            var moored = ports?.All.FirstOrDefault(m => m.Ship == flag);
            if (moored != null) ports.Remove(moored);
            NavalBoarding.BoardAt(flag, frame, map, out string report);
            Boarded++;
            Last = $"the party was at sea with the player ashore at ({from.x:F0},{from.y:F0}): boarded {(frame.origin.AsVec2 - from).Length:F0} m off -- {report}";
            Log.Info("naval at sea: " + Last);
        }

        /// <summary>The fleet screen discarded the ship under the player (or sent it to the clan): native leaves the party the
        /// others, at sea, and the campaign ship is gone. The party's flagship comes up alongside, the player and a deck crew go
        /// aboard her, and the old hull is taken away (in that order: the player is never on a hull being removed). War Sails
        /// itself refuses to part with the last ship at sea, so there is always one to come.</summary>
        private void ShipGone(NavalShipsLogic ships, MissionShip old)
        {
            MobileParty mp = MobileParty.MainParty;
            Scene scene = Mission.Scene;
            MatrixFrame was = old.GlobalFrame;
            Vec2 at = was.origin.AsVec2, heading = was.rotation.f.AsVec2.Normalized(), side = heading.LeftVec();
            Vec2 spot = WorldWater.DepthAt(scene, at + side * 60f) >= NavalShore.MinDepth ? at + side * 60f : at - side * 60f;
            MatrixFrame frame;
            CampaignVec2 map;
            if (WorldWater.DepthAt(scene, spot) >= NavalShore.MinDepth && NavalShore.NavalAt(spot, out map)) frame = LevelFrame(scene, spot, heading);
            else if (!FrameNear(scene, at, out frame, out map)) return;
            Ship flag = PartyBase.MainParty.FlagShip ?? mp.Ships.First();
            Agent me = Mission.MainAgent;
            if (me.IsUsingGameObject) me.StopUsingGameObject(true);
            NavalBoarding.BoardAt(flag, frame, map, out string report);
            foreach (Agent a in Mission.Agents.Where(a => a != Mission.MainAgent && a.IsActive() && a.IsHuman && a.Team == Mission.PlayerTeam && old.GetIsAgentOnShip(a, true)).ToList()) a.FadeOut(true, true);
            try { ships.RemoveShip(old); } catch (Exception e) { Log.Info("naval at sea: removing the discarded hull failed: " + e.Message); }
            ShipsSwapped++;
            Last = $"the ship under the player left the fleet: {report}";
            Log.Info("naval at sea: " + Last);
        }

        /// <summary>Where a ship can be, nearest this point: deep water by a shore (a berth, heading out), else open sea.</summary>
        private static bool FrameNear(Scene scene, Vec2 from, out MatrixFrame frame, out CampaignVec2 map)
        {
            if (NavalShore.FindWater(scene, from, 400f, out NavalShore.Spot spot, out _))
            {
                frame = NavalShore.FrameAt(scene, spot);
                map = spot.Map;
                return true;
            }
            frame = MatrixFrame.Identity;
            map = CampaignVec2.Invalid;
            if (!NavalSpikeTest.FindSea(scene, from, out Vec2 sea, out Vec2 heading, 1500f)) return false;
            frame = LevelFrame(scene, sea, heading);
            map = new CampaignVec2(LivingWorld.SceneToMap(sea), false);
            return true;
        }

        private static MatrixFrame LevelFrame(Scene scene, Vec2 at, Vec2 heading)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(at.x, at.y, WorldWater.SurfaceAt(scene, at));
            f.rotation.f = new Vec3(heading.x, heading.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return f;
        }

        // ---------------------------------------------------------------- a world opened at sea

        private void SpawnQueued()
        {
            Agent me = Mission.MainAgent;
            MobileParty mp = MobileParty.MainParty;
            if (me != null && me.IsActive() || !mp.IsCurrentlyAtSea)
            {
                _heroAt = null;
                if (me == null) Mission.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                return;
            }
            Vec2 at = _heroAt.Value;
            Scene scene = Mission.Scene;
            if (mp.Ships.Count == 0)
            {
                // No ship to stand on (a save made adrift): ashore at once.
                if (!NavalShore.FindLand(scene, at, 3000f, out Vec3 land, out CampaignVec2 landMap)) return;
                _heroAt = null;
                Mission.GetMissionBehavior<OpenWorldPlayer>()?.SpawnOnGround(land.AsVec2, _heroFacing);
                Land(landMap);
                LastHeroSpawn = $"no ship: on the ground at ({land.x:F0},{land.y:F0})";
                Log.Info("naval at sea: " + LastHeroSpawn);
                return;
            }
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            NavalFight fight = NavalFight.Instance;
            MissionShip live = fight?.Active == true && fight.PlayerShip != null && !fight.PlayerShip.IsSinking ? fight.PlayerShip
                : ships?.AllShips.FirstOrDefault(s => !s.IsSinking && s.ShipOrigin is Ship o && o.Owner == PartyBase.MainParty);
            if (live != null)
            {
                _heroAt = null;
                NavalBoarding.TakeHelm(Mission, live);
                LastHeroSpawn = $"back on the {live.ShipOrigin?.Name}, which is out";
                Log.Info("naval at sea: " + LastHeroSpawn);
                return;
            }
            MatrixFrame frame;
            CampaignVec2 map;
            string how;
            if (Save.OpenWorldSaveBehavior.TakeShip(out Vec2 shipAt, out Vec2 shipHeading) && WorldWater.DepthAt(scene, shipAt) >= NavalShore.MinDepth && NavalShore.NavalAt(shipAt, out map))
            {
                frame = LevelFrame(scene, shipAt, shipHeading);
                how = "where the save left it";
            }
            else if (FrameNear(scene, at, out frame, out map)) how = "the deep water nearest the saved place";
            else return;   // (asked again; OpenWorldPlayer gives up after 20 s)
            _heroAt = null;
            Ship flag = PartyBase.MainParty.FlagShip ?? mp.Ships.First();
            NavalBoarding.BoardAt(flag, frame, map, out string report);
            Boarded++;
            LastHeroSpawn = $"{how}, ({frame.origin.x:F0},{frame.origin.y:F0}): {report}";
            Last = "spawned on deck: " + LastHeroSpawn;
            Log.Info("naval at sea: " + Last);
        }

        // ---------------------------------------------------------------- the fleet screen

        /// <summary>The conditions of native's fleet element, less "not in a mission" (we are always in one).</summary>
        public static bool CanOpenFleet(out string why)
        {
            MobileParty mp = MobileParty.MainParty;
            why = mp == null || !mp.IsCurrentlyAtSea ? "not at sea"
                : mp.Ships.Count == 0 ? "You don't have any ships."
                : mp.MapEvent != null || PlayerEncounter.Current != null || Context.OpenWorldCampaignContext.InPlayerFight ? "You cannot open your fleet in a fight."
                : mp.IsInRaftState ? "You cannot manage your fleet while you are drifting to shore."
                : mp.IsInFerryState ? "You cannot manage your fleet while you are on a ferry."
                : Hero.MainHero.IsPrisoner ? "You cannot manage your fleet while you are imprisoned."
                : Campaign.Current.CurrentMenuContext != null || Campaign.Current.ConversationManager?.IsConversationInProgress == true ? "Not now."
                : null;
            return why == null;
        }

        private void FleetKey()
        {
            if (!NavalFlags.FleetKeyAtSea()) return;
            if (!CanOpenFleet(out string why))
            {
                InformationManager.DisplayMessage(new InformationMessage(why, Colors.Yellow));
                return;
            }
            FleetOpened++;
            Log.Info("naval at sea: the fleet screen over the world");
            PortStateHelper.OpenAsManageFleet(new MBReadOnlyList<Ship>());
        }

        // ---------------------------------------------------------------- the last ship lost

        private void Raft()
        {
            MobileParty mp = MobileParty.MainParty;
            bool adrift = BattleSettings.NavalRaft && Campaign.Current != null && mp != null && mp.IsInRaftState;
            NavalFlags.Adrift = adrift;
            if (!adrift)
            {
                // Native's own transition got there first (its map path, its pace): the player follows the party ashore.
                if (_raftSince >= 0f && mp != null && !mp.IsCurrentlyAtSea && Mission.MainAgent != null && Mission.MainAgent.IsActive() && Mission.MainAgent.IsInWater() &&
                    NavalShore.FindLand(Mission.Scene, LivingWorld.MapToScene(mp.Position.ToVec2()), 1500f, out Vec3 ground, out _))
                {
                    Mission.MainAgent.GetComponent<AgentNavalComponent>()?.SetCanDrown(true);
                    Mission.MainAgent.TeleportToPosition(ground);
                    LastRaft = $"landed by the campaign's own path, at ({ground.x:F0},{ground.y:F0})";
                    Log.Info("naval at sea: raft: " + LastRaft);
                }
                _raftMenuSince = _raftSince = -1f;
                return;
            }
            if (_raftSince < 0f)
            {
                _raftSince = _t;
                LastRaft = "adrift";
                Log.Info($"naval at sea: the party has no seaworthy ship -- adrift at ({mp.Position.ToVec2().x:F1},{mp.Position.ToVec2().y:F1})");
            }
            // The player in the water is not to drown waiting for native's menu.
            Mission.MainAgent?.GetComponent<AgentNavalComponent>()?.SetCanDrown(false);
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            // (Native raises its menu when the state begins; an encounter closing right after can take it away again.)
            if (menu == null && PlayerEncounter.Current == null && _t - _raftSince > 2f && Game.Current.GameStateManager.ActiveState is MissionState)
            {
                GameMenu.ActivateGameMenu("player_raft_state");
                Log.Info("naval at sea: raft menu raised again (closed with the encounter)");
                return;
            }
            if (menu != "player_raft_state_wait") { _raftMenuSince = -1f; return; }
            if (_raftMenuSince < 0f) _raftMenuSince = _t;
            if (_t - _raftMenuSince < RaftSeconds) return;
            WashAshore();
        }

        /// <summary>The nearest land to the native path's end (or to the player), the player put there, the party landed;
        /// native's wait menu sees the party ashore and goes on by itself.</summary>
        private void WashAshore()
        {
            MobileParty mp = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            Scene scene = Mission.Scene;
            Vec2 from = me != null && me.IsActive() ? me.Position.AsVec2 : LivingWorld.MapToScene(mp.Position.ToVec2());
            CampaignVec2 aim = mp.TargetPosition;
            Vec3 land;
            CampaignVec2 landMap;
            if (!(aim.IsValid() && NavalShore.FindLand(scene, LivingWorld.MapToScene(aim.ToVec2()), 400f, out land, out landMap)) && !NavalShore.FindLand(scene, from, 3000f, out land, out landMap))
            {
                LastRaft = $"no land found from ({from.x:F0},{from.y:F0})";
                Log.Info("naval at sea: raft: " + LastRaft);
                _raftNext = _t + 10f;
                return;
            }
            // What is left of the ship and the men in the water: the party's men are on its roster still.
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            if (ships != null)
            {
                foreach (MissionShip s in ships.AllShips.Where(s => s.IsSinking && s.Team == Mission.PlayerTeam).ToList())
                {
                    try { ships.RemoveShip(s); } catch (Exception e) { Log.Info("naval at sea: raft: removing the wreck failed: " + e.Message); }
                }
            }
            foreach (Agent a in Mission.Agents.Where(a => a != me && a.IsActive() && a.IsHuman && a.Team == Mission.PlayerTeam && a.IsInWater()).ToList()) a.FadeOut(true, true);
            if (me != null && me.IsActive())
            {
                me.GetComponent<AgentNavalComponent>()?.SetCanDrown(true);
                if (me.IsUsingGameObject) me.StopUsingGameObject(true);
                me.TeleportToPosition(land);
            }
            else Mission.GetMissionBehavior<OpenWorldPlayer>()?.SpawnOnGround(land.AsVec2, new Vec2(0f, 1f));
            float drift = (land.AsVec2 - from).Length;
            Land(landMap);
            _raftMenuSince = _raftSince = -1f;
            RaftLandings++;
            LastRaft = $"washed ashore at ({land.x:F0},{land.y:F0}), {drift:F0} m from where the ship was lost";
            Log.Info("naval at sea: raft: " + LastRaft);
        }

        private static void Land(CampaignVec2 landMap)
        {
            MobileParty mp = MobileParty.MainParty;
            mp.DisembarkToPosition(landMap);
            if (mp.IsInRaftState) RaftStateChangeAction.DeactivateRaftStateForParty(mp);
            NavalFlags.Adrift = false;
        }
    }
}
