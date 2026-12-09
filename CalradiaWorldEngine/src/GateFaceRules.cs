using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Face ids of streamed gates (gate_no_face_scan, R-121 D039; no game types: GateFaceRulesTests). A CastleGate switches
    /// the navmesh faces of two ids; ours must switch none (the loader switches the real passage faces), so they carried an
    /// id no face has. Scene.SetAbilityOfFacesWithId walks every navmesh face of the world for any id it is given, found or
    /// not: 60-190 ms as a castle or town came in (run 20261122_214857: CastleGate's first tick, two gates a settlement).
    /// Native's "no id" for NavigationMeshIdToDisableOnOpen is -1, tested before the call; NavigationMeshId has no such test,
    /// so that one keeps <see cref="Unused"/> and the call is answered without the walk.
    /// </summary>
    internal static class GateFaceRules
    {
        public const int None = -1;
        /// <summary>No navmesh face carries it. World data holds it too (tools/world/bake_entities.py UNUSED_FACE_ID), so a
        /// piece's gate calls with it before the loader has touched it.</summary>
        public const int Unused = 999999;

        /// <summary>What a gate of ours carries as NavigationMeshIdToDisableOnOpen.</summary>
        public static int DisableOnOpen(bool on) => on ? None : Unused;

        /// <summary>Answer SetAbilityOfFacesWithId with 0 faces, what the walk would return, and skip it.</summary>
        public static bool SkipWalk(bool on, int faceId) => on && faceId == Unused;

        /// <summary>The loader's assert: neither of a gate's ids makes the engine walk the world for nothing.</summary>
        public static bool WalksForNothing(bool on, int navMeshId, int disableOnOpen) =>
            !SkipWalk(on, navMeshId) && navMeshId == Unused || disableOnOpen != None && !SkipWalk(on, disableOnOpen) && disableOnOpen == Unused ||
            disableOnOpen < None || navMeshId < 0;
    }

    /// <summary>Scene.SetAbilityOfFacesWithId calls that walked the navmesh, by the settlement whose gates came in last: the
    /// count that shows a new id with no faces (main thread; rare calls).</summary>
    internal sealed class FaceWalkTally
    {
        private sealed class Row
        {
            public int Walks, Empty, Skipped;
            public double Ms, Worst;
            public readonly SortedDictionary<int, int> EmptyIds = new SortedDictionary<int, int>();
        }

        private const int IdsNamed = 6;
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>();

        /// <summary>The settlement the next calls count for.</summary>
        public string Place = "no settlement yet";

        public int Walks { get; private set; }
        public int Empty { get; private set; }
        public int Skipped { get; private set; }

        private Row Of()
        {
            if (!_rows.TryGetValue(Place, out Row r)) _rows[Place] = r = new Row();
            return r;
        }

        public void Walked(int faceId, int faces, double ms)
        {
            Row r = Of();
            Walks++;
            r.Walks++;
            r.Ms += ms;
            if (ms > r.Worst) r.Worst = ms;
            if (faces > 0) return;
            Empty++;
            r.Empty++;
            r.EmptyIds.TryGetValue(faceId, out int n);
            r.EmptyIds[faceId] = n + 1;
        }

        public void SkippedWalk()
        {
            Skipped++;
            Of().Skipped++;
        }

        /// <summary>One line a settlement since the last call, then empty.</summary>
        public List<string> Take()
        {
            var lines = new List<string>();
            foreach (KeyValuePair<string, Row> kv in _rows)
            {
                Row r = kv.Value;
                string ids = string.Join(", ", r.EmptyIds.Take(IdsNamed).Select(e => $"{e.Key} x{e.Value}")) + (r.EmptyIds.Count > IdsNamed ? ", ..." : "");
                lines.Add($"{kv.Key}: {r.Walks} whole-navmesh face walks, {r.Ms:F0} ms, worst {r.Worst:F0} ms ({r.Empty} found no face{(r.Empty > 0 ? ": id " + ids : "")}); {r.Skipped} answered without a walk");
            }
            _rows.Clear();
            return lines;
        }

        public void Reset()
        {
            _rows.Clear();
            Walks = Empty = Skipped = 0;
            Place = "no settlement yet";
        }
    }
}
