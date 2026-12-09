using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Interiors
{
    public enum EnterResult
    {
        /// <summary>The player is inside now.</summary>
        Entered,
        /// <summary>The interior is still streaming in; the player is moved inside as soon as it is ready.</summary>
        Loading,
        /// <summary>On horseback: native doors refuse mounted agents too.</summary>
        Mounted,
        /// <summary>No such interior in this world, or no player.</summary>
        Unavailable,
        /// <summary>Native's access rules keep the player out (InteriorAccess: rank, crime, hostility; a bribe not paid).</summary>
        Refused,
    }

    /// <summary>A spawn prop / usable point / exit of the current interior, in world coordinates.</summary>
    public struct InteriorSpot
    {
        public string Name;          // prefab (sp_tavernkeeper, sp_npc_wait_wall, bd_chair_e, _barrier_passage_center, ...)
        public string[] Tags;        // the scene entity's own tags (npc_common, sp_notable, ...); prefab tags are on the live entity
        public MatrixFrame Frame;
    }

    /// <summary>The interior the player is in (or one that is loaded).</summary>
    public sealed class InteriorInfo
    {
        public string SettlementId, LocationId, Scene;
        /// <summary>The pocket's frame: the interior's sp_player sits at its origin.</summary>
        public MatrixFrame Pocket;
        /// <summary>Where the player arrives (sp_player) and the interior's exit door.</summary>
        public Vec3 Entry, ExitDoor;
        /// <summary>The door outside it in the settlement (passage prefab origin).</summary>
        public Vec3 OutsideDoor;
        /// <summary>The interior's copied piece roots (their children are the scene's entities, scripts and all).</summary>
        public IReadOnlyList<GameEntity> Entities;
        /// <summary>Its navmesh's runtime face id (all its faces), or -1.</summary>
        public int NavFaceId;
        public List<InteriorSpot> Spots;
        /// <summary>The scene's native spawn spots (tags resolved through their prefabs), world frames: where its cast
        /// stands (spawnpoint_tavernkeeper, sp_tavern_wench, musician, sp_throne, sp_prisoner, npc_common, ...).</summary>
        public List<InteriorSpot> SpawnSpots;

        /// <summary>Spots whose prefab or tags match, e.g. Spots("sp_tavernkeeper"), Spots("npc_common").</summary>
        public IEnumerable<InteriorSpot> SpotsNamed(string nameOrTag) =>
            Spots.Where(s => s.Name == nameOrTag || s.Tags.Contains(nameOrTag));
    }

    /// <summary>
    /// Settlement interiors in the open world (tavern, lord's hall, dungeon of every town and castle): see
    /// <see cref="InteriorLoader"/>. The interaction framework's "Enter" handler calls <see cref="Enter"/> for a
    /// door (<see cref="DoorNear"/> / <see cref="DoorOf"/> map a passage to its settlement and location), and people
    /// systems read <see cref="Current"/> to place the native cast at its spots.
    /// </summary>
    public static class Interiors
    {
        internal static InteriorLoader Loader;

        private static readonly string[] ShutRooms = { "tavern", "lordshall", "prison" };

        /// <summary>interiors_closed: this room kind has no pocket and its door stays shut (tavern, lordshall, prison); its people
        /// stand outside the door.</summary>
        public static bool IsClosedRoom(string location) => BattleSettings.InteriorsClosed && Array.IndexOf(ShutRooms, location) >= 0;

        /// <summary>As <see cref="IsClosedRoom(string)"/>, except a room placed in its own building (interiors_in_buildings) is open.</summary>
        public static bool IsClosedRoom(string settlement, string location) =>
            IsClosedRoom(location) && !(settlement != null && InBuildings.IsPlaced(settlement, location));

        public static event Action<InteriorInfo> Entered, Exited;

        /// <summary>A pocket is about to be hidden (settlement, location): whoever stands in it must go first -- a hidden
        /// pocket's floor has no collision, and agents left in it fall into the town below.</summary>
        public static event Action<string, string> Hiding;

        /// <summary>Adds the loader to the open-world mission (one-line hook in SubModule), and its test when asked for.</summary>
        public static void Register(Mission mission)
        {
            if (mission.SceneName == null || !mission.SceneName.StartsWith("cwe_") || !BattleSettings.InteriorsOn) return;
            mission.AddMissionBehavior(new InteriorLoader());
            InteriorLighting.PatchLightCycle();   // interiors' torches keep their fire (instead of flipping the scene's indoor flag)
            Interaction.InteractionHub.Register(new DoorHandler());   // "Enter" / "Leave" on doors (when the hub is up)
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("interiors")) mission.AddMissionBehavior(new AutoTestInteriors());
            // Seamless doors: walked through, no loading or teleport (the "interiors" test keeps the Enter interaction).
            // (The doorway stills capture is the interiors test's too, and needs the portals.)
            if (!(AutoTest.Enabled && AutoTest.Arguments.Contains("interiors") && !AutoTest.Arguments.Contains("portal") &&
                  !AutoTest.Arguments.Any(a => a.StartsWith("doorstills")))) PortalDoors.Register(mission);
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("portal")) mission.AddMissionBehavior(new AutoTestPortal());
            // disable_behaviors.txt (tests only) containing "people": no native cast (bisecting a crash).
            string off = System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt");
            bool noPeople = System.IO.File.Exists(off) && System.IO.File.ReadAllText(off).Contains("people");
            if (TaleWorlds.CampaignSystem.Campaign.Current != null && !noPeople) People.SettlementPeople.Register(mission);   // the native cast
            else if (noPeople) Log.Info("people: off for this run (disable_behaviors.txt)");
        }

        /// <summary>Moves the player into a settlement's tavern / lordshall / prison (loading it first if need be).</summary>
        public static EnterResult Enter(string settlementId, string locationId) => Loader?.Enter(settlementId, locationId) ?? EnterResult.Unavailable;

        /// <summary>While set, the player can't walk or use their way out (a reason to show, or null to let them):
        /// VC4's prison break holds the dungeon door as native's UpdateDoorPermission does. Code that takes the player
        /// out itself (<see cref="Exit"/>) is not held.</summary>
        public static Func<string> ExitHold;

        /// <summary>Back outside the door the player came in by. False if not inside.</summary>
        public static bool Exit() => Loader != null && Loader.Exit(true, true);

        public static bool IsInside => Loader?.Inside != null;

        /// <summary>The interior the player is in, or null.</summary>
        public static InteriorInfo Current => Loader?.Inside == null ? null : Describe(Loader.Inside);

        /// <summary>A loaded interior of the settlement whose interiors are loaded (null if not loaded).</summary>
        public static InteriorInfo Loaded(string settlementId, string locationId)
        {
            var pk = Loader?.FindPocket(settlementId, locationId);
            return pk == null ? null : Describe(pk);
        }

        /// <summary>The tags of every spawn spot of a settlement's interior (loaded or not), or null if it has none.</summary>
        public static IEnumerable<string[]> SpotTags(string settlementId, string locationId) =>
            Loader?.SceneOf(settlementId, locationId)?.SpawnSpots.Select(s => s.Tags);

        public static bool IsReady(string settlementId, string locationId) => Loader != null && Loader.IsReady(settlementId, locationId);

        /// <summary>A room of the settlement is being loaded: asked for and not ready yet (locationId null: any of its rooms).</summary>
        public static bool IsLoading(string settlementId, string locationId) => Loader != null && Loader.IsLoading(settlementId, locationId);

        /// <summary>Whether a loaded interior is shown (the player is in it, or at its doorway): only then can anyone stand
        /// in it.</summary>
        public static bool IsShown(string settlementId, string locationId) => Loader?.FindPocket(settlementId, locationId)?.Shown == true;

        /// <summary>The settlement whose interiors are loaded (or loading), or null.</summary>
        public static string LoadedSettlement => Loader?.CurrentSettlement;

        /// <summary>The door (settlement, location) nearest to a position within radius metres, if any.</summary>
        public static (string Settlement, string Location)? DoorNear(Vec3 position, float radius)
        {
            if (Loader == null) return null;
            InteriorLocation best = null;
            float bd = radius;
            foreach (InteriorLocation l in Loader.AllLocations)
            {
                if (!l.HasDoor) continue;
                float d = (l.Door - position).Length;
                if (d < bd) { bd = d; best = l; }
            }
            return best == null ? ((string, string)?)null : (best.Settlement, best.Location);
        }

        /// <summary>Where a settlement's interiors' doors are (x, y), from the catalog (loaded or not).</summary>
        public static IEnumerable<Vec2> DoorsOf(string settlementId) =>
            Loader?.AllLocations.Where(l => l.Settlement == settlementId && l.HasDoor).Select(l => l.Door.AsVec2) ?? Enumerable.Empty<Vec2>();

        /// <summary>The interior a passage entity (a town's _barrier_passage_* or its passage_use_point) leads to.</summary>
        public static (string Settlement, string Location)? DoorOf(GameEntity passage) =>
            passage == null ? null : DoorNear(passage.GlobalPosition, 3f);

        /// <summary>A settlement's door frame: its passage origin and the outward direction (the side players use it from).</summary>
        public static (Vec3 Door, Vec2 Outward)? DoorFrame(string settlementId, string locationId)
        {
            InteriorLocation l = Loader?.LocationOf(settlementId, locationId);
            return l == null || !l.HasDoor ? ((Vec3, Vec2)?)null : (l.Door, -l.DoorForward.AsVec2.Normalized());
        }

        internal static void RaiseEntered(InteriorInfo i) => Entered?.Invoke(i);
        internal static void RaiseHiding(string settlementId, string locationId) => Hiding?.Invoke(settlementId, locationId);
        internal static void RaiseExited(InteriorInfo i) => Exited?.Invoke(i);

        /// <summary>The settlement's arena when it is its town's own ring (InBuildings.Ring) and the player stands on its floor, or
        /// null: the arena code's "in the arena" for such a town (there is no interior to be inside).</summary>
        public static InteriorInfo RingArena(string settlementId)
        {
            Agent me = Mission.Current?.MainAgent;
            var pk = me == null || Loader == null ? null : Loader.RingArenaAt(settlementId, me.Position);
            return pk == null ? null : Describe(pk);
        }

        private static InteriorInfo Describe(InteriorLoader.Pocket pk)
        {
            MatrixFrame f = pk.Frame;
            // (a ring arena's markers and spots moved in as its entities are, and onto the town's ground)
            Vec3 L(Vec3 local)
            {
                if (pk.Ring == null) return local;
                Vec3 p = InBuildings.Relay(pk.Ring, local);
                float g = Mission.Current.Scene.GetTerrainHeight(f.TransformToParent(p).AsVec2, true);
                if (g > -1e5f) p.z = f.TransformToLocal(new Vec3(f.TransformToParent(p).x, f.TransformToParent(p).y, g)).z;
                return p;
            }
            var spots = pk.Scene.Markers.Select(m =>
            {
                var r = MatrixFrame.Identity;
                r.rotation.RotateAboutUp(m.RotZ);
                r.origin = L(m.Local);
                return new InteriorSpot { Name = m.Name, Tags = m.Tags, Frame = f.TransformToParent(r) };
            }).ToList();
            InteriorMarker exit = pk.Scene.Exit;
            return new InteriorInfo
            {
                SettlementId = pk.Location.Settlement,
                LocationId = pk.Location.Location,
                Scene = pk.Scene.Name,
                Pocket = f,
                Entry = f.TransformToParent(L(pk.Scene.Markers.FirstOrDefault(m => m.Name == "sp_player")?.Local ?? Vec3.Zero)),
                ExitDoor = exit != null ? f.TransformToParent(exit.Local) : Vec3.Invalid,
                OutsideDoor = pk.Location.Door,
                Entities = pk.Pieces,
                NavFaceId = Loader.NavFaceId(pk.Scene.Name),
                Spots = spots,
                SpawnSpots = pk.Scene.SpawnSpots.Select(sp =>
                {
                    var r = MatrixFrame.Identity;
                    r.origin = L(sp.Position);
                    if (sp.Facing.LengthSquared > 1e-4f)
                    {
                        r.rotation.f = new Vec3(sp.Facing.x, sp.Facing.y, 0f).NormalizedCopy();
                        r.rotation.s = Vec3.CrossProduct(r.rotation.f, Vec3.Up);
                        r.rotation.u = Vec3.Up;
                    }
                    return new InteriorSpot { Name = sp.Prefab, Tags = sp.Tags, Frame = f.TransformToParent(r) };
                }).ToList(),
            };
        }
    }
}
