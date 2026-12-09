using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The chopping block's rules (R-137, alive_woodchop): how many blows make a bundle, what a bundle yields, how much a village
    /// pays for in a day, when the arms are spent, and which spot by a village qualifies. Pure: no game types, so the xUnit project
    /// compiles it (tools/tests, WoodChopRulesTests). The game side is <see cref="WoodChop"/>.
    /// </summary>
    public static class WoodChopRules
    {
        /// <summary>Blows of the native lumberjack loop to a bundle of split wood (about 15-20 s of chopping).</summary>
        public const int BlowsPerBundle = 10;
        /// <summary>Bundles in one go before the arms are spent and the player must rest.</summary>
        public const int SessionCap = 6;
        /// <summary>Game hours a spent player rests before chopping again.</summary>
        public const double RestHours = 2.0;
        /// <summary>Bundles a village pays for in one day; past it "they have wood enough".</summary>
        public const int VillagePaysPerDay = 4;
        /// <summary>Camp: the wood carried from a village that paid its fill warms the next camp, +1 morale a bundle, at most this many.</summary>
        public const int CampMoraleMax = 3;
        /// <summary>Bundles the party carries for its camp fires at most (past it a bundle is left on the village's heap).</summary>
        public const int MaxCarried = 6;

        /// <summary>The point of the loop (0-1 of the clip) where the axe meets the wood. Run-tunable (alive_woodchop_hit_at).</summary>
        public const float HitAtDefault = 0.55f;

        // Distances (scene metres).
        public const float WalkOffMetres = 2.5f;   // standing this far from the point ends the chopping
        public const float OfferMetres = 25f;      // on foot this near, the player is told of the block once a day
        public const float ApproachMetres = 300f;  // a village this near gets its block placed (unseen)
        public const float KeepMetres = 450f;      // and it goes again past this (unseen)
        public const float SpotMinMetres = 22f, SpotMaxMetres = 49f;   // from the village's centre
        public const float MaxSlopeDegrees = 10f;
        public const float ClutterMetres = 0.3f;   // ground (with bodies) above the terrain by more than this: a house, a fence, a cart there
        public const int SpotAttempts = 16;

        // The native layout around sp_npc_villager_lumberjack (47 points in SandBoxCore scenes; read 11-29): the log he splits on is
        // 0.9-1.5 m ahead (median 1.05) at the point's own height; a wood heap 2.0 m ahead and 0.7-1.9 m to a side.
        public const float BlockAhead = 1.05f;
        public const float HeapAhead = 2.0f, HeapSide = 1.2f;

        /// <summary>alive_chop_hand_blows: a blow is each downswing of the player's axe hand, read off the skeleton. Native's
        /// anim_npc_villager_lumberjack is one long pass with many swings in it (vc13 run 20261130_223601, the clip under R-144's
        /// act_cwe_player_lumberjack: one pass of the hit point every 80 s), so "one blow a pass" (<see cref="BlowCrossed"/>) counted
        /// one blow where the player saw dozens. The hand's height in the body's own frame: down by <see cref="MinDropMetres"/> from
        /// its last high, then up by <see cref="ReboundMetres"/> from its low is the axe meeting the wood. A hand that never moves
        /// that much in <see cref="StillSeconds"/> (no skeleton, a clip without a swing) gives the go back to the clip's rule.</summary>
        public sealed class SwingTracker
        {
            public const float MinDropMetres = 0.30f, ReboundMetres = 0.05f, MinGapSeconds = 0.45f, StillSeconds = 4f;
            public enum From { Deciding, Hand, Clip }

            public From Source { get; private set; }
            /// <summary>How far the hand has moved up and down this go (m).</summary>
            public float Range => _has ? _max - _min : 0f;

            private bool _started, _has, _down;
            private float _start, _hi, _lo, _min, _max, _lastBlow;

            public SwingTracker() { Reset(); }

            public void Reset()
            {
                _started = _has = _down = false;
                Source = From.Deciding;
                _lastBlow = float.NegativeInfinity;
            }

            /// <summary>One tick's hand height (NaN: none read) at time t (s). True: a blow by the hand this tick.</summary>
            public bool Step(float z, float t)
            {
                if (!_started) { _started = true; _start = t; }
                bool valid = !float.IsNaN(z) && !float.IsInfinity(z);
                if (valid)
                {
                    if (!_has) { _has = true; _hi = _min = _max = z; _down = false; }
                    if (z < _min) _min = z;
                    if (z > _max) _max = z;
                    // (vc15 run 20261202_090545: native's 100 s lumberjack clip opens slowly, the hand 0.29 m in its first 4 s, so the go
                    // went to the clip's rule for good: 1 blow in 120 s. A hand that swings later still takes over, from Clip too.)
                    if (Source != From.Hand && _max - _min >= MinDropMetres) Source = From.Hand;
                }
                if (Source == From.Deciding && t - _start >= StillSeconds) Source = From.Clip;
                if (!valid) return false;
                bool blow = false;
                if (!_down)
                {
                    if (z > _hi) _hi = z;
                    else if (_hi - z >= MinDropMetres) { _down = true; _lo = z; }
                }
                else if (z < _lo) _lo = z;
                else if (z - _lo >= ReboundMetres)
                {
                    _down = false;
                    _hi = z;
                    if (t - _lastBlow >= MinGapSeconds) { _lastBlow = t; blow = true; }
                }
                return blow && Source == From.Hand;
            }
        }

        /// <summary>Whether the clip's progress passed the hit point between two ticks (the loop wraps from 1 to 0). A first
        /// reading (prev &lt; 0) never counts, so taking the point does not land a free blow.</summary>
        public static bool BlowCrossed(float prev, float now, float hitAt)
        {
            if (prev < 0f || now < 0f) return false;
            if (now >= prev) return prev < hitAt && now >= hitAt;
            return prev < hitAt || now >= hitAt;   // wrapped: past the end of one loop into the next
        }

        /// <summary>A village's pay for one bundle, in denars: 2 for a hamlet, up to 5 for a big village (native hearths run
        /// about 200-1,600).</summary>
        public static int Pay(float hearth)
        {
            if (float.IsNaN(hearth) || hearth < 0f) hearth = 0f;
            return Math.Max(2, Math.Min(5, 2 + (int)(hearth / 400f)));
        }

        /// <summary>The morale the carried wood gives when the next camp is made.</summary>
        public static int CampMorale(int carried) => Math.Max(0, Math.Min(CampMoraleMax, carried));

        /// <summary>Whether a candidate spot by a village takes a block: on the terrain (nothing built there), not steep, not wet,
        /// and in the ring round the centre.</summary>
        public static bool SpotQualifies(float slopeDegrees, float clutterMetres, bool water, float fromCentreMetres) =>
            GroundClear(slopeDegrees, clutterMetres, water) && InRing(fromCentreMetres);

        /// <summary>One footprint sample (the point, the log, the heap): bare terrain, level enough, dry.</summary>
        public static bool GroundClear(float slopeDegrees, float clutterMetres, bool water) =>
            !water && !float.IsNaN(slopeDegrees) && slopeDegrees <= MaxSlopeDegrees && clutterMetres <= ClutterMetres;

        public static bool InRing(float fromCentreMetres) => fromCentreMetres >= SpotMinMetres - 0.01f && fromCentreMetres <= SpotMaxMetres + 0.01f;

        /// <summary>The attempt'th candidate spot round a village, as (angle radians, radius metres): the same village always tries
        /// the same spots in the same order, so its block stands where it stood.</summary>
        public static (float Angle, float Radius) Candidate(string villageId, int attempt)
        {
            uint h = Hash(villageId ?? "");
            float a0 = (h % 3600u) / 3600f * 2f * (float)Math.PI;
            float a = a0 + attempt * 2.39996f;   // golden angle: the tries spread round the ring
            a %= 2f * (float)Math.PI;
            float r = SpotMinMetres + (attempt % 4) * ((SpotMaxMetres - SpotMinMetres) / 3f);
            return (a, r);
        }

        /// <summary>FNV-1a: stable across runs and machines (string.GetHashCode is not on every runtime).</summary>
        public static uint Hash(string s)
        {
            uint h = 2166136261u;
            foreach (char c in s) { h ^= c; h *= 16777619u; }
            return h;
        }

        /// <summary>The words for a bundle: the village's pay, or the wood kept for the camp, or left on the heap.</summary>
        public static string BundleWords(int pay, bool carried, int carriedNow)
        {
            if (pay > 0) return $"You stack a bundle of split wood. The village pays {pay} denars.";
            if (carried) return $"They have wood enough for today. You tie the bundle onto a pack horse for your own fires ({carriedNow} carried).";
            return "They have wood enough for today, and your packs are full of it. You leave the bundle on their heap.";
        }

        /// <summary>The words when a camp is made with carried wood.</summary>
        public static string CampWords(int bundles, int morale) =>
            morale > 0 ? $"The men build up the fire with the wood you split ({bundles} bundles). They are glad of it." : "";
    }

    /// <summary>
    /// Taking a native AnimationPoint as the player (the chopping block, the felling point). Native's point starts its loop only
    /// once the user stands within 0.2 m of its frame AND faces within about 8 degrees of it (AnimationPoint.IsTargetReached,
    /// IsRotationCorrectDuringUsage: dot &gt; 0.99), and it never turns the main agent itself: a player who took the point with
    /// his back to it (vc12 run 20261130_071909: a second go right after walking off the log) stood there for ever with no loop.
    /// So the player is turned to the point's facing as he takes it, held to it until the loop plays, and the point is taken
    /// once more if the loop still has not come.
    /// </summary>
    public static class WorkSpotRules
    {
        /// <summary>Native's facing test (AnimationPoint: dot of the facing and the point's direction above 0.99).</summary>
        public const float NativeFacingDot = 0.99f;
        /// <summary>How long the facing is held after taking the point while the loop has not started.</summary>
        public const float HoldFacingSeconds = 3f;
        /// <summary>Taken once more when, this long after taking it, the point is used but its loop does not play.</summary>
        public const float RetakeAfterSeconds = 1.5f;

        /// <summary>Whether native would start its loop for a user facing (fx, fy) at a point facing (px, py) (both 2D, any length).</summary>
        public static bool FacingOk(float fx, float fy, float px, float py)
        {
            double lf = Math.Sqrt(fx * fx + fy * fy), lp = Math.Sqrt(px * px + py * py);
            if (lf < 1e-6 || lp < 1e-6) return false;
            return (fx * px + fy * py) / (lf * lp) > NativeFacingDot;
        }

        /// <summary>Whether to set the player's facing to the point's this tick: from taking it until its loop plays, at most
        /// <see cref="HoldFacingSeconds"/> (after that the player turns as he likes; a loop that never came is reported).</summary>
        public static bool HoldFacing(bool looping, float sinceTaken) => !looping && sinceTaken >= 0f && sinceTaken < HoldFacingSeconds;

        /// <summary>Whether to take the point once more: still using it, its loop not playing, <see cref="RetakeAfterSeconds"/>
        /// since it was taken, and not retaken yet in this go.</summary>
        public static bool Retake(bool usingPoint, bool looping, float sinceTaken, bool retaken) =>
            usingPoint && !looping && !retaken && sinceTaken >= RetakeAfterSeconds;
    }

    /// <summary>One go at the block: blows and bundles, and whether the arms are spent.</summary>
    public sealed class ChopSession
    {
        public int Blows { get; private set; }
        public int Bundles { get; private set; }
        public bool Spent => Bundles >= WoodChopRules.SessionCap;

        /// <summary>One blow; true when it finishes a bundle.</summary>
        public bool Blow()
        {
            if (Spent) return false;
            Blows++;
            if (Blows % WoodChopRules.BlowsPerBundle != 0) return false;
            Bundles++;
            return true;
        }
    }

    /// <summary>What each village paid today, the wood carried for the camp, and when a spent player may chop again. Days are whole
    /// campaign days (floor of CampaignTime.ToDays); hours are campaign hours. Not saved: a day's caps start again after a load.</summary>
    public sealed class ChopLedger
    {
        private readonly Dictionary<string, (int Day, int N)> _paid = new Dictionary<string, (int, int)>();
        public int Carried { get; private set; }
        private double _restUntil = double.MinValue;

        public int PaidToday(string village, int day) => _paid.TryGetValue(village ?? "", out var p) && p.Day == day ? p.N : 0;

        /// <summary>A bundle for a village: the pay if it still pays today (and counts it), else 0.</summary>
        public int PayFor(string village, int day, float hearth)
        {
            int n = PaidToday(village, day);
            if (n >= WoodChopRules.VillagePaysPerDay) return 0;
            _paid[village ?? ""] = (day, n + 1);
            return WoodChopRules.Pay(hearth);
        }

        /// <summary>A bundle split at a village: its pay while the village still pays today; past that it is carried for the camp
        /// (while there is room), else left on the heap.</summary>
        public (int Pay, bool Carried) Bundle(string village, int day, float hearth)
        {
            int pay = PayFor(village, day, hearth);
            if (pay > 0) return (pay, false);
            if (Carried >= WoodChopRules.MaxCarried) return (0, false);
            Carried++;
            return (0, true);
        }

        /// <summary>A camp is made: the carried wood goes on its fires. Returns (bundles burnt, morale); nothing carried, (0, 0).</summary>
        public (int Bundles, int Morale) Burn()
        {
            int n = Carried;
            Carried = 0;
            return (n, WoodChopRules.CampMorale(n));
        }

        public bool Rested(double nowHours) => nowHours >= _restUntil;
        public double RestUntil => _restUntil;
        public void Spend(double nowHours) => _restUntil = nowHours + WoodChopRules.RestHours;
    }
}
