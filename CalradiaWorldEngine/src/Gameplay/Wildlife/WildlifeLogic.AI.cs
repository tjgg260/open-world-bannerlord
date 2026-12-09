using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// The animals' behaviour (no native herd or wild-animal AI exists; ArtemsHunts' pattern on native monsters):
    /// <list type="bullet">
    /// <item><b>Graze and wander:</b> a herd stands (the action sets' idles), then walks 15-40 m from its home together
    /// every 12-25 s; stragglers come back.</item>
    /// <item><b>Senses</b> (<see cref="Detect"/>): a man is seen within the species' sight on a clear line (half for a
    /// crouching one, less for one standing still, under half at night) and heard within its hearing scaled by his
    /// noise (a gallop 1.3, a run 1, a walk 0.5, a crouched walk 0.25, standing 0.1). The herder of a herd is no
    /// threat.</item>
    /// <item><b>Alert, then flight:</b> deer and the like look up first (their alert delay: a moment to shoot in), then
    /// all run off together, away from the threat, zigzagging hares; a threat close at hand is fled at once. They calm
    /// down and graze where they stopped once the threat is beyond their safe distance.</item>
    /// <item><b>Wounded:</b> a hit animal runs at once, slower as it weakens (a hunter can follow and finish it); a hurt
    /// boar turns on whoever hurt it (<see cref="StartCharge"/>), tusks for <see cref="Species.Bite"/>.</item>
    /// <item><b>Never deadly to the player:</b> a beast's blow never takes the player below <see cref="PlayerFloor"/> hp;
    /// the one that would have downed them breaks off instead (the open world has no death outside a fight).</item>
    /// </list>
    /// </summary>
    public partial class WildlifeLogic
    {
        public const float PlayerFloor = 10f;

        private sealed class Attack
        {
            public Agent Target;
            public Group G;
            public float Until, NextBite, NextMove;
            public int Damage;
        }

        private readonly Dictionary<Agent, Attack> _attackers = new Dictionary<Agent, Attack>();
        private readonly Dictionary<Agent, float> _hurt = new Dictionary<Agent, float>();
        /// <summary>A beast's strike: native's horse strike clips (the hog set names hog_get_hit_front for the first), tried in
        /// turn on each action set until one shows (<see cref="PlayStrike"/>). Run 20261107_204720: act_horse_strike_front on
        /// channel 0 never showed on a boar (as_hog), read on both channels for the 7 frames after each of 20 bites.
        /// Resolved at the first strike, not as a static field: run 20261108_063900's try 1 read act_horse_strike_front as index
        /// -1 (native's action_types.xml has it), so a field made with the class, before native's actions are loaded, never
        /// named a clip at all.</summary>
        private static readonly (int Ch, string Name)[] StrikeNames =
        {
            (0, "act_horse_strike_front"),
            (0, "act_mount_strike_front_while_moving"),
            (1, "act_horse_strike_front"),
            (1, "act_mount_strike_front_while_moving"),
        };
        /// <summary>The action sets whose strike clip has played through real kills (wildlife_strike_clip 1). as_hog names
        /// hog_get_hit_front for it (play:strikekill, run 20261108_081425: 20 kills, 6 during the clip). as_dog (our wolves) is
        /// not among them: its dog_strike_front, a true strike clip, crashed native's horse animation (Native+0x5EDE99, a
        /// worker's frame-move task) 80 ms after a wolf's first bite in run 20261108_082847.</summary>
        private static readonly HashSet<string> StrikeSafeSets = new HashSet<string> { "as_hog" };
        private static (int Ch, ActionIndexCache Act)[] _strikeTries;
        private static bool _strikeUnknownSaid;
        private static (int Ch, ActionIndexCache Act)[] StrikeTries
        {
            get
            {
                if (_strikeTries != null) return _strikeTries;
                (int Ch, ActionIndexCache Act)[] tries = StrikeNames.Select(n => (Ch: n.Ch, Act: ActionIndexCache.Create(n.Name))).ToArray();
                bool known = tries.All(t => t.Act.Index >= 0);
                if (!known && _strikeUnknownSaid) return tries;   // (resolved again at the next strike)
                Log.Info($"wildlife: strike clips{(known ? "" : " not known yet")}: " + string.Join(", ", StrikeNames.Select((n, i) => $"{n.Name} {tries[i].Act.Index}")));
                if (!known) { _strikeUnknownSaid = true; return tries; }
                return _strikeTries = tries;
            }
        }
        /// <summary>An action resolved at its first use, kept once native knows it (a static field made with the class read
        /// index -1, as <see cref="StrikeNames"/> says): the butcher's and the village hunters' stoop.</summary>
        private static ActionIndexCache LateAct(ref ActionIndexCache? cache, string name)
        {
            if (cache is ActionIndexCache known) return known;
            ActionIndexCache act = ActionIndexCache.Create(name);
            if (act.Index >= 0) cache = act;
            return act;
        }
        /// <summary>Per action set: the try that showed (-1: none did), or absent while the tries go on.</summary>
        private static readonly Dictionary<string, int> StrikeOf = new Dictionary<string, int>();
        /// <summary>Per action set: the try the next unproven strike plays.</summary>
        private static readonly Dictionary<string, int> StrikeNext = new Dictionary<string, int>();
        /// <summary>Tests: each action set's strike as proven so far.</summary>
        public static string StrikeReport => StrikeOf.Count == 0 ? "none proven yet" :
            string.Join(", ", StrikeOf.Select(kv => kv.Value >= 0 ? $"{kv.Key} {StrikeTries[kv.Value].Act.GetName()} on channel {StrikeTries[kv.Value].Ch}" : $"{kv.Key} none shows"));
        private Agent _strikeCheck;
        private string _strikeCheckSet;
        private int _strikeCheckTry;
        private float _strikeCheckAt;

        public int Alerts { get; private set; }
        public int Bites { get; private set; }
        public int Charges { get; private set; }
        public int BrokenOff { get; private set; }
        public string LastBite { get; private set; } = "";

        /// <summary>One group's turn: false when the group is gone or leaves.</summary>
        private bool Think(Group g, Agent me)
        {
            g.Members.RemoveAll(a => !a.IsActive());
            if (g.Members.Count == 0)
            {
                if (HasPending(g) && _t - g.Born < 30f) { g.NextThink = _t + 0.5f; return true; }
                return false;
            }
            Vec2 c = g.Centre;
            float d = (c - me.Position.AsVec2).Length;
            if (g.Farm != null && !ThinkFarm(g, me, c, d)) return false;   // R-145: housed, or far and unseen
            if (g.Farm != null && _t < g.NextThink) return true;              // (asleep: ThinkFarm set its next turn)
            if (d > Despawn && g.State != State.Attack && Hidden(c, me, g.Kind)) return false;
            if (g.State == State.Retreat && d > PackSpawnMax && Hidden(c, me, g.Kind)) return false;   // a pack gone off into the dark
            if (g.Kind.Predator) ThinkPack(g, me, c);
            else ThinkHerd(g, c);
            return true;
        }

        private bool HasPending(Group g)
        {
            foreach (Pending p in _toSpawn) if (p.G == g) return true;
            return false;
        }

        private void ThinkHerd(Group g, Vec2 c)
        {
            Agent threat = Detect(g, c, out float td);
            switch (g.State)
            {
                case State.Flee:
                    if (threat != null) { g.ThreatAt = threat.Position.AsVec2; g.FleeUntil = Math.Max(g.FleeUntil, _t + 4f); }
                    if (_t > g.FleeUntil && (c - g.ThreatAt).Length > g.Kind.Safe * 0.6f) Calm(g, c);
                    else FleeTick(g, c);
                    g.NextThink = _t + 0.4f;
                    return;
                case State.Alert:
                    if (threat == null)
                    {
                        if (_t > g.StateUntil + 4f) Calm(g, c);
                    }
                    else if (td < g.Kind.Sight * 0.45f || _t > g.StateUntil) StartFlee(g, c, threat.Position.AsVec2);
                    else Face(g, threat.Position.AsVec2);
                    g.NextThink = _t + 0.3f;
                    return;
            }
            if (threat != null)
            {
                if (g.Kind.AlertDelay > 0f && td > g.Kind.Sight * 0.45f)
                {
                    g.State = State.Alert;
                    g.StateUntil = _t + g.Kind.AlertDelay * (0.7f + 0.6f * (float)_rng.NextDouble());
                    g.ThreatAt = threat.Position.AsVec2;
                    Alerts++;
                    Face(g, threat.Position.AsVec2);
                }
                else StartFlee(g, c, threat.Position.AsVec2);
                g.NextThink = _t + 0.3f;
                return;
            }
            if (_t > g.NextMove)
            {
                float a = (float)(_rng.NextDouble() * Math.PI * 2), r = 15f + 25f * (float)_rng.NextDouble();
                if (g.Farm != null) r = LivestockRules.Roam(g.Farm.Kind, LivestockRules.State.Out) * (0.3f + 0.7f * (float)_rng.NextDouble());   // R-145: round its yard, grazing or wood's edge
                g.Target = g.Home + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                g.NextMove = _t + 12f + 13f * (float)_rng.NextDouble();
                g.State = State.Wander;
                Move(g, g.Target, g.Kind.Walk);
            }
            else if (g.State == State.Wander && (c - g.Target).Length < 6f)
            {
                g.State = State.Graze;
                foreach (Agent a in g.Members) a.DisableScriptedMovement();
            }
            else
            {
                foreach (Agent a in g.Members)
                {
                    if (_attackers.ContainsKey(a)) continue;
                    if ((a.Position.AsVec2 - c).Length > 25f) Script(a, c, g.Kind.Walk * 1.6f);   // stragglers back to the herd
                }
            }
            TickHerder(g, c);
            g.NextThink = _t + 1f;
        }

        /// <summary>The nearest man this group sees or hears now (see the class notes), and how far he is.</summary>
        private Agent Detect(Group g, Vec2 c, out float dist)
        {
            Species k = g.Kind;
            Agent best = null;
            float bd = float.MaxValue;
            int rays = 0;
            bool night = IsNight;
            Mission.GetNearbyAgents(c, Math.Max(k.Sight, k.Hearing * 1.3f), _near);
            Agent me = Mission.MainAgent;
            foreach (Agent a in _near)
            {
                bool dog = !a.IsHuman && !k.Domestic && Dogs.IsDog(a);   // wild game fears a dog as it fears a man
                if (!a.IsHuman && !dog || !a.IsActive() || a == g.Herder) continue;
                // A village's beasts are used to its people: only the player and their men are strangers to them.
                if (k.Domestic && a != me && Party.PartyPresence.Instance?.PlayerMen.Contains(a) != true) continue;
                float d = (a.Position.AsVec2 - c).Length;
                if (d >= bd) continue;
                Agent mount = a.MountAgent;
                float v = (mount ?? a).MovementVelocity.Length;
                float noise = dog ? (v > 3f ? 1.2f : 0.6f) : mount != null ? (v > 6f ? 1.3f : v > 2f ? 0.8f : 0.4f)
                    : a.CrouchMode ? (v > 0.3f ? 0.25f : 0.08f) : v > 3.5f ? 1f : v > 0.4f ? 0.5f : 0.12f;
                bool heard = d < k.Hearing * noise;
                bool seen = false;
                if (!heard)
                {
                    float sight = k.Sight * (!dog && a.CrouchMode && mount == null ? 0.5f : 1f) * (v < 0.3f ? 0.6f : 1f) * (night ? 0.45f : 1f);
                    if (d < sight && rays < 2)
                    {
                        rays++;
                        seen = Sees(a, g);
                    }
                }
                if (!heard && !seen) continue;
                best = a;
                bd = d;
                g.How = heard ? "heard" : "saw";
                g.LastThreat = a;
            }
            dist = bd;
            return best;
        }

        private bool Sees(Agent man, Group g)
        {
            Agent beast = g.Members[0];
            Vec3 eye = man.Position + new Vec3(0f, 0f, man.HasMount ? 2.4f : man.CrouchMode ? 1.0f : 1.6f);
            Vec3 animal = beast.Position + new Vec3(0f, 0f, 0.8f);
            try { return Mission.Scene.CheckPointCanSeePoint(eye, animal, null); }
            catch (Exception) { return true; }
        }

        private void StartFlee(Group g, Vec2 c, Vec2 from)
        {
            if (g.State != State.Flee) Flights++;
            g.State = State.Flee;
            g.ThreatAt = from;
            g.FleeUntil = Math.Max(g.FleeUntil, _t + 6f + 4f * (float)_rng.NextDouble());
            FleeTick(g, c);
        }

        private void FleeTick(Group g, Vec2 c)
        {
            Vec2 away = c - g.ThreatAt;
            away = away.LengthSquared > 0.01f ? away.Normalized() : new Vec2(1f, 0f);
            if (g.Kind.Id == "hare") away = away.TransformToParentUnitF(new Vec2(MathF.Sin((float)(_rng.NextDouble() - 0.5) * 1.4f), 1f).Normalized());   // a hare zigzags
            Vec2 target = c;
            foreach (float ang in new[] { 0f, 0.6f, -0.6f, 1.2f, -1.2f })
            {
                Vec2 dir = away.TransformToParentUnitF(new Vec2(MathF.Sin(ang), MathF.Cos(ang)));
                Vec2 t = c + dir * 45f;
                if (!OnNavmesh(t).IsValid) continue;
                target = t;
                break;
            }
            Move(g, target, g.Kind.Run, flight: true);
        }

        private void Calm(Group g, Vec2 c)
        {
            g.State = State.Graze;
            g.Home = c;
            g.NextMove = _t + 8f + 8f * (float)_rng.NextDouble();
            foreach (Agent a in g.Members)
            {
                if (_attackers.ContainsKey(a)) continue;
                a.SetMaximumSpeedLimit(g.Kind.Walk, false);
                a.DisableScriptedMovement();
            }
        }

        private void Face(Group g, Vec2 threat)
        {
            foreach (Agent a in g.Members)
            {
                if (_attackers.ContainsKey(a)) continue;
                var wp = new WorldPosition(Mission.Scene, a.Position);
                a.SetScriptedPositionAndDirection(ref wp, (threat - a.Position.AsVec2).RotationInRadians, false);
            }
        }

        /// <summary>The group to a point in a loose cluster; a wounded member runs slower as it weakens. <paramref name="flight"/>:
        /// running away (<see cref="Script"/>).</summary>
        private void Move(Group g, Vec2 target, float speed, bool flight = false)
        {
            int i = 0;
            foreach (Agent a in g.Members)
            {
                if (_attackers.ContainsKey(a)) continue;
                float ang = i++ * 2.399f;   // the golden angle: a loose cluster round the target
                Vec2 off = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * (2f + i * 0.8f);
                float s = speed;
                if (_hurt.ContainsKey(a) && a.HealthLimit > 0f) s *= 0.45f + 0.55f * MathF.Clamp(a.Health / a.HealthLimit, 0f, 1f);
                Script(a, target + off, s, flight);
            }
        }

        /// <summary>A beast to a point at a speed. <paramref name="flight"/> (a herd fleeing, a wolf hit or a pack retreating),
        /// with wildlife_run_never_slow on: a scripted position that never slows down, as native's horse race drives a horse.
        /// Without it the deer (a riderless horse stand-in) fled at about 3 m/s with a 10 m/s limit, retargeted 45 m ahead every
        /// 0.4 s: 20 m in 6 s in runs 20261107_153352 and 20261108_063900.</summary>
        private void Script(Agent a, Vec2 target, float speed, bool flight = false)
        {
            Vec3 at = OnNavmesh(target);
            if (!at.IsValid && BattleSettings.WildlifePacksCome)
            {
                // (vc7 run 20261125_094441: three of a pack's six wolves, the ones with the widest offsets from the cluster's point, were ordered off the navmesh every
                // 0.4 s and never moved. The same order, a quarter, half and three quarters of the way back to the beast: PackRules.Fallback.)
                Vec2 from = a.Position.AsVec2;
                for (int k = 1; k <= Logic.PackRules.Fallbacks && !at.IsValid; k++)
                {
                    Logic.PackRules.Fallback(k, from.x, from.y, target.x, target.y, out float fx, out float fy);
                    at = OnNavmesh(new Vec2(fx, fy));
                }
                if (at.IsValid)
                {
                    ScriptMended++;
                    // (the proof that it fired: the first few, then every hundredth, with where the beast stood and where the order went)
                    if (ScriptMended <= 5 || ScriptMended % 100 == 0)
                        Log.Info($"wildlife: order {ScriptMended} off the navmesh at ({target.x:F0},{target.y:F0}) for a beast at ({from.x:F0},{from.y:F0}) went to ({at.x:F0},{at.y:F0}) instead ({ScriptOffMesh} dropped so far)");
                }
            }
            if (!at.IsValid) { ScriptOffMesh++; return; }   // (counted: a wolf that never moves may be given only such orders; Wolves.NoteStill says it)
            a.SetMaximumSpeedLimit(speed, false);
            var wp = new WorldPosition(Mission.Scene, at);
            a.SetScriptedPosition(ref wp, false, flight && BattleSettings.WildlifeRunNeverSlow ? Agent.AIScriptedFrameFlags.NeverSlowDown : Agent.AIScriptedFrameFlags.None);
        }

        /// <summary>A village herd's herder walks behind his beasts (opposite their home's way from the village).</summary>
        private void TickHerder(Group g, Vec2 c)
        {
            Agent h = g.Herder;
            if (h == null || !h.IsActive()) return;
            Vec2 back = g.Owner != null ? (LivingWorld.MapToScene(g.Owner.Position.ToVec2()) - c) : new Vec2(1f, 0f);
            back = back.LengthSquared > 1f ? back.Normalized() : new Vec2(1f, 0f);
            Vec2 spot = c + back * 9f;
            if ((h.Position.AsVec2 - spot).Length < 4f) return;
            Vec3 at = OnNavmesh(spot);
            if (!at.IsValid) return;
            var wp = new WorldPosition(Mission.Scene, at);
            h.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
        }

        // ---------------------------------------------------------------- charges and bites

        /// <summary>A hurt boar turns on whoever hurt it: runs at him for up to 8 s, tusks when close, then runs off.</summary>
        private void StartCharge(Agent beast, Agent at, Group g)
        {
            if (_attackers.ContainsKey(beast)) return;
            _attackers[beast] = new Attack { Target = at, G = g, Until = _t + 8f, Damage = g.Kind.Bite, NextBite = _t + 0.6f };
            Charges++;
            Log.Info($"wildlife: a hurt {g.Kind.Name} turns on {at.Name}");
        }

        /// <summary>Every frame (few: a charging boar, a pack's attackers): run at the target, bite when close.</summary>
        private void TickAttackers(Agent me)
        {
            if (_attackers.Count == 0) return;
            List<Agent> done = null;
            foreach (KeyValuePair<Agent, Attack> kv in _attackers.ToList())   // (a bite can end the whole attack: Overwhelmed, Retreat)
            {
                Agent a = kv.Key;
                Attack att = kv.Value;
                if (!_attackers.ContainsKey(a)) continue;
                // (A beast whose death the strike guard holds this frame strikes no more: StrikeDeathGuard.)
                if (!a.IsActive() || att.Target == null || !att.Target.IsActive() || _t > att.Until || StrikeDeathGuard.IsHeld(a))
                {
                    (done ?? (done = new List<Agent>())).Add(a);
                    continue;
                }
                float d = (a.Position.AsVec2 - att.Target.Position.AsVec2).Length;
                if (d < 1.9f && _t > att.NextBite && !Busy())
                {
                    att.NextBite = _t + 1.5f;
                    if (!Bite(a, att.Target, att.Damage + _rng.Next(0, 5), att.G)) { (done ?? (done = new List<Agent>())).Add(a); continue; }
                }
                if (_t > att.NextMove)
                {
                    att.NextMove = _t + 0.3f;
                    Script(a, att.Target.Position.AsVec2, att.G.Kind.Run);
                }
            }
            if (done == null) return;
            foreach (Agent a in done)
            {
                if (!_attackers.TryGetValue(a, out Attack att)) continue;
                _attackers.Remove(a);
                if (!a.IsActive() || StrikeDeathGuard.IsHeld(a)) continue;
                // Done: off it runs (a boar with its sounder, a wolf back to the ring).
                Group g = att.G;
                if (g != null && !g.Kind.Predator && g.Members.Contains(a)) StartFlee(g, g.Centre, att.Target?.Position.AsVec2 ?? me.Position.AsVec2);
            }
        }

        /// <summary>The player is in a menu (a rest's wait, a settlement's) or a talk: no beast strikes then, it waits.</summary>
        private static bool Busy() => Campaign.Current.CurrentMenuContext != null || Campaign.Current.ConversationManager.IsConversationInProgress;

        /// <summary>A beast's blow on a man (a blow as native's drown blow is made). False when it broke off instead: the
        /// blow would have taken the player below <see cref="PlayerFloor"/>.</summary>
        private bool Bite(Agent beast, Agent victim, int damage, Group g)
        {
            if (victim.IsMainAgent && victim.Health - damage < PlayerFloor)
            {
                damage = Math.Max(0, (int)(victim.Health - PlayerFloor));
                if (damage == 0) { Overwhelmed(beast, g); return false; }
            }
            PlayStrike(beast);
            var blow = new Blow(beast.Index);
            blow.DamageType = g.Kind.Predator ? DamageTypes.Pierce : DamageTypes.Cut;
            blow.BoneIndex = victim.Monster.MainHandItemBoneIndex;
            blow.VictimBodyPart = BoneBodyPartType.Legs;
            blow.BaseMagnitude = damage;
            blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 0.6f);
            blow.DamagedPercentage = 1f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            Vec3 dir = (victim.Position - beast.Position).NormalizedCopy();
            blow.SwingDirection = dir;
            blow.Direction = dir;
            blow.InflictedDamage = damage;
            blow.DamageCalculated = true;
            AttackCollisionData col = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, false, true, false, false, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, 0, 1, blow.BoneIndex, BoneBodyPartType.Legs, victim.Monster.MainHandItemBoneIndex, Agent.UsageDirection.AttackLeft, -1,
                CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, Vec3.Up, blow.Direction, blow.GlobalPosition, Vec3.Zero, Vec3.Zero, victim.Velocity, Vec3.Up);
            victim.RegisterBlow(blow, in col);
            Bites++;
            g.Bites++;
            LastBite = $"a {g.Kind.Name} {(g.Kind.Predator ? "bites" : "tusks")} {victim.Name} for {damage} ({victim.Health:F0} hp left)";
            Log.Info("wildlife: " + LastBite);
            return true;
        }

        /// <summary>The beast's strike clip (<see cref="StrikeTries"/>): the one proven on its action set, or the next to try,
        /// read back a frame on by <see cref="CheckStrike"/>.</summary>
        private void PlayStrike(Agent beast)
        {
            try
            {
                string set = beast.Monster?.ActionSetCode ?? "?";
                int mode = BattleSettings.WildlifeStrikeClip;
                if (mode == 0 || mode == 1 && !StrikeSafeSets.Contains(set)) return;
                if (StrikeOf.TryGetValue(set, out int good))
                {
                    if (good >= 0) beast.SetActionChannel(StrikeTries[good].Ch, in StrikeTries[good].Act, true);
                    return;
                }
                if (_strikeCheck != null) return;   // (one try read back at a time)
                StrikeNext.TryGetValue(set, out int k);
                var t = StrikeTries[k];
                bool took = beast.SetActionChannel(t.Ch, in t.Act, true);
                string now = beast.GetCurrentAction(t.Ch).GetName();
                string clip = "?";
                try { clip = t.Act.Index < 0 ? "no action" : MBActionSet.CheckActionAnimationClipExists(beast.ActionSet, in t.Act) ? "a clip" : "NO clip"; } catch (Exception) { }
                Log.Info($"wildlife: strike try {k + 1} on {set}: {t.Act.GetName()} (index {t.Act.Index}, {clip} on the set) on channel {t.Ch} -> {(took ? "set" : "REFUSED")}, reads {now}");
                _strikeCheck = beast;
                _strikeCheckSet = set;
                _strikeCheckTry = k;
                _strikeCheckAt = _t;
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the strike failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Every frame: a strike try from an earlier frame read back; the set keeps the first that shows.</summary>
        private void CheckStrike()
        {
            Agent a = _strikeCheck;
            if (a == null || _t <= _strikeCheckAt) return;
            _strikeCheck = null;
            try
            {
                if (!a.IsActive()) return;   // (gone: the next strike tries again)
                var t = StrikeTries[_strikeCheckTry];
                string on = a.GetCurrentAction(t.Ch).GetName();
                string other = a.GetCurrentAction(1 - t.Ch).GetName();
                bool shows = t.Act.Index >= 0 && on == t.Act.GetName();   // (an unknown action reads act_none, as an idle beast does)
                if (shows) StrikeOf[_strikeCheckSet] = _strikeCheckTry;
                else if (_strikeCheckTry + 1 < StrikeTries.Length) StrikeNext[_strikeCheckSet] = _strikeCheckTry + 1;
                else StrikeOf[_strikeCheckSet] = -1;
                Log.Info($"wildlife: strike try {_strikeCheckTry + 1} on {_strikeCheckSet} a frame on: channel {t.Ch} {on}, channel {1 - t.Ch} {other} -> " +
                         (shows ? "it shows; kept" : StrikeOf.TryGetValue(_strikeCheckSet, out int none) && none < 0 ? "none of the strikes shows: the bite plays no clip" : "not shown; the next strike tries the next"));
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the strike check failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The player worn down to the floor: the beast breaks off (wolves make off with some of the party's meat).</summary>
        private void Overwhelmed(Agent beast, Group g)
        {
            BrokenOff++;
            string text;
            if (g.Kind.Predator)
            {
                int took = 0;
                try
                {
                    var goods = MobileParty.MainParty.ItemRoster;
                    took = Math.Min(3, goods.GetItemNumber(DefaultItems.Meat));
                    if (took > 0) goods.AddToCounts(DefaultItems.Meat, -took);
                }
                catch (Exception) { }
                text = took > 0 ? $"The wolves drag you down, tear into your packs and make off with {took} meat." : "The wolves drag you down, then slink off into the dark.";
                Retreat(g);
            }
            else
            {
                text = $"The {g.Kind.Name} knocks you flat and crashes off.";
                if (g.Members.Contains(beast)) StartFlee(g, g.Centre, Mission.MainAgent.Position.AsVec2);
            }
            LastBite = text;
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Red));
            Log.Info("wildlife: " + text);
        }
    }
}
