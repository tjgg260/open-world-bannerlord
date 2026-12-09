using System;
using System.IO;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// A built world's own side files (terrain_palettes_&lt;world&gt;.txt, terrain_flora_masks_&lt;world&gt;.bin,
    /// terrain_flora_palette_&lt;world&gt;.bin) in a module holding several worlds. The loaders used to take the alphabetically
    /// first file of the module, so in a module with several worlds (CalradiaWorldEngineHybrid: hy0..hy7, cb0..cb3) every
    /// run drew the first world's palettes and flora masks onto whatever world it loaded (S5, 2026-11-09: cb2's ground
    /// with cb0's slots turned Sargot's grass into bare ploughed furrows).
    /// The world is world_scene.txt's, read as LivingWorld.ResolveScene reads it (the module copy's own first, then the
    /// world root's; a name counts only if its SceneObj folder exists), but here, uncached and without the War Sails query:
    /// the loaders run at OnSubModuleLoad, before LivingWorld.Scene may be resolved.
    /// In a module with one world's files the pick is the file the old rule took.
    /// </summary>
    internal static class WorldFiles
    {
        /// <summary>world_scene.txt's world, or null when there is none (the living world then opens its default).</summary>
        public static string NamedWorld()
        {
            try
            {
                string obj = Path.Combine(WorldData.Root, "SceneObj");
                foreach (string dir in new[] { ModulePaths.Own, WorldData.Root })
                {
                    string over = Path.Combine(dir, "world_scene.txt");
                    if (!File.Exists(over)) continue;
                    string name = File.ReadAllText(over).Trim();
                    if (name.Length > 0 && Directory.Exists(Path.Combine(obj, name))) return name;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>The module's <paramref name="prefix"/>*<paramref name="ext"/> file for the loaded world, or null when the
        /// module has none: a test file named <paramref name="prefix"/><paramref name="ext"/> first (as before: it sorted
        /// first), then the file named for world_scene.txt's world, else the first of them in ordinal order (the old rule).
        /// <paramref name="why"/> says which and why, for the loader's log line.</summary>
        public static string Pick(string prefix, string ext, out string why)
        {
            string[] all = Directory.GetFiles(ModulePaths.Own, prefix + "*" + ext).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            why = null;
            if (all.Length == 0) return null;
            string test = Path.Combine(ModulePaths.Own, prefix + ext);
            if (File.Exists(test))
            {
                why = $"the test file {prefix}{ext}" + (all.Length > 1 ? $", before {all.Length - 1} world file(s)" : "");
                return test;
            }
            string world = NamedWorld();
            if (world != null)
            {
                string own = Path.Combine(ModulePaths.Own, $"{prefix}_{world}{ext}");
                if (File.Exists(own))
                {
                    why = $"named for the loaded world {world} (world_scene.txt), of {all.Length} in the module";
                    return own;
                }
            }
            why = (world == null ? "no world in world_scene.txt" : $"none named for the loaded world {world}") +
                  (all.Length > 1 ? $": the first of {all.Length} (ordinal), likely another world's" : ": the only one");
            return all[0];
        }
    }
}
