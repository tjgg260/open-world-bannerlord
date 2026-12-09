using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// D161 evening life (evening_life; tools/design/EVENING_LIFE.md; the rules in <see cref="EveningRules"/>). From 17 h until dark the
    /// visited town goes home a few at a time: the common townsfolk and villagers of its native cast (SettlementPeople) walk to a house
    /// door and in, one every few seconds where the player can see, at once out of sight (as if they had gone earlier). One visible leaver
    /// in three first walks over to a neighbour, and the two talk a while (native's act_talk_to / act_listen, AliveBusy) before both go
    /// home. Dark brings native's night list (RoutineDirector's refresh), as before. Guards, merchants, notables, tavern folk and beggars
    /// stay: the evening only takes the cast's generic strollers.
    /// Workers off the fields (WorkLife.KnockedOff, R-140's hook): one in three is taken and walks to the nearest door of the
    /// settlement's houses rather than fading out in the fields.
    /// </summary>
    public class EveningLife : MissionLogic
    {
        private sealed class Talk
        {
            public Agent A, B;
            public float Began, Together = -1f, Length;
            public int Turn = -1;
        }

        private readonly List<Talk> _talks = new List<Talk>();
        private readonly List<(Agent Agent, Vec3 Home)> _workers = new List<(Agent, Vec3)>();
        private readonly Random _rng = new Random();
        private float _timer, _nextVisible;
        private int _visibleSent;
        private bool _hooked;

        public static int SentHidden { get; private set; }
        public static int SentVisible { get; private set; }
        public static int TalksBegun { get; private set; }
        public static int TalksDone { get; private set; }
        public static int WorkersTaken { get; private set; }
        /// <summary>The latest share wanted home and the counts behind it (the test word reads them).</summary>
        public static float LastShare { get; private set; }
        public static int LastPresent { get; private set; }
        public static int LastAway { get; private set; }

        // The talk's clips, made on first use (never in a static initialiser: memory action-cache-static-trap, ActionCacheStaticsTests).
        private static readonly string[] SpeakNames = { "act_talk_to_1", "act_talk_to_2", "act_talk_to_3", "act_talk_to_4", "act_talk_to_5" };
        private const string ListenName = "act_listen_1", GossipName = "act_gossip_2";
        private static ActionIndexCache[] _speak;
        private static ActionIndexCache _listen, _gossip;

        private static void MakeActs()
        {
            if (_speak != null) return;
            var s = new ActionIndexCache[SpeakNames.Length];
            for (int i = 0; i < s.Length; i++) s[i] = ActionIndexCache.Create(SpeakNames[i]);
            _listen = ActionIndexCache.Create(ListenName);
            _gossip = ActionIndexCache.Create(GossipName);
            _speak = s;
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            SentHidden = SentVisible = TalksBegun = TalksDone = WorkersTaken = 0;
        }

        public override void OnMissionTick(float dt)
        {
            if (!BattleSettings.EveningLife) { if (_hooked) Unhook(); return; }
            if (!_hooked) { WorkLife.KnockedOff += TakeWorker; _hooked = true; }
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            try { Tick(); }
            catch (Exception e) { Log.Info($"alive: evening life {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        private void Tick()
        {
            float now = Mission.CurrentTime;
            TickTalks(now);
            TickWorkers();
            SettlementPeople sp = SettlementPeople.Instance;
            if (sp == null || !sp.CastIn) return;
            float share = EveningRules.GoneShare(WorkCalendar.Hour, RoutineClock.Known && RoutineClock.Dark);
            int present = sp.CountCommonOutdoors(), away = sp.EveningAway;
            LastShare = share; LastPresent = present; LastAway = away;
            int need = EveningRules.ToSend(away, present, share);
            for (int k = 0; k < EveningRules.HiddenPerTick && need > 0; k++)
            {
                SettlementPeople.Person p = sp.PickCommon(true, Vec3.Invalid, 0f);
                if (p == null) break;
                Agent a = sp.TakeForEvening(p);
                if (a == null) break;
                sp.SendOff(a);
                SentHidden++;
                need--;
            }
            if (need <= 0 || now < _nextVisible) return;
            SettlementPeople.Person v = sp.PickCommon(false, Vec3.Invalid, 0f);
            if (v == null) return;
            _nextVisible = now + EveningRules.VisibleGap;
            _visibleSent++;
            if (_visibleSent % EveningRules.TalkEvery == 0 && _talks.Count < EveningRules.MaxTalks)
            {
                SettlementPeople.Person n = sp.PickCommon(false, v.Agent.Position, EveningRules.TalkMax, v.Agent);
                if (n != null && (n.Agent.Position.AsVec2 - v.Agent.Position.AsVec2).Length >= EveningRules.TalkMin)
                {
                    Agent a = sp.TakeForEvening(v), b = sp.TakeForEvening(n);
                    if (a != null && b != null) { BeginTalk(a, b, now); return; }
                    if (a != null) sp.SendOff(a);
                    if (b != null) sp.SendOff(b);
                    return;
                }
            }
            Agent l = sp.TakeForEvening(v);
            if (l != null) { sp.SendOff(l); SentVisible++; }
        }

        // ------------------------------------------------------------------ a talk on the way home

        private void BeginTalk(Agent a, Agent b, float now)
        {
            UsablePoints.Silence(a);
            UsablePoints.Silence(b);
            Vec2 ab = b.Position.AsVec2 - a.Position.AsVec2;
            Vec2 dir = ab.Normalized();
            Vec3 stand = b.Position - new Vec3(dir.x * 1.1f, dir.y * 1.1f, 0f);
            var wp = new WorldPosition(Mission.Scene, stand);
            a.SetScriptedPosition(ref wp, false);
            var bp = b.GetWorldPosition();
            b.SetScriptedPositionAndDirection(ref bp, MathF.Atan2(dir.x, -dir.y), false);   // (facing back along ab, towards the one coming)
            _talks.Add(new Talk { A = a, B = b, Began = now, Length = EveningRules.TalkSeconds(_rng.NextDouble()) });
            TalksBegun++;
        }

        private void TickTalks(float now)
        {
            for (int i = _talks.Count - 1; i >= 0; i--)
            {
                Talk t = _talks[i];
                if (!t.A.IsActive() || !t.B.IsActive()) { EndTalk(t); _talks.RemoveAt(i); continue; }
                if (t.Together < 0f)
                {
                    float d = (t.A.Position.AsVec2 - t.B.Position.AsVec2).Length;
                    if (d > 1.6f && now - t.Began < EveningRules.WalkGiveUp) continue;
                    t.Together = now;
                    Face(t.A, t.B);
                    Face(t.B, t.A);
                }
                float talked = now - t.Together;
                if (talked >= t.Length) { EndTalk(t); _talks.RemoveAt(i); TalksDone++; continue; }
                int who = EveningRules.Speaker(talked);
                if (who == t.Turn) continue;
                t.Turn = who;
                Agent speaker = who == 0 ? t.A : t.B, other = who == 0 ? t.B : t.A;
                MakeActs();
                int k = _rng.Next(_speak.Length);
                bool gossip = _rng.Next(3) == 0;
                Play(speaker, _speak[k], SpeakNames[k]);
                Play(other, gossip ? _gossip : _listen, gossip ? GossipName : ListenName);
            }
        }

        private static void Face(Agent a, Agent towards)
        {
            Vec2 f = (towards.Position.AsVec2 - a.Position.AsVec2).Normalized();
            var wp = a.GetWorldPosition();
            a.SetScriptedPositionAndDirection(ref wp, MathF.Atan2(-f.x, f.y), false);
        }

        private static void Play(Agent a, ActionIndexCache act, string name)
        {
            if (act.Index < 0 || !MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) return;
            a.SetActionChannel(0, in act, true);
            AliveBusy.Register(a, in act, name, EveningRules.TurnSeconds + 2f);
        }

        private static void EndTalk(Talk t)
        {
            SettlementPeople sp = SettlementPeople.Instance;
            foreach (Agent a in new[] { t.A, t.B })
            {
                if (a == null || !a.IsActive()) continue;
                AliveBusy.Clear(a);
                try { a.SetActionChannel(0, ActionIndexCache.act_none, true); a.DisableScriptedMovement(); } catch (Exception) { }
                if (sp != null) sp.SendOff(a);
                else PopIn.PopLog.FadeOut("evening", a, true, false);
            }
        }

        // ------------------------------------------------------------------ workers off the fields (R-140's KnockedOff)

        private bool TakeWorker(Agent a, Vec3 home)
        {
            if (!BattleSettings.EveningLife || a == null || !a.IsActive()) return false;
            if (EveningRules.GoneShare(WorkCalendar.Hour, RoutineClock.Known && RoutineClock.Dark) <= 0f) return false;
            if (_rng.Next(EveningRules.TalkEvery) != 0) return false;
            // (to the settlement's houses: his home spot is WorkLife's, a door when farm_yard_work gives one; he walks there and in)
            var wp = new WorldPosition(Mission.Scene, home);
            a.SetScriptedPosition(ref wp, false);
            _workers.Add((a, home));
            WorkersTaken++;
            return true;
        }

        private void TickWorkers()
        {
            for (int i = _workers.Count - 1; i >= 0; i--)
            {
                Agent a = _workers[i].Agent;
                if (!a.IsActive()) { _workers.RemoveAt(i); continue; }
                bool there = (a.Position.AsVec2 - _workers[i].Home.AsVec2).Length < 2.5f;
                if (there || AlivePeople.Hidden(a.Position))
                {
                    PopIn.PopLog.FadeOut("evening", a, true, false);
                    _workers.RemoveAt(i);
                }
            }
        }

        private void Unhook()
        {
            WorkLife.KnockedOff -= TakeWorker;
            _hooked = false;
        }

        protected override void OnEndMission()
        {
            if (_hooked) Unhook();
            foreach (Talk t in _talks)
                foreach (Agent a in new[] { t.A, t.B })
                    try { if (a != null && a.IsActive()) a.FadeOut(true, true); } catch (Exception) { }
            _talks.Clear();
            foreach (var w in _workers) try { if (w.Agent.IsActive()) w.Agent.FadeOut(true, true); } catch (Exception) { }
            _workers.Clear();
            base.OnEndMission();
        }
    }
}
