using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;

namespace CalradiaWorldEngine.Gameplay.Society
{
    /// <summary>
    /// What society knows and remembers about the player (WISHLIST_SOCIETY_WAR.md sections 3, 4, 6, 10), saved with the
    /// campaign as one JSON string in chunks (a save entry's length is 16 bits: TravelFamiliarityBehavior's pattern):
    /// <list type="bullet">
    /// <item>the clans whose arms the player has learned, and the heroes introduced to them (section 10);</item>
    /// <item>regional repute per settlement -- deeds done near it (battles won, crimes), on top of the visits and hours
    /// TravelFamiliarityBehavior already keeps (section 3);</item>
    /// <item>sightings of the player per realm -- where and when someone of that realm last recognised them; the
    /// realm's bounty hunters ride there (section 4);</item>
    /// <item>bounties per realm and the bounty hunters' party (section 4).</item>
    /// </list>
    /// The dialogue lines of the arrest (<see cref="LawLogic"/>) and the parley (<see cref="Parley"/>) are added here at
    /// session launch; their conditions are false unless those switches are on and the moment is theirs.
    /// </summary>
    public sealed class SocietyBehavior : CampaignBehaviorBase
    {
        public static SocietyBehavior Instance { get; private set; }

        public sealed class Sighting
        {
            public float X, Y;   // scene metres
            public float Day;
            public string Settlement, By;
        }

        public sealed class Bounty
        {
            public int Gold;
            public string HunterParty;
            public float LastSpawnDay = -100f;
        }

        public sealed class Data
        {
            public HashSet<string> KnownClans = new HashSet<string>();
            public HashSet<string> Introduced = new HashSet<string>();
            /// <summary>settlement id -> repute from deeds near it (decays 2 % a day).</summary>
            public Dictionary<string, float> Repute = new Dictionary<string, float>();
            /// <summary>realm (faction) id -> the last sighting of the player by someone of that realm.</summary>
            public Dictionary<string, Sighting> Sightings = new Dictionary<string, Sighting>();
            public Dictionary<string, Bounty> Bounties = new Dictionary<string, Bounty>();
            /// <summary>outlaw_patrols: patrol party id -> the game hour its chase ends; realm id -> the hour it leaves the player be until.</summary>
            public Dictionary<string, double> PatrolChase = new Dictionary<string, double>();
            public Dictionary<string, double> PatrolQuiet = new Dictionary<string, double>();
        }

        public Data D = new Data();

        public SocietyBehavior()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, OnPlayerBattleEnd);
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            LawLogic.AddDialogs(starter);
            Parley.AddDialogs(starter);
            OutlawPatrols.AddDialogs(starter);
            GreetNames.AddDialogs(starter);
        }

        private void OnDailyTick()
        {
            foreach (string k in D.Repute.Keys.ToList())
            {
                D.Repute[k] *= 0.98f;
                if (Math.Abs(D.Repute[k]) < 0.05f) D.Repute.Remove(k);
            }
            if (BattleSettings.SocietyLaw) Bounties.DailyTick(this);
        }

        private void OnHourlyTick()
        {
            if (BattleSettings.SocietyLaw || D.Bounties.Count > 0) Bounties.HourlyTick(this);   // (hunters already out are lifted even with the switch off)
            if (BattleSettings.OutlawPatrols || D.PatrolChase.Count > 0) OutlawPatrols.Hourly(this);   // (a patrol on a chase is released even with the switch off)
        }

        /// <summary>A battle the player fought: repute where it happened (a win counts more than a loss).</summary>
        private void OnPlayerBattleEnd(TaleWorlds.CampaignSystem.MapEvents.MapEvent ev)
        {
            try
            {
                var s = TaleWorlds.CampaignSystem.Settlements.Settlement.All
                    .Where(x => x.IsTown || x.IsCastle || x.IsVillage)
                    .OrderBy(x => (x.Position.ToVec2() - ev.Position.ToVec2()).LengthSquared).FirstOrDefault();
                if (s != null) AddRepute(s.StringId, ev.WinningSide == ev.PlayerSide ? 3f : 1f);
            }
            catch (Exception) { }
        }

        public void AddRepute(string settlementId, float amount)
        {
            if (settlementId == null) return;
            D.Repute.TryGetValue(settlementId, out float r);
            D.Repute[settlementId] = Math.Min(50f, r + amount);
        }

        public float ReputeAt(string settlementId) => settlementId != null && D.Repute.TryGetValue(settlementId, out float r) ? r : 0f;

        public void NoteSighting(IFaction realm, TaleWorlds.Library.Vec2 scene, string settlementId, string by)
        {
            if (realm == null) return;
            D.Sightings[realm.StringId] = new Sighting { X = scene.x, Y = scene.y, Day = (float)CampaignTime.Now.ToDays, Settlement = settlementId, By = by };
        }

        public override void SyncData(IDataStore dataStore)
        {
            const int Chunk = 8000;
            string json = null;
            int chunks = 0;
            if (dataStore.IsSaving)
            {
                json = JsonConvert.SerializeObject(D);
                chunks = (json.Length + Chunk - 1) / Chunk;
            }
            dataStore.SyncData("cwe_society_v1_chunks", ref chunks);
            if (chunks <= 0) return;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < chunks; i++)
            {
                string part = dataStore.IsSaving ? json.Substring(i * Chunk, Math.Min(Chunk, json.Length - i * Chunk)) : null;
                dataStore.SyncData("cwe_society_v1_" + i, ref part);
                if (dataStore.IsLoading) sb.Append(part);
            }
            if (!dataStore.IsLoading) return;
            try
            {
                D = JsonConvert.DeserializeObject<Data>(sb.ToString()) ?? new Data();
            }
            catch (Exception e)
            {
                Log.Info($"society: the saved state would not read ({e.Message}) -- starting afresh");
                D = new Data();
            }
        }
    }
}
