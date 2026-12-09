using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// camp_waits_for_column (Logic/CampTurn; shared notes roadmap/CAMP_FIGHT_PLAN.md): the camp holds its turn while the player's men are behind. Its own
    /// triggers (the middle, the sentries, the alarm running out) go through <see cref="HoldTurn"/> from HideoutRaid.Begin; while it holds, the nearest of its men
    /// the nearest shout (no AI state is set), and he is told the gap every 15 s. When three in four of his men are with him (or not yet in the world: they come in at
    /// his side, out of his view) the raid begins with the camp's own cause. His own acts start it at once. Leaving the ring ends the hold.
    /// </summary>
    public sealed partial class HideoutPresence
    {
        private Camp _holdCamp;
        private string _holdWhy;
        private float _holdNext, _holdSayAt;
        private bool _holdReleasing;
        private readonly List<float> _holdMetres = new List<float>();

        /// <summary>Tests: holds begun, ended by the column (the camp turned), by his own act, by his leaving; the last line said; mission times of the
        /// last hold's start and of the column's arrival (-1 none).</summary>
        public static int HoldsBegun, HoldsTurned, HoldsStruck, HoldsLeft, HoldLines, HoldShouts;
        public static string LastHoldLine;
        public static float HoldBeganAt = -1f, ColumnArrivedAt = -1f;
        public Camp Holding => _holdCamp;

        /// <summary>From HideoutRaid.Begin: true if the camp holds its turn now (the raid is not begun).</summary>
        internal bool HoldTurn(Camp c, string why)
        {
            if (!BattleSettings.CampWaitsForColumn || _holdReleasing || c == null) return false;
            CampTurn.Cause cause = CampTurn.CauseOf(why);
            if (cause == CampTurn.Cause.Player)
            {
                if (_holdCamp == c) { HoldsStruck++; EndHold($"{why}: the fight starts now"); }
                return false;
            }
            if (_holdCamp == c) return true;   // (holding already: HoldTick decides; the middle asks every frame)
            Count(c, out int with, out int notShown, out int total, out int campMen);
            if (CampTurn.Decide(true, cause, with, notShown, total) == CampTurn.Verdict.Turn) return false;
            _holdCamp = c;
            _holdWhy = why;
            _holdNext = _t + 0.5f;
            _holdSayAt = _t + CampTurn.SayEvery;
            HoldsBegun++;
            HoldBeganAt = Mission.CurrentTime;
            ColumnArrivedAt = -1f;
            float gap = CampTurn.Gap(_holdMetres, notShown, total);
            Rouse(c, 3);
            Say(CampTurn.HoldLine(true, gap, total, campMen));
            Log.Info($"hideouts: {c.Spot.Id} holds its turn ({why}): {with} of your {total} men within {CampTurn.With:F0} m, {notShown} not shown, " +
                     $"gap {gap:F0} m, camp {campMen} men");
            return true;
        }

        /// <summary>Twice a second while a camp holds: the column's count; the turn once it is with him, the line and a shout every 15 s, the end if he left.</summary>
        private void HoldTick()
        {
            Camp c = _holdCamp;
            if (c == null || _t < _holdNext) return;
            _holdNext = _t + 0.5f;
            if (HideoutRaid.Running) { EndHold("the raid is on"); return; }
            if (_inside != c || !c.Wanted || Mission.MainAgent == null || !Mission.MainAgent.IsActive())
            {
                HoldsLeft++;
                EndHold(_inside != c ? "you left the camp" : !c.Wanted ? "the camp is empty" : "you are down");
                return;
            }
            Count(c, out int with, out int notShown, out int total, out int campMen);
            if (CampTurn.Decide(true, CampTurn.Cause.Camp, with, notShown, total) == CampTurn.Verdict.Turn)
            {
                HoldsTurned++;
                ColumnArrivedAt = Mission.CurrentTime;
                Say(CampTurn.ArrivedLine);
                string why = _holdWhy;
                EndHold($"your men are with you ({with} of {total} within {CampTurn.With:F0} m, {notShown} not shown)");
                _holdReleasing = true;
                try { HideoutRaid.Begin(c, why + " (your men with you)"); }
                finally { _holdReleasing = false; }
                return;
            }
            if (_t >= _holdSayAt)
            {
                _holdSayAt = _t + CampTurn.SayEvery;
                Rouse(c, 1);
                Say(CampTurn.HoldLine(false, CampTurn.Gap(_holdMetres, notShown, total), total, campMen));
            }
        }

        private void EndHold(string how)
        {
            Camp c = _holdCamp;
            _holdCamp = null;
            _holdWhy = null;
            if (c == null) return;
            Log.Info($"hideouts: {c.Spot.Id} ends its hold: {how}");
        }

        /// <summary>The player's fit men (not him): how many are in the world within CampTurn.With m of him, how many are not in the world; and the camp's men.
        /// Fills _holdMetres with the shown men's distances.</summary>
        private void Count(Camp c, out int with, out int notShown, out int total, out int campMen)
        {
            with = 0;
            _holdMetres.Clear();
            Agent me = Mission.MainAgent;
            Vec2 at = me?.Position.AsVec2 ?? c.Spot.Centre;
            int shown = 0;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp != null)
            {
                foreach (Agent a in pp.PlayerMen)
                {
                    float d = (a.Position.AsVec2 - at).Length;
                    shown++;
                    _holdMetres.Add(d);
                    if (d <= CampTurn.With) with++;
                }
            }
            total = Math.Max(0, MobileParty.MainParty.MemberRoster.TotalHealthyCount - (Hero.MainHero.IsWounded ? 0 : 1));
            notShown = Math.Max(0, total - shown);
            campMen = 0;
            foreach (MobileParty p in c.Spot.Settlement.Parties) if (p.IsBandit) campMen += p.MemberRoster.TotalHealthyCount;
        }

        /// <summary>The camp gets up: the nearest <paramref name="shouts"/> of its men shout (native's yell, as the market's and the town's criers do).
        /// (No AI state is touched: with SetAlarmState(Cautious) and SetLookAgent on the camp's men, both things_camp_hold_start loads, vc11 20261128_045216 and
        /// _050307, ended in a crash on the engine's worker threads about 5 s into the hold, the only path where they ran.)</summary>
        private void Rouse(Camp c, int shouts)
        {
            Agent me = Mission.MainAgent;
            if (me == null || shouts <= 0) return;
            Vec2 at = me.Position.AsVec2;
            int n = 0;
            foreach (var (a, _, _) in c.People.Where(x => x.Agent.IsActive()).OrderBy(x => (x.Agent.Position.AsVec2 - at).LengthSquared))
            {
                if (n++ >= shouts) break;
                try
                {
                    a.MakeVoice(SkinVoiceManager.VoiceType.Yell, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction);
                    HoldShouts++;
                }
                catch (Exception e) { Log.Info($"hideouts: a camp man's shout: {e.Message}"); }
            }
        }

        private static void Say(string line)
        {
            LastHoldLine = line;
            HoldLines++;
            Log.Info($"hideouts: hold line {HoldLines}: \"{line}\"");
            InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
        }
    }
}
