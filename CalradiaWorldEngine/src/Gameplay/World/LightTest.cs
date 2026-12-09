using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The window grid's experiments (tools/design/LIGHTING_OWN_BAKER.md E2, E3), on a grid BakedGi has loaded. Polled at the
    /// director's 2 Hz; each key acts when its value changes, so a pair shot's set=key=value runs it. All 0 = nothing runs.
    /// - light_test_box_cells n: only the box moves n cells along x (+0x1F0, +0x200). The light should slide: proves the box
    ///   is read every frame.
    /// - light_test_step_cells n: a real window step. A new cell buffer shifted n cells, the box and fallback moved to match,
    ///   so the light must stay where it is. 0 goes back.
    /// - light_test_flat 1: a new colour buffer with the probes' own positions and open sky (no bounce); above 1, that w x n %;
    ///   0 restores the original.
    /// - light_test_create_mb n: an immutable buffer of n MB is created, timed, and released, unused.
    /// Each logs the call's ms, whether creation ran on another thread, the frames until the resource existed, and the worst
    /// frame around it.
    /// - light_test_step_cycle n (E3b): steps n cells and back every 6 s on its own, so a step's frames can be read with no
    ///   shot or camera move near them.
    /// - light_test_sky_log 1 (E1b): logs the probes' sky colours and what feeds them whenever they change.
    /// - light_test_sky_hold 1 (E1b): keeps writing the brightest sky colours seen so far to the object, at 2 Hz, over the
    ///   read-back. 0 stops; the next environment refresh then puts the engine's own back.
    /// </summary>
    internal static class LightTest
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32", EntryPoint = "RtlZeroMemory")] private static extern void ZeroMemory(IntPtr at, UIntPtr bytes);

        // rglMemory_block of count float4 (rcx unused). Fields: +0x10 data, +0x1C bytes.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr BlockFn(IntPtr unused, out IntPtr block, int float4Count);
        // create_gpu_buffer's wrapper (rcx unused): off the device's thread it queues the creation and returns at once.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr BufferFn(IntPtr unused, out IntPtr buffer, int memoryGroup, IntPtr name, int flags, int usage, int format, int stride, int count, IntPtr block, byte pooled, int align);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x9e0f0, 0x387210, 0xd9a130 };
        private const int BlockRva = 0x387210, BufferRva = 0x9E0F0, DeviceThreadSlot = 0xD9A130;
        private static readonly byte[] BlockBytes = { 0x4C, 0x8B, 0xDC, 0x56, 0x57, 0x41, 0x56, 0x48, 0x81, 0xEC, 0xB0, 0x00, 0x00, 0x00, 0x48 };
        private static readonly byte[] BufferBytes = { 0x40, 0x55, 0x56, 0x57, 0x41, 0x54, 0x41, 0x55, 0x41, 0x56, 0x41, 0x57, 0x48, 0x8D, 0xAC };
        // The flags the loader passes: SRV bind | structured; usage 1 = immutable.
        private const int StructuredSrv = 0x41, UsageImmutable = 1, SceneMemoryGroup = 0xC0;
        // The PRT object (scene+0x5A8).
        private const int PrtObject = 0x5A8, ColourBuffer = 0x1C8, CellBuffer = 0x1D0, Dims = 0x1E4, BoxMin = 0x1F0, BoxMax = 0x200, Spacing = 0x210, FallbackCell = 0x238;
        private const int WrapperResource = 0x10, BlockData = 0x10, Release = 0x38;
        // Six float4, written only by the FETCHSKY read-back (0x384C90), copied to the view every frame (0x386580).
        private const int SkyColours = 0x244, SkyStride = 0x10, SkyCount = 6;
        // The sun's SH the colours were computed with, and the field 0x384B50 copies it from before a load (writer not traced).
        private const int ShAtLoad = 0x90, ShLive = 0x338, ShCount = 4;
        // The fetch's inputs: clamp limit 2 x (a + b), target exposure, prt_multiplier; the global probe's list and index,
        // and on the probe the gate (0x3834E3) and the state machine.
        private const int ClampA = 0x34A4, ClampB = 0x34A0, TargetExposure = 0x35E4, PrtMultiplier = 0x77C;
        private const int ProbeList = 0x99590, ProbeIndex = 0x995B0, ProbeGate = 0x148, ProbeState = 0x4C;

        private static int _box, _step, _flat, _create, _cyclePolls;
        private const int CyclePolls = 12;   // 6 s at the director's 2 Hz: the frame watch's 3 s fit inside
        private static float[] _min, _max;
        private static int _fallbackX = int.MinValue;
        private static IntPtr _originalColour;
        private static GridFile _file;

        // A buffer on its way: swapped in (or released) once its resource exists.
        private static IntPtr _pending;
        private static int _pendingField, _pendingFrames;
        private static string _pendingNote;
        private static Action _onSwap;
        // The frame watch around an action.
        private static readonly Stopwatch Frames = new Stopwatch();
        private static double _worst, _sum, _watch;
        private static int _count;
        private static string _skyLast;
        private static float[] _skyBrightest;
        private static float _skyBrightestLuma;
        private static bool _skyHolding;
        public static bool Active { get; private set; }

        public static void Reset()
        {
            _box = _step = _flat = _create = _cyclePolls = 0; _min = _max = null; _fallbackX = int.MinValue; _originalColour = IntPtr.Zero; _file = null;
            _pending = IntPtr.Zero; _onSwap = null; Active = false;
            _skyLast = null; _skyBrightest = null; _skyBrightestLuma = 0f; _skyHolding = false;
        }

        /// <summary>The director's 2 Hz.</summary>
        public static void Poll(Scene scene)
        {
            if (BattleSettings.LightTestSkyLog != 0 || BattleSettings.LightTestSkyHold != 0) Sky(scene);
            int cycle = BattleSettings.LightTestStepCycle;
            if (cycle != 0) _cyclePolls++;
            int box = BattleSettings.LightTestBoxCells, step = cycle != 0 ? (_cyclePolls / CyclePolls % 2 == 1 ? cycle : 0) : BattleSettings.LightTestStepCells, flat = BattleSettings.LightTestFlat, create = BattleSettings.LightTestCreateMb;
            if (box == _box && step == _step && flat == _flat && create == _create) return;
            if (_pending != IntPtr.Zero) return;   // one at a time: the change is seen again next poll
            try
            {
                IntPtr s = AtmosphereBlock.Ptr(scene), image = GetModuleHandle("TaleWorlds.Native.dll");
                IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
                if (prt == IntPtr.Zero || image == IntPtr.Zero || !EngineMap.All(out _, CanonSites)
                    || !Matches(EngineMap.Must(BlockRva), BlockBytes) || !Matches(EngineMap.Must(BufferRva), BufferBytes))
                {
                    Log.Info("light test: not run, other engine build or no PRT object");
                    _box = box; _step = step; _flat = flat; _create = create;
                    return;
                }
                if (_min == null)
                {
                    _min = ReadFloats(prt + BoxMin); _max = ReadFloats(prt + BoxMax); _fallbackX = Marshal.ReadInt32(prt + FallbackCell);
                }
                if (box != _box) { _box = box; MoveBox(prt, box + _step); Log.Info($"light test: box moved {box} cells"); }
                else if (step != _step) { _step = step; Step(scene, image, s, prt, step); }
                else if (flat != _flat) { _flat = flat; Flat(scene, image, s, prt, flat); }
                else if (create != _create) { _create = create; if (create > 0) Create(image, s, create); }
            }
            catch (Exception e) { Log.Info($"light test: failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Every frame while a test is under way (the director's tick, between frames on the main thread).</summary>
        public static void Frame(Scene scene)
        {
            double ms = Frames.Elapsed.TotalMilliseconds;
            Frames.Restart();
            _worst = Math.Max(_worst, ms); _sum += ms; _count++; _watch += ms;
            if (_pending != IntPtr.Zero)
            {
                _pendingFrames++;
                if (Marshal.ReadIntPtr(_pending + WrapperResource) != IntPtr.Zero || _pendingFrames > 600)
                {
                    bool ok = _pendingFrames <= 600;
                    IntPtr s = AtmosphereBlock.Ptr(scene);
                    IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
                    Log.Info($"light test: {_pendingNote}: resource {(ok ? "there" : "NEVER there")} after {_pendingFrames} frames");
                    if (_pendingField != 0 && ok && prt != IntPtr.Zero)
                    {
                        IntPtr old = Marshal.ReadIntPtr(prt + _pendingField);
                        Marshal.WriteIntPtr(prt + _pendingField, _pending);
                        if (_pendingField == ColourBuffer && _originalColour == IntPtr.Zero) _originalColour = old;   // kept to restore
                        else CallRelease(old);
                        _onSwap?.Invoke();
                    }
                    else CallRelease(_pending);
                    _pending = IntPtr.Zero; _onSwap = null;
                    _watch = 0;   // the watch runs on past the swap
                }
            }
            else if (_watch > 3000)
            {
                Log.Info($"light test: frames since the action: worst {_worst:F1} ms, mean {_sum / Math.Max(1, _count):F1} ms over {_count}");
                Active = false;
            }
        }

        /// <summary>The probes' sky colours and prt_multiplier as text, for the pair harness's shot notes (both halves).</summary>
        public static string SkyColoursText(Scene scene)
        {
            IntPtr s = AtmosphereBlock.Ptr(scene), image = GetModuleHandle("TaleWorlds.Native.dll");
            if (s == IntPtr.Zero || image == IntPtr.Zero || !EngineMap.All(out _, CanonSites)) return "unread";
            string multiplier = $"prt_multiplier {AtmosphereBlock.ReadFloat(s + PrtMultiplier):F3}";
            IntPtr prt = Marshal.ReadIntPtr(s + PrtObject);
            if (prt == IntPtr.Zero) return $"no probe object, {multiplier}";
            var text = new StringBuilder();
            for (int d = 0; d < SkyCount; d++)
                text.Append($" {AtmosphereBlock.ReadFloat(prt + SkyColours + d * SkyStride):F3},{AtmosphereBlock.ReadFloat(prt + SkyColours + d * SkyStride + 4):F3},{AtmosphereBlock.ReadFloat(prt + SkyColours + d * SkyStride + 8):F3}");
            for (int k = 0; k < ShCount; k++)
                text.Append($" shload {Floats(prt + ShAtLoad + k * SkyStride)} shlive {Floats(prt + ShLive + k * SkyStride)}");
            return $"sky{text}; {multiplier}, sky brightness {AtmosphereBlock.ReadFloat(s + ClampA):F3}, sun {AtmosphereBlock.ReadFloat(s + ClampB):F3}, target exposure {AtmosphereBlock.ReadFloat(s + TargetExposure):F2}";
        }

        private static string Floats(IntPtr at) => $"{AtmosphereBlock.ReadFloat(at):F4},{AtmosphereBlock.ReadFloat(at + 4):F4},{AtmosphereBlock.ReadFloat(at + 8):F4},{AtmosphereBlock.ReadFloat(at + 12):F4}";

        /// <summary>E1b: reads the sky colours, logs a change, tracks the brightest, and holds them when asked.</summary>
        private static void Sky(Scene scene)
        {
            try
            {
                IntPtr s = AtmosphereBlock.Ptr(scene), image = GetModuleHandle("TaleWorlds.Native.dll");
                IntPtr prt = s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + PrtObject);
                if (prt == IntPtr.Zero || image == IntPtr.Zero || !EngineMap.All(out _, CanonSites)) return;
                bool hold = BattleSettings.LightTestSkyHold != 0;
                var now = new float[SkyCount * 3];
                float luma = 0f;
                var text = new StringBuilder();
                for (int d = 0; d < SkyCount; d++)
                {
                    for (int c = 0; c < 3; c++) now[d * 3 + c] = AtmosphereBlock.ReadFloat(prt + SkyColours + d * SkyStride + c * 4);
                    luma += 0.2126f * now[d * 3] + 0.7152f * now[d * 3 + 1] + 0.0722f * now[d * 3 + 2];
                    text.Append($" {now[d * 3]:F3},{now[d * 3 + 1]:F3},{now[d * 3 + 2]:F3}");
                }
                if (!_skyHolding && luma > _skyBrightestLuma) { _skyBrightestLuma = luma; _skyBrightest = now; }
                int index = Marshal.ReadInt32(s + ProbeIndex), gate = -1, state = -1;
                IntPtr list = Marshal.ReadIntPtr(s + ProbeList);
                IntPtr probe = index >= 0 && list != IntPtr.Zero ? Marshal.ReadIntPtr(list + index * 8) : IntPtr.Zero;
                if (probe != IntPtr.Zero) { gate = Marshal.ReadByte(probe + ProbeGate); state = Marshal.ReadInt32(probe + ProbeState); }
                string line = $"sky{text}; clamp 2 x ({AtmosphereBlock.ReadFloat(s + ClampA):F3} + {AtmosphereBlock.ReadFloat(s + ClampB):F3}), target exposure {AtmosphereBlock.ReadFloat(s + TargetExposure):F2}, " +
                              $"prt_multiplier {AtmosphereBlock.ReadFloat(s + PrtMultiplier):F2}, probe {index} gate {gate} state {state}, time of day {scene.TimeOfDay:F2}, hold {(hold ? 1 : 0)}, box x {AtmosphereBlock.ReadFloat(prt + BoxMin):F1}..{AtmosphereBlock.ReadFloat(prt + BoxMax):F1}, fallback x {Marshal.ReadInt32(prt + FallbackCell)}";
                if (line != _skyLast) { _skyLast = line; Log.Info($"light test: {line}"); }
                if (hold && _skyBrightest != null)
                {
                    if (!_skyHolding) Log.Info($"light test: holding the brightest sky colours seen, luma sum {_skyBrightestLuma:F3}");
                    for (int d = 0; d < SkyCount; d++)
                        for (int c = 0; c < 3; c++) AtmosphereBlock.WriteFloat(prt + SkyColours + d * SkyStride + c * 4, _skyBrightest[d * 3 + c]);
                }
                _skyHolding = hold;
            }
            catch (Exception e) { Log.Info($"light test: sky failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>This engine build, with the two buffer functions where they should be.</summary>
        internal static bool EngineOk(out IntPtr image)
        {
            image = GetModuleHandle("TaleWorlds.Native.dll");
            return image != IntPtr.Zero && EngineMap.All(out _, CanonSites)
                   && Matches(EngineMap.Must(BlockRva), BlockBytes) && Matches(EngineMap.Must(BufferRva), BufferBytes);
        }

        private static void StartWatch()
        {
            _worst = _sum = _watch = 0; _count = 0; _pendingFrames = 0; Frames.Restart(); Active = true;
        }

        private static void MoveBox(IntPtr prt, int cells)
        {
            float d = cells * AtmosphereBlock.ReadFloat(prt + Spacing);
            AtmosphereBlock.WriteFloat(prt + BoxMin, _min[0] + d);
            AtmosphereBlock.WriteFloat(prt + BoxMax, _max[0] + d);
        }

        /// <summary>A real step: cell (x) of the new buffer is cell (x + n) of the file's, the box n cells on. The light must
        /// not move; the fallback index follows it.</summary>
        private static void Step(Scene scene, IntPtr image, IntPtr s, IntPtr prt, int n)
        {
            GridFile f = File(s);
            if (f == null) { Log.Info("light test: step not run, no grid file"); return; }
            int dx = f.Dx, dy = f.Dy, dz = f.Dz, cells = dx * dy * dz;
            var sw = Stopwatch.StartNew();
            IntPtr block = NewBlock(image, (cells + 3) / 4);
            IntPtr data = Marshal.ReadIntPtr(block + BlockData);
            ZeroMemory(data, (UIntPtr)(uint)(cells * 4));
            var row = new int[dz];
            for (int y = 0; y < dy; y++)
                for (int x = 0; x < dx; x++)
                {
                    int from = x + n;
                    if (from < 0 || from >= dx) continue;
                    Array.Copy(f.Packed, dz * (from + dx * y), row, 0, dz);
                    Marshal.Copy(row, 0, data + 4 * dz * (x + dx * y), dz);
                }
            double fill = sw.Elapsed.TotalMilliseconds;
            StartWatch();
            sw.Restart();
            IntPtr buffer = NewBuffer(image, s, "light_test_cells", 4, cells, block);
            double call = sw.Elapsed.TotalMilliseconds;
            Log.Info($"light test: step {n}: {cells * 4 / 1048576.0:F1} MB cell buffer, filled in {fill:F1} ms, create call {call:F2} ms, {ThreadNote(image)}");
            Queue(buffer, CellBuffer, $"step {n}", () => { MoveBox(prt, n + _box); Marshal.WriteInt32(prt + FallbackCell, _fallbackX - n); });
        }

        /// <summary>A colour buffer swap: the file's positions, open sky in w, no bounce. Off puts the original back.</summary>
        private static void Flat(Scene scene, IntPtr image, IntPtr s, IntPtr prt, int percent)
        {
            if (percent == 0)
            {
                if (_originalColour == IntPtr.Zero) return;
                IntPtr now = Marshal.ReadIntPtr(prt + ColourBuffer);
                Marshal.WriteIntPtr(prt + ColourBuffer, _originalColour);
                _originalColour = IntPtr.Zero;
                CallRelease(now);
                Log.Info("light test: flat off, the original colours back");
                return;
            }
            GridFile f = File(s);
            if (f == null) { Log.Info("light test: flat not run, no grid file"); return; }
            int active = f.Positions.Length / 3, count = active * 7;
            var sw = Stopwatch.StartNew();
            IntPtr block = NewBlock(image, count);
            IntPtr data = Marshal.ReadIntPtr(block + BlockData);
            ZeroMemory(data, (UIntPtr)(uint)(count * 16));
            var probe = new float[28];
            // +X, +Y, -X, -Y, down, up: w as an open field's probe has it.
            float[] w = { 0.5f, 0.5f, 0.5f, 0.5f, 0f, 1f };
            float scale = percent > 1 ? percent / 100f : 1f;
            for (int d = 0; d < 6; d++) probe[4 * (d + 1) + 3] = w[d] * scale;
            for (int i = 0; i < active; i++)
            {
                probe[0] = f.Positions[3 * i]; probe[1] = f.Positions[3 * i + 1]; probe[2] = f.Positions[3 * i + 2];
                Marshal.Copy(probe, 0, data + 112 * i, 28);
            }
            double fill = sw.Elapsed.TotalMilliseconds;
            StartWatch();
            sw.Restart();
            IntPtr buffer = NewBuffer(image, s, "light_test_colours", 16, count, block);
            double call = sw.Elapsed.TotalMilliseconds;
            Log.Info($"light test: flat w x {scale:F2}: {count * 16 / 1048576.0:F1} MB colour buffer, filled in {fill:F1} ms, create call {call:F2} ms, {ThreadNote(image)}");
            Queue(buffer, ColourBuffer, "flat", null);
        }

        /// <summary>Timing only: an immutable buffer of mb MB, released when it exists.</summary>
        private static void Create(IntPtr image, IntPtr s, int mb)
        {
            int count = mb * 65536;
            var sw = Stopwatch.StartNew();
            IntPtr block = NewBlock(image, count);
            ZeroMemory(Marshal.ReadIntPtr(block + BlockData), (UIntPtr)(uint)(count * 16));
            double fill = sw.Elapsed.TotalMilliseconds;
            StartWatch();
            sw.Restart();
            IntPtr buffer = NewBuffer(image, s, "light_test_timing", 16, count, block);
            double call = sw.Elapsed.TotalMilliseconds;
            Log.Info($"light test: create {mb} MB: filled in {fill:F1} ms, create call {call:F2} ms, {ThreadNote(image)}");
            Queue(buffer, 0, $"create {mb} MB", null);
        }

        private static void Queue(IntPtr buffer, int field, string note, Action onSwap)
        {
            _pending = buffer; _pendingField = field; _pendingNote = note; _onSwap = onSwap; _pendingFrames = 0;
        }

        internal static IntPtr NewBlock(IntPtr image, int float4Count)
        {
            Marshal.GetDelegateForFunctionPointer<BlockFn>(EngineMap.Must(BlockRva))(IntPtr.Zero, out IntPtr block, float4Count);
            return block;
        }

        /// <summary>The loader's own call; the wrapper takes its own reference on the block, ours goes.</summary>
        internal static IntPtr NewBuffer(IntPtr image, IntPtr s, string name, int stride, int count, IntPtr block)
        {
            IntPtr text = Marshal.StringToHGlobalAnsi(name), nameObject = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.WriteIntPtr(nameObject, IntPtr.Zero);
                Marshal.WriteIntPtr(nameObject + 8, text);   // 0x79400 reads only the C string at +8
                Marshal.GetDelegateForFunctionPointer<BufferFn>(EngineMap.Must(BufferRva))(IntPtr.Zero, out IntPtr buffer, Marshal.ReadInt32(s + SceneMemoryGroup), nameObject,
                    StructuredSrv, UsageImmutable, 0, stride, count, block, 1, 1);
                CallRelease(block);
                return buffer;
            }
            finally { Marshal.FreeHGlobal(nameObject); Marshal.FreeHGlobal(text); }
        }

        private static string ThreadNote(IntPtr image)
        {
            IntPtr a = Marshal.ReadIntPtr(EngineMap.Must(DeviceThreadSlot));
            a = a == IntPtr.Zero ? a : Marshal.ReadIntPtr(a + 8);
            a = a == IntPtr.Zero ? a : Marshal.ReadIntPtr(a + 8);
            if (a == IntPtr.Zero) return "device thread unknown";
            return (uint)Marshal.ReadInt32(a + 0x48) == GetCurrentThreadId() ? "created on this thread (not deferred)" : "deferred to the device thread";
        }

        internal static void CallRelease(IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj) + Release);
            Marshal.GetDelegateForFunctionPointer<ReleaseFn>(fn)(obj);
        }
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ReleaseFn(IntPtr self);

        private static float[] ReadFloats(IntPtr at) => new[] { AtmosphereBlock.ReadFloat(at), AtmosphereBlock.ReadFloat(at + 4), AtmosphereBlock.ReadFloat(at + 8) };

        private static bool Matches(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            return true;
        }

        private static GridFile File(IntPtr s)
        {
            if (_file != null) return _file;
            string dir = BakedGi.SceneFolder(s);
            return dir == null ? null : _file = GridFile.Read(System.IO.Path.Combine(dir, "prt_data.bin"));
        }

        /// <summary>The uncompressed head of prt_data.bin's first variant (PRT_BAKED_GI.md), and the cell buffer as 0x43CB70
        /// builds it: bits 0-18 colour index, 19-30 visibility index (0xFFF none), 31 active; 0 for an inactive cell.</summary>
        private sealed class GridFile
        {
            public int Dx, Dy, Dz;
            public int[] Packed;
            public float[] Positions;

            public static GridFile Read(string path)
            {
                if (!System.IO.File.Exists(path)) return null;
                using (var r = new BinaryReader(System.IO.File.OpenRead(path)))
                {
                    int header = r.ReadInt32();
                    byte[] h = r.ReadBytes(header);
                    int nameLength = BitConverter.ToInt32(h, 8);
                    int offset = BitConverter.ToInt32(h, 12 + nameLength);
                    r.BaseStream.Seek(4 + header + offset + 4, SeekOrigin.Begin);   // past the variant's own size
                    var g = new GridFile { Dx = r.ReadInt32(), Dy = r.ReadInt32(), Dz = r.ReadInt32() };
                    r.BaseStream.Seek(4 * (3 + 3 + 3 + 2), SeekOrigin.Current);     // spacing, min, max, 32, cells
                    byte[] active = r.ReadBytes(r.ReadInt32());
                    byte[] tested = r.ReadBytes(r.ReadInt32());
                    int floats = r.ReadInt32();
                    g.Positions = new float[floats];
                    Buffer.BlockCopy(r.ReadBytes(floats * 4), 0, g.Positions, 0, floats * 4);
                    int cells = g.Dx * g.Dy * g.Dz, colour = 0, seen = 0;
                    g.Packed = new int[cells];
                    for (int i = 0; i < cells; i++)
                    {
                        if ((active[i >> 3] >> (i & 7) & 1) == 0) continue;
                        int v = colour++ & 0x7FFFF;
                        v |= (tested[i >> 3] >> (i & 7) & 1) != 0 ? (seen++ & 0xFFF) << 19 : 0xFFF << 19;
                        g.Packed[i] = v | int.MinValue;
                    }
                    return g;
                }
            }
        }
    }
}
