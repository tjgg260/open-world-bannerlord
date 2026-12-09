using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.AI;
using TaleWorlds.MountAndBlade.Source.Missions.Handlers.Logic;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// Starts a native siege assault in place, on a settlement whose siege layer is loaded, inside the running
    /// open-world mission: what SandBoxMissions.OpenSiegeMissionWithDeployment's behaviours do at mission start, in
    /// the same order, scoped to the one settlement (SiegeScope.Narrow):
    ///   SiegeMissionPreparationHandler      sally-out props away, breaches from the campaign's wall hit points,
    ///                                       destroyed pieces, tower merlons
    ///   MissionCombatantsLogic.EarlyStart   siege team AI (TeamAISiegeAttacker / Defender) and tactics
    ///                                       (TacticBreachWalls / TacticDefendCastle)
    ///   Mission.AfterStart                  AfterMissionStart of the layer's objects (deployment points find their
    ///                                       engines, engines find their walls, gates, paths)
    ///   SiegeDeploymentHandler              engines deployed by SiegeWeaponAutoDeployer from the campaign's engine
    ///                                       lists (MissionSiegeEnginesLogic), unused deployment points removed
    ///   deployment finished                 TeamAI.OnDeploymentFinished (ladder / tower faces become "difficult")
    /// Troops are spawned by the caller (into the teams' formations) afterwards. <see cref="End"/> takes it all down
    /// again: the open world's teams go back to having no team AI.
    /// <para>Round 3 (not yet run, tools/design/SIEGES_ROUND3.md): the ladders' faces follow the ladders
    /// (<see cref="LadderFaceGate"/>), the outcome is judged by <see cref="SiegeOutcome"/> (decisive ends: the walls
    /// taken, the keep reached, either side broken, a stall), and a pull-back walks the defenders to the keep door
    /// before the result is handed over (<see cref="Settled"/>).</para>
    /// </summary>
    public sealed class SiegeAssault
    {
        public SiegeLayer Layer { get; private set; }
        public Team Attackers { get; private set; }
        public Team Defenders { get; private set; }
        public MissionSiegeEnginesLogic Engines { get; private set; }
        public SiegePower Power { get; private set; }
        /// <summary>The ladders' navmesh faces, on only while a ladder stands on the wall (round 3).</summary>
        public LadderFaceGate Ladders { get; private set; }
        public List<DeploymentPoint> DeploymentPoints { get; } = new List<DeploymentPoint>();
        public string Report { get; private set; } = "";
        private readonly List<MissionBehavior> _added = new List<MissionBehavior>();
        private readonly Dictionary<Team, TeamAIComponent> _teamAIBefore = new Dictionary<Team, TeamAIComponent>();
        private readonly Dictionary<Formation, bool> _aiControlBefore = new Dictionary<Formation, bool>();
        /// <summary>Each formation's AI behaviours before the assault (FormationAI._behaviors, _specialBehaviorData,
        /// _activeBehavior), put back at the end.</summary>
        private readonly Dictionary<Formation, (List<BehaviorComponent> Behaviors, List<object> Special, BehaviorComponent Active)> _behaviorsBefore =
            new Dictionary<Formation, (List<BehaviorComponent>, List<object>, BehaviorComponent)>();
        private static readonly FieldInfo BehaviorsField = typeof(FormationAI).GetField("_behaviors", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo SpecialBehaviorsField = typeof(FormationAI).GetField("_specialBehaviorData", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ActiveBehaviorField = typeof(FormationAI).GetField("_activeBehavior", BindingFlags.Instance | BindingFlags.NonPublic);
        /// <summary>What the last assault's end took off the formations (the second-assault check reads it).</summary>
        public static string LastBehaviorRestore { get; private set; } = "none yet";
        private readonly List<GameEntity> _hiddenForAssault = new List<GameEntity>();
        private readonly List<SynchedMissionObject> _merlons = new List<SynchedMissionObject>();
        private Mission.MissionTeamAITypeEnum _teamAITypeBefore;

        /// <summary>The spike's engines: default ones of the given types.</summary>
        public static SiegeAssault Begin(Mission mission, SiegeLayer layer, Team attackers, Team defenders,
                                         List<SiegeEngineType> attackerEngines, List<SiegeEngineType> defenderEngines) =>
            Begin(mission, layer, attackers, defenders, attackerEngines.Select(MissionSiegeWeapon.CreateDefaultWeapon).ToList(),
                  defenderEngines.Select(MissionSiegeWeapon.CreateDefaultWeapon).ToList(), new float[0], attackerEngines.Contains(DefaultSiegeEngineTypes.SiegeTower));

        /// <summary>The campaign's own: the engines the siege camp built (with their health) and the walls' hit points
        /// as PlayerSiege.StartSiegeMission passes them to the siege mission.</summary>
        public static SiegeAssault Begin(Mission mission, SiegeLayer layer, Team attackers, Team defenders,
                                         List<MissionSiegeWeapon> attackerEngines, List<MissionSiegeWeapon> defenderEngines,
                                         float[] wallHitPoints, bool hasAnySiegeTower)
        {
            var a = new SiegeAssault { Layer = layer, Attackers = attackers, Defenders = defenders, _teamAITypeBefore = mission.MissionTeamAIType };
            Current = a;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var notes = new List<string>();
            // Where the set-up's time goes (coordinator, 2026-10-20: "set up in 5791 ms" and 9,780 ms single frames): each
            // stage of 20 ms or more, in the report.
            var stages = new List<string>();
            var lap = System.Diagnostics.Stopwatch.StartNew();
            void Lap(string stage)
            {
                double ms = lap.Elapsed.TotalMilliseconds;
                if (ms >= 20) stages.Add($"{stage} {ms:F0}");
                lap.Restart();
            }
            // Team power for the siege tactics (the open world has no BattlePowerCalculationLogic / agent spawn logic).
            // It stays in the mission after the assault (a team's query system may still ask); only the sums start again.
            if (mission.GetMissionBehavior<IBattlePowerCalculationLogic>() is SiegePower existing) a.Power = existing;
            else
            {
                mission.AddMissionBehavior(a.Power = new SiegePower());
                a.Power.OnBehaviorInitialize();
            }
            a.Power.Reset();
            // Engines shelved while the layer waited for the assault: back for deployment to choose from.
            layer.ShelveEngines(false);
            Lap("engines back from the shelf");
            SiegePatches.PatchLate();
            SiegeCallProfile.PatchOnce();
            SiegeCallProfile.Start();
            using (SiegeScope.Narrow(mission, layer.Centre, layer.Outer + 120f))
            {
                notes.Add(a.Prepare(mission, wallHitPoints ?? new float[0], hasAnySiegeTower));
                // Breach points (siege_breach_points): engines at the player's spots, mission objects before the team AI
                // is made, so its lanes take them in.
                notes.Add(Breach.BreachPoints.BeforeAssault(mission, layer));
                List<string> stale = StaleDetachments(mission, true);
                if (stale.Count > 0) notes.Add($"{stale.Count} removed machines' detachments dropped ({string.Join(", ", stale)})");
                mission.MissionTeamAIType = Mission.MissionTeamAITypeEnum.Siege;
                // Native order: teams in mission order, so the defender's query system (built in its constructor) sees
                // both sides' teams.
                foreach (Team t in mission.Teams.Where(t => t == attackers || t == defenders).ToList())
                {
                    a._teamAIBefore[t] = t.TeamAI;
                    foreach (Formation f in t.FormationsIncludingSpecialAndEmpty)
                    {
                        a._aiControlBefore[f] = f.IsAIControlled;
                        a.SnapshotBehaviors(f);
                    }
                    // AddTeamAI picks a tactic at once (ResetTactic -> MakeDecision), which throws with no tactic
                    // options when the team already has men (the open world's teams do): the AI gets its tactic first.
                    // Each part timed and beaten to the hang sampler (integration runs on build 24: this stage 11.2-11.7 s,
                    // 450 ms on the older world; perf lane: dozens of ~30 ms whole-map face-id scans inside it).
                    string side = t == attackers ? "attackers" : "defenders";
                    HangSampler.Beat($"siege assault: {side}' team AI constructed");
                    TeamAIComponent teamAI = t == attackers ? (TeamAIComponent)new TeamAISiegeAttacker(mission, t, 5f, 1f) : new TeamAISiegeDefender(mission, t, 5f, 1f);
                    Lap($"{side}' team AI constructed");
                    HangSampler.Beat($"siege assault: {side}' formations' first-unit set-up");
                    TeamAIProperty?.SetValue(t, teamAI);
                    // Formations that had men before the siege AI came (the open world's walkers) missed its "first unit"
                    // set-up, which gives each formation the siege behaviours the tactics weigh: given now, to all of them.
                    // (Only formations with men, as native: the set-up computes the formation's caches; empty ones get it
                    // with their first man.)
                    // One formation's set-up failing must not leave the assault half made (town_EN1's second assault:
                    // BehaviorDefendCastleKeyPosition's constructor threw in ResetOrderPositions, Begin stopped there and
                    // SiegeLane.IsPowerBehindLane threw every tick after). Its half-given behaviours are taken back and it
                    // is set up again once the team AI is attached.
                    var retry = new List<Formation>();
                    foreach (Formation f in t.FormationsIncludingSpecialAndEmpty.Where(f => f.CountOfUnits > 0).ToList())
                    {
                        try
                        {
                            teamAI.OnUnitAddedToFormationForTheFirstTime(f);
                        }
                        catch (Exception e)
                        {
                            a.PutBackBehaviors(f);
                            retry.Add(f);
                            notes.Add($"{t.Side} formation {f.FormationIndex}'s siege behaviours failed ({e.GetType().Name} in {e.TargetSite?.DeclaringType?.Name}.{e.TargetSite?.Name}; " +
                                      $"{SetUpState(teamAI as TeamAISiegeComponent, f)}) -- again once the team AI is attached");
                        }
                    }
                    Lap($"{side}' formations' first-unit set-up");
                    HangSampler.Beat($"siege assault: {side}' tactic and AddTeamAI");
                    TacticComponent tactic = t == attackers ? (TacticComponent)new TacticBreachWalls(t) : new TacticDefendCastle(t);
                    // Native adds the team AI before anyone stands, and a tactic fills its formation lists on its first state
                    // change (ManageFormationCounts). The open world's teams already have men, so the tactic ticked with its
                    // lists still null: ArgumentNullException in TacticDefendCastle.CheckAndChangeState, the game down in
                    // town_EN1's second assault (run 153905). Null lists made empty now, and the counts managed once the
                    // team AI is attached.
                    int emptied = FillNullFormationLists(tactic);
                    t.AddTacticOption(tactic);
                    t.AddTeamAI(teamAI);
                    Lap($"{side}' tactic and AddTeamAI");
                    HangSampler.Beat($"siege assault: {side}' formation counts");
                    if (t != attackers && t.FormationsIncludingSpecialAndEmpty.Any(f => f.CountOfUnits > 0))   // (the attackers' tactic splits its lanes on its own first tick: left as it was)
                    {
                        try
                        {
                            typeof(TacticComponent).GetMethod("ManageFormationCounts", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.Invoke(tactic, null);
                            notes.Add($"{t.Side} tactic {tactic.GetType().Name}: formation counts managed at once (men already standing; {emptied} null lists made empty)");
                        }
                        catch (Exception e)
                        {
                            notes.Add($"{t.Side} tactic {tactic.GetType().Name}: managing its formation counts failed: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
                        }
                    }
                    Lap($"{side}' formation counts");
                    HangSampler.Beat($"siege assault: {side}' retries");
                    foreach (Formation f in retry)
                    {
                        try
                        {
                            teamAI.OnUnitAddedToFormationForTheFirstTime(f);
                            notes.Add($"{t.Side} formation {f.FormationIndex}: siege behaviours given on the second try");
                        }
                        catch (Exception e)
                        {
                            a.PutBackBehaviors(f);
                            notes.Add($"{t.Side} formation {f.FormationIndex}: siege behaviours failed again ({e.GetType().Name}: {e.Message}; {SetUpState(teamAI as TeamAISiegeComponent, f)})");
                        }
                    }
                    // The player's team keeps its formations under player control by default.
                    foreach (Formation f in t.FormationsIncludingSpecialAndEmpty) f.SetControlledByAI(true);
                }
                Lap("team AIs and tactics (the rest)");
                var ai = attackers.TeamAI as TeamAISiegeComponent;
                notes.Add($"team AI: {(typeof(TeamAISiegeComponent).GetField("CastleGates", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(ai) as IEnumerable<CastleGate>)?.Count() ?? 0} gates (outer {(ai?.OuterGate != null ? "yes" : "no")}, inner {(ai?.InnerGate != null ? "yes" : "no")}), " +
                          $"{ai?.WallSegments?.Count() ?? 0} wall segments, {ai?.SceneSiegeWeapons?.Count ?? 0} siege weapons, " +
                          $"{ai?.Ladders?.Count ?? 0} ladders, {TeamAISiegeComponent.SiegeLanes?.Count ?? 0} lanes");
                int failed = layer.Start();
                Lap("layer objects started");
                notes.Add($"layer objects started ({failed} failed)");
                a.Engines = new MissionSiegeEnginesLogic(defenderEngines, attackerEngines);
                a.AddLate(mission, a.Engines);
                a.DeploymentPoints.AddRange(mission.ActiveMissionObjects.FindAllWithType<DeploymentPoint>());
                foreach (BattleSideEnum side in new[] { BattleSideEnum.Attacker, BattleSideEnum.Defender })
                {
                    var dps = a.DeploymentPoints.Where(dp => dp.Side == side).ToList();
                    try
                    {
                        new SiegeWeaponAutoDeployer(dps, a.Engines.GetSiegeWeaponsController(side)).DeployAll(side);
                    }
                    catch (Exception e)
                    {
                        notes.Add($"{side} auto-deploy failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e)}");
                    }
                    notes.Add($"{side}: {dps.Count} deployment points, deployed: " +
                              string.Join(", ", dps.Where(dp => dp.IsDeployed).GroupBy(dp => dp.DeployedWeapon.GetType().Name).Select(g => $"{g.Key} x{g.Count()}")));
                    RemoveDeploymentPoints(dps);
                }
                Lap("deployment");
                notes.Add(Breach.BreachPoints.AfterDeploy(mission, layer));
                Lap("breach points");
                // The engines and their targets, as the lanes will see them.
                foreach (MissionObject o in layer.Objects.Where(o => o is IPrimarySiegeWeapon))
                {
                    var psw = (IPrimarySiegeWeapon)o;
                    notes.Add($"{o.GetType().Name} side {psw.WeaponSide} target {(psw.TargetCastlePosition as MissionObject)?.GameEntity.Name ?? "NONE"} " +
                              $"{(o is SiegeWeapon sw && sw.IsDisabled ? "disabled" : "")}");
                }
                if (TeamAISiegeComponent.SiegeLanes != null)
                    notes.Add("lanes: " + string.Join("; ", TeamAISiegeComponent.SiegeLanes.Select(l =>
                        $"{l.LaneSide} weapons {l.PrimarySiegeWeapons.Count} defense points {l.DefensePoints.Count}")));
                foreach (Team t in new[] { attackers, defenders })
                {
                    try
                    {
                        t.TeamAI.OnDeploymentFinished();
                    }
                    catch (Exception e)
                    {
                        notes.Add($"{(t == attackers ? "attacker" : "defender")} OnDeploymentFinished failed: {e.GetType().Name}: {e.Message} at {SiegeLayer.Short(e)}");
                    }
                    t.QuerySystem.Expire();
                    t.ResetTactic();
                }
                Lap("deployment finished, tactics reset");
                // After OnDeploymentFinished: the defenders' AI builds its SiegeQuerySystem anew there.
                notes.Add(a.FixQueryOrigins(mission));
                Lap("query origins");
                notes.Add(a.ReadyLaddersAndGates(mission));
                Lap("ladders and gates readied");
                notes.Add("inside-id census: " + SiegePatches.InsideCensus(mission.Scene));
                Lap("inside-id census");
                // The ladders' faces: off unless a ladder stands on the wall (the gate the layer set up as it loaded, or a
                // new one), now that deployment has disabled the engines nobody deployed.
                a.Ladders = layer.Gate ?? LadderFaceGate.For(mission, layer);
                a.Ladders.OnEvent = a.Event;
                a.Ladders.Enforce("assault start");
                notes.Add($"{a.Ladders.Count} ladders gated");
                Lap("ladder gate");
                notes.Add(Breach.WallBreaches.BeforeFight(mission, layer, attackers));
                Lap("wall breaches");
            }
            // Defenders refill arrows from the walls' arrow barrels (native siege missions add this). Scoped to the siege's
            // own defenders, so a world battle shown next to the siege isn't walked (SiegeAmmoSupply).
            if (mission.GetMissionBehavior<AmmoSupplyLogic>() == null)
            {
                if (BattleSettings.SiegeAmmoScoped)
                {
                    SiegeAmmoSupply.Reset();
                    a.AddLate(mission, new SiegeAmmoSupply(new List<Team> { defenders }));
                    notes.Add("ammo supply scoped to the siege's defenders");
                }
                else
                    a.AddLate(mission, new AmmoSupplyLogic(new List<BattleSideEnum> { BattleSideEnum.Defender }));
            }
            // Inside the walls: the walled interior (the layer's radius is interior + 30 m).
            SiegeScope.SetInside(layer.Centre, Math.Max(40f, layer.Radius - 30f), radiusOverride: SiegePatches.LastInsideCount == 0);
            Lap("the rest");
            a.Report = $"assault set up in {clock.ElapsedMilliseconds} ms (stages: {(stages.Count > 0 ? string.Join(", ", stages) : "none over 20 ms")}): " + string.Join("; ", notes);
            Log.Info("siege assault: " + a.Report);
            SiegeCallProfile.Report("the assault set-up", false);
            return a;
        }

        /// <summary>SiegeMissionPreparationHandler.SetUpScene for an assault, on this settlement only: the sally-out
        /// set's entities out of the way (hidden, given back at the end, rather than removed from the world), every
        /// destructible piece destroyed beforehand with a chance that grows as the walls' hit points fall (0 to 70 %),
        /// damage decals to match, wall segments with a broken form chosen broken where the campaign's hit points are
        /// gone (breaches), and the engines facing a breach disabled; tower merlons hidden when a tower comes.</summary>
        private string Prepare(Mission mission, float[] wallHitPoints, bool hasAnySiegeTower)
        {
            foreach (WeakGameEntity w in mission.Scene.FindWeakEntitiesWithTag("sally_out").ToList())
            {
                GameEntity e = GameEntity.CreateFromWeakEntity(w);
                if (e == null || !e.IsVisibleIncludeParents()) continue;
                e.SetVisibilityExcludeParents(false);
                e.SetPhysicsState(false, true);
                _hiddenForAssault.Add(e);
            }
            float avg = wallHitPoints.Length == 0 ? 1f : wallHitPoints.Average();
            float destroyChance = MBMath.Lerp(0f, 0.7f, 1f - avg);
            var synched = mission.MissionObjects.OfType<SynchedMissionObject>().ToList();
            var destructibles = synched.OfType<DestructableComponent>().ToList();
            foreach (StrategicArea area in mission.ActiveMissionObjects.OfType<StrategicArea>().ToList())
            {
                area.DetermineAssociatedDestructibleComponents(destructibles);
            }
            int preDestroyed = 0;
            foreach (SynchedMissionObject o in synched)
            {
                if (hasAnySiegeTower && o.GameEntity.HasTag("tower_merlon"))
                {
                    o.SetVisibleSynched(false, true);
                    _merlons.Add(o);
                    continue;
                }
                DestructableComponent d = o.GameEntity.GetFirstScriptOfType<DestructableComponent>();
                if (d != null && d.CanBeDestroyedInitially && destroyChance > 0f && MBRandom.RandomFloat <= destroyChance)
                {
                    d.PreDestroy();
                    preDestroyed++;
                }
            }
            if (destroyChance >= 0.1f)
            {
                List<WeakGameEntity> decals = mission.Scene.FindWeakEntitiesWithTag("damage_decal").ToList();
                foreach (WeakGameEntity w in decals) w.GetFirstScriptOfType<SynchedMissionObject>()?.SetVisibleSynched(false);
                for (int k = MathF.Floor(decals.Count * destroyChance); k > 0 && decals.Count > 0; k--)
                {
                    WeakGameEntity w = decals[MBRandom.RandomInt(decals.Count)];
                    decals.Remove(w);
                    w.GetFirstScriptOfType<SynchedMissionObject>()?.SetVisibleSynched(true);
                }
            }
            var broken = new List<WallSegment>();
            List<WallSegment> breakable = mission.ActiveMissionObjects.FindAllWithType<WallSegment>()
                .Where(ws => ws.DefenseSide != FormationAI.BehaviorSide.BehaviorSideNotSet && ws.GameEntity.GetChildren().Any(c => c.HasTag("broken_child"))).ToList();
            BatteringRam ram = mission.ActiveMissionObjects.FindAllWithType<BatteringRam>().FirstOrDefault();
            string mapNote = "";
            if (BattleSettings.SiegeBreachableWalls && breakable.Count > 0)
            {
                // W1: every section the campaign lists, round the walls (native maps one, or two beside a ram).
                broken = Breach.WallBreaches.MapHitPoints(mission, Layer, breakable, wallHitPoints, out mapNote);
                breakable.Clear();
            }
            foreach (float hp in wallHitPoints)
            {
                WallSegment ws = RightMostWall(breakable, ram);
                if (ws == null) break;
                bool isBroken = Math.Abs(hp) < 1e-5f;
                ws.OnChooseUsedWallSegment(isBroken);
                if (isBroken) broken.Add(ws);
                breakable.Remove(ws);
            }
            foreach (WallSegment ws in breakable) ws.OnChooseUsedWallSegment(false);
            int disabled = 0;
            if (destroyChance >= 0.1f)
            {
                foreach (SiegeWeapon sw in mission.ActiveMissionObjects.FindAllWithType<SiegeWeapon>().Where(sw => sw is IPrimarySiegeWeapon).ToList())
                {
                    if (!broken.Any(b => b.DefenseSide == ((IPrimarySiegeWeapon)sw).WeaponSide)) continue;
                    sw.SetDisabledSynched();
                    disabled++;
                }
            }
            return $"preparation: walls at {avg:P0} ({wallHitPoints.Length} sections), {_hiddenForAssault.Count} sally-out entities hidden, " +
                   $"{preDestroyed} pieces destroyed beforehand (chance {destroyChance:P0}), {broken.Count} breaches, {disabled} engines facing a breach disabled, " +
                   $"{_merlons.Count} tower merlons hidden{(mapNote.Length > 0 ? "; " + mapNote : "")}";
        }

        /// <summary>SiegeMissionPreparationHandler.FindRightMostWall: with two breakable sections, the one to the right
        /// of the battering ram as the attackers see it (the campaign lists the sections in that order).</summary>
        private static WallSegment RightMostWall(List<WallSegment> walls, BatteringRam ram)
        {
            if (walls.Count == 1) return walls[0];
            if (walls.Count != 2 || ram == null) return null;
            Vec3 r = ram.GameEntity.GlobalPosition;
            return Vec3.CrossProduct(walls[0].GameEntity.GlobalPosition - r, walls[1].GameEntity.GlobalPosition - r).z < 0f ? walls[1] : walls[0];
        }

        /// <summary>A native behaviour added to the running mission: Mission.AddMissionBehavior only calls OnCreated; the
        /// mission's own start-up (OnBehaviorInitialize) has long passed (AmmoSupplyLogic's timer stayed null and its first
        /// tick crashed the game). Removed again by <see cref="End"/>.</summary>
        private void AddLate(Mission mission, MissionBehavior behavior)
        {
            mission.AddMissionBehavior(behavior);
            behavior.OnBehaviorInitialize();
            _added.Add(behavior);
        }

        /// <summary>SiegeDeploymentHandler.RemoveDeploymentPoints: engines nobody deployed are disabled, and so are the
        /// deployment points.</summary>
        private static void RemoveDeploymentPoints(List<DeploymentPoint> dps)
        {
            foreach (DeploymentPoint dp in dps)
            {
                foreach (SynchedMissionObject w in dp.DeployableWeapons.ToArray())
                {
                    if ((dp.DeployedWeapon == null || !w.GameEntity.IsVisibleIncludeParents()) && w is SiegeWeapon sw) sw.SetDisabledSynched();
                }
                dp.SetDisabledSynched();
            }
        }

        // ---- Outcome -------------------------------------------------------------------------------------------------

        /// <summary>As a native siege battle ends (BattleEndLogic): a side is beaten when it has nobody left on the field
        /// or to come. When the attackers beat the defenders and enough of them fled the field (routed) -- with
        /// <see cref="PullBackEnabled"/>, a player assault: BattleEndLogic.EnableEnemyDefenderPullBack -- the defenders
        /// have pulled back into the keep and the fight goes on in the lord's hall.</summary>
        public enum Result { Undecided, AttackersWon, DefendersWon, DefendersPulledBack, AttackersRepulsed }

        public Result Outcome { get; private set; }
        public float DecidedAfter { get; private set; }
        public int PullBackAt { get; set; } = TaleWorlds.CampaignSystem.Campaign.Current?.Models.SiegeLordsHallFightModel?.DefenderTroopNumberForSuccessfulPullBack ?? 10;
        public bool PullBackEnabled { get; set; } = true;
        /// <summary>Men still to come per side (the caller's reinforcements): a side with men to come is not beaten.</summary>
        public Func<BattleSideEnum, int> Reserve { get; set; } = side => 0;
        /// <summary>Called for each man who flees the field (before he is taken off it): the caller reports him routed.</summary>
        public Action<Agent> OnRouted { get; set; }
        public int RoutedAttackers { get; private set; }
        public int RoutedDefenders { get; private set; }
        /// <summary>A man running away for this long (or this far out) has left the field. Native siege missions take
        /// fleeing men off at the mission boundary; the open world has none.</summary>
        public float RoutAfterSeconds { get; set; } = 12f;
        private readonly List<Agent> _men = new List<Agent>();
        private readonly HashSet<Agent> _enlisted = new HashSet<Agent>();
        private readonly Dictionary<Agent, float> _running = new Dictionary<Agent, float>();
        private readonly HashSet<Agent> _routed = new HashSet<Agent>();
        private float _time, _slow;

        /// <summary>An agent fighting in this assault (counts towards the outcome).</summary>
        public void Enlist(Agent agent)
        {
            if (_enlisted.Add(agent)) _men.Add(agent);
        }

        public bool IsEnlisted(Agent agent) => _enlisted.Contains(agent);

        /// <summary>Whether the agent left the field routed (the caller's OnAgentRemoved tells this from a fall).</summary>
        public bool WasRouted(Agent agent) => _routed.Contains(agent);

        /// <summary>Men of the team on the field (running away included, as native counts them until they leave).</summary>
        public int Standing(Team team) => _men.Count(a => a.IsActive() && a.Team == team);

        /// <summary>The decisive-end rules (round 3).</summary>
        public SiegeOutcome Rules { get; } = new SiegeOutcome();
        public string DecidedBecause { get; private set; } = "";
        /// <summary>The outcome is in and the field has played it out (a pull-back: the defenders have walked into the
        /// keep): the caller may end the assault and hand the result over.</summary>
        public bool Settled { get; private set; }
        /// <summary>Each side's men when the assault began (the MapEvent's), for the broken-side rules.</summary>
        public int InitialAttackers { get; set; }
        public int InitialDefenders { get; set; }
        /// <summary>The lord's hall door (Interiors.DoorFrame(id, "lordshall")): the keep rule and the pull-back's goal.</summary>
        public Vec3? KeepDoor { get; set; }
        public float PullBackSeconds { get; set; } = 20f;
        private float _lastProgress;
        private int _fallenSeen, _laddersUp, _gatesSeen;
        private bool _towerArrived, _ramArrived;
        private float _gateDamageSeen;

        /// <summary>How far the gates are down, 0..2 (each gate's lost share of its hit points).</summary>
        private float GateDamage()
        {
            var ai = Attackers.TeamAI as TeamAISiegeComponent;
            float lost = 0f;
            foreach (CastleGate gate in new[] { ai?.OuterGate, ai?.InnerGate })
            {
                DestructableComponent d = gate?.GameEntity.GetFirstScriptOfType<DestructableComponent>();
                if (d != null && d.MaxHitPoint > 0f) lost += 1f - Math.Max(0f, d.HitPoint) / d.MaxHitPoint;
            }
            return lost;
        }

        private void Decide(Mission mission)
        {
            if (Outcome != Result.Undecided || _men.Count == 0) return;
            SiegeOutcome.Snapshot s = Measure(mission);
            Rules.PullBackEnabled = PullBackEnabled;
            Rules.PullBackAt = PullBackAt;
            (Result result, string why) = Rules.Judge(in s);
            if (result == Result.Undecided) return;
            Outcome = result;
            DecidedBecause = why;
            DecidedAfter = _time;
            Event($"decided after {_time:F0} s: {Outcome} -- {why} (attackers {s.AttStanding}+{s.AttReserve} of {s.AttInitial}, {s.AttFallen} fallen, {s.AttRouted} fled; " +
                  $"defenders {s.DefStanding}+{s.DefReserve} of {s.DefInitial}, {s.DefFallen} fallen, {s.DefRouted} fled; foothold {s.AttFoothold} vs {s.DefNearFoothold}, " +
                  $"keep {s.AttAtKeep} vs {s.DefAtKeep}, gate {(s.GateBroken ? "broken" : "holding")}, pull-back {(PullBackEnabled ? "at " + PullBackAt : "off")})");
            if (Outcome == Result.DefendersPulledBack) BeginPullBack(mission);
            else Settled = true;
        }

        /// <summary>The field, once a second: men per side (standing, fallen, fled, still to come), the attackers' foothold
        /// (on the wall walk -- 2.5 m above the terrain at the wall ring -- or 6 m inside it) and the defenders near it, men
        /// at the keep door, the gate, and whether the assault moved on.</summary>
        private SiegeOutcome.Snapshot Measure(Mission mission)
        {
            var s = new SiegeOutcome.Snapshot
            {
                T = _time,
                AttReserve = Reserve(BattleSideEnum.Attacker),
                DefReserve = Reserve(BattleSideEnum.Defender),
                AttRouted = RoutedAttackers,
                DefRouted = RoutedDefenders,
                GateBroken = _gatesOpened.Count > 0,
            };
            Vec2 c = Layer.Centre;
            float inner = Math.Max(40f, Layer.Radius - 30f);   // as SiegeScope.SetInside
            Vec2 footSum = Vec2.Zero;
            foreach (Agent a in _men)
            {
                bool att = a.Team == Attackers;
                if (att) s.AttFielded++;
                else s.DefFielded++;
                if (!a.IsActive())
                {
                    if (_routed.Contains(a) || _pulling.Contains(a)) continue;
                    if (att) s.AttFallen++;
                    else s.DefFallen++;
                    continue;
                }
                if (att) s.AttStanding++;
                else s.DefStanding++;
                Vec3 p = a.Position;
                float d = (p.AsVec2 - c).Length;
                // A foothold: behind the nearest wall (on the town side of it), or up on the wall walk. Neither a circle round
                // the centre (a town is no circle: the men massed at the gate counted, run 3) nor native's face test (id % 10
                // == 1: the world's faces at the wall foot OUTSIDE carry id 1 too, run 5).
                if (att && IsInside(a))
                {
                    s.AttFoothold++;
                    footSum += p.AsVec2;
                }
                if (KeepDoor.HasValue && (p.AsVec2 - KeepDoor.Value.AsVec2).Length < 25f)
                {
                    if (att) s.AttAtKeep++;
                    else s.DefAtKeep++;
                }
            }
            if (s.AttFoothold > 0)
            {
                Vec2 m = footSum * (1f / s.AttFoothold);
                s.DefNearFoothold = _men.Count(a => a.IsActive() && a.Team == Defenders && (a.Position.AsVec2 - m).Length < 30f);
            }
            s.AttInitial = Math.Max(InitialAttackers, s.AttFielded + s.AttReserve);
            s.DefInitial = Math.Max(InitialDefenders, s.DefFielded + s.DefReserve);
            // Progress at the wall or the gate: a ladder up, a tower or the ram at its target, a gate opened, a gate's hit
            // points down by 5 % more, a foothold. Kills alone are not progress: archers trading shots across a wall kept
            // the stall rule from ever firing (round 3, run 8: 1200 s, undecided).
            int fallen = s.AttFallen + s.DefFallen;
            float gateDamage = GateDamage();
            int up = Layer.Objects.OfType<SiegeLadder>().Count(l => !l.IsDisabled && l.State == SiegeLadder.LadderState.OnWall);
            bool tower = Layer.Objects.OfType<SiegeTower>().Any(t => !t.IsDisabled && t.HasArrivedAtTarget);
            bool ram = Layer.Objects.OfType<BatteringRam>().Any(r => !r.IsDisabled && r.HasArrivedAtTarget);
            if (up > _laddersUp || tower && !_towerArrived || ram && !_ramArrived || _gatesOpened.Count > _gatesSeen || s.AttFoothold > 0 ||
                gateDamage - _gateDamageSeen >= 0.05f)
            {
                _lastProgress = _time;
                _fallenSeen = fallen;
                _gateDamageSeen = gateDamage;
            }
            _laddersUp = Math.Max(_laddersUp, up);
            _towerArrived |= tower;
            _ramArrived |= ram;
            _gatesSeen = _gatesOpened.Count;
            s.LastProgress = _lastProgress;
            return s;
        }

        // ---- The pull-back: the defenders still standing walk to the keep door and go in -----------------------------

        private readonly HashSet<Agent> _pulling = new HashSet<Agent>();
        private float _pullBackUntil;
        private Vec3 _pullBackDoor;

        /// <summary>Native ends the mission at once and the survivors are simply in the keep; here they are seen to go:
        /// each walks to the lord's hall door (scripted, not attacking) and fades there -- still in the garrison's roster
        /// (nothing is reported for them), so the lord's hall fight finds them -- or where he stands when time is up.</summary>
        private void BeginPullBack(Mission mission)
        {
            Vec2 c = Layer.Centre;
            _pullBackDoor = KeepDoor ?? new Vec3(c.x, c.y, mission.Scene.GetGroundHeightAtPosition(new Vec3(c.x, c.y, 300f)));
            _pullBackUntil = _time + PullBackSeconds;
            foreach (Agent a in _men.Where(a => a.IsActive() && a.Team == Defenders))
            {
                try
                {
                    var wp = new WorldPosition(mission.Scene, _pullBackDoor);
                    a.SetScriptedPosition(ref wp, false, Agent.AIScriptedFrameFlags.NoAttack);
                }
                catch (Exception e)
                {
                    Log.Info($"siege assault: pull-back order failed: {e.Message}");
                }
                _pulling.Add(a);
            }
            Event($"the defenders pull back into the keep: {_pulling.Count} men walk to ({_pullBackDoor.x:F0},{_pullBackDoor.y:F0}){(KeepDoor.HasValue ? "" : " (no hall door: the centre)")}");
            if (_pulling.Count == 0) Settled = true;
        }

        private void TickPullBack()
        {
            bool timeUp = _time >= _pullBackUntil;
            int walking = 0;
            foreach (Agent a in _pulling)
            {
                if (!a.IsActive()) continue;
                if (timeUp || (a.Position.AsVec2 - _pullBackDoor.AsVec2).Length < 5f) SafeFade.Leave(a);
                else walking++;
            }
            if (walking > 0) return;
            Settled = true;
            Event($"the pull-back is over after {_time - DecidedAfter:F0} s");
        }

        /// <summary>Men running away: after <see cref="RoutAfterSeconds"/>, or once 100 m beyond the settlement's ground,
        /// they have fled the field -- defenders into the keep (the pull-back), attackers back to their camp.</summary>
        private void Rout(float dt)
        {
            foreach (Agent a in _men)
            {
                if (!a.IsActive() || _routed.Contains(a)) continue;
                if (!a.IsRunningAway)
                {
                    _running.Remove(a);
                    continue;
                }
                _running.TryGetValue(a, out float t);
                _running[a] = t += dt;
                bool far = (a.Position.AsVec2 - Layer.Centre).Length > Layer.Outer + 100f;
                if (t < RoutAfterSeconds && !far) continue;
                _routed.Add(a);
                if (a.Team == Defenders) RoutedDefenders++;
                else RoutedAttackers++;
                try { OnRouted?.Invoke(a); } catch (Exception e) { Log.Info($"siege assault: reporting a rout failed: {e.Message}"); }
                SafeFade.Leave(a);   // (siege_fades_safe)
            }
        }

        // ---- Per frame -----------------------------------------------------------------------------------------------

        private readonly Dictionary<CastleGate, int> _gateFaces = new Dictionary<CastleGate, int>();
        private readonly HashSet<CastleGate> _gatesOpened = new HashSet<CastleGate>();
        private readonly Dictionary<SiegeLane, string> _laneStates = new Dictionary<SiegeLane, string>();
        public List<string> Events { get; } = new List<string>();

        private void Event(string text)
        {
            Events.Add(text);
            Log.Info($"siege assault: {text}");
        }

        /// <summary>Per frame while the assault runs. A gate that is broken (or opened by its side) opens the navmesh
        /// passage under it. The world bake neutralised the gates' own face ids (CastleGate.NavigationMeshId), and the
        /// passage faces are the settlement's static ids that NativeSettlementLoader switches for all gates at once; the id
        /// under each gate is read from the navmesh at the gate (PathFaceRecord.FaceGroupIndex, disabled faces included).
        /// Once a second: men who fled, lanes that change hands (breached, taken), the outcome.</summary>
        /// <summary>The in-place assault being fought (for the native "inside the castle" tests, SiegePatches).</summary>
        public static SiegeAssault Current { get; private set; }

        /// <summary>Inside the castle: native's test (the agent's face id % 10 == 1) with one condition added -- the agent
        /// stands at that face's height. Men at the wall foot end up ~3.5 m under the navmesh ground (z 60.2 against
        /// 63.7 at town_EN1), and their current face resolves to the wall walk or a tower floor above them (z 72-82), which
        /// is "inside": native counted them over the wall, lanes "taken", "the walls taken" with no ladder up (rebuilt
        /// world, run 4.3). The world's ids are right; the lookup is not.</summary>
        public static bool IsInside(Agent a)
        {
            int id = FaceIdAt(a);
            if (id < 0 || id % 10 != 1) return false;
            // Dynamic ids (Mission.GetNextDynamicNavMeshIdStart, 1,000,000 up): a siege engine's own faces are its id
            // start + 1, which reads as "inside" -- the men pushing a ram or tower counted over the wall (round 3,
            // world 1e0da40). Only the siege layer's own inside ids count among them.
            return id < 1000000 || (Current?.Layer.NavIds.ContainsValue(id) ?? false);
        }

        /// <summary>The navmesh face group under the agent, looked up at its own position. Not the agent's cached
        /// current face (Agent.GetCurrentNavigationFaceId): at town_EN1 / town_V1 hundreds of attackers outside the walls
        /// reported face id 1 while the navmesh under them was id 0 everywhere (world session's bake and runtime checks,
        /// and our own census by lookup) -- the cached face lies, "the walls taken" with no ladder up (round 3).</summary>
        public static int FaceIdAt(Agent a)
        {
            var face = new PathFaceRecord(-1, -1, -1);
            Mission.Current.Scene.GetNavMeshFaceIndex(ref face, a.Position, false);
            return face.IsValid() ? face.FaceGroupIndex : -1;
        }

        private int _splits;
        private float _splitAt;
        private static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>One attacker infantry formation per lane, as native siege deployment leaves them. TacticBreachWalls splits
        /// its infantry once, when its first men appear (TacticComponent.AreFormationsCreated); in place the men arrive
        /// over seconds into the one Infantry formation (CampaignAssault spawns), so that split met a handful and every
        /// later man joined formation 0: one formation took the ram, the ladder lanes got nobody and the ladders were never
        /// raised (sieges round 3, runs 1-2). Every 5 s, while there are fewer infantry formations than lanes, native's own
        /// split (SplitFormationClassIntoGivenNumber) is run and the tactic told to reapply (lanes assigned anew). Formations
        /// that get their first man here get their siege behaviours from native (Formation.AddUnit ->
        /// OnUnitAddedToFormationForTheFirstTime).</summary>
        /// <summary>SiegeQuerySystem (built with the defenders' TeamAI) finds each lane's origins scene-wide with
        /// Scene.FindWeakEntityWithTag("left_defender_origin", ...): in the whole-map world that is the first such tag of any
        /// settlement. Its counts then look in the wrong place -- no defender ever within 10 m of a lane's origin, every lane
        /// "under attack and undefended", so BehaviorAssaultWalls skipped the climb for TakeControl / MoveToGate (round 3,
        /// run 5: ladders up, nobody climbed). Each origin is set to the tagged entity nearest this settlement (within its
        /// radius), else the lane's own origin as native's fallback; the lane directions are recomputed.</summary>
        private string FixQueryOrigins(Mission mission)
        {
            SiegeQuerySystem q = TeamAISiegeComponent.QuerySystem;
            if (q == null) return "query origins: no query system";
            var moved = new List<string>();
            var lanes = TeamAISiegeComponent.SiegeLanes;
            Vec3 Origin(string tag, Vec3 now, FormationAI.BehaviorSide side, bool defender)
            {
                GameEntity best = null;
                float bestD = (Layer.Radius + 150f) * (Layer.Radius + 150f);
                foreach (GameEntity e in mission.Scene.FindEntitiesWithTag(tag))
                {
                    float d = (e.GlobalPosition.AsVec2 - Layer.Centre).LengthSquared;
                    if (d < bestD) { bestD = d; best = e; }
                }
                Vec3 to = best?.GlobalPosition ?? Vec3.Zero;
                if (best == null)
                {
                    SiegeLane l = lanes?.FirstOrDefault(x => x.LaneSide == side);
                    WorldPosition o = l == null ? WorldPosition.Invalid : defender ? l.DefenderOrigin : l.AttackerOrigin;
                    to = l != null && o.AsVec2.IsNonZero() ? o.GetGroundVec3() : now;
                }
                if ((to.AsVec2 - now.AsVec2).Length > 1f) moved.Add($"{tag} ({now.x:F0},{now.y:F0}) -> ({to.x:F0},{to.y:F0}){(best == null ? " [lane]" : "")}");
                return to;
            }
            void Set(string prop, object v) => typeof(SiegeQuerySystem).GetField($"<{prop}>k__BackingField", Hidden)?.SetValue(q, v);
            Vec3 ld = Origin("left_defender_origin", q.LeftDefenderOrigin, FormationAI.BehaviorSide.Left, true);
            Vec3 md = Origin("middle_defender_origin", q.MidDefenderOrigin, FormationAI.BehaviorSide.Middle, true);
            Vec3 rd = Origin("right_defender_origin", q.RightDefenderOrigin, FormationAI.BehaviorSide.Right, true);
            Vec3 la = Origin("left_attacker_origin", q.LeftAttackerOrigin, FormationAI.BehaviorSide.Left, false);
            Vec3 ma = Origin("middle_attacker_origin", q.MiddleAttackerOrigin, FormationAI.BehaviorSide.Middle, false);
            Vec3 ra = Origin("right_attacker_origin", q.RightAttackerOrigin, FormationAI.BehaviorSide.Right, false);
            Set("LeftDefenderOrigin", ld); Set("MidDefenderOrigin", md); Set("RightDefenderOrigin", rd);
            Set("LeftAttackerOrigin", la); Set("MiddleAttackerOrigin", ma); Set("RightAttackerOrigin", ra);
            Set("LeftToMidDir", (ma.AsVec2 - ld.AsVec2).Normalized());
            Set("MidToLeftDir", (la.AsVec2 - md.AsVec2).Normalized());
            Set("MidToRightDir", (ra.AsVec2 - md.AsVec2).Normalized());
            Set("RightToMidDir", (ma.AsVec2 - rd.AsVec2).Normalized());
            return "query origins: " + (moved.Count == 0 ? "all already this settlement's" : string.Join("; ", moved));
        }

        /// <summary>Two things native does in a siege scene that the in-place layer loses:
        /// <list type="bullet">
        /// <item>SiegeLadder.OnInit marks its faces as ladder faces (Scene.MarkFacesWithIdAsLadder) on its entity's scene,
        ///   which for a layer piece is the scratch scene it was read into. Unmarked, the world's ladder face is a
        ///   steep slope nobody climbs: men stepped on it and stayed 0 m up, the queue's two runners never left, and
        ///   119 waited (round 3, run 8). Marked again here on the world scene.</item>
        /// <item>The gates start in the open world's civilian mission, where CastleGate disables its
        ///   DestructableComponent (SetInitialStateOfGate, civilian branch); a disabled one ignores every blow
        ///   (OnHit: IsDisabled), so 112 men at the inner gate did nothing (run 8). Enabled again for the assault.</item>
        /// </list></summary>
        /// <summary>CastleGate's middle and wait frames, computed again from the live entity as CastleGate.OnInit does. The
        /// world's gates are streamed in (NativeSettlementLoader builds a piece in a scratch scene, then copies it into the
        /// world), so OnInit took them where the piece was built: formations told to "move to the gate" marched hundreds
        /// of metres away, one of them 800 m (town_EN1, rebuilt world).</summary>
        private static string RefreshGateFrames(CastleGate gate)
        {
            FieldInfo mid = typeof(CastleGate).GetField("_middleFrame", Hidden), wait = typeof(CastleGate).GetField("_defenseWaitFrame", Hidden);
            if (mid == null || wait == null) return "fields not found";
            Vec3 before = gate.MiddleFrame.Origin.GetGroundVec3();
            WeakGameEntity e = gate.GameEntity;
            WorldFrame Frame(string tag, WorldFrame fallback)
            {
                var children = e.CollectChildrenEntitiesWithTag(tag);
                if (children.Count == 0) return fallback;
                WeakGameEntity child = children[0];
                MatrixFrame f = child.GetGlobalFrame();
                return new WorldFrame(f.rotation, new WorldPosition(e.Scene, f.origin));
            }
            MatrixFrame own = e.GetGlobalFrame();
            WorldFrame middle = Frame("middle_pos", new WorldFrame(own.rotation, new WorldPosition(e.Scene, own.origin)));
            mid.SetValue(gate, middle);
            wait.SetValue(gate, Frame("wait_pos", middle));
            Vec3 after = gate.MiddleFrame.Origin.GetGroundVec3();
            return $"middle ({before.x:F0},{before.y:F0}) -> ({after.x:F0},{after.y:F0}), gate at ({own.origin.x:F0},{own.origin.y:F0})";
        }

        private string ReadyLaddersAndGates(Mission mission)
        {
            var notes = new List<string>();
            foreach (SiegeLadder l in Layer.Objects.OfType<SiegeLadder>())
            {
                try
                {
                    mission.Scene.MarkFacesWithIdAsLadder(l.OnWallNavMeshId, true);
                    notes.Add($"ladder {l.OnWallNavMeshId} marked");
                }
                catch (Exception e)
                {
                    notes.Add($"ladder {l.OnWallNavMeshId}: {e.GetType().Name}");
                }
            }
            var ai = Attackers.TeamAI as TeamAISiegeComponent;
            foreach (CastleGate gate in new[] { ai?.OuterGate, ai?.InnerGate })
            {
                DestructableComponent d = gate?.GameEntity.GetFirstScriptOfType<DestructableComponent>();
                if (d == null) continue;
                string which = gate == ai.OuterGate ? "outer" : "inner";
                notes.Add(which + " gate frames: " + RefreshGateFrames(gate));
                notes.Add($"{which} gate: destructible {(d.IsDisabled ? "DISABLED -> enabled" : "enabled")}, hp {d.HitPoint:F0}/{d.MaxHitPoint:F0}, " +
                          $"stone only {d.DestroyedByStoneOnly}, gate {(gate.IsDisabled ? "disabled" : "enabled")}");
                if (d.IsDisabled) d.SetEnabled();
            }
            return "ladders and gates: " + string.Join("; ", notes);
        }

        private bool _sizeFixed;

        /// <summary>TacticBreachWalls.DetermineCurrentLanes takes every usable lane only when the army it met at its first
        /// tick (BreachWallsProgressIndicators.InitialUnitCount, the ally count then) was over 100; otherwise it makes a
        /// "shock assault": one lane, every engine dropped (StopUsingAllMachines), the formations merged. Native deploys
        /// everyone before that tick; in place the first few dozen had spawned (round 3, runs 1-4: every assault a
        /// one-lane shock assault, the ladders never manned). The count is set to the army's real size, once.</summary>
        private void FixArmySize(object tactic)
        {
            if (_sizeFixed) return;
            object ind = typeof(TacticBreachWalls).GetField("_indicators", Hidden)?.GetValue(tactic);
            if (ind == null) return;
            _sizeFixed = true;
            FieldInfo count = ind.GetType().GetField("InitialUnitCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            int was = (int)count.GetValue(ind);
            int real = Math.Max(InitialAttackers, Attackers.QuerySystem.AllyUnitCount + Reserve(BattleSideEnum.Attacker));
            if (was > 100 || real <= 100) return;
            count.SetValue(ind, real);
            FieldInfo shock = typeof(TacticBreachWalls).GetField("_isShockAssault", Hidden);
            bool wasShock = (bool)shock.GetValue(tactic);
            shock.SetValue(tactic, false);
            typeof(TacticComponent).GetField("IsTacticReapplyNeeded", Hidden)?.SetValue(tactic, true);
            Event($"breach tactic's army size {was} -> {real} (shock assault {wasShock} -> off): every usable lane");
        }

        private void SplitIntoLanes()
        {
            if (_time < _splitAt || Outcome != Result.Undecided || _splits >= 3) return;
            _splitAt = _time + 5f;
            try
            {
                object tactic = typeof(TeamAIComponent).GetField("_currentTactic", Hidden)?.GetValue(Attackers.TeamAI);
                if (!(tactic is TacticBreachWalls)) return;
                FixArmySize(tactic);
                var lanes = typeof(TacticBreachWalls).GetMethod("DetermineCurrentLanes", Hidden)?.Invoke(tactic, null) as System.Collections.ICollection;
                int laneCount = lanes?.Count ?? 0;
                Func<Formation, bool> infantry = f => f.QuerySystem.IsInfantryFormation;
                var before = Attackers.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0 && infantry(f)).ToList();
                if (laneCount < 2 || before.Count >= laneCount || before.Sum(f => f.CountOfUnits) < 4 * laneCount) return;
                _splits++;
                typeof(TacticComponent).GetMethod("SplitFormationClassIntoGivenNumber", Hidden).Invoke(tactic, new object[] { infantry, laneCount });
                typeof(TacticComponent).GetField("IsTacticReapplyNeeded", Hidden)?.SetValue(tactic, true);
                var after = Attackers.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0 && infantry(f)).ToList();
                Event($"attacker infantry split for {laneCount} lanes: [{string.Join(",", before.Select(f => f.FormationIndex + ":" + f.CountOfUnits))}] -> " +
                      $"[{string.Join(",", after.Select(f => f.FormationIndex + ":" + f.CountOfUnits))}]");
            }
            catch (Exception e)
            {
                _splitAt = float.MaxValue;
                Event($"attacker infantry split failed: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
            }
        }

        // The gates' door colliders follow the doors (native CastleGate.OnTick -> UpdateDoorBodies, which never runs for
        // the world's gates: spawned into the running mission). NativeSettlementLoader.SwingGate places them once, as the
        // closing animation starts -- the open pose: the user walked through town_EN1's closed inner gate, and the
        // attackers' blows at it met nothing (inner gate blows: none; user's siege, build 32).
        private static readonly MethodInfo UpdateDoorBodies = typeof(CastleGate).GetMethod("UpdateDoorBodies", Hidden);
        private static readonly FieldInfo AttackOnlyColliders = typeof(CastleGate).GetField("_attackOnlyDoorColliders", Hidden);
        private float _nextDoorBodies;
        private bool _doorBodiesLogged;

        private void FollowGateDoors()
        {
            if (_time < _nextDoorBodies || UpdateDoorBodies == null) return;
            _nextDoorBodies = _time + 0.5f;
            var ai = Attackers.TeamAI as TeamAISiegeComponent;
            foreach (CastleGate gate in new[] { ai?.OuterGate, ai?.InnerGate })
            {
                if (gate == null || gate.IsDestroyed) continue;
                try { UpdateDoorBodies.Invoke(gate, new object[] { true }); }
                catch (Exception e)
                {
                    UpdateDoorBodiesFailed = $"{(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}";
                    _nextDoorBodies = float.MaxValue;
                    Event("gate door colliders not updated: " + UpdateDoorBodiesFailed);
                    return;
                }
            }
            if (_doorBodiesLogged || _time < 3f) return;
            _doorBodiesLogged = true;
            Event("gate door colliders follow the doors: " + string.Join("; ", new[] { ai?.OuterGate, ai?.InnerGate }.Where(g => g != null).Select(g =>
            {
                var cols = AttackOnlyColliders?.GetValue(g) as System.Collections.IEnumerable;
                string at = cols == null ? "?" : string.Join(" ", cols.Cast<object>().OfType<GameEntity>().Select(c => $"({c.GlobalPosition.x:F1},{c.GlobalPosition.y:F1},{c.GlobalPosition.z:F1}){(c.HasPhysicsBody() ? "" : " NO BODY")}"));
                return $"{(g == ai.OuterGate ? "outer" : "inner")} {g.State} at ({g.GameEntity.GlobalPosition.x:F1},{g.GameEntity.GlobalPosition.y:F1}): door colliders {at}";
            })));
        }

        public static string UpdateDoorBodiesFailed { get; private set; }

        private readonly GateBreaker _gateBreaker = new GateBreaker();

        public void Tick(Mission mission, float dt)
        {
            _time += dt;
            FollowGateDoors();
            Ladders?.Tick(dt, _time);
            Breach.BreachPoints.Tick(mission, Layer);
            if (!Settled && Outcome == Result.DefendersPulledBack) TickPullBack();
            var ai = Attackers.TeamAI as TeamAISiegeComponent;
            foreach (CastleGate gate in new[] { ai?.OuterGate, ai?.InnerGate })
            {
                if (gate == null || _gatesOpened.Contains(gate)) continue;
                if (!_gateFaces.ContainsKey(gate)) _gateFaces[gate] = PassageFaceId(mission, gate);
                if (!gate.IsDestroyed && !gate.IsGateOpen) continue;
                _gatesOpened.Add(gate);
                int id = _gateFaces[gate];
                int n = id > 0 ? mission.Scene.SetAbilityOfFacesWithId(id, true) : 0;
                Event($"{(gate == ai.OuterGate ? "outer" : "inner")} gate {(gate.IsDestroyed ? "broken" : "opened")}: passage face id {id} enabled ({n} faces)");
            }
            if ((_slow += dt) < 1f) return;
            SplitIntoLanes();
            float step = _slow;
            _slow = 0f;
            _gateBreaker.Tick(mission, Attackers, Event);
            Rout(step);
            if (TeamAISiegeComponent.SiegeLanes != null)
            {
                foreach (SiegeLane lane in TeamAISiegeComponent.SiegeLanes)
                {
                    string state = $"{lane.LaneState}{(lane.IsBreach ? " (breach)" : "")}{(lane.IsOpen ? " open" : "")}";
                    if (_laneStates.TryGetValue(lane, out string was) && was == state) continue;
                    if (was != null) Event($"lane {lane.LaneSide}: {was} -> {state}");
                    _laneStates[lane] = state;
                }
            }
            Decide(mission);
        }

        private static int PassageFaceId(Mission mission, CastleGate gate)
        {
            // The gate's middle frame stands in its passage; the entity origin too. First face id found that is not 0.
            foreach (Vec3 p in new[] { gate.MiddleFrame.Origin.GetGroundVec3(), gate.GameEntity.GlobalPosition })
            {
                var rec = PathFaceRecord.NullFaceRecord;
                mission.Scene.GetNavMeshFaceIndex(ref rec, p, false);
                if (rec.FaceIndex >= 0 && rec.FaceGroupIndex > 1) return rec.FaceGroupIndex;
            }
            return -1;
        }

        private void SnapshotBehaviors(Formation f)
        {
            try
            {
                if (f.AI == null || BehaviorsField == null) return;
                var list = BehaviorsField.GetValue(f.AI) as List<BehaviorComponent>;
                var special = SpecialBehaviorsField?.GetValue(f.AI) as System.Collections.IList;
                _behaviorsBefore[f] = (list != null ? new List<BehaviorComponent>(list) : null, special?.Cast<object>().ToList(), f.AI.ActiveBehavior);
            }
            catch (Exception e)
            {
                Log.Info($"siege assault: formation {f.FormationIndex}'s behaviours not read: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The tactic's List&lt;Formation&gt; fields that are still null, made empty (its own type and its bases).</summary>
        private static int FillNullFormationLists(TacticComponent tactic)
        {
            int n = 0;
            for (Type ty = tactic.GetType(); ty != null && ty != typeof(object); ty = ty.BaseType)
            {
                foreach (FieldInfo f in ty.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType != typeof(List<Formation>) || f.GetValue(tactic) != null) continue;
                    f.SetValue(tactic, new List<Formation>());
                    n++;
                }
            }
            return n;
        }

        /// <summary>What a siege behaviour's set-up reads: the gates, and the primary siege weapons with no target.</summary>
        private static string SetUpState(TeamAISiegeComponent ai, Formation f)
        {
            try
            {
                if (ai == null) return "no siege team AI";
                int noTarget = ai.PrimarySiegeWeapons?.Count(w => w == null || w.TargetCastlePosition == null) ?? -1;
                return $"side {f.AI?.Side}, outer gate {(ai.OuterGate != null ? ai.OuterGate.DefenseSide.ToString() : "NONE")}, inner gate {(ai.InnerGate != null ? "yes" : "NONE")}, " +
                       $"{ai.PrimarySiegeWeapons?.Count ?? 0} primary weapons ({noTarget} without a target), {ai.WallSegments?.Count() ?? 0} wall segments";
            }
            catch (Exception e)
            {
                return $"state unreadable ({e.GetType().Name})";
            }
        }

        /// <summary>One formation's behaviours as they were before the assault.</summary>
        private void PutBackBehaviors(Formation f)
        {
            if (!_behaviorsBefore.TryGetValue(f, out var was) || f.AI == null) return;
            try
            {
                if (BehaviorsField?.GetValue(f.AI) is List<BehaviorComponent> list && was.Behaviors != null)
                    list.RemoveAll(b => !was.Behaviors.Any(o => ReferenceEquals(o, b)));
                if (!ReferenceEquals(f.AI.ActiveBehavior, was.Active)) ActiveBehaviorField?.SetValue(f.AI, was.Active);
            }
            catch (Exception e)
            {
                Log.Info($"siege assault: formation {f.FormationIndex}'s half-given behaviours not taken back: {e.GetType().Name}: {e.Message}");
            }
        }

        private void RestoreBehaviors()
        {
            int taken = 0, formations = 0;
            foreach (var kv in _behaviorsBefore)
            {
                try
                {
                    FormationAI ai = kv.Key.AI;
                    if (ai == null) continue;
                    int n = 0;
                    // (BehaviorComponent.Equals compares types: by reference.)
                    if (BehaviorsField?.GetValue(ai) is List<BehaviorComponent> list && kv.Value.Behaviors != null)
                        n += list.RemoveAll(b => !kv.Value.Behaviors.Any(o => ReferenceEquals(o, b)));
                    if (SpecialBehaviorsField?.GetValue(ai) is System.Collections.IList special && kv.Value.Special != null)
                    {
                        for (int i = special.Count - 1; i >= 0; i--)
                        {
                            if (kv.Value.Special.Any(o => ReferenceEquals(o, special[i]))) continue;
                            special.RemoveAt(i);
                            n++;
                        }
                    }
                    if (!ReferenceEquals(ai.ActiveBehavior, kv.Value.Active))
                    {
                        try { ai.ActiveBehavior?.OnBehaviorCanceled(); } catch (Exception) { }
                        ActiveBehaviorField?.SetValue(ai, kv.Value.Active);
                    }
                    if (n > 0)
                    {
                        taken += n;
                        formations++;
                    }
                }
                catch (Exception e)
                {
                    Log.Info($"siege assault: formation {kv.Key.FormationIndex}'s behaviours not put back: {e.GetType().Name}: {e.Message}");
                }
            }
            _behaviorsBefore.Clear();
            LastBehaviorRestore = $"{taken} siege behaviours taken off {formations} formations";
            Log.Info($"siege assault: {LastBehaviorRestore}");
        }

        /// <summary>A machine that left the scene (its layer unloaded): its entity, or a standing point's, has no scene.</summary>
        public static bool IsStale(UsableMachine m)
        {
            try
            {
                if (m == null || m.GameEntity == null || m.Scene == null || m.StandingPoints == null) return true;
                foreach (StandingPoint sp in m.StandingPoints)
                {
                    if (sp == null || sp.GameEntity == null || sp.Scene == null) return true;
                }
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static readonly FieldInfo ManagerDetachments = typeof(DetachmentManager).GetField("_detachments", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ManagerData = typeof(DetachmentManager).GetField("_detachmentDataDictionary", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FormationDetachments = typeof(Formation).GetField("_detachments", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Every team's detachments on removed machines (<see cref="IsStale"/>), named; destroyed when asked
        /// (DestroyDetachment, or taken out of the manager's and the formations' lists when a removed machine throws).</summary>
        public static List<string> StaleDetachments(Mission mission, bool destroy)
        {
            var found = new List<string>();
            if (mission?.Teams == null) return found;
            foreach (Team t in mission.Teams.ToList())
            {
                if (t?.DetachmentManager == null) continue;
                foreach (var (d, _) in t.DetachmentManager.Detachments.ToList())
                {
                    if (!(d is UsableMachine m) || !IsStale(m)) continue;
                    found.Add($"{t.Side} {m.GetType().Name}");
                    if (!destroy) continue;
                    try
                    {
                        t.DetachmentManager.DestroyDetachment(d);
                    }
                    catch (Exception)
                    {
                        try
                        {
                            if (ManagerDetachments?.GetValue(t.DetachmentManager) is System.Collections.IList dl)
                            {
                                for (int i = dl.Count - 1; i >= 0; i--)
                                {
                                    if (dl[i] is ValueTuple<IDetachment, DetachmentData> e && ReferenceEquals(e.Item1, d)) dl.RemoveAt(i);
                                }
                            }
                            (ManagerData?.GetValue(t.DetachmentManager) as System.Collections.IDictionary)?.Remove(d);
                            foreach (Formation f in t.FormationsIncludingSpecialAndEmpty)
                            {
                                (FormationDetachments?.GetValue(f) as System.Collections.IList)?.Remove(d);
                            }
                        }
                        catch (Exception e2)
                        {
                            Log.Info($"siege assault: a removed {m.GetType().Name}'s detachment not dropped: {e2.GetType().Name}: {e2.Message}");
                        }
                    }
                }
            }
            return found;
        }

        private static readonly PropertyInfo TeamAIProperty = typeof(Team).GetProperty("TeamAI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        /// <summary>The assault is over: the siege team AI comes off the open world's teams (they had none: the open world
        /// is no battle mission), their formations go back to who controlled them, the behaviours added for the assault
        /// leave the mission, the sally-out entities and tower merlons come back. The layer stays (the caller unloads it
        /// when the siege ends).</summary>
        public void End(Mission mission)
        {
            if (_added.Exists(x => x is SiegeAmmoSupply)) Log.Info("siege assault: " + SiegeAmmoSupply.Report());
            SiegeScope.ClearInside();
            LadderFaceGate.LaddersDue = false;
            _gateBreaker.End();
            if (Current == this) Current = null;
            SiegePatches.ClearGateHits();
            foreach (Team t in new[] { Attackers, Defenders })
            {
                // The siege machines' detachments go with the assault: the team's DetachmentManager keeps them otherwise,
                // and once the layer is unloaded (or loaded anew for the next assault) its tick reaches a removed machine's
                // standing points -- NullReferenceException in UsableMachine.GetExactCostOfAgentAtSlot, the game down
                // (sieges round 3, run 2: the second assault after a fall-back).
                try
                {
                    var layerObjects = new HashSet<MissionObject>(Layer.Objects);
                    foreach (var (d, _) in t.DetachmentManager.Detachments.ToList())
                    {
                        if (d is UsableMachine m && (m is SiegeWeapon || layerObjects.Contains(m) || m.GameEntity == null)) t.DetachmentManager.DestroyDetachment(d);
                    }
                    foreach (Formation f in t.FormationsIncludingSpecialAndEmpty) f.DisbandAttackEntityDetachment();
                }
                catch (Exception e)
                {
                    Log.Info($"siege assault: clearing the siege detachments failed: {e.GetType().Name}: {e.Message}");
                }
                try
                {
                    if (t.HasTeamAi) t.ClearTacticOptions();
                    TeamAIProperty?.SetValue(t, _teamAIBefore.TryGetValue(t, out TeamAIComponent before) ? before : null);
                    foreach (Formation f in t.FormationsIncludingSpecialAndEmpty)
                    {
                        if (_aiControlBefore.TryGetValue(f, out bool was)) f.SetControlledByAI(was);
                    }
                }
                catch (Exception e)
                {
                    Log.Info($"siege assault: taking the team AI off failed: {e.GetType().Name}: {e.Message}");
                }
            }
            // The formations' siege behaviours go too. The siege team AI gives a formation its behaviours only when it has
            // no BehaviorCharge yet (TeamAISiegeAttacker.OnUnitAddedToFormationForTheFirstTime), so the next assault kept
            // this one's -- BehaviorUseSiegeMachines / BehaviorAssaultWalls holding the unloaded layer's ladders, which
            // joined them as detachments again: NullReferenceException in UsableMachine.GetExactCostOfAgentAtSlot 1.6 s
            // into the second assault, the game down (round 3, town_V1 after a fall-back).
            RestoreBehaviors();
            mission.MissionTeamAIType = _teamAITypeBefore;
            TeamAISiegeComponent.OnMissionFinalize();
            foreach (MissionBehavior b in _added)
            {
                try { mission.RemoveMissionBehavior(b); } catch (Exception e) { Log.Info($"siege assault: removing {b.GetType().Name} failed: {e.Message}"); }
            }
            _added.Clear();
            foreach (GameEntity e in _hiddenForAssault)
            {
                try
                {
                    e.SetVisibilityExcludeParents(true);
                    e.SetPhysicsState(true, true);
                }
                catch (Exception) { }
            }
            _hiddenForAssault.Clear();
            foreach (SynchedMissionObject o in _merlons)
            {
                try { o.SetVisibleSynched(true, true); } catch (Exception) { }
            }
            _merlons.Clear();
            Log.Info($"siege assault: ended after {_time:F0} s ({Outcome})");
        }
    }
}
