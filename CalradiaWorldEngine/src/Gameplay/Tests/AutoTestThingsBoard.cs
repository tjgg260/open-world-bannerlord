using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:things_board" (VALLEY_RPG_PLAN.md item 1; launch with set:board_places=1 for the valley's board): the start town's notice board read as a
        /// player reads it: to the gate, the board's own prompt through the use key, the notices read. Nothing is forced but the hour (day, so the board is placed).
        /// With board_places: every notice whose giver lives elsewhere says how far and which way; the board carries sheets about real places of the land (each
        /// a standing row of the table, within the valley's reach); taking a sheet pencils its place on the map. Without the switch only the first two checks
        /// run, so this word also measures the board as the players have it.</summary>
        private IEnumerable<float> ThingsBoard()
        {
            NoticeBoards nb = NoticeBoards.Instance;
            InteractionHub hub = InteractionHub.Instance;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            if (nb == null || hub == null || fam == null) { Fail("a system is missing"); yield break; }
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;
            CampaignTicker.ForcedHour = 10f;
            Settlement town = StartTown();
            Record($"  board_places={(BattleSettings.BoardPlaces ? 1 : 0)}; the board of {town.Name}; the land's table {(LandMeetings.Table == null ? "MISSING" : LandMeetings.Table.Places.Count + " places")}");
            _world.MainAgent.TeleportToPosition(Ground(JobsBehavior.GateIn(town)));
            for (int i = 0; i < 40 && !(nb.Point != null && nb.Town == town); i++) yield return 1f;
            if (nb.Point == null || nb.Town != town) { Fail($"{town.Name}: no board came up by its gate in 40 s"); yield break; }
            _world.MainAgent.TeleportToPosition(nb.Point.GameEntity.GlobalPosition + new Vec3(0.8f, 0f, 0.2f));
            yield return 1f;
            string prompt = hub.Prompt(nb.Point);
            Check(prompt != null, $"the board's prompt by the use key: {prompt}");
            int reads = nb.Reads;
            int talks0 = BoardTalk.Talks, alone0 = BoardTalk.ReadAlone, taken0 = BoardTalk.Taken;
            hub.TryInteract(nb.Point);
            yield return 1.5f;
            if (BattleSettings.BoardTalk)
            {
                // board_talk (audit item 13): someone by the board reads it as a talk; the first sheet asked about, then "That's all".
                var cm = Campaign.Current.ConversationManager;
                var heardB = new List<string>();
                bool asked = false;
                for (int step = 0; step < 8 && cm.IsConversationInProgress; step++)
                {
                    var options = cm.CurOptions ?? new List<TaleWorlds.CampaignSystem.Conversation.ConversationSentenceOption>();
                    if (options.Count == 0) { heardB.Add(cm.CurrentSentenceText); cm.ContinueConversation(); yield return 0.7f; continue; }
                    heardB.Add($"{cm.CurrentSentenceText} | {string.Join(", ", options.Select(o => o.Id))}");
                    int pick = asked ? options.FindIndex(o => o.Id == "cwe_board_bye") : options.FindIndex(o => o.Id == "cwe_board_ask_0");
                    if (pick < 0) pick = options.Count - 1;
                    asked |= options[pick].Id == "cwe_board_ask_0";
                    cm.DoOption(pick);
                    yield return 0.8f;
                }
                if (cm.IsConversationInProgress) cm.EndConversation();
                foreach (string line in heardB.Take(4)) Record($"  [reader {BoardTalk.LastReader}] {line}");
                Check(BoardTalk.Talks > talks0 || BoardTalk.ReadAlone > alone0, $"board_talk: read by someone ({BoardTalk.Talks - talks0}, {BoardTalk.LastReader}) or alone ({BoardTalk.ReadAlone - alone0}); no popup");
                Check(BoardTalk.Talks > talks0, "board_talk: someone within 25 m read it (by day by the gate)");
                if (BoardTalk.Talks > talks0 && nb.LastNotices.Count > 0) Check(BoardTalk.Taken > taken0, $"board_talk: the sheet asked about was taken down ({nb.LastChosen})");
            }
            else InformationManager.HideInquiry();
            Check(nb.Reads == reads + 1, "the notices were read");
            foreach (string line in nb.LastNotices) Record($"  [board] {line}");
            if (BattleSettings.BoardValleyJobs && Gameplay.Start.WindowStart.Box != null)
            {
                // board_valley_jobs (D085): no posted native job names a place off the valley's land.
                List<IssueBase> posted = NoticeBoards.Notices(town);
                int off = posted.Count(i => !JobReachRules.Reachable(Gameplay.Start.WindowStart.Box, IssuePlaces.Of(i)));
                Check(off == 0, $"board_valley_jobs: {posted.Count} jobs posted, {off} naming a place off the land, {NoticeBoards.HeldBack} held back " +
                                $"({(NoticeBoards.HeldBack > 0 ? "the board says so: " + (nb.LastNotices.Any(n => n.Contains("beyond the valley's roads")) ? "yes" : "NO") : "none to say")})");
            }
            if (!BattleSettings.BoardPlaces) { CampaignTicker.ForcedHour = -1f; yield break; }

            // The way there on every notice whose giver lives in another place.
            List<IssueBase> issues = NoticeBoards.Notices(town);
            int elsewhere = 0, withWay = 0;
            for (int k = 0; k < issues.Count && k < nb.LastNotices.Count; k++)
            {
                Settlement at = issues[k].IssueOwner?.CurrentSettlement ?? issues[k].IssueOwner?.HomeSettlement;
                if (at == null || at == town) continue;
                elsewhere++;
                if (nb.LastNotices[k].Contains(" walk to the ") || nb.LastNotices[k].Contains("a stone's throw to the ")) withWay++;
            }
            Check(withWay == elsewhere, $"every notice whose giver lives elsewhere says how far and which way ({withWay} of {elsewhere}, {issues.Count} notices)");

            // The sheets: real places, standing, in reach.
            Check(nb.LastSheets.Count >= 1, $"the board carries sheets about places of the land: {nb.LastSheets.Count} ({string.Join("; ", nb.LastSheets.Select(PlaceRumours.Sheet))})");
            Vec2 home = LivingWorld.MapToScene(town.Position.ToVec2());
            foreach (PlaceLead l in nb.LastSheets)
            {
                LandPlace p = LandMeetings.Table?.Get(l.PlaceId);
                bool real = p != null && LandPlaceTable.Stands(p) && Math.Abs(p.X - l.X) < 0.5f && Math.Abs(p.Y - l.Y) < 0.5f;
                bool inReach = (new Vec2(l.X, l.Y) - home).Length <= PlaceRumours.Reach + 1f;
                Check(real && inReach, $"sheet {l.PlaceId} ({l.What}) is a standing row of the table, {l.Distance:F0} m away");
            }
            Check(nb.LastSheets.Select(l => l.Kind).Distinct().Count() == nb.LastSheets.Count, "one sheet of a kind");

            // Taking a sheet in (what choosing it on the inquiry calls): its place pencilled on the map.
            if (nb.LastSheets.Count > 0)
            {
                PlaceLead take = nb.LastSheets[0];
                int pins = fam.D.Pins.Count;
                nb.ChooseSheet(take);
                bool pinned = fam.D.Pins.Count == pins + 1 && Math.Abs(fam.D.Pins[fam.D.Pins.Count - 1].X - take.X) < 0.5f && Math.Abs(fam.D.Pins[fam.D.Pins.Count - 1].Y - take.Y) < 0.5f;
                Check(pinned && nb.LastChosen.Contains(take.PlaceId), $"the sheet's place is pencilled on the map: pins {pins} -> {fam.D.Pins.Count}; {nb.LastChosen}");
            }
            CampaignTicker.ForcedHour = -1f;
        }
    }
}
