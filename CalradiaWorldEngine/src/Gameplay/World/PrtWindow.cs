using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// light_window: the engine's one probe grid as a window that follows the camera (LIGHTING_OWN_BAKER.md step 2). Needs
    /// baked_gi=1, whose load makes the object's state and the visibility atlas, and prt_window.bin beside the scene
    /// (tools/world/prt_window.py). 0 = nothing runs, and turning it off in a load puts the engine's own grid back.
    /// - The window: 256 x 256 x 48 cells at the file's spacing, snapped to 32 cells across and 8 up. A step writes a new cell
    ///   buffer and the box; the colours hold absolute positions, so they stay. All swaps happen between frames, when every new
    ///   buffer's resource exists (E3).
    /// - light_tiles adds the probes baked in play (ProbeTiles): a new tile means new colours and cells, swapped together.
    /// - Colour slot 0 is an open-sky probe. An inactive cell's packed value is 0, so anywhere with no active neighbour,
    ///   and everywhere outside the box through the fallback cell (1, 1, 1) kept inactive, the shader reads slot 0
    ///   (prt_functions.rsh, the total_weight branch).
    /// - The sky colours (light_window_sky): the shader's live term, written from native's values by hour and sun bearing,
    ///   because the engine's fetch never reruns in the world (E1d). Weather does not change them yet.
    /// - The sun's bounce (light_window_sun): rgb = static + 2 x prt_multiplier x sum_k max(0, T x SH) (0x43D880), redone on a
    ///   worker when the SH changes, as the engine does only at load. The object's own SH (+0x338) stays at the load's sun,
    ///   so it is worked out here from the live sun, the formula fitted to six native hours to four figures (Load 7):
    ///   L0 = 0.26627 x intensity x colour, L1y = -sqrt(3) y L0, L1z = sqrt(3) z L0, L1x = -sqrt(3) x L0, (x, y, z) toward the sun.
    /// </summary>
    internal static class PrtWindow
    {
        private const int PrtObject = 0x5A8, ColourBuffer = 0x1C8, CellBuffer = 0x1D0, Dims = 0x1E4, BoxMin = 0x1F0, BoxMax = 0x200, FallbackCell = 0x238;
        private const int SkyColours = 0x244, SkyStride = 0x10, SkyCount = 6, PrtMultiplier = 0x77C, WrapperResource = 0x10, BlockData = 0x10;
        private const int SunIntensity = 0x34A0, SunColour = 0x34B4;
        private const float ShScale = 0.26627f, Root3 = 1.7320508f;
        private const int Cells = 256, WindowZ = 48, Snap = 32, SnapZ = 8, Margin = 48, Border = 2, FallbackIndex = 1, MaxFrames = 600;
        private const int MinTileSwapPolls = 6;   // 3 s between swaps that only add baked tiles
        private const float WatchMs = 3000f, ShChange = 0.01f;

        private static ProbeFile _file;
        private static Task<ProbeFile> _reading;
        private static Task<float[]> _computing;
        private static float[] _shComputing, _shShown;
        private static bool _failed, _swapped;
        private static int _ox, _oy, _oz, _generation, _tileSwapPoll;
        private static List<ProbeTiles.Tile_> _tilesComputing, _tilesShown;
        private static int _openPctComputing, _openPctShown;   // light_open_side_pct as computed / as shown
        private static bool _fillShown;                         // light_tile_fill as the cells shown were written

        // The engine's own grid, put back when the switch goes off.
        private static IntPtr _engineColour, _engineCells;
        private static int[] _engineDims;
        private static float[] _engineMin, _engineMax, _engineSky;
        private static int[] _engineFallback;

        // Buffers on their way: swapped together, once both exist.
        private static IntPtr _pendingColour, _pendingCells;
        private static int _pendingFrames, _pendingOx, _pendingOy, _pendingOz;

        // light_window_fill_worker: the blocks fill on a worker, then Frame makes one buffer a frame. Swap waits for both.
        private static Task<double> _filling;
        private static IntPtr _fillColour, _fillCells, _image;
        private static int _fillColourCount;
        private static double _fillMainMs, _colourCallMs, _cellCallMs;

        // The frames around a swap, against the 3 s before it.
        private static readonly Stopwatch Frames = new Stopwatch();
        private static double _worst, _sum, _before;
        private static int _count;
        private static bool _swapInWindow, _swapLastWindow;
        // Each frame around a swap, for the 5 ms bar: the worst of a 3 s window can't show one frame's cost.
        private const int NearFrames = 12;
        private static readonly double[] Recent = new double[NearFrames];
        private static int _recentAt, _afterSwap = -1;
        private static string _beforeSwap;
        // light_window_release_after: swapped-out buffers waiting for their frame; the swap's own cost and the releases' (ms)
        private static readonly Queue<(IntPtr Buffer, long Due, long Bytes)> Late = new Queue<(IntPtr, long, long)>();
        private static long _heldBytes, _heldPeak, _shownColourBytes, _pendingColourBytes;
        private static long _frameNo;
        private static double _swapMs, _swapReleaseMs, _lateWorstMs, _lateTotalMs;
        private static int _lateCount;

        // Tests (pair "swapshots"): the window rebuilt from what it shows now (same sun, tiles and origin: the same data) and swapped
        // through the ordinary path; a screenshot on the swap's frame and on the frame after.
        private static bool _forceColours, _forceCells;
        private static string _captureStem;
        private static int _captureStep = -1;
        public static bool Capturing => _captureStem != null;

        public static void ForceSwap(string stem)
        {
            if (!_swapped || _failed) { Log.Info($"prt window: swapshot {stem}: the window is not on"); return; }
            _captureStem = stem; _captureStep = 0;
            _forceColours = _forceCells = true;
        }

        /// <summary>The window's colours rebuilt at the next poll (the scene's prt_multiplier changed: baked_gi_pilot).</summary>
        public static void Recolour() => _forceColours = true;

        private static void CaptureShot(string suffix)
        {
            try
            {
                string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, _captureStem + suffix + ".png"));
                Log.Info($"prt window: swapshot {_captureStem}{suffix} (frame {_frameNo}, the swap {_swapMs:F1} ms)");
            }
            catch (Exception e) { Log.Info($"prt window: swapshot failed: {e.GetType().Name}: {e.Message}"); _captureStem = null; _captureStep = -1; }
        }

        private static void ReleaseOld(IntPtr old, long bytes)
        {
            if (old == IntPtr.Zero) return;
            int after = BattleSettings.LightWindowReleaseAfter;
            if (after > 0)
            {
                Late.Enqueue((old, _frameNo + after, bytes));
                _heldBytes += bytes; _heldPeak = Math.Max(_heldPeak, _heldBytes);
                return;
            }
            var w = Stopwatch.StartNew();
            LightTest.CallRelease(old);
            _swapReleaseMs += w.Elapsed.TotalMilliseconds;
        }

        /// <summary>Every frame (indoors too): the buffers whose frame has come; all of them with flush.</summary>
        private static void ReleaseLate(bool flush)
        {
            while (Late.Count > 0 && (flush || Late.Peek().Due <= _frameNo))
            {
                var w = Stopwatch.StartNew();
                var held = Late.Dequeue();
                LightTest.CallRelease(held.Buffer);
                _heldBytes -= held.Bytes;
                double ms = w.Elapsed.TotalMilliseconds;
                _lateCount++; _lateTotalMs += ms; _lateWorstMs = Math.Max(_lateWorstMs, ms);
            }
        }

        public static bool Active { get; private set; }
        /// <summary>frameab's "light window" group: no polls or frames (no probe swaps, no tile bakes started) while set.</summary>
        public static bool Paused;
        public static bool Failed => _failed;
        /// <summary>Tests (pair "pairtiles"): swapped in, and nothing on its way to the GPU (no colours computing, no fill, no buffer
        /// waiting for its frame).</summary>
        public static bool Idle => _swapped && _computing == null && _filling == null && _pendingColour == IntPtr.Zero && _pendingCells == IntPtr.Zero;

        /// <summary>
        /// Tests (a pair request's "dump" word): the window's active cells round (x, y) as the shader reads them now, written to path
        /// as text, one cell a line: grid cell x y z, source (file = the window file's native probes, native = native's store, baked =
        /// our bake, open = slot 0), colour slot, visibility index (4095 none), then the slot's 28 floats (position x y z, 0, then six
        /// faces +X +Y -X -Y down up, each r g b and w). The cell's slot is worked out as FillCells writes it (the file's first, then
        /// native's tiles, then baked ones; holes left out: nothing is placed in a test). Only while Idle, so the colours are the ones
        /// shown. Columns within radius m of (x, y), cells from z - below to z + above. Returns a line for the log.
        /// </summary>
        public static string Dump(Scene scene, string path, float x, float y, float z, float radius, float below, float above)
        {
            ProbeFile f = _file;
            if (f == null || !Idle || _indoorOn) return "prt dump: the window is not on or not idle";
            float[] colours = f.Shown;
            if (colours == null) return "prt dump: no colours yet";
            int slots = f.ColourFloats / 28;
            var fromTiles = new Dictionary<long, int>();
            var tileOf = new Dictionary<int, ProbeTiles.Tile_>();
            if (_tilesShown != null)
                foreach (ProbeTiles.Tile_ t in _tilesShown)
                {
                    tileOf[t.Slot] = t;
                    for (int i = 0; i < t.Probes; i++)
                    {
                        long k = CellKey(t.Cells[i * 3], t.Cells[i * 3 + 1], t.Cells[i * 3 + 2]);
                        if (!fromTiles.ContainsKey(k)) fromTiles[k] = t.Slot + i;   // the first tile to hold a cell keeps it
                    }
                }
            if (_tilesShown != null && _fillShown)   // light_tile_fill: a baked probe's block, after every probe's own cell (FillCells)
                foreach (ProbeTiles.Tile_ t in _tilesShown)
                {
                    if (t.Native) continue;
                    for (int i = 0; i < t.Probes; i++)
                        for (int b = 1; b < 8; b++)
                        {
                            long k = CellKey(t.Cells[i * 3] + (b & 1), t.Cells[i * 3 + 1] + ((b >> 1) & 1), t.Cells[i * 3 + 2] + (b >> 2));
                            if (!fromTiles.ContainsKey(k)) fromTiles[k] = t.Slot + i;
                        }
                }
            int gx0 = (int)Math.Floor((x - radius - f.MinX) / f.SpacingX), gx1 = (int)Math.Ceiling((x + radius - f.MinX) / f.SpacingX);
            int gy0 = (int)Math.Floor((y - radius - f.MinY) / f.SpacingY), gy1 = (int)Math.Ceiling((y + radius - f.MinY) / f.SpacingY);
            int gz0 = (int)Math.Floor((z - below - f.MinZ) / f.SpacingZ), gz1 = (int)Math.Ceiling((z + above - f.MinZ) / f.SpacingZ);
            int rows = 0, file = 0, native = 0, baked = 0;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            using (var w = new StreamWriter(path))
            {
                w.WriteLine($"# prt dump at ({x:F2}, {y:F2}, {z:F2}), radius {radius:F0} m, {below:F0} below / {above:F0} above; window origin cell ({_ox}, {_oy}, {_oz}) of {Cells} x {Cells} x {WindowZ}; " +
                            $"grid min ({f.MinX:F3}, {f.MinY:F3}, {f.MinZ:F3}) spacing ({f.SpacingX:F2}, {f.SpacingY:F2}, {f.SpacingZ:F2}); file probes {f.Probes}, slots {slots}, baked tiles shown {_tilesShown?.Count ?? 0}");
                IntPtr s = AtmosphereBlock.Ptr(scene);
                if (s != IntPtr.Zero) w.WriteLine($"# prt_multiplier {AtmosphereBlock.ReadFloat(s + PrtMultiplier).ToString("R", inv)}; SH shown {(_shShown == null ? "-" : Text(_shShown))}; probes {LightTest.SkyColoursText(scene)}");
                w.Write("# open slot 0:");
                for (int i = 0; i < 28; i++) w.Write(" " + colours[i].ToString("R", inv));
                w.WriteLine();
                w.WriteLine("# gx gy gz source slot vis px py pz 0 [r g b w] x 6 (+X +Y -X -Y down up)");
                for (int gy = gy0; gy <= gy1; gy++)
                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        float cxw = f.MinX + gx * f.SpacingX, cyw = f.MinY + gy * f.SpacingY;
                        if ((cxw - x) * (cxw - x) + (cyw - y) * (cyw - y) > radius * radius) continue;
                        int wx = gx - _ox, wy = gy - _oy;
                        if (wx < Border || wy < Border || wx >= Cells || wy >= Cells) continue;
                        for (int gz = gz0; gz <= gz1; gz++)
                        {
                            int wz = gz - _oz;
                            if (wz < 0 || wz >= WindowZ) continue;
                            int packed = f.PackedAt(gx, gy, gz);
                            string src = "file";
                            if (packed == 0)
                            {
                                if (!fromTiles.TryGetValue(CellKey(gx, gy, gz), out int slot)) continue;
                                packed = slot | (0xFFF << 19) | int.MinValue;
                                ProbeTiles.Tile_ owner = null;
                                foreach (var kv in tileOf) if (slot >= kv.Key && slot < kv.Key + kv.Value.Probes) { owner = kv.Value; break; }
                                src = owner != null && owner.Native ? "native" : "baked";
                            }
                            int at = packed & 0x7FFFF, vis = (packed >> 19) & 0xFFF;
                            if (at == 0) src = "open";
                            if (at >= slots) continue;
                            if (src == "file") file++; else if (src == "native") native++; else if (src == "baked") baked++;
                            w.Write($"{gx} {gy} {gz} {src} {at} {vis}");
                            for (int i = 0; i < 28; i++) w.Write(" " + colours[at * 28 + i].ToString("G6", inv));
                            w.WriteLine();
                            rows++;
                        }
                    }
            }
            return $"prt dump {System.IO.Path.GetFileName(path)}: {rows} cells (file {file}, native {native}, baked {baked}) within {radius:F0} m";
        }

        private static long CellKey(int x, int y, int z) => ((long)x << 40) | ((long)(y & 0xFFFFF) << 20) | (uint)(z & 0xFFFFF);

        // light_window_indoor: the one-probe grid a room gets, and what it put aside.
        private const float IndoorFar = 1e7f;
        private static IntPtr _indoorColour, _indoorCells, _indoorPending;
        private static float[] _indoorBuilt, _indoorPendingFor;
        private static bool _indoorWanted, _indoorOn;
        private static float[] _indoorAmbient = { 0.03f, 0.03f, 0.05f };
        private static IntPtr _keptColour, _keptCells;
        private static int[] _keptDims, _keptFallback;
        private static float[] _keptMin, _keptMax, _keptSky;
        public static bool IndoorOn => _indoorOn;

        /// <summary>The share of a square of world the file's native probes cover; 0 before the file is read.</summary>
        public static float NativeCover(float x0, float y0, float size) => _file == null ? 0f : _file.Cover(x0, y0, size);

        public static void Reset()
        {
            _file = null; _reading = null; _computing = null; _shComputing = _shShown = null; _failed = _swapped = false;
            _ox = _oy = _oz = 0; _generation++; _tileSwapPoll = 0; _tilesComputing = _tilesShown = null; _openPctComputing = _openPctShown = 0; _fillShown = false;
            ProbeTiles.Reset();
            _engineColour = _engineCells = _pendingColour = _pendingCells = IntPtr.Zero;
            _filling = null; _fillColour = _fillCells = IntPtr.Zero;
            _engineDims = _engineFallback = null; _engineMin = _engineMax = _engineSky = null;
            _worst = _sum = _before = 0; _count = 0; _swapInWindow = _swapLastWindow = false; Active = false;
            _recentAt = 0; _afterSwap = -1; Array.Clear(Recent, 0, NearFrames);
            _indoorColour = _indoorCells = _indoorPending = _keptColour = _keptCells = IntPtr.Zero;
            _indoorBuilt = _indoorPendingFor = null; _indoorWanted = _indoorOn = false;
        }

        /// <summary>The director's 2 Hz.</summary>
        public static void Poll(Scene scene)
        {
            if (_indoorOn || Paused) return;   // a room's grid is in (the director does not poll indoors; a test may)
            PrebuildIndoor(scene);
            if (!BattleSettings.LightWindow)
            {
                if (_swapped && _filling == null && _pendingColour == IntPtr.Zero && _pendingCells == IntPtr.Zero) Restore(scene);
                return;
            }
            if (_failed) return;
            try
            {
                if (!BakedGi.GridLoaded || BakedGi.Busy(scene, out _)) return;
                IntPtr s = AtmosphereBlock.Ptr(scene);
                IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
                if (!LightTest.EngineOk(out IntPtr image) || prt == IntPtr.Zero) { Fail("other engine build or no PRT object"); return; }
                if (_file == null && !Read(s)) return;
                if (_swapped && BattleSettings.LightWindowSky) WriteSky(scene, prt);
                if (_swapped && BattleSettings.LightTiles)
                    ProbeTiles.Poll(scene, _file.MinX, _file.MinY, _file.MinZ, _file.SpacingX, _file.SpacingY, _file.SpacingZ);
                _tileSwapPoll++;
                if (_filling != null || _pendingColour != IntPtr.Zero || _pendingCells != IntPtr.Zero) return;

                float[] sh = LiveSh(s);
                bool tilesDue = BattleSettings.LightTiles && ProbeTiles.Dirty && _tileSwapPoll >= MinTileSwapPolls;
                int openPct = BattleSettings.LightOpenSidePct;
                bool colours = !_swapped || tilesDue || (BattleSettings.LightWindowSun && Changed(sh, _shShown)) || _forceColours || openPct != _openPctShown;
                if (colours && _computing == null)
                {
                    // (a forced rebuild: the SH and tiles the window shows, so the same colours)
                    float[] asked = _forceColours && _shShown != null && !Changed(sh, _shShown) ? _shShown : sh;
                    _forceColours = false;
                    float multiplier = AtmosphereBlock.ReadFloat(s + PrtMultiplier);
                    ProbeFile file = _file;
                    _shComputing = asked;
                    List<ProbeTiles.Tile_> tiles = null;
                    int extra = 0;
                    if (BattleSettings.LightTiles) { ProbeTiles.ClearDirty(); tiles = ProbeTiles.Snapshot(file.Probes + 1, out extra); }
                    _tilesComputing = tiles;
                    int slots = extra;
                    _openPctComputing = openPct;
                    float openSide = openPct == 0 ? 1f : openPct / 100f;
                    _computing = Task.Run(() => file.Colours(asked, multiplier, tiles, slots, openSide));
                    return;
                }
                if (_computing != null && !_computing.IsCompleted) return;

                Origin(scene, out int ox, out int oy, out int oz);
                bool moved = !_swapped || ox != _ox || oy != _oy || oz != _oz;
                bool newTiles = _computing != null && (_tilesComputing != null || _tilesShown != null);
                bool haveTiles = (newTiles ? _tilesComputing : _tilesShown)?.Count > 0;
                // light_tile_fill changed (a pair's same-load variant): the cells again from the tiles shown.
                bool fill = BattleSettings.LightTileFill;
                if (fill != _fillShown) { _forceCells = true; _fillShown = fill; }
                bool cells = !_swapped || newTiles || (moved && (haveTiles || _file.Overlaps(ox, oy) || _file.Overlaps(_ox, _oy))) || _forceCells;
                _forceCells = false;
                var sw = Stopwatch.StartNew();
                float[] data = null;
                if (_computing != null)
                {
                    if (_computing.IsFaulted) { Fail("the colours failed: " + _computing.Exception?.InnerException?.Message); return; }
                    data = _computing.Result;
                    _computing = null;
                    _shShown = _shComputing;
                    _openPctShown = _openPctComputing;
                    _tilesShown = _tilesComputing;
                    if (newTiles) _tileSwapPoll = 0;
                }
                if (BattleSettings.LightWindowFillWorker && (data != null || cells))
                    StartFill(image, data, cells, ox, oy, oz);
                else if (data != null)
                {
                    int floats = _file.ColourFloats;
                    IntPtr block = LightTest.NewBlock(image, floats / 4);
                    Marshal.Copy(data, 0, Marshal.ReadIntPtr(block + BlockData), floats);
                    _pendingColour = LightTest.NewBuffer(image, s, "cwe_window_colours", 16, floats / 4, block);
                    _pendingColourBytes = (long)floats * 4;
                    Log.Info($"prt window: colours {floats * 4 / 1048576.0:F1} MB uploaded in {sw.Elapsed.TotalMilliseconds:F1} ms; SH {Text(sh)}");
                }
                if (cells && _filling == null)
                {
                    sw.Restart();
                    int count = Cells * Cells * WindowZ;
                    IntPtr block = LightTest.NewBlock(image, (count + 3) / 4);
                    _file.FillCells(Marshal.ReadIntPtr(block + BlockData), ox, oy, oz, _tilesShown);
                    _pendingCells = LightTest.NewBuffer(image, s, "cwe_window_cells", 4, count, block);
                    Log.Info($"prt window: step to cell ({ox}, {oy}, {oz}), {count * 4 / 1048576.0:F1} MB cell buffer, {_tilesShown?.Count ?? 0} baked tiles, in {sw.Elapsed.TotalMilliseconds:F1} ms");
                }
                _pendingOx = ox; _pendingOy = oy; _pendingOz = oz; _pendingFrames = 0;
                if (_filling == null && _pendingColour == IntPtr.Zero && _pendingCells == IntPtr.Zero && moved)
                {
                    MoveBox(prt, ox, oy, oz);   // nothing near either window: the cells stay all empty
                    _ox = ox; _oy = oy; _oz = oz;
                }
                if (!Active) { Active = true; Frames.Restart(); }
            }
            catch (Exception e) { Fail($"{e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Every frame while the window is on (the director's tick, between frames on the main thread).</summary>
        public static void Frame(Scene scene)
        {
            _frameNo++;
            if (Late.Count > 0) ReleaseLate(false);
            if (_captureStep == 1) { CaptureShot("_swap1"); _captureStem = null; _captureStep = -1; }
            if (_indoorOn || Paused) return;
            double ms = Frames.Elapsed.TotalMilliseconds;
            double frame = ms - _sum;
            _worst = Math.Max(_worst, frame); _sum = ms; _count++;
            Recent[_recentAt++ % NearFrames] = frame;
            if (_afterSwap >= 0 && ++_afterSwap >= NearFrames)
            {
                Log.Info($"prt window: frames around a swap, ms: before {_beforeSwap}; after {Near()}; the swap {_swapMs:F1} ms (releases in it {_swapReleaseMs:F1})" +
                         (_lateCount > 0 ? $"; late releases so far {_lateCount}, {_lateTotalMs:F1} ms, worst {_lateWorstMs:F1}; held buffers peak {_heldPeak / 1048576.0:F1} MB" : ""));
                _afterSwap = -1;
            }
            if (ProbeTiles.Finished && _swapped && _file != null && !_failed)
            {
                try { ProbeTiles.Poll(scene, _file.MinX, _file.MinY, _file.MinZ, _file.SpacingX, _file.SpacingY, _file.SpacingZ); }
                catch (Exception e) { Fail($"{e.GetType().Name}: {e.Message}"); }
            }
            if (_filling != null)
            {
                try { StepFill(scene); }
                catch (Exception e) { Fail($"{e.GetType().Name}: {e.Message}"); }
            }
            else if (_pendingColour != IntPtr.Zero || _pendingCells != IntPtr.Zero)
            {
                _pendingFrames++;
                bool ready = (_pendingColour == IntPtr.Zero || Marshal.ReadIntPtr(_pendingColour + WrapperResource) != IntPtr.Zero)
                             && (_pendingCells == IntPtr.Zero || Marshal.ReadIntPtr(_pendingCells + WrapperResource) != IntPtr.Zero);
                if (ready) Swap(scene);
                else if (_pendingFrames > MaxFrames) { ReleasePending(); Fail("a buffer's resource never appeared"); }
            }
            if (ms >= WatchMs)
            {
                if (_swapInWindow || _swapLastWindow)
                    Log.Info($"prt window: frames: worst {_worst:F1} ms, mean {ms / Math.Max(1, _count):F1} ms over {_count}{(_swapInWindow ? " with a swap" : " after a swap")}; the 3 s before, worst {_before:F1} ms");
                _before = _worst; _swapLastWindow = _swapInWindow; _swapInWindow = false;
                _worst = _sum = 0; _count = 0; Frames.Restart();
            }
        }

        /// <summary>The director's end: the engine's own grid back while the scene is alive, or its buffers would stay referenced.</summary>
        public static void End(Scene scene)
        {
            _generation++;
            try
            {
                _indoorWanted = false;
                if (_indoorOn && scene != null) IndoorOff(scene);
                LightTest.CallRelease(_indoorColour); LightTest.CallRelease(_indoorCells); LightTest.CallRelease(_indoorPending);
                _indoorColour = _indoorCells = _indoorPending = IntPtr.Zero; _indoorBuilt = _indoorPendingFor = null;
                ReleasePending();
                EndFill();
                ReleaseLate(true);
                if (_swapped && scene != null) Restore(scene);
            }
            catch (Exception e) { Log.Info($"prt window: end: {e.GetType().Name}: {e.Message}"); }
            Active = false;
        }

        /// <summary>Main thread: the blocks; a worker writes them. The engine's call needs the main thread, the writing doesn't.</summary>
        private static void StartFill(IntPtr image, float[] data, bool cells, int ox, int oy, int oz)
        {
            var sw = Stopwatch.StartNew();
            ProbeFile file = _file;
            List<ProbeTiles.Tile_> tiles = _tilesShown;
            int floats = data == null ? 0 : file.ColourFloats;
            _image = image;
            _fillColourCount = floats / 4;
            _fillColour = data == null ? IntPtr.Zero : LightTest.NewBlock(image, floats / 4);
            _fillCells = cells ? LightTest.NewBlock(image, (Cells * Cells * WindowZ + 3) / 4) : IntPtr.Zero;
            IntPtr colourTo = data == null ? IntPtr.Zero : Marshal.ReadIntPtr(_fillColour + BlockData);
            IntPtr cellTo = cells ? Marshal.ReadIntPtr(_fillCells + BlockData) : IntPtr.Zero;
            _colourCallMs = _cellCallMs = 0;
            _filling = Task.Run(() =>
            {
                var worker = Stopwatch.StartNew();
                if (data != null) Marshal.Copy(data, 0, colourTo, floats);
                if (cells) file.FillCells(cellTo, ox, oy, oz, tiles);
                return worker.Elapsed.TotalMilliseconds;
            });
            _fillMainMs = sw.Elapsed.TotalMilliseconds;
        }

        /// <summary>Every frame once a fill is out: one engine buffer call a frame, so the two costs don't land together.</summary>
        private static void StepFill(Scene scene)
        {
            if (!_filling.IsCompleted) return;
            if (_filling.IsFaulted)
            {
                string why = _filling.Exception?.InnerException?.Message;
                EndFill();
                Fail("the fill failed: " + why);
                return;
            }
            IntPtr s = AtmosphereBlock.Ptr(scene);
            var sw = Stopwatch.StartNew();
            if (_fillColour != IntPtr.Zero)
            {
                _pendingColour = LightTest.NewBuffer(_image, s, "cwe_window_colours", 16, _fillColourCount, _fillColour);
                _pendingColourBytes = (long)_fillColourCount * 16;
                _fillColour = IntPtr.Zero;
                _colourCallMs = sw.Elapsed.TotalMilliseconds;
                if (_fillCells != IntPtr.Zero) return;
            }
            else if (_fillCells != IntPtr.Zero)
            {
                _pendingCells = LightTest.NewBuffer(_image, s, "cwe_window_cells", 4, Cells * Cells * WindowZ, _fillCells);
                _fillCells = IntPtr.Zero;
                _cellCallMs = sw.Elapsed.TotalMilliseconds;
            }
            Log.Info($"prt window: fill {_fillColourCount * 16 / 1048576.0:F1} MB colours, {(_pendingCells != IntPtr.Zero ? "cells" : "no cells")}, {_tilesShown?.Count ?? 0} baked tiles: worker {_filling.Result:F1} ms; main thread blocks {_fillMainMs:F1} ms, colour buffer {_colourCallMs:F1} ms, cell buffer {_cellCallMs:F1} ms");
            _filling = null;
            _pendingFrames = 0;
        }

        /// <summary>A fill still out at the end: its blocks go once the worker has stopped writing them.</summary>
        private static void EndFill()
        {
            if (_filling == null) return;
            bool stopped = _filling.IsCompleted;
            if (!stopped) { try { stopped = _filling.Wait(2000); } catch (AggregateException) { stopped = true; } }
            if (stopped) { LightTest.CallRelease(_fillColour); LightTest.CallRelease(_fillCells); }
            else Log.Info("prt window: a fill outlived the end; its blocks stay allocated");
            _filling = null; _fillColour = _fillCells = IntPtr.Zero;
        }

        private static string Near()
        {
            var parts = new string[NearFrames];
            for (int i = 0; i < NearFrames; i++) parts[i] = Recent[(_recentAt + i) % NearFrames].ToString("F1");
            return string.Join(" ", parts);
        }

        private static void Swap(Scene scene)
        {
            var swapClock = Stopwatch.StartNew();
            _swapReleaseMs = 0;
            try { SwapCore(scene); }
            finally { _swapMs = swapClock.Elapsed.TotalMilliseconds; }
        }

        private static void SwapCore(Scene scene)
        {
            _beforeSwap = Near(); _afterSwap = 0;
            IntPtr s = AtmosphereBlock.Ptr(scene);
            IntPtr prt = Marshal.ReadIntPtr(s + PrtObject);
            if (!_swapped)
            {
                // The colour slots shift by one against the engine's cells, so the first swap must carry both.
                _engineColour = Marshal.ReadIntPtr(prt + ColourBuffer); _engineCells = Marshal.ReadIntPtr(prt + CellBuffer);
                _engineDims = ReadInts(prt + Dims); _engineFallback = ReadInts(prt + FallbackCell);
                _engineMin = ReadFloats(prt + BoxMin, 3); _engineMax = ReadFloats(prt + BoxMax, 3);
                _engineSky = ReadFloats(prt + SkyColours, SkyCount * 4);
                Marshal.WriteInt32(prt + Dims, Cells); Marshal.WriteInt32(prt + Dims + 4, Cells); Marshal.WriteInt32(prt + Dims + 8, WindowZ);
                for (int k = 0; k < 3; k++) Marshal.WriteInt32(prt + FallbackCell + 4 * k, FallbackIndex);
                Marshal.WriteIntPtr(prt + ColourBuffer, _pendingColour);
                Marshal.WriteIntPtr(prt + CellBuffer, _pendingCells);
                _swapped = true;
                Log.Info($"prt window: ON, {_file.Probes} probes after {_pendingFrames} frames; the engine's grid kept to restore");
            }
            else
            {
                if (_pendingColour != IntPtr.Zero) { IntPtr old = Marshal.ReadIntPtr(prt + ColourBuffer); Marshal.WriteIntPtr(prt + ColourBuffer, _pendingColour); ReleaseOld(old, _shownColourBytes); }
                if (_pendingCells != IntPtr.Zero) { IntPtr old = Marshal.ReadIntPtr(prt + CellBuffer); Marshal.WriteIntPtr(prt + CellBuffer, _pendingCells); ReleaseOld(old, (long)Cells * Cells * WindowZ * 4); }
            }
            if (_pendingCells != IntPtr.Zero) { MoveBox(prt, _pendingOx, _pendingOy, _pendingOz); _ox = _pendingOx; _oy = _pendingOy; _oz = _pendingOz; }
            if (_pendingColour != IntPtr.Zero) _shownColourBytes = _pendingColourBytes;
            _pendingColour = _pendingCells = IntPtr.Zero;
            _swapInWindow = true;
            if (_captureStem != null && _captureStep == 0) { CaptureShot("_swap0"); _captureStep = 1; }
        }

        /// <summary>InteriorLighting.Apply, an indoor room with its fog_ambient_color: the one-probe grid goes in now if its
        /// buffers exist (built outdoors ahead), else on a later frame (<see cref="IndoorFrame"/>).</summary>
        public static void EnterIndoor(Scene scene, float r, float g, float b)
        {
            _indoorAmbient = new[] { r, g, b };
            _indoorWanted = true;
            IndoorFrame(scene);
        }

        /// <summary>InteriorLighting.Restore: the grid put aside goes back.</summary>
        public static void ExitIndoor(Scene scene)
        {
            _indoorWanted = false;
            try { if (_indoorOn && scene != null) IndoorOff(scene); }
            catch (Exception e) { Log.Info($"prt window: indoor exit: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Every frame indoors (the director's indoor branch): a new ambient (the setting changed) swapped in once its
        /// buffer exists; the grid in once its buffers do; out again if the switch goes off.</summary>
        public static void IndoorFrame(Scene scene)
        {
            if (!_indoorWanted || scene == null) return;
            try
            {
                if (!BattleSettings.LightWindowIndoor || !BakedGi.GridLoaded) { if (_indoorOn) IndoorOff(scene); return; }
                IntPtr s = AtmosphereBlock.Ptr(scene);
                IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
                if (prt == IntPtr.Zero || !LightTest.EngineOk(out IntPtr image)) return;
                BuildIndoor(image, s, IndoorColour());
                if (Ready(_indoorPending))
                {
                    IntPtr old = _indoorColour;
                    _indoorColour = _indoorPending; _indoorBuilt = _indoorPendingFor;
                    _indoorPending = IntPtr.Zero; _indoorPendingFor = null;
                    if (_indoorOn) Marshal.WriteIntPtr(prt + ColourBuffer, _indoorColour);
                    LightTest.CallRelease(old);
                    Log.Info($"prt window: indoor ambient now ({_indoorBuilt[0]:F3}, {_indoorBuilt[1]:F3}, {_indoorBuilt[2]:F3})");
                }
                if (!_indoorOn && Ready(_indoorColour) && Ready(_indoorCells)) IndoorOnNow(prt);
            }
            catch (Exception e) { _indoorWanted = false; Log.Info($"prt window: indoor: {e.GetType().Name}: {e.Message}"); }
        }

        private static bool Ready(IntPtr buffer) => buffer != IntPtr.Zero && Marshal.ReadIntPtr(buffer + WrapperResource) != IntPtr.Zero;

        private static float[] IndoorColour()
        {
            float k = BattleSettings.LightWindowIndoorAmbient;
            return new[] { _indoorAmbient[0] * k, _indoorAmbient[1] * k, _indoorAmbient[2] * k };
        }

        /// <summary>Outdoors at the director's 2 Hz: the buffers built ahead (the default ambient), so a room's first frame is its own.</summary>
        private static void PrebuildIndoor(Scene scene)
        {
            if (!BattleSettings.LightWindowIndoor || _indoorCells != IntPtr.Zero || _failed || !BakedGi.GridLoaded) return;
            try
            {
                IntPtr s = AtmosphereBlock.Ptr(scene);
                if (s == IntPtr.Zero || Marshal.ReadIntPtr(s + PrtObject) == IntPtr.Zero || !LightTest.EngineOk(out IntPtr image)) return;
                BuildIndoor(image, s, IndoorColour());
            }
            catch (Exception e) { Log.Info($"prt window: indoor prebuild: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>One cell (inactive) and one colour slot, which the shader falls back to: every direction the ambient, sky
        /// visibility (w) 0. A colour for a new ambient is made aside and swapped in by <see cref="IndoorFrame"/>.</summary>
        private static void BuildIndoor(IntPtr image, IntPtr s, float[] rgb)
        {
            if (_indoorCells == IntPtr.Zero)
            {
                IntPtr block = LightTest.NewBlock(image, 1);
                IntPtr data = Marshal.ReadIntPtr(block + BlockData);
                for (int i = 0; i < 4; i++) Marshal.WriteInt32(data + 4 * i, 0);
                _indoorCells = LightTest.NewBuffer(image, s, "cwe_indoor_cells", 4, 1, block);
            }
            if (Same(rgb, _indoorBuilt) || Same(rgb, _indoorPendingFor) || _indoorPending != IntPtr.Zero) return;
            var floats = new float[SlotFloats];
            for (int d = 1; d <= 6; d++) { floats[4 * d] = rgb[0]; floats[4 * d + 1] = rgb[1]; floats[4 * d + 2] = rgb[2]; }
            IntPtr cb = LightTest.NewBlock(image, SlotFloats / 4);
            Marshal.Copy(floats, 0, Marshal.ReadIntPtr(cb + BlockData), floats.Length);
            IntPtr buffer = LightTest.NewBuffer(image, s, "cwe_indoor_colours", 16, SlotFloats / 4, cb);
            if (_indoorColour == IntPtr.Zero) { _indoorColour = buffer; _indoorBuilt = rgb; }
            else { _indoorPending = buffer; _indoorPendingFor = rgb; }
            Log.Info($"prt window: indoor grid built, ambient ({rgb[0]:F3}, {rgb[1]:F3}, {rgb[2]:F3})");
        }

        private const int SlotFloats = 28;   // a colour slot: the position, then six directions' rgb + sky visibility

        private static bool Same(float[] a, float[] b) =>
            a != null && b != null && Math.Abs(a[0] - b[0]) < 1e-6f && Math.Abs(a[1] - b[1]) < 1e-6f && Math.Abs(a[2] - b[2]) < 1e-6f;

        private static void IndoorOnNow(IntPtr prt)
        {
            _keptColour = Marshal.ReadIntPtr(prt + ColourBuffer); _keptCells = Marshal.ReadIntPtr(prt + CellBuffer);
            _keptDims = ReadInts(prt + Dims); _keptFallback = ReadInts(prt + FallbackCell);
            _keptMin = ReadFloats(prt + BoxMin, 3); _keptMax = ReadFloats(prt + BoxMax, 3);
            _keptSky = ReadFloats(prt + SkyColours, SkyCount * 4);
            Marshal.WriteIntPtr(prt + ColourBuffer, _indoorColour); Marshal.WriteIntPtr(prt + CellBuffer, _indoorCells);
            for (int k = 0; k < 3; k++)
            {
                // A box nowhere: every point is outside it, so the shader reads the fallback cell (0, 0, 0): inactive, so slot 0.
                Marshal.WriteInt32(prt + Dims + 4 * k, 1); Marshal.WriteInt32(prt + FallbackCell + 4 * k, 0);
                AtmosphereBlock.WriteFloat(prt + BoxMin + 4 * k, IndoorFar); AtmosphereBlock.WriteFloat(prt + BoxMax + 4 * k, IndoorFar + 1f);
            }
            for (int k = 0; k < SkyCount * 4; k++) AtmosphereBlock.WriteFloat(prt + SkyColours + 4 * k, 0f);
            _indoorOn = true;
            Log.Info($"prt window: indoor grid IN ({(_swapped ? "the window's" : "the engine's")} put aside), ambient ({_indoorBuilt[0]:F3}, {_indoorBuilt[1]:F3}, {_indoorBuilt[2]:F3})");
        }

        private static void IndoorOff(Scene scene)
        {
            IntPtr s = AtmosphereBlock.Ptr(scene);
            IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
            _indoorOn = false;
            if (prt == IntPtr.Zero) return;
            Marshal.WriteIntPtr(prt + ColourBuffer, _keptColour); Marshal.WriteIntPtr(prt + CellBuffer, _keptCells);
            for (int k = 0; k < 3; k++)
            {
                Marshal.WriteInt32(prt + Dims + 4 * k, _keptDims[k]); Marshal.WriteInt32(prt + FallbackCell + 4 * k, _keptFallback[k]);
                AtmosphereBlock.WriteFloat(prt + BoxMin + 4 * k, _keptMin[k]); AtmosphereBlock.WriteFloat(prt + BoxMax + 4 * k, _keptMax[k]);
            }
            for (int k = 0; k < SkyCount * 4; k++) AtmosphereBlock.WriteFloat(prt + SkyColours + 4 * k, _keptSky[k]);
            _keptColour = _keptCells = IntPtr.Zero;
            Log.Info("prt window: indoor grid OUT, the grid put aside back");
        }

        private static void Restore(Scene scene)
        {
            IntPtr s = AtmosphereBlock.Ptr(scene);
            IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
            _swapped = false;
            if (prt == IntPtr.Zero) return;
            IntPtr colour = Marshal.ReadIntPtr(prt + ColourBuffer), cells = Marshal.ReadIntPtr(prt + CellBuffer);
            Marshal.WriteIntPtr(prt + ColourBuffer, _engineColour); Marshal.WriteIntPtr(prt + CellBuffer, _engineCells);
            for (int k = 0; k < 3; k++)
            {
                Marshal.WriteInt32(prt + Dims + 4 * k, _engineDims[k]); Marshal.WriteInt32(prt + FallbackCell + 4 * k, _engineFallback[k]);
                AtmosphereBlock.WriteFloat(prt + BoxMin + 4 * k, _engineMin[k]); AtmosphereBlock.WriteFloat(prt + BoxMax + 4 * k, _engineMax[k]);
            }
            for (int k = 0; k < SkyCount * 4; k++) AtmosphereBlock.WriteFloat(prt + SkyColours + 4 * k, _engineSky[k]);
            LightTest.CallRelease(colour); LightTest.CallRelease(cells);
            _engineColour = _engineCells = IntPtr.Zero; _shShown = null; _tilesShown = null;
            Log.Info("prt window: OFF, the engine's grid back");
        }

        private static void ReleasePending()
        {
            LightTest.CallRelease(_pendingColour); LightTest.CallRelease(_pendingCells);
            _pendingColour = _pendingCells = IntPtr.Zero;
        }

        private static void Fail(string why)
        {
            _failed = true;
            Log.Info("prt window: not run: " + why);
        }

        private static bool Read(IntPtr s)
        {
            if (_reading == null)
            {
                string dir = BakedGi.SceneFolder(s);
                string path = dir == null ? null : System.IO.Path.Combine(dir, "prt_window.bin");
                if (path == null || !System.IO.File.Exists(path)) { Fail($"no prt_window.bin in {dir}"); return false; }
                _reading = Task.Run(() => ProbeFile.Read(path));
                return false;
            }
            if (!_reading.IsCompleted) return false;
            if (_reading.IsFaulted) { Fail("prt_window.bin: " + _reading.Exception?.InnerException?.Message); return false; }
            _file = _reading.Result;
            _reading = null;
            Log.Info($"prt window: read {_file.Dx} x {_file.Dy} x {_file.Dz}, {_file.Probes} probes");
            return true;
        }

        /// <summary>The window's first cell, in the file's cells: stays until the camera is Margin cells off its centre, then
        /// the nearest Snap.</summary>
        private static void Origin(Scene scene, out int ox, out int oy, out int oz)
        {
            var at = scene.LastFinalRenderCameraPosition;
            float cx = (at.x - _file.MinX) / _file.SpacingX, cy = (at.y - _file.MinY) / _file.SpacingY, cz = (at.z - _file.MinZ) / _file.SpacingZ;
            bool across = _swapped && Math.Abs(cx - (_ox + Cells / 2)) < Margin && Math.Abs(cy - (_oy + Cells / 2)) < Margin;
            // The camera a third of the way up: the ground below matters more than the sky above.
            bool up = _swapped && Math.Abs(cz - (_oz + WindowZ / 3)) < WindowZ / 4;
            ox = across ? _ox : Snap * (int)Math.Round((cx - Cells / 2) / Snap);
            oy = across ? _oy : Snap * (int)Math.Round((cy - Cells / 2) / Snap);
            oz = up ? _oz : SnapZ * (int)Math.Round((cz - WindowZ / 3) / SnapZ);
        }

        private static void MoveBox(IntPtr prt, int ox, int oy, int oz)
        {
            float x = _file.MinX + ox * _file.SpacingX, y = _file.MinY + oy * _file.SpacingY, z = _file.MinZ + oz * _file.SpacingZ;
            AtmosphereBlock.WriteFloat(prt + BoxMin, x); AtmosphereBlock.WriteFloat(prt + BoxMin + 4, y); AtmosphereBlock.WriteFloat(prt + BoxMin + 8, z);
            AtmosphereBlock.WriteFloat(prt + BoxMax, x + Cells * _file.SpacingX); AtmosphereBlock.WriteFloat(prt + BoxMax + 4, y + Cells * _file.SpacingY);
            AtmosphereBlock.WriteFloat(prt + BoxMax + 8, z + WindowZ * _file.SpacingZ);
        }

        private static void WriteSky(Scene scene, IntPtr prt)
        {
            IntPtr sun = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.SunDirection;
            // The block holds the direction light travels; toward the sun is its negative. Bearing as the pair notes give it.
            double bearing = Math.Atan2(-AtmosphereBlock.ReadFloat(sun), -AtmosphereBlock.ReadFloat(sun + 4)) * 180.0 / Math.PI;
            float[] sky = SkyTable.At(scene.TimeOfDay, (float)bearing);
            // atmo_dusk_sky (R-121 light): at a low sun native's sky table is red in every direction, the sky's own light on the shade too; here its
            // colour goes toward a clear evening sky's (our drawn sky at 18:00: 0.79 : 1 : 1.02), each direction's brightness kept.
            float duskSky = BattleSettings.AtmoDuskSky;
            if (duskSky > 0f)
            {
                double el = Math.Asin(Math.Max(-1.0, Math.Min(1.0, -AtmosphereBlock.ReadFloat(sun + 8)))) * 180.0 / Math.PI;
                float w = el < -1.0 ? 0f : Math.Max(0f, Math.Min(1f, (float)((25.0 - el) / 13.0)));
                w = w * w * (3f - 2f * w) * duskSky;
                for (int d = 0; w > 0f && d < SkyCount; d++)
                {
                    float lum = 0.2126f * sky[d * 3] + 0.7152f * sky[d * 3 + 1] + 0.0722f * sky[d * 3 + 2], k = lum / 0.9568f;
                    sky[d * 3] += (0.79f * k - sky[d * 3]) * w; sky[d * 3 + 1] += (k - sky[d * 3 + 1]) * w; sky[d * 3 + 2] += (1.02f * k - sky[d * 3 + 2]) * w;
                }
            }
            for (int d = 0; d < SkyCount; d++)
                for (int c = 0; c < 3; c++) AtmosphereBlock.WriteFloat(prt + SkyColours + d * SkyStride + c * 4, sky[d * 3 + c]);
        }

        /// <summary>L0, L1y, L1z, L1x, four floats each (rgb and one unused), as the colours read them.</summary>
        private static float[] LiveSh(IntPtr s)
        {
            IntPtr sun = s + AtmosphereBlock.SunDirection;
            // The block holds the direction light travels; toward the sun is its negative.
            float x = -AtmosphereBlock.ReadFloat(sun), y = -AtmosphereBlock.ReadFloat(sun + 4), z = -AtmosphereBlock.ReadFloat(sun + 8);
            float intensity = AtmosphereBlock.ReadFloat(s + SunIntensity);
            var sh = new float[16];
            for (int c = 0; c < 3; c++)
            {
                float l0 = ShScale * intensity * AtmosphereBlock.ReadFloat(s + SunColour + 4 * c);
                sh[c] = l0; sh[4 + c] = -Root3 * y * l0; sh[8 + c] = Root3 * z * l0; sh[12 + c] = -Root3 * x * l0;
            }
            return sh;
        }

        private static bool Changed(float[] a, float[] b)
        {
            if (b == null) return true;
            float size = 1e-4f;
            for (int i = 0; i < a.Length; i++) size = Math.Max(size, Math.Abs(b[i]));
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > ShChange * size) return true;
            return false;
        }

        private static string Text(float[] v)
        {
            var parts = new string[v.Length];
            for (int i = 0; i < v.Length; i++) parts[i] = v[i].ToString("F3");
            return string.Join(",", parts);
        }

        private static int[] ReadInts(IntPtr at) => new[] { Marshal.ReadInt32(at), Marshal.ReadInt32(at + 4), Marshal.ReadInt32(at + 8) };

        private static float[] ReadFloats(IntPtr at, int n)
        {
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = AtmosphereBlock.ReadFloat(at + 4 * i);
            return v;
        }

        /// <summary>prt_window.bin (tools/world/prt_window.py).</summary>
        private sealed class ProbeFile
        {
            private const int OpenFloats = 96, ProbeFloats = 99, OutFloats = 28, WAt = 3, TAt = 9, StaticAt = 81;
            public int Dx, Dy, Dz, Probes;
            public float SpacingX, SpacingY, SpacingZ, MinX, MinY, MinZ;
            private float[] _open, _probes;
            private int[] _packed;

            public static ProbeFile Read(string path)
            {
                using (var r = new BinaryReader(System.IO.File.OpenRead(path)))
                {
                    if (r.ReadInt32() != 0x57455743 || r.ReadInt32() != 1) throw new InvalidDataException("not a version 1 file");
                    var f = new ProbeFile { Dx = r.ReadInt32(), Dy = r.ReadInt32(), Dz = r.ReadInt32() };
                    f.SpacingX = r.ReadSingle(); f.SpacingY = r.ReadSingle(); f.SpacingZ = r.ReadSingle();
                    f.MinX = r.ReadSingle(); f.MinY = r.ReadSingle(); f.MinZ = r.ReadSingle();
                    f.Probes = r.ReadInt32();
                    f._open = Floats(r, OpenFloats);
                    f._packed = new int[f.Dx * f.Dy * f.Dz];
                    Buffer.BlockCopy(r.ReadBytes(f._packed.Length * 4), 0, f._packed, 0, f._packed.Length * 4);
                    f._probes = Floats(r, f.Probes * ProbeFloats);
                    return f;
                }
            }

            private static float[] Floats(BinaryReader r, int n)
            {
                var v = new float[n];
                Buffer.BlockCopy(r.ReadBytes(n * 4), 0, v, 0, n * 4);
                return v;
            }

            private float[] _colours;

            /// <summary>The floats of the last <see cref="Colours"/>; its array can be longer.</summary>
            public int ColourFloats { get; private set; }
            /// <summary>Tests: the last <see cref="Colours"/> (reused by the next; read only while the window is idle).</summary>
            public float[] Shown => _colours;
            /// <summary>Tests: the file's packed cell at grid cell (x, y, z), 0 outside the file or inactive.</summary>
            public int PackedAt(int x, int y, int z) => x < 0 || y < 0 || z < 0 || x >= Dx || y >= Dy || z >= Dz ? 0 : _packed[Dz * (x + Dx * y) + z];

            /// <summary>The whole colour buffer: slot 0 the open-sky probe, the file's, then the baked tiles'. On a worker.</summary>
            public float[] Colours(float[] sh, float multiplier, List<ProbeTiles.Tile_> tiles, int tileSlots, float openSide = 1f)
            {
                // Reused while it fits: a new one for every swap is 20 MB of large-object heap every few seconds.
                ColourFloats = (Probes + 1 + tileSlots) * OutFloats;
                if (_colours == null || _colours.Length < ColourFloats) _colours = new float[ColourFloats + ColourFloats / 4];
                float[] o = _colours;
                Probe(_open, -WAt, sh, multiplier, o, 0);
                if (openSide < 1f)   // light_open_side_pct: the open slot's sideways faces, sky visibility and bounce
                    for (int d = 0; d < 4; d++)
                        for (int c = 0; c < 4; c++) o[4 * (d + 1) + c] *= openSide;
                for (int i = 0; i < Probes; i++)
                {
                    int at = i * ProbeFloats;
                    o[(i + 1) * OutFloats] = _probes[at]; o[(i + 1) * OutFloats + 1] = _probes[at + 1]; o[(i + 1) * OutFloats + 2] = _probes[at + 2];
                    Probe(_probes, at, sh, multiplier, o, (i + 1) * OutFloats);
                }
                if (tiles != null)
                    foreach (ProbeTiles.Tile_ t in tiles)
                        for (int i = 0; i < t.Probes; i++)
                        {
                            int at = i * ProbeFloats, to = (t.Slot + i) * OutFloats;
                            o[to] = t.Data[at]; o[to + 1] = t.Data[at + 1]; o[to + 2] = t.Data[at + 2];
                            Probe(t.Data, at, sh, multiplier, o, to);
                        }
                return o;
            }

            private static void Probe(float[] p, int at, float[] sh, float multiplier, float[] o, int to)
            {
                for (int d = 0; d < 6; d++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        float sum = 0f;
                        for (int k = 0; k < 4; k++)
                        {
                            float v = p[at + TAt + (d * 4 + k) * 3 + c] * sh[k * 4 + c];
                            if (v > 0f) sum += v;
                        }
                        o[to + 4 * (d + 1) + c] = p[at + StaticAt + d * 3 + c] + 2f * multiplier * sum;
                    }
                    o[to + 4 * (d + 1) + 3] = p[at + WAt + d];
                }
            }

            /// <summary>The share of a square's cell columns holding at least one of the file's probes.</summary>
            public float Cover(float x0, float y0, float size)
            {
                int cx0 = (int)Math.Floor((x0 - MinX) / SpacingX), cy0 = (int)Math.Floor((y0 - MinY) / SpacingY);
                int nx = (int)Math.Round(size / SpacingX), ny = (int)Math.Round(size / SpacingY), held = 0;
                for (int y = Math.Max(0, cy0); y < Math.Min(Dy, cy0 + ny); y++)
                    for (int x = Math.Max(0, cx0); x < Math.Min(Dx, cx0 + nx); x++)
                    {
                        int at = Dz * (x + Dx * y);
                        for (int z = 0; z < Dz; z++)
                            if (_packed[at + z] != 0) { held++; break; }
                    }
                return held / (float)(nx * ny);
            }

            public bool Overlaps(int ox, int oy) => ox < Dx && oy < Dy && ox + Cells > 0 && oy + Cells > 0;

            /// <summary>The window's cells, the shader's order. The Border rows stay empty: the fallback cell's neighbourhood.</summary>
            public void FillCells(IntPtr data, int ox, int oy, int oz, List<ProbeTiles.Tile_> tiles)
            {
                RtlZeroMemory(data, (UIntPtr)(uint)(Cells * Cells * WindowZ * 4));
                bool[] hole = Holes(ox, oy);
                int z0 = Math.Max(0, -oz), run = Math.Min(WindowZ - z0, Dz - (z0 + oz));
                for (int y = Border; y < Cells; y++)
                {
                    int fy = y + oy;
                    if (fy < 0 || fy >= Dy) continue;
                    for (int x = Border; x < Cells; x++)
                    {
                        int fx = x + ox;
                        if (fx < 0 || fx >= Dx || (hole != null && hole[x + Cells * y])) continue;
                        if (run > 0) Marshal.Copy(_packed, Dz * (fx + Dx * fy) + z0 + oz, data + 4 * (WindowZ * (x + Cells * y) + z0), run);
                    }
                }
                if (tiles == null) return;
                const int Active = int.MinValue, NoVisibility = 0xFFF << 19;
                foreach (ProbeTiles.Tile_ t in tiles)
                    for (int i = 0; i < t.Probes; i++)
                    {
                        int cx = t.Cells[i * 3], cy = t.Cells[i * 3 + 1], cz = t.Cells[i * 3 + 2];
                        int x = cx - ox, y = cy - oy, z = cz - oz;
                        if (x < Border || y < Border || x >= Cells || y >= Cells || z < 0 || z >= WindowZ) continue;
                        if (t.Native && hole != null && hole[x + Cells * y]) continue;
                        // The first to write a cell keeps it: the file's probes, then native's tiles, then the baked ones.
                        IntPtr cell = data + 4 * (z + WindowZ * (x + Cells * y));
                        if (Marshal.ReadInt32(cell) != 0) continue;
                        Marshal.WriteInt32(cell, (t.Slot + i) | NoVisibility | Active);
                    }
                if (!BattleSettings.LightTileFill) return;
                // light_tile_fill, a second pass so every probe's own cell is written first: a baked probe stands on even cells
                // (ProbeTiles' lattice; ox and oz are multiples of the snap, so even here too) and takes the rest of its block.
                foreach (ProbeTiles.Tile_ t in tiles)
                {
                    if (t.Native) continue;   // native's tiles hold every cell of the lattice already
                    for (int i = 0; i < t.Probes; i++)
                    {
                        int x = t.Cells[i * 3] - ox, y = t.Cells[i * 3 + 1] - oy, z = t.Cells[i * 3 + 2] - oz;
                        if (x < Border || y < Border || x >= Cells || y >= Cells || z < 0 || z >= WindowZ) continue;
                        int value = (t.Slot + i) | NoVisibility | Active;
                        for (int b = 1; b < 8; b++)
                        {
                            int bx = x + (b & 1), by = y + ((b >> 1) & 1), bz = z + (b >> 2);
                            if (bx >= Cells || by >= Cells || bz >= WindowZ) continue;
                            IntPtr cell = data + 4 * (bz + WindowZ * (bx + Cells * by));
                            if (Marshal.ReadInt32(cell) == 0) Marshal.WriteInt32(cell, value);
                        }
                    }
                }
            }

            /// <summary>The window's columns inside something placed in play: native's probes there don't know it. Null with nothing placed.</summary>
            private bool[] Holes(int ox, int oy)
            {
                float[] holes = ProbeTiles.Holes;
                if (holes.Length == 0) return null;
                var hole = new bool[Cells * Cells];
                for (int h = 0; h + 2 < holes.Length; h += 3)
                {
                    float cx = (holes[h] - MinX) / SpacingX - ox, cy = (holes[h + 1] - MinY) / SpacingY - oy, rx = holes[h + 2] / SpacingX, ry = holes[h + 2] / SpacingY;
                    for (int y = Math.Max(0, (int)Math.Floor(cy - ry)); y <= Math.Min(Cells - 1, (int)Math.Ceiling(cy + ry)); y++)
                        for (int x = Math.Max(0, (int)Math.Floor(cx - rx)); x <= Math.Min(Cells - 1, (int)Math.Ceiling(cx + rx)); x++)
                        {
                            float dx = (x + 0.5f - cx) / rx, dy = (y + 0.5f - cy) / ry;
                            if (dx * dx + dy * dy <= 1f) hole[x + Cells * y] = true;
                        }
                }
                return hole;
            }

            [DllImport("kernel32", EntryPoint = "RtlZeroMemory")] private static extern void RtlZeroMemory(IntPtr at, UIntPtr bytes);
        }
    }

    /// <summary>
    /// The probes' sky colours from native's own fetch, by hour (Loads 6 and 7's shot notes: the campaign's field-battle atmosphere,
    /// the same across battle scenes apart from the sideways faces turning with the sun). Faces +X, +Y, -X, -Y, down, up.
    /// The sideways faces are stored at the bearing they were measured at and turned by mean + first and second harmonic:
    /// 16 of 223 at worst against the other three scenes at 9:00.
    /// </summary>
    internal static class SkyTable
    {
        private struct Hour { public float At, Bearing; public float[] Faces, Up; }

        private static readonly Hour[] Hours =
        {
            new Hour { At = 0f, Bearing = 300f, Up = new[] { 0.331f, 0.305f, 0.314f },
                       Faces = new[] { 0.428f, 0.392f, 0.399f, 0.705f, 0.583f, 0.482f, 0.591f, 0.476f, 0.364f, 0.342f, 0.305f, 0.292f } },
            new Hour { At = 6f, Bearing = 93f, Up = new[] { 16.977f, 12.190f, 12.269f },
                       Faces = new[] { 50.566f, 25.545f, 14.357f, 17.075f, 15.622f, 17.718f, 8.024f, 10.958f, 15.466f, 17.909f, 12.826f, 12.726f } },
            new Hour { At = 9f, Bearing = 98f, Up = new[] { 104.580f, 160.206f, 206.467f },
                       Faces = new[] { 96.601f, 147.157f, 194.628f, 84.058f, 130.770f, 169.422f, 74.256f, 115.709f, 148.989f, 107.794f, 167.540f, 219.971f } },
            new Hour { At = 12f, Bearing = 101f, Up = new[] { 68.629f, 84.667f, 113.872f },
                       Faces = new[] { 113.580f, 131.388f, 160.862f, 79.119f, 94.872f, 120.754f, 52.996f, 67.002f, 91.561f, 69.912f, 84.801f, 109.619f } },
            new Hour { At = 15f, Bearing = 98f, Up = new[] { 104.580f, 160.206f, 206.467f },
                       Faces = new[] { 96.601f, 147.157f, 194.628f, 84.058f, 130.770f, 169.422f, 74.256f, 115.709f, 148.989f, 107.794f, 167.540f, 219.971f } },
            new Hour { At = 18f, Bearing = 93f, Up = new[] { 16.977f, 12.190f, 12.269f },
                       Faces = new[] { 50.566f, 25.545f, 14.357f, 17.075f, 15.622f, 17.718f, 8.024f, 10.958f, 15.466f, 17.909f, 12.826f, 12.726f } },
            new Hour { At = 21f, Bearing = 280f, Up = new[] { 0.268f, 0.257f, 0.287f },
                       Faces = new[] { 0.343f, 0.324f, 0.356f, 0.532f, 0.453f, 0.405f, 0.498f, 0.425f, 0.353f, 0.281f, 0.260f, 0.269f } },
        };

        /// <summary>18 values: six faces, rgb.</summary>
        public static float[] At(float hour, float bearing)
        {
            int after = 0;
            while (after < Hours.Length && Hours[after].At <= hour) after++;
            Hour b = Hours[after % Hours.Length], a = Hours[(after + Hours.Length - 1) % Hours.Length];
            float span = ((b.At - a.At) % 24f + 24f) % 24f, into = ((hour - a.At) % 24f + 24f) % 24f;
            float t = span > 0f ? into / span : 0f;
            var o = new float[18];
            Turn(a, bearing, 1f - t, o);
            Turn(b, bearing, t, o);
            return o;
        }

        private static void Turn(Hour h, float bearing, float weight, float[] o)
        {
            for (int c = 0; c < 3; c++)
            {
                float px = h.Faces[c], py = h.Faces[3 + c], nx = h.Faces[6 + c], ny = h.Faces[9 + c];
                float mean = (px + py + nx + ny) / 4f, cos = (px - nx) / 2f, sin = (py - ny) / 2f, second = (px - py + nx - ny) / 4f;
                for (int f = 0; f < 4; f++)
                {
                    double a = (f * 90f + bearing - h.Bearing) * Math.PI / 180.0;
                    o[f * 3 + c] += weight * (mean + cos * (float)Math.Cos(a) + sin * (float)Math.Sin(a) + second * (float)Math.Cos(2 * a));
                }
                o[15 + c] += weight * h.Up[c];
            }
        }
    }
}
