using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>The orders one man can be given (<see cref="SingleOrders"/>).</summary>
    public enum SingleOrder { None, Attack, Hold, Use, Follow, Scout, Rejoin }

    /// <summary>
    /// Orders for one soldier instead of a formation (GAMEPLAY_PLAN wishlist): look at one of your men and press the order
    /// key (single_order_key, default 9 -- 1-8 and 0 select formations, 9 is free; controller single_order_pad, default the
    /// View/Back button, which a singleplayer battle leaves unbound: every other pad button is a combat or order-menu key)
    /// to pick him; each
    /// further tap steps to the next order, and holding the key gives the order shown (holding the first press gives the
    /// one it opened on: Attack with an enemy under the aim, else Hold):
    ///   Attack -- "take down that man": the enemy under the aim when the order is given, until he falls;
    ///   Hold   -- "hold this spot / this door": the ground under the aim (or where he stands), facing away from you;
    ///   Use    -- "use that gate / ladder / engine": the machine nearest the aim (single_orders_use);
    ///   Follow -- "follow me": stays a few metres behind the player;
    ///   Scout  -- "scout ahead": runs ahead along the player's view, reports the enemies he sees, then comes back;
    ///   Rejoin -- back to his formation's orders.
    /// Each order uses the engine's own per-agent overrides (scripted position, target agent, look agent). An agent in a
    /// formation follows his formation's slot whatever his scripted position says (play:singleorders, integration run
    /// 2026-10-17: Hold, Follow and Scout never moved the man), so the ordered man leaves his formation while ordered and
    /// goes back to it on Rejoin (or when his target falls, or the scout returns), when every override is released too.
    /// Managed only: no engine patch. PartyPresence leaves ordered men alone.
    /// Switch: single_orders=0 in battle_settings.txt turns it off.
    /// </summary>
    public class SingleOrders : MissionLogic
    {
        /// <summary>The cycle the key steps through, in this order.</summary>
        public static readonly SingleOrder[] Menu = { SingleOrder.Attack, SingleOrder.Hold, SingleOrder.Use, SingleOrder.Follow, SingleOrder.Scout, SingleOrder.Rejoin };

        private const float HoldToGive = 0.45f;        // seconds the key is held to give the order shown
        private const float PickTimeout = 5f;          // the picked man is forgotten this long after the last tap
        private const float PickRange = 60f, AimRange = 150f;
        private const float UpdateEvery = 0.5f;
        private const float FollowNear = 3.5f, FollowFar = 6f;
        private const float ScoutDistance = 80f, ScoutSight = 70f, ScoutGiveUp = 75f, ScoutBackNear = 8f;
        private const uint PickedContour = 0xFFE0C040, OrderedContour = 0xFF60B0FF;

        private sealed class Command
        {
            public Agent Man;
            public SingleOrder Order;
            public Agent Target;
            public Vec2 Point;
            public Vec2 Facing;
            public float Since;
            public bool ScoutReturning;
            public bool Ranged;              // an Attack shot from where he stands (single_orders_shoot)
            public UsableMachine Machine;    // a Use order's machine and its standing point
            public StandingPoint Point2;
            public int Slot;
            /// <summary>The formation he left for the order (he goes back to it on release).</summary>
            public Formation Formation;
        }

        private readonly Dictionary<Agent, Command> _orders = new Dictionary<Agent, Command>();
        private float _now, _timer;
        private Agent _picked;
        private int _choice;
        private float _lastTap = -100f, _downFor;
        private bool _wasDown, _givenThisPress, _pickedThisPress;
        private InputKey _key = InputKey.D9, _pad = InputKey.ControllerLOption;

        public static SingleOrders Instance => Mission.Current?.GetMissionBehavior<SingleOrders>();
        public static bool Enabled => BattleSettings.SingleOrders;

        /// <summary>Tests: the man and order shown in the key's cycle (null when none is picked).</summary>
        public Agent Picked => _picked;
        public SingleOrder Shown => _picked == null ? SingleOrder.None : Menu[_choice];
        /// <summary>Tests: messages given, newest last (the scout's report among them).</summary>
        public readonly List<string> Messages = new List<string>();
        public int ScoutReports { get; private set; }
        /// <summary>Tests: picks this man instead of the one under the aim.</summary>
        public Agent TestPick;

        /// <summary>Whether this man is under a single order (PartyPresence leaves him alone).</summary>
        public static bool IsOrdered(Agent a) => a != null && Instance is SingleOrders so && so._orders.ContainsKey(a);
        public SingleOrder OrderOf(Agent a) => a != null && _orders.TryGetValue(a, out Command c) ? c.Order : SingleOrder.None;
        public IEnumerable<Agent> Ordered => _orders.Keys;

        public override void AfterStart()
        {
            if (Enum.TryParse(BattleSettings.SingleOrderKey, true, out InputKey k)) _key = k;
            if (Enum.TryParse(BattleSettings.SingleOrderPad, true, out InputKey p)) _pad = p;
        }

        private readonly DeferQueue<Agent> _removed = new DeferQueue<Agent>();

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            // The engine calls this from its worker threads too: queued for the main tick there.
            if (MainThread.IsWorker) { _removed.Add(affected); return; }
            RemovedMain(affected);
        }

        private void RemovedMain(Agent affected)
        {
            if (affected == _picked) ClearPick();
            if (_orders.Remove(affected)) return;
            // A man whose target fell goes back to his formation (the next update would see it too; this is at once).
            foreach (Command c in _orders.Values.Where(c => c.Target == affected).ToList())
            {
                Say(c.Man, "done. He's down.");
                Release(c.Man);
            }
        }

        public override void OnMissionTick(float dt)
        {
            MainThread.Mark();
            int n = _removed.Take(out Agent[] gone);
            for (int i = 0; i < n; i++) RemovedMain(gone[i]);
            _removed.Done(n);
            if (!Enabled) return;
            _now += dt;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && InputAllowed()) TickInput(dt, Input.IsKeyDown(_key) || Input.IsKeyDown(_pad));
            if (_picked != null && _now - _lastTap > PickTimeout) ClearPick();
            if ((_timer -= dt) > 0f) return;
            _timer = UpdateEvery;
            foreach (Command c in _orders.Values.ToList()) Update(c, me);
        }

        /// <summary>This frame's pad press is a single order's (a man of yours picked or under the aim): native's own use
        /// of the button -- the Encyclopedia -- is skipped for it (Patches/MapBarKeyGuard).</summary>
        public bool TakesPadPress() =>
            Input.IsKeyPressed(_pad) && Mission.MainAgent != null && InputAllowed() && ((_picked != null && _picked.IsActive()) || PickOnAim(friendly: true) != null);

        private bool InputAllowed()
        {
            if (Mission.IsOrderMenuOpen || Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.Barter) return false;
            if (Campaign.Current != null && (Campaign.Current.CurrentMenuContext != null || Campaign.Current.ConversationManager.IsConversationInProgress)) return false;
            return ScreenManager.TopScreen is MissionScreen ms && !ms.IsPhotoModeEnabled;
        }

        // ------------------------------------------------------------------ the key: tap to pick and cycle, hold to give

        /// <summary>One frame of the order key (tests call it with a simulated key state).</summary>
        public void TickInput(float dt, bool down)
        {
            if (down && !_wasDown)
            {
                // A press picks the man under the aim (if none is picked yet); a short press then steps the order on its
                // release, a long one gives the order shown -- so holding never skips past the order you see.
                _downFor = 0f;
                _givenThisPress = false;
                _pickedThisPress = false;
                if (_picked == null || !_picked.IsActive())
                {
                    Agent man = TestPick ?? PickOnAim(friendly: true);
                    if (man == null)
                    {
                        Message("Look at one of your men to give him an order.");
                        _wasDown = true;
                        return;
                    }
                    Pick(man);
                    _pickedThisPress = true;
                    ShowChoice();
                }
                _lastTap = _now;
            }
            else if (!down && _wasDown)
            {
                if (_picked != null && !_givenThisPress && !_pickedThisPress)
                {
                    _choice = (_choice + 1) % Menu.Length;
                    _lastTap = _now;
                    ShowChoice();
                }
                _pickedThisPress = false;
            }
            else if (down && _picked != null && !_givenThisPress)
            {
                _downFor += dt;
                if (_downFor >= HoldToGive)
                {
                    _givenThisPress = true;
                    Agent man = _picked;
                    SingleOrder order = Menu[_choice];
                    ClearPick();
                    Give(man, order);
                }
            }
            _wasDown = down;
        }

        private void Pick(Agent man)
        {
            _picked = man;
            // Start on the order that fits what is under the aim: an enemy -> Attack, otherwise Hold.
            _choice = PickOnAim(friendly: false) != null ? 0 : BattleSettings.SingleOrdersUse && MachineOnAim() != null ? Array.IndexOf(Menu, SingleOrder.Use) : 1;
            Contour(man, PickedContour);
        }

        private void ClearPick()
        {
            if (_picked != null) Contour(_picked, _orders.ContainsKey(_picked) ? OrderedContour : (uint?)null);
            _picked = null;
        }

        private void ShowChoice()
        {
            string key = KeyName(_key);
            Message($"{NameOf(_picked)}: {Describe(Menu[_choice])}   (tap {key}: next order, hold {key}: give it)");
        }

        private static string KeyName(InputKey k)
        {
            string n = k.ToString();
            return n.Length == 2 && n[0] == 'D' && char.IsDigit(n[1]) ? n.Substring(1) : n;
        }

        private static string Describe(SingleOrder o)
        {
            switch (o)
            {
                case SingleOrder.Attack: return "take down the man I'm aiming at";
                case SingleOrder.Hold: return "hold the spot I'm aiming at";
                case SingleOrder.Use: return "use the gate, ladder or engine I'm aiming at";
                case SingleOrder.Follow: return "follow me";
                case SingleOrder.Scout: return "scout ahead";
                case SingleOrder.Rejoin: return "back to your formation";
                default: return o.ToString();
            }
        }

        // ------------------------------------------------------------------ giving orders

        /// <summary>Gives the order with the target and point under the player's aim (the key, and tests).</summary>
        public bool Give(Agent man, SingleOrder order)
        {
            Agent me = Mission.MainAgent;
            switch (order)
            {
                case SingleOrder.Attack:
                    return Attack(man, PickOnAim(friendly: false));
                case SingleOrder.Hold:
                    Vec3? spot = AimPoint();
                    Vec2 point = spot?.AsVec2 ?? man.Position.AsVec2;
                    Vec2 facing = me != null ? point - me.Position.AsVec2 : man.LookDirection.AsVec2;
                    return Hold(man, point, facing);
                case SingleOrder.Use:
                    return Use(man, MachineOnAim());
                case SingleOrder.Follow:
                    return Follow(man);
                case SingleOrder.Scout:
                    Vec2 ahead = me != null ? Flat(Aim(out _)) : man.LookDirection.AsVec2;
                    return Scout(man, ahead);
                case SingleOrder.Rejoin:
                    if (!_orders.ContainsKey(man)) { Say(man, "I'm with the others already."); return false; }
                    Say(man, "back to the line.");
                    Release(man);
                    return true;
            }
            return false;
        }

        public bool Attack(Agent man, Agent target)
        {
            if (!Orderable(man)) return false;
            if (target == null || !target.IsActive())
            {
                Message($"{NameOf(man)}: who? (aim at an enemy)");
                return false;
            }
            if (!target.IsEnemyOf(man))
            {
                Message($"{NameOf(man)} won't attack {NameOf(target)}: he is not an enemy.");
                return false;
            }
            Command c = Start(man, SingleOrder.Attack);
            c.Target = target;
            man.SetAutomaticTargetSelection(false);
            man.SetTargetAgent(target);
            man.SetLookAgent(target);
            man.SetWatchState(Agent.WatchState.Alarmed);
            // "Take down that guard with your bow": a man with a bow, crossbow or throwing weapons (and its ammunition)
            // takes it up and shoots from where he stands while the target is within ShootRange.
            c.Ranged = BattleSettings.SingleOrdersShoot && (target.Position - man.Position).Length <= ShootRange && TakeUpRanged(man);
            if (c.Ranged)
            {
                Stand(man, target.Position);
                Say(man, $"I have {NameOf(target)} in my sights.");
                return true;
            }
            Close(man, target.Position);
            Say(man, $"going for {NameOf(target)}.");
            return true;
        }

        public bool Hold(Agent man, Vec2 point, Vec2 facing)
        {
            if (!Orderable(man)) return false;
            Command c = Start(man, SingleOrder.Hold);
            c.Point = point;
            c.Facing = facing.LengthSquared > 0.01f ? facing.Normalized() : man.LookDirection.AsVec2.Normalized();
            man.ResetLookAgent();
            if (!GoTo(man, point, c.Facing, out Vec3 there)) { Release(man); Message($"{NameOf(man)} can't get there."); return false; }
            // The spot he was sent to (the navmesh nearest the asked point, up to 4 m off): held against it, not the asked
            // point -- he stood 3 m from that and was sent again every half second (integration run 2026-10-18).
            c.Point = there.AsVec2;
            Say(man, "I'll hold there.");
            return true;
        }

        public bool Follow(Agent man)
        {
            if (!Orderable(man) || Mission.MainAgent == null) return false;
            Command c = Start(man, SingleOrder.Follow);
            c.Slot = _orders.Values.Count(o => o.Order == SingleOrder.Follow) - 1;
            man.SetMaximumSpeedLimit(-1f, false);   // he runs to keep up (Release resets it)
            Update(c, Mission.MainAgent);
            Say(man, "right behind you.");
            return true;
        }

        private const float ShootRange = 90f;

        /// <summary>Wields his ranged weapon with ammunition left, if he has one (the slot test is native
        /// Agent.HasRangedWeapon's).</summary>
        private static bool TakeUpRanged(Agent man)
        {
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                MissionWeapon w = man.Equipment[i];
                if (w.IsEmpty || w.GetRangedUsageIndex() < 0 || !man.Equipment.HasAmmo(i, out _, out _, out _)) continue;
                if (man.GetPrimaryWieldedItemIndex() != i) man.TryToWieldWeaponInSlot(i, Agent.WeaponWieldActionType.WithAnimation, false);
                return true;
            }
            return false;
        }

        /// <summary>Keeps him where he is, facing the target (the scripted position leaves attacking allowed).</summary>
        private void Stand(Agent man, Vec3 target)
        {
            Vec2 facing = target.AsVec2 - man.Position.AsVec2;
            var wp = new WorldPosition(Mission.Scene, man.Position);
            if (facing.LengthSquared > 0.01f) man.SetScriptedPositionAndDirection(ref wp, facing.RotationInRadians, false);
            else man.SetScriptedPosition(ref wp, false);
        }

        /// <summary>The usable machine (gate, ladder, siege engine, lever) nearest the point under the aim, within 6 m.</summary>
        public UsableMachine MachineOnAim()
        {
            Vec3? at = AimPoint();
            if (at == null) return null;
            UsableMachine best = null;
            float bestD = 6f;
            foreach (MissionObject mo in Mission.ActiveMissionObjects)
            {
                if (!(mo is UsableMachine um) || um.IsDisabled || um.StandingPoints == null || um.StandingPoints.Count == 0) continue;
                var e = um.GameEntity;
                if (!e.IsValid) continue;
                float d = (e.GlobalPosition - at.Value).Length;
                if (d < bestD) { bestD = d; best = um; }
            }
            return best;
        }

        /// <summary>"Use that gate / ladder / engine": he walks to a free standing point of it the native way
        /// (HumanAIComponent's move to a usable object, as a machine's own AI sends its users). The machine's AI starts him
        /// using it when it ticks there (UsableMachineAIBase.Tick calls UseGameObject once he can reach it); this class
        /// never calls UseGameObject itself.</summary>
        public bool Use(Agent man, UsableMachine machine)
        {
            if (!BattleSettings.SingleOrdersUse || !Orderable(man)) return false;
            if (machine == null) { Message($"{NameOf(man)}: use what? (aim at a gate, a ladder or an engine)"); return false; }
            StandingPoint sp = machine.StandingPoints
                .Where(p => p != null && !p.IsDeactivated && !p.HasUser && !p.HasAIMovingTo && !p.IsDisabledForAgent(man))
                .OrderBy(p => p.GameEntity.IsValid ? (p.GameEntity.GlobalPosition - man.Position).LengthSquared : float.MaxValue)
                .FirstOrDefault();
            if (sp == null) { Message($"{NameOf(man)}: there's no room at it."); return false; }
            Command c = Start(man, SingleOrder.Use);
            c.Machine = machine;
            c.Point2 = sp;
            man.ResetLookAgent();
            try
            {
                man.AIMoveToGameObjectEnable(sp, machine, Agent.AIScriptedFrameFlags.NoAttack);
            }
            catch (Exception e)
            {
                Log.Info($"single orders: sending {NameOf(man)} to {machine.GetType().Name} threw {e.GetType().Name}: {e.Message}");
                Release(man);
                return false;
            }
            Say(man, $"on my way to the {MachineName(machine)}.");
            return true;
        }

        private static string MachineName(UsableMachine m)
        {
            switch (m)
            {
                case SiegeLadder _: return "ladder";
                case CastleGate _: return "gate";
                case BatteringRam _: return "ram";
                case SiegeTower _: return "tower";
                case RangedSiegeWeapon _: return "engine";
                default: return m.GetType().Name;
            }
        }

        public bool Scout(Agent man, Vec2 direction)
        {
            if (!Orderable(man)) return false;
            Vec2 dir = direction.LengthSquared > 0.01f ? direction.Normalized() : man.LookDirection.AsVec2.Normalized();
            Vec2 from = (Mission.MainAgent ?? man).Position.AsVec2;
            Command c = Start(man, SingleOrder.Scout);
            c.Point = from + dir * ScoutDistance;
            c.Facing = dir;
            man.ResetLookAgent();
            man.SetMaximumSpeedLimit(-1f, false);
            if (!GoTo(man, c.Point, dir)) { Release(man); Message($"{NameOf(man)} can't go that way."); return false; }
            Say(man, "I'll have a look.");
            return true;
        }

        private bool Orderable(Agent man)
        {
            Agent me = Mission.MainAgent;
            if (man == null || !man.IsActive() || !man.IsHuman || man == me || !man.IsAIControlled) return false;
            if (me != null && man.Team != me.Team) { Message($"{NameOf(man)} is not one of your men."); return false; }
            if (man.HumanAIComponent == null) man.AddComponent(new HumanAIComponent(man));
            return true;
        }

        private Command Start(Agent man, SingleOrder order)
        {
            if (!_orders.TryGetValue(man, out Command c))
            {
                c = new Command { Man = man };
                _orders[man] = c;
                // Out of his formation: its slot would hold him whatever his scripted position says.
                if (man.Formation != null)
                {
                    c.Formation = man.Formation;
                    man.Formation = null;
                }
                man.SetFormationFrameDisabled();
            }
            else
            {
                // A new order replaces the old one: its overrides are cleared first.
                man.SetAutomaticTargetSelection(true);
                man.ResetLookAgent();
            }
            c.Order = order;
            c.Target = null;
            c.ScoutReturning = false;
            c.Ranged = false;
            c.Machine = null;
            c.Point2 = null;
            c.Since = _now;
            Contour(man, OrderedContour);
            return c;
        }

        /// <summary>Back to his formation's orders: every override this class set is undone.</summary>
        public void Release(Agent man)
        {
            if (man == null) return;
            _orders.TryGetValue(man, out Command c);
            _orders.Remove(man);
            if (!man.IsActive()) return;
            try
            {
                if (man.IsAIControlled && man.HumanAIComponent != null && man.AIMoveToGameObjectIsEnabled()) man.AIMoveToGameObjectDisable();
                if (c?.Order == SingleOrder.Use && man.IsUsingGameObject) man.StopUsingGameObject(true);
            }
            catch (Exception e) { Log.Info($"single orders: releasing {NameOf(man)} from his machine threw {e.GetType().Name}: {e.Message}"); }
            man.DisableScriptedMovement();
            man.SetTargetAgent(null);
            // Back into the formation he left (if it is still his team's).
            Formation f = c?.Formation;
            if (f != null && man.Formation == null && man.Team != null && f.Team == man.Team) man.Formation = f;
            man.SetAutomaticTargetSelection(true);
            man.ResetLookAgent();
            man.SetMaximumSpeedLimit(-1f, false);
            if (OpenWorldCampaignContext.InPlayerFight) man.SetWatchState(Agent.WatchState.Alarmed);
            Contour(man, null);
        }

        // ------------------------------------------------------------------ keeping orders going

        private void Update(Command c, Agent me)
        {
            Agent man = c.Man;
            if (!man.IsActive()) { _orders.Remove(man); return; }
            switch (c.Order)
            {
                case SingleOrder.Attack:
                    if (c.Target == null || !c.Target.IsActive()) { Say(man, "done."); Release(man); return; }
                    if (man.GetTargetAgent() != c.Target) man.SetTargetAgent(c.Target);
                    if (c.Ranged && (c.Target.Position - man.Position).Length <= ShootRange && man.HasRangedWeapon(checkHasAmmo: true)) Stand(man, c.Target.Position);
                    else { c.Ranged = false; Close(man, c.Target.Position); }
                    break;
                case SingleOrder.Use:
                    if (c.Machine == null || c.Point2 == null || c.Point2.IsDeactivated || (c.Point2.HasUser && c.Point2.UserAgent != man)) { Say(man, "I can't use it now."); Release(man); return; }
                    if (man.IsUsingGameObject) break;   // at work (the machine's own AI took him on)
                    if (!man.AIMoveToGameObjectIsEnabled() && _now - c.Since > 3f)
                    {
                        // The machine's AI let him go (done, or no machine AI ticks here): back to his formation.
                        Say(man, "done here.");
                        Release(man);
                        return;
                    }
                    break;
                case SingleOrder.Hold:
                    // The engine keeps him there; he is only sent back if something pushed him off.
                    if ((man.Position.AsVec2 - c.Point).Length > 2.5f && _now - c.Since > 3f) GoTo(man, c.Point, c.Facing);
                    break;
                case SingleOrder.Follow:
                    if (me == null || !me.IsActive()) return;
                    Vec2 behind = BehindPlayer(me, c.Slot);
                    float d = (man.Position.AsVec2 - me.Position.AsVec2).Length;
                    if (d > FollowFar || (man.Position.AsVec2 - behind).Length > FollowNear) GoTo(man, behind, me.LookDirection.AsVec2);
                    break;
                case SingleOrder.Scout:
                    if (!c.ScoutReturning)
                    {
                        if ((man.Position.AsVec2 - c.Point).Length < 6f || _now - c.Since > ScoutGiveUp)
                        {
                            Report(man);
                            c.ScoutReturning = true;
                        }
                    }
                    else if (me == null || !me.IsActive() || (man.Position.AsVec2 - me.Position.AsVec2).Length < ScoutBackNear)
                    {
                        Say(man, "back.");
                        Release(man);
                        return;
                    }
                    else
                    {
                        GoTo(man, BehindPlayer(me, 0), me.LookDirection.AsVec2);
                    }
                    break;
            }
        }

        private void Report(Agent man)
        {
            Vec2 at = man.Position.AsVec2;
            var seen = Mission.Agents.Where(a => a.IsActive() && a.IsHuman && a.IsEnemyOf(man) && (a.Position.AsVec2 - at).Length < ScoutSight).ToList();
            ScoutReports++;
            if (seen.Count == 0) { Say(man, "no one out there."); return; }
            float nearest = seen.Min(a => (a.Position.AsVec2 - at).Length);
            int riders = seen.Count(a => a.HasMount);
            Say(man, $"{seen.Count} enemies ahead{(riders > 0 ? $", {riders} of them mounted" : "")}, the nearest {nearest:F0} m from me.");
        }

        private static Vec2 BehindPlayer(Agent me, int slot)
        {
            Vec2 fwd = me.LookDirection.AsVec2;
            fwd = fwd.LengthSquared > 0.01f ? fwd.Normalized() : new Vec2(0f, 1f);
            float side = (slot % 2 == 0 ? 1f : -1f) * (1.5f + slot / 2 * 1.2f);
            return me.Position.AsVec2 - fwd * 3f + fwd.RightVec() * side;
        }

        private bool GoTo(Agent man, Vec2 point, Vec2 facing) => GoTo(man, point, facing, out _);

        /// <summary>The point a man under an order is going to or holding (tests).</summary>
        public Vec2 PointOf(Agent a) => a != null && _orders.TryGetValue(a, out Command c) ? c.Point : Vec2.Invalid;

        /// <summary>A scripted position at the point, facing the given way: the navmesh at the point itself (or the nearest
        /// navmesh within a few metres), so the pathfinder routes him there. A straight walk along the navmesh from where
        /// he stands -- what this did first -- stops at the first edge it meets: from a town gate that was 3-5 m, and
        /// Hold and Scout never got anywhere (play:singleorders, 2026-10-17). The straight walk is the fallback.</summary>
        private bool GoTo(Agent man, Vec2 point, Vec2 facing, out Vec3 reach)
        {
            Scene scene = Mission.Scene;
            reach = OnNavmesh(scene, point);
            if (!reach.IsValid)
            {
                var from = new WorldPosition(scene, man.Position);
                reach = scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, point);
            }
            if (!reach.IsValid) return false;
            var wp = new WorldPosition(scene, reach);
            if (facing.LengthSquared > 0.01f) man.SetScriptedPositionAndDirection(ref wp, facing.RotationInRadians, false);
            else man.SetScriptedPosition(ref wp, false);
            return true;
        }

        /// <summary>The navmesh at a point (its ground there), or the nearest within 4 m; invalid if none.</summary>
        private static Vec3 OnNavmesh(Scene scene, Vec2 point)
        {
            foreach (float r in new[] { 0f, 1f, 2f, 3f, 4f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    double a = k * Math.PI / 4;
                    Vec2 p = point + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    float z = scene.GetTerrainHeight(p, true);
                    var rec = PathFaceRecord.NullFaceRecord;
                    scene.GetNavMeshFaceIndex(ref rec, new Vec3(p.x, p.y, z + 0.5f), true);
                    if (rec.FaceIndex < 0) continue;
                    var c = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(rec.FaceIndex, ref c);
                    if (Math.Abs(c.z - z) > 3f) continue;   // a wall walk or a roof above the ground: not here
                    return new Vec3(p.x, p.y, z);
                }
            }
            return Vec3.Invalid;
        }

        /// <summary>Close on the target: a scripted position at him while he is far; near him the combat AI takes over
        /// (his target agent is set), since a scripted position on the target kept him moving rather than fighting
        /// (play:singleorders: 66 m closed to 9.7 m, never struck).</summary>
        private static void Close(Agent man, Vec3 at)
        {
            if ((man.Position - at).Length < 8f)
            {
                man.DisableScriptedMovement();
                return;
            }
            var wp = new WorldPosition(Mission.Current.Scene, at);
            man.SetScriptedPosition(ref wp, false);
        }

        // ------------------------------------------------------------------ aim

        /// <summary>The camera's aim ray (the player's eyes when there is no mission camera).</summary>
        private Vec3 Aim(out Vec3 from)
        {
            if (ScreenManager.TopScreen is MissionScreen ms && ms.CombatCamera != null)
            {
                from = ms.CombatCamera.Position;
                Vec3 d = ms.CombatCamera.Direction;
                if (d.LengthSquared > 0.01f) return d.NormalizedCopy();
            }
            Agent me = Mission.MainAgent;
            from = me != null ? me.GetEyeGlobalPosition() : Vec3.Zero;
            return me != null ? me.LookDirection.NormalizedCopy() : new Vec3(0f, 1f, 0f);
        }

        /// <summary>The agent nearest the aim ray: one of the player's men (friendly) or an enemy of the player.</summary>
        public Agent PickOnAim(bool friendly)
        {
            Vec3 dir = Aim(out Vec3 from);
            return PickOnRay(from, dir, friendly);
        }

        /// <summary>The agent nearest the ray within a cone that widens with distance (tests call it directly).</summary>
        public Agent PickOnRay(Vec3 from, Vec3 dir, bool friendly)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return null;
            float range = friendly ? PickRange : AimRange;
            Agent best = null;
            float bestScore = 1f;
            foreach (Agent a in Mission.Agents)
            {
                if (!a.IsActive() || !a.IsHuman || a == me) continue;
                if (friendly ? (a.Team != me.Team || !a.IsAIControlled) : !a.IsEnemyOf(me)) continue;
                Vec3 v = a.Position + new Vec3(0f, 0f, 1.1f) - from;
                float t = Vec3.DotProduct(v, dir);
                if (t < 1f || t > range) continue;
                float lateral = (v - dir * t).Length;
                float score = lateral / (0.7f + t * 0.025f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = a;
                }
            }
            return best;
        }

        /// <summary>The ground or object under the aim, if any within range.</summary>
        private Vec3? AimPoint()
        {
            Vec3 dir = Aim(out Vec3 from);
            Vec3 to = from + dir * AimRange;
            if (Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, 0.05f, BodyFlags.CommonFocusRayCastExcludeFlags))
                return from + dir * dist;
            return null;
        }

        private static Vec2 Flat(Vec3 v)
        {
            Vec2 f = v.AsVec2;
            return f.LengthSquared > 0.0001f ? f.Normalized() : new Vec2(0f, 1f);
        }

        // ------------------------------------------------------------------ feedback

        private static string NameOf(Agent a) => a?.Name?.ToString() ?? "someone";

        private void Say(Agent man, string text) => Message($"{NameOf(man)}: {text}");

        private void Message(string text)
        {
            Messages.Add(text);
            if (Messages.Count > 50) Messages.RemoveAt(0);
            InformationManager.DisplayMessage(new InformationMessage(text, new Color(0.85f, 0.85f, 0.7f)));
        }

        private static void Contour(Agent a, uint? color)
        {
            try { a?.AgentVisuals?.SetContourColor(color, true); }
            catch (Exception) { }
        }
    }
}
