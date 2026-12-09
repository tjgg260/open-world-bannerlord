using System;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// The native calls hideouts make (v1.5.5, checked in the decompile): the raid's start through
    /// HideoutCampaignBehavior's own troops-chosen step, spotting, a party's strength and flight, and (tests) filling and
    /// clearing a camp.
    /// </summary>
    internal static class HideoutNative
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>The raid, as native starts it once the troop screen is done, with the player's whole party as the
        /// chosen troops: HideoutCampaignBehavior.OnTroopRosterManageDone (private). Its trims are skipped and its mission
        /// opener held in place by HideoutPatches while <see cref="HideoutRaid.Starting"/>. Fallback (the method gone):
        /// the cooldown and PlayerEncounter.StartBattle, as it would.</summary>
        public static bool StartRaid(Settlement s)
        {
            if (PlayerEncounter.Current == null) EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
            var behavior = Campaign.Current.GetCampaignBehavior<HideoutCampaignBehavior>();
            // private void OnTroopRosterManageDone(TroopRoster hideoutTroops, bool isDirectAssault): the menu's "troops
            // chosen". It switches to hideout_place, sets the cooldown, starts the encounter's battle (a
            // HideoutEventComponent MapEvent of the settlement and every bandit party), then asks for the mission.
            MethodInfo done = typeof(HideoutCampaignBehavior).GetMethod("OnTroopRosterManageDone", Any, null, new[] { typeof(TroopRoster), typeof(bool) }, null);
            if (behavior != null && done != null)
            {
                TroopRoster chosen = MobileParty.MainParty.MemberRoster.CloneRosterData();
                done.Invoke(behavior, new object[] { chosen, true });
                return MobileParty.MainParty.MapEvent != null;
            }
            Log.Info("hideouts: HideoutCampaignBehavior.OnTroopRosterManageDone(TroopRoster, bool) not found -- the raid starts by the fallback");
            try { s.Hideout?.SetNextPossibleAttackTime(Campaign.Current.Models.HideoutModel.HideoutHiddenDuration); } catch (Exception e) { Log.Info($"hideouts: cooldown not set ({e.Message})"); }
            if (PlayerEncounter.Battle == null)
            {
                PlayerEncounter.StartBattle();
                PlayerEncounter.Update();
            }
            return MobileParty.MainParty.MapEvent != null;
        }

        /// <summary>Spotted the native way: the flag, then OnHideoutSpotted (Scouting XP, the notification).</summary>
        public static void SetSpotted(Settlement s, MobileParty by)
        {
            if (s.IsVisible) return;
            s.IsVisible = true;
            try
            {
                CampaignEventDispatcher.Instance.OnHideoutSpotted((by ?? MobileParty.MainParty).Party, s.Party);
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: OnHideoutSpotted failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Tests: the flag alone (no event).</summary>
        public static void SetSpottedFlag(Settlement s, bool spotted) => s.IsVisible = spotted;

        public static float Strength(MobileParty p)
        {
            try { return p.Party.EstimatedStrength; }
            catch (Exception) { return p.MemberRoster.TotalHealthyCount; }
        }

        /// <summary>A party leaves its camp and walks off 3-5 km, away from the player.</summary>
        public static void Flee(MobileParty p, Vec2 awayScene)
        {
            try
            {
                if (p.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(p);
                if (IsBossOff(p)) p.Ai.EnableAi();
                Vec2 here = LivingWorld.MapToScene(p.Position.ToVec2());
                Vec2 to = LivingWorld.SceneToMap(here + awayScene * (3000f + 2000f * MBRandom.RandomFloat));
                p.SetMoveGoToPoint(new CampaignVec2(to, true), MobileParty.NavigationType.Default);
                Log.Info($"hideouts: {p.Name} flees ({p.MemberRoster.TotalManCount} men)");
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: {p.Name} could not flee: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool IsBossOff(MobileParty p) => HideoutPresence.IsBoss(p) && p.Ai != null && p.Ai.IsDisabled;

        /// <summary>Tests (and the console): fills a camp as native does -- two bandit parties of the camp's culture
        /// created at its gate and entering it.</summary>
        public static bool Infest(Settlement s)
        {
            Hideout h = s.Hideout;
            var spawn = Campaign.Current.GetCampaignBehavior<BanditSpawnCampaignBehavior>();
            if (h == null || spawn == null) return false;
            // BanditSpawnCampaignBehavior.FillANewHideoutWithBandits: two parties of the camp's culture (public
            // AddBanditToHideout: created at its gate, initialised, entering it).
            for (int i = 0; i < 2; i++) spawn.AddBanditToHideout(h);
            return s.Parties.Any(p => p.IsBandit);
        }

        /// <summary>Tests: every bandit party in the camp goes (the hideout empties natively).</summary>
        public static void Clear(Settlement s)
        {
            foreach (MobileParty p in s.Parties.Where(p => p.IsBandit).ToList()) DestroyPartyAction.Apply(null, p);
        }

        /// <summary>Tests: the player's party gets n more men of their culture (an army for the raid and the flee test).</summary>
        public static void GiveArmy(MobileParty p, int n)
        {
            CultureObject culture = Hero.MainHero.Culture;
            CharacterObject basic = culture?.BasicTroop, elite = culture?.EliteBasicTroop;
            if (basic == null) return;
            CharacterObject strong = basic.UpgradeTargets?.FirstOrDefault()?.UpgradeTargets?.FirstOrDefault() ?? basic.UpgradeTargets?.FirstOrDefault() ?? basic;
            p.MemberRoster.AddToCounts(strong, n * 2 / 3);
            p.MemberRoster.AddToCounts(elite ?? basic, n - n * 2 / 3);
            Log.Info($"hideouts: test army -- {n} men ({strong.Name}, {(elite ?? basic).Name}) join {p.Name} ({p.MemberRoster.TotalManCount} now)");
        }
    }
}
