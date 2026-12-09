using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>The world inspector's referee (R-132 WP7, roadmap/WORLD_PREVIEW_PLAN.md 8.4): what the game itself loaded at a
    /// pair: tour stop, written beside the stop's screenshot for the offline compare (tools/world/inspector/referee.py). A test
    /// word only: argument "referee" on a pair: run (the world half). Nothing here runs in play.
    ///   &lt;stem&gt;_census.tsv: every entity within <see cref="CensusRadius"/> m of the eye with a meta mesh: name, parent, its meta
    ///     meshes, visible flag, global origin and rotation rows (s, f, u), box.
    ///   &lt;stem&gt;_rays.tsv: a <see cref="RaysW"/> x <see cref="RaysH"/> grid of rays from the eye over the camera's view
    ///     (compass yaw, pitch, vertical fov as the tour set them): origin, direction, the distance to the closest entity body
    ///     or terrain (Scene.RayCastForClosestEntityOrTerrain: physics bodies, not render meshes), -1 for none within
    ///     <see cref="RayFar"/> m, and the terrain height under the hit.</summary>
    internal static class Referee
    {
        public const float CensusRadius = 600f, RayFar = 3000f;
        public const int RaysW = 96, RaysH = 60;

        public static bool On => AutoTest.Arguments.Contains("referee");

        public static string Write(Mission mission, string dir, string stem, Vec3 eye, float yawDeg, float pitchDeg, float vfovDeg)
        {
            var inv = CultureInfo.InvariantCulture;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n = 0, nr = 0, hits = 0;
            try
            {
                var all = new List<GameEntity>();
                mission.Scene.GetEntities(ref all);
                var sb = new StringBuilder(1 << 20);
                sb.Append("# name\tparent\tmetas\tvisible\tx\ty\tz\tsx\tsy\tsz\tfx\tfy\tfz\tux\tuy\tuz\tlox\tloy\tloz\thix\thiy\thiz\n");
                foreach (GameEntity e in all)
                {
                    if (e == null || e.MultiMeshComponentCount == 0) continue;
                    MatrixFrame f = e.GetGlobalFrame();
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                    bool vis = e.IsVisibleIncludeParents();
                    float bx = Math.Max(Math.Max(lo.x - eye.x, eye.x - hi.x), 0f), by = Math.Max(Math.Max(lo.y - eye.y, eye.y - hi.y), 0f);
                    if (lo.x <= hi.x && lo.y <= hi.y && bx * bx + by * by > CensusRadius * CensusRadius) continue;   // (a valid box wholly out of reach)
                    // one row per meta mesh, at its own frame: the entity's, times the component's, times its first mesh's local
                    // frame (run 20261128_145257: flora at the right spot to 1 mm with the component frame's axes and scale 1, so
                    // the rotation and scale live on the meshes); the radius on that point, not the entity's (a flora cell's
                    // entity stands at the cell's centre)
                    bool any = false;
                    for (int i = 0; i < e.MultiMeshComponentCount; i++)
                    {
                        MetaMesh m = e.GetMetaMesh(i);
                        if (m == null) continue;
                        MatrixFrame g = f.TransformToParent(m.Frame);
                        int nm = m.MeshCount;
                        bool same = true;
                        if (nm > 0)
                        {
                            MatrixFrame l0 = m.GetMeshAtIndex(0).GetLocalFrame();
                            for (int j = 1; j < nm && same; j++)
                            {
                                MatrixFrame lj = m.GetMeshAtIndex(j).GetLocalFrame();
                                same = (lj.origin - l0.origin).Length < 0.01f && (lj.rotation.s - l0.rotation.s).Length < 0.01f
                                       && (lj.rotation.f - l0.rotation.f).Length < 0.01f && (lj.rotation.u - l0.rotation.u).Length < 0.01f;
                            }
                            g = g.TransformToParent(l0);
                        }
                        if ((g.origin.AsVec2 - eye.AsVec2).Length > CensusRadius) continue;
                        any = true;
                        Mat3 r = g.rotation;
                        sb.Append(e.Name).Append('\t').Append(e.Parent?.Name ?? "").Append('\t').Append(m.GetName()).Append('\t').Append(vis ? 1 : 0);
                        foreach (float v in new[] { g.origin.x, g.origin.y, g.origin.z, r.s.x, r.s.y, r.s.z, r.f.x, r.f.y, r.f.z, r.u.x, r.u.y, r.u.z,
                                                     lo.x, lo.y, lo.z, hi.x, hi.y, hi.z })
                            sb.Append('\t').Append(v.ToString("F4", inv));
                        sb.Append("\tmesh\tlocal\t").Append(nm).Append('\t').Append(same ? 1 : 0).Append('\n');
                    }
                    if (any) n++;
                }
                File.WriteAllText(System.IO.Path.Combine(dir, stem + "_census.tsv"), sb.ToString());
                // what the loader had streamed in at this stop (settlement and flora cell units), and where the player stands
                Vec3 player = Agent.Main != null ? Agent.Main.Position : eye;
                File.WriteAllText(System.IO.Path.Combine(dir, stem + "_stream.tsv"), NativeSettlementLoader.RefereeStreamState(player));

                // the rays: the tracer's eye_rays (tools/world/inspector/tracer.py): compass yaw (0 = +y), pitch up positive,
                // vertical fov, square pixels at RaysW:RaysH (16:10)
                double y = yawDeg * Math.PI / 180.0, p = pitchDeg * Math.PI / 180.0;
                var fwd = new Vec3((float)(Math.Sin(y) * Math.Cos(p)), (float)(Math.Cos(y) * Math.Cos(p)), (float)Math.Sin(p));
                var right = new Vec3((float)Math.Cos(y), (float)-Math.Sin(y), 0f);
                Vec3 up = Vec3.CrossProduct(right, fwd);
                float th = (float)Math.Tan(vfovDeg * Math.PI / 360.0), tw = th * RaysW / RaysH;
                var rb = new StringBuilder(RaysW * RaysH * 96);
                rb.Append("# i\tj\tox\toy\toz\tdx\tdy\tdz\tdist\tterrain_at_hit\n");
                for (int j = 0; j < RaysH; j++)
                    for (int i = 0; i < RaysW; i++)
                    {
                        float u = ((i + 0.5f) / RaysW * 2f - 1f) * tw, v = (1f - (j + 0.5f) / RaysH * 2f) * th;
                        Vec3 d = fwd + right * u + up * v;
                        d.Normalize();
                        float dist = -1f, tz = float.NaN;
                        if (mission.Scene.RayCastForClosestEntityOrTerrain(eye, eye + d * RayFar, out float dd, 0.01f, BodyFlags.None))
                        {
                            dist = dd;
                            Vec3 h = eye + d * dd;
                            tz = mission.Scene.GetTerrainHeight(h.AsVec2, true);
                            hits++;
                        }
                        rb.Append(i).Append('\t').Append(j);
                        foreach (float w in new[] { eye.x, eye.y, eye.z, d.x, d.y, d.z, dist, tz })
                            rb.Append('\t').Append(w.ToString("F4", inv));
                        rb.Append('\n');
                        nr++;
                    }
                File.WriteAllText(System.IO.Path.Combine(dir, stem + "_rays.tsv"), rb.ToString());
                return $"  referee {stem}: census {n:N0} entities within {CensusRadius:F0} m of {all.Count:N0}; rays {hits}/{nr} hit; {sw.ElapsedMilliseconds} ms";
            }
            catch (Exception ex)
            {
                return $"  referee {stem}: failed after {n} entities, {nr} rays: {ex.GetType().Name}: {ex.Message}";
            }
        }
    }
}
