using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-158 (tools/design/AII_BRIDGE.md): what the AI Influence bridge (CalradiaWorldEngine.AII.dll) calls in our world. It
    /// names no AI Influence type, so this DLL loads and JIT-warms without AI Influence. The glue registers AI Influence's
    /// prompt providers, which read <see cref="Current"/> (an immutable snapshot, swapped as one reference); its main-thread
    /// events call <see cref="NpcSpoke"/>, <see cref="RequestStarted"/> and <see cref="RequestFinished"/>.
    /// </summary>
    public interface IAiiBridge
    {
        /// <summary>Checks AI Influence's API (version, ready) and registers; false (with <paramref name="why"/>) leaves the
        /// bridge off.</summary>
        bool Start(out string why);
        void Stop();
        /// <summary>The bridge's counters for the log and the test word.</summary>
        string Health { get; }
        /// <summary>Test only (play:things_aiinfluence with compat_aii_test_talk=1): says a line for the player in the player's
        /// circle through AI Influence, which then sends a request to the player's own AI backend.</summary>
        bool SayLine(string text);
        /// <summary>R-158 1b (compat_aii_talk_all): AI Influence opens its own talk with this person (Scene.ApproachPlayer).</summary>
        bool Approach(string personId, string situation);
        /// <summary>R-158 wave 1: registers one of our actions with AI Influence. <paramref name="offeredTo"/> (any thread) says
        /// whether it is offered to a speaker this turn; <paramref name="execute"/> (main thread, when the line is delivered) gets the
        /// speaker's id and a reader of the action's parameters.</summary>
        void RegisterAction(string name, string usage, string description, Func<string, bool> offeredTo, Action<string, Func<string, string>> execute);
        /// <summary>R-158 wave 1 (compat_aii_local_news): something that happened at a settlement, to AI Influence's heroes nearby
        /// (World.ReportLocalNews). No request is sent.</summary>
        bool ReportLocalNews(string description, string settlementId, string heroId);
        /// <summary>R-158 wave 1 (compat_aii_deeds): a line at the end of a hero's history (Npcs.AddHistoryNote; the hero's AI
        /// Influence data is made first if there is none). No request is sent.</summary>
        bool AddHistoryNote(string heroId, string text);
    }

    public static partial class AiiFacts
    {
        public const string ModId = "CalradiaWorldEngine";
        public const string GlueDll = "CalradiaWorldEngine.AII.dll";
        public const string GlueType = "CalradiaWorldEngine.AII.Bridge";

        private static volatile AiiRules.Snapshot _current = AiiRules.Snapshot.Empty;
        /// <summary>What the prompt providers read (any thread).</summary>
        public static AiiRules.Snapshot Current => _current;
        public static readonly AiiRules.VoiceOwner Voices = new AiiRules.VoiceOwner();
        public static IAiiBridge Bridge { get; private set; }
        /// <summary>compat_aii_context, for the glue (BattleSettings is internal).</summary>
        public static bool ContextOn => BattleSettings.CompatAiiContext;
        public static string StartedWhy { get; private set; } = "not started";

        public static int Rebuilds, Misses, Spoke, Requests, OursMuted;
        public static double WorstRebuildMs;
        private static volatile bool _missed;
        private static long _requestOut;
        private static float _lastEvent = float.NegativeInfinity;

        // ---------------- loading ----------------

        /// <summary>AI Influence is among the loaded modules (its official API assembly is in the AppDomain).</summary>
        public static bool AiiLoaded =>
            AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "AIInfluence.Modding");

        /// <summary>Campaign start: with compat_aiinfluence_bridge on and AI Influence loaded, load the glue DLL from our own
        /// bin and start it. Otherwise nothing of R-158 runs.</summary>
        public static void TryStart()
        {
            Voices.Clear();
            LiveIds.Clear();
            Names.Clear();
            _current = AiiRules.Snapshot.Empty;
            Wave1Reset();
            if (Bridge != null) return;   // (once a session: AI Influence keeps its registrations by mod id)
            if (!BattleSettings.CompatAiInfluenceBridge) { StartedWhy = "off (compat_aiinfluence_bridge=0)"; return; }
            if (!AiiLoaded) { StartedWhy = "AI Influence not loaded"; Log.Info("aii bridge: AI Influence is not loaded; the bridge stays off"); return; }
            try
            {
                string bin = Path.GetDirectoryName(typeof(AiiFacts).Assembly.Location) ?? "";
                string path = Path.Combine(bin, GlueDll);
                if (!File.Exists(path)) { StartedWhy = "no " + GlueDll; Log.Info($"aii bridge: {path} is missing; the bridge stays off"); return; }
                Type t = Assembly.LoadFrom(path).GetType(GlueType, true);
                var b = (IAiiBridge)Activator.CreateInstance(t);
                if (!b.Start(out string why)) { StartedWhy = why; Log.Info("aii bridge: not started: " + why); return; }
                Bridge = b;
                StartedWhy = "started";
                Interaction.InteractionHub.Register(new AiiTalkHandler());   // (inert unless compat_aii_talk_all)
                Log.Info("aii bridge: started (" + why + ")");
                Wave1Start();
                AiiHail.Start(b);   // R-147 x R-158 wave 2: hailed on the road (compat_aii_hailed)
            }
            catch (Exception e)
            {
                StartedWhy = "failed: " + e.GetType().Name;
                Log.Info("aii bridge: failed to load, staying off: " + e);
            }
        }

        // ---------------- events from the glue (main thread) ----------------

        /// <summary>AI Influence spoke a line for this speaker: a resident is then voiced by AI Influence only (one voice).</summary>
        /// <summary>AI Influence's last spoken line (the test word reads it).</summary>
        public static string LastLine, LastSpeaker;

        public static void NpcSpoke(string speakerId, string text)
        {
            Spoke++;
            LastLine = text; LastSpeaker = speakerId;
            ProbeEvent("NpcSpoke");
            _lastEvent = Now;
            int i = AiiRules.ResidentIndex(speakerId);
            Agent a = i >= 0 ? AgentAt(i) : null;
            if (a != null && BattleSettings.CompatAiiVoiceOwner) Voices.AiiSpoke(Key(a));
            // R-158 1b: the person remembers the exchange (the player's line to them, or to no one in particular, within 2 min).
            if (a != null && BattleSettings.CompatAiiPersonMemory && PersonIds.TryGetValue(a, out string pid) && KnowledgeBehavior.Instance?.People is var people && people != null)
            {
                string asked = null;
                if (_askedOf != null && (_askedOf == speakerId || _askedOf.Length == 0) && Now - _askedAt < 120f) asked = _asked;
                AiiRules.Remember(people, pid, CampaignTime.Now.ToDays, asked, text);
                _asked = _askedOf = null;
                Remembered++;
                _missed = true;   // (the notes carry it from the next rebuild)
            }
        }

        private static string _asked, _askedOf;
        private static float _askedAt;
        public static int Remembered;

        /// <summary>The player said a line in AI Influence's talk (to a resident id, or to no one in particular): kept for the reply.</summary>
        public static void PlayerSpoke(string addressedId, string text)
        {
            if (!BattleSettings.CompatAiiPersonMemory || string.IsNullOrWhiteSpace(text)) return;
            _asked = text; _askedOf = addressedId ?? ""; _askedAt = Now;
        }

        // ---------------- R-158 1b: one person across visits ----------------

        /// <summary>compat_aii_talk_all or compat_aii_person_memory: people are keyed by a stable id from where and as whom they
        /// were spawned, so a name, a voice and a memory follow them when their place streams out and in again.</summary>
        public static bool StableOn => Bridge != null && (BattleSettings.CompatAiiTalkAll || BattleSettings.CompatAiiPersonMemory);
        private static readonly ConditionalWeakTable<Agent, string> PersonIds = new ConditionalWeakTable<Agent, string>();
        private static readonly Dictionary<string, int> LiveIds = new Dictionary<string, int>();

        /// <summary>A person's stable id (null for heroes, horses, and with the switches off).</summary>
        public static string PersonIdOf(Agent a) => a != null && PersonIds.TryGetValue(a, out string id) ? id : null;

        /// <summary>A non-hero human is built (AiiFactsLogic.OnAgentBuild): its stable id from its home, troop, sex and spawn cell.</summary>
        public static void Built(Agent a)
        {
            if (!StableOn || a == null || !a.IsHuman || a == Mission.Current?.MainAgent || !(a.Character is CharacterObject co) || co.IsHero) return;
            if (PersonIds.TryGetValue(a, out _)) return;
            Vec2 at = a.Position.AsVec2;
            string home = WorldPlaces.RegionOf(at)?.Settlement?.StringId;
            int ordinal = 1;
            string id;
            while (LiveIds.ContainsKey(id = AiiRules.StablePersonId(home, co.StringId, a.IsFemale, at.x, at.y, ordinal)) && ordinal < 50) ordinal++;
            LiveIds[id] = 1;
            PersonIds.Add(a, id);
        }

        /// <summary>Once a campaign day: people unseen for 60 days are forgotten.</summary>
        private static double _forgotOn = -1;
        private static void ForgetDaily()
        {
            double today = Math.Floor(CampaignTime.Now.ToDays);
            if (today == _forgotOn) return;
            _forgotOn = today;
            var people = KnowledgeBehavior.Instance?.People;
            int n = AiiRules.Forget(people, today);
            if (n > 0) Log.Info($"aii bridge: {n} people forgot the player (60 days unseen); {people.Count} remember");
        }

        public static void RequestStarted() { Requests++; _requestOut++; _lastEvent = Now; ProbeEvent("RequestStarted"); }
        public static void RequestFinished() { if (_requestOut > 0) _requestOut--; _lastEvent = Now; ProbeEvent("RequestFinished"); }
        /// <summary>A request is out: our ambient talk near the speaker holds its next line (nothing talks over the wait).</summary>
        public static bool RequestOut => Bridge != null && _requestOut > 0;

        // ---------------- the freeze probe (compat_aii_freeze_probe, a test lever) ----------------

        /// <summary>Is the freeze probe on (the bridge started and compat_aii_freeze_probe=1)?</summary>
        public static bool ProbeOn => Bridge != null && BattleSettings.CompatAiiFreezeProbe;
        /// <summary>Long frames (over 100 ms) with an AI Influence event in them, and of those, the ones where our timed work was 5 ms+.</summary>
        public static int ProbeLongWithAii, ProbeLongOurs, ProbeLong;
        public static double ProbeWorstOursMs;
        private static readonly List<(string What, long At)> _frameEvents = new List<(string, long)>();

        private static void ProbeEvent(string what)
        {
            if (ProbeOn) _frameEvents.Add((what, System.Diagnostics.Stopwatch.GetTimestamp()));
        }

        /// <summary>A frame that was not long: forget its events.</summary>
        public static void ProbeFrameEnd() => _frameEvents.Clear();

        /// <summary>The probe's line for a long frame: its length, our timed work in it (world systems, the bridge, our conversation
        /// patch), and the AI Influence events that landed in it (ms before the frame's end). Clears the frame's events.</summary>
        public static string ProbeLine(double frameMs, double oursMs)
        {
            ProbeLong++;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            var sb = new System.Text.StringBuilder(160);
            sb.Append("aii probe: long frame ").Append(frameMs.ToString("F0")).Append(" ms, ours timed ").Append(oursMs.ToString("F1")).Append(" ms");
            sb.Append(", request out ").Append(_requestOut).Append(", last AI Influence event ").Append(((Now - _lastEvent) * 1000f).ToString("F0")).Append(" ms ago");
            if (_frameEvents.Count > 0)
            {
                ProbeLongWithAii++;
                if (oursMs >= 5.0) ProbeLongOurs++;
                ProbeWorstOursMs = Math.Max(ProbeWorstOursMs, oursMs);
                sb.Append("; AI Influence events in it:");
                foreach (var e in _frameEvents)
                    sb.Append(' ').Append(e.What).Append(" (").Append(((now - e.At) * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0")).Append(" ms before its end)");
                sb.Append(oursMs < 5.0 ? " -> not ours" : " -> OURS TOO");
            }
            _frameEvents.Clear();
            return sb.ToString();
        }

        /// <summary>A provider was asked about a resident the snapshot doesn't hold (any thread): rebuild on the next tick.</summary>
        public static void Missed() { Misses++; _missed = true; }

        /// <summary>For our voice pack (AmbientTalk, VoiceLines): may we voice this agent? Not once AI Influence has.</summary>
        public static bool MayVoice(Agent a)
        {
            if (Bridge == null || a == null || !BattleSettings.CompatAiiVoiceOwner) return true;
            long k = Key(a);
            if (Voices.MayVoiceOurs(k)) { Voices.OursSpoke(k); return true; }
            OursMuted++;
            return false;
        }

        // ---------------- the snapshot (main thread) ----------------

        private static float Now => Mission.Current?.CurrentTime ?? 0f;

        private static readonly ConditionalWeakTable<Agent, object> Serials = new ConditionalWeakTable<Agent, object>();
        private static int _nextSerial;
        private static readonly Dictionary<long, string> Names = new Dictionary<long, string>();
        private static float _lastBuilt = float.NegativeInfinity;
        private static bool _haveForTalk;

        private static int SerialOf(Agent a) => (int)Serials.GetValue(a, _ => ++_nextSerial);
        private static long Key(Agent a) => PersonIds.TryGetValue(a, out string id) ? AiiRules.StableKey(id) : AiiRules.PersonKey(a.Index, SerialOf(a));

        private static Agent AgentAt(int index)
        {
            Mission m = Mission.Current;
            if (m == null) return null;
            foreach (Agent a in m.Agents) if (a.Index == index) return a;
            return null;
        }

        /// <summary>Per mission tick (AiiFactsLogic): rebuild while a talk is live, at most once a second.</summary>
        public static void Tick()
        {
            if (Bridge == null || !BattleSettings.CompatAiiContext) return;
            Mission m = Mission.Current;
            Agent me = m?.MainAgent;
            if (me == null || Campaign.Current == null) return;
            if (BattleSettings.CompatAiiPersonMemory) ForgetDaily();
            float now = m.CurrentTime;
            if (BattleSettings.CompatAiiWeatherWork) SampleWeather(now);   // (all session: a talk knows the last six hours)
            bool live = _missed || RequestOut || now - _lastEvent < 30f
                        || (Campaign.Current.ConversationManager?.IsConversationInProgress ?? false);
            if (!live) { _haveForTalk = false; return; }
            if (!AiiRules.ShouldRebuild(true, _haveForTalk && !_missed, now, _lastBuilt)) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long perf = Perf.Start();
            try { _current = Build(m, me, now); }
            catch (Exception e) { Log.Info("aii bridge: snapshot failed: " + e.Message); }
            Perf.Add("AiiBridge", perf);
            sw.Stop();
            _lastBuilt = now; _haveForTalk = true; _missed = false; Rebuilds++;
            WorstRebuildMs = Math.Max(WorstRebuildMs, sw.Elapsed.TotalMilliseconds);
        }

        /// <summary>A removed agent's voice and name are forgotten, so a reused index is a new person.</summary>
        public static void Removed(Agent a)
        {
            if (Bridge == null || a == null) return;
            if (PersonIds.TryGetValue(a, out string id))
            {
                // A stable person keeps their name and voice for when their place streams in again; only the slot is freed.
                LiveIds.Remove(id);
                PersonIds.Remove(a);
                if (Names.Count > 5000) Names.Clear();   // (a long session's bound)
                return;
            }
            long k = Key(a);
            Voices.Forget(k);
            Names.Remove(k);
        }

        private static AiiRules.Snapshot Build(Mission m, Agent me, float now)
        {
            Vec2 pp = me.Position.AsVec2;
            var byIndex = new Dictionary<int, AiiRules.Resident>();
            var turns = new Dictionary<int, string>();
            var near = new List<Agent>();
            foreach (Agent a in m.Agents)
            {
                if (a == me || !a.IsHuman || !a.IsActive() || a.Character == null) continue;
                if ((a.Position.AsVec2 - pp).LengthSquared > AiiRules.LiveTalkMetres * AiiRules.LiveTalkMetres) continue;
                if (a.Character is CharacterObject co && co.IsHero) continue;   // heroes are AI Influence's own
                near.Add(a);
            }
            var taken = new HashSet<string>();
            foreach (string n in Names.Values) taken.Add(n);
            Dictionary<string, AiiRules.PersonEntry> people = KnowledgeBehavior.Instance?.People;
            double today = CampaignTime.Now.ToDays;
            Wave1Build w1 = Wave1Begin();
            _placeAt.Clear();
            foreach (Agent a in near)
            {
                Built(a);   // (an agent built before the bridge was on: its id from where it stands now)
                long k = Key(a);
                var co = a.Character as CharacterObject;
                Vec2 ap = a.Position.AsVec2;
                Place home = WorldPlaces.RegionOf(ap);
                if (!Names.TryGetValue(k, out string name))
                {
                    name = AiiRules.PickName(i => NameFrom(co, a.IsFemale, k, i), taken, home?.Settlement?.Name?.ToString());
                    if (name != null) { Names[k] = name; taken.Add(name); }
                }
                bool inTown = home?.Settlement != null && home.Settlement.IsTown && (home.Centre - ap).Length < home.Radius + 150f;
                bool atHome = home != null && (home.Centre - ap).Length < home.Radius + 400f;
                string who = AiiRules.WhoLine(new AiiRules.WhoIn
                {
                    Name = name,
                    Trade = AiiRules.TradeOf(co?.Occupation.ToString(), a.IsFemale, inTown),
                    Home = home?.Settlement?.Name?.ToString(),
                    Age = AiiRules.AgeWord(a.Age),
                    AtHome = atHome,
                });
                string knows = AiiRules.KnowsLine(KnownAt(home?.Settlement, k));
                string notes = knows.Length > 0 ? who + " " + knows : who;
                if (BattleSettings.CompatAiiPersonMemory && PersonIds.TryGetValue(a, out string pid) && people != null && people.TryGetValue(pid, out AiiRules.PersonEntry met))
                {
                    met.Seen = today;
                    string mem = AiiRules.MemoryLine(met, today);
                    if (mem.Length > 0) notes += " " + mem;
                }
                List<AiiWave1.PlaceIn> seen = w1.On.PointWay || w1.On.MarkPlace ? new List<AiiWave1.PlaceIn>() : null;
                turns[a.Index] = TurnText(ap, a.LookDirection.AsVec2, seen);
                notes = Wave1Notes(w1, a, co, home, ap, notes, seen);
                byIndex[a.Index] = new AiiRules.Resident(a.Index, SerialOf(a), name, notes);
            }
            Place here = WorldPlaces.RegionOf(pp);
            bool playerInTown = here?.Settlement != null && here.Settlement.IsTown && (here.Centre - pp).Length < here.Radius + 150f;
            _board = new AiiWave1.Board(w1.Offers, w1.On, playerInTown);
            return new AiiRules.Snapshot(now, byIndex, turns, TurnText(pp, me.LookDirection.AsVec2));
        }

        private static string NameFrom(CharacterObject co, bool female, long key, int attempt)
        {
            CultureObject c = co?.Culture;
            MBReadOnlyList<TextObject> names = female ? c?.FemaleNameList : c?.MaleNameList;
            if (names == null || names.Count == 0) return null;
            int h = (int)((key * 2654435761L + attempt * 40503L) & 0x7fffffff);
            return names[h % names.Count]?.ToString();
        }

        private static List<AiiRules.Known> KnownAt(Settlement s, long key)
        {
            var list = new List<AiiRules.Known>(AiiRules.MaxFacts);
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || s == null) return list;
            // the newest the place holds, most important first; a speaker keeps the same few (seeded by who they are)
            foreach (Fact f in k.HeldBy(s).OrderByDescending(f => (int)f.Importance).ThenByDescending(f => f.When).Take(AiiRules.MaxFacts))
                if (!string.IsNullOrEmpty(f.Text)) list.Add(new AiiRules.Known(f.Text, f.Truth == Truth.True));
            return list;
        }

        private static string TurnText(Vec2 at, Vec2 look, List<AiiWave1.PlaceIn> offer = null)
        {
            Place near = WorldPlaces.RegionOf(at);
            Settlement s = near?.Settlement;
            float d = near != null ? (at - near.Centre).Length : 0f;
            bool vt = s != null && (s.IsVillage || s.IsTown);
            var w = new AiiRules.WhereIn
            {
                Settlement = s?.Name?.ToString(),
                SettlementKind = s == null ? null : s.IsTown ? "town" : s.IsCastle ? "castle" : s.IsVillage ? "village" : null,
                MetresFrom = d,
                CompassFrom = near != null ? AiiRules.CompassOf(at.x - near.Centre.x, at.y - near.Centre.y) : null,
                Spot = near != null && d < near.Radius ? (s != null && s.IsTown ? "in the streets" : "among the houses")
                       : AiiRules.SpotWord(WorldPlaces.All.Count > 0 && WorldPlaces.OnRoad(at), d, vt),
                Lord = (s?.IsVillage == true ? s.Village?.Bound?.OwnerClan?.Leader : s?.OwnerClan?.Leader)?.Name?.ToString(),
                Realm = s?.MapFaction?.Name?.ToString(),
                Time = AiiRules.TimeWord(CampaignTime.Now.CurrentHourInDay),
                Season = CampaignTime.Now.GetSeasonOfYear.ToString().ToLowerInvariant(),
            };
            if (near != null && d < 150f) w.MetresFrom = 0f;
            var seen = new List<AiiRules.Seen>();
            foreach (Alive.Places.Place p in Alive.Places.All)
            {
                Vec2 to = p.At - at;
                float m = to.Length;
                if (m > AiiRules.SightMaxMetres) continue;
                seen.Add(new AiiRules.Seen(p.Name, m, AiiRules.Bearing(look.x, look.y, to.x, to.y)));
                Offer(offer, AiiWave1.MakeId("p_", p.Id), p.Name, p.At, to);
            }
            foreach (Place q in WorldPlaces.All)
            {
                if (q.Settlement == null || q == near && d < q.Radius) continue;   // (not the one he stands in)
                Vec2 to = q.Centre - at;
                float m = to.Length;
                if (m > AiiRules.SightMaxMetres) continue;
                seen.Add(new AiiRules.Seen(q.Settlement.Name.ToString(), m, AiiRules.Bearing(look.x, look.y, to.x, to.y)));
                Offer(offer, AiiWave1.MakeId("", q.Settlement.StringId), q.Settlement.Name.ToString(), q.Centre, to);
            }
            return AiiRules.WhereLine(w) + " " + AiiRules.SightLine(AiiRules.PickPlaces(seen)) + WeatherWorkText(s);
        }

        /// <summary>R-158 wave 1: a place in sight, by id, for the speaker's list of places to point out or mark.</summary>
        private static void Offer(List<AiiWave1.PlaceIn> offer, string id, string name, Vec2 at, Vec2 to)
        {
            if (offer == null || id.Length == 0) return;
            offer.Add(new AiiWave1.PlaceIn(id, name, to.Length, AiiRules.CompassOf(to.x, to.y)));
            _placeAt[id] = at;
        }
    }

    /// <summary>The bridge's per-tick work in the open world (added only when the bridge started).</summary>
    public sealed class AiiFactsLogic : MissionLogic
    {
        public override void OnMissionTick(float dt) => AiiFacts.Tick();
        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow) => AiiFacts.Removed(affected);
        public override void OnAgentBuild(Agent agent, Banner banner) => AiiFacts.Built(agent);
    }
}
