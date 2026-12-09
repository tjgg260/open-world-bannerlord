using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem.MapEvents;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The hand-off for sea battles (VC1, tools/design/VANILLA_COMPLETENESS.md), called by OpenWorldBattles for the
    /// player's encounter. No War Sails type appears here, so a vanilla run never loads NavalDLC.dll through it.
    /// - Not a sea battle (the MapEvent is on land), or naval battles are off (battle_settings "naval_battles" 0, the
    ///   default until the play:navalbattle smoke test passes): false, and OpenWorldBattles fights it as before.
    /// - On: true while <see cref="NavalFight"/> fights it, or has fought it and the encounter menu applies the result.
    ///   A new one is attacked the native way (the encounter menu's "attack": MenuHelper.EncounterAttackConsequence),
    ///   whose CampaignMission.OpenNavalBattleMission is caught (NavalBattlePatches) and becomes NavalFight.Begin, ship
    ///   to ship in the running world instead of a new NavalMissionState. False if that could not start (OpenWorldBattles
    ///   then fights it on foot, as before).
    /// </summary>
    public static class NavalFightGate
    {
        public static bool Takes(MapEvent ev)
        {
            if (ev == null || !ev.IsNavalMapEvent) return false;
            if (!BattleSettings.NavalBattles || !NavalWorld.Enabled) return false;
            return TakesAtSea(ev);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TakesAtSea(MapEvent ev)
        {
            NavalFight fight = NavalFight.Instance;
            if (fight == null) return false;
            return fight.Owns(ev) || fight.Engage(ev);
        }
    }
}
