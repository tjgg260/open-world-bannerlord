using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// In-memory patches to TaleWorlds.Native.dll. Opt-in via Modules/CalradiaWorldEngine/native_patches.txt,
    /// one "key=value" per line:
    ///   agent_cap=4000   max agents in one mission (vanilla 2040, at most 32760). Above 2040 the native Mission's
    ///                    agent pools are enlarged first (native_agentpool.txt); if that fails, the cap stays 2040.
    ///   agent_pool=2040  testing: pool capacity to lay the Mission out for (default: agent_cap rounded up to 120).
    ///   agent_scratch=0  testing: skip the per-frame matrix allocator enlargement ("scratch" sites).
    ///   agent_bonemap=0  testing: skip the per-frame bone-mapping allocator enlargement ("bonemap" sites).
    ///                    agent_pool=2040 with no agent_cap re-lays out the Mission at vanilla capacity.
    /// The cap getter is found by a byte signature that must match exactly once. The pool patch is a generated table
    /// of instruction sites for one exact DLL build: it is applied only if the image stamp matches and every listed
    /// instruction still has its original bytes, all or nothing.
    /// </summary>
    internal static class NativePatcher
    {
        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();

        private const uint PageExecuteReadWrite = 0x40;
        private const uint PageExecuteRead = 0x20;
        private const string NativeModule = "TaleWorlds.Native.dll";
        private const int VanillaCap = 2040;

        private static string ModuleDir => ModulePaths.Own;

        public static void ApplyConfigured()
        {
            string path = Path.Combine(ModuleDir, "native_patches.txt");
            var config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Without native_patches.txt (tests) the cap follows the player's battle size (battle_settings.txt).
            if (!File.Exists(path))
            {
                if (BattleSettings.AgentCapNeeded > VanillaCap)
                {
                    config["agent_cap"] = BattleSettings.AgentCapNeeded.ToString();
                    Log.Info($"native: battle size {BattleSettings.BattleSize} needs an agent cap of {BattleSettings.AgentCapNeeded}");
                }
            }
            foreach (string line in File.Exists(path) ? File.ReadAllLines(path) : new string[0])
            {
                string l = line.Trim();
                int eq = l.IndexOf('=');
                if (eq > 0 && !l.StartsWith("#"))
                {
                    config[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
                }
            }
            if (BattleSettings.CombatDirectionsNative) PatchStrikeVariant();
            if (BattleSettings.CombatDirectionsBlock) PatchAngleBlock(BattleSettings.CombatDirectionsExact ? 30f : 50f);
            if (BattleSettings.WaterFieldQuery) Gameplay.World.WaterFieldPatch.Apply();   // One Water Field S1: the same two hooks, so ShipLevelPatch stays out
            else if (BattleSettings.ShipLevelPatch || BattleSettings.DryLandQuery) Gameplay.World.ShipLevelPatch.Apply();   // spike R4b (RIVERS_DESIGN 2.4); dry land step 1
            int cap = config.TryGetValue("agent_cap", out string capText) && int.TryParse(capText, out int c) ? c : VanillaCap;
            int pool = config.TryGetValue("agent_pool", out string poolText) && int.TryParse(poolText, out int p) ? p : cap;
            if (cap > VanillaCap || pool != cap)
            {
                bool scratch = !(config.TryGetValue("agent_scratch", out string scratchText) && scratchText == "0");
                bool bonemap = !(config.TryGetValue("agent_bonemap", out string bonemapText) && bonemapText == "0");
                int capacity = PatchAgentPools(Math.Max(pool, VanillaCap), scratch, bonemap);
                if (capacity > VanillaCap && cap > VanillaCap)
                {
                    PatchAgentCap(Math.Min(cap, capacity));
                }
            }
        }

        /// <summary>Whether P1 (the strike variant bit) is in: COMBAT.md 9.5.</summary>
        public static bool StrikeVariantPatched { get; private set; }
        public static string StrikeVariantStatus { get; private set; } = "not asked for";

        /// <summary>
        /// COMBAT.md 9.5, P1 (combat_directions_native): native keys a weapon usage on a "low look" bit (the look
        /// direction's z below 0.2), computed from the look pitch at seven places -- the usage lookup's choke point
        /// 0x671730 (all four flag-decode sites), the player's direction, the defend lookup, the strike-type check, the
        /// attack state machine and the AI's direction chooser. At each, comiss with [agent+0x47c] becomes a test of
        /// movement flag bit 17 (byte [agent+0x4a2] & 2; native never uses it) and seta becomes setne, so all seven agree:
        /// the bit picks a second usage record per native direction (require_low_look_direction="True", which no shipped
        /// module uses; every normal usage answers both keys). One exact DLL build: the image stamp and every original
        /// byte must match, all or nothing.
        /// </summary>
        private static readonly (int Rva, string Old, string New)[] StrikeVariantSites =
        {
            (0x671766, "0f2f837c040000", "f683a204000002"), (0x67176d, "410f97c0", "410f95c0"),         // the usage lookup
            (0x5db8c0, "410f2f827c040000", "41f682a204000002"), (0x5db8d4, "410f97c4", "410f95c4"),   // the player's direction
            (0x5f7025, "0f2f837c040000", "f683a204000002"), (0x5f702c, "410f97c3", "410f95c3"),       // fn 0x5f6d3a
            (0x671a55, "410f2f817c040000", "41f681a204000002"), (0x671a64, "400f97c6", "400f95c6"),   // the defend lookup
            (0x671bde, "410f2f817c040000", "41f681a204000002"), (0x671be9, "0f97c0", "0f95c0"),       // the strike type
            (0x676045, "410f2f857c040000", "41f685a204000002"), (0x67604d, "410f97c1", "410f95c1"),   // the state machine
            (0x6ab3fb, "440f2fa27c040000", "f682a20400000290"), (0x6ab415, "0f97c1", "0f95c1"),       // the AI's direction
        };

        private static void PatchStrikeVariant()
        {
            StrikeVariantStatus = PatchSites("strike variant (P1)", 0x6AC88EB2u, 0xED1000, StrikeVariantSites);
            StrikeVariantPatched = StrikeVariantStatus == "patched";
        }

        /// <summary>Whether P2 (the angle block) is in, and its tables: float swing[N] / guard[N] by agent index (degrees, the
        /// agent's own view; NaN = native's rules for him). Written by Gameplay/Combat each frame.</summary>
        public static bool AngleBlockPatched { get; private set; }
        public static string AngleBlockStatus { get; private set; } = "not asked for";
        public static IntPtr SwingTable { get; private set; }
        public static IntPtr GuardTable { get; private set; }
        public const int AngleTableSize = 32768;

        // P2's cave (directions_re.md "P2", p2_build.py), assembled for 0xa25a40 (the unused tail of .text). It now goes
        // into memory we allocate within 2 GB below the image (VISION: a cave never inside the engine's own code section):
        // its four jumps back into the engine (rel32 at +0xC8, +0x15A, +0x15F, +0x164) are re-encoded for where it lands;
        // its data is read rip-relative from itself. Data slots: +0x180 swing table (u64), +0x188 guard table (u64),
        // +0x190 N (u32), +0x194 tolerance (f32); constants follow.
        private const int AngleBlockCaveBuiltAt = 0xA25A40;
        private static readonly int[] AngleBlockCaveExits = { 0xC8, 0x15A, 0x15F, 0x164 };
        private const string AngleBlockCave =
            "4183fc130f84c30000004183fc010f84b40000004183fc020f84aa0000004584db0f85a10000008d43fc83f8040f87950000" +
            "004183fe030f878b000000418b4d103b0d49010000737f488b0530010000f30f1004880f2ec07a6e418b4f103b0d2c010000" +
            "7362488b051b010000f30f100c880f2ec97a51f30f101519010000f30f5cd0f30f5cd10f28daf30f591d0e010000660f3a0a" +
            "db08f30f591dfc000000f30f5cd3f30f59d2f30f101de4000000f30f59db0f2fd30f87a70000004489f3d1eb4431f383c304" +
            "e96122b9ff80bc2448020000000f84840000004584db757f418b4d103b0da60000007373488b058d000000f30f1004880f2e" +
            "c07a62418b4f103b0d890000007356f30f100c880f2ec97a4cf30f10157d000000f30f5cd0f30f5cd10f28daf30f591d7200" +
            "0000660f3a0adb08f30f591d60000000f30f5cd3f30f59d2f30f101d48000000f30f59db0f2fd3770fbd03000000e9982bb9" +
            "ffe9282ab9ffe9c62db9ffcccccccccccccccccccccccccccccccccccccccccccccc00000000000000000000000000000000" +
            "000000000000f041000034430000b443610b363b";

        /// <summary>
        /// COMBAT.md 9.5, P2 (combat_directions_block): the melee block decision (0x5b7b60) matches the attack's 0-3
        /// direction against the defender's guard. A hook at its dispatch (0x5b7d55, 12 bytes: a jmp to the cave) sends
        /// a weapon guard (not a fist or a shield) to an angle test when both men have an angle in the tables:
        /// |wrap(180 - swing - guard)| within the tolerance passes as native's matching guard (native's arcs, parry and
        /// the rest decide as ever), outside it fails; a chamber the same with the defender's own swing. A missing
        /// angle (NaN) or index runs native's own checks, so outside the open world (no tables written) it changes
        /// nothing. Cave first, then the hook; the image stamp, the hook's 12 original bytes and the cave's exits are
        /// checked; the cave lives in memory we allocate near the image, never in the engine's code section.
        /// </summary>
        private static unsafe void PatchAngleBlock(float tolerance)
        {
            const int hookRva = 0x5B7D55;
            IntPtr image = GetModuleHandle(NativeModule);
            if (image == IntPtr.Zero) { AngleBlockStatus = "the native module is not loaded"; return; }
            // Canon addresses (0x6ac88eb2) resolved for the running build (EngineMap): the hook and every exit's target.
            if (!EngineMap.All(out string engineWhy, hookRva, hookRva + 5))
            {
                AngleBlockStatus = "engine build: " + engineWhy;
                Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}");
                return;
            }
            byte[] cave = HexBytes(AngleBlockCave);
            byte[] hookOld = HexBytes("4183fc130f846d080000eb0d");
            var hook = new byte[hookOld.Length];
            Marshal.Copy(EngineMap.Must(hookRva), hook, 0, hook.Length);
            bool hookIsOld = true;
            for (int i = 0; i < hook.Length; i++) hookIsOld &= hook[i] == hookOld[i];
            if (!hookIsOld)
            {
                AngleBlockStatus = "the hook site does not hold its original bytes";
                Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}");
                return;
            }
            foreach (int exit in AngleBlockCaveExits)
            {
                if (cave[exit] != 0xE9)
                {
                    AngleBlockStatus = $"the cave's exit at +0x{exit:X} is not a jmp rel32";
                    Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}");
                    return;
                }
            }
            IntPtr caveAt = OcclusionLeakPatch.AllocNear(image, 0x1000);
            if (caveAt == IntPtr.Zero)
            {
                AngleBlockStatus = "no memory within 2 GB of the engine for the cave";
                Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}");
                return;
            }
            // The exits, re-aimed from where the cave lands at the engine code they were built to reach.
            foreach (int exit in AngleBlockCaveExits)
            {
                int canonTarget = AngleBlockCaveBuiltAt + exit + 5 + BitConverter.ToInt32(cave, exit + 1);
                if (EngineMap.Rva(canonTarget) < 0) { AngleBlockStatus = "a cave exit's target is not mapped: " + EngineMap.Why(canonTarget); Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}"); return; }
                long target = EngineMap.Must(canonTarget).ToInt64();
                long disp = target - (caveAt.ToInt64() + exit + 5);
                if (disp < int.MinValue || disp > int.MaxValue) { AngleBlockStatus = "the cave landed too far from the engine"; Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}"); return; }
                Array.Copy(BitConverter.GetBytes((int)disp), 0, cave, exit + 1, 4);
            }
            long hookDisp = caveAt.ToInt64() - EngineMap.Must(hookRva + 5).ToInt64();
            if (hookDisp < int.MinValue || hookDisp > int.MaxValue) { AngleBlockStatus = "the cave landed too far from the hook"; Log.Info($"native: angle block (P2) skipped: {AngleBlockStatus}"); return; }
            var hookNew = new byte[12];
            hookNew[0] = 0xE9;
            Array.Copy(BitConverter.GetBytes((int)hookDisp), 0, hookNew, 1, 4);
            for (int i = 5; i < 12; i++) hookNew[i] = 0xCC;
            SwingTable = Marshal.AllocHGlobal(AngleTableSize * 4);
            GuardTable = Marshal.AllocHGlobal(AngleTableSize * 4);
            float* sw = (float*)SwingTable, gu = (float*)GuardTable;
            for (int i = 0; i < AngleTableSize; i++) { sw[i] = float.NaN; gu[i] = float.NaN; }
            Array.Copy(BitConverter.GetBytes(SwingTable.ToInt64()), 0, cave, 0x180, 8);
            Array.Copy(BitConverter.GetBytes(GuardTable.ToInt64()), 0, cave, 0x188, 8);
            Array.Copy(BitConverter.GetBytes(AngleTableSize), 0, cave, 0x190, 4);
            Array.Copy(BitConverter.GetBytes(tolerance), 0, cave, 0x194, 4);
            Marshal.Copy(cave, 0, caveAt, cave.Length);
            VirtualProtect(caveAt, (UIntPtr)0x1000, PageExecuteRead, out _);
            WriteBytes(EngineMap.Must(hookRva), hookNew);
            AngleBlockPatched = true;
            AngleBlockStatus = "patched";
            Log.Info($"native: angle block (P2): hook 0x{hookRva:X} -> cave at 0x{caveAt.ToInt64():X} (our memory, {cave.Length} bytes; image at 0x{image.ToInt64():X}), tolerance {tolerance:F0} deg, tables of {AngleTableSize}");
        }

        /// <summary>P2's tables: a man's swing / guard angle (degrees, his own view), NaN for native's rules.</summary>
        public static unsafe void SetSwing(int index, float degrees)
        {
            if (AngleBlockPatched && index >= 0 && index < AngleTableSize) ((float*)SwingTable)[index] = degrees;
        }

        public static unsafe void SetGuard(int index, float degrees)
        {
            if (AngleBlockPatched && index >= 0 && index < AngleTableSize) ((float*)GuardTable)[index] = degrees;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State, Protect, Type;
        }

        [DllImport("kernel32", SetLastError = true)]
        private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, UIntPtr length);

        /// <summary>A set of fixed-site patches for one exact DLL build, all or nothing: "patched", or why not.</summary>
        private static string PatchSites(string what, uint wantStamp, int wantSize, (int Rva, string Old, string New)[] sites)
        {
            IntPtr image = GetModuleHandle(NativeModule);
            if (image == IntPtr.Zero) return "the native module is not loaded";
            // The sites are canon (wantStamp = 0x6ac88eb2) and resolved for the running build (EngineMap), all or nothing.
            var canon = new int[sites.Length];
            for (int k = 0; k < sites.Length; k++) canon[k] = sites[k].Rva;
            string engineWhy = "sites not canon";
            if (wantStamp != EngineMap.Canon || !EngineMap.All(out engineWhy, canon))
            {
                Log.Info($"native: {what} skipped: {engineWhy ?? "sites not canon"}");
                return $"engine build {EngineMap.Stamp:x8}";
            }
            int done = 0;
            foreach (var site in sites)
            {
                byte[] old = HexBytes(site.Old), repl = HexBytes(site.New);
                var current = new byte[old.Length];
                Marshal.Copy(EngineMap.Must(site.Rva), current, 0, current.Length);
                bool isOld = true, isNew = true;
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] != old[i]) isOld = false;
                    if (current[i] != repl[i]) isNew = false;
                }
                if (isNew) done++;
                else if (!isOld)
                {
                    Log.Info($"native: {what} skipped: 0x{site.Rva:X} holds neither the original nor the patched bytes");
                    return "a site does not match";
                }
            }
            if (done == sites.Length) return "patched";   // (already: a second ApplyConfigured)
            if (done > 0) { Log.Info($"native: {what} skipped: only {done} of {sites.Length} sites patched already"); return "half patched"; }
            foreach (var site in sites) WriteBytes(EngineMap.Must(site.Rva), HexBytes(site.New));
            Log.Info($"native: {what}: {sites.Length} sites");
            return "patched";
        }

        /// <summary>get_maximum_number_of_agents: mov eax, 0x7F8 ; ret ; int3.</summary>
        private static void PatchAgentCap(int cap)
        {
            byte[] signature = { 0xB8, 0xF8, 0x07, 0x00, 0x00, 0xC3, 0xCC };
            IntPtr hit = FindUnique(NativeModule, signature);
            if (hit == IntPtr.Zero)
            {
                return;
            }
            WriteBytes(hit + 1, BitConverter.GetBytes(cap));
            Log.Info($"native: agent cap 2040 -> {cap} at 0x{hit.ToInt64():X}");
        }

        /// <summary>
        /// Re-lays out the native Mission for agent pools of the smallest supported capacity >= cap (vanilla: fixed
        /// 2040), using native_agentpool.txt (made by tools/re/gen_agentpool.py). Returns the capacity in effect.
        /// </summary>
        private static int PatchAgentPools(int cap, bool scratch, bool bonemap)
        {
            string path = Path.Combine(ModuleDir, "native_agentpool.txt");
            IntPtr image = GetModuleHandle(NativeModule);
            if (!File.Exists(path) || image == IntPtr.Zero)
            {
                Log.Info("native: agent pool patch skipped (native_agentpool.txt or the native module is missing)");
                return VanillaCap;
            }
            int peOffset = Marshal.ReadInt32(image + 0x3C);
            uint stamp = (uint)Marshal.ReadInt32(image + peOffset + 8);
            int sizeOfImage = Marshal.ReadInt32(image + peOffset + 24 + 56);
            int step = 0, max = 0;
            var sites = new List<(int Rva, int Offset, int Size, long Old, long A, long D, long B, byte[] Bytes)>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string[] parts = raw.Split(';');
                string line = parts[0].Trim();
                if (!scratch && parts.Length > 1 && parts[1].Trim() == "scratch")
                {
                    continue;   // agent_scratch=0: leave the per-frame matrix allocator's page size alone (testing)
                }
                if (!bonemap && parts.Length > 1 && parts[1].Trim() == "bonemap")
                {
                    continue;   // agent_bonemap=0: leave the per-frame bone-mapping allocator's page size alone (testing)
                }
                string[] f = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 0 || f[0].StartsWith("#"))
                {
                    continue;
                }
                switch (f[0])
                {
                    case "image":
                        if (Hex(f[1]) != EngineMap.Canon || !EngineMap.Known)   // the table is canon; EngineMap places it
                        {
                            Log.Info($"native: agent pool patch skipped: it was made for image {f[1]}/{f[2]}, this is {stamp:x8}/{sizeOfImage:x}");
                            return VanillaCap;
                        }
                        break;
                    case "capacity_step":
                        step = int.Parse(f[1]);
                        break;
                    case "capacity_max":
                        max = int.Parse(f[1]);
                        break;
                    case "site":
                        sites.Add(((int)Hex(f[1]), int.Parse(f[2]), int.Parse(f[3]), Hex(f[4]), long.Parse(f[5]), long.Parse(f[6]),
                            long.Parse(f[7]), HexBytes(f[8])));
                        break;
                }
            }
            if (step <= 0 || max <= 0 || sites.Count == 0)
            {
                Log.Info("native: agent pool patch skipped: native_agentpool.txt is incomplete");
                return VanillaCap;
            }
            int capacity = Math.Min((cap + step - 1) / step * step, max);
            var canonRvas = new int[sites.Count];
            for (int k = 0; k < sites.Count; k++) canonRvas[k] = sites[k].Rva;
            if (!EngineMap.All(out string poolWhy, canonRvas))
            {
                Log.Info("native: agent pool patch skipped: " + poolWhy);
                return VanillaCap;
            }
            foreach (var s in sites)
            {
                if (!EngineMap.IsCanon)
                {
                    // Another build: the patch rewrites only the s.Size-byte immediate/displacement at s.Offset, so that
                    // value must be the old one (the instruction's encoding around it may differ: registers re-allocated).
                    long have = s.Size == 4 ? Marshal.ReadInt32(EngineMap.Must(s.Rva) + s.Offset) : s.Size == 8 ? Marshal.ReadInt64(EngineMap.Must(s.Rva) + s.Offset)
                              : s.Size == 2 ? Marshal.ReadInt16(EngineMap.Must(s.Rva) + s.Offset) : Marshal.ReadByte(EngineMap.Must(s.Rva) + s.Offset);
                    if (have != s.Old)
                    {
                        Log.Info($"native: agent pool patch skipped: site 0x{s.Rva:X} (now 0x{EngineMap.Rva(s.Rva):X}) holds 0x{have:X}, not 0x{s.Old:X}");
                        return VanillaCap;
                    }
                    continue;
                }
                var current = new byte[s.Bytes.Length];
                Marshal.Copy(EngineMap.Must(s.Rva), current, 0, current.Length);
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] != s.Bytes[i])
                    {
                        Log.Info($"native: agent pool patch skipped: site 0x{s.Rva:X} does not match (DLL changed or already patched)");
                        return VanillaCap;
                    }
                }
            }
            int textStart = int.MaxValue, textEnd = 0;
            foreach (var s in sites)
            {
                int r = EngineMap.Rva(s.Rva);   // this build's
                textStart = Math.Min(textStart, r);
                textEnd = Math.Max(textEnd, r + s.Bytes.Length);
            }
            IntPtr start = image + textStart;
            var length = (UIntPtr)(uint)(textEnd - textStart);
            VirtualProtect(start, length, PageExecuteReadWrite, out uint old);
            foreach (var s in sites)
            {
                long value = s.A * capacity / s.D + s.B;
                byte[] bytes = BitConverter.GetBytes(value);
                Marshal.Copy(bytes, 0, EngineMap.Must(s.Rva) + s.Offset, s.Size);
            }
            VirtualProtect(start, length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), start, length);
            Log.Info($"native: agent pools 2040 -> {capacity} ({sites.Count} sites patched, Mission {(sites.Find(x => x.Old == 0x1184B40).A * capacity + sites.Find(x => x.Old == 0x1184B40).B) / 1048576} MB)");
            return capacity;
        }

        private static long Hex(string s) => long.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private static byte[] HexBytes(string s)
        {
            var bytes = new byte[s.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = byte.Parse(s.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            return bytes;
        }

        private static IntPtr FindUnique(string module, byte[] signature)
        {
            IntPtr baseAddress = GetModuleHandle(module);
            if (baseAddress == IntPtr.Zero)
            {
                Log.Info($"native: {module} not loaded");
                return IntPtr.Zero;
            }
            int peOffset = Marshal.ReadInt32(baseAddress + 0x3C);
            short sectionCount = Marshal.ReadInt16(baseAddress + peOffset + 6);
            short optionalSize = Marshal.ReadInt16(baseAddress + peOffset + 20);
            IntPtr section = baseAddress + peOffset + 24 + optionalSize;
            for (int s = 0; s < sectionCount; s++, section += 40)
            {
                string name = Marshal.PtrToStringAnsi(section, 8).TrimEnd('\0');
                if (name != ".text")
                {
                    continue;
                }
                int virtualSize = Marshal.ReadInt32(section + 8);
                int rva = Marshal.ReadInt32(section + 12);
                var text = new byte[virtualSize];
                Marshal.Copy(baseAddress + rva, text, 0, virtualSize);
                var hits = new List<int>();
                for (int i = 0; i <= text.Length - signature.Length && hits.Count < 2; i++)
                {
                    int k = 0;
                    while (k < signature.Length && text[i + k] == signature[k]) k++;
                    if (k == signature.Length) hits.Add(i);
                }
                if (hits.Count != 1)
                {
                    Log.Info($"native: signature {BitConverter.ToString(signature)} matched {hits.Count} times; patch skipped");
                    return IntPtr.Zero;
                }
                return baseAddress + rva + hits[0];
            }
            return IntPtr.Zero;
        }

        private static void WriteBytes(IntPtr address, byte[] bytes)
        {
            VirtualProtect(address, (UIntPtr)bytes.Length, PageExecuteReadWrite, out uint old);
            Marshal.Copy(bytes, 0, address, bytes.Length);
            VirtualProtect(address, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), address, (UIntPtr)bytes.Length);
        }
    }
}
