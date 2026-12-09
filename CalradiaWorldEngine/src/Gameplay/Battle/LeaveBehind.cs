using System;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// "Try to get away" (native's encounter option leave_soldiers_behind; vanilla completeness), physically: the player
    /// rides clear of every enemy while their men still fight (OpenWorldBattles: <see cref="Seconds"/> beyond the escape
    /// distance with their men in contact). Native's own acceptance then runs -- TroopSacrificeModel's count of men lost
    /// (the weakest), 15 % of the baggage, OnPlayerDesertedBattle -- and its debrief menu ("You disperse into the shrubs
    /// and bushes...") is shown over the world; its Continue ends the encounter natively (the player's side protected for a
    /// while). The men still in contact are the ones left behind (faded); the rest walk on with the player's column.
    /// Native's own rule stands: with eight healthy men or fewer there is nobody to cover the flight, and the fight goes on.
    /// </summary>
    internal static class LeaveBehind
    {
        public const float Seconds = 12f;
        public static int GotAway { get; private set; }
        public static string Last { get; private set; } = "";

        /// <summary>Native's debrief is up: the encounter is native's to end (OpenWorldBattles starts no fight).</summary>
        public static bool Debriefing => Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId == "try_to_get_away_debrief";

        private static readonly MethodInfo Accept = typeof(EncounterGameMenuBehavior).GetMethod(
            "game_menu_encounter_leave_your_soldiers_behind_accept_on_consequence", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Native's acceptance, if native allows it now; why not otherwise.</summary>
        public static bool Try(MapEvent ev, out string why)
        {
            why = null;
            try
            {
                if (PlayerEncounter.Current == null || PlayerEncounter.Battle != ev || ev == null || ev.IsFinalized || ev.HasWinner) { why = "no open encounter for this battle"; return false; }
                // (Native offers it to the side that was attacked, led by the player: leave_soldiers_behind's condition.)
                if (PartyBase.MainParty.Side != BattleSideEnum.Defender || ev.DefenderSide.LeaderParty != PartyBase.MainParty) { why = "only the attacked side's leader can get away"; return false; }
                if (!Campaign.Current.Models.TroopSacrificeModel.CanPlayerGetAwayFromEncounter(out TextObject no)) { why = no?.ToString() ?? "native refuses"; return false; }
                var behavior = Campaign.Current.GetCampaignBehavior<EncounterGameMenuBehavior>();
                if (behavior == null || Accept == null) { why = "native's try-to-get-away not found"; return false; }
                int lost = Campaign.Current.Models.TroopSacrificeModel.GetNumberOfTroopsSacrificedForTryingToGetAway(PlayerEncounter.Current.PlayerSide, ev);
                int before = MobileParty.MainParty.MemberRoster.TotalManCount;
                Accept.Invoke(behavior, new object[] { null });
                GotAway++;
                Last = $"got away: {lost} men to cover the flight ({before} -> {MobileParty.MainParty.MemberRoster.TotalManCount}), menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}";
                Log.Info($"battles: {Last}");
                return true;
            }
            catch (Exception e)
            {
                why = $"{e.GetType().Name}: {e.InnerException?.Message ?? e.Message}";
                Log.Info($"battles: getting away failed: {why}");
                return false;
            }
        }
    }
}
