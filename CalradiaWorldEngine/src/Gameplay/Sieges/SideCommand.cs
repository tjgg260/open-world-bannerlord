using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The player commands their side as in a native siege (user, build 32: "I can't command them"): general of it when they
    /// lead it (their own party, or the army they lead), else sergeant. The open world's teams were made without a player
    /// role, so orders went nowhere. Every formation gets the player as owner and stays under the AI -- command delegated,
    /// native's state after "delegate command" -- until the player orders it (OrderController takes an AI-run formation with
    /// an owner over). <see cref="Restore"/> puts the team's role back. Used by the assault and the lord's hall fight.
    /// </summary>
    internal sealed class SideCommand
    {
        private readonly Team _team;
        private readonly bool _wasGeneral, _wasSergeant;

        private SideCommand(Team team)
        {
            _team = team;
            _wasGeneral = team.IsPlayerGeneral;
            _wasSergeant = team.IsPlayerSergeant;
        }

        /// <summary>Null when there is no team or no player agent, or the role could not be given.</summary>
        public static SideCommand Give(Team mine, Agent me, string where)
        {
            if (mine == null || me == null) return null;
            try
            {
                Army army = MobileParty.MainParty?.Army;
                bool general = army == null || army.LeaderParty == MobileParty.MainParty;
                var command = new SideCommand(mine);
                mine.SetPlayerRole(general, !general);
                if (mine.PlayerOrderController != null) mine.PlayerOrderController.Owner = me;
                if (mine.MasterOrderController != null) mine.MasterOrderController.Owner = me;
                foreach (Formation f in mine.FormationsIncludingSpecialAndEmpty)
                {
                    if (general) f.PlayerOwner = me;   // (its setter takes the formation off the AI)
                    f.SetControlledByAI(true);
                }
                Log.Info($"siege: the player commands the {mine.Side}s {where} as {(general ? "general" : "sergeant")} (formations delegated to the AI until ordered)");
                return command;
            }
            catch (Exception e)
            {
                Log.Info($"siege: the player's command {where} not given: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        public void Restore()
        {
            try
            {
                _team.SetPlayerRole(_wasGeneral, _wasSergeant);
                foreach (Formation f in _team.FormationsIncludingSpecialAndEmpty)
                {
                    if (!_wasGeneral && f.PlayerOwner != null) f.PlayerOwner = null;
                    f.SetControlledByAI(true);
                }
            }
            catch (Exception e)
            {
                Log.Info($"siege: the player's command not taken back: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
