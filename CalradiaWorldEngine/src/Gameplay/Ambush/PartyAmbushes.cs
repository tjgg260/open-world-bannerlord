using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>
    /// Terrain ambushes between parties (tools/design/LOOT_AND_AMBUSH.md 2; battle_settings ambush_parties: 0 off, 1 bandits on
    /// caravans and villagers, 2 = also calculating lords at war on enemy lords' hosts, two lords at most at once: Logic/AmbushRules). Needs ambushes.
    /// <list type="bullet">
    /// <item><b>Ground</b>: <see cref="AmbushSites.BuildRoads"/>, banks, defiles and blind bends on every road.</item>
    /// <item><b>Who waits for whom</b>: each campaign hour, a free bandit band (not a boss party, at least 4 men, not already the
    /// player's lurker) picks a caravan or villagers' party it outmatches within <see cref="Logic.AmbushPlan.TargetReach"/>, heading for a
    /// settlement; of the road sites near the quarry's way there (within <see cref="Logic.AmbushPlan.Corridor"/> of the line to its
    /// destination, at least <see cref="Logic.AmbushPlan.MinAhead"/> ahead), the one the band reaches first with <see cref="Logic.AmbushPlan.CoverHours"/> to
    /// spare before the quarry. It walks there (SetMoveGoToPoint), holds, its own decisions off, for up to
    /// <see cref="HoldHours"/>. At most <see cref="MaxPlans"/> at once.</item>
    /// <item><b>The spring</b>: the quarry passes within <see cref="SpringMetres"/> of the site (the closest point of its last
    /// step, so a fast tick cannot skip it): the battle starts there (native StartBattleAction), the quarry disorganized.
    /// <b>Seen first</b>: once the quarry is within <see cref="SpotFrom"/>, one roll (Detection.Chance over
    /// <see cref="SpotSeconds"/>: light, crouched men, the bank hiding them, the quarry leader's scouting); seen, the band is let
    /// go to its own decisions (native's chase or not), no surprise.</item>
    /// <item><b>Near the player</b>: the band's walkers (PartyPresence) crouch in cover along the bank as the player's own
    /// lurkers do (<see cref="Hiding"/>); the fight is shown in place by OpenWorldBattles like any battle near the player.</item>
    /// </list>
    /// Planning runs on the campaign's hourly tick and the spring on its tick, so both go on while the player rests. A band's
    /// decisions are given back before every save (DoNotMakeNewDecisions is saved).
    /// Not yet (the design's open points): whether native's simulation reads the disorganization (to check in the first run's
    /// results; if not, a small first-round bonus); fords, bridges and forest edges as ground.
    /// </summary>
    public class PartyAmbushes : MissionLogic
    {
        public static bool Enabled => Ambushes.Enabled && BattleSettings.AmbushParties > 0;
        public static PartyAmbushes Instance => Mission.Current?.GetMissionBehavior<PartyAmbushes>();

        public const int MaxPlans = 8;
        // (the choice's own numbers -- reach, corridor, minimum lead, cover time, strength edge, the spring's distance -- are in Logic/AmbushPlan.cs)
        public const float HoldHours = Logic.AmbushPlan.HoldHours, SpringMetres = Logic.AmbushPlan.SpringMetres, SpotFrom = 300f, SpotSeconds = 20f, InCoverMetres = 30f, GaveUpDays = 0.5f;

        public sealed class Plan
        {
            public MobileParty Band, Target;
            public AmbushSite Site;
            public CampaignTime Since;
            public bool Arrived, SpotRolled, Spotted;
            /// <summary>R-125 (ambush_lurks): its quarry was on a road route: its own position is then a chord's, up to 100 m off the road its men walk.</summary>
            public bool ByRoad;
            public float Closest = float.MaxValue, SpotChance;
            public Vec2 LastTarget = Vec2.Invalid;
            public readonly List<Agent> Hidden = new List<Agent>();
            public string Name => $"{Band?.Name} ({Band?.MemberRoster.TotalHealthyCount} men) for {Target?.Name} ({Target?.MemberRoster.TotalHealthyCount}) at road site {Site?.Id}";
        }

        private const string SavingWhy = "saving (a band's own decisions are saved)";
        private readonly List<Plan> _plans = new List<Plan>();
        private readonly Dictionary<MobileParty, CampaignTime> _rest = new Dictionary<MobileParty, CampaignTime>();
        private float _timer;

        // ---------------------------------------------------------------- what the tests read
        public IReadOnlyList<Plan> Plans => _plans;
        public int Planned { get; private set; }
        public int Sprung { get; private set; }
        public int SeenFirst { get; private set; }
        public int Released { get; private set; }
        public int HourlyPasses { get; private set; }
        public string LastPlan { get; private set; } = "";
        public string LastSpring { get; private set; } = "";
        public string LastLetGo { get; private set; } = "";
        /// <summary>The last sprung ambush: its battle, the band and its quarry, where (scene metres), and whether it was a surprise.</summary>
        public MapEvent LastEvent { get; private set; }
        public MobileParty LastBand { get; private set; }
        public MobileParty LastTarget { get; private set; }
        public Vec2 LastSpringAt { get; private set; } = Vec2.Invalid;
        public bool LastSurprise { get; private set; }
        public int LastHiddenShown { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            if (Campaign.Current == null) return;
            CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, () => LetAllGo(SavingWhy));
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, CampaignTick);
            if (Enabled) AmbushSites.BuildRoads(Mission.Scene, Mission.SceneName);
        }

        protected override void OnEndMission()
        {
            if (Campaign.Current != null)
            {
                CampaignEvents.OnBeforeSaveEvent.ClearListeners(this);
                CampaignEvents.HourlyTickEvent.ClearListeners(this);
                CampaignEvents.TickEvent.ClearListeners(this);
            }
            LetAllGo("the world closed");
            base.OnEndMission();
        }

        /// <summary>Is a party on a road route now? (It can under-report, and is off for a moment when it paths again: a no proves nothing.)</summary>
        private static bool OnRoad(MobileParty p) => CalradiaWorldEngine.Gameplay.Roads.RoadRouting.OnRoadRoute.Contains(p);

        /// <summary>A party's own way from here, in scene metres: where it is, then the corners of its path still ahead; null when it has none.</summary>
        private static List<Logic.Pt> PathOf(MobileParty p, Vec2 at)
        {
            NavigationPath path = p.Path;
            if (path == null || path.Size <= 0 || p.PathBegin < 0 || p.PathBegin >= path.Size) return null;
            var corners = new List<Logic.Pt>(path.Size - p.PathBegin);
            for (int i = p.PathBegin; i < path.Size; i++)
            {
                Vec2 c = LivingWorld.MapToScene(path.PathPoints[i]);
                corners.Add(new Logic.Pt(c.x, c.y));
            }
            return Logic.AmbushPlan.Ahead(new Logic.Pt(at.x, at.y), corners);
        }

        private static Vec2 SceneOf(MobileParty p) => LivingWorld.MapToScene(p.Position.ToVec2());

        private bool Resting(MobileParty p) => _rest.TryGetValue(p, out CampaignTime until) && until.IsFuture;

        /// <summary>What the level rules (Logic/AmbushRules) need to know of a party. As a quarry it must be heading for a settlement and not already a
        /// plan's target or resting; as a band, not already a plan's band, the lurker for the player, or resting.</summary>
        private Logic.Who WhoOf(MobileParty p, bool asQuarry, MobileParty lurker)
        {
            bool isLord = p.IsLordParty && p.LeaderHero != null && p != MobileParty.MainParty && p.LeaderHero.Clan != Clan.PlayerClan;
            return new Logic.Who
            {
                Kind = p.IsBanditBossParty ? Logic.PartyKind.BanditBoss : p.IsBandit ? Logic.PartyKind.Bandit : p.IsCaravan ? Logic.PartyKind.Caravan
                     : p.IsVillager ? Logic.PartyKind.Villager : isLord ? Logic.PartyKind.Lord : Logic.PartyKind.Other,
                Men = p.MemberRoster.TotalHealthyCount,
                Calculating = isLord ? p.LeaderHero.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Calculating) : 0,
                InArmy = p.Army != null,
                Besieging = p.SiegeEvent != null,
                OnQuest = p.IsCurrentlyUsedByAQuest,
                Held = p.Ai.DoNotMakeNewDecisions,
                Busy = p.MapEvent != null || p.CurrentSettlement != null || p.IsCurrentlyAtSea || p.MapFaction == null || Resting(p) ||
                       (asQuarry ? p.TargetSettlement == null || _plans.Any(pl => pl.Target == p) : p == lurker || _plans.Any(pl => pl.Band == p)),
            };
        }

        // ---------------------------------------------------------------- the plan, each campaign hour

        private void Hourly()
        {
            if (!Enabled || OpenWorldCampaignContext.Current == null) return;
            try
            {
                if (!AmbushSites.RoadsReady)
                {
                    if (Mission != null) AmbushSites.BuildRoads(Mission.Scene, Mission.SceneName);
                    if (!AmbushSites.RoadsReady) return;
                }
                HourlyPasses++;
                if (_plans.Count >= MaxPlans) return;
                float scale = LivingWorld.Scale;
                // Who lies in wait and who is waited for, by level, is Logic/AmbushRules (tested without the game): level 1 bandit bands on caravans and
                // villagers, level 2 also calculating lords on enemy lords' hosts (two lords at most at once).
                int level = BattleSettings.AmbushParties;
                MobileParty lurker = Ambushes.Instance?.Lurking?.Party;
                var quarries = MobileParty.All
                    .Where(t => t.IsActive && Logic.AmbushRules.CanBeQuarry(level, WhoOf(t, true, lurker)))
                    .Select(t => (Party: t, At: SceneOf(t), To: LivingWorld.MapToScene(t.TargetSettlement.Position.ToVec2())))
                    .ToList();
                if (quarries.Count == 0) return;
                var bands = MobileParty.All
                    .Where(p => p.IsActive && Logic.AmbushRules.CanLieInWait(level, WhoOf(p, false, lurker)))
                    .OrderBy(_ => MBRandom.RandomFloat)
                    .ToList();
                int lordPlans = _plans.Count(pl => pl.Band.IsLordParty);
                var roadPts = AmbushSites.Roads.Select(s => new Logic.Pt(s.At.x, s.At.y)).ToList();
                var roadCover = AmbushSites.Roads.Select(s => { Vec2 o = s.Off(15f); return new Logic.Pt(o.x, o.y); }).ToList();
                // R-125 (ambush_lurks): the sites on the way each really takes, by its own path's corners (a road's, when it keeps to the roads), once an hour.
                Dictionary<MobileParty, List<(int Site, float Along)>> ways = null;
                if (BattleSettings.AmbushLurks)
                {
                    ways = new Dictionary<MobileParty, List<(int Site, float Along)>>();
                    foreach (var q in quarries)
                    {
                        List<Logic.Pt> path = PathOf(q.Party, q.At);
                        if (path != null) ways[q.Party] = Logic.AmbushPlan.OnWay(path, roadPts, OnRoad(q.Party) ? Logic.AmbushPlan.OnRoadMetres : Logic.AmbushPlan.OnPathMetres);
                    }
                }
                foreach (MobileParty band in bands)
                {
                    if (_plans.Count >= MaxPlans) break;
                    bool lord = band.IsLordParty;
                    if (lord && !Logic.AmbushRules.LordSlotFree(lordPlans)) continue;
                    Vec2 b = SceneOf(band);
                    float bandMph = Logic.AmbushPlan.MetresPerHour(band.Speed, scale);
                    // The choice is the plain-number rule in Logic/AmbushPlan.cs (tested without the game by tools/unittests/RuleTests).
                    var eligible = quarries.Where(q => band.MapFaction.IsAtWarWith(q.Party.MapFaction) && !_plans.Any(pl => pl.Target == q.Party)).ToList();
                    var qs = eligible.Select(q => new Logic.AmbushPlan.Quarry
                    {
                        At = new Logic.Pt(q.At.x, q.At.y), To = new Logic.Pt(q.To.x, q.To.y),
                        Mph = Logic.AmbushPlan.MetresPerHour(q.Party.Speed, scale), Strength = Hideouts.HideoutNative.Strength(q.Party),
                        Way = ways != null && ways.TryGetValue(q.Party, out var way) ? way : null,
                    }).ToList();
                    Logic.AmbushPlan.Choice? pick = Logic.AmbushPlan.Choose(new Logic.Pt(b.x, b.y), bandMph, Hideouts.HideoutNative.Strength(band), qs, roadPts, roadCover, HoldHours - Logic.AmbushPlan.SpareHours);
                    if (pick.HasValue)
                    {
                        Begin(band, eligible[pick.Value.Quarry].Party, AmbushSites.Roads[pick.Value.Site], pick.Value.Hours);
                        if (lord) lordPlans++;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"party ambushes: the hourly plan failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private void Begin(MobileParty band, MobileParty quarry, AmbushSite site, float bandHours)
        {
            var pl = new Plan { Band = band, Target = quarry, Site = site, Since = CampaignTime.Now };
            _plans.Add(pl);
            band.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(site.Off(15f)), true), MobileParty.NavigationType.Default);
            band.Ai.SetDoNotMakeNewDecisions(true);
            Planned++;
            float quarryAway = (SceneOf(quarry) - site.At).Length;
            LastPlan = $"{pl.Name}: {(site.Defile ? "a defile" : site.Relief >= AmbushSites.MinRelief ? $"a {site.Relief:F0} m bank" : $"a {site.Bend:F0}-degree blind bend")}, " +
                       $"the band {bandHours:F1} h from cover, the quarry {quarryAway:F0} m off{(BattleSettings.AmbushLurks ? $" ({(OnRoad(quarry) ? "on a road" : "off the roads")}, {Logic.AmbushPlan.MetresPerHour(quarry.Speed, LivingWorld.Scale):F0} m an hour; the band {Logic.AmbushPlan.MetresPerHour(band.Speed, LivingWorld.Scale):F0})" : "")}, bound for {quarry.TargetSettlement?.Name}";
            Log.Info("party ambushes: lies in wait -- " + LastPlan);
        }

        // ---------------------------------------------------------------- the wait and the spring, each campaign tick

        private void CampaignTick(float dt)
        {
            if (_plans.Count == 0) return;
            try
            {
                for (int i = _plans.Count - 1; i >= 0; i--)
                {
                    if (i >= _plans.Count) continue;
                    TickPlan(_plans[i]);
                }
            }
            catch (Exception e)
            {
                Log.Info($"party ambushes: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private void TickPlan(Plan pl)
        {
            MobileParty band = pl.Band, quarry = pl.Target;
            if (!Enabled) { LetGo(pl, "switched off"); return; }
            if (!band.IsActive || band.MapEvent != null || band.MemberRoster.TotalHealthyCount == 0) { LetGo(pl, "the band is gone or fighting"); return; }
            if (band.IsLordParty && (band.Army != null || band.SiegeEvent != null)) { LetGo(pl, "the lord was called to an army or a siege"); return; }
            if (!quarry.IsActive || quarry.MapEvent != null || quarry.CurrentSettlement != null) { LetGo(pl, "the quarry is gone, fighting or inside a settlement"); return; }
            if ((CampaignTime.Now - pl.Since).ToHours > HoldHours) { LetGo(pl, $"waited {HoldHours:F0} hours"); return; }
            Vec2 at = SceneOf(band), q = SceneOf(quarry);
            float toSite = (q - pl.Site.At).Length;
            // R-125 (ambush_lurks): the men the player sees are put back on the road, so when they are shown the road is where the quarry is; unshown, its
            // position is a chord's and a road's site is sprung within the reach it was chosen by.
            float spring = SpringMetres;
            if (BattleSettings.AmbushLurks && (pl.ByRoad |= OnRoad(quarry)))
            {
                Vec2 snap = CalradiaWorldEngine.Gameplay.Party.PartyPresence.Instance?.RoadSnapOf(quarry) ?? Vec2.Zero;
                if (snap.IsNonZero()) { q += snap; toSite = (q - pl.Site.At).Length; }
                else spring = Logic.AmbushPlan.OnRoadMetres;
            }
            float passed = pl.LastTarget.IsValid ? Logic.AmbushPlan.PassedWithin(new Logic.Pt(pl.LastTarget.x, pl.LastTarget.y), new Logic.Pt(q.x, q.y), new Logic.Pt(pl.Site.At.x, pl.Site.At.y)) : toSite;
            pl.LastTarget = q;
            if (!pl.Arrived && (at - pl.Site.Off(15f)).Length < InCoverMetres)
            {
                pl.Arrived = true;
                band.SetMoveModeHold();
                Log.Info($"party ambushes: in cover -- {pl.Name}; the quarry {toSite:F0} m off");
            }
            if (pl.Arrived && !pl.SpotRolled && toSite < SpotFrom)
            {
                pl.SpotRolled = true;
                float scouting = 0f;
                try { scouting = quarry.LeaderHero?.GetSkillValue(DefaultSkills.Scouting) ?? 0f; } catch (Exception) { }
                bool hiddenByBank = pl.Site.Relief >= AmbushSites.MinRelief;
                float c = Detection.Chance(150f, Detection.Light(), !hiddenByBank, true, false, band.MemberRoster.TotalHealthyCount, scouting, false);
                pl.SpotChance = 1f - (float)Math.Pow(1.0 - c, SpotSeconds);
                if (MBRandom.RandomFloat < pl.SpotChance)
                {
                    pl.Spotted = true;
                    SeenFirst++;
                    LetGo(pl, $"seen first by the quarry ({pl.SpotChance:P0}: {(hiddenByBank ? "behind a bank" : "a bend, in the open")}, light {Detection.Light():F2}, scouting {scouting:F0})");
                    return;
                }
            }
            if (passed < spring)
            {
                if (pl.Arrived) Spring(pl);
                else LetGo(pl, $"the quarry came by before the band was in cover ({(at - pl.Site.Off(15f)).Length:F0} m short)");
                return;
            }
            pl.Closest = Math.Min(pl.Closest, toSite);
            if (toSite > pl.Closest + 400f) LetGo(pl, $"the quarry went another way (came within {pl.Closest:F0} m)");
        }

        private void Spring(Plan pl)
        {
            _plans.Remove(pl);
            int shown = pl.Hidden.Count(a => a.IsActive());
            Hiding.UnhideAll(pl.Hidden);
            Audio.ActionSounds.AmbushSprings(pl.Hidden);   // (action_sounds, D108: the band's shout)
            MobileParty band = pl.Band, quarry = pl.Target;
            band.Ai.SetDoNotMakeNewDecisions(false);
            _rest[band] = CampaignTime.DaysFromNow(1f);
            _rest[quarry] = CampaignTime.DaysFromNow(1f);
            bool surprise = !pl.Spotted;
            if (surprise) quarry.SetDisorganized(true);
            try
            {
                StartBattleAction.Apply(band.Party, quarry.Party);
            }
            catch (Exception e)
            {
                Log.Info($"party ambushes: {pl.Name} -- the battle failed to start: {e.GetType().Name}: {e.Message}");
                return;
            }
            Sprung++;
            LastEvent = band.MapEvent;
            LastBand = band;
            LastTarget = quarry;
            LastSpringAt = pl.Site.At;
            LastSurprise = surprise;
            LastHiddenShown = shown;
            LastSpring = $"{pl.Name} sprang ({(surprise ? "surprise: the quarry disorganized" : "no surprise")}), {(CampaignTime.Now - pl.Since).ToHours:F1} h after it was planned; " +
                         $"battle {(LastEvent != null ? "started" : "NOT started")}; {shown} men were hidden in view";
            Log.Info("party ambushes: " + LastSpring);
        }

        private void LetGo(Plan pl, string why)
        {
            _plans.Remove(pl);
            Hiding.UnhideAll(pl.Hidden);
            if (pl.Band.IsActive) pl.Band.Ai.SetDoNotMakeNewDecisions(false);
            if (why != SavingWhy) _rest[pl.Band] = CampaignTime.DaysFromNow(GaveUpDays);   // (a save's let-go is no reason to sit out)
            Released++;
            LastLetGo = $"{pl.Name}: {why}";
            Log.Info("party ambushes: let go -- " + LastLetGo);
        }

        private void LetAllGo(string why)
        {
            foreach (Plan pl in _plans.ToList()) LetGo(pl, why);
        }

        // ---------------------------------------------------------------- near the player: the men in cover

        public override void OnMissionTick(float dt)
        {
            if (_plans.Count == 0 || (_timer -= dt) > 0f) return;
            _timer = 1f;
            try
            {
                Party.PartyPresence pp = Party.PartyPresence.Instance;
                if (pp == null) return;
                foreach (Plan pl in _plans)
                {
                    pl.Hidden.RemoveAll(a => !a.IsActive());
                    if (!pl.Arrived) continue;
                    var men = pp.MenOf(pl.Band).ToList();
                    int i = 0;
                    foreach (Agent a in men)
                    {
                        if (!pl.Hidden.Contains(a))
                        {
                            float off = 10f + (i % 3) * 8f, along = ((i / 3) - men.Count / 6f) * 6f;
                            if (Hiding.Hide(a, pl.Site.Off(off, along))) pl.Hidden.Add(a);
                        }
                        i++;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Info($"party ambushes: hiding failed: {e.GetType().Name}: {e.Message}");
                _timer = 10f;
            }
        }
    }
}
