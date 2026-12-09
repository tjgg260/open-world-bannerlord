using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Settlements;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// "people:indoors": the whole-map indoor spot-check (the towns, interiors and people lane; the outdoor half is the
    /// interiors session's): a town of each culture, a castle and a village; in every room each has -- tavern, lord's
    /// hall, prison, the first house, the port -- through its door:
    /// - the pocket shown, the player inside it on its navmesh, the campaign location set;
    /// - the room's cast shown (80 % of its characters) and on its floor (on the navmesh, near the player's height);
    /// - the room's lighting on (indoor atmosphere, its lights) for indoor scenes;
    /// - no battle fire or smoke, and no fire standing among siege rubble (wall heaps, siege spawns within 3 m);
    /// - the doorway's looks: a still or warm from the street, daylight from the room (not the dark quad);
    /// - and out again: back in the centre, none of the room's cast left in the world.
    /// The village: the visit starts, no interiors there (natives' villages have none), no pocket shown.
    /// Settlements: indoors_at=id,id,... (default below).
    /// </summary>
    public partial class AutoTestPeople
    {
        private static readonly string[] IndoorsDefault =
        {
            "town_EN1", "town_S1", "town_A1", "town_V1", "town_K1", "town_B1", "town_N1", "castle_EN3", "village_EN1_1",
        };
        private static readonly string[] Rooms = { "tavern", "lordshall", "prison", "house_1", "port" };
        private static readonly Regex SiegeRubble = new Regex(@"(_damaged_.*heap|ruinous_.*heap|^sp_defender|^sp_attacker)", RegexOptions.IgnoreCase);
        private static readonly Regex FireEmitter = new Regex("(fire|smoke|flame|ember)", RegexOptions.IgnoreCase);
        private static readonly Regex FireKept = new Regex("(torch|candle|lamp|lantern|brazier|fireplace|hearth|oven|forge|stove|burned_wood|blacksmith|_light$)", RegexOptions.IgnoreCase);
        private readonly List<string> _indoorSummary = new List<string>();

        private IEnumerable<float> Indoors()
        {
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("indoors_at="));
            string[] ids = arg != null ? arg.Substring(11).Split(',') : IndoorsDefault;
            Settlement home = _town;
            foreach (string id in ids)
            {
                Settlement s = Settlement.Find(id.Trim());
                if (s == null) { Record($"  {id}: no such settlement (skipped)"); continue; }
                _town = s;
                Record($"  == {s.Name} ({s.StringId}, {s.Culture?.Name}, {(s.IsTown ? "town" : s.IsCastle ? "castle" : "village")})");
                foreach (float w in HoldDay()) yield return w;
                foreach (float w in VisitSettlement(s)) yield return w;
            }
            _town = home;
            ReleaseDay();
            Record("  indoor summary: " + string.Join(" | ", _indoorSummary));
        }

        private IEnumerable<float> VisitSettlement(Settlement s)
        {
            if (Interiors.Interiors.IsInside) { Interiors.Interiors.Exit(); yield return 1f; }
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            SettlementPresence presence = SettlementPresence.Instance;
            var doors = Rooms.Where(r => Interiors.Interiors.DoorFrame(s.StringId, r) != null).ToList();
            if (s.IsVillage || doors.Count == 0)
            {
                // A village: to its centre; it has no interiors and none may show
                Vec2 c = loader?.Centre(s.StringId) ?? CalradiaWorldEngine.LivingWorld.MapToScene(s.GatePosition.ToVec2());
                var wp = new WorldPosition(_world.Scene, new Vec3(c.x, c.y, 500f));
                _world.MainAgent.TeleportToPosition(new Vec3(c.x, c.y, wp.GetGroundZ() + 0.1f));
                for (int i = 0; i < 180 && loader != null && loader.Streamed && !loader.StreamComplete(s.StringId); i++) yield return 1f;
                for (int i = 0; i < 40 && presence?.Inside != s; i++) yield return 0.5f;
                Record($"  {s.Name}: visit {(presence?.Inside == s ? "started" : "not started")}, doors {doors.Count}, interiors catalogued {Rooms.Count(r => Interiors.Interiors.SpotTags(s.StringId, r) != null)}");
                Check(!s.IsVillage || doors.Count == 0, $"{s.Name}: a village has no interior doors");
                Check(!Interiors.Interiors.IsInside && !Rooms.Any(r => Interiors.Interiors.IsShown(s.StringId, r)), $"{s.Name}: no interior pocket shown");
                _indoorSummary.Add($"{s.StringId} no rooms");
                yield break;
            }
            // to its first door, and in
            (Vec3 door, Vec2 outward) f0 = Interiors.Interiors.DoorFrame(s.StringId, doors[0]).Value;
            for (int i = 0; i < 240 && loader != null && loader.Streamed && !loader.StreamComplete(s.StringId); i++) yield return 1f;
            Teleport(f0.door, f0.outward);
            for (int i = 0; i < 40 && presence?.Inside != s; i++) yield return 0.5f;
            Check(presence?.Inside == s, $"{s.Name}: the visit started (location {CampaignMission.Current?.Location?.StringId})");
            foreach (float w in Dismount()) yield return w;
            int ok = 0;
            foreach (string room in doors)
            {
                bool before = _failed;
                _failed = false;
                foreach (float w in CheckRoom(s, room)) yield return w;
                if (!_failed) ok++;
                _failed |= before;
            }
            _indoorSummary.Add($"{s.StringId} {ok}/{doors.Count} rooms");
        }

        /// <summary>An entity's name with its parents' (name&lt;parent&lt;grandparent): a flame_loop under a torch is the torch's.</summary>
        private static string Lineage(GameEntity e)
        {
            string n = e.Name ?? "";
            GameEntity p = e.Parent;
            for (int i = 0; i < 3 && p != null; i++, p = p.Parent) n += "<" + (p.Name ?? "");
            return n;
        }

        private IEnumerable<float> CheckRoom(Settlement s, string room)
        {
            string tag = $"{s.Name} {room}";
            for (int i = 0; i < 10 && !Interiors.Interiors.IsReady(s.StringId, room); i++) yield return 1f;
            // (A house, the port and the arena load once the player is near their door.)
            if (!Interiors.Interiors.IsReady(s.StringId, room)) foreach (float w in ToDoor(room)) yield return w;
            // Native's access to the room (InteriorAccess) and its door guards, before going in.
            if (room == "lordshall" || room == "prison")
            {
                InteriorAccess.Verdict v0 = InteriorAccess.Check(s.StringId, room);
                (int men, bool barring) = DoorGuards.Instance?.PostOf(room) ?? (0, false);
                Record($"  {tag}: access {(v0.Allowed ? "open" : $"barred -- {v0.Reason}{(v0.Bribe > 0 ? $" (bribe {v0.Bribe})" : "")}")}; guards at the door {men}{(men > 0 ? (barring ? ", barring it" : ", aside") : "")}");
                if (!v0.Allowed) Check(men > 0 && barring, $"{tag}: guards stand before the barred door ({men})");
            }
            for (int i = 0; i < 170 && !Interiors.Interiors.IsReady(s.StringId, room); i++) yield return 1f;
            if (!Interiors.Interiors.IsReady(s.StringId, room)) { Fail($"  {tag}: not loaded in 180 s"); yield break; }
            foreach (float w in ToDoor(room)) yield return w;
            if (room.StartsWith("house_"))
            {
                // With properties on, a house not the player's offers its purchase at the door, not the way in.
                (Vec3 door, Vec2 outward)? hf = Interiors.Interiors.DoorFrame(s.StringId, room);
                UsableMissionObject hu = hf == null ? null : UsePointNear(hf.Value.door);
                string pr = hu != null ? Interaction.InteractionHub.Instance?.Prompt(hu) : null;
                if (pr != null && pr.Contains("Buy")) { Record($"  {tag}: for sale (\"{pr.Trim()}\") -- not entered"); yield break; }
            }
            if (!UseDoor(room))
            {
                InteriorAccess.Verdict v = InteriorAccess.Check(s.StringId, room);
                if (!v.Allowed) { Record($"  {tag}: closed to the player, natively ({v.Reason}{(v.Bribe > 0 ? $"; bribe {v.Bribe}" : "")}) -- not checked"); yield break; }
                Fail($"  {tag}: the door did not take the player in");
                yield break;
            }
            for (int i = 0; i < 20 && !Interiors.Interiors.IsInside; i++) yield return 0.5f;
            for (int i = 0; i < 10 && CampaignMission.Current?.Location?.StringId != room; i++) yield return 0.2f;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 15 && people.People.Count(p => p.Location == room && p.Agent != null) == 0 && people.People.Any(p => p.Location == room); i++) yield return 1f;
            yield return 3f;
            InteriorInfo info = Interiors.Interiors.Current;
            InteriorLoader.Pocket pk = Interiors.Interiors.Loader?.Inside;
            bool inside = Interiors.Interiors.IsInside && info?.LocationId == room && CampaignMission.Current?.Location?.StringId == room;
            Check(inside, $"{tag}: inside ({info?.Scene}), campaign location {CampaignMission.Current?.Location?.StringId}");
            if (!inside) { foreach (float w in Leave()) yield return w; yield break; }
            Vec3 me = _world.MainAgent.Position;
            var face = PathFaceRecord.NullFaceRecord;
            _world.Scene.GetNavMeshFaceIndex(ref face, me + new Vec3(0f, 0f, 0.3f), true);
            Check(face.IsValid(), $"{tag}: the player stands on the room's navmesh");

            // the cast
            var cast = people.People.Where(p => p.Location == room).ToList();
            var shown = cast.Where(p => p.Agent != null && p.Agent.IsActive()).ToList();
            var floating = new List<string>();
            foreach (var p in shown)
            {
                if (p.Agent.IsUsingGameObject) continue;   // (on a native point: a chair, a bench -- the point puts him there)
                float nz = new WorldPosition(_world.Scene, p.Agent.Position + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                if (float.IsNaN(nz) || Math.Abs(p.Agent.Position.z - nz) > StandTolerance || Math.Abs(p.Agent.Position.z - me.z) > 12f)
                    floating.Add($"{p.Agent.Name} ({p.Agent.Position.z - me.z:+0.0;-0.0} m)");
            }
            Record($"  {tag}: cast {shown.Count} of {cast.Count} shown -- {Census(cast)}{(floating.Count > 0 ? "; off the floor: " + string.Join(", ", floating.Take(5)) : "")}");
            int room4 = Math.Min(cast.Count, info?.SpawnSpots?.Count ?? cast.Count);   // (a port's 144 for 101 spots: native shows no more)
            if (cast.Count > 0) Check(shown.Count >= 0.8f * room4, $"{tag}: its cast is shown ({shown.Count} of {cast.Count}, {info?.SpawnSpots?.Count} spots)");
            Check(floating.Count == 0, $"{tag}: its cast stands on the floor");
            int atPlaces = shown.Count(p => p.Agent.IsUsingGameObject);
            Record($"  {tag}: {atPlaces} of {shown.Count} at the room's places (native: chairs, the bar, posts){(people.Points != null && people.Points.RoomReports.TryGetValue(room, out string rr) ? " -- " + rr : "")}");
            if (BattleSettings.NativeBehaviours && shown.Count >= 5 && (room == "tavern" || room == "lordshall")) Check(atPlaces >= 1, $"{tag}: people use the room's places ({atPlaces} of {shown.Count})");

            // the lighting
            bool indoorScene = pk?.Scene?.IsIndoor == true;
            Record($"  {tag}: lighting {(InteriorLighting.Active ? "the interior's" : "the world's")}, {pk?.Lights ?? 0} lights, scene indoor {_world.Scene.IsAtmosphereIndoor}, indoor scene {indoorScene}");
            if (indoorScene && !NativeSettlementLoader.StreamOption("interiorlight=off"))
            {
                Check(InteriorLighting.Active && _world.Scene.IsAtmosphereIndoor, $"{tag}: the room's own lighting is on");
                if (room == "tavern" || room == "lordshall") Check((pk?.Lights ?? 0) > 0, $"{tag}: its torches and candles are lit ({pk?.Lights ?? 0})");
            }

            // fires
            var ents = new List<(string name, Vec3 at)>();
            foreach (GameEntity e in pk?.Pieces.Where(x => x != null) ?? Enumerable.Empty<GameEntity>())
            {
                var tree = new List<GameEntity>();
                e.GetChildrenRecursive(ref tree);
                ents.Add((e.Name ?? "", e.GlobalPosition));
                ents.AddRange(tree.Select(c => (Lineage(c), c.GlobalPosition)));
            }
            // (A battleground_ particle inside a civilian prop -- a fish smoker's smoke, a big campfire's -- is the prop's: only
            // one standing by itself in a piece is battle dressing.)
            var battle = ents.Where(x => BattleEffect.IsMatch(x.name.Split('<')[0]) && (x.name.Split('<').Length < 2 || x.name.Split('<')[1].StartsWith("cwe_in_")))
                             .Select(x => x.name).ToList();
            var rubble = ents.Where(x => SiegeRubble.IsMatch(x.name)).Select(x => x.at).ToList();
            var rubbleFires = ents.Where(x => FireEmitter.IsMatch(x.name.Split('<')[0]) && !FireKept.IsMatch(x.name) &&
                                              rubble.Count(r => (r.AsVec2 - x.at.AsVec2).Length < 3f && Math.Abs(r.z - x.at.z) < 3f) >= 2)
                                  .Select(x => x.name).ToList();
            Record($"  {tag}: {ents.Count} entities; battle fire/smoke {battle.Count}{(battle.Count > 0 ? " (" + string.Join(", ", battle.Take(4)) + ")" : "")}; fires among siege rubble {rubbleFires.Count}{(rubbleFires.Count > 0 ? " (" + string.Join(", ", rubbleFires.Take(4)) + ")" : "")}");
            Check(battle.Count == 0 && rubbleFires.Count == 0, $"{tag}: no siege fire or smoke in a peacetime room");

            // the doorway
            PortalDoors.Pair pair = PortalDoors.Current?.Pairs.FirstOrDefault(p => p.Pocket?.Location?.Settlement == s.StringId && p.Pocket.Location.Location == room);
            Record($"  {tag}: doorway street '{pair?.LookE}', room '{pair?.LookI}'");
            if (pair != null) Check(pair.LookE.Length > 0 && !pair.LookE.StartsWith("dark") && pair.LookI.Length > 0 && !pair.LookI.StartsWith("dark"),
                                    $"{tag}: the doorway shows the room from the street and the day from the room");
            else Record($"  {tag}: (no portal pair: entered by the door's interaction)");

            // out again
            foreach (float w in Leave()) yield return w;
            yield return 2f;
            int left = people.People.Count(p => p.Location == room && p.Agent != null && p.Agent.IsActive());
            Check(left == 0, $"{tag}: none of its cast left in the world once it hides ({left})");
        }
    }
}
