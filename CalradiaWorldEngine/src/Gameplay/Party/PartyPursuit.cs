using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Context;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Pursuit and escape (battle_settings party_pursuit; the user: "ai parties should be able to catch up if they
    /// realistically could be faster than you"). Real-time pacing slows the campaign clock so that every party marches at
    /// 1.4-2.1 m/s, while the player runs 4-5 m/s and rides 10+; nothing could catch a player who did not stop.
    /// <list type="bullet">
    /// <item><b>Who.</b> Native decides, unchanged: a party the campaign AI has engaging the player (hostility, strength,
    /// its intent; law patrols and hunters by SetMoveEngageParty too), or fleeing from them. This only reads
    /// ShortTermBehavior, within <see cref="RangeFactor"/> x the native encounter joining radius of the player (native
    /// itself looks 3 x that far, so it lets go first). Further off a party marches as ever.</item>
    /// <item><b>How fast.</b> <see cref="ChaseSpeed"/>: the speed its men can hold at full stretch, foot or horse by its
    /// share of riders, times native's own MobileParty.Speed against a 100-man party on foot by day (so size, weight,
    /// wounds, terrain, night, roads, morale and the Pathfinding and Scouting perks all count). A plain conversion cannot do
    /// it: native gives cavalry only +30 % (a march's pace), where a horse runs twice a man.</item>
    /// <item><b>Horses tire.</b> Above <see cref="Survival.HorseWind.GallopSpeed"/> a party's horses use the numbers of the
    /// player's own (Survival.HorseWind, with switch fatigue): blown, they canter until rested. Men on foot do not tire: their
    /// gait is a pace held, under a free man's 6 m/s run, which does wind him (Survival.RunWind).</item>
    /// <item><b>The player's speed is never set here</b>, nothing compares speeds to decide an outcome. Both move at what
    /// they can do; whoever is faster gets there or gets away. It is read for native's decision to start (PursuitAi).</item>
    /// <item><b>The move.</b> The campaign keeps moving the party at its clock's pace; here the rest of the chase speed is
    /// added on the main thread between campaign ticks, along the party's own native path (towards NextTargetPosition, never
    /// past it, on the same navmesh island: native's own check). No patch on the parallel party tick, and native's
    /// Speed stays what its AI reasons with. Shown or not, a party moves alike, so nothing jumps at a tier boundary.
    /// Its men follow in PartyPresence.Pursuit.cs. Reaching the player is native's own encounter (EncounterManager, at the
    /// native 0.5 map units): nothing here starts a fight.</item>
    /// <item><b>Cost.</b> A locator search round the player twice a second, not the 500+ parties; the move costs a face
    /// lookup per chaser ten times a second.</item>
    /// </list>
    /// </summary>
    public class PartyPursuit : MissionLogic
    {
        public static bool On => BattleSettings.PartyPursuit;

        /// <summary>A chase lasts within this many native joining radii (3 map units) of the player: native drops a target
        /// past 3, a party told to hunt the player (patrols, hunters) marches on past this.</summary>
        public const float RangeFactor = 4.5f;
        /// <summary>Native's own CavalryEffect (DefaultPartySpeedCalculatingModel, private): taken back out of the speed, as
        /// the gait already says what riders can do.</summary>
        private const float CavalryEffect = 0.3f;
        private const float MinShare = 0.5f, MaxShare = 1.2f;
        private const float ScanInterval = 0.5f, MoveInterval = 0.1f;

        private sealed class Run
        {
            public MobileParty Party;
            public bool Active, Seen, Flee, Blown;
            /// <summary>Metres a second it moves now, and what the campaign's clock does not give it, in map units a second.</summary>
            public float Speed, Extra;
            public float Exertion, Since, StartDistance;
        }

        private static readonly Dictionary<MobileParty, Run> Runs = new Dictionary<MobileParty, Run>();
        private readonly List<MobileParty> _gone = new List<MobileParty>();
        private float _scanTimer, _moveTimer, _now, _lastActive;
        private IDisposable _capScope;
        private Vec2 _playerAt = Vec2.Invalid;
        private float _playerSpeed;

        /// <summary>The player's real speed for native's engage decision (PursuitAi), 3 s smoothed; negative = native's own
        /// model speed (switch off, or the player not out in the world). Published here, read in the AI tick.</summary>
        public static float RealSpeedForAi { get; private set; } = -1f;
        private static float _aiFoot, _aiHorse, _aiReference;

        /// <summary>Tests: the player reads as going this fast (negative: as he really does).</summary>
        public static float TestPlayerSpeed = -1f;

        // ---- tests and logs
        public static int Started { get; private set; }
        public static int ActiveNow { get; private set; }
        public static string LastEnd { get; private set; } = "";

        /// <summary>A party's chase speed in m/s now (an army's attached party: its leader's); 0 = not in a chase.</summary>
        public static float SpeedOf(MobileParty p)
        {
            if (Runs.Count == 0 || p == null) return 0f;
            return Runs.TryGetValue(p.AttachedTo ?? p, out Run r) && r.Active ? r.Speed : 0f;
        }

        /// <summary>The rule: metres a second a party can chase or flee at. partySpeed is native's MobileParty.Speed, riderShare
        /// its men with horses (0-1), referenceSpeed native's speed for 100 men on foot by day. A party holds to what most of its
        /// men can do, so its gait goes by the square of the share (half riders: a quarter of the way from a man's run to a
        /// horse's gallop; the others would be left behind).</summary>
        public static float ChaseSpeed(float partySpeed, float riderShare, bool blown, float footSpeed, float horseSpeed, float referenceSpeed)
        {
            float share = MBMath.ClampFloat(partySpeed / (1f + CavalryEffect * riderShare) / referenceSpeed, MinShare, MaxShare);
            float top = Math.Max(footSpeed, blown ? Math.Min(horseSpeed, Survival.HorseWind.BlownSpeed) : horseSpeed);
            return (footSpeed + (top - footSpeed) * riderShare * riderShare) * share;
        }

        /// <summary>Tests: the real speed to native's decision now, not at the next scan.</summary>
        internal void PublishForTest()
        {
            if (BattleSettings.PartyPursuitRealSpeed) RealSpeedForAi = TestPlayerSpeed >= 0f ? TestPlayerSpeed : _playerSpeed;
            _aiFoot = BattleSettings.PartyPursuitFootSpeed;
            _aiHorse = BattleSettings.PartyPursuitHorseSpeed;
            _aiReference = Pacing.RealTimePacing.ReferenceSpeed;
        }

        /// <summary>A party's fresh chase speed from its native speed, by the published settings (PursuitAi).</summary>
        internal static float ChaseSpeedForAi(float partySpeed, MobileParty p) => ChaseSpeed(partySpeed, RiderShare(p), false, _aiFoot, _aiHorse, _aiReference);

        public override void AfterStart()
        {
            Runs.Clear();
            RealSpeedForAi = -1f;
        }

        public override void OnRemoveBehavior()
        {
            Stop();
            base.OnRemoveBehavior();
        }

        public override void OnMissionTick(float dt)
        {
            if (!On || MarchPaces.On)   // (march_paces: the chase's speeds are the all-out pace, moved by the campaign itself)
            {
                // (The published speed too: PursuitAi reads it whatever the switch, and with no chase running it was left set --
                // run 20261105_155516, the switch off and native still reading the player's real speed.)
                if (Runs.Count > 0 || _capScope != null || RealSpeedForAi >= 0f) Stop();
                return;
            }
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e)
            {
                // (Off rather than a stale speed for the men: this behaviour's own exception would stop its ticks for good.)
                Log.Info($"pursuit: tick failed, chases dropped: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Stop();
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Stop()
        {
            Runs.Clear();
            ActiveNow = 0;
            RealSpeedForAi = -1f;
            _capScope?.Dispose();
            _capScope = null;
        }

        private void Tick(float dt)
        {
            Campaign c = Campaign.Current;
            if (c == null || OpenWorldCampaignContext.Current == null || MobileParty.MainParty == null) return;
            _now += dt;
            SamplePlayerSpeed(dt);
            if ((_scanTimer -= dt) <= 0f)
            {
                _scanTimer = ScanInterval;
                Scan(c);
            }
            if (ActiveNow == 0) return;
            if ((_moveTimer -= dt) > 0f) return;
            float step = MoveInterval - _moveTimer;
            _moveTimer = MoveInterval;
            if (!ClockRuns(c)) return;
            foreach (Run r in Runs.Values)
            {
                if (r.Active) Move(r, step);
            }
        }

        /// <summary>The clock is at walking time and the player's in the open: a menu, a talk, a wait, a save or a fight stops
        /// chases where they are, as it stops the campaign.</summary>
        private static bool ClockRuns(Campaign c)
        {
            MobileParty main = MobileParty.MainParty;
            return c.TimeControlMode != CampaignTimeControlMode.Stop && !Pacing.RealTimePacing.Waiting && !c.SaveHandler.IsSaving &&
                   main.MapEvent == null && PlayerEncounter.Current == null;
        }

        /// <summary>Whether a party could come at the player where they are now (OpenWorldPlayer's own list: the campaign has
        /// the main party somewhere else in the others).</summary>
        private bool PlayerInTheOpen(Campaign c)
        {
            MobileParty main = MobileParty.MainParty;
            Agent me = Mission.MainAgent;
            return ClockRuns(c) && me != null && me.IsActive() && main.IsActive && main.CurrentSettlement == null && main.AttachedTo == null && !main.IsCurrentlyAtSea &&
                   !main.IsInFerryState && !PlayerCaptivity.IsCaptive && !Naval.NavalFlags.Crossing && !Interiors.Interiors.IsInside && !OpenWorldCampaignContext.InPlayerFight;
        }

        /// <summary>By position, as HorseWind: the rider's own velocity says little, and a teleport (over 40 m/s) is not speed.</summary>
        private void SamplePlayerSpeed(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || dt <= 0f)
            {
                _playerAt = Vec2.Invalid;
                return;
            }
            Vec2 at = me.Position.AsVec2;
            if (_playerAt.IsValid)
            {
                float speed = (at - _playerAt).Length / dt;
                if (speed < 40f) _playerSpeed += (speed - _playerSpeed) * Math.Min(1f, dt / 3f);
            }
            _playerAt = at;
        }

        // ------------------------------------------------------------------ who is in a chase, and how fast

        private void Scan(Campaign c)
        {
            foreach (Run r in Runs.Values) r.Seen = false;
            MobileParty main = MobileParty.MainParty;
            float foot = BattleSettings.PartyPursuitFootSpeed, horse = BattleSettings.PartyPursuitHorseSpeed;
            bool inTheOpen = PlayerInTheOpen(c);
            _scanOpen = inTheOpen;
            _aiFoot = foot;
            _aiHorse = horse;
            _aiReference = Pacing.RealTimePacing.ReferenceSpeed;
            RealSpeedForAi = inTheOpen && BattleSettings.PartyPursuitRealSpeed ? (TestPlayerSpeed >= 0f ? TestPlayerSpeed : _playerSpeed) : -1f;
            if (inTheOpen)
            {
                Vec2 here = main.Position.ToVec2();
                float range = c.Models.EncounterModel.GetEncounterJoiningRadius * RangeFactor;
                float reference = Pacing.RealTimePacing.ReferenceSpeed;
                float metres = Pacing.RealTimePacing.MetersPerMapUnit;
                var data = MobileParty.StartFindingLocatablesAroundPosition(here, range);
                for (MobileParty p = MobileParty.FindNextLocatable(ref data); p != null; p = MobileParty.FindNextLocatable(ref data))
                {
                    if (p == main || !p.IsActive || !p.IsMoving || p.AttachedTo != null || p.IsCurrentlyAtSea || p.MemberRoster.TotalHealthyCount <= 0) continue;
                    bool chases = p.ShortTermBehavior == AiBehavior.EngageParty && p.ShortTermTargetParty == main;
                    bool flees = !chases && p.IsFleeing() && (p.ShortTermTargetParty == main ||
                                 (p.ShortTermBehavior == AiBehavior.FleeToGate && FactionManager.IsAtWarAgainstFaction(p.MapFaction, main.MapFaction)));   // (running for a gate it has forgotten from whom)
                    if (!chases && !flees) continue;
                    float distance = (p.Position.ToVec2() - here).Length;
                    if (distance > range) continue;
                    Runs.TryGetValue(p, out Run r);
                    float speed = p.Speed;
                    float pace = ChaseSpeed(speed, RiderShare(p), r != null && r.Blown, foot, horse, reference);
                    float clock = Pacing.RealTimePacing.MetersPerSecond(speed, CampaignTicker.TimeScale);
                    if (pace <= clock) continue;   // (the campaign already moves it faster: pacing off, tests' time scales)
                    if (r == null) Runs[p] = r = new Run { Party = p };
                    if (!r.Active)
                    {
                        r.Active = true;
                        r.Since = _now;
                        r.StartDistance = distance * metres;
                        Started++;
                        Log.Info($"pursuit: {p.Name} ({p.MemberRoster.TotalManCount} men, {RiderShare(p) * 100f:F0} % riders) {(chases ? "rides after the player" : "runs from the player")} {r.StartDistance:F0} m away: " +
                                 $"{pace:F1} m/s (campaign speed {speed:F2}, {clock:F1} m/s on the clock), the player {Mission.MainAgent.Velocity.AsVec2.Length:F1} m/s");
                    }
                    r.Seen = true;
                    r.Flee = flees;
                    r.Speed = pace;
                    r.Extra = (pace - clock) / metres;
                }
            }
            int active = 0;
            _gone.Clear();
            foreach (Run r in Runs.Values)
            {
                if (r.Active && !r.Seen) End(r, main);
                if (r.Active) active++;
                if (Exert(r, ScanInterval) && !r.Active) _gone.Add(r.Party);
            }
            for (int i = 0; i < _gone.Count; i++) Runs.Remove(_gone[i]);
            ActiveNow = active;
            UpdateCap(active > 0);
        }

        private static float RiderShare(MobileParty p)
        {
            int riders = p.Party.NumberOfMenWithHorse, men = p.MemberRoster.TotalManCount;
            for (int i = 0; i < p.AttachedParties.Count; i++)   // (no enumerator: the AI tick calls this too, PursuitAi)
            {
                MobileParty q = p.AttachedParties[i];
                riders += q.Party.NumberOfMenWithHorse;
                men += q.MemberRoster.TotalManCount;
            }
            return men > 0 ? (float)riders / men : 0f;
        }

        private bool _scanOpen;

        /// <summary>Which of Scan's conditions no longer held for a run that ended (pursuit run 20261105_172759: chases ended ~1 s in,
        /// and the log could not say why).</summary>
        private string WhyLost(MobileParty p, MobileParty main, float metres)
        {
            try
            {
                if (!_scanOpen) return "the player is not in the open";
                if (!p.IsActive) return "the party is gone";
                if (p.MemberRoster.TotalHealthyCount <= 0) return "no healthy men";
                if (p.AttachedTo != null) return "it joined an army";
                if (p.IsCurrentlyAtSea) return "it is at sea";
                if (!p.IsMoving) return "the party stopped";
                bool chases = p.ShortTermBehavior == AiBehavior.EngageParty && p.ShortTermTargetParty == main;
                if (!chases && !p.IsFleeing()) return $"the AI let go ({p.ShortTermBehavior}, target {p.ShortTermTargetParty?.Name.ToString() ?? "none"})";
                float range = Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius * RangeFactor;
                float d = (p.Position.ToVec2() - main.Position.ToVec2()).Length;
                if (d > range) return $"out of range ({d * metres:F0} m, the limit {range * metres:F0} m)";
                return "the campaign clock moves it as fast as the chase pace";
            }
            catch (Exception e) { return "why unknown: " + e.Message; }
        }

        private void End(Run r, MobileParty main)
        {
            r.Active = false;
            bool met = main.MapEvent != null || PlayerEncounter.Current != null;
            float metres = Pacing.RealTimePacing.MetersPerMapUnit;
            LastEnd = $"{r.Party.Name}'s {(r.Flee ? "flight" : "chase")} over after {_now - r.Since:F0} s ({(met ? "the player is in an encounter" : WhyLost(r.Party, main, metres))}): " +
                      $"{r.StartDistance:F0} m apart at the start, {(r.Party.IsActive ? ((r.Party.Position.ToVec2() - main.Position.ToVec2()).Length * metres).ToString("F0") : "?")} m now" +
                      $"{(r.Blown ? ", horses blown" : "")}";
            Log.Info("pursuit: " + LastEnd);
        }

        /// <summary>A step of Survival.HorseWind's arithmetic for a party's horses (a chase or its march after one; with switch
        /// fatigue, as the player's). Returns whether they are fully rested.</summary>
        private static bool Exert(Run r, float dt)
        {
            if (!Survival.SurvivalBehavior.Enabled) return true;
            float speed = r.Active ? r.Speed : 0f;
            if (speed > Survival.HorseWind.GallopSpeed) r.Exertion += dt * (0.6f + (speed - Survival.HorseWind.GallopSpeed) / 8f) / Survival.HorseWind.SecondsToBlow;
            else r.Exertion -= dt * (speed < 3f ? 1f / 60f : 1f / 150f);
            r.Exertion = MBMath.ClampFloat(r.Exertion, 0f, 1.2f);
            if (r.Exertion >= 1f) r.Blown = true;
            else if (r.Exertion <= 0.3f) r.Blown = false;
            return r.Exertion <= 0f;
        }

        /// <summary>While a chase runs the navmesh A* is capped (AStarCapPatch, a siege does the same): a man's leg that needs a
        /// long way round must not search the whole 3.5M-face map. Held 10 s past the last chase so a stop and start does
        /// not flip it (and log it).</summary>
        private void UpdateCap(bool chasing)
        {
            if (chasing) _lastActive = _now;
            int cap = BattleSettings.PartyPursuitPathCap;
            if (chasing && _capScope == null && cap > 0) _capScope = AStarCapPatch.Scope(cap);
            else if (_capScope != null && _now - _lastActive > 10f)
            {
                _capScope.Dispose();
                _capScope = null;
            }
        }

        // ------------------------------------------------------------------ the move

        /// <summary>The rest of the chase speed, along the party's own native path.</summary>
        private static void Move(Run r, float dt)
        {
            MobileParty p = r.Party;
            if (!p.IsActive || !p.IsMoving || p.MapEvent != null || !p.NextTargetPosition.IsValid()) return;
            Vec2 at = p.Position.ToVec2();
            Vec2 to = p.NextTargetPosition.ToVec2() - at;
            float left = to.Length;
            if (left < 1e-4f) return;
            CampaignVec2 next = new CampaignVec2(at + to * (Math.Min(r.Extra * dt, left) / left), true);
            // (As native's TryToMoveThePartyWithCurrentTickMoveData: a party stays on its navmesh island.)
            if (!next.Face.IsValid() || !p.CurrentNavigationFace.IsValid() || next.Face.FaceIslandIndex != p.CurrentNavigationFace.FaceIslandIndex) return;
            p.Position = next;
        }
    }
}
