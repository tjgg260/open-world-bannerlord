using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.MissionViews.Order;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Your party under your command at all times, with the native order system of a battle (the order bar, F1-F8 and the
    /// rest, the order flag): the men walking with you (PartyPresence) and, in a fight, every man of your side are in
    /// your team's formations, and you are its general.
    /// <list type="bullet">
    /// <item>Formations are the party screen's: the formation chosen for a troop type there
    /// (Campaign.PlayerFormationPreferences) is the one its men fall into; otherwise the troop's own class (infantry,
    /// archers, cavalry, horse archers).</item>
    /// <item>On the march a formation that has had no order from you follows you in a column ("Follow me" + column
    /// arrangement). When you give an order it keeps it until you give another, in the world or in a fight.</item>
    /// <item>When your fight starts, formations still on the march order are ordered to charge (your men fight, as they
    /// did before orders); when it ends, those and any you gave orders to in the fight are set back to following
    /// you. Orders you gave outside a fight stay.</item>
    /// <item>While you visit a settlement, formations following you stop where they are and wait outside.</item>
    /// </list>
    /// The native order views (OrderTroopPlacer, the Gauntlet order bar) are added to the world's mission screen once
    /// your team exists (MissionScreen.AddMissionView).
    /// </summary>
    public class PartyOrders : MissionLogic
    {
        public static PartyOrders Instance => Mission.Current?.GetMissionBehavior<PartyOrders>();

        /// <summary>Formations whose current order is ours (the march, the charge at a fight's start), not the player's.</summary>
        private readonly HashSet<Formation> _auto = new HashSet<Formation>();
        private readonly Dictionary<Formation, MovementOrder.MovementOrderEnum> _autoKind = new Dictionary<Formation, MovementOrder.MovementOrderEnum>();
        private bool _viewsAdded, _fighting, _visiting;
        private float _timer;
        private Agent _owner;

        public bool OrderViewsUp => _viewsAdded;
        public int OrdersByPlayer { get; private set; }
        public string LastPlayerOrder { get; private set; }

        public override void OnMissionTick(float dt)
        {
            if (!PartyPresence.Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            Team team = Mission.PlayerTeam;
            Agent me = Mission.MainAgent;
            if (team == null || me == null || !me.IsActive()) return;
            if (Enlisted.EnlistInLine.Holds(team, me)) { _owner = null; return; }   // R-112: a soldier of a lord's army is given no command (D3); he is put in a formation of the army's men
            if (_owner != me) TakeCommand(team, me);
            if (!_viewsAdded) AddOrderViews();
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            Watch(team, me);
        }

        /// <summary>The player as general of their team: the order controller is theirs, every formation answers to them.</summary>
        private void TakeCommand(Team team, Agent me)
        {
            _owner = me;
            try
            {
                team.SetPlayerRole(true, false);
                team.GeneralAgent = me;
                team.PlayerOrderController.Owner = me;
                if (_ordersFrom != team.PlayerOrderController)
                {
                    if (_ordersFrom != null) _ordersFrom.OnOrderIssued -= OnPlayerOrder;
                    _ordersFrom = team.PlayerOrderController;
                    _ordersFrom.OnOrderIssued += OnPlayerOrder;
                }
                foreach (Formation f in team.FormationsIncludingEmpty) f.PlayerOwner = me;
                // Back on their feet (a new agent): the march follows the new one.
                foreach (Formation f in _auto.ToList())
                {
                    if (_autoKind.TryGetValue(f, out MovementOrder.MovementOrderEnum kind) && kind == MovementOrder.MovementOrderEnum.Follow) Give(f, MovementOrder.MovementOrderFollow(me), true);
                }
                Log.Info($"orders: the player commands their team ({team.FormationsIncludingEmpty.Count()} formations)");
            }
            catch (Exception e)
            {
                Log.Info($"orders: taking command failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private OrderController _ordersFrom;

        /// <summary>An order from the player's order controller (the order bar, its keys): those formations are theirs.</summary>
        private void OnPlayerOrder(OrderType orderType, MBReadOnlyList<Formation> applied, OrderController controller, params object[] args)
        {
            bool inFight = OpenWorldCampaignContext.InPlayerFight || Battle.FieldDeployment.Forming;   // (the hosts forming up: an order for the fight)
            if (orderType == OrderType.FallBack && BattleSettings.BattleOrders) FallBackHere(applied);
            foreach (Formation f in applied)
            {
                _auto.Remove(f);
                _autoKind.Remove(f);
                _seen.Add(f);
                if (inFight) _fightOrders.Add(f); else _fightOrders.Remove(f);
            }
            OrdersByPlayer++;
            LastPlayerOrder = $"{orderType} to {string.Join(", ", applied.Select(f => f.RepresentativeClass.ToString()))}";
            Log.Info($"orders: the player ordered {LastPlayerOrder}");
            if (BattleSettings.BattleDeployment && (orderType == OrderType.Charge || orderType == OrderType.ChargeWithTarget)) Battle.FieldDeployment.Instance?.ChargeOrdered();
        }

        /// <summary>Metres a formation told to fall back goes (battle_orders). Native's order leaves it on a formation whose place is outside the boundaries (MovementOrder.TickOccasionally): if the
        /// engine answers "outside" where there are none, that is every man running from the field. Then a walk back is what the order means.</summary>
        private const float FallBackMetres = 25f;

        private void FallBackHere(MBReadOnlyList<Formation> applied)
        {
            foreach (Formation f in applied)
            {
                try
                {
                    Vec2 at = f.CachedAveragePosition;
                    if (Mission.IsPositionInsideBoundaries(at)) continue;
                    Vec2 back = -f.Direction;
                    WorldPosition from = f.CachedMedianPosition;
                    Vec3 end = Mission.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, at + back * FallBackMetres);
                    if (!end.IsValid) continue;
                    f.SetMovementOrder(MovementOrder.MovementOrderMove(new WorldPosition(Mission.Scene, end)));
                    Log.Info($"orders: formation {f.FormationIndex} falls back {FallBackMetres:F0} m as a walk (the world has no boundaries to fall back inside)");
                }
                catch (Exception e) { Log.Info($"orders: falling back: {e.GetType().Name}: {e.Message}"); }
            }
        }

        // ---- the hosts forming up (Gameplay/Battle/FieldDeployment)

        /// <summary>This formation still goes by our orders, not one the player gave it.</summary>
        public bool OnOurOrders(Formation f) => _auto.Contains(f);

        /// <summary>A formation of ours to its place on the line, in line, facing the enemy; still ours (the fight's start decides what it does next).</summary>
        public void Deploy(Formation f, WorldPosition at, Vec2 facing)
        {
            f.SetMovementOrder(MovementOrder.MovementOrderMove(at));
            f.SetArrangementOrder(ArrangementOrder.ArrangementOrderLine);
            f.SetFacingOrder(FacingOrder.FacingOrderLookAtDirection(facing));
            _auto.Add(f);
            _autoKind[f] = MovementOrder.MovementOrderEnum.Move;
        }

        /// <summary>The window ended with no fight: back on the march, as at a fight's end.</summary>
        public void DeploymentOver()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            foreach (Formation f in _auto.Union(_fightOrders).ToList())
            {
                if (f.CountOfUnits > 0) Give(f, MovementOrder.MovementOrderFollow(me), true);
            }
            _fightOrders.Clear();
        }

        private bool _keptLine;
        private float _lineCheckIn;

        /// <summary>The men a window left standing on the line (<see cref="Battle.FieldDeployment.KeepsLine"/>): each formation still on our orders charges when an enemy is on it. The player's own orders are his.</summary>
        private void WatchTheLine(Team team)
        {
            if ((_lineCheckIn -= 0.5f) > 0f) return;
            _lineCheckIn = 1f;
            List<Agent> foes = Mission.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightEnemies();
            if (foes == null || foes.Count == 0) return;
            int step = Math.Max(1, foes.Count / 300);
            bool any = false;
            foreach (Formation f in _auto.ToList())
            {
                if (f.CountOfUnits == 0 || f.Team != team || !_autoKind.TryGetValue(f, out MovementOrder.MovementOrderEnum kind) || kind != MovementOrder.MovementOrderEnum.Stop) continue;
                any = true;
                Vec2 at = f.CachedAveragePosition;
                float reach = LineBreaksAt + f.Width * 0.5f;
                for (int i = 0; i < foes.Count; i += step)
                {
                    if (!foes[i].IsActive() || (foes[i].Position.AsVec2 - at).LengthSquared > reach * reach) continue;
                    Give(f, MovementOrder.MovementOrderCharge, false);
                    LinesBroken++;
                    Log.Info($"orders: the enemy is on formation {f.FormationIndex}: it charges");
                    break;
                }
            }
            if (!any) _keptLine = false;
        }

        /// <summary>Metres from a standing formation's edge at which it stops waiting.</summary>
        private const float LineBreaksAt = 30f;

        /// <summary>Tests: formations that stopped waiting.</summary>
        public int LinesBroken { get; private set; }

        public override void OnRemoveBehavior()
        {
            if (_ordersFrom != null) _ordersFrom.OnOrderIssued -= OnPlayerOrder;
            _ordersFrom = null;
            base.OnRemoveBehavior();
        }

        private void AddOrderViews()
        {
            if (!(ScreenManager.TopScreen is MissionScreen screen) || screen.Mission != Mission) return;
            _viewsAdded = true;
            try
            {
                // Which enemy formation the player looks at: native's handler, which the order bar reads as it is added (its charge then takes
                // that formation for a target), and native's markers over it (battle_orders, battle_hud). They were never added, and
                // the enemy had no formations to look at (enemy_formations).
                if (BattleSettings.BattleOrders && Mission.GetMissionBehavior<MissionFormationTargetSelectionHandler>() == null) screen.AddMissionView(new MissionFormationTargetSelectionHandler());
                if (Mission.GetMissionBehavior<OrderTroopPlacer>() == null)
                {
                    // Added after the mission started, it misses AfterStart -- where it makes its order flag and arrows
                    // (without them the order bar's first tick threw): run it by hand.
                    var placer = new OrderTroopPlacer(null);
                    screen.AddMissionView(placer);
                    placer.AfterStart();
                }
                MissionView orderUi = ViewCreator.CreateMissionOrderUIHandler(Mission);
                screen.AddMissionView(orderUi);
                // Added to a screen already active, it misses OnMissionScreenActivate -- where the native handler
                // initialises its order data (selects the formations, marks itself initialised so the troop list follows
                // new agents) and subscribes to the gamepad's state. Without it a controller opened the order menu (L1)
                // but its face buttons selected nothing (playtest 2026-10-16): run it by hand.
                orderUi.OnMissionScreenActivate();
                if (BattleSettings.BattleHud) screen.AddMissionView(ViewCreator.CreateMissionFormationMarkerUIHandler(Mission));
                // The order menu's orders come from VisualOrderFactory's default provider, which offers them only when the
                // mission is not "friendly" (native battles clear the flag through their battle score view; the world
                // never did): the menu opened with no orders at all. Otherwise the flag only makes holding the leave
                // key end the mission, which the world refuses anyway.
                Mission.IsFriendlyMission = false;
                Log.Info("orders: the order bar is up in the world (the native battle order keys)");
            }
            catch (Exception e)
            {
                Log.Info($"orders: adding the order views failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        /// <summary>The formation a troop of the player's side falls into: the party screen's choice, else its own class.</summary>
        public static FormationClass ClassOf(CharacterObject troop)
        {
            if (troop != null && Campaign.Current?.PlayerFormationPreferences != null && Campaign.Current.PlayerFormationPreferences.TryGetValue(troop, out FormationClass chosen))
            {
                return chosen;
            }
            FormationClass fc = troop?.GetFormationClass() ?? FormationClass.Infantry;
            return fc >= FormationClass.NumberOfRegularFormations ? FormationClass.Infantry : fc;
        }

        /// <summary>The player team's formation for this troop (PartyPresence and OpenWorldBattles build the man into it).</summary>
        public static Formation FormationFor(CharacterObject troop)
        {
            Team team = Mission.Current?.PlayerTeam;
            if (team == null) return null;
            Formation f = team.GetFormation(ClassOf(troop));
            if (Mission.Current.MainAgent != null && f.PlayerOwner != Mission.Current.MainAgent) f.PlayerOwner = Mission.Current.MainAgent;
            return f;
        }

        /// <summary>Puts an agent already in the world into his formation (a man adopted into a fight, a scout back).</summary>
        public static void Assign(Agent a, CharacterObject troop)
        {
            Formation f = FormationFor(troop);
            // (Only men: a horse in a formation -- a riderless mount of the player's team -- made native's horse stats throw on
            // the formation's next order and the game died, combined run 2026-10-20 03:26.)
            if (f == null || a == null || !a.IsActive() || !a.IsHuman) return;
            if (a.Team != Mission.Current.PlayerTeam) return;
            if (SafeFade.DeadMount(a)) return;   // (fade_mount_after_rider: native's Formation setter reads a removed horse -- Native+0x6E6D4D)
            // A formation's man needs the human AI component (formation movement): native battles add it through
            // AgentHumanAILogic, which the open world does not run.
            if (a.IsHuman && a.IsAIControlled && a.HumanAIComponent == null) a.AddComponent(new HumanAIComponent(a));
            a.Formation = f;
        }

        /// <summary>Every half second: new formations get the march; a fight's start and end, a settlement visit's start and
        /// end, change the orders that are ours; an order the player gave makes the formation theirs.</summary>
        private void Watch(Team team, Agent me)
        {
            if (Sieges.SiegeModule.FightRunning) return;   // a siege fight in place: the siege team AI commands (Gameplay/Sieges)
            bool fighting = OpenWorldCampaignContext.InPlayerFight;
            bool visiting = TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.CurrentSettlement != null && !fighting;
            foreach (Formation f in team.FormationsIncludingEmpty)
            {
                if (f.CountOfUnits == 0) continue;
                if (f.PlayerOwner != me) f.PlayerOwner = me;
                if (!_autoKind.ContainsKey(f) && !_seen.Contains(f))
                {
                    // A formation new to us: the march, unless we are fighting (then it charges).
                    _seen.Add(f);
                    Give(f, fighting ? MovementOrder.MovementOrderCharge : visiting ? MovementOrder.MovementOrderStop : MovementOrder.MovementOrderFollow(me), !fighting);
                }
            }
            if (fighting != _fighting)
            {
                _fighting = fighting;

                // Orders given in the fight last as long as it does: at its end those formations fall in on the march too.
                var back = fighting ? _auto.ToList() : _auto.Union(_fightOrders).ToList();
                if (!fighting || !BattleSettings.BattleDeployment) _fightOrders.Clear();   // (the start of one keeps those a window just took)
                // A window formed them up (Gameplay/Battle/FieldDeployment): they stand on the line until the player says or the enemy is on them.
                _keptLine = fighting && Battle.FieldDeployment.KeepsLine;
                // battle_open_parts (diagnostic, G3 11-11): each formation's two native calls timed (the second fight's start in G3's diag
                // pair: PartyOrders 129-136 ms, 795 men from the march column to a charging line).
                List<string> timed = BattleSettings.BattleOpenParts ? new List<string>() : null;
                foreach (Formation f in back)
                {
                    if (f.CountOfUnits == 0) continue;
                    Give(f, fighting ? (_keptLine ? MovementOrder.MovementOrderStop : MovementOrder.MovementOrderCharge) : MovementOrder.MovementOrderFollow(me), !fighting, timed);
                }
                Log.Info($"orders: {(fighting ? "the fight starts -- formations on the march charge" : "the fight is over -- they follow you again")} " +
                         $"({_auto.Count} on our orders, {team.FormationsIncludingEmpty.Count(f => f.CountOfUnits > 0) - _auto.Count(f => f.CountOfUnits > 0)} on yours)" +
                         (timed != null && timed.Count > 0 ? "; timed: " + string.Join("; ", timed) : ""));
            }
            if (fighting && _keptLine) WatchTheLine(team);
            if (visiting != _visiting && !fighting)
            {
                _visiting = visiting;
                foreach (Formation f in _auto.ToList())
                {
                    if (f.CountOfUnits == 0) continue;
                    Give(f, visiting ? MovementOrder.MovementOrderStop : MovementOrder.MovementOrderFollow(me), !visiting);
                }
            }
        }

        private readonly HashSet<Formation> _seen = new HashSet<Formation>();
        /// <summary>Formations the player gave an order during the current fight.</summary>
        private readonly HashSet<Formation> _fightOrders = new HashSet<Formation>();

        private void Give(Formation f, MovementOrder order, bool column, List<string> timed = null)
        {
            long t0 = timed != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            if (timed != null) { Battle.ArrangeTiming.Take(); Battle.ArrangeTiming.On = true; }   // (battle_open_parts: inside native's two calls)
            string inMove = "";
            try
            {
                f.SetMovementOrder(order);
                if (timed != null) inMove = Battle.ArrangeTiming.Take();
                long t1 = timed != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
                if (column) f.SetArrangementOrder(ArrangementOrder.ArrangementOrderColumn);
                else if (order.OrderEnum == MovementOrder.MovementOrderEnum.Charge) f.SetArrangementOrder(ArrangementOrder.ArrangementOrderLine);
                if (timed != null)
                {
                    double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    timed.Add($"{f.FormationIndex} ({f.CountOfUnits} men): {order.OrderEnum} {(t1 - t0) * ms:F1} ms{inMove}, arrangement {(System.Diagnostics.Stopwatch.GetTimestamp() - t1) * ms:F1} ms{Battle.ArrangeTiming.Take()}");
                }
            }
            finally
            {
                if (timed != null) Battle.ArrangeTiming.On = false;
            }
            _auto.Add(f);
            _autoKind[f] = order.OrderEnum;
        }

        /// <summary>Whether the formation is following (our march, or the player's own "Follow me"): PartyPresence catches its
        /// stragglers up out of sight.</summary>
        public bool OnMarch(Formation f) => f != null && f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Follow;
    }
}
