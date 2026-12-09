using System;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// "Call {party} to help" (finish list 18, battle_settings party_call_help): in the player's fight, at a man of a shown party
    /// that is not in it. Native has one encounter at a time, so no meeting and no talk mid-fight (PartyHail and JoinBattle stay
    /// shut then): the party decides at once by the witnesses' rule (<see cref="Witnesses.Decide"/>, being asked counting for
    /// something) and joins the campaign's way, or says why not. Its answer is one line from the man asked.
    /// </summary>
    public class CallHelpHandler : IInteractionHandler
    {
        public string Id => "callhelp";
        public static int Calls { get; private set; }
        public static int Answered { get; private set; }

        public static void Register() => InteractionHub.Register(new CallHelpHandler());

        /// <summary>The party this man belongs to and the player's fight, if he can be called to it now.</summary>
        internal static MobileParty Callable(Agent a, out MapEvent ev)
        {
            ev = MobileParty.MainParty?.MapEvent;
            if (!BattleSettings.PartyCallHelp || a == null || !a.IsHuman || !a.IsActive() || a == Mission.Current?.MainAgent) return null;
            if (ev == null || ev.IsFinalized || !Context.OpenWorldCampaignContext.InPlayerFight) return null;
            MobileParty p = PartyPresence.Instance?.PartyOf(a);
            if (!Witnesses.Free(p)) return null;
            if (Witnesses.Instance?.VerdictOf(p, ev)?.Choice == Witnesses.Choice.Join) return null;   // (already coming)
            return p;
        }

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=!}");
            if (!(target is Agent a) || player == null) return false;
            MobileParty p = Callable(a, out _);
            if (p == null) return false;
            verb = new TextObject("{=!}Call {PARTY} to help");
            verb.SetTextVariable("PARTY", p.Name);
            return true;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            if (!(target is Agent a)) return false;
            MobileParty p = Callable(a, out MapEvent ev);
            if (p == null) return false;
            Calls++;
            Witnesses.Verdict v = Witnesses.Decide(p, ev, true);
            bool joined = Witnesses.Act(p, ev, true, v, true);
            if (joined) Answered++;
            string line = v.Choice == Witnesses.Choice.Join ? "Hold on, we're coming!" : v.Choice == Witnesses.Choice.Flee ? "Every man for himself!" : "Not our quarrel.";
            InformationManager.DisplayMessage(new InformationMessage($"{a.Name}: \"{line}\"", joined ? Colors.Green : Colors.Yellow));
            Log.Info($"callhelp: the player called {p.Name} to help -- {v}");
            return true;
        }
    }
}
