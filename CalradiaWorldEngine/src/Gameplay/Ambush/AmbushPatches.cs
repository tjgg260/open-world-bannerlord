using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors.AiBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>
    /// Bandits loiter beside the roads (ROADS_DESIGN 7.3 "patrol points"): a postfix on
    /// AiLandBanditPatrollingBehavior.AiHourlyTick (v1.5.5: private, (MobileParty, PartyThinkParams); natively it scores
    /// PatrolAroundPoint around the party's home hideout, 0.25 x the hideout's fill when out roaming) adds the same
    /// behaviour around one of that hideout's ambush sites (<see cref="AmbushSites"/>), scored a little higher, so a
    /// roaming bandit party patrols a stretch of road near its hideout rather than the hideout itself. Same conditions as
    /// the native scorer (bandit, not a boss party, land navigation, not sitting in a settlement). Only with
    /// battle_settings ambushes on, and once the sites are built (the open world's start).
    /// </summary>
    internal static class AmbushPatches
    {
        public const float SiteScore = 0.3f;
        public static int Scored { get; private set; }
        /// <summary>R-125 (ambush_lurks_patrol): times a band took a stretch for its traffic, and times it had one in reach and didn't.</summary>
        public static int TookStretch, LeftStretch;

        public static void Apply(Harmony h)
        {
            var target = AccessTools.Method(typeof(AiLandBanditPatrollingBehavior), "AiHourlyTick");
            try
            {
                if (target == null) throw new MissingMethodException("AiLandBanditPatrollingBehavior.AiHourlyTick");
                h.Patch(target, postfix: new HarmonyMethod(typeof(AmbushPatches), nameof(AiHourlyTickPostfix)));
                GameplayHost.Patched.Add("AiLandBanditPatrollingBehavior.AiHourlyTick (postfix)");
            }
            catch (Exception e)
            {
                GameplayHost.PatchFailures.Add($"AiLandBanditPatrollingBehavior.AiHourlyTick: {e.Message}");
            }
        }

        /// <summary>The site this bandit party patrols, if it should (tests read it).</summary>
        public static AmbushSite SiteFor(MobileParty p)
        {
            if (!Ambushes.Enabled || !AmbushSites.Ready || p == null || !p.IsBandit || p.IsBanditBossParty || !p.HasLandNavigationCapability || p.CurrentSettlement != null) return null;
            if (p.HomeSettlement == null || !p.HomeSettlement.IsHideout) return null;
            if (AmbushSites.FromLurks) return StretchFor(p);   // (R-125: the land's stretches are taken for a cause, or not at all)
            List<AmbushSite> sites = AmbushSites.OfHideout(p.HomeSettlement);
            if (sites.Count == 0) return null;
            int k = (p.StringId.GetHashCode() & 0x7fffffff) % sites.Count;
            return sites[k];
        }

        /// <summary>R-125 (ambush_lurks_patrol; the relay, 2026-11-23): a band patrols one of the land's lonely stretches only for a cause, never every band:
        /// of the stretches within native's own patrol radius of its hideout (half a day's travel, as DefaultMobilePartyAIModel's hideout patrol), the
        /// busiest, taken for the day with the chance its traffic gives (<see cref="Logic.LandPresence"/>'s stable draw by band and day). Off, or no stretch
        /// in reach, or the draw says no: native's own patrol round the hideout.</summary>
        public static AmbushSite StretchFor(MobileParty p)
        {
            if (!BattleSettings.AmbushLurksPatrol) return null;
            Vec2 home = LivingWorld.MapToScene(p.HomeSettlement.Position.ToVec2());
            float radius = Campaign.Current.Models.MobilePartyAIModel.HideoutPatrolDistanceAsDays * p.Speed * CampaignTime.HoursInDay * LivingWorld.Scale;
            AmbushSite best = null;
            foreach (AmbushSite s in AmbushSites.All)
                if ((s.At - home).Length <= radius && (best == null || s.Score > best.Score)) best = s;
            if (best == null) return null;
            float chance = Logic.LandPatrol.Chance(best.Score);
            if (Logic.LandPresence.Unit(p.StringId + "|patrol|" + (int)CampaignTime.Now.ToDays) >= chance) { LeftStretch++; return null; }
            TookStretch++;
            return best;
        }

        private static void AiHourlyTickPostfix(MobileParty mobileParty, PartyThinkParams p)
        {
            try
            {
                AmbushSite site = SiteFor(mobileParty);
                if (site == null) return;
                var data = new AIBehaviorData(new CampaignVec2(LivingWorld.SceneToMap(site.At), true), AiBehavior.PatrolAroundPoint, MobileParty.NavigationType.Default, false, false, false);
                p.AddBehaviorScore((data, SiteScore));
                Scored++;
            }
            catch (Exception e)
            {
                Log.Info($"ambushes: patrol scoring failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
