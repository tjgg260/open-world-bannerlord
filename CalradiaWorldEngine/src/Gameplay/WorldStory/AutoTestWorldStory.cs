using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>
    /// The world story's test words, as a new campaign's "livingnew &lt;town&gt; 1 story:soak,quests,save" (world_story is on for the run whatever battle_settings.txt says; no save of the user's is touched;
    /// story:save makes and deletes its own):
    /// <list type="bullet">
    /// <item><b>soak</b>: campaign time run on inside the world mission, many campaign ticks to a frame (the same three calls as CampaignTicker), story_days=N campaign days or
    /// story_wall=S real seconds; the player out of it. Writes the campaign's chronicle out to read, and the count of what politics happened, by year. PASS: no tick threw, daily ticks kept coming,
    /// the map neither emptied nor went to one realm, the chronicle has lines, a job arose. Time here runs far above the player's pace: fine for what the campaign's numbers do,
    /// no evidence about frames, or about what the men on the ground look like.</item>
    /// <item><b>quests</b>: each template offered, taken and finished through its own consequences, with the world pulled out from under it: a target killed, a town changing hands,
    /// a town fed, a rebel clan destroyed. The conversation lines themselves are not walked.</item>
    /// <item><b>save</b>: a save with the chronicle and a quest in it, loaded with the switch off: nothing throws, the chronicle is still there, the quest closes itself.</item>
    /// </list>
    /// Results go to autotest_result.txt, ending "AUTOTEST DONE".
    /// </summary>
    public sealed partial class AutoTestWorldStory
    {
        public static AutoTestWorldStory Current { get; private set; }

        public static bool Requested => AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("story:"));

        private static readonly MethodInfo RealTick = typeof(Campaign).GetMethod("RealTick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo TickRest = typeof(Campaign).GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
        private static readonly MethodInfo LateAITick = typeof(Campaign).GetMethod("LateAITick", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>One step of test time: small enough that a party moves no further in it than a slow frame at the map's fast speed would take it.</summary>
        private const float StepSeconds = 0.25f;
        private const double FrameBudgetMs = 25.0;

        private readonly List<string> _results = new List<string>();
        private readonly Dictionary<string, bool> _verdicts = new Dictionary<string, bool>();
        private readonly IEnumerator<float> _script;
        private bool _failed;
        private float _t, _waitUntil;
        private bool _soaking;
        private int _steps, _stepFailures;
        private double _heldSeconds;

        public static void Create(Mission world)
        {
            if (!Requested || Current != null) return;
            Current = new AutoTestWorldStory();
        }

        private AutoTestWorldStory()
        {
            _script = Run().GetEnumerator();
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("story test: " + line);
            try { File.WriteAllLines(System.IO.Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results); }
            catch (IOException) { }
        }

        private void Check(bool ok, string what)
        {
            Record($"  {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) _failed = true;
        }

        /// <summary>From the application tick.</summary>
        public void Tick(float dt)
        {
            _t += dt;
            if (_soaking) SoakFrame(dt);
            if (_t < _waitUntil) return;
            try
            {
                if (_script.MoveNext()) _waitUntil = _t + _script.Current;
                else Current = null;
            }
            catch (Exception e)
            {
                Record($"  CRASH {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Record("STORY FAIL");
                Quit();
            }
        }

        private void Quit()
        {
            Record("AUTOTEST DONE");
            GameplayPatches.AllowEndOpenWorld = true;
            Current = null;
            Utilities.QuitGame();
        }

        private IEnumerable<float> Run()
        {
            string[] words = AutoTest.Arguments.First(a => a.StartsWith("story:")).Substring(6).Split(',').Select(w => w.Trim()).Where(w => w.Length > 0).ToArray();
            BattleSettings.Override("world_story", "1");
            Record($"world story test: {string.Join(", ", words)}, on {Mission.Current?.SceneName}");
            for (int i = 0; i < 240 && !(Mission.Current?.MainAgent != null && OpenWorldCampaignContext.Current != null); i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.Current != null && Mission.Current?.MainAgent != null, "the world is up");
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(100000f));
            Check(WorldStoryBehavior.Instance != null, $"the behaviour is registered; politics: {WorldStoryBehavior.Instance?.Politics.Name}, sources: {WorldStoryBehavior.Instance?.SourcesNow}");
            foreach (string w in words)
            {
                _failed = false;
                IEnumerable<float> steps;
                switch (w)
                {
                    case "soak": steps = Soak(); break;
                    case "quests": steps = Quests(); break;
                    case "save": steps = SaveRoundTrip(); break;
                    case "claims": steps = Claims(); break;
                    default: Check(false, "unknown word " + w); steps = Enumerable.Empty<float>(); break;
                }
                foreach (float s in steps) yield return s;
                _verdicts[w] = !_failed;
                Record($"{(_failed ? "FAIL" : "PASS")} {w}");
            }
            foreach (string auto in SaveService.TestAutoSaves.ToList())
            {
                bool gone = MBSaveLoad.DeleteSaveGame(auto) || !MBSaveLoad.IsSaveGameFileExists(auto);
                Record($"  test autosave {auto} deleted {gone}");
            }
            Record($"summary: {string.Join(", ", _verdicts.Select(kv => $"{kv.Key} {(kv.Value ? "PASS" : "FAIL")}"))}; systems stopped by the guard: {string.Join(", ", SystemGuard.Stopped)}");
            Record(_verdicts.Count > 0 && _verdicts.Values.All(v => v) ? "STORY PASS" : "STORY FAIL");
            Quit();
        }

        private static float Arg(string key, float fallback)
        {
            string a = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith(key + "="));
            return a != null && float.TryParse(a.Substring(key.Length + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        // ---------------------------------------------------------------- soak

        /// <summary>Extra campaign steps this frame, within a budget: the world is still drawn, more slowly. A wait (time held) is not stepped through; it must clear by itself.</summary>
        private void SoakFrame(float dt)
        {
            Campaign c = Campaign.Current;
            if (c == null || !(Game.Current?.GameStateManager?.ActiveState is MissionState)) return;
            if (c.TimeControlMode == CampaignTimeControlMode.Stop || OpenWorldCampaignContext.Current?.TimeHeld == true)
            {
                _heldSeconds += dt;
                return;
            }
            // Not between the open world's own RealTick and its Tick (campaign_tick_split): a soak step there leaves that Tick
            // after the soak's Tick with no RealTick between, and the campaign's leaving list is replayed (tracker row 43:
            // NullReferenceException in LeaveSettlementAction.ApplyForParty every other frame, run 20261115_163047).
            if (Mission.Current?.GetMissionBehavior<CampaignTicker>()?.RestDue == true) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed.TotalMilliseconds < FrameBudgetMs)
            {
                try
                {
                    RealTick.Invoke(c, new object[] { StepSeconds });
                    TickRest.Invoke(c, null);
                    LateAITick?.Invoke(null, null);
                    _steps++;
                }
                catch (Exception e)
                {
                    Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    if (++_stepFailures <= 5) Record($"  a campaign step threw: {inner.GetType().Name}: {inner.Message}\n{inner.StackTrace}");
                    return;
                }
            }
        }

        private static string MapLine()
        {
            List<Kingdom> alive = Kingdom.All.Where(k => !k.IsEliminated).ToList();
            int forts = Settlement.All.Count(s => s.IsFortification);
            return $"{alive.Count} realms; " + string.Join(", ", alive.OrderByDescending(k => k.Fiefs.Count).Select(k => $"{k.Name} {k.Fiefs.Count}")) + $" (of {forts} fortifications)";
        }

        private IEnumerable<float> Soak()
        {
            float days = Arg("story_days", 168f), wall = Arg("story_wall", 780f);
            bool claims = Arg("claims", 1f) != 0f;   // (claims=0: vanilla's politics alone, the baseline)
            BattleSettings.Override("world_story_claims", claims ? "1" : "0");
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            double start = CampaignTime.Now.ToDays;
            int startDaily = story.DailyTicks, startHourly = story.HourlyTicks;
            int realmsAtStart = Kingdom.All.Count(k => !k.IsEliminated);
            Record($"  soak: {days} campaign days, at most {wall} real s. Start: {CampaignTime.Now}; {MapLine()}");
            float t0 = _t;
            double nextLine = start + 14;
            _soaking = true;
            while (CampaignTime.Now.ToDays - start < days && _t - t0 < wall && _stepFailures == 0)
            {
                if (CampaignTime.Now.ToDays >= nextLine)
                {
                    nextLine += 14;
                    Record($"  day {CampaignTime.Now.ToDays - start:F0} (+{_t - t0:F0} s, {_steps} steps, time held {_heldSeconds:F0} s): {MapLine()}; chronicle {story.Data.Entries.Count} lines, jobs offered {ArisingDirector.Offered}, standing {ArisingDirector.Standing()}");
                }
                yield return 0.5f;
            }
            _soaking = false;
            story.Drain();
            double ran = CampaignTime.Now.ToDays - start;
            Record($"  ran {ran:F1} campaign days in {_t - t0:F0} real s ({_steps} steps), time held {_heldSeconds:F0} s. End: {CampaignTime.Now}; {MapLine()}");
            foreach (string key in story.Data.Counts.Keys.Where(k => k.Contains(':')).OrderBy(k => k.Substring(k.IndexOf(':'))).ThenBy(k => k)) Record($"  counted {key}: {story.Data.Counts[key]}");
            int ruling = Count(story, "RulerDied") + Count(story, "SuccessionDecided") + Count(story, "RulingHouseChanged");
            double years = Math.Max(0.01, ran / CampaignTime.DaysInYear);
            Record($"  political change per campaign year: rulers dead or changed {ruling / years:F1}, risings {Count(story, "RebellionRose") / years:F1}, realms born {Count(story, "KingdomRose") / years:F1}, realms fallen {Count(story, "KingdomFell") / years:F1}, " +
                   $"houses changing realm {(Count(story, "ClanDefected") + Count(story, "ClanJoined") + Count(story, "ClanLeft")) / years:F1}, towns taken {Count(story, "TownTaken") / years:F1}, sacks {Count(story, "TownSacked") / years:F1}, hungry towns {Count(story, "TownStarving") / years:F1}");
            Record("  ----- the chronicle -----");
            foreach (ChronicleEntry x in story.Data.Entries) Record($"  {Chronicle.Date(x.Hours)}: {x.Text}");
            Record("  ----- end of the chronicle -----");
            if (claims) ClaimTargetsReport(story, ran);
            Check(_stepFailures == 0, $"no campaign step threw ({_stepFailures})");
            Check(story.Failures == 0, $"the story caught nothing of its own ({story.Failures})");
            Check(story.DailyTicks - startDaily >= Math.Floor(ran) - 1, $"daily ticks kept coming: {story.DailyTicks - startDaily} in {ran:F1} days");
            Check(story.HourlyTicks - startHourly >= (ran - 1) * 24, $"hourly ticks kept coming: {story.HourlyTicks - startHourly}");
            Check(ran >= Math.Min(days, 28f), $"the campaign got on with it: {ran:F1} days");
            int alive = Kingdom.All.Count(k => !k.IsEliminated);
            int forts = Settlement.All.Count(s => s.IsFortification);
            int biggest = Kingdom.All.Where(k => !k.IsEliminated).Select(k => k.Fiefs.Count).DefaultIfEmpty(0).Max();
            Check(alive >= 3, $"the map has not collapsed: {alive} realms of {realmsAtStart}");
            Check(biggest <= forts * 0.6f, $"no realm has swallowed the map: the largest holds {biggest} of {forts}");
            Check(story.Data.Entries.Count >= ran / 10.0, $"the chronicle has lines: {story.Data.Entries.Count} in {ran:F0} days");
            Check(ArisingDirector.Offered >= 1, $"a job arose: {ArisingDirector.Offered} offered, last: {ArisingDirector.LastOffer}");
            Record($"  facts added {WorldReach.FactsAdded}, linked to native's {WorldReach.FactsLinked}, proclaimed {WorldReach.Proclaimed}, dust {WorldReach.Dust}");
        }

        private static int Count(WorldStoryBehavior story, string key) => story.Data.Counts.TryGetValue(key, out int n) ? n : 0;

        // ---------------------------------------------------------------- quests

        private static Hero ClanLord(Kingdom k, Clan not) => k.Clans.Where(c => c != not && !c.IsEliminated && !c.IsUnderMercenaryService).Select(c => c.Leader).FirstOrDefault(h => h != null && h.IsAlive && h != Hero.MainHero);

        /// <summary>The job on its notable, taken the way the conversation takes it. Null, and a failed check, when it could not be.</summary>
        private ArisingQuest Take(Opening o, string name)
        {
            bool offered = ArisingDirector.Offer(o, out string why);
            Check(offered, $"{name}: offered ({why ?? ArisingDirector.LastOffer})");
            if (!offered) return null;
            ArisingIssue issue = Campaign.Current.IssueManager.Issues.Values.OfType<ArisingIssue>().LastOrDefault(i => i.IssueQuest == null && i.Case.Template == o.Template);
            Check(issue != null && issue.IssueStayAliveConditions(), $"{name}: the issue stands on {issue?.IssueOwner?.Name}: \"{issue?.Title}\" / \"{issue?.IssueBriefByIssueGiver}\"");
            if (issue == null) return null;
            bool started = Campaign.Current.IssueManager.StartIssueQuest(issue.IssueOwner);
            var q = issue.IssueQuest as ArisingQuest;
            Check(started && q != null, $"{name}: taken");
            q?.StartQuest();
            Check(q != null && !string.IsNullOrEmpty(q.NoteText()), $"{name}: the scroll's note: \"{q?.NoteText()}\"");
            return q;
        }

        private static Settlement TownOf(Kingdom k) => k.Settlements.FirstOrDefault(s => s.IsTown && !s.IsUnderSiege && s.Notables.Count(n => n.IsAlive && n.Issue == null) >= 2);

        private IEnumerable<float> Quests()
        {
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            StoryData d = story.Data;

            // Grain: a town goes hungry; it is fed by others while the player rides (the quest moves on, unpaid and unblamed); it goes hungry again, and the player brings it.
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && s.Notables.Count(n => n.IsAlive && n.Issue == null) >= 3).OrderBy(s => s.Position.DistanceSquared(MobileParty.MainParty.Position)).First();
            town.Town.FoodStocks = 0f;
            story.TestDaily();
            Check(d.Starving.Contains(town.StringId), $"{town.Name} is known to be hungry");
            Check(d.Entries.Any(x => x.Kind == WorldEventKind.TownStarving && x.Settlement == town.StringId), "the chronicle says so: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.TownStarving)?.Text);
            Check(WorldReach.Mood(d, town) != null, $"people there say so: \"{WorldReach.Mood(d, town)}\"");
            Opening grainOpen = d.Openings.FirstOrDefault(o => o.Template == ArisingTemplates.Grain && o.Subject == town.StringId);
            Check(grainOpen != null, "a job could arise from it");
            ArisingQuest q = grainOpen != null ? Take(grainOpen, "grain") : null;
            d.Openings.RemoveAll(o => o == grainOpen);
            if (q != null)
            {
                town.Town.FoodStocks = 50f;
                story.TestDaily();
                int was = ArisingQuest.MovedOn;
                q.Reconcile();
                Check(!q.IsOngoing && ArisingQuest.MovedOn == was + 1, $"the town fed by others: the quest moved on: \"{ArisingQuest.LastEnd}\"");
            }
            yield return 1f;
            Settlement town2 = Settlement.All.Where(s => s.IsTown && s != town && !s.IsUnderSiege && s.Notables.Count(n => n.IsAlive && n.Issue == null) >= 3).OrderBy(s => s.Position.DistanceSquared(MobileParty.MainParty.Position)).First();
            town2.Town.FoodStocks = 0f;
            story.TestDaily();
            grainOpen = d.Openings.FirstOrDefault(o => o.Template == ArisingTemplates.Grain && o.Subject == town2.StringId);
            q = grainOpen != null ? Take(grainOpen, "grain again") : null;
            d.Openings.RemoveAll(o => o == grainOpen);
            if (q != null)
            {
                ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>(ArisingTemplates.GrainId);
                MobileParty.MainParty.ItemRoster.AddToCounts(grain, q.Case.Amount);
                int gold = Hero.MainHero.Gold;
                q.GrainDelivered();
                Check(!q.IsOngoing && Hero.MainHero.Gold > gold && town2.Town.FoodStocks >= q.Case.Amount - 1, $"grain delivered: paid {Hero.MainHero.Gold - gold}, stocks {town2.Town.FoodStocks:F0}");
            }
            yield return 1f;

            // A letter in a realm: its target killed (someone else in the town takes the place), its giver's town changes hands (it carries on), then delivered.
            Kingdom realm = Kingdom.All.Where(k => !k.IsEliminated && k != Hero.MainHero.MapFaction).OrderByDescending(k => k.Fiefs.Count).First();
            var fake = new WorldEvent(WorldEventKind.ClanDefected, 1) { Detail = "test" }.WithClan(realm.Clans.First()).WithKingdom(realm).WithKingdom2(realm).At(NativeWorldEvents.RealmCentre(realm));
            Opening letter = ArisingTemplates.OpeningsFor(fake).First();
            q = Take(letter, "letter");
            if (q != null)
            {
                Hero target = Hero.Find(q.Case.Target);
                int recast = ArisingQuest.Recast;
                KillCharacterAction.ApplyByMurder(target, null, false);
                yield return 1f;
                q.Reconcile();
                Check(q.IsOngoing && ArisingQuest.Recast == recast + 1 && q.Case.Target != target.StringId, $"the target killed: the quest goes on to {q.Case.TargetName} at {q.Case.ThereName}");
                Settlement at = Hero.Find(q.Case.ReportTo)?.CurrentSettlement;
                Hero newLord = ClanLord(realm, at?.OwnerClan);
                if (at != null && newLord != null)
                {
                    ChangeOwnerOfSettlementAction.ApplyByDefault(newLord, at);
                    q.Reconcile();
                    Check(q.IsOngoing && q.Case.OwnerSeen == at.OwnerClan.StringId, $"the giver's town to {at.OwnerClan.Name}: the quest goes on");
                }
                q.LetterDelivered();
                Check(!q.IsOngoing, "delivered");
            }
            yield return 1f;

            // A native rising, the real one: it is told, it contests the realm, a letter hangs on it; the rebels destroyed, the letter has no more point.
            Settlement restless = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && s.MapFaction is Kingdom && s.MapFaction != Hero.MainHero.MapFaction && s.Town.GarrisonParty != null && MobileParty.MainParty.CurrentSettlement != s)
                .OrderByDescending(s => s.Position.DistanceSquared(MobileParty.MainParty.Position)).FirstOrDefault();
            Kingdom against = restless?.MapFaction as Kingdom;
            if (restless != null)
            {
                Campaign.Current.GetCampaignBehavior<RebellionsCampaignBehavior>().StartRebellionEvent(restless);
                yield return 1f;
                story.Drain();
                ChronicleEntry told = d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.RebellionRose);
                Check(told != null && told.Settlement == restless.StringId, $"the rising is in the chronicle: {told?.Text}");
                Clan rebels = restless.OwnerClan;
                Check(rebels.IsRebelClan && story.Politics.Contests().Any(c => c.Id == "rebels:" + rebels.StringId), $"it contests {against?.Name}; contests now: {string.Join("; ", story.Politics.Contests().Select(c => c.Id + " " + c.ChallengerName))}");
                Check(ProclamationsBehavior_Has(restless.StringId, told?.Text), "the realm's criers have it");
                Opening o = d.Openings.FirstOrDefault(x => x.Template == ArisingTemplates.Letter && x.Contest == "rebels:" + rebels.StringId);
                Check(o != null, "a letter could arise from it");
                q = o != null ? Take(o, "letter on the rising") : null;
                d.Openings.RemoveAll(x => x == o);
                if (q != null)
                {
                    DestroyClanAction.ApplyByFailedRebellion(rebels);
                    yield return 1f;
                    story.Drain();
                    q.Reconcile();
                    Check(!q.IsOngoing, $"the rebels destroyed: the letter moved on: \"{ArisingQuest.LastEnd}\"");
                }
                Check(!Kingdom.All.Any(k => k.IsEliminated && k == against), "the realm it rose against stands");
            }
            yield return 1f;

            // A count of a host.
            Kingdom host = Kingdom.All.FirstOrDefault(k => !k.IsEliminated && k.Armies.Count > 0 && k != Hero.MainHero.MapFaction && k.FactionsAtWarWith.OfType<Kingdom>().Any());
            if (host == null)
            {
                host = Kingdom.All.Where(k => !k.IsEliminated && k != Hero.MainHero.MapFaction).OrderByDescending(k => k.CurrentTotalStrength).First();
                Hero leader = host.Leader;
                if (leader?.PartyBelongedTo != null && host.Settlements.Count > 0 && leader.PartyBelongedTo.Army == null) host.CreateArmy(leader, host.Settlements[0], Army.ArmyTypes.Patrolling);
                story.Drain();
            }
            Army army = host.Armies.FirstOrDefault();
            if (army?.LeaderParty != null)
            {
                Kingdom foe = host.FactionsAtWarWith.OfType<Kingdom>().FirstOrDefault(k => !k.IsEliminated);
                if (foe == null) foe = Kingdom.All.First(k => !k.IsEliminated && k != host && k != Hero.MainHero.MapFaction);
                if (!host.IsAtWarWith(foe)) DeclareWarAction.ApplyByDefault(host, foe);
                Settlement near = foe.Settlements.FirstOrDefault(s => s.IsTown && s.Notables.Any(n => n.IsAlive && n.Issue == null));
                var mustered = new WorldEvent(WorldEventKind.ArmyMustered, 0) { Party = army.LeaderParty.StringId, Number = army.TotalManCount }.WithHero(army.ArmyOwner).WithKingdom(host).At(near != null ? near.Position.ToVec2() : army.LeaderParty.Position.ToVec2());
                Opening o = ArisingTemplates.OpeningsFor(mustered).First();
                q = Take(o, "muster");
                if (q != null)
                {
                    q.TestSeeHost(army.TotalManCount);
                    q.MusterReported();
                    Check(!q.IsOngoing, "counted and told");
                }
            }
            else Record("  (no army to count: skipped)");
            yield return 1f;

            // A witness to a lord's death (the event as the source writes it; nobody is killed for it).
            Kingdom land = Kingdom.All.First(k => !k.IsEliminated && k != Hero.MainHero.MapFaction);
            var fell = new WorldEvent(WorldEventKind.LordDied, 1) { Detail = "DiedInBattle" }.WithHero(ClanLord(land, null)).WithKingdom(land);
            Opening wo = ArisingTemplates.OpeningsFor(fell).First();
            q = Take(wo, "witness");
            if (q != null)
            {
                q.WitnessTold();
                Check(q.IsOngoing && q.Case.Stage == 1, $"told: \"{ArisingTemplates.Say("witness.n_ask", q.Case)}\"");
                q.WitnessReported();
                Check(!q.IsOngoing, "reported");
            }

            story.Drain();
            Check(d.Entries.Any(x => x.Kind == WorldEventKind.PlayerDeed), "the player's small part is in the chronicle: " + d.Entries.LastOrDefault(x => x.Kind == WorldEventKind.PlayerDeed)?.Text);
            Check(WorldReach.FactsAdded + WorldReach.FactsLinked > 0, $"news is on its way: {WorldReach.FactsAdded} facts of ours, {WorldReach.FactsLinked} of native's");
            Check(ArisingQuest.Finished >= 2, $"jobs finished {ArisingQuest.Finished}, moved on {ArisingQuest.MovedOn}, recast {ArisingQuest.Recast}");
            ChronicleBook.Open(0);
            Check(ChronicleBook.Opened >= 1 || ChronicleBook.Known(d).Count == 0, $"the book opens: {ChronicleBook.Known(d).Count} lines known of {d.Entries.Count}");
            InformationManager.HideInquiry();
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(d);
            StoryData back = Newtonsoft.Json.JsonConvert.DeserializeObject<StoryData>(json);
            Check(back != null && back.Entries.Count == d.Entries.Count && back.Starving.Count == d.Starving.Count, $"the state round-trips as JSON ({json.Length} characters)");
            foreach (ChronicleEntry x in d.Entries) Record($"  {Chronicle.Date(x.Hours)}: {x.Text}");
        }

        private static bool ProclamationsBehavior_Has(string settlement, string text) => text != null && Alive.ProclamationsBehavior.Pending.Any(p => p.Text == text);

        // ---------------------------------------------------------------- saves

        private IEnumerable<float> SaveRoundTrip()
        {
            WorldStoryBehavior story = WorldStoryBehavior.Instance;
            string name = "cwe_test_story_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            // A chronicle line and a quest in hand.
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && s.Notables.Count(n => n.IsAlive && n.Issue == null) >= 2).OrderBy(s => s.Position.DistanceSquared(MobileParty.MainParty.Position)).First();
            town.Town.FoodStocks = 0f;
            story.TestDaily();
            Opening o = story.Data.Openings.FirstOrDefault(x => x.Template == ArisingTemplates.Grain && x.Subject == town.StringId);
            ArisingQuest q = o != null ? Take(o, "grain to save") : null;
            string questId = q?.StringId;
            int lines = story.Data.Entries.Count;
            Check(lines > 0 && q != null, $"{lines} chronicle lines and quest {questId} to save");
            Check(SaveService.SaveAs(name), "saved as " + name);
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(MBSaveLoad.IsSaveGameFileExists(name), "the file is there");
            GameplayPatches.AllowEndOpenWorld = true;
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            BattleSettings.Override("world_story", "0");
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            Check(loaded != null && loaded.Successful, "loaded with the switch off");
            if (loaded == null || !loaded.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission?.MainAgent != null); i++) yield return 0.5f;
            yield return 5f;
            Check(OpenWorldCampaignContext.Current?.Mission?.MainAgent != null, "the world opened again");
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(100000f));
            story = WorldStoryBehavior.Instance;
            Check(story != null && story.Data.Entries.Count == lines, $"the chronicle came through, unread: {story?.Data.Entries.Count} lines");
            // An hour or two of campaign time at the test's scale: the quest notices the switch and closes itself.
            float scale = CampaignTicker.TimeScale;
            CampaignTicker.TimeScale = 8f;
            for (int i = 0; i < 120 && Campaign.Current.QuestManager.Quests.Any(x => x is ArisingQuest && x.IsOngoing); i++) yield return 0.5f;
            CampaignTicker.TimeScale = scale;
            Check(!Campaign.Current.QuestManager.Quests.Any(x => x is ArisingQuest && x.IsOngoing), "the quest closed itself with the switch off");
            BattleSettings.Override("world_story", "1");
            Check(MBSaveLoad.DeleteSaveGame(name) && !MBSaveLoad.IsSaveGameFileExists(name), $"test save {name} deleted");
        }
    }
}
