using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Battle;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- play:formations

        /// <summary>
        /// play:formations (enemy_formations, AI_BEHAVIOUR_STATUS row 9; not in "all", written 2026-11-04, not yet run). The switch is read
        /// as launched (its patches go in as the world opens, FieldTeamAI.Apply: the live file has it on, 2026-11-04); play:formations_off
        /// holds it off at runtime for the fight, with the patches in, and must fail.
        /// <para>The player with 30 men meets a band of 45 (bandits with hired soldiers and riders, so more than one class) in the
        /// field, the meeting talk skipped. Read from the men on the field, nothing set by the test: the enemy has a general (the field AI
        /// is on for the fight), its men stand in formations, more than one; its general has chosen a tactic; the formations move as
        /// bodies and their men keep with them; the fight comes to blows of itself; the frames while it runs.</para>
        /// </summary>
        private IEnumerable<float> FormationsTest()
        {
            Pin("party_witnesses", "0");   // (a party joining would change the sides)
            if (HeldOff.Contains("enemy_formations")) Pin("enemy_formations", "0");   // (formations_off: its patches are in, the fight gets no general)
            bool on = BattleSettings.EnemyFormations;
            Record($"  enemy_formations={(on ? 1 : 0)} for this fight{(on ? "" : ": the checks below are meant to fail")}");
            foreach (float w in FieldParty(30)) yield return w;
            MobileParty enemy = FieldBand(45);
            if (enemy == null) { Fail("no bandits near home"); yield break; }
            foreach (float w in WaitWalking(enemy, 20, 40)) yield return w;
            FieldStand();
            MeetHostile(enemy);
            foreach (float w in WaitFight(20f)) yield return w;
            Check(OpenWorldCampaignContext.InPlayerFight, $"the fight with {enemy.Name} in place");
            if (!OpenWorldCampaignContext.InPlayerFight) { FieldPlayerBack(); yield break; }
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            Team theirTeam = battles?.EnemyTeam;
            yield return 6f;   // (both sides come up; the general's first choice is a second in)

            FieldTeamAI ai = FieldTeamAI.Current;
            Check(ai != null && ai.Enemy == theirTeam, "the enemy has a general: the field AI is on for this fight");
            List<Agent> theirs = _world.Agents.Where(a => a.IsActive() && a.IsHuman && a.Team == theirTeam).ToList();
            int formed = theirs.Count(a => a.Formation != null);
            var forms = ai?.EnemyFormationsNow() ?? new List<(FormationClass Class, int Men, string Behaviour, bool Held)>();
            Record($"  {theirs.Count} of the enemy up, {formed} in a formation; formations: {string.Join(", ", forms.Select(f => $"{f.Class} {f.Men} {f.Behaviour}{(f.Held ? " (held to a charge)" : "")}"))}; tactic {ai?.EnemyTactic ?? "none"}");
            Check(theirs.Count > 0 && formed * 10 >= theirs.Count * 8, $"eight in ten of the enemy stand in formations ({formed} of {theirs.Count})");
            Check(forms.Count >= 2, $"more than one formation: the classes split ({forms.Count})");

            // Fifteen seconds of the general's work: each formation's middle then and now, and how far its men stand from it.
            var before = new Dictionary<FormationClass, Vec2>();
            foreach (var f in forms)
            {
                Formation formation = theirTeam.GetFormation(f.Class);
                if (formation != null && formation.CountOfUnits > 0) before[f.Class] = formation.CachedAveragePosition;
            }
            yield return 15f;
            int moved = 0;
            float spread = 0f;
            int counted = 0;
            var tactics = new HashSet<string>();
            if (ai?.EnemyTactic != null) tactics.Add(ai.EnemyTactic);
            foreach (var kv in before)
            {
                Formation formation = theirTeam.GetFormation(kv.Key);
                if (formation == null || formation.CountOfUnits == 0) continue;
                Vec2 now = formation.CachedAveragePosition;
                if ((now - kv.Value).Length > 8f) moved++;
                List<Agent> men = theirs.Where(a => a.IsActive() && a.Formation == formation).ToList();
                if (men.Count == 0) continue;
                spread += men.Average(a => (a.Position.AsVec2 - now).Length);
                counted++;
            }
            if (counted > 0) spread /= counted;
            var forms2 = ai?.EnemyFormationsNow() ?? new List<(FormationClass Class, int Men, string Behaviour, bool Held)>();
            Record($"  15 s on: {moved} of {before.Count} formations moved more than 8 m as a body, their men {spread:F0} m from its middle on average; " +
                   $"formations now: {string.Join(", ", forms2.Select(f => $"{f.Class} {f.Men} {f.Behaviour}"))}; tactic {ai?.EnemyTactic ?? "none"}");
            Check(tactics.Count > 0 || ai?.EnemyTactic != null, $"the general chose a tactic ({ai?.EnemyTactic ?? "none"})");
            Check(moved >= 1, $"formations move as bodies ({moved} of {before.Count})");
            Check(counted > 0 && spread < 30f, $"men keep with their formation ({spread:F0} m from its middle)");

            // It comes to blows of itself: men fall on either side within two minutes, no stall rule needed.
            int stall0 = OpenWorldBattles.KeepStallEnds;
            List<Agent> mine = MyMen();
            int up0 = theirs.Count(a => a.IsActive()) + mine.Count(a => a.IsActive());
            _frames.Clear();
            _collectFrames = true;
            int fallen = 0;
            for (int i = 0; i < 240 && OpenWorldCampaignContext.InPlayerFight && fallen < 3; i++)
            {
                yield return 0.5f;
                fallen = up0 - theirs.Count(a => a.IsActive()) - mine.Count(a => a.IsActive());
            }
            _collectFrames = false;
            List<float> fr = _frames.OrderBy(x => x).ToList();
            Record($"  {fallen} fallen; frames while it ran: {(fr.Count > 0 ? $"{fr.Count}, avg {fr.Average():F1} ms, p95 {fr[Math.Min(fr.Count - 1, fr.Count * 95 / 100)]:F1}, worst {fr[fr.Count - 1]:F1}" : "none")}");
            Check(fallen >= 3 && OpenWorldBattles.KeepStallEnds == stall0, $"the fight came to blows of itself ({fallen} fallen, stall ends {OpenWorldBattles.KeepStallEnds - stall0})");
            foreach (float w in FieldFinish()) yield return w;
            Check(!OpenWorldCampaignContext.InPlayerFight && FieldTeamAI.Current == null, "the fight is over and the general gone with it");
        }
    }
}
