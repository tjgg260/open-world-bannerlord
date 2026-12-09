using System;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// flora_edge_guard (D072, the grass square's edge seen at ~120-150 m): the arithmetic FloraStream re-centres by, apart from
    /// the engine so it can be tested. The engine builds a streamed grass record's cells within half its kind's view of the flora
    /// rect (the cell box test, flora_cell_overlap), so round the camera the grass reaches at least
    /// radius + view/2 - (the camera's Chebyshev offset from the square's centre). Grass kinds fade natively out to their view
    /// (fading_out). The square's edge is never seen while that reach stays past view + pad, that is while the offset stays
    /// under radius - view/2 - pad. Offline proof: cwe_s5/popin/grass_square_sim.py.
    /// </summary>
    public static class FloraEdgeRules
    {
        /// <summary>The re-centre step (and look-ahead, and the camera-offset trigger): at least 10 m, so a tiny square still works.</summary>
        public static float GuardStep(float radius, float view, float pad) => Math.Max(10f, radius - view * 0.5f - pad);

        /// <summary>The built grass ground's nearest edge from a camera (dx, dy) off the square's centre.</summary>
        public static float Reach(float radius, float view, float dx, float dy) => radius + view * 0.5f - Math.Max(Math.Abs(dx), Math.Abs(dy));

        /// <summary>The camera itself has gone farther from the centre than the guard step (on any side): re-centre now.</summary>
        public static bool Strayed(float dx, float dy, float guard) => Math.Max(Math.Abs(dx), Math.Abs(dy)) > guard;
    }
}
