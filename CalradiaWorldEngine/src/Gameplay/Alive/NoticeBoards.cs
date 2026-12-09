using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.WorldMap;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Notice boards (ALIVE_WORLD.md 3.4), behind battle_settings alive_jobs: a board by each town's gate, inside the
    /// wall (native has no notice board: a shop sign on its post stands in until the new asset), placed when the player
    /// comes within 400 m of the gate. "[F] Read the notices" lists, in the world's voice, the town's and its villages'
    /// open issues -- native ones (escort, outlaws, deliveries...) and our jobs (<see cref="JobsBehavior"/>) -- as a
    /// native multi-selection inquiry; choosing one pins its giver's settlement on the traveller's map and says where
    /// to find them. The issue itself is taken from the giver as native.
    /// </summary>
    public sealed class NoticeBoards : MissionLogic
    {
        public const float Near = 400f;
        public const string TimberBoard = "cwe_notice_board_timber";   // notice_board_timber (R-127 asset 8)

        public static NoticeBoards Instance => Mission.Current?.GetMissionBehavior<NoticeBoards>();

        private float _t, _next;
        private readonly List<GameEntity> _props = new List<GameEntity>();
        private AnimationPoint _point;

        public Settlement Town { get; private set; }
        public AnimationPoint Point => _point;
        public int Reads { get; private set; }
        public List<string> LastNotices { get; } = new List<string>();
        public string LastChosen { get; private set; } = "";

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 2f;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveJobs || me == null || Campaign.Current == null) { Clear(); return; }
                Vec2 p = me.Position.AsVec2;
                Settlement near = Town != null && (GateOf(Town) - p).Length < Near * 1.5f ? Town
                    : Settlement.All.Where(s => s.IsTown || (s.IsVillage && BattleSettings.AliveJobsBoardsMore)).OrderBy(s => (GateOf(s) - p).LengthSquared).FirstOrDefault(s => (GateOf(s) - p).Length < Near);
                if (near != Town) { Clear(); if (near != null) Place(near); }
            }
            catch (Exception e)
            {
                Log.Info($"notice boards: {e.GetType().Name}: {e.Message}");
                _next = _t + 30f;
            }
        }

        private static Vec2 GateOf(Settlement s) => JobsBehavior.GateIn(s);   // (alive_real_gate: the world's own gate)

        private void Place(Settlement town)
        {
            Vec2 gate = GateOf(town), centre = LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 inward = (centre - gate).Normalized();
            if (!inward.IsNonZero()) inward = new Vec2(1f, 0f);
            Vec2 side = inward.LeftVec();
            // Inside the gate, to one side of the way through.
            Vec2 at = gate + inward * 14f + side * 6f;
            Scene scene = Mission.Scene;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(-side.y, -side.x) - (float)Math.PI / 2f);
            f.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true));
            // notice_board_timber: our own board (RuntimeAssets, carpentry.py; its face is -y, toward the reader's point below).
            GameEntity timber = BattleSettings.NoticeBoardTimber ? Mission.GetMissionBehavior<CalradiaWorldEngine.Gameplay.World.CustomAssets>()?.SpawnAt(TimberBoard, f) : null;
            if (timber != null) _props.Add(timber);
            else foreach (string prefab in new[] { "shop_sign_base_a1", "shop_sign__a" })
            {
                GameEntity e = GameEntity.Instantiate(scene, prefab, f);
                if (e != null) _props.Add(e);
            }
            // The point the player reads from (a native wait-at-the-wall point, standing before the board).
            MatrixFrame pf = f;
            pf.origin += new Vec3(side.x, side.y, 0f) * 1.2f;
            GameEntity pe = GameEntity.Instantiate(scene, "sp_npc_wait_wall", pf);
            if (pe != null)
            {
                _props.Add(pe);
                _point = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(pe).FirstOrDefault();
            }
            Town = town;
            Log.Info($"notice boards: {town.Name}'s board at ({at.x:F0},{at.y:F0}), point {(_point != null)}");
        }

        private void Clear()
        {
            foreach (GameEntity e in _props) { try { e?.Remove(0); } catch (Exception) { } }
            _props.Clear();
            _point = null;
            Town = null;
        }

        protected override void OnEndMission() => Clear();

        // ---------------------------------------------------------------- reading

        /// <summary>The notices: the town's and its villages' open issues (not yet taken).</summary>
        public static List<IssueBase> Notices(Settlement town)
        {
            var places = new HashSet<Settlement> { town };
            if (town.IsTown) foreach (Village v in town.Town?.Villages ?? Enumerable.Empty<Village>()) places.Add(v.Settlement);
            var open = Campaign.Current.IssueManager.Issues.Values
                .Where(i => i != null && !i.IsSolvingWithQuest && !i.IsSolvingWithAlternative && !i.IsSolvingWithLordSolution && i.IssueOwner != null &&
                            (places.Contains(i.IssueOwner.CurrentSettlement) || places.Contains(i.IssueOwner.HomeSettlement)));
            HeldBack = 0;
            if (BattleSettings.BoardValleyJobs && Gameplay.Start.WindowStart.Box != null)
            {
                // board_valley_jobs (D085): a job that names a place off the valley's land is not posted; the board says so.
                Logic.WindowBox land = Gameplay.Start.WindowStart.Box;
                var posted = new List<IssueBase>();
                foreach (IssueBase i in open)
                {
                    bool reach;
                    try { reach = Logic.JobReachRules.Reachable(land, IssuePlaces.Of(i)); }
                    catch (Exception) { reach = true; }
                    if (reach) { if (posted.Count < 8) posted.Add(i); }
                    else HeldBack++;
                }
                return posted;
            }
            return open.Take(8).ToList();
        }

        /// <summary>board_valley_jobs: how many notices the last <see cref="Notices"/> held back for naming places off the valley's land.</summary>
        public static int HeldBack { get; private set; }

        internal static string Voice(IssueBase i, Settlement board = null)
        {
            Settlement at = i.IssueOwner.CurrentSettlement ?? i.IssueOwner.HomeSettlement;
            string where = at?.Name?.ToString() ?? "town";
            // board_places: how far and which way, from the board, in a countryman's words (the giver's own town or village, not the board's).
            string way = "";
            if (BattleSettings.BoardPlaces && board != null && at != null && at != board)
            {
                Vec2 d = LivingWorld.MapToScene(at.Position.ToVec2()) - LivingWorld.MapToScene(board.Position.ToVec2());
                way = $" ({CalradiaWorldEngine.Gameplay.Logic.LandWords.Where(d.x, d.y)})";
            }
            return $"{i.Title}: ask for {i.IssueOwner.Name} at {where}{way}.";
        }

        public void Read()
        {
            if (Town == null) return;
            Reads++;
            Audio.ActionSounds.BoardRead();   // (action_sounds, D108: a page turned)
            List<IssueBase> notices = Notices(Town);
            LastNotices.Clear();
            Settlement board = Town;
            LastNotices.AddRange(notices.Select(i => Voice(i, board)));
            string held = Logic.JobReachRules.HeldBackLine(HeldBack);
            if (held != null) LastNotices.Add(held);
            List<string> extra = BattleSettings.AliveJobsBoardsMore ? More(Town) : new List<string>();
            LastNotices.AddRange(extra);
            // board_places: sheets about places of the land (somewhere to stay, a mill, a smith, a cross, a lonely stretch), each pencilled on the map when chosen.
            List<CalradiaWorldEngine.Gameplay.Logic.PlaceLead> sheets = BattleSettings.BoardPlaces ? ValleyLeads.Sheets(Town) : new List<CalradiaWorldEngine.Gameplay.Logic.PlaceLead>();
            LastSheets.Clear();
            LastSheets.AddRange(sheets);
            LastNotices.AddRange(sheets.Select(CalradiaWorldEngine.Gameplay.Logic.PlaceRumours.Sheet));
            Log.Info($"notice boards: {Town.Name}: {notices.Count} notices, {extra.Count} proclamations, {sheets.Count} sheets of places ({string.Join("; ", LastNotices)})");
            // board_talk (audit item 13): someone by the board reads it to the player as a talk; nobody near, the player reads it alone (no popup either way).
            if (_point != null && BoardTalk.Read(this, _point.GameEntity.GlobalPosition, notices, extra, sheets, held)) return;
            if (notices.Count == 0 && extra.Count == 0 && sheets.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(held ?? "The board is bare but for old nail holes."));
                return;
            }
            var items = notices.Select((i, k) => new InquiryElement(k, Voice(i, board), null, true, i.Description?.ToString())).ToList();
            for (int k = 0; k < extra.Count; k++) items.Add(new InquiryElement(notices.Count + k, extra[k], null, true, null));
            for (int k = 0; k < sheets.Count; k++) items.Add(new InquiryElement(notices.Count + extra.Count + k, CalradiaWorldEngine.Gameplay.Logic.PlaceRumours.Sheet(sheets[k]), null, true, null));
            if (held != null) items.Add(new InquiryElement(-1, held, null, false, null));   // (board_valley_jobs: read, not chosen)
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData($"The notices at {Town.Name}", "Sheets pinned to the board, some fresh, some sun-faded.", items, true, 0, 1,
                GameTexts.FindText("str_done").ToString(), GameTexts.FindText("str_cancel").ToString(), chosen =>
                {
                    if (chosen.Count == 0) return;
                    int at = (int)chosen[0].Identifier;
                    if (at < 0) return;
                    if (at < notices.Count) Choose(notices[at]);
                    else if (at >= notices.Count + extra.Count && at - notices.Count - extra.Count < sheets.Count) ChooseSheet(sheets[at - notices.Count - extra.Count]);
                }, null), true);
        }

        /// <summary>The other sheets of a board (alive_jobs_boards_more): the realm's proclamations, a wanted notice for the
        /// player, the contest list of a town holding a tournament. Reading them tells the player the realm's news.</summary>
        private static List<string> More(Settlement at)
        {
            var lines = new List<string>();
            IFaction realm = at.MapFaction;
            if (realm is Kingdom k)
            {
                foreach (Proclamation p in ProclamationsBehavior.Pending.Where(x => x.Kingdom == k && x.At.ElapsedDaysUntilNow <= ProclamationsBehavior.DaysValid).OrderByDescending(x => x.At.ToDays).Take(3))
                    lines.Add("Proclaimed: " + p.Text);
                if (Campaign.Current.Models.CrimeModel.IsPlayerCrimeRatingSevere(k))
                    lines.Add($"WANTED: {Hero.MainHero.Name}, outlaw in the realm of {k.Name}. A price on their head.");
            }
            Settlement t = at.IsTown ? at : at.Village?.Bound;
            if (t?.Town != null && t.Town.HasTournament)
                lines.Add($"A tournament is held at {t.Name}: archery, the horse race and the wrestling{(BattleSettings.AliveContestsAnnounce ? " (" + Contests.Schedule + ")" : "")}. The herald waits on the field outside the gate.");
            else if (t != null && Contests.HeldAt(t))   // (alive_contests_feast: the feast day's contests)
                lines.Add($"{t.Name} keeps {Contests.Occasion(t)} with contests: archery, the horse race and the wrestling{(BattleSettings.AliveContestsAnnounce ? " (" + Contests.Schedule + ")" : "")}. The herald waits on the field outside the gate.");
            // alive_contests_far_notice: where the nearest contests are held when this town has none (nothing else said where to go).
            if (BattleSettings.AliveContestsFarNotice && t != null && !Contests.HeldAt(t))
            {
                Settlement far = Settlement.All.Where(s => s != t && Contests.HeldAt(s) && (s.MapFaction == null || !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)))
                    .OrderBy(s => (s.Position.ToVec2() - t.Position.ToVec2()).LengthSquared).FirstOrDefault(s => (s.Position.ToVec2() - t.Position.ToVec2()).Length < 400f);
                if (far != null)
                {
                    Vec2 d = far.Position.ToVec2() - t.Position.ToVec2();
                    string[] eight = { "east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east" };
                    string wind = eight[((int)Math.Round(Math.Atan2(d.y, d.x) / (Math.PI / 4)) + 8) % 8];
                    float km = d.Length * Pacing.RealTimePacing.MetersPerMapUnit / 1000f;
                    lines.Add($"Cried on the roads: {far.Name} holds contests for {Contests.Occasion(far)}, some {Math.Max(1, (int)Math.Round(km))} km to the {wind}. Open to all comers; prizes in silver.");
                }
            }
            // The quest of the week: this region's work, named on the sheet (Alive/QuestLines.cs Weekly).
            if (BattleSettings.AliveNoticeWeekly && BattleSettings.AliveQuestLines)
            {
                LineDef wk = QuestLines.Weekly(at, out Hero who);
                if (wk != null && who != null && (who.Issue == null || who.Issue is LineIssue))
                {
                    Settlement home = who.CurrentSettlement ?? who.HomeSettlement;
                    lines.Add($"Work of the week: {QuestLines.Fill(wk.Title, wk, who, "", null, 0)}. Ask for {who.Name} at {home?.Name}; the district pays a quarter more.");
                }
            }
            // The board as a knowledge holder: the realm's facts it carries become known.
            CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior kb = CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior.Instance;
            if (kb != null && CalradiaWorldEngine.Gameplay.Knowledge.KnowledgeBehavior.Active)
            {
                foreach (var f in kb.HeldBy(at).Where(f => !f.PlayerKnows && f.Importance == CalradiaWorldEngine.Gameplay.Knowledge.Importance.Realm).Take(3))
                {
                    kb.PlayerLearn(f, "the notice board at " + at.Name);
                    lines.Add("Posted: " + f.Text);
                }
            }
            return lines;
        }

        /// <summary>The sheets the board last carried (board_places), for the tests.</summary>
        public List<CalradiaWorldEngine.Gameplay.Logic.PlaceLead> LastSheets { get; } = new List<CalradiaWorldEngine.Gameplay.Logic.PlaceLead>();

        /// <summary>A sheet of a place taken in: the place pencilled on the map, and said to have been.</summary>
        public void ChooseSheet(CalradiaWorldEngine.Gameplay.Logic.PlaceLead l)
        {
            if (Town != null) ValleyLeads.Pencil(Town, l);
            LastChosen = $"{l.What} ({l.PlaceId})";
            Log.Info($"notice boards: {Town?.Name}: a sheet taken in: {LastChosen}, {l.Distance:F0} m");
        }

        /// <summary>A notice taken down: its giver's settlement pinned on the map.</summary>
        public void Choose(IssueBase i)
        {
            Settlement where = i.IssueOwner.CurrentSettlement ?? i.IssueOwner.HomeSettlement;
            if (where != null) TravelFamiliarityBehavior.Instance?.AddPin(LivingWorld.MapToScene(where.Position.ToVec2()));
            LastChosen = $"{i.Title} ({i.IssueOwner.Name} at {where?.Name})";
            Audio.ActionSounds.BoardTaken();   // (action_sounds, D108: the quest chime)
            InformationManager.DisplayMessage(new InformationMessage($"You take down the notice: {i.IssueOwner.Name}, {where?.Name}. It's marked on your map.", Colors.Yellow));
            Log.Info("notice boards: chose " + LastChosen);
        }

        /// <summary>Tests: the board placed at a town now.</summary>
        public bool PlaceForTest(Settlement town)
        {
            Clear();
            Place(town);
            return _point != null;
        }
    }

    /// <summary>"[F] Read the notices" at a notice board.</summary>
    public class NoticeBoardHandler : IInteractionHandler
    {
        public string Id => "notices";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_board_read}Read the notices");
            NoticeBoards b = NoticeBoards.Instance;
            return BattleSettings.AliveJobs && b?.Point != null && target is UsableMissionObject u && u == b.Point;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            NoticeBoards.Instance?.Read();
            return true;
        }
    }
}
