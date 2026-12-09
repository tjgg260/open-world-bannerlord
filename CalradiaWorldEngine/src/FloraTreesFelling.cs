using System;
using System.Collections.Generic;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>A cell tree standing in the world (R-137 tree_felling): what the fell needs to find it, hide it and copy its look.</summary>
    public struct CellTree
    {
        public string Cell, Kind;
        public int EngineKind, Variation;
        public MatrixFrame Frame;   // the record's frame (rotation with its scale)
        public Vec3 Base => Frame.origin;
    }

    /// <summary>
    /// R-137 tree_felling: one cell tree found and taken out of its flora manager (TREE_FELLING_STUDY.md part 1). The same operation
    /// a cell's stream-out does, for one record: its 40 bytes dropped from <c>_treeItems</c>, the manager marked dirty, and the next
    /// FloraTreesTick's TreeRewrite (fenced from the render gather) re-chunks it. Kept felled by <see cref="Felled"/>, which ReadTrees
    /// (on the worker) and the adds loop both filter by. Cell trees only: the scene's painter trees are not ours to touch.
    /// (A root-namespace file: Gameplay types are named in full.)
    /// </summary>
    public partial class NativeSettlementLoader
    {
        /// <summary>The felled trees: swapped whole by the game side (Gameplay.Alive.Felling), never edited.</summary>
        internal static volatile Gameplay.Alive.FelledSet Felled = Gameplay.Alive.FelledSet.Empty;

        private readonly Dictionary<int, string> _treeKindName = new Dictionary<int, string>();
        private long _treeFelledSkipped, _treeFelledLive;

        /// <summary>Cell trees standing now: how many records are in (tests and the lane count).</summary>
        internal int CellTreesIn
        {
            get
            {
                int n = 0;
                foreach (FloraCellRow row in _treeRows) if (row.TreeEntries != null) n += row.TreeEntries.Count;
                return n;
            }
        }

        internal string FellingReport() => $"{_treeFelledLive} felled live, {_treeFelledSkipped} left out as cells came in, {Felled.Count} in the felled set";

        /// <summary>The nearest cell tree whose trunk base is within reach of p (2D), or false. With look (a unit 2D direction,
        /// or Vec2.Invalid for any), only one the player faces within facingCos. Main thread; walks the cells in, nothing made
        /// unless one is found.</summary>
        internal bool NearestCellTree(Vec2 p, Vec2 look, float reach, float facingCos, out CellTree tree)
        {
            tree = default;
            float best = reach * reach;
            bool found = false;
            foreach (FloraCellRow row in _treeRows)
            {
                if (row.TreeRecs == null || (row.Centre - p).Length > 400f) continue;   // (cells are 128 or 256 m: the near ones only)
                var recs = row.TreeRecs;
                for (int i = 0; i < recs.Count; i++)
                {
                    Vec3 o = recs[i].Frame.origin;
                    float dx = o.x - p.x, dy = o.y - p.y, d2 = dx * dx + dy * dy;
                    if (d2 >= best) continue;
                    if (look.IsValid && d2 > 0.01f)
                    {
                        float d = (float)Math.Sqrt(d2);
                        if ((dx * look.x + dy * look.y) / d < facingCos) continue;
                    }
                    best = d2;
                    found = true;
                    tree = new CellTree { Cell = row.Id, EngineKind = recs[i].Kind, Variation = recs[i].Var, Frame = recs[i].Frame,
                                          Kind = _treeKindName.TryGetValue(recs[i].Kind, out string kn) ? kn : "" };
                }
            }
            return found;
        }

        // ---- for the test word (play:fell_tree) and the lane count; not per frame ----

        /// <summary>Whether a cell's trees are in now.</summary>
        internal bool CellIn(string cell)
        {
            foreach (FloraCellRow row in _treeRows) if (row.Id == cell && row.TreeEntries != null) return true;
            return false;
        }

        /// <summary>The cells whose trees are in now, added to into (the stumps' 2 s step: one walk, no allocation).</summary>
        internal void CellsIn(HashSet<string> into)
        {
            foreach (FloraCellRow row in _treeRows) if (row.TreeEntries != null) into.Add(row.Id);
        }

        /// <summary>Whether this tree stands in its cell now (by its key's position, 5 cm).</summary>
        internal bool Standing(string cell, string kind, float x, float y)
        {
            foreach (FloraCellRow row in _treeRows)
            {
                if (row.Id != cell || row.TreeRecs == null) continue;
                foreach (var r in row.TreeRecs)
                    if (Math.Abs(r.Frame.origin.x - x) < 0.05f && Math.Abs(r.Frame.origin.y - y) < 0.05f && _treeKindName.TryGetValue(r.Kind, out string kn) && kn == kind) return true;
            }
            return false;
        }

        /// <summary>Cell trees standing within r of p, and the nearest of all those in (any distance; false when none is in).</summary>
        internal int CellTreesWithin(Vec2 p, float r, out CellTree nearest)
        {
            nearest = default;
            int n = 0;
            float best = float.MaxValue;
            foreach (FloraCellRow row in _treeRows)
            {
                if (row.TreeRecs == null) continue;
                foreach (var rec in row.TreeRecs)
                {
                    float d = (rec.Frame.origin.AsVec2 - p).Length;
                    if (d <= r) n++;
                    if (d < best)
                    {
                        best = d;
                        nearest = new CellTree { Cell = row.Id, EngineKind = rec.Kind, Variation = rec.Var, Frame = rec.Frame, Kind = _treeKindName.TryGetValue(rec.Kind, out string kn) ? kn : "" };
                    }
                }
            }
            return n;
        }

        /// <summary>Takes one standing cell tree out now (its record dropped, its manager rewritten on the next flora tick). False:
        /// not in (its cell streamed out, or already felled).</summary>
        internal bool FellCellTree(CellTree t)
        {
            foreach (FloraCellRow row in _treeRows)
            {
                if (row.Id != t.Cell || row.TreeRecs == null || row.TreeEntries == null) continue;
                for (int i = 0; i < row.TreeRecs.Count; i++)
                {
                    var rec = row.TreeRecs[i];
                    if (rec.Kind != t.EngineKind || Math.Abs(rec.Frame.origin.x - t.Frame.origin.x) > 0.01f || Math.Abs(rec.Frame.origin.y - t.Frame.origin.y) > 0.01f) continue;
                    (IntPtr m, ulong xy, uint z) = row.TreeEntries[i];
                    if (_treeItems.TryGetValue(m, out var rows) && rows.TryGetValue(row, out List<byte[]> items))
                    {
                        for (int j = 0; j < items.Count; j++)
                        {
                            if (BitConverter.ToUInt64(items[j], 0) != xy || BitConverter.ToUInt32(items[j], 8) != z) continue;
                            items.RemoveAt(j);
                            break;
                        }
                        _treeDirty.Add(m);
                    }
                    row.TreeRecs.RemoveAt(i);
                    row.TreeEntries.RemoveAt(i);
                    TreeBodyFelled(row, rec.Frame.origin.x, rec.Frame.origin.y);
                    _treeFelledLive++;
                    return true;
                }
            }
            return false;
        }
    }
}
