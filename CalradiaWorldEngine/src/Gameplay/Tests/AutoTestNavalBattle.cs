using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"livingnew &lt;port town&gt; 1 play:navalbattle" (a War Sails world, cwe_naval_*): the VC1 sea battle
        /// with naval_battles on for the run (Gameplay/Naval/NavalBattleTest), then the encounter driven as after a
        /// native naval mission -- the encounter menu, loot and prisoner screens, the ship loot screen.</summary>
        private IEnumerable<float> NavalBattle()
        {
            if (!Naval.NavalWorld.Enabled) { Fail("naval play is off (needs War Sails and a cwe_naval world)"); yield break; }
            BattleSettings.Override("naval_battles", "1");
            foreach (float w in Naval.NavalBattleTest.Fight(_world, Check, Record, SaveLoadShot)) yield return w;
            var seen = new List<string>();
            for (int round = 0; round < 6; round++)
            {
                if (Game.Current.GameStateManager.ActiveState is PortState port)
                {
                    // The ship loot screen (PlayerEncounter.DoLootShips -> PortStateHelper.OpenAsLoot): closed as "done".
                    seen.Add("ship loot screen");
                    Game.Current.GameStateManager.PopState();   // (PortState.OnFinalize runs its end action)
                    yield return 2f;
                    continue;
                }
                foreach (float w in DriveEncounter(() => Game.Current.GameStateManager.ActiveState is PortState ||
                                                         PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen))
                    yield return w;
                if (!(Game.Current.GameStateManager.ActiveState is PortState)) break;
            }
            foreach (string s in seen) Record("  " + s);
            Naval.NavalBattleTest.After(_world, Check, Record, seen);
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(),
                  $"back in the world (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            BattleSettings.Override("naval_battles", "0");
        }
    }
}
