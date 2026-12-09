using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.TournamentGames;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>The Alive world's wave 2 tests (tools/design/ALIVE_WORLD.md 3.9, 4.14, 5.10, 6.11).</summary>
    public partial class AutoTestPlay
    {
        private Settlement StartTown() => Settlement.All.Where(s => s.IsTown).OrderBy(s => (LivingWorld.MapToScene(s.Position.ToVec2()) - _world.MainAgent.Position.AsVec2).LengthSquared).First();

        /// <summary>"play:jobs" (alive_jobs=1): each job made by a notable of the start town and taken (the native
        /// issue's quest), then done the physical way (the letter handed over, two bands beaten, a gate shift stood,
        /// a caravan followed) and paid; the gate shift walked off fails; the town's notice board lists the open issues
        /// and pins a giver on the map.</summary>
        private IEnumerable<float> JobsTest()
        {
            Pin("alive_jobs", TurnOn("alive_jobs"));
            Settlement town = StartTown();
            Record($"  {town.Name}: notables {string.Join(", ", town.Notables.Select(n => $"{n.Name} ({(n.IsMerchant ? "merchant" : n.IsGangLeader ? "gang" : n.IsArtisan ? "artisan" : "notable")}, issue {n.Issue?.GetType().Name ?? "none"})"))}");
            // The notables' own check first (native's OnCheckForIssue, what alive_jobs governs): the jobs below are then made directly,
            // so without this jobs_off passed -- run 20261107_180006.
            var offered = new List<string>();
            foreach (Hero n in town.Notables) JobsBehavior.OffersFor(n, (h, t, ok) => { if (ok) offered.Add($"{h.Name}: {t.Name}"); });
            Check(offered.Count > 0, $"the notables offer jobs by their own check: {(offered.Count > 0 ? string.Join(", ", offered) : "none")}");
            Hero merchant = town.Notables.FirstOrDefault(n => n.IsMerchant && n.Issue == null) ?? town.Notables.FirstOrDefault(n => n.IsMerchant);
            Hero other = town.Notables.FirstOrDefault(n => !n.IsMerchant && n.Issue == null) ?? town.Notables.FirstOrDefault(n => n != merchant);
            int gold0 = Hero.MainHero.Gold;

            // Courier.
            JobQuestBase q = Take(merchant, typeof(CourierJobIssue));
            if (q is CourierJobQuest cq)
            {
                cq.DeliverForTest();
                Check(cq.IsFinalized && JobsLog.Last.Contains("letter"), $"courier: a letter to {cq.Target?.Name} delivered: {JobsLog.Last}");
            }
            // Bandits.
            q = Take(other, typeof(BanditsJobIssue));
            if (q is BanditsJobQuest bq)
            {
                bq.Count(1);
                bool one = bq.IsOngoing;
                bq.Count(1);
                Check(one && bq.IsFinalized, $"bandit clearing: 2 bands beaten ({bq.Beaten}): {JobsLog.Last}");
            }
            // Gate duty: a shift stood, then one walked off.
            q = Take(other, typeof(GateDutyJobIssue));
            if (q is GateDutyJobQuest gq)
            {
                _world.MainAgent.TeleportToPosition(Ground(gq.Gate + new Vec2(3f, 3f)));
                yield return 1.5f;
                for (int h = 0; h < GateDutyJobQuest.ShiftHours; h++) gq.Tick();
                Check(gq.IsFinalized && gq.Hours >= GateDutyJobQuest.ShiftHours, $"gate duty: {gq.Hours} hours at the gate: {JobsLog.Last}");
            }
            q = Take(other, typeof(GateDutyJobIssue));
            if (q is GateDutyJobQuest gq2)
            {
                gq2.Tick();
                _world.MainAgent.TeleportToPosition(Ground(gq2.Gate + new Vec2(120f, 0f)));
                yield return 1.5f;
                int failed0 = JobsLog.Failed;
                gq2.Tick();
                Check(gq2.IsFinalized && JobsLog.Failed == failed0 + 1, $"gate duty walked off: {JobsLog.Last}");
            }
            // Caravan escort (a caravan in town, if any).
            MobileParty caravan = JobsBehavior.CaravanIn(town);
            if (caravan != null)
            {
                Hero owner = town.Notables.FirstOrDefault(n => n.IsMerchant && n.Issue == null && n != merchant) ?? merchant;
                q = Take(owner, typeof(EscortJobIssue));
                if (q is EscortJobQuest eq)
                {
                    eq.Tick();
                    Check(eq.IsOngoing, $"escort: with {eq.Caravan?.Name} to {eq.To?.Name}");
                    _world.MainAgent.TeleportToPosition(Ground(_world.MainAgent.Position.AsVec2 + new Vec2(2000f, 0f)));
                    yield return 2f;
                    for (int h = 0; h < EscortJobQuest.AwayHours + 2 && eq.IsOngoing; h++) eq.Tick();
                    Check(eq.IsFinalized, $"escort left behind: {JobsLog.Last}");
                }
            }
            else Record("  no caravan in town for the escort");
            Check(Hero.MainHero.Gold > gold0, $"paid: gold {gold0} -> {Hero.MainHero.Gold}; jobs done {JobsLog.Done}, failed {JobsLog.Failed}");

            // The notice board.
            NoticeBoards nb = NoticeBoards.Instance;
            if (nb != null && nb.PlaceForTest(town))
            {
                JobsBehavior.CreateForTest(town.Notables.FirstOrDefault(n => n.Issue == null) ?? other, typeof(BanditsJobIssue));
                int read0 = Audio.ActionSounds.Of("board_read"), take0 = Audio.ActionSounds.Of("board_take");
                nb.Read();
                yield return 1f;
                List<IssueBase> notices = NoticeBoards.Notices(town);
                Check(nb.LastNotices.Count > 0, $"the board at {town.Name}: {nb.LastNotices.Count} notices: {string.Join(" | ", nb.LastNotices)}");
                if (notices.Count > 0)
                {
                    InformationManager.HideInquiry();
                    int pins0 = WorldMap.TravelFamiliarityBehavior.Instance?.D.Pins.Count ?? 0;
                    nb.Choose(notices[0]);
                    Check((WorldMap.TravelFamiliarityBehavior.Instance?.D.Pins.Count ?? 0) > pins0, $"a notice taken: {nb.LastChosen}, pinned on the map");
                }
                SoundCheck("the board read turns a page", Audio.ActionSounds.Of("board_read") - read0);
                if (notices.Count > 0) SoundCheck("a notice taken sounds the quest chime", Audio.ActionSounds.Of("board_take") - take0);
            }
            else Fail("the notice board was not placed");
            BattleSettings.Override("alive_jobs", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>action_sounds (D108): with it on, the action must have made its sound; off, the count is only recorded.</summary>
        private void SoundCheck(string what, int made)
        {
            if (Audio.ActionSounds.Enabled) Check(made > 0, $"{what} (action_sounds: {made})");
            else Record($"  ({what}: action_sounds off, {made} made)");
        }

        private JobQuestBase Take(Hero giver, Type type)
        {
            if (giver == null) { Fail($"no giver for {type.Name}"); return null; }
            giver.Issue?.CompleteIssueWithCancel();
            IssueBase issue = JobsBehavior.CreateForTest(giver, type);
            if (issue == null || issue.GetType() != type) { Fail($"{type.Name}: not created for {giver.Name} ({issue?.GetType().Name})"); return null; }
            if (!issue.StartIssueWithQuest() || !(issue.IssueQuest is JobQuestBase q)) { Fail($"{type.Name}: the quest did not start"); return null; }
            if (!Campaign.Current.QuestManager.Quests.Contains(q) && !q.IsFinalized) q.StartQuest();
            Record($"  [{type.Name}] {giver.Name}: \"{issue.IssueBriefByIssueGiver}\" -> {q.Title} ({q.RewardGold} denars)");
            return q;
        }

        /// <summary>"play:brawl" (alive_tavern=1): in the start town's tavern a patron has his own lines; the insult
        /// starts a fist fight (weapons off, nobody dies); a beaten patron loses it (renown +1); weapons and teams are back;
        /// a second brawl runs out and the watch breaks it up. Where the tavern is shut (interiors_closed, as shipped) with
        /// alive_tavern_yard, the patrons are the drinkers at the table before its door, and the brawl is fought in the yard
        /// (vc15 and vc16 failed "not into the tavern": the word still walked into a room the shipped town no longer loads).</summary>
        private IEnumerable<float> BrawlTest()
        {
            Pin("alive_tavern", TurnOn("alive_tavern"));
            Settlement town = StartTown();
            foreach (float w in OnFoot()) yield return w;
            bool shut = Interiors.Interiors.IsClosedRoom(town.StringId, "tavern");
            TavernLife tl = TavernLife.Instance;
            Record($"  {town.Name}'s tavern: {(shut ? "shut: the brawl is at the drinkers' table before its door" : "open: the brawl is in its room")} " +
                   $"(interiors_closed {(BattleSettings.InteriorsClosed ? 1 : 0)}, alive_tavern_yard {(BattleSettings.AliveTavernYard ? 1 : 0)})");
            Agent me = _world.MainAgent;
            Agent patron = null;
            if (shut)
            {
                var door = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
                if (!BattleSettings.AliveTavernYard || tl == null || !door.HasValue) { Fail($"the tavern is shut and has no yard (alive_tavern_yard {(BattleSettings.AliveTavernYard ? 1 : 0)}, door {door.HasValue})"); yield break; }
                // At the drinkers' hour, before the shut door, as a player walks up to it.
                CampaignTicker.ForcedHour = 19f;
                _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
                yield return 3f;
                Vec2 o = door.Value.Outward.LengthSquared > 1e-4f ? door.Value.Outward.Normalized() : new Vec2(0f, 1f);
                Vec3 d = door.Value.Door;
                Vec2 from = d.AsVec2 + o * 5f;
                _world.MainAgent.TeleportToPosition(new Vec3(from.x, from.y, d.z + 0.3f));
                Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
                for (int i = 0; i < 30 && presence != null && presence.Inside != town; i++) yield return 1f;
                for (int i = 0; i < 120 && People.SettlementPeople.Instance?.CastIn != true; i++) yield return 0.5f;
                for (int i = 0; i < 40 && !(tl.YardOpen && tl.YardDrinkers.Count > 0); i++) yield return 0.5f;
                Record($"  the yard: {tl.LastReport}");
                if (!(tl.YardOpen && tl.YardDrinkers.Count > 0)) { Fail("no drinkers at the table before the shut door"); CampaignTicker.ForcedHour = -1f; yield break; }
                yield return 3f;   // (they settle on their chairs)
                me = _world.MainAgent;
                patron = tl.YardDrinkers.FirstOrDefault(a => a.IsActive());
            }
            else
            {
                for (int i = 0; i < 60 && !Interiors.Interiors.IsReady(town.StringId, "tavern"); i++) yield return 1f;
                Interiors.Interiors.Enter(town.StringId, "tavern");
                for (int i = 0; i < 40 && !(Interiors.Interiors.IsInside && Interiors.Interiors.Current?.LocationId == "tavern"); i++) yield return 0.5f;
                if (!Interiors.Interiors.IsInside) { Fail("not into the tavern"); yield break; }
                yield return 3f;
                me = _world.MainAgent;
                for (int i = 0; i < 40 && patron == null; i++)   // the cast follows the visit once it has streamed in (SettlementPeople)
                {
                    patron = _world.Agents.Where(a => TavernBrawl.IsPatron(a) && (a.Position - me.Position).Length < 40f).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                    if (patron == null) yield return 1f;
                }
            }
            if (patron == null) { Fail(shut ? "no drinker to insult at the yard's table" : "no patron in the tavern"); CampaignTicker.ForcedHour = -1f; yield break; }
            var gear = new MissionEquipment();
            gear.FillFrom(me.Equipment);
            Team team0 = me.Team;
            // The talk: the insult.
            me.TeleportToPosition(patron.Position + (me.Position - patron.Position).NormalizedCopy() * 1.5f);
            yield return 1f;
            if (Conversation.OpenWorldConversations.Instance.StartTalk(patron))
            {
                var cm = Campaign.Current.ConversationManager;
                yield return 1.5f;
                for (int step = 0; step < 6 && cm.IsConversationInProgress; step++)
                {
                    var options = cm.CurOptions ?? new List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption>();
                    if (options.Count == 0) { cm.ContinueConversation(); yield return 0.7f; continue; }
                    Record($"  [patron] {cm.CurrentSentenceText} | {string.Join(", ", options.Select(o => o.Id))}");
                    int pick = options.FindIndex(o => o.Id == "cwe_brawl_insult");
                    if (pick < 0) { Fail("no insult line"); cm.EndConversation(); break; }
                    cm.DoOption(pick);
                    yield return 0.8f;
                }
            }
            int start0 = Audio.ActionSounds.Of("brawl_start"), keeper0 = Audio.ActionSounds.Of("keeper"), crowd0 = Audio.ActionSounds.Of("crowd"), end0 = Audio.ActionSounds.Of("crowd_end");
            for (int i = 0; i < 10 && TavernBrawl.Brawls == 0; i++) yield return 0.5f;
            FistFights.Fight f = FistFights.Instance.Fights.LastOrDefault(x => !x.Over);
            bool unarmed = me.Equipment[EquipmentIndex.Weapon0].IsEmpty && me.Equipment[EquipmentIndex.Weapon1].IsEmpty;
            Check(f != null && unarmed && me.Team != team0, $"the brawl: {TavernBrawl.Brawls} started, the player unarmed {unarmed}, on the brawl team {me.Team != team0}");
            if (f != null)
            {
                yield return 3f;
                // The patron and those who took his side (alive_tavern_group_brawl: in Sargot's tavern in its building, 3 of the
                // room joined him -- run 20261107_162145 -- and the fight went on with him down).
                Record($"  the patron's side: {string.Join(", ", f.SideB.Select(a => a.Name))}; the player's: {string.Join(", ", f.SideA.Select(a => a.Name))}");
                foreach (Agent b in f.SideB.ToList()) FistFights.HitForTest(b, 0.2f);
                for (int i = 0; i < 10 && !f.Over; i++) yield return 0.5f;
                bool restored = Enumerable.Range(0, 4).All(i => (gear[(EquipmentIndex)i].Item?.StringId ?? "") == (me.Equipment[(EquipmentIndex)i].Item?.StringId ?? ""));
                Check(f.Over && f.Winner == 1 && TavernBrawl.Won > 0 && patron.IsActive() && restored && me.Team == team0,
                      $"the patron down: {TavernBrawl.LastOutcome}; he lives {patron.IsActive()}; weapons back {restored}; team back {me.Team == team0}");
                yield return 0.5f;   // (the end roar is made on the next tick)
                SoundCheck("the brawl starts with the room's cheer", Audio.ActionSounds.Of("brawl_start") - start0);
                SoundCheck("the brawl's end, a winner: the big cheer", Audio.ActionSounds.Of("crowd_end") - end0);
                Record($"  brawl sounds: keeper's yell {Audio.ActionSounds.Of("keeper") - keeper0} (0 if no keeper within 30 m), crowd roars while it lasted {Audio.ActionSounds.Of("crowd") - crowd0}");
            }
            // A second one, broken up by the watch.
            Agent other = (shut ? tl.YardDrinkers.FirstOrDefault(a => a != patron && a.IsActive()) : null)
                          ?? _world.Agents.Where(a => TavernBrawl.IsPatron(a) && a != patron && (a.Position - me.Position).Length < 40f).FirstOrDefault() ?? patron;
            FistFights.Fight f2 = TavernBrawl.Start(other);
            if (f2 != null)
            {
                f2.MaxSeconds = 3f;
                for (int i = 0; i < 12 && !f2.Over; i++) yield return 0.5f;
                Check(f2.Over && f2.Winner == 0, $"broken up by the watch: {TavernBrawl.LastOutcome}");
            }
            if (!shut) Interiors.Interiors.Exit();
            CampaignTicker.ForcedHour = -1f;
            yield return 3f;
            BattleSettings.Override("alive_tavern", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>"play:discover" (alive_places=1): the nearest ruin found on walking up (lore, the map's mark), not
        /// twice; its cache searched once; a shrine prayed at once a day (+3 morale); a lookout pencils the places
        /// round it.</summary>
        private IEnumerable<float> DiscoverTest()
        {
            BattleSettings.Override("alive_places", "1");
            Places p = Places.Instance;
            PlacesBehavior pb = PlacesBehavior.Instance;
            if (p == null || pb == null) { Fail("Places MISSING"); yield break; }
            Record($"  places: {Places.All.Count} ({string.Join(", ", Places.All.GroupBy(x => x.Class).Select(g => $"{g.Count()} {g.Key}"))})");
            Vec2 here = _world.MainAgent.Position.AsVec2;
            foreach (float w in OnFoot()) yield return w;
            // A ruin.
            Places.Place ruin = Places.Nearest(here, "ruin");
            if (ruin != null)
            {
                pb.ForgetForTest(ruin.Id);
                int found0 = p.Found;
                _world.MainAgent.TeleportToPosition(Ground(ruin.At + new Vec2(ruin.Radius + 5f, 0f)));
                for (int i = 0; i < 12 && p.Found == found0; i++) yield return 0.5f;
                Check(pb.IsFound(ruin.Id) && p.Found == found0 + 1, $"found the {ruin.Name} ({(ruin.At - here).Length:F0} m away): \"{p.LastLore}\"");
                yield return 3f;
                Check(p.Found == found0 + 1, "a second look does not find it again");
                int gold0 = Hero.MainHero.Gold;
                string first = p.Search(ruin), second = p.Search(ruin);
                Check(Hero.MainHero.Gold > gold0 && second.Contains("Nothing"), $"its cache: \"{first}\"; again: \"{second}\"");
                Check(p.Point != null && p.PointPlace == ruin, $"the search point at the ruin ({p.Point != null})");
                int marks = 0;
                foreach (var prov in WorldMap.WorldMapState.Providers) if (WorldMap.WorldMapState.Sheet != null) marks += prov(WorldMap.WorldMapState.Sheet).Count();
                Record($"  map marks from places: {marks} (sheet loaded {WorldMap.WorldMapState.Sheet != null})");
            }
            else Fail("no ruin");
            // A shrine.
            Places.Place shrine = Places.Nearest(here, "shrine");
            if (shrine != null)
            {
                pb.ForgetForTest(shrine.Id);
                _world.MainAgent.TeleportToPosition(Ground(shrine.At + new Vec2(shrine.Radius + 3f, 0f)));
                for (int i = 0; i < 12 && !pb.IsFound(shrine.Id); i++) yield return 0.5f;
                float morale0 = MobileParty.MainParty.RecentEventsMorale;
                bool once = p.Pray(shrine), twice = p.Pray(shrine);
                Check(pb.IsFound(shrine.Id) && once && !twice && MobileParty.MainParty.RecentEventsMorale >= morale0 + 3f, $"prayed at the {shrine.Name}: morale {morale0:F0} -> {MobileParty.MainParty.RecentEventsMorale:F0}; again the same day {twice}");
            }
            // A lookout.
            Places.Place look = Places.Nearest(here, "lookout");
            if (look != null)
            {
                pb.ForgetForTest(look.Id);
                int pencilled0 = p.Pencilled, heard0 = pb.HeardCount;
                _world.MainAgent.TeleportToPosition(Ground(look.At));
                for (int i = 0; i < 12 && !pb.IsFound(look.Id); i++) yield return 0.5f;
                Check(pb.IsFound(look.Id), $"the lookout {look.Name}: {p.Pencilled - pencilled0} places pencilled ({pb.HeardCount} heard of)");
            }
            BattleSettings.Override("alive_places", "0");
            Check(WorldRunning(), "world running");
        }

        /// <summary>"play:contests" (alive_contests=1, a tournament forced at the start town): the herald on the field;
        /// archery scored and paid, the player's weapons back; a race round the flags in order; a wrestling bracket of
        /// fist bouts to a winner, nobody killed.</summary>
        private IEnumerable<float> ContestsTest()
        {
            BattleSettings.Override("alive_contests", "1");
            Contests c = Contests.Instance;
            if (c == null) { Fail("Contests MISSING"); yield break; }
            Settlement town = StartTown();
            if (!town.Town.HasTournament)
            {
                TournamentGame game = Campaign.Current.Models.TournamentModel.CreateTournament(town.Town);
                Campaign.Current.TournamentManager.AddTournament(game);
            }
            Record($"  {town.Name} holds a tournament: {town.Town.HasTournament}");
            foreach (float w in OnFoot()) yield return w;
            _world.MainAgent.TeleportToPosition(Ground(LivingWorld.MapToScene(town.GatePosition.ToVec2())));
            for (int i = 0; i < 12 && c.Herald == null; i++) yield return 0.5f;
            Check(c.Herald != null && c.Town == town, $"the herald on the field at {c.Town?.Name}");
            if (c.Herald == null) yield break;
            _world.MainAgent.TeleportToPosition(Ground(c.FieldAt + new Vec2(3f, 0f)));
            yield return 1.5f;

            // Archery.
            var gear = new MissionEquipment();
            gear.FillFrom(_world.MainAgent.Equipment);
            Check(c.StartArchery(), "archery: the butts laid out, the contest bow in hand");
            yield return 1f;
            Record($"  the player holds {_world.MainAgent.Equipment[EquipmentIndex.Weapon0].Item?.Name} and {_world.MainAgent.Equipment[EquipmentIndex.Weapon1].Item?.Name} x{_world.MainAgent.Equipment[EquipmentIndex.Weapon1].Amount}");
            for (int i = 0; i < 10; i++) c.ScoreHitForTest(i % 5, 10);
            c.FinishArchery();
            yield return 1f;
            Check(c.ArcheryBoard.Count > 1 && c.PlayerWeaponsRestored(gear), $"archery: {string.Join(", ", c.ArcheryBoard.Select(x => $"{x.Name} {x.Score}"))}; {c.LastResult}; weapons back {c.PlayerWeaponsRestored(gear)}");

            // The race.
            Check(c.StartRace(), $"the race: {c.Checkpoints.Count} checkpoints");
            if (c.Running == "race")
            {
                for (int i = 0; i < c.Checkpoints.Count + 2 && c.Running == "race"; i++)
                {
                    c.PassForTest();
                    yield return 1.5f;
                }
                for (int i = 0; i < 20 && c.Running == "race"; i++) yield return 1f;
                if (c.Running == "race") c.FinishRace();
                Check(c.FinishOrder.Contains("You") && c.PlayerCheckpoint == c.Checkpoints.Count, $"the race: order {string.Join(", ", c.FinishOrder)}; {c.LastResult}");
            }

            // Wrestling: every bout of the player's won by knocking the other down.
            _world.MainAgent.TeleportToPosition(Ground(c.FieldAt + new Vec2(3f, 0f)));
            yield return 1f;
            Check(c.StartWrestling(), "the wrestling bracket");
            for (int round = 0; round < 6 && c.Running == "wrestling"; round++)
            {
                for (int i = 0; i < 6 && c.Bout == null && c.Running == "wrestling"; i++) yield return 0.5f;
                FistFights.Fight bout = c.Bout;
                if (bout == null) break;
                yield return 2f;
                foreach (Agent a in bout.SideB) FistFights.HitForTest(a, 0.2f);
                for (int i = 0; i < 10 && !bout.Over; i++) yield return 0.5f;
            }
            for (int i = 0; i < 6 && c.Running == "wrestling"; i++) yield return 0.5f;
            Check(c.Running == null && c.LastResult.Contains("wrestling"), $"wrestling: {string.Join("; ", c.BracketLog)}; {c.LastResult}");
            BattleSettings.Override("alive_contests", "0");
            yield return 4f;
            Check(c.Herald == null && WorldRunning(), "switched off: the field cleared; world running");
        }
    }
}
