using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Hideouts
{
    /// <summary>
    /// Hideouts as places in the world (tools/design/HIDEOUTS_GAMEPLAY.md, turn 5b): each placed spot mirrors its
    /// native hideout.
    /// <list type="bullet">
    /// <item>Occupied (any bandit party inside) or abandoned: the loader's two states (s: fires, tents, loot; c: the bare
    /// camp), swapped only where the player can't see it happen (2.2).</item>
    /// <item>An occupied camp near the player shows its parties' real men from their rosters, standing about the camp
    /// (2.4; no raid layer yet, so on navmesh points round the centre, the boss party's men at the middle).</item>
    /// <item>Spotting is physical: a clear line from the player's eye or a scout to the camp's fires within 350 m by day,
    /// 250 m at night, or walking within 60 m of it (5.2); native's hourly roll is only a rumour (HideoutPatches).</item>
    /// <item>Walking into the encounter ring of an occupied camp starts the native visit (hideout_place, kept unseen like
    /// a town's menu); a blow struck at a camp man, or walking into its middle, starts the raid (HideoutRaid). A camp that
    /// sees a much larger army coming flees (3.5 E).</item>
    /// </list>
    /// </summary>
    public sealed partial class HideoutPresence : MissionLogic
    {
        public static HideoutPresence Instance => Mission.Current?.GetMissionBehavior<HideoutPresence>();

        public static bool Enabled => BattleSettings.Hideouts;

        public const float PeopleRadius = 450f, PeopleDropRadius = 700f, SwapClearDistance = 400f;
        public const int CampCap = 120, SpawnPerFrame = 3;

        public sealed class Camp
        {
            public HideoutSpot Spot;
            public bool Wanted;             // occupied in the campaign
            public bool Spotted => Spot.Settlement.IsVisible;
            public float LastSeen = -1f;
            public readonly List<(Agent Agent, MobileParty Party, CharacterObject Troop)> People = new List<(Agent, MobileParty, CharacterObject)>();
            public readonly List<(MobileParty Party, CharacterObject Troop, bool Boss)> Pending = new List<(MobileParty, CharacterObject, bool)>();
            /// <summary>hideout_posts_roll: the camp's people taken into the raid's fight (TakeMen), for the posts (HideoutDefence.PostMen); cleared as the raid ends.</summary>
            public readonly Logic.PostRoll<(Agent Agent, MobileParty Party, CharacterObject Troop)> Taken = new Logic.PostRoll<(Agent, MobileParty, CharacterObject)>();
            public bool PeopleBuilt;
            public float Fled = -1f;
            public int Deferred;            // sweeps a swap waited for the player to look away
            public List<Vec3> Fires;        // the occupied camp's fires (spotting), read once
            public readonly HashSet<Agent> Sentries = new HashSet<Agent>();   // men with the native alarm AI (sneaking)
            public int Takedowns;           // camp men struck down before any raid (taken off their rosters)
        }

        private readonly Dictionary<string, Camp> _camps = new Dictionary<string, Camp>();
        private NativeSettlementLoader _loader;
        private float _sweep, _spot, _t, _deep = 1e9f;
        private Camp _inside;
        private float _middleFor;

        // Stats for tests and logs.
        public int Swaps { get; private set; }
        public int DeferredSwaps { get; private set; }
        public int SpottedHere { get; private set; }
        public int Spawned { get; private set; }
        public int Encounters { get; private set; }
        public int Flights { get; private set; }
        public string LastSpot { get; private set; }

        /// <summary>The camp whose native visit the player is in (null outside).</summary>
        public Camp InsideCamp => _inside;
        public IEnumerable<Camp> Camps => _camps.Values;
        public Camp CampOf(string id) => _camps.TryGetValue(id, out Camp c) ? c : null;

        /// <summary>Tests: the swap rule ignores the camera (only the distance counts).</summary>
        public static bool TestIgnoreView;
        /// <summary>Tests: no raid starts on its own (walking into the middle).</summary>
        public static bool TestNoAutoRaid;
        /// <summary>Tests: no camp flees on its own (the assault test brings a big army).</summary>
        public static bool TestNoFlee;
        /// <summary>Tests: the player counts as crouching (sneaking can't be scripted on the player's agent).</summary>
        public static bool TestSneak;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void AfterStart()
        {
            if (!Enabled || Campaign.Current == null) return;
            _loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            HideoutSpots.Reset();   // (its Settlement objects are this campaign's)
            foreach (HideoutSpot s in HideoutSpots.All(Mission.SceneName)) _camps[s.Id] = new Camp { Spot = s };
            if (_camps.Count == 0) return;
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnSettlementEntered);
            CampaignEvents.OnSettlementLeftEvent.AddNonSerializedListener(this, OnSettlementLeft);
            CampaignEvents.MobilePartyDestroyed.AddNonSerializedListener(this, (p, by) => { if (p != null && (p.IsBandit || p.IsBanditBossParty)) _deep = 0f; });
            _sweep = 0f;
            Sweep(initial: true);
            Log.Info($"hideouts: {_camps.Count} camps in the world, {_camps.Values.Count(c => c.Wanted)} occupied, {_camps.Values.Count(c => c.Spotted)} spotted");
        }

        protected override void OnEndMission() => CampaignEventDispatcher.Instance.RemoveListeners(this);

        public override void OnRemoveBehavior()
        {
            CampaignEventDispatcher.Instance.RemoveListeners(this);
            base.OnRemoveBehavior();
        }

        private void OnSettlementEntered(MobileParty party, Settlement s, Hero hero)
        {
            if (s != null && s.IsHideout && _camps.TryGetValue(s.StringId, out Camp c)) Refresh(c);
        }

        private void OnSettlementLeft(MobileParty party, Settlement s)
        {
            if (s != null && s.IsHideout && _camps.TryGetValue(s.StringId, out Camp c))
            {
                if (BattleSettings.HideoutHandoffs && !HideoutRaid.Running) Handout(c, party);
                Refresh(c);
            }
        }

        public override void OnMissionTick(float dt)
        {
            if (_camps.Count == 0 || Campaign.Current == null || OpenWorldCampaignContext.Current == null) return;
            long perf = Perf.Start();
            try { Tick(dt); }
            catch (Exception e) { Log.Info($"hideouts: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
            finally { Perf.Add(GetType().Name, perf); }
        }

        private void Tick(float dt)
        {
            _t += dt;
            Agent me = Mission.MainAgent;
            if ((_sweep -= dt) <= 0f)
            {
                _sweep = 1f;
                Sweep(initial: false);
            }
            SpawnPeople();
            if (_arriving.Count > 0) TickArrivals();
            if (me == null || !me.IsActive()) return;
            if ((_spot -= dt) <= 0f)
            {
                _spot = 1f;
                Spotting(me);
            }
            Encounter(me, dt);
            if (BattleSettings.HideoutStealth && !_stealthOff) Stealth(me, dt);
        }

        // ---- 4 (light): sneaking -----------------------------------------------------------------------------------

        private bool _stealthOff;
        private Team _campTeam;

        /// <summary>The sentries' team: hostile to the player's team only (no other world team, so it never mixes with a
        /// field battle's sides).</summary>
        private Team CampTeam()
        {
            if (_campTeam != null || Mission.PlayerTeam == null) return _campTeam;
            _campTeam = Mission.Teams.Add(BattleSideEnum.Defender, 0xFF5A4632u, 0xFFB0A080u, null, false, false, false);
            foreach (Team t in Mission.Teams)
            {
                if (t == _campTeam) continue;
                t.SetIsEnemyOf(_campTeam, false);
                _campTeam.SetIsEnemyOf(t, false);
            }
            _campTeam.SetIsEnemyOf(Mission.PlayerTeam, true);
            Mission.PlayerTeam.SetIsEnemyOf(_campTeam, true);
            Log.Info($"hideouts: the camps' sentry team made ({Mission.Teams.Count} teams in the world)");
            return _campTeam;
        }
        private float _stealthCheck;
        public int Armed { get; private set; }
        public int Alarms { get; private set; }
        public double WorstArmMs { get; private set; }

        /// <summary>Crouched within a calm camp's watch ring, its men near the player become sentries with native's alarm
        /// AI (sight cones, light, sound: NightLight's darkness counts), as HideoutMissionController arms its bandits; a
        /// sentry's alarm starts the raid. Two a frame, and off for the session if arming proves slow (the alarm group
        /// scans the whole scene for stealth boxes).</summary>
        private void Stealth(Agent me, float dt)
        {
            if (HideoutRaid.Running) return;
            Vec2 here = me.Position.AsVec2;
            Camp c = _camps.Values.FirstOrDefault(x => x.Wanted && x.People.Count > 0 && (x.Spot.Centre - here).Length < x.Spot.WatchRing);
            if (c == null) { if (_signalCamp != null) RemoveSignal(); return; }
            // (Men despawned while a raid ran or the camp faded stayed sentries: sneak mode on for good.)
            if (BattleSettings.LeakSweepAgents) c.Sentries.RemoveWhere(a => a == null || !a.IsActive());
            if (me.CrouchMode || TestSneak || c.Sentries.Count > 0)
            {
                int n = 0;
                foreach (var (a, _, _) in c.People)
                {
                    if (n >= 2) break;
                    if (!a.IsActive() || c.Sentries.Contains(a) || (a.Position.AsVec2 - here).Length > 90f) continue;
                    var w = Stopwatch.StartNew();
                    try
                    {
                        // Native's bandits are the player's enemies, unaware until alarmed (the alarm AI only reacts to
                        // enemies): a camp team hostile to the player's alone, watching, not fighting.
                        Team camp = CampTeam();
                        if (camp != null && a.Team != camp) a.SetTeam(camp, true);
                        a.SetWatchState(Agent.WatchState.Patrolling);
                        a.SetAgentFlags(a.GetAgentFlags() | AgentFlag.CanGetAlarmed);
                        var nav = a.GetComponent<SandBox.CampaignAgentComponent>()?.CreateAgentNavigator();
                        nav?.AddBehaviorGroup<SandBox.Missions.AgentBehaviors.AlarmedBehaviorGroup>().AddBehavior<SandBox.Missions.AgentBehaviors.CautiousBehavior>();
                    }
                    catch (Exception e)
                    {
                        Log.Info($"hideouts: arming a sentry failed ({e.GetType().Name}: {e.Message}) -- sneaking off");
                        _stealthOff = true;
                        return;
                    }
                    double ms = w.Elapsed.TotalMilliseconds;
                    WorstArmMs = Math.Max(WorstArmMs, ms);
                    c.Sentries.Add(a);
                    Armed++;
                    n++;
                    if (ms > 30.0)
                    {
                        Log.Info($"hideouts: arming a sentry took {ms:F0} ms -- sneaking off for this session");
                        _stealthOff = true;
                        return;
                    }
                }
                if (n > 0 && c.Sentries.Count == n) Log.Info($"hideouts: sneaking at {c.Spot.Id} -- its men are sentries now ({WorstArmMs:F1} ms to arm one)");
            }
            if ((_stealthCheck -= dt) > 0f) return;
            _stealthCheck = 0.25f;
            SignalTick(c);
            if (BattleSettings.HideoutAlarm) { AlarmTick(c, me, 0.25f); return; }   // (the counter instead of the raid at once)
            Agent seen = c.Sentries.FirstOrDefault(a => a.IsActive() && a.IsAlarmed());
            if (seen == null) return;
            Alarms++;
            Log.Info($"hideouts: a sentry at {c.Spot.Id} raised the alarm ({(seen.Position - me.Position).Length:F0} m from the player)");
            if (_inside != c && !EnterCamp(c)) return;
            HideoutRaid.Begin(c, "the sentries raised the alarm");
        }

        /// <summary>A camp man struck down before any raid (a takedown): off his party's rosters at once, as the battle's
        /// origins would (no battle to report to yet).</summary>
        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_fading || HideoutRaid.Running || affected == null || state == AgentState.Deleted) return;
            foreach (Camp c in _camps.Values)
            {
                int k = c.People.FindIndex(x => x.Agent == affected);
                if (k < 0) continue;
                var (_, party, troop) = c.People[k];
                c.People.RemoveAt(k);
                c.Sentries.Remove(affected);
                if (state != AgentState.Killed && state != AgentState.Unconscious) return;
                try
                {
                    if (state == AgentState.Killed) party.MemberRoster.AddToCounts(troop, -1);
                    else party.MemberRoster.AddToCounts(troop, 0, false, 1);
                    c.Takedowns++;
                    GhostCheck(c);
                    Log.Info($"hideouts: {troop.Name} of {party.Name} {(state == AgentState.Killed ? "killed" : "struck down")} before any raid at {c.Spot.Id} ({party.MemberRoster.TotalHealthyCount} left standing)");
                    if (party.MemberRoster.TotalHealthyCount == 0 && party.MemberRoster.TotalManCount == 0) TaleWorlds.CampaignSystem.Actions.DestroyPartyAction.Apply(PartyBase.MainParty, party);
                }
                catch (Exception e)
                {
                    Log.Info($"hideouts: a takedown at {c.Spot.Id} not recorded: {e.Message}");
                }
                return;
            }
        }

        // ---- 2.1 / 2.2: the campaign's state, and the look out of sight --------------------------------------------

        private static bool OccupiedNow(Settlement s) => s.Parties.Any(p => (p.IsBandit || p.IsBanditBossParty) && p.IsActive);

        private void Refresh(Camp c)
        {
            c.Wanted = OccupiedNow(c.Spot.Settlement);
        }

        /// <summary>Every second: the campaign's state for the camps within reach (all of them every 5 s), the look each
        /// shows (swapped when the swap can't be seen), and who stands in them.</summary>
        private void Sweep(bool initial)
        {
            Agent me = Mission.MainAgent;
            Vec2 here = me != null ? me.Position.AsVec2 : Vec2.Zero;
            bool all = initial || (_deep -= 1f) <= 0f;
            if (all) _deep = 5f;
            foreach (Camp c in _camps.Values)
            {
                float d = me != null ? (c.Spot.Centre - here).Length : float.MaxValue;
                if (!all && d > 2000f) continue;
                try { SweepCamp(c, d, initial); }
                catch (Exception e) { Log.Info($"hideouts: sweeping {c.Spot.Id} failed: {e.GetType().Name}: {e.Message} at {e.StackTrace}"); }
            }
        }

        private void SweepCamp(Camp c, float d, bool initial)
        {
            {
                bool was = c.Wanted;
                Refresh(c);
                if (c.Wanted && !was && !initial && d < 2000f) Log.Info($"hideouts: {c.Spot.Id} is occupied now ({PartiesIn(c)})");
                if (!c.Wanted && was && !initial && d < 2000f) Log.Info($"hideouts: {c.Spot.Id} is empty now");
                ApplyLook(c, d, initial);
                if (!c.Wanted || d > PeopleDropRadius) DropPeople(c, d > PeopleDropRadius ? "the player is far" : "the camp is empty");
                else if (d < PeopleRadius) PlanPeople(c);
            }
        }

        private static string PartiesIn(Camp c) => string.Join(", ", c.Spot.Settlement.Parties.Where(p => p.IsBandit).Select(p => $"{p.Name} {p.MemberRoster.TotalHealthyCount}"));

        private bool Loaded(Camp c) => _loader != null && _loader.LiveSettlements.Any(l => l.Id == c.Spot.Id);

        private void ApplyLook(Camp c, float distance, bool initial)
        {
            if (_loader == null) return;
            bool shown = _loader.IsUnderSiege(c.Spot.Id);
            if (initial)
            {
                // A save remembers the look each camp was shown with: a camp loaded in view keeps it (the swap rule then
                // applies), one out of reach takes the campaign's state at once.
                bool? saved = HideoutRumours.Instance?.ShownOccupied(c.Spot.Id);
                bool look = Loaded(c) && saved.HasValue ? saved.Value : c.Wanted;
                if (look != shown) _loader.SetSiege(c.Spot.Id, look, false);
                HideoutRumours.Instance?.SetShown(c.Spot.Id, look);
                shown = look;
            }
            if (shown == c.Wanted) return;
            if (!Loaded(c) || OutOfSight(c, distance))
            {
                _loader.SetSiege(c.Spot.Id, c.Wanted, false);
                HideoutRumours.Instance?.SetShown(c.Spot.Id, c.Wanted);
                c.Fires = null;
                Swaps++;
                if (Loaded(c)) Log.Info($"hideouts: {c.Spot.Id} turned {(c.Wanted ? "occupied" : "abandoned")} out of sight ({distance:F0} m away, after {c.Deferred} s waiting)");
                c.Deferred = 0;
                return;
            }
            if (c.Deferred++ == 0)
            {
                DeferredSwaps++;
                Log.Info($"hideouts: {c.Spot.Id} {(c.Wanted ? "is occupied" : "emptied")} in front of the player -- its look waits until they look away");
            }
        }

        /// <summary>A swap can't be seen: the player is over 400 m from the camp's edge, or the camp's whole circle (the
        /// centre and 8 points on its edge) is outside the camera's view. Scouts aren't cameras.</summary>
        private bool OutOfSight(Camp c, float distance)
        {
            if (distance - c.Spot.Radius > SwapClearDistance) return true;
            if (TestIgnoreView) return false;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return false;
            for (int k = -1; k < 8; k++)
            {
                Vec2 p = k < 0 ? c.Spot.Centre : c.Spot.Centre + new Vec2((float)Math.Cos(k * Math.PI / 4), (float)Math.Sin(k * Math.PI / 4)) * c.Spot.Radius;
                var at = new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 1.5f);
                if (pp.InViewCone(at)) return false;
            }
            return true;
        }

        // ---- 2.4: the camp's people --------------------------------------------------------------------------------

        /// <summary>The men to show: each bandit party's healthy men (the boss party's too), up to the camp cap; spawned
        /// out of the player's view, a few a frame.</summary>
        private void PlanPeople(Camp c)
        {
            if (!_loader.StreamComplete(c.Spot.Id) || !_loader.NavLoaded(c.Spot.Id) || _loader.IsUnderSiege(c.Spot.Id) != true) return;
            // Parties gone from the camp: their men walk off out of sight (the party itself is shown by PartyPresence).
            var parties = c.Spot.Settlement.Parties.Where(p => (p.IsBandit || p.IsBanditBossParty) && p.IsActive).ToList();
            for (int i = c.People.Count - 1; i >= 0; i--)
            {
                var (a, p, _) = c.People[i];
                if (!a.IsActive()) { c.People.RemoveAt(i); continue; }
                if (!parties.Contains(p) && Hidden(a.Position))
                {
                    c.People.RemoveAt(i);
                    Fade(a);
                }
            }
            c.Pending.Clear();
            int room = CampCap - c.People.Count;
            foreach (MobileParty p in parties.OrderByDescending(IsBoss))
            {
                bool boss = IsBoss(p);
                foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster())
                {
                    int shown = c.People.Count(x => x.Party == p && x.Troop == e.Character);
                    int want = e.Number - e.WoundedNumber - shown;
                    for (int k = 0; k < want && room > 0; k++, room--) c.Pending.Add((p, e.Character, boss));
                }
            }
            c.PeopleBuilt = true;
        }

        public static bool IsBoss(MobileParty p)
        {
            try { return p.IsBanditBossParty; }
            catch (Exception) { return false; }
        }

        /// <summary>No camp people spawn during a raid or for a while after it (its aftermath: loot, the camp cleared).</summary>
        internal float QuietUntil;

        private void SpawnPeople()
        {
            if (HideoutRaid.Running || _t < QuietUntil) return;
            int budget = SpawnPerFrame;
            foreach (Camp c in _camps.Values)
            {
                while (budget > 0 && c.Pending.Count > 0)
                {
                    var (p, troop, boss) = c.Pending[c.Pending.Count - 1];
                    if (!p.IsActive || p.CurrentSettlement != c.Spot.Settlement) { c.Pending.RemoveAt(c.Pending.Count - 1); continue; }
                    // No free unseen navmesh point this frame: the man stays pending and the camp tries again next frame (region
                    // one 2026-11-07: hideout_forest_6 showed 11 of its 17 men -- the six whose 12 tries all missed were dropped).
                    if (!SpotFor(c, boss, out Vec3 at)) break;
                    c.Pending.RemoveAt(c.Pending.Count - 1);
                    budget--;
                    Agent a = SpawnOne(c, p, troop, at);
                    if (a != null) c.People.Add((a, p, troop));
                }
            }
        }

        /// <summary>A free navmesh point about the camp out of the player's view: the boss party's men near the middle,
        /// the rest anywhere within 70% of its radius.</summary>
        private bool SpotFor(Camp c, bool boss, out Vec3 at, bool unseen = true)
        {
            at = Vec3.Invalid;
            float r = boss ? Math.Min(12f, c.Spot.Radius * 0.2f) : c.Spot.Radius * 0.7f;
            for (int tries = 0; tries < 12; tries++)
            {
                float ang = MBRandom.RandomFloat * 2f * (float)Math.PI, d = r * (float)Math.Sqrt(MBRandom.RandomFloat);
                Vec2 xy = c.Spot.Centre + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * d;
                var pos = new Vec3(xy.x, xy.y, Mission.Scene.GetTerrainHeight(xy, true) + 0.3f);
                var face = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref face, pos, true);
                if (!face.IsValid()) continue;
                float z = new WorldPosition(Mission.Scene, pos).GetNavMeshZ();
                if (!float.IsNaN(z)) pos.z = z + 0.05f;
                if (unseen && !Hidden(pos)) continue;
                at = pos;
                return true;
            }
            return false;
        }

        /// <summary>OpenWorldBattles.SpawnPoint, a man of the raid on a camp coming into its fight: a defender on a navmesh point in
        /// his camp, as the camp's people stand (seen or not); a raider in ranks at its approach, facing the camp. False when the
        /// battle is no raid of ours or no point was found (the usual ranks then).</summary>
        public static bool RaidSpot(TaleWorlds.CampaignSystem.MapEvents.MapEvent ev, bool defender, int i, int cols, out Vec2 at)
        {
            at = Vec2.Invalid;
            HideoutPresence hp = Instance;
            HideoutRaid raid = HideoutRaid.Instance;
            Camp c = raid?.Camp;
            if (hp == null || c == null || raid.Event != ev) return false;
            if (defender)
            {
                if (!hp.SpotFor(c, false, out Vec3 p, unseen: false)) return false;
                at = p.AsVec2;
                return true;
            }
            Vec2 toCamp = c.Spot.Centre - c.Spot.Approach;
            if (toCamp.LengthSquared < 1f) return false;
            toCamp = toCamp.Normalized();
            Vec2 across = new Vec2(-toCamp.y, toCamp.x);
            cols = Math.Max(1, Math.Min(cols, 12));
            i %= cols * 16;
            at = c.Spot.Approach - toCamp * ((i / cols) * 2.2f) + across * ((i % cols) - (cols - 1) * 0.5f) * 1.7f;
            return true;
        }

        private Agent SpawnOne(Camp c, MobileParty p, CharacterObject troop, Vec3 at)
        {
            try
            {
                Vec2 out_ = (at.AsVec2 - c.Spot.Centre).Normalized();
                if (!out_.IsNonZero()) out_ = new Vec2(0f, 1f);
                var data = new AgentBuildData(troop).TroopOrigin(new SimpleAgentOrigin(troop, -1, p.Party.Banner, default))
                    .InitialPosition(in at).InitialDirection(in out_).Controller(AgentControllerType.AI).NoHorses(true);
                IFaction f = p.MapFaction;
                if (f != null) data.ClothingColor1(f.Color).ClothingColor2(f.Color2);
                global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, p.Party);   // troop_livery (R-102)
                Agent a = Mission.SpawnAgent(data);
                if (PopIn.PopLog.On) PopIn.PopLog.Came("hideout", a);   // (the pop-in gate)
                a.SetWatchState(Agent.WatchState.Patrolling);
                Spawned++;
                return a;
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: spawning {troop.StringId} at {c.Spot.Id} failed: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>Everyone shown leaves: out of sight (faded), or because the player is far.</summary>
        private void DropPeople(Camp c, string why)
        {
            c.Pending.Clear();
            if (c.People.Count == 0) return;
            int n = 0;
            for (int i = c.People.Count - 1; i >= 0; i--)
            {
                Agent a = c.People[i].Agent;
                if (!a.IsActive()) { c.People.RemoveAt(i); continue; }
                if (!Hidden(a.Position) && why != "the player is far") continue;   // an emptied camp's men go when unseen
                c.People.RemoveAt(i);   // (before the fade: it calls OnAgentRemoved at once, which would remove it too)
                Fade(a);
                n++;
            }
            if (n > 0) Log.Info($"hideouts: {c.Spot.Id} -- {n} of its people gone ({why})");
        }

        private static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p) ?? true;

        private bool _fading;

        /// <summary>One of ours faded out (not a takedown: OnAgentRemoved runs inside the fade).</summary>
        private void Fade(Agent a)
        {
            _fading = true;
            try { PopIn.PopLog.FadeOut("hideout", a, true, true); }
            finally { _fading = false; }
        }

        /// <summary>OpenWorldBattles, as the raid's battle starts: the camp men of this party, adopted as they stand.</summary>
        public static List<Agent> TakeMen(MobileParty party)
        {
            var list = new List<Agent>();
            HideoutPresence hp = Instance;
            if (hp == null || party?.CurrentSettlement == null || !hp._camps.TryGetValue(party.CurrentSettlement.StringId, out Camp c)) return list;
            for (int i = c.People.Count - 1; i >= 0; i--)
            {
                if (c.People[i].Party != party) continue;
                if (c.People[i].Agent.IsActive())
                {
                    list.Add(c.People[i].Agent);
                    if (BattleSettings.HideoutPostsRoll) c.Taken.Took(c.People[i]);   // (the posts are handed out from these: the list is emptied here)
                }
                c.People.RemoveAt(i);
            }
            c.Pending.RemoveAll(x => x.Party == party);
            if (list.Count > 0) Log.Info($"hideouts: {list.Count} men of {party.Name} go into the raid where they stand");
            return list;
        }

        /// <summary>Whether an agent is one of a camp's people (tests; the raid's trigger).</summary>
        public Camp CampOfAgent(Agent a)
        {
            foreach (Camp c in _camps.Values) if (c.People.Any(x => x.Agent == a)) return c;
            return null;
        }

        // ---- 5.2 / 5.3: spotting -----------------------------------------------------------------------------------

        private void Spotting(Agent me)
        {
            var eyes = new List<(Vec3 Eye, MobileParty Party, string Who, float Bonus)> { (me.GetEyeGlobalPosition(), MobileParty.MainParty, "you", 1f) };
            Party.Scouts scouts = Party.Scouts.Instance;
            if (scouts != null)
            {
                foreach (Agent s in scouts.Riders) eyes.Add((s.GetEyeGlobalPosition(), MobileParty.MainParty, "a scout", ScoutBonus()));
            }
            float dark = Campaign.Current.IsNight ? 1f : 0f;
            foreach (Camp c in _camps.Values)
            {
                float nearest = eyes.Min(e => (e.Eye.AsVec2 - c.Spot.Centre).Length);
                if (nearest > 500f) continue;
                bool loaded = Loaded(c);
                // Seen: any camp (occupied or not) the player had in clear view within 250 m, or walked within 60 m of.
                foreach (var e in eyes)
                {
                    float d = (e.Eye.AsVec2 - c.Spot.Centre).Length;
                    if (d - c.Spot.Radius < 60f || d < 250f && loaded && Clear(e.Eye, Ground(c.Spot.Centre, 2f)))
                    {
                        if (HideoutRumours.Instance != null && !HideoutRumours.Instance.Seen(c.Spot.Id))
                        {
                            HideoutRumours.Instance.MarkSeen(c.Spot.Id);
                            Log.Info($"hideouts: {c.Spot.Id} seen by {e.Who} ({(c.Wanted ? "occupied" : "an old camp")}, {d:F0} m)");
                        }
                        c.LastSeen = _t;
                        break;
                    }
                }
                if (!c.Wanted || c.Spotted || !loaded || _loader.IsUnderSiege(c.Spot.Id) != true) continue;
                // Spotted: smoke by day (350 m), firelight at night (250 m), from the fires (or the middle); or within 60 m.
                if (c.Fires == null)
                {
                    c.Fires = _loader.PropPositions(c.Spot.Id, n => n.Contains("fire") || n.Contains("bonfire") || n.Contains("burning"));
                    if (c.Fires.Count == 0) c.Fires.Add(Ground(c.Spot.Centre, 0f));
                }
                List<Vec3> marks = c.Fires;
                foreach (var e in eyes)
                {
                    float d = (e.Eye.AsVec2 - c.Spot.Centre).Length;
                    float range = (350f + (250f - 350f) * dark) * e.Bonus;
                    bool close = d - c.Spot.Radius < 60f;
                    // (by day the smoke rises over the trees: the line may reach the column hideout_smoke_height m over a fire, not
                    // only the fire -- a forest camp was never seen by its smoke, region one 2026-11-07)
                    float smoke = dark > 0.5f ? 0f : BattleSettings.HideoutSmokeHeight;
                    bool sight = !close && d < range + c.Spot.Radius && marks.Take(4).Any(m => (m.AsVec2 - e.Eye.AsVec2).Length < range &&
                                 (Clear(e.Eye, m + new Vec3(0f, 0f, 2f)) || smoke > 0f && Clear(e.Eye, m + new Vec3(0f, 0f, smoke))));
                    if (!close && !sight) continue;
                    Spot(c, e.Party, e.Who, d, close ? "walked into it" : dark > 0.5f ? "firelight" : "smoke");
                    break;
                }
            }
        }

        private static float ScoutBonus()
        {
            try { return 1f + 0.5f * Math.Min(1f, Hero.MainHero.GetSkillValue(DefaultSkills.Scouting) / 300f); }
            catch (Exception) { return 1f; }
        }

        private Vec3 Ground(Vec2 p, float up) => new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + up);

        /// <summary>Nothing in the way within the line, short of 3 m from its end.</summary>
        private bool Clear(Vec3 from, Vec3 to)
        {
            float len = (to - from).Length;
            if (len < 3f) return true;
            bool hit = Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, 0.05f, BodyFlags.CommonCollisionExcludeFlagsForAgent);
            return !hit || dist > len - 3f;
        }

        /// <summary>The camp is spotted: native's flag and event (Scouting XP, the notification), a bark, the map marker.</summary>
        public void Spot(Camp c, MobileParty by, string who, float distance, string how)
        {
            if (c.Spotted) return;
            HideoutNative.SetSpotted(c.Spot.Settlement, by);
            HideoutRumours.Instance?.Forget(c.Spot.Id);
            HideoutRumours.Instance?.MarkSeen(c.Spot.Id);
            SpottedHere++;
            LastSpot = $"{c.Spot.Id} by {who} at {distance:F0} m ({how})";
            InformationManager.DisplayMessage(new InformationMessage(how == "smoke" ? "Smoke over the trees: a bandit camp." :
                how == "firelight" ? "Firelight through the dark: a bandit camp." : "A bandit camp, right here.", Colors.Yellow));
            Log.Info($"hideouts: {LastSpot} -- spotted {c.Spot.Settlement.IsVisible}");
        }

        // ---- 3.1: the encounter ring, the raid's triggers, and flight -----------------------------------------------

        private void Encounter(Agent me, float dt)
        {
            Vec2 here = me.Position.AsVec2;
            if (_holdCamp != null) HoldTick();   // (camp_waits_for_column)
            if (_inside != null)
            {
                Camp c = _inside;
                float d = (here - c.Spot.Centre).Length;
                if (MobileParty.MainParty.CurrentSettlement != c.Spot.Settlement && !HideoutRaid.Running)
                {
                    Log.Info($"hideouts: no longer at {c.Spot.Id} (ended by the campaign: {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "no menu"})");
                    _inside = null;
                    return;
                }
                if (HideoutRaid.Running) return;
                if (d > c.Spot.EncounterRing * 1.25f && Quiet(true))
                {
                    LeaveCamp();
                    return;
                }
                // The camp's middle: walking in is a fight (the camp turns on the intruder).
                float middle = Math.Max(30f, c.Spot.Radius * 0.45f);
                _middleFor = d < middle ? _middleFor + dt : 0f;
                if (!TestNoAutoRaid && _middleFor > 2f && c.Wanted) HideoutRaid.Begin(c, "the camp turned on you");
                return;
            }
            foreach (Camp c in _camps.Values)
            {
                if (!c.Wanted || c.Fled >= 0f && _t - c.Fled < 120f) continue;
                float d = (here - c.Spot.Centre).Length;
                if (d > c.Spot.WatchRing) continue;
                if (FleeFromArmy(c)) continue;
                if (d < c.Spot.EncounterRing && Quiet(false)) EnterCamp(c);
                break;
            }
        }

        public static bool Quiet(bool allowVisitMenu)
        {
            Campaign camp = Campaign.Current;
            if (camp.ConversationManager.IsConversationInProgress || OpenWorldCampaignContext.InPlayerFight || MobileParty.MainParty.MapEvent != null) return false;
            if (PlayerCaptivity.IsCaptive || MobileParty.MainParty.Army != null || KingdomClan.DeathHandover.Dying) return false;
            if (Naval.NavalWorld.Enabled && MobileParty.MainParty.IsCurrentlyAtSea) return false;   // sailing past a coast camp is no walk in
            if (allowVisitMenu) return camp.CurrentMenuContext == null || IsHiddenMenu(camp.CurrentMenuContext);
            return camp.CurrentMenuContext == null && PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
        }

        /// <summary>hideout_place, while the player is in a camp's ring: unseen, time runs (SettlementPresence asks).</summary>
        public static bool IsHiddenMenu(TaleWorlds.CampaignSystem.GameState.MenuContext menu) =>
            Instance?._inside != null && menu?.GameMenu?.StringId == "hideout_place";   // (through the raid too: OpenWorldMenuView hides it for the fight)

        /// <summary>The native visit (tests call it directly).</summary>
        public bool EnterCamp(Camp c)
        {
            if (!c.Spotted) Spot(c, MobileParty.MainParty, "you", (Mission.MainAgent.Position.AsVec2 - c.Spot.Centre).Length, "walked into it");
            try
            {
                EncounterManager.StartSettlementEncounter(MobileParty.MainParty, c.Spot.Settlement);
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: entering {c.Spot.Id} failed: {e.GetType().Name}: {e.Message}");
            }
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            if (MobileParty.MainParty.CurrentSettlement != c.Spot.Settlement)
            {
                Log.Info($"hideouts: {c.Spot.Id} -- the visit did not start (menu {menu ?? "none"})");
                c.Fled = _t;   // (not again at once)
                return false;
            }
            _inside = c;
            _middleFor = 0f;
            Encounters++;
            Log.Info($"hideouts: at {c.Spot.Id} -- the native visit is on (menu {menu ?? "none"}, unseen); {PartiesIn(c)}; " +
                     $"boss party {(c.Spot.Settlement.Parties.Any(IsBoss) ? "present" : "none")}");
            return true;
        }

        /// <summary>Walking out of the ring: the menu's leave option, as a town's.</summary>
        public void LeaveCamp()
        {
            Camp c = _inside;
            _inside = null;
            try
            {
                var menu = Campaign.Current.CurrentMenuContext;
                int leave = menu?.GameMenu?.GetLeaveMenuOptionIndex(Game.Current, menu) ?? -1;
                if (leave >= 0) Campaign.Current.GameMenuManager.RunConsequencesOfMenuOption(menu, leave);
                if (PlayerEncounter.Current != null)
                {
                    if (MobileParty.MainParty.CurrentSettlement != null) PlayerEncounter.LeaveSettlement();
                    PlayerEncounter.Finish(true);
                }
                if (Campaign.Current.CurrentMenuContext != null) TaleWorlds.CampaignSystem.GameMenus.GameMenu.ExitToLast();
            }
            catch (Exception e)
            {
                Log.Info($"hideouts: leaving failed: {e.GetType().Name}: {e.Message}");
            }
            Log.Info($"hideouts: left {c?.Spot.Id ?? "?"} on foot -- in settlement {MobileParty.MainParty.CurrentSettlement?.Name?.ToString() ?? "none"}, " +
                     $"encounter {(PlayerEncounter.Current != null ? "open" : "closed")}");
        }

        /// <summary>The raid has ended or been handed to the encounter: the camp is no longer "visited" by us.</summary>
        internal void RaidOver()
        {
            _inside = null;
            QuietUntil = _t + 20f;
            foreach (Camp c in _camps.Values) { c.Pending.Clear(); c.Taken.Clear(); }
        }

        /// <summary>3.5 E: the camp sees an army it can't hope to hold against and runs. True if it fled.</summary>
        public bool FleeFromArmy(Camp c, bool force = false)
        {
            if (!force)
            {
                if (TestNoFlee) return false;
                float mine = HideoutNative.Strength(MobileParty.MainParty);
                float theirs = c.Spot.Settlement.Parties.Where(p => p.IsBandit).Sum(HideoutNative.Strength);
                if (theirs <= 0f || mine / theirs < BattleSettings.HideoutFleeRatio) return false;
                // Only a column the camp can see: the player's men within the watch ring (half of it in the dark).
                float sees = Campaign.Current.IsNight ? c.Spot.WatchRing * 0.5f : c.Spot.WatchRing;
                int near = Party.PartyPresence.Instance?.PlayerMen.Count(a => (a.Position.AsVec2 - c.Spot.Centre).Length < sees) ?? 0;
                if (near < 10) return false;
                Log.Info($"hideouts: {c.Spot.Id} sees your army ({mine:F0} against {theirs:F0}, {near} men in view) -- the camp flees");
            }
            c.Fled = _t;
            Flights++;
            Vec2 away = (c.Spot.Centre - (Mission.MainAgent?.Position.AsVec2 ?? c.Spot.Centre)).Normalized();
            if (!away.IsNonZero()) away = new Vec2(1f, 0f);
            foreach (MobileParty p in c.Spot.Settlement.Parties.Where(p => p.IsBandit).ToList()) HideoutNative.Flee(p, away);
            // The people run out the far side and are gone once out of sight (their parties are walking off on the map).
            foreach (var (a, _, _) in c.People.ToList())
            {
                if (!a.IsActive()) continue;
                Vec2 to = a.Position.AsVec2 + away * 220f;
                var wp = new WorldPosition(Mission.Scene, new Vec3(to.x, to.y, Mission.Scene.GetTerrainHeight(to, true) + 0.3f));
                a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                a.SetWatchState(Agent.WatchState.Alarmed);
            }
            InformationManager.DisplayMessage(new InformationMessage("The bandits have seen you coming -- they flee their camp!", Colors.Yellow));
            return true;
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon attackerWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (HideoutRaid.Running || affectorAgent == null || affectedAgent == null) return;
            if (affectorAgent != Mission.MainAgent && affectorAgent.Team != Mission.PlayerTeam) return;
            Camp c = CampOfAgent(affectedAgent);
            if (c == null || !c.Wanted) return;
            // Sneaking (sentries armed): a killing blow is a takedown, not a fight -- the camp finds out (or not) through
            // its own alarm AI. Any other blow starts the raid.
            if (c.Sentries.Count > 0 && affectedAgent.Health - blow.InflictedDamage < 1f) return;
            if (_inside != c && !EnterCamp(c)) return;
            // (A missile counts the same: OnAgentHit's affector is the shooter. Relay 11-27, CAMP_FIGHT_PLAN condition 4.)
            HideoutRaid.Begin(c, attackCollisionData.IsMissile ? "you struck first (a missile)" : "you struck first");
        }
    }
}
