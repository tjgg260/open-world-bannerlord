using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "living &lt;save&gt; [time scale]": the open world opened over a loaded campaign. Every 30 s: campaign time, how
    /// far the campaign's parties have moved, the main party's map position (should follow the player) and the
    /// campaign parties shown around the player. Screenshots at 60 s and 120 s, quits at 150 s.
    /// </summary>
    public class AutoTestLiving : MissionBehavior
    {
        private readonly List<string> _results = new List<string>();
        private float _t, _next = 15f, _dt;
        private Dictionary<MobileParty, Vec2> _start;
        private CampaignTime _startTime;
        private int _phase;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public AutoTestLiving()
        {
            Gameplay.Tests.TestResults.FileOwnedElsewhere = true;   // NativeCeiling's lines come in at the end ("pair: ...")
        }

        public override void OnMissionTick(float dt)
        {
            if (AutoTest.Arguments.Any(a => a == "interiors" || a == "portal" || a.StartsWith("people:") || a.StartsWith("story:"))) return;   // Gameplay/Interiors/AutoTestInteriors runs this test
            if (_big > 0 || _soak) HangSampler.StallMs = 700;   // the freezes looked for here last seconds, not minutes
            HangSampler.Arm();
            HangSampler.Beat("living tick");
            _t += dt;
            _dt = dt;
            WatchSiege();
            BattleProfile(dt);
            BattleAt();
            RockList();
            FixField(dt);
            BattleFrames();
            RoutRows();
            if (_soak && _phase != 999) Glide(dt);
            if (_perfAb && _phase != 999) PerfAb(dt);
            if (_snaps != null && _phase != 999) Snaps();
            if (_riverAb != null && _phase != 999) RiverAb(dt);
            if (_decalAb != null && _phase != 999) DecalAb();
            if (_probe != null && _phase != 999) WaterProbe();
            if (_floraEnt != null && !_floraEntDone && _t > 5f && Mission.MainAgent != null) FloraEntity();
            if (_frameAbWanted && _phase != 999)
            {
                if (_frameAb == null) _frameAb = FrameBudgetAb.FromArguments(AutoTest.Arguments, Record);
                _frameAb.Tick(Mission, dt, _t);
            }
            if ((_snaps != null || _riverAb != null || _decalAb != null || _probe != null || _roadRide != null || _rideTour != null || _frameAbWanted || _seasonCycle != null) && !_noEncounters && Campaign.Current != null)
            {
                // No passing party may open an encounter: its conversation camera spoils the views and the frame times.
                // (The pair's world half runs AutoTestPair instead of this behaviour, which holds the campaign itself.)
                _noEncounters = true;
                try { MobileParty.MainParty?.IgnoreByOtherPartiesTill(CampaignTime.HoursFromNow(10000f)); } catch (Exception) { }
            }
            if (_spot != null && _phase != 999) HoldSpot();
            if (_roadWalk && _phase != 999) WalkRoad(dt);
            if (_roadRide != null && _phase != 999) RideRoad(dt);
            if (_rideTour != null && _phase != 999) RideTour(dt);
            if ((_trunkAt != null || _wallHit != null) && _phase != 999) TrunkHit(dt);
            if (_seasonCycle != null && _phase != 999) SeasonCycle(dt);
            if (_phase != 999) Jump();
            if (_hideoutVisit && _phase != 999) VisitHideout();
            if (_phase == 999 || _t < _next || Campaign.Current == null)
            {
                return;
            }
            _next = _t + 30f;
            Agent me = Mission.MainAgent;
            if (_start != null && _siegeTarget == null && AutoTest.Arguments.Length > 2 && AutoTest.Arguments[2] == "siege")
            {
                StartCampaignSiege(me);
            }
            OpenWorldBattles fights = Mission.GetMissionBehavior<OpenWorldBattles>();
            if (_big > 0 && _attacker != null && fights?.PlayerFights == 0 && (!_attacker.IsActive || _attacker.MapEvent != null || _t - _sentAt > 75f))
            {
                // Another party got to it first (a lord's party wiped out the looters on their way), or it never came
                // (a sea raiders' band stayed with its ships): send another.
                Record($"  {_attacker.Name} did not reach the player (active {_attacker.IsActive}, map event {_attacker.MapEvent?.EventType}, {_t - _sentAt:F0} s); sending another");
                _tried.Add(_attacker);
                _attacker = null;
                // (G3 11-13: civon / civoff at town_V1:gate_out ran their full time with no fight -- 5 bands each, none reached the player.)
                // A battleat spot where two bands in a row never reach the player makes no encounter: the run ends now, marked VOID.
                if (_battleAt != null && _tried.Count >= 2 && fights.PlayerFights == 0)
                {
                    Record($"  VOID: no fight started -- {_tried.Count} bands did not reach the player at battleat:{_battleAt} ({_t:F0} s); the run ends now");
                    Record("AUTOTEST DONE");
                    _phase = 999;
                    Utilities.QuitGame();
                    return;
                }
            }
            if (_start != null && _attacker == null && AutoTest.Arguments.Length > 2 && AutoTest.Arguments[2] == "encounter" && FightSettled())
            {
                StartEncounter(me);
            }
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            if (battles != null)
            {
                Record($"  battles: your battles so far {battles.PlayerFights}, other battles shown now {battles.ShownBattles}, " +
                       $"campaign encounter {(PlayerEncounter.Current != null ? "OPEN" : "none")}, last outcome: {battles.LastOutcome}");
                foreach (string r in battles.Report()) Record("    " + r);
                if (OpenWorldBattles.CaptainsGiven + OpenWorldBattles.CaptainsPassedOver + OpenWorldBattles.CaptainMovesThrew + OpenWorldBattles.CaptainRoundsThrew > 0)
                    Record("    " + OpenWorldBattles.CaptainsCounts());
                if (BattleSettings.Raw("fade_mount_after_rider") != null) Record("    " + Gameplay.SafeFade.Report());
                if (_attacker != null)
                {
                    Record($"  attacker {_attacker.Name}: active {_attacker.IsActive}, men {_attacker.MemberRoster.TotalManCount} " +
                           $"(wounded {_attacker.MemberRoster.TotalWounded}), map event {_attacker.MapEvent?.EventType}; " +
                           $"your party {MobileParty.MainParty.MemberRoster.TotalManCount} men (wounded {MobileParty.MainParty.MemberRoster.TotalWounded}), " +
                           $"prisoners {MobileParty.MainParty.PrisonRoster.TotalManCount}");
                }
            }
            if (_siegeTarget != null)
            {
                SiegeTransition st = Mission.GetMissionBehavior<SiegeTransition>();
                Townsfolk folk = Mission.GetMissionBehavior<Townsfolk>();
                Record($"  siege of {_siegeTarget.Name}: campaign under siege {_siegeTarget.IsUnderSiege}; open-world transition " +
                       $"{(Mission.GetMissionBehavior<CampaignSiegeSync>()?.Besieged.Contains(_siegeTarget.StringId) == true ? "running" : "not started")}; " +
                       $"gates {(st?.GatesShutAfter(_siegeTarget.StringId) >= 0f ? $"shut by the guards after {st.GatesShutAfter(_siegeTarget.StringId):F0} s" : "open")}; " +
                       $"townsfolk outside {folk?.Count(_siegeTarget.StringId)}, gone indoors {folk?.Fled}");
            }
            if (_start == null)
            {
                _start = MobileParty.All.Where(p => p.IsActive).ToDictionary(p => p, p => p.Position.ToVec2());
                _startTime = CampaignTime.Now;
                Record($"living world: scene {Mission.SceneName}, player {(me != null ? $"at ({me.Position.x:F0},{me.Position.y:F0})" : "MISSING")}, " +
                       $"campaign {CampaignTime.Now}, {_start.Count} active parties, time scale {CampaignTicker.TimeScale}");
            }
            else
            {
                var moved = _start.Where(kv => kv.Key.IsActive).Select(kv => (kv.Key.Position.ToVec2() - kv.Value).Length * LivingWorld.Scale).ToList();
                double hours = (CampaignTime.Now - _startTime).ToHours;
                Record($"t={_t:F0}s campaign {CampaignTime.Now} (+{hours:F1} h); parties moved: median {Median(moved):F0} m, max {(moved.Count > 0 ? moved.Max() : 0):F0} m " +
                       $"(world scale); {moved.Count(m => m > 1f)} of {moved.Count} moving");
            }
            if (me != null)
            {
                Vec2 map = MobileParty.MainParty.Position.ToVec2();
                Record($"  player ({me.Position.x:F0},{me.Position.y:F0}) -> main party at map ({map.x:F1},{map.y:F1}) = scene {LivingWorld.MapToScene(map)}");
            }
            PartyMirror mirror = Mission.GetMissionBehavior<PartyMirror>();
            Record($"  parties shown around the player: {mirror?.ShownParties}; stragglers caught up out of sight so far: {mirror?.CatchUps}");
            foreach (string r in mirror?.Report() ?? Enumerable.Empty<string>()) Record("    " + r);
            Gameplay.Party.PartyPresence presence = Gameplay.Party.PartyPresence.Instance;
            if (presence != null && Gameplay.Party.PartyPresence.Enabled)
            {
                Record($"  parties at their real size: {presence.Groups} parties, {presence.Walkers} men walking; spawns {presence.Spawns}, fades {presence.Fades}, " +
                       $"catch-ups {presence.CatchUps}, in view {presence.InViewEvents}");
                foreach (string r in presence.Report().Take(6)) Record("    " + r);
            }
            // (Not in frameab runs: a capture stalls the whole-map game 1-1.4 s, and the t=75 / t=135 shots landed inside
            // measured phases -- one 1,151 ms frame added 4.5 ms to a 10 s phase mean.)
            if (!_soak && _spot == null && !_frameAbWanted && _rideTour == null && _t > 55f && _t < 95f) Shot("living_60s");
            if (!_tagChecked && _t > 55f && AutoTest.Arguments.Contains("tagcheck")) TagCheck();
            if (_faceChecks < 2 && _t > (_faceChecks == 0 ? 15f : 75f) && AutoTest.Arguments.Contains("facecheck")) FaceCheck();
            if (!_soak && _spot == null && !_frameAbWanted && _rideTour == null && _t > 115f)
            {
                Shot("living_120s");
            }
            if (_big > 0 && _t > 170f && _t < 210f) Shot("living_big_180s");
            if (_big > 0 && _t > 260f) Shot("living_big_270s");
            if (_spot != null && _t > 95f) Shot("spot_view");
            if (_roadWalk && _road != null) Record($"  road walk: {_roadDone:F0} m of {_roadLength:F0} m along road {_roadIndex}; {_roadSamples} samples, " +
                                                    $"{_roadOnNav} on navmesh, {_roadLinked} of {_roadSteps} 25 m steps walkable (path <= 2x), worst step {_roadWorst}");
            if (_spot != null && AutoTest.Arguments.Contains("daynight") && _t > 25f) Shot($"spot_h{CampaignTicker.Hour:00}");
            if (_roadRide != null && _road != null) RideReport(false);
            if (_hideoutVisit && _t < 110f) return;
            if (_perfAb && _t < 40f + 30f * PerfPhases.Length + 1f) return;
            if (_snaps != null && _t < 20f + SnapPeriod * _snaps.Length + 2f) return;   // every spot gets its full period (was 15 s: 10 spots ended after 7)
            if (_riverAb != null && _t < 25f + 90f + 1f) return;
            if (_decalAb != null && _t < DecalAbStart + 3 * DecalAbPhase + 1f) return;
            if (_probe != null && !_probeDone) return;
            if (_roadRide != null && _t < 20f + _roadRide[1] + 1f) return;
            if (_rideTour != null && !_tourDone) return;
            if ((_trunkAt != null || _wallHit != null) && _trunkTries < TrunkCharges) return;
            if (_seasonCycle != null && !_seasonCycleDone) return;
            if (_roadRide != null && _road != null && !_rideReported) RideReport(true);
            if (_frameAbWanted && (_frameAb == null || !_frameAb.Done)) return;
            if (Gameplay.Tests.NativeCeiling.Running) return;   // worldtown: the ceiling's pair still measuring
            if (Gameplay.Tests.RingHop.Running) return;   // ringhop: still hopping
            if (Gameplay.Tests.StandStill.Running) return;   // standstill: still recording
            if (Gameplay.Tests.ApproachShots.Running) return;   // approachshots: still gliding in
            if (Gameplay.Tests.MarginLook.Running) return;   // marginlook: still photographing the margin swap
            if (Gameplay.Tests.OccProbe.Running) return;   // occprobe: still panning
            if (Gameplay.Tests.TownLevel.Running) return;   // townlevel: still swapping or measuring
            if (Gameplay.Tests.BudgetProbe.Running) return;   // budget: still on its route
            if (_t > (_soak ? _soakSeconds : _big > 0 ? 450f : _spot != null ? 120f : 145f) && !Gameplay.Sieges.SiegeSpike.Running && !Gameplay.World.DayNightTest.Running)
            {
                // The failure policy: any world system that stopped, or settlement that failed, fails the test.
                foreach (string f in Gameplay.World.WorldHealth.Failures) Record("  FAIL: world health: " + f);
                foreach (string l in Gameplay.Tests.TestResults.Lines) Record("  result: " + l);
                Record($"  frame governor: {Gameplay.World.FrameGovernor.Report()}");
                if (AutoTest.Arguments.Contains("mocensus")) foreach (string l in MoCensus()) Record("  " + l);
                RoutRowsFlush();
                Record("AUTOTEST DONE");
                _phase = 999;
                Utilities.QuitGame();
            }
        }

        private MobileParty _attacker;
        private readonly HashSet<MobileParty> _tried = new HashSet<MobileParty>();
        private float _sentAt;

        // "battleprof:D,S[,D2]": the main thread and every worker profiled for S seconds, D seconds after a big<N> battle
        // was filled (and again D2 seconds after it): the serial AI pass, PhysX, managed code, the parallel_for barriers,
        // and how busy each worker is (the "more cores" study).
        private readonly float[] _prof = AutoTest.Arguments.Where(a => a.StartsWith("battleprof:")).Select(a => a.Substring(11).Split(',')
            .Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : 0f).ToArray()).FirstOrDefault();
        private float _filledAt = -1f, _profFrom = -1f, _profMs;
        private int _profIndex, _profFrames;

        private void BattleProfile(float dt)
        {
            if (_prof == null || _prof.Length < 2 || _filledAt < 0f) return;
            if (_profFrom < 0f)
            {
                float start = _profIndex == 0 ? _prof[0] : _profIndex == 1 && _prof.Length > 2 ? _prof[2] : -1f;
                if (start < 0f || _t - _filledAt < start) return;
                _profFrom = _t;
                _profMs = 0f;
                _profFrames = 0;
                Gameplay.Naval.SpawnProfiler.Begin(true);
                return;
            }
            _profMs += dt * 1000f;
            _profFrames++;
            if (_t - _profFrom < _prof[1]) return;
            string label = $"the battle {_t - _filledAt:F0} s after the fill ({_profFrames} frames, mean {_profMs / Math.Max(1, _profFrames):F1} ms; " +
                           $"{Mission.Agents.Count(a => a.IsActive())} active agents)";
            foreach (string line in Gameplay.Naval.SpawnProfiler.End(label)) Record("  " + line);
            _profFrom = -1f;
            _profIndex++;
        }
        private readonly int _big = AutoTest.Arguments.Where(a => a.StartsWith("big") && a.Length > 3 && char.IsDigit(a[3])).Select(a => int.TryParse(a.Substring(3), out int n) ? n : 0).FirstOrDefault();
        // "bigmine:<N>" (G3 11-11, the lone-player fight): the player's party filled to N instead of big<N>'s count, so his side breaks
        // early and he stands alone. "mortal": the hero keeps his mortality (the big test makes him invulnerable so the run lasts).
        private int BigMine => AutoTest.Arguments.Where(a => a.StartsWith("bigmine:")).Select(a => int.TryParse(a.Substring(8), out int n) ? n : -1).Where(n => n >= 0).DefaultIfEmpty(_big).First();
        private static bool KeepMortal => AutoTest.Arguments.Contains("mortal");

        /// <summary>The party culture's basic troop and its upgrades (up to 12 types).</summary>
        private static List<CharacterObject> Line(MobileParty p)
        {
            // "mytroop:<NPCCharacter id>" (test only, R-141): the player's party fills from that troop's line instead of its
            // culture's (pb141_handgonner: the Sulphur Company, to prove guns fire and the AI uses them, not that they are hired).
            string mine = p == MobileParty.MainParty ? AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("mytroop:"))?.Substring(8) : null;
            CharacterObject chosen = mine != null ? TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>(mine) : null;
            CharacterObject basic = chosen ?? p.Party.Culture?.BasicTroop ?? CharacterObject.PlayerCharacter.Culture.BasicTroop;
            var line = new List<CharacterObject>();
            var next = new Queue<CharacterObject>(new[] { basic });
            while (next.Count > 0 && line.Count < 12)
            {
                CharacterObject c = next.Dequeue();
                if (c == null || line.Contains(c)) continue;
                line.Add(c);
                foreach (CharacterObject u in c.UpgradeTargets ?? new CharacterObject[0]) next.Enqueue(u);
            }
            return line;
        }

        private void Fill(MobileParty p, int n)
        {
            List<CharacterObject> line = Line(p);
            int add = n - p.MemberRoster.TotalManCount;
            for (int i = 0; i < line.Count && add > 0; i++)
            {
                p.MemberRoster.AddToCounts(line[i], i == line.Count - 1 ? add : add / (line.Count - i));
                add = n - p.MemberRoster.TotalManCount;
            }
            // "fixedfight": exactly N, so a party already bigger than N is cut down too (the last troop types first).
            for (int i = p.MemberRoster.Count - 1; _fixedFight && i >= 0 && p.MemberRoster.TotalManCount > n; i--)
            {
                TaleWorlds.CampaignSystem.Roster.TroopRosterElement el = p.MemberRoster.GetElementCopyAtIndex(i);
                if (el.Character == null || el.Character.IsHero) continue;
                p.MemberRoster.AddToCounts(el.Character, -Math.Min(el.Number, p.MemberRoster.TotalManCount - n));
            }
            Record($"  {p.Name} filled to {p.MemberRoster.TotalManCount} men ({string.Join(", ", line.Select(c => c.Name.ToString()))})");
        }

        /// <summary>Test: the nearest party hostile to the player (bandits first) is brought 80 m from the player and
        /// told to attack; the player's agent is put under AI control (and kept alive) so it fights on its own.</summary>
        // "settledfight[:<cap s>]": the encounter waits until the settlement loader has gone quiet -- no piece read, deferred body add
        // or settlement burst for 10 s (NativeSettlementLoader.BodyEvents unchanged) -- so the fight measures fighting, not the tail of
        // the initial load (R4F's fight began ~70 s after load with ~500 piece reads in it: 14 of its 15 slowest frames). Cap 600 s.
        private int _settleEv = -1;
        private float _settleQuietFrom, _settleFrom = -1f;
        private bool _settleLogged;
        private bool FightSettled()
        {
            string w = AutoTest.Arguments.FirstOrDefault(x => x == "settledfight" || x.StartsWith("settledfight:"));
            if (w == null || _settleLogged) return true;
            float cap = w.Length > 13 && float.TryParse(w.Substring(13), out float c) ? c : 600f;
            if (_settleFrom < 0f) { _settleFrom = _t; _settleQuietFrom = _t; _settleEv = NativeSettlementLoader.BodyEvents; }
            int ev = NativeSettlementLoader.BodyEvents;
            if (ev != _settleEv) { _settleEv = ev; _settleQuietFrom = _t; }
            bool quiet = _t - _settleQuietFrom >= 10f, timedOut = _t - _settleFrom >= cap;
            if (!quiet && !timedOut) return false;
            _settleLogged = true;
            Record($"  settledfight: {(quiet ? "the loader quiet for 10 s" : $"NOT settled within {cap:F0} s (last loader event {_t - _settleQuietFrom:F0} s ago)")} after waiting " +
                   $"{_t - _settleFrom:F0} s; {NativeSettlementLoader.PieceReadsTotal} piece reads, {NativeSettlementLoader.AddFrames} deferred add frames so far");
            return true;
        }

        private void StartEncounter(Agent me)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            _attacker = MobileParty.All
                .Where(p => p.IsActive && p.MapEvent == null && p.CurrentSettlement == null && p != MobileParty.MainParty && p.MemberRoster.TotalHealthyCount >= 5
                            && !p.IsDisorganized && p.Speed > 0.1f   // a band fresh out of a battle stands still for hours
                            && !p.IsCurrentlyAtSea && !_tried.Contains(p)
                            && p.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)
                            // fixedfight: always a looters band, so the fill gives the same troop line every run (ff0 fought
                            // Sea Raiders and ff20 Forest Bandits: the same 199 fighters, other troops, 12 ms apart in mean).
                            && (!_fixedFight || p.Party.Culture?.StringId == "looters"))
                .OrderBy(p => (p.IsBandit ? 0 : 1) * (_big > 0 ? -1 : 1)).ThenBy(p => (p.Position.ToVec2() - here).Length).FirstOrDefault();
            if (_attacker == null)
            {
                Record("  no hostile party to attack the player");
                return;
            }
            foreach (string a in AutoTest.Arguments)
            {
                // "front<N>": soldiers with full combat AI per side (OpenWorldBattles.FrontLine; front0 = everyone).
                if (a.StartsWith("front") && int.TryParse(a.Substring(5), out int fl)) OpenWorldBattles.FrontLine = fl;
                if (a.StartsWith("reserve")) OpenWorldBattles.ReserveMode = a.Substring(7);   // reservepause / reservenone / reservehold
            }
            if (_big > 0)
            {
                // "big<N>": both sides brought up to N men (the culture's basic troop line, every tier), so the fight is
                // a 2N-man battle. The rosters only change in this test game (it is never saved). A party of thousands
                // does not move on the campaign map (far over its size limit), so the parties meet at their own size
                // and are filled the moment the battle starts; their troop types are handed to the preloader now,
                // as the radius scan would for a real army marching up. (Engaging it by EncounterManager instead opens
                // the campaign's "encounter_meeting" conversation, which killed the game.)
                // (Both stay small until then: a band of looters runs from a party of thousands.)
                Mission.GetMissionBehavior<ArmyPreload>()?.Want(Line(_attacker).Concat(Line(MobileParty.MainParty)));
                OpenWorldBattles.BeforePlayerFight = () =>
                {
                    _filledAt = _t;
                    // "maim:<Wound flags>": the player hero takes these lasting wounds as the fight starts (a maimed lord on the
                    // field for combat_wound_hand_visual: ApplySkeletonScale on a human, 2026-10-26).
                    string maim = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("maim:"));
                    if (maim != null && int.TryParse(maim.Substring(5), out int wounds) && Gameplay.Combat.LastingWounds.Instance != null)
                    {
                        Gameplay.Combat.LastingWounds.Instance.Apply(Hero.MainHero, (Gameplay.Combat.Wound)wounds, "the maim test");
                        Record($"  maim: {Hero.MainHero.Name} now {Gameplay.Combat.LastingWounds.Describe(Hero.MainHero)}");
                    }
                    Fill(_attacker, _big);
                    Fill(MobileParty.MainParty, BigMine);
                    Agent hero = Mission.MainAgent;
                    if (hero != null)
                    {
                        hero.Controller = AgentControllerType.AI;
                        if (!KeepMortal) hero.SetMortalityState(Agent.MortalityState.Invulnerable);
                    }
                };
            }
            // Outward from the nearest settlement (the player starts at a town gate): a spot 50 m east of the gate
            // left the attacker standing at speed 0, no campaign path to the player from there.
            Settlement near = Settlement.All.OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 outward = (here - near.Position.ToVec2()).LengthSquared > 0.01f ? (here - near.Position.ToVec2()).Normalized() : new Vec2(1f, 0f);
            Vec2 at = here + outward * (_big > 0 ? 1f : 4f);
            _attacker.Position = new CampaignVec2(at, true);
            _attacker.Ai.SetDoNotMakeNewDecisions(true);
            _attacker.SetMoveEngageParty(MobileParty.MainParty, MobileParty.NavigationType.Default);
            _sentAt = _t;
            if (_big == 0)
            {
                me.Controller = AgentControllerType.AI;
                me.SetMortalityState(Agent.MortalityState.Invulnerable);
            }
            Record($"  {_attacker.Name} ({_attacker.MemberRoster.TotalHealthyCount} men, {_attacker.MapFaction.Name}) sent to attack the player " +
                   $"({MobileParty.MainParty.MemberRoster.TotalHealthyCount} men) from {(at - here).Length * LivingWorld.Scale:F0} m, outward from {near.Name}; speed {_attacker.Speed:F1}");
        }

        private Settlement _siegeTarget;
        private MobileParty _besieger;
        private string _lastSiegeState;

        /// <summary>Logs every change of the started siege's campaign state (siege event, besieger orders, battles,
        /// the player's encounter) the moment it happens.</summary>
        private void WatchSiege()
        {
            if (_siegeTarget == null || Campaign.Current == null)
            {
                return;
            }
            MobileParty b = _besieger;
            string state = $"siege event {(_siegeTarget.SiegeEvent != null ? "on" : "none")}, under siege {_siegeTarget.IsUnderSiege}; " +
                           (b == null ? "" : $"besieger active {b.IsActive}, besieging {b.BesiegedSettlement?.Name}, camp {(b.BesiegerCamp != null)}, " +
                           $"default {b.DefaultBehavior} short {b.ShortTermBehavior} target {b.TargetSettlement?.Name}, map event {b.MapEvent?.EventType}, men {b.MemberRoster.TotalManCount}; ") +
                           $"settlement map event {_siegeTarget.Party.MapEvent?.EventType}; player encounter {(PlayerEncounter.Current != null ? $"{PlayerEncounter.EncounteredParty?.Name}/{PlayerEncounter.EncounterSettlement?.Name}" : "none")}; " +
                           $"main party in {MobileParty.MainParty.CurrentSettlement?.Name}, besieger camp {MobileParty.MainParty.BesiegerCamp != null}";
            if (state != _lastSiegeState)
            {
                _lastSiegeState = state;
                Record($"  [{_t:F1}s] {state}");
            }
        }

        /// <summary>Test: a real campaign siege on the nearest town (one already under siege in the open world if there
        /// is one, else the nearest lord party at war with the town's owner is moved there and starts one); the player
        /// is put in the town centre to watch the open world follow the campaign.</summary>
        private void StartCampaignSiege(Agent me)
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            var ours = new HashSet<string>(System.IO.File.ReadAllLines(Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv"))
                .Select(l => l.Split('	')[0]));
            Settlement town = Settlement.All.FirstOrDefault(x => x.IsTown && x.IsUnderSiege && ours.Contains(x.StringId));
            if (town == null)
            {
                Vec2 here = LivingWorld.SceneToMap(me.Position.AsVec2);
                foreach (Settlement t in Settlement.All.Where(x => x.IsTown && ours.Contains(x.StringId)).OrderBy(x => (x.Position.ToVec2() - here).Length))
                {
                    MobileParty besieger = MobileParty.AllLordParties
                        .Where(p => p.IsActive && p.MapEvent == null && p.CurrentSettlement == null && p.MemberRoster.TotalManCount > 30 && p.MapFaction.IsAtWarWith(t.MapFaction))
                        .OrderBy(p => (p.Position.ToVec2() - t.Position.ToVec2()).Length).FirstOrDefault();
                    if (besieger == null) continue;
                    besieger.Position = t.GatePosition;
                    besieger.SetMoveBesiegeSettlement(t, MobileParty.NavigationType.Default);
                    besieger.Ai.SetDoNotMakeNewDecisions(true);
                    Campaign.Current.SiegeEventManager.StartSiegeEvent(t, besieger);
                    _besieger = besieger;
                    Record($"  started a campaign siege of {t.Name} ({t.StringId}) by {besieger.Name} ({besieger.MapFaction.Name} vs {t.MapFaction.Name})");
                    town = t;
                    break;
                }
            }
            else
            {
                Record($"  {town.Name} ({town.StringId}) is already under siege in the campaign");
            }
            if (town == null)
            {
                Record("  no town to besiege");
                return;
            }
            _siegeTarget = town;
            Vec2 at = loader?.Centre(town.StringId) ?? LivingWorld.MapToScene(town.Position.ToVec2());
            me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 1f));
            Record($"  player moved into {town.Name} at ({at.x:F0},{at.y:F0})");
        }

        private bool _tagChecked;
        private int _faceChecks;

        /// <summary>"facecheck": the navmesh faces under the spots where sieges counted attackers "inside the castle" on
        /// world faces with id 1 (town_EN1 west wall, town_V1): a 2 m grid, the face index and id at terrain height, early
        /// (before settlements stream in) and again later, with the scene's face count.</summary>
        private void FaceCheck()
        {
            _faceChecks++;
            Scene scene = Mission.Scene;
            foreach ((string name, float x0, float x1, float y0, float y1) in new[] { ("town_EN1", 25439f, 25473f, 25492f, 25531f), ("town_V1", 15670f, 15691f, 20824f, 20859f) })
            {
                var ids = new Dictionary<int, int>();
                var ones = new List<string>();
                int lo = int.MaxValue, hi = -1;
                for (float y = y0; y <= y1; y += 2f)
                    for (float x = x0; x <= x1; x += 2f)
                    {
                        var face = PathFaceRecord.NullFaceRecord;
                        float z = scene.GetTerrainHeight(new Vec2(x, y), true);
                        scene.GetNavMeshFaceIndex(ref face, new Vec3(x, y, z + 0.5f), true);
                        if (!face.IsValid()) { ids[-1] = ids.TryGetValue(-1, out int m) ? m + 1 : 1; continue; }
                        int id = scene.GetIdOfNavMeshFace(face.FaceIndex);
                        ids[id] = ids.TryGetValue(id, out int k) ? k + 1 : 1;
                        if (id % 10 == 1)
                        {
                            lo = Math.Min(lo, face.FaceIndex); hi = Math.Max(hi, face.FaceIndex);
                            if (ones.Count < 6) ones.Add($"({x:F0},{y:F0},{z:F1}) face {face.FaceIndex} group {face.FaceGroupIndex}");
                        }
                    }
                Record($"  facecheck {_faceChecks} at {_t:F0} s {name}: {scene.GetNavMeshFaceCount()} faces in the scene; ids " +
                       string.Join(", ", ids.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}:{kv.Value}")) +
                       (ones.Count > 0 ? $"; id%10==1 face indices {lo}..{hi}: {string.Join("; ", ones)}" : ""));
            }
        }

        /// <summary>"tagcheck": what the world bake kept of town_EN1 once it has streamed in -- entities tagged
        /// outer_gate and sp_* within 400 m of its centre, and the navmesh face ids over it (a 4 m grid, 300 m across):
        /// how many sample points stand on "inside the castle" faces (id % 10 == 1).</summary>
        private void TagCheck()
        {
            _tagChecked = true;
            var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Settlement town = Settlement.Find("town_EN1");
            if (town == null) return;
            Vec2 c = loader?.Centre(town.StringId) ?? LivingWorld.MapToScene(town.Position.ToVec2());
            bool Near(GameEntity e) => (e.GlobalPosition.AsVec2 - c).Length < 400f;
            int gates = Mission.Scene.FindEntitiesWithTag("outer_gate").Count(Near);
            var sp = new Dictionary<string, int>();
            var all = new List<GameEntity>();
            Mission.Scene.GetEntities(ref all);
            foreach (GameEntity e in all)
            {
                if (!Near(e)) continue;
                foreach (string t in e.Tags ?? new string[0])
                    if (t.StartsWith("sp_")) sp[t] = sp.TryGetValue(t, out int n) ? n + 1 : 1;
                foreach (GameEntity ch in e.GetChildren())
                    foreach (string t in ch.Tags ?? new string[0])
                        if (t.StartsWith("sp_")) sp[t] = sp.TryGetValue(t, out int n) ? n + 1 : 1;
            }
            var ids = new Dictionary<int, int>();
            int inside = 0, onNav = 0;
            for (float y = -150f; y <= 150f; y += 4f)
                for (float x = -150f; x <= 150f; x += 4f)
                {
                    Vec2 q = c + new Vec2(x, y);
                    var face = PathFaceRecord.NullFaceRecord;
                    Mission.Scene.GetNavMeshFaceIndex(ref face, new Vec3(q.x, q.y, Mission.Scene.GetTerrainHeight(q, true) + 0.5f), true);
                    if (!face.IsValid()) continue;
                    onNav++;
                    ids[face.FaceGroupIndex] = ids.TryGetValue(face.FaceGroupIndex, out int k) ? k + 1 : 1;
                    if (face.FaceGroupIndex % 10 == 1) inside++;
                }
            Record($"  tagcheck town_EN1 at ({c.x:F0},{c.y:F0}): {all.Count(Near)} root entities within 400 m, outer_gate {gates}, " +
                   $"sp_* {sp.Values.Sum()} ({string.Join(", ", sp.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} {kv.Value}"))})");
            Record($"  tagcheck navmesh over town_EN1: {onNav} of {76 * 76} points on faces, {inside} on id % 10 == 1; ids " +
                   string.Join(", ", ids.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key}:{kv.Value}")));
        }

        private static float Median(List<float> v)
        {
            if (v.Count == 0) return 0f;
            v.Sort();
            return v[v.Count / 2];
        }

        // "soak" argument: 10 minutes, no screenshots, the player gliding at 10 m/s from settlement to settlement
        // (nearest not yet visited each time, over land): settlements stream in and out, new campaign parties come
        // into view -- the stutter soak test.
        private readonly bool _soak = AutoTest.Arguments.Any(a => a.StartsWith("soak"));
        // "soak" = 10 minutes; "soak<minutes>" for longer runs (e.g. soak30): the route grows with it.
        private readonly float _soakSeconds = AutoTest.Arguments.Where(a => a.StartsWith("soak") && a.Length > 4)
            .Select(a => int.TryParse(a.Substring(4), out int m) ? m * 60f : 600f).DefaultIfEmpty(600f).First();
        private List<Vec2> _route;
        private int _leg;
        private Vec2 _glide = Vec2.Invalid;
        private float _offFor;

        // "spot:x,y,lx,ly": from t=20 s the player stands at (x,y) looking towards (lx,ly) -- a fixed view whose frame time
        // the 10 s log lines measure (A/B tests of rendering costs); the test ends at 120 s.
        private readonly float[] _spot = AutoTest.Arguments.Where(a => a.StartsWith("spot:")).Select(a => a.Substring(5).Split(',')
            .Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        private bool _spotSet;
        private int _spotSnaps;
        private bool _spotWalk, _spotWalked;
        private float _nextSpotSnap;

        private void HoldSpot()
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f) return;
            Vec2 at = new Vec2(_spot[0], _spot[1]);
            if (!_spotSet)
            {
                _spotSet = true;
                Record($"  spot: player put at ({at.x:F0},{at.y:F0}) looking at ({_spot[2]:F0},{_spot[3]:F0})");
            }
            if ((me.Position.AsVec2 - at).Length > 2f)
            {
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
            }
            Vec2 d = (new Vec2(_spot[2], _spot[3]) - at).Normalized();
            me.LookDirection = new Vec3(d.x, d.y, -0.05f).NormalizedCopy();
            // "spotsnaps": 12 all-thread snapshots of ordinary frames, 2 s apart from t=50 s (HangSampler's unwound stacks:
            // what the main thread is really doing or waiting on; never together with the sampling profiler).
            if (AutoTest.Arguments.Contains("spotsnaps") && _t >= 50f && _spotSnaps < 12 && _t >= _nextSpotSnap)
            {
                _nextSpotSnap = _t + 2f;
                HangSampler.RequestSnapshot($"ordinary frame {++_spotSnaps}/12 at the spot");
            }
            // "spotwalk": the main thread unwound every ~4 ms from t=50 s to t=90 s (Naval/SpawnProfiler's sampler): inclusive
            // and exclusive shares per native function, and what the waits (ntdll / KERNELBASE on top) were called from.
            // "spotwalkall": every other thread too, ~25 ms apart, and the thread running the physics task in full.
            if (AutoTest.Arguments.Contains("spotwalk") || AutoTest.Arguments.Contains("spotwalkall"))
            {
                if (_t >= 50f && !_spotWalk) { _spotWalk = true; Gameplay.Naval.SpawnProfiler.Begin(AutoTest.Arguments.Contains("spotwalkall")); }
                if (_t >= 90f && _spotWalk && !_spotWalked)
                {
                    _spotWalked = true;
                    foreach (string line in Gameplay.Naval.SpawnProfiler.End("the main thread at the spot, t=50-90 s")) Record("  " + line);
                }
            }
            // The camera too (MissionScreen.CameraBearing / CameraElevation): it keeps whatever pitch it had, so the
            // same spot came out once looking at the ground and once at the sky.
            try
            {
                object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(d.x, d.y, 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.15f });
                }
            }
            catch (Exception)
            {
            }
        }

        private void Glide(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || Campaign.Current == null) return;
            if (_route == null)
            {
                _glide = me.Position.AsVec2;
                _route = new List<Vec2> { _glide };
                var left = Settlement.All.Where(s => s.IsTown || s.IsCastle || s.IsVillage)
                    .Select(s => LivingWorld.MapToScene(s.Position.ToVec2())).ToList();
                while (_route.Count < 40 * Math.Max(1, (int)(_soakSeconds / 600f)) && left.Count > 0)
                {
                    Vec2 last = _route[_route.Count - 1];
                    Vec2 next = left.OrderBy(p => (p - last).LengthSquared).First();
                    left.Remove(next);
                    _route.Add(next);
                }
                Record($"  soak route: {_route.Count - 1} settlements, {Enumerable.Range(1, _route.Count - 1).Sum(i => (_route[i] - _route[i - 1]).Length):F0} m");
            }
            if (_leg + 1 >= _route.Count) return;
            Vec2 to = _route[_leg + 1];
            Vec2 d = to - _glide;
            float step = 10f * dt;
            if (d.Length <= step) { _glide = to; _leg++; return; }
            _glide += d.Normalized() * step;
            var face = PathFaceRecord.NullFaceRecord;
            Vec3 at = new Vec3(_glide.x, _glide.y, Mission.Scene.GetTerrainHeight(_glide, true) + 0.2f);
            Mission.Scene.GetNavMeshFaceIndex(ref face, at, true);
            if (face.IsValid())
            {
                me.TeleportToPosition(at);
                _offFor = 0f;
            }
            else if ((_offFor += dt) > 20f)
            {
                // Long stretch without navmesh (sea, a walled interior): skip to the next settlement.
                Record($"  soak: no navmesh for 20 s towards ({to.x:F0},{to.y:F0}); skipping it");
                _glide = to;
                _leg++;
                _offFor = 0f;
            }
        }

        // "roadwalk": from t=20 s the player is moved along the road (native_roads_<scene>.tsv) nearest to them at walking
        // pace (6 m/s); every 25 m: is there navmesh under the road, and does a navmesh path link it to the previous sample
        // (no longer than twice the straight line)? The smoke test of a world build's roads.
        // "perfab": the frame-time A/B (2026-10-16 regression). The player stands still at the start, looking the same way,
        // and each 30 s phase from t=40 s switches world systems live: all on / road patches off / road patches and
        // prisoner columns off / road patches back / all on again (drift control). Per phase: mean, p50, p90 frame ms,
        // active agents, live road patches, prisoners shown. "perfab_noprison" keeps prisoner columns off from the start.
        private readonly bool _perfAb = AutoTest.Arguments.Any(a => a.StartsWith("perfab"));
        private Vec3 _perfAt = Vec3.Invalid;
        private Vec3 _perfLook;
        private int _perfPhase = -1;
        private readonly List<float> _perfDt = new List<float>();
        private static readonly string[] PerfPhases = { "all on", "roads off", "roads + prisoners off", "prisoners off", "all on again" };

        private void PerfAb(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (!_perfAt.IsValid)
            {
                _perfAt = me.Position;
                _perfLook = me.LookDirection;
                if (AutoTest.Arguments.Contains("perfab_noprison")) BattleSettings.Override("prisoner_column", "0");
            }
            if ((me.Position - _perfAt).Length > 1f) me.TeleportToPosition(_perfAt);
            me.LookDirection = _perfLook;
            int phase = _t < 40f ? -1 : Math.Min(PerfPhases.Length, (int)((_t - 40f) / 30f));
            if (phase != _perfPhase)
            {
                if (_perfPhase >= 0 && _perfPhase < PerfPhases.Length && _perfDt.Count > 0)
                {
                    var s = _perfDt.OrderBy(x => x).ToList();
                    Gameplay.Party.PartyPresence pp = Gameplay.Party.PartyPresence.Instance;
                    Record($"  perfab {PerfPhases[_perfPhase]}: {s.Count} frames, mean {s.Average() * 1000f:F1} ms, p50 {s[s.Count / 2] * 1000f:F1}, " +
                           $"p90 {s[(int)(s.Count * 0.9f)] * 1000f:F1}, max {s[s.Count - 1] * 1000f:F0}; agents {Mission.Agents.Count(a => a.IsActive())}, " +
                           $"road patches {Mission.GetMissionBehavior<RoadStreamer>()?.Live}, walkers {pp?.Walkers}, prisoners {pp?.PrisonersShown}, chains {pp?.ChainsShown}");
                }
                _perfDt.Clear();
                _perfPhase = phase;
                bool roads = phase != 1 && phase != 2;
                bool prisoners = !AutoTest.Arguments.Contains("perfab_noprison") && phase != 2 && phase != 3;
                RoadStreamer.Enabled = roads;
                BattleSettings.Override("prisoner_column", prisoners ? "1" : "0");
                if (phase >= 0 && phase < PerfPhases.Length) Record($"  perfab phase {phase}: {PerfPhases[phase]} (roads {roads}, prisoner columns {prisoners})");
            }
            if (phase >= 0 && phase < PerfPhases.Length && (_t - 40f) % 30f > 5f) _perfDt.Add(dt);   // 5 s settle per phase
        }

        // "snaps:x,y,heading;x,y,heading;...": from t=20 s the player stands at each spot in turn for 15 s, looking along
        // the heading (degrees from north, clockwise, as the playtest snapshots give it), and a screenshot is taken at 12 s
        // (screens/snap_<k>.png) -- the playtest findings revisited after a rebuild.
        private readonly float[][] _snaps = AutoTest.Arguments.Where(a => a.StartsWith("snaps:")).Select(a => a.Substring(6)
            .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(',')
            .Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray()).FirstOrDefault();
        private int _snapShot = -1;
        private bool _noEncounters;
        private float _snapRate;

        /// <summary>Entities with meshes (over 0.8 m across) within r m of a spot that float: the bottom of their bounding
        /// box is over 1.5 m above the terrain under it and a ray cast down from that bottom meets nothing (terrain or a
        /// body) within 1 m. Merlons on towers and planks on walls rest on a body, so only what really hangs in the air
        /// is listed, biggest gap first, for the playtest findings.</summary>
        private void FloatingNear(Vec2 at, float r)
        {
            try
            {
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                var hits = new List<(float Gap, string Text)>();
                // Walled interiors are left out: wall walks, doors and scaffolds there stand on bodies the ray can miss.
                var walls = new List<(Vec2 At, float R)>();
                foreach (string line in System.IO.File.ReadAllLines(Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv")))
                {
                    string[] f = line.Split('	');
                    if (f.Length >= 7 && float.TryParse(f[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) &&
                        float.TryParse(f[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y) &&
                        float.TryParse(f[6], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rr))
                        walls.Add((new Vec2(x, y), rr));
                }
                foreach (GameEntity e in all)
                {
                    Vec3 p = e.GlobalPosition;
                    if ((p.AsVec2 - at).Length > r || e.GetMetaMesh(0) == null || e.HasTag("cwe_water") || (e.Name ?? "").Contains("water_plane")) continue;   // water stands over its bed
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                    if (Math.Max(hi.x - lo.x, Math.Max(hi.y - lo.y, hi.z - lo.z)) < 0.8f) continue;
                    Vec2 c = new Vec2((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f);
                    float g = Mission.Scene.GetTerrainHeight(c, true);
                    foreach (Vec2 k in new[] { new Vec2(lo.x, lo.y), new Vec2(hi.x, lo.y), new Vec2(lo.x, hi.y), new Vec2(hi.x, hi.y) })
                        g = Math.Max(g, Mission.Scene.GetTerrainHeight(k, true));
                    if (lo.z - g < 1.5f) continue;
                    float ground = lo.z - Mission.Scene.GetTerrainHeight(c, true), gap = ground;
                    if (Mission.Scene.RayCastForClosestEntityOrTerrain(new Vec3(c.x, c.y, lo.z - 0.05f), new Vec3(c.x, c.y, lo.z - ground - 1f), out float dist, 0.05f, BodyFlags.None))
                        gap = Math.Min(gap, dist + 0.05f);
                    if (gap < 1f || gap > 300f || PartOfGrounded(e) || walls.Any(w => (c - w.At).Length < w.R)) continue;   // > 300 m: interior pockets
                    hits.Add((gap, $"{e.Name}{(e.Parent != null ? " (in " + e.Parent.Name + ")" : "")} at ({c.x:F0},{c.y:F0}) {gap:F1} m in the air" +
                                   (gap < ground - 0.5f ? $" over a body ({ground:F1} m over the ground)" : "")));
                }
                Record($"    floating within {r:F0} m: {hits.Count}" + (hits.Count > 0 ? ": " + string.Join("; ", hits.OrderByDescending(h => h.Gap).Take(15).Select(h => h.Text)) : ""));
            }
            catch (Exception ex)
            {
                Record($"    floating check failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Water and boats within r m of a snap spot (coordinator, 2026-10-19: a harbour must have water and its
        /// boats must float): water planes (baked cwe_water or streamed), and per boat prop (ship_ / boat prefabs) the
        /// water plane over it -- afloat when one covers it within 1.5 m of its hull height over lower ground.</summary>
        private void WaterNear(Vec2 at, float r)
        {
            try
            {
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                var planes = new List<(Vec3 Lo, Vec3 Hi)>();
                var boats = new List<GameEntity>();
                foreach (GameEntity e in all)
                {
                    Vec3 p = e.GlobalPosition;
                    if ((p.AsVec2 - at).Length > r + 400f) continue;
                    string n = e.Name ?? "", pf = e.GetPrefabName() ?? "";
                    if (e.HasTag("cwe_water") || n.Contains("water_plane") || pf.Contains("water_plane"))
                    {
                        if (e.IsVisibleIncludeParents()) planes.Add((e.GlobalBoxMin, e.GlobalBoxMax));
                    }
                    else if ((p.AsVec2 - at).Length <= r && (IsHull(pf) || IsHull(n) || IsHull(e.GetMetaMesh(0)?.GetName() ?? "")))
                    {
                        boats.Add(e);
                    }
                }
                int near = planes.Count(q => DistToBox(at, q.Lo, q.Hi) <= r);
                var lines = new List<string>();
                int afloat = 0;
                foreach (GameEntity b in boats)
                {
                    Vec3 p = b.GlobalPosition;
                    float ground = Mission.Scene.GetTerrainHeight(p.AsVec2, true);
                    float water = float.NegativeInfinity;
                    foreach ((Vec3 lo, Vec3 hi) in planes)
                        if (p.x >= lo.x && p.x <= hi.x && p.y >= lo.y && p.y <= hi.y) water = Math.Max(water, hi.z);
                    bool ok = !float.IsNegativeInfinity(water) && Math.Abs(water - p.z) < 1.5f && ground < water;
                    if (ok) afloat++;
                    lines.Add($"{b.GetPrefabName()} at ({p.x:F0},{p.y:F0}) hull {p.z:F1}, ground {ground:F1}, " +
                              (float.IsNegativeInfinity(water) ? "no water over it" : $"water {water:F1}") + (ok ? " AFLOAT" : " AGROUND"));
                }
                Record($"    water within {r:F0} m: {near} water planes; boats {boats.Count}, afloat {afloat}, aground {boats.Count - afloat}" +
                       (lines.Count > 0 ? ": " + string.Join("; ", lines.Take(10)) : ""));
            }
            catch (Exception ex)
            {
                Record($"    water check failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>A boat hull (bake_entities.BOATS): streamed copies may have lost their prefab name, so the entity
        /// and mesh names count too (a mesh name may carry a .lod suffix).</summary>
        private static bool IsHull(string n) =>
            System.Text.RegularExpressions.Regex.IsMatch(n ?? "", @"^(ship_[a-z]|ship_fishing|fishing_boat|dromon|longship|rowboat)(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static float DistToBox(Vec2 p, Vec3 lo, Vec3 hi)
        {
            float dx = Math.Max(0f, Math.Max(lo.x - p.x, p.x - hi.x)), dy = Math.Max(0f, Math.Max(lo.y - p.y, p.y - hi.y));
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>A piece of a structure that stands on the ground (a merlon of a tower, a door in a wall): some
        /// ancestor below the world's own groups (cwe_*) reaches down to the terrain. Interior pockets (cwe_in*, high
        /// above their settlements) count as grounded too.</summary>
        private bool PartOfGrounded(GameEntity e)
        {
            for (GameEntity p = e.Parent; p != null; p = p.Parent)
            {
                string n = p.Name ?? "";
                if (n.StartsWith("cwe_in", StringComparison.Ordinal)) return true;
                if (n.StartsWith("cwe_", StringComparison.Ordinal)) return false;
                Vec3 lo = p.GlobalBoxMin, hi = p.GlobalBoxMax;
                if (lo.z - Mission.Scene.GetTerrainHeight(new Vec2((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f), true) < 1.5f) return true;
            }
            return false;
        }

        private const float SnapPeriod = 24f;
        private int _overview = -1;
        private object _overviewCam;

        /// <summary>"snaps:x,y,heading;...": from t=20 s the player stands at each spot in turn for 24 s. At 12 s a shot
        /// from the player's view (snap_k), at 20 s an overview from 30 m up and 40 m back along the heading (snapo_k,
        /// through MissionScreen.CustomCamera). The hour is forced ("snaphour:H", default 11) and the parties near the
        /// player are hidden (PartyPresence.HiddenForTests), so the shots are of the ground and its water.</summary>
        private bool _dumpedNear;

        /// <summary>"dumpnear:x,y,r" (with snaps): once the player stands within r of (x,y), every entity with a mesh within r
        /// is logged -- name, its first mesh, global scale and world box -- largest first (a mis-scaled or wrong-mesh prop).</summary>
        private void DumpNear(Vec2 player)
        {
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("dumpnear:"));
            if (arg == null) { _dumpedNear = true; return; }
            float[] v = arg.Substring(9).Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var c = new Vec2(v[0], v[1]);
            float r = v.Length > 2 ? v[2] : 250f;
            if ((player - c).Length > r) return;
            _dumpedNear = true;
            var all = new List<GameEntity>();
            Mission.Scene.GetEntities(ref all);
            var hits = new List<(float Size, string Line)>();
            foreach (GameEntity e in all)
            {
                MatrixFrame f = e.GetGlobalFrame();
                if ((f.origin.AsVec2 - c).Length > r) continue;
                string mesh = e.GetMetaMesh(0)?.GetName();
                if (mesh == null) continue;
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                float size = Math.Max(hi.x - lo.x, Math.Max(hi.y - lo.y, hi.z - lo.z));
                hits.Add((size, $"{e.Name} mesh {mesh} at ({f.origin.x:F0},{f.origin.y:F0},{f.origin.z:F1}) scale {f.rotation.s.Length:F2}x{f.rotation.f.Length:F2}x{f.rotation.u.Length:F2} " +
                               $"box {hi.x - lo.x:F1}x{hi.y - lo.y:F1}x{hi.z - lo.z:F1} m, parent {e.Parent?.Name ?? "-"}"));
            }
            Record($"  dumpnear ({c.x:F0},{c.y:F0}) r {r:F0}: {hits.Count} entities with a mesh of {all.Count}; largest 40:");
            foreach (var h in hits.OrderByDescending(x => x.Size).Take(40)) Record("    " + h.Line);
        }

        private void Snaps()
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f) return;
            if (!Gameplay.Party.PartyPresence.HiddenForTests)
            {
                Gameplay.Party.PartyPresence.HiddenForTests = true;
                float hour = 11f;
                foreach (string a in AutoTest.Arguments.Where(x => x.StartsWith("snaphour:")))
                    float.TryParse(a.Substring(9), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hour);
                if (hour >= 0f) CampaignTicker.ForcedHour = hour;
                foreach (string a in AutoTest.Arguments.Where(x => x.StartsWith("snaprate:")))
                    float.TryParse(a.Substring(9), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _snapRate);
                Record($"  snaps: hour forced to {hour:F1}{(_snapRate > 0f ? $", moving {_snapRate:F3} h a real second" : "")}, parties hidden");
            }
            // snaprate:R: the forced hour moves R game hours a real second (the user's free play ran a day in ~13 min, 0.03).
            if (_snapRate > 0f && CampaignTicker.ForcedHour >= 0f) CampaignTicker.ForcedHour = (CampaignTicker.ForcedHour + _snapRate * _dt) % 24f;
            int k = (int)((_t - 20f) / SnapPeriod);
            float local = (_t - 20f) - k * SnapPeriod;
            object top = null;
            try { top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null); }
            catch (Exception) { }
            if (top != null && top.GetType().Name != "MissionScreen") top = null;
            if (k >= _snaps.Length)
            {
                SetOverview(top, null);
                return;
            }
            float[] s = _snaps[k];
            var at = new Vec2(s[0], s[1]);
            if (local >= 14f && !_dumpedNear) DumpNear(me.Position.AsVec2);
            if ((me.Position.AsVec2 - at).Length > 1.5f)
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
            float h = s[2] * (float)Math.PI / 180f;
            var d = new Vec2((float)Math.Sin(h), (float)Math.Cos(h));
            me.LookDirection = new Vec3(d.x, d.y, -0.1f).NormalizedCopy();
            try
            {
                if (top != null)
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(d.x, d.y, 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.12f });
                }
            }
            catch (Exception)
            {
            }
            if (_flickerTrace && local > 3f && local < 11f) FlickerSample(k);
            if (_flickerTrace && local >= 11f && _flickerSpot == k) FlickerReport(k);
            if (_snapShot < k && local > 12f)
            {
                _snapShot = k;
                Record($"  snaps {k}: at ({s[0]:F0},{s[1]:F0}) heading {s[2]:F0}, ground {Mission.Scene.GetTerrainHeight(at, true):F1}");
                // "snapstandins": settlements within 400 m -- all pieces in, and whether the far stand-in still draws (the field
                // mound, 2026-10-26). Opt-in: it reads every stand-in's box, far shells mid-swap included, and the far13 repro
                // of 2026-10-27 crashed 1 ms after it (a worker's frame-move task, Native+0x32939A) -- kept out of that test.
                if (AutoTest.Arguments.Contains("snapstandins"))
                foreach (var st in NativeSettlementLoader.StandIns())
                {
                    // (by its box centre: a stand-in root can sit at the origin with its pieces placed in world coordinates)
                    Vec2 c = st.Far == null ? Vec2.Invalid : ((st.Far.GlobalBoxMin + st.Far.GlobalBoxMax) * 0.5f).AsVec2;
                    if (st.Far == null || (c - at).Length > 400f) continue;
                    Record($"    {st.Id}: pieces all in {st.Shown}, far stand-in {st.Far.Name} visible {st.Far.IsVisibleIncludeParents()} at {(c - at).Length:F0} m");
                }
                Shot($"snap_{k}");
                FloatingNear(at, 150f);
                WaterNear(at, 250f);
            }
            if (local > 13f && local < 21f && _overview != k)
            {
                // From 30 m up and 40 m back, looking down at the spot -- or "snapup:H,B,A": H m up, B m back, looking at the
                // ground A m ahead (a footprint seen from high above, e.g. snapup:300,0,600).
                float up = 30f, back = 40f, ahead = 0f;
                string su = AutoTest.Arguments.FirstOrDefault(x => x.StartsWith("snapup:"));
                if (su != null)
                {
                    float[] u = su.Substring(7).Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    up = u[0];
                    if (u.Length > 1) back = u[1];
                    if (u.Length > 2) ahead = u[2];
                }
                Vec2 look = at + d * ahead;
                Vec3 target = new Vec3(look.x, look.y, Mission.Scene.GetTerrainHeight(look, true));
                Vec3 eye = new Vec3(at.x - d.x * back, at.y - d.y * back, Mission.Scene.GetTerrainHeight(at, true) + up);
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = eye;
                f.rotation.f = (target - eye).NormalizedCopy();
                f.rotation.u = Vec3.Up;
                f.rotation.s = Vec3.CrossProduct(f.rotation.f, f.rotation.u).NormalizedCopy();
                f.rotation.u = Vec3.CrossProduct(f.rotation.s, f.rotation.f);
                Camera cam = Camera.CreateCamera();
                cam.Frame = f;
                cam.SetFovVertical(60f * (float)Math.PI / 180f, 16f / 10f, 0.1f, 5000f);
                SetOverview(top, cam);
                _overview = k;
            }
            if (local > 20f && _overview == k && _overviewCam != null)
            {
                Shot($"snapo_{k}");
                SetOverview(top, null);
            }
        }

        // "flickertrace" (snaps mode; the user's night flicker, 2026-10-19): from 3 to 11 s at each spot, every frame, the
        // live atmosphere block (scene+0x33F0..0x3740, 212 floats) and its render copy (+0x3750) are compared with the
        // frame before: per float how often it changed and how often it flipped back to the value two frames before (two
        // writers fighting). Also the render sun (+0x425C), the director's curve / sun-write counters and whether an
        // interior owns the sky. The most-flipping offsets are logged with their values.
        private readonly bool _flickerTrace = AutoTest.Arguments.Contains("flickertrace");
        private int _flickerSpot = -1, _flickerFrames;
        private float[] _fl0, _fl1, _fc0, _fc1;
        private int[] _flChanges, _flFlips, _fcChanges, _fcFlips;
        private List<(int Frame, float Value)>[] _flSeq;   // the first changes of each live float (frame, new value)
        private int _flInteriorToggles, _flSunFlips, _flCurves0, _flWrites0;
        private bool _flInterior;
        private Vec3 _flSun0, _flSun1;

        private static float[] ReadFloats(IntPtr p, int n)
        {
            var v = new float[n];
            var raw = new int[n];
            System.Runtime.InteropServices.Marshal.Copy(p, raw, 0, n);
            for (int i = 0; i < n; i++) v[i] = BitConverter.ToSingle(BitConverter.GetBytes(raw[i]), 0);
            return v;
        }

        private void FlickerSample(int k)
        {
            Scene scene = Mission.Scene;
            IntPtr b = Gameplay.World.AtmosphereBlock.Ptr(scene);
            if (b == IntPtr.Zero) return;
            const int n = (0x3740 - 0x33F0) / 4;
            float[] live = ReadFloats(b + 0x33F0, n), copy = ReadFloats(b + 0x3750, n);
            Vec3 sun = new Vec3(BitConverter.ToSingle(BitConverter.GetBytes(System.Runtime.InteropServices.Marshal.ReadInt32(b + 0x425C)), 0),
                                BitConverter.ToSingle(BitConverter.GetBytes(System.Runtime.InteropServices.Marshal.ReadInt32(b + 0x4260)), 0),
                                BitConverter.ToSingle(BitConverter.GetBytes(System.Runtime.InteropServices.Marshal.ReadInt32(b + 0x4264)), 0));
            bool interior = Gameplay.Interiors.InteriorLighting.Active;
            var dir = Gameplay.World.AtmosphereDirector.Current;
            if (_flickerSpot != k)
            {
                _flickerSpot = k;
                _flickerFrames = 0;
                _flChanges = new int[n]; _flFlips = new int[n]; _fcChanges = new int[n]; _fcFlips = new int[n];
                _flSeq = new List<(int, float)>[n];
                _fl0 = _fl1 = null; _fc0 = _fc1 = null;
                _flInteriorToggles = _flSunFlips = 0;
                _flInterior = interior;
                _flSun0 = _flSun1 = sun;
                _flCurves0 = dir?.CurveEvaluations ?? 0;
                _flWrites0 = dir?.SunWrites ?? 0;
            }
            _flickerFrames++;
            if (_fl1 != null)
                for (int i = 0; i < n; i++)
                    if (live[i] != _fl1[i] && !(float.IsNaN(live[i]) && float.IsNaN(_fl1[i])))
                    {
                        if (_flSeq[i] == null) _flSeq[i] = new List<(int, float)>();
                        if (_flSeq[i].Count < 14) _flSeq[i].Add((_flickerFrames, live[i]));
                    }
            Count(live, ref _fl0, ref _fl1, _flChanges, _flFlips);
            Count(copy, ref _fc0, ref _fc1, _fcChanges, _fcFlips);
            if ((sun - _flSun1).LengthSquared > 1e-10f && (sun - _flSun0).LengthSquared < 1e-12f) _flSunFlips++;
            _flSun0 = _flSun1; _flSun1 = sun;
            if (interior != _flInterior) { _flInteriorToggles++; _flInterior = interior; }
        }

        private static void Count(float[] v, ref float[] prev2, ref float[] prev1, int[] changes, int[] flips)
        {
            if (prev1 != null)
            {
                for (int i = 0; i < v.Length; i++)
                {
                    if (v[i] == prev1[i] || (float.IsNaN(v[i]) && float.IsNaN(prev1[i]))) continue;
                    changes[i]++;
                    if (prev2 != null && v[i] == prev2[i]) flips[i]++;
                }
            }
            prev2 = prev1;
            prev1 = v;
        }

        private void FlickerReport(int k)
        {
            _flickerSpot = -2 - k;   // reported
            var dir = Gameplay.World.AtmosphereDirector.Current;
            string Top(int[] flips, int[] changes, float[] last)
            {
                var idx = Enumerable.Range(0, flips.Length).Where(i => changes[i] > 0).OrderByDescending(i => flips[i]).ThenByDescending(i => changes[i]).Take(8);
                return string.Join(", ", idx.Select(i => $"+0x{0x33F0 + 4 * i:X} changed {changes[i]} flipped {flips[i]} (now {last?[i]:G4})"));
            }
            Record($"    flicker trace {k}: {_flickerFrames} frames, director curves {(dir?.CurveEvaluations ?? 0) - _flCurves0}, sun writes {(dir?.SunWrites ?? 0) - _flWrites0}, " +
                   $"on moon {dir?.OnMoon}, light hour {dir?.LightHour:F2}, render sun flips {_flSunFlips}, interior toggles {_flInteriorToggles}");
            Record($"      live block: {Top(_flFlips, _flChanges, _fl1)}");
            Record($"      render copy (+0x3750, offsets as the live block): {Top(_fcFlips, _fcChanges, _fc1)}");
            // The value sequences of the most-changed floats other than the sun's angles (+0x348C, +0x3490): frame:value.
            foreach (int i in Enumerable.Range(0, _flChanges.Length).Where(i => _flSeq[i] != null && 0x33F0 + 4 * i != 0x348C && 0x33F0 + 4 * i != 0x3490)
                                         .OrderByDescending(i => _flChanges[i]).Take(4))
                Record($"      +0x{0x33F0 + 4 * i:X} sequence: {string.Join(" ", _flSeq[i].Select(e => $"{e.Frame}:{e.Value:G5}"))}");
        }

        private void SetOverview(object top, Camera cam)
        {
            if (top == null || (cam == null && _overviewCam == null)) return;
            try
            {
                top.GetType().GetProperty("CustomCamera")?.SetValue(top, cam);
                _overviewCam = cam;
            }
            catch (Exception ex)
            {
                Record($"    overview camera failed: {ex.GetType().Name}: {ex.Message}");
                _overviewCam = null;
            }
        }

        // "riverab:x,y,heading": the river planes' frame cost. The player stands at (x, y) looking along the heading; from
        // t=25 s three 30 s phases: the world's river planes (cwe_rivers) shown / hidden / shown, each logging the mean,
        // p50 and p90 frame ms.
        private readonly float[] _riverAb = AutoTest.Arguments.Where(a => a.StartsWith("riverab:")).Select(a => a.Substring(8).Split(',').Take(3)
            .Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        // "riverab:x,y,heading,<group>": any other baked group instead of cwe_rivers (e.g. cwe_road_decals, cwe_roadside).
        private readonly string _abGroup = AutoTest.Arguments.Where(a => a.StartsWith("riverab:")).Select(a => a.Substring(8).Split(','))
            .Select(f => f.Length > 3 ? f[3] : "cwe_rivers").FirstOrDefault();
        private int _riverPhase = -1;
        // "waterprobe:x,y;x,y;...": One Water Field S1's in-game check (s5_region1/DRY_LAND_ENGINE_ROUTE.md: "no water at the
        // point, IsInWater false"): the main agent stands at each point 8 s; then one line with the ground, the engine's own water
        // query there (Scene.GetWaterLevelAtPosition, no waves: cave A reads the field), WorldWater.LevelAt, whether the field is
        // published, and the agent's IsInWater and height. Pair it with set:water_field_query=0 / 1.
        private readonly Vec2[] _probe = AutoTest.Arguments.Where(a => a.StartsWith("waterprobe:")).Select(a => a.Substring(11).Split(';')
            .Where(s => s.Contains(',')).Select(s => s.Split(',')).Select(f => new Vec2(float.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture),
                float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture))).ToArray()).FirstOrDefault();
        private int _probeAt = -1;
        private float _probeSince;
        private bool _probeDone;
        private const float ProbeStart = 30f, ProbeDwell = 8f;

        private void WaterProbe()
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < ProbeStart || _probeDone) return;
            if (_probeAt < 0 || _t - _probeSince >= ProbeDwell)
            {
                if (_probeAt >= 0)
                {
                    Vec2 q = _probe[_probeAt];
                    Scene sc = Mission.Scene;
                    float ground = sc.GetTerrainHeight(q, true), engine = sc.GetWaterLevelAtPosition(q, true, false);
                    float field = Gameplay.Naval.WorldWater.LevelAt(sc, q);
                    Record($"  waterprobe ({q.x:F0},{q.y:F0}): ground {ground:F2}, engine level {engine:F2}, WorldWater {field:F2} " +
                           $"(field {(Gameplay.World.WaterField.Active ? "published" : "off")}), agent in water {me.IsInWater()}, " +
                           $"agent z {me.Position.z:F2} ({(me.Position.AsVec2 - q).Length:F1} m from the point)");
                }
                _probeAt++;
                if (_probeAt >= _probe.Length) { _probeDone = true; Record($"  waterprobe: {_probe.Length} points done"); return; }
                Vec2 p = _probe[_probeAt];
                me.TeleportToPosition(new Vec3(p.x, p.y, Mission.Scene.GetTerrainHeight(p, true) + 0.2f));
                _probeSince = _t;
            }
        }

        // "frameab:x,y,heading;...": the frame budget by group at each spot (FrameBudgetAb).
        private readonly bool _frameAbWanted = AutoTest.Arguments.Any(a => a.StartsWith("frameab:"));
        private FrameBudgetAb _frameAb;
        private readonly List<float> _riverDt = new List<float>();
        private GameEntity _rivers;

        private void RiverAb(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f) return;
            var at = new Vec2(_riverAb[0], _riverAb[1]);
            if ((me.Position.AsVec2 - at).Length > 1.5f)
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
            float h = _riverAb[2] * (float)Math.PI / 180f;
            me.LookDirection = new Vec3((float)Math.Sin(h), (float)Math.Cos(h), -0.15f).NormalizedCopy();
            if (_rivers == null) _rivers = Mission.Scene.FindEntityWithName(_abGroup);
            int phase = _t < 25f ? -1 : (int)((_t - 25f) / 30f);
            if (phase != _riverPhase)
            {
                if (_riverPhase >= 0 && _riverPhase < 3 && _riverDt.Count > 0)
                {
                    var s = _riverDt.OrderBy(x => x).ToList();
                    Record($"  riverab {(_riverPhase == 1 ? "planes hidden" : "planes shown")}: {s.Count} frames, mean {s.Average() * 1000f:F1} ms, " +
                           $"p50 {s[s.Count / 2] * 1000f:F1}, p90 {s[(int)(s.Count * 0.9f)] * 1000f:F1}");
                }
                _riverDt.Clear();
                _riverPhase = phase;
                if (_rivers != null && phase >= 0 && phase < 3) _rivers.SetVisibilityExcludeParents(phase != 1);
                if (phase == 0) Record($"  riverab: {_abGroup} {(_rivers != null ? "found, " + _rivers.ChildCount + " children" : "NOT found")}");
            }
            if (phase >= 0 && phase < 3 && (_t - 25f) % 30f > 4f) _riverDt.Add(dt);
        }

        // "decalab:x,y,heading" (D067): do the packed road decals draw? rm89vc6 has 20,429 road_part decals in its settlement
        // packs (stream_settlements' "r" pieces, identity frame), two within 4 m of pair_hero w_valley_sargot_from_road, and no
        // shot shows one. The player stands at (x, y) looking along the heading; from DecalAbStart three phases of
        // DecalAbPhase s, a shot 4 s into each: (a) the decals as loaded, (b) every road_part within DecalAbReach m hidden,
        // (c) shown again after Decal.CheckAndRegisterToDecalSet on each. a = b: they do not draw; c != b: registering is the
        // fix. Logs how many it found, the nearest's material, position against the ground, and visibility.
        private readonly float[] _decalAb = AutoTest.Arguments.Where(a => a.StartsWith("decalab:")).Select(a => a.Substring(8).Split(',').Take(3)
            .Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        private const float DecalAbStart = 40f, DecalAbPhase = 10f, DecalAbReach = 80f;
        private int _decalPhase = -1;
        private List<GameEntity> _decals;

        private void DecalAb()
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || _decalAb.Length < 3) return;
            var at = new Vec2(_decalAb[0], _decalAb[1]);
            if ((me.Position.AsVec2 - at).Length > 1.5f)
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
            float h = _decalAb[2] * (float)Math.PI / 180f;
            me.LookDirection = new Vec3((float)Math.Sin(h), (float)Math.Cos(h), -0.12f).NormalizedCopy();
            if (_t < DecalAbStart) return;
            int phase = (int)((_t - DecalAbStart) / DecalAbPhase);
            if (phase > 2) return;
            if (phase != _decalPhase)
            {
                _decalPhase = phase;
                if (_decals == null)
                {
                    _decals = new List<GameEntity>();
                    var all = new List<GameEntity>();
                    Mission.Scene.GetEntities(ref all);
                    var seen = new HashSet<GameEntity>();
                    void Take(GameEntity e)
                    {
                        if (e == null || !seen.Add(e)) return;
                        if (e.Name == "road_part" && (e.GlobalPosition.AsVec2 - at).Length < DecalAbReach) _decals.Add(e);
                        for (int i = 0; i < e.ChildCount; i++) Take(e.GetChild(i));
                    }
                    foreach (GameEntity e in all) Take(e);
                    GameEntity n = _decals.OrderBy(e => (e.GlobalPosition.AsVec2 - at).Length).FirstOrDefault();
                    if (n == null) Record($"  decalab: no road_part within {DecalAbReach:F0} m of ({at.x:F0},{at.y:F0}) ({all.Count} entities walked)");
                    else
                    {
                        Vec3 p = n.GlobalPosition;
                        var d = n.GetComponentCount(GameEntity.ComponentType.Decal) > 0 ? n.GetComponentAtIndex(0, GameEntity.ComponentType.Decal) as Decal : null;
                        Record($"  decalab: {_decals.Count} road_part within {DecalAbReach:F0} m; nearest {(p.AsVec2 - at).Length:F1} m at ({p.x:F1},{p.y:F1},{p.z:F2}), " +
                               $"ground {Mission.Scene.GetTerrainHeight(p.AsVec2, true):F2}, decal component {(d != null ? "yes, material " + (d.GetMaterial()?.Name ?? "null") : "NONE")}, " +
                               $"visible {n.IsVisibleIncludeParents()}, parent {n.Parent?.Name ?? "-"}");
                    }
                }
                foreach (GameEntity e in _decals) e.SetVisibilityExcludeParents(phase != 1);
                if (phase == 2)
                {
                    int reg = 0;
                    foreach (GameEntity e in _decals)
                        for (int i = 0; i < e.GetComponentCount(GameEntity.ComponentType.Decal); i++)
                            if (e.GetComponentAtIndex(i, GameEntity.ComponentType.Decal) is Decal d) { d.CheckAndRegisterToDecalSet(); reg++; }
                    Record($"  decalab: {reg} decal components registered to the decal set");
                }
            }
            if ((_t - DecalAbStart) % DecalAbPhase > 4f) Shot("decalab_" + "abc"[phase] + (phase == 0 ? "_as_loaded" : phase == 1 ? "_hidden" : "_registered"));
        }

        // "floraent:<flora variation>,x,y" (S5's entity route, the far-flora test of 2026-10-26): one tree of a flora kind as a
        // plain entity on the ground at (x, y), beside the flora system's trees in the test's shots -- the meta mesh of that
        // name if the engine has one, else the variation's lod0 meshes from flora_kinds.xml ("<name>.<k>.lod0") in a meta
        // mesh of our own (no LODs, no body). Logs which route it took and the entity's box.
        private readonly string[] _floraEnt = AutoTest.Arguments.Where(a => a.StartsWith("floraent:")).Select(a => a.Substring(9).Split(',')).FirstOrDefault();
        private bool _floraEntDone;

        private void FloraEntity()
        {
            _floraEntDone = true;
            try
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string name = _floraEnt[0];
                var at = new Vec2(float.Parse(_floraEnt[1], inv), float.Parse(_floraEnt[2], inv));
                MetaMesh mm = MetaMesh.GetCopy(name, false, true);
                string route = "its meta mesh";
                if (mm == null)
                {
                    mm = MetaMesh.CreateMetaMesh(name);
                    var used = new List<string>();
                    for (int k = 0; k < 4; k++)
                    {
                        Mesh m = Mesh.GetFromResource($"{name}.{k}.lod0");
                        if (m == null) continue;
                        mm.AddMesh(m.CreateCopy(), 0u);
                        used.Add($"{name}.{k}.lod0");
                    }
                    route = used.Count > 0 ? "no meta mesh; meshes " + string.Join(", ", used) : "no meta mesh and no lod0 meshes";
                    if (used.Count == 0) { Record($"  floraent: {name}: {route}"); return; }
                }
                GameEntity e = GameEntity.CreateEmpty(Mission.Scene, false);
                e.Name = "cwe_floraent_" + name;
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                e.SetGlobalFrame(f);
                e.AddMultiMesh(mm);
                Record($"  floraent: {name} at ({f.origin.x:F1},{f.origin.y:F1},{f.origin.z:F1}), {route}; box {e.GlobalBoxMin} .. {e.GlobalBoxMax}, " +
                       $"{(f.origin.AsVec2 - Mission.MainAgent.Position.AsVec2).Length:F0} m from the player");
            }
            catch (Exception ex) { Record($"  floraent: failed -- {ex.GetType().Name}: {ex.Message}"); }
        }

        // "roadride[:speed,seconds]" (default 48 m/s for 600 s; launch with horse=4): the fast-horse ride -- from t=20 s
        // the player is carried back and forth along the longest road (1.5 km or more) within 3 km of the start, at the
        // speed of the 4x horse, so the grass stream re-centres every ~2 s as it does in play. Every 30 s: private bytes,
        // working set and the grass gather's draw buckets (FloraStream.BucketReport) -- the watch for the out-of-memory
        // stop of 2026-10-19 (one bucket vector grown to 1 GB while the stream rebuilt grass around a moving camera).
        private readonly float[] _roadRide = AutoTest.Arguments.Where(a => a == "roadride" || a.StartsWith("roadride:"))
            .Select(a => a.Length > 9 ? a.Substring(9).Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).Concat(new[] { 48f, 600f }).Take(2).ToArray()
                                      : new[] { 48f, 600f }).FirstOrDefault();
        private float _rideAt, _rideWay = 1f, _rideRidden;
        private long _rideStartMb, _ridePeakMb;
        private int _rideTurns;
        private bool _rideReported;

        private void RideRoad(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || _t > 20f + _roadRide[1]) return;
            if (_road == null)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string file = Path.Combine(WorldData.Root, $"native_roads_{Mission.SceneName}.tsv");
                if (!File.Exists(file)) { Record($"  roadride: no {file}"); _road = new List<Vec2>(); return; }
                Vec2 at = me.Position.AsVec2;
                float best = 0f;
                string[] lines = File.ReadAllLines(file);
                for (int k = 0; k < lines.Length; k++)
                {
                    var pts = lines[k].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(q => q.Split(','))
                        .Select(q => new Vec2(float.Parse(q[0], inv), float.Parse(q[1], inv))).ToList();
                    float len = Enumerable.Range(1, Math.Max(0, pts.Count - 1)).Sum(i => (pts[i] - pts[i - 1]).Length);
                    if (pts.Count < 2 || len < 1500f || len <= best || pts.Min(q => (q - at).Length) > 3000f) continue;
                    best = len; _road = pts; _roadIndex = k; _roadLength = len;
                }
                if (_road == null) { Record("  roadride: no road of 1.5 km or more within 3 km"); _road = new List<Vec2>(); return; }
                _rideStartMb = PrivateMb();
                Record($"  roadride: road {_roadIndex} ({_road.Count} points, {_roadLength:F0} m) at {_roadRide[0]:F0} m/s for {_roadRide[1]:F0} s; " +
                       $"private {_rideStartMb} MB; flora: {FloraStream.BucketReport()}");
            }
            if (_road.Count < 2) return;
            float step = _roadRide[0] * dt;
            _rideRidden += step;
            _rideAt += _rideWay * step;
            if (_rideAt >= _roadLength || _rideAt <= 0f)
            {
                _rideAt = Math.Max(0f, Math.Min(_roadLength, _rideAt));
                _rideWay = -_rideWay;
                _rideTurns++;
            }
            Vec2 pos = PointAt(_rideAt), dir = (PointAt(Math.Max(0f, Math.Min(_roadLength, _rideAt + 5f * _rideWay))) - pos).Normalized();
            me.TeleportToPosition(new Vec3(pos.x, pos.y, Mission.Scene.GetTerrainHeight(pos, true) + 0.2f));
            if (dir.IsNonZero()) me.LookDirection = new Vec3(dir.x, dir.y, -0.1f).NormalizedCopy();
        }

        // "ridetour[:N,speed]" (default 6 settlements at 12 m/s, a realistic horse): from t=20 s the player glides in
        // straight lines through the gates of the N settlements nearest the start (nearest-next order), as a rider
        // reaching new ground all the time: settlements, battle tiles, water and grass stream in and out. Every 30 s and
        // at the end: metres ridden, frames over 33 / 50 / 100 ms and the worst frame since the last line, private MB.
        private readonly float[] _rideTour = AutoTest.Arguments.Where(a => a == "ridetour" || a.StartsWith("ridetour:"))
            .Select(a => a.Length > 9 ? a.Substring(9).Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).Concat(new[] { 6f, 12f }).Take(2).ToArray()
                                      : new[] { 6f, 12f }).FirstOrDefault();
        // "rideroute:<settlement id>,<id>,..." replaces the nearest-next tour with these settlements' gates in order (the
        // Battanian reference loop: town_B4,village_B4_3,village_B4_2,town_B4,village_B4_4). "ridemeet": every 2 s the land
        // parties within MeetRadius of the rider are tallied (distinct, on a road or not) -- the "10-minute ride meets people"
        // measure of BRIEFS_LIVING_WORLD G5 -- and listed at the end.
        private readonly string[] _rideRoute = AutoTest.Arguments.Where(a => a.StartsWith("rideroute:")).Select(a => a.Substring(10).Split(',')).FirstOrDefault();
        // "ridespots:<pair id>:<spot>,...": the tour goes through these pairs.tsv spots (their world eyes, as the photo pairs
        // place them) instead of settlement gates -- region one's town walk R2 (gate_in, main_street, market, hall_door, alley,
        // gate_out). "ridenav": each leg follows the navmesh path between its ends (the streets, not through the houses).
        private readonly string[] _rideSpots = AutoTest.Arguments.Where(a => a.StartsWith("ridespots:")).Select(a => a.Substring(10).Split(',')).FirstOrDefault();
        // Every frame of the tour (wall clock) for the route's summary: region one's limit is read as mean and p95 (REGION_SARGOT.md box 3).
        private readonly List<float> _tourAll = new List<float>();
        private int _tourMark;
        private readonly List<float> _tourRead = new List<float>(), _tourNoRead = new List<float>();
        private int _tourReadSeen;
        private double _tourLoaderSeen, _tourReadLoaderMs, _tourNoReadLoaderMs, _tourBodiesSeen, _tourReadBodiesMs, _tourNoReadBodiesMs;
        private readonly List<string> _tourLong = new List<string>();
        // "jumptest:x,y" (the player teleported once at t=60 s, normal camera, campaign running) and "captivejump:<settlement>"
        // (TakePrisonerAction at t=60 s: the real captivity path): the ring crash after a long jump (nvwgf2umx+0x17378F).
        private bool _jumped;
        private void Jump()
        {
            if (_jumped || _t < 60f || Mission.MainAgent == null) return;
            string plain = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("jumptest:"));
            string captive = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("captivejump:"));
            if (plain == null && captive == null) return;
            _jumped = true;
            Vec2 from = Mission.MainAgent.Position.AsVec2;
            if (plain != null)
            {
                string[] f = plain.Substring(9).Split(',');
                var at = new Vec2(float.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture));
                Mission.MainAgent.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
                Record($"  jumptest: {(at - from).Length:F0} m");
            }
            else
            {
                Settlement s = Settlement.Find(captive.Substring(12));
                TaleWorlds.CampaignSystem.Actions.TakePrisonerAction.Apply(s.Party, Hero.MainHero);
                Record($"  captivejump: prisoner of {s.Name}, from ({from.x:F0},{from.y:F0})");
            }
        }

        private readonly bool _rideMeet = AutoTest.Arguments.Contains("ridemeet");
        // "boredom" (R-152, read-only): on the ride tour, every interesting thing met (people within 50 m, animals in view, a sound, a crest,
        // a settlement first seen) and the gaps between them (Gameplay/Tests/BoredomCount.cs; tools/boredom_map.py draws them).
        private readonly Gameplay.Tests.BoredomCount _boredom = AutoTest.Arguments.Contains("boredom") ? new Gameplay.Tests.BoredomCount() : null;
        // "playeye" (R-157, tools/design/VIRTUAL_PLAYTEST.md): every 240 m the rider halts for a shot at dawn, noon and dusk (Gameplay/Tests/PlayEye.cs).
        // Not on the R1 frame ride: the stops and the captures cost frames, and boredom's gaps would count the halts.
        private readonly Gameplay.Tests.PlayEye _playEye = AutoTest.Arguments.Contains("playeye") ? new Gameplay.Tests.PlayEye() : null;
        private readonly float _rideShotEvery = AutoTest.Arguments.Where(a => a.StartsWith("rideshots:"))
            .Select(a => float.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
        private float _rideShotNext;
        // "ridedump:M": every M metres ridden one line (private MB, managed heap, scene entities, PhysX) and, with the run file
        // alloc_trace.txt, the live large blocks by allocating stack (alloc_trace_ride_<m>m.txt; tools/alloc_diff.py compares two).
        private readonly float _rideDumpEvery = AutoTest.Arguments.Where(a => a.StartsWith("ridedump:"))
            .Select(a => float.Parse(a.Substring(9), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
        private float _rideDumpNext;
        private System.Diagnostics.Stopwatch _restHold;   // "ridewait:S": the rest's hold, real time
        private long _restHoldMs;
        private const float MeetRadius = 300f, MeetRoad = 60f;
        private readonly List<(string kind, float t, bool onRoad)> _meetings = new List<(string, float, bool)>();
        private readonly Dictionary<string, (string kind, bool onRoad, float ridden)> _met = new Dictionary<string, (string, bool, float)>();
        private int _meetSamples, _meetVisibleWalkers;
        private readonly bool _meetShots = AutoTest.Arguments.Contains("meetshots");
        private readonly HashSet<string> _meetShot = new HashSet<string>();
        private MobileParty _meetAim;
        private int _meetAimFrames;

        /// <summary>meetshots (D060): the shown man of <paramref name="p"/> nearest the middle of those within 120 m of the rider, in
        /// <paramref name="aim"/>; returns how many there are (aim unchanged when none). Test only, a few frames a meeting.</summary>
        private static int MeetMenMiddle(MobileParty p, Vec2 pos, ref Vec2 aim)
        {
            var presence = Gameplay.Party.PartyPresence.Instance;
            if (presence == null) return 0;
            var men = presence.MenWithPlaces(p);
            Vec2 sum = Vec2.Zero;
            int n = 0;
            foreach (var m in men)
            {
                Vec2 at = m.Agent.Position.AsVec2;
                if ((at - pos).Length > 120f) continue;
                sum += at;
                n++;
            }
            if (n == 0) return 0;
            Vec2 middle = sum * (1f / n), best = middle;
            float bestD = float.MaxValue;
            foreach (var m in men)
            {
                Vec2 at = m.Agent.Position.AsVec2;
                float d = (at - middle).Length;
                if ((at - pos).Length <= 120f && d < bestD)
                {
                    bestD = d;
                    best = at;
                }
            }
            aim = best;
            return n;
        }
        private float _meetNext;
        private List<Vec2> _tour;
        private Vec2 _tourPos;
        private int _tourLeg;
        private float _tourRidden, _tourLog = 30f, _tourWorst;
        private int _tourOver33, _tourOver50, _tourOver100, _tourFrames;
        private bool _tourDone, _tourWalking;
        // "ridestops" (with ridetour): see RideTour; per stop the wall-clock frame stats and the main thread's split.
        private readonly bool _rideStops = AutoTest.Arguments.Contains("ridestops");
        private readonly HashSet<int> _stopAt = new HashSet<int>();
        private float _stopFor = -1f;
        private readonly List<float> _stopMs = new List<float>();
        private int _stops;

        /// <summary>A ridestops stop: true while the rider holds here.</summary>
        private bool Stop(Agent me, float ms)
        {
            _stopFor += Math.Min(ms / 1000f, 0.5f);   // (wall clock)
            me.TeleportToPosition(new Vec3(_tourPos.x, _tourPos.y, Mission.Scene.GetTerrainHeight(_tourPos, true) + 0.2f));
            if (_stopFor < 10f) return true;
            if (_stopMs.Count == 0 && !_stopWalking) { _stopWalking = true; if (_tourWalking) { Gameplay.Naval.SpawnProfiler.End("(ride window cut by a stop)"); _tourWalking = false; } Gameplay.Naval.SpawnProfiler.Begin(); }
            _stopMs.Add(ms);
            if (_stopFor < 40f) return true;
            _stops++;
            var sorted = _stopMs.OrderBy(x => x).ToList();
            string what = _tourLeg == _midStop ? "open country" : "gate";
            Record($"  ridestop {_stops} ({what}) at ({_tourPos.x:F0},{_tourPos.y:F0}): {sorted.Count} frames, mean {sorted.Average():F1} ms, " +
                   $"p90 {sorted[(int)(sorted.Count * 0.9f)]:F1}, worst {sorted[sorted.Count - 1]:F0}; private {PrivateMb()} MB; agents {Mission.Agents.Count}");
            _stopWalking = false;
            foreach (string line in Gameplay.Naval.SpawnProfiler.End($"the main thread at ridestop {_stops}")) Record("    " + line);
            _stopFor = -1f;
            _stopMs.Clear();
            _tourClock.Restart();
            return false;
        }
        private bool _stopWalking;
        private int _midStop = -1;

        /// <summary>ridestops: what the world holds, once at the start of the ride.</summary>
        private void Census()
        {
            try
            {
                Scene sc = Mission.Scene;
                var all = new List<GameEntity>();
                sc.GetEntities(ref all);
                int bodies = 0, roots = 0;
                foreach (GameEntity e in all)
                {
                    if (e == null) continue;
                    if (e.Parent == null) roots++;
                    if (e.HasPhysicsBody()) bodies++;
                }
                sc.GetTerrainData(out Vec2i nodes, out float nodeSize, out int _, out int _);
                long verts = 0;
                var levels = new Dictionary<int, int>();
                IntPtr sp = TerrainLod.ScenePointer(sc);
                for (int x = 0; x < nodes.X; x++)
                    for (int y = 0; y < nodes.Y; y++)
                    {
                        IntPtr n = TerrainLod.FindNode(sp, x, y);
                        if (n == IntPtr.Zero) continue;
                        int lv = TerrainLod.Level(n), v = TerrainLod.Vertices(n);
                        verts += (long)v * v;
                        levels[lv] = levels.TryGetValue(lv, out int c) ? c + 1 : 1;
                    }
                Record($"  census: scene {Mission.SceneName}: {all.Count:N0} entities ({roots:N0} roots), {bodies:N0} with a physics body; navmesh {sc.GetNavMeshFaceCount():N0} faces; " +
                       $"terrain {nodes.X}x{nodes.Y} nodes of {nodeSize:F0} m, levels {string.Join(", ", levels.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}"))}, " +
                       $"{verts / 1e6:F1} M vertices (~{verts * 30 / 1048576} MB at ~30 B a vertex, terrain_node_notes 5); private {PrivateMb()} MB");
                NavIslandPatch.NavGridReport("ridestops census");
            }
            catch (Exception e) { Record($"  census failed: {e.GetType().Name}: {e.Message}"); }
        }
        private readonly System.Diagnostics.Stopwatch _tourClock = new System.Diagnostics.Stopwatch();

        // "trunkhit:x,y" (flora_bodies=1, a wood): from t=20 s the mounted player stands at x,y, then charges TrunkCharges live
        // flora bodies with real movement input, 8 s each, and each ends with where the horse stopped against the trunk. The horse is
        // re-aimed at the trunk every frame until 2 m short of it. A stop on contact is logged on its own; a later pass counts as going through
        // only inside the horse's capsule (TrunkHitRadius, monsters.xml radius 0.4, tip 1.4 m ahead), else as sliding round the trunk.
        private readonly float[] _trunkAt = AutoTest.Arguments.Where(a => a.StartsWith("trunkhit:"))
            .Select(a => a.Substring(9).Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        private const int TrunkCharges = 3;
        // "trunkshots" (with trunkhit:): a screenshot 4, 10, 16 and 24 s after the teleport (trunk_<x>_<y>_t<s>.png): what the wood
        // shows while a snow rebuild holds the season field (run 20261207_205415: from 1.3 s to 22 s after it).
        private static readonly float[] TrunkShotAt = { 4f, 10f, 16f, 24f };
        private readonly bool _trunkShots = AutoTest.Arguments.Contains("trunkshots");
        private int _trunkShotNo;
        private float _trunkShotClock;
        private const float TrunkHitRadius = 0.4f, TrunkCapsuleTip = 1.4f;
        private int _trunkTries;
        private bool _trunkPlaced;
        private float _trunkWait = 25f, _trunkPatience = 150f, _trunkRun, _trunkLog, _trunkTop, _trunkClosest, _trunkStopAlong;
        private Vec2 _trunk = Vec2.Invalid, _trunkDir, _trunkFrom;

        // "wallhit:<settlement id>" (after a ridetour, if any, has ended): the mounted player is put at the settlement's gate and
        // charges three standing bodies found by rays (three heights, 10-35 m away, an entity not the ground), as trunkhit does. After
        // laps that unloaded and reloaded the settlement this says whether its reloaded walls still stop a horse (physx_uncached_sets).
        private readonly string _wallHit = AutoTest.Arguments.Where(a => a.StartsWith("wallhit:")).Select(a => a.Substring(8)).FirstOrDefault();
        private readonly HashSet<string> _wallDone = new HashSet<string>();
        private string _wallName = "";
        private TaleWorlds.CampaignSystem.Settlements.Settlement _wallSettlement;
        private float _wallSearchLeft, _wallSearchWait;

        private bool WallToCharge(Agent me, out Vec2 wall)
        {
            wall = Vec2.Invalid;
            Vec3 o = (me.MountAgent ?? me).Position;
            float best = float.MaxValue;
            string bestName = null;
            for (int i = 0; i < 72; i++)
            {
                float a = i * (float)(Math.PI / 36.0);
                var d = new Vec3((float)Math.Cos(a), (float)Math.Sin(a), 0f);
                float lo = float.MaxValue, hi = 0f;
                string name = null;
                bool all = true;
                foreach (float h in new[] { 0.6f, 1.2f, 2.0f })
                {
                    Vec3 from = o + new Vec3(0f, 0f, h);
                    if (!Mission.Scene.RayCastForClosestEntityOrTerrain(from, from + d * 35f, out float dist, out Vec3 _, out WeakGameEntity hit, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForAgent)
                        || !hit.IsValid) { all = false; break; }
                    lo = Math.Min(lo, dist); hi = Math.Max(hi, dist);
                    if (h == 1.2f) name = hit.Name;
                }
                if (!all || lo < 10f || hi - lo > 0.6f || name == null || _wallDone.Contains(name) || lo >= best) continue;
                best = lo; bestName = name;
                wall = o.AsVec2 + d.AsVec2 * lo;
            }
            if (bestName == null) return false;
            _wallName = bestName;
            _wallDone.Add(bestName);
            return true;
        }

        private void TrunkHit(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || _trunkTries >= TrunkCharges) return;
            if (_wallHit != null && _rideTour != null && !_tourDone) return;
            if (!_trunkPlaced && _wallHit != null)
            {
                // "wallhit:near" = the town or castle nearest the rider when the tour ends. The rider is first put 150 m outside
                // its gate (so the settlement streams in), then the wall pieces are looked for every 5 s, for up to 120 s.
                if (_wallSettlement == null)
                {
                    Vec2 here = me.Position.AsVec2;
                    _wallSettlement = _wallHit == "near"
                        ? TaleWorlds.CampaignSystem.Settlements.Settlement.All.Where(x => x.IsTown || x.IsCastle)
                            .OrderBy(x => (LivingWorld.MapToScene(x.Position.ToVec2()) - here).Length).FirstOrDefault()
                        : TaleWorlds.CampaignSystem.Settlements.Settlement.Find(_wallHit);
                    if (_wallSettlement == null) { _trunkPlaced = true; Record($"  wallhit: no settlement {_wallHit} -> inconclusive"); _trunkTries = TrunkCharges; return; }
                    Vec2 g0 = LivingWorld.MapToScene(_wallSettlement.GatePosition.ToVec2()), m0 = LivingWorld.MapToScene(_wallSettlement.Position.ToVec2());
                    Vec2 outward = (g0 - m0).Length > 1f ? (g0 - m0).Normalized() : new Vec2(1f, 0f);
                    Vec2 wait = g0 + outward * 150f;
                    me.TeleportToPosition(new Vec3(wait.x, wait.y, Mission.Scene.GetTerrainHeight(wait, true) + 0.3f));
                    Record($"  wallhit: {_wallSettlement.StringId}: waiting 150 m outside its gate for its walls");
                    _wallSearchLeft = 120f;
                    _wallSearchWait = 5f;
                    return;
                }
                if ((_wallSearchWait -= dt) > 0f) return;
                _wallSearchWait = 5f;
                var s = _wallSettlement;
                // The spot comes from the settlement's own wall pieces (12-08: a distance from the gate found no wall face three times,
                // runs 20261208_111922 / 123254): an entity named "*wall*" within 300 m of the settlement, at least 3 m tall and 4 m
                // long, then open ground 22 m from its middle (a ray from 60 m up meets the ground first) whose level ray at 1.2 m
                // back to the middle meets that same entity 10-30 m away; not within 40 m of the gate (the gate opens the encounter).
                Vec2 gate = LivingWorld.MapToScene(s.GatePosition.ToVec2()), mid = LivingWorld.MapToScene(s.Position.ToVec2());
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                int walls = 0;
                Vec2 at = Vec2.Invalid;
                string piece = null;
                foreach (GameEntity e in all)
                {
                    string n = e.Name;
                    if (string.IsNullOrEmpty(n) || n.IndexOf("wall", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax, size = hi - lo;
                    Vec2 c = new Vec2((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f);
                    if ((c - mid).Length > 300f || size.z < 3f || Math.Max(size.x, size.y) < 4f) continue;
                    walls++;
                    for (int i = 0; i < 16 && piece == null; i++)
                    {
                        float a = i * (float)(Math.PI / 8.0);
                        var d = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                        Vec2 sp = c + d * 22f;
                        if ((sp - gate).Length < 40f) continue;
                        float z = Mission.Scene.GetTerrainHeight(sp, true);
                        if (Mission.Scene.RayCastForClosestEntityOrTerrain(new Vec3(sp.x, sp.y, z + 60f), new Vec3(sp.x, sp.y, z - 1f), out float _, out Vec3 _, out WeakGameEntity roof, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForAgent)
                            && roof.IsValid) continue;
                        Vec3 from = new Vec3(sp.x, sp.y, z + 1.2f), to = new Vec3(c.x, c.y, z + 1.2f);
                        if (!Mission.Scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, out Vec3 _, out WeakGameEntity hit, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForAgent)
                            || !hit.IsValid || hit.Name != n || dist < 10f || dist > 30f) continue;
                        at = sp; piece = n;
                    }
                    if (piece != null) break;
                }
                if (piece == null)
                {
                    if ((_wallSearchLeft -= 5f) > 0f) return;
                    _trunkPlaced = true;
                    Record($"  wallhit: {s.StringId}: no wall piece with open ground before it ({walls} wall entities 3 m+ within 300 m) -> inconclusive");
                    _trunkTries = TrunkCharges;
                    return;
                }
                _trunkPlaced = true;
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.3f));
                Record($"  wallhit: in {s.StringId} at ({at.x:F0},{at.y:F0}), 22 m from '{piece}' ({walls} wall entities), {(at - gate).Length:F0} m from its gate, mounted {me.HasMount}");
                return;
            }
            if (!_trunkPlaced)
            {
                _trunkPlaced = true;
                var at = new Vec2(_trunkAt[0], _trunkAt[1]);
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.3f));
                Record($"  trunkhit: at ({at.x:F0},{at.y:F0}), mounted {me.HasMount}");
                return;
            }
            if (_trunkShots && _trunkShotNo < TrunkShotAt.Length && (_trunkShotClock += dt) >= TrunkShotAt[_trunkShotNo])
                Shot($"trunk_{(int)_trunkAt[0]}_{(int)_trunkAt[1]}_t{(int)TrunkShotAt[_trunkShotNo++]}");
            if (!_trunk.IsValid)
            {
                if ((_trunkWait -= dt) > 0f) return;
                var loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                int live = 0;
                if (_wallHit != null ? !WallToCharge(me, out _trunk) : loader == null || !loader.FloraBodyToCharge(me.Position.AsVec2, out _trunk, out live))
                {
                    _trunk = Vec2.Invalid;
                    _trunkWait = 5f;
                    if ((_trunkPatience -= 5f) > 0f) return;   // (a cell's bodies wait for the loader to finish nearby settlements)
                    Record($"  trunkhit: charge {_trunkTries + 1}: no clear trunk 12-35 m away ({loader?.FloraBodiesLive ?? 0} bodies live) -> inconclusive");
                    _trunkTries++;
                    _trunkPatience = 150f;
                    return;
                }
                _trunkFrom = me.Position.AsVec2;
                _trunkDir = (_trunk - _trunkFrom).Normalized();
                _trunkRun = 8f; _trunkLog = 0f; _trunkTop = 0f; _trunkClosest = float.MaxValue; _trunkStopAlong = float.NaN;
                me.Controller = TaleWorlds.Core.AgentControllerType.None;   // driven below: forward, every frame
                Record(_wallHit != null
                    ? $"  wallhit: charge {_trunkTries + 1}: '{_wallName}' at ({_trunk.x:F1},{_trunk.y:F1}), {(_trunk - _trunkFrom).Length:F1} m ahead, mounted {me.HasMount}"
                    : $"  trunkhit: charge {_trunkTries + 1}: trunk at ({_trunk.x:F1},{_trunk.y:F1}), {(_trunk - _trunkFrom).Length:F1} m ahead, {live} bodies live, mounted {me.HasMount}");
            }
            Vec2 p = (me.MountAgent ?? me).Position.AsVec2;   // the horse's origin: its capsule, not the rider, meets the trunk
            if ((p - _trunk).DotProduct(_trunkDir) < -2f && (_trunk - p).LengthSquared > 1e-4f)
            {
                _trunkDir = (_trunk - p).Normalized();   // re-aimed each frame, so a slow turn or a slide still heads for the trunk
                me.SetMovementDirection(_trunkDir);
                me.MountAgent?.SetMovementDirection(_trunkDir);
            }
            me.LookDirection = new Vec3(_trunkDir.x, _trunkDir.y, 0f);
            me.MovementFlags = Agent.MovementControlFlag.Forward;
            me.MovementInputVector = new Vec2(0f, 1f);
            _trunkClosest = Math.Min(_trunkClosest, (p - _trunk).Length);
            float along = (p - _trunk).DotProduct(_trunkDir), off = Math.Abs((p - _trunk).DotProduct(new Vec2(-_trunkDir.y, _trunkDir.x))), speed = me.MovementVelocity.Length;
            _trunkTop = Math.Max(_trunkTop, speed);
            if (float.IsNaN(_trunkStopAlong) && _trunkTop > 5f && speed < 1f && along > -4f && along < 0f)
            {
                _trunkStopAlong = along;
                Record($"    stopped on contact {-along:F1} m short of the trunk's centre, {off:F1} m off the line");
            }
            if ((_trunkLog -= dt) <= 0f)
            {
                _trunkLog = Math.Abs(along) < 3f ? 0.1f : 0.5f;
                Record($"    {along:F1} m along (0 = the trunk), {off:F1} m off the line, {speed:F1} m/s; horse {p.x:F2},{p.y:F2}, rider {me.Position.x:F2},{me.Position.y:F2}");
            }
            if ((_trunkRun -= dt) > 0f && along < 8f) return;
            bool stopped = !float.IsNaN(_trunkStopAlong);
            float trunkRadius = stopped ? Math.Max(0f, -_trunkStopAlong - TrunkCapsuleTip) : 0f;
            string verdict = off > 2.5f ? "slid or rode past it (inconclusive)"
                : along >= 2f && _trunkClosest < TrunkHitRadius ? "WENT THROUGH (no body)"
                : along >= 2f && stopped && _trunkClosest >= TrunkHitRadius + trunkRadius ? $"STOPPED, then slid round it (closest {_trunkClosest:F1} m, trunk ~{trunkRadius:F1} m)"
                : along >= 2f ? $"passed beside it, closest {_trunkClosest:F1} m (inconclusive)"
                : along > -5f && speed < 2f ? "STOPPED at the trunk"
                : along <= -5f ? "stopped short of it (inconclusive: something else, or too slow)"
                : "still moving at the trunk (inconclusive)";
            Record($"  {(_wallHit != null ? "wallhit" : "trunkhit")}: charge {_trunkTries + 1} result: top {_trunkTop:F1} m/s, ended {along:F1} m along, {off:F1} m off, closest {_trunkClosest:F1} m, {speed:F1} m/s -> {verdict}");
            me.MovementFlags = Agent.MovementControlFlag.None;
            me.MovementInputVector = Vec2.Zero;
            me.Controller = TaleWorlds.Core.AgentControllerType.Player;
            _trunk = Vec2.Invalid;
            _trunkTries++;
            _trunkWait = 5f;
        }

        // "seasoncycle:x,y,switches,seconds" (a control with 0 switches and seconds the whole run): the player stands at x,y, and from
        // t=120 s the engine's season moves on every seconds; every 30 s private and video memory, the leak question's shape.
        private readonly float[] _seasonCycle = AutoTest.Arguments.Where(a => a.StartsWith("seasoncycle:"))
            .Select(a => a.Substring(12).Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        private bool _seasonCycleDone, _seasonCyclePlaced;
        private int _seasonCycleNo;
        private float _seasonCycleLog, _seasonCycleNext = 120f;

        private void SeasonCycle(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || _seasonCycleDone) return;
            if (!_seasonCyclePlaced)
            {
                _seasonCyclePlaced = true;
                if (_seasonCycle[2] < 1f) _seasonCycleNext = _seasonCycle[3];
                var at = new Vec2(_seasonCycle[0], _seasonCycle[1]);
                me.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.3f));
            }
            if ((_seasonCycleLog -= dt) <= 0f)
            {
                _seasonCycleLog = 30f;
                Log.Info($"season cycle: t={_t:F0} s, {_seasonCycleNo} switches, private {PrivateMb()} MB, {Gameplay.World.SeasonGpuLog.Now()}");
            }
            if (_t < _seasonCycleNext) return;
            _seasonCycleNext = _t + _seasonCycle[3];
            if (_seasonCycleNo >= (int)_seasonCycle[2]) { _seasonCycleDone = true; return; }
            Gameplay.World.SeasonDirector.TestWanted = (Gameplay.World.SeasonDirector.TestWanted < 0 ? 1 : (Gameplay.World.SeasonDirector.TestWanted + 1) % 4);
            _seasonCycleNo++;
        }

        private void RideTour(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f || _tourDone) return;
            if (_tour == null)
            {
                Vec2 at = me.Position.AsVec2;
                var gates = TaleWorlds.CampaignSystem.Settlements.Settlement.All
                    .Select(s => LivingWorld.MapToScene(s.GatePosition.ToVec2())).Where(g => (g - at).Length > 100f).ToList();
                _tour = new List<Vec2> { at };
                if (_rideRoute != null)
                {
                    // The given route: the gates in order, each stop 250 m short (the encounter menu).
                    gates.Clear();
                    foreach (string id in _rideRoute)
                    {
                        var st = TaleWorlds.CampaignSystem.Settlements.Settlement.Find(id.Trim());
                        if (st == null) { Record($"  rideroute: no settlement {id}"); continue; }
                        gates.Add(LivingWorld.MapToScene(st.GatePosition.ToVec2()));
                    }
                    foreach (Vec2 next in gates)
                    {
                        Vec2 from = _tour[_tour.Count - 1];
                        _tour.Add((next - from).Length > 300f ? next - (next - from).Normalized() * 250f : from);
                    }
                    _rideGates.AddRange(gates);
                    gates.Clear();
                }
                if (_rideSpots != null)
                {
                    gates.Clear();
                    Dictionary<string, AutoTestPair.Frame> frames = AutoTestPair.Frames();
                    List<AutoTestPair.Spot> spots = AutoTestPair.Spots();
                    foreach (string req in _rideSpots)
                    {
                        string[] f = req.Trim().Split(':');
                        AutoTestPair.Spot spot = f.Length == 2 ? spots.FirstOrDefault(s => s.Id == f[0] && s.Name == f[1]) : default(AutoTestPair.Spot);
                        if (spot.Name == null || !frames.TryGetValue(f[0], out AutoTestPair.Frame frame)) { Record($"  ridespots: no spot {req}"); continue; }
                        _tour.Add(frame.ToWorld(spot.Scene).AsVec2);
                    }
                }
                if (AutoTest.Arguments.Contains("ridenav")) _tour = NavLegs(_tour);
                if (AutoTest.Arguments.Contains("rideroads")) _tour = RoadLegs(_tour);
                for (int k = 0; k < (int)_rideTour[0] && gates.Count > 0; k++)
                {
                    Vec2 from = _tour[_tour.Count - 1];
                    Vec2 next = gates.OrderBy(g => (g - from).Length).First();
                    gates.Remove(next);
                    // 250 m short of the gate: reaching it opens the settlement's encounter menu, which froze the rider.
                    Vec2 way = (next - from).Length > 300f ? next - (next - from).Normalized() * 250f : from;
                    _tour.Add(way);
                }
                _tourPos = at;
                if (_rideStops)
                {
                    // "ridestops": a stop at the middle of the longest leg (open country), then one at each leg's end (the
                    // gates, 250 m short), each 10 s to settle and 30 s measured.
                    int longest = Enumerable.Range(1, _tour.Count - 1).OrderByDescending(i => (_tour[i] - _tour[i - 1]).Length).FirstOrDefault();
                    if (longest > 0)
                    {
                        Vec2 mid = (_tour[longest] + _tour[longest - 1]) * 0.5f;
                        _tour.Insert(longest, mid);
                        _stopAt.Add(longest);
                        _midStop = longest;
                    }
                    for (int i = 1; i < _tour.Count; i++) _stopAt.Add(i);
                    Census();
                }
                float len = Enumerable.Range(1, _tour.Count - 1).Sum(i => (_tour[i] - _tour[i - 1]).Length);
                Record($"  ridetour: {_tour.Count - 1} settlements, {len:F0} m at {_rideTour[1]:F0} m/s (~{len / _rideTour[1]:F0} s); private {PrivateMb()} MB");
                // Every frame over 100 ms gets the world's "long frame" line (its systems and GCs), for the hitch breakdown.
                if (BattleSettings.Raw("long_frame_ms") == null) BattleSettings.Override("long_frame_ms", "100");
            }
            // Wall-clock frame time: the mission's dt is clamped at 1/15 s, so a 200 ms frame read as 67 ms.
            float ms = _tourClock.IsRunning ? (float)_tourClock.Elapsed.TotalMilliseconds : dt * 1000f;
            _tourClock.Restart();
            _tourFrames++;
            // (the frames that read a settlement piece apart from the rest: what the reads themselves cost the p95)
            bool readPiece = NativeSettlementLoader.PiecesRead != _tourReadSeen;
            _tourReadSeen = NativeSettlementLoader.PiecesRead;
            double loaderMs = NativeSettlementLoader.StreamMsTotal - _tourLoaderSeen;   // the loader's own step in this frame
            _tourLoaderSeen = NativeSettlementLoader.StreamMsTotal;
            double bodiesMs = NativeSettlementLoader.BodiesMsTotal - _tourBodiesSeen;   // of which its deferred bodies
            _tourBodiesSeen = NativeSettlementLoader.BodiesMsTotal;
            if (_stopFor < 0f)
            {
                _tourAll.Add(ms);
                (readPiece ? _tourRead : _tourNoRead).Add(ms);
                if (readPiece) { _tourReadLoaderMs += loaderMs; _tourReadBodiesMs += bodiesMs; }
                else { _tourNoReadLoaderMs += loaderMs; _tourNoReadBodiesMs += bodiesMs; }
                if (ms > 100f && _tourLong.Count < 40) _tourLong.Add($"{ms:F0} ms at {_tourRidden:F0} m");
            }
            if (ms > 33f) _tourOver33++;
            if (ms > 50f) _tourOver50++;
            if (ms > 100f) _tourOver100++;
            _tourWorst = Math.Max(_tourWorst, ms);
            if (_stopFor >= 0f && Stop(me, ms)) return;
            if (_boredom != null || _playEye != null) Gameplay.Tests.PopupCount.Active = true;   // R-157: popups and menus shown on this ride
            if (_playEye != null && _tourLeg + 1 < _tour.Count)
            {
                Vec2 ahead = (_tour[_tourLeg + 1] - _tourPos).Normalized();
                if (_playEye.Tick(dt, _tourRidden, _tourPos, ahead, AimRideCamera, Shot, Record)) return;
            }
            if (_restHold != null)
            {
                if (_restHold.ElapsedMilliseconds < _restHoldMs) return;   // ("ridewait": the rider still while the rest runs)
                _restHold = null;
                string menuId = Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;
                if (menuId == Gameplay.Pacing.CampRest.CampMenu) Gameplay.Pacing.CampRest.BreakCamp(null);
                else if (Campaign.Current?.CurrentMenuContext?.GameMenu?.IsWaitActive == true) Campaign.Current.CurrentMenuContext.GameMenu.EndWait();
                Record($"  ridewait: rest over ({menuId ?? "no menu"}), riding on");
            }
            float step = _rideTour[1] * Math.Min(dt, 0.1f);   // (a long frame doesn't jump the rider ahead)
            Vec2 pos = _tourPos;   // (the tour's own position: a teleport that does not take must not stall it)
            while (step > 0f && _tourLeg + 1 < _tour.Count)
            {
                Vec2 to = _tour[_tourLeg + 1];
                float left = (to - pos).Length;
                if (left <= step)
                {
                    pos = to; step -= left; _tourRidden += left; _tourLeg++;
                    if (_stopAt.Remove(_tourLeg)) { _stopFor = 0f; _stopMs.Clear(); step = 0f; break; }
                    continue;
                }
                pos += (to - pos).Normalized() * step;
                _tourRidden += step;
                step = 0f;
            }
            _tourPos = pos;
            if (_rideDumpEvery > 0f && _tourRidden >= _rideDumpNext)
            {
                // "ridedump:M": the memory question of a ride (does a second lap add anything, and whose it is)
                _rideDumpNext += _rideDumpEvery;
                string tag = $"ride_{_tourRidden:00000}m";
                AllocTrace.Dump(tag, 2000);   // (nothing without the run file alloc_trace.txt)
                MemoryCensus.Write(tag);      // (the same: the engine's own statistics and the private memory map)
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                Record($"  ridedump {tag}: private {PrivateMb()} MB, managed heap {GC.GetTotalMemory(false) >> 20} MB, {all.Count} scene entities, {Mission.Agents.Count} agents{AllocTrace.PhysXSummary()}{PhysxShapeSets.Summary()}");
                // "ridegc" (12-08): after the dump, one full blocking compacting GC (large-object heap too), and private memory
                // before and after: how much of the ride's climb is the .NET heap holding segments it would give back under
                // pressure (the launcher's GCHighMemPercent 99 lets it wait), not a leak. Stalls its frame; a test word only.
                if (AutoTest.Arguments.Contains("ridegc"))
                {
                    long before = PrivateMb(), heapBefore = GC.GetTotalMemory(false) >> 20;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Forced, true, true);   // (no WaitForPendingFinalizers: a finalizer that waits on the main thread would hang it)
                    Record($"  ridegc {tag}: private {before} -> {PrivateMb()} MB, managed heap {heapBefore} -> {GC.GetTotalMemory(false) >> 20} MB, {sw.ElapsedMilliseconds} ms");
                }
                // "ridepause:S" (12-08): after the dump, pause the game as the Esc menu does, for S real seconds (AutoTest.Tick
                // resumes it). Does not collect: proves quiet_gc picks the player's own pause by itself.
                string pauseArg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("ridepause:"));
                if (pauseArg != null && int.TryParse(pauseArg.Substring(10), out int pauseS) && pauseS > 0)
                {
                    MBCommon.PauseGameEngine();
                    AutoTest.PauseFor(pauseS);
                    Record($"  ridepause {tag}: paused {pauseS} s");
                }
                // "ridewait:S" (12-08): after the dump, make camp as the player's T does (CampRest.TryRest), hold the ride S real
                // seconds, then break camp: proves quiet_gc finds a rest by itself (it never forces the GC).
                string waitArg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("ridewait:"));
                if (waitArg != null && int.TryParse(waitArg.Substring(9), out int waitS) && waitS > 0)
                {
                    string refused = Gameplay.Pacing.CampRest.TryRest();
                    Record($"  ridewait {tag}: {(refused == null ? $"rest made ({Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId}), held {waitS} s" : "refused: " + refused)}");
                    if (refused == null) { _restHold = System.Diagnostics.Stopwatch.StartNew(); _restHoldMs = waitS * 1000; }
                }
            }
            if (_tourLeg + 1 < _tour.Count)
            {
                Vec2 dir = (_tour[_tourLeg + 1] - pos).Normalized();
                me.TeleportToPosition(new Vec3(pos.x, pos.y, Mission.Scene.GetTerrainHeight(pos, true) + 0.2f));
                if (dir.IsNonZero()) me.LookDirection = new Vec3(dir.x, dir.y, -0.05f).NormalizedCopy();
                // "rideshots:M": a shot every M metres ridden, the camera turned along the ride (as the snaps do) --
                // pop-in at the streaming edges; each capture stalls its frame ~1 s (the frame stats show it).
                if (_rideShotEvery > 0f && dir.IsNonZero())
                {
                    try
                    {
                        object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                        if (top != null && top.GetType().Name == "MissionScreen")
                        {
                            top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(dir.x, dir.y, 0f).RotationZ);
                            top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.08f });
                        }
                    }
                    catch (Exception)
                    {
                    }
                    if (_tourRidden >= _rideShotNext)
                    {
                        _rideShotNext += _rideShotEvery;
                        Shot($"ride_{_tourRidden:0000}m");
                    }
                }
            }
            if (_meetAim != null)
            {
                // (meetshots) Turned to the party's men for a few frames, then the capture; the ride's own heading comes back after.
                // D060 (run 20261123_184042, 3 of 5 missed): aim at the men themselves (the middle of those within 120 m), not the
                // campaign point at the column's head, and turn the rider's look as well as the camera, since the ride sets the look
                // along its route every tick (above) and the camera follows it.
                try
                {
                    Vec2 aim = LivingWorld.MapToScene(_meetAim.Position.ToVec2()) + (Gameplay.Party.PartyPresence.Instance?.RoadSnapOf(_meetAim) ?? Vec2.Zero);
                    int seen = MeetMenMiddle(_meetAim, pos, ref aim);
                    Vec2 to = (aim - pos).Normalized();
                    if (to.IsNonZero()) me.LookDirection = new Vec3(to.x, to.y, -0.08f).NormalizedCopy();
                    object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                    if (to.IsNonZero() && top != null && top.GetType().Name == "MissionScreen")
                    {
                        top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(to.x, to.y, 0f).RotationZ);
                        top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.1f });
                    }
                    if (seen < 3 && _meetAimFrames < 60)
                    {
                        // (its men are not out yet, or are behind the rider's back too far: wait, at most a second)
                        _meetAimFrames++;
                    }
                    else if (++_meetAimFrames >= 8)
                    {
                        string kind = _meetAim.IsCaravan ? "caravan" : _meetAim.IsVillager ? "villagers" : _meetAim.IsLordParty ? "lord" : "party";
                        Shot($"meet_{_meetShot.Count:00}_{kind}_{_tourRidden:0000}m");
                        Record($"  meetshots: meet_{_meetShot.Count:00}_{kind}_{_tourRidden:0000}m -- {_meetAim.Name}, {(aim - pos).Length:F0} m, {_meetAim.MemberRoster.TotalManCount} men, {seen} shown within 120 m; {Gameplay.Party.PartyPresence.Instance?.ColumnRoadState(_meetAim)}; roads_move {BattleSettings.RoadsMove}");
                        _meetAim = null;
                    }
                }
                catch (Exception e) { Record($"  meetshots: {e.GetType().Name}: {e.Message}"); _meetAim = null; }
            }
            CarryShot(me, pos);
            bool end = _tourLeg + 1 >= _tour.Count;
            _boredom?.Tick(Mission, me, pos, _t, _tourRidden, end, Record);   // R-152 "boredom": the interesting things met, and the gaps
            if (end && _playEye != null) Record(_playEye.Summary());
            if (end && _boredom == null && _playEye != null) Gameplay.Tests.BoredomCount.ReportPopups(Record);
            if (_rideMeet && (_t >= _meetNext || end))
            {
                _meetNext = _t + 2f;
                _meetSamples++;
                try
                {
                    var net = Gameplay.Roads.RoadNetwork.Current;
                    foreach (MobileParty p in MobileParty.All)
                    {
                        if (p == null || !p.IsActive || p.IsMainParty || p.CurrentSettlement != null) continue;
                        Vec2 at2 = LivingWorld.MapToScene(p.Position.ToVec2());
                        if ((at2 - pos).Length > MeetRadius) continue;
                        // (R-125) The men's place (the column is put back on its road), from the road line itself: a window's tier raster was empty until 2026-11-22.
                        at2 += Gameplay.Party.PartyPresence.Instance?.RoadSnapOf(p) ?? Vec2.Zero;
                        bool onRoad = net != null && net.NearestRoad(at2, MeetRoad, out _, out _, out _);
                        string kind = p.IsCaravan ? "caravan" : p.IsVillager ? "villagers" : p.IsLordParty ? "lord" : p.IsBandit ? "bandits" : p.IsMilitia ? "militia" : p.IsGarrison ? "garrison" : "party";
                        if (!_met.ContainsKey(p.StringId))
                        {
                            // (R-125: whether it walks a road route, where to and on what errand, so bunched meetings say whether they are a convoy.)
                            _met[p.StringId] = ($"{p.Name} ({kind}, {p.MemberRoster.TotalManCount} men) {(Gameplay.Roads.RoadRouting.OnRoadRoute.Contains(p) ? "road route" : "native path")}, " +
                                                $"to {p.TargetSettlement?.StringId ?? "-"}, {p.DefaultBehavior}/{p.ShortTermBehavior}{(p.MapEvent != null ? ", in a map event" : "")}", onRoad, _tourRidden);
                            _meetings.Add((kind, _t, onRoad));
                        }
                        else if (onRoad && !_met[p.StringId].onRoad) _met[p.StringId] = (_met[p.StringId].kind, true, _met[p.StringId].ridden);
                        // "meetshots" (R-125, a look at the knots and two columns passing): a road party, not bandits, whose men are within
                        // 90 m is shot once from the saddle, the camera turned to it; up to 12 a ride (each capture stalls its frame ~1 s).
                        if (_meetShots && _meetAim == null && onRoad && !p.IsBandit && _meetShot.Count < 12 && !_meetShot.Contains(p.StringId) && (at2 - pos).Length < 90f)
                        {
                            _meetShot.Add(p.StringId);
                            _meetAim = p;
                            _meetAimFrames = 0;
                        }
                    }
                    _meetVisibleWalkers = Math.Max(_meetVisibleWalkers, Mission.Agents.Count(a => a.IsHuman && a.IsActive() && a != me && (a.Position.AsVec2 - pos).Length < MeetRadius));
                }
                catch (Exception e) { Record($"  ridemeet: {e.GetType().Name}: {e.Message}"); }
            }
            // "ridewalk": the main thread sampled through each 30 s window (SpawnProfiler); the full profile is logged for
            // windows with 150 or more frames over 33 ms (a big town streaming in), the rest are dropped.
            bool walk = AutoTest.Arguments.Contains("ridewalk");
            if (walk && !_tourWalking && !end) { _tourWalking = true; Gameplay.Naval.SpawnProfiler.Begin(); }
            if ((_tourLog -= dt) <= 0f || end)
            {
                _tourLog = 30f;
                if (_tourWalking)
                {
                    _tourWalking = false;
                    List<string> prof = Gameplay.Naval.SpawnProfiler.End($"the main thread over the last 30 s of the ride ({_tourOver33} frames over 33 ms)");
                    if (_tourOver33 >= 150 || AutoTest.Arguments.Contains("ridewalkall")) foreach (string line in prof) Record("  " + line);
                }
                Record($"  ridetour{(end ? " done" : "")}: {_tourRidden:F0} m, leg {_tourLeg + 1}/{_tour.Count - 1}; {_tourFrames} frames, over 33 ms {_tourOver33}, " +
                       $"over 50 ms {_tourOver50}, over 100 ms {_tourOver100}, worst {_tourWorst:F0} ms; private {PrivateMb()} MB");
                if (_tourAll.Count > _tourMark) Record("    " + FrameSummary("ridetour window", _tourAll.GetRange(_tourMark, _tourAll.Count - _tourMark)));   // (per 360 m window at 12 m/s)
                _tourMark = _tourAll.Count;
                _tourFrames = _tourOver33 = _tourOver50 = _tourOver100 = 0;
                _tourWorst = 0f;
                // "ridecarry" (RideCarryRules): the loader's live units and those held only by the removal margin, per window.
                if (AutoTest.Arguments.Contains("ridecarry") && NativeSettlementLoader.CurrentLoader != null && Agent.Main != null)
                    Record("    " + NativeSettlementLoader.CurrentLoader.CarryLine(Agent.Main.Position.AsVec2));
                // "rootcensus" (a diagnostic run, never a pair arm: ~0.3-0.5 s a census): the roots census and where the loose roots
                // stand, every 30 s -- does the count grow with every settlement visited (a removal leaving children behind)?
                if (AutoTest.Arguments.Contains("rootcensus"))
                {
                    Record("    " + FrameBudgetAb.EntityCensus(Mission.Scene));
                    foreach (string l in FrameBudgetAb.LooseRoots(Mission).Take(end ? 99 : 3)) Record("    " + l);
                }
            }
            if (end)
            {
                _tourDone = true;
                Record("  " + FrameSummary($"ridetour frames ({_tourRidden:F0} m at {_rideTour[1]:F1} m/s)", _tourAll));
                if (_tourLong.Count > 0) Record($"    over 100 ms: {string.Join("; ", _tourLong)}");
                Record("    " + FrameSummary("frames that read a settlement piece", _tourRead) +
                       $"; the settlement loader's own step {_tourReadLoaderMs / Math.Max(1, _tourRead.Count):F1} ms a frame of them " +
                       $"(deferred bodies {_tourReadBodiesMs / Math.Max(1, _tourRead.Count):F1})");
                Record("    " + FrameSummary("frames that read none", _tourNoRead) +
                       $"; the settlement loader's own step {_tourNoReadLoaderMs / Math.Max(1, _tourNoRead.Count):F1} ms a frame of them " +
                       $"(deferred bodies {_tourNoReadBodiesMs / Math.Max(1, _tourNoRead.Count):F1}); stream_bodies_own_frame kept {NativeSettlementLoader.BodyFramesSkipped} frames free of a read; " +
                       NativeSettlementLoader.AddsReport());
                if (_rideMeet)
                {
                    int onRoad = _met.Values.Count(v => v.onRoad);
                    Record($"  ridemeet: {_met.Count} parties within {MeetRadius:F0} m over {_tourRidden:F0} m ({_tourRidden / Math.Max(1f, _rideTour[1]) / 60f:F1} min at {_rideTour[1]:F0} m/s), " +
                           $"{onRoad} of them within 60 m of a road line; most men walking within {MeetRadius:F0} m at once {_meetVisibleWalkers}; roads_ai {BattleSettings.RoadsAi}, party_presence {BattleSettings.PartyPresence}");
                    foreach (var g in _met.Values.GroupBy(v => v.kind.Split('(').Last().Split(',')[0]).OrderByDescending(g => g.Count()))
                        Record($"  ridemeet: {g.Key}: {g.Count()} met, {g.Count(v => v.onRoad)} within {MeetRoad:F0} m of a road line");
                    var road = _meetings.Where(m => m.onRoad).Select(m => m.t).ToList();
                    if (road.Count > 1) Record($"  ridemeet: {road.Count} met on the road, first to last {road[road.Count - 1] - road[0]:F0} s, mean gap {(road[road.Count - 1] - road[0]) / (road.Count - 1):F0} s, longest {road.Zip(road.Skip(1), (a, b) => b - a).Max():F0} s; roads_move {BattleSettings.RoadsMove}");
                    foreach (var kv in _met.OrderBy(k => k.Value.ridden))
                        Record($"    at {kv.Value.ridden:F0} m: {kv.Value.kind}{(kv.Value.onRoad ? " on the road" : " off the road")}");
                }
            }
        }

        private static long PrivateMb()
        {
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) return p.PrivateMemorySize64 >> 20;
        }

        /// <summary>"ridenav": each leg replaced by the navmesh path between its ends (an AI agent's route); a leg with no
        /// path stays straight and is logged.</summary>
        private readonly List<Vec2> _rideGates = new List<Vec2>();

        /// <summary>"rideroads": the ride's legs by road (RoadNetwork.Route, by travel time) instead of straight lines, kept 250 m from the route's
        /// gates (reaching one opens its encounter menu). A leg with no road between its ends is ridden straight, and says so.</summary>
        private List<Vec2> RoadLegs(List<Vec2> points)
        {
            Gameplay.Roads.RoadNetwork net = Gameplay.Roads.RoadNetwork.Current;
            if (net == null) { Record("  rideroads: no road network; straight"); return points; }
            var o = new List<Vec2> { points[0] };
            for (int i = 1; i < points.Count; i++)
            {
                Gameplay.Roads.RoadNetwork.Node a = net.NearestNode(points[i - 1], 1500f), b = net.NearestNode(points[i], 1500f);
                List<int> route = a != null && b != null ? net.Route(a.Id, b.Id) : null;
                if (route == null) { Record($"  rideroads: leg {i} has no road; straight"); o.Add(points[i]); continue; }
                foreach (Vec2 p in net.RoutePoints(a.Id, route))
                    if ((p - o[o.Count - 1]).Length > 2f && !_rideGates.Any(g => (g - p).Length < 250f)) o.Add(p);
                o.Add(points[i]);
            }
            return o;
        }

        private List<Vec2> NavLegs(List<Vec2> points)
        {
            var o = new List<Vec2> { points[0] };
            for (int i = 1; i < points.Count; i++)
            {
                Vec2 a = points[i - 1], b = points[i];
                var fa = PathFaceRecord.NullFaceRecord;
                var fb = PathFaceRecord.NullFaceRecord;
                Mission.Scene.GetNavMeshFaceIndex(ref fa, new Vec3(a.x, a.y, Mission.Scene.GetTerrainHeight(a, true)), true);
                Mission.Scene.GetNavMeshFaceIndex(ref fb, new Vec3(b.x, b.y, Mission.Scene.GetTerrainHeight(b, true)), true);
                var route = new NavigationPath();
                bool got = fa.IsValid() && fb.IsValid() && Mission.Scene.GetPathBetweenAIFaces(fa.FaceIndex, fb.FaceIndex, a, b, 0.3f, route, new int[0], 1f);
                if (!got || route.Size == 0) Record($"  ridenav: leg {i} has no navmesh path ({a.x:F0},{a.y:F0}) -> ({b.x:F0},{b.y:F0}); straight");
                for (int k = 0; got && k < route.Size; k++) o.Add(route[k]);
                if (!got || route.Size == 0 || (o[o.Count - 1] - b).Length > 1f) o.Add(b);
            }
            return o;
        }

        /// <summary>A frame window as region one's limit reads it: mean, p50/p90/p95/p99, worst, frames over 33/50/100 ms.</summary>
        private static string FrameSummary(string label, List<float> ms)
        {
            if (ms.Count == 0) return $"{label}: no frames";
            var s = ms.OrderBy(x => x).ToList();
            float P(double q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
            return $"{label}: {s.Count} frames, mean {s.Average():F1} ms, p50 {P(0.5):F1}, p90 {P(0.9):F1}, p95 {P(0.95):F1}, p99 {P(0.99):F1}, " +
                   $"worst {s[s.Count - 1]:F0} ms; over 33 ms {s.Count(x => x > 33f)}, over 50 ms {s.Count(x => x > 50f)}, over 100 ms {s.Count(x => x > 100f)}";
        }

        // "battleat:<pair id>:<spot>": at t=8 s the player (agent and campaign party) is put at that pairs.tsv spot, so the
        // encounter test's fight happens there (region one's R4: 100 v 100 at town_V1@field). "battleframes[:S]": every
        // frame of the player's fight from 5 s after the fill (the spawn is a load) for S seconds (120) or until it ends.
        private readonly string _battleAt = AutoTest.Arguments.Where(a => a.StartsWith("battleat:")).Select(a => a.Substring(9)).FirstOrDefault();
        private bool _battleMoved;
        private readonly float _battleFrameSecs = AutoTest.Arguments.Where(a => a == "battleframes" || a.StartsWith("battleframes:"))
            .Select(a => a.Length > 13 ? float.Parse(a.Substring(13), System.Globalization.CultureInfo.InvariantCulture) : 120f).FirstOrDefault();
        private readonly List<float> _battleMs = new List<float>();
        // "battlesplit" (G3 11-12, the coordinator's check of battle_end_batch=2's patches over the whole fight): the window split at
        // the first army's break inside it and at the player fight's end (its outcome set: that end's own frame and the ones after
        // are left out of the second part) -- one summary from 5 s after the fill to the break, one from the break to the end.
        private readonly bool _battleSplit = AutoTest.Arguments.Contains("battlesplit");
        private int _battleBreakIdx = -1, _battleEndIdx = -1;
        private (long Changed, long BatchEnd) _recacheAtBreak, _recacheAtEnd = (-1, -1);
        private string _battleOutcome0;
        private readonly List<float> _fillMs = new List<float>();
        private readonly List<string> _fillLong = new List<string>();
        // the fight's frames with a deferred-body add frame on them or the one before (the merge lands on the next simulate),
        // and the rest: physics_adds_window's pair splits on these
        private readonly List<float> _battleAddMs = new List<float>(), _battleNoAddMs = new List<float>();
        private int _battleAddsSeen = -1, _battleAddsAtStart = -1, _battleHeldAtStart; private bool _battleAddedPrev;
        // the same split for any of the loader's static-body events (a deferred add, a piece read and copied, a settlement's end burst)
        private readonly List<float> _battleAnyMs = new List<float>(), _battleNoneMs = new List<float>();
        private int _battleEvSeen = -1, _battleReadsAtStart, _battleBurstsAtStart; private bool _battleEvPrev;
        // "battletag": every fight frame with its tags, for the p95 frames against the rest (BattleTagReport)
        private struct FrameTag { public float Ms, T; public int Adds, Removes, Poses, DynAdds, DynRemoves, OurEv, Reads, OneStep, Gc0, Gc1, Gc2, Agents; public string Caller; }
        private readonly List<FrameTag> _battleTags = new List<FrameTag>();
        private int _tagGc0 = -1, _tagGc1, _tagGc2, _tagEv, _tagRd, _tagOs;
        private static System.Reflection.MemberInfo[] _churnMembers;
        private static bool _churnLooked;
        private readonly List<string> _battleLong = new List<string>();
        private readonly System.Diagnostics.Stopwatch _battleClock = new System.Diagnostics.Stopwatch();
        private bool _battleReported;
        private bool _battleWalking;
        // the fight's size (other parties join a big100 fight: R4 runs held 160-363 agents), sampled once a second
        private float _battleAgentT;
        private int _battleAgentFirst = -1, _battleAgentSum, _battleAgentN, _battleAgentPeak;
        private float _battleWalkFrom;

        private void BattleAt()
        {
            if (_battleAt == null || _battleMoved || _t < 8f || Mission.MainAgent == null) return;
            _battleMoved = true;
            string[] f = _battleAt.Split(':');
            AutoTestPair.Spot spot = f.Length == 2 ? AutoTestPair.Spots().FirstOrDefault(s => s.Id == f[0] && s.Name == f[1]) : default(AutoTestPair.Spot);
            if (spot.Name == null || !AutoTestPair.Frames().TryGetValue(f[0], out AutoTestPair.Frame frame)) { Record($"  battleat: no spot {_battleAt}"); return; }
            Vec2 at = frame.ToWorld(spot.Scene).AsVec2;
            Mission.MainAgent.TeleportToPosition(new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.2f));
            MobileParty.MainParty.Position = new CampaignVec2(LivingWorld.SceneToMap(at), true);
            Record($"  battleat: the player put at {_battleAt}, scene ({at.x:F0},{at.y:F0})");
        }

        // "fixedfight" (R4's like-for-like fight, coordinator 2026-11-08): exactly 2 x N, alone on its field. R4 big100 runs held
        // 160-393 agents with both rosters filled to 100 every time -- the spread was the world around the fight (a lord's party of
        // 121 passing 310 m off came in at full size: hp20 vs hp0c), not joiners. So from t=8 s: no other party's men walk near
        // (PartyPresence.HiddenForTests), every other party within FixedClearM stands where it is and makes no decisions (it can
        // neither join nor come by; checked every 5 s), the witnesses' joining is off, and the rosters are cut as well as filled to
        // N. The battle frames line then also gives the fight's own fighters and the map event's parties.
        private readonly bool _fixedFight = AutoTest.Arguments.Contains("fixedfight");
        private const float FixedClearM = 3000f;
        private readonly HashSet<MobileParty> _fixedFrozen = new HashSet<MobileParty>();
        private float _fixedNext;
        private bool _fixedLogged;

        private void FixField(float dt)
        {
            if (!_fixedFight || _t < 8f || Campaign.Current == null || MobileParty.MainParty == null || (_fixedNext -= dt) > 0f) return;
            _fixedNext = 5f;
            if (!_fixedLogged)
            {
                Gameplay.Party.PartyPresence.HiddenForTests = true;
                BattleSettings.Override("party_witnesses", "0");
                // native's encounter start pulls nearby parties onto either side, frozen or not (R4F_aw30a: Achios' Party)
                Gameplay.Tests.FixedFightJoins.On = true;
                Record("  fixedfight: " + Gameplay.Tests.FixedFightJoins.Patch());
            }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            int added = 0;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == MobileParty.MainParty || p == _attacker || !p.IsActive || p.CurrentSettlement != null || p.MapEvent != null || _fixedFrozen.Contains(p)) continue;
                if ((p.Position.ToVec2() - here).Length * LivingWorld.Scale > FixedClearM) continue;
                p.Ai.SetDoNotMakeNewDecisions(true);
                p.SetMoveModeHold();
                _fixedFrozen.Add(p);
                added++;
            }
            if (!_fixedLogged || added > 0)
                Record($"  fixedfight: {(_fixedLogged ? "" : "other parties' men hidden, witnesses off; ")}{added} more parties within {FixedClearM:F0} m frozen ({_fixedFrozen.Count} so far)");
            _fixedLogged = true;
        }

        // "rocklist" (the user's see-through rocks above the tree line, closein near Sargot, 2026-11-08): at 60, 120 and 180 s
        // every root 300-4000 m from the player whose box stands 15 m or more above the ground at its place -- far shells
        // (cwe_shell_), stand-ins (cwe_far_), crags, streamed pieces -- with its bearing (degrees from north, clockwise, as
        // frameab's headings), distance, height, visibility, any StreamFade on it, the lowest mesh factor alpha in it and its
        // meshes' materials with their blend modes. Take with frameab shots at the same spot to match the names to the view.
        private readonly bool _rockList = AutoTest.Arguments.Any(a => a == "rocklist" || a.StartsWith("rocklist:"));
        // "rocklist:<from>,<to>[,<max m>]": only that bearing sector (wrapping past north when from > to), out to max m (4000).
        private readonly float[] _rockSector = AutoTest.Arguments.Where(a => a.StartsWith("rocklist:")).Select(a => a.Substring(9).Split(',')
            .Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).FirstOrDefault();
        private int _rockListed;

        private void RockList()
        {
            if (!_rockList || _rockListed >= 3 || _t < 60f + 60f * _rockListed || Mission.MainAgent == null) return;
            _rockListed++;
            try
            {
                Vec3 me = Mission.MainAgent.Position;
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                var rows = new List<(float Bearing, string Line)>();
                foreach (GameEntity e in all)
                {
                    if (e.Parent != null) continue;
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                    if (hi.x < lo.x || hi.z - lo.z > 5000f) continue;   // empty or unbounded boxes
                    var c = new Vec2((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f);
                    float d = (c - me.AsVec2).Length;
                    float maxD = _rockSector != null && _rockSector.Length > 2 ? _rockSector[2] : 4000f;
                    if (d < 300f || d > maxD) continue;
                    float ground = Mission.Scene.GetTerrainHeight(c, true);
                    if (hi.z - ground < 15f) continue;
                    float bearing = (float)(Math.Atan2(c.x - me.x, c.y - me.y) * 180.0 / Math.PI + 360.0) % 360f;
                    if (_rockSector != null && _rockSector.Length > 1)
                    {
                        float b0 = _rockSector[0], b1 = _rockSector[1];
                        if (b0 <= b1 ? (bearing < b0 || bearing > b1) : (bearing < b0 && bearing > b1)) continue;
                    }
                    int minAlpha = 255, meshes = 0;
                    var mats = new Dictionary<string, int>();
                    var tree = new List<GameEntity> { e };
                    e.GetChildrenRecursive(ref tree);
                    // Floating: each mesh-bearing entity's box bottom against the ground under its centre (ROCKB: the pale rocks
                    // above the trees went with the streamed settlement pieces hidden -- native cliffs over our lower ground?).
                    int withMesh = 0, floating = 0;
                    float worstFloat = 0f;
                    string worstName = null;
                    foreach (GameEntity x in tree.Distinct())
                    {
                        if (x.MultiMeshComponentCount > 0)
                        {
                            Vec3 xl = x.GlobalBoxMin, xh = x.GlobalBoxMax;
                            if (xh.x >= xl.x)
                            {
                                withMesh++;
                                float under = Mission.Scene.GetTerrainHeight(new Vec2((xl.x + xh.x) * 0.5f, (xl.y + xh.y) * 0.5f), true);
                                float gap = xl.z - under;
                                if (gap > 5f) floating++;
                                if (gap > worstFloat) { worstFloat = gap; worstName = $"{x.Name} ({xh.z - xl.z:F0} m tall, at ({(xl.x + xh.x) * 0.5f:F0},{(xl.y + xh.y) * 0.5f:F0}), bottom z {xl.z:F1} over ground {under:F1})"; }
                            }
                        }
                        for (int i = 0; i < x.MultiMeshComponentCount && meshes < 400; i++)
                        {
                            MetaMesh mm = x.GetMetaMesh(i);
                            for (int j = 0; mm != null && j < mm.MeshCount && meshes < 400; j++)
                            {
                                Mesh m = mm.GetMeshAtIndex(j);
                                if (m == null) continue;
                                meshes++;
                                minAlpha = Math.Min(minAlpha, (int)(m.Color >> 24));
                                Material mat = m.GetMaterial();
                                string key = mat == null ? "(none)" : $"{mat.Name} [{mat.GetAlphaBlendMode()}{(mat.Flags != 0 ? ", " + mat.Flags : "")}]";
                                mats[key] = mats.TryGetValue(key, out int k) ? k + 1 : 1;
                            }
                        }
                    }
                    string fade = Gameplay.World.StreamFade.FadeOf(e);
                    rows.Add((bearing, $"{e.Name} at ({c.x:F0},{c.y:F0}) bearing {bearing:F0}, {d:F0} m, top {hi.z - ground:F0} m over the ground {ground:F1} (z {hi.z:F0}, bottom z {lo.z:F0}), " +
                                       $"{(e.GetVisibilityExcludeParents() ? "visible" : "HIDDEN")}{(fade != null ? ", " + fade : "")}, {meshes} meshes, lowest factor alpha {minAlpha}; " +
                                       $"{floating} of {withMesh} mesh entities' bottoms over 5 m above the ground{(worstName != null ? $", worst {worstFloat:F0} m: {worstName}" : "")}; " +
                                       string.Join(", ", mats.OrderByDescending(kv => kv.Value).Take(4).Select(kv => $"{kv.Key} x{kv.Value}"))));
                }
                Record($"  rocklist {_rockListed} at ({me.x:F0},{me.y:F0}): {rows.Count} roots 300-{(_rockSector != null && _rockSector.Length > 2 ? _rockSector[2] : 4000f):F0} m standing 15 m or more over the ground" +
                       $"{(_rockSector != null && _rockSector.Length > 1 ? $", bearing {_rockSector[0]:F0}-{_rockSector[1]:F0}" : "")}; {Gameplay.World.StreamFade.Report()}");
                // (all of them in a sector; 80 by bearing otherwise -- ROCK_a's cap stopped at bearing ~80 and missed the sector wanted)
                foreach (var r in rows.OrderBy(x => x.Bearing).Take(_rockSector != null ? 400 : 80)) Record("    " + r.Line);
            }
            catch (Exception ex) { Record($"  rocklist failed: {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>"mocensus" (scratch_skip_oninit's behaviour proof, coordinator 2026-11-08): at the test's end, the mission's
        /// objects by class, every scene entity's script components by class, and what the loader has in (live settlements,
        /// pieces in) -- sorted by name so the off and on arms diff line by line.</summary>
        private List<string> MoCensus()
        {
            var lines = new List<string>();
            try
            {
                var mo = Mission.MissionObjects.Where(o => o != null).GroupBy(o => o.GetType().Name).OrderBy(g => g.Key).ToList();
                lines.Add($"mocensus mission objects {mo.Sum(g => g.Count())} ({Mission.ActiveMissionObjects.Count} active): " +
                          string.Join(", ", mo.Select(g => $"{g.Key} {g.Count()}")));
                var all = new List<GameEntity>();
                Mission.Scene.GetEntities(ref all);
                var sc = new Dictionary<string, int>();
                int withScripts = 0;
                foreach (GameEntity e in all)
                {
                    bool any = false;
                    foreach (ScriptComponentBehavior c in e.GetScriptComponents())
                    {
                        if (c == null) continue;
                        string k = c.GetType().Name;
                        sc[k] = sc.TryGetValue(k, out int n) ? n + 1 : 1;
                        any = true;
                    }
                    if (any) withScripts++;
                }
                lines.Add($"mocensus scene entities {all.Count}, {withScripts} with scripts: " + string.Join(", ", sc.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")));
                NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                var live = loader?.LiveSettlements.Select(l => l.Id).OrderBy(x => x).ToList() ?? new List<string>();
                lines.Add($"mocensus loader: {live.Count} live settlements, {loader?.PiecesLoaded} pieces loaded in all: {string.Join(" ", live)}");
                // Where the torch scripts sit (121d: WindMill -63, LightCycle -20 with the switch on): per settlement in the
                // result, per piece copy in the log (sorted, so the two arms' logs diff line by line); "elsewhere" = not
                // under any settlement's piece copies (camps, ships, interiors, battles, wildlife).
                if (loader != null)
                {
                    var classes = new HashSet<string> { "WindMill", "LightCycle", "DestructableComponent", "Chair" };
                    var tally = loader.ScriptTally(classes);
                    foreach (var r in tally)
                        Log.Info($"mocensus piece {r.Settlement} #{r.Index} {r.Name}: " + string.Join(", ", r.Counts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")));
                    foreach (string k in classes.OrderBy(x => x))
                    {
                        var per = tally.Where(r => r.Counts.ContainsKey(k)).GroupBy(r => r.Settlement).OrderBy(g => g.Key, StringComparer.Ordinal)
                                       .Select(g => (g.Key, N: g.Sum(r => r.Counts[k]), P: g.Count())).ToList();
                        int inPieces = per.Sum(p => p.N);
                        int all2 = sc.TryGetValue(k, out int t) ? t : 0;
                        lines.Add($"mocensus {k}: {all2} in the scene, {inPieces} under settlement pieces, {all2 - inPieces} elsewhere; by settlement (count/pieces): " +
                                  string.Join(", ", per.Select(p => $"{p.Key} {p.N}/{p.P}")));
                    }
                }
            }
            catch (Exception ex) { lines.Add($"mocensus failed: {ex.GetType().Name}: {ex.Message}"); }
            return lines;
        }

        /// <summary>The player's map event's parties (fixedfight: exactly the attacker and the player's).</summary>
        private static string FightParties()
        {
            var e = MobileParty.MainParty?.MapEvent;
            if (e == null) return "no map event";
            return string.Join(" vs ", new[] { e.AttackerSide, e.DefenderSide }.Select(s => string.Join("+", s.Parties.Select(x => $"{x.Party.Name} {x.Party.NumberOfAllMembers}"))));
        }

        private float _physxStatsT, _physxChurnT;
        private bool _physxChurnTried, _physxCensusDone, _ceilingTried, _farStaticsTried;
        private int _battleFightFirst = -1, _battleFightPeak;
        private float _battleHzSum, _battleHzMin = float.MaxValue, _battleHzMax;
        private string _battlePartiesFirst;

        private void BattleFrames()
        {
            if (_battleFrameSecs <= 0f || _filledAt < 0f || _battleReported) return;
            float ms = _battleClock.IsRunning ? (float)_battleClock.Elapsed.TotalMilliseconds : _dt * 1000f;
            _battleClock.Restart();
            float since = _t - _filledAt;
            if (since < 5f)
            {
                // The 5 s from the fill (G3 11-11): the battle's opening frames, which the window below leaves out (r1: a
                // 188-193 ms frame at the fill, OpenWorldBattles 152 ms of it). Read by battle_open_spread's pair.
                if (since >= 0f)
                {
                    _fillMs.Add(ms);
                    if (ms >= 50f && _fillLong.Count < 12) _fillLong.Add($"{ms:F0} ms at {since:F2} s");
                }
                return;
            }
            if (BattleSettings.Raw("long_frame_ms") == null) BattleSettings.Override("long_frame_ms", "100");   // the hitch breakdown
            bool over = since >= 5f + _battleFrameSecs || (since > 20f && PlayerEncounter.Current == null);
            // "battlewalk" (the battle hunt; a diagnostic run, never a pair arm): the main thread sampled (SpawnProfiler) in 10 s
            // windows of the fight, each window's whole profile logged with the agents still fighting.
            // ("battlewalkall": every other thread too, ~25 ms apart -- what the PhysX workers do while the main thread waits)
            bool walkAll = AutoTest.Arguments.Contains("battlewalkall");
            bool walk = walkAll || AutoTest.Arguments.Contains("battlewalk");
            if (walk && (over || since - _battleWalkFrom >= 10f) && _battleWalking)
            {
                _battleWalking = false;
                foreach (string line in Gameplay.Naval.SpawnProfiler.End($"the main thread in the fight, {_battleWalkFrom - 5f:F0}-{since - 5f:F0} s ({Mission.Agents.Count(a => a.IsActive())} agents active)"))
                    Record("  " + line);
            }
            if (walk && !over && !_battleWalking) { _battleWalking = true; _battleWalkFrom = since; Gameplay.Naval.SpawnProfiler.Begin(walkAll); }
            if (!over)
            {
                if (_battleSplit)
                {
                    // (The frame this tick books is the one the fight's end was applied in, when the outcome is new now.)
                    string outcome = (_routBattles ?? Mission.GetMissionBehavior<OpenWorldBattles>())?.LastOutcome ?? "";
                    if (_battleOutcome0 == null) _battleOutcome0 = outcome;
                    else if (_battleEndIdx < 0 && outcome != _battleOutcome0) { _battleEndIdx = _battleMs.Count; _recacheAtEnd = (Gameplay.Battle.FormationRecache.ChangedCalls, Gameplay.Battle.FormationRecache.BatchEndCalls); }
                }
                _battleMs.Add(ms);
                // "physxstats" (G3's big-battle lane): what PhysX's scene holds and did in its last step, every 10 s of the fight
                // (Gameplay/Battle/PhysxStats: two const getters, called after the mission tick has waited for the step).
                if (AutoTest.Arguments.Contains("physxstats") && (_physxStatsT -= _dt) <= 0f)
                {
                    _physxStatsT = 10f;
                    foreach (string line in Gameplay.Battle.PhysxStats.Report(Mission)) Record($"  {since - 5f:F0} s, {Mission.Agents.Count(a => a.IsActive())} agents: {line}");
                }
                // diag_static_ceiling=1 (TEST ONLY): mills, floaters and the settlement loader stopped for the measured window
                if (!Gameplay.Battle.StaticCeiling.On && !_ceilingTried && BattleSettings.Raw("diag_static_ceiling") == "1")
                {
                    _ceilingTried = true;
                    Record("  " + Gameplay.Battle.StaticCeiling.Start());
                }
                // diag_park_far_statics=1 (TEST ONLY, phase 0): far stepped-world statics parked for the measured window
                if (!Gameplay.Battle.FarStatics.On && !_farStaticsTried && BattleSettings.Raw("diag_park_far_statics") == "1")
                {
                    _farStaticsTried = true;
                    Record("  " + Gameplay.Battle.FarStatics.Start(Mission));
                }
                Gameplay.Battle.FarStatics.Tick(Mission, _dt);
                // "physxcensus": once a fight, where each scene's static actors are (by distance from the player)
                if (AutoTest.Arguments.Contains("physxcensus") && !_physxCensusDone && Mission.MainAgent != null)
                {
                    _physxCensusDone = true;
                    foreach (string line in Gameplay.Battle.PhysxStats.Census(Mission, Mission.MainAgent.Position)) Record($"  {since - 5f:F0} s: {line}");
                }
                // "physxchurn": who adds, removes and moves PhysX actors (Gameplay/Battle/PhysxChurn: vtable-slot caves, drained
                // each frame, a block every 10 s; removed when the measured fight ends)
                if (AutoTest.Arguments.Contains("physxchurn"))
                {
                    if (!_physxChurnTried) { _physxChurnTried = true; _physxChurnT = 10f; Record("  " + Gameplay.Battle.PhysxChurn.Install()); }
                    Gameplay.Battle.PhysxChurn.Drain(Mission);
                    if ((_physxChurnT -= _dt) <= 0f && Gameplay.Battle.PhysxChurn.Active)
                    {
                        _physxChurnT = 10f;
                        foreach (string line in Gameplay.Battle.PhysxChurn.Report()) Record($"  {since - 5f:F0} s, {Mission.Agents.Count(a => a.IsActive())} agents: {line}");
                        // "staticmovers": the entities at the busiest static-pose cells, snapshot at one report, moved ones at the next
                        if (AutoTest.Arguments.Contains("staticmovers") && Gameplay.Battle.PhysxChurn.LastPoseCells.Count > 0)
                            foreach (string line in Gameplay.Battle.StaticMovers.Step(Mission.Scene, Gameplay.Battle.PhysxChurn.LastPoseCells)) Record($"  {since - 5f:F0} s: {line}");
                    }
                }
                int af = NativeSettlementLoader.AddFrames;
                if (_battleAddsAtStart < 0) { _battleAddsAtStart = af; _battleHeldAtStart = NativeSettlementLoader.AddFramesHeld; _battleAddsSeen = af; }
                bool addedNow = af != _battleAddsSeen;
                (addedNow || _battleAddedPrev ? _battleAddMs : _battleNoAddMs).Add(ms);
                _battleAddedPrev = addedNow; _battleAddsSeen = af;
                int ev = NativeSettlementLoader.BodyEvents;
                if (_battleEvSeen < 0) { _battleEvSeen = NativeSettlementLoader.PieceReadsTotal; _battleReadsAtStart = NativeSettlementLoader.PieceReadsTotal; _battleBurstsAtStart = NativeSettlementLoader.SettlementBodyBursts; }
                bool evNow = NativeSettlementLoader.PieceReadsTotal != _battleEvSeen;   // a piece read (and copied) on this frame
                (evNow || _battleEvPrev ? _battleAnyMs : _battleNoneMs).Add(ms);
                _battleEvPrev = evNow; _battleEvSeen = NativeSettlementLoader.PieceReadsTotal;
                if (AutoTest.Arguments.Contains("battletag")) BattleTag(ms, since - 5f, ev);
                if ((_battleAgentT -= _dt) <= 0f)
                {
                    _battleAgentT = 1f;
                    int na = Mission.Agents.Count(a => a.IsActive());
                    if (_battleAgentFirst < 0) _battleAgentFirst = na;
                    _battleAgentSum += na; _battleAgentN++; _battleAgentPeak = Math.Max(_battleAgentPeak, na);
                    // the fight's own fighters (and their mounts are in the agents above), and PhysX's rate: the engine retunes it
                    // every mission tick toward the frame rate, 20-90 Hz (0x5B0497-0x5B0512 -> setter 0x4A8460)
                    int nf = Mission.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightFighters() ?? 0;
                    if (_battleFightFirst < 0) { _battleFightFirst = nf; _battlePartiesFirst = FightParties(); }
                    _battleFightPeak = Math.Max(_battleFightPeak, nf);
                    float hz = PhysicsTickRate.Current ?? 0f;
                    _battleHzSum += hz; _battleHzMin = Math.Min(_battleHzMin, hz); _battleHzMax = Math.Max(_battleHzMax, hz);
                }
                if (ms > 100f && _battleLong.Count < 40) _battleLong.Add($"{ms:F0} ms at {since:F0} s");
                return;
            }
            _battleReported = true;
            string ceiling = Gameplay.Battle.StaticCeiling.Stop();
            if (ceiling != null) Record("  " + ceiling);
            string far = Gameplay.Battle.FarStatics.Stop();
            if (far != null) Record("  " + far);
            if (Gameplay.Battle.PhysxPoseSkip.Active)
            {
                var n = Gameplay.Battle.PhysxPoseSkip.Counts;
                Record($"  physx static pose skip: {n.Skipped} of {n.Calls} static setGlobalPose calls skipped since the mission started");
            }
            if (Gameplay.Battle.PhysxChurn.Active)
            {
                Gameplay.Battle.PhysxChurn.Drain(Mission);
                foreach (string line in Gameplay.Battle.PhysxChurn.Report()) Record($"  {since - 5f:F0} s (end), {Mission.Agents.Count(a => a.IsActive())} agents: {line}");
                Gameplay.Battle.PhysxChurn.Remove();
            }
            Record("  " + FrameSummary($"battle frames ({since - 5f:F0} s from 5 s after the fill; agents at the start {_battleAgentFirst}, mean {(_battleAgentN > 0 ? _battleAgentSum / _battleAgentN : 0)}, peak {_battleAgentPeak}, now {Mission.Agents.Count(a => a.IsActive())}; {(PlayerEncounter.Current == null ? "the fight over" : "still on")})", _battleMs));
            if (_battleLong.Count > 0) Record($"    over 100 ms: {string.Join("; ", _battleLong)}");
            if (_battleSplit)
            {
                int b = _battleBreakIdx, e = _battleEndIdx >= 0 ? _battleEndIdx : _battleMs.Count;
                if (b > 0 && b <= e && e <= _battleMs.Count)
                {
                    Record("    " + FrameSummary("battlesplit: from 5 s after the fill to the break", _battleMs.GetRange(0, b)));
                    Record("    " + FrameSummary($"battlesplit: the break to {(_battleEndIdx >= 0 ? "the fight's end (its end frame and after left out)" : "the window's end")}", _battleMs.GetRange(b, e - b)));
                }
                else Record($"    battlesplit: no split (break at frame {b}, end at frame {_battleEndIdx}, {_battleMs.Count} frames)");
                // The frames round the fight's end, each by itself: the end's frame (*) and the ones either side, so a step moved to the
                // tick after the end (battle_end_menu_next_frame) shows in the frame it went to.
                if (_battleEndIdx >= 0 && _battleEndIdx < _battleMs.Count)
                {
                    var round = new List<string>();
                    for (int i = Math.Max(0, _battleEndIdx - 2); i <= Math.Min(_battleMs.Count - 1, _battleEndIdx + 4); i++)
                        round.Add((i == _battleEndIdx ? "*" : "") + _battleMs[i].ToString("F1"));
                    Record($"    battlesplit: the frames round the fight's end, ms (* = the frame the end was applied in): {string.Join(" ", round)}");
                    // The 3 s after the end's frame (the coordinator's check that nothing over 100 ms is left round a big fight's end):
                    // every frame of 50 ms or more with its time after the end, and the 0.5-3 s span summed up.
                    var tail = new List<float>();
                    var slow = new List<string>();
                    double after = 0.0;
                    for (int i = _battleEndIdx + 1; i < _battleMs.Count && after < 3000.0; i++)
                    {
                        after += _battleMs[i];
                        if (_battleMs[i] >= 50f) slow.Add($"{_battleMs[i]:F0} ms at +{after / 1000.0:F2} s");
                        if (after >= 500.0 && after < 3000.0) tail.Add(_battleMs[i]);
                    }
                    Record($"    battlesplit: the 3 s after the end's frame ({(after >= 3000.0 ? "all in the window" : $"only {after / 1000.0:F2} s in the window")}): " +
                           (slow.Count > 0 ? $"50 ms and more: {string.Join("; ", slow)}" : "no frame of 50 ms or more"));
                    if (tail.Count > 0) Record("    " + FrameSummary("battlesplit: 0.5-3 s after the end's frame", tail));
                }
                long cEnd = _recacheAtEnd.Changed >= 0 ? _recacheAtEnd.Changed : Gameplay.Battle.FormationRecache.ChangedCalls;
                long bEnd = _recacheAtEnd.BatchEnd >= 0 ? _recacheAtEnd.BatchEnd : Gameplay.Battle.FormationRecache.BatchEndCalls;
                Record($"    battlesplit: formation recache prefix calls (battle_end_batch={BattleSettings.BattleEndBatchLevel}) -- OnUnitAddedOrRemoved {_recacheAtBreak.Changed} to the break, " +
                       $"{cEnd - _recacheAtBreak.Changed} from it to the end; OnBatchUnitRemovalEnd {_recacheAtBreak.BatchEnd} / {bEnd - _recacheAtBreak.BatchEnd}");
            }
            if (BattleSettings.ChargeLineFastLevel > 0) Record("    " + Gameplay.Battle.ChargeLineFast.Report() + " (the run's totals)");
            if (BattleSettings.WidenSearchFastLevel > 0) Record("    " + Gameplay.Battle.WidenSearchFast.Report() + " (the run's totals)");
            if (BattleSettings.Raw("world_civilians_team") != null) Record("    " + Gameplay.Battle.CiviliansTeam.Report());
            if (BattleSettings.BattleEndGcBefore) Record("    battle_end_gc_before=1: " + (OpenWorldBattles.EndGcNote.Length > 0 ? OpenWorldBattles.EndGcNote : "no collection run (no player fight's end with its panel closed yet)"));
            if (BattleSettings.FrameChangeFastLevel > 0) Record("    " + Gameplay.Battle.FrameChangeFast.Report() + " (the run's totals)");
            if (_fillMs.Count > 0)
                Record("    " + FrameSummary("the 5 s from the fill (the battle's opening, outside the window)", _fillMs) +
                       (_fillLong.Count > 0 ? $"; 50 ms and more: {string.Join("; ", _fillLong)}" : ""));
            Record($"    the fight itself: fighters at the start {_battleFightFirst}, peak {_battleFightPeak}, now {Mission.GetMissionBehavior<OpenWorldBattles>()?.PlayerFightFighters() ?? 0}; " +
                   $"parties at the start {_battlePartiesFirst}, now {FightParties()}{(_fixedFight ? $"; fixedfight, {_fixedFrozen.Count} parties frozen, {Gameplay.Tests.FixedFightJoins.KeptOut} kept out of the encounter" : "")}; " +
                   $"PhysX rate mean {(_battleAgentN > 0 ? _battleHzSum / _battleAgentN : 0f):F1} Hz (min {(_battleAgentN > 0 ? _battleHzMin : 0f):F1}, max {_battleHzMax:F1})");
            if (AutoTest.Arguments.Contains("battletag")) BattleTagReport();
            Record("    " + FrameSummary("fight frames on or after a settlement piece read", _battleAnyMs) + "; " +
                   FrameSummary("the others", _battleNoneMs) +
                   $"; in the fight: piece reads {NativeSettlementLoader.PieceReadsTotal - _battleReadsAtStart}, settlement bursts {NativeSettlementLoader.SettlementBodyBursts - _battleBurstsAtStart}");
            Record("    " + FrameSummary("fight frames on or after a deferred-body add frame", _battleAddMs) + "; " +
                   FrameSummary("the others", _battleNoAddMs) +
                   $"; add frames in the fight {NativeSettlementLoader.AddFrames - Math.Max(0, _battleAddsAtStart)}, held {NativeSettlementLoader.AddFramesHeld - _battleHeldAtStart}; run so far: {NativeSettlementLoader.AddsReport()}");
        }

        // An army breaking (battle_morale) in a "battleframes" fight: one row per break (G3's battle_rout_by_frame pair). The frames of the 5 s
        // after it; native's flight callbacks for the broken side by the frame (MissionAgentPanicHandler's pre-tick: each is one man's Retreat --
        // his flee point's navmesh walk -- and his leaving his formation), which is what times the rout here: a man's "running" flag comes from
        // the native AI some frames after his Retreat; and the side's standing men by the second. A frame here runs from one test tick to the
        // next, so the callbacks counted with it are the ones of its own pre-tick. A row closes 20 s after its break, when the fight is over or
        // at the test's end.
        private sealed class RoutRow
        {
            public int N, Standing0, Running0, FleeSeen, Flights, Men0, Batches0, MostFlights, PrevFlights;
            public BattleSideEnum Side;
            public string Why, Where;
            public float At, Half = -1f, Ninety = -1f, Last = -1f, MostAt, NextCensus = 1f, WindowClosed = -1f;
            public bool ByFrame, InWindow;
            public readonly List<float> Ms = new List<float>();
            public readonly List<(float Ms, float T, int Flights, int Before)> Frames = new List<(float, float, int, int)>();
            public readonly List<int> Standing = new List<int>();
        }
        private readonly System.Diagnostics.Stopwatch _routClock = new System.Diagnostics.Stopwatch();
        private readonly List<RoutRow> _routOpen = new List<RoutRow>();
        private OpenWorldBattles _routBattles;
        private int _routSeen = -1, _routRows, _routMenSeen, _routBatchesSeen;
        private readonly int[] _routFleeSeen = new int[2];   // the flight callbacks by side as they stood at the last test tick

        private void RoutRows()
        {
            if (_battleFrameSecs <= 0f || _filledAt < 0f || _phase == 999) return;
            float ms = _routClock.IsRunning ? (float)_routClock.Elapsed.TotalMilliseconds : _dt * 1000f;
            _routClock.Restart();
            if (_routBattles == null && (_routBattles = Mission.GetMissionBehavior<OpenWorldBattles>()) == null) return;
            float since = _t - _filledAt;
            if (_routSeen < 0) { _routSeen = OpenWorldBattles.ArmiesBroken; _routMenSeen = OpenWorldBattles.RoutMen; _routBatchesSeen = OpenWorldBattles.RoutBatches; }
            int broke = OpenWorldBattles.ArmiesBroken - _routSeen;
            if (broke > 0)
            {
                _routSeen = OpenWorldBattles.ArmiesBroken;
                BattleSideEnum last = OpenWorldBattles.LastBrokenSide;
                // (both sides in one update: the other one's row too, under the last one's reason)
                foreach (BattleSideEnum side in broke > 1 ? new[] { last.GetOppositeSide(), last } : new[] { last })
                {
                    int i = (int)side;
                    if (i < 0 || i >= OpenWorldBattles.FleeCallsBySide.Length || _routRows >= 4) continue;
                    (int standing, int running) = _routBattles.PlayerFightSideCensus(side);
                    bool inWindow = since >= 5f && !_battleReported;
                    if (_battleBreakIdx < 0 && inWindow) { _battleBreakIdx = _battleMs.Count; _recacheAtBreak = (Gameplay.Battle.FormationRecache.ChangedCalls, Gameplay.Battle.FormationRecache.BatchEndCalls); }   // (battlesplit)
                    _routOpen.Add(new RoutRow
                    {
                        N = ++_routRows, Side = side, Why = OpenWorldBattles.LastArmyBreak, At = since, Standing0 = standing, Running0 = running,
                        // (all three as they stood a test tick ago: before the break's own first batch, whichever of the two behaviours ticks first)
                        FleeSeen = _routFleeSeen[i], Men0 = _routMenSeen, Batches0 = _routBatchesSeen,
                        ByFrame = BattleSettings.BattleRoutByFrame, InWindow = inWindow,
                        Where = since < 5f ? "before the frame window opened (it opens 5 s after the fill)"
                              : inWindow ? $"{since - 5f:F1} s into the {_battleFrameSecs:F0} s frame window"
                              : "after the frame window closed",
                    });
                }
            }
            _routMenSeen = OpenWorldBattles.RoutMen; _routBatchesSeen = OpenWorldBattles.RoutBatches;
            for (int i = 0; i < _routFleeSeen.Length; i++) _routFleeSeen[i] = OpenWorldBattles.FleeCallsBySide[i];
            bool fightOver = since > 20f && PlayerEncounter.Current == null;
            for (int k = _routOpen.Count - 1; k >= 0; k--)
            {
                RoutRow r = _routOpen[k];
                float t = since - r.At;
                int flee = OpenWorldBattles.FleeCallsBySide[(int)r.Side], now = flee - r.FleeSeen;
                r.FleeSeen = flee;
                r.Flights += now;
                if (now > 0) r.Last = t;
                if (now > r.MostFlights) { r.MostFlights = now; r.MostAt = t; }
                if (r.Standing0 > 0 && r.Half < 0f && r.Flights >= 0.5f * r.Standing0) r.Half = t;
                if (r.Standing0 > 0 && r.Ninety < 0f && r.Flights >= 0.9f * r.Standing0) r.Ninety = t;
                if (t > 0f && t <= 5f)   // (not the tick the row opened on: its frame ended at the break)
                {
                    r.Ms.Add(ms);
                    r.Frames.Add((ms, t, now, r.PrevFlights));
                    if (r.InWindow && _battleReported && r.WindowClosed < 0f) r.WindowClosed = t;
                }
                r.PrevFlights = now;
                if (t >= r.NextCensus) { r.NextCensus += 1f; r.Standing.Add(_routBattles.PlayerFightSideCensus(r.Side).Standing); }
                if (t < 20f && !fightOver) continue;
                RoutRowClose(r, fightOver ? $"with the fight over, {t:F1} s after the break" : "20 s after the break");
                _routOpen.RemoveAt(k);
            }
        }

        private void RoutRowClose(RoutRow r, string how)
        {
            (int standing, int running) = _routBattles.PlayerFightSideCensus(r.Side);
            string At(float v) => v < 0f ? "not reached" : $"{v:F2} s";
            Record($"  rout row {r.N} (battle_rout_by_frame={(r.ByFrame ? "1: the men by the frame" : "0: 120 men in the update's frame")}): {r.Why} -- the break fell {r.At:F1} s after the fill, " +
                   $"{r.Where}; the row closed {how}");
            Record("    " + FrameSummary("the 5 s after the break", r.Ms) + (r.WindowClosed >= 0f ? $" (the frame window's own report fell {r.WindowClosed:F1} s into them)" : ""));
            Record($"    its longest frames: {string.Join("; ", r.Frames.OrderByDescending(f => f.Ms).Take(4).OrderBy(f => f.T).Select(f => $"{f.Ms:F0} ms at {f.T:F2} s ({f.Flights} flights in it, {f.Before} in the one before)"))}");
            Record($"    the side at the break: {r.Standing0} AI men standing, {r.Running0} running; flight callbacks since (one man's Retreat each): {r.Flights}, half of the standing by {At(r.Half)}, " +
                   $"90 % by {At(r.Ninety)}, the last at {At(r.Last)}; most in one frame {r.MostFlights} (at {r.MostAt:F2} s); at the close {standing} standing, {running} running; " +
                   $"standing by the second: {string.Join(" ", r.Standing)}");
            Record($"    our break since: {OpenWorldBattles.RoutMen - r.Men0} men's nerve taken in {OpenWorldBattles.RoutBatches - r.Batches0} batches (one side's men in one frame); the most in one batch this run {OpenWorldBattles.RoutMostInBatch}");
            Record("    " + (BattleSettings.FormationRecacheOnce ? Gameplay.Battle.FormationRecache.Report() + " (the run's totals)" : "formation_recache_once=0: native's three passes for every man who leaves"));
        }

        private void RoutRowsFlush()
        {
            if (_routBattles != null)
                foreach (RoutRow r in _routOpen) RoutRowClose(r, $"at the test's end, {_t - _filledAt - r.At:F1} s after the break");
            _routOpen.Clear();
            if (_battleFrameSecs > 0f && _filledAt >= 0f && _routRows == 0 && BattleSettings.BattleMorale) Record("  rout rows: no army broke in this fight");
        }

        /// <summary>battletag: this frame's tags. G3's per-frame churn statics (Gameplay.Battle.PhysxChurn.LastFrame*, filled
        /// by churn's Drain earlier in this tick, under physxchurn) are read by name: without them those tags stay -1.</summary>
        private void BattleTag(float ms, float t, int ev)
        {
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            int rd = NativeSettlementLoader.PieceReadsTotal;
            int os1 = NativeSettlementLoader.OneStepCopies;
            if (_tagGc0 < 0) { _tagGc0 = g0; _tagGc1 = g1; _tagGc2 = g2; _tagEv = ev; _tagRd = rd; _tagOs = os1; }
            if (!_churnLooked)
            {
                _churnLooked = true;
                Type ct = typeof(AutoTestLiving).Assembly.GetType("CalradiaWorldEngine.Gameplay.Battle.PhysxChurn");
                var names = new[] { "LastFrameSteppedStaticAdds", "LastFrameSteppedStaticRemoves", "LastFrameSteppedStaticPoses", "LastFrameDynamicAdds", "LastFrameDynamicRemoves", "LastFrameTopAddCaller" };
                const System.Reflection.BindingFlags bf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                _churnMembers = names.Select(n => ct == null ? null : (System.Reflection.MemberInfo)ct.GetField(n, bf) ?? ct.GetProperty(n, bf)).ToArray();
                Record($"  battletag: churn per-frame counters {(_churnMembers.All(m => m != null) ? "found" : "missing: " + string.Join(", ", names.Where((n, i) => _churnMembers[i] == null)))}");
            }
            object Get(int i) { var m = _churnMembers[i]; try { return m is System.Reflection.FieldInfo f ? f.GetValue(null) : (m as System.Reflection.PropertyInfo)?.GetValue(null); } catch (Exception) { return null; } }
            int I(int i) => Get(i) is IConvertible c ? Convert.ToInt32(c) : -1;
            _battleTags.Add(new FrameTag { Ms = ms, T = t, Adds = I(0), Removes = I(1), Poses = I(2), DynAdds = I(3), DynRemoves = I(4), Caller = Get(5) as string,
                                           OurEv = ev - _tagEv - (rd - _tagRd), Reads = rd - _tagRd, OneStep = os1 - _tagOs, Gc0 = g0 - _tagGc0, Gc1 = g1 - _tagGc1, Gc2 = g2 - _tagGc2, Agents = Mission.Agents.Count });
            _tagGc0 = g0; _tagGc1 = g1; _tagGc2 = g2; _tagEv = ev; _tagRd = rd; _tagOs = os1;
        }

        /// <summary>battletag's report: the slowest 5 % of the fight's frames against the rest -- how many had stepped-world
        /// static adds / removes / pose sets (this frame's drain or the one before: the drain is about a frame late), one of our
        /// body events, a GC; their add callers; and the 15 slowest frames one by one. hangms:N's stacks are in cwe_hang.txt.</summary>
        private void BattleTagReport()
        {
            if (_battleTags.Count < 20) return;
            var tags = _battleTags;
            float cut = tags.Select(x => x.Ms).OrderBy(x => x).ElementAt((int)(0.95 * tags.Count));
            // the drain is about a frame off the calls (G3: frame N's calls show in frame N+1's drain), so a frame's tag is its own
            // drain, the one before or the one after
            bool Near(int i, Func<FrameTag, bool> f) => f(tags[i]) || (i > 0 && f(tags[i - 1])) || (i + 1 < tags.Count && f(tags[i + 1]));
            string Share(IEnumerable<int> idx, string what, Func<FrameTag, bool> f) { var l = idx.ToList(); int n = l.Count(i => Near(i, f)); return $"{what} {n} of {l.Count} ({(l.Count > 0 ? 100.0 * n / l.Count : 0):F0} %)"; }
            var slow = Enumerable.Range(0, tags.Count).Where(i => tags[i].Ms >= cut).ToList();
            var rest = Enumerable.Range(0, tags.Count).Where(i => tags[i].Ms < cut).ToList();
            foreach (var (name, idx) in new[] { ($"slowest 5 % (>= {cut:F1} ms)", slow), ("the rest", rest) })
                Record($"  battletag {name}: " + string.Join(", ", new[] {
                    Share(idx, "stepped static adds", x => x.Adds > 0), Share(idx, "stepped static removes", x => x.Removes > 0),
                    Share(idx, "stepped static pose sets", x => x.Poses > 0), Share(idx, "dynamic adds/removes", x => x.DynAdds > 0 || x.DynRemoves > 0),
                    Share(idx, "our deferred adds / settlement bursts", x => x.OurEv > 0), Share(idx, "settlement piece reads", x => x.Reads > 0), Share(idx, "pieces copied with their bodies (scripted)", x => x.OneStep > 0), Share(idx, "gen-0 GC", x => x.Gc0 > 0), Share(idx, "gen-1/2 GC", x => x.Gc1 > 0 || x.Gc2 > 0) }));
            var callers = slow.SelectMany(i => new[] { i > 0 ? tags[i - 1].Caller : null, tags[i].Caller, i + 1 < tags.Count ? tags[i + 1].Caller : null })
                              .Where(c => !string.IsNullOrEmpty(c)).GroupBy(c => c).OrderByDescending(g => g.Count()).Take(6);
            // where the stepped static adds come from: frames with a one-step (scripted) copy, with plain reads only, with neither
            // (adds counted in the frame's own drain and the next: the drain lags the calls by about a frame)
            int AddsNear(int i) => Math.Max(0, tags[i].Adds) + (i + 1 < tags.Count ? Math.Max(0, tags[i + 1].Adds) : 0);
            foreach (var (what, sel) in new (string, Func<FrameTag, bool>)[] { ("a one-step (scripted) copy", x => x.OneStep > 0),
                                                                             ("plain reads only", x => x.Reads > 0 && x.OneStep <= 0),
                                                                             ("no read", x => x.Reads <= 0) })
            {
                var fr = Enumerable.Range(0, tags.Count).Where(i => sel(tags[i])).ToList();
                Record($"  battletag frames with {what}: {fr.Count}, mean {(fr.Count > 0 ? fr.Average(i => tags[i].Ms) : 0):F1} ms, " +
                       $"stepped static adds (own + next drain) {(fr.Count > 0 ? fr.Average(i => (double)AddsNear(i)) : 0):F1} a frame, {(fr.Count > 0 ? 100.0 * fr.Count(i => AddsNear(i) > 0) / fr.Count : 0):F0} % with any");
            }
            Record($"  battletag slow frames' top add callers (the drains before, of and after them): {string.Join("; ", callers.Select(g => $"{g.Key} x{g.Count()}"))}");
            foreach (int i in Enumerable.Range(0, tags.Count).OrderByDescending(i => tags[i].Ms).Take(15).OrderBy(i => i))
            {
                FrameTag x = tags[i], p = i > 0 ? tags[i - 1] : default, n = i + 1 < tags.Count ? tags[i + 1] : default;
                Record($"    {x.T:F1} s {x.Ms:F0} ms (prev/this/next drain): static adds {p.Adds}/{x.Adds}/{n.Adds}, removes {p.Removes}/{x.Removes}/{n.Removes}, poses {p.Poses}/{x.Poses}/{n.Poses}, " +
                       $"dyn +{x.DynAdds}/-{x.DynRemoves} (next +{n.DynAdds}/-{n.DynRemoves}), our adds/bursts {p.OurEv}/{x.OurEv}/{n.OurEv}, piece reads {p.Reads}/{x.Reads}/{n.Reads} (with bodies {p.OneStep}/{x.OneStep}/{n.OneStep}), GC {x.Gc0}/{x.Gc1}/{x.Gc2}, agents {x.Agents}, " +
                       $"add caller {x.Caller ?? "-"} (next {n.Caller ?? "-"})");
            }
        }

        private void RideReport(bool last)
        {
            if (_road == null || _road.Count < 2) return;
            long mb = PrivateMb();
            _ridePeakMb = Math.Max(_ridePeakMb, mb);
            long ws;
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) ws = p.WorkingSet64 >> 20;
            Record($"  roadride{(last ? " done" : "")}: {_rideRidden:F0} m ridden, {_rideTurns} turns; private {mb} MB (start {_rideStartMb}, peak {_ridePeakMb}), " +
                   $"working set {ws} MB; flora: {FloraStream.BucketReport()}");
            if (last) _rideReported = true;
        }

        private readonly bool _roadWalk = AutoTest.Arguments.Contains("roadwalk");
        private List<Vec2> _road;
        private int _roadIndex, _roadSamples, _roadOnNav, _roadSteps, _roadLinked;
        private float _roadDone, _roadLength, _roadNextSample;
        private string _roadWorst = "-";
        private Vec3 _roadLast = Vec3.Invalid;

        private void WalkRoad(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f) return;
            if (_road == null)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string file = Path.Combine(WorldData.Root, $"native_roads_{Mission.SceneName}.tsv");
                if (!File.Exists(file)) { Record($"  road walk: no {file}"); _road = new List<Vec2>(); return; }
                Vec2 at = me.Position.AsVec2;
                float best = float.MaxValue;
                string[] lines = File.ReadAllLines(file);
                for (int k = 0; k < lines.Length; k++)
                {
                    var pts = lines[k].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(q => q.Split(','))
                        .Select(q => new Vec2(float.Parse(q[0], inv), float.Parse(q[1], inv))).ToList();
                    float len = Enumerable.Range(1, Math.Max(0, pts.Count - 1)).Sum(i => (pts[i] - pts[i - 1]).Length);
                    if (pts.Count < 2 || len < 800f) continue;
                    float near = pts.Min(q => (q - at).Length);
                    if (near < best) { best = near; _road = pts; _roadIndex = k; _roadLength = len; }
                }
                if (_road == null) { Record("  road walk: no road of 800 m or more"); _road = new List<Vec2>(); return; }
                Record($"  road walk: road {_roadIndex} of {lines.Length} ({_road.Count} points, {_roadLength:F0} m), {best:F0} m from the player");
            }
            if (_road.Count < 2 || _roadDone >= _roadLength) return;
            _roadDone = Math.Min(_roadLength, _roadDone + 6f * dt);
            Vec2 pos = PointAt(_roadDone), dir = (PointAt(_roadDone + 5f) - pos).Normalized();
            var at3 = new Vec3(pos.x, pos.y, Mission.Scene.GetTerrainHeight(pos, true) + 0.2f);
            me.TeleportToPosition(at3);
            if (dir.IsNonZero()) me.LookDirection = new Vec3(dir.x, dir.y, -0.1f).NormalizedCopy();
            if (_roadDone < _roadNextSample) return;
            _roadNextSample = _roadDone + 25f;
            _roadSamples++;
            var face = PathFaceRecord.NullFaceRecord;
            Mission.Scene.GetNavMeshFaceIndex(ref face, at3, true);
            if (face.IsValid()) _roadOnNav++;
            if (_roadLast.IsValid)
            {
                _roadSteps++;
                var wa = new WorldPosition(Mission.Scene, _roadLast);
                var wb = new WorldPosition(Mission.Scene, at3);
                float straight = (at3.AsVec2 - _roadLast.AsVec2).Length;
                bool ok = Mission.Scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out float d) && d < 1e20f;
                if (ok && d <= 2f * straight + 2f) _roadLinked++;
                else _roadWorst = $"({at3.x:F0},{at3.y:F0}) {(ok ? d.ToString("F0") + " m" : "NO PATH")} for {straight:F0} m";
            }
            _roadLast = at3;
        }

        // "hideoutvisit": from t=20 s the player stands 120 m outside the nearest placed hideout (native_settlements_<scene>.tsv
        // kind hideout), looking at it: its pieces stream in (the abandoned camp); at 60 s the camp turns occupied (the
        // loader's second state: fires, loot, tents), at 90 s abandoned again; a navmesh path to the camp's centre is
        // checked. The smoke test of the hideouts build.
        private readonly bool _hideoutVisit = AutoTest.Arguments.Any(a => a == "hideoutvisit" || a.StartsWith("hideoutvisit:"));
        // "hideoutvisit:<m>": stand that far out instead of 120 m (a camp behind a rise is out of view from 120 m: HV_look, 2026-11-08).
        private readonly float _hideoutOut = AutoTest.Arguments.Where(a => a.StartsWith("hideoutvisit:")).Select(a => float.Parse(a.Substring(13), System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(120f).First();
        private string _hideout;
        private Vec2 _hideoutAt, _hideoutStand;
        private int _hideoutStep;

        private void VisitHideout()
        {
            Agent me = Mission.MainAgent;
            if (me == null || _t < 20f) return;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (_hideout == null)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                string file = Path.Combine(WorldData.Root, $"native_settlements_{Mission.SceneName}.tsv");
                Vec2 at = me.Position.AsVec2;
                float best = float.MaxValue;
                foreach (string line in File.ReadAllLines(file))
                {
                    string[] f = line.Split('	');
                    if (f.Length < 7 || f[1] != "hideout") continue;
                    var c = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv));
                    if ((c - at).Length < best) { best = (c - at).Length; _hideout = f[0]; _hideoutAt = c; }
                }
                if (_hideout == null) { Record("  hideout visit: no hideout in the world"); _hideout = ""; return; }
                Vec2 dir = (at - _hideoutAt).Normalized();
                if (!dir.IsNonZero()) dir = new Vec2(0f, -1f);
                _hideoutStand = _hideoutAt + dir * _hideoutOut;
                Record($"  hideout visit: {_hideout} at ({_hideoutAt.x:F0},{_hideoutAt.y:F0}), {best:F0} m away; standing {_hideoutOut:F0} m out");
            }
            if (_hideout.Length == 0) return;
            if ((me.Position.AsVec2 - _hideoutStand).Length > 2f)
                me.TeleportToPosition(new Vec3(_hideoutStand.x, _hideoutStand.y, Mission.Scene.GetTerrainHeight(_hideoutStand, true) + 0.3f));
            Vec2 look = (_hideoutAt - _hideoutStand).Normalized();
            me.LookDirection = new Vec3(look.x, look.y, -0.1f).NormalizedCopy();
            float[] at_ = { 45f, 60f, 75f, 90f, 105f };
            if (_hideoutStep >= at_.Length || _t < at_[_hideoutStep]) return;
            int step = _hideoutStep++;
            int ents = loader?.StreamedEntities(_hideout).Count ?? -1;
            var a = new WorldPosition(Mission.Scene, new Vec3(_hideoutStand.x, _hideoutStand.y, Mission.Scene.GetTerrainHeight(_hideoutStand, true)));
            var b = new WorldPosition(Mission.Scene, new Vec3(_hideoutAt.x, _hideoutAt.y, Mission.Scene.GetTerrainHeight(_hideoutAt, true)));
            bool ok = Mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out float d) && d < 1e20f;
            Record($"  hideout visit {_t:F0} s: {_hideout} live {loader?.LiveSettlements.Any(l => l.Id == _hideout)}, streamed {loader?.StreamComplete(_hideout)}, " +
                   $"{ents} piece entities, navmesh {loader?.NavLoaded(_hideout)}, occupied {loader?.IsUnderSiege(_hideout)}, " +
                   $"{loader?.PropPositions(_hideout, n => true).Count} props of this state; path to the centre {(ok ? d.ToString("F0") + " m" : "NONE")} (straight {_hideoutOut:F0} m)");
            if (step == 0) Shot("hideout_abandoned");
            if (step == 1) loader?.SetSiege(_hideout, true);
            if (step == 2) Shot("hideout_occupied");
            if (step == 3) loader?.SetSiege(_hideout, false);
            if (step == 4) Shot("hideout_abandoned_end");   // (abandoned in every run: the 45 s shot shows whatever state the campaign had)
        }

        private Vec2 PointAt(float s)
        {
            for (int i = 1; i < _road.Count; i++)
            {
                float l = (_road[i] - _road[i - 1]).Length;
                if (s <= l) return _road[i - 1] + (_road[i] - _road[i - 1]).Normalized() * s;
                s -= l;
            }
            return _road[_road.Count - 1];
        }

        private readonly HashSet<string> _shots = new HashSet<string>();

        // "carryshot" (with ridetour and stream_margin_standin_m): the first two settlements the ride leaves behind its stand-in
        // are photographed from where the swap happens: when one is within 40 m of its swap, the camera turns to it and takes
        // "carry_<id>_a_pieces"; the frame after the swap, "carry_<id>_b_standin" (the pop, if any, is the difference).
        private string _carryId;
        private Vec2 _carryAt;
        private int _carryShots, _carryHides, _carryStep;   // step: 0 aimed, 1 first shot taken, 2 swapped (second shot next tick)
        private float _carrySince;

        private void CarryShot(Agent me, Vec2 pos)
        {
            if (_carryShots >= 2 || !AutoTest.Arguments.Contains("carryshot")) return;
            if (_carryId == null)
            {
                var soon = NativeSettlementLoader.MarginSoon(pos, 40f);
                if (soon == null) return;
                _carryId = soon.Value.Id;
                _carryAt = soon.Value.Centre;
                _carryHides = NativeSettlementLoader.MarginHides;
                _carrySince = _t;
                _carryStep = 0;
                AimAt(me, pos);   // (the camera turns this tick; the shots come a tick after what they show)
                return;
            }
            AimAt(me, pos);
            if (_carryStep == 0)
            {
                _carryStep = 1;
                Shot($"carry_{_carryId}_a_pieces");
                Record($"  carryshot: {_carryId} {(_carryAt - pos).Length:F0} m away, before its swap: carry_{_carryId}_a_pieces");
                return;
            }
            if (_carryStep == 1 && NativeSettlementLoader.MarginHides > _carryHides && NativeSettlementLoader.MarginLast == _carryId)
            {
                _carryStep = 2;
                return;
            }
            if (_carryStep == 2)
            {
                Shot($"carry_{_carryId}_b_standin");
                Record($"  carryshot: {_carryId} {(_carryAt - pos).Length:F0} m away, swapped {(_t - _carrySince):F1} s after the first shot: carry_{_carryId}_b_standin");
                _carryShots++;
                _carryId = null;
            }
            else if (_t - _carrySince > 15f)
            {
                Record($"  carryshot: {_carryId} did not swap within 15 s; given up");
                _carryShots++;
                _carryId = null;
            }
        }

        /// <summary>carryshot: the rider and the camera turned to the settlement being photographed.</summary>
        private void AimAt(Agent me, Vec2 pos)
        {
            Vec2 dir = (_carryAt - pos).Normalized();
            if (!dir.IsNonZero()) return;
            me.LookDirection = new Vec3(dir.x, dir.y, -0.02f).NormalizedCopy();
            try
            {
                object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(dir.x, dir.y, 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.02f });
                }
            }
            catch (Exception)
            {
            }
        }

        /// <summary>One screenshot per tag (a capture stalls the game 1-2.5 s on the whole map: repeated every report,
        /// it looked like a freeze in the world itself).</summary>
        /// <summary>The player's camera turned along the ride (rideshots and playeye): bearing, a little below the horizon.</summary>
        private static void AimRideCamera(Vec2 dir)
        {
            try
            {
                object top = Type.GetType("TaleWorlds.ScreenSystem.ScreenManager, TaleWorlds.ScreenSystem")?.GetProperty("TopScreen")?.GetValue(null);
                if (top != null && top.GetType().Name == "MissionScreen")
                {
                    top.GetType().GetProperty("CameraBearing")?.SetValue(top, new Vec3(dir.x, dir.y, 0f).RotationZ);
                    top.GetType().GetProperty("CameraElevation")?.GetSetMethod(true)?.Invoke(top, new object[] { -0.08f });
                }
            }
            catch (Exception)
            {
            }
        }

        private void Shot(string tag)
        {
            // Opt-in ("shots" argument) for battle and spot tests: a capture stalls 1-2.5 s and shows up in the frame stats.
            if ((_big > 0 || _spot != null) && !AutoTest.Arguments.Contains("shots")) return;
            if (AutoTest.Arguments.Contains("worldtown")) return;   // the ceiling's pair measures frames: no captures
            if (!_shots.Add(tag)) return;
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, tag + ".png"));
            }
            catch (Exception)
            {
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            Gameplay.Tests.ResultFileWriter.Write(_results);   // autotest_result_writer: off the main thread
        }
    }
}
