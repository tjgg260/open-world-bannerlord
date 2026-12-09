using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using NavalDLC.Missions.ShipActuators;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The per-mission setup every War Sails mission controller does (DefaultNavalMissionLogic, NavalRaid's spawn logic,
    /// the storyline controllers), which the ship logics themselves assume:
    /// - SailWindProfile, a static table of sail lift/drag by wind angle. MissionSail reads it while a ship is built
    ///   (ShipActuators.LoadSails -> InitSailRotationAccordingToWindDirection): without it, spawning a ship throws
    ///   inside InitForMission and leaves a half-built ship that crashes the game. Created here, freed at the end.
    /// - The scene wind turned by the scene's north rotation, and the water strength from the wind speed
    ///   (DefaultNavalMissionLogic.UpdateSceneWindDirection / UpdateSceneWaterStrength: wind m/s * 10 / 30).
    /// - Deployment finished. MissionShip.OnTick switches the helm to the player and ticks the ship's orders (crew to
    ///   the oars) only once Mission.IsDeploymentFinished. Battles set it through the internal
    ///   Mission.OnDeploymentFinished when their initial spawn completes; the open world never spawns a battle side, so
    ///   the flag alone is set here (the broadcast would also reach every settlement's siege machines).
    /// </summary>
    public class NavalWorldLogic : MissionLogic
    {
        private bool _deploymentSet;

        public override void OnBehaviorInitialize()
        {
            if (!SailWindProfile.IsSailWindProfileInitialized) SailWindProfile.InitializeProfile();
        }

        /// <summary>The roughest sea the open world makes (a fresh breeze); storms are the weather's.</summary>
        public static float MaxWaterStrength = 1.5f;

        public override void AfterStart()
        {
            PrewarmJit();
            if (BattleSettings.NavalWaveSounds) Mission.SetCloseProximityWaveSoundsEnabled(true);   // as NavalMissionState.OpenNew (only the spike had it)
            Scene scene = Mission.Scene;
            Vec2 wind = scene.GetGlobalWindVelocity();
            if (wind.IsNonZero())
            {
                wind.RotateCCW(scene.GetNorthRotation());
                scene.SetGlobalWindVelocity(in wind);
            }
            // The waves follow the campaign's wind there (native's DefaultNavalMissionLogic: wind m/s * 10 / 30), between the
            // scene's own calm and a fresh sea; the sails keep the scene's wind. The scene's 7.8 m/s made it 2.6 under a
            // campaign calm of 0.26: swell over the longships' low decks (the user, 2026-10-21: "the water kept lapping
            // above them").
            float before = scene.GetWaterStrength();
            float fromCampaign = NavalWorld.CampaignWind.Length * 10f / 30f;
            scene.SetWaterStrength(Math.Max(Math.Min(before, 0.5f), Math.Min(MaxWaterStrength, fromCampaign)));
            Log.Info($"naval: sail wind table ready; wind {wind} ({wind.Length:F1} m/s); water strength {before:F2} -> {scene.GetWaterStrength():F2} " +
                     $"(the campaign's wind {NavalWorld.CampaignWind.Length:F1} m/s, wave strength {NavalWorld.CampaignWaveStrength:F2})");
        }

        public override void OnMissionTick(float dt)
        {
            ShipPrewarm.Tick(Mission);
            if (_deploymentSet) return;
            _deploymentSet = true;
            if (Mission.IsDeploymentFinished) return;
            typeof(Mission).GetProperty(nameof(Mission.IsDeploymentFinished), BindingFlags.Instance | BindingFlags.Public)?.SetValue(Mission, true);
            Log.Info($"naval: open world marked deployment-finished ({Mission.IsDeploymentFinished}), so ships take helm and order changes");
        }

        public override void OnMissionStateFinalized()
        {
            if (SailWindProfile.IsSailWindProfileInitialized) SailWindProfile.FinalizeProfile();
        }

        /// <summary>
        /// The first ship spawn of a session JIT-compiled most of the DLC's ship code inside the spawn (~150 ms of the
        /// first spawn's ~250). A background thread compiles every method of NavalDLC.dll ahead
        /// (RuntimeHelpers.PrepareMethod: compiles only, runs nothing; the JIT is thread-safe).
        /// </summary>
        private static bool _jitStarted;

        private static void PrewarmJit()
        {
            if (_jitStarted) return;
            _jitStarted = true;
            var t = new System.Threading.Thread(() =>
            {
                var sw = Stopwatch.StartNew();
                int done = 0, failed = 0;
                Type[] types;
                try { types = typeof(MissionShip).Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types; }
                foreach (Type type in types)
                {
                    if (type == null || type.ContainsGenericParameters) continue;
                    const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                    foreach (MethodBase m in ((MethodBase[])type.GetMethods(all)).Concat(type.GetConstructors(all)))
                    {
                        if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null) continue;
                        try
                        {
                            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
                            done++;
                        }
                        catch (Exception)
                        {
                            failed++;
                        }
                    }
                }
                Log.Info($"naval: {done} NavalDLC methods compiled ahead in {sw.ElapsedMilliseconds} ms on a background thread ({failed} could not be)");
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "CWE naval JIT prewarm" };
            t.Start();
        }

        /// <summary>NavalShipsLogic.TeleportShip, safe for ships without a crew record: the ship moves first, then the DLC's
        /// NavalAgentsLogic.OnShipTeleported moves the ship's agents, and for a ship whose team has no agents data
        /// (GetActiveAgentsOfShip: a mirrored party's ship, the ferry) that throws a NullReferenceException -- which, from
        /// a mission tick, ended the game (combined naval run 2026-10-20, NavalPartyMirror's catch-up). The ship has
        /// moved by then; agents aboard a crewless ship are the caller's to move.</summary>
        public static void Teleport(NavalShipsLogic ships, MissionShip ship, MatrixFrame frame, bool checkFreeArea)
        {
            try
            {
                // The cause: the ship's team side has no entry in NavalAgentsLogic._teamAgentsData (the teams it was
                // built from predate the team). Then there are no agents of the ship to move: the ship alone
                // (TeleportShipAux, what TeleportShip does before raising its event).
                if (!HasCrewRecord(ship) && TeleportAux != null)
                {
                    object[] args = { ship, frame, checkFreeArea, false, true };
                    try { TeleportAux.Invoke(ships, args); return; }
                    catch (Exception e) { if (_teleportNre++ == 0) Log.Info($"naval: TeleportShipAux by reflection failed ({e.GetType().Name}); the DLC's teleport instead"); }
                }
                ships.TeleportShip(ship, frame, checkFreeArea);
            }
            catch (NullReferenceException)
            {
                if (_teleportNre++ == 0) Log.Info($"naval: {ship.ShipOrigin?.Name} teleported; the DLC's agent move had no crew record for it (NullReferenceException, ignored)");
            }
        }

        private static int _teleportNre, _ensureWarned;

        /// <summary>How a live ship sits in the water (the user, 2026-10-21: "the water kept lapping above them"): its
        /// origin and its deck's height (the captain's spawn frame) against the water under it as the physics samples it
        /// (the renderer's surface) and any water plane drawn there (WorldWater), the physics' submerged height, mass,
        /// pitch/roll, sinking state, and the scene's wave strength.</summary>
        public static string Waterline(MissionShip s)
        {
            if (s == null) return "no ship";
            try
            {
                Scene scene = s.GameEntity.Scene;
                MatrixFrame f = s.GlobalFrame;
                Vec2 p = f.origin.AsVec2;
                float water = scene.GetWaterLevelAtPosition(p, true, false);
                float plane = WorldWater.PlaneAt(scene, p);
                float deck = s.GetCaptainSpawnGlobalFrame().origin.z;
                Vec3 fw = f.rotation.f; Vec3 side = f.rotation.s;
                float pitch = (float)(Math.Asin(Math.Max(-1f, Math.Min(1f, fw.z / Math.Max(0.001f, fw.Length)))) * 180.0 / Math.PI);
                float roll = (float)(Math.Asin(Math.Max(-1f, Math.Min(1f, side.z / Math.Max(0.001f, side.Length)))) * 180.0 / Math.PI);
                return $"{s.ShipOrigin?.Name} ({s.ShipOrigin?.Hull?.StringId}): origin {f.origin.z - water:+0.00;-0.00} m, deck {deck - water:+0.00;-0.00} m over the water ({water:F2}" +
                       $"{(float.IsNaN(plane) ? "" : $"; a water plane drawn at {plane:F2}")}); submerged {s.Physics.StabilitySubmergedHeightOfShip:F2} m, mass {s.Physics.Mass:F0}, " +
                       $"pitch {pitch:F1} roll {roll:F1}, {s.Physics.NavalSinkingState}, wave strength {scene.GetWaterStrength():F2}";
            }
            catch (Exception e)
            {
                return $"{s.ShipOrigin?.Name}: waterline not read ({e.GetType().Name})";
            }
        }

        /// <summary>Where the camera and the player are against the water (the user's "two layers of water",
        /// 2026-10-21: under the sea, or under a water plane drawn above it?): camera and player z over the renderer's
        /// surface there and any water plane covering it, and whether the player is on a ship's deck.</summary>
        public static string CameraLine()
        {
            Mission m = Mission.Current;
            if (m?.Scene == null) return "no scene";
            Scene scene = m.Scene;
            Vec3 cam = scene.LastFinalRenderCameraPosition;
            float camWater = scene.GetWaterLevelAtPosition(cam.AsVec2, true, false);
            float camPlane = WorldWater.PlaneAt(scene, cam.AsVec2);
            Agent me = m.MainAgent;
            string player = "no player";
            if (me != null && me.IsActive())
            {
                Vec3 p = me.Position;
                float w = scene.GetWaterLevelAtPosition(p.AsVec2, true, false);
                bool deck = m.GetMissionBehavior<NavalShipsLogic>()?.AllShips.Any(s => s.GetIsAgentOnShip(me)) == true;
                player = $"player {p.z - w:+0.00;-0.00} m over the sea, on a deck {deck}";
            }
            return $"camera at ({cam.x:F0},{cam.y:F0},{cam.z:F2}): {cam.z - camWater:+0.00;-0.00} m over the sea ({camWater:F2})" +
                   $"{(float.IsNaN(camPlane) ? ", no water plane over it" : $", {cam.z - camPlane:+0.00;-0.00} m over a water plane at {camPlane:F2}")}; {player}";
        }

        /// <summary>ReachabilityGuard.ShipExempt: an agent aboard a ship, or any agent while a sea battle is fought
        /// (MissionTeamAIType NavalBattle: crews on bridges, swimmers).</summary>
        public static bool OnShipOrInSeaBattle(Agent a)
        {
            Mission m = Mission.Current;
            if (m == null || a == null) return false;
            if (m.IsNavalBattle) return true;
            var ships = m.GetMissionBehavior<NavalShipsLogic>();
            if (ships == null) return false;
            foreach (MissionShip s in ships.AllShips)
            {
                if (s.GetIsAgentOnShip(a)) return true;
            }
            return false;
        }

        /// <summary>The DLC's agents data for every team now in the mission, without clearing what is there.
        /// NavalAgentsLogic.UpdateTeamAgentsData rebuilds its per-team records from scratch: every ship already in the
        /// world and every crew on it lose theirs, and the next crewman stepping off his ship
        /// (AgentNavalComponent.CheckAgentOffShip -> RemoveAgentFromShip -> RemoveAgentAux) dereferences a ship record
        /// that is gone -- a NullReferenceException in the agent tick that ended the game (combined naval run
        /// 2026-10-21 03:08, at the second boarding). Here only the missing teams are added (as UpdateTeamAgentsData
        /// makes them), and every ship of a team that had none is registered with it (NavalTeamAgents.OnShipSpawned).</summary>
        public static void EnsureTeamData(NavalAgentsLogic agents)
        {
            if (agents == null || TeamAgentsData == null) return;
            try
            {
                // MBList<NavalTeamAgents>: read as a sequence, added to with its own Add (it is not a non-generic IList).
                object list = TeamAgentsData.GetValue(agents);
                MethodInfo add = list?.GetType().GetMethod("Add", BindingFlags.Instance | BindingFlags.Public);
                if (!(list is System.Collections.IEnumerable seq) || add == null)
                {
                    if (_ensureWarned++ == 0) Log.Info($"naval: EnsureTeamData: the DLC's team agents list is {list?.GetType().Name ?? "null"} (no Add) -- not ensured");
                    return;
                }
                Type tt = typeof(NavalAgentsLogic).Assembly.GetType("NavalDLC.Missions.MissionLogics.NavalTeamAgents");
                ConstructorInfo ctor = tt?.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .FirstOrDefault(c => c.GetParameters().Length == 3);
                // NavalTeamAgents.TeamSide is an internal readonly field (not a property).
                MethodInfo onSpawned = tt?.GetMethod("OnShipSpawned", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (ctor == null)
                {
                    if (_ensureWarned++ == 0) Log.Info("naval: EnsureTeamData: NavalTeamAgents' constructor or TeamSide not found -- not ensured");
                    return;
                }
                var have = new System.Collections.Generic.HashSet<TeamSideEnum>();
                foreach (object t in seq) { object v = SideOf(t); if (v is TeamSideEnum ts) have.Add(ts); }
                var ships = Mission.Current?.GetMissionBehavior<NavalShipsLogic>();
                foreach (Team team in Mission.Current.Teams)
                {
                    if (have.Contains(team.TeamSide)) continue;
                    object data = ctor.Invoke(new object[] { agents, team.Side, team.TeamSide });
                    add.Invoke(list, new[] { data });
                    have.Add(team.TeamSide);
                    int n = 0;
                    if (onSpawned != null && ships != null)
                    {
                        foreach (MissionShip s in ships.AllShips.Where(x => x.Team == team))
                        {
                            object[] args = onSpawned.GetParameters().Length == 2 ? new object[] { s, false } : new object[] { s };
                            try { onSpawned.Invoke(data, args); n++; } catch (Exception e) { Log.Info($"naval: registering {s.ShipOrigin?.Name} with its team failed: {e.InnerException?.Message ?? e.Message}"); }
                        }
                    }
                    Log.Info($"naval: agents data added for team {team.TeamSide} ({team.Side}), {n} of its ships registered");
                }
            }
            catch (Exception e)
            {
                Log.Info($"naval: EnsureTeamData failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static readonly MethodInfo TeleportAux = typeof(NavalShipsLogic).GetMethod("TeleportShipAux", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo TeamAgentsData = typeof(NavalAgentsLogic).GetField("_teamAgentsData", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>A NavalTeamAgents' TeamSide (an internal field; a property in case a DLC version changes it).</summary>
        private static object SideOf(object teamAgents)
        {
            Type t = teamAgents.GetType();
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo f = t.GetField("TeamSide", all);
            if (f != null) return f.GetValue(teamAgents);
            return t.GetProperty("TeamSide", all)?.GetValue(teamAgents);
        }

        /// <summary>Whether the DLC's agents logic has a record for the ship's team side (GetActiveAgentsOfShip works).</summary>
        private static bool HasCrewRecord(MissionShip ship)
        {
            var agents = Mission.Current?.GetMissionBehavior<NavalAgentsLogic>();
            if (agents == null || ship.Team == null || TeamAgentsData == null) return true;
            if (!(TeamAgentsData.GetValue(agents) is System.Collections.IEnumerable list)) return true;
            foreach (object t in list)
            {
                if (t != null && Equals(SideOf(t), ship.Team.TeamSide)) return true;
            }
            return false;
        }

        /// <summary>A live ship from a campaign ship (or any IShipOrigin) into the running world. After deployment the
        /// DLC never spawns ships, so the ship finishes its own deployment here (FinalizeDeployment(true): oar, helm,
        /// hook and bridge machines, wake and spray, IsDeployed). Spawn time is logged: it is a frame hitch.</summary>
        public static MissionShip Spawn(NavalShipsLogic ships, IShipOrigin origin, MatrixFrame frame, Team team, bool anchored, out long ms,
            ShipPrewarm.Prepared prepared = null, bool initializeMachines = true)
        {
            EnsureTeamData(Mission.Current?.GetMissionBehavior<NavalAgentsLogic>());   // the ship's team must have a record
            var sw = Stopwatch.StartNew();
            int calls0 = ShipNavmeshFaces.Calls, fast0 = ShipNavmeshFaces.FastCalls, imports0 = ShipNavmeshFaces.Imports;
            double faceMs0 = ShipNavmeshFaces.Ms, importMs0 = ShipNavmeshFaces.ImportMs;
            MissionShip ship;
            ShipNavmeshFaces.Tracking = true;
            ShipPrewarm.BeginSpawn(prepared);
            try
            {
                ship = ships.SpawnShip(origin, in frame, team, null, anchored);
            }
            finally
            {
                ShipNavmeshFaces.Tracking = false;
                ShipPrewarm.EndSpawn(prepared);
            }
            long spawnMs = sw.ElapsedMilliseconds;
            LastFaceCalls = ShipNavmeshFaces.Calls - calls0;
            LastFastFaceCalls = ShipNavmeshFaces.FastCalls - fast0;
            LastFaceMs = ShipNavmeshFaces.Ms - faceMs0;
            LastImports = ShipNavmeshFaces.Imports - imports0;
            LastImportMs = ShipNavmeshFaces.ImportMs - importMs0;
            try
            {
                ship.FinalizeDeployment(initializeMachines);   // (false for a ship back from the pool: its machines were set up once)
            }
            catch (Exception e)
            {
                Log.Info($"naval: FinalizeDeployment of {origin.Name} failed: {e.GetType().Name}: {e.Message}");
            }
            if (anchored) ship.SetAnchor(true, true);
            ms = sw.ElapsedMilliseconds;
            Log.Info($"naval: spawned {origin.Name} ({origin.Hull.StringId}) in {spawnMs} ms (+{ms - spawnMs} ms deployment); " +
                     $"face switches {LastFaceCalls} ({LastFastFaceCalls} by index) {LastFaceMs:F0} ms, navmesh imports {LastImports} {LastImportMs:F0} ms");
            return ship;
        }

        /// <summary>
        /// naval_ship_pool: a live ship parked in War Sails' own removed-ship pool rather than destroyed. NavalShipsLogic.RemoveShipAux
        /// keeps a removed ship only in deployment mode: it leaves AllShips, its formation and assignment as any removal does, is set
        /// removed (its tick requirement None), its velocities zeroed and its entity disabled and made invisible (physics off, its
        /// deck faces off: MissionObject.SetDisabledAndMakeInvisible), and goes in _removedShipsPool. SpawnShip with the same
        /// IShipOrigin takes it back from there: enabled and visible, given the new formation, and moved by TeleportShipAux (what
        /// <see cref="Teleport"/> calls) to the spawn frame, with no prefab instantiated and no MissionShipFactory. Out of deployment
        /// the open world's RemoveShip destroys the entity, so the ships logic's IsDeploymentMode is set for the one call through its
        /// private setter (not SetDeploymentMode, whose turn to false destroys the pool) and set back. The agents logic keeps its own
        /// flag, so a crew is handled as any removal's. True only when the ship is in the pool afterwards.
        /// </summary>
        public static bool Park(NavalShipsLogic ships, MissionShip ship)
        {
            if (ships == null || ship == null || DeploymentModeSetter == null || RemovedPool == null || ships.IsMissionEnding) return false;
            bool was = ships.IsDeploymentMode;
            try
            {
                if (!was) DeploymentModeSetter.Invoke(ships, new object[] { true });
                ships.RemoveShip(ship);
            }
            finally
            {
                if (!was) DeploymentModeSetter.Invoke(ships, new object[] { false });
            }
            return IsParked(ships, ship);
        }

        /// <summary>Whether the ship lies in War Sails' removed-ship pool, its entity still there (a SetDeploymentMode(false) by any
        /// logic empties the pool and removes the entities).</summary>
        public static bool IsParked(NavalShipsLogic ships, MissionShip ship)
        {
            if (ships == null || ship == null || RemovedPool == null) return false;
            try
            {
                return RemovedPool.GetValue(ships) is System.Collections.IList pool && pool.Contains(ship) && ship.GameEntity.IsValid;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static readonly MethodInfo DeploymentModeSetter = typeof(NavalShipsLogic).GetProperty(nameof(NavalShipsLogic.IsDeploymentMode),
            BindingFlags.Instance | BindingFlags.Public)?.GetSetMethod(true);
        private static readonly FieldInfo RemovedPool = typeof(NavalShipsLogic).GetField("_removedShipsPool", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>The last Spawn's navmesh work: SetAbilityOfFacesWithId calls (and how many took the by-index path)
        /// and their time; ImportNavigationMeshPrefab calls and time.</summary>
        public static int LastFaceCalls, LastFastFaceCalls, LastImports;
        public static double LastFaceMs, LastImportMs;
    }
}
