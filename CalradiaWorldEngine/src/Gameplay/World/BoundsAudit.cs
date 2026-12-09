using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The occlusion flicker's root cause (flickocc 2026-10-26: our streamed pieces are culled for single frames while the
    /// camera turns; exempting them cures it but draws 3-5x the objects). The engine tests an entity's GLOBAL box, and a
    /// parent's box stands for its children in the hierarchy. Our pieces are copies read from scratch scenes, moved into
    /// the world and re-parented under group roots -- if a box was computed before the move or before its children came,
    /// the culling tests the wrong volume. This audits entity trees:
    /// - hierarchy: entities whose global box does not contain a child's global box (by more than <see cref="Slack"/> m);
    /// - stale: with refresh, entities whose global box moves by more than <see cref="Slack"/> m when recomputed
    ///   (GameEntity.RecomputeBoundingBox + UpdateGlobalBounds), i.e. boxes that were out of date -- refreshed as it goes;
    /// - flags: NoOcclusionCulling, DoesNotAffectParentsLocalBb, DontTickChildren counts.
    /// The same audit on native's own scene (the pair harness's native town half, "boundsaudit") is the comparison.
    /// battle_settings piece_bounds_refresh (1): each piece's tree recomputed once when it enters the world.
    /// </summary>
    public static class BoundsAudit
    {
        public const float Slack = 0.5f;

        public struct Result
        {
            public int Entities, WithBox, HierarchyBad, Stale, NoOcclusion, NotAffectingParent, DontTickChildren;
            public float WorstHierarchy, WorstStale;
            public string Example;
            public override string ToString() =>
                $"{Entities:N0} entities ({WithBox:N0} with a box): {HierarchyBad:N0} parents not containing a child (worst {WorstHierarchy:F1} m), " +
                $"{Stale:N0} stale boxes (worst {WorstStale:F1} m); flags: no-occlusion {NoOcclusion:N0}, not-affecting-parent {NotAffectingParent:N0}, " +
                $"dont-tick-children {DontTickChildren:N0}" + (Example != null ? $"; e.g. {Example}" : "");
        }

        /// <summary>Audits the trees under these roots; with refresh, recomputes every box bottom-up and counts the ones that moved.</summary>
        public static Result Audit(IEnumerable<GameEntity> roots, bool refresh, Vec3? near = null, float radius = 0f)
        {
            var r = new Result();
            foreach (GameEntity root in roots)
            {
                if (root == null) continue;
                if (near.HasValue && radius > 0f && (root.GlobalPosition - near.Value).Length > radius + Math.Max(50f, root.GetBoundingBoxRadius())) continue;
                Walk(root, refresh, ref r);
            }
            return r;
        }

        private static void Walk(GameEntity e, bool refresh, ref Result r)
        {
            r.Entities++;
            EntityFlags f = e.EntityFlags;
            if ((f & EntityFlags.NoOcclusionCulling) != 0) r.NoOcclusion++;
            if ((f & EntityFlags.DoesNotAffectParentsLocalBb) != 0) r.NotAffectingParent++;
            if ((f & EntityFlags.DontTickChildren) != 0) r.DontTickChildren++;
            var kids = new List<GameEntity>();
            foreach (GameEntity c in e.GetChildren()) kids.Add(c);
            foreach (GameEntity c in kids) Walk(c, refresh, ref r);   // children first: a parent's box takes theirs
            Vec3 mn = e.GlobalBoxMin, mx = e.GlobalBoxMax;
            bool box = mx.x >= mn.x && mx.y >= mn.y && mx.z >= mn.z && (mx - mn).LengthSquared < 1e10f;
            if (box) r.WithBox++;
            if (refresh)
            {
                e.RecomputeBoundingBox();
                e.UpdateGlobalBounds();
                Vec3 mn2 = e.GlobalBoxMin, mx2 = e.GlobalBoxMax;
                float d = Math.Max(Max3(mn2 - mn), Max3(mx2 - mx));
                if (box && d > Slack)
                {
                    r.Stale++;
                    if (d > r.WorstStale) { r.WorstStale = d; r.Example = $"{e.Name} box moved {d:F1} m on recompute"; }
                }
                mn = mn2; mx = mx2;
            }
            if (!box) return;
            foreach (GameEntity c in kids)
            {
                if ((c.EntityFlags & EntityFlags.DoesNotAffectParentsLocalBb) != 0) continue;
                Vec3 cmn = c.GlobalBoxMin, cmx = c.GlobalBoxMax;
                if (!(cmx.x >= cmn.x) || (cmx - cmn).LengthSquared > 1e10f) continue;
                float out_ = Math.Max(Max3(mn - cmn), Max3(cmx - mx));
                if (out_ > Slack)
                {
                    r.HierarchyBad++;
                    if (out_ > r.WorstHierarchy) { r.WorstHierarchy = out_; if (!refresh || r.Example == null) r.Example = $"{e.Name}'s box misses child {c.Name} by {out_:F1} m"; }
                }
            }
        }

        private static float Max3(Vec3 v) => Math.Max(v.x, Math.Max(v.y, v.z));

        /// <summary>A scene's top-level entities (native's own scene for the comparison).</summary>
        public static List<GameEntity> SceneRoots(Scene scene)
        {
            var all = new List<GameEntity>();
            scene.GetEntities(ref all);
            var roots = new List<GameEntity>();
            foreach (GameEntity e in all) if (e.Parent == null) roots.Add(e);
            return roots;
        }
    }
}
