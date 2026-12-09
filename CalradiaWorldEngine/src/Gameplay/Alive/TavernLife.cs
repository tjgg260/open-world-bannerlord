using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Interiors;
using SandBox;
using SandBox.BoardGames.MissionLogics;
using SandBox.CampaignBehaviors;
using SandBox.Missions.AgentBehaviors;
using SandBox.Objects;
using SandBox.Objects.Usables;
using TaleWorlds.MountAndBlade.Source.Missions.Handlers;
using SandBox.Objects.AnimationPoints;
using SandBox.View;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Tavern music and native board games in the tavern pockets (ALIVE_WORLD.md 4.2 and 4.5; GAMEPLAY_PLAN Phase 4
    /// item 5), behind battle_settings alive_tavern. Native code that never runs in the world: native does both once, at
    /// a town mission's start (SettlementMusiciansCampaignBehavior, BoardGameCampaignBehavior). Here, on entering a
    /// tavern pocket:
    /// <list type="bullet">
    /// <item><b>Music:</b> the pocket's own MusicianGroup (the copied scene keeps its scripts), or a native
    /// sp_npc_musicians_a set placed at its musician spot, gets a play list of the tavern tracks
    /// (SettlementMusicData, location "tavern": the settlement's culture first, then its realm's, as native weights
    /// them), and the tavern's musicians take its PlayMusicPoints; the group then plays as native: the track starts
    /// once a point has a user, instruments attach, 8 s between tracks.</item>
    /// <item><b>Board game:</b> the culture's BoardGame&lt;type&gt;_FullSetup at the pocket's boardgame_holder (as native),
    /// MissionBoardGameLogic added (with its AfterStart, which finds the gambler_npc / gambler_player chairs) and the
    /// native board view; the tavern game host (culture.TavernGamehost) on his chair with an agent navigator. The
    /// native game-host dialogue (talk_common_to_taverngamehost_*, difficulty, bets, "let's play") then works as in a
    /// town's tavern, and the result goes through OnPlayerBoardGameOver.</item>
    /// </list>
    /// All of it is removed on leaving the pocket.
    /// </summary>
    public sealed class TavernLife : MissionLogic
    {
        public static TavernLife Instance => Mission.Current?.GetMissionBehavior<TavernLife>();

        private InteriorInfo _in;
        private readonly List<GameEntity> _placed = new List<GameEntity>();
        private readonly List<Agent> _spawned = new List<Agent>();
        private MissionBoardGameLogic _logic;
        private MissionView _view;

        public MusicianGroup Group { get; private set; }
        public int PlayList { get; private set; }
        public int Musicians { get; private set; }
        public MissionBoardGameLogic BoardGame => _logic;
        public Agent GameHost { get; private set; }
        /// <summary>The board game's host is one we spawned (an inn's, or a yard's stand-in), not one of the settlement's cast.</summary>
        public bool IsOurHost(Agent a) => a != null && a == GameHost && _spawned.Contains(a);
        /// <summary>A musician we spawned for the music's points (none of the cast stood near enough when the room was set up).</summary>
        public bool IsOurMusician(Agent a) => a != null && _spawned.Contains(a) && (a.Character as CharacterObject)?.Occupation == Occupation.Musician;
        public string LastReport { get; private set; } = "";
        public Settlement Settlement { get; private set; }

        // ---------------------------------------------------------------- inns (outdoors, alive_tavern_inns)

        private Vec2 _innAt = Vec2.Invalid;
        private float _innT;
        private static List<(string Id, string Owner, string Culture, Vec2 At, float Radius)> _inns;

        private static List<(string Id, string Owner, string Culture, Vec2 At, float Radius)> Inns()
        {
            if (_inns != null) return _inns;
            _inns = new List<(string, string, string, Vec2, float)>();
            try
            {
                string file = System.IO.Path.Combine(WorldData.Root, $"wilderness_sites_{Mission.Current?.SceneName ?? "cwe_naval_full"}.tsv");
                if (!System.IO.File.Exists(file)) file = System.IO.Path.Combine(WorldData.Root, "wilderness_sites_cwe_naval_full.tsv");
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (System.IO.File.Exists(file))
                {
                    foreach (string line in System.IO.File.ReadAllLines(file))
                    {
                        if (line.StartsWith("#")) continue;
                        string[] f = line.Split('\t');
                        if (f.Length < 11 || f[1] != "inn") continue;
                        _inns.Add((f[0], f[3], f[2], new Vec2(float.Parse(f[4], inv), float.Parse(f[5], inv)), float.Parse(f[8], inv)));
                    }
                }
                Log.Info($"tavern: {_inns.Count} inns in the wilderness sites");
            }
            catch (Exception e) { Log.Info($"tavern: inns: {e.GetType().Name}: {e.Message}"); }
            return _inns;
        }

        // ---------------------------------------------------------------- musicians kept on their points

        private readonly List<(Agent Agent, PlayMusicPoint Point)> _seats = new List<(Agent, PlayMusicPoint)>();
        private float _seatT;
        private int _seatLogged;

        /// <summary>Musicians put back on their points this game (region one 2026-11-07: in Sargot's tavern in its building
        /// both lost their points within 5 s of being set on them, and no track played -- run 20261107_162145).</summary>
        public static int Reseats { get; private set; }

        /// <summary>Once a second while a room's music is set up: a musician off his point (and the point free) is set back
        /// on it. The first few times say what state he and the point were in.</summary>
        private void KeepSeats(float dt)
        {
            if (_seats.Count == 0 || !BattleSettings.AliveTavern || (_seatT += dt) < 1f) return;
            _seatT = 0f;
            foreach ((Agent a, PlayMusicPoint p) in _seats)
            {
                if (a == null || !a.IsActive() || p == null || p.HasUser || p.UserAgent == a) continue;
                try
                {
                    if (_seatLogged++ < 6)
                    {
                        int face = -1;
                        try { face = a.GetCurrentNavigationFaceId(); } catch (Exception) { }
                        Log.Info($"tavern: {a.Name} off his music point -- using {a.CurrentlyUsedGameObject?.GetType().Name ?? "nothing"}, point deactivated {p.IsDeactivated}, " +
                                 $"disabled for him {p.IsDisabledForAgent(a)}, running away {a.IsRunningAway}, team {a.Team?.TeamIndex.ToString() ?? "none"}, " +
                                 $"navmesh face {face}, {(a.Position - p.GameEntity.GlobalPosition).Length:F1} m off; set back on it");
                    }
                    if (a.IsUsingGameObject) a.StopUsingGameObject(false);
                    a.TeleportToPosition(p.GameEntity.GlobalPosition);
                    a.UseGameObject(p);
                    Reseats++;
                }
                catch (Exception e) { Log.Info($"tavern: setting {a.Name} back on his point: {e.GetType().Name}: {e.Message}"); }
            }
        }

        public override void OnMissionTick(float dt)
        {
            try { KeepSeats(dt); } catch (Exception e) { Log.Info($"tavern: musicians: {e.GetType().Name}: {e.Message}"); _seats.Clear(); }
            _innT += dt;
            if (_innT < 3f) return;
            _innT = 0f;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveTavern || me == null || Campaign.Current == null) { if (_innAt.IsValid) Clear(); return; }
                if (Interiors.Interiors.IsInside || _in != null) return;
                Vec2 p = me.Position.AsVec2;
                if (_innAt.IsValid)
                {
                    if ((_innAt - p).Length > (_yardOf != null ? 160f : 320f)) Clear();
                    else if (_yardOf != null && BattleSettings.AliveTavernYard) { AdoptYardHost(); RetryDrinkers(); }
                    return;
                }
                // interiors_closed: the town's tavern is shut; its board game is set out in the yard before its door.
                Settlement town = Settlements.SettlementPresence.Instance?.Inside;
                if (Interiors.Interiors.IsClosedRoom(town?.StringId, "tavern"))
                {
                    var door = town != null && town.IsTown ? Interiors.Interiors.DoorFrame(town.StringId, "tavern") : null;
                    if (door.HasValue && (door.Value.Door.AsVec2 - p).Length < 90f) { SetupYard(town, door.Value.Door, door.Value.Outward); return; }
                }
                if (!BattleSettings.AliveTavernInns) return;
                var near = Inns().Where(i => (i.At - p).Length < 140f).OrderBy(i => (i.At - p).LengthSquared).ToList();
                // inn_rooms: an inn with a room inside waits for it (a few frames' work from 150 m), then its music, board and contest chairs go in there
                Wilderness.InnRooms rooms = BattleSettings.InnRooms ? Wilderness.InnRooms.Instance : null;
                if (near.Count > 0 && rooms != null && rooms.HasRoom(near[0].Id) && rooms.RoomFor(near[0].Id) == null) return;
                if (near.Count > 0) SetupInn(near[0]);
            }
            catch (Exception e)
            {
                Log.Info($"tavern: inn: {e.GetType().Name}: {e.Message}");
                _innT = -30f;
            }
        }

        private Vec3 InnGround(Vec2 p) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true));

        private GameEntity InnProp(string prefab, Vec2 at, float yaw, float lift = 0f)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            Vec3 g = InnGround(at);
            f.origin = new Vec3(g.x, g.y, g.z + lift);
            GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f);
            if (e != null) _placed.Add(e);
            return e;
        }

        private void SetupInn((string Id, string Owner, string Culture, Vec2 At, float Radius) inn)
        {
            Clear();
            _innAt = inn.At;
            Settlement = Settlement.Find(inn.Owner) ?? Settlement.All.Where(s => s.IsTown).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - inn.At).LengthSquared).First();
            CultureObject culture = MBObjectManager.Instance.GetObject<CultureObject>(inn.Culture) ?? Settlement.Culture;
            var notes = new List<string>();
            double ang = Math.Abs(inn.Id.GetHashCode()) % 628 / 100.0;
            Vec2 dir = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)), side = dir.LeftVec();
            Vec2 yard = inn.At + dir * (inn.Radius + 7f);
            // inn_rooms: the room inside the inn's house, set out and ready (TavernLife waited for it): the music by its musician spot, the board on its own
            // board table between its two tagged chairs. The room's pieces are the room's (not in _placed); the musicians' set is ours.
            Wilderness.InnRooms.Shown room = BattleSettings.InnRooms ? Wilderness.InnRooms.Instance?.RoomFor(inn.Id) : null;
            GameEntity set;
            Logic.InnRoomRules.Spot ms = room?.Room.Spots.FirstOrDefault(q => q.Role == "musician");
            if (room != null && ms != null)
            {
                set = GameEntity.Instantiate(Mission.Scene, "sp_npc_musicians_a", room.Frame(ms.X, ms.Y, 0f, ms.Yaw));
                if (set != null) _placed.Add(set);
                notes.Add($"in the room inside the house ({room.Inn.Model})");
            }
            else
            {
                // Musicians by the door.
                set = InnProp("sp_npc_musicians_a", yard + side * 5f, (float)ang + 3.14f);
            }
            Group = set != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<MusicianGroup>(set).FirstOrDefault() : null;
            MusicCore("set out at the inn", "tavern", notes);
            // A table, two chairs and the board.
            Vec2 table = yard - side * 4f;
            float yaw = (float)ang;
            GameEntity chairNpc, chairMe;
            GameEntity boardTable = null;
            if (room != null && room.Tagged.TryGetValue("board", out boardTable) && room.Tagged.TryGetValue("gambler_npc", out chairNpc) && room.Tagged.TryGetValue("gambler_player", out chairMe))
            {
                table = boardTable.GlobalPosition.AsVec2;
                Vec3 fwd = boardTable.GetGlobalFrame().rotation.f;
                yaw = (float)Math.Atan2(-fwd.x, fwd.y);
            }
            else
            {
                boardTable = null;
                InnProp("bd_table_a", table, yaw);
                chairNpc = InnProp("bd_chair_c", table + side * 1.0f, yaw + 1.57f);
                chairMe = InnProp("bd_chair_c", table - side * 1.0f, yaw - 1.57f);
            }
            if (chairNpc != null && chairMe != null)
            {
                if (boardTable == null)
                {
                    chairNpc.AddTag("gambler_npc");
                    chairMe.AddTag("gambler_player");
                }
                Chair npc = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chairNpc).FirstOrDefault();
                Chair mine = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chairMe).FirstOrDefault();
                CultureObject.BoardGameType type = culture.BoardGame;
                if (npc != null && mine != null && (int)type >= 0)
                {
                    MatrixFrame hf = MatrixFrame.Identity;
                    hf.rotation.RotateAboutUp(yaw);
                    Vec3 g = boardTable != null ? boardTable.GlobalPosition : InnGround(table);   // (in a room the floor stands over the ground)
                    hf.origin = new Vec3(g.x, g.y, g.z + 0.78f);
                    BoardCore(culture, type, null, hf, chairNpc, npc, mine, false, notes);
                }
                else notes.Add("board game: the chairs have no Chair script or the culture no board");
            }
            LastReport = string.Join("; ", notes);
            if (BattleSettings.AliveTavernInnExtras)
            {
                // (alive_tavern_inn_extras) the inn's two tagged chairs are the arm-wrestling seats, as a yard's; its radius sets how far its yard reaches
                _yardNpcChair = chairNpc;
                _yardMyChair = chairMe;
                _innRadius = inn.Radius;
            }
            Log.Info($"tavern: the inn {inn.Id} ({Settlement.Name}): {LastReport}");
        }

        private string _yardOf;
        // The yard's drinkers asked for again (the navmesh before the door may not have streamed in when it was set out; or it is not their hour yet).
        private (Settlement Town, Vec3 Door, Vec2 O, Vec2 Side, float Yaw, Func<string, Vec2, float, float, GameEntity> Prop)? _drinkersAgain;
        private int _drinkersTries;

        // ---------------------------------------------------------------- the yard's drinkers (alive_tavern_yard)

        private readonly List<Agent> _drinkers = new List<Agent>();
        private readonly Dictionary<Agent, StandingPoint> _drinkerSeat = new Dictionary<Agent, StandingPoint>();
        private GameEntity _yardNpcChair, _yardMyChair;

        /// <summary>The yard before a shut tavern door is set out and its drinkers' table is on (alive_tavern_yard).</summary>
        public bool YardOpen => BattleSettings.AliveTavernYard && _yardOf != null;
        /// <summary>An inn set out by SetupInn (a roadside inn's yard) is open to the tavern's features: drink, dice, rumour, bard, arm-wrestling
        /// and the brawl (alive_tavern_inn_extras; R-88, the wild lane's roadside inns).</summary>
        public bool InnOpen => BattleSettings.AliveTavernInnExtras && _innAt.IsValid && _yardOf == null && _in == null;
        /// <summary>The out-of-doors places the tavern's features work at: a shut tavern's yard, or an inn's.</summary>
        public bool OutdoorOpen => YardOpen || InnOpen;
        private readonly List<Agent> _innPatrons = new List<Agent>();
        private float _innRadius;
        /// <summary>An inn's patrons, handed in by whoever sets them out (R-88: the wilderness inn's yard). They are not ours to fade; they count as
        /// patrons (talk, drink, dice, rumour, arm-wrestling, the brawl) while this inn stands.</summary>
        public void AdoptInnPatrons(IEnumerable<Agent> patrons)
        {
            if (patrons == null || !BattleSettings.AliveTavernInnExtras) return;
            int n = 0;
            foreach (Agent a in patrons) if (a != null && !_innPatrons.Contains(a)) { _innPatrons.Add(a); n++; }
            if (n > 0) Log.Info($"tavern: {n} patrons adopted at the inn ({_innPatrons.Count} in all; inn open {InnOpen})");
        }
        /// <summary>Tests and logs: the inns TavernLife knows (id, owner, culture, centre, radius), where one stands, and where a contest seat is.</summary>
        internal static IReadOnlyList<(string Id, string Owner, string Culture, Vec2 At, float Radius)> InnSites() => Inns();
        internal Vec2 InnCentre => _innAt;
        internal float InnYardRadius => _innRadius;
        internal Vec3 ContestSeatAt(string tag) { StandingPoint sp = ContestSeat(tag); return sp != null ? sp.GameEntity.GlobalPosition : Vec3.Invalid; }
        public IReadOnlyList<Agent> YardDrinkers => _drinkers;
        public bool IsYardDrinker(Agent a) => a != null && (_drinkers.Contains(a) || _innPatrons.Contains(a));
        /// <summary>The drinkers' table (invalid: none could be placed, or none at this hour).</summary>
        public Vec2 DrinkersAt { get; private set; } = Vec2.Invalid;
        /// <summary>Yards set out with drinkers this game, and how many drinkers in all (tests and reports).</summary>
        public static int YardsWithDrinkers { get; private set; }

        /// <summary>The player is at a tavern: in its room, or (alive_tavern_yard) within 25 m of the table before its shut door.</summary>
        public static bool PlayerAtTavern
        {
            get
            {
                if (Interiors.Interiors.IsInside) return Interiors.Interiors.Current?.LocationId == "tavern";
                TavernLife tl = Instance;
                Agent me = Agent.Main;
                if (tl == null || me == null) return false;
                if (tl.YardOpen) return (me.Position.AsVec2 - tl._innAt).Length < 25f;
                return tl.InnOpen && (me.Position.AsVec2 - tl._innAt).Length < tl._innRadius + 30f;   // (an inn's yard lies a little beyond its radius)
            }
        }

        /// <summary>The town of the tavern the player is at (its room, or its yard), or null.</summary>
        public static Settlement TavernTown =>
            Interiors.Interiors.IsInside ? Settlement.Find(Interiors.Interiors.Current?.SettlementId ?? "") : Instance?.OutdoorOpen == true ? Instance.Settlement : null;

        /// <summary>Heights over the door's own (m) the navmesh is asked at, in this order. The first yard tests asked only 1.5 m up and found 1 place of 43 where S5's offline
        /// read of the same navmesh has faces under most of the forecourt (run 20261124_201538; every other caller asks 0.3-0.5 m over the ground): a face lookup is height-bound.</summary>
        private static readonly float[] AskAt = { 0.3f, -0.3f, 1.0f, 1.5f };

        internal static bool YardGroundAt(Scene scene, Vec2 p, float doorZ, out float z, float tol) => YardGround(scene, p, doorZ, out z, tol);

        private static bool YardGround(Scene scene, Vec2 p, float doorZ, out float z, float tol = 1.5f)
        {
            z = doorZ;
            foreach (float dz in AskAt)
            {
                var at = new Vec3(p.x, p.y, doorZ + dz);
                var face = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref face, at, true);
                if (!face.IsValid()) continue;
                float nz = new WorldPosition(scene, at).GetNavMeshZ();
                if (float.IsNaN(nz) || Math.Abs(nz - doorZ) > tol) continue;
                z = nz;
                return true;
            }
            return false;
        }

        /// <summary>The navmesh asked at each of <see cref="AskAt"/>'s heights at a place, as the log reads it: "+0.3 yes, -0.3 no, ..." (a run says which heights find the face).</summary>
        private static string AskedAt(Scene scene, Vec2 p, float doorZ)
        {
            var sb = new System.Text.StringBuilder();
            foreach (float dz in AskAt)
            {
                var face = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref face, new Vec3(p.x, p.y, doorZ + dz), true);
                sb.Append(dz.ToString("+0.0;-0.0")).Append(face.IsValid() ? " yes, " : " no, ");
            }
            return sb.ToString().TrimEnd(',', ' ');
        }

        /// <summary>Where the drinkers' table goes before a shut tavern door, in four tries (the first that fits is kept for the door, for as long as the mission runs,
        /// so the people side (SettlementPeople.Yard) and the yard agree where it is):
        /// 1. the strict four: the board table's mirror on the door's other side, or the next place whose navmesh ground, at the door's height within 1.5 m,
        /// takes a table and its people on all five points; 2. a wider grid (Logic/YardTableRules) with a smaller footprint on the navmesh within 2 m;
        /// 3. the same grid on any floor at the door's height (a 0.5 m ray down from 2.0 m over the door's height meets mesh ground or terrain within 1.3 m under it and
        /// 0.3 m over it: no low roof, no table, barrel or chair beside it) -- a table with its two seated drinkers, nobody standing; 4. the same with a thin ray, so the table
        /// may stand close to furniture. Sargot's valley build needs 3 or 4: the door opens on the town's own tavern forecourt, mesh ground at the door's height (floor z 87.5-88)
        /// that the navmesh covers only in patches, full of furniture ("no ground for their table before the door", runs 20261124_163320 and _201538). Found:
        /// <paramref name="why"/> names the try; null: nowhere, and why in <paramref name="why"/> (the navmesh may not have streamed in yet: the yard asks again; the first
        /// failure per door lists the first six places' ray, terrain and navmesh readings).</summary>
        public static Vec2? DrinkersTable(Scene scene, Vec3 door, Vec2 outward) => DrinkersTable(scene, door, outward, out _, out _);

        public static Vec2? DrinkersTable(Scene scene, Vec3 door, Vec2 outward, out bool onNavmesh, out string why)
        {
            onNavmesh = true;
            why = "";
            if (scene == null) return null;
            if (_tablesMission != Mission.Current) { _tables.Clear(); _probed.Clear(); _tablesMission = Mission.Current; }
            string key = $"{door.x:F1},{door.y:F1}";
            if (_tables.TryGetValue(key, out (Vec2 At, bool Navmesh, string Tier) got)) { onNavmesh = got.Navmesh; why = got.Tier; return got.At; }
            Vec2 o = outward.LengthSquared > 1e-4f ? outward.Normalized() : new Vec2(0f, 1f), side = o.LeftVec();
            // yard_planned_table: the world's own row for this door (planned offline from the navmesh faces that exist before it), if the ground at its table still reads as ground
            if (BattleSettings.YardPlannedTable && PlannedTable(door, out Vec2 planned))
            {
                if (YardGround(scene, planned, door.z, out _, 2f) || SolidGround(scene, planned.x, planned.y, door.z, out _, CalradiaWorldEngine.Gameplay.Logic.YardTableRules.ThinRadius))
                {
                    _tables[key] = (planned, true, "planned row of the world's data");
                    why = "planned row of the world's data";
                    if (_probed.Add(key + "|heights")) Log.Info($"tavern: the planned yard table at ({planned.x:F1},{planned.y:F1}), door z {door.z:F2}: navmesh asked at {AskedAt(scene, planned, door.z)}; ray floor {RayHit(scene, planned.x, planned.y, door.z, CalradiaWorldEngine.Gameplay.Logic.YardTableRules.ThinRadius) - door.z:+0.00;-0.00} m from the door's height");
                    return planned;
                }
                if (_probed.Add(key + "|planned")) Log.Info($"tavern: the planned yard table at ({planned.x:F1},{planned.y:F1}) has no ground in this world; searching as before");
            }
            foreach ((float f, float s) in new[] { (6f, -5f), (9.5f, -2.5f), (9.5f, 2.5f), (3f, -7f) })
            {
                Vec2 c = door.AsVec2 + o * f + side * s;
                if (YardGround(scene, c, door.z, out _) && YardGround(scene, c + side * 1.5f, door.z, out _) && YardGround(scene, c - side * 1.5f, door.z, out _) &&
                    YardGround(scene, c + o * 1.5f, door.z, out _) && YardGround(scene, c - o * 1.5f, door.z, out _)) { _tables[key] = (c, true, "strict four on the navmesh"); why = "strict four on the navmesh"; return c; }
            }
            if (CalradiaWorldEngine.Gameplay.Logic.YardTableRules.Pick(door.x, door.y, o.x, o.y, (x, y) => YardGround(scene, new Vec2(x, y), door.z, out _, 2f), out float nx, out float ny, out int t1, out int m1))
            {
                var c = new Vec2(nx, ny);
                _tables[key] = (c, true, "wider grid on the navmesh");
                why = "wider grid on the navmesh";
                return c;
            }
            // (the tavern's own forecourt is mesh ground the navmesh covers only in patches, over terrain many metres lower: what a ray down from the door's height meets is the floor)
            if (CalradiaWorldEngine.Gameplay.Logic.YardTableRules.Pick(door.x, door.y, o.x, o.y, (x, y) => SolidGround(scene, x, y, door.z, out _), out float tx, out float ty, out int t2, out int m2))
            {
                var c = new Vec2(tx, ty);
                _tables[key] = (c, false, "floor found by ray, off the navmesh");
                onNavmesh = false;
                why = "floor found by ray, off the navmesh";
                return c;
            }
            // (last: a thin ray, so a table may stand close to the forecourt's own furniture -- better a yard whose table touches a barrel, and the tavern's lines with it, than none)
            if (CalradiaWorldEngine.Gameplay.Logic.YardTableRules.Pick(door.x, door.y, o.x, o.y, (x, y) => SolidGround(scene, x, y, door.z, out _, CalradiaWorldEngine.Gameplay.Logic.YardTableRules.ThinRadius), out float ux, out float uy, out int t3, out int m3))
            {
                var c = new Vec2(ux, uy);
                _tables[key] = (c, false, "floor found by a thin ray, off the navmesh (may touch the forecourt's furniture)");
                onNavmesh = false;
                why = "floor found by a thin ray, off the navmesh (may touch the forecourt's furniture)";
                return c;
            }
            why = $"navmesh: {m1} of {t1} places had ground at the table's middle, none the whole table; floor by ray: {m2} of {t2}, thin ray {m3} of {t3}";
            if (_probed.Add(key)) why += "; probes " + Probes(scene, door, o);
            return null;
        }

        private static List<CalradiaWorldEngine.Gameplay.Logic.YardTableRows.Row> _plannedRows;
        private static string _plannedScene;

        /// <summary>The planned table for this door from yard_tables_&lt;scene&gt;.tsv (read once per scene), or false.</summary>
        private static bool PlannedTable(Vec3 door, out Vec2 table)
        {
            table = Vec2.Invalid;
            string scene = Mission.Current?.SceneName;
            if (scene == null) return false;
            if (_plannedRows == null || _plannedScene != scene)
            {
                _plannedScene = scene;
                _plannedRows = new List<CalradiaWorldEngine.Gameplay.Logic.YardTableRows.Row>();
                string file = System.IO.Path.Combine(WorldData.Root, $"yard_tables_{scene}.tsv");
                if (System.IO.File.Exists(file))
                {
                    var bad = new List<string>();
                    _plannedRows = CalradiaWorldEngine.Gameplay.Logic.YardTableRows.Read(System.IO.File.ReadAllLines(file), bad);
                    Log.Info($"tavern: {_plannedRows.Count} planned yard tables from {System.IO.Path.GetFileName(file)}{(bad.Count > 0 ? "; skipped " + string.Join("; ", bad) : "")}");
                }
            }
            if (!CalradiaWorldEngine.Gameplay.Logic.YardTableRows.TryFind(_plannedRows, door.x, door.y, out float tx, out float ty)) return false;
            table = new Vec2(tx, ty);
            return true;
        }

        private static readonly Dictionary<string, (Vec2 At, bool Navmesh, string Tier)> _tables = new Dictionary<string, (Vec2, bool, string)>();
        private static readonly HashSet<string> _probed = new HashSet<string>();
        private static Mission _tablesMission;

        /// <summary>Where a ray down from 2.0 m over the door's height meets something (mesh ground, terrain, a roof, a barrel), as a height; NaN: nothing within 4 m under it.</summary>
        private static float RayHit(Scene scene, float x, float y, float doorZ, float radius)
        {
            var from = new Vec3(x, y, doorZ + CalradiaWorldEngine.Gameplay.Logic.YardTableRules.RayUp);
            return scene.RayCastForClosestEntityOrTerrain(from, new Vec3(x, y, doorZ - CalradiaWorldEngine.Gameplay.Logic.YardTableRules.RayDown), out float dist, radius, BodyFlags.None) ? from.z - dist : float.NaN;
        }

        /// <summary>A floor at the door's level by a thick ray down (<see cref="CalradiaWorldEngine.Gameplay.Logic.YardTableRules.IsFloor"/>): the tavern's forecourt, mesh ground
        /// the navmesh covers only in patches, counts as ground for a seated table; a low roof, a barrel or a chair beside the point (met first, and higher) does not.</summary>
        private static bool SolidGround(Scene scene, float x, float y, float doorZ, out float z, float radius = CalradiaWorldEngine.Gameplay.Logic.YardTableRules.RayRadius)
        {
            z = RayHit(scene, x, y, doorZ, radius);
            return CalradiaWorldEngine.Gameplay.Logic.YardTableRules.IsFloor(doorZ, z);
        }

        /// <summary>What the first six candidate places read, once per door, when nothing fits (a run's log then says why): the thin and the thick ray's hit, the terrain
        /// and the navmesh, each against the door's height.</summary>
        private static string Probes(Scene scene, Vec3 door, Vec2 o)
        {
            var sb = new System.Text.StringBuilder();
            string Rel(float v) => float.IsNaN(v) ? "none" : (v - door.z).ToString("+0.0;-0.0");
            int n = 0;
            foreach (float[] c in CalradiaWorldEngine.Gameplay.Logic.YardTableRules.Candidates())
            {
                if (n++ >= 6) break;
                (float x, float y) = CalradiaWorldEngine.Gameplay.Logic.YardTableRules.At(door.x, door.y, o.x, o.y, c[0], c[1]);
                float thin = RayHit(scene, x, y, door.z, 0.01f), thick = RayHit(scene, x, y, door.z, CalradiaWorldEngine.Gameplay.Logic.YardTableRules.RayRadius);
                sb.Append($"({c[0]:F1},{c[1]:F1}) ray {Rel(thin)} thick {Rel(thick)} terrain {Rel(scene.GetTerrainHeight(new Vec2(x, y), true))} navmesh {AskedAt(scene, new Vec2(x, y), door.z)}; ");
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>How many sit out before the shut door at this hour: three from late morning to the evening's end, one into the
        /// small hours, nobody before the day's work is done.</summary>
        private static int DrinkersWanted()
        {
            float h = CampaignTicker.Hour;   // (the hour the world shows)
            return h >= 11f && h < 23f ? 3 : h >= 23f || h < 2f ? 1 : 0;
        }

        /// <summary>alive_tavern_yard: a second table before the shut door with the tavern's drinkers at it -- two on its chairs, one
        /// standing by -- so what a patron offers in the room (TavernBrawl, TavernExtras, ArmWrestle) can be had outside. They are the
        /// town's own townsmen, ours to remove with the yard.</summary>
        private void SetupDrinkers(Settlement town, Vec3 door, Vec2 o, Vec2 side, float yaw, Func<string, Vec2, float, float, GameEntity> prop, List<string> notes)
        {
            int want = DrinkersWanted();
            CharacterObject who = town.Culture?.Townsman;
            if (want == 0 || who == null) { notes.Add(want == 0 ? "drinkers: none at this hour" : "drinkers: the culture has no townsman"); return; }
            Vec2? spot = DrinkersTable(Mission.Scene, door, o, out bool onNavmesh, out string why);
            if (spot == null) { notes.Add($"drinkers: no ground for their table before the door ({why})"); return; }
            Vec2 table = spot.Value;
            DrinkersAt = table;
            prop("bd_table_a", table, yaw, 0f);
            var seats = new List<StandingPoint>();
            foreach ((Vec2 at, float y) in new[] { (table + side * 1.0f, yaw + 1.57f), (table - side * 1.0f, yaw - 1.57f) })
            {
                GameEntity chair = prop("bd_chair_c", at, y, 0f);
                Chair c = chair != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chair).FirstOrDefault() : null;
                StandingPoint seat = c != null ? ((IEnumerable<StandingPoint>)c.StandingPoints).FirstOrDefault(p => !p.HasUser) : null;
                if (seat != null) seats.Add(seat);
            }
            for (int i = 0; i < want; i++)
            {
                StandingPoint seat = i < seats.Count ? seats[i] : null;
                if (seat == null && !onNavmesh) continue;   // (a table on terrain the navmesh doesn't cover: the two seated drinkers only, nobody to walk or stand)
                Vec2 stand = table + o * 1.4f + side * (i - 1) * 0.6f;
                YardGround(Mission.Scene, stand, door.z, out float z);
                Vec3 at = seat != null ? seat.GameEntity.GlobalPosition : new Vec3(stand.x, stand.y, z);
                Agent a = SpawnDrinker(who, at, seat != null ? side : -o);
                if (a == null) continue;
                _drinkers.Add(a);
                if (seat != null)
                {
                    _drinkerSeat[a] = seat;
                    try { a.UseGameObject(seat); } catch (Exception e) { Log.Info($"tavern: a drinker could not take his chair: {e.GetType().Name}: {e.Message}"); }
                }
            }
            if (_drinkers.Count > 0) { YardsWithDrinkers++; _drinkersAgain = null; }
            notes.Add($"drinkers: {_drinkers.Count} of {want} at a table {(table - door.AsVec2).Length:F0} m from the door ({seats.Count} chairs; {why}{(onNavmesh ? "" : "; seated only")})");
        }

        /// <summary>Every 3 s while the yard stands and no drinker is at it: their table is looked for again (at most 8 times once it is their hour; the navmesh before the
        /// door may have streamed in since), and said in the log.</summary>
        private void RetryDrinkers()
        {
            if (!_drinkersAgain.HasValue || _drinkers.Count > 0 || DrinkersAt.IsValid || !BattleSettings.AliveTavernYard) return;
            if (DrinkersWanted() == 0) return;   // (not their hour; the hour is looked at again in 3 s and costs nothing)
            if (++_drinkersTries > 8)
            {
                Log.Info("tavern: the yard's drinkers: no table found in 8 tries, given up");
                _drinkersAgain = null;
                return;
            }
            var a = _drinkersAgain.Value;
            var notes = new List<string>();
            try { SetupDrinkers(a.Town, a.Door, a.O, a.Side, a.Yaw, a.Prop, notes); }
            catch (Exception e) { notes.Add($"drinkers: {e.GetType().Name}: {e.Message}"); }
            LastReport = LastReport + "; again " + string.Join("; ", notes);
            Log.Info($"tavern: {a.Town.Name}'s yard, drinkers again ({_drinkersTries}): {string.Join("; ", notes)}");
        }

        private Agent SpawnDrinker(CharacterObject c, Vec3 at, Vec2 facing)
        {
            try
            {
                Vec2 dir = facing.LengthSquared > 1e-4f ? facing.Normalized() : new Vec2(1f, 0f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).Team(Team.Invalid).InitialPosition(in at).InitialDirection(in dir)
                    .CivilianEquipment(true).NoHorses(true).Controller(AgentControllerType.AI);
                Agent a = Mission.SpawnAgent(data);
                _spawned.Add(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"tavern: a drinker could not be spawned: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>A drinker who was called from his chair (a bout, a brawl he came through on his feet) sits down again.</summary>
        public void ReseatDrinker(Agent a)
        {
            try
            {
                if (a == null || !a.IsActive() || !_drinkerSeat.TryGetValue(a, out StandingPoint own) || own == null || own.HasUser || a.IsUsingGameObject) return;
                a.TeleportToPosition(own.GameEntity.GlobalPosition);
                a.UseGameObject(own);
            }
            catch (Exception e) { Log.Info($"tavern: a drinker could not sit down again: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>interiors_closed: native's tavern board game in the yard before the shut tavern door -- a table, the two
        /// gambler chairs and the culture's board (as an inn's outdoors), so the game host (out before the door with the
        /// tavern's people) still offers a game. Not the music: the tavern's own musicians are out there already.</summary>
        private void SetupYard(Settlement town, Vec3 door, Vec2 outward)
        {
            Clear();
            Settlement = town;
            _yardOf = town.StringId;
            Vec2 o = outward.LengthSquared > 1e-4f ? outward.Normalized() : new Vec2(0f, 1f), side = o.LeftVec();
            Vec2 table = door.AsVec2 + o * 6f + side * 5f;
            _innAt = table;
            var notes = new List<string>();
            float yaw = o.RotationInRadians;
            float Ground(Vec2 at)
            {
                float z = Mission.Scene.GetGroundHeightAtPosition(new Vec3(at.x, at.y, door.z + 2f));
                return float.IsNaN(z) || Math.Abs(z - door.z) > 3f ? door.z : z;
            }
            GameEntity Prop(string prefab, Vec2 at, float y, float lift = 0f)
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(y);
                f.origin = new Vec3(at.x, at.y, Ground(at) + lift);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f);
                if (e != null) _placed.Add(e);
                return e;
            }
            Prop("bd_table_a", table, yaw);
            GameEntity chairNpc = Prop("bd_chair_c", table + side * 1.0f, yaw + 1.57f);
            GameEntity chairMe = Prop("bd_chair_c", table - side * 1.0f, yaw - 1.57f);
            CultureObject culture = town.Culture;
            if (chairNpc != null && chairMe != null)
            {
                chairNpc.AddTag("gambler_npc");
                chairMe.AddTag("gambler_player");
                _yardNpcChair = chairNpc;
                _yardMyChair = chairMe;
                Chair npc = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chairNpc).FirstOrDefault();
                Chair mine = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chairMe).FirstOrDefault();
                CultureObject.BoardGameType type = culture.BoardGame;
                if (npc != null && mine != null && (int)type >= 0)
                {
                    MatrixFrame hf = MatrixFrame.Identity;
                    hf.rotation.RotateAboutUp(yaw);
                    hf.origin = new Vec3(table.x, table.y, Ground(table) + 0.78f);
                    BoardCore(culture, type, null, hf, chairNpc, npc, mine, false, notes);
                }
                else notes.Add("board game: the chairs have no Chair script or the culture no board");
            }
            else notes.Add("board game: no table or chairs placed");
            if (BattleSettings.AliveTavernYard)
            {
                _drinkersAgain = (town, door, o, side, yaw, Prop);
                _drinkersTries = 0;
                try { SetupDrinkers(town, door, o, side, yaw, Prop, notes); }
                catch (Exception e) { notes.Add($"drinkers: {e.GetType().Name}: {e.Message}"); }
            }
            LastReport = string.Join("; ", notes);
            Log.Info($"tavern: {town.Name}'s yard (closed doors): {LastReport}");
        }

        public override void AfterStart()
        {
            Interiors.Interiors.Entered += OnEntered;
            Interiors.Interiors.Exited += OnExited;
            Interiors.Interiors.Hiding += OnPocketHiding;
            if (BattleSettings.PocketPointGuard) PatchPoints();
        }

        public override void OnRemoveBehavior()
        {
            Interiors.Interiors.Entered -= OnEntered;
            Interiors.Interiors.Exited -= OnExited;
            Interiors.Interiors.Hiding -= OnPocketHiding;
            Clear();
        }

        private void OnEntered(InteriorInfo info)
        {
            if (!BattleSettings.AliveTavern || info == null || Campaign.Current == null) return;
            if (info.LocationId != "tavern" && !(info.LocationId == "lordshall" && BattleSettings.AliveTavernHalls)) return;   // (a lord's hall has the same native music and board)
            try { Setup(info); }
            catch (Exception e) { Log.Info($"tavern: setup failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
        }

        private void OnExited(InteriorInfo info)
        {
            if (_in != null && info != null && info.SettlementId == _in.SettlementId && info.LocationId == _in.LocationId) Clear();
        }

        private void Setup(InteriorInfo info)
        {
            Clear();
            _in = info;
            Settlement = Settlement.Find(info.SettlementId);
            if (Settlement == null) return;
            var notes = new List<string>();
            Music(info, notes);
            Board(info, notes);
            LastReport = string.Join("; ", notes);
            Log.Info($"tavern: {Settlement.Name}: {LastReport}");
        }

        // ---------------------------------------------------------------- music

        private void Music(InteriorInfo info, List<string> notes)
        {
            Group = info.Entities.Where(e => e != null).SelectMany(e => MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<MusicianGroup>(e)).FirstOrDefault();
            string from = "the pocket's own";
            if (Group == null)
            {
                InteriorSpot? spot = info.SpawnSpots.Concat(info.Spots).Where(s => s.Name.StartsWith("sp_npc_musicians") || s.Tags.Contains("musician")).Select(s => (InteriorSpot?)s).FirstOrDefault();
                MatrixFrame f;
                if (spot != null) f = spot.Value.Frame;
                else
                {
                    InteriorSpot? keeper = info.SpawnSpots.Concat(info.Spots).Where(s => s.Name == "sp_tavernkeeper" || s.Tags.Contains("spawnpoint_tavernkeeper")).Select(s => (InteriorSpot?)s).FirstOrDefault();
                    f = keeper?.Frame ?? info.Pocket;
                    f.origin += f.rotation.f * 4f;
                }
                GameEntity e = GameEntity.Instantiate(Mission.Scene, "sp_npc_musicians_a", f);
                if (e != null)
                {
                    _placed.Add(e);
                    Group = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<MusicianGroup>(e).FirstOrDefault();
                }
                from = spot != null ? "placed at its musician spot" : "placed by the bar";
            }
            MusicCore(from, info.LocationId, notes);
        }

        /// <summary>The group's play list and its musicians at its points (a pocket's group or one set up outdoors).</summary>
        private void MusicCore(string from, string location, List<string> notes)
        {
            if (Group == null) { notes.Add("no musician group"); return; }
            List<SettlementMusicData> list = PlayListFor(Settlement, location);
            Group.SetPlayList(list);
            PlayList = list.Count;
            // The musicians (SettlementPeople's, or the culture's own) to the group's points.
            List<PlayMusicPoint> points = ((IEnumerable<StandingPoint>)Group.StandingPoints).OfType<PlayMusicPoint>().Where(p => !p.HasUser).ToList();
            Vec3 c = Group.GameEntity.GlobalPosition;
            var players = Mission.Agents.Where(a => a.IsHuman && a.IsActive() && !a.IsMainAgent && (a.Character as CharacterObject)?.Occupation == Occupation.Musician && (a.Position - c).Length < 60f).ToList();
            CultureObject culture = Settlement.Culture;
            while (players.Count < points.Count && culture?.Musician != null)
            {
                Agent spawned = Spawn(culture.Musician, c + new Vec3(1f, 0f, 0f));
                if (spawned == null) break;
                players.Add(spawned);
            }
            Musicians = 0;
            _seats.Clear();
            for (int i = 0; i < points.Count && i < players.Count; i++)
            {
                Agent a = players[i];
                PlayMusicPoint p = points[i];
                a.TeleportToPosition(p.GameEntity.GlobalPosition);
                a.UseGameObject(p);
                _seats.Add((a, p));
                Musicians++;
            }
            _seated = _seats.Select(s => s.Agent).ToArray();
            notes.Add($"music: {from} group, {points.Count} points, {Musicians} musicians, {PlayList} tracks");
        }

        /// <summary>The tavern tracks: the settlement's culture three times over, its realm's and the next most common
        /// once (native weights by distance, strength and loyalty; this keeps its leaning to the local culture).</summary>
        internal static List<SettlementMusicData> PlayListFor(Settlement s, string location)
        {
            List<SettlementMusicData> all = MBObjectManager.Instance.GetObjectTypeList<SettlementMusicData>().Where(m => m.LocationId == location).ToList();
            if (all.Count == 0) all = MBObjectManager.Instance.GetObjectTypeList<SettlementMusicData>().Where(m => m.LocationId == "tavern").ToList();
            var rnd = new Random(s.StringId.GetHashCode() ^ (int)CampaignTime.Now.ToDays);
            var list = new List<SettlementMusicData>();
            void Add(CultureObject c, int n) => list.AddRange(all.Where(m => m.Culture == c).OrderBy(_ => rnd.Next()).Take(n));
            Add(s.Culture, 3);
            if (s.MapFaction?.Culture != null && s.MapFaction.Culture != s.Culture) Add(s.MapFaction.Culture, 1);
            if (list.Count == 0) list.AddRange(all.OrderBy(_ => rnd.Next()).Take(4));
            return list.OrderBy(_ => rnd.Next()).ToList();
        }

        // ---------------------------------------------------------------- board game

        private void Board(InteriorInfo info, List<string> notes)
        {
            GameEntity holder = Tagged(info, "boardgame_holder").FirstOrDefault();
            var npcChairs = Tagged(info, "gambler_npc").ToList();
            var playerChairs = Tagged(info, "gambler_player").ToList();
            int sceneNpc = Mission.Scene.FindEntitiesWithTag("gambler_npc").Count(), scenePlayer = Mission.Scene.FindEntitiesWithTag("gambler_player").Count();
            if (holder == null || npcChairs.Count == 0 || playerChairs.Count == 0)
            {
                notes.Add($"board game: no holder or chairs (holder {holder != null}, npc chairs {npcChairs.Count}, player chairs {playerChairs.Count})");
                return;
            }
            Chair npc = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(npcChairs[0]).FirstOrDefault();
            Chair mine = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(playerChairs[0]).FirstOrDefault();
            if (npc == null || mine == null) { notes.Add("board game: the gambler chairs have no Chair script"); return; }
            if (sceneNpc > 1 || scenePlayer > 1) notes.Add($"board game: {sceneNpc} gambler_npc and {scenePlayer} gambler_player in the scene (the native logic takes the first)");
            bool hall = info.LocationId == "lordshall";
            CultureObject culture = hall ? Settlement.OwnerClan?.Culture ?? Settlement.Culture : Settlement.Culture;   // (native: the hall owner's)
            CultureObject.BoardGameType type = culture.BoardGame;
            if ((int)type < 0) { notes.Add($"board game: none for {culture.Name}"); return; }
            BoardCore(culture, type, holder, holder.GetGlobalFrame(), npcChairs[0], npc, mine, hall, notes);
        }

        /// <summary>The rest of a board game's set-up, once its holder, chairs and culture are known (a tavern pocket's, a lord's hall's,
        /// or an inn's outdoors).</summary>
        private void BoardCore(CultureObject culture, CultureObject.BoardGameType type, GameEntity holder, MatrixFrame hf, GameEntity npcChair, Chair npc, Chair mine, bool hall, List<string> notes)
        {
            GameEntity board = GameEntity.Instantiate(Mission.Scene, "BoardGame" + type + "_FullSetup", true);
            if (board == null) { notes.Add($"board game: no BoardGame{type}_FullSetup prefab"); return; }
            MatrixFrame bf = board.GetFrame();
            MatrixFrame at = hf.TransformToParent(bf);
            board.SetGlobalFrame(in at);
            _placed.Add(board);
            holder?.SetVisibilityExcludeParents(false);
            // As BoardGameCampaignBehavior at mission start: the logic, with its AfterStart.
            _logic = new MissionBoardGameLogic();
            Mission.AddMissionBehavior(_logic);
            _logic.OnBehaviorInitialize();
            _logic.AfterStart();
            // Native reads the board's culture from the current settlement unless it set up the board itself.
            FieldInfo cultureField = typeof(BoardGameCampaignBehavior).GetField("_initializedBoardGameCultureInMission", BindingFlags.Instance | BindingFlags.NonPublic);
            BoardGameCampaignBehavior bgb = Campaign.Current.GetCampaignBehavior<BoardGameCampaignBehavior>();
            if (bgb != null) cultureField?.SetValue(bgb, culture);
            // The view (MissionGauntletBoardGameView), which installs the board's UI when a game starts: one for the
            // mission (a mission screen has no way to take a view off), pointed at each visit's logic.
            if (_view == null && ScreenManager.TopScreen is MissionScreen screen && screen.Mission == Mission)
            {
                _view = SandBoxViewCreator.CreateBoardGameView();
                if (_view != null) screen.AddMissionView(_view);
            }
            if (_view is IBoardGameHandler h) _logic.Handler = h;
            // The game host on his chair.
            GameHost = Mission.Agents.FirstOrDefault(a => a.IsActive() && (a.Character as CharacterObject)?.Occupation == Occupation.TavernGameHost && (a.Position - hf.origin).Length < 80f);
            if (GameHost == null && !hall && culture.TavernGamehost != null) GameHost = Spawn(culture.TavernGamehost, npcChair.GlobalPosition);
            if (GameHost != null) SeatHost(GameHost, npc);
            notes.Add($"board game: {type} for {culture.Name}, the logic {(_logic != null ? "on" : "off")}, view {(_view != null ? _view.GetType().Name : "none")}, host {GameHost?.Name.ToString() ?? "none"}");
        }

        /// <summary>The game host given what the board game needs of him, and set on the gambler's chair.</summary>
        private static void SeatHost(Agent host, Chair npc)
        {
            CampaignAgentComponent cac = host.GetComponent<CampaignAgentComponent>();
            if (cac != null && cac.AgentNavigator == null) cac.CreateAgentNavigator();
            // The behaviour groups native gives its cast (BehaviorSets.AddBehaviorGroups): the board game logic
            // reaches the host's InterruptingBehaviorGroup unchecked (BoardGameAgentBehavior, at the game's end).
            AgentNavigator nav = cac?.AgentNavigator;
            if (nav != null)
            {
                if (nav.GetBehaviorGroup<DailyBehaviorGroup>() == null) nav.AddBehaviorGroup<DailyBehaviorGroup>();
                if (nav.GetBehaviorGroup<InterruptingBehaviorGroup>() == null) nav.AddBehaviorGroup<InterruptingBehaviorGroup>();
                if (nav.GetBehaviorGroup<AlarmedBehaviorGroup>() == null) nav.AddBehaviorGroup<AlarmedBehaviorGroup>();
            }
            StandingPoint seat = npc != null ? ((IEnumerable<StandingPoint>)npc.StandingPoints).FirstOrDefault(p => !p.HasUser) : null;
            if (seat != null)
            {
                host.TeleportToPosition(seat.GameEntity.GlobalPosition);
                host.UseGameObject(seat);
            }
        }

        /// <summary>Yards where the tavern's own game host took the chair from our stand-in (tests and reports).</summary>
        public static int HostsAdopted { get; private set; }

        /// <summary>alive_tavern_yard: a yard set out before the tavern's own game host had come out (the cast follows the town's
        /// streaming) got a stand-in of ours on the chair. The cast's talk handler does not know him, and refuses the real host
        /// for not being the game's, so nobody could be asked for a game. Once the tavern's own host is there he takes the chair
        /// and the stand-in goes.</summary>
        private void AdoptYardHost()
        {
            if (GameHost == null || !_spawned.Contains(GameHost) || (_logic != null && _logic.IsGameInProgress)) return;
            People.SettlementPeople sp = People.SettlementPeople.Instance;
            Agent standIn = GameHost;
            Agent real = sp == null ? null : Mission.Agents.FirstOrDefault(a => a != standIn && a.IsActive() && (a.Character as CharacterObject)?.Occupation == Occupation.TavernGameHost &&
                                                                                 (a.Position.AsVec2 - _innAt).Length < 80f && sp.Of(a) != null);
            if (real == null) return;
            try { if (standIn.IsUsingGameObject) standIn.StopUsingGameObject(false); } catch (Exception e) { Log.Info($"tavern: the stand-in host's chair: {e.GetType().Name}: {e.Message}"); }
            try { standIn.FadeOut(true, true); _spawned.Remove(standIn); } catch (Exception e) { Log.Info($"tavern: the stand-in host could not go: {e.GetType().Name}: {e.Message}"); }
            GameHost = real;
            Chair npc = _yardNpcChair != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(_yardNpcChair).FirstOrDefault() : null;
            try { SeatHost(real, npc); } catch (Exception e) { Log.Info($"tavern: the tavern's own host could not take the chair: {e.GetType().Name}: {e.Message}"); }
            HostsAdopted++;
            Log.Info($"tavern: {Settlement?.Name}'s own game host took the yard's chair from the stand-in");
        }

        private static IEnumerable<GameEntity> Tagged(InteriorInfo info, string tag)
        {
            foreach (GameEntity root in info.Entities.Where(e => e != null))
            {
                if (root.HasTag(tag)) yield return root;
                var found = new List<GameEntity>();
                root.GetChildrenRecursive(ref found);
                foreach (GameEntity e in found) if (e.HasTag(tag)) yield return e;
            }
        }

        /// <summary>Whether the pocket has both gambler chairs and no board game running (arm-wrestling sits at them).</summary>
        public bool HasContestSeats
        {
            get
            {
                if (_in == null && !OutdoorOpen) return false;   // (a room's two chairs, or the yard's or an inn's: alive_tavern_yard, alive_tavern_inn_extras)
                try
                {
                    if (_logic != null && _logic.IsGameInProgress) return false;
                    return ContestSeat("gambler_npc") != null && ContestSeat("gambler_player") != null;
                }
                catch (Exception) { return false; }
            }
        }

        private StandingPoint ContestSeat(string tag)
        {
            GameEntity chair = _in != null ? Tagged(_in, tag).FirstOrDefault() : OutdoorOpen ? (tag == "gambler_npc" ? _yardNpcChair : _yardMyChair) : null;
            Chair c = chair != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chair).FirstOrDefault() : null;
            return c != null ? ((IEnumerable<StandingPoint>)c.StandingPoints).FirstOrDefault() : null;
        }

        private Agent _hostAside;
        private Vec3 _hostSeat;

        /// <summary>Seats the patron at the gambler's chair (the host stepping aside) and the player opposite, for a bout.</summary>
        public bool SeatForContest(Agent patron)
        {
            Agent me = Agent.Main;
            if (patron == null || me == null || !HasContestSeats) return false;
            StandingPoint npcSeat = ContestSeat("gambler_npc"), mySeat = ContestSeat("gambler_player");
            if (mySeat.HasUser && mySeat.UserAgent != me) return false;
            if (npcSeat.HasUser)
            {
                Agent user = npcSeat.UserAgent;
                if (user != GameHost) return false;
                _hostAside = user;
                _hostSeat = npcSeat.GameEntity.GlobalPosition;
                user.StopUsingGameObject(false);
                user.TeleportToPosition(_hostSeat + new Vec3(1.8f, 0f, 0f));
            }
            patron.DisableScriptedMovement();
            if (IsYardDrinker(patron) && patron.IsUsingGameObject) patron.StopUsingGameObject(false);   // (up from his own chair first)
            patron.TeleportToPosition(npcSeat.GameEntity.GlobalPosition);
            patron.UseGameObject(npcSeat);
            me.TeleportToPosition(mySeat.GameEntity.GlobalPosition);
            me.UseGameObject(mySeat);
            return true;
        }

        /// <summary>The bout over: both stand, the host back in his chair.</summary>
        public void ReleaseContest(Agent patron)
        {
            Agent me = Agent.Main;
            try { if (patron != null && patron.IsActive()) patron.StopUsingGameObject(false); } catch (Exception) { }
            try { if (me != null && me.IsActive() && me.CurrentlyUsedGameObject != null) me.StopUsingGameObject(false); } catch (Exception) { }
            if (_hostAside != null && _hostAside.IsActive())
            {
                StandingPoint seat = ContestSeat("gambler_npc");
                if (seat != null && !seat.HasUser) { _hostAside.TeleportToPosition(_hostSeat); _hostAside.UseGameObject(seat); }
            }
            _hostAside = null;
            ReseatDrinker(patron);   // (a yard's drinker goes back to his own chair)
        }

        /// <summary>Tests: the player sits in the gambler's chair (as walking up to it and using it).</summary>
        public bool SitPlayer()
        {
            GameEntity chair = _in != null ? Tagged(_in, "gambler_player").FirstOrDefault() : null;
            Chair c = chair != null ? MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<Chair>(chair).FirstOrDefault() : null;
            StandingPoint seat = c != null ? ((IEnumerable<StandingPoint>)c.StandingPoints).FirstOrDefault(p => !p.HasUser) : null;
            Agent me = Agent.Main;
            if (seat == null || me == null) return false;
            me.TeleportToPosition(seat.GameEntity.GlobalPosition);
            me.UseGameObject(seat);
            return true;
        }

        private Agent Spawn(CharacterObject c, Vec3 at)
        {
            try
            {
                Vec2 dir = new Vec2(1f, 0f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                    .CivilianEquipment(true).NoHorses(true).Controller(AgentControllerType.AI);
                Agent a = Mission.SpawnAgent(data);
                _spawned.Add(a);
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"tavern: {c?.Name} could not be spawned: {e.Message}");
                return null;
            }
        }

        private void Clear(bool missionEnding = false)
        {
            _seated = new Agent[0];
            _seats.Clear();
            if (_logic != null)
            {
                try
                {
                    if (_logic.IsGameInProgress) _logic.ForfeitGame();
                    // Never while the mission ends: Mission.EndMissionInternal is still walking MissionBehaviors (it calls
                    // each one's OnEndMission), so removing one there threw "Collection was modified" after our
                    // callback returned -- the save -> quit-to-menu crash (2026-11-05, both lighting runs). The ending
                    // mission drops the board game logic with the rest.
                    if (!missionEnding) Mission.RemoveMissionBehavior(_logic);
                }
                catch (Exception e) { Log.Info($"tavern: the board game logic: {e.Message}"); }
                _logic = null;
            }
            if (!BattleSettings.PocketPointGuard)
            {
                foreach (Agent a in _spawned.ToList()) { try { if (a.IsActive()) { if (a.IsUsingGameObject) a.StopUsingGameObject(false); a.FadeOut(true, true); } } catch (Exception e) { Log.Info($"tavern: {e.Message}"); } }
                _spawned.Clear();
            }
            else
            {
                // Stopping the point and fading out each in their own try: a throw in the point's OnUseStopped (build 65,
                // 22:12:31) used to skip the fade, and the musician, no longer tracked, stayed in the pocket and fell when
                // it was hidden. An agent whose fade throws stays tracked for the pocket's hiding to try again.
                foreach (Agent a in _spawned.ToList())
                {
                    if (a == null || !a.IsActive()) { _spawned.Remove(a); continue; }
                    // (Only one on a point: stopping a use that is not on -- a musician knocked off his point -- reads the agent's
                    // HumanAIComponent, which ours lack: the NullReferenceException of run 20261107_162145.)
                    try { if (a.IsUsingGameObject) a.StopUsingGameObject(false); } catch (Exception e) { Log.Info($"tavern: stopping {a.Name}'s point: {e.GetType().Name}: {e.Message}"); }
                    try { a.FadeOut(true, true); _spawned.Remove(a); } catch (Exception e) { Log.Info($"tavern: fading {a.Name} out: {e.GetType().Name}: {e.Message} (kept for the pocket's hiding)"); }
                }
            }
            foreach (GameEntity e in _placed) { try { e?.Remove(0); } catch (Exception ex) { Log.Info($"tavern: {ex.Message}"); } }
            _placed.Clear();
            Group = null;
            GameHost = null;
            _in = null;
            _innAt = Vec2.Invalid;
            _yardOf = null;
            _innPatrons.Clear();   // (not ours: whoever set them out fades them)
            _innRadius = 0f;
            _drinkers.Clear();   // (faded out with _spawned above)
            _drinkerSeat.Clear();
            _yardNpcChair = null;
            _yardMyChair = null;
            DrinkersAt = Vec2.Invalid;
            _drinkersAgain = null;
            _drinkersTries = 0;
        }

        protected override void OnEndMission() => Clear(missionEnding: true);

        /// <summary>A pocket is about to be hidden: none of ours may be left standing in it (its floor loses collision).</summary>
        private void OnPocketHiding(string settlementId, string location)
        {
            if (!BattleSettings.PocketPointGuard) return;
            int n = 0;
            foreach (Agent a in _spawned.ToList())
            {
                if (a == null || !a.IsActive()) { _spawned.Remove(a); continue; }
                try { if (a.IsUsingGameObject) a.StopUsingGameObject(false); } catch (Exception) { }
                try { a.FadeOut(true, true); _spawned.Remove(a); n++; } catch (Exception e) { Log.Info($"tavern: fading {a.Name} out before {settlementId} {location} hides: {e.Message}"); }
            }
            if (n > 0) Log.Info($"tavern: {n} left in {settlementId} {location} faded out before it hides");
        }

        // ---- pocket_point_guard: AnimationPoint.SetAgentItemVisibility reads UserAgent's CampaignAgentComponent.AgentNavigator
        // with no null test (native's AddItemsToAgent checks it: CanAgentUseItem). Our musicians are spawned without one, so
        // stopping their point threw -- and when one died (a fall from its hidden pocket) the same throw inside the native
        // OnAgentRemoved callback took the game down (build 65, 22:12:56). The prefix skips agents without a navigator (the
        // item's flag still set); the finalizer swallows any other null in it.
        private static bool _pointsPatched;
        public static int PointGuardSkips, PointGuardSwallowed;

        private static void PatchPoints()
        {
            if (_pointsPatched || GameplayHost.Harmony == null) return;
            _pointsPatched = true;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(AnimationPoint), "SetAgentItemVisibility");
                GameplayHost.Harmony.Patch(m,
                    prefix: new HarmonyMethod(typeof(TavernLife).GetMethod(nameof(ItemVisibilityPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                    finalizer: new HarmonyMethod(typeof(TavernLife).GetMethod(nameof(ItemVisibilityFinalizer), BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("AnimationPoint.SetAgentItemVisibility (prefix + finalizer, pocket_point_guard)");
                Log.Info("tavern: AnimationPoint.SetAgentItemVisibility guarded (agents without a navigator, nulls)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add("AnimationPoint.SetAgentItemVisibility: " + e.Message);
                Log.Info("tavern: guarding AnimationPoint.SetAgentItemVisibility failed: " + e.Message);
            }
            // Who takes a musician off his point (region one 2026-11-07, run 20261107_162145): the first few stops of one of
            // ours on a PlayMusicPoint are logged with their callers. Logging only; the stop goes ahead.
            try
            {
                MethodInfo m = AccessTools.Method(typeof(Agent), "StopUsingGameObjectAux");
                GameplayHost.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(TavernLife).GetMethod(nameof(StopUsePrefix), BindingFlags.Static | BindingFlags.NonPublic)));
                GameplayHost.Patched.Add("Agent.StopUsingGameObjectAux (prefix, logs a musician taken off his point)");
            }
            catch (Exception e) { Log.Info("tavern: watching Agent.StopUsingGameObjectAux failed: " + e.Message); }
        }

        private static volatile Agent[] _seated = new Agent[0];
        internal static readonly bool WorldStateSeated = WorldStatics.Register("TavernLife._seated", () => _seated = new Agent[0], () => _seated.Length);
        private static int _stopsLogged;

        private static void StopUsePrefix(Agent __instance)
        {
            if (_stopsLogged >= 6) return;
            Agent[] seated = _seated;
            if (seated.Length == 0 || Array.IndexOf(seated, __instance) < 0 || !(__instance.CurrentlyUsedGameObject is PlayMusicPoint)) return;
            _stopsLogged++;
            string callers = string.Join(" < ", new System.Diagnostics.StackTrace(1, false).GetFrames()?.Take(8)
                .Select(f => f.GetMethod()).Where(x => x != null).Select(x => $"{x.DeclaringType?.Name}.{x.Name}") ?? new string[0]);
            Log.Info($"tavern: {__instance.Name} taken off his music point (thread {System.Threading.Thread.CurrentThread.ManagedThreadId}): {callers}");
        }

        private static bool ItemVisibilityPrefix(AnimationPoint __instance, AnimationPoint.ItemForBone item, bool isVisible)
        {
            if (!BattleSettings.PocketPointGuard) return true;
            Agent user = __instance?.UserAgent;
            if (user != null && user.GetComponent<CampaignAgentComponent>()?.AgentNavigator != null) return true;
            if (item != null) item.IsVisible = isVisible;
            PointGuardSkips++;
            return false;
        }

        private static Exception ItemVisibilityFinalizer(Exception __exception)
        {
            if (__exception is NullReferenceException && BattleSettings.PocketPointGuard)
            {
                if (PointGuardSwallowed++ < 5) Log.Info("tavern: a null in AnimationPoint.SetAgentItemVisibility swallowed (pocket_point_guard)");
                return null;
            }
            return __exception;
        }
    }

    /// <summary>"Talk" to a board game's host or a musician the tavern set out itself (alive_tavern_fixes): an inn's host, a yard's stand-in, the players on a room's music points. They are no
    /// one of the settlement's cast, so the cast's talk handler never offered them, and the game could not be asked for, nor the bard's song line (a musician's) reached.</summary>
    public class TavernHostHandler : IInteractionHandler
    {
        public string Id => "tavern-host";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            TavernLife tl = TavernLife.Instance;
            if (!BattleSettings.AliveTavernFixes || tl == null || !(target is Agent a) || a == player || !(tl.IsOurHost(a) || tl.IsOurMusician(a))) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
            return Happenings.AnimationReady(a) && Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent a && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(a);
    }

    /// <summary>"Talk" to a drinker at the table before a shut tavern door (alive_tavern_yard): his patron's lines (TavernBrawl's
    /// hub: a drink, a rumour, dice, arm-wrestling, the insult). They are the yard's own people, not the settlement's cast, so the
    /// cast's talk handler does not know them.</summary>
    public class TavernYardHandler : IInteractionHandler
    {
        public string Id => "tavern-yard";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = GameTexts.FindText("str_ui_talk");
            TavernLife tl = TavernLife.Instance;
            if (tl == null || !tl.OutdoorOpen || !(target is Agent a) || a == player || !a.IsActive() || !tl.IsYardDrinker(a)) return false;
            Mission m = Mission.Current;
            if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
            if (FistFights.Instance?.Fighting(a) == true || FistFights.Instance?.Fighting(player) == true) return false;
            if (ArmWrestle.Instance != null && ArmWrestle.Instance.Now != ArmWrestle.Phase.None) return false;
            return Happenings.AnimationReady(a) && Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        public bool Interact(Agent player, IFocusable target) =>
            target is Agent a && Conversation.OpenWorldConversations.Instance != null && Conversation.OpenWorldConversations.Instance.StartTalk(a);
    }
}
