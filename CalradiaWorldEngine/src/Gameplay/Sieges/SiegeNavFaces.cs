using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Face reads for the ladder gate (LadderFaceGate), all that remains of the round-3 island-patch draft
    /// (Gameplay/Sieges/NavIslandPatch: hooks F and G, a detour at 0x410A10's entry, never installed). The layer-load,
    /// engine and moving-tower re-floods it was for are taken in place by the performance lane's
    /// CalradiaWorldEngine.NavIslandPatch (nav_island_patch=1: the attachment update 0x410A10, which the moving tower runs
    /// too, and SetAbilityOfFacesWithId 0x402040, byte-checked writes in place, scoped to a siege), measured in run
    /// 20261020_224653: worst toggle 293 ms (was 0.9-40 s), the layer's navmesh step 1.05 s (was 11.4 s).
    /// </summary>
    internal static unsafe class SiegeNavFaces
    {
        private const int NavInScene = 0x2DA0, Faces = 0x478, FaceFlags = 0x139;   // flags: 1 enabled, 2 blocker

        /// <summary>Whether the face at this index is switched on (flag bit 1), read straight from the navmesh; null when
        /// the layout is not the one NavmeshImportPatch checked (patch inactive) or the index is out of range.</summary>
        public static bool? FaceEnabled(Scene scene, int faceIndex)
        {
            if (!NavmeshImportPatch.Active || scene == null || faceIndex < 0) return null;
            byte* n = (byte*)((long)scene.Pointer.ToUInt64() + NavInScene);
            long* fb = *(long**)(n + Faces);
            long count = (*(long*)(n + Faces + 8) - (long)fb) / 8;
            if (faceIndex >= count) return null;
            return (*((byte*)fb[faceIndex] + FaceFlags) & 1) != 0;
        }

        /// <summary>The live island patch's state, for the siege reports.</summary>
        public static string Status => $"island patch (nav_island_patch) {(CalradiaWorldEngine.NavIslandPatch.On ? "on" : "off")}, world island {CalradiaWorldEngine.NavIslandPatch.W}";
    }
}
