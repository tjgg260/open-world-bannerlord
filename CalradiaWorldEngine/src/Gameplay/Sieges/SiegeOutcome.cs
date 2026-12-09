// Sieges round 3 (cloud draft 2026-10-15, compiled 2026-10-16; not yet run).
// Design: tools/design/SIEGES_ROUND3.md, "2. A decisive end".
using System;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// When an in-place assault is over, and who won it. Native siege missions end only by attrition (BattleEndLogic: a
    /// side with nobody left; a pull-back when enough of the defenders fled); with up to 2,000 men and the open world's
    /// stalls that never came (rounds 1-2: 900 s, no outcome). These rules add the decisive ends a player sees, judged
    /// once a second on a <see cref="Snapshot"/>, first match wins:
    /// <list type="number">
    /// <item>Native: a side with nobody on the field or to come.</item>
    /// <item>Native: the defenders' pull-back (BattleEndLogic.EnableEnemyDefenderPullBack with
    ///   SiegeLordsHallFightModel.DefenderTroopNumberForSuccessfulPullBack, the player's assault only): the defenders
    ///   are gone AND at least that many of them fled rather than fell -- then rule 1's victory is a pull-back.</item>
    /// <item>The walls taken: the attackers hold a foothold (on the wall walk or inside) of at least 12 men and a tenth of
    ///   their men on the field, twice the defenders near it, for siege_hold_seconds (30), while not outnumbered more
    ///   than 4:3 overall.</item>
    /// <item>The gate broken and the keep reached: at least 10 attackers at the lord's hall door, twice its defenders,
    ///   for 20 s.</item>
    /// <item>The defenders broken: three quarters of them fallen or fled and the rest outnumbered 4:1.</item>
    /// <item>The attackers broken: 60 % of them fallen or fled and no longer 3:2 up; or half the men they put on the
    ///   field fled.</item>
    /// <item>A stalled assault (no progress for siege_stall_seconds, 420) or the time limit (siege_time_limit, 1,500 s):
    ///   the attackers fall back, unless they hold a foothold then.</item>
    /// </list>
    /// "The walls taken" is <see cref="SiegeAssault.Result.DefendersPulledBack"/> in the player's assault (the survivors
    /// hold the keep: the lord's hall follows, as native), otherwise <see cref="SiegeAssault.Result.AttackersWon"/>.
    /// "The attackers fall back" is <see cref="SiegeAssault.Result.AttackersRepulsed"/>.
    /// </summary>
    public sealed class SiegeOutcome
    {
        /// <summary>What the rules look at, once a second.</summary>
        public struct Snapshot
        {
            public float T;
            public int AttStanding, DefStanding, AttReserve, DefReserve;
            public int AttInitial, DefInitial, AttFielded, DefFielded;
            public int AttFallen, DefFallen, AttRouted, DefRouted;
            /// <summary>Attackers on the wall walk or inside the walls, and defenders within 30 m of them.</summary>
            public int AttFoothold, DefNearFoothold;
            /// <summary>Men within 25 m of the lord's hall door (0 when the settlement has no hall interior).</summary>
            public int AttAtKeep, DefAtKeep;
            public bool GateBroken;
            /// <summary>When the assault last moved on (casualties, a ladder up, a tower or ram arrived, a gate, a foothold).</summary>
            public float LastProgress;
        }

        public bool PullBackEnabled { get; set; } = true;
        public int PullBackAt { get; set; } = 10;
        public float HoldSeconds { get; set; } = BattleSettings.SiegeHoldSeconds;
        public float KeepHoldSeconds { get; set; } = 20f;
        public float StallSeconds { get; set; } = BattleSettings.SiegeStallSeconds;
        public float TimeLimit { get; set; } = BattleSettings.SiegeTimeLimit;
        /// <summary>The non-native rules wait this long (men are still coming onto the field).</summary>
        public float MinSeconds { get; set; } = 60f;

        private float _footholdSince = -1f, _keepSince = -1f;

        /// <summary>Whether the attackers hold a foothold now (for the stall and time-limit rules, and the status line).</summary>
        public bool Foothold { get; private set; }

        public (SiegeAssault.Result Result, string Why) Judge(in Snapshot s)
        {
            if (s.AttFielded + s.DefFielded == 0) return (SiegeAssault.Result.Undecided, null);
            int att = s.AttStanding + s.AttReserve, def = s.DefStanding + s.DefReserve;
            // 1-2. Native (BattleEndLogic): a side with nobody left. When the defenders are gone and at least the pull-back
            // number of them fled (not fell), they hold the keep: the pull-back, not a victory.
            if (def == 0)
                return PullBackEnabled && s.DefRouted >= PullBackAt
                    ? (SiegeAssault.Result.DefendersPulledBack, $"no defenders left, {s.DefRouted} of them fled to the keep (pull-back at {PullBackAt})")
                    : (SiegeAssault.Result.AttackersWon, "no defenders left");
            if (att == 0) return (SiegeAssault.Result.DefendersWon, "no attackers left");
            if (s.T < MinSeconds) return (SiegeAssault.Result.Undecided, null);
            // 3. The walls taken.
            Foothold = s.AttFoothold >= Math.Max(12, (int)(0.1f * s.AttStanding)) && s.AttFoothold >= 2 * s.DefNearFoothold && att * 4 >= def * 3;
            _footholdSince = Foothold ? (_footholdSince < 0f ? s.T : _footholdSince) : -1f;
            if (_footholdSince >= 0f && s.T - _footholdSince >= HoldSeconds)
                return (WallsTaken, $"the walls taken: {s.AttFoothold} attackers held them against {s.DefNearFoothold} for {s.T - _footholdSince:F0} s");
            // 4. The gate broken and the keep reached.
            bool keep = s.GateBroken && s.AttAtKeep >= 10 && s.AttAtKeep >= 2 * s.DefAtKeep;
            _keepSince = keep ? (_keepSince < 0f ? s.T : _keepSince) : -1f;
            if (_keepSince >= 0f && s.T - _keepSince >= KeepHoldSeconds)
                return (WallsTaken, $"through the gate to the keep: {s.AttAtKeep} attackers at the lord's hall door against {s.DefAtKeep}");
            // 5. The defenders broken.
            if (s.DefInitial > 0 && s.DefFallen + s.DefRouted >= 0.75f * s.DefInitial && def * 4 <= att)
                return (WallsTaken, $"the defenders broken: {s.DefFallen} fallen, {s.DefRouted} fled of {s.DefInitial}; {def} left against {att}");
            // 6. The attackers broken.
            if (s.AttInitial > 0 && s.AttFallen + s.AttRouted >= 0.6f * s.AttInitial && att * 2 < def * 3)
                return (SiegeAssault.Result.AttackersRepulsed, $"the attackers broken: {s.AttFallen} fallen, {s.AttRouted} fled of {s.AttInitial}; {att} left against {def}");
            if (s.AttFielded >= 20 && s.AttRouted * 2 >= s.AttFielded)
                return (SiegeAssault.Result.AttackersRepulsed, $"the attackers rout: {s.AttRouted} of {s.AttFielded} fled the field");
            // 7. Stalled, or out of time.
            if (StallSeconds > 0f && !Foothold && s.T - s.LastProgress >= StallSeconds)
                return (SiegeAssault.Result.AttackersRepulsed, $"the assault stalled: no progress for {s.T - s.LastProgress:F0} s");
            if (TimeLimit > 0f && s.T >= TimeLimit)
                return Foothold ? (WallsTaken, $"time ({TimeLimit:F0} s) with the walls held") : (SiegeAssault.Result.AttackersRepulsed, $"time ({TimeLimit:F0} s), no foothold");
            return (SiegeAssault.Result.Undecided, null);
        }

        private SiegeAssault.Result WallsTaken => PullBackEnabled ? SiegeAssault.Result.DefendersPulledBack : SiegeAssault.Result.AttackersWon;
    }
}
