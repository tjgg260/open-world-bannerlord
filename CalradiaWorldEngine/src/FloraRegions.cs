using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>A map-wide flora cell's entry in its region's index (tools/world/flora_cells.py).</summary>
    internal sealed class FloraCellRow
    {
        public string Id;
        public Vec2 Centre;
        public FloraRegionFile Region;
        public (int Key, long Offset, int Length)[] Blobs;   // Key -1 = every season ("n"), else the native season
        public object Active;                                // its Settlement while it is one of the units
        public FloraBodySpot[] BodySpots;                    // flora_bodies: its trunks and big rocks, once unpacked (FloraBodies.cs)
        public Task LastDelete;                              // its folders' removal, if one may still be running
        public (long Offset, int Length) Trees;              // --flora-trees-native: its "t" blob (raw tree records), Length 0 = none
        public List<(IntPtr Manager, ulong Xy, uint Z)> TreeEntries;   // flora_cells_trees_native: its instances in the flora managers while in (FloraTrees.cs)
        public List<(int Kind, int Var, MatrixFrame Frame)> TreeRecs;   // R-137 tree_felling: its records while in (the felled one found by them); null when off
        public FloraBodySpot[] TreeBodySpots;                // flora_bodies_trees: its trees' trunks, read again on a worker once it is near (FloraBodies.cs)
        public bool TreeBodyReading;                         // that read running
    }

    internal sealed class FloraRegionFile
    {
        public string Path;
        public int X, Y;
        public long DataStart;
        public Task<List<FloraCellRow>> Reading;
        public List<FloraCellRow> Cells;
        public string[] TreeKinds;                           // --flora-trees-native: the "#kinds" line, what a tree record's kind indexes
    }

    /// <summary>
    /// The hand-placed flora map-wide (FLORA_ENTITY_STREAMING.md step 4; battle_settings flora_cells): about 25,000 cells are
    /// too many for the loader's unit walk and manifest, so they stay in region files (StreamPacks/&lt;world&gt;_flora) and only
    /// the few dozen in reach of the player are units at a time: same radii, loading and removal as the pilot's tile_fn /
    /// tile_ff units. A cell's pieces are its year-round scene and the current season's; when the scene's season changes
    /// (SeasonSwitch, behind its fade) the resident cells are removed and come back in the new season, so only one season is
    /// ever in memory, where entities per season under a visibility switch would hold about 1.85x the components.
    /// </summary>
    public partial class NativeSettlementLoader
    {
        private const float FloraRegionSize = 1024f, FloraRecheckMove = 32f, FloraLeaveMargin = 64f;
        private readonly Dictionary<(int, int), FloraRegionFile> _floraRegions = new Dictionary<(int, int), FloraRegionFile>();
        private readonly List<Settlement> _floraActive = new List<Settlement>();
        private string _floraDir;
        private Vec2 _floraAt = Vec2.Invalid;
        private int _floraSeason = -1, _floraReading;
        private DateTime _floraSeasonCheck;

        private void FloraRegionsInit()
        {
            _floraDir = null;
            _floraRegions.Clear();
            _floraActive.Clear();
            _floraAt = Vec2.Invalid;
            _floraSeason = -1;
            _floraReading = 0;
            string dir = Path.Combine(WorldData.Root, "StreamPacks", Mission.SceneName + "_flora");
            if (!BattleSettings.FloraCells || _packDir == null || !Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir, "r_*.fpk"))
            {
                string[] p = Path.GetFileNameWithoutExtension(f).Split('_');
                if (p.Length == 3 && int.TryParse(p[1], out int x) && int.TryParse(p[2], out int y))
                    _floraRegions[(x, y)] = new FloraRegionFile { Path = f, X = x, Y = y };
            }
            if (_floraRegions.Count == 0) return;
            _floraDir = dir;
            _floraSeason = Gameplay.World.SeasonSwitch.CurrentNative(Mission.Scene);
            Log.Info($"flora cells: {_floraRegions.Count} regions in {dir}, native season {_floraSeason}");
            FloraBodiesInit();
        }

        private string FloraPrewarmScene() => $"{Mission.SceneName}_flprewarm{_floraSeason & 3}";

        private static float FloraOut(bool near) => near
            ? Math.Max(BattleSettings.FloraCellsNearOutM, BattleSettings.FloraCellsNearInM + 50f)
            : Math.Max(BattleSettings.FloraCellsFarOutM, BattleSettings.FloraCellsFarInM + 50f);

        private static bool FloraIsNear(string id) => id.StartsWith("tile_fn", StringComparison.Ordinal);

        /// <summary>The cells' native trees' reach: flora_trees_out_m, or the far cells' when 0.</summary>
        private static float TreesOut() => BattleSettings.FloraTreesOutM > 0f ? Math.Max(200f, BattleSettings.FloraTreesOutM) : FloraOut(false);

        private static List<FloraCellRow> ReadFloraIndex(FloraRegionFile region)
        {
            var rows = new List<FloraCellRow>();
            var inv = CultureInfo.InvariantCulture;
            using (var fs = new FileStream(region.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var head = new byte[32];
                int got = fs.Read(head, 0, head.Length);
                int nl = Array.IndexOf(head, (byte)'\n', 0, got);
                int length = int.Parse(System.Text.Encoding.ASCII.GetString(head, 5, nl - 5), inv);
                fs.Seek(nl + 1, SeekOrigin.Begin);
                var index = new byte[length];
                int at = 0;
                while (at < length)
                {
                    int r = fs.Read(index, at, length - at);
                    if (r <= 0) throw new EndOfStreamException(region.Path);
                    at += r;
                }
                region.DataStart = nl + 1 + length;
                foreach (string line in System.Text.Encoding.UTF8.GetString(index).Split('\n'))
                {
                    string[] f = line.Split('\t');
                    if (f.Length == 2 && f[0] == "#kinds") { region.TreeKinds = f[1].Split(','); continue; }   // --flora-trees-native
                    if (f.Length < 4) continue;
                    string[] parts = f[3].Split(',');
                    var blobs = new List<(int, long, int)>(parts.Length);
                    (long, int) trees = (0, 0);
                    foreach (string part in parts)
                    {
                        string[] b = part.Split(':');
                        if (b[0] == "t") { trees = (long.Parse(b[1], inv), int.Parse(b[2], inv)); continue; }   // the cell's native trees
                        blobs.Add((b[0] == "n" ? -1 : b[0][1] - '0', long.Parse(b[1], inv), int.Parse(b[2], inv)));
                    }
                    rows.Add(new FloraCellRow
                    {
                        Id = f[0],
                        Centre = new Vec2(float.Parse(f[1], inv), float.Parse(f[2], inv)),
                        Region = region,
                        Blobs = blobs.ToArray(),
                        Trees = trees,
                    });
                }
            }
            return rows;
        }

        private static string FloraKey(int key) => key < 0 ? "n" : "s" + key;

        private List<(string Scene, string Group, Vec2 At)> FloraPieces(FloraCellRow row, int season)
        {
            var pieces = new List<(string, string, Vec2)>(2);
            foreach ((int key, long _, int _) in row.Blobs)
            {
                if (key >= 0 && key != season) continue;
                string k = FloraKey(key);
                pieces.Add(($"{Mission.SceneName}__{row.Id}__{k}", $"cwe_piece_{row.Id}_{k}", row.Centre));
            }
            return pieces;
        }

        /// <summary>Each tick: the season's turn, then, once the player has moved or an index has arrived, cells into reach
        /// become units and units out of reach (with nothing loaded or unpacked) stop being units.</summary>
        private void FloraRegionsTick(Vec2 player)
        {
            if (_floraDir == null) return;
            if (TreeReachRescan) { TreeReachRescan = false; _floraAt = Vec2.Invalid; }   // (frameab's reach group: FloraTreesProbe.cs)
            if (DateTime.UtcNow >= _floraSeasonCheck)
            {
                _floraSeasonCheck = DateTime.UtcNow.AddSeconds(1);
                int now = Gameplay.World.SeasonSwitch.CurrentNative(Mission.Scene);
                if (now != _floraSeason)
                {
                    Log.Info($"flora cells: native season {_floraSeason} -> {now}: {_floraActive.Count} units come back in the new season");
                    _floraSeason = now;
                    _floraAt = Vec2.Invalid;
                }
            }
            bool stale = false;
            for (int i = _floraActive.Count - 1; i >= 0; i--)
            {
                Settlement s = _floraActive[i];
                if (s.FloraSeason == _floraSeason) continue;
                stale = true;
                if (s.Groups.Count > 0 || s.PieceNext >= 0 || s.Complete) { s.Removing = true; _idle = false; }
                else if (s.Removing || s.Unpack != null && !s.Unpacked) continue;
                else if (s.Unpacked) { StartDelete(s); s.ReleaseRows(); _idle = false; }
                else
                {
                    var pieces = FloraPieces(s.FloraRow, _floraSeason);
                    if (pieces.Count == 0) { FloraLeave(s, i); continue; }
                    s.Pieces = pieces;
                    s.FloraSeason = _floraSeason;
                    _idle = false;
                }
            }
            if (BattleSettings.FloraCellsTreesNative)
            {
                // The cells' trees as native flora objects (FloraTrees.cs): rechecked the tick after the cells were (their regions'
                // indexes may have come in during it), then each tick only takes what was read ready.
                FloraTreesTick(player, _treeRecheck);
                _treeRecheck = false;
            }
            if (!stale && _floraReading == 0 && _floraAt.IsValid && (player - _floraAt).Length < FloraRecheckMove) return;
            _floraAt = player;
            _treeRecheck = true;
            for (int i = _floraActive.Count - 1; i >= 0; i--)
            {
                Settlement s = _floraActive[i];
                if ((s.Centre - player).Length <= FloraOut(FloraIsNear(s.Id)) + FloraLeaveMargin) continue;
                if (s.Groups.Count == 0 && s.PieceNext < 0 && !s.Removing && !s.Unpacked && s.Unpack == null) FloraLeave(s, i);
            }
            float far = FloraOut(false) + 8f, near = FloraOut(true) + 8f;
            // the regions read as far as the native trees reach (their rows join only within the cells' own reach below)
            float scan = BattleSettings.FloraCellsTreesNative ? Math.Max(far, TreesOut() + 8f) : far;
            int x0 = (int)Math.Floor((player.x - scan) / FloraRegionSize), x1 = (int)Math.Floor((player.x + scan) / FloraRegionSize);
            int y0 = (int)Math.Floor((player.y - scan) / FloraRegionSize), y1 = (int)Math.Floor((player.y + scan) / FloraRegionSize);
            _floraReading = 0;
            for (int x = x0; x <= x1; x++)
            {
                for (int y = y0; y <= y1; y++)
                {
                    if (!_floraRegions.TryGetValue((x, y), out FloraRegionFile region)) continue;
                    if (region.Cells == null)
                    {
                        if (region.Reading == null) region.Reading = Task.Run(() => ReadFloraIndex(region));
                        if (!region.Reading.IsCompleted) { _floraReading++; continue; }
                        if (region.Reading.IsFaulted)
                        {
                            Log.Info($"flora cells: {region.Path} unreadable: {region.Reading.Exception?.GetBaseException().Message}");
                            region.Cells = new List<FloraCellRow>();
                        }
                        else region.Cells = region.Reading.Result;
                        region.Reading = null;
                    }
                    foreach (FloraCellRow row in region.Cells)
                    {
                        if (row.Active != null) continue;
                        float reach = FloraIsNear(row.Id) ? near : far;
                        if ((row.Centre - player).LengthSquared > reach * reach) continue;
                        FloraJoin(row);
                    }
                }
            }
        }

        private void FloraJoin(FloraCellRow row)
        {
            if (_settlements.ContainsKey(row.Id)) return;   // (a pilot world's manifest unit of that name)
            var pieces = FloraPieces(row, _floraSeason);
            if (pieces.Count == 0) return;
            var s = new Settlement
            {
                Id = row.Id,
                Kind = "tile",
                Live = new List<GameEntity>(),
                LiveRow = new List<int>(),
                LiveRows = new HashSet<int>(),
                Pieces = pieces,
                Centre = row.Centre,
                Shown = false,
                FloraRow = row,
                FloraSeason = _floraSeason,
                Delete = row.LastDelete,
            };
            row.Active = s;
            _settlements[row.Id] = s;
            _floraActive.Add(s);
            _idle = false;
        }

        private void FloraLeave(Settlement s, int activeIndex)
        {
            s.FloraRow.Active = null;
            s.FloraRow.BodySpots = null;
            s.FloraRow.LastDelete = s.Delete;
            _settlements.Remove(s.Id);
            _floraActive.RemoveAt(activeIndex);
        }

        /// <summary>A cell's pieces for its season, inflated into SceneObj on a worker (as StartUnpack does a pack's).</summary>
        private void StartFloraUnpack(Settlement s)
        {
            Task before = s.Delete ?? _cleanup ?? Task.CompletedTask;
            FloraCellRow row = s.FloraRow;
            string obj = _pieceObj, world = Mission.SceneName;
            int season = s.FloraSeason;
            bool bodies = _floraBodyKinds != null;
            s.Unpack = before.ContinueWith(_ =>
            {
                var spots = bodies ? new List<FloraBodySpot>() : null;
                using (var fs = new FileStream(row.Region.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    foreach ((int key, long offset, int length) in row.Blobs)
                    {
                        if (key >= 0 && key != season) continue;
                        var blob = new byte[length];
                        fs.Seek(row.Region.DataStart + offset, SeekOrigin.Begin);
                        int at = 0;
                        while (at < length)
                        {
                            int r = fs.Read(blob, at, length - at);
                            if (r <= 0) throw new EndOfStreamException(row.Region.Path);
                            at += r;
                        }
                        string dir = Path.Combine(obj, $"{world}__{row.Id}__{FloraKey(key)}");
                        Directory.CreateDirectory(dir);
                        string file = Path.Combine(dir, "scene.xscene");
                        using (var inflate = new DeflateStream(new MemoryStream(blob), CompressionMode.Decompress))
                        using (var o = new FileStream(file, FileMode.Create, FileAccess.Write))
                        {
                            if (spots == null) inflate.CopyTo(o);
                            else
                            {
                                var xml = new MemoryStream();
                                inflate.CopyTo(xml);
                                o.Write(xml.GetBuffer(), 0, (int)xml.Length);
                                ReadBodySpots(xml.GetBuffer(), (int)xml.Length, row, spots);
                            }
                        }
                    }
                }
                if (spots != null) row.BodySpots = spots.ToArray();
                s.Prepared = (new List<string[]>(), new Dictionary<string, int>(), new HashSet<int>());
            }, TaskScheduler.Default);
        }
    }
}
