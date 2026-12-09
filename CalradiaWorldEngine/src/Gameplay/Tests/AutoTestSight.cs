using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Sight;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:sight (R-92, tools/design/LINE_OF_SIGHT.md 7; an omnibus word: about 3 minutes, from and back to Sargot's gate). The
        /// word pins line_of_sight and line_of_sight_crest on for itself (sight_off pins them off: must fail). The sight map must be in
        /// the module (sight_&lt;scene&gt;.bin, tools/world/sight_raster.py). Run 20261115_092233 showed why it was reworked: the day
        /// range at this world's scale is about 600 m times the party's size factor, so the ten parties within 1.5 km were all out of
        /// RANGE (not behind ground), none came closer in 180 s, and the player had no riders, so nothing was compared and no scout
        /// went out. Now:
        /// 1. a table: for every party within 1.5 km, its distance, the range the rules give the player, whether the map's line is
        ///    clear, and whether the book marks it. Check: nothing is marked that the rules hide (past its range or behind ground);
        /// 2. the player walks (teleport steps of 3 m every half second, as the trail word follows prints) toward the nearest party
        ///    out of range and watches the book: it must not mark it while it is out of range, and must mark it once it is in range
        ///    with a clear line; or, if its line is blocked, that is the hidden case and it stays unmarked;
        /// 3. six riders join (a player could recruit them) and the scouts go out for 45 s: how many were sent, and how many
        ///    sightings were first a scout's (reported, not required: it depends on a party lying ahead).
        /// Then the cost check (0.05 ms a frame) and the light.
        /// </summary>
        private IEnumerable<float> SightWord(bool off)
        {
            Pin("line_of_sight", off ? "0" : "1");
            Pin("line_of_sight_crest", off ? "0" : "1");
            GoHome();   // (an omnibus word starts and ends at Sargot's gate)
            yield return 2f;
            SightLogic sl = SightLogic.Instance;
            if (sl == null) { Fail("the sight logic is MISSING"); yield break; }
            for (int i = 0; i < 120 && !SightLogic.Ready && SightLogic.MapFailure == null; i++) yield return 0.5f;
            Check(SightLogic.Ready, $"the sight map is loaded: {(SightLogic.Ready ? $"{SightLogic.MapFile}, {SightLogic.Map.Width} x {SightLogic.Map.Height} cells of {SightLogic.Map.Cell:F0} m" : SightLogic.MapFailure ?? "not loaded")}");
            if (!SightLogic.Ready) yield break;

            MobileParty mine = MobileParty.MainParty;
            CharacterObject rider = CharacterObject.All.Where(c => !c.IsHero && c.IsMounted && c.Tier >= 3 && c.Culture == Hero.MainHero.Culture).OrderBy(c => c.Tier).FirstOrDefault()
                                    ?? CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.IsMounted && c.Tier >= 3);
            int added = 0;
            if (rider != null && mine != null)
            {
                added = Math.Max(0, 6 - mine.MemberRoster.GetTroopCount(rider));
                if (added > 0) mine.MemberRoster.AddToCounts(rider, added);
            }
            yield return 4f;   // (the rounds run; the first table needs one)
            // The riders are the party's men as the column shows them: wait for one to be shown and say how many are. Run 20261116_224041 (the
            // 0.1.2 release run, sight after eleven other words) sent 0 scouts: Scouts.Send takes the mounted men of PartyPresence.PlayerMen, and
            // there were none -- the word's set-up, not the sight rules (it had the same symptom in O1 with line_of_sight_ai at 0).
            Party.PartyPresence pp0 = Party.PartyPresence.Instance;
            if (pp0 != null)
            {
                for (int i = 0; i < 40 && !pp0.PlayerMen.Any(m => m.HasMount); i++) yield return 0.5f;
                Record($"  the player's column: {pp0.PlayerMen.Count()} men shown, {pp0.PlayerMen.Count(m => m.HasMount)} mounted ({added} riders added; the party has {mine?.MemberRoster.TotalManCount} men)");
            }
            try
            {
                foreach (float w in SightSteps(sl, mine, off)) yield return w;
            }
            finally
            {
                if (added > 0 && mine != null && mine.IsActive)
                {
                    int have = mine.MemberRoster.GetTroopCount(rider);
                    mine.MemberRoster.AddToCounts(rider, -Math.Min(added, have));
                }
                GoHome();
            }
        }

        private IEnumerable<float> SightSteps(SightLogic sl, MobileParty mine, bool off)
        {
            // ---- 1. the table: what the rules say about each party within 1.5 km, and what the book does
            Agent me = _world.MainAgent;
            Vec2 pos = me != null ? me.Position.AsVec2 : LivingWorld.MapToScene(mine.Position.ToVec2());
            var near = new List<(MobileParty Party, float D)>();
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == mine || !p.IsActive || p.CurrentSettlement != null || p.AttachedTo != null || p.IsMilitia || p.IsGarrison) continue;
                float d = (LivingWorld.MapToScene(p.Position.ToVec2()) - pos).Length;
                if (d <= 1500f) near.Add((p, d));
            }
            near.Sort((a, b) => a.D.CompareTo(b.D));
            int outOfRange = 0, blocked = 0, clear = 0, wrong = 0;
            Record($"  the player's day range {sl.PlayerDayRange:F0} m (native's spotting range at its day base times the map's scale); light {SightLogic.LightNow:F2}, {near.Count} parties within 1.5 km");
            foreach (var (p, _) in near)
            {
                if (!sl.Probe(p, out float d, out float range, out bool mapClear)) continue;
                bool marked = sl.PlayerSees(p);
                string kind = d > range ? "out of range" : !mapClear ? "in range, line blocked by ground or woods" : "in range, line clear";
                if (d > range) outOfRange++; else if (!mapClear) blocked++; else clear++;
                // (within the full tier the book's line is the scene's own ray -- houses, real trees -- which can differ from the coarse
                // map's: the map's blocking is only held against it beyond that)
                if (marked && (d > range * 1.15f || (!mapClear && d > Party.PartyPresence.FullRadius))) wrong++;
                Record($"    {p.Name}: {d:F0} m, seen to {range:F0} m, {kind}; marked {marked}");
            }
            Record($"  start: out of range {outOfRange}, in range behind ground or woods {blocked}, in range with a clear line {clear}");
            Check(wrong == 0, $"nothing is marked that the rules hide (past its range or behind ground or woods): {wrong} wrong");

            // ---- 2. the walk: toward the nearest party out of range, until the book marks it
            (MobileParty Party, float D) target = default;
            foreach (var cand in near)
            {
                if (sl.Probe(cand.Party, out float d, out float range, out _) && d > range * 1.05f) { target = cand; break; }
            }
            if (target.Party == null)
            {
                Record("  (every party near was already in range or none was near: the in-range transition was not observed)");
            }
            else
            {
                bool marked = false, markedEarly = false;
                float markedAt = 0f, markedRange = 0f, lastD = 0f, lastRange = 0f, walked = 0f;
                bool lastClear = false;
                int steps = 0;
                for (int i = 0; i < 240 && !marked; i++)
                {
                    yield return 0.5f;
                    me = _world.MainAgent;
                    if (me == null || !target.Party.IsActive) break;
                    Vec2 tgt = LivingWorld.MapToScene(target.Party.Position.ToVec2());
                    if (sl.Probe(target.Party, out lastD, out lastRange, out lastClear) && sl.PlayerSees(target.Party))
                    {
                        marked = true;
                        markedAt = lastD;
                        markedRange = lastRange;
                        markedEarly = lastD > lastRange * 1.15f;
                        break;
                    }
                    Vec2 to = tgt - pos;
                    float dist = to.Length;
                    if (dist < 40f) break;
                    float step = Math.Min(3f, dist - 35f);
                    if (step <= 0f) break;
                    pos += to.Normalized() * step;
                    walked += step;
                    steps++;
                    me.TeleportToPosition(Ground(pos));
                    me.LookDirection = new Vec3(to.x, to.y, 0f).NormalizedCopy();
                }
                if (marked)
                {
                    Record($"  {target.Party.Name} was marked at {markedAt:F0} m, its range then {markedRange:F0} m (started {target.D:F0} m off, walked {walked:F0} m in {steps} steps)");
                    Check(!markedEarly, $"it was not marked while out of its range: first marked at {markedAt:F0} m of {markedRange:F0} m");
                }
                else if (lastD > 0f && lastD <= lastRange && !lastClear)
                {
                    Check(true, $"hidden behind ground or woods: {target.Party.Name} stays unmarked at {lastD:F0} m (in range {lastRange:F0} m) because the map's line to it is blocked");
                }
                else
                {
                    Check(false, $"{target.Party.Name} was never marked: last {lastD:F0} m, range {lastRange:F0} m, line {(lastClear ? "clear" : "blocked")} (walked {walked:F0} m in {steps} steps)");
                }
            }

            // ---- 3. the scouts: six riders joined; out for 45 s
            Party.Scouts scouts = Party.Scouts.Instance;
            int sent = scouts?.Send() ?? 0;
            Check(sent > 0, $"{sent} scouts sent");
            int gains0 = sl.Gains, scoutGains0 = sl.ScoutGains;
            float light0 = SightLogic.LightNow, lightMin = light0, lightMax = light0;
            for (float t = 0f; t < 45f; t += 1f)
            {
                yield return 1f;
                lightMin = Math.Min(lightMin, SightLogic.LightNow);
                lightMax = Math.Max(lightMax, SightLogic.LightNow);
            }
            Record($"  scouts out 45 s: {sl.Gains - gains0} sightings, {sl.ScoutGains - scoutGains0} first by a scout, {scouts?.Crests ?? 0} crest places (reported, not required: it needs a party lying ahead)");
            Record($"  light over the word {lightMin:F2} .. {lightMax:F2}{(lightMax - lightMin > 0.3f ? " (a dusk or dawn in the run)" : " (no dusk in this run)")}");
            Check(sl.MsPerFrame <= 0.05, $"main-thread cost {sl.MsPerFrame:F4} ms a frame over {sl.Frames} frames (budget 0.05 ms)");
            if (SightAi.Patched) Record($"  {SightAi.Report()}");
            scouts?.Recall();
            Record($"  {sl.Report()}");
        }
    }
}
