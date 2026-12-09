using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>What the world's load gate sees on one check (WorldLoadGate fills it from the loader, the far shells and the grass).</summary>
    public struct LoadHoldState
    {
        /// <summary>Seconds since the gate's first check (the moment the loading screen would otherwise have gone).</summary>
        public double HeldSeconds;
        public double CapSeconds;
        /// <summary>The player's agent is in the world (the streamers measure from it).</summary>
        public bool PlayerIn;
        /// <summary>The settlement loader has read its units.</summary>
        public bool LoaderUp;
        /// <summary>Streamed units (settlements, tiles, flora cells) within <see cref="LoadHoldRules.Radius"/> and their own load radius; of them, not yet wholly in.</summary>
        public int UnitsWithin, UnitsLeft;
        public string FirstLeft;
        /// <summary>The far shells have nothing left they want to load (none, off, or every wanted one in).</summary>
        public bool ShellsSettled;
        public string ShellsWaiting;
        /// <summary>The world streams its grass (FloraStream on); and its first square round the camera is built.</summary>
        public bool GrassWanted, GrassBuilt;
        /// <summary>The ring round the start whose units must be in (m; 0: <see cref="LoadHoldRules.Radius"/>). load_hold_units_m (D160).</summary>
        public float Ring;
    }

    /// <summary>
    /// battle_settings load_hold (0; the audit of 2026-11-27, popin 2 and gap4_first_launch 3, sev 1): the loading screen stays up until the world round the
    /// start is in. Today only the own-sky gate holds it, for the sky's shaders; it lifts with Sargot (248 m off) half built, the grass round the player not yet
    /// built and the far towns still their map models: in 18 vc9-vc11 loads Sargot was whole 2.7-10.5 s and the first grass 4.6-12.0 s after the screen went, the
    /// far shells over the next 40-110 s. The work itself is small: the units within 1 km 0.8-2.5 s of piece loading, the shells 74-196 chunks at 6-8 ms, the grass
    /// ~100 ms. It is spread thin because under the loading screen the frames are long (the sky's compiles), so the frame governor's headroom is its 1 ms floor.
    /// So while the gate holds, the streamers get <c>load_hold_budget_ms</c> a frame (nobody sees those frames), and the screen goes when every unit within
    /// <see cref="Radius"/> is in, the far shells have settled and the grass round the camera is built -- or at the cap, whatever is missing (it is logged).
    /// No game types (LoadHoldRulesTests).
    /// </summary>
    public static class LoadHoldRules
    {
        /// <summary>The ring round the start that must be whole before the screen goes (the audit: "every settlement within about 1 km").</summary>
        public const float Radius = 1000f;
        /// <summary>The grass square counts as round the camera when its centre is this close (it is placed on the camera standing still).</summary>
        public const float GrassNear = 75f;

        /// <summary>load_hold_units_m (0, D160, S2 12-02): the ring whose units the screen waits for. 0 (or unreadable): <see cref="Radius"/>; else kept to
        /// <see cref="Radius"/>-4000 m. vc15's R1 (20261202_093640) read 1,081 pieces of the units 1-2.5 km out in its first minute of riding, after a
        /// 1 km hold: windows 1-2 p95 41.6 / 35.4 ms. Held to their own stream-in radius, they load under the screen instead.</summary>
        public static float RingFor(float setting) => float.IsNaN(setting) || float.IsInfinity(setting) || setting <= 0f ? Radius : Math.Max(Radius, Math.Min(4000f, setting));

        /// <summary>The ring a check used (its <see cref="LoadHoldState.Ring"/>, else <see cref="Radius"/>).</summary>
        public static float RingOf(in LoadHoldState s) => s.Ring > 0f ? s.Ring : Radius;

        /// <summary>load_hold_cap_s, kept to 5-60 s (20 when unreadable): a stuck streamer never holds a load for long.</summary>
        public static double Cap(double seconds) => double.IsNaN(seconds) || double.IsInfinity(seconds) ? 20.0 : Math.Max(5.0, Math.Min(60.0, seconds));

        /// <summary>load_hold_budget_ms, kept to 0-200 ms (0: the streamers keep their normal budget while the screen is held).</summary>
        public static double Budget(double ms) => double.IsNaN(ms) || ms <= 0 ? 0.0 : Math.Min(200.0, ms);

        public static bool AllIn(in LoadHoldState s) =>
            s.PlayerIn && s.LoaderUp && s.UnitsLeft == 0 && s.ShellsSettled && (!s.GrassWanted || s.GrassBuilt);

        /// <summary>True when the screen may go: everything is in (<paramref name="why"/> says what was waited for), or the cap is reached (it says what was missing).</summary>
        public static bool Ready(in LoadHoldState s, out string why)
        {
            if (AllIn(s))
            {
                why = string.Format(CultureInfo.InvariantCulture, "all in: {0} units within {1:F0} m, the far shells settled, {2}",
                                    s.UnitsWithin, RingOf(s), s.GrassWanted ? "the grass round the camera built" : "no streamed grass in this world");
                return true;
            }
            if (s.HeldSeconds >= s.CapSeconds)
            {
                why = string.Format(CultureInfo.InvariantCulture, "timed out at {0:F0} s, still waiting for {1}", s.CapSeconds, Waiting(s));
                return true;
            }
            why = null;
            return false;
        }

        /// <summary>What is not in yet, for the log and the test word ("nothing" when all is).</summary>
        public static string Waiting(in LoadHoldState s)
        {
            var parts = new List<string>();
            if (!s.PlayerIn) parts.Add("the player");
            if (!s.LoaderUp) parts.Add("the settlement loader");
            else if (s.UnitsLeft > 0) parts.Add(string.Format(CultureInfo.InvariantCulture, "{0} of {1} units within {2:F0} m (first {3})", s.UnitsLeft, s.UnitsWithin, RingOf(s), s.FirstLeft ?? "?"));
            if (!s.ShellsSettled) parts.Add("the far shells" + (string.IsNullOrEmpty(s.ShellsWaiting) ? "" : $" ({s.ShellsWaiting})"));
            if (s.GrassWanted && !s.GrassBuilt) parts.Add("the grass round the camera");
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
        }

        /// <summary>The frame governor's grant to one slice. Normally its cap, what it asked for and what is left of the headroom (the governor's own rule,
        /// unchanged). While the screen is held (<paramref name="boostMs"/> &gt; 0) every slice that asked for anything may take up to the boost on its own,
        /// whatever the slices before it took: shared in the fixed order, the settlement pieces would take it all and the grass (second) would wait for the
        /// whole 2.5 km stream.</summary>
        public static double Grant(double boostMs, double cap, double want, double left)
        {
            double g = boostMs > 0 && want > 0 ? Math.Max(cap, boostMs) : Math.Min(Math.Min(cap, want), left);
            return Math.Max(0.0, g);
        }

        /// <summary>The frame's headroom for streaming: the boost while the screen is held, else the governor's own.</summary>
        public static double Headroom(double boostMs, double normal) => boostMs > 0 ? Math.Max(boostMs, normal) : normal;
    }
}
