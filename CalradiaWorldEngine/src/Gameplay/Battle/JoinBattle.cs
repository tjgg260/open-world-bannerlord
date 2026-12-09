using System;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// "Join the battle" at a fighter of another battle the world shows (vanilla completeness: on the map the player rides
    /// into a battle to help one side; in the world other parties' battles were only watched -- only a raided village's
    /// defence could be joined). The native join: EncounterManager.StartPartyEncounter with the battle's attacker, so
    /// native's own "join_encounter" menu over the world -- help the attackers, help the defenders, or leave -- and the
    /// fight in place (OpenWorldBattles takes the MapEvent over as the player's).
    /// </summary>
    public class JoinBattleHandler : IInteractionHandler
    {
        public string Id => "joinbattle";
        public static int Joins { get; private set; }

        /// <summary>The MapEvent of a battle shown in the world that this agent fights in, if the player can join it now.</summary>
        internal static MapEvent Joinable(Agent a)
        {
            OpenWorldBattles b = Mission.Current?.GetMissionBehavior<OpenWorldBattles>();
            MapEvent ev = b?.ShownEventOf(a);
            if (ev == null || ev.IsFinalized || ev.IsPlayerMapEvent || ev.IsSiegeAssault || ev.IsRaid) return null;
            if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null || Context.OpenWorldCampaignContext.InPlayerFight) return null;
            if (ev.AttackerSide?.LeaderParty == null || ev.DefenderSide?.LeaderParty == null) return null;
            return ev;
        }

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}Join the battle");
            Mission m = Mission.Current;
            if (!(target is Agent a) || m == null || m.Mode == MissionMode.Conversation) return false;
            return Joinable(a) != null;
        }

        public bool Interact(Agent player, IFocusable target) => target is Agent a && Join(Joinable(a));

        /// <summary>The native join (tests call it too).</summary>
        internal static bool Join(MapEvent ev)
        {
            if (ev == null) return false;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, ev.AttackerSide.LeaderParty);
            }
            catch (Exception e)
            {
                Log.Info($"battles: joining {ev} failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
            Joins++;
            Log.Info($"battles: the player rides into {ev.AttackerSide.LeaderParty.Name} vs {ev.DefenderSide.LeaderParty.Name} -- the native join menu ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
            return PlayerEncounter.Current != null;
        }
    }
}
