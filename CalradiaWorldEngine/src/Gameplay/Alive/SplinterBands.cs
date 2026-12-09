using System;
using System.Linq;
using Helpers;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Small deserter bands off a marching army (ALIVE_WORLD.md 1.4, alive_roadside_bands): native's
    /// DesertersCampaignBehavior makes 15-40 man parties of the routed after a battle; here an army whose morale has
    /// fallen below 25 loses 4-12 men a day, now and then, from one of its parties. They become a party of the same clan
    /// (deserters) by native's own calls (BanditPartyComponent.CreateLooterParty, set up as the native behaviour sets up
    /// its parties), so PartyPresence shows them on the roads, they are hostile to the player and a fight is a native
    /// encounter, and native's merging gathers them into larger parties. Capped by the bandit density model.
    /// </summary>
    internal static class SplinterBands
    {
        public const float MoraleBelow = 25f, DailyChance = 0.12f;
        public static int Made { get; private set; }

        public static void Daily()
        {
            Clan deserters = Clan.FindFirst(c => c.StringId == "deserters");
            if (deserters == null) return;
            int cap = Campaign.Current.Models.BanditDensityModel.GetMaxSupportedNumberOfLootersForClan(deserters);
            foreach (Army army in Kingdom.All.SelectMany(k => k.Armies).ToList())
            {
                if (deserters.WarPartyComponents.Count >= cap) return;
                if (army.LeaderParty == null || army.Morale >= MoraleBelow || army.LeaderParty.CurrentSettlement != null) continue;
                if (MBRandom.RandomFloat >= DailyChance) continue;
                MobileParty from = army.Parties.Where(p => p != army.LeaderParty && p.MemberRoster.TotalRegulars >= 40).OrderByDescending(p => p.MemberRoster.TotalRegulars).FirstOrDefault();
                if (from == null) continue;
                try { Split(deserters, army, from); }
                catch (Exception e) { Log.Info($"deserters: a band could not be made: {e.GetType().Name}: {e.Message}"); }
            }
        }

        /// <summary>A deserter party of the given troop made at the player's feet and the in-place battle started against
        /// it (a roadside scene's "draw steel"): the native encounter, as an ambush springs it.</summary>
        public static bool FightAtPlayer(CharacterObject troop, int n)
        {
            Clan deserters = Clan.FindFirst(c => c.StringId == "deserters");
            Settlement village = Settlement.All.Where(s => s.IsVillage).OrderBy(s => s.Position.DistanceSquared(MobileParty.MainParty.Position)).FirstOrDefault();
            if (deserters == null || troop == null || village == null) return false;
            MobileParty band = BanditPartyComponent.CreateLooterParty(deserters.StringId + "_1", deserters, village, false, null, MobileParty.MainParty.Position);
            band.MemberRoster.AddToCounts(troop, Math.Max(3, n));
            band.Party.SetVisualAsDirty();
            band.ActualClan = deserters;
            band.Aggressiveness = 1f;
            band.InitializePartyTrade(10 * band.MemberRoster.TotalManCount);
            PartyBaseHelper.SortRoster(band);
            bool was = OpenWorldConversations.ForceSkipHostileMeetings;
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, band.Party);
                if (PlayerEncounter.Current != null && MobileParty.MainParty.MapEvent == null) PlayerEncounter.StartBattle();
            }
            catch (Exception e)
            {
                Log.Info($"deserters: the fight could not start: {e.GetType().Name}: {e.Message}");
                return false;
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = was;
            }
            Log.Info($"deserters: {band.MemberRoster.TotalManCount} deserters at the player's feet, the battle {(MobileParty.MainParty.MapEvent != null ? "begun" : "not begun")}");
            return MobileParty.MainParty.MapEvent != null;
        }

        private static void Split(Clan deserters, Army army, MobileParty from)
        {
            int n = 4 + MBRandom.RandomInt(9);
            TroopRoster men = from.MemberRoster.RemoveNumberOfNonHeroTroopsRandomly(n);
            if (men.TotalManCount < 4) { from.MemberRoster.Add(men); return; }
            Settlement village = Settlement.All.Where(s => s.IsVillage).OrderBy(s => s.Position.DistanceSquared(army.LeaderParty.Position)).FirstOrDefault();
            if (village == null) { from.MemberRoster.Add(men); return; }
            CampaignVec2 at = NavigationHelper.FindPointAroundPosition(village.GatePosition, MobileParty.NavigationType.Default, 6f);
            MobileParty band = BanditPartyComponent.CreateLooterParty(deserters.StringId + "_1", deserters, village, false, null, at);
            band.MemberRoster.Add(men);
            band.Party.SetVisualAsDirty();
            band.ActualClan = deserters;
            band.Aggressiveness = 1f - 0.2f * MBRandom.RandomFloat;
            band.InitializePartyTrade((int)(10f * band.MemberRoster.TotalManCount * (0.5f + MBRandom.RandomFloat)));
            band.SetMovePatrolAroundPoint(band.Position, MobileParty.NavigationType.Default);
            PartyBaseHelper.SortRoster(band);
            Made++;
            Log.Info($"deserters: {men.TotalManCount} men left {army.LeaderParty.Name}'s army (morale {army.Morale:F0}) and became a band near {village.Name}");
        }
    }
}
