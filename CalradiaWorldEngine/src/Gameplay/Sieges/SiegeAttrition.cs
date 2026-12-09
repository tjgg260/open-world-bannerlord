using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Siege camp life (WISHLIST_SOCIETY_WAR 8b and 8d; battle_settings siege_attrition): a siege that drags on tells on the men.
    /// Each campaign day, for every party in a siege (besiegers, and the garrison of the besieged place), from the sixth day:
    /// <list type="bullet">
    /// <item><b>Fever</b> -- a share of the healthy, growing each day to 3 % (half as much again when food runs short or in the
    /// heat of summer and the cold of winter; less with a surgeon: Medicine / 500), fall sick: they become wounded, which is how
    /// the campaign knows a man out of action (they heal as any wounded do). The garrison of a starving town sickens twice as
    /// fast.</item>
    /// <item><b>Desertion</b> -- a besieging host whose morale is under 25 after the eighth day loses one man in a hundred in the
    /// night, none of the heroes.</item>
    /// </list>
    /// Applies to the player's party and to every AI party alike; the player is told. The starving town's terms (8c) and the
    /// siege camp's works (8a) are not here.
    /// </summary>
    public class SiegeAttritionBehavior : CampaignBehaviorBase
    {
        public const int FromDay = AttritionRules.FromDay;
        public static int Fevers { get; private set; }
        public static int Deserters { get; private set; }
        public static string LastEvent { get; private set; } = "";

        public override void RegisterEvents() => CampaignEvents.DailyTickPartyEvent.AddNonSerializedListener(this, OnDaily);

        public override void SyncData(IDataStore dataStore) { }

        private static void OnDaily(MobileParty p)
        {
            if (!BattleSettings.SiegeAttrition || p == null || !p.IsActive || p.MemberRoster == null) return;
            try
            {
                SiegeEvent se = p.BesiegerCamp != null ? p.SiegeEvent : p.IsGarrison ? p.CurrentSettlement?.SiegeEvent : null;
                if (se == null) return;
                double days = (CampaignTime.Now - se.SiegeStartTime).ToDays;
                if (days < FromDay) return;
                bool besieger = p.BesiegerCamp != null;
                int healthy = p.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).Sum(e => e.Number - e.WoundedNumber);
                if (healthy < 10) return;
                // the rules: AttritionRules.cs (offline tests)
                bool short_ = besieger ? p.GetNumDaysForFoodToLast() < 3 : (p.CurrentSettlement?.Town?.FoodStocks ?? 1f) <= 0f;
                CampaignTime.Seasons s = CampaignTime.Now.GetSeasonOfYear;
                Hero surgeon = p.EffectiveSurgeon;
                float risk = AttritionRules.Risk(days, besieger, short_, s == CampaignTime.Seasons.Summer || s == CampaignTime.Seasons.Winter,
                    surgeon != null ? surgeon.GetSkillValue(DefaultSkills.Medicine) : -1);
                int sick = AttritionRules.Sick(healthy, risk, MBRandom.RandomFloat);
                if (sick > 0)
                {
                    int done = Sicken(p, sick);
                    if (done > 0)
                    {
                        Fevers += done;
                        LastEvent = $"{p.Name}: {done} sick (siege day {days:F0})";
                        if (p == MobileParty.MainParty)
                            InformationManager.DisplayMessage(new InformationMessage($"Fever spreads in the siege camp: {done} of your men fall sick.", new Color(0.9f, 0.75f, 0.4f)));
                    }
                }
                int gone = AttritionRules.Deserters(besieger, days, p.Morale, healthy);
                if (gone > 0)
                {
                    int left = Desert(p, gone);
                    if (left > 0)
                    {
                        Deserters += left;
                        LastEvent = $"{p.Name}: {left} slipped away in the night (siege day {days:F0}, morale {p.Morale:F0})";
                        if (p == MobileParty.MainParty)
                            InformationManager.DisplayMessage(new InformationMessage($"{left} of your men slip away from the siege camp in the night.", new Color(0.9f, 0.5f, 0.4f)));
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"sieges: attrition for {p.Name}: {e.GetType().Name}: {e.Message}");
            }
        }

        private static int Sicken(MobileParty p, int n)
        {
            int done = 0;
            for (int i = 0; i < n; i++)
            {
                List<TroopRosterElement> can = p.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number - e.WoundedNumber > 0).ToList();
                if (can.Count == 0) break;
                int total = can.Sum(e => e.Number - e.WoundedNumber), pick = MBRandom.RandomInt(total);
                foreach (TroopRosterElement e in can)
                {
                    pick -= e.Number - e.WoundedNumber;
                    if (pick >= 0) continue;
                    p.MemberRoster.AddToCounts(e.Character, 0, false, 1);
                    done++;
                    break;
                }
            }
            return done;
        }

        private static int Desert(MobileParty p, int n)
        {
            int done = 0;
            for (int i = 0; i < n; i++)
            {
                List<TroopRosterElement> can = p.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > 0).ToList();
                if (can.Count == 0) break;
                TroopRosterElement e = can[MBRandom.RandomInt(can.Count)];
                p.MemberRoster.AddToCounts(e.Character, -1, false, e.WoundedNumber > 0 ? -1 : 0);
                done++;
            }
            return done;
        }
    }
}
