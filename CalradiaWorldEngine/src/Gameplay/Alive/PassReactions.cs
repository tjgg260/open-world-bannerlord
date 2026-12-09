using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// People react as the player passes (R-148, the movement half; tools/design/PASS_REACTIONS.md; battle_settings pass_reactions,
    /// player_greet). Four times a second, the people within 15 m of the player are read against what they see of him
    /// (<see cref="PlayerLook"/>: rank, a drawn blade, fresh blood, a horse, war, a price on his head) and each is decided once per pass
    /// by <see cref="PassReactionRules.Decide"/>: a greeting (native's act_greeting_front/left/right by the side he passes on), a bow to
    /// a noble (the front greetings: native has no bow), stepping out of a rider's lane, a stare, flight (native's scared start, a run
    /// away, a cower, the scared-to-normal), a snub, or a child running along behind him. The person's own walk is kept: their scripted
    /// target is read before and given back after, and if another system takes them over meanwhile the reaction lets go at once
    /// (the owner wins). The player's greeting key (player_greet) greets the nearest person in front, friendly on a tap, hostile on a
    /// hold, and they answer by the same rules.
    /// The lines are ambient-talk's (R-94): <see cref="Reacted"/> fires with the bark tag (<see cref="PassReactionRules.Tag"/>) as
    /// each reaction shows, and <see cref="TagOf"/> answers what a person is doing now.
    /// Cost: one GetNearbyAgents in 15 m every 0.25 s, a few dot products a person, decisions once per person per pass; nothing near
    /// a battle or in a crowd of more than <see cref="CrowdCap"/> agents (big battles); no allocation in steady state.
    /// </summary>
    public sealed class PassReactions : MissionLogic
    {
        public static PassReactions Instance => Mission.Current?.GetMissionBehavior<PassReactions>();
        public const int CrowdCap = 600;
        private const float Every = 0.25f, BloodySeconds = 300f, EnemyNear = 40f, HoldKeySeconds = 0.6f, GreetReach = 5f;

        private sealed class Held
        {
            public Agent Agent;
            public Reaction Kind;
            public float Start, Until, Shown, NextFollow;
            public Vec2 Saved, Ours;
            public Vec3 From;
            public bool Moved, Looking, ShownYet, Cowering;
            public int Draw;
        }

        /// <summary>What players see happen: reactions begun, by kind; given back; taken over by their owner; refused for want of a clip.</summary>
        public readonly Dictionary<Reaction, int> Begun = new Dictionary<Reaction, int>();
        public int GivenBack, TakenOver, NoClip, PlayerGreets, Answers;
        /// <summary>A reaction showed: the person, its bark tag (react_greet, react_bow...). Ambient-talk plays the line.</summary>
        public static event Action<Agent, string> Reacted;
        /// <summary>The player greeted someone: the person, hostile, and the reaction they answered with.</summary>
        public static event Action<Agent, bool, Reaction> PlayerGreeted;

        private readonly PassReactionRules _rules = new PassReactionRules();
        private readonly List<Held> _held = new List<Held>(PassReactionRules.MaxAtOnce + 2);
        private readonly MBList<Agent> _near = new MBList<Agent>();
        private readonly Random _rng = new Random(148);
        private float _t, _timer, _pruneAt, _lastKill = -1000f, _keyDownAt = -1f;
        private Vec3 _lastMe;
        private bool _haveLast;
        private float _speed;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static bool Enabled => BattleSettings.PassReactions;

        /// <summary>The bark tag of what this person is doing for us now, or null.</summary>
        public static string TagOf(Agent a)
        {
            PassReactions p = Instance;
            if (p == null || a == null) return null;
            foreach (Held h in p._held) if (h.Agent == a) return PassReactionRules.Tag(h.Kind);
            return null;
        }

        public int ReactingNow => _held.Count;

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affector != null && affector == Mission.MainAgent && affected != null && affected.IsHuman && state == AgentState.Killed) _lastKill = _t;
            for (int i = _held.Count - 1; i >= 0; i--) if (_held[i].Agent == affected) _held.RemoveAt(i);
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) { ReleaseAll(false); _haveLast = false; return; }
            if (BattleSettings.PlayerGreet) GreetKey(me);
            if ((_timer -= dt) > 0f) return;
            float step = Every - _timer;
            _timer = Every;
            Vec3 at = me.Position;
            if (_haveLast && step > 0.001f) _speed = (at - _lastMe).AsVec2.Length / step;
            _lastMe = at;
            _haveLast = true;
            try
            {
                if (!Enabled || Calm(me) == false) { ReleaseAll(true); return; }
                TickHeld(me);
                Decide(me);
                if (_t > _pruneAt) { _pruneAt = _t + 60f; _rules.Prune(_t); }
            }
            catch (Exception e)
            {
                Log.Info($"pass_reactions: {e.GetType().Name}: {e.Message}");
                ReleaseAll(false);
            }
        }

        /// <summary>No reactions in a fight, near an enemy, in a big crowd, or in a conversation.</summary>
        private bool Calm(Agent me)
        {
            if (Mission.Agents.Count > CrowdCap) return false;
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return false;
            _near.Clear();
            Mission.GetNearbyAgents(me.Position.AsVec2, EnemyNear, _near);
            foreach (Agent a in _near)
                if (a.IsActive() && a.IsHuman && Enemies(a, me) && a.IsAIControlled && a.CurrentWatchState == Agent.WatchState.Alarmed) return false;
            return true;
        }

        // Town folk spawned outside any team carry Team.Invalid (not null); its MBTeam has no mission, so IsEnemyOf throws
        // (run 20261202_135634: ~80 NullReferenceExceptions from Calm). No valid team on either side = not enemies.
        private static bool Enemies(Agent a, Agent me)
        {
            Team t = a.Team, mine = me.Team;
            return t != null && mine != null && t.IsValid && mine.IsValid && t.IsEnemyOf(mine);
        }

        private PlayerLook Look(Agent me)
        {
            var p = new PlayerLook { Mounted = me.HasMount, Speed = _speed, Bloody = _t - _lastKill < BloodySeconds };
            p.Armed = me.GetPrimaryWieldedItemIndex() != EquipmentIndex.None;
            Clan clan = Clan.PlayerClan;
            if (clan != null && (clan.Settlements.Count > 0 || clan.Kingdom?.Leader == Hero.MainHero)) p.Rank = 2;
            else if ((clan?.Tier ?? 0) >= 3) p.Rank = 1;
            Settlement s = TownLife.Inside;
            IFaction realm = s?.MapFaction;
            if (realm != null && Hero.MainHero?.MapFaction != null)
            {
                p.Hostile = realm.IsAtWarWith(Hero.MainHero.MapFaction);
                p.Criminal = realm.MainHeroCrimeRating > 30f;
                Hero lord = s.OwnerClan?.Leader;
                // R-163 B3 shown_place_relation: the lord's relation and the notables', live (off: the lord's alone, as before).
                p.Relation = ShownInWorld.PlaceRelation(s, lord);
            }
            return p;
        }

        private static PasserRole RoleOf(Agent a)
        {
            if (a.Age < 14f) return PasserRole.Child;
            if (a.Character is CharacterObject c)
            {
                string r = Conversation.VoiceLines.RoleOf(c);
                if (r == "guard") return PasserRole.Guard;
                if (r == "merchant" || r == "keeper") return PasserRole.Merchant;
            }
            return PasserRole.Townsfolk;
        }

        /// <summary>Held elsewhere: a horse, a work spot, an idle, a scripted pose that is not walking or standing.</summary>
        private static bool Busy(Agent a)
        {
            if (a.HasMount || a.IsUsingGameObject || TownIdles.Holds(a)) return true;
            ActionIndexCache cur = a.GetCurrentAction(0);
            if (cur == ActionIndexCache.act_none) return false;
            string n;
            try { n = cur.GetName(); } catch (Exception) { return true; }
            if (n == null) return true;
            if (n.Contains("sit") || n.Contains("kneel") || n.Contains("usage") || n.Contains("lean") || n.Contains("lie")) return true;
            return !(n.Contains("stand") || n.Contains("walk") || n.Contains("run") || n.Contains("idle"));
        }

        private bool IsHeld(Agent a)
        {
            foreach (Held h in _held) if (h.Agent == a) return true;
            return false;
        }

        private void Decide(Agent me)
        {
            PlayerLook look = Look(me);
            Vec2 fwd = me.GetMovementDirection();
            if (fwd.LengthSquared < 0.01f) fwd = me.LookDirection.AsVec2;
            fwd = fwd.Normalized();
            Vec2 left = new Vec2(-fwd.y, fwd.x);
            _near.Clear();
            Mission.GetNearbyAgents(me.Position.AsVec2, PassReactionRules.Reach, _near);
            foreach (Agent a in _near)
            {
                if (a == me || !a.IsActive() || !a.IsHuman || a.IsPlayerControlled || !a.IsAIControlled || IsHeld(a)) continue;
                if (a.Character is CharacterObject co && co.IsHero) continue;
                if (a.Origin?.BattleCombatant == PartyBase.MainParty) continue;   // (the player's own men)
                if (Enemies(a, me)) continue;
                Vec2 rel = (a.Position - me.Position).AsVec2;
                float dist = rel.Length;
                Vec2 theirLook = a.LookDirection.AsVec2;
                Vec2 toMe = dist > 0.01f ? rel * (-1f / dist) : Vec2.Zero;
                var o = new Passer
                {
                    Role = RoleOf(a),
                    Dist = dist,
                    Ahead = Vec2.DotProduct(rel, fwd),
                    Lateral = Vec2.DotProduct(rel, left),
                    Sees = theirLook.LengthSquared < 0.001f || Vec2.DotProduct(theirLook.Normalized(), toMe) > 0.34f,
                    Busy = Busy(a),
                };
                double roll = _rng.NextDouble();
                Reaction r = PassReactionRules.Decide(in look, in o, roll);
                if (r == Reaction.None)
                {
                    if (o.Sees && !o.Busy && dist < 8f) _rules.Passed(_t, a.Index);   // (decided once per pass)
                    continue;
                }
                if (!_rules.CanStart(_t, a.Index, r, _held.Count)) continue;
                if (Begin(me, a, r, o, roll)) _rules.Started(_t, a.Index);
            }
        }

        /// <summary>Start a reaction on a person: their walk saved, the stagger set; it shows in TickHeld.</summary>
        private bool Begin(Agent me, Agent a, Reaction r, in Passer o, double roll)
        {
            var h = new Held
            {
                Agent = a, Kind = r, Start = _t, Draw = _rng.Next(),
                Saved = a.GetTargetPosition(), From = a.Position,
            };
            h.Shown = _t + PassReactionRules.Delay(r, roll);
            h.Until = h.Shown + PassReactionRules.HoldFor(r, _rng.NextDouble());
            if (r == Reaction.StepAside)
            {
                Vec2 fwd = me.GetMovementDirection();
                if (fwd.LengthSquared < 0.01f) fwd = me.LookDirection.AsVec2;
                fwd = fwd.Normalized();
                Vec2 side = new Vec2(-fwd.y, fwd.x) * PassReactionRules.StepSide(o.Lateral);
                if (!Ambush.Hiding.OnNavmesh(Mission.Scene, a.Position.AsVec2 + side * PassReactionRules.StepAsideBy, out Vec3 to)) return false;
                h.Ours = to.AsVec2;
            }
            _held.Add(h);
            Begun.TryGetValue(r, out int n);
            Begun[r] = n + 1;
            return true;
        }

        private void TickHeld(Agent me)
        {
            for (int i = _held.Count - 1; i >= 0; i--)
            {
                Held h = _held[i];
                Agent a = h.Agent;
                if (a == null || !a.IsActive()) { _held.RemoveAt(i); continue; }
                // The owner took him over (a new target that is not ours): let go, give nothing back.
                if (h.Moved && (a.GetTargetPosition() - h.Ours).Length > 0.75f)
                {
                    TakenOver++;
                    if (h.Looking) a.ResetLookAgent();
                    _held.RemoveAt(i);
                    continue;
                }
                if (!h.ShownYet)
                {
                    if (_t < h.Shown) continue;
                    h.ShownYet = true;
                    if (!Show(me, h)) { Release(h, true); _held.RemoveAt(i); continue; }
                    Reacted?.Invoke(a, PassReactionRules.Tag(h.Kind));
                    continue;
                }
                if (Done(me, h)) { Release(h, true); _held.RemoveAt(i); }
            }
        }

        /// <summary>The reaction shows: the clip, the look, the move.</summary>
        private bool Show(Agent me, Held h)
        {
            Agent a = h.Agent;
            switch (h.Kind)
            {
                case Reaction.Greet:
                case Reaction.Bow:
                {
                    Vec2 face = a.LookDirection.AsVec2, toMe = (me.Position - a.Position).AsVec2;
                    float side = Vec2.DotProduct(new Vec2(-face.y, face.x), toMe) >= 0f ? 1f : -1f;
                    float deg = (float)(Math.Acos(Math.Max(-1f, Math.Min(1f, Vec2.DotProduct(face.Normalized(), toMe.Normalized())))) * 180.0 / Math.PI) * side;
                    Hold(a, h, a.Position);   // (a walker stops to greet)
                    Look(a, h, me);
                    if (!Play(a, PassReactionRules.GreetAction(deg, h.Kind == Reaction.Bow, h.Draw), PassReactionRules.GreetAction(0f, true, h.Draw))) { NoClip++; return false; }
                    float len = ClipLength(a);
                    h.Until = _t + Math.Max(1.5f, Math.Min(4f, len));
                    return true;
                }
                case Reaction.Stare:
                case Reaction.Snub:
                    Look(a, h, me);
                    if (RoleOf(a) == PasserRole.Guard) Hold(a, h, a.Position);   // (the guard stops and watches him)
                    return true;
                case Reaction.StepAside:
                    Hold(a, h, h.Ours.ToVec3(a.Position.z), 2.5f);
                    return true;
                case Reaction.Flee:
                {
                    Vec2 away = (a.Position - me.Position).AsVec2;
                    if (away.LengthSquared < 0.01f) away = a.LookDirection.AsVec2 * -1f;
                    away = away.Normalized();
                    if (!Ambush.Hiding.OnNavmesh(Mission.Scene, a.Position.AsVec2 + away * PassReactionRules.FleeMetres, out Vec3 to)) return false;
                    Play(a, PassReactionRules.ScaredStart(h.Draw), null);
                    h.Ours = to.AsVec2;
                    Hold(a, h, to, 5f);
                    return true;
                }
                case Reaction.Follow:
                    h.NextFollow = _t;
                    return true;
            }
            return false;
        }

        /// <summary>Whether the reaction has run its course (and moves the follower).</summary>
        private bool Done(Agent me, Held h)
        {
            Agent a = h.Agent;
            float d = (a.Position - me.Position).AsVec2.Length;
            switch (h.Kind)
            {
                case Reaction.StepAside:
                {
                    // Back on his way once the rider is past (behind him, or well off) and at least 2 s aside.
                    Vec2 fwd = me.GetMovementDirection();
                    bool past = Vec2.DotProduct((a.Position - me.Position).AsVec2, fwd) < -3f || d > 12f;
                    return _t > h.Until || (_t - h.Shown > 2f && past);
                }
                case Reaction.Flee:
                    if (!h.Cowering && (a.Position.AsVec2 - h.Ours).Length < 1.5f)
                    {
                        h.Cowering = true;
                        Play(a, PassReactionRules.ScaredIdle(h.Draw), null);
                        h.Until = Math.Min(h.Until, _t + 4f);
                    }
                    if (_t > h.Until)
                    {
                        Play(a, PassReactionRules.ScaredEnd(h.Draw), null);
                        return true;
                    }
                    return false;
                case Reaction.Follow:
                    if (_t > h.Until || d > 25f || _speed > 5f) return true;
                    if (_t >= h.NextFollow)
                    {
                        h.NextFollow = _t + 0.5f;
                        Vec2 back = me.GetMovementDirection();
                        if (back.LengthSquared < 0.01f) back = me.LookDirection.AsVec2;
                        back = back.Normalized() * -PassReactionRules.FollowBehind;
                        Vec2 off = new Vec2(-back.y, back.x).Normalized() * (((h.Draw & 1) == 0) ? 1f : -1f);
                        Vec3 to = (me.Position.AsVec2 + back + off).ToVec3(me.Position.z);
                        Hold(a, h, to, Math.Max(1.5f, Math.Min(4.5f, _speed + 0.8f)));
                    }
                    return false;
                default:
                    return _t > h.Until;
            }
        }

        private void Hold(Agent a, Held h, Vec3 to, float speed = 1.3f)
        {
            TownLife.GoTo(Mission, a, to, speed);
            h.Ours = to.AsVec2;
            h.Moved = true;
        }

        private static void Look(Agent a, Held h, Agent me)
        {
            a.SetLookAgent(me);
            h.Looking = true;
        }

        private bool Play(Agent a, string name, string fallback)
        {
            foreach (string n in new[] { name, fallback })
            {
                if (n == null) continue;
                ActionIndexCache act = ActionIndexCache.Create(n);
                if (!MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) continue;
                if (a.SetActionChannel(0, in act, true)) { _lastClip = act; return true; }
            }
            return false;
        }

        private ActionIndexCache _lastClip;

        private float ClipLength(Agent a)
        {
            try { return MBActionSet.GetActionAnimationDuration(a.ActionSet, in _lastClip); } catch (Exception) { return 2.5f; }
        }

        /// <summary>Give the person back: the look let go, their walk's target restored (or back where they stood).</summary>
        private void Release(Held h, bool giveBack)
        {
            Agent a = h.Agent;
            if (a == null || !a.IsActive()) return;
            if (h.Looking) a.ResetLookAgent();
            if (!giveBack || !h.Moved) { if (giveBack) GivenBack++; return; }
            // (A walker's own target if he had one within reach; else back where he stood. No target reads as (0,0).)
            float far = (h.Saved - h.From.AsVec2).Length;
            Vec2 back = h.Saved.LengthSquared > 1f && far > 0.75f && far < 250f ? h.Saved : h.From.AsVec2;
            TownLife.GoTo(Mission, a, back.ToVec3(h.From.z), 1.3f);
            GivenBack++;
        }

        private void ReleaseAll(bool giveBack)
        {
            foreach (Held h in _held) Release(h, giveBack);
            _held.Clear();
        }

        // ------------------------------------------------------------------------------------------------ the player's greeting

        /// <summary>The greeting key (player_greet_key): a tap greets the nearest person in front kindly, a hold of 0.6 s roughly.</summary>
        private void GreetKey(Agent me)
        {
            if (WorldMap.CweMapKeys.Down(WorldMap.CweMapKeys.Greet))
            {
                if (_keyDownAt < 0f) _keyDownAt = _t;
                if (_t - _keyDownAt >= HoldKeySeconds && _keyDownAt > -0.5f) { _keyDownAt = -2f; Greet(me, true); }
                return;
            }
            if (_keyDownAt >= 0f) Greet(me, false);
            _keyDownAt = -1f;
        }

        /// <summary>The player greets the nearest free person within 5 m in front; they answer by the pass rules. Returns who.</summary>
        public Agent Greet(Agent me, bool hostile)
        {
            if (me == null || !me.IsActive()) return null;
            Agent best = null;
            float bestD = GreetReach;
            Vec2 look = me.LookDirection.AsVec2.Normalized();
            _near.Clear();
            Mission.GetNearbyAgents(me.Position.AsVec2, GreetReach, _near);
            foreach (Agent a in _near)
            {
                if (a == me || !a.IsActive() || !a.IsHuman || !a.IsAIControlled || Busy(a)) continue;
                if (a.Character is CharacterObject co && co.IsHero) continue;
                Vec2 rel = (a.Position - me.Position).AsVec2;
                float d = rel.Length;
                if (d < bestD && Vec2.DotProduct(rel, look) > 0.5f * d) { best = a; bestD = d; }
            }
            PlayerGreets++;
            if (me.MovementVelocity.LengthSquared < 0.25f && !me.HasMount)
                Play(me, hostile ? "act_conversation_threat_point" : "act_greeting_front_1", hostile ? "act_conversation_threat_arm" : null);
            if (best == null) return null;
            for (int i = _held.Count - 1; i >= 0; i--) if (_held[i].Agent == best) { Release(_held[i], true); _held.RemoveAt(i); }
            PlayerLook p = Look(me);
            PasserRole role = RoleOf(best);
            Reaction r;
            if (hostile) r = role == PasserRole.Guard || role == PasserRole.Merchant && _rng.Next(2) == 0 ? Reaction.Stare : _rng.Next(5) < 2 ? Reaction.Flee : Reaction.Stare;
            else if (p.Hostile || p.Criminal || p.Relation <= -20f) r = Reaction.Snub;
            else r = p.Rank >= 2 ? Reaction.Bow : Reaction.Greet;
            var o = new Passer { Role = role, Dist = bestD, Sees = true };
            if (_held.Count >= PassReactionRules.MaxAtOnce) Release(_held[0], true);
            if (_held.Count >= PassReactionRules.MaxAtOnce) _held.RemoveAt(0);
            if (Begin(me, best, r, o, 0.0)) { _rules.Started(_t, best.Index); Answers++; }
            PlayerGreeted?.Invoke(best, hostile, r);
            return best;
        }

        protected override void OnEndMission() => _held.Clear();   // (the people go with the mission: nothing to give back)
    }
}
