using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The siege layers' navmesh faces baked into the world's static navmesh (build_native_scene.py, sieges Q3,
    /// 2026-10-16): every town's and castle's ladder, wall-walk and breach faces sit at the end of the scene navmesh, one
    /// contiguous block per settlement, under ids BASE + 100 k + local (an "inside the castle" face keeps id % 10 == 1).
    /// Attaching them at siege start re-flooded the whole map's islands (11-13 s frames); baked, they are part of the
    /// scene-load islands and only their ability is switched.
    ///
    /// native_siege_nav_&lt;scene&gt;.tsv, one line per settlement: id, lo, hi, first face index, faces,
    /// authored=baked,... (the authored scripted id each baked id replaces).
    ///
    /// They load enabled. As a settlement comes within <see cref="DisableRadius"/>, its block goes into
    /// NavmeshImportPatch's table (each switch then walks from the block's first face, not the whole map) and its ids
    /// are switched off, <see cref="PerFrame"/> a frame. Sieges: <see cref="Map"/> and <see cref="SetEnabled"/>.
    /// </summary>
    public class BakedSiegeNav : MissionBehavior
    {
        public const float DisableRadius = 3500f;
        private const int PerFrame = 4;

        public sealed class Block
        {
            public string Id;
            public int Lo, Hi, Faces;
            public long First;
            public Vec2 Centre;
            public Dictionary<int, int> Map = new Dictionary<int, int>();   // authored scripted id -> baked id
            public bool Registered, FastPath;
            public int Next = -1;   // ids switched off so far (-1: not started)
            public bool Enabled = true;
        }

        private static readonly Dictionary<string, Block> Blocks = new Dictionary<string, Block>();
        private bool _loaded;
        private IDisposable _islands;   // NavIslandPatch while ids are being switched off: no whole-map re-flood per id

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The settlement's baked siege-layer ids (authored scripted id -> baked face id), or null.</summary>
        public static IReadOnlyDictionary<int, int> Map(string settlementId) =>
            Blocks.TryGetValue(settlementId, out Block b) ? b.Map : null;

        /// <summary>All of a settlement's baked siege-layer faces on or off at once (spread them over frames at a siege
        /// start by switching ids one by one through <see cref="Map"/> instead). Returns the faces switched.</summary>
        public static int SetEnabled(Mission mission, string settlementId, bool enabled)
        {
            if (!Blocks.TryGetValue(settlementId, out Block b)) return 0;
            Register(mission, b);
            int n = 0;
            foreach (int id in b.Map.Values) n += mission.Scene.SetAbilityOfFacesWithId(id, enabled);
            b.Enabled = enabled;
            b.Next = b.Map.Count;
            return n;
        }

        public static int Count => Blocks.Count;

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { Tick(); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Tick()
        {
            if (!_loaded) Load();
            Agent me = Mission.MainAgent;
            if (Blocks.Count == 0 || me == null) return;
            Vec2 at = me.Position.AsVec2;
            int budget = PerFrame;
            bool busy = false;
            foreach (Block b in Blocks.Values)
            {
                if (!b.Enabled || b.Next >= b.Map.Count) continue;
                if (b.Next < 0)
                {
                    if ((b.Centre - at).Length > DisableRadius) continue;
                    Register(Mission, b);
                    b.Next = 0;
                }
                var ids = b.Map.Values.ToList();
                // Each switch-off would otherwise re-flood the whole map's islands (0.5-2.4 s frames for ~30 s at start-up,
                // keys run 20261021_002713); these faces split no island (their ends are on the world island already).
                if (_islands == null) _islands = NavIslandPatch.QuietScope("baked siege faces off");
                busy = true;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (; b.Next < ids.Count && budget > 0; b.Next++, budget--)
                {
                    Mission.Scene.SetAbilityOfFacesWithId(ids[b.Next], false);
                }
                if (b.Next >= ids.Count)
                {
                    b.Enabled = false;
                    Log.Info($"baked siege navmesh: {b.Id}'s {ids.Count} ids ({b.Faces} faces) switched off " +
                             $"({(b.FastPath ? "block walk" : "WHOLE-MAP walk: block not found")}, last {clock.ElapsedMilliseconds} ms)");
                }
                if (budget == 0) break;
            }
            if (!busy && _islands != null)
            {
                _islands.Dispose();
                _islands = null;
            }
        }

        protected override void OnEndMission()
        {
            _islands?.Dispose();
            _islands = null;
        }

        private static void Register(Mission mission, Block b)
        {
            if (b.Registered) return;
            b.Registered = true;
            b.FastPath = NavmeshImportPatch.RegisterBaked(mission.Scene, b.Lo, b.Hi, b.First);
        }

        private void Load()
        {
            _loaded = true;
            Blocks.Clear();
            string path = Path.Combine(WorldData.Root, $"native_siege_nav_{Mission.SceneName}.tsv");
            if (!File.Exists(path)) return;
            var centres = new Dictionary<string, Vec2>();
            string sett = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
            var inv = CultureInfo.InvariantCulture;
            if (File.Exists(sett))
            {
                foreach (string line in File.ReadAllLines(sett))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 4) centres[f[0]] = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv));
                }
            }
            foreach (string line in File.ReadAllLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6 || !centres.TryGetValue(f[0], out Vec2 c)) continue;
                var b = new Block { Id = f[0], Lo = int.Parse(f[1]), Hi = int.Parse(f[2]), First = long.Parse(f[3]), Faces = int.Parse(f[4]), Centre = c };
                foreach (string pair in f[5].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] p = pair.Split('=');
                    if (p.Length == 2) b.Map[int.Parse(p[0])] = int.Parse(p[1]);
                }
                if (b.Map.Count > 0) Blocks[b.Id] = b;
            }
            Log.Info($"baked siege navmesh: {Blocks.Count} settlements, {Blocks.Values.Sum(b => b.Faces)} faces in {Blocks.Values.Sum(b => b.Map.Count)} ids; " +
                     $"switched off within {DisableRadius:F0} m, {PerFrame} ids a frame");
        }
    }
}
