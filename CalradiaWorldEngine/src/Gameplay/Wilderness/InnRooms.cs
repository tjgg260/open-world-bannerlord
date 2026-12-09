using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.World;
using SandBox.Objects;
using SandBox.Objects.AnimationPoints;
using SandBox.Objects.Usables;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// inn_rooms (R-88; tools/design/ROADSIDE_INNS.md "Rooms inside the valley's inns"): a room inside our own inn assets, laid out from native pieces in place,
    /// inside the house the player sees (no pocket, no tardis). The design per model is ModuleData/cwe_inn_rooms.tsv (InnRoomRules); the inns are the
    /// CustomAssets placements of a model with a design, matched to their wilderness site (id, owner) within 2 m.
    /// <list type="bullet">
    /// <item>At the mission's start (a load): one navmesh prefab with a face group per design (the floor less the furniture, InnRoomRules.NavCells), written into
    /// the shipped placeholder NavMeshPrefabs/cwe_inn_rooms.bin (the engine imports only names it had at start-up) and imported once, each group attached
    /// unconnected on its own entity and parked at the identity, its faces 1,000 m and more below the world.</item>
    /// <item>Within <see cref="ShowRadius"/> m of such an inn: its floor's height (the highest ground inside the house + 5 cm, InnRoomRules.FloorRise); a room
    /// whose headroom is under 2.3 m stays shut. Else the lining and floor (CustomAssets.SpawnAt), the furniture, the door's two focus points, the muffled
    /// tavern at the door, a few pieces a frame; then its design's navmesh moved under it and the inn's people put at their places inside.</item>
    /// <item>The door (InnDoorHandler): "Enter the inn" at the door outside, "Leave" at the door inside; the step through as for a room in a town's building
    /// (InBuildings.Step: the door's sound and a short fade); the culture's tavern atmosphere while inside (InteriorLighting).</item>
    /// </list>
    /// TavernLife.SetupInn waits for the room and then sets its music, board and contest chairs inside (RoomFor).
    /// </summary>
    public class InnRooms : MissionLogic
    {
        public const float ShowRadius = 150f, HideRadius = 190f;
        private const int PiecesPerTick = 8;
        private const float DepthBase = 1000f, DepthStep = 50f;
        private const string Prefab = "cwe_inn_rooms";

        public static InnRooms Instance => Mission.Current?.GetMissionBehavior<InnRooms>();

        public sealed class Inn
        {
            public string Id, Owner, Kind, Model, Culture;
            public Vec2 At;
            public bool Shut;            // too low inside (the log says)
        }

        private sealed class Nav
        {
            public GameEntity Entity;
            public int Id = -1;
            public float Depth;
        }

        public sealed class Shown
        {
            public Inn Inn;
            public InnRoomRules.Room Room;
            public MatrixFrame House;    // the house's frame (its base)
            public float Rise;           // the floor over the base
            public bool Ready;
            public readonly Queue<Action> Todo = new Queue<Action>();
            public readonly List<GameEntity> Pieces = new List<GameEntity>();
            public readonly Dictionary<string, GameEntity> Tagged = new Dictionary<string, GameEntity>();
            public readonly List<GameEntity> Chairs = new List<GameEntity>();
            public UsableMissionObject DoorOut, DoorIn;
            public Vec3 OutsideAt = Vec3.Invalid;
            public readonly List<(Agent Agent, Vec3 Was)> Moved = new List<(Agent, Vec3)>();
            public SoundEvent Murmur;
            public float SetOutMs;

            /// <summary>A point of the room's own frame (x, y over the floor, z over the floor) in the world.</summary>
            public Vec3 World(float x, float y, float z = 0f) => House.TransformToParent(new Vec3(x, y, Rise + z));
            public Vec2 Facing(float yawDeg)
            {
                double a = yawDeg * Math.PI / 180.0;
                Vec3 f = House.rotation.TransformToParent(new Vec3((float)-Math.Sin(a), (float)Math.Cos(a), 0f));
                return new Vec2(f.x, f.y).Normalized();
            }
            public MatrixFrame Frame(float x, float y, float z, float yawDeg)
            {
                MatrixFrame local = MatrixFrame.Identity;
                local.rotation.RotateAboutUp(yawDeg * (float)Math.PI / 180f);
                local.origin = new Vec3(x, y, Rise + z);
                return House.TransformToParent(local);
            }
            /// <summary>The house's inner box holds a world point (the player is inside).</summary>
            public bool Holds(Vec3 p)
            {
                Vec3 l = House.TransformToLocal(p);
                return Room.Inner.Contains(l.x, l.y, 0.2f) && l.z > Rise - 1.5f && l.z < Room.Ceiling + 1f;
            }
        }

        private Dictionary<string, InnRoomRules.Room> _designs = new Dictionary<string, InnRoomRules.Room>();
        private readonly List<Inn> _inns = new List<Inn>();
        private readonly Dictionary<string, Nav> _nav = new Dictionary<string, Nav>();
        private Shown _shown;
        private float _t;
        private bool _lit;

        public bool PlayerInside { get; private set; }
        public Shown Current => _shown;
        public IReadOnlyList<Inn> Inns => _inns;
        public static int RoomsSetOut { get; private set; }
        public static int Entries { get; private set; }
        public string LastReport { get; private set; } = "";

        /// <summary>The inn's room when it is set out and ready (TavernLife.SetupInn sets its music, board and chairs inside), else null.</summary>
        public Shown RoomFor(string siteId) => _shown != null && _shown.Ready && _shown.Inn.Id == siteId ? _shown : null;

        /// <summary>This inn has a room (a design, in scope, not shut): TavernLife waits for it rather than setting out the yard.</summary>
        public bool HasRoom(string siteId) => _inns.Any(i => i.Id == siteId && !i.Shut);

        public override void AfterStart()
        {
            if (!BattleSettings.InnRooms) return;
            try
            {
                var bad = new List<string>();
                string table = System.IO.Path.Combine(ModulePaths.Own, "ModuleData", "cwe_inn_rooms.tsv");
                _designs = File.Exists(table) ? InnRoomRules.Read(File.ReadAllLines(table), bad) : new Dictionary<string, InnRoomRules.Room>();
                foreach (string b in bad) Log.Info($"inn rooms: bad row: {b}");
                foreach (InnRoomRules.Room r in _designs.Values)
                {
                    List<string> faults = InnRoomRules.Faults(r);
                    foreach (string f in faults) Log.Info($"inn rooms: design fault: {f}");
                }
                CustomAssets ca = Mission.GetMissionBehavior<CustomAssets>();
                var sites = WildSites.All(Mission.SceneName).Where(s => s.Kind == "inn" || s.Kind == "relay_post").ToList();
                if (ca != null)
                {
                    foreach ((string asset, float x, float y, float _) in ca.Placements())
                    {
                        if (!_designs.TryGetValue(asset, out InnRoomRules.Room room)) continue;
                        var at = new Vec2(x, y);
                        WildSite s = sites.Where(q => (q.At - at).Length < 2f).OrderBy(q => (q.At - at).LengthSquared).FirstOrDefault();
                        if (s == null || !room.For(s.Id)) continue;
                        _inns.Add(new Inn { Id = s.Id, Owner = s.OwnerId, Kind = s.Kind, Model = asset, Culture = s.Owner?.Culture?.StringId ?? s.Culture, At = at });
                    }
                }
                Log.Info($"inn rooms: {_designs.Count} designs ({string.Join(", ", _designs.Keys)}), {_inns.Count} inns with a room " +
                         $"({string.Join(", ", _inns.Select(i => i.Id + ":" + i.Model))}){(ca == null ? "; no custom assets" : "")}");
                if (_inns.Count > 0) ImportNav();
            }
            catch (Exception e)
            {
                Log.Info($"inn rooms: start failed: {e.GetType().Name}: {e.Message}");
                _inns.Clear();
            }
        }

        // ---------------------------------------------------------------- the navmesh, once

        private void ImportNav()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            string dir = System.IO.Path.Combine(ModulePaths.Own, "NavMeshPrefabs");
            string file = System.IO.Path.Combine(dir, Prefab + ".bin");
            if (!File.Exists(file))
            {
                Log.Info($"inn rooms: no {file} (the shipped placeholder): rooms off");
                _inns.Clear();
                return;
            }
            int idStart = Mission.GetNextDynamicNavMeshIdStart();
            var models = _inns.Select(i => i.Model).Distinct().ToList();
            var groups = new List<(IList<Vec3[]>, int)>();
            var locals = new List<int>();
            for (int local = 2; locals.Count < models.Count && local < 50; local++) if ((idStart + local) % 10 != 1) locals.Add(local);   // (native's "inside the castle": id % 10 == 1)
            for (int k = 0; k < models.Count && k < locals.Count; k++)
            {
                float depth = DepthBase + DepthStep * k;
                var quads = InnRoomRules.NavCells(_designs[models[k]])
                    .Select(c => new[] { new Vec3(c.X0, c.Y0, -depth), new Vec3(c.X1, c.Y0, -depth), new Vec3(c.X1, c.Y1, -depth), new Vec3(c.X0, c.Y1, -depth) })
                    .ToList<Vec3[]>();
                groups.Add((quads, locals[k]));
                _nav[models[k]] = new Nav { Id = idStart + locals[k], Depth = depth };
            }
            File.WriteAllBytes(file, Sieges.Breach.BreachNav.Write(groups));
            Mission.Scene.ImportNavigationMeshPrefab(Prefab, idStart);
            long tImport = clock.ElapsedMilliseconds;
            foreach (KeyValuePair<string, Nav> kv in _nav)
            {
                Nav n = kv.Value;
                if (!Mission.Scene.IsAnyFaceWithId(n.Id))
                {
                    Log.Info($"inn rooms: navmesh {Prefab}: no face carries id {n.Id} ({kv.Key}): its rooms stay shut");
                    n.Id = -1;
                    continue;
                }
                GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                e.SetGlobalFrame(MatrixFrame.Identity);
                e.AttachNavigationMeshFaces(n.Id, isConnected: false);
                e.SetUpdateValidtyOnFrameChangedOfFacesWithId(n.Id, true);
                e.UpdateAttachedNavigationMeshFaces();
                n.Entity = e;
            }
            foreach (Inn i in _inns) if (!_nav.TryGetValue(i.Model, out Nav n) || n.Entity == null) i.Shut = true;
            Log.Info($"inn rooms: navmesh {Prefab} imported at {idStart} in {tImport} ms ({groups.Sum(g => g.Item1.Count)} faces; " +
                     $"{string.Join(", ", _nav.Select(kv => $"{kv.Key} id {kv.Value.Id}"))}), attached in {clock.ElapsedMilliseconds - tImport} ms");
        }

        // ---------------------------------------------------------------- showing and hiding

        public override void OnMissionTick(float dt)
        {
            if (_inns.Count == 0) return;
            try
            {
                if (_shown != null && !_shown.Ready) Work();
                if ((_t += dt) < 0.5f) return;
                _t = 0f;
                Agent me = Mission.MainAgent;
                if (me == null || !me.IsActive()) return;
                Vec2 p = me.Position.AsVec2;
                if (PlayerInside && (_shown == null || !_shown.Holds(me.Position))) Left("the player is no longer in the house");
                if (_shown != null)
                {
                    // (a game loaded with the player inside the house: once its room stands he is in it, with the door's "Leave")
                    if (!PlayerInside && _shown.Ready && _shown.Holds(me.Position))
                    {
                        PlayerInside = true;
                        Light(true, _shown);
                        Log.Info($"inn rooms: the player is inside {_shown.Inn.Id} without having come in by the door (a game loaded inside): he is in the room");
                    }
                    if (!PlayerInside && (_shown.Inn.At - p).Length > HideRadius) Hide("out of reach");
                    return;
                }
                Inn near = null;   // (a loop, not LINQ: this runs twice a second)
                float best = ShowRadius * ShowRadius;
                for (int k = 0; k < _inns.Count; k++)
                {
                    Inn i = _inns[k];
                    float d2 = (i.At - p).LengthSquared;
                    if (!i.Shut && d2 < best) { best = d2; near = i; }
                }
                if (near != null) Show(near);
            }
            catch (Exception e)
            {
                Log.Info($"inn rooms: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                if (_shown != null) Hide("an error");
                _t = -10f;
            }
        }

        private void Show(Inn inn)
        {
            CustomAssets ca = Mission.GetMissionBehavior<CustomAssets>();
            GameEntity house = ca?.PlacedNear(inn.Model, inn.At, 1.5f);
            if (house == null) return;   // (not spawned yet: the next poll)
            InnRoomRules.Room room = _designs[inn.Model];
            MatrixFrame hf = house.GetGlobalFrame();
            hf.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            float baseZ = hf.origin.z;
            var ground = new List<float>();
            foreach ((float x, float y) in InnRoomRules.GroundSamples(room))
            {
                Vec3 w = hf.TransformToParent(new Vec3(x, y, 0f));
                ground.Add(Mission.Scene.GetTerrainHeight(w.AsVec2, true) - baseZ);
            }
            float rise = InnRoomRules.RiseFor(room, ground);
            float groundMax = InnRoomRules.FloorRise(ground) - InnRoomRules.FloorOverGround;   // (the floor may stand higher: its own floor_min)
            float clear = InnRoomRules.Clear(room, rise);
            if (!InnRoomRules.Opens(room, rise))
            {
                inn.Shut = true;
                Log.Info($"inn rooms: {inn.Id} ({inn.Model}) stays shut: the ground rises {groundMax:F2} m inside, {clear:F2} m under the beams " +
                         $"({InnRoomRules.MinClear:F1} wanted)");
                return;
            }
            var s = new Shown { Inn = inn, Room = room, House = hf, Rise = rise };
            _shown = s;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            s.Todo.Enqueue(() => Add(s, ca.SpawnAt(room.Lining, hf), "the lining"));
            s.Todo.Enqueue(() =>
            {
                MatrixFrame ff = hf;
                ff.origin = hf.TransformToParent(new Vec3(0f, 0f, rise));
                Add(s, ca.SpawnAt(room.FloorAsset, ff), "the floor");
            });
            foreach (InnRoomRules.Prop pr in room.Props)
            {
                InnRoomRules.Prop p = pr;
                s.Todo.Enqueue(() =>
                {
                    MatrixFrame pf = s.Frame(p.X, p.Y, p.Z, p.Yaw);
                    if (Math.Abs(p.Scale - 1f) > 1e-3f) pf.rotation.ApplyScaleLocal(p.Scale);   // (the alehouse's door, 0.74: a 3.09 m door in a 2.45 m room)
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, p.Prefab, pf);
                    if (!Add(s, e, p.Prefab)) return;
                    if (p.Tag != null) { e.AddTag(p.Tag); s.Tagged[p.Tag] = e; }
                    if (p.Prefab == "bd_chair_c" && p.Tag == null) s.Chairs.Add(e);
                });
            }
            s.Todo.Enqueue(() => Doors(s));
            s.Todo.Enqueue(() => Finish(s, clock));
            Log.Info($"inn rooms: setting out {inn.Id} ({inn.Model}, owner {inn.Owner}): floor {rise:F2} m over the base (ground up to {groundMax:F2}), " +
                     $"{clear:F2} m under the beams, {room.Props.Count} props");
        }

        private static bool Add(Shown s, GameEntity e, string what)
        {
            if (e == null) { Log.Info($"inn rooms: {s.Inn.Id}: {what} did not come in"); return false; }
            s.Pieces.Add(e);
            return true;
        }

        private void Work()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < PiecesPerTick && _shown != null && _shown.Todo.Count > 0 && clock.Elapsed.TotalMilliseconds < 4.0; n++)
            {
                Shown s = _shown;
                s.Todo.Dequeue()();
                s.SetOutMs += (float)clock.Elapsed.TotalMilliseconds;
            }
        }

        private void Doors(Shown s)
        {
            InnRoomRules.Room r = s.Room;
            // The focus points: a native wait spot (an invisible AnimationPoint, as the notice boards use) at the door, outside and in.
            MatrixFrame outF = s.Frame(r.InX, r.WallY - 0.35f, 0f, r.OutYaw + 180f);
            Vec3 o = outF.origin;
            float gz = Mission.Scene.GetTerrainHeight(o.AsVec2, true);
            s.OutsideAt = Outside(s, gz);
            outF.origin = new Vec3(o.x, o.y, (s.OutsideAt.IsValid ? s.OutsideAt.z : gz));
            s.DoorOut = Point(s, outF);
            s.DoorIn = Point(s, s.Frame(r.InX, r.Inner.Y0 + 0.25f, 0f, r.InYaw));
            try
            {
                SoundEvent e = SoundEvent.CreateEventFromString("event:/mission/ambient/detail/building/tavern", Mission.Scene);
                if (e != null && e.IsValid)
                {
                    e.SetPosition(outF.origin + new Vec3(0f, 0f, 1.2f));
                    if (e.Play()) s.Murmur = e; else e.Release();
                }
            }
            catch (Exception ex) { Log.Info($"inn rooms: the murmur at the door: {ex.GetType().Name}: {ex.Message}"); }
        }

        private UsableMissionObject Point(Shown s, MatrixFrame f)
        {
            GameEntity e = GameEntity.Instantiate(Mission.Scene, "sp_npc_wait_wall", f);
            if (!Add(s, e, "a door point")) return null;
            return MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(e).FirstOrDefault();
        }

        /// <summary>The outside door spot on the world's navmesh (asked at four heights over the ground, as the tavern yard's places), or a ring round it.</summary>
        private Vec3 Outside(Shown s, float groundZ)
        {
            InnRoomRules.Room r = s.Room;
            for (float d = 0f; d <= 3f; d += 0.5f)
                for (int k = 0; k < (d == 0f ? 1 : 8); k++)
                {
                    double b = k * Math.PI / 4;
                    Vec3 w = s.House.TransformToParent(new Vec3(r.OutX + d * (float)Math.Cos(b), r.OutY + d * (float)Math.Sin(b), 0f));
                    float g = Mission.Scene.GetTerrainHeight(w.AsVec2, true);
                    if (Alive.TavernLife.YardGroundAt(Mission.Scene, w.AsVec2, g, out float z, 1.5f)) return new Vec3(w.x, w.y, z);
                }
            return Vec3.Invalid;
        }

        private void Finish(Shown s, System.Diagnostics.Stopwatch clock)
        {
            Nav n = _nav[s.Inn.Model];
            MatrixFrame nf = s.House;
            nf.origin = s.House.TransformToParent(new Vec3(0f, 0f, s.Rise + n.Depth));
            n.Entity.SetGlobalFrame(nf);
            n.Entity.UpdateAttachedNavigationMeshFaces();
            // the proof line: every spot and the inside door on this room's own faces
            int on = 0, all = 0;
            var off = new List<string>();
            foreach ((string role, float x, float y) in s.Room.Spots.Where(q => q.Role != "brawl").Select(q => (q.Role, q.X, q.Y)).Concat(new[] { ("door", s.Room.InX, s.Room.InY) }))
            {
                all++;
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, s.World(x, y, 0.3f), true);
                if (face.IsValid() && face.FaceGroupIndex == n.Id) on++;
                else off.Add($"{role} ({(face.IsValid() ? "face id " + face.FaceGroupIndex : "no face")})");
            }
            MoveCast(s);
            s.Ready = true;
            RoomsSetOut++;
            LastReport = $"{s.Inn.Id}: {s.Pieces.Count} pieces, {on} of {all} spots on the room's navmesh{(off.Count > 0 ? " (off: " + string.Join(", ", off) + ")" : "")}, " +
                         $"{s.Moved.Count} people inside, door points {(s.DoorOut != null ? "out" : "-")}/{(s.DoorIn != null ? "in" : "-")}, outside spot " +
                         $"{(s.OutsideAt.IsValid ? "on the navmesh" : "NONE")}, murmur {(s.Murmur != null ? "on" : "off")}";
            Log.Info($"inn rooms: {LastReport}; set out over {clock.ElapsedMilliseconds} ms, {s.SetOutMs:F1} ms of work");
            BoxReport(s);
        }

        /// <summary>The real box of each prop against the house's inner box (the design's sizes are estimates until a mesh dump): any that pokes out is named.</summary>
        private static void BoxReport(Shown s)
        {
            int n = 0;
            var poke = new List<string>();
            foreach (GameEntity e in s.Pieces)
            {
                if (e == null || e.Name == s.Room.Lining || e.Name == s.Room.FloorAsset) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                if (!lo.IsValid || !hi.IsValid || (hi - lo).Length > 50f) continue;
                n++;
                float worst = 0f;
                foreach (Vec3 c in new[] { lo, hi, new Vec3(lo.x, hi.y, lo.z), new Vec3(hi.x, lo.y, lo.z) })
                {
                    Vec3 l = s.House.TransformToLocal(c);
                    worst = Math.Max(worst, Math.Max(Math.Max(s.Room.Inner.X0 - l.x, l.x - s.Room.Inner.X1), Math.Max(s.Room.Inner.Y0 - l.y, l.y - s.Room.Inner.Y1)));
                }
                if (worst > 0.05f) poke.Add($"{e.Name} {worst:F2} m");
            }
            Log.Info($"inn rooms: {s.Inn.Id}: real boxes of {n} pieces, {poke.Count} reach out of the walls{(poke.Count > 0 ? ": " + string.Join(", ", poke) : "")}" +
                     " (a world box round a turned prop reaches further than the prop)");
        }

        /// <summary>The inn's people (WildernessLife's, by slot) to their places: the keeper, the maid and the musician always; the drinkers too from the evening
        /// (InnRoomRules.DrinkersIn: from 17:00, or whenever it is dark; vc8 run 20261126_212939 came at 19:30 of a summer day, not yet dark, and found no drinker inside),
        /// in free chairs first, then at the drinkers' spots.</summary>
        private void MoveCast(Shown s)
        {
            WildernessLife.Live l = WildernessLife.Instance?.Shown.FirstOrDefault(x => x.Site.Id == s.Inn.Id);
            if (l == null) return;
            WorldClock.Sky sky = WorldClock.Now();
            bool evening = InnRoomRules.DrinkersIn(sky.Hour, sky.Dark);
            var drinkers = s.Room.Spots.Where(q => q.Role == "drinker").ToList();
            var chairs = new Queue<GameEntity>(s.Chairs);
            int d = 0;
            foreach (Agent a in l.People.ToList())
            {
                if (a == null || !a.IsActive() || !l.Slot.TryGetValue(a, out int slot)) continue;
                string role = slot == 0 ? "keeper" : slot == 1 ? "maid" : slot == 2 ? "musician" : null;
                if (role == null && !evening) continue;
                InnRoomRules.Spot spot = role != null ? s.Room.Spots.FirstOrDefault(q => q.Role == role) : null;
                Vec3 was = a.Position;
                if (spot != null) Put(a, s.World(spot.X, spot.Y), s.Facing(spot.Yaw));
                else if (chairs.Count > 0)
                {
                    GameEntity c = chairs.Dequeue();
                    Chair ch = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(c).FirstOrDefault();
                    StandingPoint seat = ch != null ? ((IEnumerable<StandingPoint>)ch.StandingPoints).FirstOrDefault(p => !p.HasUser) : null;
                    Put(a, c.GlobalPosition, s.Facing(0f));
                    if (seat != null) try { a.UseGameObject(seat); } catch (Exception e) { Log.Info($"inn rooms: {a.Name} could not take a chair: {e.GetType().Name}: {e.Message}"); }
                }
                else if (d < drinkers.Count) { InnRoomRules.Spot q = drinkers[d++]; Put(a, s.World(q.X, q.Y), s.Facing(q.Yaw)); }
                else continue;
                s.Moved.Add((a, was));
            }
        }

        private static void Put(Agent a, Vec3 at, Vec2 facing)
        {
            if (a.IsUsingGameObject) a.StopUsingGameObject(false);
            a.TeleportToPosition(at + new Vec3(0f, 0f, 0.05f));
            a.SetMovementDirection(facing);
            a.LookDirection = new Vec3(facing.x, facing.y, 0f);
        }

        private void Hide(string why)
        {
            Shown s = _shown;
            if (s == null) return;
            if (PlayerInside) Left("the room is taken down");
            foreach ((Agent a, Vec3 was) in s.Moved)
                if (a != null && a.IsActive()) try { Put(a, was, a.LookDirection.AsVec2); } catch (Exception) { }
            foreach (GameEntity e in s.Pieces) try { if (e != null) e.Remove(0); } catch (Exception) { }
            try { s.Murmur?.Stop(); s.Murmur?.Release(); } catch (Exception) { }
            if (_nav.TryGetValue(s.Inn.Model, out Nav n) && n.Entity != null)
            {
                n.Entity.SetGlobalFrame(MatrixFrame.Identity);
                n.Entity.UpdateAttachedNavigationMeshFaces();
            }
            Log.Info($"inn rooms: {s.Inn.Id} taken down ({why}): {s.Pieces.Count} pieces, {s.Moved.Count} people back outside");
            _shown = null;
        }

        protected override void OnEndMission()
        {
            try { Hide("the mission ends"); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- the door

        /// <summary>The focused point is this room's door: outside (enter) or inside (leave).</summary>
        public bool IsDoor(UsableMissionObject u, out bool inside)
        {
            inside = false;
            if (_shown == null || !_shown.Ready || u == null) return false;
            if (u == _shown.DoorIn) { inside = true; return PlayerInside; }
            return u == _shown.DoorOut && !PlayerInside;
        }

        public bool Enter()
        {
            Shown s = _shown;
            Agent me = Mission.MainAgent;
            if (s == null || !s.Ready || me == null || PlayerInside) return false;
            if (me.HasMount) { Say("You leave your horse at the rail."); return false; }
            Interiors.InBuildings.Step(s.DoorOut?.GameEntity.GlobalPosition ?? s.World(s.Room.InX, s.Room.WallY), true);
            Vec2 f = s.Facing(s.Room.InYaw);
            me.TeleportToPosition(s.World(s.Room.InX, s.Room.InY, 0.1f));
            me.LookDirection = new Vec3(f.x, f.y, 0f);
            me.SetMovementDirection(f);
            PlayerInside = true;
            Entries++;
            Light(true, s);
            Log.Info($"inn rooms: the player entered {s.Inn.Id} ({s.Inn.Model}); {s.Moved.Count} people inside");
            return true;
        }

        public bool Leave()
        {
            Shown s = _shown;
            Agent me = Mission.MainAgent;
            if (s == null || me == null || !PlayerInside) return false;
            Interiors.InBuildings.Step(s.DoorIn?.GameEntity.GlobalPosition ?? s.World(s.Room.InX, s.Room.InY), false);
            Vec3 at = s.OutsideAt.IsValid ? s.OutsideAt : s.World(s.Room.OutX, s.Room.OutY, 0f);
            Vec2 f = s.Facing(s.Room.OutYaw);
            me.TeleportToPosition(at + new Vec3(0f, 0f, 0.1f));
            me.LookDirection = new Vec3(f.x, f.y, 0f);
            me.SetMovementDirection(f);
            Left("through the door");
            return true;
        }

        private void Left(string why)
        {
            PlayerInside = false;
            Light(false, _shown);
            Log.Info($"inn rooms: the player left {_shown?.Inn.Id ?? "an inn"} ({why})");
        }

        /// <summary>The culture's own tavern atmosphere while inside (from the world's interiors catalogue, as Sargot's room in its building), else nothing.</summary>
        private void Light(bool inside, Shown s)
        {
            try
            {
                if (inside)
                {
                    var cat = Interiors.Interiors.Loader?.Catalog;
                    string want = (s?.Inn.Culture ?? "vlandia") + "_tavern_interior";
                    Interiors.InteriorScene sc = cat?.Scenes.Values.Where(x => x.IsIndoor && x.Name.StartsWith(want)).OrderBy(x => x.Name).FirstOrDefault()
                                                 ?? cat?.Scenes.Values.Where(x => x.IsIndoor && x.Name.StartsWith("vlandia_tavern_interior")).OrderBy(x => x.Name).FirstOrDefault();
                    if (sc == null) { Log.Info("inn rooms: no tavern atmosphere in the interiors catalogue: the world's light stays"); return; }
                    Interiors.InteriorLighting.Apply(Mission.Scene, sc);
                    _lit = true;
                    Log.Info($"inn rooms: the light of {sc.Name} while inside");
                }
                else if (_lit)
                {
                    Interiors.InteriorLighting.Restore(Mission.Scene);
                    _lit = false;
                }
            }
            catch (Exception e) { Log.Info($"inn rooms: the light: {e.GetType().Name}: {e.Message}"); }
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }

    /// <summary>"Enter the inn" at an inn room's door outside, "Leave" at its door inside (inn_rooms).</summary>
    public class InnDoorHandler : IInteractionHandler
    {
        public string Id => "inn_door";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = null;
            InnRooms r = BattleSettings.InnRooms ? InnRooms.Instance : null;
            if (r == null || !(target is UsableMissionObject u) || !r.IsDoor(u, out bool inside)) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation) return false;
            string what = r.Current?.Inn.Kind == "relay_post" ? "alehouse" : "inn";
            verb = inside ? new TextObject("{=!}Leave") : new TextObject("{=!}Enter the " + what);
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            InnRooms r = InnRooms.Instance;
            if (r == null || !(target is UsableMissionObject u) || !r.IsDoor(u, out bool inside)) return false;
            return inside ? r.Leave() : r.Enter();
        }
    }
}
