using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// far_tree_bodies_near, half one (roadmap/WHOLE_MAP_STREAMING_1207.md): while our streamed world loads, the engine makes no
    /// static body for the map-wide flora trees. The whole map held 2.35 M static actors in each PhysX scene for them, 5.5 GB,
    /// 98 % of them over 4 km from the player (run 20261207_153054).
    /// The load's body function (canon 0x3E8FF0) asks "is this tree inside the scene's boundary" (canon 0x1C4230) once in its
    /// cook loop (the call at canon 0x3E926E) and once in its body loop (0x3E93D3), and skips the tree on a no. Both calls go to a
    /// stub of ours that answers no while <see cref="Armed"/>, and is the engine's own function otherwise. A no is a state the
    /// engine already has at load and at teardown (a tree outside the boundary, a variation with no body).
    /// Half two is below: the trunks near the player come from FloraBodies.
    /// </summary>
    internal static class FarTreeGate
    {
        private const int CookGate = 0x3E926E, BodyGate = 0x3E93D3, Inside = 0x1C4230;   // canon RVAs (this build: 0x3E99FE, 0x3E9B63, 0x1C4150)
        private const int ArmedAt = 0x40, CountAt = 0x44;

        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private static IntPtr _page;
        private static bool _tried;

        /// <summary>This world was loaded with the gate armed: its far trees have no bodies of the engine's, FloraBodies owes them.</summary>
        public static bool ThisWorld { get; private set; }
        internal static readonly bool WorldStateThisWorld = WorldStatics.Register("FarTreeGate.ThisWorld", WorldEnd, () => ThisWorld ? 1 : 0);

        public static bool Armed => _page != IntPtr.Zero && Marshal.ReadByte(_page + ArmedAt) != 0;
        /// <summary>The trees the stub has answered no for since it was armed (both loops count: about two a tree with a body).</summary>
        public static int Refused => _page == IntPtr.Zero ? 0 : Marshal.ReadInt32(_page + CountAt);

        private static void WorldEnd()
        {
            Disarm("the world ended");
            ThisWorld = false;
        }

        private static bool Install()
        {
            if (_tried) return _page != IntPtr.Zero;
            _tried = true;
            try
            {
                if (!EngineMap.All(out string why, CookGate, BodyGate, Inside)) { Log.Info("far tree bodies: off, " + why); return false; }
                IntPtr inside = EngineMap.At(Inside);
                IntPtr[] sites = { EngineMap.At(CookGate), EngineMap.At(BodyGate) };
                foreach (IntPtr site in sites)
                {
                    if (Marshal.ReadByte(site) != 0xE8 || site.ToInt64() + 5 + Marshal.ReadInt32(site + 1) != inside.ToInt64())
                    {
                        Log.Info($"far tree bodies: off, the code at Native+0x{site.ToInt64() - EngineMap.Image.ToInt64():X} is not the call it was read as");
                        return false;
                    }
                }
                IntPtr page = IntPtr.Zero;
                for (long k = 1; k < 1500 && page == IntPtr.Zero; k++)
                    page = VirtualAlloc(new IntPtr((EngineMap.Image.ToInt64() - k * 0x100000) & ~0xFFFFL), (UIntPtr)4096, 0x3000, 0x40);
                if (page == IntPtr.Zero) { Log.Info("far tree bodies: off, no page near the engine's image"); return false; }
                long toInside = inside.ToInt64() - (page.ToInt64() + 14);
                if (toInside != (int)toInside) { Log.Info("far tree bodies: off, the stub's page is out of a jump's reach"); return false; }
                var code = new List<byte>();
                code.AddRange(new byte[] { 0x80, 0x3D }); code.AddRange(BitConverter.GetBytes(ArmedAt - 7)); code.Add(0x00);   //  0: cmp byte ptr [armed], 0
                code.AddRange(new byte[] { 0x75, 0x05 });                                                                //  7: jne no
                code.Add(0xE9); code.AddRange(BitConverter.GetBytes((int)toInside));                                     //  9: jmp inside
                code.AddRange(new byte[] { 0xF0, 0xFF, 0x05 }); code.AddRange(BitConverter.GetBytes(CountAt - 21));      // 14: no: lock inc dword ptr [count]
                code.AddRange(new byte[] { 0x31, 0xC0, 0xC3 });                                                          // 21: xor eax, eax; ret
                Marshal.Copy(code.ToArray(), 0, page, code.Count);
                Marshal.WriteInt64(page + ArmedAt, 0);
                foreach (IntPtr site in sites)
                {
                    long rel = page.ToInt64() - (site.ToInt64() + 5);
                    if (rel != (int)rel) { Log.Info("far tree bodies: off, the stub's page is out of a call's reach"); return false; }
                }
                foreach (IntPtr site in sites)
                {
                    VirtualProtect(site + 1, (UIntPtr)4, 0x40, out uint old);
                    Marshal.WriteInt32(site + 1, (int)(page.ToInt64() - (site.ToInt64() + 5)));
                    VirtualProtect(site + 1, (UIntPtr)4, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);
                }
                _page = page;
                Log.Info($"far tree bodies: the load's two boundary tests go through our stub at {page.ToInt64():X} (far_tree_bodies_near)");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"far tree bodies: off ({e.GetType().Name}: {e.Message})");
                return false;
            }
        }

        /// <summary>Right before our world's scene loads (main thread, after the per-world statics are cleared). Only a world that
        /// can give the near trunks back is armed: flora_bodies on and its flora cells there.</summary>
        public static void Arm(string scene)
        {
            ThisWorld = false;
            if (!BattleSettings.FarTreeBodiesNear) return;
            string dir = Path.Combine(WorldData.Root, "StreamPacks", scene + "_flora");
            if (!BattleSettings.FloraBodies || !BattleSettings.FloraCells || !Directory.Exists(dir))
            {
                Log.Info($"far tree bodies: not for {scene} (flora_bodies {BattleSettings.FloraBodies}, flora_cells {BattleSettings.FloraCells}, {dir} {(Directory.Exists(dir) ? "there" : "missing")}): the engine makes every tree's body as usual");
                return;
            }
            if (!FloraStream.LoadGroupsHooked)
            {
                Log.Info($"far tree bodies: not for {scene} (the load's tree-groups call is not ours: no grass streaming, or its bytes moved): the engine makes every tree's body as usual");
                return;
            }
            if (!Install()) return;
            Marshal.WriteInt32(_page + CountAt, 0);
            Marshal.WriteByte(_page + ArmedAt, 1);
            ThisWorld = true;
            Log.Info($"far tree bodies: armed for {scene}: the load makes no body for the map-wide trees; FloraBodies gives the near ones theirs");
        }

        /// <summary>The world's scene has loaded (or the world ended): every other scene gets the engine's own answer again.</summary>
        public static void Disarm(string why)
        {
            if (!Armed) return;
            Marshal.WriteByte(_page + ArmedAt, 0);
            Log.Info($"far tree bodies: disarmed ({why}); {Refused} boundary tests answered no during the load");
        }
    }

    /// <summary>The far tier's trees as the load's body function was about to meet them, filed by 64 m square. Copied from the
    /// managers' +0x80 instance arrays right after the load's tree groups are appended (SeasonFlora.LoadGroups): the load's
    /// compaction (0x1B9560) frees those arrays afterwards, and by the mission's start a manager holds its instances only in its
    /// chunks (runs 20261207_190624 and 20261207_192604 read +0x80 and +0xA8 then: 120 managers, all empty). 27 bytes a tree and
    /// 4 for its place in the squares: about 100 MB for the whole map's 3.2 M, against the 5.5 GB of bodies it replaces.</summary>
    internal sealed class FarTreeIndex
    {
        public const float Cell = 64f;
        private const int ItemBytes = 0x28, ManagerItems = 0x80, ManagerKind = 0x50, ManagerChunked = 0x161, ManagerChunkedCount = 0x168;
        private const int FloraScene = 0x2168, SceneSeason = 0x342C, KindsGlobal = 0xD9E240;

        public float[] X, Y, Z, Scale;
        public ulong[] Rotation;
        public ushort[] Kind;
        public sbyte[] Variation;
        public string[] KindNames;
        public int[] Start, Tree;
        public float MinX, MinY;
        public int Nx, Ny, Season, Trees;
        public string Note;

        /// <summary>What the last armed load left for its mission's loader. Managed copies only; let go with the world.</summary>
        public static FarTreeIndex Captured;
        internal static readonly bool WorldStateCaptured = WorldStatics.Register("FarTreeIndex.Captured", () => Captured = null, () => Captured != null ? 1 : 0);

        public static int SeasonOf(IntPtr flora) => Marshal.ReadInt32(Marshal.ReadIntPtr(flora + FloraScene) + SceneSeason);

        /// <summary>From the load's tree-groups call, after the engine's own (the load thread; the arrays are at rest there).</summary>
        public static unsafe void Capture(IntPtr flora)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Captured = null;
            var ix = new FarTreeIndex { Season = SeasonOf(flora) };
            IntPtr list = flora + (ix.Season + 0x10C) * 0x20;
            long e0 = Marshal.ReadIntPtr(list).ToInt64(), e1 = Marshal.ReadIntPtr(list + 8).ToInt64();
            var managers = new List<IntPtr>();
            var counts = new List<int>();
            var seen = new HashSet<IntPtr>();
            long total = 0;
            int entries = 0, empty = 0;
            for (long at = e0; at < e1; at += 8)
            {
                IntPtr entry = Marshal.ReadIntPtr(new IntPtr(at));
                IntPtr manager = entry == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(entry);
                entries++;
                if (manager == IntPtr.Zero || !seen.Add(manager)) continue;
                int kind = Marshal.ReadInt32(manager + ManagerKind);
                IntPtr first = Marshal.ReadIntPtr(manager + ManagerItems);
                // (the body function's own count: 0x3E9932)
                int n = first == IntPtr.Zero ? 0 : Marshal.ReadByte(manager + ManagerChunked) != 0
                    ? Marshal.ReadInt32(manager + ManagerChunkedCount)
                    : (int)((Marshal.ReadIntPtr(manager + ManagerItems + 8).ToInt64() - first.ToInt64()) / ItemBytes);
                if (kind < 0 || kind > ushort.MaxValue || n <= 0) { empty++; continue; }
                managers.Add(manager);
                counts.Add(n);
                total += n;
            }
            if (total == 0 || total > 50000000) { Log.Info($"far tree bodies: FAULT -- nothing to capture: {total} trees in {managers.Count} managers of season {ix.Season} ({entries} entries, {empty} empty)"); return; }
            int trees = (int)total;
            ix.Trees = trees;
            ix.X = new float[trees]; ix.Y = new float[trees]; ix.Z = new float[trees]; ix.Scale = new float[trees];
            ix.Rotation = new ulong[trees];
            ix.Kind = new ushort[trees];
            ix.Variation = new sbyte[trees];
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            int t = 0;
            for (int m = 0; m < managers.Count; m++)
            {
                ushort kind = (ushort)Marshal.ReadInt32(managers[m] + ManagerKind);
                byte* rec = (byte*)Marshal.ReadIntPtr(managers[m] + ManagerItems);
                for (int i = 0, n = counts[m]; i < n; i++, rec += ItemBytes, t++)
                {
                    float x = ((float*)rec)[0], y = ((float*)rec)[1];
                    ix.X[t] = x; ix.Y[t] = y; ix.Z[t] = ((float*)rec)[2];
                    ix.Rotation[t] = *(ulong*)(rec + 0x10);
                    ix.Scale[t] = *(float*)(rec + 0x18);
                    ix.Variation[t] = *(sbyte*)(rec + 0x20);
                    ix.Kind[t] = kind;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (!(maxX - minX < 400000f) || !(maxY - minY < 400000f)) { Log.Info($"far tree bodies: FAULT -- tree positions out of range ({minX}..{maxX}, {minY}..{maxY}): not captured"); return; }
            ix.MinX = minX; ix.MinY = minY;
            ix.Nx = (int)((maxX - minX) / Cell) + 1;
            ix.Ny = (int)((maxY - minY) / Cell) + 1;
            var start = new int[ix.Nx * ix.Ny + 1];
            for (int i = 0; i < trees; i++) start[ix.Square(ix.X[i], ix.Y[i]) + 1]++;
            for (int c = 0; c < start.Length - 1; c++) start[c + 1] += start[c];
            var fill = new int[start.Length - 1];
            Array.Copy(start, fill, fill.Length);
            ix.Tree = new int[trees];
            for (int i = 0; i < trees; i++) ix.Tree[fill[ix.Square(ix.X[i], ix.Y[i])]++] = i;
            ix.Start = start;
            IntPtr kindTable = Marshal.ReadIntPtr(EngineMap.At(KindsGlobal));
            IntPtr kb = Marshal.ReadIntPtr(kindTable + 0xC8);
            long kn = (Marshal.ReadIntPtr(kindTable + 0xD0).ToInt64() - kb.ToInt64()) / 8;
            ix.KindNames = new string[kn];
            for (int i = 0; i < kn; i++)
            {
                IntPtr k = Marshal.ReadIntPtr(kb + i * 8);
                int len = Marshal.ReadInt32(k + 0x18);
                IntPtr name = Marshal.ReadIntPtr(k + 0x10);
                if (len > 0 && name != IntPtr.Zero) ix.KindNames[i] = Marshal.PtrToStringAnsi(name, len);
            }
            // (a record read as another layout would show here: a unit quaternion and a scale near 1)
            ulong q0 = ix.Rotation[0];
            float qw = Half((uint)(q0 & 0xFFFF)), qx = Half((uint)((q0 >> 16) & 0xFFFF)), qy = Half((uint)((q0 >> 32) & 0xFFFF)), qz = Half((uint)(q0 >> 48));
            ix.Note = $"{trees} trees in {managers.Count} managers of season {ix.Season} ({entries} entries, {empty} empty; first record: rotation length " +
                      $"{Math.Sqrt(qw * qw + qx * qx + qy * qy + qz * qz):F3}, scale {ix.Scale[0]:F2}, variation {ix.Variation[0]}), {ix.Nx}x{ix.Ny} squares of {Cell:F0} m from " +
                      $"({minX:F0},{minY:F0}), {(31L * trees + 4L * start.Length) / 1048576} MB, {clock.Elapsed.TotalMilliseconds:F0} ms";
            Captured = ix;
            Log.Info("far tree bodies: captured " + ix.Note);
        }

        public int Square(float x, float y)
        {
            int cx = (int)((x - MinX) / Cell), cy = (int)((y - MinY) / Cell);
            if (cx < 0) cx = 0; else if (cx >= Nx) cx = Nx - 1;
            if (cy < 0) cy = 0; else if (cy >= Ny) cy = Ny - 1;
            return cy * Nx + cx;
        }

        /// <summary>IEEE half to float, as the engine's 0x9B030 reads a record's rotation.</summary>
        public static float Half(uint h)
        {
            uint sign = (h >> 15) & 1, exp = (h >> 10) & 0x1F, man = h & 0x3FF;
            float v;
            if (exp == 0) v = man * (1f / 16777216f);                      // 2^-24: zero and the subnormals
            else if (exp == 31) v = man == 0 ? float.MaxValue : 0f;        // (never in a unit quaternion)
            else v = (1f + man * (1f / 1024f)) * (float)Math.Pow(2.0, (int)exp - 15);
            return sign != 0 ? -v : v;
        }

        /// <summary>The frame the engine's body loop gives an instance (canon 0x3E9350 on: the quaternion's scalar is the first
        /// half; rows f, -s, u of its matrix), with <paramref name="scale"/> for the record's own.</summary>
        public MatrixFrame BodyFrame(int tree, float scale)
        {
            ulong q = Rotation[tree];
            float w = Half((uint)(q & 0xFFFF)), x = Half((uint)((q >> 16) & 0xFFFF)), y = Half((uint)((q >> 32) & 0xFFFF)), z = Half((uint)(q >> 48));
            var a = new Vec3(1f - 2f * (y * y + z * z), 2f * (x * y + z * w), 2f * (x * z - y * w));
            var b = new Vec3(2f * (x * y - z * w), 1f - 2f * (x * x + z * z), 2f * (y * z + x * w));
            var c = new Vec3(2f * (x * z + y * w), 2f * (y * z - x * w), 1f - 2f * (x * x + y * y));
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.s = b;
            f.rotation.f = -a;
            f.rotation.u = c;
            f.rotation.Orthonormalize();
            f.rotation.ApplyScaleLocal(scale);
            f.origin = new Vec3(X[tree], Y[tree], Z[tree]);
            return f;
        }
    }

    /// <summary>far_tree_bodies_near, half two: the far tier's trunks within reach, as a third source of FloraBodies' spots.</summary>
    public partial class NativeSettlementLoader
    {
        private static readonly FloraBodySpot FarNoBody = new FloraBodySpot();
        private FarTreeIndex _farIndex;
        private static FarTreeIndex _farIndexNow;   // (the current loader's index, for the static SpotLive)
        private readonly Dictionary<int, FloraBodySpot> _farSpots = new Dictionary<int, FloraBodySpot>();
        private readonly Dictionary<int, PhysicsShape> _farShapes = new Dictionary<int, PhysicsShape>();
        private readonly List<int> _farDrop = new List<int>();
        private Vec2 _farPrunedAt = Vec2.Invalid;
        private DateTime _farCheck;
        private string _farSeason;
        private int _farMade;

        /// <summary>For tests and the log: live bodies that are far-tier trunks.</summary>
        internal int FarBodiesLive
        {
            get
            {
                int n = 0;
                foreach (FloraBodySpot s in _bodyLive) if (s.Far) n++;
                return n;
            }
        }

        /// <summary>On the loading screen, from FloraBodiesInit: the index the armed load captured.</summary>
        private void FarBodiesInit()
        {
            _farIndex = null;
            _farSpots.Clear();
            _farShapes.Clear();
            _farPrunedAt = Vec2.Invalid;
            _farMade = 0;
            if (!FarTreeGate.ThisWorld) return;
            if (_floraBodyKinds == null)
            {
                Log.Info("far tree bodies: FAULT -- the load made no bodies for the map-wide trees and flora_bodies has no kinds table: no trunk near the player has a body");
                return;
            }
            Gameplay.Alive.KindMeshes.Begin();
            _farIndex = FarTreeIndex.Captured;
            _farSeason = Gameplay.Alive.Felling.Season();
            _farCheck = DateTime.UtcNow.AddSeconds(5);
            Log.Info(_farIndex != null
                ? $"far tree bodies: {_farIndex.Trees} far trees filed; trunks within {BattleSettings.FarTreeBodiesRadiusM:F0} m of the player get a body, at most {BattleSettings.FarTreeBodiesBudget}"
                : "far tree bodies: FAULT -- the load captured no trees: no far trunk near the player has a body");
        }

        /// <summary>From BodyRefresh: the far tier's spots within reach join the nearest-first list.</summary>
        private void FarBodyNear(Vec2 player, float reach, float reach2)
        {
            if (!FarTreeGate.ThisWorld) return;
            if (FarTreeGate.Armed && (Gameplay.World.WorldLoadGate.DownSeen || Mission.CurrentTime > 180f)) FarTreeGate.Disarm("the loading screen is down");
            FarTreeIndex ix = _farIndex;
            if (ix == null || !Gameplay.Alive.KindMeshes.Ready) return;
            DateTime now = DateTime.UtcNow;
            if (now >= _farCheck)
            {
                _farCheck = now.AddSeconds(5);
                IntPtr scene = TerrainLod.ScenePointer(Mission.Scene);
                IntPtr flora = scene == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(scene + 0x710);
                // The season field alone is not a season change: snow outside winter (snow_any_season) holds it at 2 from the
                // director's commit to the next pre-tick, for as long as the weather rebuild is pending (21 s in run
                // 20261207_205415, which dropped 583 far trunks' bodies here). No manager is rebuilt then and every tree stands
                // where it stood, so the real season is asked (WorldWeather.RealSeason).
                int field = flora == IntPtr.Zero ? ix.Season : FarTreeIndex.SeasonOf(flora);
                int real = Gameplay.World.WorldWeather.WinterHeld && Gameplay.World.WorldWeather.HeldSeason >= 0 ? Gameplay.World.WorldWeather.HeldSeason : field;
                if (field != real && !_farHeldSaid)
                {
                    _farHeldSaid = true;
                    Log.Info($"far tree bodies: the season field reads {field} for a snow rebuild (real season {real}): the far trunks keep their bodies");
                }
                if (real != ix.Season)
                {
                    // The index is the load's season. A real switch (SeasonSwitch; parked) rebuilds the managers and another
                    // season's trees stand elsewhere: the far trunks let go of their bodies (SpotLive) and stay bodiless until the
                    // world is loaded again. Before seasons come back the season build's own tree-groups call needs the same capture.
                    _farIndex = null;
                    _farSpots.Clear();
                    Log.Info($"far tree bodies: FAULT -- the flora's season changed from {ix.Season} to {real}: the far trunks have no body until the next load");
                    return;
                }
            }
            // Spots without a body are dropped once the player has moved on (their trees are found again by the squares).
            if (!_farPrunedAt.IsValid || (player - _farPrunedAt).Length > reach)
            {
                _farPrunedAt = player;
                _farDrop.Clear();
                foreach (KeyValuePair<int, FloraBodySpot> kv in _farSpots) if (kv.Value.Live == null) _farDrop.Add(kv.Key);
                foreach (int k in _farDrop) _farSpots.Remove(k);
            }
            int cx0 = (int)((player.x - reach - ix.MinX) / FarTreeIndex.Cell), cx1 = (int)((player.x + reach - ix.MinX) / FarTreeIndex.Cell);
            int cy0 = (int)((player.y - reach - ix.MinY) / FarTreeIndex.Cell), cy1 = (int)((player.y + reach - ix.MinY) / FarTreeIndex.Cell);
            if (cx0 < 0) cx0 = 0;
            if (cy0 < 0) cy0 = 0;
            if (cx1 >= ix.Nx) cx1 = ix.Nx - 1;
            if (cy1 >= ix.Ny) cy1 = ix.Ny - 1;
            float[] xs = ix.X, ys = ix.Y;
            int[] start = ix.Start, tree = ix.Tree;
            int inReach = 0, withBody = 0;
            for (int cy = cy0; cy <= cy1; cy++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    int c = cy * ix.Nx + cx;
                    for (int k = start[c], end = start[c + 1]; k < end; k++)
                    {
                        int t = tree[k];
                        float dx = xs[t] - player.x, dy = ys[t] - player.y, d = dx * dx + dy * dy;
                        if (d > reach2) continue;
                        if (!_farSpots.TryGetValue(t, out FloraBodySpot spot)) _farSpots[t] = spot = FarSpot(ix, t);
                        inReach++;
                        if (spot.Body != null) { withBody++; _bodyNear.Add((d, spot)); }
                    }
                }
            }
            if (!_farSaid || (BodyLogOn && now >= _farSayNext))
            {
                _farSaid = true;
                _farSayNext = now.AddSeconds(30);
                FarSay(ix, player, reach, inReach, withBody);
            }
        }

        /// <summary>Once a world, and every 30 s under the test word bodylog: what the far tier holds by kind and whether each kind's
        /// first variations find a body, and how many far trees are in reach now.</summary>
        private void FarSay(FarTreeIndex ix, Vec2 player, float reach, int inReach, int withBody)
        {
            var count = new Dictionary<int, int>();
            for (int i = 0; i < ix.Trees; i++) { int k = ix.Kind[i] * 256 + (ix.Variation[i] & 255); count.TryGetValue(k, out int n); count[k] = n + 1; }
            var keys = new List<int>(count.Keys);
            keys.Sort((a, b) => count[b].CompareTo(count[a]));
            var sb = new System.Text.StringBuilder();
            var has = new HashSet<int>();
            long bodied = 0;
            for (int j = 0; j < keys.Count; j++)
            {
                int kind = keys[j] / 256, variation = (sbyte)(keys[j] & 255);
                string name = kind < ix.KindNames.Length ? ix.KindNames[kind] : null;
                string mesh = name == null ? null : Gameplay.Alive.KindMeshes.Mesh(name, _farSeason, variation);
                string body = mesh != null && _floraBodyKinds.TryGetValue(mesh, out (string Body, float Rock) kb) ? kb.Body : null;
                bool shape = body != null && _floraShapes.ContainsKey(body);
                if (shape) { bodied += count[keys[j]]; has.Add(keys[j]); }
                if (j < 14) sb.Append($" {name ?? "?" + kind}#{variation} x{count[keys[j]]} -> {mesh ?? "no mesh"} / {body ?? "no body"}{(body != null && !shape ? " (shape missing)" : "")};");
            }
            // (for the trunk test: where the far trees with a body stand thickest, by 3 x 3 squares)
            var per = new int[ix.Nx * ix.Ny];
            for (int i = 0; i < ix.Trees; i++) if (has.Contains(ix.Kind[i] * 256 + (ix.Variation[i] & 255))) per[ix.Square(ix.X[i], ix.Y[i])]++;
            int best = 0, bestAt = -1, near = 0, nearAt = -1;
            int pcx = (int)((player.x - ix.MinX) / FarTreeIndex.Cell), pcy = (int)((player.y - ix.MinY) / FarTreeIndex.Cell);
            for (int cy = 1; cy < ix.Ny - 1; cy++)
                for (int cx = 1; cx < ix.Nx - 1; cx++)
                {
                    int c = cy * ix.Nx + cx, n = per[c] + per[c - 1] + per[c + 1] + per[c - ix.Nx] + per[c + ix.Nx] + per[c - ix.Nx - 1] + per[c - ix.Nx + 1] + per[c + ix.Nx - 1] + per[c + ix.Nx + 1];
                    if (n > best) { best = n; bestAt = c; }
                    if (n > near && Math.Abs(cx - pcx) <= 94 && Math.Abs(cy - pcy) <= 94) { near = n; nearAt = c; }   // (within 6 km: the same season's land)
                }
            if (bestAt >= 0) Log.Info($"far tree bodies: thickest wood at {ix.MinX + (bestAt % ix.Nx + 0.5f) * FarTreeIndex.Cell:F0},{ix.MinY + (bestAt / ix.Nx + 0.5f) * FarTreeIndex.Cell:F0} ({best} far trees with a body within about 96 m)");
            if (nearAt >= 0) Log.Info($"far tree bodies: thickest wood near at {ix.MinX + (nearAt % ix.Nx + 0.5f) * FarTreeIndex.Cell:F0},{ix.MinY + (nearAt / ix.Nx + 0.5f) * FarTreeIndex.Cell:F0} ({near} far trees with a body within about 96 m; within 6 km of the player)");
            Log.Info($"far tree bodies: at ({player.x:F0},{player.y:F0}) {inReach} far trees within {reach:F0} m, {withBody} with a body; of {ix.Trees} filed, {bodied} resolve a body ({keys.Count} kind#variation pairs, season '{_farSeason}'):{sb}");
        }

        private bool _farSaid, _farHeldSaid;
        private DateTime _farSayNext;

        private FloraBodySpot FarSpot(FarTreeIndex ix, int t)
        {
            int kind = ix.Kind[t], variation = ix.Variation[t];
            int key = kind * 256 + (variation & 255);
            if (!_farShapes.TryGetValue(key, out PhysicsShape shape))
            {
                string name = kind < ix.KindNames.Length ? ix.KindNames[kind] : null;
                string mesh = name == null ? null : Gameplay.Alive.KindMeshes.Mesh(name, _farSeason, variation);
                if (mesh != null && _floraBodyKinds.TryGetValue(mesh, out (string Body, float Rock) k) && k.Body != null) _floraShapes.TryGetValue(k.Body, out shape);
                _farShapes[key] = shape;
            }
            if (shape == null) return FarNoBody;
            float scale = TreeBodyRules.Scale(ix.Scale[t]);
            MatrixFrame frame = ix.BodyFrame(t, scale);
            _farMade++;
            return new FloraBodySpot { Far = true, Index = ix, Tree = true, Body = shape, X = frame.origin.x, Y = frame.origin.y, Z = frame.origin.z, Scale = scale, Frame = frame };
        }
    }
}
