using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.PopIn;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Parties at their real size (GAMEPLAY_PLAN Phase 1 item 5: "a 300-man army passing by is 300 men"), the player's
    /// own party included (200 men in the party: 200 walking behind the player). battle_settings.txt party_presence=1;
    /// 0 = the old PartyMirror (a leader and 5 men) and no column for the player.
    /// <list type="bullet">
    /// <item>Tiers by distance from the player, with slack so nobody flickers at a boundary: within party_full_radius
    /// (350 m) every healthy man of the party, mounted where he has a horse, in a march column; out to party_thin_radius
    /// (700 m) a few representatives; beyond, the campaign number only. A tier is left only 30% past its radius.</item>
    /// <item>No popping: a man is spawned, faded out or caught up (teleported to his place after falling far behind)
    /// only where the camera cannot see it happen -- outside the view cone or beyond <see cref="PopDistance"/> (pop_view: past it
    /// only under 4 px tall or behind the land, PartyPresence.PopView.cs). Otherwise it waits.</item>
    /// <item>Budget: spawning has party_spawn_ms (3) of each frame; a new move target is given to at most
    /// <see cref="RetargetPerUpdate"/> men per update; world_walkers (1500) caps the men walking in the world, given to
    /// the parties nearest the player first (the player's own first of all).</item>
    /// <item>Battles: when OpenWorldBattles starts a battle it takes the men already walking for its parties
    /// (<see cref="TakeMen"/>, then OpenWorldBattles.Adopt with their campaign origins) instead of spawning new ones.</item>
    /// </list>
    /// Not shown at sea (a party is on its ships), in a settlement, or in a battle; the player's column is dismissed while
    /// the player is a prisoner or inside an interior.
    /// </summary>
    public partial class PartyPresence : MissionLogic   // prisoners: PartyPresence.Prisoners.cs
    {
        public static bool Enabled => BattleSettings.PartyPresence;

        /// <summary>Tests only (AutoTestLiving snaps): no party is shown near the player; those shown leave at once.</summary>
        public static bool HiddenForTests;
        public static PartyPresence Instance => Mission.Current?.GetMissionBehavior<PartyPresence>();

        /// <summary>Walkers another system is moving for now (a parley's leader riding out): the march leaves them be.</summary>
        public static readonly HashSet<Agent> Held = new HashSet<Agent>();
        internal static readonly bool WorldStateHeld = WorldStatics.Register("PartyPresence.Held", Held);

        /// <summary>Beyond this distance from the camera a man may appear or vanish in view (a few pixels tall).</summary>
        public const float PopDistance = 200f;
        /// <summary>Half the camera's view cone counted as "in view" (wider than the lens, so the screen edges count).</summary>
        private const float HalfViewDegrees = 70f;
        private const float UpdateInterval = 0.5f;
        public const int RetargetPerUpdate = 250;
        private const float CatchUpDistance = 60f;
        private const float Slack = 1.3f;

        public static float FullRadius => BattleSettings.PartyFullRadius;
        public static float ThinRadius => BattleSettings.PartyThinRadius;
        public static int WalkerCap => TestCap ?? BattleSettings.WorldWalkers;

        /// <summary>Tests: an A/B of the walkers' frame cost at one spot -- a cap for the moment, and fades allowed in view.</summary>
        public static int? TestCap;
        public static bool TestIgnoreView;
        /// <summary>Tests: everything counts as in the camera's view, wherever the camera looks (what must not vanish in view).</summary>
        public static bool TestAllInView;

        private enum Tier { None, Thin, Full }

        private sealed class Man
        {
            public Agent Agent;
            public CharacterObject Troop;
            public Vec2 LastTarget = Vec2.Invalid;
            public float CaughtUpAt = -100f;
            /// <summary>A prisoner: the two sagging links of the chain from his collar to the prisoner ahead's.</summary>
            public GameEntity ChainA, ChainB;
            public bool ChainShown;
            /// <summary>Came out through a settlement's gate (party_arrivals): he walks up to his place, he does not run.</summary>
            public bool Departing;
            /// <summary>D167 (party_unhorsed_stays): he rode when he was shown, so he keeps a rider's place if his horse is lost.</summary>
            public bool Rode;
            public bool Rides => Agent.HasMount || (Rode && BattleSettings.PartyUnhorsedStays);
            /// <summary>party_column: his part of the march, his place (metres behind the head, to the right of the way) and, a scout, his lane.</summary>
            public MarchRole Role;
            public float Back, Side;
            public int Lane;
            public bool Laid;
            /// <summary>march_gait_world: his place behind the head as the column closes up and opens out (NaN: at march spacing),
            /// and when it was last stepped (PartyPresence.Gait).</summary>
            public float BackNow = float.NaN, BackAt;
            /// <summary>march_paces: one of the player's men held to the party's pace (PartyPresence.Gait: PaceHold).</summary>
            public bool PaceHeld;
        }

        private sealed class Group
        {
            public MobileParty Party;
            public bool IsPlayer;
            public Tier Tier;
            public readonly List<Man> Men = new List<Man>();
            public readonly List<CharacterObject> Pending = new List<CharacterObject>();
            public Vec2 Anchor, Heading = new Vec2(0f, 1f);
            public float Speed, Distance, AwaitingBattle;
            /// <summary>In a chase or a flight (PartyPursuit, party_pursuit): the party's speed in m/s; 0 = its march.</summary>
            public float Chase;
            public int Allowed;
            public int Spawned, Faded, CatchUps;
            /// <summary>Men carrying the party's banner (one per 100 men; for the player's party one per formation).</summary>
            public readonly List<Agent> Bearers = new List<Agent>();
            /// <summary>Its prisoners walking chained behind the column, in file order (PartyPresence.Prisoners.cs).</summary>
            public readonly List<Man> Prisoners = new List<Man>();
            public readonly List<CharacterObject> PendingPrisoners = new List<CharacterObject>();
            public int AllowedPrisoners;
            /// <summary>On a road (roads_ai): the road behind the head, a point a metre (Roads.RoadNetwork.BehindAlongRoad),
            /// and its tier; refreshed every 2 s or 15 m. Null off road.</summary>
            public List<Vec2> Road;
            public int RoadTier;
            public Vec2 RoadAnchor = Vec2.Invalid;
            public float RoadAt = -100f;
            /// <summary>party_road_snap: the anchor's way from the campaign position to the road, and how long the road nearby has
            /// not run the party's way; the anchor at the last update.</summary>
            public Vec2 RoadSnap = Vec2.Zero;
            public float SnapHeld;
            public Vec2 PrevAnchor = Vec2.Invalid;
            /// <summary>party_arrivals: when its next man may come out of the gate; the last look at that gate.</summary>
            public float NextDeparture, DepartureCheckedAt = -100f;
            public bool DepartureOpen;
            public Vec3 DepartureFrom;
            /// <summary>party_column: the last lay-out, the column's length and its train's stretch, the way the head has come (PartyPresence.Column).</summary>
            public int LaidMen = -1, LaidWidth, LaidRoad;
            public Tier LaidTier;
            public float LaidAt, ColumnM, TrainAt, TrainM;
            public List<Vec2> Track;
            /// <summary>party_camp: the camp it stands in tonight (AiCamps), or null.</summary>
            public Camp.AiCamps.Site CampNow;
            /// <summary>party_visit_camps: in a settlement with its men camped outside and its heroes inside (PartyPresence.Visits); where
            /// those who go in walk to (looked up once a stay), and how many have gone.</summary>
            public bool Visiting, InsideKnown;
            public Vec2 InsideAt = Vec2.Invalid;
            public int WentIn;
            /// <summary>When its last stay ended (-1: none): its heroes come out of that gate to a column farther off (Arrivals).</summary>
            public float StayOverAt = -1f;
            /// <summary>march_gait_world (PartyPresence.Gait): on for this party now; its head walks (or stands in a halt); the campaign's
            /// speed for it and what its men walk at; the way its campaign position has come and where that was at the last update.</summary>
            public bool Gait, HeadWalking;
            public float CampaignSpeed, WalkPace, TrainNow = float.NaN;
            public List<Vec2> Way;
            public Vec2 WayAt = Vec2.Invalid;
        }

        private readonly Dictionary<MobileParty, Group> _groups = new Dictionary<MobileParty, Group>();
        private float _timer, _now;
        private int _retargetCursor;
        private Vec3 _camPos;
        private Vec3 _camDir = new Vec3(0f, 1f, 0f);
        private bool _camKnown;

        // ---- stats (tests and logs)
        public int Spawns { get; private set; }
        public int Fades { get; private set; }
        public int CatchUps { get; private set; }
        /// <summary>Spawns / fades / catch-ups that happened in view within PopDistance: should stay 0.</summary>
        public int InViewEvents { get; private set; }
        public float NearestSpawn { get; private set; } = float.MaxValue;
        /// <summary>Men of a whole party faded in view (it walked into a settlement next to the player): a fade, counted apart.</summary>
        public int InViewDismissals { get; private set; }
        public int HandedToBattles { get; private set; }
        public int Deferred { get; private set; }
        public double SpawnMs { get; private set; }

        public int Walkers => _groups.Values.Sum(g => g.Men.Count(m => m.Agent.IsActive()));
        public int PlayerShown => _groups.TryGetValue(MobileParty.MainParty, out Group g) ? g.Men.Count(m => m.Agent.IsActive()) : 0;
        public IEnumerable<Agent> PlayerMen => _groups.TryGetValue(MobileParty.MainParty, out Group g) ? g.Men.Where(m => m.Agent.IsActive()).Select(m => m.Agent) : Enumerable.Empty<Agent>();

        /// <summary>Tests (play:livery): the player's men in the world sent off now -- with TestIgnoreView on nobody sees them and they
        /// all fade -- so the next update shows the party again with men spawned under the switches as they are now. How many went.</summary>
        public int TestDismissPlayerMen()
        {
            if (!_groups.TryGetValue(MobileParty.MainParty, out Group g)) return 0;
            int n = g.Men.Count(m => m.Agent.IsActive());
            Dismiss(g, "a test asks for fresh men", null);
            return n;
        }
        public int ShownOf(MobileParty p) => _groups.TryGetValue(p, out Group g) ? g.Men.Count(m => m.Agent.IsActive()) : 0;
        public int WantedOf(MobileParty p) => _groups.TryGetValue(p, out Group g) ? g.Allowed : 0;
        public IEnumerable<Agent> MenOf(MobileParty p) => _groups.TryGetValue(p, out Group g) ? g.Men.Where(m => m.Agent.IsActive()).Select(m => m.Agent) : Enumerable.Empty<Agent>();
        public int Groups => _groups.Count;

        /// <summary>Men of parties at war with the player within r m of a point, nearest first (Scouts).</summary>
        public List<(Agent Agent, MobileParty Party)> HostileMenNear(Vec2 at, float r)
        {
            var found = new List<(Agent, MobileParty)>();
            IFaction mine = MobileParty.MainParty.MapFaction;
            foreach (Group g in _groups.Values)
            {
                if (g.IsPlayer || g.Party.MapFaction == null || !g.Party.MapFaction.IsAtWarWith(mine)) continue;
                if ((g.Anchor - at).Length > r + 200f) continue;
                foreach (Man m in g.Men)
                {
                    if (m.Agent.IsActive() && (m.Agent.Position.AsVec2 - at).Length < r) found.Add((m.Agent, g.Party));
                }
            }
            return found.OrderBy(x => (x.Item1.Position.AsVec2 - at).LengthSquared).ToList();
        }

        /// <summary>The party a walking man belongs to (null: not one of ours).</summary>
        /// <summary>The party's shown men (D171: the talk picks its speaker among them before spawning one).</summary>
        public List<Agent> ShownMenOf(MobileParty p) =>
            p != null && _groups.TryGetValue(p, out Group g) ? g.Men.Where(m => m.Agent.IsActive()).Select(m => m.Agent).ToList() : new List<Agent>();

        /// <summary>D172: the party the player is talking to (or whose meeting is open), whose men stand while he does.</summary>
        private static MobileParty TalkingWith()
        {
            if (!BattleSettings.PartyTalkHalt) return null;
            try
            {
                if (TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Current != null && TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.Battle == null)
                    return TaleWorlds.CampaignSystem.Encounters.PlayerEncounter.EncounteredParty?.MobileParty;
                TaleWorlds.CampaignSystem.Conversation.ConversationManager cm = Campaign.Current?.ConversationManager;
                return cm != null && cm.IsConversationInProgress ? cm.ConversationParty : null;
            }
            catch (Exception) { return null; }
        }

        public MobileParty PartyOf(Agent a)
        {
            foreach (Group g in _groups.Values)
            {
                if (g.Men.Any(m => m.Agent == a)) return g.Party;
            }
            return null;
        }
        public int BearersOf(MobileParty p) => _groups.TryGetValue(p, out Group g) ? g.Bearers.Count(a => a.IsActive()) : 0;

        public IEnumerable<string> Report() => _groups.Values.OrderBy(g => g.Distance).Select(g =>
            $"{g.Party.Name} ({(g.IsPlayer ? "yours" : g.Party.IsLordParty ? "lord" : g.Party.IsCaravan ? "caravan" : g.Party.IsVillager ? "villagers" : g.Party.IsBandit ? "bandits" : "party")}, " +
            $"{g.Party.MemberRoster.TotalManCount} men) {g.Distance:F0} m away, tier {g.Tier}: {g.Men.Count(m => m.Agent.IsActive())} shown of {g.Allowed} wanted " +
            $"({g.Pending.Count} to come, {g.CatchUps} caught up), trailing by {(g.Men.Any(m => m.Agent.IsActive()) ? g.Men.Where(m => m.Agent.IsActive()).Average(m => (m.Agent.Position.AsVec2 - g.Anchor).Length) : 0f):F0} m, {g.Speed:F1} m/s");

        public override void OnMissionTick(float dt)
        {
            SafeFade.Tick();   // (fade_mount_after_rider: a kept horse goes once its rider has left; nothing when none waits)
            if (!Enabled) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e) { Log.Info($"parties: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Tick(float dt)
        {
            if (Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            _columnNow = BattleSettings.PartyColumn;
            _movingNow = BattleSettings.RoadsMove;
            _gaitNow = BattleSettings.MarchGaitWorld;
            _pacesNow = MarchPaces.On;
            if (HiddenForTests)
            {
                foreach (KeyValuePair<MobileParty, Group> kv in _groups.ToList())
                {
                    if (kv.Value.IsPlayer) continue;
                    foreach (Man m in kv.Value.Men)
                        if (m.Agent.IsActive()) m.Agent.FadeOut(true, true);
                    _groups.Remove(kv.Key);
                }
                return;
            }
            _now += dt;
            ReadCamera();
            LogPopRays();   // (pop_view: its rays once a minute, PartyPresence.PopView.cs)
            SpawnWithinBudget();
            UpdateChains();   // every frame: the prisoners' chains follow their collars
            if ((_timer -= dt) > 0f) return;
            _timer = UpdateInterval;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive())
            {
                // (Knocked down, between respawns: the parties stay as they are.)
                return;
            }
            _updateDt = _updatedAt < 0f ? UpdateInterval : Math.Min(2f, _now - _updatedAt);
            _updatedAt = _now;
            _playerMenLimit = _pacesNow ? MarchPaces.PlayerMenLimit() : -1f;
            UpdateGroups(me);
            SweepMarches();   // PartyPresence.Gait.cs
            UpdateLeaving();
            Allocate();
            foreach (Group g in _groups.Values.ToList())
            {
                Reconcile(g);
                ReconcilePrisoners(g);
            }
            Follow();
            FollowPrisoners();
        }

        // ------------------------------------------------------------------ groups and tiers

        private readonly HashSet<MobileParty> _visited = new HashSet<MobileParty>();

        private void UpdateGroups(Agent me)
        {
            Vec2 here = me.Position.AsVec2;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            _visited.Clear();
            Vec2 campAt = Vec2.Invalid, campOut = Vec2.Zero;
            int newGroups = 0;   // (party_groups_spread: a mod's crowd of parties near the player is built a few at a time)
            foreach (MobileParty p in MobileParty.All)
            {
                _visited.Add(p);
                bool player = p == MobileParty.MainParty;
                _groups.TryGetValue(p, out Group g);
                if (player)
                {
                    bool away = PlayerCaptivity.IsCaptive || Interiors.Interiors.IsInside || OpenWorldCampaignContext.InPlayerFight || p.MemberRoster.TotalManCount <= 1;
                    if (away)
                    {
                        if (g != null && !OpenWorldCampaignContext.InPlayerFight) Dismiss(g, "the player is away", null);   // (they stay where they are until unseen)
                        continue;
                    }
                    if (g == null) { _groups[p] = g = new Group { Party = p, IsPlayer = true, Anchor = here }; Readopt(g); }
                    g.Distance = 0f;
                    g.Tier = Tier.Full;
                    if (p.CurrentSettlement != null)
                    {
                        // Visiting a settlement: the column waits outside, in formation where it stood (a whole party
                        // pushing through the streets), and catches up when the player walks out.
                        g.Speed = 0f;
                        continue;
                    }
                    Vec2 v = me.Velocity.AsVec2;
                    g.Speed = v.Length;
                    if (v.LengthSquared > 0.5f) g.Heading = v.Normalized();
                    else if (g.Speed < 0.3f && me.LookDirection.AsVec2.LengthSquared > 0.01f && g.Men.Count == 0) g.Heading = me.LookDirection.AsVec2.Normalized();
                    g.Anchor = here;
                    continue;
                }
                // party_visit_camps: a lord's party in a settlement shows its men in a camp outside the gate (its heroes are inside).
                bool camped = p.CurrentSettlement != null && Camp.AiCamps.VisitsOn && (g != null || (LivingWorld.MapToScene(p.Position.ToVec2()) - here).Length < ThinRadius) &&
                              CampedOutside(p, out campAt, out campOut);
                bool visible = p.IsActive && (p.CurrentSettlement == null || camped) && p.MapEvent == null && p.MemberRoster.TotalManCount > 0 && !p.IsCurrentlyAtSea;
                if (g == null && !visible) continue;
                Vec2 world = camped ? campAt : LivingWorld.MapToScene(p.Position.ToVec2());
                // Near the player or near one of their scouts riding ahead: a scout sees real men too (and may meet them).
                float d = Math.Min((world - here).Length, Scouts.NearestScout(world));
                if (g == null)
                {
                    if (d > ThinRadius) continue;
                    if (BattleSettings.PartyInsideBuiltLand && !InsideBuiltLand(world)) continue;   // (a window build: no men over nothing)
                    if (BattleSettings.PartyGroupsSpread && !Compat.ModPartyRules.MayCreateGroup(newGroups, BattleSettings.PartyGroupsPerUpdate)) continue;   // (the next update takes it)
                    newGroups++;
                    _groups[p] = g = new Group { Party = p, Anchor = world };
                    Readopt(g);   // its men still walking off in view (dismissed a moment ago) are its column again
                }
                if (g.Visiting != camped) VisitTurn(g, camped);   // PartyPresence.Visits.cs
                g.Chase = 0f;
                if (p.MapEvent != null && g.Men.Count > 0)
                {
                    // Into a battle: the battle takes its men when it starts (TakeMen); one shown elsewhere does not.
                    if (Battle.FieldDeployment.HoldsMenOf(p)) continue;   // (the hosts forming up: its men wait in the world for the fight)
                    g.AwaitingBattle += UpdateInterval;
                    if (g.AwaitingBattle < 3f) continue;
                    Dismiss(g, "in a battle not fought here", world);
                    continue;
                }
                if (!visible && BattleSettings.HideoutHandoffs && p.CurrentSettlement != null && p.CurrentSettlement.IsHideout && g.Men.Count > 0)
                    Hideouts.HideoutPresence.Instance?.Receive(p, TakeForCamp(g));   // (a camp's party walks in: its men become the camp's people)
                if (!visible || d > ThinRadius * Slack)
                {
                    Dismiss(g, !visible ? (p.CurrentSettlement != null ? $"into {p.CurrentSettlement.Name}" : "gone") : "out of range", world);
                    continue;
                }
                if (camped)
                {
                    // At the camp: standing, facing the way out (an army's members take places in their leader's camp).
                    if (campOut.LengthSquared > 0.01f) g.Heading = campOut.Normalized();
                    g.Speed = 0f;
                    g.Anchor = world;
                    g.RoadSnap = Vec2.Zero;
                    if (g.Gait) EndGait(g);
                }
                else
                {
                    if (p.Bearing.LengthSquared > 0.01f) g.Heading = p.Bearing.Normalized();
                    g.Speed = p.IsMoving ? Pacing.RealTimePacing.MetersPerSecond(p.Speed, CampaignTicker.TimeScale) : 0f;
                    g.Anchor = world;
                    if (BattleSettings.PartyRoadSnap) SnapToRoad(g, p);   // PartyPresence.RoadSnap.cs
                    else g.RoadSnap = Vec2.Zero;
                    KingdomClan.ArmyColumn.Place(p, ref g.Anchor, ref g.Heading, ref g.Speed);   // army members walk behind their leader (Phase 4)
                    g.Chase = PartyPursuit.SpeedOf(p);   // (0 with party_pursuit off, and out of a chase)
                    if (g.Chase > 0f) g.Speed = Math.Max(g.Speed, g.Chase);
                    else g.Chase = MarchPaces.ShownRun(p, g.Speed);   // (march_paces: all-out, its men run as in a chase; 0 otherwise)
                    ApplyGait(g, p);   // PartyPresence.Gait.cs (march_gait_world: the head walks and halts; off, nothing)
                }
                if (_columnNow) UpdateTrack(g);   // PartyPresence.Column.cs
                g.Distance = d;
                g.Tier = d < FullRadius || (g.Tier == Tier.Full && d < FullRadius * Slack) ? Tier.Full : Tier.Thin;
            }
            // A party the campaign removed (destroyed, disbanded) is no longer in MobileParty.All, so the loop above never
            // dismissed it: its men stayed as a phantom column, still walking to its last place and counting against
            // the walker cap.
            foreach (Group g in _groups.Values.ToList())
            {
                if (g.IsPlayer || _visited.Contains(g.Party)) continue;
                Vec2 away = (g.Anchor - here).LengthSquared > 1f ? (g.Anchor - here).Normalized() : g.Heading;
                Dismiss(g, "gone from the campaign", here + away * 1000f);   // they walk off, away from the player
            }
        }

        /// <summary>The men each party should show: everyone in the full tier, a few in the thin one; the world's walker
        /// cap given out nearest first.</summary>
        private void Allocate()
        {
            int left = WalkerCap;
            int nearCap = BattleSettings.PartyNearWalkers, nearLeft = nearCap;   // (party_near_walkers: the men shown near the player, ShownCap)
            foreach (Group g in _groups.Values.OrderBy(x => x.IsPlayer ? -1f : x.Distance))
            {
                int want = Wanted(g).Count;
                if (!g.IsPlayer && g.Tier == Tier.Full && g.Party.MapEvent == null) want = ShownCap.Share(want, nearCap, ref nearLeft);   // (a fight shows all its men)
                g.Allowed = Math.Max(0, Math.Min(want, left));
                left -= g.Allowed;
                g.AllowedPrisoners = Math.Max(0, Math.Min(WantedPrisoners(g).Count, left));
                left -= g.AllowedPrisoners;
            }
        }

        /// <summary>The party's men in column order: its leader (or the player's companions) first, then riders, then the
        /// rest by numbers. Healthy men only; the player himself is not one of them.</summary>
        private static List<CharacterObject> Wanted(Group g)
        {
            var men = new List<CharacterObject>();
            TroopRoster roster = g.Party.MemberRoster;
            Hero leader = g.Party.LeaderHero;
            // (party_visit_camps: a party camped outside a settlement has its heroes inside: only its men are shown.)
            if (!g.IsPlayer && !g.Visiting && leader != null && !leader.IsWounded) men.Add(leader.CharacterObject);
            foreach (TroopRosterElement e in roster.GetTroopRoster().Where(e => !g.Visiting && e.Character.IsHero && e.Character != CharacterObject.PlayerCharacter && e.Character.HeroObject != leader))
            {
                if (!e.Character.HeroObject.IsWounded) men.Add(e.Character);
            }
            foreach (TroopRosterElement e in roster.GetTroopRoster().Where(e => !e.Character.IsHero)
                .OrderByDescending(e => e.Character.IsMounted).ThenByDescending(e => e.Number - e.WoundedNumber))
            {
                for (int i = 0; i < e.Number - e.WoundedNumber; i++) men.Add(e.Character);
            }
            int cap = g.IsPlayer ? (BattleSettings.EscortSize < 0 ? int.MaxValue : BattleSettings.EscortSize) : int.MaxValue;
            if (g.Tier == Tier.Thin) cap = Math.Min(cap, Math.Max(3, Math.Min(10, 3 + men.Count / 40)));
            if (men.Count > cap) men.RemoveRange(cap, men.Count - cap);
            return men;
        }

        private void Reconcile(Group g)
        {
            g.Men.RemoveAll(m => !m.Agent.IsActive());
            if (g.IsPlayer) Regroup(g);
            List<CharacterObject> want = Wanted(g);
            if (want.Count > g.Allowed) want.RemoveRange(g.Allowed, want.Count - g.Allowed);
            // Shown but not wanted (fallen, wounded, left, upgraded, the tier thinned): they go, out of sight.
            var left = new List<CharacterObject>(want);
            foreach (Man m in g.Men.ToList())
            {
                if (left.Remove(m.Troop)) continue;
                if (Hidden(m.Agent.Position))
                {
                    Fade(g, m);
                }
                else if (g.Visiting) GoInside(g, m);   // (a hero to the keep, a man left to the garrison: in through the gate; PartyPresence.Visits.cs)
            }
            // Pending: exactly what is wanted and not shown.
            g.Pending.Clear();
            g.Pending.AddRange(left);
            if (ColumnOn(g)) LayColumn(g);   // PartyPresence.Column.cs
            g.CampNow = g.IsPlayer ? null : (Camp.AiCamps.VisitsOn ? Camp.AiCamps.Instance?.VisitSiteOf(g.Party) : null) ?? (BattleSettings.PartyCamp ? Camp.AiCamps.Instance?.SiteOf(g.Party) : null);
        }

        private int _prefsSeen;

        /// <summary>The party screen's formation choices changed: the men walking with the player move to the formations
        /// now chosen for their troop types (outside fights; scouts stay on their errand). Moves made with the order bar
        /// (its transfer) are kept until the party screen changes again.</summary>
        private void Regroup(Group g)
        {
            var prefs = Campaign.Current?.PlayerFormationPreferences;
            int sig = 17;
            if (prefs != null) foreach (var kv in prefs) sig = sig * 31 + (kv.Key.StringId.GetHashCode() ^ (int)kv.Value);
            if (sig == _prefsSeen || OpenWorldCampaignContext.InPlayerFight) return;
            bool first = _prefsSeen == 0;
            _prefsSeen = sig;
            if (first) return;
            int moved = 0;
            foreach (Man m in g.Men)
            {
                if (!m.Agent.IsActive() || Scouts.IsScout(m.Agent)) continue;
                Formation want = PartyOrders.FormationFor(m.Troop);
                if (want == null || m.Agent.Formation == want) continue;
                PartyOrders.Assign(m.Agent, m.Troop);
                moved++;
            }
            if (moved > 0) Log.Info($"parties: the party screen's formations changed -- {moved} of your men change formation");
            if (moved > 0) CoverBanners(g);
        }

        /// <summary>A banner for every formation of the player's men with troops in it, after the party screen moved them
        /// (play:parties: "2 bearers for 3 formations" -- the bearer of one moved with his troop type and left it bare).
        /// One of its own men takes the banner as native BannerBearerLogic.UpdateAgent gives one: his spawn equipment with
        /// the bearer's sidearm in the first slot, the other weapon slots empty and the banner in the extra slot.</summary>
        private void CoverBanners(Group g)
        {
            g.Bearers.RemoveAll(a => !a.IsActive());
            ItemObject bannerItem = BannerItemFor(g);
            if (bannerItem == null || Clan.PlayerClan.Banner == null) return;
            var troops = g.Men.Where(m => m.Agent.IsActive() && m.Agent.Formation != null && !(m.Troop?.IsHero ?? true) && !Scouts.IsScout(m.Agent)).ToList();
            foreach (var byFormation in troops.GroupBy(m => m.Agent.Formation))
            {
                if (g.Bearers.Any(a => a.Formation == byFormation.Key)) continue;
                Man take = byFormation.OrderBy(m => m.Agent.HasMount ? 1 : 0).First();
                try
                {
                    Agent a = take.Agent;
                    var eq = new Equipment(a.SpawnEquipment);
                    ItemObject sidearm = null;
                    try { sidearm = MissionGameModels.Current?.BattleBannerBearersModel?.GetBannerBearerReplacementWeapon(take.Troop); } catch (Exception) { }
                    if (sidearm != null) eq[EquipmentIndex.WeaponItemBeginSlot] = new EquipmentElement(sidearm);
                    for (int i = 1; i < 4; i++) eq[i] = default(EquipmentElement);
                    eq[EquipmentIndex.ExtraWeaponSlot] = new EquipmentElement(bannerItem);
                    a.UpdateSpawnEquipmentAndRefreshVisuals(eq);
                    Combat.AgentLodGuard.MarkRebuilt(a);   // (no LOD forcing on him while his visuals rebuild)
                    HoldBanner(a);
                    g.Bearers.Add(a);
                    Bearers++;
                    Log.Info($"parties: {a.Name} takes up the banner of your {byFormation.Key.FormationIndex} formation (its bearer went with his troop type)");
                }
                catch (Exception e)
                {
                    Log.Info($"parties: giving the {byFormation.Key.FormationIndex} formation a banner failed: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private void Fade(Group g, Man m)
        {
            bool unseen = Hidden(m.Agent.Position);
            if (!unseen) InViewEvents++;
            SafeFade.Out(m.Agent, false, true, unseen);   // (fade_mount_after_rider >= 1: the horse goes after its rider; unseen: both at once)
            if (PopLog.On) PopLog.Event("party", false, m.Agent.Position, PopLog.ManHeight(m.Agent.HasMount), 0.5f, 0f, _camPos, _camDir, _camKnown);   // (the pop-in gate: a rider 2.6 m; 0 until the native Agent.FadeOut's length is read; SafeFade.Out does not fade over fade_seconds)
            g.Men.Remove(m);
            g.Faded++;
            Fades++;
        }

        /// <summary>The party is no longer shown here. Permanence: a man never vanishes before the player's eyes -- the
        /// ones nobody sees leave the world now (the roster carries them); the ones in view walk on towards
        /// <paramref name="towards"/> (where the party went; null: they stay where they are) and leave once unseen.</summary>
        private void Dismiss(Group g, string why, Vec2? towards)
        {
            int n = g.Men.Count(m => m.Agent.IsActive());
            int seen = 0;
            // (Into a settlement, the men in view walk on through its gate: PartyPresence.Arrivals.cs.)
            Vec2 inside = BattleSettings.PartyArrivals && g.Men.Any(m => m.Agent.IsActive() && !Hidden(m.Agent.Position)) ? ArrivalInside(g, towards) : Vec2.Invalid;
            foreach (Man m in g.Men)
            {
                if (!m.Agent.IsActive()) continue;
                if (Hidden(m.Agent.Position))
                {
                    SafeFade.Out(m.Agent, false, true, true);   // (unseen: with fade_unseen_together, rider and horse at once)
                    Fades++;
                    continue;
                }
                seen++;
                Leave(g.Party, m, towards);
                if (inside.IsValid) Arrive(_leaving[_leaving.Count - 1], g, inside, seen);
            }
            seen += DismissPrisoners(g, towards);   // (chained still, the file following its head)
            InViewDismissals += seen;   // (in view: walking on, out of sight before they go)
            _groups.Remove(g.Party);
            if (n > 0) Log.Info($"parties: {g.Party.Name} -- {n} men no longer shown ({why}): {n - seen} gone unseen, {seen} in view walking on until out of sight");
        }

        // ------------------------------------------------------------------ leaving out of sight

        private sealed class Leaver
        {
            public MobileParty Party;
            public Man Man;
            public Vec2? Towards;
            public Vec2 Target = Vec2.Invalid;
            public float Since;
            /// <summary>A prisoner: walks behind the one he is chained to (while that one is still in the world).</summary>
            public bool Prisoner;
            public Agent ChainedTo;
            /// <summary>Into a settlement (party_arrivals): he walks at the party's pace to his place in its market or square,
            /// and is left be there longer.</summary>
            public bool Arriving, Arrived;
            public float Pace;
            /// <summary>Walking off away from the camera (party_permanent: his time to go was up while he was still in view).</summary>
            public bool Away;
        }

        private readonly List<Leaver> _leaving = new List<Leaver>();
        /// <summary>Real seconds after which a man still in view goes anyway (the player watching one spot for minutes).</summary>
        private const float LeaveGiveUp = 180f;
        private const float LeaveStep = 60f;

        /// <summary>Men walking off in view (no party shown here any more).</summary>
        public bool IsLeaving(Agent a) => _leaving.Any(l => l.Man.Agent == a);
        public int LeavingNow => _leaving.Count;
        public int LeftUnseen { get; private set; }

        private void Leave(MobileParty party, Man m, Vec2? towards)
        {
            m.LastTarget = Vec2.Invalid;
            _leaving.Add(new Leaver { Party = party, Man = m, Towards = towards, Since = _now });
        }

        /// <summary>A man of no shown party who must go (OpenWorldBattles: a beaten man still in view after LeaveFieldGiveUp): he walks
        /// off, away from the camera, and leaves the world once nobody sees him.</summary>
        public void WalkAway(Agent a)
        {
            if (a == null || !a.IsActive() || IsLeaving(a)) return;
            a.SetMaximumSpeedLimit(-1f, false);
            Leave(null, new Man { Agent = a, Troop = a.Character as CharacterObject }, AwayFrom(a.Position.AsVec2));
            _leaving[_leaving.Count - 1].Away = true;
            WalkedAway++;
        }

        /// <summary>Men sent walking away from the camera because their time to go was up in view (tests: party_permanent).</summary>
        public int WalkedAway { get; private set; }

        /// <summary>A point a kilometre on from <paramref name="at"/>, away from the camera.</summary>
        private Vec2 AwayFrom(Vec2 at)
        {
            Vec2 d = at - _camPos.AsVec2;
            if (d.LengthSquared < 1f) d = _camDir.AsVec2.LengthSquared > 0.01f ? _camDir.AsVec2 : new Vec2(0f, 1f);
            return at + d.Normalized() * 1000f;
        }

        /// <summary>The way <paramref name="d"/> turned 60 degrees (a man walking off who found no ground ahead).</summary>
        private static Vec2 RotateAway(Vec2 d)
        {
            Vec2 n = d.LengthSquared > 1e-6f ? d.Normalized() : new Vec2(0f, 1f);
            const float c = 0.5f, s = 0.8660254f;
            return new Vec2(n.x * c - n.y * s, n.x * s + n.y * c);
        }

        /// <summary>A party shown again takes back its men still walking off.</summary>
        private void Readopt(Group g)
        {
            // (In the order they left: a file of prisoners keeps its order, and its chains.)
            List<Leaver> back = _leaving.Where(l => l.Party == g.Party).ToList();
            if (back.Count == 0) return;
            _leaving.RemoveAll(l => l.Party == g.Party);
            foreach (Leaver l in back)
            {
                if (!l.Man.Agent.IsActive()) { RemoveChain(l.Man); continue; }
                l.Man.LastTarget = Vec2.Invalid;
                if (l.Prisoner) g.Prisoners.Add(l.Man);
                else g.Men.Add(l.Man);
            }
        }

        /// <summary>Every update: men walking off leave the world once nobody sees them; the rest walk on, a step at a
        /// time (short path searches) towards where their party went.</summary>
        private void UpdateLeaving()
        {
            for (int i = _leaving.Count - 1; i >= 0; i--)
            {
                Leaver l = _leaving[i];
                Agent a = l.Man.Agent;
                if (!a.IsActive()) { RemoveChain(l.Man); _leaving.RemoveAt(i); continue; }
                bool hidden = Hidden(a.Position);
                bool gaveUp = _now - l.Since > (l.Arriving ? ArrivalGiveUp : LeaveGiveUp);
                if (gaveUp && !hidden && !l.Away && BattleSettings.PartyPermanent)
                {
                    // Still in view when his time is up: he walks off away from the camera instead of fading there.
                    l.Away = true;
                    l.Arriving = false;
                    l.Towards = AwayFrom(a.Position.AsVec2);
                    l.Target = Vec2.Invalid;
                    WalkedAway++;
                }
                if (hidden || (gaveUp && !BattleSettings.PartyPermanent))
                {
                    if (!hidden) InViewEvents++;
                    RemoveChain(l.Man);
                    _leaving.RemoveAt(i);   // (before the fade: its removal must not find him here again)
                    SafeFade.Out(a, false, true, hidden);   // (fade_mount_after_rider >= 1: the horse goes after its rider; unseen: both at once)
                    Fades++;
                    LeftUnseen++;
                    continue;
                }
                if (l.Prisoner && l.ChainedTo != null && l.ChainedTo.IsActive())
                {
                    WalkBehind(l.Man, l.ChainedTo.Position.AsVec2, 1.2f);
                    continue;
                }
                if (l.Towards == null) continue;
                if (l.Arriving)
                {
                    ArrivalStep(l, a);
                    continue;
                }
                Vec2 at = a.Position.AsVec2;
                if (l.Target.IsValid && (at - l.Target).Length > 4f) continue;   // still on his way to the last step
                if (l.Away && (l.Towards.Value - at).Length < 5f) l.Towards = AwayFrom(at);   // (walking off: on again)
                Vec2 to = l.Towards.Value - at;
                if (to.Length < 5f) continue;   // there (a gate, the battle): he waits until unseen
                Vec2 step = at + to.Normalized() * Math.Min(LeaveStep, to.Length);
                if (!OnNavmesh(step, out Vec3 target))
                {
                    if (l.Away) l.Towards = at + RotateAway(to) * 1000f;   // (no ground that way, the sea or a cliff: he tries another)
                    continue;
                }
                l.Target = step;
                a.SetMaximumSpeedLimit(-1f, false);
                WorldPosition wp = new WorldPosition(Mission.Scene, target);
                a.SetScriptedPosition(ref wp, false);
            }
        }

        // ------------------------------------------------------------------ hideout hand-offs (Hideouts/HideoutPresence.Handoff.cs)

        /// <summary>The men of a party that has just gone into a hideout and are in view: out of the column, for the camp to take
        /// as its people (the ones nobody sees go as ever).</summary>
        private List<(Agent Agent, CharacterObject Troop)> TakeForCamp(Group g)
        {
            var list = new List<(Agent, CharacterObject)>();
            foreach (Man m in g.Men.ToList())
            {
                if (!m.Agent.IsActive() || Hidden(m.Agent.Position) || Scouts.IsScout(m.Agent)) continue;
                m.Agent.SetMaximumSpeedLimit(-1f, false);
                list.Add((m.Agent, m.Troop));
                g.Men.Remove(m);
                g.Bearers.Remove(m.Agent);
            }
            return list;
        }

        /// <summary>A party coming out of a camp takes the camp's people of its own with it, walking, as its column (and its men
        /// still walking off in view). Returns how many joined.</summary>
        public int AdoptMen(MobileParty p, List<(Agent Agent, CharacterObject Troop)> men)
        {
            if (p == null || men.Count == 0) return 0;
            if (!_groups.TryGetValue(p, out Group g))
            {
                Vec2 at = men[0].Agent.Position.AsVec2;
                _groups[p] = g = new Group { Party = p, Anchor = at, Tier = Tier.Full };
                if (p.Bearing.LengthSquared > 0.01f) g.Heading = p.Bearing.Normalized();
                Readopt(g);
            }
            int n = 0;
            foreach ((Agent a, CharacterObject c) in men)
            {
                if (!a.IsActive() || g.Men.Any(m => m.Agent == a)) continue;
                a.SetMaximumSpeedLimit(-1f, false);
                a.DisableScriptedMovement();
                g.Men.Add(new Man { Agent = a, Troop = c, Rode = a.HasMount });
                n++;
            }
            HandedFromCamps += n;
            return n;
        }

        /// <summary>R-160 living letters: men of one shown party go over to another where they stand (a companion and her escort
        /// leave the player's column as her own party, and fall in again when she is back), so the player sees them ride off and
        /// ride in; without it they would fade out of one column and appear in the other out of sight. One agent per character
        /// asked for; those not in the world now are spawned for the new party in the usual way. Returns how many went over.</summary>
        public int HandOver(MobileParty from, MobileParty to, List<CharacterObject> who)
        {
            if (from == null || to == null || who == null || !_groups.TryGetValue(from, out Group g)) return 0;
            var men = new List<(Agent Agent, CharacterObject Troop)>();
            foreach (CharacterObject c in who)
            {
                Man m = null;
                foreach (Man x in g.Men)
                {
                    if (x.Troop != c || !x.Agent.IsActive() || Scouts.IsScout(x.Agent)) continue;
                    bool taken = false;
                    foreach ((Agent a0, CharacterObject _) in men) if (a0 == x.Agent) { taken = true; break; }
                    if (!taken) { m = x; break; }
                }
                if (m != null) men.Add((m.Agent, m.Troop));
            }
            if (men.Count == 0) return 0;
            bool toPlayer = to == MobileParty.MainParty;
            foreach ((Agent a, CharacterObject c) in men)
            {
                g.Men.RemoveAll(m => m.Agent == a);
                g.Bearers.Remove(a);
                if (toPlayer)
                {
                    // Under the player's orders again: his team, and the formation the party screen chose for the troop.
                    a.SetTeam(Mission.PlayerTeam, true);
                    if (a.MountAgent != null) a.MountAgent.SetTeam(Mission.PlayerTeam, true);
                }
                else if (g.IsPlayer)
                {
                    // Out of the player's formations and orders (as a scout sent off: Scouts.StandDown).
                    a.Formation = null;
                    a.SetTeam(null, true);
                    if (a.MountAgent != null) a.MountAgent.SetTeam(null, true);
                }
            }
            int n = AdoptMen(to, men);
            if (toPlayer) foreach ((Agent a, CharacterObject c) in men) PartyOrders.Assign(a, c);
            Log.Info($"parties: {n} of {who.Count} men went over from {from.Name} to {to.Name} where they stood");
            return n;
        }

        /// <summary>Men who walked from a camp into a party's column (tests).</summary>
        public int HandedFromCamps { get; private set; }

        /// <summary>OpenWorldBattles, as a battle starts: the men of this party walking in the world, for the battle to
        /// enlist (they keep their place; the battle gives them a team and their campaign origins).</summary>
        public List<Agent> TakeMen(MobileParty p, Vec2 centre, float range)
        {
            if (!_groups.TryGetValue(p, out Group g)) return new List<Agent>();
            var men = g.Men.Where(m => m.Agent.IsActive() && (m.Agent.Position.AsVec2 - centre).LengthSquared < range * range).Select(m => m.Agent).ToList();
            foreach (Agent a in men)
            {
                a.SetMaximumSpeedLimit(-1f, false);
                a.DisableScriptedMovement();
            }
            g.Men.RemoveAll(m => men.Contains(m.Agent));
            g.Bearers.RemoveAll(a => men.Contains(a));
            int far = g.Men.Count(m => m.Agent.IsActive());
            if (far == 0)
            {
                DismissPrisoners(g, null);   // prisoners take no part: they stand where they are, chained, until unseen
                _groups.Remove(p);
            }
            else g.AwaitingBattle = 3f;   // the rest, out of reach: dismissed (faded) by the next update
            HandedToBattles += men.Count;
            if (men.Count > 0 || far > 0) Log.Info($"parties: {men.Count} men of {p.Name} go into the battle as they stand{(far > 0 ? $"; {far} more than {range:F0} m away fade with their party" : "")}");
            return men;
        }

        /// <summary>OpenWorldBattles, as the player's fight ends: the men of the player's party still standing walk on with
        /// them as they are -- back on the party's walking terms (team, origin, formation, the march); none fade, none
        /// are spawned in their place.</summary>
        public int ReturnPlayerMen(IEnumerable<(Agent Agent, CharacterObject Troop)> men)
        {
            // (Not a man at no health: killed in the fight's last moments, his removal still to come. Taken back, he was handed a
            // new origin, team and orders, and stayed "active" with his native side gone: wielded slots read freed memory, the stat
            // update and the hit check threw, and the system guard turned PartyOrders off -- run 20261106_212110's battanian
            // scouts #67-#75, health 0, SimpleAgentOrigin.)
            var list = men.Where(x => x.Agent.IsActive() && x.Agent.Health > 0f && x.Agent != Mission.MainAgent && x.Troop != null).ToList();
            if (list.Count == 0) return 0;
            MobileParty p = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            if (!_groups.TryGetValue(p, out Group g))
            {
                Vec2 at = me != null && me.IsActive() ? me.Position.AsVec2 : list[0].Agent.Position.AsVec2;
                _groups[p] = g = new Group { Party = p, IsPlayer = true, Anchor = at, Tier = Tier.Full };
            }
            Banner banner = Clan.PlayerClan.Banner;
            int n = 0;
            foreach ((Agent a, CharacterObject c) in list)
            {
                if (g.Men.Any(m => m.Agent == a)) continue;
                a.SetWatchState(Agent.WatchState.Patrolling);
                // The battle's origin reported to the finished MapEvent: a later death is the world's (as a walker's).
                a.Origin = new SimpleAgentOrigin(c, -1, banner, default);
                if (a.Team != Mission.PlayerTeam) a.SetTeam(Mission.PlayerTeam, true);
                PartyOrders.Assign(a, c);
                g.Men.Add(new Man { Agent = a, Troop = c, Rode = a.HasMount });
                if (CarriesBanner(a)) g.Bearers.Add(a);
                n++;
            }
            Returned += n;
            Log.Info($"parties: {n} of your men walk on from the fight in their formations ({g.Men.Count} in the column)");
            return n;
        }

        /// <summary>Men handed back from fights (tests).</summary>
        public int Returned { get; private set; }

        private static bool CarriesBanner(Agent a)
        {
            for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++)
            {
                if (a.Equipment[i].Item?.ItemType == ItemObject.ItemTypeEnum.Banner) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ spawning

        private void SpawnWithinBudget()
        {
            long until = Stopwatch.GetTimestamp() + (long)(BattleSettings.PartySpawnMs * Stopwatch.Frequency / 1000.0);
            foreach (Group g in _groups.Values.OrderBy(x => x.IsPlayer ? -1f : x.Distance).ToList())
            {
                while (g.Pending.Count > 0)
                {
                    if (Stopwatch.GetTimestamp() > until) return;
                    int index = g.Men.Count;
                    Vec2 slot = SlotOf(g, index);
                    bool departing = false;
                    float tall = MetresOf(g.Pending[0]);   // (pop_view: judged for his own height, mounted or on foot)
                    if (!OnNavmesh(slot, out Vec3 at) || !Hidden(at, tall))
                    {
                        // Where he should be is in view: he joins at the column's tail if that is out of sight.
                        Vec2 tail = g.Anchor - g.Heading * (ColumnLength(g) + 12f);
                        if (!OnNavmesh(tail, out at) || !Hidden(at, tall))
                        {
                            departing = BattleSettings.PartyArrivals && DepartureSpot(g, out at);   // (or through the gate it has just left: PartyPresence.Arrivals.cs)
                            if (!departing)
                            {
                                Deferred++;
                                break;   // this party waits; the next may spawn
                            }
                        }
                    }
                    CharacterObject c = g.Pending[0];
                    g.Pending.RemoveAt(0);
                    long t0 = Stopwatch.GetTimestamp();
                    Agent a = Spawn(g, c, at);
                    SpawnMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    if (a == null) continue;
                    if (PopLog.On) PopLog.Event("party", true, at, PopLog.ManHeight(a.HasMount), 0.5f, 0f, _camPos, _camDir, _camKnown);   // (the pop-in gate: a man appears with no fade-in; a rider 2.6 m)
                    g.Men.Add(new Man { Agent = a, Troop = c, Departing = departing, Rode = a.HasMount });
                    if (departing) DeparturesFromGate++;
                    g.Spawned++;
                    Spawns++;
                    if (_camKnown) NearestSpawn = Math.Min(NearestSpawn, (at - _camPos).Length);
                    if (g.Pending.Count == 0)
                    {
                        Log.Info($"parties: {g.Party.Name} shown with {g.Men.Count} men ({g.Spawned} spawned so far), {g.Distance:F0} m from the player, " +
                                 $"camera {(_camKnown ? (at - _camPos).Length : -1f):F0} m from the last one");
                    }
                }
                // Its prisoners once its men are all in (they walk behind them).
                if (g.Pending.Count == 0 && !SpawnPrisoners(g, until)) return;
            }
        }

        private Agent Spawn(Group g, CharacterObject c, Vec3 at)
        {
            try
            {
                Vec2 dir = g.Heading;
                Banner banner = g.IsPlayer ? Clan.PlayerClan.Banner : g.Party.Party.Banner;
                if (!g.IsPlayer && Knowledge.Couriers.IsEnvoyParty(g.Party)) banner = Knowledge.Couriers.WhiteBanner ?? banner;   // (compat_diplomacy_envoys: the white banner)
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, banner, default))
                    .InitialPosition(in at).InitialDirection(in dir).Controller(AgentControllerType.AI);
                bool bearer = !c.IsHero && banner != null && NeedsBearer(g, c);
                ItemObject bannerItem = bearer ? BannerItemFor(g) : null;
                if (bannerItem != null)
                {
                    // Carried on a pole, the party's own banner on it (Mission.SpawnAgent swaps his weapons for a sidearm).
                    data.Banner(banner).BannerItem(bannerItem);
                    ItemObject sidearm = null;
                    try { sidearm = MissionGameModels.Current?.BattleBannerBearersModel?.GetBannerBearerReplacementWeapon(c); } catch (Exception) { }
                    if (sidearm != null) data.BannerReplacementWeaponItem(sidearm);
                }
                if (g.IsPlayer)
                {
                    data.Team(Mission.PlayerTeam);
                    if (c.IsHero) data.ClothingColor1(Clan.PlayerClan.Color).ClothingColor2(Clan.PlayerClan.Color2);
                }
                else
                {
                    IFaction f = g.Party.MapFaction;
                    if (Society.HeraldryLogic.ColoursFor(g.Party, out uint c1, out uint c2)) data.ClothingColor1(c1).ClothingColor2(c2);   // a lord's men: their clan's colours (society_heraldry)
                    else if (f != null) data.ClothingColor1(f.Color).ClothingColor2(f.Color2);
                }
                if (!g.IsPlayer) PartyKit.Ensure(data, c, g.Party.Party);   // party_kit_fallback: a mod's troop with no clothes gets his culture's kit
                Livery.Dress(data, g.IsPlayer ? PartyBase.MainParty : g.Party.Party);   // troop_livery: every man's shield its banner, the side's colours
                Agent a = Mission.SpawnAgent(data);
                a.SetWatchState(Agent.WatchState.Patrolling);
                // Into the formation the party screen chose for the troop, which the player commands (PartyOrders).
                if (g.IsPlayer) PartyOrders.Assign(a, c);
                if (bannerItem != null)
                {
                    HoldBanner(a);
                    g.Bearers.Add(a);
                    Bearers++;
                }
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"parties: spawning {c.StringId} for {g.Party.Name} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        // ------------------------------------------------------------------ banners

        /// <summary>D168: the banner in the extra slot taken in the off hand, as native bearers hold it (party_banner_held). Only the
        /// extra slot is wielded: the sidearm stays sheathed, as before.</summary>
        private static void HoldBanner(Agent a)
        {
            if (!BattleSettings.PartyBannerHeld || a == null || !a.IsActive()) return;
            try
            {
                if (a.Equipment[EquipmentIndex.ExtraWeaponSlot].IsEmpty) return;
                if (a.GetOffhandWieldedItemIndex() != EquipmentIndex.ExtraWeaponSlot)
                    a.TryToWieldWeaponInSlot(EquipmentIndex.ExtraWeaponSlot, Agent.WeaponWieldActionType.InstantAfterPickUp, true);
                if (_bannerHeldLogged < 4)
                {
                    _bannerHeldLogged++;
                    Log.Info($"parties: {a.Name} holds the banner (off hand {a.GetOffhandWieldedItemIndex()}) (party_banner_held)");
                }
            }
            catch (Exception e)
            {
                Log.Info($"parties: {a.Name} could not take the banner in hand: {e.GetType().Name}: {e.Message}");
            }
        }

        private static int _bannerHeldLogged;

        /// <summary>Banner bearers spawned so far (tests).</summary>
        public int Bearers { get; private set; }

        /// <summary>Whether the next man of this troop carries the party's banner: lords' parties, caravans and villagers
        /// (bandits carry none) one per 100 men; the player's party one per formation.</summary>
        private static bool NeedsBearer(Group g, CharacterObject c)
        {
            g.Bearers.RemoveAll(a => !a.IsActive());
            if (g.IsPlayer)
            {
                FormationClass fc = PartyOrders.ClassOf(c);
                return !g.Bearers.Any(a => a.Formation != null && a.Formation.FormationIndex == fc);
            }
            if (g.Party.IsBandit) return false;
            return g.Bearers.Count < Math.Min(4, 1 + g.Allowed / 100);
        }

        private static readonly Dictionary<string, ItemObject> CultureBanners = new Dictionary<string, ItemObject>();

        /// <summary>The banner item: the party leader's own (heroes equip one), else the lowest banner of the culture.</summary>
        private static ItemObject BannerItemFor(Group g)
        {
            Hero leader = g.IsPlayer ? Hero.MainHero : g.Party.LeaderHero;
            ItemObject own = leader?.BattleEquipment?[EquipmentIndex.ExtraWeaponSlot].Item;
            if (own != null && own.IsBannerItem && own.BannerComponent != null) return own;
            CultureObject culture = leader?.Culture ?? g.Party.Party.Culture;
            string key = culture?.StringId ?? "";
            if (!CultureBanners.TryGetValue(key, out ItemObject item))
            {
                var banners = TaleWorlds.CampaignSystem.Extensions.Items.All.Where(i => i.IsBannerItem && i.BannerComponent != null && i.StringId != "campaign_banner_small").ToList();
                item = banners.Where(i => i.Culture == culture).OrderBy(i => i.Tier).FirstOrDefault() ?? banners.OrderBy(i => i.Tier).FirstOrDefault();
                CultureBanners[key] = item;
            }
            return item;
        }

        // ------------------------------------------------------------------ the march column

        /// <summary>Men abreast: a warband 3, 200 men 8, 300 men 10, at most 12.</summary>
        private static int Width(Group g)
        {
            int w = Math.Max(3, Math.Min(12, (int)Math.Round(Math.Sqrt(Math.Max(1, g.Allowed) / 3.0))));
            // On a road: as many abreast as its width takes (ROADS_DESIGN 7.1) -- a highway 4, a trade road 3, a track 2.
            return g.Road != null ? Math.Min(w, g.RoadTier == 1 ? 4 : g.RoadTier == 2 ? 3 : 2) : w;
        }

        private static float ColumnLength(Group g)
        {
            if (ColumnOn(g) && g.ColumnM > 0f) return g.ColumnM + 6f;
            int w = Width(g);
            return (g.Allowed / w + 1) * 2.4f + 6f;
        }

        /// <summary>The i-th man's place: ranks behind the head of the column (the party's position; for the player's
        /// party, 5 m behind the player), riders' ranks wider apart.</summary>
        private Vec2 SlotOf(Group g, int i)
        {
            if (g.CampNow != null && i < g.Men.Count) return g.CampNow.SlotFor(g.Party, i, g.Men.Count);   // (party_camp: his place in tonight's camp; party_visit_camps: in his army's)
            if (ColumnOn(g)) return ColumnSlot(g, i);   // (party_column: the march order)
            int w = Width(g);
            bool mounted = i < g.Men.Count ? g.Men[i].Rides : (i - g.Men.Count < g.Pending.Count && g.Pending[i - g.Men.Count].IsMounted);
            float file = mounted ? 2.4f : 1.3f;
            float rank = mounted ? 3.6f : 2.2f;
            float head = g.IsPlayer ? 5f : 0f;
            int r = i / w, f = i % w;
            if (!g.IsPlayer) RoadUnder(g);
            float behind = PlaceBack(g, i, head + r * rank, out float past);   // (march_gait_world: the accordion; off, head + r x rank)
            if (g.Road != null)
            {
                // Along the road: rank r stands (head + r x rank) metres back along its bends, its file across the road there.
                int k = Math.Min(g.Road.Count - 2, (int)behind);
                Vec2 back = g.Road[k + 1] - g.Road[k];
                Vec2 fwd = back.LengthSquared > 1e-6f ? -back.Normalized() : g.Heading;
                return g.Road[k] + fwd.RightVec() * ((f - (w - 1) / 2f) * file) + fwd * past;
            }
            Vec2 side = g.Heading.RightVec();
            return g.Anchor - g.Heading * (behind - past) + side * ((f - (w - 1) / 2f) * file);
        }

        /// <summary>An AI party's column on a road follows the road's bends (roads_ai; refreshed every 2 s or 15 m).</summary>
        private void RoadUnder(Group g)
        {
            if (!BattleSettings.RoadsAi || g.Chase > 0f || (_columnNow && g.Party.IsBandit))   // (a chase spreads out across the country; bandits keep off the road)
            {
                g.Road = null;
                return;
            }
            if (_now - g.RoadAt < 2f && g.RoadAnchor.IsValid && (g.Anchor - g.RoadAnchor).Length < 15f) return;
            g.RoadAt = _now;
            g.RoadAnchor = g.Anchor;
            g.Road = null;
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net == null) return;
            float length = Math.Max((g.Allowed / 2 + 2) * 3.6f, ColumnOn(g) ? g.ColumnM : 0f) + 20f;   // (the longest it can be: two abreast, riders' ranks; or the march order's own length)
            List<Vec2> road = net.BehindAlongRoad(g.Anchor, g.Heading, length, out int tier);
            if (road == null || road.Count < 3 || (road[0] - g.Anchor).Length > 12f) return;
            g.Road = road;
            g.RoadTier = tier;
            RoadColumns++;
        }

        /// <summary>Column refreshes that found the party on a road (tests).</summary>
        public static int RoadColumns { get; private set; }

        private bool _hurrying;   // (camp_waits_for_column: the last state logged)

        private void Follow()
        {
            var all = new List<(Group G, Man M, int I)>();
            foreach (Group g in _groups.Values)
            {
                for (int i = 0; i < g.Men.Count; i++) if (g.Men[i].Agent.IsActive()) all.Add((g, g.Men[i], i));
            }
            if (all.Count == 0) return;
            int budget = RetargetPerUpdate;
            _chaseBudget = BattleSettings.PartyPursuitRetargets;
            // camp_waits_for_column (Logic/CampTurn): inside an occupied camp's ring his men drop the march's pace and come at their fastest, so the camp's hold
            // is short (vc10 20261127_165423's raid began with them 167 m behind at the march's pace).
            bool hurry = false;
            if (BattleSettings.CampWaitsForColumn && Mission.MainAgent != null)
            {
                Hideouts.HideoutPresence.Camp ring = Hideouts.HideoutPresence.Instance?.InsideCamp;
                hurry = ring != null && ring.Wanted;
                if (hurry != _hurrying)
                {
                    _hurrying = hurry;
                    Log.Info(hurry ? $"column: inside {ring.Spot.Id}'s ring: your men drop the march's pace and come at their fastest"
                                   : "column: out of the camp's ring: your men keep the march's pace again");
                }
            }
            MobileParty talking = TalkingWith();   // (D172, party_talk_halt)
            for (int n = 0; n < all.Count; n++)
            {
                var (g, m, i) = all[(_retargetCursor + n) % all.Count];
                Agent a = m.Agent;
                if (Held.Contains(a)) continue;   // scripted elsewhere for now (Gameplay/Society: a leader riding out to parley)
                if (talking != null && !g.IsPlayer && g.Party == talking)
                {
                    // D172: the party the player is talking to stands, speaker and all, until the talk and its meeting are over.
                    a.SetMaximumSpeedLimit(0f, false);
                    m.LastTarget = Vec2.Invalid;
                    continue;
                }
                if (Scouts.IsChasing(a) || Ambush.Hiding.Holds(a))
                {
                    m.LastTarget = Vec2.Invalid;   // after the chase (or the ambush, Gameplay/Ambush) he is sent back to his place
                    continue;
                }
                if (g.IsPlayer)
                {
                    // The player's men move by their formation's orders (PartyOrders); only a man far behind a formation
                    // that follows the player is caught up, out of sight, to the rear of the player.
                    PartyOrders orders = PartyOrders.Instance;
                    bool errand = Scouts.IsScout(a) || SingleOrders.IsOrdered(a);
                    bool marching = !errand && orders != null && a.Formation != null && orders.OnMarch(a.Formation);
                    PaceHold(g, m, marching && !OpenWorldCampaignContext.InPlayerFight && !hurry);   // (march_paces: his formation following the player, he keeps the party's pace; not hurrying to a fight)
                    if (errand) continue;   // (a man under a single order is not caught up)
                    if (marching && (a.Position.AsVec2 - g.Anchor).Length > (_pacesNow ? PaceCatchUpDistance : CatchUpDistance * 1.5f) &&
                        _now - m.CaughtUpAt > 10f && Hidden(a.Position))
                    {
                        Vec2 rear = g.Anchor - g.Heading * (10f + (i % 20));
                        if (OnNavmesh(rear, out Vec3 back) && Hidden(back))
                        {
                            a.TeleportToPosition(back);
                            m.CaughtUpAt = _now;
                            g.CatchUps++;
                            CatchUps++;
                        }
                    }
                    continue;
                }
                if (g.CampNow != null && g.CampNow.Settled(a)) continue;   // (party_camp: down by the fire or on watch; the camp's own)
                if (g.Gait && g.Chase <= 0f && g.CampNow == null)
                {
                    GaitLeg(g, m, i, ref budget, out bool spent);   // PartyPresence.Gait.cs (march_gait_world)
                    if (spent)
                    {
                        _retargetCursor = (_retargetCursor + n) % all.Count;
                        return;
                    }
                    continue;
                }
                Vec2 slot = SlotOf(g, i);
                if (g.Chase > 0f)
                {
                    ChaseLeg(g, m, slot);   // PartyPresence.Pursuit.cs
                    continue;
                }
                float behind = (a.Position.AsVec2 - slot).Length;
                // Speed: the party's own pace near his place, free to run (or gallop) to catch up.
                float pace = Math.Max(1.2f, g.Speed * 1.15f + 0.3f);
                if (behind <= 8f) m.Departing = false;
                if (g.CampNow != null) pace = 1.6f;   // (walking to his place in camp)
                a.SetMaximumSpeedLimit(g.CampNow != null ? pace : ColumnOn(g) ? ColumnLimit(m, behind, pace) : behind > 8f ? (m.Departing ? Math.Max(3f, pace) : -1f) : pace, false);
                // Far behind (the campaign moves parties over ground the 3D world may not let them walk, or the player
                // galloped off): caught up where nobody sees it.
                if (behind > CatchUpDistance && _now - m.CaughtUpAt > 10f && Hidden(a.Position) && OnNavmesh(slot, out Vec3 there) && Hidden(there))
                {
                    a.TeleportToPosition(there);
                    m.LastTarget = Vec2.Invalid;
                    m.CaughtUpAt = _now;
                    g.CatchUps++;
                    CatchUps++;
                }
                if (m.LastTarget.IsValid && (m.LastTarget - slot).Length < 6f && (a.Position.AsVec2 - m.LastTarget).Length > 2f) continue;
                if (budget-- <= 0)
                {
                    _retargetCursor = (_retargetCursor + n) % all.Count;
                    return;
                }
                if (!OnNavmesh(slot, out Vec3 target)) continue;
                m.LastTarget = slot;
                WorldPosition wp = new WorldPosition(Mission.Scene, target);
                a.SetScriptedPosition(ref wp, false);
            }
            _retargetCursor = 0;
        }

        // ------------------------------------------------------------------ camera, navmesh

        private Vec3 _builtMin, _builtMax;
        private bool _builtKnown;

        /// <summary>party_inside_built_land: the spot is inside the scene's limits, 100 m in from the edges (read once a mission).</summary>
        private bool InsideBuiltLand(Vec2 at)
        {
            if (!_builtKnown)
            {
                _builtKnown = true;
                try { Mission.Scene.GetSceneLimits(out _builtMin, out _builtMax); }
                catch (Exception) { _builtMin = new Vec3(float.MinValue, float.MinValue, 0f); _builtMax = new Vec3(float.MaxValue, float.MaxValue, 0f); }
                Log.Info($"parties: the built land is ({_builtMin.x:F0},{_builtMin.y:F0})-({_builtMax.x:F0},{_builtMax.y:F0}); parties beyond it are not shown (party_inside_built_land)");
            }
            if (_builtMax.x - _builtMin.x < 1f) return true;   // (no limits read: everything counts as inside)
            return Compat.CustomSpawnsRules.InsideBuilt(at.x, at.y, _builtMin.x, _builtMin.y, _builtMax.x, _builtMax.y, 100f);
        }

        private void ReadCamera()
        {
            _camKnown = false;
            if (ScreenManager.TopScreen is MissionScreen ms && ms.CombatCamera != null)
            {
                _camPos = ms.CombatCamera.Position;
                Vec3 d = ms.CombatCamera.Direction;
                if (d.LengthSquared > 0.01f) _camDir = d.NormalizedCopy();
                ReadCameraLens(ms.CombatCamera);   // (pop_view: its field of view, zoom included)
                _camKnown = true;
            }
        }

        /// <summary>Whether something at p can appear or vanish unseen: beyond PopDistance from the camera, or outside its
        /// view cone.</summary>
        /// <summary>Whether p is inside the camera's view cone, at any distance (a camp's look swaps only outside it).</summary>
        public bool InViewCone(Vec3 p)
        {
            if (!_camKnown) return false;
            Vec3 d = p - _camPos;
            float dist = d.Length;
            if (dist < 0.5f) return true;
            return Vec3.DotProduct(d * (1f / dist), _camDir) >= (float)Math.Cos(HalfViewDegrees * Math.PI / 180.0);
        }

        /// <summary>The party's prisoners walking chained behind it (PartyPacks keeps its train behind them).</summary>
        public IEnumerable<Agent> PrisonersOf(MobileParty p) => _groups.TryGetValue(p, out Group g) ? g.Prisoners.Where(m => m.Agent.IsActive()).Select(m => m.Agent) : Enumerable.Empty<Agent>();

        /// <summary>The other parties shown in the full tier with their column's heading and pace, nearest first (PartyPacks: pack
        /// animals walk behind these columns).</summary>
        internal List<(MobileParty Party, Vec2 Heading, float Speed, float Distance)> FullColumns()
        {
            var list = new List<(MobileParty, Vec2, float, float)>();
            foreach (Group g in _groups.Values)
                if (!g.IsPlayer && g.Tier == Tier.Full && g.Men.Count > 0 && g.Allowed > 0 && g.Party.MapEvent == null) list.Add((g.Party, g.Heading, g.Speed, g.Distance));
            list.Sort((a, b) => a.Item4.CompareTo(b.Item4));
            return list;
        }

        /// <summary>Whether something at p can appear or vanish unseen now. pop_view on: judged for a man on a horse, the tallest common
        /// walker (PartyPresence.PopView.cs); off: the old rule below.</summary>
        public bool Hidden(Vec3 p) => BattleSettings.PopView ? Hidden(p, Logic.PopView.RiderMetres) : HiddenByOldRule(p);

        /// <summary>The rule before pop_view: past PopDistance unseen (with party_pop_occluded, in the cone only behind something
        /// solid or past party_pop_far_m); within it, outside the view cone.</summary>
        private bool HiddenByOldRule(Vec3 p)
        {
            if (TestAllInView) return false;
            if (!_camKnown || TestIgnoreView) return true;
            Vec3 d = p - _camPos;
            float dist = d.Length;
            if (dist > PopDistance)
            {
                // A man 200 m off is still some ten pixels tall: with party_pop_occluded he is unseen there only out of the view
                // cone, behind something solid, or past party_pop_far_m.
                if (!BattleSettings.PartyPopOccluded || dist > BattleSettings.PartyPopFarMetres) return true;
                if (Vec3.DotProduct(d * (1f / dist), _camDir) < (float)Math.Cos(HalfViewDegrees * Math.PI / 180.0)) return true;
                OccludedRays++;
                Vec3 chest = p + new Vec3(0f, 0f, 1.2f);
                float length = (chest - _camPos).Length;
                return Mission.Scene.RayCastForClosestEntityOrTerrain(_camPos, chest, out float hit, 0.01f, BodyFlags.None) && hit < length - 1f;
            }
            if (dist < 0.5f) return false;
            return Vec3.DotProduct(d * (1f / dist), _camDir) < (float)Math.Cos(HalfViewDegrees * Math.PI / 180.0);
        }

        /// <summary>Rays cast to tell whether a man past PopDistance is hidden (party_pop_occluded; perf's frame check).</summary>
        public static int OccludedRays { get; private set; }

        private static bool OnNavmesh(Vec2 p, out Vec3 pos)
        {
            foreach (float r in new[] { 0f, 3f, 6f, 12f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    Vec2 q = p + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, Mission.Current.Scene.GetTerrainHeight(q, true) + 0.3f);
                    Mission.Current.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid())
                    {
                        pos = g;
                        return true;
                    }
                }
            }
            pos = Vec3.Zero;
            return false;
        }
    }
}
