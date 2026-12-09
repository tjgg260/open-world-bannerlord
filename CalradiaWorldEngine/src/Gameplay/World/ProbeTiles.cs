using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// light_tiles: the probes baked in play round the camera (LIGHTING_OWN_BAKER.md step 3), on top of PrtWindow's native grid.
    /// - A tile is 64 m, 32 x 32 of the grid's 2 m cells. Probes stand on every second cell in x, y and z, so the 8 cells the shader
    ///   reads for any pixel hold at least one, in 4 layers from the ground up (4 x 4 x 5 m), lifted out of the ground as native's are.
    /// - Geometry for one bake: the terrain (sampled on the main thread, the only engine call), the coarsest-LOD proxies placed within
    ///   the margin (prt_proxies_scene.bin, tools/baker/proxy_stage.py), objects registered in play, and trees at random spots at the
    ///   world's own density (native_flora_stream_scene.txt, tree_km2), let through by the canopy chance fitted at bandit_forest_sv.
    ///   Real positions of layer trees are only in the engine's flora managers, so a tree's shade is right on average, not tree by tree.
    /// - A tile with nothing near it and gentle ground stays empty: its cells read colour slot 0, the open-sky probe.
    /// - One bake runs at a time on a below-normal worker. A finished tile marks the store dirty; PrtWindow swaps when it next can.
    /// - An object registered without a proxy adds no shade and is logged once, by name, for the builder's table (boxes failed the
    ///   calibration, so none stands in).
    /// - Things placed in play (<see cref="Place"/>): their tiles bake again and stay as they were until the new bake lands, and native's
    ///   probes give way inside the object's radius, because they don't know it's there (<see cref="Holes"/>).
    /// - light_native_probes: native's own probes for the other settlements, read as tiles from prt_native_scene.bin
    ///   (tools/world/prt_native_store.py). They come first in the buffers, so they win their cells, and a tile may hold both.
    /// - Memory: the worker's triangles, tracer and probe buffers are kept from bake to bake (<see cref="Space"/>), proxies over 2000
    ///   triangles are clustered at load (light_proxy_cluster_cm), and a bake holds at most light_tile_triangles. Fresh arrays for
    ///   every bake put up to 1.2 GB a bake on the large-object heap in dense towns, and saves paid for it in 2-3 s collections.
    /// </summary>
    internal static class ProbeTiles
    {
        private const float Tile = 64f, Margin = 128f, NearStep = 8f, FarStep = 128f, FarReach = 2400f, Lift = 0.3f, MaxSlope = 0.25f;
        private const int CellsPerTile = 32, Layers = 4, LatticeStep = 2, Rays = 6, Suns = 8, MaxTiles = 256, ProbeValues = 99;
        private const int MaxProbes = (CellsPerTile / LatticeStep) * (CellsPerTile / LatticeStep) * Layers;
        private const float RadiusCells = 224f;   // the tiles asked for: within this many metres of the camera

        internal sealed class Tile_
        {
            public int X, Y, Probes;
            public int[] Cells;       // (cx, cy, cz) a probe, in the grid's cells
            public float[] Data;      // 99 floats a probe: position, w, T x albedo, static 0 (PrtWindow's probe layout)
            public int Slot;          // its first colour slot in the buffer being built
            public int Used;
            public int Version;       // the count of changes its bake saw
            public bool Stale;        // something changed since: bake again, shown until then
            public bool Native;       // read from the native store
        }

        private sealed class Job
        {
            public int X, Y, Generation, Version;
            public float[] Near, Far;
            public int NearN, FarN;
            public float NearX, NearY, FarX, FarY;
            public float MinX, MinY, MinZ, SpX, SpY, SpZ;
            public float Pass, Albedo;
            public int Budget;
            public List<Registered> Objects;
        }

        /// <summary>A bake's triangles, 9 floats each.</summary>
        private sealed class Soup
        {
            public float[] V = new float[1 << 18];
            public int Count;
            public void Room(int more) { if (Count + more > V.Length) Array.Resize(ref V, Math.Max(Count + more, V.Length + V.Length / 2)); }
        }

        /// <summary>The worker's buffers, kept from one bake to the next while the world lasts.</summary>
        private sealed class Space
        {
            public readonly Soup Soup = new Soup();
            public readonly ProbeBvh Bvh = new ProbeBvh();
            public readonly int[] Stack = new int[ProbeBake.StackSize];
            public readonly float[] Result = new float[ProbeBake.Output];
            public readonly int[] Cells = new int[MaxProbes * 3];
            public readonly float[] Data = new float[MaxProbes * ProbeValues];
        }

        private sealed class Registered { public int Id, Mesh; public string Name; public float[] Frame; public float Radius; }

        private static readonly Dictionary<long, Tile_> Store = new Dictionary<long, Tile_>();
        private static readonly HashSet<long> Empty = new HashSet<long>();
        private static readonly List<Registered> Objects = new List<Registered>();
        private static readonly HashSet<string> Unknown = new HashSet<string>();
        private static readonly Dictionary<GameEntity, int> Placed = new Dictionary<GameEntity, int>();
        private static readonly Dictionary<long, int> ChangedAt = new Dictionary<long, int>();
        // Too small to move probes 4 m apart (proxy_stage's MIN_SIZE). A bake reaches 128 m, but a change's effect that far off is small.
        private const float MinObject = 1.5f, ChangeReach = 32f, HoleMargin = 2f;
        private static int _changes, _objectsTold;
        private static bool _unresolved;
        // light_native_probes. The window reaches 256 m + the 96 m the camera drifts before it steps, plus half a tile.
        private const float NativeReach = 384f, NativeKeep = 448f;
        private const int NativePerRead = 8, MaxColourSlots = 524287;   // the cell format's 19 bits
        private static readonly Dictionary<long, Tile_> Natives = new Dictionary<long, Tile_>();
        private static NativeStore _native;
        private static Thread _nativeReader;
        private static List<KeyValuePair<long, Tile_>> _nativeRead;
        private static double _nativeReadMs;
        private static int _nativeReads, _nativeProbes;
        private static bool _capTold;
        private static Proxies _proxies;
        private static int[] _treeKm2;
        private static int _treeW, _treeH;
        private static float _treeNode, _treeOx, _treeOy;
        private static Thread _worker;
        private static Space _space;   // the worker takes it for a bake and puts it back
        private static Thread _reader;
        private static Tile_ _finished;
        private static long _finishedKey;
        private static string _workerError;
        private static bool _failed, _dirty;
        private static int _generation, _clock, _nextId;
        private static double _bakeMs, _sampleMs;
        private static int _bakes;
        // The camera's smoothed ground speed, for light_tile_lead.
        private const float LeadMax = 120f, MoveMin = 2f, JumpSpeed = 40f;
        private const int EmptyPerPoll = 4;
        private static readonly Stopwatch Moved = new Stopwatch(), Told = new Stopwatch();
        private static float _lastX, _lastY, _vx, _vy;

        public static bool Dirty => _dirty;
        /// <summary>x, y, radius of each object placed in play, as of the last <see cref="Snapshot"/>: native's probes don't count there.</summary>
        public static float[] Holes { get; private set; } = new float[0];
        /// <summary>A bake is waiting: the next starts this frame, not at the next 2 Hz poll.</summary>
        public static bool Finished => _finished != null;
        public static void ClearDirty() { _dirty = false; }
        public static bool Failed => _failed;

        /// <summary>Tests (the pair harness's "pairtiles"): the tiles within the baker's reach of (x, y) still to bake (or stale), and
        /// whether anything is still on its way to the window (the proxies' read, a bake, a finished bake not yet taken, native's
        /// tiles being read). Main thread: the store is the main thread's.</summary>
        public static int Unbaked(float x, float y, out bool busy, out string census)
        {
            busy = _proxies == null || _worker != null || _finished != null || _dirty || _nativeReader != null || _nativeRead != null;
            int left = 0, held = 0, empty = 0;
            int cx = (int)Math.Floor(x / Tile), cy = (int)Math.Floor(y / Tile), reach = (int)Math.Ceiling(RadiusCells / Tile);
            for (int ty = cy - reach; ty <= cy + reach; ty++)
                for (int tx = cx - reach; tx <= cx + reach; tx++)
                {
                    float dx = (tx + 0.5f) * Tile - x, dy = (ty + 0.5f) * Tile - y;
                    if (dx * dx + dy * dy > RadiusCells * RadiusCells) continue;
                    long k = Key(tx, ty);
                    if (Store.TryGetValue(k, out Tile_ t)) { if (t.Stale) left++; else held++; }
                    else if (Empty.Contains(k)) empty++;
                    else left++;
                }
            census = $"{held} baked, {empty} empty, {left} to bake within {RadiusCells:F0} m; {Store.Count} held, {Natives.Count} native, {_bakes} bakes";
            return left;
        }

        /// <summary>The tiles, for the colours and cells. Each gets its colour slot from first on; returns the slots used.</summary>
        public static List<Tile_> Snapshot(int firstSlot, out int slots)
        {
            // Native's first: the first to write a cell keeps it.
            var list = new List<Tile_>(Natives.Count + Store.Count);
            list.AddRange(Natives.Values);
            list.AddRange(Store.Values);
            long total = 0;
            foreach (Tile_ t in list) total += t.Probes;
            if (firstSlot + total > MaxColourSlots) list = Fitting(firstSlot, total);
            slots = 0;
            foreach (Tile_ t in list) { t.Slot = firstSlot + slots; slots += t.Probes; }
            var holes = new List<float>(Objects.Count * 3);
            foreach (Registered o in Objects)
                if (o.Mesh >= 0 && BakedRound(o)) { holes.Add(o.Frame[0]); holes.Add(o.Frame[1]); holes.Add(o.Radius + HoleMargin); }
            Holes = holes.ToArray();
            return list;
        }

        /// <summary>The bake that knows this object is in for all its tiles. Before that native's probes stay: a hole with nothing under it reads open sky.</summary>
        private static bool BakedRound(Registered o)
        {
            float r = o.Radius + HoleMargin;
            for (int ty = (int)Math.Floor((o.Frame[1] - r) / Tile); ty <= (int)Math.Floor((o.Frame[1] + r) / Tile); ty++)
                for (int tx = (int)Math.Floor((o.Frame[0] - r) / Tile); tx <= (int)Math.Floor((o.Frame[0] + r) / Tile); tx++)
                    if (!Store.TryGetValue(Key(tx, ty), out Tile_ t) || t.Stale) return false;
            return true;
        }

        /// <summary>More probes than the format can name: native's and then the baked tiles, each nearest the camera first.</summary>
        private static List<Tile_> Fitting(int firstSlot, long total)
        {
            if (!_capTold) { _capTold = true; Log.Info($"probe tiles: {firstSlot + total:N0} probes held, the format names {MaxColourSlots:N0}; the farthest tiles wait"); }
            var list = new List<Tile_>(Natives.Count + Store.Count);
            long room = MaxColourSlots - firstSlot;
            foreach (var group in new[] { Natives.Values, Store.Values })
            {
                var near = new List<Tile_>(group);
                near.Sort((a, b) => Far(a).CompareTo(Far(b)));
                foreach (Tile_ t in near)
                    if (t.Probes <= room) { list.Add(t); room -= t.Probes; }
            }
            return list;
        }

        private static float Far(Tile_ t)
        {
            float dx = (t.X + 0.5f) * Tile - _lastX, dy = (t.Y + 0.5f) * Tile - _lastY;
            return dx * dx + dy * dy;
        }

        public static void Reset()
        {
            _generation++;
            Natives.Clear(); _native = null; _nativeReader = null; _nativeRead = null; _nativeReadMs = 0; _nativeReads = _nativeProbes = 0; _capTold = false;
            Store.Clear(); Empty.Clear(); Objects.Clear(); Unknown.Clear(); Placed.Clear(); ChangedAt.Clear();
            Holes = new float[0]; _changes = _objectsTold = 0; _unresolved = false;
            _proxies = null; _treeKm2 = null; _worker = null; _space = null; _reader = null; _finished = null; _workerError = null;
            _failed = _dirty = false; _clock = 0; _bakeMs = _sampleMs = 0; _bakes = 0;
            _vx = _vy = 0f; Moved.Reset(); Told.Reset();
        }

        /// <summary>A prop just placed in play, by the name it was instantiated from. Callers don't need the switch: off, this does nothing.</summary>
        public static void Place(GameEntity e, string name)
        {
            if (e == null || !BattleSettings.LightTiles) return;
            MatrixFrame f = e.GetGlobalFrame();
            int id = Add(name, new[] { f.origin.x, f.origin.y, f.origin.z, f.rotation.s.x, f.rotation.s.y, f.rotation.s.z,
                                       f.rotation.f.x, f.rotation.f.y, f.rotation.f.z, f.rotation.u.x, f.rotation.u.y, f.rotation.u.z });
            if (id >= 0) Placed[e] = id;
        }

        /// <summary>A prop from <see cref="Place"/> about to go.</summary>
        public static void Unplace(GameEntity e)
        {
            if (e == null || !Placed.TryGetValue(e, out int id)) return;
            Placed.Remove(e);
            Remove(id);
        }

        /// <summary>A prop placed or changed in play: its proxy joins the bakes, and its tiles bake again. frame: origin, side, forward,
        /// up. Returns a handle for <see cref="Remove"/>, or -1 with no proxy or too small to matter. Before the table is read it waits.</summary>
        public static int Add(string mesh, float[] frame)
        {
            var r = new Registered { Id = ++_nextId, Mesh = -1, Name = mesh, Frame = (float[])frame.Clone() };
            if (_proxies == null) { Objects.Add(r); _unresolved = true; return r.Id; }
            if (!Resolve(r)) return -1;
            Objects.Add(r);
            Invalidate(frame[0], frame[1], r.Radius);
            return r.Id;
        }

        private static bool Resolve(Registered r)
        {
            if (!_proxies.Names.TryGetValue(r.Name, out int m))
            {
                if (Unknown.Add(r.Name)) Log.Info($"probe tiles: no proxy for '{r.Name}': it adds no shade; the builder's table needs it");
                return false;
            }
            float[] f = r.Frame;
            float scale = (float)Math.Sqrt(Math.Max(f[3] * f[3] + f[4] * f[4] + f[5] * f[5], Math.Max(f[6] * f[6] + f[7] * f[7] + f[8] * f[8], f[9] * f[9] + f[10] * f[10] + f[11] * f[11])));
            r.Mesh = m;
            r.Radius = _proxies.Radius[m] * scale;
            return r.Radius >= MinObject;
        }

        /// <summary>What was placed while the table was still loading.</summary>
        private static void ResolveWaiting()
        {
            _unresolved = false;
            for (int i = Objects.Count - 1; i >= 0; i--)
            {
                Registered r = Objects[i];
                if (r.Mesh >= 0) continue;
                if (Resolve(r)) Invalidate(r.Frame[0], r.Frame[1], r.Radius);
                else Objects.RemoveAt(i);
            }
        }

        public static void Remove(int id)
        {
            int i = Objects.FindIndex(o => o.Id == id);
            if (i < 0) return;
            Registered r = Objects[i];
            Objects.RemoveAt(i);
            if (r.Mesh >= 0) Invalidate(r.Frame[0], r.Frame[1], r.Radius);
        }

        /// <summary>The tiles a change at (x, y) within radius reaches bake again, and are shown as they are until then.</summary>
        public static void Invalidate(float x, float y, float radius)
        {
            float r = radius + ChangeReach;
            _changes++;
            for (int ty = (int)Math.Floor((y - r) / Tile); ty <= (int)Math.Floor((y + r) / Tile); ty++)
                for (int tx = (int)Math.Floor((x - r) / Tile); tx <= (int)Math.Floor((x + r) / Tile); tx++)
                {
                    long k = Key(tx, ty);
                    ChangedAt[k] = _changes;
                    Empty.Remove(k);
                    if (Store.TryGetValue(k, out Tile_ t)) t.Stale = true;
                }
            _dirty = true;   // the holes
        }

        /// <summary>The director's 2 Hz, while the window is on. Grid: the file's origin and spacing.</summary>
        public static void Poll(Scene scene, float minX, float minY, float minZ, float spX, float spY, float spZ)
        {
            if (_failed) return;
            _clock++;
            if (_proxies == null) { Load(scene); return; }
            if (_workerError != null) { Fail(_workerError); return; }
            if (_unresolved) ResolveWaiting();
            if (Objects.Count != _objectsTold)
            {
                Log.Info($"probe tiles: {Objects.Count} placed, was {_objectsTold}");
                _objectsTold = Objects.Count;
            }
            Tile_ done = Interlocked.Exchange(ref _finished, null);
            if (done != null)
            {
                _worker = null;
                done.Used = _clock;
                // Something changed here while it baked: it isn't the last word.
                done.Stale = ChangedAt.TryGetValue(_finishedKey, out int changed) && changed > done.Version;
                if (Store.TryGetValue(_finishedKey, out Tile_ before)) TellRebake(before, done);
                if (done.Probes > 0) { Store[_finishedKey] = done; _dirty = true; }
                else
                {
                    if (Store.Remove(_finishedKey)) _dirty = true;
                    if (!done.Stale) Empty.Add(_finishedKey);
                }
                Evict();
            }
            var at = scene.LastFinalRenderCameraPosition;
            Track(at.x, at.y);
            if (_native != null) PollNative(at.x, at.y, minX, minY, minZ, spX, spY, spZ);
            if (_worker != null) return;
            // Empty tiles take no bake, so a few go in one call: open country mustn't be held to 2 a second.
            for (int i = 0; i < EmptyPerPoll && _worker == null; i++)
            {
                if (!Next(at.x, at.y, out int tx, out int ty)) return;
                Start(scene, tx, ty, minX, minY, minZ, spX, spY, spZ);
            }
        }

        /// <summary>What a rebake changed, in sky seen: the proof a thing's shade came or went, whatever the hour is.</summary>
        private static void TellRebake(Tile_ was, Tile_ now)
        {
            const float Seen = 0.05f;
            var old = new Dictionary<long, int>(was.Probes);
            for (int i = 0; i < was.Probes; i++) old[CellKey(was.Cells, i)] = i;
            int darker = 0, lighter = 0, added = 0;
            float most = 0f;
            for (int i = 0; i < now.Probes; i++)
            {
                if (!old.TryGetValue(CellKey(now.Cells, i), out int j)) { added++; continue; }
                old.Remove(CellKey(now.Cells, i));
                float d = Sky(now, i) - Sky(was, j);
                if (d < -Seen) darker++; else if (d > Seen) lighter++;
                if (Math.Abs(d) > Math.Abs(most)) most = d;
            }
            Log.Info($"probe tiles: tile ({now.X}, {now.Y}) rebaked, {Objects.Count} placed: {darker} probes darker, {lighter} lighter by over {Seen:F2} of the sky, most {most:+0.00;-0.00}; {added} new, {old.Count} gone of {was.Probes}");
        }

        private static long CellKey(int[] cells, int i) => ((long)cells[i * 3] << 40) | ((long)cells[i * 3 + 1] << 20) | (uint)cells[i * 3 + 2];

        /// <summary>A probe's six visibility values, averaged. 99 floats a probe, w after the position.</summary>
        private static float Sky(Tile_ t, int i)
        {
            float sum = 0f;
            for (int d = 0; d < 6; d++) sum += t.Data[i * 99 + 3 + d];
            return sum / 6f;
        }

        private static void Track(float x, float y)
        {
            if (!Moved.IsRunning) { _lastX = x; _lastY = y; Moved.Start(); Told.Start(); return; }
            float dt = (float)Moved.Elapsed.TotalSeconds;
            if (dt < 0.4f) return;
            float vx = (x - _lastX) / dt, vy = (y - _lastY) / dt;
            _lastX = x; _lastY = y; Moved.Restart();
            if (vx * vx + vy * vy > JumpSpeed * JumpSpeed) { _vx = _vy = 0f; return; }   // a jump, not a ride
            _vx += 0.4f * (vx - _vx); _vy += 0.4f * (vy - _vy);
            float speed = (float)Math.Sqrt(_vx * _vx + _vy * _vy);
            if (speed < MoveMin || Told.Elapsed.TotalSeconds < 10.0) return;
            Told.Restart();
            float ahead = 0f;
            while (ahead < RadiusCells)
            {
                float d = ahead + Tile / 2f;
                long k = Key((int)Math.Floor((x + _vx / speed * d) / Tile), (int)Math.Floor((y + _vy / speed * d) / Tile));
                if (!Store.ContainsKey(k) && !Empty.Contains(k)) break;
                ahead += Tile / 2f;
            }
            Log.Info($"probe tiles: {speed:F1} m/s, {ahead:F0} m baked straight ahead (asked {RadiusCells:F0}); {Store.Count} tiles, {Empty.Count} empty, {Natives.Count} native, {Objects.Count} placed");
        }

        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

        /// <summary>Native's tiles the window can reach in, those it can't out; the reading on its own thread.</summary>
        private static void PollNative(float x, float y, float minX, float minY, float minZ, float spX, float spY, float spZ)
        {
            NativeStore store = _native;
            if (!store.Fits(minX, minY, minZ, spX, spY, spZ))
            {
                Log.Info("probe tiles: the native store is on another lattice; not used");
                _native = null;
                return;
            }
            List<KeyValuePair<long, Tile_>> read = Interlocked.Exchange(ref _nativeRead, null);
            if (read != null)
            {
                _nativeReader = null;
                foreach (var kv in read) { Natives[kv.Key] = kv.Value; _nativeProbes += kv.Value.Probes; }
                _dirty = true;
            }
            List<long> gone = null;
            foreach (var kv in Natives)
                if (Math.Abs((kv.Value.X + 0.5f) * Tile - x) > NativeKeep || Math.Abs((kv.Value.Y + 0.5f) * Tile - y) > NativeKeep)
                    (gone ?? (gone = new List<long>())).Add(kv.Key);
            if (gone != null)
            {
                foreach (long k in gone) Natives.Remove(k);
                _dirty = true;
            }
            if (_nativeReader != null) return;
            var wanted = new List<KeyValuePair<float, long>>();
            int reach = (int)Math.Ceiling(NativeReach / Tile), cx = (int)Math.Floor(x / Tile), cy = (int)Math.Floor(y / Tile);
            for (int ty = cy - reach; ty <= cy + reach; ty++)
                for (int tx = cx - reach; tx <= cx + reach; tx++)
                {
                    float dx = (tx + 0.5f) * Tile - x, dy = (ty + 0.5f) * Tile - y;
                    long k = Key(tx, ty);
                    if (Math.Abs(dx) > NativeReach || Math.Abs(dy) > NativeReach || Natives.ContainsKey(k) || !store.Has(k)) continue;
                    wanted.Add(new KeyValuePair<float, long>(dx * dx + dy * dy, k));
                }
            if (wanted.Count == 0) return;
            wanted.Sort((a, b) => a.Key.CompareTo(b.Key));
            if (wanted.Count > NativePerRead) wanted.RemoveRange(NativePerRead, wanted.Count - NativePerRead);
            int generation = _generation;
            _nativeReader = new Thread(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    var got = new List<KeyValuePair<long, Tile_>>(wanted.Count);
                    int probes = 0;
                    byte[] packed = null, raw = null;
                    using (var file = new FileStream(store.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                        foreach (var w in wanted)
                        {
                            Tile_ t = store.Read(file, w.Value, ref packed, ref raw);
                            got.Add(new KeyValuePair<long, Tile_>(w.Value, t));
                            probes += t.Probes;
                        }
                    if (generation != _generation) return;
                    _nativeReadMs += sw.Elapsed.TotalMilliseconds;
                    if (++_nativeReads % 16 == 1)
                        Log.Info($"probe tiles: {_nativeReads} native reads; {got.Count} tiles, {probes:N0} probes in {sw.ElapsedMilliseconds} ms; mean read {_nativeReadMs / _nativeReads:F0} ms, {Natives.Count} native tiles held");
                    Volatile.Write(ref _nativeRead, got);
                }
                catch (Exception e) { _workerError = $"native store: {e.GetType().Name}: {e.Message}"; }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            _nativeReader.Start();
        }

        private static void Evict()
        {
            while (Store.Count > MaxTiles)
            {
                long oldest = 0; int when = int.MaxValue;
                foreach (var kv in Store) if (kv.Value.Used < when) { when = kv.Value.Used; oldest = kv.Key; }
                Store.Remove(oldest);
                _dirty = true;
            }
        }

        /// <summary>The tile with no bake yet nearest the point the camera is heading for (light_tile_lead seconds on, at most LeadMax m;
        /// the camera itself when it's still), within reach of the camera. The ones still in reach stay fresh.</summary>
        private static bool Next(float x, float y, out int bx, out int by)
        {
            bx = by = 0;
            float best = float.MaxValue;
            bool any = false;
            float speed = (float)Math.Sqrt(_vx * _vx + _vy * _vy), lx = x, ly = y;
            if (speed >= MoveMin)
            {
                float lead = Math.Min(speed * BattleSettings.LightTileLead, LeadMax);
                lx += _vx / speed * lead; ly += _vy / speed * lead;
            }
            int cx = (int)Math.Floor(x / Tile), cy = (int)Math.Floor(y / Tile), reach = (int)Math.Ceiling(RadiusCells / Tile);
            for (int ty = cy - reach; ty <= cy + reach; ty++)
                for (int tx = cx - reach; tx <= cx + reach; tx++)
                {
                    float dx = (tx + 0.5f) * Tile - x, dy = (ty + 0.5f) * Tile - y, d = dx * dx + dy * dy;
                    if (d > RadiusCells * RadiusCells) continue;
                    long k = Key(tx, ty);
                    if (Store.TryGetValue(k, out Tile_ have)) { have.Used = _clock; if (!have.Stale) continue; }
                    else if (Empty.Contains(k)) continue;
                    float ax = (tx + 0.5f) * Tile - lx, ay = (ty + 0.5f) * Tile - ly, score = ax * ax + ay * ay;
                    if (score < best) { best = score; bx = tx; by = ty; any = true; }
                }
            return any;
        }

        private static void Load(Scene scene)
        {
            if (_reader != null) return;
            string name = scene.GetName();
            string path = System.IO.Path.Combine(WorldData.Root, $"prt_proxies_{name}.bin");
            string flora = System.IO.Path.Combine(WorldData.Root, $"native_flora_stream_{name}.txt");
            if (!File.Exists(path)) { Fail($"no {path}"); return; }
            int generation = _generation;
            _reader = new Thread(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    Proxies p = Proxies.Read(path, BattleSettings.LightProxyClusterM);
                    ReadTrees(flora);
                    NativeStore native = BattleSettings.LightNativeProbes ? NativeStore.Open(name) : null;
                    if (generation == _generation)
                    {
                        _native = native;
                        Log.Info($"probe tiles: read {p.Meshes} proxies, {p.Placements:N0} placements, {p.SoftMeshes.Count} tree meshes, tree table {_treeW} x {_treeH} in {sw.ElapsedMilliseconds} ms; {p.Clustered} proxies clustered to {BattleSettings.LightProxyClusterM:F2} m, {p.Before:N0} triangles to {p.After:N0}");
                        _proxies = p;
                    }
                }
                catch (Exception e) { _workerError = $"proxies: {e.GetType().Name}: {e.Message}"; }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            _reader.Start();
        }

        private static void ReadTrees(string path)
        {
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "tree_grid") { string[] f = v.Split(','); _treeW = int.Parse(f[0]); _treeH = int.Parse(f[1]); }
                else if (k == "tree_node") _treeNode = float.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "tree_origin") { string[] f = v.Split(','); _treeOx = float.Parse(f[0], CultureInfo.InvariantCulture); _treeOy = float.Parse(f[1], CultureInfo.InvariantCulture); }
                else if (k == "tree_km2") { string[] f = v.Split(','); _treeKm2 = new int[f.Length]; for (int i = 0; i < f.Length; i++) _treeKm2[i] = int.Parse(f[i]); }
            }
        }

        private static int TreesPerKm2(float x, float y)
        {
            if (_treeKm2 == null || _treeNode <= 0f) return 0;
            int cx = (int)((x - _treeOx) / _treeNode), cy = (int)((y - _treeOy) / _treeNode);
            int i = cy * _treeW + cx;
            return cx < 0 || cy < 0 || cx >= _treeW || cy >= _treeH || i >= _treeKm2.Length ? 0 : _treeKm2[i];
        }

        /// <summary>Main thread: the terrain round the tile, then the bake goes to the worker.</summary>
        private static void Start(Scene scene, int tx, int ty, float minX, float minY, float minZ, float spX, float spY, float spZ)
        {
            int skip = BattleSettings.LightTileSkipNative;
            if (skip > 0 && !ChangedAt.ContainsKey(Key(tx, ty)) && PrtWindow.NativeCover(tx * Tile, ty * Tile, Tile) * 100f >= skip)
            {
                Empty.Add(Key(tx, ty));
                Log.Info($"probe tiles: tile ({tx}, {ty}) left to the native grid");
                return;
            }
            var sw = Stopwatch.StartNew();
            var job = new Job
            {
                X = tx, Y = ty, Generation = _generation, Version = _changes, MinX = minX, MinY = minY, MinZ = minZ, SpX = spX, SpY = spY, SpZ = spZ,
                Pass = BattleSettings.LightTileCanopyPass, Albedo = BattleSettings.LightTileAlbedo, Budget = BattleSettings.LightTileTriangles,
                Objects = Objects.FindAll(o => o.Mesh >= 0)
            };
            float x0 = tx * Tile - Margin, y0 = ty * Tile - Margin;
            job.NearX = x0; job.NearY = y0;
            job.NearN = (int)((Tile + 2 * Margin) / NearStep) + 1;
            job.Near = new float[job.NearN * job.NearN];
            float lo = float.MaxValue, hi = float.MinValue;
            for (int y = 0; y < job.NearN; y++)
                for (int x = 0; x < job.NearN; x++)
                {
                    float h = scene.GetTerrainHeight(new Vec2(x0 + x * NearStep, y0 + y * NearStep), true);
                    job.Near[y * job.NearN + x] = h;
                    lo = Math.Min(lo, h); hi = Math.Max(hi, h);
                }
            bool hasNear = false;
            if (_proxies.AnyNear(tx * Tile - Tile, ty * Tile - Tile, tx * Tile + 2 * Tile, ty * Tile + 2 * Tile)) hasNear = true;
            foreach (Registered o in job.Objects)
                if (Math.Abs(o.Frame[0] - (tx + 0.5f) * Tile) < Tile + o.Radius && Math.Abs(o.Frame[1] - (ty + 0.5f) * Tile) < Tile + o.Radius) hasNear = true;
            if (TreesPerKm2((tx + 0.5f) * Tile, (ty + 0.5f) * Tile) > 0) hasNear = true;
            if (!hasNear && (hi - lo) / (Tile + 2 * Margin) < MaxSlope)
            {
                if (Store.Remove(Key(tx, ty))) _dirty = true;
                Empty.Add(Key(tx, ty));
                return;
            }
            float cx = (tx + 0.5f) * Tile, cy = (ty + 0.5f) * Tile;
            job.FarN = (int)(2 * FarReach / FarStep) + 1;
            job.FarX = cx - FarReach; job.FarY = cy - FarReach;
            job.Far = new float[job.FarN * job.FarN];
            for (int y = 0; y < job.FarN; y++)
                for (int x = 0; x < job.FarN; x++)
                    job.Far[y * job.FarN + x] = scene.GetTerrainHeight(new Vec2(job.FarX + x * FarStep, job.FarY + y * FarStep), true);
            _sampleMs += sw.Elapsed.TotalMilliseconds;
            _worker = new Thread(() => Bake(job)) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }

        private static void Bake(Job j)
        {
            // A bake left running by the last world can still hold one: then this one gets its own.
            Space space = Interlocked.Exchange(ref _space, null) ?? new Space();
            try
            {
                var sw = Stopwatch.StartNew();
                Gather(j, space.Soup, out int softFrom);
                ProbeBvh bvh = space.Bvh;
                bvh.Build(space.Soup.V, space.Soup.Count / 9);
                bvh.SoftFrom = softFrom; bvh.SoftPass = (uint)(j.Pass * uint.MaxValue);
                float[] sun = ProbeBake.Suns(Suns);
                int[] stack = space.Stack, cells = space.Cells;
                float[] result = space.Result, data = space.Data;
                int probes = 0;
                int cellX0 = (int)Math.Floor((j.X * Tile - j.MinX) / j.SpX), cellY0 = (int)Math.Floor((j.Y * Tile - j.MinY) / j.SpY);
                cellX0 += ((cellX0 % LatticeStep) + LatticeStep) % LatticeStep;
                cellY0 += ((cellY0 % LatticeStep) + LatticeStep) % LatticeStep;
                long rays = 0;
                for (int cy = cellY0; cy < cellY0 + CellsPerTile; cy += LatticeStep)
                    for (int cx = cellX0; cx < cellX0 + CellsPerTile; cx += LatticeStep)
                    {
                        float x = j.MinX + (cx + 0.5f) * j.SpX, y = j.MinY + (cy + 0.5f) * j.SpY;
                        float ground = Height(j, x, y);
                        int cz = (int)Math.Floor((ground - j.MinZ) / j.SpZ);
                        cz -= ((cz % LatticeStep) + LatticeStep) % LatticeStep;
                        for (int l = 0; l < Layers; l++, cz += LatticeStep)
                        {
                            if (j.Generation != _generation) return;
                            float z = Math.Max(j.MinZ + (cz + 0.5f) * j.SpZ, ground + Lift);
                            rays += ProbeBake.Probe(bvh, x, y, z, Rays, sun, stack, cx * 73856093 ^ cy * 19349663 ^ cz, result, 0);
                            float sum = 0f;
                            for (int d = 0; d < 6; d++) sum += result[d];
                            if (sum < 0.02f) continue;    // inside something solid: native has no probe there
                            cells[probes * 3] = cx; cells[probes * 3 + 1] = cy; cells[probes * 3 + 2] = cz;
                            int at = probes++ * ProbeValues;
                            data[at++] = x; data[at++] = y; data[at++] = z;
                            for (int d = 0; d < 6; d++) data[at++] = result[d];
                            for (int d = 0; d < 6; d++)
                                for (int k = 0; k < 4; k++)
                                    for (int c = 0; c < 3; c++) data[at++] = result[6 + d * 4 + k] * j.Albedo;
                            for (int s = 0; s < 18; s++) data[at++] = 0f;
                        }
                    }
                var tile = new Tile_ { X = j.X, Y = j.Y, Version = j.Version, Probes = probes, Cells = new int[probes * 3], Data = new float[probes * ProbeValues] };
                Array.Copy(cells, tile.Cells, probes * 3);
                Array.Copy(data, tile.Data, probes * ProbeValues);
                _bakeMs += sw.Elapsed.TotalMilliseconds;
                if (++_bakes % 16 == 1)
                    Log.Info($"probe tiles: {_bakes} bakes; tile ({j.X}, {j.Y}) {tile.Probes} probes, {bvh.Triangles:N0} triangles, {rays:N0} rays in {sw.ElapsedMilliseconds} ms; mean bake {_bakeMs / _bakes:F0} ms, main-thread heights {_sampleMs / _bakes:F1} ms");
                if (j.Generation != _generation) return;
                _finishedKey = Key(j.X, j.Y);
                Volatile.Write(ref _finished, tile);
            }
            catch (Exception e) { _workerError = $"bake: {e.GetType().Name}: {e.Message}"; }
            finally { if (j.Generation == _generation) Volatile.Write(ref _space, space); }
        }

        private static float Height(Job j, float x, float y)
        {
            float fx = (x - j.NearX) / NearStep, fy = (y - j.NearY) / NearStep;
            int ix = Math.Max(0, Math.Min(j.NearN - 2, (int)fx)), iy = Math.Max(0, Math.Min(j.NearN - 2, (int)fy));
            float tx = fx - ix, ty = fy - iy;
            float a = j.Near[iy * j.NearN + ix], b = j.Near[iy * j.NearN + ix + 1], c = j.Near[(iy + 1) * j.NearN + ix], d = j.Near[(iy + 1) * j.NearN + ix + 1];
            return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        }

        /// <summary>Terrain, proxies, registered objects, then the trees, which are last so the soft range is one run.</summary>
        private static void Gather(Job j, Soup o, out int softFrom)
        {
            o.Count = 0;
            Grid(o, j.Near, j.NearN, j.NearX, j.NearY, NearStep);
            // The far grid's cells that the near grid covers are left out, or the coarse ground would poke through.
            float nearX1 = j.NearX + (j.NearN - 1) * NearStep, nearY1 = j.NearY + (j.NearN - 1) * NearStep;
            for (int y = 0; y + 1 < j.FarN; y++)
                for (int x = 0; x + 1 < j.FarN; x++)
                {
                    float x0 = j.FarX + x * FarStep, y0 = j.FarY + y * FarStep;
                    if (x0 + FarStep > j.NearX && x0 < nearX1 && y0 + FarStep > j.NearY && y0 < nearY1) continue;
                    Quad(o, x0, y0, FarStep, j.Far[y * j.FarN + x], j.Far[y * j.FarN + x + 1], j.Far[(y + 1) * j.FarN + x], j.Far[(y + 1) * j.FarN + x + 1]);
                }
            float bx0 = j.X * Tile - Margin, by0 = j.Y * Tile - Margin, bx1 = (j.X + 1) * Tile + Margin, by1 = (j.Y + 1) * Tile + Margin;
            int left = _proxies.Place(o, bx0, by0, bx1, by1, j.X * Tile, j.Y * Tile, j.Budget > 0 ? j.Budget - o.Count / 9 : int.MaxValue, out long all);
            if (left > 0)
                Log.Info($"probe tiles: tile ({j.X}, {j.Y}) has {all:N0} triangles of props; {left} in its margin that look smallest from it left out for light_tile_triangles {j.Budget:N0}");
            foreach (Registered r in j.Objects)
                if (r.Frame[0] + r.Radius > bx0 && r.Frame[0] - r.Radius < bx1 && r.Frame[1] + r.Radius > by0 && r.Frame[1] - r.Radius < by1)
                    _proxies.PlaceOne(o, r.Mesh, r.Frame, 0);
            softFrom = o.Count / 9;
            Trees(j, o, bx0, by0, bx1, by1);
        }

        private static void Trees(Job j, Soup o, float x0, float y0, float x1, float y1)
        {
            if (_treeKm2 == null || _proxies.SoftMeshes.Count == 0 || _treeNode <= 0f) return;
            var frame = new float[12];
            for (int cy = (int)Math.Floor((y0 - _treeOy) / _treeNode); cy <= (int)Math.Floor((y1 - _treeOy) / _treeNode); cy++)
                for (int cx = (int)Math.Floor((x0 - _treeOx) / _treeNode); cx <= (int)Math.Floor((x1 - _treeOx) / _treeNode); cx++)
                {
                    float nx = _treeOx + cx * _treeNode, ny = _treeOy + cy * _treeNode;
                    int km2 = TreesPerKm2(nx + 1f, ny + 1f);
                    if (km2 <= 0) continue;
                    int count = (int)(km2 * _treeNode * _treeNode / 1e6f);
                    var rnd = new Random(cx * 73856093 ^ cy * 19349663);   // the same trees for every tile that reaches this cell
                    for (int i = 0; i < count; i++)
                    {
                        float x = nx + (float)rnd.NextDouble() * _treeNode, y = ny + (float)rnd.NextDouble() * _treeNode;
                        double a = rnd.NextDouble() * 2 * Math.PI;
                        float sc = 0.8f + 0.4f * (float)rnd.NextDouble();
                        int mesh = _proxies.SoftMeshes[rnd.Next(_proxies.SoftMeshes.Count)];
                        if (x < x0 || x > x1 || y < y0 || y > y1) continue;
                        float c = (float)Math.Cos(a) * sc, s = (float)Math.Sin(a) * sc;
                        frame[0] = x; frame[1] = y; frame[2] = Height(j, x, y);
                        frame[3] = c; frame[4] = s; frame[5] = 0f;
                        frame[6] = -s; frame[7] = c; frame[8] = 0f;
                        frame[9] = 0f; frame[10] = 0f; frame[11] = sc;
                        _proxies.PlaceOne(o, mesh, frame, 0);
                    }
                }
        }

        private static void Grid(Soup o, float[] h, int n, float x0, float y0, float step)
        {
            for (int y = 0; y + 1 < n; y++)
                for (int x = 0; x + 1 < n; x++)
                    Quad(o, x0 + x * step, y0 + y * step, step, h[y * n + x], h[y * n + x + 1], h[(y + 1) * n + x], h[(y + 1) * n + x + 1]);
        }

        private static void Quad(Soup o, float x, float y, float s, float a, float b, float c, float d)
        {
            Tri(o, x, y, a, x + s, y, b, x + s, y + s, d);
            Tri(o, x, y, a, x + s, y + s, d, x, y + s, c);
        }

        private static void Tri(Soup o, float a, float b, float c, float d, float e, float f, float g, float h, float i)
        {
            o.Room(9);
            float[] v = o.V;
            int n = o.Count;
            v[n] = a; v[n + 1] = b; v[n + 2] = c; v[n + 3] = d; v[n + 4] = e; v[n + 5] = f; v[n + 6] = g; v[n + 7] = h; v[n + 8] = i;
            o.Count = n + 9;
        }

        private static void Fail(string why)
        {
            _failed = true;
            Log.Info("probe tiles: stopped: " + why);
        }

        /// <summary>prt_native_scene.bin (tools/world/prt_native_store.py). Beside the module's world data, or in the builder's cache.</summary>
        private sealed class NativeStore
        {
            private struct Block { public int Probes, Bytes, X, Y, Z; public long At; }

            private static readonly float[] Halves = HalfTable();
            private readonly Dictionary<long, List<Block>> _blocks = new Dictionary<long, List<Block>>();
            private float _minX, _minY, _minZ, _spX, _spY, _spZ;
            private bool _fits;
            public string Path;

            public bool Has(long key) => _blocks.ContainsKey(key);

            public bool Fits(float minX, float minY, float minZ, float spX, float spY, float spZ)
            {
                if (_fits) return true;
                _fits = Math.Abs(minX - _minX) < 0.001f && Math.Abs(minY - _minY) < 0.001f && Math.Abs(minZ - _minZ) < 0.001f
                        && spX == _spX && spY == _spY && spZ == _spZ;
                return _fits;
            }

            public static NativeStore Open(string scene)
            {
                string file = $"prt_native_{scene}.bin";
                string path = System.IO.Path.Combine(WorldData.Root, file);
                if (!File.Exists(path)) path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "cwe_world_cache", "prt_native", file);
                if (!File.Exists(path)) { Log.Info($"probe tiles: no {file}: native's probes for Sargot only"); return null; }
                string places = System.IO.Path.Combine(WorldData.Root, $"native_settlements_{scene}.tsv");
                var sw = Stopwatch.StartNew();
                using (var r = new System.IO.BinaryReader(new BufferedStream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), 1 << 16)))
                {
                    if (r.ReadInt32() != 0x4E455743 || r.ReadInt32() != 1) throw new InvalidDataException("not a version 1 file");
                    uint stamp = r.ReadUInt32();
                    if (!File.Exists(places) || stamp != Fnv(places)) { Log.Info($"probe tiles: {path} is from another world build; run tools/world/prt_native_store.py. Not used"); return null; }
                    if (r.ReadSingle() != Tile) throw new InvalidDataException("another tile size");
                    var s = new NativeStore { Path = path };
                    s._minX = r.ReadSingle(); s._minY = r.ReadSingle(); s._minZ = r.ReadSingle();
                    s._spX = r.ReadSingle(); s._spY = r.ReadSingle(); s._spZ = r.ReadSingle();
                    int blocks = r.ReadInt32();
                    long index = r.ReadInt64();
                    r.BaseStream.Seek(index, SeekOrigin.Begin);
                    for (int i = 0; i < blocks; i++)
                    {
                        int tx = r.ReadInt32(), ty = r.ReadInt32();
                        var b = new Block { Probes = r.ReadInt32(), Bytes = r.ReadInt32(), X = r.ReadInt32(), Y = r.ReadInt32(), Z = r.ReadInt32(), At = r.ReadInt64() };
                        long k = Key(tx, ty);
                        if (!s._blocks.TryGetValue(k, out List<Block> list)) s._blocks[k] = list = new List<Block>(1);
                        list.Add(b);
                    }
                    Log.Info($"probe tiles: native store {path}: {blocks} blocks in {s._blocks.Count} tiles, opened in {sw.ElapsedMilliseconds} ms");
                    return s;
                }
            }

            private static uint Fnv(string path)
            {
                uint h = 0x811C9DC5;
                foreach (byte b in File.ReadAllBytes(path)) h = (h ^ b) * 0x01000193;
                return h;
            }

            /// <summary>On the reader's thread. A tile two settlements reach has a block from each. packed, raw: buffers kept while they fit.</summary>
            public Tile_ Read(FileStream file, long key, ref byte[] packed, ref byte[] raw)
            {
                List<Block> blocks = _blocks[key];
                int n = 0;
                foreach (Block b in blocks) n += b.Probes;
                var t = new Tile_ { X = (int)(key >> 32), Y = (int)key, Probes = n, Native = true, Cells = new int[n * 3], Data = new float[n * ProbeValues] };
                int first = 0;
                foreach (Block b in blocks)
                {
                    if (packed == null || packed.Length < b.Bytes) packed = new byte[b.Bytes + b.Bytes / 4];
                    file.Seek(b.At, SeekOrigin.Begin);
                    for (int got = 0; got < b.Bytes; )
                    {
                        int part = file.Read(packed, got, b.Bytes - got);
                        if (part <= 0) throw new EndOfStreamException();
                        got += part;
                    }
                    int size = b.Probes * (3 + 2 * ProbeValues);
                    if (raw == null || raw.Length < size) raw = new byte[size + size / 4];
                    using (var inflate = new DeflateStream(new MemoryStream(packed, 0, b.Bytes), CompressionMode.Decompress))
                        for (int got = 0; got < size; )
                        {
                            int part = inflate.Read(raw, got, size - got);
                            if (part <= 0) throw new EndOfStreamException();
                            got += part;
                        }
                    Unpack(raw, b, t, first);
                    first += b.Probes;
                }
                return t;
            }

            private void Unpack(byte[] raw, Block b, Tile_ t, int first)
            {
                int n = b.Probes;
                for (int i = 0; i < n; i++)
                {
                    int cell = (first + i) * 3;
                    t.Cells[cell] = b.X + raw[i]; t.Cells[cell + 1] = b.Y + raw[n + i]; t.Cells[cell + 2] = b.Z + raw[2 * n + i];
                }
                for (int v = 0; v < ProbeValues; v++)
                {
                    int from = 3 * n + 2 * n * v;
                    for (int i = 0; i < n; i++)
                        t.Data[(first + i) * ProbeValues + v] = Halves[raw[from + 2 * i] | raw[from + 2 * i + 1] << 8];
                }
                // The first three values are offsets from the cell's centre.
                for (int i = 0; i < n; i++)
                {
                    int at = (first + i) * ProbeValues, cell = (first + i) * 3;
                    t.Data[at] += _minX + (t.Cells[cell] + 0.5f) * _spX;
                    t.Data[at + 1] += _minY + (t.Cells[cell + 1] + 0.5f) * _spY;
                    t.Data[at + 2] += _minZ + (t.Cells[cell + 2] + 0.5f) * _spZ;
                }
            }

            private static float[] HalfTable()
            {
                var table = new float[65536];
                for (int h = 0; h < 65536; h++)
                {
                    int exponent = (h >> 10) & 31, mantissa = h & 1023;
                    double v = exponent == 0 ? mantissa * Math.Pow(2, -24) : (1024 + mantissa) * Math.Pow(2, exponent - 25);
                    table[h] = (float)((h & 0x8000) != 0 ? -v : v);
                }
                return table;
            }
        }

        /// <summary>prt_proxies_scene.bin.</summary>
        private sealed class Proxies
        {
            private const int ClusterOver = 2000;
            public int Meshes, Placements, Clustered;
            public long Before, After;   // the clustered meshes' triangles
            public readonly Dictionary<string, int> Names = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly List<int> SoftMeshes = new List<int>();
            public float[] Radius;
            private float[][] _tris;
            private float[] _places;   // 14 floats a placement; the 14th holds the mesh's bits
            private int[] _mesh;       // the same bits as an int
            private readonly Dictionary<long, (int first, int count)> _tiles = new Dictionary<long, (int, int)>();
            private float _size;
            private readonly List<(float score, int i)> _ranked = new List<(float, int)>();

            public static Proxies Read(string path, float cluster)
            {
                using (var r = new System.IO.BinaryReader(new BufferedStream(File.OpenRead(path), 1 << 20)))
                {
                    if (r.ReadInt32() != 0x50455743 || r.ReadInt32() != 1) throw new InvalidDataException("not a version 1 file");
                    var p = new Proxies { Meshes = r.ReadInt32(), Placements = r.ReadInt32() };
                    int tiles = r.ReadInt32();
                    p._size = r.ReadSingle();
                    p._tris = new float[p.Meshes][];
                    p.Radius = new float[p.Meshes];
                    for (int m = 0; m < p.Meshes; m++)
                    {
                        int soft = r.ReadInt32();
                        string name = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
                        int t = r.ReadInt32();
                        var f = new float[t * 9];
                        Buffer.BlockCopy(r.ReadBytes(t * 36), 0, f, 0, t * 36);
                        if (soft == 0 && t > ClusterOver && cluster > 0f)
                        {
                            p.Clustered++; p.Before += t;
                            f = Cluster(f, cluster);
                            p.After += f.Length / 9;
                        }
                        p._tris[m] = f;
                        p.Names[name] = m;
                        if (soft != 0) p.SoftMeshes.Add(m);
                        float best = 0f;
                        for (int i = 0; i + 2 < f.Length; i += 3) best = Math.Max(best, f[i] * f[i] + f[i + 1] * f[i + 1] + f[i + 2] * f[i + 2]);
                        p.Radius[m] = (float)Math.Sqrt(best);
                    }
                    p._places = new float[p.Placements * 14];
                    Buffer.BlockCopy(r.ReadBytes(p.Placements * 56), 0, p._places, 0, p.Placements * 56);
                    p._mesh = new int[p.Placements];
                    for (int i = 0; i < p.Placements; i++) p._mesh[i] = BitConverter.ToInt32(BitConverter.GetBytes(p._places[i * 14 + 13]), 0);
                    for (int i = 0; i < tiles; i++)
                    {
                        int x = r.ReadInt32(), y = r.ReadInt32(), first = r.ReadInt32(), count = r.ReadInt32();
                        p._tiles[Key(x, y)] = (first, count);
                    }
                    return p;
                }
            }

            public bool AnyNear(float x0, float y0, float x1, float y1)
            {
                for (int y = (int)Math.Floor(y0 / _size); y <= (int)Math.Floor(y1 / _size); y++)
                    for (int x = (int)Math.Floor(x0 / _size); x <= (int)Math.Floor(x1 / _size); x++)
                        if (_tiles.ContainsKey(Key(x, y))) return true;
                return false;
            }

            /// <summary>The placements whose origins are in the box (its own cells: the one past its far edge isn't). Over budget
            /// triangles, those that look smallest from the tile (x, y, a Tile square) by radius over distance are left out; inside the
            /// tile all stay. Returns how many were left out; all: the triangles of every one. On the worker: one bake at a time.</summary>
            public int Place(Soup o, float x0, float y0, float x1, float y1, float tx, float ty, int budget, out long all)
            {
                int cx0 = (int)Math.Floor(x0 / _size), cy0 = (int)Math.Floor(y0 / _size);
                int cx1 = (int)Math.Ceiling(x1 / _size) - 1, cy1 = (int)Math.Ceiling(y1 / _size) - 1;
                all = 0;
                for (int y = cy0; y <= cy1; y++)
                    for (int x = cx0; x <= cx1; x++)
                        if (_tiles.TryGetValue(Key(x, y), out var t))
                            for (int i = t.first; i < t.first + t.count; i++) all += _tris[_mesh[i]].Length / 9;
                _ranked.Clear();
                for (int y = cy0; y <= cy1; y++)
                    for (int x = cx0; x <= cx1; x++)
                    {
                        if (!_tiles.TryGetValue(Key(x, y), out var t)) continue;
                        for (int i = t.first; i < t.first + t.count; i++)
                        {
                            if (all <= budget) { PlaceOne(o, _mesh[i], _places, i * 14); continue; }
                            float px = _places[i * 14], py = _places[i * 14 + 1];
                            float dx = Math.Max(0f, Math.Max(tx - px, px - tx - Tile)), dy = Math.Max(0f, Math.Max(ty - py, py - ty - Tile));
                            float d = (float)Math.Sqrt(dx * dx + dy * dy);
                            _ranked.Add((d <= 0f ? float.MaxValue : Radius[_mesh[i]] * Scale(i) / d, i));
                        }
                    }
                if (all <= budget) return 0;
                _ranked.Sort((a, b) => b.score.CompareTo(a.score));
                long used = 0;
                int left = 0;
                foreach (var (score, i) in _ranked)
                {
                    int n = _tris[_mesh[i]].Length / 9;
                    if (used + n > budget && score != float.MaxValue) { left++; continue; }
                    used += n;
                    PlaceOne(o, _mesh[i], _places, i * 14);
                }
                return left;
            }

            private float Scale(int i)
            {
                float best = 0f;
                for (int a = 0; a < 3; a++)
                {
                    int at = i * 14 + 3 + a * 3;
                    best = Math.Max(best, _places[at] * _places[at] + _places[at + 1] * _places[at + 1] + _places[at + 2] * _places[at + 2]);
                }
                return (float)Math.Sqrt(best);
            }

            /// <summary>frame at start: origin, side, forward, up.</summary>
            public void PlaceOne(Soup o, int mesh, float[] f, int start)
            {
                float[] t = _tris[mesh];
                o.Room(t.Length);
                float[] v = o.V;
                int n = o.Count;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    float a = t[i], b = t[i + 1], c = t[i + 2];
                    v[n++] = f[start] + a * f[start + 3] + b * f[start + 6] + c * f[start + 9];
                    v[n++] = f[start + 1] + a * f[start + 4] + b * f[start + 7] + c * f[start + 10];
                    v[n++] = f[start + 2] + a * f[start + 5] + b * f[start + 8] + c * f[start + 11];
                }
                o.Count = n;
            }

            /// <summary>Vertex clustering: each vertex goes to the mean of those in its cell-sized cube; triangles that fold to a line
            /// or repeat another go. Shade at 4 m probe spacing doesn't see the detail lost: the towns' houses of 40-60 thousand
            /// triangles come down to a few thousand (2.6 of the world's 7.0 million proxy triangles stay at 0.5 m).</summary>
            private static float[] Cluster(float[] f, float cell)
            {
                int n = f.Length / 3;
                var ids = new Dictionary<long, int>(n / 2);
                var vertex = new int[n];
                var sum = new List<double>(n);
                var count = new List<int>(n / 3);
                for (int i = 0; i < n; i++)
                {
                    long k = 0;
                    for (int c = 0; c < 3; c++) k = (k << 21) | (long)((int)Math.Floor(f[i * 3 + c] / cell + 0.5f) + (1 << 20) & 0x1FFFFF);
                    if (!ids.TryGetValue(k, out int id))
                    {
                        ids[k] = id = count.Count;
                        count.Add(0); sum.Add(0); sum.Add(0); sum.Add(0);
                    }
                    vertex[i] = id;
                    count[id]++;
                    for (int c = 0; c < 3; c++) sum[id * 3 + c] += f[i * 3 + c];
                }
                var seen = new HashSet<(int, int, int)>();
                var o = new List<float>(f.Length / 4);
                for (int t = 0; t < n / 3; t++)
                {
                    int a = vertex[t * 3], b = vertex[t * 3 + 1], c = vertex[t * 3 + 2];
                    if (a == b || b == c || a == c) continue;
                    int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), mid = a + b + c - lo - hi;
                    if (!seen.Add((lo, mid, hi))) continue;
                    for (int e = 0; e < 3; e++)
                    {
                        int v = e == 0 ? a : e == 1 ? b : c;
                        for (int q = 0; q < 3; q++) o.Add((float)(sum[v * 3 + q] / count[v]));
                    }
                }
                return o.ToArray();
            }
        }
    }
}
