using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Experiment 1 of tools/re/TERRAIN_PER_PLACE.md: one terrain node draws another slot's textures through the engine's
    /// own compile and cache. A node's texture choice is compiled from the header text at node+0x1e8 (shared by all nodes,
    /// terrain+0x1df0) and the compiled shader is found by the key at node+0x6c0, whose bits 19-31 are free. So after the
    /// terrain has loaded and before anything draws, the node gets its own copy of the text, with every case of the
    /// texture functions turned into the source slot's case, and bit 19 in its key. Both calls of 0x42d270 are the point:
    /// 0x1ccb25 (the load job) and 0x4c3515 (the script load); terrain creation, whose task 0x433bd0 writes all nodes
    /// through 0x42f050, is waited for before either (0x1b7f40, then 0x426730).
    /// Off unless terrain_palette_test.txt ("node_x node_y source_slot") is in the module folder. Needs terrain_ring=0:
    /// the ring's height commit 0x431240 calls 0x418840, which puts the shared text and a clean key back.
    /// The file reading "all" times the first load of a whole map of palettes: every node gets its own id in the key's
    /// high bits and its own text (one of the textured slots by its place, plus a line naming the node, so nothing can
    /// share a compile between nodes). Flora slots have empty cases: as a source they draw black.
    /// Slot settings (tiling, parallax, albedo factors, flags) don't come from the text: they are the pl_* literals 0x440090
    /// writes from the 16 x 0x1a0 descriptors at node+0x1f0, which node creation points at terrain+0x1f0. A fourth word
    /// "settings", and "all", give the node a block with the source slot's descriptor in all 16 places as well.
    /// </summary>
    internal static class TerrainPaletteTest
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] private static extern bool IsBadReadPtr(IntPtr address, UIntPtr size);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void TerrainFn(IntPtr terrain);

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x1ccb25, 0x42d270, 0x4c3515 };
        private static readonly int[] CallSites = { 0x1ccb25, 0x4c3515 };
        private const int Target = 0x42d270;
        private const int NodeSizeExpected = 3256;
        private const int PaletteShift = 19;
        private const int WatchX = 4, WatchY = 6;

        // Kinds of texture the slots choose, from the strings the generator passes to 0x452350. The weights are not here.
        internal static readonly Regex Function = new Regex(
            @"\b(get_terrain_(?:(?:diffuse|areamap|materialmap|specularmap|splattingmap|displacement)_texture|detail_normal)(?:_width_height)?)\s*\([^\n]*const uint array_index[^\n]*\n");
        internal static readonly Regex Case = new Regex(@"case\s+(\d+)\s*:(.*?)break;", RegexOptions.Singleline);

        private static TerrainFn _callback;   // the cave calls it for the life of the process
        private static int _nodeX, _nodeY, _source;
        private static bool _all, _settings;
        private const int DescriptorSize = 0x1a0;

        public static void Apply()
        {
            try
            {
                string path = Path.Combine(ModulePaths.Own, "terrain_palette_test.txt");
                if (!File.Exists(path) || !BattleSettings.EnginePatches) return;
                string[] parts = File.ReadAllText(path).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                _all = parts.Length > 0 && parts[0] == "all";
                _settings = _all || (parts.Length > 3 && parts[3] == "settings");
                if (!_all && (parts.Length < 3 || !int.TryParse(parts[0], out _nodeX) || !int.TryParse(parts[1], out _nodeY) || !int.TryParse(parts[2], out _source)))
                {
                    Log.Info("terrain palette test: terrain_palette_test.txt must read: node_x node_y source_slot, or: all");
                    return;
                }
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites))
                {
                    Log.Info("terrain palette test: not applied, another DLL build");
                    return;
                }
                foreach (int rva in CallSites)
                {
                    IntPtr site = EngineMap.Must(rva);
                    if (Marshal.ReadByte(site) != 0xE8 || EngineMap.Rva(rva) + 5 + Marshal.ReadInt32(site + 1) != EngineMap.Rva(Target))
                    {
                        Log.Info($"terrain palette test: not applied, unexpected bytes at 0x{rva:x}");
                        return;
                    }
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 64);
                if (cave == IntPtr.Zero)
                {
                    Log.Info("terrain palette test: no memory near the engine for the cave");
                    return;
                }
                _callback = OnTerrain;
                var code = new List<byte>();
                code.Add(0x51);                                              // push rcx
                code.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x20 });        // sub rsp, 0x20
                code.AddRange(new byte[] { 0xFF, 0x15 });                    // call [rip + to the pointer]
                int callEnd = code.Count + 4;
                const int pointerAt = 32;
                code.AddRange(BitConverter.GetBytes(pointerAt - callEnd));
                code.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x20 });        // add rsp, 0x20
                code.Add(0x59);                                              // pop rcx
                code.Add(0xE9);                                              // jmp 0x42d270
                long target = (EngineMap.Must(Target)).ToInt64();
                code.AddRange(BitConverter.GetBytes((int)(target - (cave.ToInt64() + code.Count + 4))));
                while (code.Count < pointerAt) code.Add(0xCC);
                code.AddRange(BitConverter.GetBytes(Marshal.GetFunctionPointerForDelegate(_callback).ToInt64()));
                Marshal.Copy(code.ToArray(), 0, cave, code.Count);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)code.Count);
                foreach (int rva in CallSites)
                {
                    IntPtr site = EngineMap.Must(rva);
                    VirtualProtect(site + 1, (UIntPtr)4, 0x40, out uint old);
                    Marshal.WriteInt32(site + 1, (int)(cave.ToInt64() - (site.ToInt64() + 5)));
                    VirtualProtect(site + 1, (UIntPtr)4, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);
                }
                Log.Info($"code patch: terrain palette test armed, {(_all ? "every node has its own palette" : $"node {_nodeX},{_nodeY} draws slot {_source}")}" +
                         (BattleSettings.TerrainRing != 0 ? " (terrain_ring is on: the ring will undo it, set terrain_ring=0)" : ""));
            }
            catch (Exception e)
            {
                Log.Info($"terrain palette test failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void OnTerrain(IntPtr terrain)
        {
            try
            {
                if (terrain == IntPtr.Zero) return;
                int nodesX = Marshal.ReadInt32(terrain + 0x14), nodesY = Marshal.ReadInt32(terrain + 0x18);
                float nodeSize = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(terrain + 0x1c)), 0);
                if (nodesX != 16 || nodesY != 16 || Math.Abs(nodeSize - NodeSizeExpected) > 1f)
                {
                    Log.Info($"terrain palette test: other terrain, {nodesX}x{nodesY} nodes of {nodeSize:F0} m");
                    return;
                }
                IntPtr str = Marshal.ReadIntPtr(terrain + 0x1df0);
                if (str == IntPtr.Zero)
                {
                    Log.Info("terrain palette test: no shared text, nothing done");
                    return;
                }
                int length = Marshal.ReadInt32(str + 0x10);
                string text = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(str + 8), length);
                File.WriteAllText(Path.Combine(ModulePaths.Own, "terrain_header_dump.txt"), text);

                var changed = new Dictionary<int, string>();
                var textured = Enumerable.Range(0, 16).Where(s => HasTexture(text, s)).ToArray();
                if (_all) Log.Info("terrain palette test: textured slots " + string.Join(" ", textured));
                var settings = new Dictionary<int, IntPtr>();
                int patched = 0;
                IntPtr watched = IntPtr.Zero, watchedCopy = IntPtr.Zero;
                for (int x = 0; x < nodesX; x++)
                {
                    for (int y = 0; y < nodesY; y++)
                    {
                        if (!_all && (x != _nodeX || y != _nodeY)) continue;
                        IntPtr node = FindNode(terrain, x, y);
                        if (node == IntPtr.Zero)
                        {
                            Log.Info($"terrain palette test: no node {x},{y}");
                            continue;
                        }
                        int source = _all ? textured[(x + 4 * y) % textured.Length] : _source;
                        if (!changed.TryGetValue(source, out string own))
                        {
                            changed[source] = own = Rewrite(text, source, out string report);
                            Log.Info($"terrain palette test: slot {source}, {text.Length} -> {own.Length} chars, " + report);
                        }
                        int id = _all ? x * nodesY + y + 1 : 1;
                        IntPtr copy = CopyText(str, _all ? own + "static const float cwe_palette_" + id + " = 1.0;\\\n" : own);
                        IntPtr oldText = Marshal.ReadIntPtr(node + 0x1e8);
                        int oldKey = Marshal.ReadInt32(node + 0x6c0);
                        Marshal.WriteIntPtr(node + 0x1e8, copy);
                        if (_settings)
                        {
                            if (!settings.TryGetValue(source, out IntPtr block)) settings[source] = block = CopySettings(Marshal.ReadIntPtr(node + 0x1f0), source);
                            Marshal.WriteIntPtr(node + 0x1f0, block);
                        }
                        Marshal.WriteInt32(node + 0x6c0, oldKey | (id << PaletteShift));
                        patched++;
                        if (!_all || (x == WatchX && y == WatchY))
                        {
                            watched = node;
                            watchedCopy = copy;
                            Log.Info($"terrain palette test: node {x},{y} slot {source} at {node.ToInt64():X}: key {oldKey:X8} -> {Marshal.ReadInt32(node + 0x6c0):X8}, " +
                                     $"text {oldText.ToInt64():X} (shared {str.ToInt64():X}) -> {copy.ToInt64():X}; {Compiled()}");
                        }
                    }
                }
                Log.Info($"terrain palette test: {patched} nodes patched, {changed.Count} slots, {settings.Count} settings blocks; {Compiled()}");
                if (watched != IntPtr.Zero)
                {
                    IntPtr node = watched, copy = watchedCopy;
                    new Thread(() => Watch(node, copy)) { IsBackground = true }.Start();
                }
                new Thread(WatchCompile) { IsBackground = true }.Start();
            }
            catch (Exception e)
            {
                Log.Info($"terrain palette test failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>16 descriptors, all the source slot's.</summary>
        private static IntPtr CopySettings(IntPtr descriptors, int source)
        {
            var one = new byte[DescriptorSize];
            Marshal.Copy(descriptors + source * DescriptorSize, one, 0, DescriptorSize);
            IntPtr block = Marshal.AllocHGlobal(16 * DescriptorSize + 16);
            block = new IntPtr((block.ToInt64() + 15) & ~15L);
            for (int i = 0; i < 16; i++) Marshal.Copy(one, 0, block + i * DescriptorSize, DescriptorSize);
            return block;
        }

        /// <summary>Does the slot sample a diffuse texture? Flora slots' cases are empty.</summary>
        private static bool HasTexture(string text, int slot)
        {
            Match f = Function.Match(text);
            if (!f.Success) return false;
            int start = f.Index + f.Length, ret = text.IndexOf("return value", start, StringComparison.Ordinal);
            string body = text.Substring(start, (ret >= 0 ? ret : text.Length) - start);
            return Case.Matches(body).Cast<Match>().Any(c => int.Parse(c.Groups[1].Value) == slot && c.Groups[2].Value.Contains("value ="));
        }

        /// <summary>The engine's text object again, holding this text.</summary>
        internal static IntPtr CopyText(IntPtr str, string changed)
        {
            byte[] bytes = System.Text.Encoding.ASCII.GetBytes(changed + "\0");
            IntPtr chars = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, chars, bytes.Length);
            IntPtr copy = Marshal.AllocHGlobal(0x20);
            for (int i = 0; i < 0x20; i += 8) Marshal.WriteInt64(copy + i, Marshal.ReadInt64(str + i));
            Marshal.WriteIntPtr(copy + 8, chars);
            Marshal.WriteInt32(copy + 0x10, changed.Length);
            Marshal.WriteInt32(copy + 0x18, changed.Length + 1);
            return copy;
        }

        /// <summary>Every texture function's cases become the source slot's. Functions without that slot stay as they are.</summary>
        internal static string Rewrite(string text, int source, out string report)
        {
            var functions = Function.Matches(text).Cast<Match>().ToList();
            var parts = new List<string>();
            var result = new System.Text.StringBuilder();
            int at = 0;
            for (int f = 0; f < functions.Count; f++)
            {
                int start = functions[f].Index + functions[f].Length;
                int end = f + 1 < functions.Count ? functions[f + 1].Index : text.Length;
                int ret = text.IndexOf("return value", start, end - start, StringComparison.Ordinal);
                if (ret >= 0) end = ret;
                string body = text.Substring(start, end - start);
                var cases = Case.Matches(body).Cast<Match>().ToList();
                Match from = cases.FirstOrDefault(c => int.Parse(c.Groups[1].Value) == source);
                string name = functions[f].Groups[1].Value;
                if (from == null)
                {
                    parts.Add($"{name} left ({cases.Count} cases, none for slot {source})");
                    continue;
                }
                string sourceBody = from.Groups[2].Value;
                result.Append(text, at, start - at);
                result.Append(Case.Replace(body, c => $"case {c.Groups[1].Value}:{sourceBody}break;"));
                at = end;
                parts.Add($"{name} {cases.Count} cases");
            }
            result.Append(text, at, text.Length - at);
            report = $"{functions.Count} functions: " + string.Join(", ", parts);
            return result.ToString();
        }

        internal static IntPtr FindNode(IntPtr terrain, int x, int y)
        {
            IntPtr buckets = Marshal.ReadIntPtr(terrain + 0x40);
            uint count = (uint)Marshal.ReadInt32(terrain + 0x48);
            if (buckets == IntPtr.Zero || count == 0) return IntPtr.Zero;
            ulong b = (ulong)(long)(x * 1000 + y) % count;
            IntPtr end = Marshal.ReadIntPtr(buckets + (int)(count * 8));
            for (IntPtr e = Marshal.ReadIntPtr(buckets + (int)(b * 8)); e != IntPtr.Zero && e != end; e = Marshal.ReadIntPtr(e + 0x10))
            {
                if (Marshal.ReadInt32(e) == x && Marshal.ReadInt32(e + 4) == y) return Marshal.ReadIntPtr(e + 8);
            }
            return IntPtr.Zero;
        }

        /// <summary>Read-only: did anything put the shared text or a clean key back, and how much did the patched node compile?</summary>
        private static void Watch(IntPtr node, IntPtr copy)
        {
            int elapsed = 0;
            foreach (int wait in new[] { 5, 55, 120 })
            {
                Thread.Sleep(wait * 1000);
                elapsed += wait;
                try
                {
                    string state = IsBadReadPtr(node + 0x1e8, (UIntPtr)0x4e0) ? "node gone"
                        : $"text {(Marshal.ReadIntPtr(node + 0x1e8) == copy ? "ours" : "REPLACED")}, key {Marshal.ReadInt32(node + 0x6c0):X8}";
                    Log.Info($"terrain palette test: +{elapsed} s: {state}; {Compiled()}");
                }
                catch (Exception e)
                {
                    Log.Info($"terrain palette test: watch failed: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        /// <summary>The compile's real length: seconds from the patch to the last new shader file, once none came for 60 s.</summary>
        private static void WatchCompile()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int last = -1;
            double changed = 0;
            while (clock.Elapsed.TotalMinutes < 20)
            {
                Thread.Sleep(500);
                int now = CompiledCount();
                if (now != last)
                {
                    if (last >= 0) changed = clock.Elapsed.TotalSeconds;
                    last = now;
                }
                else if (clock.Elapsed.TotalSeconds - changed > 60) break;
            }
            Log.Info($"terrain palette test: compile settled, last new shader {changed:F1} s after the patch; {Compiled()}");
        }

        private static string ShaderDir() =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Mount and Blade II Bannerlord", "Shaders",
                         "TerrainShaders", Path.GetFileName(ModulePaths.Own.TrimEnd('\\', '/')), "cwe_naval_full", "D3D11");

        private static int CompiledCount() => Directory.Exists(ShaderDir()) ? Directory.GetFiles(ShaderDir(), "*.sacx").Length : 0;

        private static string Compiled()
        {
            string dir = ShaderDir();
            if (!Directory.Exists(dir)) return "no compiled shaders yet";
            string map = Path.Combine(dir, "shader_mapping.bin");
            return $"{CompiledCount()} sacx, mapping {(File.Exists(map) ? new FileInfo(map).Length : 0)} bytes";
        }
    }
}
