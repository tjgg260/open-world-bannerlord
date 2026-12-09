using System;
using System.IO;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The engine compiles a scene's terrain shaders once and caches them per module and scene
    /// (ProgramData\Mount and Blade II Bannerlord\Shaders\TerrainShaders\&lt;module&gt;\&lt;scene&gt;), with a header beside the
    /// scene (SceneObj\&lt;scene&gt;\ShaderCache); they bake in the terrain layer materials. The world builder clears both when
    /// it rebuilds, but a module copy (the test copies link this module's SceneObj) or a restored scene can still meet
    /// shaders compiled for another build: 2026-10-19 the countryside drew solid red with the 10-14 palette; 2026-10-24 a
    /// build 36 restored by robocopy kept its old file times under a cache compiled at 16:58 for build 38, so the old
    /// "cache newer than the scene" test kept it and Epicrotea's ground drew as a flat reflective sheet.
    /// Now the cache is keyed on the scene's content: the name, size and exact write time of scene.xscene,
    /// scene.xscene.baked and terrain.bin go into a stamp beside the cache (TerrainShaders\&lt;module&gt;\&lt;scene&gt;.cwe_stamp)
    /// when the world loads; a missing or different stamp drops the compiled shaders first (the engine recompiles them during the
    /// load). A restore, a backup or a copy can then never resurrect a cache compiled for other files.
    /// The header stays: test copies share it through the SceneObj junction, so dropping it for one module's stamp took it from the
    /// others. The engine compares it at every load (0x42d3b0) and rewrites it itself; what that check clears is the scene folder
    /// only, never the compiled shaders in ProgramData.
    /// </summary>
    internal static class TerrainShaderCache
    {
        private static readonly string[] KeyFiles = { "scene.xscene", "scene.xscene.baked", "terrain.bin" };

        public static void DropIfStale(string scene)
        {
            try
            {
                string sceneDir = Path.Combine(ModulePaths.Own, "SceneObj", scene);
                if (!File.Exists(Path.Combine(sceneDir, "scene.xscene"))) return;
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                           "Mount and Blade II Bannerlord", "Shaders", "TerrainShaders");
                string moduleDir = Path.Combine(root, Path.GetFileName(ModulePaths.Own.TrimEnd('\\', '/')));
                string dir = Path.Combine(moduleDir, scene);
                string stampPath = Path.Combine(moduleDir, scene + ".cwe_stamp");
                string[] keyFiles = KeyFiles.Select(n => Path.Combine(sceneDir, n)).Where(File.Exists)
                    // (the palettes the load draws, WorldFiles: in a module with several worlds another world's rebuild no longer
                    // drops this one's shaders; with one world's file the key is the same as before)
                    .Concat(new[] { WorldFiles.Pick("terrain_palettes", ".txt", out _) }.Where(p => p != null))
                    .Concat(new[] { Path.Combine(ModulePaths.Own, "ModuleData", "terrain_materials.xml") }.Where(File.Exists))
                    .ToArray();
                string key = string.Join("|", keyFiles.Select(p => { var fi = new FileInfo(p); return $"{fi.Name}:{fi.Length}:{fi.LastWriteTimeUtc.Ticks}"; }));
                string stamp = File.Exists(stampPath) ? File.ReadAllText(stampPath).Trim() : null;
                string mapping = Path.Combine(dir, "D3D11", "shader_mapping.bin");
                if (BattleSettings.TerrainShaderPack && File.Exists(mapping))
                {
                    // A cache compiled under another game build (0.1's players on 1.5.6, then the game updates): the engine throws it
                    // away and compiles cold anyway, so it counts as no cache and the pack for this build may seed (11-14).
                    // Any doubt keeps today's behaviour: an odd read never seeds over a player's cache.
                    string had = ShaderMappingHeader.Changeset(mapping, out string odd), game = GameChangeset();
                    if (had == null || game == null)
                        Log.Info($"terrain shaders: kept {dir} as it is (its changeset {(had == null ? "unreadable: " + odd : had)}, this game's {game ?? "unreadable"})");
                    else if (had != game)
                    {
                        Directory.Delete(dir, true);
                        Log.Info($"terrain shaders: dropped {dir} (compiled under game changeset {had}, this game is {game}; the engine would recompile it)");
                    }
                }
                if (BattleSettings.TerrainShaderPack && !File.Exists(mapping) &&
                    SeedFromPack(scene, keyFiles, dir))
                {
                    Directory.CreateDirectory(moduleDir);
                    File.WriteAllText(stampPath, key);   // the pack was compiled for these files (checked), so it is this load's cache
                    stamp = key;
                }
                if (Directory.Exists(dir) && stamp != key)
                {
                    Directory.Delete(dir, true);
                    Log.Info($"terrain shaders: dropped {dir} ({(stamp == null ? "no stamp" : "compiled for other scene files")}: {stamp ?? "-"} vs {key})");
                }
                Directory.CreateDirectory(moduleDir);
                if (stamp != key) File.WriteAllText(stampPath, key);   // this load compiles the caches for these files
            }
            catch (Exception e)
            {
                Log.Info($"terrain shaders: cache check failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>
        /// terrain_shader_pack=1: a player's first start without the ~15 min terrain-shader compile. The release carries the
        /// compiled cache of its world (TerrainShaderPack\&lt;scene&gt;\D3D11: the engine's own .sacx files and shader_mapping.bin,
        /// raw DXBC, no paths or machine names) and pack_id.txt, the files it was compiled for (name, size, and SHA-256 for the
        /// small ones). When ProgramData has no cache for the scene, the pack is copied in before the engine looks, if every
        /// key file matches its line and the game's changeset is the one the pack was compiled under. Anything else leaves
        /// ProgramData as it was, and the engine compiles as it always has. Proven by hand 2026-11-12: a cache compiled under
        /// CalradiaWorldEngineAlpha, copied to CalradiaWorldEngineMiniHy, was taken whole (1,653 terrain look-ups, 0 compiles,
        /// the world up in ~2.5 min against ~18 cold, ground drawn right).
        /// The stamp is written from this machine's files after the copy: an unzip need not keep the write times the stamp
        /// keys on, so the pack carries sizes and hashes instead.
        /// Several game builds (11-14): TerrainShaderPack\&lt;scene&gt;\&lt;changeset&gt;\ is looked at first for this game's
        /// changeset (125270 = 1.5.6, 125802 = 1.5.7), then TerrainShaderPack\&lt;scene&gt;\ itself; the first that matches is used.
        /// </summary>
        private static bool SeedFromPack(string scene, string[] keyFiles, string dir)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // One pack per game build: TerrainShaderPack\<scene>\<changeset>\ (a release carries 1.5.6's 125270 and 1.5.7's
                // 125802 side by side and the game's own build picks), else the single pack at TerrainShaderPack\<scene>\.
                string game = null;
                try { game = TaleWorlds.Library.ApplicationVersion.FromParametersFile().ChangeSet.ToString(); } catch (Exception) { }
                var packs = new[] { ModulePaths.Own, WorldData.Root }.Select(r => Path.Combine(r, "TerrainShaderPack", scene))
                    .SelectMany(p => game != null ? new[] { Path.Combine(p, game), p } : new[] { p })
                    .Where(p => File.Exists(Path.Combine(p, "pack_id.txt")) && File.Exists(Path.Combine(p, "D3D11", "shader_mapping.bin")))
                    .ToList();
                if (packs.Count == 0) return false;   // no pack shipped for this world (or none for this build): nothing to say
                string pack = null, why = null;
                foreach (string p in packs)
                {
                    string w = PackMismatch(p, keyFiles);
                    if (w == null) { pack = p; break; }
                    if (why == null) why = $"{p}: {w}";
                }
                if (pack == null)
                {
                    string more = packs.Count > 1 ? "; " + packs.Count + " packs looked at" : "";
                    Log.Info($"terrain shaders: shipped pack not used ({why}{more}); the engine compiles this world's terrain shaders");
                    return false;
                }
                string tmp = dir + ".seeding";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                Directory.CreateDirectory(Path.Combine(tmp, "D3D11"));
                long bytes = 0;
                int n = 0;
                foreach (string f in Directory.GetFiles(Path.Combine(pack, "D3D11")))
                {
                    File.Copy(f, Path.Combine(tmp, "D3D11", Path.GetFileName(f)));
                    bytes += new FileInfo(f).Length;
                    n++;
                }
                if (Directory.Exists(dir)) Directory.Delete(dir, true);   // an empty or partial folder with no mapping
                Directory.Move(tmp, dir);
                Log.Info($"terrain shaders: seeded {dir} from the shipped pack {pack} -- {n} files, {bytes / 1048576.0:F1} MB, {clock.ElapsedMilliseconds} ms " +
                         "(terrain_shader_pack=1; the engine reads these instead of compiling)");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"terrain shaders: shipped pack not used: {e.GetType().Name}: {e.Message} ({clock.ElapsedMilliseconds} ms)");
                try { if (Directory.Exists(dir + ".seeding")) Directory.Delete(dir + ".seeding", true); } catch (Exception) { }
                return false;
            }
        }

        private static string GameChangeset()
        {
            try { int cs = TaleWorlds.Library.ApplicationVersion.FromParametersFile().ChangeSet; return cs > 0 ? cs.ToString() : null; }
            catch (Exception) { return null; }
        }

        /// <summary>Null when pack_id.txt matches this machine's key files and game changeset, else why not.
        /// Lines: "changeset N", then "file &lt;name&gt; &lt;size&gt; [&lt;sha256&gt;]" for each key file (tools/world/terrain_shader_pack.py).</summary>
        private static string PackMismatch(string pack, string[] keyFiles)
        {
            var want = new System.Collections.Generic.Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            string changeset = null;
            foreach (string line in File.ReadAllLines(Path.Combine(pack, "pack_id.txt")))
            {
                string[] w = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 2 && w[0] == "changeset") changeset = w[1];
                else if (w.Length >= 3 && w[0] == "file") want[w[1]] = w;
            }
            try
            {
                string have = TaleWorlds.Library.ApplicationVersion.FromParametersFile().ChangeSet.ToString();
                if (changeset != null && changeset != have) return $"compiled under game changeset {changeset}, this game is {have}";
            }
            catch (Exception e) { return $"game changeset unreadable: {e.GetType().Name}"; }
            if (want.Count != keyFiles.Length) return $"{want.Count} files listed, this world keys on {keyFiles.Length}";
            foreach (string p in keyFiles)
            {
                var fi = new FileInfo(p);
                if (!want.TryGetValue(fi.Name, out string[] w)) return $"{fi.Name} not listed";
                if (w[2] != fi.Length.ToString()) return $"{fi.Name} is {fi.Length} bytes, the pack's was {w[2]}";
                if (w.Length >= 4)
                {
                    string sum;
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                    using (var fs = File.OpenRead(p))
                        sum = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                    if (!string.Equals(sum, w[3], StringComparison.OrdinalIgnoreCase)) return $"{fi.Name}'s SHA-256 differs from the pack's";
                }
            }
            return null;
        }
    }
}
