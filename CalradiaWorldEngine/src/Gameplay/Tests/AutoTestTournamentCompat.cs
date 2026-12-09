using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Compat.Tournaments;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:tournamentcompat (compat_tournaments pinned on for the word; not in "all"; launch with -ExtraModules naming Tournaments
        /// XPanded, Arena Overhaul Redux and More Arena Events). The arena word (play:tournament: a tournament the native way in, one match
        /// fought, Leave, then a practice fight and the master's payout) is run as it is; nothing of the mods is driven. Then: with TXP
        /// loaded its observer was attached to the pocket tournament; with Arena Overhaul or More Arena Events loaded the practice's numbers came
        /// from the mod, not native's; at least one of the three is loaded. play:tournamentcompat_off holds the switch off: must fail.
        /// Not covered here (next run): the heralds' cry in a second town, More Arena Events' training through the menu-as-talk adapter.
        /// </summary>
        private IEnumerable<float> TournamentCompatTest()
        {
            Pin("compat_tournaments", TurnOn("compat_tournaments"));
            bool txp = TournamentCompat.Txp, aor = TournamentCompat.Aor, mae = TournamentCompat.Mae;
            Record($"  loaded: Tournaments XPanded {txp}, Arena Overhaul {aor}, More Arena Events {mae}; switch {BattleSettings.CompatTournaments}");
            int txp0 = TournamentCompat.TxpAttached;
            foreach (float w in TournamentAndPractice()) yield return w;
            Check(txp || aor || mae, "at least one of the three tournament mods is loaded (launch with -ExtraModules)");
            if (txp) Check(TournamentCompat.TxpAttached > txp0, $"Tournaments XPanded's observer was attached to the pocket tournament ({TournamentCompat.TxpAttached - txp0})");
            if (aor || mae) Check(TournamentCompat.LastPractice != "native", $"the practice fight used the mod's numbers ({TournamentCompat.LastPractice})");
            Record($"  heralds cried {TournamentHeralds.Cried} (last: \"{TournamentHeralds.LastCry}\")");
        }
    }
}
