using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Ambush
{
    /// <summary>
    /// Ambushes on the roads, both ways (ROADS_DESIGN 7.3 / roadmap R6c; WISHLIST_SOCIETY_WAR 7; battle_settings
    /// ambushes, off by default until the smoke test). Nothing native is a field ambush; every piece is a native lever:
    /// <list type="bullet">
    /// <item><b>Bandits lie in wait</b> (<see cref="AmbushPatches"/> already sends bandit patrols to their hideout's
    /// road sites): a bandit party near a site with the player coming is parked at it (SetMoveGoToPoint, then
    /// SetMoveModeHold + SetDoNotMakeNewDecisions, released after <see cref="WaitHours"/> or when the player is gone);
    /// its walkers (PartyPresence) crouch at the cover edge, holding their attack. The player walking within
    /// <see cref="SpringMetres"/> of one springs it: the bandits attack (EncounterManager.StartPartyEncounter, their
    /// talk skipped), the player's party is disorganized (native -20% starting morale) and the men near the first
    /// contact take the surprise (<see cref="Shock"/>). Spotted first (<see cref="Detection"/>: the player, the column,
    /// the scouts, light, line of sight), the warning comes and the surprise is lost.</item>
    /// <item><b>The player's ambush</b>: the ambush key (battle_settings ambush_key, O) has the column take cover where
    /// the player stands facing the road -- crouched, holding their attack, a concealment grade from the kill zone 40 m
    /// ahead. A party at war walking into the kill zone (or within <see cref="TriggerMetres"/> of a hidden man) springs
    /// it, as does the key again; the target is disorganized and its men near the contact are shocked, the player's men
    /// stand and the in-place fight (OpenWorldBattles) starts where everyone is. If the target spots the hidden men first,
    /// it springs with no surprise.</item>
    /// <item><b>Sites are dressed</b> near the player: a broken cart, crates, a cold bonfire.</item>
    /// </list>
    /// Only parties at war: an ambush is never a way to start a war (that stays native hostility).
    /// </summary>
    public class Ambushes : MissionLogic
    {
        public static bool Enabled => BattleSettings.Ambushes;
        public static Ambushes Instance => Mission.Current?.GetMissionBehavior<Ambushes>();

        public const float WaitHours = 12f, SpringMetres = 30f, TriggerMetres = 35f, KillZoneMetres = 40f, LureMetres = 900f, DressMetres = 450f;

        public sealed class Lurk
        {
            public MobileParty Party;
            public AmbushSite Site;
            public CampaignTime Since;
            public bool Arrived, Spotted, Cued;
            public readonly List<Agent> Hidden = new List<Agent>();
            /// <summary>ambush_lure_ahead: the reach it was lured at (0: the old 900 m rule), and the nearest the player came.</summary>
            public float Reach, Closest = float.MaxValue;
        }

        private Lurk _lurk;
        private readonly Shock _shock = new Shock();
        private Vec2 _contact = Vec2.Invalid;
        private Team _victims, _ambushers;
        private float _shockWait = -1f;
        private bool _playerHidden;
        private Vec2 _killZone;
        private MobileParty _target;
        private readonly List<Agent> _mine = new List<Agent>();
        private readonly Dictionary<int, List<GameEntity>> _dressed = new Dictionary<int, List<GameEntity>>();
        private float _t, _timer;
        /// <summary>The party of the last ambush sprung (either way), and when: its fight is the ambush's, not a parley's.</summary>
        private MobileParty _sprung;
        private float _sprungAt = -1000f;

        /// <summary>Whether this party's encounter with the player was just started by an ambush (Gameplay/Society's
        /// parley leaves it to the fight: no stand-off in an ambush).</summary>
        public bool JustSprang(MobileParty p) => p != null && p == _sprung && _t - _sprungAt < 60f;
        private InputKey _key = InputKey.O;

        // ---------------------------------------------------------------- what the tests read
        public Lurk Lurking => _lurk;
        public bool PlayerHidden => _playerHidden;
        public int HiddenMine => _mine.Count(a => a.IsActive());
        public string LastConcealment { get; private set; } = "";
        public float LastConcealmentChance { get; private set; }
        public int Lures { get; private set; }
        public int Releases { get; private set; }
        public int BanditAmbushes { get; private set; }
        public int PlayerAmbushes { get; private set; }
        public int SpottedBandits { get; private set; }
        public int SpottedByTarget { get; private set; }
        public int Dressed => _dressed.Values.Sum(l => l.Count);
        public string LastSpring { get; private set; } = "";
        public Shock LastShock => _shock;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            // A band lying in wait is saved with its decisions off (MobilePartyAi.DoNotMakeNewDecisions is saved) and would stay
            // parked after a load: it is let go before every save.
            if (Campaign.Current != null) CampaignEvents.OnBeforeSaveEvent.AddNonSerializedListener(this, () => { if (_lurk != null) Release("saving"); });
            if (!Enabled) return;
            if (Enum.TryParse(BattleSettings.AmbushKey, true, out InputKey k) && k != InputKey.Invalid) _key = k;
            AmbushSites.Build(Mission.Scene, Mission.SceneName);
            Log.Info($"ambushes: on -- {AmbushSites.Report}; ambush key {_key}");
        }

        protected override void OnEndMission()
        {
            CampaignEvents.OnBeforeSaveEvent.ClearListeners(this);
            if (_lurk != null) Release("the world closed");
            Hiding.Forget();
            foreach (int id in _dressed.Keys.ToList()) Undress(id);
            base.OnEndMission();
        }

        public override void OnMissionTick(float dt)
        {
            if (!Enabled || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            _t += dt;
            _shock.Tick(_t);
            if (Mission.MainAgent != null && WorldMap.CweMapKeys.Pressed(WorldMap.CweMapKeys.Ambush) && Quiet(allowHidden: true)) KeyPressed();
            if ((_timer -= dt) > 0f) return;
            _timer = 0.5f;
            long perfStart = Perf.Start();
            try
            {
                Agent me = Mission.MainAgent;
                if (me == null) return;
                if (!AmbushSites.Ready) AmbushSites.Build(Mission.Scene, Mission.SceneName);
                Dress(me.Position.AsVec2);
                TickShock();
                if (_playerHidden) TickPlayerAmbush(me);
                if (_lurk != null) TickLurk(me);
                else if (!_playerHidden) FindLurk(me);
            }
            catch (Exception e)
            {
                Log.Info($"ambushes: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _timer = 5f;
            }
            finally
            {
                Perf.Add(GetType().Name, perfStart);
            }
        }

        /// <summary>No encounter, fight, conversation or menu (an ambush only starts in a quiet world).</summary>
        private static bool Quiet(bool allowHidden = false)
        {
            Campaign c = Campaign.Current;
            return !c.ConversationManager.IsConversationInProgress && !OpenWorldCampaignContext.InPlayerFight && PlayerEncounter.Current == null &&
                   c.CurrentMenuContext == null && MobileParty.MainParty.MapEvent == null && MobileParty.MainParty.CurrentSettlement == null;
        }

        // ---------------------------------------------------------------- bandits lying in wait

        /// <summary>night_ambush: twice the reach in the dark and in a heavy fog (more bands lie in wait when nobody can see them).</summary>
        private float DarkReach()
        {
            if (!BattleSettings.NightAmbush) return 1f;
            try
            {
                if (Weather.Darkness.IsDark) return 2f;
                if (Weather.WeatherEffects.Enabled && Mission.MainAgent != null &&
                    Weather.WeatherEffects.FogAt(LivingWorld.SceneToMap(Mission.MainAgent.Position.AsVec2)) > 0.5f) return 2f;
            }
            catch (Exception) { }
            return 1f;
        }

        /// <summary>ambush_lure_ahead: how far ahead a band hears the player is coming, the rider's pace it reckons with, a band's
        /// walk (GAMEPLAY_PLAN's measure: bandits 1.60 m/s at the shipped pace) and the time it needs in cover before he comes.</summary>
        public const float LureAheadMetres = 3500f, RiderPace = 8f, BandPace = 1.6f, CoverSeconds = Logic.AmbushPlan.CoverSeconds;

        private void FindLurk(Agent me)
        {
            if (!Quiet() || AmbushSites.All.Count == 0 || _playerHidden || TestNoLures) return;   // (the player lying in wait: their quarry walks on)
            if (BattleSettings.AmbushLureAhead) { FindLurkAhead(me); return; }
            Vec2 here = me.Position.AsVec2;
            // An escort job's caravan draws bandits from further off (alive_jobs_escort_ambush).
            bool escorting = BattleSettings.AliveJobsEscortAmbush && Alive.JobsBehavior.EscortedCaravan() != null;
            float reach = (escorting ? LureMetres * 1.8f : LureMetres) * DarkReach();   // (night_ambush: further in the dark and the fog)
            AmbushSite site = AmbushSites.Nearest(here, reach);
            if (site == null) return;
            IFaction mine = MobileParty.MainParty.MapFaction;
            MobileParty bandit = MobileParty.All
                .Where(p => p.IsActive && (p.IsBandit && !p.IsBanditBossParty || LordAmbusher(p)) && !p.IsCurrentlyUsedByAQuest && !p.Ai.DoNotMakeNewDecisions &&
                            !p.Ai.DoNotAttackMainPartyUntil.IsFuture && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea &&
                            p.MemberRoster.TotalHealthyCount >= 4 && p.MapFaction != null && p.MapFaction.IsAtWarWith(mine) && p.Army == null &&
                            !(_gaveUp.TryGetValue(p, out CampaignTime until) && until.IsFuture) &&
                            (LivingWorld.MapToScene(p.Position.ToVec2()) - site.At).Length < (escorting ? 800f : 400f))
                .OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - site.At).LengthSquared)
                .FirstOrDefault();
            if (bandit != null) Lure(bandit, site);
        }

        /// <summary>ambush_lure_ahead: the band lies in wait where it can be in cover before the player comes. Before, a band was
        /// lured only once the player was within 900 m of a site and could be up to 400 m from it: at a band's 1.6 m/s that is
        /// 250 s to cover, while a rider at a canter covers the 900 m in 112 s, so an ordinary ride passed the site before anyone
        /// hid (only bands within ~180 m of it could make it). Now: sites within 3.5 km (it was 2.2: a band walks 0.8 m/s on the clock, not 1.6), ahead of where the player rides when he
        /// is moving; a band whose walk to cover plus 25 s is shorter than the rider's time to the site at a canter; of those,
        /// the site the player reaches first. Same bands as before (at war, free, not given up), same cover and spring.</summary>
        /// <summary>How fast a band walks on the clock (metres a real second): its campaign speed through the pacing (RealTimePacing.MetersPerSecond), not the
        /// fixed <see cref="BandPace"/>. O4 run 20261116_035035: the lure reckoned a band 239 m from cover at 1.6 m/s (142 s) and it walked 0.8 m/s at the real
        /// pace (324 s): in cover 21 s before the rider passed the site, not 25 s ahead of him, and nothing sprang. The fixed pace stays as the fallback.</summary>
        internal static float BandPaceOf(MobileParty p)
        {
            try
            {
                float v = Pacing.RealTimePacing.MetersPerSecond(p.Speed, CampaignTicker.TimeScale);
                if (v > 0.2f && v < 8f) return v;
            }
            catch (Exception) { }
            return BandPace;
        }

        private void FindLurkAhead(Agent me)
        {
            Vec2 here = me.Position.AsVec2;
            Agent mover = me.MountAgent ?? me;
            Vec2 heading = mover.Velocity.AsVec2.LengthSquared > 4f ? mover.Velocity.AsVec2.Normalized() : Vec2.Zero;
            bool escorting = BattleSettings.AliveJobsEscortAmbush && Alive.JobsBehavior.EscortedCaravan() != null;
            float reach = LureAheadMetres * DarkReach();
            IFaction mine = MobileParty.MainParty.MapFaction;
            List<MobileParty> bands = MobileParty.All
                .Where(p => p.IsActive && (p.IsBandit && !p.IsBanditBossParty || LordAmbusher(p)) && !p.IsCurrentlyUsedByAQuest && !p.Ai.DoNotMakeNewDecisions &&
                            !p.Ai.DoNotAttackMainPartyUntil.IsFuture && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea &&
                            p.MemberRoster.TotalHealthyCount >= 4 && p.MapFaction != null && p.MapFaction.IsAtWarWith(mine) && p.Army == null &&
                            !(_gaveUp.TryGetValue(p, out CampaignTime until) && until.IsFuture))
                .ToList();
            if (bands.Count == 0) return;
            AmbushSite bestSite = null;
            MobileParty bestBand = null;
            float bestRide = float.MaxValue;
            foreach (AmbushSite s in AmbushSites.All)
            {
                Vec2 to = s.At - here;
                float ride = to.Length;
                if (ride > reach || ride < SpringMetres * 3f) continue;
                if (heading.IsNonZero() && Vec2.DotProduct(to * (1f / ride), heading) < 0.2f) continue;   // (behind him, or well off his way)
                MobileParty band = null;
                float bandDist = float.MaxValue;
                foreach (MobileParty p in bands)
                {
                    float d = (LivingWorld.MapToScene(p.Position.ToVec2()) - s.Off(15f)).Length;
                    if (d < bandDist && d < (escorting ? 800f : 600f) && Logic.AmbushPlan.CanMakeCover(d, BandPaceOf(p), ride, RiderPace)) { bandDist = d; band = p; }
                }
                if (band == null || ride >= bestRide) continue;
                bestRide = ride;
                bestSite = s;
                bestBand = band;
            }
            if (bestBand == null) return;
            Lure(bestBand, bestSite);
            _lurk.Reach = reach;
            Log.Info($"ambushes: (ahead) the player {bestRide:F0} m from site {bestSite.Id}, {bestRide / RiderPace:F0} s at a canter; {bestBand.Name} " +
                     $"{(LivingWorld.MapToScene(bestBand.Position.ToVec2()) - bestSite.Off(15f)).Length / BandPaceOf(bestBand):F0} s from cover (it walks {BandPaceOf(bestBand):F2} m/s on the clock)");
        }

        /// <summary>ambush_lords: an enemy lord who is calculating, with a host of his own (no army), not much weaker than the player's.</summary>
        private static bool LordAmbusher(MobileParty p)
        {
            if (!p.IsLordParty || !BattleSettings.AmbushLords || p.LeaderHero == null || p.Army != null || p.SiegeEvent != null || p.MemberRoster.TotalHealthyCount < 20) return false;
            if (p.LeaderHero.GetTraitLevel(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Calculating) <= 0) return false;
            return Party.PartyPresence.Instance != null && Society.Parley.Strength(p) >= 0.8f * Society.Parley.Strength(MobileParty.MainParty);
        }

        /// <summary>Parks a bandit party at a site to wait for the player (tests call it directly).</summary>
        public void Lure(MobileParty bandit, AmbushSite site)
        {
            if (_lurk != null) Release("another ambush");
            _lurk = new Lurk { Party = bandit, Site = site, Since = CampaignTime.Now };
            bandit.SetMoveGoToPoint(new CampaignVec2(LivingWorld.SceneToMap(site.Off(15f)), true), MobileParty.NavigationType.Default);
            bandit.Ai.SetDoNotMakeNewDecisions(true);
            Lures++;
            Log.Info($"ambushes: {bandit.Name} ({bandit.MemberRoster.TotalHealthyCount} men) lies in wait at site {site.Id} ({site.Why}), " +
                     $"{(LivingWorld.MapToScene(bandit.Position.ToVec2()) - site.At).Length:F0} m from it");
        }

        private void TickLurk(Agent me)
        {
            Lurk l = _lurk;
            MobileParty p = l.Party;
            Vec2 here = me.Position.AsVec2;
            float toSite = (here - l.Site.At).Length;
            if (!p.IsActive || p.MapEvent != null || p.MemberRoster.TotalHealthyCount == 0) { Release("the party is gone or fighting"); return; }
            if (p.MapFaction == null || !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) || p.Army != null || p.SiegeEvent != null)
            { Release("no longer at war with the player, or called away"); return; }
            if ((CampaignTime.Now - l.Since).ToHours > WaitHours) { Release($"waited {WaitHours:F0} hours"); return; }
            if (l.Reach > 0f)
            {
                // (lured ahead: the old 1.5 km rule would let it go at once.) Gone further than it was lured at, or passed the site
                // and 400 m on from his nearest.
                l.Closest = Math.Min(l.Closest, toSite);
                if (toSite > l.Reach * 1.25f || toSite > l.Closest + 400f) { Release("the player went another way"); return; }
            }
            else if (toSite > LureMetres * DarkReach() * 1.7f) { Release("the player went another way"); return; }
            Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
            if (!l.Arrived && (at - l.Site.Off(15f)).Length < 25f)
            {
                l.Arrived = true;
                p.SetMoveModeHold();
                Log.Info($"ambushes: {p.Name} in cover at site {l.Site.Id}");
            }
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return;
            if (l.Arrived)
            {
                // Every walker of the party into cover: along the bank, 10-26 m off the road.
                var men = pp.MenOf(p).ToList();
                int i = 0;
                foreach (Agent a in men)
                {
                    if (!l.Hidden.Contains(a))
                    {
                        float off = 10f + (i % 3) * 8f, along = ((i / 3) - men.Count / 6f) * 6f;
                        if (Hiding.Hide(a, l.Site.Off(off, along))) l.Hidden.Add(a);
                    }
                    i++;
                }
            }
            l.Hidden.RemoveAll(a => !a.IsActive());
            if (l.Hidden.Count == 0 || !Quiet()) return;
            float nearest = l.Hidden.Min(a => (a.Position.AsVec2 - here).Length);
            // ambush_warnings: a traveller with an eye for the country may notice the signs before the men.
            if (BattleSettings.AmbushWarnings && !l.Cued && !l.Spotted && nearest < 260f && nearest > 100f)
            {
                l.Cued = true;
                float scouting = Hero.MainHero.GetSkillValue(DefaultSkills.Scouting);
                if (MBRandom.RandomFloat < 0.2f + scouting / 300f)
                {
                    bool dark = Weather.Darkness.IsDark;
                    string[] cues = dark
                        ? new[] { "The night birds have gone quiet ahead.", "A horse nickers somewhere in the dark ahead, and is hushed." }
                        : new[] { "A flight of crows lifts from the trees ahead, as if something startled them.", "Many fresh boot tracks cross the road here, and none go on.", "A glint among the bushes ahead, then gone." };
                    Say(cues[MBRandom.RandomInt(cues.Length)]);
                    Log.Info($"ambushes: a warning cue at {nearest:F0} m ({(dark ? "night" : "day")})");
                }
            }
            // The player's side may see them first.
            if (!l.Spotted && nearest < 200f)
            {
                var observers = new List<Agent> { me };
                observers.AddRange(pp.PlayerMen.Where(a => Party.Scouts.IsScout(a)));
                observers.AddRange(pp.PlayerMen.Where(a => !Party.Scouts.IsScout(a)).OrderBy(a => (a.Position.AsVec2 - l.Site.At).LengthSquared).Take(4));
                float scouting = Hero.MainHero.GetSkillValue(DefaultSkills.Scouting);
                float c = Detection.GroupChance(Mission.Scene, observers, l.Hidden, true, scouting, a => Party.Scouts.IsScout(a));
                if (MBRandom.RandomFloat < 1f - (float)Math.Exp(-c * 0.5f))
                {
                    l.Spotted = true;
                    SpottedBandits++;
                    Say("Movement in the cover ahead -- an ambush!");
                    Log.Info($"ambushes: the player's side spotted {p.Name}'s ambush at {nearest:F0} m (chance {c:F2}/s)");
                }
            }
            if (nearest < SpringMetres * (DarkReach() > 1f ? 1.35f : 1f) || (l.Spotted && nearest < 90f))
            {
                SpringBandits(me, l.Hidden.OrderBy(a => (a.Position.AsVec2 - here).LengthSquared).First().Position.AsVec2);
            }
        }

        private void SpringBandits(Agent me, Vec2 contact)
        {
            Lurk l = _lurk;
            _lurk = null;
            MobileParty p = l.Party;
            bool surprise = !l.Spotted;
            _sprung = p;
            _sprungAt = _t;
            Hiding.UnhideAll(l.Hidden);
            Audio.ActionSounds.AmbushSprings(l.Hidden);   // (action_sounds, D108: the band's shout)
            p.Ai.SetDoNotMakeNewDecisions(false);
            _gaveUp[p] = CampaignTime.DaysFromNow(1f);   // a band that sprang does not lie in wait again at once
            if (surprise) MobileParty.MainParty.SetDisorganized(true);
            bool was = OpenWorldConversations.ForceSkipHostileMeetings;
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(p.Party, PartyBase.MainParty);
            }
            catch (Exception e)
            {
                Log.Info($"ambushes: {p.Name}'s ambush failed to start: {e}");
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = was;
            }
            BanditAmbushes++;
            LastSpring = $"{p.Name} sprang at site {l.Site.Id} ({(surprise ? "surprise" : "spotted first")}), {l.Hidden.Count} hidden men";
            Log.Info("ambushes: " + LastSpring);
            Say(surprise ? $"Ambush! {p.Name} fall on you from the cover!" : $"{p.Name} break cover -- they know they are seen.");
            if (surprise) ArmShock(contact, Mission.PlayerTeam, null);
        }

        /// <summary>Lets a waiting party go back to its own decisions (timeout, the player gone, tests).</summary>
        private readonly Dictionary<MobileParty, CampaignTime> _gaveUp = new Dictionary<MobileParty, CampaignTime>();

        /// <summary>Tests: no band is lured on its own while set (the scripted steps place their own).</summary>
        public static bool TestNoLures;

        public void Release(string why)
        {
            Lurk l = _lurk;
            if (l == null) return;
            _lurk = null;
            Hiding.UnhideAll(l.Hidden);
            if (l.Party.IsActive) l.Party.Ai.SetDoNotMakeNewDecisions(false);
            Releases++;
            // A band that gave up waiting goes about its business for a day before it lies in wait again (integration run
            // 2026-10-18: a released band was lured back to the same site 0.2 s later and sprang on the player).
            _gaveUp[l.Party] = CampaignTime.DaysFromNow(1f);
            Log.Info($"ambushes: {l.Party.Name} gives up waiting at site {l.Site.Id} -- {why}");
        }

        // ---------------------------------------------------------------- the player's ambush

        private void KeyPressed()
        {
            if (!_playerHidden) { TakeCover(); return; }
            var targets = Party.PartyPresence.Instance?.HostileMenNear(_killZone, 150f) ?? new List<(Agent, MobileParty)>();
            if (targets.Count > 0) SpringPlayer(targets[0].Item2, targets[0].Item1.Position.AsVec2, surprise: true, why: "on your signal");
            else StandDown("no one in range: your men stand up");
        }

        /// <summary>The column takes cover around the player, facing where the player looks (tests call it).</summary>
        public bool TakeCover()
        {
            Agent me = Mission.MainAgent;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (me == null || pp == null || !Quiet()) { Say("Not now."); return false; }
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 side = new Vec2(-fwd.y, fwd.x);
            _killZone = me.Position.AsVec2 + fwd * KillZoneMetres;
            Vec3 zoneEye = new Vec3(_killZone.x, _killZone.y, Mission.Scene.GetTerrainHeight(_killZone, true) + 1.7f);
            var men = pp.PlayerMen.Where(a => !Party.Scouts.IsScout(a)).ToList();
            _mine.Clear();
            for (int i = 0; i < men.Count; i++)
            {
                Vec2 baseAt = me.Position.AsVec2 - fwd * (3f + (i / 12) * 3f) + side * (((i % 12) - 5.5f) * 2.6f);
                // Of a few spots around his place, the one the kill zone cannot see.
                Vec2 pick = baseAt;
                foreach (Vec2 j in new[] { Vec2.Zero, -fwd * 3f, side * 2f, -side * 2f })
                {
                    Vec2 q = baseAt + j;
                    Vec3 head = new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.8f);
                    if (!Detection.LineOfSight(Mission.Scene, zoneEye, head)) { pick = q; break; }
                }
                if (Hiding.Hide(men[i], pick)) _mine.Add(men[i]);
            }
            _playerHidden = true;
            _target = null;
            // The concealment readout: what a marching column in the kill zone would see.
            float chance = 0f;
            if (_mine.Count > 0)
            {
                double miss = 1.0;
                float light = Detection.Light();
                foreach (Agent a in _mine.Take(12))
                {
                    Vec2 q = a.Position.AsVec2;
                    Vec3 head = new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.8f);
                    bool los = Detection.LineOfSight(Mission.Scene, zoneEye, head);
                    miss *= 1.0 - Detection.Chance((q - _killZone).Length, light, los, true, a.HasMount, _mine.Count, 0f, false);
                }
                chance = (float)(1.0 - miss);
            }
            LastConcealmentChance = chance;
            LastConcealment = Detection.Grade(chance);
            Log.Info($"ambushes: {_mine.Count} of the player's men take cover, kill zone {KillZoneMetres:F0} m ahead; concealment {LastConcealment} ({chance:F3}/s, light {Detection.Light():F2})");
            Say($"Your men take cover ({_mine.Count}). Concealment from the road: {LastConcealment}. [{WorldMap.CweMapKeys.Describe(WorldMap.CweMapKeys.Ambush)}] to spring the ambush.");
            return true;
        }

        private void TickPlayerAmbush(Agent me)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            _mine.RemoveAll(a => !a.IsActive());
            if (pp == null || !Quiet()) { StandDown("the world got busy"); return; }
            if ((me.Position.AsVec2 - _killZone).Length > 250f) { StandDown("you left the ambush"); return; }
            var near = pp.HostileMenNear(_killZone, 260f);
            if (near.Count == 0) return;
            foreach (var (a, party) in near)
            {
                Vec2 q = a.Position.AsVec2;
                if ((q - _killZone).Length < TriggerMetres || _mine.Any(h => (h.Position.AsVec2 - q).Length < TriggerMetres))
                {
                    SpringPlayer(party, q, surprise: true, why: "the enemy walked into it");
                    return;
                }
            }
            // The column may see the hidden men first.
            MobileParty target = near[0].Item2;
            var watchers = near.Where(x => x.Item2 == target).Select(x => x.Item1).Take(6).ToList();
            float scouting = target.LeaderHero?.GetSkillValue(DefaultSkills.Scouting) ?? 0f;
            float c = Detection.GroupChance(Mission.Scene, watchers, _mine.Count > 0 ? _mine : new List<Agent> { me }, true, scouting, a => false);
            if (MBRandom.RandomFloat < 1f - (float)Math.Exp(-c * 0.5f))
            {
                SpottedByTarget++;
                SpringPlayer(target, watchers[0].Position.AsVec2, surprise: false, why: $"{target.Name} spotted your men");
            }
        }

        /// <summary>Springs the player's ambush on this party (tests call it).</summary>
        public void SpringPlayer(MobileParty target, Vec2 contact, bool surprise, string why)
        {
            if (!_playerHidden) return;
            _playerHidden = false;
            _target = target;
            _sprung = target;
            _sprungAt = _t;
            Hiding.UnhideAll(_mine);
            if (target.MapFaction == null || !target.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                Say($"{target.Name} are not your enemies: your men stand up.");
                return;
            }
            if (surprise) target.SetDisorganized(true);
            Audio.ActionSounds.AmbushSprings(_mine);   // (action_sounds, D108: the player's men shout as they rise)
            bool was = OpenWorldConversations.ForceSkipHostileMeetings;
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, target.Party);
            }
            catch (Exception e)
            {
                Log.Info($"ambushes: the player's ambush failed to start: {e}");
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = was;
            }
            PlayerAmbushes++;
            LastSpring = $"the player sprang on {target.Name} ({why}; {(surprise ? "surprise" : "no surprise")}), {_mine.Count} hidden men";
            Log.Info("ambushes: " + LastSpring);
            Say(surprise ? $"Ambush! Your men fall on {target.Name}!" : $"{target.Name} saw you coming -- to arms!");
            if (surprise) ArmShock(contact, null, Mission.PlayerTeam);
        }

        public void StandDown(string why)
        {
            if (!_playerHidden) return;
            _playerHidden = false;
            Hiding.UnhideAll(_mine);
            _mine.Clear();
            Log.Info($"ambushes: the player's ambush stood down -- {why}");
            Say(why[0].ToString().ToUpper() + why.Substring(1) + ".");
        }

        // ---------------------------------------------------------------- the surprise

        /// <summary>The shock lands once the in-place fight has its men (one second after it starts). One team is null:
        /// taken from the fight (the side that is not the other).</summary>
        private void ArmShock(Vec2 contact, Team victims, Team ambushers)
        {
            _contact = contact;
            _victims = victims;
            _ambushers = ambushers;
            _shockWait = _t + 15f;
        }

        private float _fightSince = -1f;

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            // (A removed agent can read Active again once its native slot is reused: dropped here, not trusted later.)
            Hiding.Drop(affected);
            _mine.Remove(affected);
            _lurk?.Hidden.Remove(affected);
        }

        private void TickShock()
        {
            if (_shockWait < 0f) return;
            if (_t > _shockWait) { _shockWait = -1f; Log.Info("ambushes: the fight never started -- no surprise"); return; }
            if (!OpenWorldCampaignContext.InPlayerFight) { _fightSince = -1f; return; }
            if (_fightSince < 0f) { _fightSince = _t; return; }
            if (_t - _fightSince < 1f) return;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            Team enemy = battles?.EnemyTeam;
            Team victims = _victims ?? enemy, ambushers = _ambushers ?? enemy;
            int n = _shock.Apply(Mission, victims, ambushers, _contact, _t);
            if (n == 0 && victims != null && Mission.MainAgent != null)
            {
                // The contact's men were spawned elsewhere (OpenWorldBattles adopts only those within 200 m): shock the nearest.
                Agent near = victims.ActiveAgents.Where(a => a.IsHuman && a != Mission.MainAgent).OrderBy(a => (a.Position.AsVec2 - Mission.MainAgent.Position.AsVec2).LengthSquared).FirstOrDefault();
                if (near != null) n = _shock.Apply(Mission, victims, ambushers, near.Position.AsVec2, _t);
            }
            Log.Info($"ambushes: surprise -- {n} men shocked near the contact (morale {_shock.MoraleBefore:F0} -> {_shock.MoraleAfter:F0}, {_shock.Panicked} panicked), they come to their senses over 1-6 s");
            _shockWait = -1f;
            _fightSince = -1f;
        }

        // ---------------------------------------------------------------- dressing

        private static readonly string[] Props = { "bd_cartbroken_a", "bd_cartbroken_c", "crate_a", "crate_a_empty", "fire_stones_bonfire" };

        private void Dress(Vec2 here)
        {
            foreach (AmbushSite s in AmbushSites.All)
            {
                float d = (s.At - here).Length;
                bool have = _dressed.ContainsKey(s.Id);
                if (!have && d < DressMetres)
                {
                    var list = new List<GameEntity>();
                    var rng = new Random(s.Id * 7919);
                    int n = 3 + rng.Next(2);
                    for (int i = 0; i < n; i++)
                    {
                        string prefab = i == 0 ? Props[rng.Next(2)] : i == n - 1 ? "fire_stones_bonfire" : Props[2 + rng.Next(2)];
                        Vec2 at = s.Off(4f + i * 2.5f + (float)rng.NextDouble() * 2f, (float)(rng.NextDouble() - 0.5) * 12f);
                        MatrixFrame f = MatrixFrame.Identity;
                        f.rotation.RotateAboutUp((float)rng.NextDouble() * MathF.TwoPI);
                        f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                        try
                        {
                            GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                            if (e != null) list.Add(e);
                        }
                        catch (Exception ex)
                        {
                            Log.Info($"ambushes: dressing {prefab} failed: {ex.Message}");
                        }
                    }
                    _dressed[s.Id] = list;
                }
                else if (have && d > DressMetres * 1.6f)
                {
                    Undress(s.Id);
                }
            }
        }

        private void Undress(int id)
        {
            foreach (GameEntity e in _dressed[id])
            {
                try { e.Remove(0); } catch (Exception) { }
            }
            _dressed.Remove(id);
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
