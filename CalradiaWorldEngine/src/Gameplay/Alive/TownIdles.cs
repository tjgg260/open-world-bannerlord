using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.People;
using CalradiaWorldEngine.Gameplay.Routines;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The town's idles (battle_settings town_idles, R-94; tools/design/TOWN_IDLES.md): the visit's people who stand about with
    /// nothing to do -- on no point, still for 3 s, near the player -- play an idle chosen by TownIdleRules for who they are, where
    /// and the hour: a townsman with his hands behind his back, two neighbours talking, a joke and a laugh at dusk, a beggar sat on
    /// the ground, a guard with his arms crossed, a cheer and a Norse dance in the tavern of an evening. Native clips only (the ones
    /// Persistent Bannerlord's animation menu maps). Each one ends at its time, or at once when the person is moved or a scene
    /// takes him (a foreign action on his channel): then nothing of his is touched. While one plays, UsablePoints does not send
    /// him strolling.
    /// </summary>
    public class TownIdles : MissionLogic
    {
        public static TownIdles Instance => Mission.Current?.GetMissionBehavior<TownIdles>();
        public static bool Enabled => BattleSettings.TownIdles;
        /// <summary>Persistent Bannerlord's guard, beggar and floor-sit clips may be drawn (town_idles_pb and pb_assets, R-144).</summary>
        private static bool Pb => BattleSettings.TownIdlesPb && BattleSettings.PbAssets;
        /// <summary>Plans with one of their clips that a person's set lacked, played as the native plan instead.</summary>
        public int PbFellBack;
        /// <summary>Idles begun with one of Persistent Bannerlord's clips (play:town_idles_pb).</summary>
        public int PbBegun;
        /// <summary>Tests: the hour the rules see (-1: the campaign's).</summary>
        public static float TestHour = -1f;

        private sealed class Playing
        {
            public IdlePlan Plan;
            public List<IdleStep> Steps;
            public int Step;
            public float StepUntil, StepFrom, Began;
            public string Current;
            public ActionIndexCache CurrentAct;
            /// <summary>Every action of the plan's steps (the engine may run a sit-down straight on into its sit).</summary>
            public ActionIndexCache[] Own;
            public Agent Partner;
            public bool Lead;
            public Vec3 Hold = Vec3.Invalid;
            /// <summary>Why it was cut short (moved, point, scripted, far, partner), set as it ends.</summary>
            public string Why;
            /// <summary>The current step's clip: when it was (re)started, its length (0: unknown), the actions it continues to,
            /// and how many times this step put its action back on.</summary>
            public float ClipFrom, ClipLen;
            public readonly ActionIndexCache[] Chain = new ActionIndexCache[3];
            public int Reloops;
        }

        private readonly Dictionary<Agent, Playing> _playing = new Dictionary<Agent, Playing>();
        private readonly Dictionary<Agent, (Vec3 At, float Since)> _still = new Dictionary<Agent, (Vec3, float)>();
        private readonly Dictionary<Agent, float> _lastEnd = new Dictionary<Agent, float>();
        private readonly HashSet<string> _missingLogged = new HashSet<string>();
        private readonly List<Agent> _scratch = new List<Agent>();
        private float _t, _timer;

        /// <summary>Idles begun, ended at their time, cut short (moved, a scene took him, too far), and refused (no clip in his set).</summary>
        public int Begun { get; private set; }
        public int Finished { get; private set; }
        public int Cut { get; private set; }
        public int NoClip { get; private set; }
        /// <summary>Begun by plan name (the test word reads it).</summary>
        public readonly Dictionary<string, int> ByName = new Dictionary<string, int>();
        /// <summary>Cut short by cause: moved, scene (a foreign action), point, scripted, far, partner (the test word reads it).</summary>
        public readonly Dictionary<string, int> CutBy = new Dictionary<string, int>();
        /// <summary>Stands given up for a talk with a neighbour who came by (not counted as cut).</summary>
        public int JoinedTalk { get; private set; }
        /// <summary>Times a step's clip ran out and its action was put back on (not a cut: native's idles do not loop).</summary>
        public int Relooped { get; private set; }
        /// <summary>People near the player not idled, by the first reason (TownIdleRules.WhyNot), counted each update.</summary>
        public readonly Dictionary<string, int> NotIdled = new Dictionary<string, int>();
        public int PosedNow => _playing.Count;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Whether an idle holds this person now (UsablePoints leaves him be).</summary>
        public static bool Holds(Agent a)
        {
            TownIdles t = Instance;
            return t != null && a != null && t._playing.ContainsKey(a);
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!Enabled) return;
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            try
            {
                Update();
                // Back at the first clip's end (then 0.6 s on, when its hand-over is seen and our action put back on), so a
                // stand's clip running out shows for a moment, not half a second.
                foreach (Playing pl in _playing.Values)
                {
                    if (pl.ClipLen <= 0f) continue;
                    float due = pl.ClipFrom + Math.Max(pl.ClipLen, 0.6f) + 0.02f - _t;
                    if (due > 0f && due < _timer) _timer = due;
                }
            }
            catch (Exception e) { Log.Info($"alive: town idles {e.GetType().Name}: {e.Message}"); _timer = 10f; }
        }

        protected override void OnEndMission()
        {
            _playing.Clear();
            _still.Clear();
            _lastEnd.Clear();
            base.OnEndMission();
        }

        private static float Hour => TestHour >= 0f ? TestHour : CampaignTicker.ForcedHour >= 0f ? CampaignTicker.ForcedHour : CampaignTime.Now.CurrentHourInDay;

        private void Update()
        {
            Agent me = Mission.MainAgent;
            SettlementPeople sp = SettlementPeople.Instance;
            Settlement inside = TownLife.Inside;
            if (me == null || !me.IsActive() || sp == null || inside == null) { EndAll(); return; }

            // Those playing: the next step, or the end.
            _scratch.Clear();
            _scratch.AddRange(_playing.Keys);
            foreach (Agent a in _scratch) Advance(a, me);

            IdleHour hour = TownIdleRules.HourOf(Hour);
            bool dry = !TownLife.Raining(inside);
            int begunThisTick = 0;
            foreach (SettlementPeople.Person p in sp.People)
            {
                Agent a = p.Agent;
                if (a == null || !a.IsActive() || a == me || _playing.ContainsKey(a)) continue;
                float still = StillFor(a);
                float dist = (a.Position - me.Position).Length;
                if (dist > TownIdleRules.Radius || begunThisTick >= 2) continue;
                IdleRole role = TownIdleRules.RoleOf(p.Character?.ActionSetCode, p.Location, p.Character?.Character?.IsFemale == true);
                float since = _lastEnd.TryGetValue(a, out float e) ? _t - e : 999f;
                ActionIndexCache now = a.GetCurrentAction(0);
                string whyNot = TownIdleRules.WhyNot(role, still, a.IsUsingGameObject, a.HasMount, now == ActionIndexCache.act_none,
                        Scripted(a), dist, since, _playing.Count);
                if (whyNot != null)
                {
                    NotIdled[whyNot] = (NotIdled.TryGetValue(whyNot, out int nw) ? nw : 0) + 1;
                    // (Still, free, but carrying an action: which one, a few times, so a quiet leg names it.)
                    if (whyNot == "action" && still >= TownIdleRules.StillSeconds && _busyLogged < 12 && _busyNames.Add(now.Index))
                    {
                        _busyLogged++;
                        Log.Info($"town idles: still but in {now.GetName()} ({a.ActionSet.GetName()})");
                    }
                    continue;
                }

                Agent partner = PartnerFor(a, sp, me);
                bool indoors = p.Location != null && p.Location != "center" && p.Location != "village_center";
                bool flat = indoors || (dry && FlatGround(a));
                int crowd = role == IdleRole.TavernGoer ? Crowd(a, sp) : 0;
                int seed = (int)(a.Index * 7919 + (int)(_t * 2f));
                bool female = p.Character?.Character?.IsFemale == true;
                IdlePlan plan = TownIdleRules.Pick(role, hour, female, partner != null, flat, crowd, DanceNow(), seed, Pb);
                if (plan == null) continue;
                // Persistent Bannerlord's clip missing from his set (their pack not loaded, or a set that does not inherit ours): the
                // native plan for the same draw instead (Fits logs the miss once).
                if (Pb && !Fits(a, plan.Steps)) { PbFellBack++; plan = TownIdleRules.Pick(role, hour, female, partner != null, flat, crowd, DanceNow(), seed, false); }
                if (plan == null) continue;
                if (!Fits(a, plan.Steps) || (plan.Kind == IdleKind.Pair && (partner == null || !Fits(partner, plan.PartnerSteps)))) { NoClip++; _lastEnd[a] = _t; continue; }
                // A neighbour stood alone with one of ours: he gives it up for the talk (his idle ran; not a cut).
                if (plan.Kind == IdleKind.Pair && _playing.TryGetValue(partner, out Playing was))
                {
                    _playing.Remove(partner);
                    Finished++;
                    JoinedTalk++;
                    if (was.Hold.IsValid) Release(partner, was);
                }
                Begin(a, plan, plan.Steps, plan.Kind == IdleKind.Pair ? partner : null, true);
                if (plan.Kind == IdleKind.Pair) Begin(partner, plan, plan.PartnerSteps, a, false);
                begunThisTick++;
            }
        }

        private float StillFor(Agent a)
        {
            Vec3 at = a.Position;
            if (!_still.TryGetValue(a, out var w) || (at - w.At).Length > 0.4f || a.MovementVelocity.LengthSquared > 0.04f)
            {
                _still[a] = (at, _t);
                return 0f;
            }
            return _t - w.Since;
        }

        private static bool Scripted(Agent a)
        {
            DailyBehaviorGroup g = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
            return g?.ScriptedBehavior != null;
        }

        private Agent PartnerFor(Agent a, SettlementPeople sp, Agent me)
        {
            Agent best = null;
            float bestD = TownIdleRules.PairMetres;
            foreach (SettlementPeople.Person q in sp.People)
            {
                Agent b = q.Agent;
                if (b == null || b == a || b == me || !b.IsActive() || b.IsUsingGameObject || b.HasMount) continue;
                // Stood alone in one of ours (stand, watch: a solo with no partner) he may be talked to; any other of ours, no.
                bool standing = _playing.TryGetValue(b, out Playing pb);
                if (standing && !TownIdleRules.CanJoinTalk(pb.Plan.Kind, pb.Plan.Name, pb.Partner != null)) continue;
                if ((!standing && b.GetCurrentAction(0) != ActionIndexCache.act_none) || Scripted(b) || b.MovementVelocity.LengthSquared > 0.04f) continue;
                if (TownIdleRules.RoleOf(q.Character?.ActionSetCode, q.Location, q.Character?.Character?.IsFemale == true) == IdleRole.None) continue;
                float d = (b.Position - a.Position).Length;
                if (d < bestD && d > 0.6f) { bestD = d; best = b; }
            }
            return best;
        }

        private static int Crowd(Agent a, SettlementPeople sp)
        {
            int n = 0;
            foreach (SettlementPeople.Person q in sp.People)
            {
                Agent b = q.Agent;
                if (b == null || b == a || !b.IsActive() || b.IsUsingGameObject) continue;
                if ((b.Position - a.Position).Length <= TownIdleRules.DanceMetres) n++;
            }
            return n;
        }

        private bool DanceNow()
        {
            foreach (Playing pl in _playing.Values) if (pl.Plan.Kind == IdleKind.Dance) return true;
            return false;
        }

        private static readonly Vec2[] Around = { new Vec2(0f, 0f), new Vec2(0.6f, 0f), new Vec2(-0.6f, 0f), new Vec2(0f, 0.6f), new Vec2(0f, -0.6f) };
        private readonly float[] _grounds = new float[5];

        /// <summary>Level ground under him and 0.6 m round, terrain or paving alike (the scene's ground, not only the terrain: Sargot's
        /// market is cobbles laid over it, and the terrain test refused every floor sit there, run 20261130_071909): all five within
        /// 0.2 m of his feet and within 0.15 m of each other (about 7 degrees over 1.2 m). Not on steps or a kerb's edge.</summary>
        private bool FlatGround(Agent a)
        {
            try
            {
                Vec3 at = a.Position;
                for (int i = 0; i < Around.Length; i++)
                    _grounds[i] = Mission.Scene.GetGroundHeightAtPosition(new Vec3(at.x + Around[i].x, at.y + Around[i].y, at.z + 1f));
                return TownIdleRules.Level(at.z, _grounds);
            }
            catch (Exception) { return false; }
        }

        private bool Fits(Agent a, List<IdleStep> steps)
        {
            foreach (IdleStep s in steps)
            {
                var act = ActionIndexCache.Create(s.Action);
                if (act.Index >= 0 && MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                string key = s.Action + "@" + a.ActionSet.GetName();
                if (_missingLogged.Count < 40 && _missingLogged.Add(key)) Log.Info($"town idles: no clip for {s.Action} in {a.ActionSet.GetName()} ({a.Name})");
                return false;
            }
            return true;
        }

        private void Begin(Agent a, IdlePlan plan, List<IdleStep> steps, Agent partner, bool lead)
        {
            var pl = new Playing { Plan = plan, Steps = steps, Partner = partner, Lead = lead, Began = _t, Step = -1, Own = new ActionIndexCache[steps.Count] };
            for (int i = 0; i < steps.Count; i++)
            {
                pl.Own[i] = ActionIndexCache.Create(steps[i].Action);
                if (i == 0 || steps[i].Action != steps[i - 1].Action)
                    if (steps[i].Action.StartsWith("act_cwe_pb_", StringComparison.Ordinal)) PbBegun++;
            }
            _playing[a] = pl;
            // Native's walking moves people by the same scripted position (AgentNavigator.SetTargetFrame ->
            // SetScriptedPositionAndDirection) and re-thinks on its own timer: he walked off mid-idle, or his next target
            // cleared our floor hold (run 20261130_071909: 6 of 7 cut). While posed, his daily group holds him (IdleHold).
            HoldStill(a, true);
            if (partner != null) TownLife.Face(a, partner.Position);
            if (plan.Kind == IdleKind.Floor)
            {
                // Held to the spot while sat (his walking would slide him): released only if the hold is still ours.
                var wp = new WorldPosition(Mission.Scene, a.Position);
                a.SetScriptedPosition(ref wp, false);
                pl.Hold = a.Position;
            }
            if (lead)
            {
                Begun++;
                ByName[plan.Name] = (ByName.TryGetValue(plan.Name, out int n) ? n : 0) + 1;
            }
            Next(a, pl);
        }

        private void Next(Agent a, Playing pl)
        {
            pl.Step++;
            if (pl.Step >= pl.Steps.Count) { End(a, pl, true); return; }
            IdleStep s = pl.Steps[pl.Step];
            ActionIndexCache act = pl.Own[pl.Step];
            a.SetActionChannel(0, in act, true);
            float clip = 0f;
            try { clip = MBActionSet.GetActionAnimationDuration(a.ActionSet, in act); } catch (Exception) { }
            if (!(clip > 0.2f) || clip > 300f) clip = 0f;
            float len = s.ClipLength ? clip : s.Seconds;
            if (!(len > 0.2f) || len > 300f) len = s.ClipLength ? TownIdleRules.ClipGuess : Math.Max(1f, s.Seconds);
            pl.StepFrom = _t;
            pl.StepUntil = _t + len;
            pl.Current = s.Action;
            pl.CurrentAct = act;
            pl.ClipFrom = _t;
            pl.ClipLen = clip;
            pl.Reloops = 0;
            // (What the engine runs on into when this clip ends: ours too, not a scene.)
            ActionIndexCache c = act;
            for (int i = 0; i < pl.Chain.Length; i++)
            {
                try { c = c.Index >= 0 ? MBActionSet.GetActionAnimationContinueToAction(a.ActionSet, in c) : ActionIndexCache.act_none; }
                catch (Exception) { c = ActionIndexCache.act_none; }
                pl.Chain[i] = c;
            }
        }

        private static bool HandedOn(Playing pl, ActionIndexCache cur)
        {
            foreach (ActionIndexCache c in pl.Chain) if (c.Index >= 0 && c == cur) return true;
            return false;
        }

        private static bool Ours(Playing pl, ActionIndexCache cur)
        {
            if (cur == ActionIndexCache.act_none) return true;
            foreach (ActionIndexCache o in pl.Own) if (cur == o) return true;
            return false;
        }

        private void Advance(Agent a, Agent me)
        {
            if (!_playing.TryGetValue(a, out Playing pl)) return;
            if (!a.IsActive()) { _playing.Remove(a); return; }
            // A scene or a conversation put its own action on him: his now, touch nothing.
            ActionIndexCache cur = a.GetCurrentAction(0);
            if (_t - pl.ClipFrom > 0.6f && !Ours(pl, cur))
            {
                // Our clip ran out (native's idles do not loop: the engine hands him on to its continue-to or his own stand) --
                // not a scene. Put it back on, or go on to the next step; a real scene (scripted, on a point, or a foreign
                // action while our clip still plays) cuts.
                TownIdleRules.OnForeign take = TownIdleRules.Foreign(Scripted(a) || a.IsUsingGameObject, HandedOn(pl, cur),
                    _t - pl.ClipFrom, pl.ClipLen, pl.Steps[pl.Step].ClipLength, pl.Reloops);
                if (take == TownIdleRules.OnForeign.Next) { Next(a, pl); return; }
                if (take == TownIdleRules.OnForeign.Reloop)
                {
                    a.SetActionChannel(0, in pl.CurrentAct, true);
                    pl.ClipFrom = _t;
                    pl.Reloops++;
                    Relooped++;
                    return;
                }
                // (His group's hold is let go so his own behaviours come back when the scene is done; nothing else is touched.)
                _playing.Remove(a);
                _lastEnd[a] = _t;
                if (pl.Lead) { Cut++; CountCut("scene", cur, pl); }
                HoldStill(a, false, think: false);
                return;
            }
            // Our clip ran out to nothing (no action on him): a timed step puts it back on; a clip-length step goes on.
            if (cur == ActionIndexCache.act_none && pl.ClipLen > 0f && _t - pl.ClipFrom >= pl.ClipLen && pl.Reloops < TownIdleRules.MaxReloops)
            {
                if (pl.Steps[pl.Step].ClipLength) { Next(a, pl); return; }
                a.SetActionChannel(0, in pl.CurrentAct, true);
                pl.ClipFrom = _t;
                pl.Reloops++;
                Relooped++;
            }
            float speed = a.MovementVelocity.Length;
            float dist = (a.Position - me.Position).Length;
            bool partnerGone = pl.Partner != null && (!pl.Partner.IsActive() || !_playing.ContainsKey(pl.Partner));
            bool usingPoint = a.IsUsingGameObject, scripted = Scripted(a);
            if (TownIdleRules.ShouldEnd(_t - pl.Began, 1e6f, speed, usingPoint, scripted, dist) || partnerGone)
            {
                pl.Why = partnerGone ? "partner" : speed > 0.3f ? "moved" : usingPoint ? "point" : scripted ? "scripted" : "far";
                // Sat on the ground: up first (the stand-up step), unless already on it.
                if (pl.Plan.Kind == IdleKind.Floor && pl.Step < pl.Steps.Count - 1 && speed <= 0.3f && dist <= TownIdleRules.Radius + 15f)
                {
                    pl.Step = pl.Steps.Count - 2;
                    Next(a, pl);
                    return;
                }
                End(a, pl, false);
                return;
            }
            if (_t >= pl.StepUntil) Next(a, pl);
        }

        private void End(Agent a, Playing pl, bool onTime)
        {
            _playing.Remove(a);
            _lastEnd[a] = _t;
            // (Counted once an idle, on its lead: a pair's partner is the same idle.)
            if (pl.Lead) { if (onTime) Finished++; else { Cut++; CountCut(pl.Why ?? "left"); } }
            // A pair that ran its time ends together: the other is not "cut" for his partner's going first.
            if (onTime && pl.Partner != null && _playing.TryGetValue(pl.Partner, out Playing other) && other.Partner == a) End(pl.Partner, other, true);
            try
            {
                if (a.IsActive())
                {
                    if (Ours(pl, a.GetCurrentAction(0))) a.SetActionChannel(0, ActionIndexCache.act_none, true);
                    Release(a, pl);
                    HoldStill(a, false);
                }
            }
            catch (Exception) { }
        }

        /// <summary>Our floor hold let go, only if it is still ours.</summary>
        private static void Release(Agent a, Playing pl)
        {
            if (pl.Hold.IsValid && (a.GetTargetPosition() - pl.Hold.AsVec2).Length < 0.3f) a.DisableScriptedMovement();
        }

        private void CountCut(string why, ActionIndexCache foreign = default, Playing pl = null)
        {
            CutBy[why] = (CutBy.TryGetValue(why, out int n) ? n : 0) + 1;
            if (_cutLogged++ >= 20) return;
            // (A scene names the action that took him, and how far into ours: the next run says who.)
            if (pl != null)
                Log.Info($"town idles: cut short ({why}): {(foreign.Index >= 0 ? foreign.GetName() : "none")} over {pl.Current} after {_t - pl.ClipFrom:F1} s of a {pl.ClipLen:F1} s clip");
            else Log.Info($"town idles: cut short ({why})");
        }

        private int _cutLogged, _busyLogged;
        private readonly HashSet<int> _busyNames = new HashSet<int>();

        /// <summary>His daily group's IdleHold on or off. On: the group thinks now and the hold wins (native's walking is let go and
        /// his target cleared). Off: the group thinks again (now, unless a scene has him), and his own behaviours come back.</summary>
        private static void HoldStill(Agent a, bool on, bool think = true)
        {
            try
            {
                DailyBehaviorGroup g = a?.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
                if (g == null) return;
                IdleHold h = g.GetBehavior<IdleHold>();
                if (h == null)
                {
                    if (!on) return;
                    h = g.AddBehavior<IdleHold>();
                    if (h == null) return;
                }
                if (h.Held == on) return;
                h.Held = on;
                if (think && g.IsActive && g.ScriptedBehavior == null) g.ForceThink(0f);
            }
            catch (Exception e) { Log.Info($"town idles: hold {(on ? "on" : "off")}: {e.GetType().Name}: {e.Message}"); }
        }

        private void EndAll()
        {
            if (_playing.Count == 0) return;
            _scratch.Clear();
            _scratch.AddRange(_playing.Keys);
            foreach (Agent a in _scratch) if (_playing.TryGetValue(a, out Playing pl)) { pl.Why = "left"; End(a, pl, false); }
        }
    }

    /// <summary>
    /// A posed person held where he stands (town_idles): a native AgentBehavior in his daily group, chosen by native's own Think
    /// while Held (availability far over walking's and the stroll's), so native's walking neither sends him off mid-idle nor sets a
    /// new target over our floor hold. It sets no target of its own. Let go (Held false), its availability is 0 and the group's
    /// next think (within CheckTime) gives him back his usual behaviours.
    /// </summary>
    public sealed class IdleHold : AgentBehavior
    {
        public bool Held;

        public IdleHold(AgentBehaviorGroup behaviorGroup) : base(behaviorGroup) { CheckTime = 2f; }

        public override float GetAvailability(bool isSimulation) => Held && !isSimulation ? 10000f : 0f;

        protected override void OnActivate() => Navigator.ClearTarget();

        public override void Tick(float dt, bool isSimulation) { }

        public override string GetDebugInfo() => "Idle (held)";
    }
}
