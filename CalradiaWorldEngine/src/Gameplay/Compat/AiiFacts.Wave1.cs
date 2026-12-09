using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.World;
using CalradiaWorldEngine.Gameplay.WorldMap;
using CalradiaWorldEngine.Gameplay.WorldStory;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-158 wave 1 (tools/design/AII_BRIDGE.md "Wave 1"): the game side of <see cref="AiiWave1"/>. It adds the weather and the
    /// day's work to every turn, real leads to an innkeeper's notes, and the list of places and leads each speaker may act on
    /// (the board); it carries out the four actions on the main thread; and it hands our true local facts and the player's
    /// deeds to AI Influence. Every part has its own switch (compat_aii_*, all 0). Nothing here makes AI Influence send a request.
    /// </summary>
    public static partial class AiiFacts
    {
        private static volatile AiiWave1.Board _board = AiiWave1.Board.Empty;
        /// <summary>What each near speaker may act on (any thread: AI Influence's IsAvailable and ReplyReceived read it).</summary>
        public static AiiWave1.Board Board => _board;

        private static readonly AiiWave1.Budget Budget = new AiiWave1.Budget();
        private static readonly AiiWave1.WeatherLog WeatherSeen = new AiiWave1.WeatherLog();
        private static readonly Dictionary<string, IssueBase> LeadIssues = new Dictionary<string, IssueBase>();
        private static readonly Dictionary<string, Robbery> LeadRobberies = new Dictionary<string, Robbery>();
        private static readonly Dictionary<string, float> ActedAt = new Dictionary<string, float>();
        private static readonly Labour[] Labours = (Labour[])Enum.GetValues(typeof(Labour));
        private static bool _factsHooked;
        private static float _weatherAt = float.NegativeInfinity;

        /// <summary>Counters for the health line and the test word.</summary>
        public static int ActionsRegistered, Pointed, Marked, LeadsGiven, WorkOffered, ActionsRefused, NewsOut, NewsRefused, DeedNotes;
        private static int _vetoed;
        public static int Vetoed => _vetoed;
        public static string LastAct = "", LastNews = "", LastDeedNote = "";

        /// <summary>Seconds between two of the same action by one person (a model that repeats itself every line).</summary>
        public const float ActAgainSeconds = 20f;

        private static AiiWave1.Switches SwitchesNow => new AiiWave1.Switches
        {
            Veto = BattleSettings.CompatAiiVeto,
            PointWay = BattleSettings.CompatAiiPointWay,
            MarkPlace = BattleSettings.CompatAiiMarkPlace,
            GiveLead = BattleSettings.CompatAiiGiveLead,
            OfferWork = BattleSettings.CompatAiiOfferWork,
        };

        private static bool AnyAction => BattleSettings.CompatAiiPointWay || BattleSettings.CompatAiiMarkPlace || BattleSettings.CompatAiiGiveLead || BattleSettings.CompatAiiOfferWork;

        /// <summary>The world rules for the parts that are on (the glue sets them once, at its start).</summary>
        public static string WorldRulesNow => AiiWave1.WorldRules(AiiRules.WorldRules, BattleSettings.CompatAiiWeatherWork,
            BattleSettings.CompatAiiInnNews || BattleSettings.CompatAiiGiveLead, AnyAction);

        /// <summary>compat_aii_veto or any action: the glue listens to AI Influence's ReplyReceived only then.</summary>
        public static bool ReplyEditsOn => BattleSettings.CompatAiiVeto || AnyAction;

        // ---------------- start ----------------

        private static void Wave1Reset()
        {
            _board = AiiWave1.Board.Empty;
            Budget.Clear();
            WeatherSeen.Clear();
            LeadIssues.Clear();
            LeadRobberies.Clear();
            ActedAt.Clear();
            _weatherAt = float.NegativeInfinity;
        }

        /// <summary>Once a session, after the glue started: our actions (each only with its switch on), and our facts' way out.</summary>
        private static void Wave1Start()
        {
            IAiiBridge b = Bridge;
            if (b == null) return;
            if (BattleSettings.CompatAiiPointWay)
                Register(b, AiiWave1.PointWay, AiiWave1.PointWayParam + ":<place id>",
                    "Turn and point the player toward a place, when they ask the way or where something is. Only with an id from your list of places or of things you have heard.");
            if (BattleSettings.CompatAiiMarkPlace)
                Register(b, AiiWave1.MarkPlace, AiiWave1.MarkPlaceParam + ":<place id>",
                    "Mark a place on the player's map, when they ask you to show them where it is or say they mean to go there. Only with an id from your list of places or of things you have heard.");
            if (BattleSettings.CompatAiiGiveLead)
                Register(b, AiiWave1.GiveLead, AiiWave1.GiveLeadParam + ":<lead id>",
                    "Tell the player of a trouble you have heard of and who to ask about it, when they ask for news or for work. Only with a lead id from what you have heard. You are not the one who pays.");
            if (BattleSettings.CompatAiiOfferWork)
                Register(b, AiiWave1.OfferWork, "(no parameters)",
                    "Let the player lend a hand at your work here for a day labourer's coin, when they ask for work or offer to help. Only while you are at your work.");
            if (!_factsHooked && (BattleSettings.CompatAiiLocalNews || BattleSettings.CompatAiiDeeds))
            {
                KnowledgeBehavior.FactAdded += OnFactAdded;
                _factsHooked = true;
            }
            Log.Info($"aii bridge: wave 1: {ActionsRegistered} actions registered; veto {(BattleSettings.CompatAiiVeto ? 1 : 0)}, weather and work {(BattleSettings.CompatAiiWeatherWork ? 1 : 0)}, " +
                     $"inn news {(BattleSettings.CompatAiiInnNews ? 1 : 0)}, local news {(BattleSettings.CompatAiiLocalNews ? 1 : 0)}, deeds {(BattleSettings.CompatAiiDeeds ? 1 : 0)}");
        }

        private static void Register(IAiiBridge b, string name, string usage, string description)
        {
            try
            {
                b.RegisterAction(name, usage, description, speaker => _board.Offers(speaker, name), (speaker, get) => Act(name, speaker, get));
                ActionsRegistered++;
            }
            catch (Exception e) { Log.Info($"aii bridge: action {name} was not registered: {e.GetType().Name}: {e.Message}"); }
        }

        // ---------------- the veto (off the main thread: reads the board, edits the list) ----------------

        /// <summary>AI Influence's ReplyReceived: the reply's commands before it reads them. No game calls here.</summary>
        public static void ReplyReceived(string speakerId, bool speakerIsHero, IList<string> commands)
        {
            AiiWave1.Board board = _board;
            int n = AiiWave1.Veto(commands, speakerIsHero, board.Of(speakerId), board.On, null, board.InTown);
            if (n > 0) Interlocked.Add(ref _vetoed, n);
        }

        // ---------------- the weather (sampled all session, so a talk knows the last six hours) ----------------

        private static void SampleWeather(float missionNow)
        {
            if (missionNow - _weatherAt < 30f && missionNow >= _weatherAt) return;
            _weatherAt = missionNow;
            WeatherSeen.Add(CampaignTime.Now.ToHours, (int)WorldWeather.Current, WorldWeather.Density);
        }

        /// <summary>The weather and the day's work, for a turn's text near this settlement ("" with the switch off).</summary>
        private static string WeatherWorkText(Settlement s)
        {
            if (!BattleSettings.CompatAiiWeatherWork) return "";
            string weather = AiiWave1.WeatherLine((int)WorldWeather.Current, WorldWeather.Density, WeatherSeen.Samples, CampaignTime.Now.ToHours);
            if (s == null || s.IsCastle || s.IsHideout) return " " + weather;
            var shares = new List<AiiWave1.LabourShare>(Labours.Length);
            foreach (Labour l in Labours) shares.Add(new AiiWave1.LabourShare(l.ToString(), WorkCalendar.Share(l)));
            return " " + weather + " " + AiiWave1.WorkLine(s.Name?.ToString(), WorkCalendar.Season.ToString(), shares);
        }

        // ---------------- the board and the notes (main thread, inside the snapshot's build) ----------------

        /// <summary>What one build of the snapshot shares among its speakers.</summary>
        private sealed class Wave1Build
        {
            public AiiWave1.Switches On;
            public bool Any;
            public double NowHours;
            public Dictionary<Agent, (WorkLife.Place Place, WorkLife.Worker Worker)> Workers;
            public List<(string Id, ArisingIssue Issue, string Text, Vec2 At)> Troubles;
            /// <summary>A town's notice board (NoticeBoards.Notices, with its board_valley_jobs filter), read once a build.</summary>
            public readonly Dictionary<Settlement, List<(string Id, string Text, Vec2 At)>> Boards = new Dictionary<Settlement, List<(string Id, string Text, Vec2 At)>>();
            public readonly Dictionary<int, AiiWave1.SpeakerOffers> Offers = new Dictionary<int, AiiWave1.SpeakerOffers>();
        }

        private static Wave1Build Wave1Begin()
        {
            var w = new Wave1Build { On = SwitchesNow, NowHours = CampaignTime.Now.ToHours };
            w.Any = AnyAction || BattleSettings.CompatAiiInnNews || BattleSettings.CompatAiiWeatherWork;
            if (!w.Any) return w;
            if (BattleSettings.CompatAiiWeatherWork || BattleSettings.CompatAiiOfferWork)
            {
                w.Workers = new Dictionary<Agent, (WorkLife.Place, WorkLife.Worker)>();
                WorkLife wl = WorkLife.Instance;
                if (wl != null)
                    foreach (WorkLife.Place p in wl.Places)
                        foreach (WorkLife.Worker k in p.Workers)
                            if (k.Agent != null && !k.Leaving) w.Workers[k.Agent] = (p, k);
            }
            if (BattleSettings.CompatAiiInnNews || BattleSettings.CompatAiiGiveLead) w.Troubles = TroublesNow();
            return w;
        }

        /// <summary>The standing R-126 jobs near the player that nobody has taken: real troubles a person may tell of.</summary>
        private static List<(string, ArisingIssue, string, Vec2)> TroublesNow()
        {
            var list = new List<(string, ArisingIssue, string, Vec2)>();
            LeadIssues.Clear();
            LeadRobberies.Clear();
            MobileParty me = MobileParty.MainParty;
            var issues = Campaign.Current?.IssueManager?.Issues;
            if (issues == null || me == null) return list;
            float reach = Math.Max(ArisingTemplates.LocalRange, ArisingTemplates.NearRange);
            foreach (IssueBase i in issues.Values)
            {
                if (!(i is ArisingIssue ai) || ai.IssueQuest != null) continue;
                QuestCase c = ai.Case;
                Settlement s = ai.IssueOwner?.CurrentSettlement;
                if (c == null || s == null || string.IsNullOrEmpty(c.Template)) continue;
                if ((s.Position.ToVec2() - me.Position.ToVec2()).Length > reach) continue;
                string rumour = ArisingTemplates.Say(c.Template + ".rumour", c)?.ToString();
                if (string.IsNullOrWhiteSpace(rumour)) continue;
                string id = "q_" + (AiiRules.StableKey($"{c.Template}|{c.Giver}|{(long)c.Since}") & 0xFFFFF).ToString("x");
                if (LeadIssues.ContainsKey(id)) continue;
                LeadIssues[id] = ai;
                string text = rumour.Trim() + $" The one to ask is {ai.IssueOwner.Name}, in {s.Name}.";
                list.Add((id, ai, text, LivingWorld.MapToScene(s.Position.ToVec2())));
            }
            return list;
        }

        /// <summary>The open jobs on a town's notice board (its own and its villages'; the board's own list, so board_valley_jobs
        /// holds back the ones that name a place off the valley's land). A job of our world story is told by its own rumour
        /// (<see cref="TroublesNow"/>) and is left out here.</summary>
        private static List<(string Id, string Text, Vec2 At)> BoardOf(Wave1Build w, Settlement town)
        {
            if (w.Boards.TryGetValue(town, out List<(string Id, string Text, Vec2 At)> done)) return done;
            var list = new List<(string Id, string Text, Vec2 At)>();
            w.Boards[town] = list;
            try
            {
                foreach (IssueBase i in NoticeBoards.Notices(town))
                {
                    if (i is ArisingIssue || i.IssueOwner == null || !i.IssueOwner.IsAlive || i.IsSolvingWithQuest) continue;
                    Settlement at = i.IssueOwner.CurrentSettlement ?? i.IssueOwner.HomeSettlement;
                    if (at == null) continue;
                    string id = "q_" + (AiiRules.StableKey($"{i.GetType().Name}|{i.IssueOwner.StringId}") & 0xFFFFF).ToString("x");
                    if (LeadIssues.ContainsKey(id)) continue;
                    LeadIssues[id] = i;
                    list.Add((id, $"{i.IssueOwner.Name} of {at.Name} wants help: {i.Title}.", LivingWorld.MapToScene(at.Position.ToVec2())));
                    if (list.Count == AiiWave1.InnLeads) break;
                }
            }
            catch (Exception e) { Log.Info($"aii bridge: the notice board of {town.Name} could not be read: {e.GetType().Name}: {e.Message}"); }
            return list;
        }

        /// <summary>One speaker's wave 1 notes (his own work, the places he may point out, the leads he carries), and his offers on
        /// the board. Returns the notes with ours added.</summary>
        private static string Wave1Notes(Wave1Build w, Agent a, CharacterObject co, Place home, Vec2 at, string notes, List<AiiWave1.PlaceIn> seen)
        {
            if (!w.Any) return notes;
            var targets = new Dictionary<string, AiiWave1.Target>();
            bool work = false;
            bool innkeeper = co != null && co.Occupation.ToString() == "Tavernkeeper";

            // his own work today (#1), and whether the player may lend a hand at it
            if (w.Workers != null && w.Workers.TryGetValue(a, out var job))
            {
                if (BattleSettings.CompatAiiWeatherWork && job.Worker.Point != null)
                {
                    string own = AiiWave1.OwnWorkLine(job.Worker.Point.Labour.ToString(), WorkCalendar.Season.ToString(), job.Place.Site?.Kind, job.Place.Site?.Crop, WorkLife.IsWorking(job.Worker));
                    if (own.Length > 0) notes += " " + own;
                }
                WorkSiteTasks tasks = WorkSiteTasks.Instance;
                work = w.On.OfferWork && BattleSettings.AliveWorkTasks && job.Place.Site != null && tasks != null && !tasks.Working && !tasks.HelpedToday(job.Place.Site);
                if (work) notes += " A passer-by may lend a hand at your work here today for a day labourer's coin.";
            }

            // the places he may point out or mark: the ones in his sight line, by id
            if ((w.On.PointWay || w.On.MarkPlace) && seen != null && seen.Count > 0)
            {
                var kept = new List<AiiWave1.PlaceIn>(AiiWave1.MaxActionPlaces);
                string line = AiiWave1.PlacesLine(seen, kept);
                if (line.Length > 0)
                {
                    notes += " " + line;
                    foreach (AiiWave1.PlaceIn p in kept)
                        if (_placeAt.TryGetValue(p.Id, out Vec2 pa)) targets[p.Id] = new AiiWave1.Target(p.Id, p.Name, "place", pa.x, pa.y);
                }
            }

            // the ways from here: settlements past sight (3-15 km) he can direct the player to
            if (w.On.PointWay || w.On.MarkPlace)
            {
                var far = new List<AiiWave1.PlaceIn>();
                var farAt = new Dictionary<string, Vec2>();
                foreach (Place q in WorldPlaces.All)
                {
                    if (q.Settlement == null || q.Settlement.IsHideout) continue;
                    Vec2 to = q.Centre - at;
                    float m = to.Length;
                    if (m <= AiiRules.SightMaxMetres || m > AiiWave1.WaysMaxMetres) continue;
                    string id = AiiWave1.MakeId("", q.Settlement.StringId);
                    if (id.Length == 0) continue;
                    far.Add(new AiiWave1.PlaceIn(id, q.Settlement.Name.ToString(), m, AiiRules.CompassOf(to.x, to.y)));
                    farAt[id] = q.Centre;
                }
                var keptFar = new List<AiiWave1.PlaceIn>(AiiWave1.WaysMax);
                string ways = AiiWave1.WaysLine(far, keptFar);
                if (ways.Length > 0)
                {
                    notes += " " + ways;
                    foreach (AiiWave1.PlaceIn p in keptFar)
                        if (!targets.ContainsKey(p.Id)) targets[p.Id] = new AiiWave1.Target(p.Id, p.Name, "place", farAt[p.Id].x, farAt[p.Id].y);
                }
            }

            // the leads he carries: an innkeeper up to four (troubles and the valley's places told of), anyone else one trouble
            bool inn = innkeeper && BattleSettings.CompatAiiInnNews;
            if (inn || w.On.GiveLead)
            {
                var all = new List<AiiWave1.LeadIn>();
                var byId = new Dictionary<string, AiiWave1.Target>();
                if (w.Troubles != null)
                    foreach (var t in w.Troubles)
                    {
                        all.Add(new AiiWave1.LeadIn(t.Id, t.Text, true, (t.At - at).Length, false));
                        byId[t.Id] = new AiiWave1.Target(t.Id, t.Text, "lead", t.At.x, t.At.y, t.Id);
                    }
                Settlement town = home?.Settlement == null ? null : home.Settlement.IsTown ? home.Settlement : home.Settlement.Village?.Bound;
                if (town != null)
                    foreach ((string Id, string Text, Vec2 At) j in BoardOf(w, town))
                    {
                        if (byId.ContainsKey(j.Id)) continue;
                        all.Add(new AiiWave1.LeadIn(j.Id, j.Text, true, (j.At - at).Length, false));
                        byId[j.Id] = new AiiWave1.Target(j.Id, j.Text, "lead", j.At.x, j.At.y, j.Id);
                    }
                if (inn)
                {
                    // the last real robbery within 3 km (our robbery log): the rumour is literally true, and telling of it pencils its spot
                    Robbery rob = null;
                    try { rob = LandMeetings.RobberyNear(at.x, at.y, 3000f, 5.0); } catch (Exception) { }
                    if (rob != null)
                    {
                        string rid = AiiWave1.MakeId("r_", $"{(int)rob.X}_{(int)rob.Y}");
                        LeadRobberies[rid] = rob;
                        all.Add(new AiiWave1.LeadIn(rid, AiiWave1.RobberyText(rob.Kind, w.NowHours / 24.0 - rob.Day), true, (new Vec2(rob.X, rob.Y) - at).Length, false));
                        byId[rid] = new AiiWave1.Target(rid, AiiWave1.RobberyWhat(rob.Kind), "robbery", rob.X, rob.Y, rid);
                    }
                    foreach (PlaceLead l in ValleyLeads.For(town))
                    {
                        string id = AiiWave1.MakeId("t_", l.PlaceId);
                        if (id.Length == 0 || byId.ContainsKey(id)) continue;
                        all.Add(new AiiWave1.LeadIn(id, l.Rumour, false, l.Distance, ValleyLeads.Told.Contains(l.PlaceId)));
                        byId[id] = new AiiWave1.Target(id, l.What, "told", l.X, l.Y, l.PlaceId);
                    }
                }
                List<AiiWave1.LeadIn> picked = AiiWave1.PickLeads(all, inn ? AiiWave1.InnLeads : AiiWave1.OtherLeads,
                    id => !Budget.Can("lead:" + id, w.NowHours, AiiWave1.LeadRepeatHours, 0));
                string line = AiiWave1.LeadsLine(picked, inn);
                if (line.Length > 0)
                {
                    notes += " " + line;
                    foreach (AiiWave1.LeadIn l in picked)
                        if (line.Contains("[" + l.Id + "]") && byId.TryGetValue(l.Id, out AiiWave1.Target t)) targets[l.Id] = t;
                }
            }

            if (targets.Count > 0 || work || innkeeper) w.Offers[a.Index] = new AiiWave1.SpeakerOffers(targets, work, innkeeper);
            return notes;
        }

        /// <summary>The scene point of each place id this build named (the board's targets are made from it).</summary>
        private static readonly Dictionary<string, Vec2> _placeAt = new Dictionary<string, Vec2>();

        // ---------------- the actions (main thread: AI Influence runs Execute when the line is delivered) ----------------

        /// <summary>One of our actions, as AI Influence's model chose it. Checked again here (another mod may have edited the
        /// reply after our veto), then carried out in the world.</summary>
        public static void Act(string action, string speakerId, Func<string, string> get)
        {
            Mission m = Mission.Current;
            Agent me = m?.MainAgent;
            AiiWave1.Board board = _board;
            AiiWave1.SpeakerOffers offers = board.Of(speakerId);
            int index = AiiRules.ResidentIndex(speakerId);
            Agent who = index >= 0 ? AgentAt(index) : null;
            string param = AiiWave1.ParamOf(action);
            string id = string.IsNullOrEmpty(param) || get == null ? null : get(param);
            AiiWave1.Target t = string.IsNullOrEmpty(param) ? null : offers.For(action, id);
            bool ok = me != null && who != null && who.IsActive() && board.On.On(action) && (string.IsNullOrEmpty(param) ? offers.Offers(action) : t != null);
            string again = action + "@" + index;
            if (ok && ActedAt.TryGetValue(again, out float last) && m.CurrentTime - last < ActAgainSeconds && m.CurrentTime >= last) ok = false;
            if (!ok)
            {
                ActionsRefused++;
                Log.Info($"aii bridge: {action} from {speakerId} refused (id '{id}': not offered to them this turn, off, or too soon)");
                return;
            }
            ActedAt[again] = m.CurrentTime;
            if (ActedAt.Count > 2000) ActedAt.Clear();
            string name = _current.NameFor(speakerId) ?? who.Character?.Name?.ToString() ?? "They";
            try
            {
                switch (action)
                {
                    case AiiWave1.PointWay: PointTheWay(who, name, t); break;
                    case AiiWave1.MarkPlace: MarkThePlace(me, name, t); break;
                    case AiiWave1.GiveLead: GiveTheLead(me, name, t); break;
                    case AiiWave1.OfferWork: OfferTheWork(me, who, name); break;
                }
            }
            catch (Exception e)
            {
                ActionsRefused++;
                Log.Info($"aii bridge: {action} from {speakerId} failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Say(string line) => InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));

        private static ActionIndexCache _point;
        private static bool _pointResolved;

        private static void PointTheWay(Agent who, string name, AiiWave1.Target t)
        {
            Vec2 from = who.Position.AsVec2, to = new Vec2(t.X, t.Y);
            Vec2 d = to - from;
            // he turns to it and points: native's conversation gesture, resolved at first use (an action cache made before native's
            // actions load reads -1: memory action-cache-static-trap). From things-todo-wild's wave 1.
            try
            {
                if (d.LengthSquared > 1f) who.LookDirection = new Vec3(d.Normalized(), 0f);
                if (!_pointResolved)
                {
                    _point = ActionIndexCache.Create("act_conversation_point_somewhere");
                    _pointResolved = _point.Index >= 0;
                }
                if (_point.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(who.ActionSet, in _point)) who.SetActionChannel(1, in _point, true);
            }
            catch (Exception) { }
            string compass = AiiRules.CompassOf(d.x, d.y);
            string line = d.Length < 40f ? $"{name} nods toward {t.What}: it is right here."
                                         : $"{name} turns and points {compass}: {t.What}, {AiiRules.Distance(d.Length)} that way.";
            Say(line);
            Pointed++;
            LastAct = line;
            Log.Info($"aii bridge: point_the_way: {line} (id {t.Id})");
        }

        private static void MarkThePlace(Agent me, string name, AiiWave1.Target t)
        {
            LandMeetings.PencilAt(me.Position.AsVec2, new Vec2(t.X, t.Y), t.What);
            if (t.Kind == "told" && t.Key != null)
            {
                ValleyLeads.Told.Add(t.Key);
                Budget.TryTake("lead:" + t.Id, CampaignTime.Now.ToHours, AiiWave1.LeadRepeatHours, 0);
            }
            Marked++;
            LastAct = $"{name} marked {t.What}";
            Log.Info($"aii bridge: mark_place: {name} has {t.What} pencilled on the player's map at ({t.X:F0},{t.Y:F0}) (id {t.Id}, {t.Kind})");
        }

        private static void GiveTheLead(Agent me, string name, AiiWave1.Target t)
        {
            if (t.Kind == "robbery")
            {
                // a real robbery told of: its spot goes on the map (the same pencil mark our own tavern makes)
                LandMeetings.PencilAt(me.Position.AsVec2, new Vec2(t.X, t.Y), t.What);
                Budget.TryTake("lead:" + t.Id, CampaignTime.Now.ToHours, AiiWave1.LeadRepeatHours, 0);
                LeadsGiven++;
                LastAct = $"{name} told of a robbery: {t.What}";
                Log.Info($"aii bridge: give_lead: {LastAct}, pencilled at ({t.X:F0},{t.Y:F0}) (id {t.Id})");
                return;
            }
            if (!LeadIssues.TryGetValue(t.Key ?? "", out IssueBase any) || any.IssueQuest != null || any.IssueOwner == null)
            {
                ActionsRefused++;
                Log.Info($"aii bridge: give_lead {t.Id}: the job is gone (taken or lapsed); nothing told");
                return;
            }
            Settlement s = any.IssueOwner.CurrentSettlement ?? any.IssueOwner.HomeSettlement;
            if (s == null) { ActionsRefused++; return; }
            if (!(any is ArisingIssue issue))
            {
                // a job from the notice board: who wants help and where, pencilled
                TravelFamiliarityBehavior.Instance?.AddPin(LivingWorld.MapToScene(s.Position.ToVec2()));
                Budget.TryTake("lead:" + t.Id, CampaignTime.Now.ToHours, AiiWave1.LeadRepeatHours, 0);
                string told = $"Word from {name}: {t.What} {s.Name} is pencilled on your map.";
                Say(told);
                LeadsGiven++;
                LastAct = told;
                Log.Info($"aii bridge: give_lead: {told} (id {t.Id}, {any.GetType().Name})");
                return;
            }
            QuestCase c = issue.Case;
            string rumour = ArisingTemplates.Say(c.Template + ".rumour", c)?.ToString() ?? "";
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k != null && KnowledgeBehavior.Active)
            {
                // the job's own rumour (ArisingTemplates.Rumour put it where the giver lives): the player has now heard it, from this person
                Fact f = null;
                foreach (Fact x in k.HeldBy(s)) if (x.Kind == FactKind.Rumour && x.Text == rumour) { f = x; break; }
                if (f != null) k.PlayerLearn(f, name);
            }
            TravelFamiliarityBehavior pins = TravelFamiliarityBehavior.Instance;
            pins?.AddPin(LivingWorld.MapToScene(s.Position.ToVec2()));
            bool stretch = AiiWave1.TryPoint(c.Lead, out float sx, out float sy);   // (the stretch the band holds: scene metres "x,y")
            if (stretch) pins?.AddPin(new Vec2(sx, sy));
            Budget.TryTake("lead:" + t.Id, CampaignTime.Now.ToHours, AiiWave1.LeadRepeatHours, 0);
            string line = $"Word from {name}: {rumour} The one to ask is {issue.IssueOwner.Name}, in {s.Name}. " +
                          (stretch ? "Both the place and the stretch are pencilled on your map." : "It's pencilled on your map.");
            Say(line);
            LeadsGiven++;
            LastAct = line;
            Log.Info($"aii bridge: give_lead: {line} (id {t.Id}, {c.Template} from {c.Cause})");
        }

        private static void OfferTheWork(Agent me, Agent who, string name)
        {
            WorkSiteTasks tasks = WorkSiteTasks.Instance;
            WorkLife.Place p = WorkSiteTasks.PlaceOfWorker(who);
            if (tasks == null || p == null || !BattleSettings.AliveWorkTasks || !tasks.StartWork(me, p))
            {
                ActionsRefused++;
                Say(me.MountAgent != null ? $"{name} waves you down from the saddle: the work is on foot." : $"{name} has no work for you just now.");
                Log.Info($"aii bridge: offer_work: {name} could not set the player to work (mounted, done today, or no site)");
                return;
            }
            WorkOffered++;
            LastAct = $"{name} set the player to work at {p.Site?.Kind}";
            Log.Info($"aii bridge: offer_work: {LastAct} (site {p.Site?.Number})");
        }

        // ---------------- our facts out: local news, and the player's deeds to the heroes who were there ----------------

        private static void OnFactAdded(Fact f)
        {
            IAiiBridge b = Bridge;
            if (b == null || f == null || Campaign.Current == null) return;
            double now = CampaignTime.Now.ToHours;
            if (BattleSettings.CompatAiiLocalNews)
            {
                if (AiiWave1.AdmitNews(Budget, f.Text, f.Settlement, f.Kind.ToString(), f.Truth == Truth.True, now, out string news))
                {
                    if (b.ReportLocalNews(news, f.Settlement, f.Hero)) { NewsOut++; LastNews = news; Log.Info($"aii bridge: local news to {f.Settlement}: {news}"); }
                    else NewsRefused++;
                }
            }
            if (BattleSettings.CompatAiiDeeds && f.Kind == FactKind.Deed && f.AboutPlayer && f.Truth == Truth.True) DeedToWitnesses(b, f, now);
        }

        private static void DeedToWitnesses(IAiiBridge b, Fact f, double now)
        {
            var present = new List<AiiWave1.Witness>();
            var placeOf = new Dictionary<string, string>();
            foreach (string sid in f.Settlements.Keys)
            {
                Settlement s = Settlement.Find(sid);
                if (s == null) continue;
                foreach (Hero h in s.Notables) AddWitness(present, placeOf, h, s);
                foreach (Hero h in s.HeroesWithoutParty) AddWitness(present, placeOf, h, s);
            }
            foreach (string hero in AiiWave1.PickWitnesses(present, Budget, "f" + f.Id, now))
            {
                string note = AiiWave1.DeedNote(f.Text, placeOf.TryGetValue(hero, out string place) ? place : null);
                if (note.Length == 0 || !b.AddHistoryNote(hero, note)) continue;
                DeedNotes++;
                LastDeedNote = note;
                Log.Info($"aii bridge: deed to {hero}: {note}");
            }
        }

        private static void AddWitness(List<AiiWave1.Witness> present, Dictionary<string, string> placeOf, Hero h, Settlement s)
        {
            if (h == null || !h.IsAlive || h == Hero.MainHero || h.IsChild || h.Clan == Clan.PlayerClan) return;
            int rank = h.IsHeadman || h == s.OwnerClan?.Leader ? 0 : h.IsNotable ? 1 : 2;
            present.Add(new AiiWave1.Witness(h.StringId, rank));
            placeOf[h.StringId] = s.Name?.ToString();
        }

        /// <summary>Wave 1's part of the bridge's health line.</summary>
        public static string Wave1Health =>
            $"actions {ActionsRegistered} (pointed {Pointed}, marked {Marked}, leads {LeadsGiven}, work {WorkOffered}, refused {ActionsRefused}), vetoed {Vetoed}, " +
            $"news {NewsOut} (refused {NewsRefused}), deed notes {DeedNotes}, board {_board.Count}";
    }
}
