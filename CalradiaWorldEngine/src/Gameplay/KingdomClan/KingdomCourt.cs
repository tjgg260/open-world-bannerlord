using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Kingdom and clan business by talk (physical first; not yet smoke-tested, behind <see cref="KingdomBuild"/>). The
    /// native ways in are the K and L screens and the map bar; in the world you walk up to the person concerned. Lines
    /// added to "hero_main_options" (every hero's main menu), once per campaign, the way People/Recruitment adds the
    /// notables' recruiting line. Each screen or action runs after the talk ends (and, for a field meeting, after the
    /// encounter closes), never inside it.
    /// <list type="bullet">
    /// <item>Council (decisions and policies): to the ruler of the player's kingdom, or -- the player ruling -- to any lord
    /// of the realm: the kingdom screen opens on the open decision, else on its first page.</item>
    /// <item>Calling a lord into the player's army: to a lord of the realm leading a party. Creates the player's army
    /// first if there is none (the native checks: CanPlayerCreateArmy, which fix 1 lets through in the world); costs the
    /// native influence.</item>
    /// <item>Companions: "lead a party of your own" (the clan screen's new party, within the clan's commander limit);
    /// "govern this town" in a fief of the player's clan.</item>
    /// <item>Governors: "the town's affairs" (the native town management overlay: <see cref="TownManagement"/>); being
    /// relieved and riding with the player again.</item>
    /// <item>A clan party's leader: bring the men back into the main party, or disband (the clan screen's disband).</item>
    /// </list>
    /// Kingdom creation (the governor), mercenary and vassal service, leaving, courtship and marriage, and joining a lord's
    /// army are native lines already and need nothing here.
    /// </summary>
    internal static class KingdomCourt
    {
        private static Campaign _addedFor;
        private static readonly List<(Func<bool> Ready, Action Act, string What, float Since)> After = new List<(Func<bool>, Action, string, float)>();
        private static float _clock;

        public static int Actions { get; private set; }
        public static string LastAction { get; private set; }

        /// <summary>Adds the lines, once per campaign (KingdomWorld's tick).</summary>
        public static void AddDialog()
        {
            Campaign c = Campaign.Current;
            if (c == null || _addedFor == c) return;
            _addedFor = c;
            ConversationManager cm = c.ConversationManager;

            // Council.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}Let us take counsel on the affairs of the realm.")
                .Condition(() => Safe("CanHoldCouncil", CanHoldCouncil))
                .NpcLine("{=!}{CWE_COUNCIL_ANSWER}")
                .Consequence(() => Later("council", AfterTalk, () => NativeCalls.OpenKingdom(NativeCalls.OpenDecisionFor(Clan.PlayerClan.Kingdom))))
                .CloseDialog());

            // A lord into the player's army.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}I am raising my banner. Bring your men and follow me. ({CWE_ARMY_COST} influence)")
                .Condition(() => Safe("CanCallIntoArmy", CanCallIntoArmy))
                .ClickableCondition(CanAffordCallSafe)
                .NpcLine("{=!}Very well. My men will ride with yours.")
                .Consequence(() =>
                {
                    MobileParty party = Hero.OneToOneConversationHero.PartyBelongedTo;
                    LeaveEncounterAfterTalk();
                    Later("army call", AfterEncounter, () => CallIntoArmy(party));
                })
                .CloseDialog());

            // Companions.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}I want you to lead a party of your own.")
                .Condition(() => Safe("CanLeadParty", CanLeadParty))
                .NpcLine("{=!}I will gather men under my own banner, and serve the clan in the field.")
                .Consequence(() =>
                {
                    Hero h = Hero.OneToOneConversationHero;
                    Later("new clan party", AfterTalk, () => Log.Info($"kingdom: {h.Name} leads a party now: {NativeCalls.CreateClanParty(h)?.Name}"));
                })
                .CloseDialog());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}I want you to govern {CWE_FIEF}.")
                .Condition(() => Safe("CanBecomeGovernor", CanBecomeGovernor))
                .NpcLine("{=!}I will see that {CWE_FIEF} prospers.")
                .Consequence(() =>
                {
                    Hero h = Hero.OneToOneConversationHero;
                    Town t = PlayerFief();
                    Later("governor", AfterTalk, () => NativeCalls.SetGovernor(t, h));
                })
                .CloseDialog());

            // Governors.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}Let us go over the affairs of {CWE_FIEF}.")
                .Condition(() => Safe("IsGovernorHere", IsGovernorHere))
                .NpcLine("{=!}Here are the accounts and the works in progress.")
                .Consequence(() =>
                {
                    Settlement s = Settlement.CurrentSettlement;
                    Later("town management", AfterTalk, () => TownManagement.Open(s));
                })
                .CloseDialog());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 109)
                .PlayerLine("{=!}I am relieving you of the governorship. Ride with me again.")
                .Condition(() => Safe("IsGovernorHere", IsGovernorHere))
                .NpcLine("{=!}As you wish.")
                .Consequence(() =>
                {
                    Hero h = Hero.OneToOneConversationHero;
                    Later("governor relieved", AfterTalk, () =>
                    {
                        NativeCalls.RemoveGovernor(h);
                        AddHeroToPartyAction.Apply(h, MobileParty.MainParty, false);
                    });
                })
                .CloseDialog());

            // Clan parties.
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 110)
                .PlayerLine("{=!}Bring your men and ride with me again.")
                .Condition(() => Safe("LeadsClanParty", LeadsClanParty))
                .NpcLine("{=!}We will fall in with you.")
                .Consequence(() =>
                {
                    MobileParty party = Hero.OneToOneConversationHero.PartyBelongedTo;
                    LeaveEncounterAfterTalk();
                    Later("clan party folded in", AfterEncounter, () => NativeCalls.FoldIntoMainParty(party));
                })
                .CloseDialog());
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("hero_main_options", 109)
                .PlayerLine("{=!}Disband your party. Send the men home.")
                .Condition(() => Safe("LeadsClanParty", LeadsClanParty))
                .NpcLine("{=!}It will be done.")
                .Consequence(() =>
                {
                    MobileParty party = Hero.OneToOneConversationHero.PartyBelongedTo;
                    LeaveEncounterAfterTalk();
                    Later("clan party disbanded", AfterEncounter, () => NativeCalls.StartDisband(party));
                })
                .CloseDialog());

            Log.Info("kingdom: court lines added (council, army call, companion party, governor, town affairs, clan parties)");
        }

        /// <summary>KingdomWorld's tick: runs what a talk asked for once it is over.</summary>
        public static void Tick(float dt)
        {
            _clock += dt;
            for (int i = 0; i < After.Count; i++)
            {
                var a = After[i];
                bool stale = _clock - a.Since > 120f;
                if (!stale && !a.Ready()) continue;
                After.RemoveAt(i--);
                if (stale)
                {
                    Log.Info($"kingdom: {a.What} given up (the talk or encounter never closed)");
                    continue;
                }
                try
                {
                    a.Act();
                    Actions++;
                    LastAction = a.What;
                    Log.Info($"kingdom: {a.What} done after the talk");
                }
                catch (Exception e)
                {
                    Log.Info($"kingdom: {a.What} failed: {e.GetType().Name}: {(e.InnerException ?? e).Message}");
                }
            }
        }

        private static void Later(string what, Func<bool> ready, Action act) => After.Add((ready, act, what, _clock));

        private static bool AfterTalk() => Campaign.Current.ConversationManager?.IsConversationInProgress != true;

        private static bool AfterEncounter() => AfterTalk() && PlayerEncounter.Current == null;

        /// <summary>A field meeting (a map conversation) ends with the encounter left, as native lines that send the player
        /// on their way do.</summary>
        private static void LeaveEncounterAfterTalk()
        {
            if (PlayerEncounter.Current != null) PlayerEncounter.LeaveEncounter = true;
        }

        // ---------------------------------------------------------------- conditions

        private static readonly HashSet<string> Failed = new HashSet<string>();

        /// <summary>A condition runs for every hero's main options: one that throws (a native signature not as drafted)
        /// is logged once and reads false, so the native lines still work.</summary>
        private static bool Safe(string name, Func<bool> condition)
        {
            try
            {
                return condition();
            }
            catch (Exception e)
            {
                if (Failed.Add(name)) Log.Info($"kingdom: court line condition {name} threw -- the line is off: {e.GetType().Name}: {(e.InnerException ?? e).Message}");
                return false;
            }
        }

        private static bool CanAffordCallSafe(out TextObject why)
        {
            TextObject reason = TextObject.GetEmpty();
            bool ok = Safe("CanAffordCall", () => CanAffordCall(out reason));
            why = reason;
            return ok;
        }

        private static Hero Speaker => Hero.OneToOneConversationHero;

        private static bool CanHoldCouncil()
        {
            Kingdom k = Clan.PlayerClan?.Kingdom;
            Hero h = Speaker;
            if (!KingdomBuild.On || k == null || h == null || h.Clan?.Kingdom != k) return false;
            if (h != k.Leader && !(k.Leader == Hero.MainHero && h.IsLord)) return false;
            SetCouncilAnswer();
            return true;
        }

        private static void SetCouncilAnswer()
        {
            KingdomDecision d = NativeCalls.OpenDecisionFor(Clan.PlayerClan.Kingdom);
            TextObject t = d != null
                ? new TextObject("{=!}There is a matter before the council: {DECISION}").SetTextVariable("DECISION", d.GetSupportTitle())
                : new TextObject("{=!}Nothing is before the council now. Let us look over the realm's policies.");
            MBTextManager.SetTextVariable("CWE_COUNCIL_ANSWER", t);
        }

        private static bool CanCallIntoArmy()
        {
            Hero h = Speaker;
            MobileParty mine = MobileParty.MainParty, theirs = h?.PartyBelongedTo;
            if (!KingdomBuild.On || theirs == null || theirs == mine || theirs.LeaderHero != h || !(Hero.MainHero.MapFaction is Kingdom k)) return false;
            if (h.MapFaction != k || Clan.PlayerClan.IsUnderMercenaryService || theirs.Army != null || theirs.IsCurrentlyAtSea) return false;
            if (mine.Army != null && mine.Army.LeaderParty != mine) return false;   // the player follows someone else's banner
            if (mine.Army == null && !NativeCalls.CanPlayerCreateArmy(out TextObject why) && !OnlyThisTalk(why))
            {
                if (RefusedFor.Add(h)) Log.Info($"kingdom: no army call for {h.Name}: {why} (encounter {(TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Current != null ? "open" : "none")})");
                return false;
            }
            MBTextManager.SetTextVariable("CWE_ARMY_COST", NativeCalls.CallCost(theirs).ToString());
            return true;
        }

        /// <summary>The native refusal is only the encounter of this very talk (a lord met in the world is a meeting
        /// encounter, and DefaultArmyManagementCalculationModel.CanPlayerCreateArmy refuses during any encounter outside a
        /// settlement): the call is made after the encounter ends (CallIntoArmy runs AfterEncounter), so it does not count.</summary>
        private static bool OnlyThisTalk(TextObject why)
        {
            if (why == null) return false;
            string w = why.ToString();
            // The talk's own meeting encounter (outside a settlement), or the talk running inside the world's mission
            // ("This action is disabled while in a mission": KingdomLayer lifts it for the map-screen checks only).
            if (TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Current != null && TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.EncounterSettlement == null &&
                w == GameTexts.FindText("str_action_disabled_reason_encounter").ToString()) return true;
            return w == new TextObject("{=FdzsOvDq}This action is disabled while in a mission").ToString();
        }

        private static readonly HashSet<Hero> RefusedFor = new HashSet<Hero>();

        private static bool CanAffordCall(out TextObject why)
        {
            int cost = NativeCalls.CallCost(Speaker.PartyBelongedTo);
            bool ok = Clan.PlayerClan.Influence >= cost;
            why = ok ? TextObject.GetEmpty() : new TextObject("{=!}You do not have enough influence.");
            return ok;
        }

        private static void CallIntoArmy(MobileParty party)
        {
            if (party == null || !party.IsActive) return;
            int cost = NativeCalls.CallCost(party);
            if (MobileParty.MainParty.Army == null && NativeCalls.CreatePlayerArmy() == null)
            {
                Log.Info("kingdom: the army could not be created");
                return;
            }
            NativeCalls.CallIntoArmy(party);
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, -cost);
            Log.Info($"kingdom: {party.Name} called into the player's army for {cost} influence ({MobileParty.MainParty.Army?.Parties.Count} parties)");
        }

        private static bool IsPlayerCompanionInParty(Hero h) =>
            h != null && h.IsPlayerCompanion && h.PartyBelongedTo == MobileParty.MainParty && !h.IsPrisoner;

        private static bool CanLeadParty()
        {
            Hero h = Speaker;
            return KingdomBuild.On && IsPlayerCompanionInParty(h) && !h.IsWounded && h.GovernorOf == null && NativeCalls.CanFieldAnotherParty();
        }

        /// <summary>The town or castle of the player's clan the player is in now (a visit or one of its interiors).</summary>
        private static Town PlayerFief()
        {
            Settlement s = Settlement.CurrentSettlement;
            return s?.Town != null && s.OwnerClan == Clan.PlayerClan ? s.Town : null;
        }

        private static bool CanBecomeGovernor()
        {
            Hero h = Speaker;
            Town t = PlayerFief();
            if (!KingdomBuild.On || t == null || !IsPlayerCompanionInParty(h) || t.Governor == h) return false;
            MBTextManager.SetTextVariable("CWE_FIEF", t.Settlement.Name);
            return true;
        }

        private static bool IsGovernorHere()
        {
            Hero h = Speaker;
            Town t = PlayerFief();
            if (!KingdomBuild.On || h == null || t == null || t.Governor != h) return false;
            MBTextManager.SetTextVariable("CWE_FIEF", t.Settlement.Name);
            return true;
        }

        private static bool LeadsClanParty()
        {
            Hero h = Speaker;
            MobileParty p = h?.PartyBelongedTo;
            return KingdomBuild.On && p != null && p != MobileParty.MainParty && p.LeaderHero == h && h.Clan == Clan.PlayerClan && p.Army == null && p.MapEvent == null;
        }
    }
}
