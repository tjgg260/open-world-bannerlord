using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:pass_reactions" (R-148, pass_reactions; PASS_REACTIONS.md; start in Sargot: "livingnew town_V1 ..."). Nobody is told to
        /// react: the player rides into the town's centre at a trot, gets down, walks two slow loops of the market and stands. Asks:
        ///  1. Do native's greeting and scared actions have clips in the sets of the people here (front/left/right 1-4, scared 1-2/1-3)?
        ///  2. Do reactions begin by themselves, two or more kinds, none refused for want of a clip?
        ///  3. Are people given back: after the loops nobody is held, everyone held was given back or taken over by their owner?
        /// "play:pass_reactions_off" pins pass_reactions=0 and must fail at "reactions begin".
        /// "play:player_greet" also pins player_greet=1 and asks: 4. does a greeting (PassReactions.Greet, what the key calls) reach a
        /// person in front, and do they answer: kindly with a greeting or bow, roughly with a stare or flight? (The key press itself is
        /// stood in for: a test cannot press a key.)
        /// </summary>
        private IEnumerable<float> PassReactionsWord(bool greet)
        {
            PassReactions pr = PassReactions.Instance;
            Check(pr != null, "PassReactions is running");
            if (pr == null) yield break;
            Check(BattleSettings.PassReactions, "pass_reactions on");
            Agent me = _world.MainAgent;
            var begun0 = new Dictionary<Reaction, int>(pr.Begun);
            int back0 = pr.GivenBack, over0 = pr.TakenOver, noClip0 = pr.NoClip;
            var tags = new List<string>();
            Action<Agent, string> seen = (a, tag) => { if (tags.Count < 200) tags.Add(tag); };
            PassReactions.Reacted += seen;

            // Into the centre on horseback at a trot (riders make people step aside).
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (!centre.IsValid) { PassReactions.Reacted -= seen; yield break; }
            Record($"  riding in: mounted {me.HasMount}");
            foreach (float w in Glide(new List<Vec2> { me.Position.AsVec2, centre }, 3f, () => false, 180f, 1)) yield return w;
            int asideRiding = Count(pr.Begun, begun0, Reaction.StepAside);
            Record($"  stepped aside for the rider: {asideRiding}");

            // 1. The clips in the sets of the people here.
            var sets = new Dictionary<string, MBActionSet>();
            var near = new MBList<Agent>();
            _world.GetNearbyAgents(_world.MainAgent.Position.AsVec2, 60f, near);
            foreach (Agent a in near)
                if (a.IsActive() && a.IsHuman && !a.IsPlayerControlled && a.ActionSet.IsValid)
                {
                    string n = a.ActionSet.GetName();
                    if (!sets.ContainsKey(n)) sets[n] = a.ActionSet;
                }
            var missing = new List<string>();
            foreach (var kv in sets)
                foreach (string act in new[] { "act_greeting_front_1", "act_greeting_front_4", "act_greeting_left_1", "act_greeting_right_4", "act_scared_reaction_1", "act_scared_idle_3", "act_scared_to_normal_3" })
                {
                    ActionIndexCache c = ActionIndexCache.Create(act);
                    if (!MBActionSet.CheckActionAnimationClipExists(kv.Value, in c)) missing.Add($"{kv.Key}:{act}");
                }
            Record($"  sets here: {sets.Count} ({string.Join(", ", sets.Keys.Take(12))}); missing: {string.Join(", ", missing.Take(16))}");
            Check(sets.Count > 0, "people with action sets near the centre");
            Check(missing.Count(m => m.Contains("greeting_front")) == 0, $"every set here has the front greetings ({missing.Count(m => m.Contains("greeting_front"))} missing)");

            // On foot: two slow loops of the market, then stand.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            var loop = new List<Vec2>
            {
                centre + new Vec2(12f, 0f), centre + new Vec2(0f, 12f), centre + new Vec2(-12f, 0f), centre + new Vec2(0f, -12f),
                centre + new Vec2(12f, 0f), centre + new Vec2(0f, 12f), centre + new Vec2(-12f, 0f), centre + new Vec2(0f, -12f), centre,
            };
            foreach (float w in Glide(loop, 1.3f, () => false, 160f, 0)) yield return w;

            // 4. The player's greeting.
            if (greet)
            {
                int tries = 0, answered = 0, kind = 0, rough = 0;
                for (; tries < 8 && answered < 2; tries++)
                {
                    int a0 = pr.Answers;
                    Agent who = pr.Greet(_world.MainAgent, false);
                    if (who != null && pr.Answers > a0) answered++;
                    string tag = who != null ? PassReactions.TagOf(who) : null;
                    if (tag == "react_greet" || tag == "react_bow" || tag == "react_snub") kind++;
                    Record($"  greet {tries + 1}: {(who == null ? "nobody in front" : $"{who.Name} answers {tag ?? "nothing"}")}");
                    if (who == null) foreach (float w in Glide(new List<Vec2> { _world.MainAgent.Position.AsVec2, centre + new Vec2(6f * (tries % 3 - 1), 6f) }, 1.3f, () => false, 10f, 0)) yield return w;
                    yield return 3f;
                }
                Agent rude = pr.Greet(_world.MainAgent, true);
                string rtag = rude != null ? PassReactions.TagOf(rude) : null;
                if (rtag == "react_stare" || rtag == "react_flee") rough++;
                Record($"  rough greeting: {(rude == null ? "nobody in front" : $"{rude.Name} answers {rtag ?? "nothing"}")}");
                Check(answered >= 1, $"a greeting reaches someone in front and they answer ({answered} of {tries})");
                Check(kind >= 1, $"a kind greeting is answered kindly, or coldly by someone who dislikes you ({kind})");
                Check(rude == null || rough == 1, $"a rough greeting is met with a stare or flight ({rtag ?? "nobody"})");
            }

            yield return 25f;

            // 2 and 3.
            var by = pr.Begun.Where(kv => kv.Value > (begun0.TryGetValue(kv.Key, out int v) ? v : 0))
                             .Select(kv => $"{kv.Key} {kv.Value - (begun0.TryGetValue(kv.Key, out int v2) ? v2 : 0)}").ToList();
            int begun = pr.Begun.Sum(kv => kv.Value - (begun0.TryGetValue(kv.Key, out int v3) ? v3 : 0));
            int back = pr.GivenBack - back0, over = pr.TakenOver - over0, noClip = pr.NoClip - noClip0;
            Record($"  reactions begun {begun} ({string.Join(", ", by)}); given back {back}, taken over by their owner {over}, no clip {noClip}; held now {pr.ReactingNow}");
            Record($"  bark tags fired: {string.Join(", ", tags.GroupBy(x => x).Select(g => $"{g.Key} {g.Count()}"))}");
            PassReactions.Reacted -= seen;
            Check(begun >= 3, $"reactions begin by themselves ({begun})");
            Check(by.Count >= 2, $"two or more kinds of reaction ({by.Count})");
            Check(noClip == 0, $"none refused for want of a clip ({noClip})");
            Check(pr.ReactingNow == 0, $"nobody still held after the loops ({pr.ReactingNow})");
            Check(back + over >= begun - pr.ReactingNow - noClip, $"everyone held was given back or taken over ({back} + {over} of {begun})");
            Check(tags.Count >= begun - noClip - 1, $"each reaction told ambient-talk ({tags.Count} tags)");
            Check(WorldRunning(), "world running");
        }

        private static int Count(Dictionary<Reaction, int> now, Dictionary<Reaction, int> before, Reaction r) =>
            (now.TryGetValue(r, out int a) ? a : 0) - (before.TryGetValue(r, out int b) ? b : 0);
    }
}
