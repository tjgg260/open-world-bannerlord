using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One Water Field S1 (s5_region1/WATER_SYSTEM_REPORT.md 2.3-2.5, step S1 "water_field_query"): the builder's water
    /// field water_field_&lt;scene&gt;.bin (tools/world/water_field.py, CWWF v2) in ONE native block, read by the engine caves
    /// (<see cref="WaterFieldPatch"/>: WL) and by our own code (<see cref="LevelAt"/>, Naval.WorldWater) -- one copy, one
    /// lookup, so the two never disagree.
    /// <para>Classes: SEA 0 (a miss: the engine's own sea), G 1 (perched, War Sails look; scaled waves), L 2 (local water, no
    /// waves), VISUAL 3 (decorative; read like L), DRY 4 (no water: -10000, campaign land under the sea).</para>
    /// <para><b>Lifetime rule.</b> One block per world (file path, size and write time). A mission start on the same world
    /// publishes the block it already has; only a world change loads a new one. The caves read the block only while it is
    /// published, and it is published only for its own mission's scene: at mission end (<see cref="WaterFieldQuery"/>'s
    /// OnRemoveBehavior) it is unpublished, so the campaign map and native missions run native. An unpublished block that is
    /// replaced goes on a retire list and is freed only when it has been unpublished for at least <see cref="RetireTicks"/>
    /// application ticks AND <see cref="RetireMs"/> ms: a worker that read the pointer just before the unpublish finishes its
    /// one lookup long before that. The pointer is never pointed at a freed block, and a block is never written once published.
    /// If the application tick stops, nothing is freed (a leak, the safe direction).</para>
    /// <para><b>Arming.</b> The mission behaviour loads the field at its first tick, validates every offset (WL has no internal
    /// bounds checks beyond the tile grid), runs the test vectors water_field_vectors_&lt;scene&gt;.bin ('CWWV' v1) through the
    /// managed reader AND through the engine's WL by a function pointer, and only then publishes. Any class mismatch, any WL /
    /// managed difference over 1 mm, or a level more than <see cref="VectorTolerance"/> from the vector's expected value leaves
    /// every cave off and logs why. The vectors' expected levels are the builder's unquantised arrays while the file holds
    /// 1 cm steps, so the vector tolerance is the reference gate's own 1.1 cm (water_field.gates; the worst seen on a
    /// synthetic field was 4.3 mm): a 1 mm bar against the vectors would fail every good field. WL against the managed
    /// reader is held to 1 mm (they are bit-identical: both compute in doubles in Reader.at's order). After publishing, cave A
    /// is checked in its real context: Scene.GetWaterLevelAtPosition (no waves, no water bodies) at DRY, L and SEA vectors must
    /// equal the managed reader within 1 mm, else the block is unpublished again.</para>
    /// <para>Our code reads the field (<see cref="Active"/>) only while the caves do, so WorldWater never disagrees with the
    /// engine; with water_field_query=0 nothing here runs and WorldWater is exactly what it was.</para>
    /// TODO (out of S1's code here): #17 floating corpses; #18-#21 agents (S3: wading, swim start, teleport, fall-avoid);
    /// War Sails' SpawnPathData.SnapToWaterLevel per-position prefix; any drawing (L ribbons, the G look); converting the
    /// remaining "global level - terrain" sea tests to WorldWater.LevelAt; flow and flood slots.
    /// </summary>
    public static class WaterField
    {
        public const int Sea = 0, G = 1, L = 2, Visual = 3, Dry = 4;
        public const float DryLevel = -10000f;
        /// <summary>A vector's level may differ from its expected value by this much (1 cm quantisation; water_field.gates).</summary>
        public const double VectorTolerance = 0.011;
        /// <summary>WL against the managed reader, and cave A against the managed reader.</summary>
        public const double MatchTolerance = 0.001;
        public const long RetireTicks = 120;
        public const long RetireMs = 2000;
        private const int Tile = 32, Lattice33 = 33, HeaderSize = 64, DirEntry = 16;
        private const long MaxBytes = 256L << 20;

        private sealed class Block
        {
            public IntPtr Ptr;
            public int Length;
            public string Key, Name;
            public int FullTiles;
            public Vec2 Shift;                  // water_field_scene_frame: what the map-metre origin lost to become the scene's (0: nothing)
            public string TestedWith;          // the vectors file key the self-test passed with (null: not passed)
            public long UnpublishedTick = -1, UnpublishedMs;
        }

        private static Block _block;                                     // the loaded world's field (kept between its missions)
        private static readonly List<Block> Retired = new List<Block>();
        private static IntPtr _reader;                                   // what LevelAt reads: the published block, or zero
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>True while a field is published to the engine (and so read by <see cref="LevelAt"/>).</summary>
        public static bool Active => _reader != IntPtr.Zero;
        public static string Status { get; private set; } = "no field";

        /// <summary>The field's water level at (x, y), as the engine caves see it: NaN for a miss (SEA, outside the field, a
        /// level the builder left out, or no field published), <see cref="DryLevel"/> for DRY, else the level.
        /// <paramref name="cls"/> is the class (SEA for a miss outside the field). Any thread.</summary>
        public static unsafe float LevelAt(float x, float y, out int cls)
        {
            IntPtr p = _reader;
            if (p == IntPtr.Zero) { cls = Sea; return float.NaN; }
            int s, f;
            return Lookup((byte*)p, x, y, out cls, out s, out f);
        }

        /// <summary><see cref="LevelAt(float, float, out int)"/> with the cell's wave scale S (0..255 = 0..1; 0 for a miss and DRY).</summary>
        public static float LevelAt(float x, float y, out int cls, out int s)
        {
            int f;
            return LevelAt(x, y, out cls, out s, out f);
        }

        /// <summary>Palette flags (CWWF v2 entry byte 4): swim, wade, ships, and drawn by WaterRibbons (R-50's sloped rivers:
        /// the sea shader leaves those cells to the ribbons).</summary>
        public const int FlagSwim = 1, FlagWade = 2, FlagShips = 4, FlagRibbon = 8;

        /// <summary><see cref="LevelAt(float, float, out int, out int)"/> with the cell's palette flags (0 for a miss and DRY).</summary>
        public static unsafe float LevelAt(float x, float y, out int cls, out int s, out int flags)
        {
            IntPtr p = _reader;
            if (p == IntPtr.Zero) { cls = Sea; s = 0; flags = 0; return float.NaN; }
            return Lookup((byte*)p, x, y, out cls, out s, out flags);
        }

        /// <summary>WorldWater's level at <paramref name="p"/> while a field is published: DRY -10000, L / G / VISUAL their
        /// level, SEA (a miss) the scene's sea level (Scene.GetWaterLevel()).</summary>
        public static float WorldLevelAt(Scene scene, Vec2 p)
        {
            float v = LevelAt(p.x, p.y, out int _);
            return float.IsNaN(v) ? scene.GetWaterLevel() : v;
        }

        // The reader and the file check live in WaterFieldReader (no game types: the offline tests in tools/tests run them).
        internal static unsafe float Lookup(byte* d, float x, float y, out int cls, out int s, out int flags) => WaterFieldReader.Lookup(d, x, y, out cls, out s, out flags);
        internal static unsafe float Lookup(byte* d, float x, float y, out int cls, out int s) => WaterFieldReader.Lookup(d, x, y, out cls, out s);

        /// <summary>Why a CWWF v2 file cannot be read safely by WL (it trusts every offset inside the tile grid), or null.</summary>
        internal static unsafe string Validate(byte* d, long length) => WaterFieldReader.Validate(d, length);

        /// <summary>The world's field into the one native block (kept if it is already the loaded one). Main thread, nothing
        /// published. The reason it was not loaded, or null.</summary>
        public static unsafe string Load(string path)
        {
            var info = new System.IO.FileInfo(path);
            if (!info.Exists) return "no " + info.Name;
            Vec2 origin = BattleSettings.WaterFieldSceneFrame ? LivingWorld.Origin : Vec2.Zero;
            string key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{origin.x},{origin.y}";
            if (_block != null && _block.Key == key) return null;
            if (info.Length > MaxBytes) return $"{info.Name} is {info.Length >> 20} MB";
            // Straight into the native block through a 1 MB buffer: no tens-of-MB managed array (gen2 / LOH pressure).
            int length = (int)info.Length;
            var b = new Block { Ptr = Marshal.AllocHGlobal(length), Length = length, Key = key, Name = info.Name };
            string why = null;
            try
            {
                using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read, 1 << 16))
                {
                    var buf = new byte[1 << 20];
                    int done = 0;
                    while (done < length)
                    {
                        int n = fs.Read(buf, 0, Math.Min(buf.Length, length - done));
                        if (n <= 0) break;
                        Marshal.Copy(buf, 0, new IntPtr(b.Ptr.ToInt64() + done), n);
                        done += n;
                    }
                    if (done != length) why = $"read {done} of {length} bytes";
                }
                byte* d = (byte*)b.Ptr;
                if (why == null) why = Validate(d, length);
                if (why == null && WaterFieldFrame.ToScene(d, origin.x, origin.y)) b.Shift = origin;
                if (why == null)
                    for (long k = 0, tiles = (long)*(uint*)(d + 20) * *(uint*)(d + 24); k < tiles; k++)
                        if (d[HeaderSize + DirEntry * k] != 0) b.FullTiles++;
            }
            catch
            {
                Marshal.FreeHGlobal(b.Ptr);
                throw;
            }
            if (why != null)
            {
                Marshal.FreeHGlobal(b.Ptr);   // never published
                return info.Name + ": " + why;
            }
            if (_block != null) Retire(_block);
            _block = b;
            FreeRetired();
            return null;
        }

        /// <summary>The test vectors through the managed reader and through the engine's WL (a function pointer), against
        /// their expected values. Null when all pass; else why (and the caves must stay off).</summary>
        public static unsafe string SelfTest(string vectorsPath, out string summary)
        {
            summary = "";
            if (_block == null) return "no field loaded";
            if (!WaterFieldPatch.Patched) return "the engine patch is not applied (" + WaterFieldPatch.Status + ")";
            var info = new System.IO.FileInfo(vectorsPath);
            if (!info.Exists) return "no " + info.Name;
            string key = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            if (_block.TestedWith == key) { summary = "passed before"; return null; }
            byte[] raw = System.IO.File.ReadAllBytes(vectorsPath);
            if (raw.Length < 12 || raw[0] != (byte)'C' || raw[1] != (byte)'W' || raw[2] != (byte)'W' || raw[3] != (byte)'V' || BitConverter.ToInt32(raw, 4) != 1)
                return info.Name + ": not a CWWV v1 file";
            int n = BitConverter.ToInt32(raw, 8);
            if (n <= 0 || 12L + 16L * n != raw.Length) return $"{info.Name}: {n} vectors in {raw.Length} bytes";
            WaterFieldFrame.VectorsToScene(raw, _block.Shift.x, _block.Shift.y);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int[] perClass = new int[5];
            double worstVec = 0, worstWl = 0;
            byte* d = (byte*)_block.Ptr;
            for (int i = 0; i < n; i++)
            {
                int o = 12 + 16 * i;
                float x = BitConverter.ToSingle(raw, o), y = BitConverter.ToSingle(raw, o + 4), e = BitConverter.ToSingle(raw, o + 8);
                int ec = raw[o + 12];
                float m = Lookup(d, x, y, out int mc, out int _, out int _);
                int st = WaterFieldPatch.TestLookup(_block.Ptr, x, y, out float w);
                string at = $"vector {i} ({x:F2}, {y:F2})";
                if (mc != ec) return $"{at}: the reader's class {mc}, expected {ec}";
                if ((st & 0xFF) != ec) return $"{at}: WL's class {st & 0xFF} (status 0x{st:X}), expected {ec}";
                bool wlLevel = (st & 0x10000) != 0;
                if (float.IsNaN(e))
                {
                    if (!float.IsNaN(m)) return $"{at}: the reader's level {m}, expected none";
                    if (wlLevel) return $"{at}: WL's level {w}, expected none";
                }
                else
                {
                    if (float.IsNaN(m) || Math.Abs(m - (double)e) > VectorTolerance) return $"{at}: the reader's level {m}, expected {e}";
                    if (!wlLevel || Math.Abs(w - (double)m) > MatchTolerance) return $"{at}: WL's level {(wlLevel ? w.ToString("R") : "none")}, the reader's {m:R}";
                    worstVec = Math.Max(worstVec, Math.Abs(m - (double)e));
                    worstWl = Math.Max(worstWl, Math.Abs(w - (double)m));
                }
                if (ec < perClass.Length) perClass[ec]++;
            }
            _block.TestedWith = key;
            summary = $"self-test {n}/{n} (SEA {perClass[Sea]}, L {perClass[L]}, G {perClass[G]}, VISUAL {perClass[Visual]}, DRY {perClass[Dry]}; " +
                      $"worst vs expected {worstVec * 1000:F2} mm, WL vs reader {worstWl * 1000:F3} mm; {clock.ElapsedMilliseconds} ms)";
            return null;
        }

        /// <summary>Publishes the loaded, self-tested block for <paramref name="scene"/>, then checks cave A in its real context
        /// (the managed query at DRY, L and SEA vectors). Null when armed; else why (left unpublished).</summary>
        public static unsafe string Arm(Scene scene, string vectorsPath)
        {
            if (_block == null || _block.TestedWith == null) return "no self-tested field";
            string frame = WaterFieldFrame.Error((byte*)_block.Ptr);
            if (frame != null) return $"{_block.Name}: {frame}";
            IntPtr sp = new IntPtr((long)scene.Pointer.ToUInt64());
            float atPtr = *(float*)(sp + 0x4314), sea = scene.GetWaterLevel();
            if (BitConverter.ToInt32(BitConverter.GetBytes(atPtr), 0) != BitConverter.ToInt32(BitConverter.GetBytes(sea), 0))
                return $"Scene.Pointer+0x4314 reads {atPtr}, GetWaterLevel {sea}: not the object the caves see";
            WaterFieldPatch.Publish(sp, _block.Ptr);
            _reader = _block.Ptr;
            _block.UnpublishedTick = -1;
            // cave A in place: up to 8 vectors of each of DRY, L and SEA (no waves and no water bodies, so the result is the
            // cave's own level; SEA reads the scene's level)
            byte[] raw = System.IO.File.ReadAllBytes(vectorsPath);
            int n = BitConverter.ToInt32(raw, 8), checkedN = 0;
            WaterFieldFrame.VectorsToScene(raw, _block.Shift.x, _block.Shift.y);
            var taken = new int[5];
            for (int i = 0; i < n; i++)
            {
                int o = 12 + 16 * i, c = raw[o + 12];
                if (c > Dry || c == G || c == Visual || taken[c] >= 8) continue;
                float x = BitConverter.ToSingle(raw, o), y = BitConverter.ToSingle(raw, o + 4);
                float want = LevelAt(x, y, out int _);
                if (float.IsNaN(want)) want = sea;
                float got = scene.GetWaterLevelAtPosition(new Vec2(x, y), false, false);
                if (!(Math.Abs(got - (double)want) <= MatchTolerance))
                {
                    Disarm();
                    return $"cave A at ({x:F1}, {y:F1}) (class {c}) read {got}, the field {want}: unpublished";
                }
                taken[c]++;
                checkedN++;
            }
            Status = $"{_block.Name} published ({_block.Length / 1024} KB, {_block.FullTiles} full tiles); cave A checked in place at {checkedN} points " +
                     $"(DRY {taken[Dry]}, L {taken[L]}, SEA {taken[Sea]}); origin ({*(float*)((byte*)_block.Ptr + 28):F0}, {*(float*)((byte*)_block.Ptr + 32):F0}), moved by ({_block.Shift.x:F0}, {_block.Shift.y:F0})";
            return null;
        }

        /// <summary>Unpublishes (mission end): the engine runs native, our code reads today's water again.</summary>
        public static void Disarm()
        {
            if (_reader == IntPtr.Zero && WaterFieldPatch.Published == IntPtr.Zero) { FreeRetired(); return; }
            WaterFieldPatch.Unpublish();
            _reader = IntPtr.Zero;
            if (_block != null)
            {
                _block.UnpublishedTick = Gameplay.GameplayHost.Ticks;
                _block.UnpublishedMs = Clock.ElapsedMilliseconds;
            }
            FreeRetired();
        }

        private static void Retire(Block b)
        {
            if (_reader == b.Ptr) Disarm();
            if (b.UnpublishedTick < 0)
            {
                b.UnpublishedTick = Gameplay.GameplayHost.Ticks;
                b.UnpublishedMs = Clock.ElapsedMilliseconds;
            }
            Retired.Add(b);
        }

        private static void FreeRetired()
        {
            IntPtr live = WaterFieldPatch.Published;
            for (int i = Retired.Count - 1; i >= 0; i--)
            {
                Block b = Retired[i];
                if (b.Ptr == live || b.Ptr == _reader) continue;
                if (Gameplay.GameplayHost.Ticks - b.UnpublishedTick < RetireTicks || Clock.ElapsedMilliseconds - b.UnpublishedMs < RetireMs) continue;
                Marshal.FreeHGlobal(b.Ptr);
                b.Ptr = IntPtr.Zero;
                Retired.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// water_field_query=1: at the open-world mission's first tick, the world's field is loaded (or the loaded one kept),
    /// self-tested and published to the engine caves; at mission end it is unpublished. See <see cref="WaterField"/>.
    /// </summary>
    public class WaterFieldQuery : MissionBehavior
    {
        private bool _done;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (_done || Mission.Scene == null) return;
            _done = true;
            try
            {
                string field = System.IO.Path.Combine(WorldData.Root, $"water_field_{Mission.SceneName}.bin");
                string vectors = System.IO.Path.Combine(WorldData.Root, $"water_field_vectors_{Mission.SceneName}.bin");
                string over = BattleSettings.WaterFieldFile;
                if (over.Length > 0)
                {
                    // (test only: a field rebuilt into scratch, its vectors file beside it)
                    field = over;
                    vectors = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(over) ?? "", $"water_field_vectors_{Mission.SceneName}.bin");
                    Log.Info($"water field: water_field_file -- reading {field} in place of the world's");
                }
                string why = WaterField.Load(field);
                string summary = "";
                if (why == null) why = WaterField.SelfTest(vectors, out summary);
                if (why == null) why = WaterField.Arm(Mission.Scene, vectors);
                Log.Info(why == null
                    ? $"water field: {WaterField.Status}; {summary}; {Naval.WorldWater.FieldAgreement(Mission.Scene)}"
                    : $"water field: every cave off ({why}); engine patch {WaterFieldPatch.Status}");
            }
            catch (Exception e)
            {
                WaterField.Disarm();
                WorldHealth.Fail(nameof(WaterFieldQuery), e);
            }
        }

        public override void OnRemoveBehavior()
        {
            WaterField.Disarm();
            if (BattleSettings.WaterFieldCounters && WaterFieldPatch.Patched)
                Log.Info($"water field: hits since start-up: queries {WaterFieldPatch.QueryHits}, ships {WaterFieldPatch.ShipHits}");
            base.OnRemoveBehavior();
        }
    }
}
