using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Sallying out, and relief attacks on a siege camp, fought in place (siege_sally_in_place; VISION "Sieges at the real
    /// walls ... sallies"). Native opens its siege mission for both (CampaignMission.OpenSiegeMissionWithDeployment with
    /// isSallyOut / isReliefForceAttack: the scene's sally_out_set or relief_force_attack_set spawn paths, the sally-out
    /// team AIs, SandBoxSallyOutMissionController), which <see cref="CampaignAssault"/> does not take: a second mission over
    /// the world, behind a loading screen. Native's end of those missions is an ordinary battle's
    /// (CampaignSiegeStateHandler only moves the siege on after an assault), so here the player's MapEvent is fought by
    /// OpenWorldBattles as any player battle, placed as native places it: from inside the walls (the player in the
    /// besieged settlement: a sally-out, or a relief army's attack the garrison joins) the fight stands outside the gate,
    /// the player's men coming out behind them and the besiegers ahead in the field
    /// (<see cref="OpenWorldBattles.QuestPlacement.SallyOut"/>); from outside (the player rides with the relief army) where
    /// the player meets the camp, as a field battle. The result goes back as the player's battles' does: the MapEvent's
    /// winner, loot and prisoners through the encounter menu.
    /// </summary>
    internal static class SallyInPlace
    {
        public static int Taken { get; private set; }

        /// <summary>From the siege-mission prefix. True: fought here (the world is the mission); false: native's mission runs.</summary>
        public static bool TryTake(bool isSallyOut, bool isReliefForceAttack)
        {
            if (!BattleSettings.SiegeSallyInPlace || (!isSallyOut && !isReliefForceAttack)) return false;
            MapEvent ev = MobileParty.MainParty?.MapEvent;
            OpenWorldBattles battles = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
            string kind = isSallyOut ? "sally-out" : "relief attack";
            // A blockade battle or a sally-out by sea is NavalFight's (Gameplay/Naval: the Ships lane).
            if (ev != null && (ev.IsNavalMapEvent || ev.IsBlockade || ev.IsBlockadeSallyOut)) return false;
            if (ev == null || ev.IsFinalized || battles == null || battles.InPlayerFight)
            {
                Log.Info($"siege: the {kind} not fought in place (event {(ev == null ? "none" : ev.IsFinalized ? "finalized" : ev.EventType.ToString())}, battle on {battles?.InPlayerFight})");
                return false;
            }
            Settlement s = ev.MapEventSettlement;
            bool fromInside = s != null && (Settlement.CurrentSettlement == s || MobileParty.MainParty.CurrentSettlement == s || isSallyOut);
            try
            {
                if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();   // fought outside, not up in a pocket
                var q = new OpenWorldBattles.QuestFight
                {
                    Placement = fromInside ? OpenWorldBattles.QuestPlacement.SallyOut : OpenWorldBattles.QuestPlacement.Field,
                    ReturnMenu = null,   // the usual encounter menu, as after native's mission
                };
                if (!battles.TakeFight(q))
                {
                    Log.Info($"siege: the {kind} at {s?.StringId ?? "?"} not fought in place (the world could not take the fight)");
                    return false;
                }
                Taken++;
                Log.Info($"siege: the {kind} at {s?.StringId ?? "?"} fought in place ({q.Placement}, the player {(fromInside ? "from inside the walls" : "with the relief")}, " +
                         $"{ev.AttackerSide.TroopCount} against {ev.DefenderSide.TroopCount})");
                return true;
            }
            catch (Exception e)
            {
                Log.Info($"siege: the {kind} in place failed, native's mission runs: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return false;
            }
        }
    }
}
