using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// What stands where the stepped world's static pose sets come from (test word "staticmovers", with physxchurn; G3's
    /// big-battle lane, 2026-11-08). The tracer (run 20261108_205146) found ~6 static bodies moved exactly once a frame at
    /// fixed spots 200-500 m from villages across the map (castle_village_EW5_1/2, S5_1, S2_1, S3, K9...), up to 25 km from
    /// the fight, each frame triggering ABP's merge over all 1.1 M static boxes. This names them.
    /// <list type="bullet">
    /// <item>First call: every entity (roots and all their children) within 20 m (ground plane) of the given cells is noted
    /// with its global frame.</item>
    /// <item>Second call (some seconds later): those whose global frame changed, with their name, parent and root names,
    /// script components, body flag and whether they have a physics body. Read-only.</item>
    /// </list>
    /// </summary>
    internal static class StaticMovers
    {
        private static List<(GameEntity E, MatrixFrame F, int Cell)> _watch;
        private static List<(float X, float Y)> _cells;

        public static IEnumerable<string> Step(Scene scene, List<(float X, float Y)> cells)
        {
            var lines = new List<string>();
            try
            {
                if (_watch == null)
                {
                    _cells = cells.ToList();
                    _watch = new List<(GameEntity, MatrixFrame, int)>();
                    var roots = new List<GameEntity>();
                    scene.GetEntities(ref roots);
                    var stack = new Stack<GameEntity>();
                    var seen = new HashSet<UIntPtr>();
                    int walked = 0;
                    foreach (GameEntity r in roots) stack.Push(r);
                    while (stack.Count > 0)
                    {
                        GameEntity e = stack.Pop();
                        if (e == null || !seen.Add(e.Pointer)) continue;
                        walked++;
                        Vec3 p = e.GlobalPosition;
                        for (int c = 0; c < _cells.Count; c++)
                        {
                            float dx = p.x - _cells[c].X, dy = p.y - _cells[c].Y;
                            if (dx * dx + dy * dy < 20f * 20f) { _watch.Add((e, e.GetGlobalFrame(), c)); break; }
                        }
                        foreach (GameEntity ch in e.GetChildren()) stack.Push(ch);
                    }
                    lines.Add($"staticmovers: {walked} entities walked, {_watch.Count} within 20 m of {_cells.Count} cells: " +
                              string.Join("; ", _cells.Select(c => $"({c.X:F0},{c.Y:F0})")));
                    return lines;
                }
                var moved = new List<string>();
                foreach (var w in _watch)
                {
                    if (w.E == null || w.E.Scene == null) continue;   // removed meanwhile
                    MatrixFrame now = w.E.GetGlobalFrame();
                    if (Same(now, w.F)) continue;
                    GameEntity root = w.E;
                    while (root.Parent != null) root = root.Parent;
                    string scripts = string.Join("+", w.E.GetScriptComponents().Select(s => s?.GetType().Name ?? "?"));
                    string rootScripts = root == w.E ? "" : string.Join("+", root.GetScriptComponents().Select(s => s?.GetType().Name ?? "?"));
                    float turn = (float)(Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vec3.DotProduct(now.rotation.f, w.F.rotation.f)))) * 180.0 / Math.PI);
                    moved.Add($"cell ({_cells[w.Cell].X:F0},{_cells[w.Cell].Y:F0}): '{w.E.Name}' (parent '{w.E.Parent?.Name}', root '{root.Name}'" +
                              $"{(rootScripts.Length > 0 ? " [" + rootScripts + "]" : "")}) scripts [{scripts}], body flag {w.E.BodyFlag}, " +
                              $"physics body {w.E.HasPhysicsBody()}, moved {(now.origin - w.F.origin).Length:F2} m, turned {turn:F1} deg");
                }
                lines.Add($"staticmovers: {moved.Count} of {_watch.Count} watched entities moved since the snapshot" + (moved.Count > 40 ? " (first 40)" : ""));
                lines.AddRange(moved.Take(40).Select(x => "  " + x));
                _watch = null;
            }
            catch (Exception e) { lines.Add($"staticmovers: failed: {e.GetType().Name}: {e.Message}"); _watch = null; }
            return lines;
        }

        private static bool Same(MatrixFrame a, MatrixFrame b) =>
            (a.origin - b.origin).LengthSquared < 1e-8f && (a.rotation.f - b.rotation.f).LengthSquared < 1e-8f &&
            (a.rotation.s - b.rotation.s).LengthSquared < 1e-8f && (a.rotation.u - b.rotation.u).LengthSquared < 1e-8f;
    }
}
