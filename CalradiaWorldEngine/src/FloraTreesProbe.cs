using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// R-137 Route A, the frame probe (flora_trees_probe=N, 0 = off; a test, not a feature). Route A wants the cells' trees in
    /// managers keyed by area (R2): within 5 km of the player 1,700-3,600 managers (vc11, 512 m blocks), where today about 113
    /// (one a season and kind). What one manager costs the render gather each frame is not known; this measures it before any
    /// Route A work. With the switch on, the first frameab arm that asks makes N of our own placed managers of
    /// flora_trees_probe_kind (native spruce by default) and lays flora_trees_probe_trees trees (720,000: vc11's worst 5 km
    /// disc) on a jittered grid inside flora_trees_probe_radius (5,000 m) round the player, in flora_trees_probe_block (512 m)
    /// blocks (TreeProbeLayout). Three arms, set by frameab's groups (FrameBudgetAb, "tree probe ..."), each absolute:
    /// - 0: every probe manager empty and fenced (+0x160 = 0: the gather skips it), as if not there;
    /// - 1 "few": all the trees in the first probe manager, the rest empty and fenced;
    /// - 2 "many": the trees over all N managers by block.
    /// Arm 2 minus arm 1 is the cost of N - 1 more drawn managers for the same trees. Each switch rewrites the probe managers
    /// (about 0.27 us a tree, ~190 ms once) inside frameab's 3 s settle. The trees are kept packed (TreeItemStore: R3's store,
    /// 40 B a tree). Logged: "flora trees probe: ...". Memory while on: ~29 MB managed plus the engine's copy and its chunks.
    /// The probe managers stay on the season's list for the rest of the mission (empty and fenced after frameab).
    /// </summary>
    public partial class NativeSettlementLoader
    {
        /// <summary>Set by FrameBudgetAb's probe groups: 0 none, 1 few, 2 many (see the class notes).</summary>
        internal static int TreeProbeArm;
        /// <summary>Set by FrameBudgetAb's reach group after it changes flora_trees_out_m: the regions are scanned and the trees
        /// rechecked on the next tick although the player stands still.</summary>
        internal static bool TreeReachRescan;

        private readonly List<IntPtr> _probeManagers = new List<IntPtr>();
        private readonly TreeItemStore<int, int> _probeItems = new TreeItemStore<int, int>();
        private int _probeApplied = -1, _probeSeason = -1;
        private Vec2 _probeCentre = Vec2.Invalid;
        private bool _probeFailed;

        /// <summary>From FloraTreesTick once the engine's side is ready: the asked arm put in, when it differs from the one in.</summary>
        private void TreeProbeTick(IntPtr flora, IntPtr scene, int season, Vec2 player)
        {
            int n = BattleSettings.FloraTreesProbe;
            if (n <= 0 || _probeFailed) return;
            int arm = TreeProbeArm;
            if (_probeManagers.Count > 0 && season != _probeSeason) { _probeFailed = true; Log.Info("flora trees probe: the season changed; stopped"); return; }
            // a compacted probe manager (an engine regenerate) is put back with the next arm
            foreach (IntPtr m in _probeManagers) if (Marshal.ReadByte(m + ManagerChunkedFlag) != 0) { _probeApplied = -1; break; }
            bool moved = arm != 0 && _probeCentre.IsValid && (player - _probeCentre).Length > 1000f;
            if (arm == _probeApplied && !moved) return;
            if (arm == 0 && _probeManagers.Count == 0) { _probeApplied = 0; return; }
            try
            {
                var w = Stopwatch.StartNew();
                if (_probeManagers.Count == 0 && !TreeProbeMake(flora, scene, season, n)) return;   // (the gather was running: next tick)
                double makeMs = w.Elapsed.TotalMilliseconds;
                if (arm != 0 && (!_probeCentre.IsValid || moved)) TreeProbeLay(player, n);
                double layMs = w.Elapsed.TotalMilliseconds - makeMs;
                if (!TreeProbeWrite(flora, arm)) return;
                _probeApplied = arm;
                Log.Info($"flora trees probe: arm {(arm == 0 ? "none" : arm == 1 ? "few" : "many")} in: {(arm == 0 ? 0 : _probeItems.Count(0) + CountRest())} trees in " +
                         $"{(arm == 0 ? 0 : arm == 1 ? 1 : _probeManagers.Count)} of {_probeManagers.Count} probe managers round ({_probeCentre.x:F0},{_probeCentre.y:F0}); " +
                         $"made {makeMs:F0} ms, laid {layMs:F0} ms, written {w.Elapsed.TotalMilliseconds - makeMs - layMs:F0} ms; packed {_probeItems.Bytes / 1048576.0:F1} MB");
            }
            catch (Exception e)
            {
                _probeFailed = true;
                Log.Info($"flora trees probe: stopped ({e.GetType().Name}: {e.Message})");
            }
        }

        private int CountRest()
        {
            int c = 0;
            for (int i = 1; i < _probeManagers.Count; i++) c += _probeItems.Count(i);
            return c;
        }

        /// <summary>N managers of the probe kind on the season's list, as TreeMakeOwn makes ours; false: the gather was running.</summary>
        private bool TreeProbeMake(IntPtr flora, IntPtr scene, int season, int n)
        {
            string kn = BattleSettings.FloraTreesProbeKind;
            if (!_treeKind.TryGetValue(kn, out int kind)) throw new InvalidOperationException($"no flora kind {kn}");
            IntPtr kl = Marshal.ReadIntPtr(EngineMap.At(TreeKindsGlobal)), kb = Marshal.ReadIntPtr(kl + 0xC8);
            byte flag = Marshal.ReadByte(scene + SceneFlagOffset);
            int vb = flag != 0 ? 0x28 : 0x08;
            IntPtr kp = Marshal.ReadIntPtr(kb + kind * 8);
            IntPtr so = kp == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(kp + 0x70 + season * 8);
            if (so == IntPtr.Zero || Marshal.ReadIntPtr(so + vb + 8) == Marshal.ReadIntPtr(so + vb)) throw new InvalidOperationException($"{kn} has no meshes in season {season}");
            if (!GatherIdle(flora)) return false;
            IntPtr heap = Marshal.ReadIntPtr(EngineMap.At(TreeHeapGlobal));
            IntPtr list = flora + (season + 0x10C) * 0x20;
            IntPtr cell = Marshal.AllocHGlobal(8);
            IntPtr mutex = flora + FloraMutex;
            _treeLock(mutex);
            try
            {
                for (int i = 0; i < n; i++)
                {
                    IntPtr entry = _treeEntry(_treeObjAlloc(heap, EntrySize, 8, 3), -1, _treeNoName);
                    IntPtr manager = _treeManagerCtor(_treeObjAlloc(heap, ManagerSize, 8, 3), flora);
                    if (entry == IntPtr.Zero || manager == IntPtr.Zero) throw new OutOfMemoryException("a probe flora entry or manager");
                    Marshal.WriteInt32(manager + ManagerKind, kind);
                    Marshal.WriteByte(manager + ManagerDrawnFence, 0);   // (empty and skipped until an arm fills it)
                    Marshal.WriteIntPtr(entry, manager);
                    Marshal.WriteIntPtr(entry + 8, IntPtr.Zero);
                    Marshal.WriteIntPtr(cell, entry);
                    _treePush(list, cell);
                    _probeManagers.Add(manager);
                }
            }
            finally
            {
                _treeUnlock(mutex);
                Marshal.FreeHGlobal(cell);
            }
            _probeSeason = season;
            if (GatherIdle(flora)) _treeSetup(flora);   // (the new managers' set-up, as TreeManagers does for bare ones)
            long entries = (Marshal.ReadIntPtr(list + 8).ToInt64() - Marshal.ReadIntPtr(list).ToInt64()) / 8;
            Log.Info($"flora trees probe: {n} managers of {kn} made in season {season}; the season's list {entries} entries");
            return true;
        }

        /// <summary>The probe's trees round the player: TreeProbeLayout's points, each with its block's manager, a yaw from 64
        /// (their quaternions made once through the engine's own maths), a scale 0.8-1.2 and the ground's height.</summary>
        private void TreeProbeLay(Vec2 player, int n)
        {
            _probeItems.Clear();
            _probeCentre = player;
            var pts = TreeProbeLayout.Points(player.x, player.y, BattleSettings.FloraTreesProbeRadius, BattleSettings.FloraTreesProbeTrees, 137);
            int[] mi = TreeProbeLayout.Managers(pts, BattleSettings.FloraTreesProbeBlock, n);
            int created = Marshal.ReadInt32(EngineMap.At(TreeCreatedGlobal));
            var yaws = new byte[64][];
            for (int k = 0; k < 64; k++)
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp((float)(k * Math.PI * 2 / 64));
                yaws[k] = TreeItem(f, created, 0);
            }
            var rnd = new Random(137);
            var item = new byte[ItemBytes];
            for (int i = 0; i < pts.Count; i++)
            {
                Buffer.BlockCopy(yaws[rnd.Next(64)], 0, item, 0, ItemBytes);
                float z = Mission.Scene.GetTerrainHeight(new Vec2(pts[i].X, pts[i].Y));
                Buffer.BlockCopy(BitConverter.GetBytes(pts[i].X), 0, item, 0, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(pts[i].Y), 0, item, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(z), 0, item, 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(0.8f + 0.4f * (float)rnd.NextDouble()), 0, item, 24, 4);
                _probeItems.Add(mi[i], 0, item);
            }
            for (int i = 0; i < n; i++) _probeItems.Trim(i, 0);
        }

        /// <summary>The arm into the probe managers (fenced, the gather waited out, under the chunk mutex, as TreeRewrite): arm 1
        /// writes every tree into the first manager. False: the gather was running.</summary>
        private bool TreeProbeWrite(IntPtr flora, int arm)
        {
            foreach (IntPtr m in _probeManagers) Marshal.WriteByte(m + ManagerDrawnFence, 0);
            System.Threading.Thread.MemoryBarrier();
            if (!GatherIdle(flora)) return false;
            var segs = new List<(byte[] Bytes, int Count)>();
            IntPtr mutex = flora + FloraMutex;
            _treeLock(mutex);
            var filled = new bool[_probeManagers.Count];
            try
            {
                for (int i = 0; i < _probeManagers.Count; i++)
                {
                    IntPtr m = _probeManagers[i];
                    segs.Clear();
                    if (arm == 2) _probeItems.Segments(i, segs);
                    else if (arm == 1 && i == 0)
                    {
                        var one = new List<(byte[], int)>();
                        for (int j = 0; j < _probeManagers.Count; j++) { _probeItems.Segments(j, one); segs.AddRange(one); }
                    }
                    WriteSegments(m, segs);
                    _treeReset(m);
                    Marshal.WriteByte(m + ManagerChunkedFlag, 0);
                    foreach (var s in segs) if (s.Count > 0) { filled[i] = true; break; }
                }
            }
            finally
            {
                for (int i = 0; i < _probeManagers.Count; i++) Marshal.WriteByte(_probeManagers[i] + ManagerDrawnFence, filled[i] ? (byte)1 : (byte)0);
                _treeUnlock(mutex);
            }
            return true;
        }

        /// <summary>WriteItems for packed segments: one copy a segment, not one an item.</summary>
        private void WriteSegments(IntPtr m, List<(byte[] Bytes, int Count)> segs)
        {
            long count = 0;
            foreach (var s in segs) count += s.Count;
            IntPtr begin = Marshal.ReadIntPtr(m + ManagerItems), cap = Marshal.ReadIntPtr(m + ManagerItems + 16);
            long capItems = begin == IntPtr.Zero ? 0 : (cap.ToInt64() - begin.ToInt64()) / ItemBytes;
            if (count > capItems || begin == IntPtr.Zero)
            {
                long grown = Math.Max(16, Math.Max(count, capItems * 2));
                IntPtr fresh = _treeAlloc(Marshal.ReadIntPtr(EngineMap.At(TreeHeapGlobal)), grown * ItemBytes, Marshal.ReadByte(m + ManagerAllocFlag));
                if (fresh == IntPtr.Zero) throw new OutOfMemoryException("the probe manager's instances");
                if (begin != IntPtr.Zero) _treeFree(begin);
                begin = fresh;
                Marshal.WriteIntPtr(m + ManagerItems, begin);
                Marshal.WriteIntPtr(m + ManagerItems + 16, new IntPtr(begin.ToInt64() + grown * ItemBytes));
            }
            long at = begin.ToInt64();
            foreach (var s in segs) { Marshal.Copy(s.Bytes, 0, new IntPtr(at), s.Count * ItemBytes); at += (long)s.Count * ItemBytes; }
            Marshal.WriteIntPtr(m + ManagerItems + 8, new IntPtr(at));
        }
    }
}
