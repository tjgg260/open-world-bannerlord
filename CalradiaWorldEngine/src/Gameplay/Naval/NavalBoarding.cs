using System;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.Objects.UsableMachines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Boarding your own ship with your party (NAVAL_OPEN_WORLD.md spec C). From a moored ship of the player's fleet:
    /// <list type="number">
    /// <item>the visual ship is swapped for a live MissionShip at its frame (NavalWorldLogic.Spawn: deck navmesh pool,
    /// face and attach fixes);</item>
    /// <item>the hero comes on deck (on foot: a rider can't take a helm) and takes the helm (its pilot standing point),
    /// which hands steering to the player and to the ship control view's keys;</item>
    /// <item>a deck crew from the party roster -- healthy troops, up to the ship's MainDeckCrewCapacity (capped at
    /// <see cref="MaxDeckCrew"/>) -- is spawned at the ship's crew frames, joins its formation and goes to the oars
    /// (ShipOrder). The rest of the roster is below deck, as natively;</item>
    /// <item>the party embarks on the campaign map (SetSailAtPosition): it is at sea from then, and PartyPresence stops
    /// showing its walking column.</item>
    /// </list>
    /// </summary>
    public static class NavalBoarding
    {
        public static int MaxDeckCrew = 24;
        /// <summary>Water under a berth (m) a live hull needs; shallower and it is moved to deep water when boarded.</summary>
        public static float DeepEnough = 4f;
        /// <summary>The hero rode up and lost his horse to the deck (TakeHelm spawns him on foot): he rides again ashore.</summary>
        private static bool _rodeAboard;

        public static MissionShip Board(NavalPortStreamer.Moored moored, out string report)
        {
            Mission mission = Mission.Current;
            MatrixFrame frame = moored.Frame;
            // A berth in shallow water (a village's port by a shallow shore: PortQuays.Berth's fallbacks) holds a moored
            // visual ship, not a live hull: aground it barely moves (navalplay at Gymos, 0.1 m/s with 15 oars). The live
            // ship goes to the deep water nearest the berth.
            if (WorldWater.DepthAt(mission.Scene, frame.origin.AsVec2) < DeepEnough &&
                NavalSpikeTest.FindSea(mission.Scene, frame.origin.AsVec2, out Vec2 deep, out Vec2 seaward, 600f))
            {
                frame.origin = new Vec3(deep.x, deep.y, frame.origin.z);
                frame.rotation.f = new Vec3(seaward.x, seaward.y, 0f);
                frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                Log.Info($"naval boarding: {moored.Ship.Name}'s berth is shallow; the live ship at the deep water {(deep - moored.Frame.origin.AsVec2).Length:F0} m off");
            }
            frame.origin.z = mission.Scene.GetWaterLevelAtPosition(frame.origin.AsVec2, true, false);
            NavalPortStreamer.Instance?.Remove(moored);
            LastClear = "";
            if (BattleSettings.NavalBoardClear)
            {
                frame = ClearOfShore(mission.Scene, frame);
                Log.Info("naval boarding: " + LastClear);
            }
            // Always (a diagnostic, cheap: one boarding): what the hull's footprint meets where it is spawned -- pier planks, posts,
            // quay, moored ships, ground. Read by navalplay ("the spawn spot", FAIL when anything is hit).
            {
                Vec2 ff = frame.rotation.f.AsVec2.Normalized();
                LastClearHits = FootprintHits(mission.Scene, frame.origin.AsVec2, ff, ff.LeftVec(), false, out LastClearSamples);
            }
            return BoardAt(moored.Ship, frame, new CampaignVec2(LivingWorld.SceneToMap(frame.origin.AsVec2), false), out report);
        }

        /// <summary>The last boarding's clearance check (naval_board_clear).</summary>
        public static string LastClear = "";
        /// <summary>The last boarding's spawn spot: footprint samples that met a body or ground, of how many.</summary>
        public static int LastClearHits = -1, LastClearSamples;

        /// <summary>naval_board_clear: the live hull is spawned clear of the quay. A moored visual ship lies alongside its quay;
        /// a live hull spawned on that spot shares space with the quay's body and is shoved out (navalplay at Lageta, 11-10: 2+ m/s
        /// with no oars manned a second after boarding, then a heel of 15-74 degrees with the deck under water; a hero on deck
        /// went over the side). The hull's footprint (36 x 10 m, every 4 m) is tested: water shallower than the draft, or any
        /// body or ground between 6 m over the water and the keel, blocks a sample. If the berth is blocked the hull goes
        /// to the nearest clear spot around it (rings every 3 m out to 60 m, 16 directions each, heading kept); if none is
        /// clear, to the nearest deep water (NavalSpikeTest.FindSea, heading seaward) -- never the blocked berth (11-11: the
        /// user saw Red Dolphin's hull run through Lageta's pier; the 24 m abeam search found nothing and kept the berth).
        /// The footprint is 40 x 13 m, every 2 m along and five lines across, rays 0.25 m thick (posts as well as planks).</summary>
        internal static MatrixFrame ClearOfShore(Scene scene, MatrixFrame frame)
        {
            Vec2 f = frame.rotation.f.AsVec2.Normalized();
            Vec2 side = f.LeftVec();
            Vec2 at = frame.origin.AsVec2;
            int hits0 = FootprintHits(scene, at, f, side, false, out int samples);
            if (hits0 == 0)
            {
                LastClear = $"the berth's footprint is clear ({samples} samples)";
                return frame;
            }
            int tried = 0;
            for (float r = 3f; r <= 60f; r += 3f)
            {
                for (int k = 0; k < 16; k++)
                {
                    float a = k * (MathF.PI / 8f);
                    Vec2 p = at + side * (r * MathF.Cos(a)) + f * (r * MathF.Sin(a));
                    tried++;
                    if (FootprintHits(scene, p, f, side, true, out _) != 0) continue;
                    frame.origin = new Vec3(p.x, p.y, scene.GetWaterLevelAtPosition(p, true, false));
                    LastClear = $"the berth's footprint hit {hits0} of {samples} samples; the live ship {r:F0} m off it, clear ({tried} spots tried)";
                    return frame;
                }
            }
            if (NavalSpikeTest.FindSea(scene, at, out Vec2 sea, out Vec2 seaward, 600f))
            {
                frame.origin = new Vec3(sea.x, sea.y, scene.GetWaterLevelAtPosition(sea, true, false));
                frame.rotation.f = new Vec3(seaward.x, seaward.y, 0f);
                frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
                LastClear = $"the berth's footprint hit {hits0} of {samples} samples; nothing clear within 60 m ({tried} spots), the live ship in the deep water {(sea - at).Length:F0} m off, heading seaward";
                return frame;
            }
            LastClear = $"the berth's footprint hit {hits0} of {samples} samples; nothing clear within 60 m and no deep water within 600 m: left at the berth";
            return frame;
        }

        private static int FootprintHits(Scene scene, Vec2 at, Vec2 f, Vec2 side, bool stopAtFirst, out int samples)
        {
            const float HalfLength = 20f, HalfBeam = 6.5f, Draft = 2.5f, Above = 6f;
            int hits = 0;
            samples = 0;
            for (float x = -HalfLength; x <= HalfLength + 0.01f; x += 2f)
            {
                for (float y = -HalfBeam; y <= HalfBeam + 0.01f; y += HalfBeam / 2f)
                {
                    Vec2 p = at + f * x + side * y;
                    samples++;
                    bool hit = WorldWater.DepthAt(scene, p) < Draft;
                    if (!hit)
                    {
                        float water = WorldWater.SurfaceAt(scene, p);
                        hit = scene.RayCastForClosestEntityOrTerrain(new Vec3(p.x, p.y, water + Above), new Vec3(p.x, p.y, water - Draft), out float _, 0.25f, BodyFlags.None);
                    }
                    if (!hit) continue;
                    hits++;
                    if (stopAtFirst) return hits;
                }
            }
            return hits;
        }

        /// <summary>The party boards <paramref name="ship"/> as a live ship at <paramref name="frame"/> (a berth, or any
        /// shore: ShoreLaunch) and is at sea at <paramref name="map"/> on the campaign map.</summary>
        public static MissionShip BoardAt(Ship ship, MatrixFrame frame, CampaignVec2 map, out string report)
        {
            Mission mission = Mission.Current;
            var ships = mission.GetMissionBehavior<NavalShipsLogic>();
            var agents = mission.GetMissionBehavior<NavalAgentsLogic>();
            NavalWorldLogic.EnsureTeamData(agents);   // (UpdateTeamAgentsData would wipe the records of ships already out)
            MissionShip live = NavalWorldLogic.Spawn(ships, ship, frame, mission.PlayerTeam, false, out long ms);
            return BoardLive(live, map, $"live ship in {ms} ms", out report);
        }

        /// <summary>The party boards a live ship already in the world (a ship left anchored at a shore).</summary>
        public static MissionShip BoardLive(MissionShip live, CampaignVec2 map, string how, out string report)
        {
            Mission mission = Mission.Current;
            var agents = mission.GetMissionBehavior<NavalAgentsLogic>();
            live.SetAnchor(false, true);
            // naval_helm_seat: the crew first, then the hero to the helm. SpawnCrew's ship order (SetShipOrderActive) hands the
            // ship's formation to the AI; with the hero already piloting, the DLC's UpdateController then stood him down
            // (IsPlayerControlled with an AI-controlled formation -> StopUsingGameObject, controller AI) a moment after
            // boarding, at the stern, where he went into the sea (clearon2, 11-10 21:45: 0.2 m from the helm, not using it,
            // then -1.39 m, in the water). Seated last, his piloting is what UpdateController sees last: the formation goes
            // to the player and stays there.
            Agent hero;
            int crew;
            if (BattleSettings.NavalHelmSeat)
            {
                crew = SpawnCrew(mission, agents, live);
                hero = TakeHelm(mission, live);
            }
            else
            {
                hero = TakeHelm(mission, live);
                crew = SpawnCrew(mission, agents, live);
            }
            MobileParty.MainParty.SetSailAtPosition(map);
            // As native's SetSail: boarded on foot during a settlement's unseen visit ("[F] Board" on a quay inside it).
            if (PlayerEncounter.Current != null && MobileParty.MainParty.CurrentSettlement != null) PlayerEncounter.Finish(true);
            NavalPortStreamer.Instance?.FleetLeft();   // (the other ships of the fleet were moored there too)
            report = $"{live.ShipOrigin.Name} ({live.ShipOrigin.Hull.StringId}) boarded: {how}, hero at the helm " +
                     $"{live.ShipControllerMachine?.PilotAgent == hero} (seated {LastSeated}), controller {live.Controller?.ControllerType}, {crew} crew on deck, " +
                     $"party at sea {MobileParty.MainParty.IsCurrentlyAtSea}";
            Log.Info("naval boarding: " + report);
            return live;
        }

        /// <summary>Going ashore from a live ship (ShoreLaunch, Portage): the hero leaves the helm and steps onto
        /// <paramref name="land"/>, the deck crew go below (they fade; the party's walking column shows them again
        /// ashore), and the party disembarks there on the campaign map. The ship itself is the caller's: left anchored
        /// as the parked fleet, or taken away.</summary>
        public static int GoAshore(MissionShip ship, Vec3 land, CampaignVec2 landMap)
        {
            Mission mission = Mission.Current;
            Agent me = mission.MainAgent;
            if (me != null && me.IsActive())
            {
                if (me.IsUsingGameObject) me.StopUsingGameObject(true);
                me.TeleportToPosition(land);
                if (_rodeAboard)
                {
                    // The horse came along below deck; the hero's agent is the one that can have it.
                    _rodeAboard = false;
                    CharacterObject hero = Hero.MainHero.CharacterObject;
                    Vec2 dir = me.LookDirection.AsVec2.Normalized();
                    me.FadeOut(true, true);
                    me = mission.SpawnAgent(global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(new AgentBuildData(hero).Team(mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                        .InitialPosition(in land).InitialDirection(in dir).Controller(AgentControllerType.Player), PartyBase.MainParty));   // troop_livery (R-102)
                    me.WieldInitialWeapons();
                }
            }
            int gone = 0;
            foreach (Agent a in mission.Agents.Where(a => a != me && a.IsActive() && a.IsHuman && a.Team == mission.PlayerTeam && ship.GetIsAgentOnShip(a)).ToList())
            {
                a.FadeOut(true, true);
                gone++;
            }
            MobileParty.MainParty.DisembarkToPosition(landMap);
            return gone;
        }

        internal static Agent TakeHelm(Mission mission, MissionShip ship)
        {
            Agent me = mission.MainAgent;
            StandingPoint helm = ship.ShipControllerMachine?.PilotStandingPoint;
            Vec3 at = (helm != null ? helm.GameEntity.GlobalPosition : ship.GetCaptainSpawnGlobalFrame().origin) + new Vec3(0f, 0f, 0.3f);
            if (me == null || !me.IsActive() || me.MountAgent != null)
            {
                CharacterObject hero = Hero.MainHero.CharacterObject;
                if (me?.MountAgent != null || !hero.Equipment[EquipmentIndex.Horse].IsEmpty) _rodeAboard = true;
                Vec2 dir = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
                me?.FadeOut(true, true);
                var data = new AgentBuildData(hero).Team(mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.Player).NoHorses(true);
                global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, PartyBase.MainParty);   // troop_livery (R-102)
                me = mission.SpawnAgent(data);
                me.WieldInitialWeapons();
            }
            else
            {
                me.TeleportToPosition(at);
            }
            if (helm != null) me.HandleStartUsingAction(helm, -1);
            LastSeated = false;
            // naval_helm_seat: seated the DLC's own way (what its spawn does for a pilot: NavalAgentsLogic
            // TryUseMachineAndDetachAgent -> OnPilotAssignedDuringSpawn). UseGameObject on a point that locks its user's frame
            // gives the agent a scripted target in WORLD space (SetTargetPositionAndDirection); nothing moves that target with
            // the ship, so the hero held the spot where the helm was while the deck sailed on. OnPilotAssignedDuringSpawn puts
            // him on the point, turns scripted movement off (he then rides the deck like the crew) and sets the helm pose.
            if (helm != null && BattleSettings.NavalHelmSeat && ship.ShipControllerMachine.PilotAgent == me)
            {
                try
                {
                    ship.ShipControllerMachine.OnPilotAssignedDuringSpawn();
                    LastSeated = true;
                }
                catch (Exception e) { Log.Info($"naval boarding: the helm seat failed: {e.GetType().Name}: {e.Message}"); }
            }
            return me;
        }

        /// <summary>The last TakeHelm seated the hero the DLC's way (naval_helm_seat).</summary>
        public static bool LastSeated;

        /// <summary>The hero is this ship's pilot and stands at its helm (within 3 m). The DLC's GetIsAgentOnShip can say
        /// no for a seated pilot (navalplay 11-10 15:41: 0.4 m from the helm, using it, the ship 4 m on -- "on board False"),
        /// and NavalAtSea then re-boarded him onto a fresh hull while the first sailed on without him.</summary>
        public static bool AtHelm(MissionShip ship, Agent me)
        {
            ShipControllerMachine helm = ship?.ShipControllerMachine;
            StandingPoint point = helm?.PilotStandingPoint;
            return me != null && point != null && helm.PilotAgent == me &&
                   (me.Position - point.GameEntity.GlobalPosition).AsVec2.Length < 3f;
        }

        private static int SpawnCrew(Mission mission, NavalAgentsLogic agents, MissionShip ship)
        {
            int want = Math.Min(MaxDeckCrew, ship.ShipOrigin.MainDeckCrewCapacity);
            var troops = MobileParty.MainParty.MemberRoster.GetTroopRoster()
                .Where(e => !e.Character.IsHero && e.Number - e.WoundedNumber > 0)
                .SelectMany(e => Enumerable.Repeat(e.Character, e.Number - e.WoundedNumber))
                .Take(want).ToList();
            Formation formation = ship.Formation;
            int n = 0;
            foreach (CharacterObject troop in troops)
            {
                if (!ship.GetNextCrewSpawnGlobalFrame(out MatrixFrame at)) at = ship.GetNextOuterInnerSpawnGlobalFrame();
                Vec2 dir = at.rotation.f.AsVec2.Normalized();
                Vec3 pos = at.origin;
                var data = new AgentBuildData(troop).Team(mission.PlayerTeam)
                    .TroopOrigin(new PartyAgentOrigin(PartyBase.MainParty, troop, -1, default, false))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, PartyBase.MainParty);   // troop_livery (R-102)
                Agent a = mission.SpawnAgent(data);
                if (a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
                a.Formation = formation;
                try { agents.AddAgentToShip(a, ship); }
                catch (NullReferenceException)
                {
                    // No crew record for the ship's team (EnsureTeamData could not add it): no deck crew rather than a
                    // crewman the DLC cannot track (stepping off would crash in RemoveAgentFromShip).
                    a.FadeOut(true, true);
                    Log.Info($"naval boarding: {ship.ShipOrigin.Name} has no crew record for its team -- no deck crew");
                    break;
                }
                n++;
            }
            if (n > 0)
            {
                ship.ShipOrder.FormationJoinShip(formation);
                ship.SetShipOrderActive(true);
                ship.ShipOrder.SetOrderOarsmenLevel(2);
            }
            return n;
        }
    }
}
