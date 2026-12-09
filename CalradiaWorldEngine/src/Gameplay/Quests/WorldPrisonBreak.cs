using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Interiors;
using CalradiaWorldEngine.Gameplay.Menus;
using SandBox;
using SandBox.CampaignBehaviors;
using SandBox.Missions.AgentBehaviors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using InteriorsApi = CalradiaWorldEngine.Gameplay.Interiors.Interiors;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// The prison break in place (VC4; PrisonBreakCampaignBehavior, SandBoxMissions.OpenPrisonBreakMission,
    /// PrisonBreakMissionController), in the town's or castle's dungeon pocket.
    /// <list type="bullet">
    /// <item><b>The way in:</b> "Stage a prison break" on the dungeon's guards runs the dungeon menu's native option
    /// (NativeMenuAction): the prisoner list, the bribe, the start_prison_break menu over the world, its "Start" calls
    /// the opener, held here.</item>
    /// <item><b>The scene:</b> the dungeon pocket holds the civilian level; the break's own layer (the player's way in,
    /// the prisoner's cell, the guards' patrol areas, the cell door the break level has open) is
    /// native_prisonbreak.tsv (tools/world/prison_break_spots.py), in the pocket's frame.</item>
    /// <item><b>The people</b> are native's: PrisonBreakCampaignBehavior fills the prison (the prisoner, 8 guards of the
    /// owner's culture with maces) as it does when the mission opens; the dungeon's peacetime cast goes. The guards walk
    /// their patrol areas (PatrolAgentBehavior needs the scene's PatrolPoint entities, which the pocket doesn't carry: the
    /// same walk, by scripted positions) and are alarmed by native's alarm AI (CanGetAlarmed, AlarmedBehaviorGroup's
    /// CautiousBehavior and FightBehavior).</item>
    /// <item><b>The controller</b> is a port of PrisonBreakMissionController: talk to the prisoner with no guard alarmed
    /// (phase 2: the guards killed so far are replaced at the reinforcement points, the rest turn cautious, the prisoner
    /// follows and can be told to wait); the alarm held 15 s before you reach the prisoner fails the break
    /// (StealthFailCounterMissionLogic); the way out is the pocket's door, open only with the prisoner within 5 m (or no
    /// guard left) and every guard calm (UpdateDoorPermission). Native's result menus follow: success (the prisoner's
    /// talk, freed), the player knocked out (captured), the prisoner knocked out.</item>
    /// </list>
    /// </summary>
    public sealed class WorldPrisonBreak : MissionLogic
    {
        private sealed class PatrolPoint
        {
            public int Index;
            public Vec3 Local;
            public float Rot, Wait;
        }

        private sealed class PatrolArea
        {
            public int Id;
            public string Group = "";
            public readonly List<PatrolPoint> Points = new List<PatrolPoint>();
        }

        private sealed class SceneData
        {
            public Vec3 Player, Prisoner;
            public float PlayerRot, PrisonerRot;
            public readonly List<PatrolArea> Areas = new List<PatrolArea>();
            public readonly List<(string Prefab, Vec3 Local)> Doors = new List<(string, Vec3)>();
        }

        private sealed class Guard
        {
            public Agent Agent;
            public PatrolArea Area;
            public int Point;
            public float WaitUntil = -1f;
            public bool Scripted;
        }

        private enum Phase { Idle, Loading, Spawning, Find, Escape, Over }

        public static WorldPrisonBreak Instance => Mission.Current?.GetMissionBehavior<WorldPrisonBreak>();

        private static Dictionary<string, SceneData> _scenes;
        public static int Breaks, Successes, Failures;
        public static string LastResult = "";

        private Phase _phase = Phase.Idle;
        private Settlement _settlement;
        private CharacterObject _prisonerChar;
        private SceneData _data;
        private InteriorInfo _pocket;
        private Agent _prisoner;
        private readonly List<Guard> _guards = new List<Guard>();
        private readonly Queue<(LocationCharacter Lc, PatrolArea Area)> _toSpawn = new Queue<(LocationCharacter, PatrolArea)>();
        private readonly List<CharacterObject> _killedInFind = new List<CharacterObject>();
        private readonly List<GameEntity> _openedDoors = new List<GameEntity>();
        private readonly List<LocationCharacter> _claimed = new List<LocationCharacter>();

        public override void OnRemoveBehavior()
        {
            // A load mid-break: the static door lock would otherwise stay set for every interior of the session.
            if (InteriorsApi.ExitHold != null && InteriorsApi.ExitHold.Target == this) InteriorsApi.ExitHold = null;
            foreach (LocationCharacter lc in _claimed) People.SettlementPeople.Claimed.Remove(lc);
            _claimed.Clear();
            base.OnRemoveBehavior();
        }
        private Equipment _ownEquipment;
        private bool _following, _prisonerNear;
        private float _t, _since, _alarmedFor, _endAt = -1f;
        private string _resultMenu;

        public bool Running => _phase != Phase.Idle;
        public bool InEscape => _phase == Phase.Escape;
        public bool Following => _following;
        public Agent Prisoner => _prisoner;
        public IEnumerable<Agent> Guards => _guards.Select(g => g.Agent).Where(a => a != null && a.IsActive());
        public string Where { get; private set; } = "";

        // ---------------------------------------------------------------- data

        private static Dictionary<string, SceneData> Scenes()
        {
            if (_scenes != null) return _scenes;
            _scenes = new Dictionary<string, SceneData>();
            string path = System.IO.Path.Combine(WorldData.Root, "native_prisonbreak.tsv");
            if (!File.Exists(path))
            {
                Log.Info("quests: no native_prisonbreak.tsv (tools/world/prison_break_spots.py) -- prison breaks open their own mission");
                return _scenes;
            }
            var inv = CultureInfo.InvariantCulture;
            float F(string s) => float.Parse(s, inv);
            foreach (string line in File.ReadLines(path))
            {
                string[] f = line.Split('\t');
                if (f.Length < 5) continue;
                if (!_scenes.TryGetValue(f[1], out SceneData d)) _scenes[f[1]] = d = new SceneData();
                switch (f[0])
                {
                    case "P": d.Player = new Vec3(F(f[2]), F(f[3]), F(f[4])); d.PlayerRot = F(f[5]); break;
                    case "R": d.Prisoner = new Vec3(F(f[2]), F(f[3]), F(f[4])); d.PrisonerRot = F(f[5]); break;
                    case "D": d.Doors.Add((f[2], new Vec3(F(f[3]), F(f[4]), F(f[5])))); break;
                    case "G":
                        int id = int.Parse(f[2], inv);
                        PatrolArea a = d.Areas.FirstOrDefault(x => x.Id == id);
                        if (a == null) d.Areas.Add(a = new PatrolArea { Id = id });
                        if (f[4].Length > 0) a.Group = f[4];
                        a.Points.Add(new PatrolPoint { Index = int.Parse(f[3], inv), Local = new Vec3(F(f[5]), F(f[6]), F(f[7])), Rot = F(f[8]), Wait = F(f[9]) });
                        break;
                }
            }
            foreach (SceneData d in _scenes.Values)
                foreach (PatrolArea a in d.Areas) a.Points.Sort((x, y) => x.Index.CompareTo(y.Index));
            Log.Info($"quests: prison-break layers of {_scenes.Count} dungeon scenes");
            return _scenes;
        }

        private Vec3 World(Vec3 local) => _pocket.Pocket.TransformToParent(local);

        /// <summary>A scene-local z rotation as a world facing (the pocket may be turned).</summary>
        private Vec2 Facing(float rot) => _pocket.Pocket.rotation.TransformToParent(new Vec3((float)-Math.Sin(rot), (float)Math.Cos(rot), 0f)).AsVec2.Normalized();

        // ---------------------------------------------------------------- the opener

        internal static bool PrisonBreakPrefix(string scene, Location location, CharacterObject prisonerCharacter, ref IMission __result)
        {
            WorldPrisonBreak w = Instance;
            if (w == null) return true;   // (QuestScenes' prefix: in the open world, not re-entered)
            try
            {
                if (!w.Begin(scene, location, prisonerCharacter)) return true;
                __result = Mission.Current;
                return false;
            }
            catch (Exception e)
            {
                Log.Info($"quests: the prison break in place failed to start, let through: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                return true;
            }
        }

        private bool Begin(string scene, Location location, CharacterObject prisoner)
        {
            Settlement s = Settlement.CurrentSettlement;
            if (Running || prisoner == null || s == null || Agent.Main == null || Settlements.SettlementPresence.Instance?.Inside != s)
            {
                Log.Info("quests: OpenPrisonBreakMission let through (no visit to hold it in, or one is running)");
                return false;
            }
            if (!Scenes().TryGetValue(scene ?? "", out SceneData d) || d.Player == Vec3.Zero || InteriorsApi.DoorFrame(s.StringId, "prison") == null)
            {
                Log.Info($"quests: OpenPrisonBreakMission({scene}) let through (no dungeon pocket or no break layer for it)");
                return false;
            }
            // PrisonBreakCampaignBehavior.LocationCharactersAreReadyToSpawn: the prison emptied, the prisoner and 8 guards.
            PrisonBreakCampaignBehavior b = Campaign.Current.GetCampaignBehavior<PrisonBreakCampaignBehavior>();
            MethodInfo fill = typeof(PrisonBreakCampaignBehavior).GetMethod("LocationCharactersAreReadyToSpawn", BindingFlags.Instance | BindingFlags.NonPublic);
            if (b == null || fill == null) return false;
            fill.Invoke(b, new object[] { new Dictionary<string, int>() });
            Location prison = s.LocationComplex.GetLocationWithId("prison");
            _claimed.Clear();
            _claimed.AddRange(prison.GetCharacterList());
            foreach (LocationCharacter lc in _claimed) People.SettlementPeople.Claimed.Add(lc);
            _settlement = s;
            _prisonerChar = prisoner;
            _data = d;
            _guards.Clear();
            _toSpawn.Clear();
            _killedInFind.Clear();
            _prisoner = null;
            _following = _prisonerNear = false;
            _alarmedFor = 0f;
            _resultMenu = null;
            _endAt = -1f;
            _since = _t;
            _phase = Phase.Loading;
            Breaks++;
            Where = $"{s.Name}'s dungeon ({scene})";
            EnterResult r = InteriorsApi.Enter(s.StringId, "prison");
            InteriorsApi.ExitHold = ExitHold;
            Log.Info($"quests: prison break in place -- {prisoner.Name} in {Where}, {_claimed.Count} characters ({r})");
            return true;
        }

        // ---------------------------------------------------------------- tick

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_phase == Phase.Idle) return;
            try
            {
                switch (_phase)
                {
                    case Phase.Loading:
                        InteriorInfo cur = InteriorsApi.Current;
                        if (cur != null && cur.SettlementId == _settlement.StringId && cur.LocationId == "prison") Start(cur);
                        else if (_t - _since > 60f) End("settlement_prison_break_fail_prisoner_unconscious", "the dungeon did not load in 60 s");
                        break;
                    case Phase.Spawning:
                        if (_toSpawn.Count > 0) SpawnGuard(_toSpawn.Dequeue());   // one a frame: each one's alarm AI scans the scene
                        else
                        {
                            _phase = Phase.Find;
                            TextObject t = new TextObject("{=QYFuj7H7}Find and talk to {PRISONER_NAME}, Do not alert the guards!");
                            t.SetTextVariable("PRISONER_NAME", _prisonerChar.Name);
                            MBInformationManager.AddQuickInformation(t);
                        }
                        break;
                    case Phase.Find:
                    case Phase.Escape:
                        if (_toSpawn.Count > 0) SpawnGuard(_toSpawn.Dequeue());
                        Patrol(dt);
                        if (_phase == Phase.Find)
                        {
                            // StealthFailCounterMissionLogic: the guards alarmed for 15 s in stealth fails the break.
                            bool alarmed = Guards.Any(a => a.IsAlarmed());
                            if (alarmed && _alarmedFor == 0f) MBInformationManager.AddQuickInformation(new TextObject("{=!}The guards are alerted!"));
                            _alarmedFor = alarmed ? _alarmedFor + dt : 0f;
                            if (_alarmedFor >= 15f) End("settlement_prison_break_fail_player_unconscious", "the guards raised the alarm");
                        }
                        if (_phase != Phase.Over && (InteriorsApi.Current == null || InteriorsApi.Current.LocationId != "prison"))
                        {
                            // Out through the door (ExitHold let it): with the prisoner -- or nobody left to stop you. (The
                            // prisoner's nearness as it was inside: the exit has put the player in the street.)
                            End(_phase == Phase.Escape && (_prisonerNear || !Guards.Any()) ? "settlement_prison_break_success" : "settlement_prison_break_fail_prisoner_unconscious",
                                "out of the dungeon");
                        }
                        else if (_phase == Phase.Escape)
                        {
                            CheckPrisonerSwitchToAlarmState();
                            _prisonerNear = _prisoner != null && _prisoner.IsActive() && Agent.Main != null && _prisoner.Position.DistanceSquared(Agent.Main.Position) < 25f;
                        }
                        break;
                    case Phase.Over:
                        if (_endAt > 0f && _t > _endAt) Finish();
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Info($"quests: prison break tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                if (_phase != Phase.Over) End("settlement_prison_break_fail_prisoner_unconscious", "an error");
            }
        }

        private void Start(InteriorInfo pocket)
        {
            _pocket = pocket;
            Agent me = Agent.Main;
            // The break level's open cell door: the pocket's closed copy goes.
            List<GameEntity> all = Arena.ArenaPocket.Entities(pocket).ToList();
            foreach ((string prefab, Vec3 local) in _data.Doors)
            {
                Vec3 at = World(local);
                GameEntity e = all.Where(x => x.Name == prefab).OrderBy(x => x.GlobalPosition.DistanceSquared(at)).FirstOrDefault();
                if (e == null || e.GlobalPosition.DistanceSquared(at) > 2.5f * 2.5f) continue;
                e.SetVisibilityExcludeParents(false);
                try { e.SetPhysicsState(false, true); } catch (Exception) { }
                _openedDoors.Add(e);
            }
            // sp_prison_break; the stealth outfit (Hero.StealthEquipment) and dark clothes, as native dresses the player.
            Vec3 spawn = Ground(World(_data.Player));
            me.TeleportToPosition(spawn);
            Vec2 face = Facing(_data.PlayerRot);
            me.LookDirection = new Vec3(face.x, face.y, 0f);
            try
            {
                _ownEquipment = me.SpawnEquipment.Clone();
                Equipment stealth = Hero.MainHero.StealthEquipment;
                if (stealth != null && !stealth.IsEmpty()) { me.UpdateSpawnEquipmentAndRefreshVisuals(stealth); Combat.AgentLodGuard.MarkRebuilt(me); }   // (no LOD forcing while his visuals rebuild)
                me.SetClothingColor1(4279111698u);
                me.SetClothingColor2(4279111698u);
            }
            catch (Exception e) { Log.Info($"quests: the stealth outfit failed: {e.Message}"); }
            // The prisoner, in the cell.
            LocationCharacter plc = _claimed.FirstOrDefault(x => x.Character == _prisonerChar);
            if (plc != null) _prisoner = SpawnPrisoner(plc);
            // The guards: one to each stealth_agent patrol area (the spawn group), in turn.
            var areas = _data.Areas.Where(a => a.Group == "stealth_agent").OrderBy(_ => MBRandom.RandomFloat).ToList();
            int k = 0;
            foreach (LocationCharacter g in _claimed.Where(x => x.Character != _prisonerChar))
            {
                _toSpawn.Enqueue((g, areas.Count > 0 ? areas[k++ % areas.Count] : null));
            }
            _phase = Phase.Spawning;
            Log.Info($"quests: prison break -- in {Where}: {_openedDoors.Count} cell doors opened, prisoner {(_prisoner != null ? "in the cell" : "MISSING")}, {_toSpawn.Count} guards to place in {areas.Count} areas");
        }

        private Vec3 Ground(Vec3 at)
        {
            WorldPosition wp = new WorldPosition(Mission.Scene, at + new Vec3(0f, 0f, 0.5f));
            float z = wp.GetNavMeshZ();
            return float.IsNaN(z) || Math.Abs(z - at.z) > 2f ? at : new Vec3(at.x, at.y, z);
        }

        private Agent SpawnLc(LocationCharacter lc, Vec3 at, float rot, Team team)
        {
            Vec2 dir = Facing(rot);
            (uint c1, uint c2) = SandBox.Missions.MissionLogics.MissionAgentHandler.GetAgentSettlementColors(lc);
            AgentBuildData data = new AgentBuildData(lc.AgentData).Team(team).InitialPosition(in at).InitialDirection(in dir)
                .ClothingColor1(c1).ClothingColor2(c2).CivilianEquipment(lc.UseCivilianEquipment).NoHorses(true);
            Agent a = Mission.SpawnAgent(data);
            if (!string.IsNullOrEmpty(lc.ActionSetCode))
            {
                AnimationSystemData anim = data.AgentMonster.FillAnimationSystemData(MBGlobals.GetActionSet(lc.ActionSetCode), lc.Character.GetStepSize(), false);
                a.SetActionSet(ref anim);
            }
            QuestScenes.GiveNavigator(a, lc);
            lc.AfterAgentCreated?.Invoke(a);
            return a;
        }

        /// <summary>PreparePrisonAgent: full health, no alarm AI, the cheapest civilian one-hander, crouched, no team.</summary>
        private Agent SpawnPrisoner(LocationCharacter lc)
        {
            Agent a = SpawnLc(lc, Ground(World(_data.Prisoner)), _data.PrisonerRot, Team.Invalid);
            a.Health = a.HealthLimit;
            a.Defensiveness = 2f;
            AgentNavigator nav = a.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
            nav?.GetBehaviorGroup<DailyBehaviorGroup>()?.RemoveBehavior<WalkingBehavior>();
            nav?.RemoveBehaviorGroup<AlarmedBehaviorGroup>();
            if (nav != null) nav.SpecialTargetTag = "sp_prison_break_prisoner";
            try
            {
                ItemObject item = TaleWorlds.CampaignSystem.Extensions.Items.All.Where(x => x.IsCraftedWeapon && x.Type == ItemObject.ItemTypeEnum.OneHandedWeapon && x.WeaponComponent.GetItemType() == ItemObject.ItemTypeEnum.OneHandedWeapon && x.IsCivilian)
                    .OrderBy(x => x.Value).FirstOrDefault();
                if (item != null)
                {
                    var weapon = new MissionWeapon(item, null, _prisonerChar.HeroObject?.ClanBanner);
                    a.EquipWeaponWithNewEntity(EquipmentIndex.WeaponItemBeginSlot, ref weapon);
                }
            }
            catch (Exception e) { Log.Info($"quests: the prisoner's weapon failed: {e.Message}"); }
            a.SetCrouchMode(true);
            return a;
        }

        private void SpawnGuard((LocationCharacter Lc, PatrolArea Area) g)
        {
            WorldFightHandler fights = WorldFightHandler.Instance;
            fights?.EnsureTeams();
            PatrolPoint first = g.Area?.Points.FirstOrDefault();
            Vec3 at = first != null ? Ground(World(first.Local)) : Ground(World(_data.Player) + new Vec3(MBRandom.RandomFloatRanged(-8f, 8f), MBRandom.RandomFloatRanged(-8f, 8f), 0f));
            try
            {
                Agent a = SpawnLc(g.Lc, at, first?.Rot ?? 0f, fights?.QuestEnemy ?? Mission.PlayerEnemyTeam);
                // StealthAgentBehaviors' patrol needs the scene's PatrolPoint entities: the walk is done in Patrol().
                a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>()?.RemoveBehavior<PatrolAgentBehavior>();
                a.SetAgentFlags(a.GetAgentFlags() | AgentFlag.CanGetAlarmed);   // StealthPatrolPointMissionLogic
                a.SetWatchState(Agent.WatchState.Patrolling);
                a.SetMaximumSpeedLimit(1.05f, false);
                _guards.Add(new Guard { Agent = a, Area = g.Area });
                if (_phase == Phase.Escape)
                {
                    a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<AlarmedBehaviorGroup>()?.AddAlarmFactor(2f, a.GetWorldPosition());
                    a.SetAlarmState(Agent.AIStateFlag.PatrollingCautious);
                }
            }
            catch (Exception e)
            {
                Log.Info($"quests: a prison guard failed to spawn: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>PatrolAgentBehavior's walk: each calm guard goes round its area's points in order, waiting at each.</summary>
        private void Patrol(float dt)
        {
            foreach (Guard g in _guards)
            {
                Agent a = g.Agent;
                if (a == null || !a.IsActive()) continue;
                if (a.IsAlarmed() || a.IsPatrollingCautious())
                {
                    if (g.Scripted) { a.DisableScriptedMovement(); g.Scripted = false; }
                    continue;
                }
                if (g.Area == null || g.Area.Points.Count == 0) continue;
                PatrolPoint p = g.Area.Points[g.Point % g.Area.Points.Count];
                Vec3 at = World(p.Local);
                if (!g.Scripted)
                {
                    WorldPosition wp = new WorldPosition(Mission.Scene, at);
                    a.SetScriptedPositionAndDirection(ref wp, Facing(p.Rot).RotationInRadians, false, Agent.AIScriptedFrameFlags.DoNotRun);
                    g.Scripted = true;
                    g.WaitUntil = -1f;
                    continue;
                }
                if (g.Area.Points.Count < 2 || a.Position.AsVec2.DistanceSquared(at.AsVec2) > 1f) continue;
                if (g.WaitUntil < 0f) g.WaitUntil = _t + Math.Max(0.5f, p.Wait);
                else if (_t > g.WaitUntil)
                {
                    g.Point = (g.Point + 1) % g.Area.Points.Count;
                    g.Scripted = false;
                }
            }
        }

        // ---------------------------------------------------------------- the prisoner

        private bool AnyGuardAlarmed => Guards.Any(a => a.IsAlarmed());

        internal bool CanTalkToPrisoner(Agent target) => target != null && target == _prisoner && (_phase == Phase.Find || _phase == Phase.Escape) && !AnyGuardAlarmed;

        /// <summary>PrisonBreakMissionController.OnAgentInteraction.</summary>
        internal void TalkToPrisoner()
        {
            if (_phase == Phase.Find)
            {
                SpawnPhase2Guards();
                SwitchToPhase2();
            }
            SwitchPrisonerFollowingState();
        }

        private void SpawnPhase2Guards()
        {
            PrisonBreakCampaignBehavior b = Campaign.Current.GetCampaignBehavior<PrisonBreakCampaignBehavior>();
            Location prison = _settlement.LocationComplex.GetLocationWithId("prison");
            var points = _data.Areas.Where(a => a.Group == "prison_break_reinforcement_point").OrderBy(_ => MBRandom.RandomFloat).ToList();
            int k = 0;
            foreach (CharacterObject _ in _killedInFind)
            {
                LocationCharacter lc = b.CreatePrisonBreakGuard();
                lc.SpecialTargetTag = "prison_break_reinforcement_point";
                prison.AddCharacter(lc);
                People.SettlementPeople.Claimed.Add(lc);
                _claimed.Add(lc);
                _toSpawn.Enqueue((lc, points.Count > 0 ? points[k++ % points.Count] : null));
            }
            Log.Info($"quests: prison break -- {_killedInFind.Count} guards killed so far: as many come in at the reinforcement points");
        }

        private void SwitchToPhase2()
        {
            _phase = Phase.Escape;
            MBInformationManager.AddQuickInformation(new TextObject("{=ap5pYDR7}Let's get out of here!"), 0, _prisonerChar);
            MBInformationManager.AddQuickInformation(new TextObject("{=S3MaaRQH}Guards know that something is up, be ready to fight!"));
            _prisoner.SetTeam(Mission.PlayerTeam, true);
            DailyBehaviorGroup g = _prisoner.GetComponent<CampaignAgentComponent>().AgentNavigator.GetBehaviorGroup<DailyBehaviorGroup>();
            FollowAgentBehavior follow = g.GetBehavior<FollowAgentBehavior>() ?? g.AddBehavior<FollowAgentBehavior>();
            g.SetScriptedBehavior<FollowAgentBehavior>();
            follow.SetTargetAgent(Agent.Main);
            _prisoner.SetAgentFlags((AgentFlag)((uint)_prisoner.GetAgentFlags() & 0xFFFEFFFFu));
            _prisoner.WieldNextWeapon(Agent.HandIndex.MainHand);
            foreach (Agent a in Guards)
            {
                a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<AlarmedBehaviorGroup>()?.AddAlarmFactor(2f, a.GetWorldPosition());
                a.SetAlarmState(Agent.AIStateFlag.PatrollingCautious);
            }
            Log.Info("quests: prison break -- the prisoner is with you: get out");
        }

        private void SwitchPrisonerFollowingState()
        {
            _following = !_following;
            MBTextManager.SetTextVariable("IS_PRISONER_FOLLOWING", _following ? 1 : 0);
            FollowAgentBehavior follow = _prisoner.GetComponent<CampaignAgentComponent>().AgentNavigator.GetBehaviorGroup<DailyBehaviorGroup>().GetBehavior<FollowAgentBehavior>();
            if (_following)
            {
                _prisoner.SetCrouchMode(false);
                follow?.SetTargetAgent(Agent.Main);
                _prisoner.SetAgentFlags((AgentFlag)((uint)_prisoner.GetAgentFlags() & 0xFFFEFFFFu));
            }
            else
            {
                follow?.SetTargetAgent(null);
                _prisoner.SetCrouchMode(true);
            }
            _prisoner.SetAlarmState(Agent.AIStateFlag.None);
        }

        private void CheckPrisonerSwitchToAlarmState()
        {
            if (_prisoner == null || !_prisoner.IsActive()) return;
            foreach (Agent g in Guards)
            {
                if (_prisoner.Position.DistanceSquared(g.Position) < 3f && g.IsAlarmed())
                {
                    _prisoner.SetAgentFlags(_prisoner.GetAgentFlags() | AgentFlag.CanGetAlarmed);
                    _prisoner.SetAlarmState(Agent.AIStateFlag.Alarmed);
                }
            }
        }

        public override void OnAgentAlarmedStateChanged(Agent agent, Agent.AIStateFlag flag)
        {
            if (agent == _prisoner && _prisoner != null && !_prisoner.IsAlarmed())
                _prisoner.SetAgentFlags((AgentFlag)((uint)_prisoner.GetAgentFlags() & 0xFFFEFFFFu));
        }

        /// <summary>UpdateDoorPermission: the way out opens in phase 2 with the prisoner near (or no guard left), every
        /// guard calm. Else the pocket's door holds, with native's hint.</summary>
        private string ExitHold()
        {
            if (_phase == Phase.Idle || _phase == Phase.Over) return null;
            bool open = _phase == Phase.Escape && (_prisonerNear || !Guards.Any()) && Guards.All(a => a.IsAlarmStateNormal());
            return open ? null : new TextObject("{=1FrwohfQ}Get to the exit with the prisoner to escape.").ToString();
        }

        public override void OnAgentRemoved(Agent affected, Agent affector, AgentState state, KillingBlow blow)
        {
            if (_phase == Phase.Idle || _phase == Phase.Over) return;
            if (affected == _prisoner)
            {
                _prisoner = null;
                End("settlement_prison_break_fail_prisoner_unconscious", "the prisoner is down");
                return;
            }
            Guard g = _guards.FirstOrDefault(x => x.Agent == affected);
            if (g != null)
            {
                if (_phase == Phase.Find && affected.Character is CharacterObject c) _killedInFind.Add(c);
                g.Agent = null;
            }
            if (WorkerMarshal.IsMain(affected)) End("settlement_prison_break_fail_player_unconscious", "the player is down");
        }

        // ---------------------------------------------------------------- the end

        private void End(string menu, string why)
        {
            if (_phase == Phase.Over) return;
            _phase = Phase.Over;
            _resultMenu = menu;
            _endAt = _t + (menu == "settlement_prison_break_success" ? 0.5f : 3f);
            bool ok = menu == "settlement_prison_break_success";
            if (ok) Successes++; else Failures++;
            LastResult = $"{menu} ({why})";
            Log.Info($"quests: prison break over -- {LastResult}");
        }

        private void Finish()
        {
            _endAt = -1f;
            InteriorsApi.ExitHold = null;
            foreach (GameEntity e in _openedDoors)
            {
                try { e.SetVisibilityExcludeParents(true); e.SetPhysicsState(true, true); } catch (Exception) { }
            }
            _openedDoors.Clear();
            foreach (Guard g in _guards) if (g.Agent != null && g.Agent.IsActive()) g.Agent.FadeOut(true, false);
            _guards.Clear();
            _toSpawn.Clear();
            if (_prisoner != null && _prisoner.IsActive()) _prisoner.FadeOut(true, false);
            _prisoner = null;
            Agent me = Agent.Main;
            if (me != null && me.IsActive() && _ownEquipment != null)
            {
                try { me.UpdateSpawnEquipmentAndRefreshVisuals(_ownEquipment); Combat.AgentLodGuard.MarkRebuilt(me); } catch (Exception) { }
            }
            _ownEquipment = null;
            // The break's characters leave the prison (the next visit fills it again).
            Location prison = _settlement?.LocationComplex?.GetLocationWithId("prison");
            foreach (LocationCharacter lc in _claimed)
            {
                People.SettlementPeople.Claimed.Remove(lc);
                if (prison != null && prison.GetCharacterList().Contains(lc)) prison.RemoveLocationCharacter(lc);
            }
            _claimed.Clear();
            if (InteriorsApi.IsInside && InteriorsApi.Current?.LocationId == "prison") InteriorsApi.Exit();
            if (Mission.Mode == MissionMode.Battle) Mission.SetMissionMode(MissionMode.StartUp, false);
            Campaign.Current.GameMenuManager.NextLocation = null;
            Campaign.Current.GameMenuManager.PreviousLocation = null;
            string menu = _resultMenu;
            _phase = Phase.Idle;
            try
            {
                if (menu != null) GameMenu.SwitchToMenu(menu);
            }
            catch (Exception e) { Log.Info($"quests: the prison break's result menu failed: {e.GetType().Name}: {e.Message}"); }
            Log.Info($"quests: prison break done -- menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
        }

        /// <summary>Tests: the escape's end without walking it (in phase 2, the prisoner by the player).</summary>
        internal void TestEscape()
        {
            if (_phase != Phase.Escape || Agent.Main == null) return;
            if (_prisoner != null) _prisoner.TeleportToPosition(Agent.Main.Position + new Vec3(1f, 0f, 0f));
            _prisonerNear = true;
            foreach (Agent a in Guards.ToList()) a.SetAlarmState(Agent.AIStateFlag.None);
            InteriorsApi.Exit();
        }

        // ---------------------------------------------------------------- interactions

        internal static void Hook()
        {
            InteractionHub.RegisterFirst(new PrisonerHandler());
            InteractionHub.RegisterFirst(new StageHandler());
        }

        /// <summary>"Talk" to the prisoner (native: str_ui_prison_break_prisoner_greeting, then str_ui_prison_break).</summary>
        private sealed class PrisonerHandler : IInteractionHandler
        {
            public string Id => "prisonbreak";

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                WorldPrisonBreak w = Instance;
                verb = w != null && w._phase == Phase.Escape ? GameTexts.FindText("str_ui_prison_break") : GameTexts.FindText("str_ui_prison_break_prisoner_greeting");
                return w != null && target is Agent a && w.CanTalkToPrisoner(a);
            }

            public bool Interact(Agent player, IFocusable target)
            {
                WorldPrisonBreak w = Instance;
                if (w == null || !(target is Agent a) || !w.CanTalkToPrisoner(a)) return false;
                w.TalkToPrisoner();
                return true;
            }
        }

        /// <summary>The dungeon menu's "Stage a prison break", on the dungeon's guards.</summary>
        private sealed class StageHandler : IInteractionHandler
        {
            public string Id => "stageprisonbreak";

            public static string DungeonMenu(Settlement s) => s == null ? null : s.IsTown ? "town_keep_dungeon" : s.IsCastle ? "castle_dungeon" : null;

            public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
            {
                verb = new TextObject("{=lc0YIqby}Stage a prison break");
                WorldPrisonBreak w = Instance;
                if (w == null || w.Running || !(target is Agent a) || a == player || !a.IsActive()) return false;
                if (Mission.Current.Mode == MissionMode.Battle || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
                InteriorInfo inside = InteriorsApi.Current;
                if (inside == null || inside.LocationId != "prison") return false;
                People.SettlementPeople.Person p = People.SettlementPeople.Instance?.Of(a);
                var c = p?.Character?.Character as CharacterObject;
                if (c == null || !(c.Occupation == Occupation.Guard || c.Occupation == Occupation.PrisonGuard || c.Occupation == Occupation.Soldier)) return false;
                string menu = DungeonMenu(Settlement.CurrentSettlement);
                return menu != null && Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext) && NativeMenuAction.Available(menu, "town_prison_break");
            }

            public bool Interact(Agent player, IFocusable target) => NativeMenuAction.Run(DungeonMenu(Settlement.CurrentSettlement), "town_prison_break");
        }
    }
}
