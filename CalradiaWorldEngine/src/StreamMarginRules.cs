using System;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// stream_margin_standin_m (light-4, R-121, 2026-11-24): when a whole settlement held only by the removal margin swaps its
    /// pieces for its far stand-in. The loader loads a settlement at StreamIn (2,500 m) and removes it at StreamOut (3,200 m),
    /// so a rider moving away carries it at full detail through 700 m: run 20261124_124122 carried town_B5's 246 pieces for
    /// 4.5 min, ~15k more render objects a frame. The swap is visibility only, with a hysteresis: hidden beyond the load radius
    /// plus the margin, shown again only back within the load radius (where an approaching player sees the same swap today,
    /// as the pieces load in).
    /// </summary>
    internal static class StreamMarginRules
    {
        /// <summary>Whether the settlement's pieces should be hidden behind its stand-in now. hidden: they are now; d: the
        /// player's distance from its centre; inM: its load radius; marginM: the switch (0 = off). eligible: every piece is in,
        /// it has a stand-in, it is not a battle tile or flora cell, and it is not being removed.</summary>
        public static bool Hidden(bool hidden, bool eligible, float d, float inM, float marginM, bool inView = false)
        {
            if (marginM <= 0f || !eligible) return false;
            if (hidden) return d >= inM;
            // Never swapped in view (run 20261124_180016, marginlook:town_B5 at 2.6 km, zoomed: the pieces' keep and banners
            // went, the far shell's two towers came -- a pop): it waits until the camera looks away.
            return d > inM + marginM && !inView;
        }

        /// <summary>The camera's horizontal half-angle beyond which a settlement counts as out of view: wider than the view's
        /// own half-width (~50 degrees at 16:10) so a turning camera does not catch the swap at its edge.</summary>
        public const float OffViewDeg = 70f;

        /// <summary>Whether a settlement in direction (tx, ty) from the camera is within OffViewDeg of the camera's horizontal
        /// forward (fx, fy). A camera looking straight up or down (no horizontal forward) sees everything.</summary>
        public static bool InView(float fx, float fy, float tx, float ty)
        {
            double fl = Math.Sqrt(fx * fx + fy * fy), tl = Math.Sqrt(tx * tx + ty * ty);
            if (fl < 1e-4 || tl < 1e-4) return true;
            double cos = (fx * tx + fy * ty) / (fl * tl);
            return cos > Math.Cos(OffViewDeg * Math.PI / 180.0);
        }

        /// <summary>marginlook: where the camera stands -- 10 m inside the swap distance (the pieces still shown there; the
        /// player then steps 40 m out to cross it).</summary>
        public static float EyeDistance(float inM, float marginM) => inM + marginM - 10f;

        /// <summary>marginlook: the bearing whose eye stands highest over the settlement's ground (the clearest view over
        /// woods); the first of equals.</summary>
        public static int BestBearing(float[] lift)
        {
            int best = 0;
            for (int i = 1; i < lift.Length; i++) if (lift[i] > lift[best]) best = i;
            return best;
        }

        /// <summary>marginlook (D066): the highest bearing among those whose eye stands on the built terrain; -1 if none.
        /// Run 20261125_003143 put the eye 320 m past rm89vc6's north edge (the highest of all 24 bearings), so the shots
        /// looked back in over the sea with no ground under the camera.</summary>
        public static int BestBearing(float[] lift, bool[] inside)
        {
            int best = -1;
            for (int i = 0; i < lift.Length; i++) if (inside[i] && (best < 0 || lift[i] > lift[best])) best = i;
            return best;
        }

        /// <summary>A point at least edgeM inside the terrain grid (0,0)-(extentX,extentY).</summary>
        public static bool OnTerrain(float x, float y, float extentX, float extentY, float edgeM) =>
            x >= edgeM && y >= edgeM && x <= extentX - edgeM && y <= extentY - edgeM;

        /// <summary>The camera is at least clearM above the ground under it.</summary>
        public static bool AboveGround(float cameraZ, float groundZ, float clearM) => cameraZ - groundZ >= clearM;
    }
}
