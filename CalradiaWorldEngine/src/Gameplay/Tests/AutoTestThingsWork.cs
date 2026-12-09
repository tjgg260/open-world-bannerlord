using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_worksite" (alive_work_tasks on): a rider comes up a work site at work, nothing forced. Set as the
        /// stage: a summer morning, the rider 600 m off the nearest site that makes a trade good. The ride in at a canter; told of
        /// it from the saddle; down, walked to one of its people; "Lend a hand" through the use-key prompt and the work's real seconds
        /// waited out on the spot; then "Buy" through the prompt. Asserts: told while mounted; paid (coin, skill xp, a share of the
        /// produce); one bought at its price; and with the switch off the prompt is gone (the activity is the switch's).</summary>
        /// <summary>A prompt's words without its markup (the use key's glyph is an &lt;img&gt; tag in front of the verb).</summary>
        private static string PromptText(string prompt) => System.Text.RegularExpressions.Regex.Replace(prompt ?? "", "<[^>]*>", "").Trim();

        private IEnumerable<float> ThingsWorksite()
        {
            BattleSettings.Override("alive_work", "1");
            BattleSettings.Override("alive_work_tasks", "1");
            WorkLife wl = WorkLife.Instance;
            WorkSiteTasks tasks = WorkSiteTasks.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (wl == null || tasks == null || hub == null) { Fail("a system is missing"); yield break; }
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            GoHome();
            yield return 4f;
            Agent horse = _world.MainAgent?.MountAgent;
            // (In the saddle at a run's start; a word before this one may have left the player on foot: then the site is told on foot.)
            bool startMounted = horse != null;
            Record($"  the player starts {(startMounted ? "in the saddle" : "on foot (a word before this one left the horse): the telling is checked on foot")}");
            Vec2 home = _world.MainAgent.Position.AsVec2;
            WorkSite site = WorkSites.Of(_world)
                .Where(s => tasks.Produce(s) != null)
                .OrderBy(s => (s.At.AsVec2 - home).LengthSquared).FirstOrDefault();
            if (site == null) { Fail("no work site that makes a trade good"); yield break; }
            Record($"  site: {site.Kind} {site.Number} of {site.Village} at ({site.At.x:F0},{site.At.y:F0}), {(site.At.AsVec2 - home).Length:F0} m from the start");
            SetClock(CampaignTime.Seasons.Summer, 15, 9f);
            CampaignTicker.ForcedHour = 9f;

            // The ride in.
            Vec2 at = site.At.AsVec2;
            Vec2 dir = (home - at).LengthSquared > 1f ? (home - at).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(at + dir * 600f));
            yield return 4f;
            int told0 = WorkSiteTasks.Told;
            bool toldMounted = false;
            foreach (float s in Glide(new List<Vec2> { at + dir * 30f }, Canter, () => WorkSiteTasks.Told > told0, 120f)) yield return s;
            // the site's people come out as the player nears (WorkLife): wait for them, still in the saddle
            for (int i = 0; i < 150 && WorkSiteTasks.Told == told0; i++)
            {
                yield return 1f;
                if (i == 20) foreach (float s in Glide(new List<Vec2> { at + dir * 20f }, 3f, () => WorkSiteTasks.Told > told0, 10f)) yield return s;
            }
            toldMounted = WorkSiteTasks.Told > told0 && _world.MainAgent?.MountAgent != null;
            if (startMounted) Check(toldMounted, $"a rider is told of the site at work: \"{WorkSiteTasks.LastTold}\" (told {WorkSiteTasks.Told - told0}, mounted {_world.MainAgent?.MountAgent != null})");
            else Check(WorkSiteTasks.Told > told0, $"told of the site at work, on foot: \"{WorkSiteTasks.LastTold}\" (told {WorkSiteTasks.Told - told0})");

            var people = wl.WorkersOf(site.Id).Where(w => w.Agent != null && w.Agent.IsActive()).ToList();
            if (people.Count == 0) { Fail($"{site.Kind} site {site.Number}: nobody at work"); yield break; }
            Agent worker = people.OrderBy(w => (w.Agent.Position.AsVec2 - _world.MainAgent.Position.AsVec2).LengthSquared).First().Agent;

            // Down, walk over, lend a hand.
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            Vec2 by = worker.Position.AsVec2 + (_world.MainAgent.Position.AsVec2 - worker.Position.AsVec2).Normalized() * 1.4f;
            foreach (float s in Glide(new List<Vec2> { by }, 2f, () => false, 40f)) yield return s;
            yield return 1f;
            string prompt = hub.Prompt(worker);
            int gold0 = Hero.MainHero.Gold, helped0 = WorkSiteTasks.Helped;
            ItemObject produce = tasks.Produce(site);
            int items0 = MobileParty.MainParty.ItemRoster.GetItemNumber(produce);
            float xp0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics) + Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Riding) + Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting);
            Check(prompt != null && prompt.Contains("Lend a hand") && hub.TryInteract(worker), $"\"Lend a hand\" through its prompt: {prompt}");
            Check(tasks.Working, "at work beside them");
            for (int i = 0; i < (int)BattleSettings.AliveWorkTaskSeconds + 15 && tasks.Working; i++) yield return 1f;
            float xp1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Athletics) + Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Riding) + Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting);
            Check(WorkSiteTasks.Helped > helped0 && Hero.MainHero.Gold > gold0, $"paid for the work: \"{WorkSiteTasks.LastReward}\"; gold {gold0} -> {Hero.MainHero.Gold}");
            Check(xp1 > xp0, $"skill xp {xp0:F0} -> {xp1:F0}");
            Check(MobileParty.MainParty.ItemRoster.GetItemNumber(produce) > items0, $"a share of the {produce.Name}: {items0} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(produce)}");

            // Buy.
            yield return 1f;
            string buyPrompt = hub.Prompt(worker);
            int gold1 = Hero.MainHero.Gold, items1 = MobileParty.MainParty.ItemRoster.GetItemNumber(produce), bought0 = WorkSiteTasks.Bought;
            int price = tasks.Price(wl.PlaceOf(site.Id)?.Settlement, produce);
            // (The prompt is the key's glyph and the verb: " Buy ..." in an unattended run, where the glyph is empty. Run 20261112_234423
            // read StartsWith("Buy") on it, failed, and so never tried the purchase.)
            // (Run 20261113_071417: in a run with a key glyph the prompt starts with its <img ...> tag: the text is read without markup.)
            Check(buyPrompt != null && PromptText(buyPrompt).StartsWith("Buy") && hub.TryInteract(worker), $"buying through its prompt: {PromptText(buyPrompt)}");
            yield return 1f;
            Check(WorkSiteTasks.Bought > bought0 && MobileParty.MainParty.ItemRoster.GetItemNumber(produce) == items1 + 1 && Hero.MainHero.Gold == gold1 - price,
                  $"bought: \"{WorkSiteTasks.LastReward}\"; gold {gold1} -> {Hero.MainHero.Gold} (price {price})");

            // The switch off: the activity is gone.
            BattleSettings.Override("alive_work_tasks", "0");
            yield return 1f;
            string off = hub.Prompt(worker);
            Check(off == null || (!off.Contains("Lend a hand") && !PromptText(off).StartsWith("Buy")), $"with alive_work_tasks=0 no work prompt: {(off == null ? "none" : PromptText(off))}");
            BattleSettings.Override("alive_work_tasks", "1");
            foreach (float s in Remount(horse)) yield return s;
        }
    }
}
