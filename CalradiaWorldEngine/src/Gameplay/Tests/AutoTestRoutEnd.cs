using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Looting;
using CalradiaWorldEngine.Gameplay.Pacing;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>Set by play:routend for the length of MoraleEnemySide: read once its won fight is over, before the aftermath.</summary>
        private Action _afterEnemyFight;

        /// <summary>"play:routend" / "routend_off" (battle_rout_ends_encounter on / held off; the 0.1.1 pair for HOTFIX_0_1_1 row 4, G3's
        /// fallback when no band comes to an ambush site): play:fieldmorale's first half (battle_morale on, as shipped) -- a band of
        /// 120 broken by falls near its men until its army breaks and runs; the player's side wins the field. Read the moment the
        /// fight is over, before the aftermath is played: the encounter's state and menu. Fixed, the enemy's retreat ends it (the loot
        /// step, or nothing left open); 0.1 keeps it in Wait with the "encounter" menu up. The fight's falls are forced as fieldmorale
        /// forces them (it is a test of the end, not of the fight).</summary>
        private IEnumerable<float> RoutEnd()
        {
            Pin("battle_rout_ends_encounter", TurnOn("battle_rout_ends_encounter"));
            Pin("battle_morale", "1");
            Pin("party_witnesses", "0");
            string state = null, menu = null, outcome = null;
            int fled = -1;
            _afterEnemyFight = () =>
            {
                state = PlayerEncounter.Current == null ? "closed" : PlayerEncounter.Current.EncounterState.ToString();
                menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none";
                outcome = _world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome;
                fled = OpenWorldBattles.LastFightFled;
            };
            CalradiaWorldEngine.Gameplay.Party.PartyPresence.TestIgnoreView = true;
            try
            {
                foreach (float w in Guarded("the enemy's army", 300f, MoraleEnemySide())) yield return w;
            }
            finally
            {
                CalradiaWorldEngine.Gameplay.Party.PartyPresence.TestIgnoreView = false;
                _afterEnemyFight = null;
                FieldPlayerBack();
            }
            Record($"  the won fight's end, before the aftermath: encounter {state ?? "not read"}, menu {menu ?? "not read"}, {fled} of theirs ran; {outcome}");
            Check(fled > 0, $"men of theirs ran from the won fight ({fled})");
            Check(state != null && !(state == "Wait" && menu == "encounter"), $"the won fight ends the encounter (not left in Wait with the encounter menu up): encounter {state}, menu {menu}");
        }
    }
}
