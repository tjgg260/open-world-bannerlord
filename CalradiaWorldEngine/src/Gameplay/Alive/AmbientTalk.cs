using System;
using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Ambient talk (R-94, tools/design/AMBIENT_TALK.md; battle_settings ambient_talk, needs voice_lines): townsfolk who stand together
    /// talk to each other out loud as the player walks by, people bark as the player passes, hawkers call. The rules (who, which set,
    /// how often, no repeats) are <see cref="AmbientTalkRules"/>'s; this logic feeds it the people within 30 m once a second and the
    /// world's tags every 10 s, and plays what it plans: each line a clip of the voice pack in the speaker's own voice (the one they
    /// have in a conversation, VoiceLines.AmbientVoice), on our own sound event at their head, with its lip sync on them. The pair turn
    /// to each other (SetLookAgent, as native's talk) and are let go at the end; nobody is moved. A conversation, a fight near the
    /// player, a screen, an interior or leaving the town stops it at once. Per frame: one mode check while something plays.
    /// </summary>
    public partial class AmbientTalk : MissionLogic
    {
        public static AmbientTalk Instance => Mission.Current?.GetMissionBehavior<AmbientTalk>();
        public static bool Enabled => BattleSettings.AmbientTalk && VoiceLines.Active;
        public const float RingMetres = 30f;
        private const string VoiceEvent = "event:/Extra/voiceover";

        /// <summary>Culture id -> its line table (ModuleData/AmbientTalk/&lt;culture&gt;.tsv), read once a game.</summary>
        private static readonly Dictionary<string, TalkTable> Tables = new Dictionary<string, TalkTable>();
        private static bool _tableTried;
        private static readonly Func<string, string, bool> HasClip = VoiceLines.HasClip;
        /// <summary>One director per culture: its cooldowns and no-repeat memory follow its own lines.</summary>
        private readonly Dictionary<string, AmbientTalkRules> _byCulture = new Dictionary<string, AmbientTalkRules>();
        private string _culture;
        /// <summary>Where the player is (a settlement or an interior pocket, null on the road): a scene stops when it changes.</summary>
        private object _place;

        /// <summary>One line as it was played, for the test and the log.</summary>
        public sealed class HeardLine
        {
            public int Seq, AgentIndex, Partner = -1;
            public string Kind, Set, Text, Voice, Path, Speaker;
            public float At, Dist, PartnerDist;
            public bool OnDisk, Started, Subtitled, LipSync;
            /// <summary>D107: said by someone walking past.</summary>
            public bool Passing;
            public string Level, Fact;
            /// <summary>A frame's parts (1 for a plain line), and the longest silence between two of them (ms, from our clock).</summary>
            public int Parts = 1, JoinGapMs;
            public override string ToString() =>
                $"#{Seq} {At:F1}s {Kind}{(Passing ? " in passing" : "")} {Set} {Speaker} (agent {AgentIndex}, voice {Voice}) at {Dist:F1} m: \"{Text}\" {(Started ? "playing" : "NOT playing")}" +
                $"{(OnDisk ? "" : ", clip NOT on disk")}{(LipSync ? ", lip sync" : ", NO lip sync file")}; {Level}" +
                (Parts > 1 ? $"; a frame in {Parts} parts, longest join {JoinGapMs} ms, about {Fact}" : "");
        }

        private sealed class Play
        {
            public TalkScene Scene;
            public int Turn;
            public Agent Speaker, A, B;
            public SoundEvent Sound;
            public float StartedAt, NextAt;
            public object Place;
            /// <summary>The playing line's clips in order (a frame: words, then a name...), and which one plays.</summary>
            public List<KeyValuePair<string, string>> Segs;
            public int Seg;
            public HeardLine Line;
            public float StoppedAt;
            public AmbientTalkRules Rules;
            /// <summary>D162: the playing part's clip (its words' length is in the pack's table), and whether its lips were let go.</summary>
            public string Clip;
            public bool LipsLet;
        }

        private AmbientTalkRules _rules;
        private readonly List<TalkPerson> _people = new List<TalkPerson>(64);
        private readonly List<Agent> _peopleAgents = new List<Agent>(64);
        private readonly Dictionary<Agent, string> _voiceOf = new Dictionary<Agent, string>();
        /// <summary>voice_neighbours: how near another's voice counts as a neighbour's.</summary>
        public const float NeighbourMetres = 25f;
        private readonly List<string> _nearVoices = new List<string>(16);
        /// <summary>line_fit: each person's trade (SpeakerTrades), read when first seen.</summary>
        private readonly Dictionary<Agent, string> _tradeOf = new Dictionary<Agent, string>();
        private readonly HashSet<string> _tags = new HashSet<string>();
        private Play _convo, _bark;
        private float _planTimer = 3f, _checkTimer, _tagsTimer, _lastHitNear = -100f;
        private bool _distLogged;

        public readonly List<HeardLine> Heard = new List<HeardLine>();
        public readonly List<string> Events = new List<string>();
        public int Lines, Convos, Barks, Ducks, Seq;
        /// <summary>D107: barks begun by someone walking past (ambient_talk_passing).</summary>
        public int PassingBarks;
        /// <summary>ambient_talk_passing, read once a planning second (not per person; a test word may pin it live).</summary>
        private bool _passing;
        public string LastDuck;
        public ICollection<string> Tags => _tags;
        /// <summary>The table of the culture the player is among now (or Vlandia's before the first look).</summary>
        public static TalkTable Table => Instance?._culture != null && Tables.TryGetValue(Instance._culture, out TalkTable t) ? t
                                       : Tables.TryGetValue("vlandia", out TalkTable v) ? v : null;
        /// <summary>The director of the culture the player is among now.</summary>
        public AmbientTalkRules Rules => _rules;
        public string Culture => _culture;
        public bool Playing => _convo != null || _bark != null;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            if (!BattleSettings.AmbientTalk) return;
            LoadTables();
            _rules = RulesFor("vlandia");
            HookReactions();   // R-148 pass_barks (AmbientTalk.React.cs)
        }

        private AmbientTalkRules RulesFor(string culture)
        {
            if (culture == null) return null;
            if (_byCulture.TryGetValue(culture, out AmbientTalkRules r)) return r;
            r = Tables.TryGetValue(culture, out TalkTable t) ? new AmbientTalkRules(t, 94 + culture.Length) { Rate = BattleSettings.AmbientTalkRate, Facts = _facts, Names = Names } : null;
            _byCulture[culture] = r;
            return r;
        }

        /// <summary>Every culture's table, once a game start (a few ms: about 1,800 lines, one hash each).</summary>
        private static void LoadTables()
        {
            if (_tableTried) return;
            _tableTried = true;
            LoadNames();
            foreach (string culture in AmbientTalkRules.Cultures)
            {
                try
                {
                    string path = Path.Combine(ModulePaths.Own, "ModuleData", "AmbientTalk", culture + ".tsv");
                    if (!File.Exists(path)) { Log.Info($"ambient talk: no line table at {path}"); continue; }
                    TalkTable t = TalkTable.Parse(File.ReadAllText(path));
                    foreach (string p in t.Problems) Log.Info($"ambient talk: {culture} table: {p}");
                    Tables[culture] = t;
                    Log.Info($"ambient talk: {culture}: {t.All.Count} lines ({t.Bodies.Count} conversation bodies, {t.Openers.Count} openers, {t.Closers.Count} closers, {t.Barks.Count} barks and calls), {t.Problems.Count} problems");
                }
                catch (Exception e) { Log.Info($"ambient talk: reading {culture}'s table threw {e.GetType().Name}: {e.Message}"); }
            }
        }

        private void Note(string what)
        {
            Events.Add($"{Mission.CurrentTime:F1}s {what}");
            if (Events.Count > 300) Events.RemoveAt(0);
            Log.Info("ambient talk: " + what);
        }

        public readonly Audio.CostMeter Cost = new Audio.CostMeter();

        public override void OnMissionTick(float dt)
        {
            if (!_tableTried) return;   // ambient_talk off at the mission's start
            Cost.Frame();
            Cost.Begin();
            try { Tick(dt); }
            finally { Cost.End(); }
            string line = Cost.Report("ambient talk", Mission.CurrentTime);
            if (line != null) Log.Info(line);
        }

        private void Tick(float dt)
        {
            if (BattleSettings.LipSyncGuard) { GuardLips(_convo); GuardLips(_bark); }   // D162: every frame, before native's next lip-sync update
            if (BattleSettings.TestLipStallMs > 0) { if (!StallAtWordsEnd(_convo)) StallAtWordsEnd(_bark); }
            if (_tell != null) TickTell();   // a "What news?" answer said aloud (AmbientTalk.Tell.cs): it is the conversation, never ducked by it
            if ((_convo != null || _bark != null) && Mission.Mode == MissionMode.Conversation) Duck("a conversation");
            if (_convo?.Segs != null) NextSegment(_convo);
            if (_bark?.Segs != null) NextSegment(_bark);
            // D107: a remark in passing comes from a walker; the voice goes with their head (one native call a frame while it plays)
            if (_bark != null && _bark.Scene.Passing && _bark.Sound != null && _bark.Speaker != null && _bark.Speaker.IsActive())
                _bark.Sound.SetPosition(_bark.Speaker.GetEyeGlobalPosition());
            if ((_checkTimer -= dt) <= 0f)
            {
                _checkTimer = 0.25f;
                try { Advance(ref _convo); Advance(ref _bark); }
                catch (Exception e) { Log.Info($"ambient talk: advancing threw {e.GetType().Name}: {e.Message}"); StopAll("an error"); }
            }
            if ((_planTimer -= dt) <= 0f)
            {
                _planTimer = 1f;
                try { PlanSecond(); }
                catch (Exception e) { Log.Info($"ambient talk: planning threw {e.GetType().Name}: {e.Message}"); _planTimer = 10f; }
            }
        }

        // ------------------------------------------------------------------------------------------------ what stops it

        /// <summary>The interior pocket the player is in (no allocation: Interiors.Current builds a description each call).</summary>
        private static object Pocket => Interiors.Interiors.Loader?.Inside;

        private static bool InTavern => Interiors.Interiors.Loader?.Inside?.Location?.Location == "tavern";

        /// <summary>Where the player is now: the interior pocket, else the settlement, else null (the road).</summary>
        private static object PlaceNow => Pocket ?? (object)TownLife.Inside;

        private TalkDuck DuckState(object scenePlace)
        {
            return new TalkDuck
            {
                InConversation = Mission.Mode == MissionMode.Conversation,
                InCombat = Context.OpenWorldCampaignContext.InPlayerFight || Mission.CurrentTime - _lastHitNear < 20f,
                ScreenOpen = !(TaleWorlds.ScreenSystem.ScreenManager.TopScreen is MissionScreen),
                InInterior = Pocket != null && !InTavern,
                PlaceChanged = !ReferenceEquals(scenePlace, PlaceNow),
            };
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            Agent me = Mission.MainAgent;
            if (!_tableTried || me == null || affectedAgent == null) return;
            if (affectedAgent == me || affectorAgent == me || affectedAgent.Position.DistanceSquared(me.Position) < 900f)
            {
                _lastHitNear = Mission.CurrentTime;
                if (Playing) Duck("combat");
            }
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (affectedAgent == null) return;
            _voiceOf.Remove(affectedAgent);
            _tradeOf.Remove(affectedAgent);
            if (_tell != null && _tell.Speaker == affectedAgent) StopTell("the speaker left");
            if (_convo != null && (_convo.A == affectedAgent || _convo.B == affectedAgent)) End(ref _convo, "a speaker left");
            if (_bark != null && _bark.A == affectedAgent) End(ref _bark, "the speaker left");
        }

        protected override void OnEndMission()
        {
            StopAll("the mission ends");
            StopTell("the mission ends");
            UnhookReactions();
            base.OnEndMission();
        }

        private void Duck(string why)
        {
            Ducks++;
            LastDuck = why;
            StopAll(why);
        }

        private void StopAll(string why)
        {
            End(ref _convo, why);
            End(ref _bark, why);
        }

        // ------------------------------------------------------------------------------------------------ playing

        private void Advance(ref Play p)
        {
            if (p == null) return;
            string duck = DuckState(p.Place).Reason;
            if (duck != null) { Ducks++; LastDuck = duck; End(ref p, duck); return; }
            if (!p.A.IsActive() || (p.B != null && !p.B.IsActive())) { End(ref p, "a speaker is gone"); return; }
            float now = Mission.CurrentTime;
            if (p.Sound != null)
            {
                bool over = ClipOver(p.Sound, p.Clip, now - p.StartedAt, 0.6f) || now - p.StartedAt > 25f;
                if (!over) return;
                bool more = p.Segs != null && p.Seg + 1 < p.Segs.Count;
                LineDone(p, keepSegs: more);
                if (more) { p.Seg++; if (!PlaySegment(p)) End(ref p, "a part's clip would not play"); return; }
                p.Segs = null;
                p.NextAt = now + 0.25f + (float)TownLife.Rng.NextDouble() * 0.45f;
                return;
            }
            if (now < p.NextAt) return;
            Agent me = Mission.MainAgent;
            if (p.Turn >= p.Scene.Turns.Count) { End(ref p, "played out"); return; }
            float parted = p.Scene.AtWork ? p.Rules.WorkPairMetres + 3f : 7f;   // (two at work stand at their spots, a ring apart)
            if (p.B != null && p.A.Position.DistanceSquared(p.B.Position) > parted * parted) { End(ref p, "the pair parted"); return; }
            TalkTurn turn = p.Scene.Turns[p.Turn];
            Agent speaker = turn.Person == p.A.Index ? p.A : p.B;
            float dist = me != null ? speaker.Position.Distance(me.Position) : 999f;
            if (!p.Rules.KeepPlaying(dist)) { End(ref p, $"the player walked off ({dist:F0} m)"); return; }
            if (!Speak(p, speaker, turn.Line, dist)) { End(ref p, "a clip would not play"); return; }
            p.Turn++;
        }

        private bool Speak(Play p, Agent speaker, TalkLine line, float dist)
        {
            _voiceOf.TryGetValue(speaker, out string voice);
            // A frame is said in parts, each its own clip in this voice: the words, then the name, as one line.
            List<KeyValuePair<string, string>> segs = TalkFrames.Segments(line, p.Scene.Fact, Names);
            string text = TalkFrames.Render(line, p.Scene.Fact, Names);
            var h = new HeardLine
            {
                Seq = ++Seq, At = Mission.CurrentTime, AgentIndex = speaker.Index, Kind = p.Scene.Kind.ToString().ToLowerInvariant(), Set = p.Scene.SetId,
                Text = text, Voice = voice, Speaker = speaker.Name?.ToString(), Dist = dist, Parts = segs.Count, Fact = p.Scene.Fact?.ToString(), Passing = p.Scene.Passing,
            };
            Agent other = speaker == p.A ? p.B : p.A;
            if (other != null) { h.Partner = other.Index; h.PartnerDist = other.Position.Distance(speaker.Position); }
            Heard.Add(h);
            if (Heard.Count > 400) Heard.RemoveAt(0);
            p.Speaker = speaker;
            p.Line = h;
            p.Segs = segs;
            p.Seg = 0;
            h.OnDisk = h.LipSync = true;
            if (!PlaySegment(p)) return false;
            p.Rules.Heard(line, Mission.CurrentTime);
            Lines++;
            if (BattleSettings.AmbientTalkSubtitles && p.Rules.Subtitle(dist))
            {
                h.Subtitled = true;
                InformationManager.DisplayMessage(new InformationMessage($"{Who(speaker)}: \"{text}\"", new Color(0.82f, 0.8f, 0.72f)));
            }
            Log.Info("ambient talk: " + h);
            return true;
        }

        /// <summary>A frame's next part, the moment the one before stops (per frame, while a frame plays): the join.</summary>
        private void NextSegment(Play p)
        {
            if (p.Sound == null || p.Seg + 1 >= p.Segs.Count) return;
            float now = Mission.CurrentTime;
            if (!ClipOver(p.Sound, p.Clip, now - p.StartedAt, 0.15f)) return;
            p.Line.JoinGapMs = Math.Max(p.Line.JoinGapMs, 0);
            LineDone(p, keepSegs: true);
            p.Seg++;
            if (!PlaySegment(p)) { p.Segs = null; p.NextAt = now; }
        }

        /// <summary>Plays the current part of the line: our own sound event at the speaker's head, and its lip sync on the speaker.</summary>
        private bool PlaySegment(Play p)
        {
            Agent speaker = p.Speaker;
            HeardLine h = p.Line;
            _voiceOf.TryGetValue(speaker, out string voice);
            string path = VoiceLines.ClipPath(voice, p.Segs[p.Seg].Key);
            if (p.Seg == 0) h.Path = path;
            p.Clip = path;
            p.LipsLet = false;
            // (No file calls here, on the main thread: VoiceLines.NoteClip found the clip and its lip sync on disk when the pack was read,
            // and a clip it did not find has no path, so its line is never planned.)
            if (path == null) { h.OnDisk = false; return false; }
            // R-158 (compat_aii_voice_owner): a person AI Influence has voiced is not voiced by our pack too (one voice per person).
            if (p.Seg == 0 && !Compat.AiiFacts.MayVoice(speaker)) { Note("voiced by AI Influence: our line stays unvoiced"); return false; }
            bool flat = !BattleSettings.AmbientTalk3d;
            SoundEvent se = SoundEvent.CreateEventFromExternalFile(VoiceEvent, path, Mission.Scene, !flat, false);
            if (se == null || !se.IsValid) { Note($"no sound event for {path}"); return false; }
            // Audible at 10-15 m (the user, 11-14: "I want the voicelines to be audible"): in 3D, full volume out to ambient_talk_near
            // metres, fading to nothing at ambient_talk_far; flat (ambient_talk_3d 0), full volume wherever the hearing radius lets it play.
            float near = BattleSettings.AmbientTalkNear, far = Math.Max(BattleSettings.AmbientTalkFar, near + 1f);
            if (!flat) se.SetEventMinMaxDistance(new Vec3(near, far, 0f));
            se.SetPosition(speaker.GetEyeGlobalPosition());
            bool started = se.Play();
            h.Started = p.Seg == 0 ? started : h.Started && started;
            int id = se.GetSoundId();
            // Lip sync: native's own Rhubarb player on the speaker, keyed to this sound (the clip's .xml beside its .ogg).
            string xml = path.Substring(0, path.Length - 4) + ".xml";
            if (BattleSettings.AmbientNoLips)
            {
                // D162 fallback (ambient_no_lips): the voice plays, native's lip sync is never given an ambient sound, so it can never
                // look up a released one.
                h.LipSync = false;
                p.LipsLet = true;
            }
            else if (BattleSettings.LipSyncGuard && (!started || id < 0 || !se.IsValid))
            {
                // D162: never give native's lip sync a sound that is not playing (it looks the sound up every update).
                h.LipSync = false;
                p.LipsLet = true;
                Note($"lip sync skipped: the sound did not start (id {id}, {path})");
            }
            else
            {
                try { speaker.AgentVisuals?.StartRhubarbRecord(xml, id); }
                catch (Exception e) { Note($"lip sync threw {e.GetType().Name}"); h.LipSync = false; }
            }
            Vec3 mm = se.GetEventMinMaxDistance();
            h.Level = flat ? $"flat, full volume within {p.Rules.HearMax:F0} m" : $"3D, full to {near:F0} m, silent at {far:F0} m (event reads {mm.x:F1}/{mm.y:F1})";
            if (!_distLogged)
            {
                _distLogged = true;
                Note($"the voice level: {h.Level}; clips made at -14 LUFS (native's median -13.9)");
            }
            if (p.Seg > 0 && p.Sound == null) h.JoinGapMs = Math.Max(h.JoinGapMs, (int)((Mission.CurrentTime - p.StoppedAt) * 1000f));
            p.Sound = se;
            p.StartedAt = Mission.CurrentTime;
            return true;
        }

        private static string Who(Agent a)
        {
            if (a.Character is CharacterObject c)
            {
                string role = VoiceLines.RoleOf(c);
                if (role == "merchant") return "A trader";
                if (role == "guard") return "A guard";
                if (role == "keeper") return "The keeper";
            }
            return a.IsFemale ? (a.Age >= 50f ? "An old woman" : "A townswoman") : (a.Age >= 50f ? "An old man" : "A townsman");
        }

        /// <summary>A clip ended or was stopped: the sound let go and the speaker's lip sync too (native lets its own go the same way).
        /// keepSegs: between a frame's parts (the speaker stays, the next part follows at once).</summary>
        private static void LineDone(Play p, bool keepSegs = false)
        {
            p.StoppedAt = Mission.Current?.CurrentTime ?? 0f;
            // D162: the lips first, while the sound they read is still alive; then the sound.
            if (p.Speaker != null && !p.LipsLet && !InNativeTalk(p.Speaker))
            {
                try { p.Speaker.AgentVisuals?.StartRhubarbRecord("", -1); } catch (Exception) { }
            }
            p.LipsLet = true;
            if (p.Sound != null)
            {
                try { if (p.Sound.IsValid) p.Sound.Stop(); } catch (Exception) { }
                p.Sound = null;
            }
            if (!keepSegs) p.Speaker = null;
        }

        /// <summary>D162 (lip_sync_guard): whether a playing part is over. A clip made since D162 has its words' length in the pack's table
        /// and runs on in silence: it is over when its words are, with its sound still alive. One made before: when its sound stops.</summary>
        private static bool ClipOver(SoundEvent se, string clip, float elapsed, float settle) =>
            // (ambient_no_lips too: a tailed clip runs 3 s of silence after its words; waiting for its sound to stop would leave every
            // line hanging 3 s before the answer)
            AmbientTalkRules.ClipOver(elapsed, BattleSettings.LipSyncGuard || BattleSettings.AmbientNoLips ? VoiceLines.TalkSeconds(clip) : 0f, se.IsPlaying(), settle);

        /// <summary>D162, every frame: native's lip sync looks up its sound by id each update and calls through a null pointer when the
        /// sound is gone (Native+0x6CF67E, run 20261202_113053). So the speaker's lips are let go the frame the words end, while a clip
        /// made since D162 still runs on in silence, not at the next quarter-second check. (A clip made before D162 has no silent tail:
        /// its lips go the frame its sound is seen stopped, which narrows the window but cannot close it across one long frame.)</summary>
        private void GuardLips(Play p)
        {
            if (p?.Sound == null || p.Speaker == null || p.LipsLet) return;
            if (!AmbientTalkRules.ClipOver(Mission.CurrentTime - p.StartedAt, VoiceLines.TalkSeconds(p.Clip), p.Sound.IsPlaying(), 0.15f)) return;
            p.LipsLet = true;
            if (InNativeTalk(p.Speaker)) return;
            try { p.Speaker.AgentVisuals?.StartRhubarbRecord("", -1); } catch (Exception) { }
            LipsLetEarly++;
        }

        public int LipsLetEarly, LipStalls;
        private float _lastLipStall = -999f;

        /// <summary>D162's test lever (test_lip_stall_ms, a test switch, 0 in play): a long frame landed on a line's end, the case that
        /// crashed run 20261202_113053. When a playing line's words end within the next quarter second, the main thread sleeps that
        /// many ms (at most once every 20 s), so the words end inside the stall. Only lines with a talk length (a tailed pack).</summary>
        private bool StallAtWordsEnd(Play p)
        {
            // (not gated on held lips: with ambient_no_lips they are never held, and the stall must still land at the words' end;
            // run 20261202_215518... 232234 stalled 0 times for that reason)
            if (p?.Sound == null) return false;
            float now = Mission.CurrentTime;
            if (now - _lastLipStall < 20f) return false;
            float talk = VoiceLines.TalkSeconds(p.Clip), elapsed = now - p.StartedAt;
            if (talk <= 0f || elapsed < talk - 0.25f || elapsed >= talk) return false;
            _lastLipStall = now;
            LipStalls++;
            Note($"test: a {BattleSettings.TestLipStallMs} ms frame at {elapsed:F2} s of a {talk:F2} s line's words ({p.Clip})");
            System.Threading.Thread.Sleep(BattleSettings.TestLipStallMs);
            return true;
        }

        /// <summary>Native's talk owns this agent's voice and lips now: ours must not let go of them.</summary>
        private static bool InNativeTalk(Agent a)
        {
            try { return Mission.Current?.Mode == MissionMode.Conversation && Campaign.Current?.ConversationManager?.OneToOneConversationAgent == a; }
            catch (Exception) { return false; }
        }

        private void End(ref Play p, string why)
        {
            if (p == null) return;
            Play done = p;
            p = null;
            LineDone(done);
            foreach (Agent a in new[] { done.A, done.B })
            {
                if (a == null || !a.IsActive() || InNativeTalk(a)) continue;
                try { if ((done.B != null && !done.Scene.AtWork) || done.Scene.Passing) a.ResetLookAgent(); } catch (Exception) { }
            }
            done.Rules.Ended(done.Scene, Mission.CurrentTime, _tags);
            Note($"{done.Scene} ended after {done.Turn} of {done.Scene.Turns.Count} lines: {why}");
        }

        // ------------------------------------------------------------------------------------------------ planning

        private void PlanSecond()
        {
            if (!Enabled) { if (Playing) StopAll("switched off"); return; }
            Agent me = Mission.MainAgent;
            if (me == null) return;
            object place = PlaceNow;
            if (DuckState(place).Reason != null) return;
            Settlement s = TownLife.Inside;
            if ((_tagsTimer -= 1f) <= 0f || !ReferenceEquals(place, _place))
            {
                _tagsTimer = 10f;
                _place = place;
                Settlement near = s ?? NearestSettlement();
                _culture = near?.Culture?.StringId;
                _rules = RulesFor(_culture);
                if (near != null) RefreshTags(near, s == null, me);
            }
            else RefreshPlayerTags(me);
            RefreshValley(me);   // AmbientTalk.Valley.cs: the gangs, flocks, mills and inns near the player
            if (_rules == null) return;   // no table for this culture: silent
            _passing = BattleSettings.AmbientTalkPassing;
            _rules.PassingBarks = _passing;
            Gather(me, s == null);
            float now = Mission.CurrentTime;
            if (_convo == null && _people.Count >= 2)
            {
                TalkScene scene = _rules.PlanConvo(now, _people, _tags, HasClip);
                if (scene != null)
                {
                    Agent a = AgentOf(scene.A), b = AgentOf(scene.B);
                    _convo = new Play { Scene = scene, A = a, B = b, NextAt = now, Place = place, Rules = _rules };
                    if (!scene.AtWork)   // two at work keep working: they talk without turning round
                    {
                        a.SetLookAgent(b);
                        b.SetLookAgent(a);
                    }
                    Convos++;
                    Note($"{scene} begins: {a.Name} (agent {a.Index}, {_voiceOf[a]}) and {b.Name} (agent {b.Index}, {_voiceOf[b]}), " +
                         $"{a.Position.Distance(me.Position):F1} m from the player, {a.Position.Distance(b.Position):F1} m apart; tags {string.Join(" ", _tags)}");
                }
            }
            if (_bark == null && _people.Count >= 1)
            {
                bool convoNear = _convo?.Speaker != null && _convo.Speaker.Position.Distance(me.Position) <= _rules.BarkQuietNearConvo;
                TalkScene scene = _rules.PlanBark(now, _people, _tags, HasClip, convoNear);
                if (scene != null)
                {
                    Agent a = AgentOf(scene.A);
                    _bark = new Play { Scene = scene, A = a, NextAt = now, Place = place, Rules = _rules };
                    Barks++;
                    if (scene.Passing)   // D107: they say it over their shoulder as they go by, looking at the player
                    {
                        PassingBarks++;
                        a.SetLookAgent(me);
                    }
                    Note($"{scene} begins: {a.Name} (agent {a.Index}, {_voiceOf[a]}), {a.Position.Distance(me.Position):F1} m from the player" +
                         (scene.Passing ? $", in passing at {a.GetCurrentVelocity().Length:F1} m/s" : ""));
                }
            }
        }

        private Agent AgentOf(int id)
        {
            for (int i = 0; i < _people.Count; i++) if (_people[i].Id == id) return _peopleAgents[i];
            return null;
        }

        /// <summary>The people within the ring, refilled in place (no allocation once the lists have grown).</summary>
        /// <summary>On the road, the settlement whose land it is (the nearest): its culture speaks, its realm's news is heard.</summary>
        private static Settlement NearestSettlement()
        {
            var party = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty;
            return party == null ? null : Helpers.SettlementHelper.FindNearestSettlementToMobileParty(party, TaleWorlds.CampaignSystem.Party.MobileParty.NavigationType.All, x => x.IsTown || x.IsCastle || x.IsVillage);
        }

        private void Gather(Agent me, bool road)
        {
            _people.Clear();
            _peopleAgents.Clear();
            Vec3 at = me.Position;
            Vec2 look = me.LookDirection.AsVec2;
            if (look.LengthSquared > 0.001f) look = look.Normalized();
            float ring2 = RingMetres * RingMetres;
            MBReadOnlyList<Agent> all = Mission.Agents;
            for (int i = 0; i < all.Count; i++)
            {
                Agent a = all[i];
                if (a == me || !a.IsHuman || !a.IsActive() || a.HasMount || a.Age < 16f) continue;
                float d2 = a.Position.DistanceSquared(at);
                if (d2 > ring2) continue;
                if (!(a.Character is CharacterObject c)) continue;
                if (!_voiceOf.TryGetValue(a, out string voice))
                {
                    // voice_neighbours: the voices of those already heard within NeighbourMetres, so this one gets another.
                    _nearVoices.Clear();
                    if (BattleSettings.VoiceNeighbours)
                        foreach (var kv in _voiceOf)
                            if (kv.Value != null && kv.Key.IsActive() && kv.Key.Position.DistanceSquared(a.Position) < NeighbourMetres * NeighbourMetres) _nearVoices.Add(kv.Value);
                    voice = VoiceLines.AmbientVoice(c, a, _nearVoices);
                    _voiceOf[a] = voice;
                    // line_fit: what the person does, read once when first seen (a musician at work, a caravan's guard, a villager).
                    bool caravan = (a.Origin?.BattleCombatant as PartyBase)?.MobileParty?.IsCaravan == true;
                    _tradeOf[a] = SpeakerTrades.TradeOf(c.Occupation.ToString(), caravan, road || _tags.Contains("village"));
                }
                if (voice == null) continue;
                string trade = BattleSettings.LineFit && _tradeOf.TryGetValue(a, out string t) ? t : null;
                if (trade == SpeakerTrades.Entertainer) continue;   // on duty: they play and run the games, they don't gossip
                float dist = (float)Math.Sqrt(d2);
                Vec2 toThem = (a.Position - at).AsVec2;
                Vec2 toMe = toThem * -1f;
                if (dist > 0.01f) { toThem = toThem * (1f / dist); toMe = toMe * (1f / dist); }
                Vec2 theirLook = a.LookDirection.AsVec2;
                if (theirLook.LengthSquared > 0.001f) theirLook = theirLook.Normalized();
                bool busy = (_convo != null && (_convo.A == a || _convo.B == a)) || (_bark != null && _bark.A == a);
                // standing still in a settlement (a pair already together); on the road walking too (travellers talk as they go).
                // D107 (ambient_talk_passing): a walker in a settlement is free too, but only to remark in passing (TalkPerson.Walking).
                bool still = road || a.GetCurrentVelocity().LengthSquared < 0.05f;
                _people.Add(new TalkPerson
                {
                    Id = a.Index,
                    Role = VoiceLines.RoleOf(c),
                    Trade = trade,
                    Voice = voice,
                    X = a.Position.x,
                    Y = a.Position.y,
                    Dist = dist,
                    InFront = Vec2.DotProduct(look, toThem) > -0.17f,
                    FacesPlayer = Vec2.DotProduct(theirLook, toMe) > -0.34f,
                    Free = !busy && (still || _passing),
                    AtWork = _atWork.Contains(a),
                    Walking = !still,
                });
                _peopleAgents.Add(a);
            }
        }

        // ------------------------------------------------------------------------------------------------ the world's tags

        /// <summary>The world's tags (AMBIENT_TALK.md section 4), every 10 s: native state and what the town has heard.</summary>
        private void RefreshTags(Settlement s, bool road, Agent me)
        {
            _tags.Clear();
            if (road) _tags.Add("road");
            else if (Pocket != null) _tags.Add("tavern");   // the only interior that talks (DuckState)
            else if (s.IsVillage) _tags.Add("village");
            else if (s.IsCastle) _tags.Add("castle");
            else _tags.Add("street");
            if (!road && s.IsTown && s.HasPort) _tags.Add("port");
            if (Festivals.Festivals.HolyDay(s) != null) _tags.Add("festival");
            IFaction realm = s.MapFaction;
            bool war = false;
            if (realm != null) foreach (Kingdom k in Kingdom.All) if (k != realm && realm.IsAtWarWith(k)) { war = true; break; }
            _tags.Add(war ? "war" : "peace");
            if (s.IsUnderSiege) _tags.Add("siege");
            Town town = s.Town;
            if (town != null)
            {
                float change = town.FoodChange;
                if (town.FoodStocks <= 0f || (change < 0f && town.FoodStocks / -change < 7f)) _tags.Add("famine");
                if (town.Loyalty < 30f || town.Security < 25f) _tags.Add("unrest");
                if (town.Prosperity > 6000f) _tags.Add("prosper");
                else if (town.Prosperity < 2000f) _tags.Add("poor");
            }
            var kb = Knowledge.KnowledgeBehavior.Instance;
            if (kb != null)
            {
                double nowH = CampaignTime.Now.ToHours;
                foreach (Knowledge.Fact f in kb.HeldBy(s))
                {
                    double age = f.AgeHours(nowH);
                    if (f.Kind == Knowledge.FactKind.Battle && age < 72) _tags.Add("battle");
                    else if (f.Kind == Knowledge.FactKind.Raid && age < 120) _tags.Add("raid");
                    else if (f.Kind == Knowledge.FactKind.Siege && age < 72) _tags.Add("siege");
                }
            }
            if (TownLife.Raining(s)) _tags.Add("rain"); else _tags.Add("clear");
            CampaignTime.Seasons season = WorkCalendar.Season;
            _tags.Add(season == CampaignTime.Seasons.Spring ? "spring" : season == CampaignTime.Seasons.Summer ? "summer" : season == CampaignTime.Seasons.Autumn ? "autumn" : "winter");
            if (season == CampaignTime.Seasons.Winter) _tags.Add("cold");
            else if (season == CampaignTime.Seasons.Summer) _tags.Add("hot");
            float h = WorkCalendar.Hour;
            _tags.Add(h >= 5f && h < 11f ? "morning" : h >= 11f && h < 17f ? "day" : h >= 17f && h < 21f ? "evening" : "night");
            if (h >= 7f && h < 15f && s.IsTown && !road) _tags.Add("market");
            Clan clan = Clan.PlayerClan;
            int tier = clan?.Tier ?? 0;
            _tags.Add(tier <= 1 ? "fame0" : tier == 2 ? "fame1" : tier <= 4 ? "fame2" : "fame3");
            if (realm != null && realm.MainHeroCrimeRating > 30f) _tags.Add("crime");
            if (clan != null && (clan.Settlements.Count > 0 || clan.Kingdom?.Leader == Hero.MainHero)) _tags.Add("noble");
            _tags.Add(Hero.MainHero?.Culture == s.Culture ? "local" : "stranger");
            RefreshPlayerTags(me);
            RefreshFacts(s);
        }

        /// <summary>The player's own state (a weapon in hand, a horse), every second.</summary>
        private void RefreshPlayerTags(Agent me)
        {
            bool armed = me.GetPrimaryWieldedItemIndex() != EquipmentIndex.None;
            if (armed) _tags.Add("armed"); else _tags.Remove("armed");
            if (me.HasMount) _tags.Add("mounted"); else _tags.Remove("mounted");
        }
    }
}
