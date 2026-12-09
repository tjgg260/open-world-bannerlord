using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// The wilderness's save data (WILDERNESS_DESIGN.md 5.8, the part built so far): when each toll was last paid and
    /// each ruin's cache last taken (campaign hours, by the generator's stable site ids). Everything else (camps,
    /// fires, who stands where) is derived from campaign state. Also registers the sites' dialogue, and runs what a
    /// conversation asked for once it has closed. No War Sails types; registered for every campaign.
    /// </summary>
    public class WildernessBehavior : CampaignBehaviorBase
    {
        private sealed class Data
        {
            public Dictionary<string, double> Tolls = new Dictionary<string, double>();
            public Dictionary<string, double> Ruins = new Dictionary<string, double>();
        }

        private Data D = new Data();
        public static WildernessBehavior Instance { get; private set; }

        public WildernessBehavior()
        {
            Instance = this;
            WildSites.Reset();   // a new campaign: the sites look their owners up again (the cache held the last game's settlements)
            InnTravellers.Reset();
        }

        public bool TollPaidRecently(string site) => D.Tolls.TryGetValue(site, out double t) && CampaignTime.Now.ToHours - t < 24;
        public void TollPaid(string site) => D.Tolls[site] = CampaignTime.Now.ToHours;
        public bool RuinReady(string site, int days) => !D.Ruins.TryGetValue(site, out double t) || CampaignTime.Now.ToHours - t >= days * 24;
        public void RuinLooted(string site) => D.Ruins[site] = CampaignTime.Now.ToHours;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, WildDialogue.AddDialogs);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, dt => WildDialogue.AfterTalk());
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, PassNews);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, InnTravellers.Hourly);   // alive_inn_travellers
            CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, () => InnTravellers.LetAllGo(InnTravellers.SavingWhy));   // (DoNotMakeNewDecisions is saved)
        }

        /// <summary>Inns are where news travels (WILDERNESS_DESIGN 5.3): a party passing within 150 m of an inn or relay
        /// post trades news with it as if in its owner town (the knowledge layer's settlement exchange).</summary>
        private void PassNews()
        {
            if (!BattleSettings.Wilderness || !Knowledge.KnowledgeBehavior.Active || Knowledge.KnowledgeBehavior.Instance == null) return;
            string scene = Context.OpenWorldCampaignContext.Current?.Mission?.SceneName;
            if (scene == null) return;
            foreach (WildSite s in WildSites.All(scene))
            {
                if ((s.Kind != "inn" && s.Kind != "relay_post") || s.Market == null) continue;
                foreach (TaleWorlds.CampaignSystem.Party.MobileParty p in TaleWorlds.CampaignSystem.Party.MobileParty.All)
                {
                    if (!p.IsActive || p.CurrentSettlement != null || p.IsCurrentlyAtSea) continue;
                    if ((LivingWorld.MapToScene(p.Position.ToVec2()) - s.At).LengthSquared > 150f * 150f) continue;
                    Knowledge.KnowledgeBehavior.Instance.Exchange(p, s.Market);
                    NewsPassed++;
                }
            }
        }

        public static int NewsPassed { get; private set; }

        public override void SyncData(IDataStore dataStore)
        {
            string json = dataStore.IsSaving ? JsonConvert.SerializeObject(D) : null;
            dataStore.SyncData("cwe_wilderness", ref json);
            if (dataStore.IsLoading)
            {
                Instance = this;
                try { D = string.IsNullOrEmpty(json) ? new Data() : JsonConvert.DeserializeObject<Data>(json) ?? new Data(); }
                catch (Exception) { D = new Data(); }
            }
        }
    }
}
