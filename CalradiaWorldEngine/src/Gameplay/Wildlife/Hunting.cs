using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Society;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// Hunting (WISHLIST_WORLD 4, decision D11):
    /// <list type="bullet">
    /// <item><b>The kill:</b> animals are agents, so arrows, bolts, javelins and blades kill them. One the player or their
    /// men killed lies as a carcass for ten minutes.</item>
    /// <item><b>Butchering at the body:</b> on foot within 2.5 m of a carcass the prompt shows; [F] (the use key) and the
    /// player stoops over it for 2-5 s (less with Scouting; moving off stops it): the species' meat (+1 a hundred
    /// Scouting; half in a cell hunted hard) and hides into the party's goods, Scouting XP, and Bow, Crossbow or Throwing
    /// XP for the missile that killed it. The cell's hunting pressure rises (WildlifeBehavior).</item>
    /// <item><b>Theft:</b> a village's beast belongs to its herders: crime +3 with the village's realm, -1 with its
    /// notables.</item>
    /// <item><b>Poaching</b> (wildlife_poaching): deer and boar in a lord's forest (Reserves) are his. Seen killing or
    /// butchering one (anyone not of the player's party within 70 m of the kill or 45 m of the butchering on a clear
    /// line, the gamekeeper twice as far): crime +12 with his realm (+20 in a royal forest), -3 (-5) with the lord, a
    /// sighting for the realm's watch (Society), and a gamekeeper or guard who saw it comes to arrest the player
    /// (LawLogic: pay the fine, yield, or resist). Unseen, nothing but the meat.</item>
    /// <item><b>The gamekeeper:</b> by day a lord's forest has a gamekeeper (one of its seat's militia archers) who walks
    /// the woods within 60-140 m of a player who goes there; entering a lord's forest says whose game it is.</item>
    /// </list>
    /// </summary>
    public partial class WildlifeLogic
    {
        public const float ButcherReach = 2.5f, KillWitnessRange = 70f, ButcherWitnessRange = 45f;

        private sealed class Carcass
        {
            public Agent Body;
            public Vec3 At;
            public Species Kind;
            public string Cell;
            public Settlement Owner;
            public bool Missile, Witnessed;
            public WeaponClass Weapon;
            public Reserves.Reserve Reserve;
            public float Until;
        }

        private readonly List<Carcass> _carcasses = new List<Carcass>();
        private Carcass _prompted, _butchering;
        private float _butcherStart, _butcherLen, _nextStoop;
        private Vec3 _butcherFrom;
        private static ActionIndexCache? _actStoop, _actRise;
        private static ActionIndexCache ActStoop => LateAct(ref _actStoop, "act_pickup_down_begin");
        private static ActionIndexCache ActRise => LateAct(ref _actRise, "act_pickup_down_end");

        private Agent _keeper;
        private Reserves.Reserve _keeperOf, _inReserve;
        private float _keeperNextMove, _keeperCooldown;
        private string _announced;

        public int Kills { get; private set; }
        public int Butchered { get; private set; }
        public int Carcasses => _carcasses.Count;
        public int PoachingSeen { get; private set; }
        public int PoachedUnseen { get; private set; }
        public int Thefts { get; private set; }
        public int Keepers { get; private set; }
        public bool Butchering => _butchering != null;
        public string LastButcher { get; private set; } = "";
        public string LastPoaching { get; private set; } = "";
        public string LastKill { get; private set; } = "";
        /// <summary>Hits on wildlife by the player (counted for tests and the log: a hit that didn't kill is otherwise silent).</summary>
        public int PlayerHits => _playerHits;
        public string LastHit { get; private set; } = "";
        private int _playerHits;
        public Agent Keeper => _keeper != null && _keeper.IsActive() ? _keeper : null;
        public Reserves.Reserve InReserve => _inReserve;

        // ---------------------------------------------------------------- the kill

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            try
            {
                if (affectedAgent == null || !_of.TryGetValue(affectedAgent, out Group g)) return;
                Agent by = affectorAgent?.RiderAgent ?? affectorAgent;
                if (by == null || !by.IsHuman) return;
                _hurt[affectedAgent] = _t;
                if (WorkerMarshal.IsMain(by))
                {
                    System.Threading.Interlocked.Increment(ref _playerHits);
                    LastHit = $"you hit a {g.Kind.Name}{(blow.IsMissile ? " with a missile" : "")} for {blow.InflictedDamage} ({affectedAgent.Health:F0} hp left)";
                    Log.Info("wildlife: " + LastHit);
                }
                if (g.Kind.Predator)
                {
                    // A hit wolf runs back out; three hits and the pack breaks.
                    _attackers.Remove(affectedAgent);
                    g.Hits++;
                    Vec2 away = affectedAgent.Position.AsVec2 - by.Position.AsVec2;
                    away = away.LengthSquared > 0.01f ? away.Normalized() : new Vec2(1f, 0f);
                    Script(affectedAgent, affectedAgent.Position.AsVec2 + away * 40f, g.Kind.Run, flight: true);
                    if (g.Hits >= 3 && g.State != State.Retreat) Retreat(g);
                    return;
                }
                if (!affectedAgent.IsActive()) return;
                if (g.Kind.Fights && (by.Position - affectedAgent.Position).Length < 30f) StartCharge(affectedAgent, by, g);
                StartFlee(g, g.Centre, by.Position.AsVec2);
                g.FleeUntil = Math.Max(g.FleeUntil, _t + 12f);   // wounded game runs farther
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: a hit failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Animals that left the world by another hand than ours (tests and the log; see OnAgentRemoved).</summary>
        public static int TakenFromUs { get; private set; }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (affected == null) return;
            if (affected == _keeper) { _keeper = null; return; }
            if (!_of.TryGetValue(affected, out Group g)) return;
            _of.Remove(affected);
            g.Members.Remove(affected);
            _attackers.Remove(affected);
            _hurt.Remove(affected);
            if (state != AgentState.Killed && state != AgentState.Unconscious)   // faded: gone, not dead
            {
                // (An animal we fade ourselves is forgotten first (RemoveGroup, Clear) and never reaches here: this one left by another hand --
                // native's rout of a riderless mount out of sight (Scouts.CanRout; the R-125 crash, run 20261124_163320), or a test's own fade.)
                TakenFromUs++;
                if (TakenFromUs <= 12) Log.Info($"wildlife: a {g.Kind.Name} of cell {g.Cell} left the world by another hand ({state}; {TakenFromUs} so far)");
                return;
            }
            g.Deaths++;
            try
            {
                Agent hunter = affector?.RiderAgent ?? affector;
                if (g.Kind.Predator) { if (g.Deaths >= 2 && g.State != State.Retreat) Retreat(g); }
                else if (g.Members.Count > 0) StartFlee(g, g.Centre, hunter?.Position.AsVec2 ?? WorkerMarshal.PositionOf(affected).AsVec2);
                bool ours = hunter != null && (WorkerMarshal.IsMain(hunter) || Party.PartyPresence.Instance?.PlayerMen.Contains(hunter) == true);
                if (!ours) return;
                Kills++;
                var k = new Carcass
                {
                    Body = affected, At = WorkerMarshal.PositionOf(affected), Kind = g.Kind, Cell = g.Cell, Owner = g.Owner, Missile = blow.IsMissile,
                    Weapon = (WeaponClass)blow.WeaponClass, Until = _t + 600f,
                    Reserve = g.Kind.Game && BattleSettings.WildlifePoaching ? Reserves.At(WorkerMarshal.PositionOf(affected).AsVec2) : null,
                };
                if (k.Reserve != null && Permitted(WorkerMarshal.PositionOf(affected), k.Reserve)) k.Reserve = null;   // hunting with the lord's own hunt
                _carcasses.Add(k);
                WildlifeBehavior.Instance?.Killed(g.Kind.Id, WorkerMarshal.PositionOf(affected).AsVec2);   // (hunting contracts count these)
                LastKill = $"{(WorkerMarshal.IsMain(hunter) ? "you" : hunter.Name.ToString())} killed a {g.Kind.Name}{(k.Missile ? $" with a {k.Weapon}" : "")}{(k.Reserve != null ? $" in {k.Reserve.Name}" : "")}";
                Log.Info("wildlife: " + LastKill);
                if (k.Reserve != null) Poaching(k, KillWitnessRange, "kill");
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: a kill failed: {e.GetType().Name}: {e.Message}");
            }
        }

        // ---------------------------------------------------------------- butchering

        private void TickHunting(Agent me)
        {
            if (_carcasses.Count == 0) return;
            for (int i = _carcasses.Count - 1; i >= 0; i--)
            {
                if (_t > _carcasses[i].Until && _carcasses[i] != _butchering) _carcasses.RemoveAt(i);
            }
            if (_butchering != null) { ButcherTick(me); return; }
            if (me.HasMount || Campaign.Current.CurrentMenuContext != null || Campaign.Current.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight)
            {
                _prompted = null;
                return;
            }
            Carcass near = Nearest(me.Position, ButcherReach);
            if (near == null) { _prompted = null; return; }
            if (near != _prompted)
            {
                _prompted = near;
                Say($"[{GameTexts.FindText("str_ui_agent_interaction_use")}] Butcher the {near.Kind.Name}");
            }
            if (InteractionHub.Instance?.Focused == null && Mission.InputManager != null && Mission.InputManager.IsGameKeyPressed(13)) StartButcher(near, me);
        }

        private Carcass Nearest(Vec3 at, float reach)
        {
            Carcass best = null;
            float bd = reach;
            foreach (Carcass c in _carcasses)
            {
                float d = (c.At.AsVec2 - at.AsVec2).Length;
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        private void StartButcher(Carcass k, Agent me)
        {
            _butchering = k;
            _butcherStart = _t;
            _butcherFrom = me.Position;
            _butcherLen = Math.Max(2f, 5f - Hero.MainHero.GetSkillValue(DefaultSkills.Scouting) / 75f);
            _nextStoop = 0f;
            Say($"You kneel and butcher the {k.Kind.Name}...");
        }

        private void ButcherTick(Agent me)
        {
            Carcass k = _butchering;
            if (me.HasMount || (me.Position - _butcherFrom).Length > 1.5f)
            {
                _butchering = null;
                Say("You leave the carcass.");
                return;
            }
            if (_t > _nextStoop)
            {
                _nextStoop = _t + 1.1f;
                try { me.SetActionChannel(1, ActStoop, true); } catch (Exception) { }
            }
            if (_t - _butcherStart < _butcherLen) return;
            try { me.SetActionChannel(1, ActRise, true); } catch (Exception) { }
            Finish(k);
        }

        /// <summary>Tests: the player butchers the nearest carcass within reach as [F] does (instant: done at once).</summary>
        public bool ButcherNearest(bool instant)
        {
            Agent me = Mission.MainAgent;
            Carcass k = me == null ? null : Nearest(me.Position, ButcherReach + 1f);
            if (k == null) return false;
            if (instant) Finish(k); else StartButcher(k, me);
            return true;
        }

        public Vec3? NearestCarcass(Vec3 at, float reach) => Nearest(at, reach)?.At;

        /// <summary>Tests: why the use key at a body did nothing (vc8 run 20261126_211845: a deer's key returned "" while the boar's and the wolf's in the same run worked).</summary>
        internal string ButcherState(Agent me)
        {
            Carcass near = me == null ? null : Nearest(me.Position, 30f);
            return $"{_carcasses.Count} carcasses, nearest {(near == null ? "none within 30 m" : $"{(near.At.AsVec2 - me.Position.AsVec2).Length:F1} m ({near.Kind.Name}), reach {ButcherReach:F1} m")}, " +
                   $"mounted {me?.HasMount}, prompted {(_prompted == null ? "none" : _prompted.Kind.Name)}, butchering {Butchering}, hub focus {InteractionHub.Instance?.Focused?.GetType().Name ?? "none"}, " +
                   $"menu {Campaign.Current.CurrentMenuContext != null}, talk {Campaign.Current.ConversationManager.IsConversationInProgress}, in a fight {OpenWorldCampaignContext.InPlayerFight}";
        }

        private void Finish(Carcass k)
        {
            _butchering = null;
            _prompted = null;
            _carcasses.Remove(k);
            Hero hero = Hero.MainHero;
            int meat = k.Kind.Meat > 0 ? k.Kind.Meat + hero.GetSkillValue(DefaultSkills.Scouting) / 100 : 0, hides = k.Kind.Hides;
            float pressure = WildlifeBehavior.Instance?.Pressure(k.Cell) ?? 0f;
            if (pressure > WildlifeBehavior.HalfYieldAbove && meat > 1) meat = Math.Max(1, meat / 2);
            WildlifeBehavior.Instance?.Hunted(k.Cell);
            ItemRoster goods = MobileParty.MainParty.ItemRoster;
            if (meat > 0) goods.AddToCounts(DefaultItems.Meat, meat);
            if (hides > 0) goods.AddToCounts(DefaultItems.Hides, hides);
            hero.AddSkillXp(DefaultSkills.Scouting, k.Kind.SkillXp);
            SkillObject weapon = WeaponSkill(k);
            if (weapon != null) hero.AddSkillXp(weapon, k.Kind.SkillXp);
            // (The body stays where it fell, as native corpses do, until the mission fades it: a dead agent's visuals may
            // already be gone, and a native call on them can't be caught.)
            Butchered++;
            string text = $"You butcher the {k.Kind.Name}: " + (meat > 0 ? $"{meat} meat" : "") + (hides > 0 ? $"{(meat > 0 ? ", " : "")}{hides} hide{(hides > 1 ? "s" : "")}" : "") + (meat == 0 && hides == 0 ? "nothing worth taking" : "");
            if (k.Owner != null)
            {
                // The herders' beast: theft.
                Thefts++;
                if (k.Owner.MapFaction != null) ChangeCrimeRatingAction.Apply(k.Owner.MapFaction, 3f, true);
                foreach (Hero n in k.Owner.Notables) ChangeRelationAction.ApplyPlayerRelation(n, -1, false, false);
                text += $". It belonged to the herders of {k.Owner.Name}.";
            }
            if (k.Reserve != null && !k.Witnessed) Poaching(k, ButcherWitnessRange, "butcher");
            LastButcher = text;
            InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
            Log.Info("wildlife: " + text + (weapon != null ? $" (+{k.Kind.SkillXp} {weapon.Name} xp)" : ""));
        }

        private static SkillObject WeaponSkill(Carcass k)
        {
            if (!k.Missile) return null;
            switch (k.Weapon)
            {
                case WeaponClass.Arrow: case WeaponClass.Bow: return DefaultSkills.Bow;
                case WeaponClass.Bolt: case WeaponClass.Crossbow: return DefaultSkills.Crossbow;
                case WeaponClass.Javelin: case WeaponClass.ThrowingAxe: case WeaponClass.ThrowingKnife: case WeaponClass.Stone: case WeaponClass.SlingStone: return DefaultSkills.Throwing;
                default: return DefaultSkills.Bow;
            }
        }

        // ---------------------------------------------------------------- poaching

        /// <summary>A poached carcass (the kill or the butchering): a crime if someone not of the player's party sees it.</summary>
        private void Poaching(Carcass k, float range, string what)
        {
            try
            {
                Agent me = Mission.MainAgent;
                Agent witness = PoachWitness(k.At, range);
                Reserves.Reserve r = k.Reserve;
                if (witness == null)
                {
                    if (what == "butcher") { PoachedUnseen++; LastPoaching = $"poached a {k.Kind.Name} in {r.Name}, unseen"; Say($"You poach the {k.Kind.Name} in {r.Name}. Nobody saw."); Log.Info("wildlife: " + LastPoaching); }
                    return;
                }
                k.Witnessed = true;
                PoachingSeen++;
                IFaction realm = r.Seat.MapFaction;
                float crime = r.Royal ? 20f : 12f;
                if (realm != null) ChangeCrimeRatingAction.Apply(realm, crime, true);
                Hero lord = r.Owner?.Leader;
                if (lord != null && lord != Hero.MainHero && lord.IsAlive) ChangeRelationAction.ApplyPlayerRelation(lord, r.Royal ? -5 : -3, true, true);
                if (realm != null && me != null) SocietyBehavior.Instance?.NoteSighting(realm, me.Position.AsVec2, r.Seat.StringId, witness.Name?.ToString());
                bool keeper = witness == _keeper;
                LastPoaching = $"poaching in {r.Name}: {(keeper ? "the gamekeeper" : witness.Name.ToString())} saw you {(what == "kill" ? "kill" : "butcher")} the {k.Kind.Name}: +{crime:F0} with {realm?.Name} (now {realm?.MainHeroCrimeRating:F0})";
                InformationManager.DisplayMessage(new InformationMessage($"Poaching! {(keeper ? "The gamekeeper" : witness.Name.ToString())} saw you take the {k.Kind.Name} in {r.Name}.", Colors.Red));
                Log.Info("wildlife: " + LastPoaching);
                LawLogic law = LawLogic.Instance;
                if (law != null && law.ArrestGuard == null && (keeper || LawLogic.IsGuard(witness)) && witness.IsActive())
                {
                    if (keeper) _keeperOf = null;   // he has a better errand than his rounds now
                    law.StartArrest(witness, r.Seat, LawLogic.Reason.Crime);
                }
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the poaching check failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Someone not of the player's party who sees a spot: within range on a clear line (the gamekeeper twice
        /// as far), nearest first.</summary>
        private Agent PoachWitness(Vec3 at, float range)
        {
            Agent me = Mission.MainAgent;
            var mine = new HashSet<Agent>(Party.PartyPresence.Instance?.PlayerMen ?? Enumerable.Empty<Agent>());
            Mission.GetNearbyAgents(at.AsVec2, range * 2f, _near);
            foreach (Agent a in _near.OrderBy(a => (a.Position - at).LengthSquared))
            {
                if (!a.IsHuman || !a.IsActive() || a == me || mine.Contains(a)) continue;
                float d = (a.Position - at).Length;
                if (d > (a == _keeper ? range * 2f : range)) continue;
                Vec3 eye = a.Position + new Vec3(0f, 0f, 1.6f);
                bool sees;
                try { sees = Mission.Scene.CheckPointCanSeePoint(eye, at + new Vec3(0f, 0f, 0.8f), null); }
                catch (Exception) { sees = true; }
                if (sees) return a;
            }
            return null;
        }

        // ---------------------------------------------------------------- the lord's forest and its gamekeeper

        private void TickReserve(Agent me)
        {
            if (!BattleSettings.WildlifePoaching) { if (_keeper != null) DropKeeper(true); return; }
            Reserves.Reserve r = MobileParty.MainParty.CurrentSettlement == null ? Reserves.At(me.Position.AsVec2) : null;
            _inReserve = r;
            if (r != null && r.Seat.StringId != _announced)
            {
                _announced = r.Seat.StringId;
                Say(r.Royal ? $"You enter {r.Name}. The deer and boar here are the king's." : $"You enter {r.Name}. The deer and boar here are {r.Owner?.Leader?.Name?.ToString() ?? "the lord"}'s.");
            }
            else if (r == null) _announced = null;
            if (_keeper != null && !_keeper.IsActive()) _keeper = null;
            if (_keeper != null)
            {
                float d = (_keeper.Position.AsVec2 - me.Position.AsVec2).Length;
                if (LawLogic.Instance?.ArrestGuard == _keeper) return;   // on his errand
                if ((r == null && d > 300f || d > 450f || IsNight) && Hidden(_keeper.Position.AsVec2, me, null)) { DropKeeper(false); return; }
                if (_t > _keeperNextMove)
                {
                    _keeperNextMove = _t + 8f + 6f * (float)_rng.NextDouble();
                    float a = (float)(_rng.NextDouble() * Math.PI * 2), dist = 60f + 80f * (float)_rng.NextDouble();
                    Vec3 to = OnNavmesh(me.Position.AsVec2 + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * dist);
                    if (to.IsValid)
                    {
                        _keeper.SetMaximumSpeedLimit(1.4f, false);
                        var wp = new WorldPosition(Mission.Scene, to);
                        _keeper.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                    }
                }
                return;
            }
            if (r == null || IsNight || _t < _keeperCooldown) return;
            _keeperCooldown = _t + 30f;
            if (_rng.NextDouble() < 0.5) SpawnKeeper(r, me, null);
        }

        /// <summary>The forest's gamekeeper (its seat's militia archer, on the player's side like the town's people), out of
        /// view 210-260 m off, or at a test's spot.</summary>
        public Agent SpawnKeeper(Reserves.Reserve r, Agent me, Vec2? at)
        {
            if (r?.Seat?.Culture == null || me == null) return null;
            CharacterObject troop = r.Seat.Culture.RangedMilitiaTroop ?? r.Seat.Culture.BasicTroop;
            if (troop == null) return null;
            Vec3 spot = Vec3.Invalid;
            for (int tries = 0; tries < 10 && !spot.IsValid; tries++)
            {
                float a = (float)(_rng.NextDouble() * Math.PI * 2), dist = 210f + 50f * (float)_rng.NextDouble();
                Vec2 c = at ?? me.Position.AsVec2 + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * dist;
                if (at == null && !Hidden(c, me, null)) continue;
                spot = OnNavmesh(c);
                if (at != null && !spot.IsValid) at = at.Value + new Vec2(2f, 0f);
            }
            if (!spot.IsValid) return null;
            try
            {
                Vec2 dir = (me.Position.AsVec2 - spot.AsVec2).Normalized();
                Monster monster = TaleWorlds.Core.FaceGen.GetBaseMonsterFromRace(troop.Race);
                var data = new AgentBuildData(troop).Team(Mission.PlayerTeam).TroopOrigin(new SideOrigin(troop)).Equipment(troop.FirstBattleEquipment.Clone())
                    .Monster(monster).InitialPosition(in spot).InitialDirection(in dir).Controller(AgentControllerType.AI).NoHorses(true);
                Agent k = Mission.SpawnAgent(data);
                if (k == null) return null;
                if (k.HumanAIComponent == null) k.AddComponent(new HumanAIComponent(k));
                k.SetWatchState(Agent.WatchState.Patrolling);
                _keeper = k;
                _keeperOf = r;
                _keeperNextMove = 0f;
                Keepers++;
                Log.Info($"wildlife: the gamekeeper of {r.Name} ({troop.Name}) walks the woods at ({spot.x:F0},{spot.y:F0})");
                return k;
            }
            catch (Exception e)
            {
                Log.Info($"wildlife: the gamekeeper could not be spawned: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        private void DropKeeper(bool now)
        {
            Agent k = _keeper;
            _keeper = null;
            _keeperOf = null;
            if (k == null || !k.IsActive()) return;
            try { k.FadeOut(true, true); } catch (Exception) { }
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
