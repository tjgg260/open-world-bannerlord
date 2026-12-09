using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// battle_lod's rules, game-free (tests: BattleLodRulesTests). Why the budget: each forced LOD frees and rebuilds the
    /// agent's existing Agent_renderer record, the vector of mesh items a render worker may be walking in another view at that
    /// moment (the 10-25 crash, Native+0x59F640 = 0x5A0520 in the 11-14 DLL; tools/re/BATTLE_LOD_RE.md). Native does such
    /// rebuilds of a live agent a few at a time (wield, sheath, mount); the old BattleLod queued up to 800 in one update. So:
    /// at most <see cref="MaxSetsPerFrame"/> changes a frame, never on an agent without a skeleton.
    /// </summary>
    public static class BattleLodRules
    {
        public const byte Untouched = 0, Coarse = 1, Restored = 2;

        /// <summary>LOD changes per frame: 2 is about 120 a second at 60 fps, a 2000-man field coarse in ~15 s.</summary>
        public const int MaxSetsPerFrame = 2;

        /// <summary>Agents looked at per frame (cheap distance checks; the cursor wraps).</summary>
        public const int VisitsPerFrame = 200;

        public enum Change { None, ToCoarse, ToFull }

        /// <summary>What to do with one agent: coarse past far (in a big mission), back to full within near or once the mission is
        /// no longer big. Only agents made coarse here are ever set back.</summary>
        public static Change Decide(byte state, float dist2, float far2, float near2, bool big)
        {
            if (big && state != Coarse && dist2 > far2) return Change.ToCoarse;
            if (state == Coarse && (dist2 < near2 || !big)) return Change.ToFull;
            return Change.None;
        }

        /// <summary>near is kept at least 10 m inside far (hysteresis), and never under 20 m.</summary>
        public static float Near(float far, float near) => Math.Max(20f, Math.Min(far - 10f, near));

        /// <summary>Whether a change may be made now: under the frame's budget, and the agent can take it (alive, settled, with
        /// a skeleton: native's SetAgentLodZeroOrMax, 0x6EA470, reads entity+0x298 and +0x250 with no null check, which its own
        /// set_skeleton makes).</summary>
        public static bool MayChange(int setsThisFrame, bool settled, bool hasSkeleton) =>
            setsThisFrame < MaxSetsPerFrame && settled && hasSkeleton;
    }
}
