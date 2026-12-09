using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Wilderness;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_inn" (R-88, tools/design/ROADSIDE_INNS.md step 1; nothing pinned: the shipped settings, wilderness and
        /// alive_tavern_inns as launched): does a rider on an ordinary road find and use a roadside inn today, unforced? The inn nearest
        /// the start that stands within 150 m of a road; the rider is set 1,800 m back on that road and carried along it at a canter,
        /// looking where he rides (Glide). Nothing about the inn is called by the test: it is shown by the world's own poll, the
        /// keeper is talked to through the interaction hub (what the use key does), and the bed, the round and the news are chosen
        /// in the talk's own lines. Recorded: how far each of the table's inns lies from a road; how far off this one was first shown
        /// and who stood there; whether a line of sight reaches it at 300 m and 150 m (smoke and a tent from the saddle); when a
        /// "Talk" prompt first came; what the keeper's talk gave. Asserts: the inns load and a road passes one; it is shown before the
        /// rider is within 500 m, with its keeper and at least three people; the keeper's talk is offered; the news, a round (gold
        /// out, morale up) and the bed (the rest ran) all work. Pictures with "thingshots": the inn from the saddle at 300 m.
        /// Known to be missing today (the design's step 2): any telling of an inn from the saddle, and a building to enter.
        /// <para>With <paramref name="on"/> ("play:things_inn_on"; things_inn_on_off holds the three switches off and must fail at their checks) the same ride with</para>
        /// alive_inn_told, alive_inn_yard and alive_inn_meal on, and as well: the rider was told of an inn before he was near (100 m or more off);
        /// the yard has at least seven people; a hot meal is bought at the keeper (gold out, +1 morale, the march fatigue down).</summary>
        /// <summary>
        /// Stage for a word about a place, not about a bandit's chase (the bed at an inn, a watch over two other parties): hostile parties leave the player alone
        /// for its length (MobileParty.IgnoreByOtherPartiesTill, which CampRest.Threat also honours) and the player's talk or menu from an earlier word is closed. Put
        /// back when the word ends, however it ends. O4 run 20261116_035035: Sea Raiders 300 m from the inn made the bed "too close to make camp", then caught the player
        /// (a map conversation that stayed open and refused every rest of the next word: "Not while talking").
        /// </summary>
        private IEnumerable<float> Calm(IEnumerable<float> body, float hours = 6f)
        {
            CalmClose();
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.HoursFromNow(hours));
            Record($"  (hostile parties leave the player alone for this word: staged, {hours:F0} h)");
            try
            {
                foreach (float w in body) yield return w;
            }
            finally
            {
                MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Now);
                CalmClose();
            }
        }

        private void CalmClose()
        {
            ConversationManager cm = Campaign.Current?.ConversationManager;
            if (cm != null && cm.IsConversationInProgress) cm.EndConversation();
            if (Campaign.Current?.CurrentMenuContext != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
        }

        private IEnumerable<float> ThingsInn(bool on = false)
        {
            if (on) foreach (string k in new[] { "alive_inn_told", "alive_inn_yard", "alive_inn_meal", "alive_tavern_inn_extras" }) Pin(k, k == "alive_tavern_inn_extras" ? "1" : TurnOn(k));   // (the town lane's seam stays on in the held-off arm)   // (play:things_inn_on_off holds all three off)
            string scene = _world.SceneName;
            WildernessLife life = WildernessLife.Instance;
            InteractionHub hub = InteractionHub.Instance;
            if (life == null || hub == null) { Fail($"  FAIL a system is missing (wilderness life {life != null}, interaction hub {hub != null})"); yield break; }
            List<WildSite> inns = WildSites.All(scene).Where(s => s.Kind == "inn").ToList();
            RoadLines roads = RoadLines.Load(scene);
            Record($"  wilderness {(BattleSettings.Wilderness ? "on" : "OFF")}, alive_tavern_inns {(BattleSettings.AliveTavernInns ? "on" : "OFF")}; {inns.Count} inns in the table, {roads.Count} road lines");
            Check(BattleSettings.Wilderness && inns.Count > 0 && roads.Count > 0, $"the inns and the roads load ({inns.Count} inns, {roads.Count} road lines)");
            if (inns.Count == 0 || roads.Count == 0) yield break;

            // How far each inn lies from a road: can a rider on a road come on one at all.
            var near = new List<(WildSite Inn, int Road, float Along, float Dist)>();
            foreach (WildSite s in inns) if (roads.Nearest(s.At, 600f, out int r, out float a, out float d)) near.Add((s, r, a, d));
            Record($"  road distance of the {inns.Count} inns: within 30 m {near.Count(x => x.Dist <= 30f)}, within 100 m {near.Count(x => x.Dist <= 100f)}, " +
                   $"within 300 m {near.Count(x => x.Dist <= 300f)}, none within 600 m {inns.Count - near.Count}");
            Vec2 here = _world.MainAgent.Position.AsVec2;
            // An inn with at least a kilometre of road before it, so the ride can start well out (release run B 20261116_232114: the road behind the mansio was 218 m, the ride started
            // 209 m from the inn and "shown before he is within 500 m" could not pass); any inn within 150 m of a road if none has that.
            var pick = near.Where(x => x.Dist <= 150f && x.Along >= 1000f).OrderBy(x => (x.Inn.At - here).LengthSquared).FirstOrDefault();
            if (pick.Inn == null) pick = near.Where(x => x.Dist <= 150f).OrderByDescending(x => x.Along).ThenBy(x => (x.Inn.At - here).LengthSquared).FirstOrDefault();
            Check(pick.Inn != null, "an inn stands within 150 m of a road");
            if (pick.Inn == null) yield break;
            WildSite inn = pick.Inn;
            Record($"  the {inn.Template} ({inn.Id}), {pick.Dist:F0} m off road {pick.Road} at {pick.Along:F0} m along it, {(inn.At - here).Length:F0} m from the start; owner {inn.Owner?.Name} ({inn.Owner?.StringId})");

            // The ride: 1,800 m of the road before the inn to 300 m past it, along the road's own points.
            float from = Math.Max(0f, pick.Along - 1800f), to = Math.Min(roads.Length(pick.Road), pick.Along + 300f);
            var line = new List<Vec2>();
            for (float a = from; a <= to; a += 40f) line.Add(roads.PointAt(pick.Road, a, out Vec2 _));
            if (line.Count < 4) { Fail("  FAIL the road is too short to ride"); yield break; }
            CampaignTicker.ForcedHour = 10f;
            life.Refresh(inn.Id);   // (the inn may stand shown from an earlier word, built before the pins: the yard is built when it is shown)
            _world.MainAgent.TeleportToPosition(Ground(line[0]));
            yield return 5f;
            Agent horse = _world.MainAgent.MountAgent;
            Record($"  the ride starts {(line[0] - inn.At).Length:F0} m from the inn, mounted {_world.MainAgent.HasMount}");

            float firstShown = -1f;
            int shownPeople = 0;
            bool los300 = false, los150 = false, saw300 = false, saw150 = false;
            Func<float, bool> watch = metres =>
            {
                Agent me = _world.MainAgent;
                if (me == null) return true;
                float d = (me.Position.AsVec2 - inn.At).Length;
                WildernessLife.Live l = life.Shown.FirstOrDefault(x => x.Site == inn);
                if (l != null && firstShown < 0f) { firstShown = d; shownPeople = l.People.Count; }
                Vec3 eye = me.Position + new Vec3(0f, 0f, me.HasMount ? 2.4f : 1.6f);
                var target = new Vec3(inn.At.x, inn.At.y, _world.Scene.GetTerrainHeight(inn.At, true) + 2.5f);
                if (d < 300f && !saw300) { saw300 = true; los300 = Detection.LineOfSight(_world.Scene, eye, target); }
                if (d < 150f && !saw150) { saw150 = true; los150 = Detection.LineOfSight(_world.Scene, eye, target); }
                return d < metres;
            };
            foreach (float s in Glide(line, Canter, () => watch(300f), 400f, 1)) yield return s;
            Record($"  300 m out: shown first at {firstShown:F0} m ({shownPeople} people there then); a line of sight to its roof at 300 m: {los300}");
            foreach (float s in ThingsShots.Take("inn_from_saddle", inn.At, Record)) yield return s;
            foreach (float s in Glide(line, Canter, () => watch(Math.Max(22f, pick.Dist + 10f)), 120f, _glideLeg)) yield return s;   // (the road passes pick.Dist from the inn: 22 m was never reached, run 20261115_092233)
            Record($"  near the inn ({Math.Max(22f, pick.Dist + 10f):F0} m): a line of sight to its roof at 150 m: {los150}");
            float startAt = (line[0] - inn.At).Length;
            if (startAt >= 650f) Check(firstShown >= 500f, $"the inn is shown to a rider before he is within 500 m: first shown at {firstShown:F0} m");
            else Record($"  (the ride starts {startAt:F0} m from the inn: no inn within 150 m of a road has a kilometre of road before it, so \"shown before 500 m\" is not asserted; first shown at {firstShown:F0} m)");
            InnTelling told = InnTelling.Instance;
            Record($"  telling: {(told == null ? "no telling system" : told.Report)}; last: {told?.LastTold}");
            if (on) Check(told != null && told.Told > 0 && told.LastToldMetres >= 100f, $"a rider is told of an inn before he is near: {told?.LastToldId} at {told?.LastToldMetres:F0} m ('{told?.LastTold}')");

            WildernessLife.Live live = life.Shown.FirstOrDefault(x => x.Site == inn);
            Check(live != null, "the inn is shown as he rides up");
            if (live == null) { CampaignTicker.ForcedHour = -1f; yield break; }
            Agent keeper = live.People.FirstOrDefault(a => a != null && a.IsActive() && live.Slot.TryGetValue(a, out int sl) && sl == 0);
            int people = live.People.Count(a => a != null && a.IsActive());
            Record($"  at the inn: {people} people ({string.Join(", ", live.People.Where(a => a != null && a.IsActive()).Select(a => a.Name.ToString()))}), the keeper {keeper?.Name}; the yard: {TavernLife.Instance?.LastReport ?? "none set out"}");
            Check(keeper != null && people >= 3, $"the keeper and at least two others stand at the inn ({people} people, keeper {(keeper != null ? "there" : "missing")})");
            if (on) Check(people >= 7, $"the inn's yard has its cast: {people} people (five at the door, three more in the yard)");
            if (on)
            {
                for (int i = 0; i < 12 && !live.Adopted; i++) yield return 0.5f;
                Agent patron = live.People.FirstOrDefault(a => a != null && a.IsActive() && live.Slot.TryGetValue(a, out int sl) && sl >= 5);
                string patronPrompt = patron != null ? hub.Prompt(patron) : null;
                Check(live.Adopted && patron != null && Alive.TavernBrawl.IsPatron(patron), $"the yard's patrons are handed to the tavern things (adopted {live.Adopted}, a yard patron is a patron: {(patron != null && Alive.TavernBrawl.IsPatron(patron))}; its prompt now: '{patronPrompt ?? "none (not near him yet)"}')");
            }
            if (keeper == null) { CampaignTicker.ForcedHour = -1f; yield break; }

            // Down, and up to the keeper, as a player does; when the use key first offers "Talk".
            Agent me0 = _world.MainAgent;
            string prompt = hub.Prompt(keeper);
            float promptAt = prompt != null ? (me0.Position.AsVec2 - keeper.Position.AsVec2).Length : -1f;
            if (me0.HasMount) foreach (float s in MountTrace.Dismount(me0, Record)) yield return s;
            // On foot up to the keeper whatever the prompt says: the hub offers "Talk" at any distance (run 20261115_092233: offered at 288 m, the talk
            // started there and was ended by the conversation's own distance guard after the first answers).
            for (int i = 0; i < 30; i++)
            {
                Agent me = _world.MainAgent;
                Vec2 d = (keeper.Position.AsVec2 - me.Position.AsVec2);
                if (d.Length < 2.5f) break;
                foreach (float s in Glide(new List<Vec2> { keeper.Position.AsVec2 - d.Normalized() * 1.3f }, 3.5f, () => false, 6f)) yield return s;
            }
            prompt = hub.Prompt(keeper);
            promptAt = (_world.MainAgent.Position.AsVec2 - keeper.Position.AsVec2).Length;
            Check(prompt != null, $"the use key offers a talk with the keeper ('{prompt}', first offered {promptAt:F1} m from him)");
            if (prompt == null) { CampaignTicker.ForcedHour = -1f; yield break; }

            // The talk: the news, a round, then the bed (it ends the talk and runs after it closes).
            if (Hero.MainHero.Gold < 300) Hero.MainHero.ChangeHeroGold(500 - Hero.MainHero.Gold);   // (staged: so the round can be bought)
            int gold0 = Hero.MainHero.Gold, rounds0 = WildDialogue.Rounds, rests0 = WildDialogue.Rests;
            float morale0 = MobileParty.MainParty.RecentEventsMorale;
            var heard = new List<string>();
            string[] order = on ? new[] { "cwe_wild_inn_news", "cwe_wild_inn_meal", "cwe_wild_inn_drink", "cwe_wild_inn_rest" } : new[] { "cwe_wild_inn_news", "cwe_wild_inn_drink", "cwe_wild_inn_rest" };
            int meals0 = WildDialogue.Meals;
            float fatigue0 = Survival.SurvivalBehavior.Instance?.Fatigue ?? -1f;
            int next = 0;
            foreach (float s in RealTalk(keeper, o => { if (next < order.Length && o.Id == order[next]) { next++; return true; } return false; }, heard, 12)) yield return s;
            foreach (string h in heard) Record("  " + h);
            string news = WildDialogue.LastAnswer;
            for (int i = 0; i < 40 && WildDialogue.Rests == rests0; i++) yield return 0.5f;
            Check(news.Length > 0 && news != "Not tonight. Try the town.", $"the keeper gave news from the road: '{news}'");
            Check(WildDialogue.Rounds > rounds0 && Hero.MainHero.Gold < gold0 && MobileParty.MainParty.RecentEventsMorale > morale0,
                  $"a round for the men: gold {gold0} -> {Hero.MainHero.Gold}, morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1} ({WildDialogue.Rounds - rounds0} rounds)");
            Check(WildDialogue.Rests > rests0, $"a bed for the night: the rest ran ({WildDialogue.Rests - rests0})");
            if (on)
            {
                float fatigue1 = Survival.SurvivalBehavior.Instance?.Fatigue ?? -1f;
                Record($"  the meal: {WildDialogue.Meals - meals0} bought; march fatigue {fatigue0:F0} -> {fatigue1:F0} (the bed's rest runs too); morale {morale0:F1} -> {MobileParty.MainParty.RecentEventsMorale:F1} (the round +2, the meal +1)");
                Check(WildDialogue.Meals > meals0 && MobileParty.MainParty.RecentEventsMorale - morale0 >= 2.9f, $"a hot meal at the keeper: {WildDialogue.Meals - meals0} bought, morale up {MobileParty.MainParty.RecentEventsMorale - morale0:F1} in all (the round's 2 and the meal's 1)");
            }
            if (Campaign.Current.CurrentMenuContext != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
            yield return 2f;
            if (horse != null) foreach (float s in Remount(horse)) yield return s;
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
