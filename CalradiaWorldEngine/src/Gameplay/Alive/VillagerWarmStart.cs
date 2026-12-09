using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// R-159 B1 (villager_warmstart; tools/design/ROAD_TRAFFIC.md): a new game opens with villagers on the roads. Native's
    /// VillagerCampaignBehavior makes a village's villager party only when its storehouse is full (ThinkAboutSendingItemToTown, an hourly
    /// 15 % roll), so a new game's roads have none for days: run 20261201_163329, 0 village parties moving in the valley at the start,
    /// 18 three days later. On a new game this runs native's own two steps once for each village of the world (within the road
    /// network's bounds): CreateVillagerParty, then LoadAndSendVillagerParty (the party takes its share of the village's goods to the
    /// trade-bound town and native's send time is set, as when the storehouse fills). Half the parties leave their village at a stable
    /// hour within the first six; the other half are placed part-way along the road to their town, out of the player's sight
    /// (<see cref="VillagerWarmRules"/>). Native's economy, rolls and cooldowns carry on from there. A loaded game is left alone. If
    /// either native method is missing, nothing is done and it is logged.
    /// </summary>
    public sealed class VillagerWarmStart : CampaignBehaviorBase
    {
        public static int Sent { get; private set; }
        public static int OnTheRoad { get; private set; }
        public static int Planned { get; private set; }
        public static string Last { get; private set; } = "";

        private static Action<VillagerCampaignBehavior, Village> _create;
        private static Action<VillagerCampaignBehavior, Village, MobileParty> _send;
        private static bool _resolved;

        private bool _newGame;
        private double _began = -1;
        private List<Village> _due;

        public override void RegisterEvents()
        {
            CampaignEvents.OnNewGameCreatedEvent.AddNonSerializedListener(this, _ => _newGame = true);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHour);
        }

        public override void SyncData(IDataStore dataStore) { }   // (a new game's first hours only: nothing to keep)

        /// <summary>A new game's first 12 hours, either way the switch is: the villager parties on the move in this world, once an hour in
        /// the log (the on/off pair's measure).</summary>
        private double _censusFrom = -1;
        public static int MovingLast { get; private set; } = -1;

        private void Census()
        {
            if (_censusFrom < 0) _censusFrom = CampaignTime.Now.ToHours;
            double h = CampaignTime.Now.ToHours - _censusFrom;
            if (h > 12.5) { _censusFrom = double.MaxValue; return; }
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net == null) return;
            int moving = 0, home = 0;
            foreach (MobileParty p in MobileParty.AllVillagerParties)
            {
                if (!p.IsActive || !net.InBounds(LivingWorld.MapToScene(p.Position.ToVec2()))) continue;
                if (p.CurrentSettlement == null) moving++; else home++;
            }
            MovingLast = moving;
            Log.Info($"villager warm start: hour {h:F0} of the new game -- {moving} villager parties on the move in this world, {home} in a settlement (villager_warmstart {(BattleSettings.VillagerWarmstart ? 1 : 0)})");
        }

        private void OnHour()
        {
            if (_censusFrom != double.MaxValue && (_newGame || _censusFrom >= 0))
            {
                try { Census(); } catch (Exception e) { _censusFrom = double.MaxValue; Log.Info($"villager warm start: census {e.GetType().Name}: {e.Message}"); }
            }
            if (!_newGame || !BattleSettings.VillagerWarmstart) return;
            try
            {
                if (_due == null && !Plan()) { _newGame = false; return; }
                double since = CampaignTime.Now.ToHours - _began;
                for (int i = _due.Count - 1; i >= 0; i--)
                {
                    Village v = _due[i];
                    if (!VillagerWarmRules.Due(v.Settlement.StringId, since)) continue;
                    _due.RemoveAt(i);
                    Send(v);
                }
                if (_due.Count == 0)
                {
                    _newGame = false;
                    Last = $"{Sent} of {Planned} villages sent their villagers, {OnTheRoad} of them already on the road";
                    Log.Info("villager warm start: " + Last);
                }
            }
            catch (Exception e)
            {
                _newGame = false;
                Log.Info($"villager warm start: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The villages of the world that have no villager party yet and could make one.</summary>
        private bool Plan()
        {
            if (!Resolve()) return false;
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net == null) { Log.Info("villager warm start: no road network for this world: not run"); return false; }
            _began = CampaignTime.Now.ToHours;
            _due = new List<Village>();
            int min = Campaign.Current.Models.PartySizeLimitModel.MinimumNumberOfVillagersAtVillagerParty;
            foreach (Settlement s in Settlement.All)
            {
                Village v = s.Village;
                if (v == null || !s.IsVillage || v.VillageState != Village.VillageStates.Normal || v.VillagerPartyComponent != null) continue;
                if (v.TradeBound == null || v.TradeBound.IsUnderSiege || v.Hearth <= min || s.Party.MapEvent != null) continue;
                if (!net.InBounds(LivingWorld.MapToScene(s.GatePosition.ToVec2()))) continue;
                _due.Add(v);
            }
            Planned = _due.Count;
            Log.Info($"villager warm start: {Planned} villages of this world have no villager party yet; sending them over the first {VillagerWarmRules.Hours:F0} hours (villager_warmstart)");
            return true;
        }

        private static bool Resolve()
        {
            if (_resolved) return _create != null && _send != null;
            _resolved = true;
            try
            {
                var create = AccessTools.Method(typeof(VillagerCampaignBehavior), "CreateVillagerParty", new[] { typeof(Village) });
                var send = AccessTools.Method(typeof(VillagerCampaignBehavior), "LoadAndSendVillagerParty", new[] { typeof(Village), typeof(MobileParty) });
                if (create != null) _create = AccessTools.MethodDelegate<Action<VillagerCampaignBehavior, Village>>(create);
                if (send != null) _send = AccessTools.MethodDelegate<Action<VillagerCampaignBehavior, Village, MobileParty>>(send);
            }
            catch (Exception e) { Log.Info($"villager warm start: {e.GetType().Name}: {e.Message}"); }
            if (_create == null || _send == null) Log.Info("villager warm start: VillagerCampaignBehavior.CreateVillagerParty / LoadAndSendVillagerParty not found: not run");
            return _create != null && _send != null;
        }

        private void Send(Village v)
        {
            Settlement home = v.Settlement, town = v.TradeBound;
            if (v.VillagerPartyComponent != null || v.VillageState != Village.VillageStates.Normal || town == null || town.IsUnderSiege || home.Party.MapEvent != null) return;
            VillagerCampaignBehavior native = Campaign.Current.GetCampaignBehavior<VillagerCampaignBehavior>();
            if (native == null) return;
            _create(native, v);
            MobileParty p = v.VillagerPartyComponent?.MobileParty;
            if (p == null) return;
            _send(native, v, p);
            Sent++;
            if (!VillagerWarmRules.StartsOnTheRoad(home.StringId)) return;
            // Part-way along the road to its town, where the player can't see it appear.
            Vec2 from = LivingWorld.MapToScene(home.GatePosition.ToVec2()), to = LivingWorld.MapToScene(town.GatePosition.ToVec2());
            Vec2 me = LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            for (int k = 0; k < VillagerWarmRules.Tries; k++)
            {
                if (!Roads.RoadRouting.PointAlongRoad(from, to, VillagerWarmRules.Fraction(home.StringId, k), out Vec2 at)) return;
                if (!VillagerWarmRules.OutOfSight((at - me).Length)) continue;
                var cv = new CampaignVec2(LivingWorld.SceneToMap(at), true);
                if (!cv.IsValid()) continue;
                if (p.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(p);
                p.Position = cv;
                p.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
                OnTheRoad++;
                return;
            }
        }
    }
}
