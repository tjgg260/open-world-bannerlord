using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine.Gameplay.Sieges.Breach;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:navwrite: can a navmesh prefab written while the game runs be imported (breach points' generated faces,
        /// Gameplay/Sieges/Breach/BreachNav)? The siege run 2026-10-17 imported runtime-written prefabs and found none of
        /// their faces. Three imports, faces counted by id:
        /// (A) a prefab written now under a new name;
        /// (B) a placeholder shipped with the module (cwe_breach_slot_15: one face), untouched;
        /// (C) a shipped placeholder (cwe_breach_slot_14) overwritten now with six faces: six means the file is read at
        ///     import (slots work), one means its content was read at start-up, none means the slot did not import.
        /// </summary>
        private IEnumerable<float> NavWrite()
        {
            Mission m = _world;
            var quads = new List<Vec3[]>();
            for (int i = 0; i < 6; i++)
            {
                float x = 10f + i * 2f;
                quads.Add(new[] { new Vec3(x, 10f, -500f), new Vec3(x + 1.5f, 10f, -500f), new Vec3(x + 1.5f, 11.5f, -500f), new Vec3(x, 11.5f, -500f) });
            }
            byte[] six = BreachNav.Write(new List<(IList<Vec3[]>, int)> { (quads, 2) });
            string dir = NavMeshWriter.PrefabDirectory;
            Record($"  prefab folder {dir} (module data {ModulePaths.Data}, own {ModulePaths.Own})");

            int Count(int id) => m.Scene.IsAnyFaceWithId(id) ? m.Scene.GetNavmeshFaceCountBetweenTwoIds(id, id) : 0;

            // (A) A new name.
            string newName = "cwe_breach_probe_new";
            File.WriteAllBytes(Path.Combine(dir, newName + ".bin"), six);
            int a0 = m.GetNextDynamicNavMeshIdStart();
            m.Scene.ImportNavigationMeshPrefab(newName, a0);
            int a = Count(a0 + 2);
            Record($"  (A) written now as {newName}, imported at {a0}: {a} faces with id {a0 + 2}");
            yield return 0.5f;

            // (B) A shipped placeholder, untouched.
            int b0 = m.GetNextDynamicNavMeshIdStart();
            m.Scene.ImportNavigationMeshPrefab("cwe_breach_slot_15", b0);
            int b = Count(b0 + 2);
            Record($"  (B) shipped cwe_breach_slot_15 imported at {b0}: {b} faces");
            yield return 0.5f;

            // (C) A shipped placeholder overwritten now.
            string slotFile = Path.Combine(dir, "cwe_breach_slot_14.bin");
            byte[] was = File.Exists(slotFile) ? File.ReadAllBytes(slotFile) : null;
            File.WriteAllBytes(slotFile, six);
            int c0 = m.GetNextDynamicNavMeshIdStart();
            m.Scene.ImportNavigationMeshPrefab("cwe_breach_slot_14", c0);
            int c = Count(c0 + 2);
            Record($"  (C) cwe_breach_slot_14 overwritten with 6 faces, imported at {c0}: {c} faces");
            if (was != null) File.WriteAllBytes(slotFile, was);
            try { File.Delete(Path.Combine(dir, newName + ".bin")); } catch (IOException) { }
            foreach (int id in new[] { a0 + 2, b0 + 2, c0 + 2 }) if (m.Scene.IsAnyFaceWithId(id)) m.Scene.SetAbilityOfFacesWithId(id, false);

            Check(b == 1, $"a shipped prefab imports ({b} faces of 1)");
            Record(a == 6 ? "  => a prefab written at runtime under a NEW name imports: runtime names work"
                 : c == 6 ? "  => only names known at start-up import, and their files are read at import: breach faces must use shipped slots"
                 : c == 1 ? "  => prefab contents are read at start-up: runtime faces cannot come from prefab files"
                 : "  => neither a new name nor an overwritten slot imported");
            Check(a == 6 || c == 6, $"runtime-written faces can be imported (new name {a}, overwritten slot {c})");
        }
    }
}
