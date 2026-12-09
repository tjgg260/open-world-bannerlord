using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// WorldStatics (WorldStatics.cs, compiled here unchanged; HOTFIX_0_1_1 rows 35 and 36): a static field that holds a world's
    /// agents or entities registers a clear, and the clears run as a world ends and before the next one opens
    /// (world_statics_clear). Row 36 was one such field left full through a load: the game died as a town's cast was set out
    /// (runs 20261115_011531, 20261115_014325, 20261115_042559; with the clears, run 20261115_054145 passes).
    /// The rules held here: nothing is cleared with the switch off, what held something is named with how much, a clear that
    /// throws does not stop the others, and a second run is harmless. The last two tests read the source: the two calls that run
    /// the clears are still where they must be, and no two fields register under one name.
    /// </summary>
    [Collection("BattleSettings")]
    public class WorldStaticsTests : IDisposable
    {
        public WorldStaticsTests() => BattleSettings.Override("world_statics_clear", "1");
        public void Dispose() => BattleSettings.Override("world_statics_clear", Shipped());   // as the profile has it, for the next test

        /// <summary>A name no other test or run of this one has used: the register is one list for the whole process.</summary>
        private static string Name(string field) => "WorldStaticsTests." + field + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);

        /// <summary>The switch's value in the shipping profile built into the DLL, or null when it has no line there.</summary>
        private static string Shipped()
        {
            foreach (string raw in BattleSettings.ProfileText().Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("world_statics_clear=")) return line.Substring("world_statics_clear=".Length).Trim();
            }
            return null;
        }

        [Fact]
        public void The_shipped_profile_and_the_code_agree_on_the_switch()
        {
            string shipped = Shipped();
            Assert.True(shipped == "0" || shipped == "1", "world_statics_clear is not in the shipping profile as 0 or 1: " + (shipped ?? "missing"));
            BattleSettings.Override("world_statics_clear", null);   // no line at all: the code's own default
            Assert.Equal(shipped == "1", BattleSettings.WorldStaticsClear);
            BattleSettings.Override("world_statics_clear", shipped);
            Assert.Equal(shipped == "1", BattleSettings.WorldStaticsClear);
        }

        [Fact]
        public void With_the_switch_off_nothing_is_cleared()
        {
            BattleSettings.Override("world_statics_clear", "0");
            var held = new List<int> { 1, 2, 3 };
            Assert.True(WorldStatics.Register(Name("off"), held));
            int runs = WorldStatics.Runs;
            WorldStatics.WorldEnded();
            WorldStatics.WorldOpening();
            Assert.Equal(3, held.Count);
            Assert.Equal(runs, WorldStatics.Runs);
        }

        [Fact]
        public void A_collection_is_cleared_and_named_with_what_it_held()
        {
            string name = Name("list");
            var held = new HashSet<string> { "a", "b", "c" };
            int before = WorldStatics.Registered;
            Assert.True(WorldStatics.Register(name, held));
            Assert.Equal(before + 1, WorldStatics.Registered);
            int runs = WorldStatics.Runs;

            WorldStatics.WorldEnded();

            Assert.Empty(held);
            Assert.Equal(runs + 1, WorldStatics.Runs);
            Assert.Contains(name + " 3", WorldStatics.LastRun);
            Assert.Contains("as the world ended", WorldStatics.LastRun);
            Assert.Contains(Log.Lines, l => l.StartsWith("world statics: ") && l.Contains(name + " 3") && l.EndsWith("(world_statics_clear)"));
        }

        [Fact]
        public void A_dictionary_registers_as_it_is()
        {
            string name = Name("table");
            var held = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
            Assert.True(WorldStatics.Register(name, held));
            WorldStatics.WorldOpening();
            Assert.Empty(held);
            Assert.Contains(name + " 2", WorldStatics.LastRun);
            Assert.Contains("as the world is about to open", WorldStatics.LastRun);
        }

        [Fact]
        public void A_single_field_is_let_go_by_its_own_clear()
        {
            string name = Name("field");
            object field = new object();
            Assert.True(WorldStatics.Register(name, () => field = null, () => field != null ? 1 : 0));
            WorldStatics.WorldEnded();
            Assert.Null(field);
            Assert.Contains(name + " 1", WorldStatics.LastRun);
        }

        [Fact]
        public void A_clear_without_a_count_still_runs()
        {
            string name = Name("nocount");
            int cleared = 0;
            Assert.True(WorldStatics.Register(name, () => cleared++));
            WorldStatics.WorldEnded();
            Assert.Equal(1, cleared);
            Assert.DoesNotContain(name, WorldStatics.LastRun);   // it cannot say what it held: it is cleared, not named
        }

        [Fact]
        public void What_held_nothing_is_cleared_but_not_named()
        {
            string name = Name("empty");
            var held = new List<int>();
            Assert.True(WorldStatics.Register(name, held));
            WorldStatics.WorldEnded();
            Assert.DoesNotContain(name, WorldStatics.LastRun);
        }

        [Fact]
        public void A_second_run_finds_nothing_and_harms_nothing()
        {
            string name = Name("twice");
            var held = new List<int> { 7 };
            Assert.True(WorldStatics.Register(name, held));
            WorldStatics.WorldEnded();
            Assert.Contains(name + " 1", WorldStatics.LastRun);
            WorldStatics.WorldOpening();
            Assert.Empty(held);
            Assert.DoesNotContain(name, WorldStatics.LastRun);
        }

        [Fact]
        public void A_clear_that_throws_does_not_stop_the_others()
        {
            string bad = Name("throws"), good = Name("after");
            bool throwNow = true;
            var held = new List<int> { 1, 2 };
            // the bad one first, so the good one's clear comes after the throw
            Assert.True(WorldStatics.Register(bad, () => { if (throwNow) throw new InvalidOperationException("the test's own failure"); }, () => 1));
            Assert.True(WorldStatics.Register(good, held));
            try
            {
                WorldStatics.WorldEnded();   // must not throw: a world's end goes on
                Assert.Empty(held);
                Assert.Contains("FAILED", WorldStatics.LastRun);
                Assert.Contains(bad + ": InvalidOperationException: the test's own failure", WorldStatics.LastRun);
                Assert.Contains(good + " 2", WorldStatics.LastRun);
            }
            finally { throwNow = false; }   // the entry stays in the process's register: harmless from here on
            WorldStatics.WorldOpening();
            Assert.DoesNotContain("FAILED", WorldStatics.LastRun);
        }

        [Fact]
        public void A_registration_without_a_name_or_a_clear_is_refused()
        {
            int before = WorldStatics.Registered;
            Assert.False(WorldStatics.Register<int>(null, new List<int>()));
            Assert.False(WorldStatics.Register<int>(Name("nolist"), (ICollection<int>)null));
            Assert.False(WorldStatics.Register(Name("noclear"), (Action)null));
            Assert.False(WorldStatics.Register(null, () => { }));
            Assert.Equal(before, WorldStatics.Registered);
        }

        // ------------------------------------------------------------------ the source

        private static readonly Lazy<string> Src = new Lazy<string>(() =>
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "WorldStatics.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
        });

        /// <summary>A merge that drops either call leaves the registrations in place and the statics full: nothing else would say.</summary>
        [Fact]
        public void The_two_calls_that_run_the_clears_are_in_place()
        {
            string[] world = File.ReadAllLines(Path.Combine(Src.Value, "LivingWorld.cs"));
            int opening = Array.FindIndex(world, l => l.Contains("WorldStatics.WorldOpening();"));
            int openNew = Array.FindIndex(world, l => l.Contains("MissionState.OpenNew(\"SimpleMountedPlayer\""));
            Assert.True(opening >= 0, "LivingWorld.cs no longer calls WorldStatics.WorldOpening()");
            Assert.True(openNew >= 0, "LivingWorld.cs no longer opens the world mission as this test knows it");
            Assert.True(opening < openNew, "WorldStatics.WorldOpening() must run before the world mission is opened");
            Assert.Equal(1, world.Count(l => l.Contains("MissionState.OpenNew(")));   // a second way in would need its own call

            string exit = File.ReadAllText(Path.Combine(Src.Value, "Gameplay", "World", "WorldExit.cs"));
            Match ends = Regex.Match(exit, @"private void WorldEnds\(string by\)\s*\{(?<body>.*?)\n        \}", RegexOptions.Singleline);
            Assert.True(ends.Success, "WorldExit.WorldEnds not found as this test knows it");
            Assert.Contains("WorldStatics.WorldEnded();", ends.Groups["body"].Value);
        }

        [Fact]
        public void Every_registration_has_its_own_name()
        {
            var seen = new Dictionary<string, string>();
            var twice = new List<string>();
            int count = 0;
            foreach (string path in Directory.EnumerateFiles(Src.Value, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(path) == "WorldStatics.cs") continue;   // its own summary shows the pattern
                foreach (Match m in Regex.Matches(File.ReadAllText(path), @"WorldStatics\.Register\(\s*""(?<name>[^""]+)"""))
                {
                    count++;
                    string name = m.Groups["name"].Value;
                    Assert.Matches(@"^[A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*$", name);   // "Class.Field", as the source scan reads it
                    if (seen.TryGetValue(name, out string first)) twice.Add($"{name} in {Path.GetFileName(first)} and {Path.GetFileName(path)}");
                    else seen[name] = path;
                }
            }
            Assert.True(twice.Count == 0, "registered twice under one name: " + string.Join("; ", twice));
            Assert.True(count >= 41, $"only {count} registrations left in the source (41 on 2026-11-15): a merge lost some");
        }

        /// <summary>A static collection of native pointers is the same fault with no Agent in sight: TerrainLod.Pending kept one
        /// world's terrain nodes through a save, menu and load, and the next world read freed memory (runs 20261207_171907,
        /// 20261207_175024, 20261207_172655). Each such field registers a clear, or is listed here with why it need not.</summary>
        [Fact]
        public void A_static_collection_of_native_pointers_registers_or_is_listed()
        {
            var listed = new Dictionary<string, string>
            {
                ["TerrainLod.PendingSince"] = "cleared by TerrainLod.Pending's clear",
                ["TerrainLod.PendingWarned"] = "cleared by TerrainLod.Pending's clear",
                ["TerrainLod.SkipWarned"] = "cleared by TerrainLod.Pending's clear",
                ["TerrainLod.Deferred"] = "detached engine heap blocks, freed in any world; the rest freed at the mission's end",
                ["TerrainLod.Kept"] = "keyed by texture address, only compared; not reviewed further (12-07)",
                ["FloraStream._changedViews"] = "the engine's flora kinds, shared by every scene; put back at the world's end",
                ["MoverBodies.Seen"] = "its own Clear at the mission's start",
                ["PhysxChurn._installed"] = "process-wide vtable slots, not a world's",
                ["PhysxShapeSets.RefFns"] = "PhysX_64.dll function addresses, process-wide",
                ["PhysxShapeSets.RelFns"] = "PhysX_64.dll function addresses, process-wide",
                ["PhysxShapeSets.TypeFns"] = "PhysX_64.dll function addresses, process-wide",
                ["SiegeScope._hidden"] = "its own ClearHidden",
                ["CultureAtmospheres.Orphans"] = "destroyed at the world's end by its owner",
                ["NativeRiverWater.Stubs"] = "engine resources by name, not a world's",
                ["PerfAll.TrailNames"] = "our own name buffers, process-wide",
                ["PrtWindow.Late"] = "our own buffers, flushed by its owner",
                ["StreamFade.Fades"] = "its own Clear",
                ["StreamFade.Done"] = "emptied every tick",
                ["TerrainFloraMasks.Mapped"] = "our own file mappings by base address, disposed by Free",
                ["TerrainPalettes.TextCache"] = "engine-wide materials and our own blocks",
                ["TerrainPalettes.Blocks"] = "engine-wide materials and our own blocks",
                ["TerrainPalettes.LayerOfMaterial"] = "engine-wide materials and our own blocks",
                ["NavIslandPatch._byId"] = "rebuilt when the navmesh pointer changes",
            };
            var field = new Regex(@"^\s*(?:private|internal|public)\s+static\s+(?:readonly\s+)?(?<type>[A-Za-z_.]*(?:List|HashSet|Dictionary|Queue|Stack|ConcurrentDictionary)<[^=;(]*U?IntPtr[^=;(]*>)\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:=|;|$)");
            var missing = new List<string>();
            int found = 0;
            foreach (string path in Directory.EnumerateFiles(Src.Value, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains(Path.Combine("Gameplay", "Tests"))) continue;   // the test words' own scratch state
                string text = File.ReadAllText(path), cls = Path.GetFileNameWithoutExtension(path);
                foreach (string line in text.Split('\n'))
                {
                    Match m = field.Match(line);
                    if (!m.Success) continue;
                    found++;
                    string name = cls + "." + m.Groups["name"].Value;
                    if (text.Contains("WorldStatics.Register(\"" + name + "\"") || listed.ContainsKey(name)) continue;
                    missing.Add(name);
                }
            }
            Assert.True(found >= 15, $"only {found} static pointer collections found: the scan no longer reads the source as it was written");
            Assert.True(missing.Count == 0, "static collections of native pointers with no WorldStatics.Register and no line here: " + string.Join(", ", missing));
        }
    }
}
