using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Pacing;
using SandBox.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using E = CalradiaWorldEngine.Gameplay.Camp.CampEveningRules.Event;
using T = CalradiaWorldEngine.Gameplay.Camp.CompanionRequestRules.Topic;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// R-151 the evening at camp (tools/design/CAMP_EVENING.md). camp_life_fire: [T] in open country in the evening makes
    /// camp in the world (PlayerCamp, held up by <see cref="Holds"/>, no wait menu) and one event plays at the first fire,
    /// chosen by <see cref="CampEveningRules"/>: a song (a native tavern instrument and track), a story, a quarrel or a
    /// deserter brought in (each answered in a dialogue), the surgeon's night. [T] again sleeps (CampRest's wait menu).
    /// companion_requests: one companion a night walks over and talks (<see cref="CompanionRequestRules"/>), dialogue only.
    /// Ticks twice a second while the camp is up; nothing saved (tonight's memory, promises and who asked last live for
    /// the session).
    /// </summary>
    public class CampEvening : MissionLogic
    {
        public static CampEvening Instance => Mission.Current?.GetMissionBehavior<CampEvening>();
        /// <summary>The evening keeps the camp up (PlayerCamp).</summary>
        public static bool Holds => BattleSettings.CampLifeFire && Instance != null && Instance._active;

        // ---- counters and the last of each, for the test word
        public static int Evenings, EventsPlayed, Requests, Answers, PromisesKept, PromisesBroken, Fish;
        public static string LastEvent = "", LastWhy = "", LastRequest = "", LastAnswer = "", LastEnd = "";

        // ---- the session's memory (cleared with the world)
        private static E _lastNight = E.None;
        private static double _floggedDay = -100;
        private static readonly Dictionary<Hero, double> AskedDay = new Dictionary<Hero, double>();
        private static readonly Dictionary<Hero, double> HomeSeenDay = new Dictionary<Hero, double>();
        private static readonly List<Promise> Promises = new List<Promise>();
        internal static readonly bool WorldStateAsked = WorldStatics.Register("CampEvening.AskedDay", () => AskedDay.Clear(), () => AskedDay.Count);
        internal static readonly bool WorldStateHome = WorldStatics.Register("CampEvening.HomeSeenDay", () => HomeSeenDay.Clear(), () => HomeSeenDay.Count);
        internal static readonly bool WorldStatePromises = WorldStatics.Register("CampEvening.Promises", () => Promises.Clear(), () => Promises.Count);
        internal static readonly bool WorldStateNight = WorldStatics.Register("CampEvening._lastNight", () => { _lastNight = E.None; _floggedDay = -100; }, () => _lastNight != E.None ? 1 : 0);

        private sealed class Promise { public Hero Who; public T Topic; public double Due; public Settlement Home; }

        private enum Stage { Settling, Playing, Talking, Done }

        private bool _active, _sleeping, _hinted;
        private Vec2 _centre;
        private float _t, _tick, _begun, _stageAt, _nextBeat, _nextThreat, _nextPromise;
        private E _event;
        private Stage _stage;
        private int _answer;
        private readonly List<Agent> _actors = new List<Agent>();
        private readonly List<Agent> _scratch = new List<Agent>();
        private readonly List<int> _prefabs = new List<int>();
        private Agent _musician;
        private SoundEvent _track;
        private int _line;

        // the companion who comes over
        private Agent _comer;
        private Hero _comerHero;
        private T _topic;
        private Stage _request;
        private float _requestAt;

        // the conversation now open with one of ours: the quarreller, the deserter or the companion
        private static Agent _talking;
        internal static readonly bool WorldStateTalking = WorldStatics.Register("CampEvening._talking", () => _talking = null, () => _talking != null ? 1 : 0);
        private static string _talkKind = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // ---- for play:camp_evening
        public bool Active => _active;
        public E TonightsEvent => _event;
        public bool EventDone => _stage == Stage.Done;
        public bool RequestDone => _request == Stage.Done;
        public Agent EventMan => _actors.Count > 0 ? _actors[0] : null;
        public Agent Comer => _comer;

        /// <summary>CampRest's [T]: true when the evening took the key (made camp in the world, or went to sleep from it).</summary>
        public static bool OnRestKey()
        {
            CampEvening me = Instance;
            if (!BattleSettings.CampLifeFire || me == null || Campaign.Current == null) return false;
            if (me._active)
            {
                if (me._stage == Stage.Talking || me._request == Stage.Talking) return true;   // (not in the middle of it)
                string why = CampRest.TryRest();
                if (why != null) InformationManager.DisplayMessage(new InformationMessage(why));
                else { me._sleeping = true; me.Quiet("sleep"); Log.Info("camp evening: to sleep (the wait menu)"); }
                return true;
            }
            if (!CampEveningRules.IsEvening(CampaignTime.Now.CurrentHourInDay) || MobileParty.MainParty.CurrentSettlement != null) return false;
            if (!PlayerCamp.Enabled || PlayerCamp.Instance == null || Mission.Current?.MainAgent == null) return false;
            string no = CampRest.Refusal();
            if (no != null) { InformationManager.DisplayMessage(new InformationMessage(no)); return true; }
            me.Begin();
            return true;
        }

        private void Begin()
        {
            _active = true;
            _sleeping = _hinted = false;
            _centre = Mission.MainAgent.Position.AsVec2;
            _begun = _t;
            _stage = Stage.Settling;
            _request = Stage.Settling;
            _answer = 0;
            _nextThreat = _t + 10f;
            MobileParty.MainParty.SetMoveModeHold();
            CampEveningRules.Night n = Tonight();
            int seed = (int)CampaignTime.Now.ToDays * 31 + MobileParty.MainParty.Id.GetHashCode();
            _event = CampEveningRules.Pick(n, seed);
            _incident = null;
            if (BattleSettings.CampIncidents && CampIncidents.Current?.Waiting != null) _event = E.Incident;   // a native incident held for tonight (taken at the fire)
            Evenings++;
            LastEvent = _event.ToString();
            LastWhy = $"morale {n.Morale:F0}, food {n.FoodDays:F1} days, unpaid {n.Unpaid}, wounded {n.WoundedShare:P0}, {n.Men} men, won lately {n.WonLately}, last night {n.Last}, deserters held off {n.DeserterBanned}";
            Log.Info($"camp evening: camp made at ({_centre.x:F0},{_centre.y:F0}) at {CampaignTime.Now.CurrentHourInDay:F1}h without the menu; tonight {_event} ({LastWhy})");
            InformationManager.DisplayMessage(new InformationMessage("You make camp as the light goes."));
        }

        private static CampEveningRules.Night Tonight()
        {
            MobileParty p = MobileParty.MainParty;
            TroopRoster r = p.MemberRoster;
            double today = CampaignTime.Now.ToDays;
            return new CampEveningRules.Night
            {
                Morale = p.Morale,
                FoodDays = p.GetNumDaysForFoodToLast(),
                Unpaid = p.HasUnpaidWages > 0f,
                WoundedShare = r.TotalManCount > 0 ? (float)r.TotalWounded / r.TotalManCount : 0f,
                Men = Math.Max(0, r.TotalHealthyCount - 1),
                WonLately = DaysSince(Companions.DeedKind.Victory) <= 2,
                Last = _lastNight,
                DeserterBanned = today - _floggedDay < CampEveningRules.FlogBanNights,
            };
        }

        private static double DaysSince(Companions.DeedKind kind, Companions.DeedKind? or = null)
        {
            IReadOnlyList<Companions.Deed> all = Companions.Deeds.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (all[i].Kind == kind || (or.HasValue && all[i].Kind == or.Value)) return all[i].When.ElapsedDaysUntilNow;
            }
            return 1e6;
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.CampLifeFire || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            if ((_tick -= dt) > 0f) return;
            _tick = 0.5f;
            try
            {
                if (BattleSettings.CompanionRequests && _t >= _nextPromise) { _nextPromise = _t + 10f; KeepPromises(); }
                if (_leaving != null && (_t > _leaveBy || (_leaving.Position.AsVec2 - _centre).Length > 100f))
                {
                    Log.Info($"camp evening: {_leaving.Name} gone into the dark");
                    _leaving.FadeOut(false, true);
                    _leaving = null;
                }
                if (_active) Evening();
            }
            catch (Exception ex)
            {
                Log.Info($"camp evening: failed: {ex.GetType().Name}: {ex.Message}");
                End("failed");
            }
        }

        private void Evening()
        {
            Agent me = Mission.MainAgent;
            PlayerCamp camp = PlayerCamp.Instance;
            bool menuUp = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu;
            if (_sleeping)
            {
                if (!menuUp && !Campaign.Current.ConversationManager.IsConversationInProgress && !Companions.Campfire.RemakeCamp && !Companions.Campfire.Active) End("slept");
                return;
            }
            if (menuUp) { _sleeping = true; Quiet("sleep"); return; }   // the wait menu by another way
            if (me == null || camp == null) { End("no player"); return; }
            if ((me.Position.AsVec2 - _centre).Length > CampEveningRules.CampRadius && !Talking) { End("rode on"); return; }
            if (_t >= _nextThreat)
            {
                _nextThreat = _t + 10f;
                MobileParty threat = CampRest.Threat();
                if (threat != null) { CampRest.CountInterrupt(); End("threat"); InformationManager.DisplayMessage(new InformationMessage($"You break camp: {threat.Name} is coming near.")); return; }
            }
            if (!camp.Pitched) return;
            switch (_stage)
            {
                case Stage.Settling:
                    if (_t - _begun >= 20f) StartEvent(camp);
                    break;
                case Stage.Playing:
                    PlayEvent(camp, me);
                    break;
                case Stage.Talking:
                    if (!Talking) { _stage = Stage.Done; _talking = null; Resolve(camp); }
                    break;
            }
            if (BattleSettings.CompanionRequests && (_stage == Stage.Done || _event == E.None) && _t - _begun >= 30f) Request(camp, me);
            if (!_hinted && _stage == Stage.Done && (!BattleSettings.CompanionRequests || _request == Stage.Done))
            {
                _hinted = true;
                InformationManager.DisplayMessage(new InformationMessage($"The fires burn low. [{CampRest.RestKey}] sleep"));
            }
        }

        private static bool Talking => _talking != null && Campaign.Current.ConversationManager.IsConversationInProgress;

        // ---- tonight's event

        private void StartEvent(PlayerCamp camp)
        {
            _stageAt = _t;
            _nextBeat = _t + 3f;
            _line = 0;
            _actors.Clear();
            camp.SittingMen(_scratch);
            Vec2 fire = camp.FirstFire;
            _scratch.RemoveAll(a => !(a.Character is CharacterObject c) || c.IsHero);
            _scratch.Sort((a, b) => (a.Position.AsVec2 - fire).LengthSquared.CompareTo((b.Position.AsVec2 - fire).LengthSquared));
            bool ok;
            switch (_event)
            {
                case E.Song: ok = StartSong(camp, fire); break;
                case E.Story: ok = StartStory(camp, fire); break;
                case E.Quarrel: ok = StartQuarrel(camp, fire); break;
                case E.Deserter: ok = StartDeserter(camp); break;
                case E.Surgeon: ok = _scratch.Count > 0; break;
                case E.Incident: ok = StartIncident(camp, fire); break;
                default: ok = false; break;
            }
            if (!ok)
            {
                Log.Info($"camp evening: {_event} could not start ({_scratch.Count} men sitting at the first fire); a quiet night");
                foreach (Agent a in _actors) camp.GiveBack(a);
                _actors.Clear();
                _event = E.None;
                _stage = Stage.Done;
                return;
            }
            _stage = Stage.Playing;
            EventsPlayed++;
            _lastNight = _event;
            Log.Info($"camp evening: {_event} begins with {_actors.Count} men ({string.Join(", ", _actors.Select(a => a.Name))})");
        }

        private void PlayEvent(PlayerCamp camp, Agent me)
        {
            float age = _t - _stageAt;
            if (_actors.Count == 0 && _event != E.Surgeon) { Finish(camp); return; }   // (its man gone: killed, removed)
            switch (_event)
            {
                case E.Song:
                    if (age > 6f && (_track == null || !_track.IsPlaying() || age > 170f)) { Cheer(3); Finish(camp); }
                    else if (_t >= _nextBeat && age > 20f) { _nextBeat = _t + 25f + _line++ % 3 * 7f; Cheer(1); }
                    break;
                case E.Story:
                    if (_t >= _nextBeat)
                    {
                        _nextBeat = _t + 7f;
                        Agent teller = _actors[0];
                        if (_line < StoryLines.Length / 4) { Say(teller, StoryLine(_line)); Gesture(teller, "act_bar_talk_to_" + (1 + _line % 5), "act_argue"); _line++; }
                        else { Cheer(3); Finish(camp); }
                    }
                    break;
                case E.Quarrel:
                    if (_actors.Count == 2 && (me.Position.AsVec2 - _actors[0].Position.AsVec2).Length < 4f && !Campaign.Current.ConversationManager.IsConversationInProgress)
                    {
                        if (Talk(_actors[0], "quarrel")) { _stage = Stage.Talking; return; }
                    }
                    if (age > 90f) { _answer = 0; Finish(camp); }
                    else if (_t >= _nextBeat)
                    {
                        _nextBeat = _t + 4f;
                        Agent who = _actors[_line % 2];
                        Voice(who, SkinVoiceManager.VoiceType.Yell);
                        if (_line < 6) Say(who, QuarrelLine(_line));
                        Gesture(who, "act_argue" + (_line % 2 == 0 ? "" : "_2"), "act_argue");
                        _line++;
                    }
                    break;
                case E.Deserter:
                    DeserterStep(camp, me, age);
                    break;
                case E.Incident:
                    IncidentStep(camp, me, age);
                    break;
                case E.Surgeon:
                    if (age > 70f) Finish(camp);
                    else if (_t >= _nextBeat && _scratch.Count > 0)
                    {
                        _nextBeat = _t + 9f + _line % 3 * 3f;
                        Agent hurt = _scratch[_line * 7 % _scratch.Count];
                        if (hurt.IsActive()) { Voice(hurt, SkinVoiceManager.VoiceType.Pain); if (_line < SurgeonLines.Length) Say(hurt, SurgeonLines[_line]); }
                        _line++;
                    }
                    break;
            }
        }

        /// <summary>The event is over without a dialogue (or its dialogue is answered): the night's morale, the men back.</summary>
        private void Finish(PlayerCamp camp)
        {
            _stage = Stage.Done;
            Resolve(camp);
        }

        private void Resolve(PlayerCamp camp)
        {
            if (_event == E.Incident && _incident != null)
            {
                if (_answer > 0)
                {
                    // native's option: its effects, consequence and cooldowns; what it says back is the speaker's last line
                    List<TextObject> said = CampIncidents.Answer(_incident, _answer - 1);
                    Agent sp = _actors.Count > 0 ? _actors[0] : null;
                    for (int i = 0; i < said.Count && i < 2; i++)
                    {
                        string s = said[i]?.ToString();
                        if (!string.IsNullOrEmpty(s)) Say(sp, s);
                    }
                }
                else CampIncidents.NotHeard(_incident, "the player never came to hear it");
                _incident = null;
            }
            int morale = CampEveningRules.Morale(_event, _answer);
            MobileParty.MainParty.RecentEventsMorale += morale;
            if (_event == E.Deserter && _answer == CampEveningRules.DeserterFlog) _floggedDay = CampaignTime.Now.ToDays;
            bool gone = _event == E.Deserter && _answer == CampEveningRules.DeserterLetGo && _actors.Count > 0;
            StopSong();
            for (int i = 0; i < _actors.Count; i++)
            {
                Agent a = _actors[i];
                if (gone && i == 0) { LetGo(camp, a); continue; }
                camp.GiveBack(a);
            }
            _actors.Clear();
            Log.Info($"camp evening: {_event} over -- answer {_answer}, morale {morale:+0;-0;0} (now {MobileParty.MainParty.Morale:F0})");
        }

        // song: a man stands with an instrument of the party's culture and plays a native tavern track at the fire

        private bool StartSong(PlayerCamp camp, Vec2 fire)
        {
            if (_scratch.Count == 0) return false;
            string culture = (MobileParty.MainParty.LeaderHero?.Culture ?? Hero.MainHero.Culture)?.StringId;
            List<SettlementMusicData> tracks = MBObjectManager.Instance.GetObjectTypeList<SettlementMusicData>()
                .Where(m => m.LocationId == "tavern" && m.Instruments.Any(i => !i.IsDataWithoutInstrument)).ToList();
            if (tracks.Count == 0) return false;
            List<SettlementMusicData> ours = tracks.Where(m => m.Culture?.StringId == culture).ToList();
            SettlementMusicData track = (ours.Count > 0 ? ours : tracks)[(int)CampaignTime.Now.ToDays % (ours.Count > 0 ? ours.Count : tracks.Count)];
            InstrumentData inst = track.Instruments.First(i => !i.IsDataWithoutInstrument);
            Agent m = _scratch[0];
            if (!camp.Lend(m)) return false;
            _actors.Add(m);
            _musician = m;
            m.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
            m.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
            Vec2 at = m.Position.AsVec2;
            camp.Walk(m, at, MathF.Atan2(fire.y - at.y, fire.x - at.x));
            var act = ActionIndexCache.Create(inst.StandingAction);
            if (MBActionSet.CheckActionAnimationClipExists(m.ActionSet, in act)) m.SetActionChannel(0, in act, true);
            _prefabs.Clear();
            foreach ((HumanBone bone, string prefab) in inst.InstrumentEntities)
            {
                try { _prefabs.Add(m.AddSynchedPrefabComponentToBone(prefab, m.AgentVisuals.GetRealBoneIndex(bone))); }
                catch (Exception ex) { Log.Info($"camp evening: instrument {prefab} not on {bone}: {ex.Message}"); }
            }
            _track = SoundEvent.CreateEvent(SoundEvent.GetEventIdFromString(track.MusicPath), Mission.Scene);
            _track.SetPosition(m.Position + new Vec3(0f, 0f, 1.2f));
            _track.Play();
            Log.Info($"camp evening: song -- {m.Name} plays the {inst.StringId} ({track.StringId}, {track.MusicPath}; {_prefabs.Count} pieces on the body, clip {inst.StandingAction})");
            return true;
        }

        private void StopSong()
        {
            if (_track != null) { try { _track.Stop(); } catch (Exception) { } _track = null; }
            if (_musician != null && _musician.IsActive())
            {
                foreach (int id in _prefabs) { try { _musician.SetSynchedPrefabComponentVisibility(id, false); } catch (Exception) { } }
            }
            _prefabs.Clear();
            _musician = null;
        }

        // story: the veteran on his feet tells it, the others cheer at the end

        private bool StartStory(PlayerCamp camp, Vec2 fire)
        {
            if (_scratch.Count == 0) return false;
            Agent teller = _scratch.OrderByDescending(a => ((CharacterObject)a.Character).Tier).First();
            if (!camp.Lend(teller)) return false;
            _actors.Add(teller);
            Vec2 at = teller.Position.AsVec2;
            camp.Walk(teller, at, MathF.Atan2(fire.y - at.y, fire.x - at.x));
            _story = (int)(CampaignTime.Now.ToDays * 7) % (StoryLines.Length / 4);
            return true;
        }

        private int _story;
        private string StoryLine(int i) => StoryLines[_story * 4 + i];

        // quarrel: two men on their feet at the fire; walk up and they turn to you

        private bool StartQuarrel(PlayerCamp camp, Vec2 fire)
        {
            if (_scratch.Count < 2) return false;
            Agent a = _scratch[0], b = _scratch[1];
            if (!camp.Lend(a)) return false;
            if (!camp.Lend(b)) { camp.GiveBack(a); return false; }
            _actors.Add(a);
            _actors.Add(b);
            Vec2 side = (a.Position.AsVec2 - fire);
            side = side.LengthSquared > 1e-3f ? side.Normalized() : new Vec2(1f, 0f);
            Vec2 pa = fire + side * 3.2f, pb = pa + side.LeftVec() * 1.4f;
            camp.Walk(a, pa, MathF.Atan2(pb.y - pa.y, pb.x - pa.x));
            camp.Walk(b, pb, MathF.Atan2(pa.y - pb.y, pa.x - pb.x));
            CampEveningRules.Night n = Tonight();
            _quarrel = n.FoodDays < 1.5f ? 0 : n.Unpaid ? 1 : 2;
            return true;
        }

        private int _quarrel;
        private string QuarrelLine(int i) => QuarrelLines[_quarrel * 6 + i];

        // deserter: a man slips off past the watch; two sentries bring him in to the player

        private Vec2 _outAt;
        private int _deserterStep;

        private bool StartDeserter(PlayerCamp camp)
        {
            if (_scratch.Count == 0) return false;
            Agent d = _scratch[_scratch.Count - 1];   // the one furthest from the fire
            camp.Watch(_actors);
            if (_actors.Count < 2) { _actors.Clear(); return false; }
            Agent s1 = _actors[0], s2 = _actors[1];
            _actors.Clear();
            if (!camp.Lend(d)) return false;
            _actors.Add(d);
            if (camp.Lend(s1)) _actors.Add(s1);
            if (camp.Lend(s2)) _actors.Add(s2);
            Vec2 away = d.Position.AsVec2 - _centre;
            away = away.LengthSquared > 1e-3f ? away.Normalized() : new Vec2(0f, 1f);
            _outAt = _centre + away * 45f;
            camp.Walk(d, _outAt, MathF.Atan2(away.y, away.x));
            _deserterStep = 0;
            return true;
        }

        private void DeserterStep(PlayerCamp camp, Agent me, float age)
        {
            Agent d = _actors[0];
            if (!d.IsActive()) { Finish(camp); return; }
            Vec2 dp = d.Position.AsVec2;
            switch (_deserterStep)
            {
                case 0:   // slipping away
                    if ((dp - _outAt).Length < 3f || age > 40f)
                    {
                        _deserterStep = 1;
                        for (int i = 1; i < _actors.Count; i++) camp.Walk(_actors[i], dp + new Vec2(i == 1 ? 1.2f : -1.2f, 0f), 0f);
                        if (_actors.Count > 1) { Voice(_actors[1], SkinVoiceManager.VoiceType.Yell); Say(_actors[1], "You there! Halt!"); }
                    }
                    break;
                case 1:   // caught
                    bool held = _actors.Count < 2 || (_actors[1].Position.AsVec2 - dp).Length < 2.5f;
                    if (held || age > 80f)
                    {
                        _deserterStep = 2;
                        if (_actors.Count > 1) Say(_actors[1], "Come on. The captain will want a word.");
                    }
                    break;
                case 2:   // walked in to the player
                    if (_t >= _nextBeat)
                    {
                        _nextBeat = _t + 1f;
                        Vec2 mp = me.Position.AsVec2, dir = (dp - mp);
                        dir = dir.LengthSquared > 1e-3f ? dir.Normalized() : new Vec2(0f, 1f);
                        Vec2 stand = mp + dir * 2.2f;
                        float face = MathF.Atan2(-dir.y, -dir.x);
                        camp.Walk(d, stand, face);
                        for (int i = 1; i < _actors.Count; i++) camp.Walk(_actors[i], stand + dir * 1.2f + dir.LeftVec() * (i == 1 ? 1.1f : -1.1f), face);
                    }
                    if ((me.Position.AsVec2 - dp).Length < 3.5f && !Campaign.Current.ConversationManager.IsConversationInProgress)
                    {
                        if (Talk(d, "deserter")) { _stage = Stage.Talking; return; }
                    }
                    if (age > 200f) { _answer = 0; Finish(camp); }
                    break;
            }
        }

        // a native incident held for tonight (camp_incidents): its men stand up at the fire, then the speaker comes to the player
        // with the row's opening line, and the player answers with native's own option texts

        private CampIncidents.Held _incident;
        private CampIncidentRules.Row _row;
        private int _incidentStep;

        private bool StartIncident(PlayerCamp camp, Vec2 fire)
        {
            CampIncidents ci = CampIncidents.Current;
            var inc = ci?.Waiting;
            if (inc == null || !CampIncidentRules.For(inc.StringId, out _row)) return false;
            int want = CampIncidentRules.Actors(_row.Cast), min = CampIncidentRules.MinActors(_row.Cast);
            if (_scratch.Count < min) return false;   // (still held: another evening, or unseen when the hold runs out)
            _incident = ci.TakeForTonight();         // native's re-check; one that no longer fits is resolved unseen
            if (_incident == null) return false;
            // the speaker: the highest-tier man among the few nearest the fire (the sergeant, the veteran); then the next nearest
            int near = Math.Min(_scratch.Count, 6), best = 0;
            for (int i = 1; i < near; i++) if (Tier(_scratch[i]) > Tier(_scratch[best])) best = i;
            if (camp.Lend(_scratch[best])) _actors.Add(_scratch[best]);
            for (int i = 0; i < _scratch.Count && _actors.Count < want; i++)
            {
                if (i != best && camp.Lend(_scratch[i])) _actors.Add(_scratch[i]);
            }
            if (_actors.Count < min)
            {
                CampIncidents.NotHeard(_incident, "too few men at the fire to play it");
                _incident = null;
                return false;
            }
            Vec2 side = _actors[0].Position.AsVec2 - fire;
            side = side.LengthSquared > 1e-3f ? side.Normalized() : new Vec2(1f, 0f);
            Vec2 at = fire + side * 3.2f;
            Vec2 mp = Mission.MainAgent.Position.AsVec2;
            if (_row.Cast == CampIncidentRules.Cast.Two && _actors.Count >= 2)
            {
                Vec2 pb = at + side.LeftVec() * 1.4f;   // face to face, as the quarrel
                camp.Walk(_actors[0], at, MathF.Atan2(pb.y - at.y, pb.x - at.x));
                camp.Walk(_actors[1], pb, MathF.Atan2(at.y - pb.y, at.x - pb.x));
            }
            else
            {
                for (int i = 0; i < _actors.Count; i++)   // side by side, facing the player
                {
                    Vec2 p = at + side.LeftVec() * ((i - (_actors.Count - 1) * 0.5f) * 1.2f);
                    camp.Walk(_actors[i], p, MathF.Atan2(mp.y - p.y, mp.x - p.x));
                }
            }
            _incidentStep = 0;
            Log.Info($"camp evening: incident {_incident.Incident.StringId} ({_row.Cast}{(_row.Field ? ", a field row played at the fire" : "")}) at the fire, spoken by {_actors[0].Name}");
            return true;
        }

        private static int Tier(Agent a) => a?.Character is CharacterObject c ? c.Tier : 0;

        private void IncidentStep(PlayerCamp camp, Agent me, float age)
        {
            Agent sp = _actors[0];
            if (!sp.IsActive()) { _answer = 0; Finish(camp); return; }
            if (age > CampIncidentRules.GiveUpSeconds) { _answer = 0; Finish(camp); return; }
            if (_incidentStep == 0)
            {
                if (_t >= _nextBeat)
                {
                    _nextBeat = _t + 4f;
                    if (_row.Cast == CampIncidentRules.Cast.Two)
                    {
                        Agent who = _actors[_line % _actors.Count];
                        Voice(who, SkinVoiceManager.VoiceType.Yell);
                        Gesture(who, "act_argue" + (_line % 2 == 0 ? "" : "_2"), "act_argue");
                    }
                    else if (_row.Cast == CampIncidentRules.Cast.Sick && _scratch.Count > 0)
                    {
                        Agent hurt = _scratch[_line * 7 % _scratch.Count];
                        if (hurt.IsActive() && !_actors.Contains(hurt)) Voice(hurt, SkinVoiceManager.VoiceType.Pain);
                    }
                    else Gesture(_actors[_line % _actors.Count], "act_bar_talk_to_" + (1 + _line % 5), "act_argue");
                    _line++;
                }
                if (age >= CampIncidentRules.SceneSeconds) { _incidentStep = 1; Say(sp, "Captain! A word, if you please."); }
                return;
            }
            Vec2 sp2 = sp.Position.AsVec2;
            if (_t >= _nextBeat)
            {
                _nextBeat = _t + 1f;
                Vec2 mp = me.Position.AsVec2, dir = sp2 - mp;
                dir = dir.LengthSquared > 1e-3f ? dir.Normalized() : new Vec2(0f, 1f);
                Vec2 stand = mp + dir * 2.2f;
                float face = MathF.Atan2(-dir.y, -dir.x);
                camp.Walk(sp, stand, face);
                for (int i = 1; i < _actors.Count; i++) camp.Walk(_actors[i], stand + dir * 1.3f + dir.LeftVec() * ((i - (_actors.Count - 1) * 0.5f) * 1.2f), face);
            }
            if ((me.Position.AsVec2 - sp2).Length < CampIncidentRules.TalkRange && !Campaign.Current.ConversationManager.IsConversationInProgress)
            {
                if (Talk(sp, "incident")) _stage = Stage.Talking;
            }
        }

        private void LetGo(PlayerCamp camp, Agent d)
        {
            if (d.Character is CharacterObject c) MobileParty.MainParty.MemberRoster.AddToCounts(c, -1);
            camp.Dismiss(d);   // (out of the camp's hands: not sat down again, not stopped when the camp is struck)
            Vec2 away = d.Position.AsVec2 - _centre;
            away = away.LengthSquared > 1e-3f ? away.Normalized() : new Vec2(0f, 1f);
            var wp = new WorldPosition(Mission.Scene, (_centre + away * 120f).ToVec3(Mission.Scene.GetTerrainHeight(_centre + away * 120f, true)));
            d.SetScriptedPositionAndDirection(ref wp, MathF.Atan2(away.y, away.x), false);
            _leaving = d;
            _leaveBy = _t + 60f;
            Log.Info($"camp evening: {d.Name} let go -- one {d.Character?.StringId} off the roster, walking out");
        }

        private Agent _leaving;
        private float _leaveBy;

        protected override void OnEndMission()
        {
            StopSong();
            if (_incident != null) { CampIncidents.NotHeard(_incident, "the mission ended"); _incident = null; }
            _active = false;
            base.OnEndMission();
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == _leaving) _leaving = null;
            if (affected == _comer) _comer = null;
            if (affected == _talking) _talking = null;
            _actors.Remove(affected);
            _scratch.Remove(affected);
        }

        // ---- a companion comes to talk

        private void Request(PlayerCamp camp, Agent me)
        {
            switch (_request)
            {
                case Stage.Settling:
                    _request = Stage.Done;
                    PickComer(camp);
                    if (_comer == null) return;
                    _request = Stage.Playing;
                    _requestAt = _t;
                    Requests++;
                    Say(_comer, "A word, captain?");
                    break;
                case Stage.Playing:
                    if (_comer == null || !_comer.IsActive()) { _request = Stage.Done; return; }
                    Vec2 mp = me.Position.AsVec2, cp = _comer.Position.AsVec2, dir = cp - mp;
                    if (_t - _requestAt > 25f || dir.Length > 15f && _t - _requestAt > 8f)
                    {
                        Log.Info($"camp evening: {_comerHero?.Name} came to talk about {_topic}; you were not there for it");
                        camp.GiveBack(_comer);
                        _comer = null;
                        _request = Stage.Done;
                        return;
                    }
                    dir = dir.LengthSquared > 1e-3f ? dir.Normalized() : new Vec2(0f, 1f);
                    camp.Walk(_comer, mp + dir * 1.8f, MathF.Atan2(-dir.y, -dir.x));
                    if (dir.LengthSquared > 0f && (cp - mp).Length < 2.6f && !Campaign.Current.ConversationManager.IsConversationInProgress && _stage != Stage.Talking)
                    {
                        if (Talk(_comer, "request")) _request = Stage.Talking;
                    }
                    break;
                case Stage.Talking:
                    if (!Talking)
                    {
                        _request = Stage.Done;
                        _talking = null;
                        if (_comer != null) camp.GiveBack(_comer);
                        _comer = null;
                    }
                    break;
            }
        }

        private void PickComer(PlayerCamp camp)
        {
            Companions.Banter banter = Companions.Banter.Instance;
            if (banter == null) return;
            List<Agent> near = banter.NearCompanions();
            Agent me = Mission.MainAgent;
            near.Sort((a, b) => (a.Position - me.Position).LengthSquared.CompareTo((b.Position - me.Position).LengthSquared));
            double today = CampaignTime.Now.ToDays;
            var cs = new List<CompanionRequestRules.Companion>(near.Count);
            foreach (Agent a in near)
            {
                Hero h = ((CharacterObject)a.Character).HeroObject;
                cs.Add(new CompanionRequestRules.Companion
                {
                    Mercy = h.GetTraitLevel(DefaultTraits.Mercy),
                    Generosity = h.GetTraitLevel(DefaultTraits.Generosity),
                    Honor = h.GetTraitLevel(DefaultTraits.Honor),
                    Valor = h.GetTraitLevel(DefaultTraits.Valor),
                    Calculating = h.GetTraitLevel(DefaultTraits.Calculating),
                    Relation = (int)h.GetRelationWithPlayer(),
                    DaysSinceAsked = AskedDay.TryGetValue(h, out double asked) ? today - asked : 1e6,
                    HomeRideDays = HomeRide(h),
                    DaysSinceHomeVisit = HomeSeenDay.TryGetValue(h, out double seen) ? today - seen : 1e6,
                });
            }
            var party = new CompanionRequestRules.Party
            {
                Unpaid = MobileParty.MainParty.HasUnpaidWages > 0f,
                FoodDays = MobileParty.MainParty.GetNumDaysForFoodToLast(),
                DaysSinceRaidOrExecution = DaysSince(Companions.DeedKind.Raid, Companions.DeedKind.Execution),
                DaysSinceVictory = DaysSince(Companions.DeedKind.Victory),
            };
            (int who, T topic) = CompanionRequestRules.Pick(cs, party);
            Log.Info($"camp evening: {near.Count} companions near; the one to come over: {(who < 0 ? "nobody" : near[who].Name)} ({topic})");
            if (who < 0 || !camp.Lend(near[who])) return;
            _comer = near[who];
            _comerHero = ((CharacterObject)_comer.Character).HeroObject;
            _topic = topic;
            AskedDay[_comerHero] = today;
            LastRequest = $"{_comerHero.Name}: {topic}";
        }

        /// <summary>Days' ride to the hero's birthplace (a town or village), or -1.</summary>
        private static double HomeRide(Hero h)
        {
            Settlement home = h.BornSettlement;
            if (home == null || (!home.IsTown && !home.IsVillage)) return -1;
            float speed = Math.Max(1f, MobileParty.MainParty.Speed);   // map units an hour
            return (home.GatePosition.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length / (speed * 10f);   // ten hours' march a day
        }

        private void KeepPromises()
        {
            double today = CampaignTime.Now.ToDays;
            Settlement here = MobileParty.MainParty.CurrentSettlement;
            for (int i = Promises.Count - 1; i >= 0; i--)
            {
                Promise p = Promises[i];
                bool inParty = p.Who.PartyBelongedTo == MobileParty.MainParty;
                bool? kept = null;
                if (p.Topic == T.Home && here != null && here == p.Home && inParty) kept = true;
                else if (today >= p.Due) kept = p.Topic == T.Pay ? MobileParty.MainParty.HasUnpaidWages <= 0f : p.Topic == T.Food ? MobileParty.MainParty.GetNumDaysForFoodToLast() >= 1 : false;
                if (kept == null) continue;
                Promises.RemoveAt(i);
                int rel = CompanionRequestRules.PromiseRelation(p.Topic, kept.Value);
                if (rel != 0 && inParty) ChangeRelationAction.ApplyPlayerRelation(p.Who, rel);
                if (kept.Value) PromisesKept++; else PromisesBroken++;
                if (p.Topic == T.Home && kept.Value) HomeSeenDay[p.Who] = today;
                Log.Info($"camp evening: {p.Who.Name}'s {p.Topic} promise {(kept.Value ? "kept" : "broken")} -- relation {rel:+0;-0;0}");
                if (inParty && kept.Value && p.Topic == T.Home)
                    MBInformationManager.AddQuickInformation(new TextObject($"{{=!}}{p.Home.Name}. It hasn't changed. Thank you, captain."), 2500, p.Who.CharacterObject);
                else if (inParty && !kept.Value)
                    MBInformationManager.AddQuickInformation(new TextObject("{=!}You said you would. I remember these things."), 2500, p.Who.CharacterObject);
            }
            // (a companion's home entered with him counts as seen, promised or not)
            if (here != null)
            {
                foreach (TroopRosterElement e in MobileParty.MainParty.MemberRoster.GetTroopRoster())
                {
                    Hero h = e.Character?.HeroObject;
                    if (h != null && h != Hero.MainHero && h.BornSettlement == here) HomeSeenDay[h] = today;
                }
            }
        }

        // ---- talking

        private bool Talk(Agent a, string kind)
        {
            Conversation.OpenWorldConversations talks = Conversation.OpenWorldConversations.Instance;
            if (talks == null || a == null || !a.IsActive()) return false;
            _talking = a;
            _talkKind = kind;
            if (!talks.StartTalk(a)) { _talking = null; return false; }
            Log.Info($"camp evening: {a.Name} talks to you ({kind})");
            return true;
        }

        private static bool Is(string kind) => _talking != null && _talkKind == kind && Campaign.Current.ConversationManager.OneToOneConversationAgent == _talking;

        private static void Answer(int answer)
        {
            CampEvening me = Instance;
            if (me == null) return;
            Answers++;
            if (_talkKind == "request")
            {
                Hero h = me._comerHero;
                var c = new CompanionRequestRules.Companion { Generosity = h?.GetTraitLevel(DefaultTraits.Generosity) ?? 0 };
                int rel = CompanionRequestRules.Relation(me._topic, answer, c);
                if (h != null && rel != 0) ChangeRelationAction.ApplyPlayerRelation(h, rel);
                if (h != null && me._topic == T.Pay && answer == CompanionRequestRules.PayNow) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, h, CompanionRequestRules.PayGold);
                if (h != null && CompanionRequestRules.Promises(me._topic, answer))
                    Promises.Add(new Promise { Who = h, Topic = me._topic, Due = CampaignTime.Now.ToDays + CompanionRequestRules.PromiseDays, Home = h.BornSettlement });
                LastAnswer = $"{h?.Name} {me._topic} {answer}, relation {rel:+0;-0;0}";
            }
            else
            {
                me._answer = answer;
                LastAnswer = $"{me._event} {answer}";
            }
            Log.Info($"camp evening: answered {LastAnswer}");
        }

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            // the quarrel
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_QUARREL}")).Condition(() => Is("quarrel") && SetQuarrel())
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}Enough. Split what's left fairly between you, and eat."))
                        .NpcLine(new TextObject("{=!}Aye, captain. Fairly."))
                        .Consequence(() => Answer(CampEveningRules.QuarrelSplitRations)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}Both of you can stand the extra watch tonight. Cool your heads out there."))
                        .NpcLine(new TextObject("{=!}...Yes, captain."))
                        .Consequence(() => Answer(CampEveningRules.QuarrelExtraWatch)).CloseDialog()
                .EndPlayerOptions());
            // the deserter
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}I wasn't running, captain. I only... I've a wife in the hills, and no pay since the river. I'm sorry.")).Condition(() => Is("deserter"))
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}Then go to her. I'll not keep a man who doesn't want to be here."))
                        .NpcLine(new TextObject("{=!}...Thank you. I won't forget it."))
                        .Consequence(() => Answer(CampEveningRules.DeserterLetGo)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}Twenty lashes, where the others can see. Nobody leaves this company in the night."))
                        .NpcLine(new TextObject("{=!}Captain, please--"))
                        .Consequence(() => Answer(CampEveningRules.DeserterFlog)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}Everyone gets one mistake. This was yours. Back to the fire."))
                        .NpcLine(new TextObject("{=!}It won't happen again, captain. I swear it."))
                        .Consequence(() => Answer(CampEveningRules.DeserterSecondChance)).CloseDialog()
                .EndPlayerOptions());
            // a native incident at the fire (camp_incidents): the row's opening line, then native's own options as the player's lines
            DialogFlow incident = DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_INC_OPEN}")).Condition(() => Is("incident") && SetIncident())
                .BeginPlayerOptions();
            for (int i = 0; i < IncidentOptions; i++)
            {
                int k = i;
                incident = incident.PlayerOption(new TextObject("{=!}{CWE_INC_OPT" + k + "}")).Condition(() => IncidentOption(k))
                    .NpcLine(new TextObject("{=!}As you say, captain."))
                    .Consequence(() => Answer(k + 1)).CloseDialog();
            }
            cm.AddDialogFlow(incident.EndPlayerOptions());
            // a companion comes over
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_ASK}")).Condition(() => Is("request") && SetRequest(T.Pay))
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}Here. A hundred denars, and the rest when we sell the loot.")).Condition(() => Hero.MainHero.Gold >= CompanionRequestRules.PayGold)
                        .NpcLine(new TextObject("{=!}That'll quiet them. Thank you."))
                        .Consequence(() => Answer(CompanionRequestRules.PayNow)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}They'll be paid. Give me three days."))
                        .NpcLine(new TextObject("{=!}Three days. I'll tell them."))
                        .Consequence(() => Answer(CompanionRequestRules.PaySoon)).CloseDialog()
                .EndPlayerOptions());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_ASK}")).Condition(() => Is("request") && SetRequest(T.Food))
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}We'll buy at the next market we pass. Three days at most."))
                        .NpcLine(new TextObject("{=!}I'll hold you to that."))
                        .Consequence(() => Answer(CompanionRequestRules.FoodMarket)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}Then we tighten our belts. Soldiers have gone hungry before."))
                        .NpcLine(new TextObject("{=!}{CWE_EVE_TIGHTEN}"))
                        .Consequence(() => Answer(CompanionRequestRules.FoodTighten)).CloseDialog()
                .EndPlayerOptions());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_ASK}")).Condition(() => Is("request") && SetRequest(T.Deed))
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}It had to be done. I won't apologise for it."))
                        .NpcLine(new TextObject("{=!}No. I don't suppose you will."))
                        .Consequence(() => Answer(CompanionRequestRules.DeedHadTo)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}You're right. I've thought about it too. It won't happen like that again."))
                        .NpcLine(new TextObject("{=!}That's all I wanted to hear."))
                        .Consequence(() => Answer(CompanionRequestRules.DeedYoureRight)).CloseDialog()
                .EndPlayerOptions());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_ASK}")).Condition(() => Is("request") && SetRequest(T.Home))
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}We'll go. Within three days, you have my word."))
                        .NpcLine(new TextObject("{=!}Thank you. Truly."))
                        .Consequence(() => Answer(CompanionRequestRules.HomeYes)).CloseDialog()
                    .PlayerOption(new TextObject("{=!}Not now. Our road goes the other way."))
                        .NpcLine(new TextObject("{=!}Another time, then."))
                        .Consequence(() => Answer(CompanionRequestRules.HomeNotNow)).CloseDialog()
                .EndPlayerOptions());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 450)
                .NpcLine(new TextObject("{=!}{CWE_EVE_ASK}")).Condition(() => Is("request") && SetRequest(T.Thanks))
                .PlayerLine(new TextObject("{=!}I'm glad of you too. Get some sleep."))
                .Consequence(() => Answer(0)).CloseDialog());
        }

        /// <summary>Native's incidents have up to four options; room for six.</summary>
        private const int IncidentOptions = 6;

        private static bool SetIncident()
        {
            CampEvening me = Instance;
            if (me?._incident == null) return false;
            Alive.PhysicalIncidents.CanInvoke(me._incident.Incident);   // native's own condition, right before its options: sets their text variables
            MBTextManager.SetTextVariable("CWE_INC_OPEN", me._row.Opening);
            return true;
        }

        private static bool IncidentOption(int k)
        {
            var inc = Instance?._incident?.Incident;
            if (inc == null || k >= inc.NumOfOptions) return false;
            string text = inc.GetOptionText(k)?.ToString();
            if (string.IsNullOrEmpty(text)) return false;
            MBTextManager.SetTextVariable("CWE_INC_OPT" + k, text);
            return true;
        }

        private static bool SetQuarrel()
        {
            CampEvening me = Instance;
            string line = me == null ? "" : me._quarrel == 0 ? "Captain. He took my share, and there's barely enough as it is."
                : me._quarrel == 1 ? "Captain. He says I owe him, and none of us has seen a coin in weeks."
                : "Captain. It's nothing. He's been at me all day, that's all.";
            MBTextManager.SetTextVariable("CWE_EVE_QUARREL", line);
            return true;
        }

        private static bool SetRequest(T topic)
        {
            CampEvening me = Instance;
            if (me == null || me._topic != topic) return false;
            Hero h = me._comerHero;
            string line;
            switch (topic)
            {
                case T.Pay: line = "The men haven't seen their pay, captain. They're talking about it at every fire."; break;
                case T.Food: line = "We're on the last of the food. Another day and the men will be eating their boots."; break;
                case T.Deed:
                    Companions.Deed d = Companions.Deeds.All.LastOrDefault(x => x.Kind == Companions.DeedKind.Raid || x.Kind == Companions.DeedKind.Execution);
                    line = d?.Kind == Companions.DeedKind.Execution ? $"I didn't like what was done to {d.Who}. I've seen men hanged before. It was different this time."
                        : $"I didn't like what we did at {d?.Who ?? "that village"}. Those were farmers, captain.";
                    break;
                case T.Home: line = $"We're near {h?.BornSettlement?.Name}. That's where I grew up. I haven't been back in years. Could we pass through?"; break;
                default: line = "That was a fight today. I'm glad I rode with you."; break;
            }
            MBTextManager.SetTextVariable("CWE_EVE_ASK", line);
            MBTextManager.SetTextVariable("CWE_EVE_TIGHTEN", h != null && h.GetTraitLevel(DefaultTraits.Generosity) > 0 ? "Easy to say with a full belly, captain." : "As you say.");
            return true;
        }

        // ---- small things

        /// <summary>Everything stops for sleep or a break: the song, the men back, a waiting companion back.</summary>
        private void Quiet(string why)
        {
            PlayerCamp camp = PlayerCamp.Instance;
            StopSong();
            if (camp != null)
            {
                foreach (Agent a in _actors) camp.GiveBack(a);
                if (_comer != null) camp.GiveBack(_comer);
            }
            _actors.Clear();
            _comer = null;
            if (_incident != null) { CampIncidents.NotHeard(_incident, $"the evening cut short ({why})"); _incident = null; }
            if (_stage != Stage.Done) { _stage = Stage.Done; Log.Info($"camp evening: {_event} cut short ({why})"); }
            _request = Stage.Done;
        }

        private void End(string why)
        {
            if (!_active) return;
            Quiet(why);
            _active = false;
            _sleeping = false;
            LastEnd = why;
            if (why == "slept") FishAtDawn();
            Log.Info($"camp evening: over ({why})");
        }

        private void FishAtDawn()
        {
            float hour = CampaignTime.Now.CurrentHourInDay;
            if (hour < 5f || hour > 10f) return;
            MobileParty p = MobileParty.MainParty;
            bool water = Wildlife.ValleyWoods.NearestWater(_centre, CampEveningRules.WaterRadius, out _, out _);
            int n = CampEveningRules.FishAtDawn(p.GetNumDaysForFoodToLast(), water, Math.Max(0, p.MemberRoster.TotalHealthyCount - 1));
            if (n <= 0) return;
            ItemObject fish = MBObjectManager.Instance.GetObject<ItemObject>("fish");
            if (fish == null) return;
            p.ItemRoster.AddToCounts(fish, n);
            Fish += n;
            CharacterObject who = p.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).Select(e => e.Character).FirstOrDefault();
            MBInformationManager.AddQuickInformation(new TextObject($"{{=!}}Some of the lads were down at the water at first light. {n} fish for the pot."), 2500, who);
            Log.Info($"camp evening: fish at dawn -- {n}");
        }

        private static void Say(Agent a, string line)
        {
            if (a?.Character != null) MBInformationManager.AddQuickInformation(new TextObject("{=!}" + line), 1500, a.Character);
        }

        private static void Voice(Agent a, SkinVoiceManager.SkinVoiceType v)
        {
            try { if (a != null && a.IsActive()) a.MakeVoice(v, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction); } catch (Exception) { }
        }

        private void Cheer(int n)
        {
            PlayerCamp camp = PlayerCamp.Instance;
            if (camp == null) return;
            camp.SittingMen(_scratch);
            for (int i = 0; i < n && i < _scratch.Count; i++) Voice(_scratch[(i * 5 + _line) % _scratch.Count], SkinVoiceManager.VoiceType.Victory);
        }

        private static void Gesture(Agent a, string name, string fallback)
        {
            if (a == null || !a.IsActive()) return;
            var act = ActionIndexCache.Create(name);
            if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) act = ActionIndexCache.Create(fallback);
            if (MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) a.SetActionChannel(1, in act, true);
        }

        // ---- the lines (stories in fours; quarrels in sixes: food, pay, temper)

        private static readonly string[] StoryLines =
        {
            "Did I ever tell you about the winter at Varcheg? Snow to the waist, and the sergeant swore we'd march anyway.",
            "Three days we marched. On the fourth we found the enemy camp, and every one of them was asleep, drunk as lords.",
            "We could have cut every throat. Instead the sergeant stole their wine, every barrel of it.",
            "And that's how we came to be the only company in Calradia to lose a battle with a hangover!",

            "My grandfather was at the river crossing when the old king fell. He always said the water ran red for a mile.",
            "He said the king's horse came back without him, and stood in the shallows, waiting.",
            "Nobody would touch it. Three days it stood there. Then one morning it was just... gone.",
            "Grandfather swore he saw it again forty years later, on the road to Sargot. Same white blaze. Never aged a day.",

            "There was a cook in my first company. Ugliest man you ever saw, and the worst stew in the realm.",
            "One night a band of looters came at the camp. Thirty of them, and us half asleep.",
            "The cook stood up with his ladle and his pot, roaring like a bear. They ran. Every last one of them.",
            "We never learned if it was the face or the smell of the stew. He made sergeant the week after.",
        };

        private static readonly string[] QuarrelLines =
        {
            "That was my share! You took it while I was on watch!",
            "Your share? There's no shares left, there's crumbs!",
            "Crumbs you were stuffing in your face!",
            "Say that again. Go on, say it.",
            "I'll say it louder if you like!",
            "Sit down, the pair of you, before the captain sees!",

            "You owe me twenty denars, and you know it.",
            "Owe you? None of us has been paid since the river!",
            "Then you'll owe me when we are, you thief!",
            "Call me thief again and I'll break your nose.",
            "Try it!",
            "Leave it, both of you!",

            "Keep your elbow out of my face!",
            "Then stop snoring like a pig!",
            "I'll snore how I like!",
            "You've been at me all day, you whoreson!",
            "And I'll be at you all night!",
            "Enough! The captain's watching.",
        };

        private static readonly string[] SurgeonLines =
        {
            "Hold still. Hold still, I said.",
            "Water... is there any water?",
            "It's only a scratch. Only a scratch.",
            "Don't let them take the leg. Please.",
            "Bite on this.",
        };
    }
}
