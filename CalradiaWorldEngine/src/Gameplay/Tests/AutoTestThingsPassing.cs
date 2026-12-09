using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:things_passing" (D107, ROADMAP 0.2 floor item 3: "someone in Sargot speaks out loud as you pass, unprompted"; run with
        /// set:ambient_talk=1 set:ambient_talk_passing=1 set:ambient_talk_3d=1 set:voice_lines=1 and the valley voice pack; start the run in
        /// Sargot, "livingnew town_V1 ..."). Nothing is told to talk and nobody is placed: the player walks from where the run begins to the
        /// town's centre and on through the streets round it at a walking pace (1.6 m/s), for at most two minutes. It passes only if, within
        /// those two minutes, a voiced line was heard (a HeardLine that started, was on disk and had lip sync) and at least one of them was a
        /// remark in passing: someone walking by who said it as they went. The hour is set to 10:00 (people about), as town_idles does.
        /// The off arm, play:things_passing_off, pins ambient_talk_passing=0 for the word and must fail at "in passing".
        /// </summary>
        private IEnumerable<float> ThingsPassing()
        {
            AmbientTalk talk = AmbientTalk.Instance;
            Check(BattleSettings.AmbientTalk && BattleSettings.VoiceLines, "ambient_talk and voice_lines on (set: on the mode line)");
            Check(talk != null && AmbientTalk.Enabled, "AmbientTalk is running and enabled (the voice pack is registered)");
            if (talk == null || !AmbientTalk.Enabled) yield break;
            CampaignTicker.ForcedHour = 10f;
            Agent me = _world.MainAgent;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            Check(centre.IsValid, $"{town.Name}'s centre is known");
            if (!centre.IsValid) yield break;
            yield return 2f;   // the hour's crowd

            int heard0 = talk.Heard.Count, barks0 = talk.Barks, passing0 = talk.PassingBarks, convos0 = talk.Convos;
            // the way a player walks in: to the centre, then out along the streets and back, twice round at different radii
            var route = new List<Vec2> { me.Position.AsVec2, centre };
            for (int ring = 0; ring < 2; ring++)
            {
                float r = ring == 0 ? 25f : 40f;
                for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4.0 + ring * 0.4; route.Add(centre + new Vec2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r)); }
            }
            route.Add(centre);
            float t = 0f, firstAt = -1f, firstPassingAt = -1f;
            Func<bool> passed = () => talk.Heard.Skip(heard0).Any(h => h.Passing);
            int leg = 1;
            while (t < 120f && !passed())
            {
                float before = t;
                foreach (float w in Glide(route, 1.6f, () => passed() || t >= 120f, 120f - t, leg))
                {
                    t += w;
                    if (firstAt < 0f && talk.Heard.Count > heard0) firstAt = t;
                    if (firstPassingAt < 0f && passed()) firstPassingAt = t;
                    yield return w;
                }
                if (t <= before + 0.01f) break;   // the route ended at once (the player could not be moved)
                leg = 1;
            }
            for (int i = 0; i < 8 && talk.Heard.Skip(heard0).Any(h => h.Passing && !h.Started); i++) yield return 0.5f;
            List<AmbientTalk.HeardLine> heard = talk.Heard.Skip(heard0).ToList();
            if (firstPassingAt < 0f && passed()) firstPassingAt = t;
            Record($"  {town.StringId}: inside {TownLife.Inside?.StringId ?? "no settlement"} at {WorkCalendar.Hour:F1} h, walked {t:F0} s: {heard.Count} lines heard " +
                   $"({heard.Count(h => h.Passing)} in passing), {talk.Convos - convos0} conversations, {talk.Barks - barks0} barks of which {talk.PassingBarks - passing0} in passing; " +
                   $"first line at {(firstAt < 0f ? "never" : $"{firstAt:F0} s")}, first in passing at {(firstPassingAt < 0f ? "never" : $"{firstPassingAt:F0} s")}; " +
                   $"ambient_talk_passing={(BattleSettings.AmbientTalkPassing ? 1 : 0)}; last duck {talk.LastDuck ?? "none"}; tags {string.Join(" ", talk.Tags)}");
            foreach (AmbientTalk.HeardLine h in heard.Take(6)) Record("  line: " + h);
            Check(TownLife.Inside == town, $"the walk was inside {town.Name} ({TownLife.Inside?.StringId ?? "no settlement"})");
            Check(heard.Count > 0, $"a voiced line was heard within two minutes of walking {town.Name}'s streets ({heard.Count})");
            Check(heard.Any(h => h.Passing && h.Started && h.OnDisk && h.LipSync), $"someone walking past spoke in passing ({heard.Count(h => h.Passing)} lines in passing)");
            Check(heard.All(h => h.Started && h.OnDisk && h.LipSync), $"every line played, was on disk and had lip sync ({heard.Count(h => !h.Started)} silent)");
        }
    }
}
