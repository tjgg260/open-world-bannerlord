using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>What the world story keeps with the campaign. Plain data, saved as JSON: it refers to the world by string ids, so nothing here can
    /// dangle, and a save that carries it loads whether or not the switch is on.</summary>
    internal sealed class StoryData
    {
        public int NextEntry = 1;
        public List<ChronicleEntry> Entries = new List<ChronicleEntry>();
        /// <summary>The last month's small events (raids, musters): counted, read for a town's mood; not chronicled.</summary>
        public List<WorldEvent> Minor = new List<WorldEvent>();
        public List<Opening> Openings = new List<Opening>();
        /// <summary>"RulerDied" and "RulerDied:1084" -> how many.</summary>
        public Dictionary<string, int> Counts = new Dictionary<string, int>();
        public HashSet<string> Starving = new HashSet<string>();
        public Dictionary<string, bool> BellumSeen = new Dictionary<string, bool>();
        /// <summary>When things may next happen: "quest", "mood:town_V1", "dust:party" -> campaign hour.</summary>
        public Dictionary<string, double> Stamps = new Dictionary<string, double>();
        /// <summary>Realms known to exist: a new one nobody told us about is noticed daily (Kingdom.CreateKingdom alone fires no event).</summary>
        public HashSet<string> RealmsSeen = new HashSet<string>();

        // The claim layer's (world_story_claims).
        public int NextClaim = 1;
        public List<Claim> Claims = new List<Claim>();
        public RivalState Rival;
        /// <summary>Campaign hour the layer first ran, and what the map held then.</summary>
        public double StartHours;
        public int RealmsAtStart, RealmsMin, RealmsMax, PretendersMax;
        /// <summary>A slow gauge per realm, 0 to 100: what mood and the soak report read.</summary>
        public Dictionary<string, float> Tension = new Dictionary<string, float>();
        /// <summary>Campaign hours of each crisis: a pretender in the open, a ruler dead or deposed, a contested throne, a new realm.</summary>
        public List<double> Crises = new List<double>();
        public double FirstCrisis, LastCrisis;
        /// <summary>Realm id -> when peace recognised it; realm id -> when its ailing ruler's illness comes to a head.</summary>
        public Dictionary<string, double> Settled = new Dictionary<string, double>();
        public Dictionary<string, double> Ailing = new Dictionary<string, double>();

        /// <summary>R-126 phase 2 (world_quests_report): bandit parties the player was within sight of -> the campaign hour last seen (three days kept).</summary>
        public Dictionary<string, double> Seen = new Dictionary<string, double>();
    }

    /// <summary>
    /// The emergent story's spine (tools/design/WORLD_STORY.md, switch world_story): events from <see cref="IWorldEventSource"/>s come down to a
    /// queue; once an hour each is written into the <see cref="Chronicle"/>, spread by <see cref="WorldReach"/> and offered to the
    /// <see cref="ArisingDirector"/>. Registered whatever the switch says, because SyncData must keep the state: with the switch off every listener
    /// returns at once and the state rides along unread. It decides nothing about who rules: <see cref="Politics"/> does, or vanilla.
    /// </summary>
    public sealed class WorldStoryBehavior : CampaignBehaviorBase
    {
        public static bool On => BattleSettings.WorldStory;
        public static WorldStoryBehavior Instance { get; private set; }

        internal StoryData Data = new StoryData();
        private readonly ConcurrentQueue<WorldEvent> _queue = new ConcurrentQueue<WorldEvent>();
        private readonly NativeWorldEvents _native = new NativeWorldEvents();
        private readonly BellumWorldEvents _bellum = new BellumWorldEvents();
        private readonly NativePolitics _nativePolitics = new NativePolitics();
        private ClaimPolitics _claimPolitics;

        /// <summary>Counters for the tests: campaign days and hours that reached this behaviour, failures it caught.</summary>
        public int DailyTicks { get; private set; }
        public int HourlyTicks { get; private set; }
        public int Failures { get; private set; }

        public WorldStoryBehavior() => Instance = this;

        /// <summary>Who runs the politics: Bellum Civile when it is loaded and readable, else vanilla.</summary>
        internal IWorldPolitics Politics => _bellum.Available ? (IWorldPolitics)_bellum :
            ClaimLayer.On ? (IWorldPolitics)(_claimPolitics ?? (_claimPolitics = new ClaimPolitics(_nativePolitics))) : _nativePolitics;
        internal void NoteFailure() => Failures++;
        internal string SourcesNow => _bellum.Available ? "native + bellum" : "native";

        public override void RegisterEvents()
        {
            Instance = this;
            ArisingDirector.NewSession();   // R-126 phase 2: the pacing's clock starts with the session
            _native.Start(this, Emit);
            _bellum.Start(this, Emit);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourly);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDaily);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, WorldReach.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, ChronicleBook.AddMenu);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, ClaimTalk.AddDialogs);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, QuestReports.AddDialogs);
            CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, OnPlayerBattle);
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnEntered);
        }

        /// <summary>An event happened (any thread, any moment of a native action): queued, to be read at a quiet moment.</summary>
        internal void Emit(WorldEvent e)
        {
            if (On && e != null) _queue.Enqueue(e);
        }

        /// <summary>The queue now: what is told comes after the action that caused it has finished.</summary>
        internal void Drain()
        {
            while (_queue.TryDequeue(out WorldEvent e))
            {
                try
                {
                    Count(e.Kind.ToString(), e.Hours);
                    ChronicleEntry entry = Chronicle.Write(Data, e);
                    if (entry != null) WorldReach.Spread(e, entry);
                    ArisingDirector.OnEvent(Data, e);
                    if (ClaimLayer.On && !_bellum.Available) ClaimLayer.OnEvent(Data, e);
                }
                catch (Exception x)
                {
                    Failures++;
                    Log.Info($"world story: {e.Kind} not told: {x.GetType().Name}: {x.Message}");
                }
            }
        }

        private void Count(string key, double hours)
        {
            Data.Counts.TryGetValue(key, out int n);
            Data.Counts[key] = n + 1;
            string year = key + ":" + CampaignTime.Hours((float)hours).GetYear;
            Data.Counts.TryGetValue(year, out n);
            Data.Counts[year] = n + 1;
        }

        private void OnHourly()
        {
            if (!On) return;
            HourlyTicks++;
            try
            {
                Drain();
                WorldReach.Hourly(Data);
                ArisingDirector.Hourly(Data);   // R-126: causes near the player (world_quests; returns at once when off)
            }
            catch (Exception x)
            {
                Failures++;
                Log.Info($"world story: hourly: {x.GetType().Name}: {x.Message}");
            }
        }

        private void OnDaily()
        {
            if (!On) return;
            DailyTicks++;
            try
            {
                _native.DailyPoll();
                _bellum.DailyPoll();
                Drain();
                double now = CampaignTime.Now.ToHours;
                Data.Minor.RemoveAll(m => now - m.Hours > 30 * 24);
                if (ClaimLayer.On && !_bellum.Available)
                {
                    ClaimLayer.Daily(Data);
                    Drain();
                }
                ArisingDirector.Daily(Data);
            }
            catch (Exception x)
            {
                Failures++;
                Log.Info($"world story: daily: {x.GetType().Name}: {x.Message}");
            }
        }

        /// <summary>Tests: a campaign day's work now.</summary>
        internal void TestDaily() => OnDaily();

        private void OnEntered(MobileParty party, Settlement s, Hero hero)
        {
            if (!On || party != MobileParty.MainParty || s == null) return;
            try { WorldReach.OnPlayerEntered(Data, s); }
            catch (Exception x)
            {
                Failures++;
                Log.Info($"world story: entering {s.Name}: {x.GetType().Name}: {x.Message}");
            }
        }

        /// <summary>A fight of the player's over: who it was against, for the claims at war.</summary>
        private void OnPlayerBattle(TaleWorlds.CampaignSystem.MapEvents.MapEvent e)
        {
            if (!ClaimLayer.On || e == null || !e.IsPlayerMapEvent || e.WinningSide == TaleWorlds.Core.BattleSideEnum.None || e.WinningSide != e.PlayerSide) return;
            try { ClaimTalk.OnPlayerBattle(Data, e.GetMapEventSide(e.DefeatedSide)?.MapFaction, Hero.MainHero?.MapFaction, CampaignTime.Now.ToHours); }
            catch (Exception x)
            {
                Failures++;
                Log.Info($"world story: a battle's end: {x.GetType().Name}: {x.Message}");
            }
        }

        /// <summary>The state goes into the save whatever the switch says (nothing is lost by a session with it off); a state that cannot be read is
        /// dropped with one line, never a failed load.</summary>
        public override void SyncData(IDataStore dataStore)
        {
            const int Chunk = 8000;
            string json = null;
            int chunks = 0;
            if (dataStore.IsSaving)
            {
                Drain();
                json = JsonConvert.SerializeObject(Data);
                chunks = (json.Length + Chunk - 1) / Chunk;
            }
            dataStore.SyncData("cwe_worldstory_chunks", ref chunks);
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < chunks; i++)
            {
                string part = dataStore.IsSaving ? json.Substring(i * Chunk, Math.Min(Chunk, json.Length - i * Chunk)) : null;
                dataStore.SyncData("cwe_worldstory_" + i, ref part);
                if (dataStore.IsLoading) sb.Append(part);
            }
            if (!dataStore.IsLoading) return;
            Instance = this;
            try { Data = sb.Length == 0 ? new StoryData() : JsonConvert.DeserializeObject<StoryData>(sb.ToString()) ?? new StoryData(); }
            catch (Exception x)
            {
                Data = new StoryData();
                Log.Info($"world story: the saved chronicle could not be read, starting a new one: {x.GetType().Name}: {x.Message}");
            }
        }
    }
}
