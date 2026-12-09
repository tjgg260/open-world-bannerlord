using System;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// Who stands where in your places: a postfix on the native hero location model (DefaultHeroAgentLocationModel.
    /// GetLocationForHero, read by HeroAgentSpawnCampaignBehavior when the visit fills its locations):
    /// - in a fief of your clan (court=1): your spouse takes the throne seat (sp_throne) when there; the realm's ruler
    ///   visiting stays in the hall but off the throne; your partyless clan members are in the hall; on court day (the
    ///   first day of the week, by day) the town's notables with a request for you wait in the hall: petitioners;
    /// - in a town where you own a house (not your fief): your spouse and partyless clan members stay in your house
    ///   (native puts them in the tavern);
    /// - your children of 6 and up, likewise, only with property_children=1.
    /// Governors, prisoners and party leaders keep native's places (the campaign needs them there).
    /// </summary>
    public static class Court
    {
        public static int Moved { get; private set; }
        public static string LastMove { get; private set; }

        public static void Apply(Harmony h)
        {
            try
            {
                var target = AccessTools.Method(typeof(DefaultHeroAgentLocationModel), nameof(DefaultHeroAgentLocationModel.GetLocationForHero));
                h.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(Court), nameof(Postfix))));
                GameplayHost.Patched.Add("DefaultHeroAgentLocationModel.GetLocationForHero (postfix, your court)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"DefaultHeroAgentLocationModel.GetLocationForHero: {e.Message}");
                Log.Info($"properties: FAILED to patch the hero location model: {e.GetType().Name}: {e.Message}");
            }
        }

        public static bool CourtDay => CampaignTime.Now.GetDayOfWeek == 0 && CampaignTime.Now.IsDayTime;

        private static void Postfix(Hero hero, Settlement settlement, ref HeroAgentLocationModel.HeroLocationDetail heroLocationDetail, ref Location __result)
        {
            try
            {
                if (!BattleSettings.Properties || hero == null || settlement?.LocationComplex == null || hero == Hero.MainHero || hero.IsDead) return;
                (Location l, HeroAgentLocationModel.HeroLocationDetail d)? to = Place(hero, settlement, heroLocationDetail, __result);
                if (to == null) return;
                if (to.Value.l != __result || to.Value.d != heroLocationDetail)
                {
                    Moved++;
                    LastMove = $"{hero.Name}: {__result?.StringId ?? "nowhere"} -> {to.Value.l?.StringId} ({to.Value.d})";
                }
                __result = to.Value.l;
                heroLocationDetail = to.Value.d;
            }
            catch (Exception)
            {
                // native's answer stands
            }
        }

        /// <summary>Where a hero stands in a settlement of yours (null: native's answer). Tests call it.</summary>
        public static (Location, HeroAgentLocationModel.HeroLocationDetail)? Place(Hero hero, Settlement s, HeroAgentLocationModel.HeroLocationDetail detail, Location native)
        {
            bool fief = BattleSettings.Court && s.IsFortification && s.OwnerClan == Clan.PlayerClan;
            string house = PropertiesBehavior.Instance?.HouseOf(s);
            if (!fief && house == null) return null;
            Location hall = s.LocationComplex.GetLocationWithId("lordshall");
            bool here = hero.CurrentSettlement == s && hero.PartyBelongedTo == null && !hero.IsPrisoner;
            if (hero.Clan == Clan.PlayerClan && here && hero.GovernorOf == null)
            {
                bool child = hero.IsChild;
                if (child && (!BattleSettings.PropertyChildren || hero.Age < 6f)) return null;
                if (fief && hall != null)
                {
                    return (hall, hero == Hero.MainHero.Spouse && !child ? HeroAgentLocationModel.HeroLocationDetail.SettlementKingQueen
                        : HeroAgentLocationModel.HeroLocationDetail.PlayerClanMember);
                }
                Location home = house != null ? s.LocationComplex.GetLocationWithId(house) : null;
                if (home != null && (!hero.IsWanderer || hero == Hero.MainHero.Spouse)) return (home, HeroAgentLocationModel.HeroLocationDetail.PlayerClanMember);
                return null;
            }
            if (!fief) return null;
            // Another realm's ruler (or his spouse) in your hall: there, but not on your throne.
            if (detail == HeroAgentLocationModel.HeroLocationDetail.SettlementKingQueen && hero.Clan != Clan.PlayerClan)
                return (native, HeroAgentLocationModel.HeroLocationDetail.NobleBelongingToNoParty);
            // Court day: the town's notables with a request wait in your hall.
            if (hall != null && s.IsTown && hero.IsNotable && hero.CurrentSettlement == s && hero.Issue != null && CourtDay)
                return (hall, HeroAgentLocationModel.HeroLocationDetail.Notable);
            return null;
        }
    }
}
