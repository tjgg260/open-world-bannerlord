using System;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Lets the engine load very large xml files (the open world's scene.xscene, every settlement baked in: ~190 MB).
    /// Each xml document is parsed into one fixed 32 MB pool (TaleWorlds.Native.dll, document setup at 0x415330:
    /// "mov edx, 0x2000000" + allocate); every allocation from it checks "offset + size &lt;= 0x2000000" inline and, past
    /// the end, hands back null -- which the scene loader then writes through (access violation at 0x2a1c39 /
    /// 0x2a1e42). The patch allocates <see cref="PoolBytes"/> instead and raises the 24 inline checks to match.
    /// Also the scene's entity table (scene + 0x990c8, slots at +0x50): created by 0x406da0 with room for 0x40000
    /// (262,144) entities and never grown -- slot allocation (0x407b80) writes past the end once a scene holds more
    /// (access violation at 0x407bba). Raised to <see cref="EntitySlots"/>.
    /// And the scratch list the scene builds of its entities after loading (0x1aa010): a 1 MB local pool (one pointer
    /// per entity, the list doubling inside it), null past the end (access violation at 0x1aa2dd); raised to
    /// <see cref="ScratchBytes"/>.
    /// Only for this exact DLL build (image stamp) and only if every site still has its original bytes; all or nothing.
    /// </summary>
    internal static class XmlPoolPatch
    {
        [DllImport("kernel32", SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

        [DllImport("kernel32")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

        [DllImport("kernel32")]
        private static extern IntPtr GetCurrentProcess();

        private const int OriginalBytes = 0x2000000;    // 32 MB
        /// <summary>The pool size patched in, in bytes: xml_pool_mb, or 4x the module's largest scene.xscene (512..1792 MB).</summary>
        public static int PoolBytes { get; private set; } = XmlPoolRules.BasePoolMb << 20;

        private static long LargestSceneBytes(string root)
        {
            long max = 0;
            try
            {
                string dir = System.IO.Path.Combine(root, "SceneObj");
                if (!System.IO.Directory.Exists(dir)) return 0;
                foreach (string sub in System.IO.Directory.GetDirectories(dir))
                {
                    string f = System.IO.Path.Combine(sub, "scene.xscene");
                    if (System.IO.File.Exists(f)) max = Math.Max(max, new System.IO.FileInfo(f).Length);
                }
            }
            catch (Exception) { }
            return max;
        }
        private const int OriginalSlots = 0x40000;      // 262,144 entities per scene
        public const int EntitySlots = 0x400000;        // 4,194,304 (16 bytes each: 64 MB)

        private const int OriginalScratch = 0x100000;   // 1 MB
        public const int ScratchBytes = 0x4000000;      // 64 MB

        /// <summary>"mov edx, 0x100000" (allocation) and the "cmp eax, 0x100000" checks in 0x1aa010 and its hash-set insert 0x1c9020.</summary>
        private static readonly int[] ScratchImms = { 0x1aa05e, 0x1aa189, 0x1aa2a1, 0x1aa32a, 0x1aa39c, 0x1aa612, 0x1c9081 };   // NOT 0x1ca1f7 (bucket allocator 0x1ca1d0): patching it broke settlement loading

        /// <summary>Immediate operand of "mov edx, 0x40000" in the entity table constructor (0x406da0).</summary>
        private const int EntitySlotsImm = 0x406e65;

        /// <summary>Immediate operand (imm32) of "mov edx, 0x2000000": the pool's allocation size.</summary>
        private const int AllocImm = 0x415385;

        /// <summary>Immediate operands of the pool's inline "cmp reg, 0x2000000" capacity checks: the scene entity
        /// loader (0x2a13e0), document setup (0x415330), node creation (0x4166b0, 0x338d40) and arrays (0x33ae50).</summary>
        private static readonly int[] CheckImms =
        {
            0x2a158b, 0x2a174a, 0x2a180c, 0x2a18d8, 0x2a1956, 0x2a1a20, 0x2a1aa5, 0x2a1b0e, 0x2a1b84, 0x2a1c2b, 0x2a1d79,
            0x2a1e34, 0x2a2095, 0x2a2111, 0x338d9a, 0x338e32, 0x33ae81, 0x4153be, 0x41541b, 0x41547b, 0x415590, 0x415604,
            0x415716, 0x4166f8,
        };

        /// <summary>10385.0f: the engine's hard position limit. Agents, movement targets and positions handed to the
        /// engine are clamped to x,y in [-100, 10385] (0x6d68a0 logs "Position X value is bigger than limit"; 0x686190,
        /// 0x686d95, 0x5acbb0, 0x5b2cd0, 0x361d49 clamp silently), and a scene without its own boundary gets a default
        /// boundary square up to it (0x1c30d0) and a default bounding box (0x4c89e0). A 17 km+ open world needs more.
        /// Sites: the shared .rdata constant, the box constant's x/y, the boundary square's and the clamp's stores.</summary>
        private const int OriginalLimit = 0x46224400;   // 10385.0f
        public const int PositionLimit = 0x48435000;    // 200000.0f
        private static readonly int[] LimitSites = { 0xb2e374, 0xb2f6a0, 0xb2f6a4, 0x1c32dd, 0x1c32f1, 0x1c330c, 0x1c3313, 0x6d69db, 0x6d6a1e };

        public static bool Applied { get; private set; }

        public static void Apply()
        {
            try
            {
                string root = ModulePaths.Own;
                // A/B tests against the unpatched engine: no_world_patches.txt skips them all, or only the groups it
                // names ("pool", "entities", "scratch", "limit", "removal").
                string skip = System.IO.File.Exists(System.IO.Path.Combine(root, "no_world_patches.txt"))
                    ? System.IO.File.ReadAllText(System.IO.Path.Combine(root, "no_world_patches.txt")) : null;
                bool named = skip != null && System.Text.RegularExpressions.Regex.IsMatch(skip, "pool|entities|scratch|limit|removal");
                if (skip != null && !named)
                {
                    Log.Info("xml pool patch: skipped (no_world_patches.txt)");
                    return;
                }
                bool Use(string group) => skip == null || !skip.Contains(group);
                if (skip != null) Log.Info("xml pool patch: skipping " + skip.Trim());
                // Addresses are canon (0x6ac88eb2), resolved for the running build through EngineMap.
                IntPtr image = EngineMap.Image;
                if (!EngineMap.Known)
                {
                    Log.Info("xml pool patch: not applied, " + EngineMap.Status);
                    return;
                }
                long largest = LargestSceneBytes(root);
                if (Use("arena")) PhysicsArenaPatch.Apply(largest);
                PoolBytes = XmlPoolRules.PoolMbFor(BattleSettings.XmlPoolMb, largest) << 20;
                Log.Info($"xml pool patch: pool {PoolBytes >> 20} MB (xml_pool_mb={BattleSettings.XmlPoolMb}; largest scene.xscene {largest >> 20} MB)");
                var sites = new System.Collections.Generic.List<(int Rva, int Original, int Value)>();
                if (Use("pool")) foreach (int rva in new[] { AllocImm }.Concat(CheckImms)) sites.Add((rva, OriginalBytes, PoolBytes));
                if (Use("entities")) sites.Add((EntitySlotsImm, OriginalSlots, EntitySlots));
                if (Use("scratch")) foreach (int rva in ScratchImms) sites.Add((rva, OriginalScratch, ScratchBytes));
                if (Use("limit")) foreach (int rva in LimitSites) sites.Add((rva, OriginalLimit, PositionLimit));
                foreach (var site in sites)
                {
                    if (EngineMap.At(site.Rva) == IntPtr.Zero)
                    {
                        Log.Info("xml pool patch: not applied, " + EngineMap.Why(site.Rva));
                        return;
                    }
                    int v = Marshal.ReadInt32(EngineMap.At(site.Rva));
                    if (v != site.Original && v != site.Value)
                    {
                        Log.Info($"xml pool patch: not applied, unexpected bytes at {site.Rva:x} ({v:x8})");
                        return;
                    }
                }
                foreach (var site in sites)
                {
                    IntPtr at = EngineMap.At(site.Rva);
                    VirtualProtect(at, (UIntPtr)4, 0x40, out uint old);
                    Marshal.WriteInt32(at, site.Value);
                    VirtualProtect(at, (UIntPtr)4, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)4);
                }
                Applied = true;
                Log.Info($"xml pool patch: xml documents now parse into a {PoolBytes >> 20} MB pool (was {OriginalBytes >> 20} MB), " +
                         $"scenes hold up to {EntitySlots} entities (was {OriginalSlots}), positions up to 200 km (was 10385 m); {sites.Count} sites");
                if (Use("removal"))
                {
                    foreach (var code in CodePatches)
                    {
                        WriteCode(image, code.Rva, code.Original, code.Patched, code.What);
                    }
                    if (BattleSettings.EnginePatches && BattleSettings.BattleFidelityTrades)
                    {
                        foreach (var code in BattlePatches)
                        {
                            WriteCode(image, code.Rva, code.Original, code.Patched, code.What);
                        }
                    }
                    else
                    {
                        Log.Info("battle fidelity trades off (battle_fidelity_trades=0, the default): the engine's own crowd contact solver, " +
                                 "physics substeps and AI remounting of loose horses");
                    }
                }
                // Opt-in (load_near.txt in the module folder): every scene is created with "don't load invisible
                // entities" on (scene+0x11, what Scene.SetDontLoadInvisibleEntities sets; the constructor 0x19e210
                // clears it at 0x19f095). Settlements baked "visible only when editing" then cost nothing until the
                // player comes within sight.
                if (System.IO.File.Exists(System.IO.Path.Combine(ModulePaths.Own, "load_near.txt")))
                {
                    WriteCode(image, 0x19f095, "c6471100", "c6471101", "scenes skip loading invisible entities (load_near.txt)");
                }
            }
            catch (Exception ex)
            {
                Log.Info($"xml pool patch failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Instruction rewrites for scenes with a million entities, each applied only over its exact original
        /// bytes.</summary>
        private static readonly (int Rva, string Original, string Patched, string What)[] CodePatches =
        {
            // Entity removal (0x407640) finds the entity in the scene's list of every entity by scanning from the
            // front: a million-entity scene pays ~1M compares per removal (20% of the main thread). Entities that come
            // and go (agents, effects, streamed patches) sit at the back, so scan from the back; same result.
            (0x407672,
             "488b83d0000000488b8bc8000000483bc8743948393974094883c108483bc875f2483bc87426",
             "488b83d00000004889c1483b8bc800000074394883e90848393975ee90909090909090909090",
             "entity removal searches the entity list from the back"),
            // Agent contacts past the per-frame cap (16,256) are dropped, and each one is reported by 0x67B6C0 ("Possible
            // spawn or teleport problem ... Too many physics contacts between agents": two rgl log lines, heap-built
            // strings). A 10,000-man battle passes the cap every frame: ~20,000 log lines a second, every thread queued
            // on the logger's mutex, a 1.36 GB log. The contact is already dropped and no caller reads a result, so
            // the report returns at once (tools/re/battle_deadlock_notes.md, "Frame cost at 10k").
            (0x67B6C0, "488bc455", "c38bc455", "agent contact overflow is no longer logged per contact"),
            // Navmesh "nearest face" (0x4041C0): when the spatial grid finds no face near the position it scanned every
            // face of the navmesh -- 3.5M on the whole map -- and each agent standing off the navmesh (townsfolk on a
            // fresh piece, a mirrored party in water) asked again every frame from its face update (0x5F50D1), inside
            // the agent parallel-for: 150-180 ms frames while a town streamed in. Far positions now get "no face", which
            // every caller already handles (tools/re/battle_deadlock_notes.md, "Streaming stall").
            (0x404260, "0f85ac020000", "e9ad02000090", "navmesh nearest-face lookup no longer scans every face for far positions"),
        };

        /// <summary>Battle performance: engine changes that trade a little simulation fidelity for frame time in big battles
        /// (tools/re/battle_deadlock_notes.md, "All-fighting 10k plan"). Off by default since 2026-11-08 -- the user wants no
        /// functionality traded for frame rate -- and applied only with battle_fidelity_trades=1 (and battle_engine_patches on).
        /// Entries without a description belong to the one before.</summary>
        private static readonly (int Rva, string Original, string Patched, string What)[] BattlePatches =
        {
            // Agent-agent contact solver: each island of touching agents is solved serially, 9-10 passes for islands of
            // 13+ agents (table built in 0x67C4B0, indexed by island size). A 10k melee is a few islands of thousands,
            // each on one thread while the rest wait at the barrier: 3 passes (crowds settle a little more slowly).
            (0x67C6A6, "c744247409000000", "c744247403000000", "contact solver: 3 passes for big crowds of touching agents"),
            (0x67C6AE, "c744247c09000000", "c744247c03000000", null),
            (0x67C6B6, "c7458409000000", "c7458403000000", null),
            (0x67C6BD, "c7458c09000000", "c7458c03000000", null),
            (0x67C6C4, "c7459409000000", "c7459403000000", null),
            (0x67C6CB, "c7459c09000000", "c7459c03000000", null),
            (0x67C6D2, "c745a409000000", "c745a403000000", null),
            (0x67C6D9, "c745ac09000000", "c745ac03000000", null),
            (0x67C6E0, "c745b409000000", "c745b403000000", null),
            (0x67C6E7, "c745bc09000000", "c745bc03000000", null),
            (0x67C6EE, "c745c409000000", "c745c403000000", null),
            (0x67C6F5, "c745cc09000000", "c745cc03000000", null),
            (0x67C745, "c745d409000000", "c745d403000000", null),
            (0x67C74C, "c745dc0a000000", "c745dc03000000", null),
            (0x67C753, "c745e40a000000", "c745e403000000", null),
            (0x67C75A, "c745ec0a000000", "c745ec03000000", null),
            (0x67C761, "c745f40a000000", "c745f403000000", null),
            (0x67C768, "c745fc0a000000", "c745fc03000000", null),
            // Physics substeps owed per frame (fixed 30 Hz) capped at 2 instead of 4: at 10 fps the main thread ran 3
            // blocking PhysX steps back to back. Below 15 fps ragdolls and props run slower; agents are not PhysX actors.
            (0x3707A1, "83f804", "83f802", "physics: at most 2 substeps a frame"),
            // AI looking for a riderless horse walks every agent slot to see whether anyone else claimed it (O(N^2) late in
            // a cavalry battle): skipped -- AI no longer remounts loose horses. The branch is the agent's Mount event
            // (test r8b, 2 = EventControlFlag.Mount): a Player-controlled agent ([rdi+0x568] == 2) takes its interaction
            // agent (the focused horse, [rdi+0x498]), the AI calls the search (0x5D8950); both then skip on a negative
            // index (js). Only the search call is answered now (mov eax, -1). Before, the jump at 0x5F1A9B was made
            // unconditional, which skipped the PLAYER's mount too: nobody could get on a horse (playtests, 2026-10-16..18).
            (0x5F1A92, "e8b96efeff", "b8ffffffff", "AI no longer searches every agent for a free horse (the player still mounts)"),
        };

        private static void WriteCode(IntPtr image, int rva, string originalHex, string patchedHex, string what)
        {
            byte[] original = Hex(originalHex), patched = Hex(patchedHex);
            IntPtr at = EngineMap.At(rva);   // rva is canon (0x6ac88eb2)
            what = what ?? "";
            if (at == IntPtr.Zero)
            {
                Log.Info($"code patch '{what}' not applied: {EngineMap.Why(rva)}");
                return;
            }
            var current = new byte[original.Length];
            Marshal.Copy(at, current, 0, current.Length);
            if (current.SequenceEqualTo(patched)) return;
            // A call rel32 is compared by its target (the displacement moves between builds).
            bool sameCall = original.Length == 5 && original[0] == 0xE8 && current[0] == 0xE8
                            && EngineMap.Rva(rva + 5 + BitConverter.ToInt32(original, 1)) == EngineMap.Rva(rva) + 5 + BitConverter.ToInt32(current, 1);
            if (!sameCall && !current.SequenceEqualTo(original))
            {
                Log.Info($"code patch '{what}' not applied: unexpected bytes at {rva:x}");
                return;
            }
            VirtualProtect(at, (UIntPtr)patched.Length, 0x40, out uint old);
            Marshal.Copy(patched, 0, at, patched.Length);
            VirtualProtect(at, (UIntPtr)patched.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)patched.Length);
            if (what.Length > 0) Log.Info($"code patch: {what}");
        }

        private static byte[] Hex(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
            return b;
        }

        private static bool SequenceEqualTo(this byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static int[] Concat(this int[] a, int[] b)
        {
            var r = new int[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }
    }
}
