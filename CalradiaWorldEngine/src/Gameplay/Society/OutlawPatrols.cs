using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// Patrols challenge an outlaw (WISHLIST_SOCIETY_WAR 4d; battle_settings outlaw_patrols, with society_law). A realm the player has
    /// a Moderate or Severe crime rating with, and is not at war with, sends its nearest patrol (a native patrol party, within
    /// <see cref="ChaseRange"/> map units of the player, at least <see cref="MinMen"/> strong) to stop them. Native parties are not
    /// hostile to a player they are at peace with, so the meeting is a talk: the patrol's captain says the player is wanted, and the
    /// player may pay the fine (native's price, as at a gate: PayForCrimeAction), come quietly (taken prisoner by the patrol; the
    /// realm's judgement follows as for any captive), or resist -- which is war with the realm (native's own
    /// DeclareWarAction.ApplyByPlayerHostility, what attacking a neutral host brings) and the fight is on. Bounty hunters (Bounties)
    /// are the bandit-like hunt at Severe; this is the realm's own law on the road. A patrol chases for six game hours, and the realm
    /// leaves the player be for a day after any meeting. The chase is saved (a patrol is never left holding for ever).
    /// </summary>
    public static class OutlawPatrols
    {
        public const float ChaseRange = 9f, ChaseHours = 6f, QuietHours = 24f;
        public const int MinMen = 8;
        private static MobileParty _met;

        public static int Chases { get; private set; }
        public static string LastEvent { get; private set; } = "";

        public static void Hourly(SocietyBehavior sb)
        {
            double now = CampaignTime.Now.ToHours;
            // Patrols whose chase is over go back to their own business.
            foreach (var kv in sb.D.PatrolChase.ToList())
            {
                MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == kv.Key);
                if (p == null || !p.IsActive) { sb.D.PatrolChase.Remove(kv.Key); continue; }
                if (now >= kv.Value || p.MapEvent != null || !BattleSettings.OutlawPatrols || MobileParty.MainParty?.AttachedTo != null) { Release(p); sb.D.PatrolChase.Remove(kv.Key); }
            }
            MobileParty main = MobileParty.MainParty;
            if (!BattleSettings.OutlawPatrols || !BattleSettings.SocietyLaw || main == null || !main.IsActive || main.MapEvent != null || PlayerEncounter.Current != null ||
                main.CurrentSettlement != null || main.IsCurrentlyAtSea || PlayerCaptivity.IsCaptive || main.AttachedTo != null || Campaign.Current.IsMainHeroDisguised) return;
            CrimeModel cm = Campaign.Current.Models.CrimeModel;
            Vec2 at = main.Position.ToVec2();
            foreach (Kingdom k in Kingdom.All.Where(x => !x.IsEliminated))
            {
                if (main.MapFaction == k || k.IsAtWarWith(main.MapFaction) || !(cm.IsPlayerCrimeRatingModerate(k) || cm.IsPlayerCrimeRatingSevere(k))) continue;
                if (sb.D.PatrolQuiet.TryGetValue(k.StringId, out double until) && now < until) continue;
                if (sb.D.PatrolChase.Keys.Any(id => MobileParty.All.FirstOrDefault(x => x.StringId == id)?.MapFaction == k)) continue;   // one patrol a realm
                MobileParty patrol = MobileParty.All
                    .Where(p => p.IsActive && p.IsPatrolParty && p.MapFaction == k && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea &&
                                p.MemberRoster.TotalHealthyCount >= MinMen && (p.Position.ToVec2() - at).Length < ChaseRange)
                    .OrderBy(p => (p.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
                if (patrol == null) continue;
                patrol.Ai.SetDoNotMakeNewDecisions(true);
                patrol.SetMoveEngageParty(main, MobileParty.NavigationType.Default);
                sb.D.PatrolChase[patrol.StringId] = now + ChaseHours;
                Chases++;
                LastEvent = $"{patrol.Name} of {k.Name} set after the player (crime {k.MainHeroCrimeRating:F0})";
                Log.Info("law: " + LastEvent);
                InformationManager.DisplayMessage(new InformationMessage($"A patrol of {k.Name} has marked you and rides to stop you.", Color.FromUint(0xFFE0A040)));
            }
        }

        private static void Release(MobileParty p)
        {
            try
            {
                p.Ai.SetDoNotMakeNewDecisions(false);
                // (still EngageParty on the player: left so it re-engages the moment any encounter with them finishes)
                if (p.IsActive && p.MapEvent == null && p.TargetParty == MobileParty.MainParty) { p.SetMoveModeHold(); p.Ai.RethinkAtNextHourlyTick = true; }
            }
            catch (Exception) { }
        }

        // ---------------------------------------------------------------- the talk

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_patrol_open", "start", "cwe_patrol_options", "{=!}{CWE_PATROL_LINE}", OpenCondition, null, 1090);
            starter.AddPlayerLine("cwe_patrol_pay", "cwe_patrol_options", "cwe_patrol_paid", "{=!}I'll pay the fine. ({CWE_PATROL_FINE}{GOLD_ICON})",
                () => Fine() > 0 && Hero.MainHero.Gold >= Fine(), Pay, 100,
                (out TextObject why) => { why = null; return true; });
            starter.AddDialogLine("cwe_patrol_paid_line", "cwe_patrol_paid", "close_window", "{=!}Then go, and keep the peace.", null, null);
            starter.AddPlayerLine("cwe_patrol_yield", "cwe_patrol_options", "cwe_patrol_taken", "{=!}I'll come quietly.", null, Yield);
            starter.AddDialogLine("cwe_patrol_taken_line", "cwe_patrol_taken", "close_window", "{=!}Wise. Fall in, and no tricks.", null, null);
            starter.AddPlayerLine("cwe_patrol_resist", "cwe_patrol_options", "cwe_patrol_resisted", "{=!}You'll have to take me.",
                () => Hero.MainHero.MapFaction == Clan.PlayerClan || Hero.MainHero.MapFaction?.Leader == Hero.MainHero, Resist);   // (a vassal's resistance would be his liege's war)
            starter.AddDialogLine("cwe_patrol_resist_line", "cwe_patrol_resisted", "close_window", "{=!}Then it is steel. To arms!", null, null);
        }

        private static IFaction Realm() => MobileParty.ConversationParty?.MapFaction;

        private static int Fine()
        {
            IFaction f = Realm();
            if (f == null) return 0;
            CrimeModel cm = Campaign.Current.Models.CrimeModel;
            return cm.IsPlayerCrimeRatingModerate(f) || cm.IsPlayerCrimeRatingSevere(f) ? (int)PayForCrimeAction.GetClearCrimeCost(f, CrimeModel.PaymentMethod.Gold) : 0;
        }

        private static bool OpenCondition()
        {
            try
            {
                MobileParty p = MobileParty.ConversationParty;
                if (!BattleSettings.OutlawPatrols || p == null || !p.IsPatrolParty || p.MapFaction == null) return false;
                SocietyBehavior sb = SocietyBehavior.Instance;
                if (sb == null || !sb.D.PatrolChase.ContainsKey(p.StringId)) return false;
                CrimeModel cm = Campaign.Current.Models.CrimeModel;
                if (!(cm.IsPlayerCrimeRatingModerate(p.MapFaction) || cm.IsPlayerCrimeRatingSevere(p.MapFaction))) { Release(p); sb.D.PatrolChase.Remove(p.StringId); return false; }
                _met = p;
                Campaign.Current.ConversationManager.ConversationEndOneShot -= LeaveIfOpen;
                Campaign.Current.ConversationManager.ConversationEndOneShot += LeaveIfOpen;   // (runs before Resist's one-shot, which restarts the encounter)
                int fine = Fine();
                MBTextManager.SetTextVariable("CWE_PATROL_FINE", fine);
                MBTextManager.SetTextVariable("CWE_PATROL_LINE",
                    $"Halt in the name of {p.MapFaction.Name}! You are {Hero.MainHero.Name}, wanted for crimes against the realm. The fine is {fine} denars. Pay it, or come with us.");
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Every exit of the talk (pay, yield, a cut-short talk) leaves the meeting without a battle between realms at peace.</summary>
        private static void LeaveIfOpen()
        {
            if (PlayerEncounter.Current != null && PlayerEncounter.Battle == null) PlayerEncounter.LeaveEncounter = true;
        }

        private static void Over(string what)
        {
            MobileParty p = _met;
            SocietyBehavior sb = SocietyBehavior.Instance;
            if (p != null) { Release(p); sb?.D.PatrolChase.Remove(p.StringId); }
            if (p?.MapFaction != null && sb != null) sb.D.PatrolQuiet[p.MapFaction.StringId] = CampaignTime.Now.ToHours + QuietHours;
            LastEvent = what;
            Log.Info("law: patrol talk -- " + what);
        }

        private static void Pay()
        {
            IFaction f = Realm();
            if (f != null) PayForCrimeAction.Apply(f, CrimeModel.PaymentMethod.Gold);
            InformationManager.DisplayMessage(new InformationMessage($"You pay the patrol's fine. Your crimes in {f?.Name} are forgiven."));
            Over("paid the fine");
        }

        private static void Yield()
        {
            MobileParty p = _met;
            Over("came quietly");
            if (p == null) return;
            Campaign.Current.ConversationManager.ConversationEndOneShot += () =>
            {
                try { TakePrisonerAction.Apply(p.Party, Hero.MainHero); }
                catch (Exception e) { Log.Info($"law: the patrol could not take the player: {e.GetType().Name}: {e.Message}"); }
            };
        }

        private static void Resist()
        {
            MobileParty p = _met;
            IFaction f = Realm();
            Over("resisted");
            if (p == null || f == null) return;
            Campaign.Current.ConversationManager.ConversationEndOneShot += () =>
            {
                try
                {
                    DeclareWarAction.ApplyByPlayerHostility(Hero.MainHero.MapFaction, f);
                    InformationManager.DisplayMessage(new InformationMessage($"You resist the patrol: {f.Name} is at war with you.", Color.FromUint(0xFFE04040)));
                    PlayerEncounter.RestartPlayerEncounter(PartyBase.MainParty, p.Party, false);
                    PlayerEncounter.StartBattle();
                }
                catch (Exception e) { Log.Info($"law: resisting the patrol: {e.GetType().Name}: {e.Message}"); }
            };
        }
    }
}
