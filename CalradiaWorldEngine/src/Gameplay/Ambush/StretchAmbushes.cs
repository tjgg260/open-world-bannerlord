using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11; ambush_lurks): an ambush is native's own encounter, where robbing pays. When the campaign starts a
    /// battle between a bandit band and a village's party or a caravan within <see cref="Reach"/> of one of the land's lonely stretches, it is an
    /// ambush there: the quarry is caught disorganized, as PartyAmbushes' spring did, and nothing else changes: who meets whom, when and where is
    /// native's (the relay, 2026-11-23: three runs of the predicting planner sprang none). The fight is shown in place near the player as any battle
    /// is (OpenWorldBattles); its end is a robbery (LandRobberies). No prediction, no holding bands. Counts for the tests.
    /// </summary>
    public sealed class StretchAmbushes : CampaignBehaviorBase
    {
        public const float Reach = 300f;
        public static StretchAmbushes Instance { get; private set; }

        /// <summary>This session: bandit battles on a village party or caravan, and those at a stretch.</summary>
        public int Robberies { get; private set; }
        public int AtStretch { get; private set; }
        public string Last { get; private set; } = "";

        public StretchAmbushes() { Instance = this; }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
        }

        public override void SyncData(IDataStore dataStore) { }

        private void OnMapEventStarted(MapEvent e, PartyBase attacker, PartyBase defender)
        {
            // (A throw in a campaign listener stops campaign time.)
            try
            {
                if (!BattleSettings.AmbushLurks || !AmbushSites.FromLurks || e == null || !e.IsFieldBattle) return;
                MobileParty band = attacker?.MobileParty, quarry = defender?.MobileParty;
                if (band == null || quarry == null || !band.IsBandit || !(quarry.IsVillager || quarry.IsCaravan)) return;
                Robberies++;
                Vec2 at = LivingWorld.MapToScene(e.Position.ToVec2());
                AmbushSite site = AmbushSites.Nearest(at, Reach);
                if (site == null) return;
                AtStretch++;
                quarry.SetDisorganized(true);
                Last = $"{band.Name} on {quarry.Name} at stretch {site.Id}, {(site.At - at).Length:F0} m from it ({site.Score:F0} worth robbing a day)";
                Log.Info($"stretch ambushes: {Last}; {AtStretch} of {Robberies} this session at a stretch");
            }
            catch (Exception ex)
            {
                Log.Info($"stretch ambushes: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
