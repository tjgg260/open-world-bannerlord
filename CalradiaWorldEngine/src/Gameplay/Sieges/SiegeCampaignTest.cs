using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Siege;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Test (unattended): a campaign siege of the start town led by the player, fought in place, through the native
    /// menus. "livingnew &lt;town&gt; 1 siegecampaign [att&lt;N&gt;] [def&lt;N&gt;] [secs&lt;N&gt;] [noram] [notower] [hall]":
    /// the player's party gets N soldiers and the garrison M; the player's faction goes to war with the town's; the
    /// siege starts as the town menu's "Besiege the town" does (SiegeEventManager.StartSiegeEvent, PlayerSiege); the
    /// layer loads ahead while the camp stands (CampaignAssault); the camp's preparations are finished and a ram and a
    /// siege tower built; then "Lead an assault" from the siege menu, which reaches CampaignMission.
    /// OpenSiegeMissionWithDeployment -- in place. Every 10 s: the assault's state and the frame times. After the
    /// result the encounter menus are driven as a player would (continue / capture / the town's fate), and with
    /// "hall" a pulled-back garrison's lord's hall is stormed as well. Results: siege_campaign.txt and cwe_log.txt.
    /// <para>Round 3 (not yet run): "defend" -- the other way round: an enemy lord's party (att&lt;N&gt; men) besieges the
    /// town and storms it while the player is inside and joins the defence (garrison +def&lt;N&gt;); see <see cref="Defend"/>.
    /// Both modes now check for a decisive end (an outcome, not "still undecided").</para>
    /// <para>"proof" (the proof sweep, VANILLA_PARITY_AUDIT): the whole of a siege in one run, with one verdict line. The first assault
    /// is held to fallback&lt;N&gt; seconds (default 90) so it falls back; the second assault then runs to its end: the walls, the hall, the town's
    /// fate. "PROOF siege &lt;town&gt;: ..." is written, autotest_result.txt ends with AUTOTEST DONE, and the game quits.</para>
    /// </summary>
    public class SiegeCampaignTest : MissionBehavior
    {
        private readonly string _id = AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1";
        private readonly int _att = Arg("att", 300), _def = Arg("def", 200), _secs = Arg("secs", 600);
        private readonly List<string> _out = new List<string>();
        private readonly Stopwatch _wall = Stopwatch.StartNew();
        private readonly List<double> _frames = new List<double>();
        private double _lastTick = -1;
        private IEnumerator<float> _script;
        private float _t, _waitUntil;
        private int _failures;
        private int _lastDiag = -1;

        /// <summary>The test running now (for <see cref="AppTick"/>).</summary>
        public static SiegeCampaignTest Current { get; private set; }
        private static float _screenFor;

        /// <summary>GameplayHost.OnApplicationTick: a loot or party screen pushed over the world pauses the mission, so this
        /// test (a mission behaviour) cannot close it -- town_EN1 run 045835 sat at the hall's loot screen until the runner
        /// killed the game. Closed from here after 2 s, as a player would.</summary>
        public static void AppTick(float dt)
        {
            if (Current?._script == null) return;
            GameState top = Game.Current?.GameStateManager?.ActiveState;
            if (!(top is InventoryState) && !(top is PartyState))
            {
                _screenFor = 0f;
                return;
            }
            if ((_screenFor += dt) < 2f) return;
            _screenFor = 0f;
            try
            {
                if (top is InventoryState) { Current.Record("  loot screen over the world (closed from the application tick)"); InventoryScreenHelper.CloseScreen(false); }
                else { Current.Record("  party screen over the world (closed from the application tick)"); PartyScreenHelper.CloseScreen(false, false); }
            }
            catch (Exception e)
            {
                Current.Record($"  closing the screen over the world failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public SiegeCampaignTest()
        {
            Current = this;
            SiegeSpike.Running = true;
            _script = Run().GetEnumerator();
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static int Arg(string name, int dflt) =>
            AutoTest.Arguments.Where(a => a.StartsWith(name) && int.TryParse(a.Substring(name.Length), out _)).Select(a => int.Parse(a.Substring(name.Length))).DefaultIfEmpty(dflt).First();

        private static bool Flag(string name) => AutoTest.Arguments.Contains(name);

        public override void OnMissionTick(float dt)
        {
            double now = _wall.Elapsed.TotalMilliseconds;
            if (_lastTick >= 0) _frames.Add(now - _lastTick);
            _lastTick = now;
            _t += dt;
            if (_script == null || _t < _waitUntil) return;
            bool more;
            try
            {
                more = _script.MoveNext();
            }
            catch (Exception e)
            {
                Fail($"exception {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                more = false;
            }
            if (!more)
            {
                _script = null;
                Record($"siege campaign test finished: {(_failures == 0 ? "PASS" : $"FAIL ({_failures})")}");
                SiegeSpike.Running = false;
                if (Flag("proof")) ProofDone();
                return;
            }
            _waitUntil = _t + _script.Current;
        }

        /// <summary>Frame times since the last call: count, average, worst, and frames over 100 ms (hitches).</summary>
        private string Frames()
        {
            if (_frames.Count == 0) return "no frames";
            string s = $"{_frames.Count} frames avg {_frames.Average():F1} ms, worst {_frames.Max():F0} ms, {_frames.Count(f => f > 100)} over 100 ms";
            _frames.Clear();
            return s;
        }

        private IEnumerable<float> Run()
        {
            NativeSettlementLoader loader = null;
            // The world settles: streaming, the player, the campaign context.
            for (float waited = 0f; ; waited += 1f)
            {
                loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
                if (loader != null && Mission.MainAgent != null && OpenWorldCampaignContext.Current != null && loader.StreamComplete(_id) && loader.NavLoaded(_id)) break;
                if (waited > 600f)
                {
                    Fail($"{_id} never streamed in");
                    yield break;
                }
                yield return 1f;
            }
            yield return 8f;
            CampaignSettlement s = CampaignSettlement.Find(_id);
            if (s == null || !s.IsFortification)
            {
                Fail($"{_id} is no town or castle");
                yield break;
            }
            CampaignAssault assault = CampaignAssault.Instance;
            if (assault == null)
            {
                Fail("no CampaignAssault behaviour in the world");
                yield break;
            }
            Record($"siege campaign test: {s.Name} ({_id}), attackers {_att}, garrison +{_def}, {_secs} s{(Flag("defend") ? ", the player DEFENDING" : "")}; {Frames()}");
            if (Flag("defend"))
            {
                foreach (float w in Defend(s, assault)) yield return w;
                yield break;
            }
            // The armies.
            AddTroops(MobileParty.MainParty.MemberRoster, "vlandia", _att);
            MobileParty garrison = s.Town?.GarrisonParty;
            if (garrison == null)
            {
                Fail($"{s.Name} has no garrison party");
                yield break;
            }
            AddTroops(garrison.MemberRoster, s.Culture?.StringId ?? "empire", _def);
            // garrison<N> / militia<N>: the defenders cut down to N (a decisive assault within a test's time).
            int keep = Arg("garrison", -1);
            if (keep >= 0)
            {
                foreach (var e in garrison.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
                {
                    int over = garrison.MemberRoster.TotalManCount - keep;
                    if (over <= 0) break;
                    garrison.MemberRoster.AddToCounts(e.Character, -Math.Min(over, e.Number));
                }
            }
            int militia = Arg("militia", -1);
            if (militia >= 0) s.Militia = militia;
            Record($"  player's party {MobileParty.MainParty.MemberRoster.TotalHealthyCount} healthy; garrison {garrison.MemberRoster.TotalHealthyCount}; " +
                   $"militia {s.Town.Militia:F0}; walls level {s.Town.GetWallLevel()}, hit points {string.Join("/", s.SettlementWallSectionHitPointsRatioList.Select(h => h.ToString("P0")))}");
            if (!MobileParty.MainParty.MapFaction.IsAtWarWith(s.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, s.MapFaction);
                Record($"  war declared on {s.MapFaction.Name}");
            }
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            yield return 1f;
            // The siege, as the town menu's "Besiege the town" starts it.
            if (PlayerEncounter.Current != null) PlayerEncounter.Finish();
            Campaign.Current.SiegeEventManager.StartSiegeEvent(s, MobileParty.MainParty);
            PlayerSiege.StartPlayerSiege(BattleSideEnum.Attacker);
            PlayerSiege.StartSiegePreparation();
            // No sally before the assault (vc12 run 5, vc13 run 4: a lord's party in the town took its side over 2x). Weighed
            // once the siege stands (native's sally parties need it), before native's first 4-hourly check; again through the
            // works clock and before the assault (TopUpAgainstSally), as lords come and go.
            TopUpAgainstSally(s, quiet: false);
            yield return 2f;
            Check(s.IsUnderSiege && PlayerSiege.BesiegedSettlement == s, $"{s.Name} under siege by the player ({s.SiegeEvent?.BesiegerCamp?.LeaderParty?.Name})");
            Check(Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "menu_siege_strategies", $"the siege menu over the world ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            // The layer loads ahead while the camp stands.
            Record($"  {Frames()} (before the layer)");
            var clock = Stopwatch.StartNew();
            SiegeLayer layer = null;
            for (int i = 0; i < 360; i++)
            {
                layer = assault.LayerOf(_id);
                if (layer != null && layer.Loaded) break;
                if (i % 10 == 9) Record($"  preloading: {assault.Status}; {Frames()}");
                yield return 0.5f;
            }
            Check(layer != null && layer.Loaded, $"siege layer loaded ahead in {clock.Elapsed.TotalSeconds:F0} s: {layer?.Report ?? "none"}");
            Record($"  {Frames()} (while the layer loaded; longest step {layer?.WorstStepMs:F0} ms)");
            yield return 3f;
            Record($"  {Frames()} (layer loaded, engines shelved)");
            // R-136: the works seen being built, before anything is forced (works [hours<N>] [look<N>]).
            if (Flag("works"))
            {
                foreach (float w in Works(s)) yield return w;
                if (MobileParty.MainParty.MapEvent != null || s.Party.MapEvent != null)
                {
                    Fail($"the siege was a battle after the works clock ({(s.Party.MapEvent ?? MobileParty.MainParty.MapEvent).EventType}): no assault to lead (the test words' armies, not R-136)");
                    yield break;
                }
            }
            TopUpAgainstSally(s, quiet: true);
            // The camp's preparations done, the engines built (the siege camp's own containers).
            BesiegerCamp camp = s.SiegeEvent.BesiegerCamp;
            camp.SiegeEngines.SiegePreparations.SetProgress(1f);
            if (!Flag("notower")) Build(s.SiegeEvent, camp, DefaultSiegeEngineTypes.SiegeTower, 0);
            if (!Flag("noram")) Build(s.SiegeEvent, camp, DefaultSiegeEngineTypes.Ram, 1);
            Record($"  camp ready {camp.IsPreparationComplete}: engines {string.Join(", ", s.SiegeEvent.GetPreparedAndActiveSiegeEngines(camp).Select(w => w.Type.StringId))}");
            yield return 1f;
            // Breach points and walls (breachprobe, breachplan, breachtower, ladderat<x>,<y>, walls0; Breach/BreachTest).
            foreach (float w in Breach.BreachTest.Camp(Mission, s, layer, Record, Check)) yield return w;
            // (proof: this first assault is held short, so it falls back and a second must follow.)
            if (Flag("proof")) BattleSettings.Override("siege_time_limit", Arg("fallback", 90).ToString());
            // "Lead an assault".
            if (!Invoke("menu_siege_strategies_lead_assault"))
            {
                Fail("no 'Lead an assault' in the siege menu");
                yield break;
            }
            for (int i = 0; i < 20 && !CampaignAssault.Running; i++) yield return 0.5f;
            Check(CampaignAssault.Running, $"the assault runs in place ({assault.Status}); state {Game.Current.GameStateManager.ActiveState.GetType().Name}");
            if (!CampaignAssault.Running)
            {
                Record($"  menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {PlayerEncounter.Current?.EncounterState.ToString() ?? "none"}");
                yield break;
            }
            Check(Game.Current.GameStateManager.ActiveState is MissionState && Mission.Current == Mission, "no separate siege mission was opened");
            foreach (float w in Tests.SiegeOrdersCheck.Run(Mission, Record, Check)) yield return w;   // F1 commands the player's side
            foreach (float w in WatchAssault(assault)) yield return w;
            Record($"  after the assault: {Frames()}; siege state {s.CurrentSiegeState}, encounter {PlayerEncounter.Current?.EncounterState.ToString() ?? "closed"}, " +
                   $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            foreach (float w in DriveMenus(12)) yield return w;
            foreach (float w in HallAndFate(s)) yield return w;
            // A second assault after a fall-back (noagain: none): the layer unloads and loads anew, and the new assault must
            // run (round 3, town_V1: the first assault's formation behaviours joined the unloaded ladders -- the game down
            // 1.6 s into the second assault).
            if (!Flag("noagain") && s.IsUnderSiege && PlayerSiege.BesiegedSettlement == s && s.CurrentSiegeState == CampaignSettlement.SiegeState.OnTheWalls)
            {
                if (Flag("proof")) BattleSettings.Override("siege_time_limit", _secs.ToString());
                _secondRan = true;
                foreach (float w in SecondAssault(assault)) yield return w;
                if (Flag("proof"))
                {
                    // On to its end: the walls, the hall, the fate.
                    for (int i = 0; i < 1200 && CampaignAssault.Running; i++) yield return 0.5f;
                    Record($"  the second assault's end: {assault.Last.Outcome} -- {assault.Last.Because}");
                    foreach (float w in DriveMenus(12)) yield return w;
                    foreach (float w in HallAndFate(s)) yield return w;
                }
            }
            Record($"  end: {s.Name} owner {s.OwnerClan?.Name} (player's clan {Clan.PlayerClan.Name}), under siege {s.IsUnderSiege}, siege state {s.CurrentSiegeState}; " +
                   $"player's party {MobileParty.MainParty.MemberRoster.TotalHealthyCount} healthy + {MobileParty.MainParty.MemberRoster.TotalWounded} wounded, " +
                   $"prisoners {MobileParty.MainParty.PrisonRoster.TotalManCount}; hero hp {Hero.MainHero.HitPoints}, captive {PlayerCaptivity.IsCaptive}");
            if (_hallFought)
                Check(s.OwnerClan == Clan.PlayerClan && !s.IsUnderSiege, $"the town taken after the hall: owner {s.OwnerClan?.Name}, under siege {s.IsUnderSiege}, " +
                      $"menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, encounter {PlayerEncounter.Current?.EncounterState.ToString() ?? "closed"}");
            if (Flag("proof"))
            {
                bool fate = _menusSeen.Any(m => m.StartsWith("menu_settlement_taken"));
                Check(_secondRan && _hallFought && fate && s.OwnerClan == Clan.PlayerClan,
                      $"PROOF siege {_id}: second assault {_secondRan}, hall {_hallFought}, the town's fate menu {fate}, town taken {s.OwnerClan == Clan.PlayerClan}; menus {string.Join(" > ", _menusSeen.Distinct())}");
            }
            yield return 5f;
            Record($"  layer {(assault.LayerOf(_id) == null ? "unloaded" : "still loaded")}; {assault.Status}; {Frames()}");
        }

        /// <summary>With "hall": a pulled-back garrison's lord's hall stormed, and on to the town's fate.</summary>
        private IEnumerable<float> HallAndFate(CampaignSettlement s)
        {
            if (!Flag("hall") || _hallFought || s.CurrentSiegeState != CampaignSettlement.SiegeState.InTheLordsHall) yield break;
            Record("--- the lord's hall");
            if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "encounter") Record($"  menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            foreach (float w in OnFoot()) yield return w;
            if (!Invoke("attack")) Fail("no attack in the encounter menu for the lord's hall");
            for (int i = 0; i < 20 && !LordsHallFight.Running; i++) yield return 0.5f;
            Check(LordsHallFight.Running, $"the lord's hall fight runs in place ({LordsHallFight.Instance?.Status})");
            // The test's hero out of harm's way: the hall decided by the men (run 124107: the hero struck down at 1 hp,
            // the hall left with no result and the capture never reached).
            if (LordsHallFight.Running && Mission.MainAgent != null && !Flag("hallmortal"))
            {
                Mission.MainAgent.SetMortalityState(Agent.MortalityState.Invulnerable);
                Record("  the test's hero invulnerable in the hall (hallmortal: as in play)");
            }
            for (int i = 0; i < 1800 && LordsHallFight.Running; i++)   // 900 s: hall fights run long (19 against 27: 14 v 11 after 305 s)
            {
                if (i % 20 == 19) Record($"  {LordsHallFight.Instance?.Status}; {Frames()}");
                yield return 0.5f;
            }
            if (Mission.MainAgent != null && Mission.MainAgent.CurrentMortalityState == Agent.MortalityState.Invulnerable) Mission.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            // On to the town's fate: the encounter menu with the siege state still InTheLordsHall is where the
            // menus were left before the hall -- not a stop now (run 064413 ended the test right after the prisoners).
            _hallFought = true;
            foreach (float w in DriveMenus(16)) yield return w;
        }

        /// <summary>"proof": the runner's end of the test, and the game closed.</summary>
        private void ProofDone()
        {
            var lines = new List<string>(_out) { _failures == 0 ? "ALL PASS" : "SOME FAILED", "AUTOTEST DONE" };
            try { File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), lines); } catch (IOException) { }
            Patches.GameplayPatches.AllowEndOpenWorld = true;
            TaleWorlds.Engine.Utilities.QuitGame();
        }

        /// <summary>The second assault: led from the siege menu (unless the menus already led it), watched for again&lt;N&gt;
        /// seconds (default 120): the layer loaded anew, its climbs, and no removed machine in any team's detachments.</summary>
        private IEnumerable<float> SecondAssault(CampaignAssault assault)
        {
            Record("--- a second assault (after the fall-back)");
            Record($"  the first assault's end: {SiegeAssault.LastBehaviorRestore}");
            if (!CampaignAssault.Running && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "menu_siege_strategies")
            {
                foreach (float w in DriveMenus(4)) yield return w;
            }
            if (!CampaignAssault.Running && !Invoke("menu_siege_strategies_lead_assault"))
            {
                Fail($"no 'Lead an assault' for the second assault (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                yield break;
            }
            for (int i = 0; i < 20 && !CampaignAssault.Running; i++) yield return 0.5f;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 360 && CampaignAssault.Running && assault.Assault == null; i++)   // the layer loads anew first (22 s at town_V1)
            {
                if (i % 20 == 19) Record($"  reloading: {assault.Status}; {Frames()}");
                yield return 0.5f;
            }
            Check(CampaignAssault.Running && assault.Assault != null, $"the second assault runs in place after {clock.Elapsed.TotalSeconds:F0} s ({assault.Status}): {assault.LayerOf(_id)?.Report ?? "no layer"}");
            if (assault.Assault == null) yield break;
            int secs = Arg("again", Flag("proof") ? _secs : 120);
            clock.Restart();
            while (CampaignAssault.Running && clock.Elapsed.TotalSeconds < secs)
            {
                for (int i = 0; i < 20 && CampaignAssault.Running; i++) yield return 0.5f;
                Record($"  t={clock.Elapsed.TotalSeconds:F0}s {assault.Status}; {Frames()}; agents {Mission.Agents.Count}; " +
                       $"removed machines in detachments {SiegeAssault.StaleDetachments(Mission, false).Count}, their slots costed {SiegePatches.StaleSlotCosts}");
            }
            List<string> stale = SiegeAssault.StaleDetachments(Mission, false);
            Check(stale.Count == 0 && SiegePatches.StaleSlotCosts == 0,
                  $"the second assault ran {clock.Elapsed.TotalSeconds:F0} s with no removed machine in a detachment ({stale.Count}: {string.Join(", ", stale)}; slots costed {SiegePatches.StaleSlotCosts})");
            if (assault.Assault != null)
                foreach (string line in SiegeDiagnostics.Report(Mission, assault.Assault.Layer, assault.Assault, assault.Attackers)) Record("    " + line);
        }

        /// <summary>The test hero on foot for the lord's hall (native doors refuse riders; the dismount flag does not take
        /// on the player's agent, a player dismounts by hand). The native toggle first; failing that the horse is killed
        /// by native's kill cheat on the player's own horse (Mission.KillAgentCheat), which unseats the rider the way a horse's death does.
        /// Fading the horse out from under the rider crashed the game twice, action channels reset or not (round 3,
        /// runs 6 and 4.3: +0x6E217E reading the rider's mount).</summary>
        private IEnumerable<float> OnFoot()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.HasMount) yield break;
            me.Mount(me.MountAgent);
            yield return 2f;
            me = Mission.MainAgent;
            if (me == null || !me.HasMount)
            {
                Record("  the player dismounted");
                yield break;
            }
            Agent horse = me.MountAgent;
            bool killed = horse != null;
            if (killed) Mission.KillAgentCheat(horse);   // KillCheats kills one's own horse only with killYourself and killHorse both set
            for (int i = 0; i < 10 && Mission.MainAgent != null && Mission.MainAgent.HasMount; i++) yield return 0.5f;
            Record($"  the player's horse killed ({killed}); mounted {Mission.MainAgent?.HasMount}");
            yield return 2f;   // the fall from the saddle plays out
        }

        /// <summary>The assault while it runs: its events, a status line every 10 s, the engines in detail every 30 s;
        /// then whether it ended decisively (round 3: an outcome, not "still undecided" at the time limit).</summary>
        private IEnumerable<float> WatchAssault(CampaignAssault assault)
        {
            int seenEvents = 0;
            var started = Stopwatch.StartNew();
            SiegeAssault.Result outcome = SiegeAssault.Result.Undecided;
            string because = "";
            while (CampaignAssault.Running && started.Elapsed.TotalSeconds < _secs)
            {
                for (int i = 0; i < 20 && CampaignAssault.Running; i++)
                {
                    SiegeAssault a = assault.Assault;
                    while (a != null && a.Events.Count > seenEvents) Record("  EVENT " + a.Events[seenEvents++]);
                    Breach.BreachTest.Tick(Mission, a, (float)started.Elapsed.TotalSeconds, Record, Check);
                    if (a != null && a.Outcome != SiegeAssault.Result.Undecided)
                    {
                        outcome = a.Outcome;
                        because = a.DecidedBecause;
                    }
                    yield return 0.5f;
                }
                Record($"  t={started.Elapsed.TotalSeconds:F0}s {assault.Status}; {Frames()}; agents {Mission.Agents.Count}");
                // Every 30 s: the engines in detail (where climbing breaks: SiegeDiagnostics).
                if (assault.Assault != null && (int)started.Elapsed.TotalSeconds / 30 != _lastDiag)
                {
                    _lastDiag = (int)started.Elapsed.TotalSeconds / 30;
                    foreach (string line in SiegeDiagnostics.Report(Mission, assault.Assault.Layer, assault.Assault, assault.Attackers)) Record("    " + line);
                }
            }
            if (CampaignAssault.Running) Record($"  still undecided after {_secs} s");
            Breach.BreachTest.After(Record, Check);
            // Decided and finished within one poll (an assault that falls back settles at once): the assault's own record.
            if (outcome == SiegeAssault.Result.Undecided && !CampaignAssault.Running) (outcome, because) = assault.Last;
            Check(outcome != SiegeAssault.Result.Undecided, $"a decisive end: {outcome}{(because.Length > 0 ? " -- " + because : "")} after {started.Elapsed.TotalSeconds:F0} s");
        }

        /// <summary>"defend": the player inside the town while an enemy lord storms it. VERIFY every native call here on
        /// the laptop (written blind): the war, the lord's party brought to the gate, the siege, the AI's assault
        /// (StartBattleAction.ApplyStartAssaultAgainstWalls, by reflection), the player's encounter with the settlement and
        /// the menus that make them join the defence -- logged option by option, so a wrong turn shows what was offered.
        /// The defence reaches CampaignMission.OpenSiegeMissionWithDeployment(isPlayerAttacker: false) and so the in-place
        /// assault, with the player on the defenders' team.</summary>
        private IEnumerable<float> Defend(CampaignSettlement s, CampaignAssault assault)
        {
            IFaction town = s.MapFaction;
            Kingdom enemy = Kingdom.All.Where(k => k != town && !k.IsEliminated && k != MobileParty.MainParty.MapFaction)
                .OrderByDescending(k => k.IsAtWarWith(town) ? 1 : 0).FirstOrDefault();
            if (enemy == null)
            {
                Fail("no other kingdom to besiege the town");
                yield break;
            }
            if (!enemy.IsAtWarWith(town)) DeclareWarAction.ApplyByDefault(enemy, town);
            if (MobileParty.MainParty.MapFaction.IsAtWarWith(town)) Record($"  peace with {town.Name}: {CallStatic(typeof(MakePeaceAction), "Apply", MobileParty.MainParty.MapFaction, town)}");
            if (!MobileParty.MainParty.MapFaction.IsAtWarWith(enemy)) DeclareWarAction.ApplyByDefault(MobileParty.MainParty.MapFaction, enemy);
            MobileParty lord = MobileParty.All.Where(p => p.IsLordParty && p.MapFaction == enemy && p.MapEvent == null && p.SiegeEvent == null && p.Army == null && p.LeaderHero != null)
                .OrderByDescending(p => p.MemberRoster.TotalManCount).FirstOrDefault();
            if (lord == null)
            {
                Fail($"no free lord's party of {enemy.Name}");
                yield break;
            }
            AddTroops(lord.MemberRoster, enemy.Culture?.StringId ?? "vlandia", _att);
            AddTroops(s.Town.GarrisonParty.MemberRoster, s.Culture?.StringId ?? "empire", _def);
            // To the gate (the position property and its type changed between versions: by reflection).
            object gate = typeof(CampaignSettlement).GetProperty("GatePosition")?.GetValue(s);
            var posProp = typeof(MobileParty).GetProperty("Position");
            bool moved = false;
            try
            {
                if (gate != null && posProp != null && posProp.CanWrite && posProp.PropertyType == gate.GetType())
                {
                    posProp.SetValue(lord, gate);
                    moved = true;
                }
            }
            catch (Exception e) { Record($"  moving the lord failed: {e.Message}"); }
            Record($"  {lord.Name} ({enemy.Name}, {lord.MemberRoster.TotalHealthyCount} men) {(moved ? "brought to the gate" : "NOT MOVED (no settable Position of the gate's type)")}; " +
                   $"garrison {s.Town.GarrisonParty.MemberRoster.TotalHealthyCount}; player's party {MobileParty.MainParty.MemberRoster.TotalHealthyCount}");
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Now);
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            yield return 1f;
            if (PlayerEncounter.Current != null) PlayerEncounter.Finish();
            Campaign.Current.SiegeEventManager.StartSiegeEvent(s, lord);
            yield return 2f;
            Check(s.IsUnderSiege, $"{s.Name} under siege by {s.SiegeEvent?.BesiegerCamp?.LeaderParty?.Name}");
            // The layer: the player is not the besieger, so nothing preloads it (CampaignAssault.ScanSieges preloads only
            // PlayerSiege's); it loads at the assault, 30 ms a frame.
            BesiegerCamp camp = s.SiegeEvent.BesiegerCamp;
            camp.SiegeEngines.SiegePreparations.SetProgress(1f);
            if (!Flag("notower")) Build(s.SiegeEvent, camp, DefaultSiegeEngineTypes.SiegeTower, 0);
            if (!Flag("noram")) Build(s.SiegeEvent, camp, DefaultSiegeEngineTypes.Ram, 1);
            // The AI's assault.
            var start = AccessTools.Method(typeof(StartBattleAction), "ApplyStartAssaultAgainstWalls");
            if (start == null)
            {
                Fail("no StartBattleAction.ApplyStartAssaultAgainstWalls");
                yield break;
            }
            try { start.Invoke(null, new object[] { lord, s }); }
            catch (Exception e) { Fail($"the AI's assault failed to start: {(e.InnerException ?? e).Message}"); yield break; }
            yield return 1f;
            Check(s.Party.MapEvent != null && s.Party.MapEvent.IsSiegeAssault, $"an assault MapEvent on {s.Name} ({s.Party.MapEvent?.EventType})");
            // The player joins the defence through the settlement's encounter and its menus.
            Record($"  the player's encounter with {s.Name}: {CallStatic(typeof(EncounterManager), "StartSettlementEncounter", MobileParty.MainParty, s)}");
            for (int step = 0; step < 10 && !CampaignAssault.Running; step++)
            {
                yield return 1.5f;
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) { Record("  no menu"); continue; }
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                var ids = Enumerable.Range(0, n).Select(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString).ToList();
                Record($"  menu {menu.GameMenu.StringId}: {string.Join(", ", ids)}");
                string pick = ids.FirstOrDefault(i => i.Contains("defend")) ?? ids.FirstOrDefault(i => i.Contains("join") && !i.Contains("attack")) ?? ids.FirstOrDefault(i => i == "attack");
                if (pick == null || !Invoke(pick)) break;
            }
            for (int i = 0; i < 120 && !CampaignAssault.Running; i++) yield return 0.5f;   // the layer loads at the assault
            Check(CampaignAssault.Running, $"the assault on the player's town runs in place ({assault.Status})");
            if (!CampaignAssault.Running) yield break;
            Check(Mission.MainAgent != null && Mission.MainAgent.Team == Mission.DefenderTeam, "the player fights on the defenders' team");
            foreach (float w in WatchAssault(assault)) yield return w;
            foreach (float w in DriveMenus(12)) yield return w;
            Record($"  end: {s.Name} owner {s.OwnerClan?.Name} ({s.MapFaction?.Name}), under siege {s.IsUnderSiege}; {lord.Name} {(lord.IsActive ? lord.MemberRoster.TotalHealthyCount + " healthy" : "gone")}; " +
                   $"player's party {MobileParty.MainParty.MemberRoster.TotalHealthyCount} healthy; hero hp {Hero.MainHero.HitPoints}, captive {PlayerCaptivity.IsCaptive}");
        }

        /// <summary>A static native method by name, with these leading arguments and defaults for the rest (written blind:
        /// a wrong name or signature is logged, not a build break).</summary>
        private static string CallStatic(Type type, string name, params object[] args)
        {
            try
            {
                System.Reflection.MethodInfo m = type.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)
                    .Where(x => x.Name == name && x.GetParameters().Length >= args.Length && x.GetParameters().Skip(args.Length).All(pp => pp.HasDefaultValue))
                    .OrderBy(x => x.GetParameters().Length).FirstOrDefault();
                if (m == null) return "MISSING";
                object[] all = args.Concat(m.GetParameters().Skip(args.Length).Select(pp => pp.DefaultValue)).ToArray();
                m.Invoke(null, all);
                return "done";
            }
            catch (Exception e) { return "threw " + (e.InnerException ?? e).Message; }
        }

        private static void AddTroops(TaleWorlds.CampaignSystem.Roster.TroopRoster roster, string culture, int count)
        {
            CharacterObject[] pool = CharacterObject.All.Where(x => !x.IsHero && x.Culture?.StringId == culture && x.Tier >= 2 && x.Tier <= 4 && x.Occupation == Occupation.Soldier).ToArray();
            if (pool.Length == 0) pool = CharacterObject.All.Where(x => !x.IsHero && x.Tier >= 2 && x.Tier <= 4 && x.Occupation == Occupation.Soldier).ToArray();
            CharacterObject[] inf = pool.Where(x => !x.IsRanged && !x.IsMounted).ToArray(), rng = pool.Where(x => x.IsRanged && !x.IsMounted).ToArray();
            for (int i = 0; i < count; i++)
            {
                CharacterObject c = i % 3 == 2 && rng.Length > 0 ? rng[i % rng.Length] : inf.Length > 0 ? inf[i % inf.Length] : pool[i % pool.Length];
                roster.AddToCounts(c, 1);
            }
        }

        /// <summary>A finished engine deployed in the camp (what its construction ends in: SiegeEvent.ConstructionTick).</summary>
        /// <summary>R-136 "works" (BRIEF_SIEGE_WORKS test words): the siege works seen being built, unforced. The engines are ordered
        /// as the siege menu's engine screen orders them (a tower and a ram at the walls, an onager and a trebuchet in the camp, at
        /// construction progress 0); then the clock runs fast, as a player waiting in the siege menu runs it, until an engine has moved a
        /// stage or hours&lt;N&gt; game hours pass (default 72: native raises the preparations first, the engines after); the
        /// camp's own construction and preparations move them on. Every 5 s: the preparations, each
        /// engine's progress, and SiegeCampVisible's report (stages shown, men by task, work sounds, props). Then the player stands
        /// 35 m from the yard for look&lt;N&gt; seconds (default 30): the frames there (p95, p99, worst) and a shot,
        /// siegeworks_yard.png, beside siege_campaign.txt. Verdict lines start "WORKS".</summary>
        private IEnumerable<float> Works(CampaignSettlement s)
        {
            BesiegerCamp camp = s.SiegeEvent.BesiegerCamp;
            SiegeCampVisible cv = Mission.GetMissionBehavior<SiegeCampVisible>();
            Record($"works: siege_works_engines={BattleSettings.SiegeWorksEngines} finished={BattleSettings.SiegeWorksFinishedEngines} barricades={BattleSettings.SiegeWorksBarricades} " +
                   $"sound={BattleSettings.SiegeWorksSound} ground_guard={BattleSettings.SiegeCampGroundGuard} max_workers={BattleSettings.SiegeWorksMaxWorkers}; " +
                   $"{camp.GetInvolvedPartiesForEventType().Sum(p => p.MemberRoster?.TotalHealthyCount ?? 0)} besiegers");
            Order(s.SiegeEvent, camp, DefaultSiegeEngineTypes.SiegeTower, 0);
            Order(s.SiegeEvent, camp, DefaultSiegeEngineTypes.Ram, 1);
            Order(s.SiegeEvent, camp, DefaultSiegeEngineTypes.Onager, 0);
            Order(s.SiegeEvent, camp, DefaultSiegeEngineTypes.Trebuchet, 1);
            Record($"  ordered: {string.Join(", ", camp.SiegeEngines.DeployedSiegeEngines.Where(e => e != null).Select(e => $"{e.SiegeEngine.StringId} {e.Progress:P0}"))}");
            Campaign c = Campaign.Current;
            float speedWas = c.SpeedUpMultiplier;
            CampaignTimeControlMode modeWas = c.TimeControlMode;
            bool? pacingWas = Pacing.RealTimePacing.Override;
            double start = CampaignTime.Now.ToHours;
            // hours<N> is the cap (default 72). Native builds the camp's preparations first and only then the engines, one at a
            // time (SiegeEvent.ConstructionTick): at 600 men the preparations alone took ~40 game hours (vc12 run 20261130_072411:
            // 13 % at h+0, 26 % at h+6), so a 12 h clock could never see an engine move. The clock runs until an engine has
            // moved a stage, or the cap.
            int hours = Arg("hours", 72), steps = 0;
            var stagesSeen = new HashSet<string>();
            var firstStage = new Dictionary<SiegeEvent.SiegeEngineConstructionProgress, int>();
            bool moved = false;
            var wall = Stopwatch.StartNew();
            Record($"  {SallyOdds(s)}");
            Pacing.RealTimePacing.Override = false;
            try
            {
                while (CampaignTime.Now.ToHours - start < hours && wall.Elapsed.TotalMinutes < 8 && !moved)
                {
                    // Native's garrison sallies out when the town's side is over twice the besiegers' strength
                    // (SallyOutsCampaignBehavior, every 4 game hours): in vc12 a lord's party reinforced Sargot and it did,
                    // and the siege menu became the battle's. That is the siege's state, not the works: say so and stop.
                    if (MobileParty.MainParty.MapEvent != null || s.Party.MapEvent != null)
                    {
                        Record($"WORKS void: a battle at the siege during the clock ({(s.Party.MapEvent ?? MobileParty.MainParty.MapEvent).EventType}) at h+{CampaignTime.Now.ToHours - start:F1}; {SallyOdds(s)}");
                        break;
                    }
                    TopUpAgainstSally(s, quiet: true);
                    c.SpeedUpMultiplier = 4f;
                    c.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
                    MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
                    foreach (var e in camp.SiegeEngines.DeployedSiegeEngines)
                    {
                        if (e == null) continue;
                        int st = Logic.SiegeWorksPlan.StageOf(e.IsConstructed, e.Progress);
                        stagesSeen.Add($"{e.SiegeEngine.StringId}:{st}");
                        if (!firstStage.TryGetValue(e, out int was)) firstStage[e] = st;
                        else if (st != was) moved = true;
                    }
                    if (steps++ % 2 == 0 || moved)
                    {
                        string report = cv?.Report(_id) ?? "no camp";
                        Record($"  works h+{CampaignTime.Now.ToHours - start:F1} ({(CampaignTime.Now.IsDayTime ? "day" : "night")}): preparations {camp.SiegeEngines.SiegePreparations?.Progress:P0}; " +
                               $"{string.Join(", ", camp.SiegeEngines.DeployedSiegeEngines.Where(e => e != null).Select(e => $"{e.SiegeEngine.StringId} {e.Progress:P0}{(e.IsConstructed ? " built" : "")}"))}; {report}; {Frames()}");
                    }
                    yield return 2.5f;
                }
            }
            finally
            {
                c.SpeedUpMultiplier = speedWas;
                c.TimeControlMode = modeWas;
                Pacing.RealTimePacing.Override = pacingWas;
            }
            Record($"WORKS clock: {CampaignTime.Now.ToHours - start:F1} game hours in {wall.Elapsed.TotalSeconds:F0} s; preparations {camp.SiegeEngines.SiegePreparations?.Progress:P0}; engine stages seen {string.Join(" ", stagesSeen.OrderBy(x => x))}");
            Check(moved, "WORKS an engine moved through a stage by the camp's own construction");
            if (MobileParty.MainParty.MapEvent != null || s.Party.MapEvent != null) yield break;   // the battle's menu, not the siege's
            // The look: the player 35 m from the yard, facing it.
            Agent me = Mission.MainAgent;
            if (cv != null && me != null && cv.YardView(_id, out Vec2 stand, out Vec2 yard))
            {
                Vec3 at = new Vec3(stand.x, stand.y, Mission.Scene.GetTerrainHeight(stand, true));
                me.TeleportToPosition(at);
                Vec2 to = (yard - stand).Normalized();
                me.LookDirection = new Vec3(to.x, to.y, -0.08f);
                yield return 5f;
                _frames.Clear();
                yield return Arg("look", 30);
                var f = _frames.OrderBy(x => x).ToList();
                double P(double q) => f.Count == 0 ? 0 : f[Math.Min(f.Count - 1, (int)(q * f.Count))];
                Record($"WORKS look at the yard: {f.Count} frames, avg {(f.Count == 0 ? 0 : f.Average()):F1} ms, p95 {P(0.95):F1}, p99 {P(0.99):F1}, worst {(f.Count == 0 ? 0 : f.Max()):F0} ms, " +
                       $"{f.Count(x => x > 100)} over 100 ms; {cv.Report(_id)}");
                _frames.Clear();
                try { TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(Path.Combine(ModulePaths.Own, "siegeworks_yard.png")); Record("  shot siegeworks_yard.png"); }
                catch (Exception e) { Record($"  the shot failed: {e.Message}"); }
                yield return 2f;
            }
            else Record("WORKS no camp to look at (SiegeCampVisible has none at the town)");
        }

        /// <summary>Native's sally test as SallyOutsCampaignBehavior.CheckSallyOut weighs it on land: the town's side (its
        /// SallyOut parties -- the garrison, the militia and any lord's party in the town -- as attackers) against the besiegers
        /// (the main party, as defender); the garrison goes out when the town's side is over twice.</summary>
        /// As native's CheckSallyOut (v1.5.6) sums it: the town's sally parties, plus the town's own faction's parties in the
        /// field within the encounter-joining radius of the camp's leader, against the parties at war with the town in that
        /// radius (the camp's own among them), each weighted by its aggressiveness. Needs the siege event (native's
        /// GetInvolvedPartiesForEventType(SallyOut) reads it: 0.2's guard ran before the siege and threw, run 20261205_145127).
        private static float SallyRatio(CampaignSettlement s, out float town, out float camp)
        {
            var plain = TaleWorlds.CampaignSystem.MapEvents.MapEvent.PowerCalculationContext.PlainBattle;
            town = s.GetInvolvedPartiesForEventType(TaleWorlds.CampaignSystem.MapEvents.MapEvent.BattleTypes.SallyOut)
                .Sum(p => p.GetCustomStrength(BattleSideEnum.Attacker, plain));
            camp = 0f;
            MobileParty leader = s.SiegeEvent?.BesiegerCamp?.LeaderParty ?? MobileParty.MainParty;
            var data = MobileParty.StartFindingLocatablesAroundPosition(leader.Position.ToVec2(), Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius);
            for (MobileParty m = MobileParty.FindNextLocatable(ref data); m != null; m = MobileParty.FindNextLocatable(ref data))
            {
                if (m.CurrentSettlement != null || m.Aggressiveness <= 0f) continue;
                float w = m.Aggressiveness > 0.5f ? 1f : m.Aggressiveness * 2f;
                if (m.MapFaction.IsAtWarWith(s.Party.MapFaction)) camp += w * m.Party.GetCustomStrength(BattleSideEnum.Defender, plain);
                else if (m.MapFaction == s.MapFaction && !m.IsCurrentlyAtSea) town += w * m.Party.GetCustomStrength(BattleSideEnum.Attacker, plain);
            }
            return camp > 0 ? town / camp : float.MaxValue;
        }

        private static string SallyOdds(CampaignSettlement s)
        {
            try
            {
                float r = SallyRatio(s, out float town, out float camp);
                return $"sally odds: the town's side {town:F0} vs the besiegers {camp:F0} (native sallies over 2x: {r:F2}x)";
            }
            catch (Exception e) { return $"sally odds: {e.GetType().Name}: {e.Message}"; }
        }

        /// <summary>The test's own setup, not what it proves: whatever the words, the player's army is topped up until the town's
        /// side is at most sallymax tenths of it (default 10: half native's 2x, room for a lord riding in during a long works
        /// clock), at most 3000 men added; and it carries grain for its days before the walls (a starving party deserts).
        /// vc12 run 5 and vc13 run 4 (20261130_224641): King Derthert's 237 men, resting at Sargot's gate, went in when war was
        /// declared and the garrison sallied at 2.27x before the works clock began.</summary>
        private void TopUpAgainstSally(CampaignSettlement s, bool quiet)
        {
            if (s.SiegeEvent == null) { Record("  sally guard: no siege event yet"); return; }
            try
            {
                float ceiling = Math.Max(0.3f, Arg("sallymax", 10) / 10f);
                int added = 0;
                float r = SallyRatio(s, out float town, out float camp);
                float before = r;
                while (r > ceiling && added < 3000 && camp > 0)
                {
                    int healthy = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
                    int men = Math.Min(3000 - added, Math.Max(50, (int)Math.Ceiling(healthy * (r / ceiling - 1f))));
                    AddTroops(MobileParty.MainParty.MemberRoster, "vlandia", men);
                    added += men;
                    r = SallyRatio(s, out town, out camp);
                }
                if (quiet && added == 0) return;
                int men2 = MobileParty.MainParty.MemberRoster.TotalManCount;
                var grain = TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("grain");
                int food = (quiet ? added : men2) / 20 * (Arg("hours", 72) / 24 + 2);
                if (grain != null) MobileParty.MainParty.ItemRoster.AddToCounts(grain, food);
                Record($"  sally guard (test setup): the town's side {before:F2}x the besiegers -> {r:F2}x (ceiling {ceiling:F1}x) with {added} men added; " +
                       $"{MobileParty.MainParty.MemberRoster.TotalHealthyCount} healthy; {(grain != null ? food : 0)} grain for {men2} men");
            }
            catch (Exception e) { Record($"  sally guard: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>An engine ordered as the siege menu's engine screen and the AI order one: native's SiegeEvent.DoSiegeAction
        /// (ConstructNewSiegeEngine: a new engine at progress 0 deployed at the slot), for the camp to build.</summary>
        private void Order(SiegeEvent siege, BesiegerCamp camp, SiegeEngineType type, int slot)
        {
            try
            {
                siege.DoSiegeAction(camp, TaleWorlds.CampaignSystem.ComponentInterfaces.SiegeStrategyActionModel.SiegeAction.ConstructNewSiegeEngine, type, slot, -1);
            }
            catch (Exception e) { Record($"  ordering {type.StringId} failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void Build(SiegeEvent siege, BesiegerCamp camp, SiegeEngineType type, int slot)
        {
            float hp = Campaign.Current.Models.SiegeEventModel.GetSiegeEngineHitPoints(siege, type, BattleSideEnum.Attacker);
            var engine = new SiegeEvent.SiegeEngineConstructionProgress(type, 1f, hp);
            camp.SiegeEngines.AddPrebuiltEngineToReserve(engine);
            engine.SetRedeploymentProgress(1f);
            camp.SiegeEngines.DeploySiegeEngineAtIndex(engine, slot);
            siege.CreateSiegeObject(engine, camp);
        }

        private bool Invoke(string optionId)
        {
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu == null) return false;
            int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
            for (int k = 0; k < n; k++)
            {
                if (Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString != optionId) continue;
                bool ok = Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k);
                Record($"  menu {menu.GameMenu.StringId}: '{Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, k)}' ({optionId}) {(ok ? "" : "DISABLED ")}chosen");
                if (!ok) return false;
                menu.InvokeConsequence(k);
                return true;
            }
            Record($"  menu {menu.GameMenu.StringId} has no {optionId}: {string.Join(", ", Enumerable.Range(0, n).Select(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString))}");
            return false;
        }

        /// <summary>The menus after the fight, as a player would take them: screens closed, conversations ended, menu
        /// options chosen continue / capture / the town's fate (the first enabled) / leave last.</summary>
        private bool _hallFought, _secondRan;
        private readonly List<string> _menusSeen = new List<string>();

        private IEnumerable<float> DriveMenus(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                if (CampaignAssault.Running || LordsHallFight.Running) yield break;
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState) { Record("  loot screen (closed)"); InventoryScreenHelper.CloseScreen(false); yield return 2f; continue; }
                if (top is PartyState) { Record("  party screen (closed)"); PartyScreenHelper.CloseScreen(false, false); yield return 2f; continue; }
                if (Campaign.Current.ConversationManager.IsConversationInProgress)
                {
                    Record("  conversation (ended)");
                    Campaign.Current.ConversationManager.EndConversation();
                    yield return 2f;
                    continue;
                }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) yield break;
                _menusSeen.Add(menu.GameMenu.StringId);
                if (Flag("hall") && !_hallFought && menu.GameMenu.StringId == "encounter" && PlayerSiege.BesiegedSettlement?.CurrentSiegeState == CampaignSettlement.SiegeState.InTheLordsHall) yield break;
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                var ok = Enumerable.Range(0, n).Where(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k)).ToList();
                int pick = ok.OrderBy(k =>
                {
                    string id = Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString;
                    return id.Contains("continue") ? 0 : id.Contains("capture") ? 1 : id.Contains("leave") || id.Contains("attack") || id.Contains("order") || id.Contains("surrender") ? 3 : 2;
                }).DefaultIfEmpty(-1).First();
                if (pick < 0) { yield return 1f; continue; }
                Record($"  menu {menu.GameMenu.StringId}: '{Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick)}' ({Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, pick).IdString})");
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
        }

        protected override void OnEndMission()
        {
            _script = null;
            SiegeSpike.Running = false;
        }

        public override void OnRemoveBehavior()
        {
            _script = null;
            SiegeSpike.Running = false;
            base.OnRemoveBehavior();
        }

        private void Check(bool ok, string what)
        {
            Record($"  {(ok ? "ok" : "FAILED")}: {what}");
            if (!ok) _failures++;
        }

        private void Fail(string what)
        {
            _failures++;
            Record("  FAILED: " + what);
        }

        private void Record(string line)
        {
            _out.Add(line);
            Log.Info("siege campaign: " + line);
            try { File.WriteAllLines(Path.Combine(ModulePaths.Own, "siege_campaign.txt"), _out); } catch (IOException) { }
        }
    }
}
