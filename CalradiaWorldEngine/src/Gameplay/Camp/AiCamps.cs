using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// The lords' hosts make camp at night (WISHLIST_WORLD 6f; battle_settings camp_ai). Native's lords march round the clock. Near the
    /// player -- where the camp can be seen, within <see cref="HoldUnits"/> map units -- a lord's party (or army) on a journey (to a
    /// settlement or a point, or escorting) halts at nightfall (<see cref="Weather.Darkness.IsDark"/>, the sun's own dusk), at most
    /// <see cref="MaxHeld"/> at a time, and goes on at dawn or after twelve hours; a party in a fight, a siege, a chase or a raid, or in
    /// a settlement, is left alone. Its own decisions stop only while it is held, and the hold is saved (a load never leaves a lord frozen:
    /// anyone held and forgotten is let go on the first hour). The camp is drawn where the party stands, in view of the player's
    /// side: tents of the lord's culture (one to a dozen men, to six), a fire and a cooking pot, laid out of the player's sight and
    /// packed when the lord rides (the same props as the player's camp, <see cref="PlayerCamp"/>).
    /// </summary>
    public class AiCampsBehavior : CampaignBehaviorBase
    {
        public const float HoldUnits = 25f;
        public const int MaxHeld = 6;
        public const double HoldHours = 12.0;
        /// <summary>camp_march_day: a safety cap on a hold (a night and a rest day); the sun ends it first.</summary>
        public const double MarchDayHoldCap = 40.0;

        private static readonly Dictionary<string, double> Held = new Dictionary<string, double>();   // party id -> the hour the hold ends
        /// <summary>The ids of the parties held in camp now. Read by AiCamps.Sites and by the fieldcraft lane (cold fires where a held
        /// host was let go, 11-13): keep it public and its meaning stable.</summary>
        public static IReadOnlyCollection<string> HeldIds => Held.Keys.ToList();
        public static int Halts { get; private set; }
        public static string LastEvent { get; private set; } = "";

        public AiCampsBehavior() { Held.Clear(); }   // (a new campaign or a load: no holds from the last one)

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
        }

        public override void SyncData(IDataStore dataStore)
        {
            string json = null;
            if (dataStore.IsSaving) json = JsonConvert.SerializeObject(Held);
            dataStore.SyncData("cwe_ai_camps_v1", ref json);
            if (!dataStore.IsLoading || string.IsNullOrEmpty(json)) return;
            try
            {
                Held.Clear();
                foreach (var kv in JsonConvert.DeserializeObject<Dictionary<string, double>>(json) ?? new Dictionary<string, double>()) Held[kv.Key] = kv.Value;
            }
            catch (Exception) { Held.Clear(); }
        }

        public static bool IsHeld(MobileParty p) => p != null && Held.ContainsKey(p.StringId);

        /// <summary>Tests: the hour's decisions now.</summary>
        internal static void RunNow() => Hourly();

        /// <summary>The hour's decisions. With party_camp a host halts from early evening, so its camp is up before dark, and a caravan makes camp too.</summary>
        private static void Hourly()
        {
            if (Campaign.Current == null || MobileParty.MainParty == null) return;
            double now = CampaignTime.Now.ToHours;
            bool pitch = BattleSettings.PartyCamp;
            bool dark = Weather.Darkness.IsDark || (pitch && Routines.RoutineClock.Known && Routines.RoutineClock.Phase == Routines.DayPhase.Evening);
            // R-111 step 1 (camp_march_day): the camp follows R-89's march day: pitched an hour before dark by the sun, struck when the sun
            // is up, kept all day on a rest day (MarchDay.InCamp: the window the campaign halts a host in, so the camp seen is the halt).
            bool byDay = BattleSettings.CampMarchDay;
            bool sunDark = false;
            float toDark = 0f;
            if (byDay) toDark = Party.MarchCampaign.HoursToDarkNow(out sunDark);
            bool nightNow = byDay && Party.MarchDay.InCamp(sunDark, toDark, false, false);
            bool InCampNow(MobileParty x) => byDay ? Party.MarchDay.InCamp(sunDark, toDark, Party.MarchCampaign.RestingToday(x), false) : dark;
            if (byDay) dark = nightNow;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            // Let go: dawn, twelve hours, a fight, a party gone, the player far away, or the feature off.
            foreach (var kv in Held.ToList())
            {
                MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == kv.Key);
                bool done = p == null || !p.IsActive || !BattleSettings.CampAi || !InCampNow(p) || now >= kv.Value || p.MapEvent != null || p.CurrentSettlement != null || p.SiegeEvent != null ||
                            (p.Position.ToVec2() - me).Length > HoldUnits * 2.5f ||
                            MobileParty.All.Any(x => x != p && x.IsActive && x.MapFaction != null && p.MapFaction != null && x.MapFaction.IsAtWarWith(p.MapFaction) &&
                                                     x.MemberRoster.TotalHealthyCount > 0 && (x.Position.ToVec2() - p.Position.ToVec2()).LengthSquared < 36f);   // (a held lord cannot flee: an enemy near ends the halt)
                if (!done) continue;
                Held.Remove(kv.Key);
                if (p != null && p.IsActive) { try { p.Ai.SetDoNotMakeNewDecisions(false); p.Ai.RethinkAtNextHourlyTick = true; } catch (Exception) { } }
            }
            if (!BattleSettings.CampAi || !dark || Held.Count >= MaxHeld || MobileParty.MainParty.MapEvent != null) return;
            foreach (MobileParty p in MobileParty.All
                .Where(x => x != MobileParty.MainParty && x.IsActive && ((x.IsLordParty && x.LeaderHero != null && x.MemberRoster.TotalHealthyCount >= 20) || (pitch && x.IsCaravan && x.MemberRoster.TotalHealthyCount >= 5)) &&
                            x.MapEvent == null && x.CurrentSettlement == null && x.SiegeEvent == null &&
                            !x.IsCurrentlyAtSea && (x.Army == null || x.Army.LeaderParty == x) && !x.Ai.DoNotMakeNewDecisions &&
                            (x.Position.ToVec2() - me).Length < HoldUnits && !Held.ContainsKey(x.StringId) &&
                            (x.DefaultBehavior == AiBehavior.GoToSettlement || x.DefaultBehavior == AiBehavior.GoToPoint || x.DefaultBehavior == AiBehavior.EscortParty) &&
                            x.TargetParty == null)
                .OrderBy(x => (x.Position.ToVec2() - me).LengthSquared).Take(MaxHeld - Held.Count).ToList())
            {
                try
                {
                    p.SetMoveModeHold();
                    p.Ai.SetDoNotMakeNewDecisions(true);
                    Held[p.StringId] = now + (byDay ? MarchDayHoldCap : pitch ? HoldHours + 3.0 : HoldHours);   // (from evening to dawn is more than twelve hours; by the march day the sun lets go, a rest day included)
                    Halts++;
                    LastEvent = $"{p.Name} halts for the night ({p.MemberRoster.TotalHealthyCount} men)";
                    Log.Info("camp: " + LastEvent);
                }
                catch (Exception e) { Log.Info($"camp: a halt not made: {e.GetType().Name}: {e.Message}"); }
            }
        }
    }

    /// <summary>The held lords' camps in the world (camp_ai): tents, a fire, a pot where each stands. See <see cref="AiCampsBehavior"/>.
    /// With party_camp, a proper one (AiCamps.Sites.cs).</summary>
    public partial class AiCamps : MissionLogic
    {
        public const float ShowMetres = 320f, KeepMetres = 520f, Every = 3f;

        private sealed class Camp
        {
            public MobileParty Party;
            public Vec2 At;
            public readonly List<GameEntity> Props = new List<GameEntity>();
        }

        private readonly Dictionary<string, Camp> _camps = new Dictionary<string, Camp>();
        private float _timer = 3f;

        public static AiCamps Instance => Mission.Current?.GetMissionBehavior<AiCamps>();
        public int Standing => _camps.Count(c => c.Value.Props.Count > 0) + _sites.Count(s => s.Value.Placed.Count > 0);
        public int Props => _camps.Values.Sum(c => c.Props.Count) + _sites.Values.Sum(s => s.Placed.Count);
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => PackAll();

        public override void OnMissionTick(float dt)
        {
            _now += dt;
            if (_sites.Count > 0) PlaceSome();
            if ((_timer -= dt) > 0f) return;
            _timer = BattleSettings.PartyCamp || VisitsOn ? SiteEvery : Every;
            try
            {
                if (BattleSettings.PartyCamp) UpdateSites();
                else
                {
                    if (_sites.Count > 0 && !VisitsOn) PackSites();
                    Update();
                    if (VisitsOn) UpdateSites();   // (visits and musters only: the old camp keeps the nights)
                }
            }
            catch (Exception e)
            {
                Log.Info($"ai camps: {e.GetType().Name}: {e.Message}");
                _timer = 30f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            Party.PartyPresence presence = Party.PartyPresence.Instance;
            if (me == null || presence == null || !BattleSettings.CampAi) { PackAll(); return; }
            Vec2 here = me.Position.AsVec2;
            var held = new HashSet<string>(AiCampsBehavior.HeldIds);
            // Packed: the lord rides, or is far.
            foreach (string id in _camps.Keys.ToList())
            {
                Camp c = _camps[id];
                if (!held.Contains(id) || (c.At - here).Length > KeepMetres) { Pack(c); _camps.Remove(id); }
            }
            foreach (string id in held)
            {
                if (_camps.ContainsKey(id)) continue;
                MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == id);
                if (p == null) continue;
                var men = presence.MenOf(p).ToList();
                if (men.Count < 4) continue;
                Vec2 c0 = Vec2.Zero;
                foreach (Agent a in men) c0 += a.Position.AsVec2;
                c0 = c0 * (1f / men.Count);
                if ((c0 - here).Length > ShowMetres) continue;
                Vec3 ground = new Vec3(c0.x, c0.y, Mission.Scene.GetTerrainHeight(c0, true));
                if (!Alive.AlivePeople.Hidden(ground)) continue;   // laid out of sight
                var camp = new Camp { Party = p, At = c0 };
                Lay(camp, men.Count, p.LeaderHero?.Culture?.StringId);
                _camps[id] = camp;
                Log.Info($"ai camps: {p.Name} camps at ({c0.x:F0},{c0.y:F0}): {camp.Props.Count} props for {men.Count} men shown");
            }
        }

        private void Lay(Camp camp, int men, string culture)
        {
            string[] tents = PlayerCamp.TentsOf(culture);
            var rng = new Random((int)(camp.At.x * 7 + camp.At.y * 13));
            int tentCount = tents.Length == 0 ? 0 : Math.Min(6, (men + 11) / 12);
            Place(camp, "burning_campfire", camp.At + new Vec2(2.5f, 1.5f), 0f);
            Place(camp, "cooking_pot", camp.At + new Vec2(3.7f, 1.9f), 0f);
            for (int i = 0; i < tentCount; i++)
            {
                float a = i * MathF.TwoPI / tentCount + (float)rng.NextDouble() * 0.2f;
                float r = 10f + 3f * (i % 2);
                Vec2 at = camp.At + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                if (Slope(at) > 14f) continue;
                Place(camp, tents[rng.Next(tents.Length)], at, a + MathF.PI);
            }
        }

        private static float Slope(Vec2 at)
        {
            Vec3 n = Mission.Current.Scene.GetNormalAt(at);
            return MathF.Acos(MathF.Clamp(n.z, -1f, 1f)) * 180f / MathF.PI;
        }

        private static void Place(Camp camp, string prefab, Vec2 at, float yaw)
        {
            try
            {
                if (!GameEntity.PrefabExists(prefab)) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(yaw);
                f.origin = new Vec3(at.x, at.y, Mission.Current.Scene.GetTerrainHeight(at, true));
                GameEntity e = GameEntity.Instantiate(Mission.Current.Scene, prefab, f, true);
                if (e != null) { camp.Props.Add(e); World.ProbeTiles.Place(e, prefab); if (PopIn.PopLog.On) PopIn.PopLog.Entity("camp", true, e, 3f, 0f); }
            }
            catch (Exception ex) { Log.Info($"ai camps: {prefab} not placed: {ex.Message}"); }
        }

        private static void Pack(Camp c)
        {
            foreach (GameEntity e in c.Props) { World.ProbeTiles.Unplace(e); if (PopIn.PopLog.On) PopIn.PopLog.Entity("camp", false, e, 3f, 0f); try { e.Remove(0); } catch (Exception) { } }
            c.Props.Clear();
        }

        private void PackAll()
        {
            foreach (Camp c in _camps.Values) Pack(c);
            _camps.Clear();
            PackSites();
        }
    }
}
