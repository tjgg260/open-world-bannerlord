using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Villagers go to market on market morning (WISHLIST_WORLD 5c; battle_settings market_steer). Market day is a town's weekday
    /// (Festivals.IsMarketDay). In the evening before (19 h), the villager party of each village that trades with the town
    /// (Village.TradeBound), idle in its village, is sent to the town (MobileParty.SetMoveGoToSettlement), so it is walking in
    /// at dawn when the square is busiest; native's own villager AI (it leaves a party heading for a town in peace alone)
    /// takes it home after. Parties already on a map event, in an army or
    /// away from their village are left alone. Campaign side only: what the player sees is PartyPresence's own walkers.
    /// </summary>
    public class MarketSteer : CampaignBehaviorBase
    {
        public static int Sent { get; private set; }
        public static string Last { get; private set; } = "";
        private int _day = -1;

        public override void RegisterEvents() => CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHour);

        public override void SyncData(IDataStore dataStore) { }

        private void OnHour()
        {
            if (!BattleSettings.MarketSteer || !BattleSettings.MarketDays) return;
            if ((int)CampaignTime.Now.CurrentHourInDay != 19) return;
            int day = (int)CampaignTime.Now.ToDays;
            if (day == _day) return;
            _day = day;
            int tomorrow = (CampaignTime.Now.GetDayOfWeek + 1) % 7;
            foreach (Settlement town in Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && Festivals.Festivals.IsMarketDayOn(s, tomorrow)))
            {
                int here = 0;
                // The villages that trade with this town (native's Village.TradeBound; its villager party goes there to sell).
                foreach (Settlement home in Settlement.All.Where(x => x.IsVillage && x.Village.TradeBound == town))
                {
                    if (home.IsRaided || home.IsUnderRaid) continue;
                    foreach (MobileParty p in MobileParty.AllVillagerParties.Where(x => x.IsActive && x.HomeSettlement == home && x.CurrentSettlement == home && x.MapEvent == null && x.Army == null).Take(2).ToList())
                    {
                        try { p.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false); here++; Sent++; }
                        catch (Exception e) { Log.Info($"alive: a villager party for {town.Name}'s market: {e.GetType().Name}: {e.Message}"); }
                    }
                }
                if (here > 0)
                {
                    Last = $"{here} villager parties set out for {town.Name}'s market";
                    Log.Info("alive: " + Last);
                }
            }
        }
    }
}
