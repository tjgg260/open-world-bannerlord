using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_huntjob" (jobs_hunting and wildlife as shipped): a headman's hunting contract start to finish,
        /// nothing forced. The contract must have come up by itself (native's issue rolls; no CreateForTest): the nearest village
        /// whose headman has a boar cull or meat for a feast (the wolves' contract is a night's work: play:things_wolves hunts
        /// them). The headman found in his village and the job taken in a real talk (native's issue lines); a forest by the
        /// village at dawn, the game that lives there shot with arrows in the air, butchered by the use key when the job wants
        /// meat; back to the headman, the job's own line, paid. Asserts: a contract was on offer; taken by talk; the kills or goods
        /// counted by the quest itself; finished and paid by talk.</summary>
        private IEnumerable<float> ThingsHuntJob()
        {
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            Vec2 here = _world.MainAgent.Position.AsVec2;
            var offers = new List<KeyValuePair<Hero, string>>();
            foreach (Settlement s in Settlement.All)
            {
                if (!s.IsVillage || s.Notables == null) continue;
                foreach (Hero n in s.Notables)
                {
                    if (n?.Issue is HuntJobIssue && n.Issue.IssueQuest == null) offers.Add(new KeyValuePair<Hero, string>(n, n.Issue.Title.ToString()));
                }
            }
            Func<Hero, float> far = n => (LivingWorld.MapToScene(n.CurrentSettlement.Position.ToVec2()) - here).Length;
            Record($"  hunting contracts on offer by themselves: {offers.Count} ({string.Join(", ", offers.GroupBy(o => o.Value).Select(g => $"{g.Count()} \"{g.Key}\""))})");
            Check(offers.Count > 0, $"a headman has a hunting contract on offer ({offers.Count} among {Settlement.All.Count(s => s.IsVillage)} villages)");
            KeyValuePair<Hero, string> pick = offers.Where(o => !o.Value.StartsWith("Wolves")).OrderBy(o => far(o.Key)).FirstOrDefault();
            if (pick.Key == null) { Fail($"no boar cull or feast among them ({offers.Count} wolf contracts): nothing to hunt by day"); yield break; }
            Hero headman = pick.Key;
            Settlement village = headman.CurrentSettlement;
            Vec2 villageAt = LivingWorld.MapToScene(village.Position.ToVec2());
            Record($"  \"{pick.Value}\" from {headman.Name} of {village.Name}, {far(headman):F0} m away");
            CampaignTicker.ForcedHour = 10f;

            // Taken by talk.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Agent him = null;
            foreach (float s in FindPerson(headman, village, a => him = a)) yield return s;
            if (him == null) { Fail($"{headman.Name} can't be found in {village.Name}"); CampaignTicker.ForcedHour = -1f; yield break; }
            var heard = new List<string>();
            foreach (float s in RealTalk(him, o => o.Id != null && o.Id.Contains("issue") && !o.Id.Contains("reject") && !o.Id.Contains("alternative") && !o.Id.Contains("lord"), heard)) yield return s;
            foreach (string line in heard.Take(5)) Record($"  [{headman.Name}] {line}");
            HuntJobQuest q = Campaign.Current.QuestManager.Quests.OfType<HuntJobQuest>().FirstOrDefault(x => x.IsOngoing && x.QuestGiver == headman);
            Check(q != null, $"the contract taken in a talk with {headman.Name}: {q?.Title} ({q?.JobKind}, {q?.Needed} wanted)");
            if (q == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            bool feast = q.JobKind == HuntingJobsBehavior.Kind.Feast;

            // The hunt, in the nearest forest by the village.
            Vec2? forest = FindSpot(villageAt, 2400f, p => WildlifeLogic.TerrainAt(p) == TerrainType.Forest && VillageFar(p, 450f));
            if (forest == null) forest = FindSpot(villageAt, 2400f, p => VillageFar(p, 450f) && FortFar(p, 600f));
            if (forest == null) { Fail($"no ground to hunt on within 2.4 km of {village.Name}"); CampaignTicker.ForcedHour = -1f; yield break; }
            CampaignTicker.ForcedHour = 7f;
            _world.MainAgent.TeleportToPosition(Ground(forest.Value));
            yield return 3f;
            Record($"  hunting at ({forest.Value.x:F0},{forest.Value.y:F0}), {(forest.Value - villageAt).Length:F0} m from {village.Name} ({WildlifeLogic.TerrainAt(forest.Value)})");
            int kills0 = w.Kills, butchered0 = w.Butchered;
            float hunted = 0f;
            var notes = new List<string>();
            while (!q.Done && q.IsOngoing && hunted < 480f)
            {
                float t0 = _world.CurrentTime;
                int k = w.Kills;
                string note = null;
                foreach (float s in HuntDown(w, g => g.Species == "boar" || feast && g.Species == "deer", Math.Min(180f, 480f - hunted), x => note = x)) yield return s;
                if (w.Kills > k && feast)
                {
                    foreach (float s in ButcherNearest(w)) yield return s;
                }
                hunted += Math.Max(1f, _world.CurrentTime - t0);
                if (notes.Count < 8) notes.Add($"{note}{(w.Kills > k ? $" ({(w.NearestCarcass(_world.MainAgent.Position, 250f) ?? _world.MainAgent.Position).AsVec2.Distance(villageAt):F0} m from the village)" : "")}");
                if (w.Kills == k)
                {
                    // Nothing came within reach here: a few hundred metres on, still by the village.
                    Vec2 next = forest.Value + new Vec2((float)Math.Cos(notes.Count * 1.9f), (float)Math.Sin(notes.Count * 1.9f)) * 500f;
                    if ((next - villageAt).Length < 2600f && VillageFar(next, 400f)) _world.MainAgent.TeleportToPosition(Ground(next));
                    yield return 2f;
                }
            }
            foreach (string n in notes) Record($"  {n}");
            int meat = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat), hides = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
            Check(q.Done, feast ? $"the feast's goods are in hand after {hunted:F0} s: {w.Kills - kills0} beasts shot, {w.Butchered - butchered0} butchered by the use key; meat {meat} ({q.Needed} wanted), hides {hides}"
                                : $"the cull is done by the quest's own count after {hunted:F0} s: {q.Kills} of {q.Needed} boar ({w.Kills - kills0} beasts shot in all)");
            if (!q.Done) { CampaignTicker.ForcedHour = -1f; yield break; }

            // Back to the headman: the job's own line, paid.
            CampaignTicker.ForcedHour = 11f;
            int gold0 = Hero.MainHero.Gold;
            him = null;
            foreach (float s in FindPerson(headman, village, a => him = a)) yield return s;
            if (him == null) { Fail($"{headman.Name} can't be found in {village.Name} on coming back"); CampaignTicker.ForcedHour = -1f; yield break; }
            heard.Clear();
            foreach (float s in RealTalk(him, o => o.Text != null && (o.Text.ToString().StartsWith("I've thinned the boar") || o.Text.ToString().StartsWith("I've brought the meat") || o.Text.ToString().StartsWith("The wolves are dead")), heard)) yield return s;
            foreach (string line in heard.Take(4)) Record($"  [{headman.Name}] {line}");
            Check(q.IsFinalized && Hero.MainHero.Gold > gold0, $"told {headman.Name} and paid: finished {q.IsFinalized}; gold {gold0} -> {Hero.MainHero.Gold}; {JobsLog.Last}");
            CampaignTicker.ForcedHour = -1f;
        }

        /// <summary>One wild beast of the wanted kinds brought down with arrows in the air, as play:things_hunt does it: the nearest
        /// group that is there by itself, closed on to bowshot, shot at until one dies or the time is up. Three misses in a row
        /// from one spot: round 60 degrees and in to 12 m (a slope or a trunk in the line).</summary>
        private IEnumerable<float> HuntDown(WildlifeLogic w, Func<WildlifeLogic.Group, bool> wanted, float seconds, Action<string> report)
        {
            Func<WildlifeLogic.Group> nearest = () => w.Groups.Where(x => wanted(x) && x.Members.Any(a => a.IsActive()))
                .OrderBy(x => (x.Centre - _world.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
            int kills0 = w.Kills, hits0 = w.PlayerHits, shots = 0, missed = 0, resteps = 0;
            float until = _world.CurrentTime + seconds;
            string what = "nothing";
            while (w.Kills == kills0 && _world.CurrentTime < until && shots < 40)
            {
                Agent me = _world.MainAgent;
                if (me == null) break;
                WildlifeLogic.Group g = nearest();
                if (g == null || (g.Centre - me.Position.AsVec2).Length > 1500f) { yield return 1f; continue; }
                Agent prey = g.Members.Where(a => a.IsActive()).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                if (prey == null) { yield return 0.5f; continue; }
                what = g.Species;
                Vec2 toPrey = prey.Position.AsVec2 - me.Position.AsVec2;
                if (toPrey.Length > 35f)
                {
                    foreach (float s in Glide(new List<Vec2> { prey.Position.AsVec2 - toPrey.Normalized() * 24f }, 12f, () => false, 20f)) yield return s;
                    continue;
                }
                if (missed >= 3)
                {
                    Vec2 back = (me.Position.AsVec2 - prey.Position.AsVec2).Normalized();
                    float a60 = (float)(Math.PI / 3.0 * (resteps % 2 == 0 ? 1 : -1));
                    Vec2 side = new Vec2(back.x * (float)Math.Cos(a60) - back.y * (float)Math.Sin(a60), back.x * (float)Math.Sin(a60) + back.y * (float)Math.Cos(a60));
                    foreach (float s in Glide(new List<Vec2> { prey.Position.AsVec2 + side * 12f }, 12f, () => false, 10f)) yield return s;
                    missed = 0;
                    resteps++;
                    continue;
                }
                int h = w.PlayerHits;
                AimedArrow(me, prey, 1.0f);
                shots++;
                yield return 1.2f;
                missed = w.PlayerHits > h ? 0 : missed + 1;
            }
            report(w.Kills > kills0 ? $"{w.LastKill}: {shots} arrows, {w.PlayerHits - hits0} hits" : $"no kill in {seconds:F0} s ({what} nearest; {shots} arrows, {w.PlayerHits - hits0} hits)");
        }

        /// <summary>The nearest carcass walked to and butchered by the use key.</summary>
        private IEnumerable<float> ButcherNearest(WildlifeLogic w)
        {
            Vec3? body = w.NearestCarcass(_world.MainAgent.Position, 250f);
            if (body == null) yield break;
            foreach (float s in Glide(new List<Vec2> { body.Value.AsVec2 + new Vec2(1.2f, 0f) }, 6f, () => false, 40f)) yield return s;
            yield return 1.5f;
            int butchered0 = w.Butchered;
            SimInput sim = SimInput.Install();
            sim.Gamepad = false;
            sim.KeyboardMouse = true;
            sim.Press(Bound(Combat, 13, false), 2);
            for (int i = 0; i < 20 && w.Butchered == butchered0; i++) yield return 0.5f;
        }
    }
}
