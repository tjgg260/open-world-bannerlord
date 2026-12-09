using System;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Meeting a party at will (vanilla completeness: on the campaign map the player rides into any party to meet or
    /// attack it; in the world only a hostile party that engaged the player, or a sprung ambush, started an encounter).
    /// One of a shown party's men (PartyPresence), with no encounter on:
    /// <list type="bullet">
    /// <item>"Hail" a party at peace with the player: the native encounter (EncounterManager.StartPartyEncounter), so
    /// its meeting talk with the leader, then the encounter menu over the world -- leave, trade words, or attack;</item>
    /// <item>"Confront" a party at war with the player: the same native encounter -- its meeting talk (a bandit's
    /// threats, a lord's words), then the fight in place (OpenWorldBattles);</item>
    /// <item>striking one of a hostile party's men starts that encounter at once, straight to the fight.</item>
    /// </list>
    /// A lord walking with his party is the talk handler's (his own words); this takes his men and leaderless parties. With
    /// party_hail_lords the lord leading it is this one's too: the native encounter, its meeting talk with him and the field's
    /// options (TalkHandler steps aside).
    /// </summary>
    public class PartyHail : MissionLogic
    {
        public static int Hails { get; private set; }
        public static int Confronts { get; private set; }
        public static int Strikes { get; private set; }
        public static int NeutralAttacks { get; private set; }
        public static int Fallen { get; private set; }
        private MobileParty _struck;
        private int _struckBlows;
        private float _struckAt;
        public static string Last { get; private set; } = "";
        /// <summary>hail_no_menu: peaceful hails whose talk ended with the encounter left (no encounter menu).</summary>
        public static int HailsLeftQuietly { get; private set; }

        // hail_no_menu (audit 1201 item 13, tools/design/NO_MENU_SWEEP.md): the party of the open peaceful hail, if any.
        private static MobileParty _hailed;

        /// <summary>hail_no_menu: native's meeting menu is kept unseen while a hail of ours of a party at peace is open
        /// (SettlementPresence.IsHiddenVisitMenu asks).</summary>
        public static bool HidesMenu(TaleWorlds.CampaignSystem.GameState.MenuContext menu)
        {
            if (_hailed == null || !BattleSettings.HailNoMenu) return false;
            bool open = PlayerEncounter.Current != null && PlayerEncounter.EncounteredParty == _hailed.Party;
            if (!open && PlayerEncounter.Current == null) _hailed = null;
            return HailRules.HideMenu(menu?.GameMenu?.StringId, open, _hailed != null && !Hostile(_hailed));
        }

        /// <summary>hail_no_menu: a talk is over and the menu that opened it is about to run again (OpenWorldConversations).
        /// After a peaceful hail's talk that chose nothing else, the encounter is left: native's meeting menu then finishes it
        /// instead of starting a battle and showing the encounter menu.</summary>
        internal static void BeforeMenuRefresh()
        {
            MobileParty p = _hailed;
            if (p == null || !BattleSettings.HailNoMenu) return;
            try
            {
                bool onHailed = PlayerEncounter.Current != null && PlayerEncounter.EncounteredParty == p.Party;
                bool leave = HailRules.Leave(onHailed, PlayerEncounter.Battle != null || p.MapEvent != null, Hostile(p), onHailed && PlayerEncounter.LeaveEncounter, p.IsCurrentlyUsedByAQuest);
                if (leave)
                {
                    PlayerEncounter.LeaveEncounter = true;
                    HailsLeftQuietly++;
                    Log.Info($"parties: the talk with {p.Name} is over -- the encounter left, no menu (hail_no_menu)");
                }
                else Log.Info($"parties: the talk with {p.Name} is over -- left to native (encounter {(onHailed ? "open" : "gone")}, at war {Hostile(p)}, leaving {(onHailed && PlayerEncounter.LeaveEncounter)})");
            }
            catch (Exception e) { Log.Info($"parties: hail_no_menu after the talk: {e.GetType().Name}: {e.Message}"); }
            finally { _hailed = null; }
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public static void Register() => InteractionHub.Register(new Handler());

        /// <summary>The shown party this man belongs to, if it can be met now.</summary>
        internal static MobileParty Meetable(Agent a, bool falling = false)
        {
            if (a == null || !a.IsHuman || (!falling && !a.IsActive()) || a == Mission.Current?.MainAgent) return null;
            PartyPresence pp = PartyPresence.Instance;
            MobileParty p = pp?.PartyOf(a);
            return MeetableNow(p) ? p : null;
        }

        /// <summary>Whether this party can be met now (not the player's, not busy, not in a fight or a talk).</summary>
        internal static bool MeetableNow(MobileParty p)
        {
            if (p == null || p == MobileParty.MainParty || !p.IsActive || p.MapEvent != null || p.SiegeEvent != null || p.CurrentSettlement != null) return false;
            if (p.Army != null && p.Army == MobileParty.MainParty.Army) return false;   // (the player's own army)
            if (Knowledge.Couriers.IsBearerParty(p)) return false;   // (R-160: a companion out with a letter is spoken to, not met as a party)
            if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null) return false;
            return !Context.OpenWorldCampaignContext.InPlayerFight && Campaign.Current?.ConversationManager?.IsConversationInProgress != true;
        }

        internal static bool Hostile(MobileParty p) => p.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction);

        /// <summary>The native encounter with the party (tests call it too). straightToFight: no meeting talk.</summary>
        /// <summary>D171: the party man the player hailed, until the talk that follows has chosen its speaker.</summary>
        internal static Agent Addressed;

        internal static bool Meet(MobileParty p, bool straightToFight, string how)
        {
            bool was = OpenWorldConversations.ForceSkipHostileMeetings;
            if (straightToFight) OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, p.Party);
            }
            catch (Exception e)
            {
                Log.Info($"parties: meeting {p.Name} failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = was;
            }
            Last = $"{how} {p.Name}{(Hostile(p) ? " (at war)" : "")}";
            Log.Info($"parties: the player {Last} -- the native encounter (encounter {(PlayerEncounter.Current != null ? "on" : "none")})");
            return PlayerEncounter.Current != null;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            try
            {
                if (affectorAgent == null || affectorAgent != Mission.MainAgent) return;
                Agent man = affectedAgent != null && !affectedAgent.IsHuman ? affectedAgent.RiderAgent : affectedAgent;   // (his horse struck: him)
                MobileParty p = Meetable(man, true);   // (the blow may already have felled him)
                if (p == null && man == null && BattleSettings.PartyStrikeReaction)   // (a pack animal of a party)
                {
                    MobileParty owner = PartyPacks.Instance?.PartyOfAnimal(affectedAgent);
                    if (MeetableNow(owner)) p = owner;
                }
                if (p == null) return;
                if (!Hostile(p))
                {
                    // (a man down, or his horse or mule killed, is an attack at once)
                    if (BattleSettings.PartyStrikeReaction && blow.InflictedDamage > 0)
                        NeutralStrike(p, (man != null && man.Health < 1f) || (affectedAgent != null && affectedAgent.Health < 1f));
                    return;
                }
                if (Meet(p, true, "struck at")) Strikes++;
            }
            catch (Exception e)
            {
                Log.Info($"parties: a strike's encounter failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>D167: a damaging blow on a peaceful party's man or his horse. The first warns; the next within
        /// <see cref="HailRules.StrikeWindow"/>, or a man down, is native's attack (ApplyEncounterHostileAction: crime, relation,
        /// war) and its encounter.</summary>
        private void NeutralStrike(MobileParty p, bool downed)
        {
            float now = Mission.CurrentTime;
            if (_struck != p || now - _struckAt > HailRules.StrikeWindow) { _struck = p; _struckBlows = 0; }
            _struckAt = now;
            _struckBlows++;
            if (!HailRules.StrikeIsAttack(_struckBlows, downed))
            {
                TaleWorlds.Library.InformationManager.DisplayMessage(new TaleWorlds.Library.InformationMessage($"{p.Name}: \"Stop that, or we will defend ourselves!\""));
                Log.Info($"parties: a blow on {p.Name} (peaceful) -- warned (party_strike_reaction)");
                return;
            }
            _struck = null;
            TaleWorlds.CampaignSystem.Actions.BeHostileAction.ApplyEncounterHostileAction(PartyBase.MainParty, p.Party);
            NeutralAttacks++;
            Log.Info($"parties: {p.Name} attacked -- native hostility applied (at war {Hostile(p)}) (party_strike_reaction)");
            if (Hostile(p) && Meet(p, true, "attacked")) Strikes++;
        }

        /// <summary>D167 (party_fallen_stay): a party's man the player killed or knocked out outside a battle comes off its roster, so
        /// he is not shown again. Heroes are left to native (no death by this).</summary>
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            try
            {
                // (replayed from a worker a frame late: WorkerMarshal's readings)
                if (!BattleSettings.PartyFallenStay || affectedAgent == null || !WorkerMarshal.IsHuman(affectedAgent) || affectorAgent == null || !WorkerMarshal.IsMain(affectorAgent)) return;
                if (agentState != AgentState.Killed && agentState != AgentState.Unconscious) return;
                MobileParty p = PartyPresence.Instance?.PartyOf(affectedAgent);
                if (p == null || p == MobileParty.MainParty || !p.IsActive || p.MapEvent != null) return;   // (a battle counts its own)
                if (!(affectedAgent.Character is CharacterObject c) || c.IsHero || p.MemberRoster.GetTroopCount(c) <= 0) return;
                p.MemberRoster.AddToCounts(c, -1);
                Fallen++;
                Log.Info($"parties: {c.Name} of {p.Name} fell ({agentState}) -- off its roster ({p.MemberRoster.TotalManCount} left) (party_fallen_stay)");
            }
            catch (Exception e)
            {
                Log.Info($"parties: counting a fallen man failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>"Hail {party}" / "Confront {party}" at one of its men.</summary>
        public class Handler : IInteractionHandler
        {
            public string Id => "hail";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=!}");
                if (!(target is Agent a) || player == null) return false;
                Mission m = Mission.Current;
                if (m == null || m.Mode == MissionMode.Battle || m.Mode == MissionMode.Conversation || m.Mode == MissionMode.Deployment) return false;
                MobileParty p = Meetable(a);
                if (p == null) return false;
                verb = new TextObject(Hostile(p) ? "{=!}Confront {PARTY}" : "{=!}Hail {PARTY}");
                verb.SetTextVariable("PARTY", p.Name);
                return true;
            }

            public bool Interact(Agent player, IFocusable target)
            {
                MobileParty p = target is Agent a ? Meetable(a) : null;
                if (p == null) return false;
                bool hostile = Hostile(p);
                if (!hostile && BattleSettings.HailNoMenu) _hailed = p;   // (set before the meeting menu opens: it is kept unseen)
                Addressed = target as Agent;   // (D171: the man the talk should be with, if he can speak for the party)
                bool ok = Meet(p, false, hostile ? "confronted" : "hailed");
                if (!ok) { _hailed = null; Addressed = null; }
                if (ok) { if (hostile) Confronts++; else Hails++; }
                return ok;
            }
        }
    }
}
