using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Logic;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;
using MathF = TaleWorlds.Library.MathF;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// The siege camp, physically (siege_camp_visible; WISHLIST_SOCIETY_WAR 8 "The camp, physically", SIEGE_WISHLIST_PLAN
    /// C2/C3). The campaign runs the camp (preparations, bombardment, hunger, SiegeAttrition's fever and night desertion);
    /// on the map it is an icon (map_icon_siege_camp_1..5 by progress). In the world, within <see cref="ShowRange"/> of the
    /// player, every besieged settlement gets its besiegers' camp out of bowshot (its centre <see cref="CampOut"/> m
    /// beyond the walls, towards where the besieging host stands on the map, else out from the gate), from native props:
    /// <list type="bullet">
    /// <item>the besieging leader's culture's tents (PlayerCamp.TentsOf; a bivouac for Nords), one per 12 men (at most
    ///   <see cref="MaxTents"/>), fires one per 40 men with a cooking pot, bedrolls, the stores (crates, sack heaps) by the
    ///   leader's tent, torches at the edge;</item>
    /// <item>the sick lines: bedrolls in rows beside the camp, one per 4 wounded men of the besieging parties (at most
    ///   <see cref="MaxSickBeds"/>), redone as the count changes;</item>
    /// <item>the siege works (siege_camp_works; G2 inventory S-8c, the besiegers dig and build), staged with
    ///   SiegePreparations.Progress at 25/50/75/100 %: a line of native siege barricades between the camp and the walls,
    ///   facing them, with the trench's earth behind, a quarter of it per stage; an engine yard with a scaffold per engine
    ///   being built (by its construction progress); and men digging and cutting timber there by day while work
    ///   remains.</item>
    /// </list>
    /// Props go in and out at most <see cref="PerFrame"/> a frame (as PlayerCamp); a camp goes when its siege ends or the
    /// player is beyond <see cref="HideRange"/>. Ground under 14 degrees only; nothing is placed inside the walls.
    /// </summary>
    public sealed class SiegeCampVisible : MissionLogic
    {
        private const float ShowRange = 1400f, HideRange = 1800f, CampOut = 170f;
        private const int PerFrame = 20, MaxTents = 40, MaxFires = 14, MaxSickBeds = 36, Works = 12;
        private const float MaxSlope = 14f;

        private sealed class SiegeCamp
        {
            public string Id;
            public Vec2 Centre, Out, Side;
            public string[] Tents;
            public readonly List<GameEntity> Base = new List<GameEntity>(), Sick = new List<GameEntity>(), WorksPlaced = new List<GameEntity>(), Yard = new List<GameEntity>();
            public int Stage = -1, SickBeds = -1;
            public string YardKey = "";
            public readonly List<Worker> Workers = new List<Worker>();
            // R-136 (siege_works_engines): the yard by engine, each re-dressed alone when its stage changes, out of view.
            public readonly List<YardEngine> Engines = new List<YardEngine>();
            public string EnginesKey = "";
            // R-136 (siege_works_barricades): the front's pieces raised so far, and those waiting to be raised out of view.
            public int FrontStage = -1;
            public readonly List<GameEntity> Front = new List<GameEntity>();
            public readonly List<(string Prefab, Vec2 At, float Yaw)> FrontPending = new List<(string, Vec2, float)>();
            public float NextShout;
        }

        /// <summary>An engine's place in the shaped yard (siege_works_engines): where it stands, its stage now and the stage its
        /// props show.</summary>
        private sealed class YardEngine
        {
            public string Id, Finished;
            public SiegeWorksPlan.Shape Shape;
            public Vec2 At, Fwd, Right;
            public int Want, Shown = -1;
            public readonly List<GameEntity> Props = new List<GameEntity>();
        }

        /// <summary>A man at work in the camp by day: the native work spot (its AnimationPoint) and when he was set on it.</summary>
        private sealed class Worker
        {
            public Agent Agent;
            public GameEntity Spot;
            public float Since, GoneSince = -1f;
            public bool Fallback;
            public string Key = "", Loop = "", Foley;
            public SoundEvent Sound;
        }

        private readonly Dictionary<string, SiegeCamp> _camps = new Dictionary<string, SiegeCamp>();
        private readonly Queue<(SiegeCamp SiegeCamp, List<GameEntity> Into, string Prefab, MatrixFrame Frame, int Dress)> _toPlace = new Queue<(SiegeCamp, List<GameEntity>, string, MatrixFrame, int)>();
        private readonly Queue<GameEntity> _toRemove = new Queue<GameEntity>();
        private float _scan;

        public int Camps => _camps.Count;

        /// <summary>The camp at a settlement as the tests read it (R-136 test words): the works stage, each engine's stage
        /// shown and wanted, the men by task, the sounds on, the props placed and waiting. Null with no camp there.</summary>
        public string Report(string settlementId)
        {
            if (!_camps.TryGetValue(settlementId, out SiegeCamp c)) return null;
            int sounds = c.Workers.Count(w => w.Sound != null);
            return $"works {c.Stage}/4, front {c.FrontStage} ({c.Front.Count} up, {c.FrontPending.Count} waiting); engines " +
                   (c.Engines.Count == 0 ? "(old yard)" : string.Join(", ", c.Engines.Select(y => $"{y.Id}:{y.Shape} {y.Shown}/{y.Want}"))) +
                   $"; {c.Workers.Count} men [{string.Join(" ", c.Workers.Select(w => w.Key.Length > 0 ? w.Key : "old"))}]; {sounds} work sounds; " +
                   $"props {c.Base.Count + c.Sick.Count + c.WorksPlaced.Count + c.Yard.Count + c.Front.Count + c.Engines.Sum(y => y.Props.Count)}, {_toPlace.Count} queued";
        }

        /// <summary>Where to stand to see a camp's engine yard (35 m behind it, towards the camp) and the yard's middle.</summary>
        public bool YardView(string settlementId, out Vec2 stand, out Vec2 yard)
        {
            stand = yard = Vec2.Invalid;
            if (!_camps.TryGetValue(settlementId, out SiegeCamp c)) return false;
            yard = c.Centre - c.Out * (CampOut * 0.3f);
            stand = yard + c.Out * 35f + c.Side * 12f;
            return true;
        }
        public int Props => _camps.Values.Sum(c => c.Base.Count + c.Sick.Count + c.WorksPlaced.Count + c.Yard.Count + c.Front.Count + c.Engines.Sum(y => y.Props.Count));

        public override void OnMissionTick(float dt)
        {
            for (int i = 0; i < PerFrame && _toRemove.Count > 0; i++)
            {
                GameEntity e = _toRemove.Dequeue();
                World.ProbeTiles.Unplace(e);
                try { e?.Remove(0); } catch (Exception) { }
            }
            for (int i = 0; i < PerFrame && _toPlace.Count > 0; i++)
            {
                var (camp, into, prefab, frame, dress) = _toPlace.Dequeue();
                if (!_camps.ContainsKey(camp.Id)) continue;   // the camp went while its props queued
                try
                {
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, frame, dress != Bare);
                    if (e != null && dress == Bare) Inert(e);
                    else if (e != null && dress >= 0) ScaffoldAt(e, dress);
                    if (e != null) { into.Add(e); World.ProbeTiles.Place(e, prefab); }
                }
                catch (Exception ex) { Log.Info($"siege camp: {prefab} not placed: {ex.Message}"); }
            }
            if ((_scan -= dt) > 0f) return;
            _scan = 5f;
            if (!BattleSettings.SiegeCampVisible || Campaign.Current == null) return;
            try { Scan(); }
            catch (Exception e)
            {
                Log.Info($"siege camp: {e.GetType().Name}: {e.Message}");
                _scan = 30f;
            }
        }

        private void Scan()
        {
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            Agent me = Mission.MainAgent;
            if (loader == null || me == null) return;
            Vec2 at = me.Position.AsVec2;
            foreach (string id in _camps.Keys.ToList())
            {
                CampaignSettlement s = CampaignSettlement.Find(id);
                SiegeCamp c = _camps[id];
                if (s != null && s.IsUnderSiege && (c.Centre - at).Length < HideRange) continue;
                Strike(c, s == null || !s.IsUnderSiege ? "the siege is over" : "the player is far away");
            }
            foreach (CampaignSettlement s in CampaignSettlement.All)
            {
                if (s == null || !s.IsUnderSiege || !s.IsFortification) continue;
                SiegeEvent siege = s.SiegeEvent;
                BesiegerCamp bc = siege?.BesiegerCamp;
                if (bc?.LeaderParty == null) continue;
                Vec2 centre = loader.Centre(s.StringId);
                if (!centre.IsValid || (centre - at).Length > ShowRange + loader.RadiusOf(s.StringId)) continue;
                if (!_camps.TryGetValue(s.StringId, out SiegeCamp camp)) camp = Pitch(s, bc, centre, loader.RadiusOf(s.StringId));
                if (camp == null) continue;
                if (BattleSettings.SiegeCampWorks)
                {
                    Stage(camp, bc);
                    if (BattleSettings.SiegeWorksBarricades) Front(camp);
                    if (BattleSettings.SiegeWorksEngines) ShapedYard(camp, bc);
                    else EngineYard(camp, bc);
                    if (BattleSettings.SiegeWorksEngines || BattleSettings.SiegeWorksBarricades) Crews(camp, bc);
                    else Workers(camp, bc);
                    if (BattleSettings.SiegeWorksSound) Sounds(camp, me);
                }
                SickLines(camp, bc);
            }
        }

        private SiegeCamp Pitch(CampaignSettlement s, BesiegerCamp bc, Vec2 centre, float radius)
        {
            Vec2 host = LivingWorld.MapToScene(bc.LeaderParty.Position.ToVec2());
            Vec2 dir = host - centre;
            if (dir.LengthSquared < 25f)
            {
                var sp = Settlements.SettlementPresence.Instance;
                if (sp == null || !sp.GateOf(s, out Vec2 c0, out Vec2 gate) || (gate - c0).LengthSquared < 1f) return null;
                dir = gate - c0;
            }
            dir = dir.Normalized();
            var camp = new SiegeCamp
            {
                Id = s.StringId,
                Out = dir,
                Side = new Vec2(-dir.y, dir.x),
                Centre = centre + dir * (Math.Max(radius, 60f) + CampOut),
                Tents = Gameplay.Camp.PlayerCamp.TentsOf(bc.LeaderParty.LeaderHero?.Culture?.StringId ?? bc.LeaderParty.MapFaction?.Culture?.StringId),
            };
            _camps[s.StringId] = camp;
            int men = Men(bc);
            var rng = new Random(s.StringId.GetHashCode());
            int tents = camp.Tents.Length == 0 ? 0 : Math.Min(MaxTents, Math.Max(2, men / 12));
            int fires = Math.Min(MaxFires, Math.Max(1, men / 40));
            int placedTents = 0, placedFires = 0;
            var fireAt = new List<Vec2>();
            for (int i = 0; i < fires; i++)
            {
                float a = i * 2.39996f, r = 4f + 5f * MathF.Sqrt(i);
                Vec2 p = camp.Centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                fireAt.Add(p);
                if (Queue(camp, camp.Base, "burning_campfire", p, 0f)) placedFires++;
                if (i % 3 == 0) Queue(camp, camp.Base, "cooking_pot", p + new Vec2(1.2f, 0.4f), 0f);
            }
            for (int i = 0; i < tents; i++)
            {
                float a = i * MathF.TwoPI / tents + (float)rng.NextDouble() * 0.12f;
                float r = 16f + 6f * (i % 4) + (tents > 20 ? 6f : 0f);
                if (Queue(camp, camp.Base, camp.Tents[rng.Next(camp.Tents.Length)], camp.Centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r, a + MathF.PI)) placedTents++;
            }
            int bedrolls = Math.Min(30, Math.Max(0, men / 6 - tents * 2));
            for (int i = 0; i < bedrolls && fireAt.Count > 0; i++)
            {
                Vec2 f = fireAt[i % fireAt.Count];
                float a = (i / fireAt.Count) * 0.9f + (float)rng.NextDouble() * 0.3f;
                Queue(camp, camp.Base, "bed_ground_" + (char)('b' + i % 4), f + new Vec2(MathF.Cos(a), MathF.Sin(a)) * 2.8f, a);
            }
            // The stores, behind the camp (away from the walls), and torches round its edge.
            Vec2 stores = camp.Centre - camp.Out * 10f;
            string[] goods = { "crate_a", "crate_b", "bd_sack_heap_a", "crate_c", "bd_sack_heap_b", "bd_sack_c" };
            for (int i = 0; i < goods.Length; i++) Queue(camp, camp.Base, goods[i], stores + camp.Side * ((i - 2.5f) * 2.2f) + camp.Out * (i % 2) * 1.5f, (float)rng.NextDouble() * MathF.TwoPI);
            for (int i = 0; i < 6; i++)
            {
                float a = i * MathF.TwoPI / 6f;
                Queue(camp, camp.Base, "camp_torch", camp.Centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * 44f, 0f);
            }
            Log.Info($"siege camp: {s.Name}'s besiegers ({bc.LeaderParty.Name}, {men} men) camp at ({camp.Centre.x:F0},{camp.Centre.y:F0}), " +
                     $"{CampOut:F0} m beyond the walls -- {placedTents} tents ({string.Join("/", camp.Tents)}), {placedFires} fires, {bedrolls} bedrolls; {_toPlace.Count} props queued");
            return camp;
        }

        /// <summary>The siege works between the camp and the walls: a quarter of the barricade line per 25 % of the
        /// preparations.</summary>
        private void Stage(SiegeCamp camp, BesiegerCamp bc)
        {
            float p = bc.SiegeEngines?.SiegePreparations?.Progress ?? 0f;
            int stage = Math.Min(4, (int)(p * 4f + 1e-3f));
            if (stage <= camp.Stage) return;
            int from = camp.Stage < 0 ? 0 : camp.Stage * Works / 4, to = stage * Works / 4;
            camp.Stage = stage;
            Vec2 line = camp.Centre + camp.Out * -(CampOut * 0.55f);   // towards the walls
            string[] kinds = { "siege_barricade_a", "siege_barricade_c", "siege_barricade_d", "siege_barricade_e" };
            float facing = MathF.Atan2(-camp.Out.y, -camp.Out.x);
            for (int i = from; i < to; i++)
            {
                float off = (i - (Works - 1) / 2f) * 9f;
                Queue(camp, camp.WorksPlaced, kinds[i % kinds.Length], line + camp.Side * off + camp.Out * ((i % 2) * 2f), facing);
                // The earth thrown up behind it (the trench the diggers cut along the works).
                Queue(camp, camp.WorksPlaced, "dirt_mound_part_" + (char)('a' + i % 3), line + camp.Side * off + camp.Out * (3.5f + (i % 2) * 2f), facing + 0.3f * (i % 3));
            }
            if (to > from) Log.Info($"siege camp: {camp.Id} -- preparations {p:P0}: the works at stage {stage}/4 ({to} barricades)");
        }

        /// <summary>The engine yard (siege_camp_works): one place per engine the camp has deployed, between the camp and the
        /// works -- under construction, a scaffold of native's four building stages (castle_scaffold_a_00..03) by its
        /// Progress with planks and a saw bench; built, the timber left over. Redone when an engine or its stage changes.</summary>
        private void EngineYard(SiegeCamp camp, BesiegerCamp bc)
        {
            var engines = bc.SiegeEngines?.DeployedSiegeEngines?.Where(e => e != null && e.SiegeEngine != null).ToList();
            if (engines == null) return;
            string key = string.Join(";", engines.Select(e => $"{e.SiegeEngine.StringId}:{(e.IsConstructed ? 4 : (int)(e.Progress * 4f))}"));
            if (key == camp.YardKey) return;
            camp.YardKey = key;
            foreach (GameEntity e in camp.Yard) _toRemove.Enqueue(e);
            camp.Yard.Clear();
            Vec2 row = camp.Centre - camp.Out * (CampOut * 0.3f);
            float facing = MathF.Atan2(-camp.Out.y, -camp.Out.x);
            int built = 0, building = 0;
            for (int i = 0; i < engines.Count; i++)
            {
                Vec2 at = row + camp.Side * ((i - (engines.Count - 1) / 2f) * 16f);
                if (engines[i].IsConstructed)
                {
                    Queue(camp, camp.Yard, "lumberjack_wood_heap_1", at + camp.Side * 4f, facing);
                    built++;
                    continue;
                }
                int stage = Math.Max(0, Math.Min(3, (int)(engines[i].Progress * 4f)));
                Queue(camp, camp.Yard, $"castle_scaffold_a_0{stage}", at, facing);
                Queue(camp, camp.Yard, "bd_planks_a", at + camp.Side * 4.5f, facing);
                Queue(camp, camp.Yard, "lumberjack_sawbench", at - camp.Side * 4.5f, facing + MathF.PI / 2f);
                Queue(camp, camp.Yard, "lumberjack_wood_pile", at + camp.Out * 5f, facing);
                building++;
            }
            Log.Info($"siege camp: {camp.Id} -- engine yard: {building} engines being built, {built} ready ({key})");
        }

        /// <summary>Men at work by day while there is work (preparations or an engine unfinished): one per 40 besiegers, at
        /// most 8, each on a native work spot (digging at the works, woodcutting in the yard) whose AnimationPoint plays his
        /// work; its loop is played on him if the point never takes him. Gone at night or when the work is done.</summary>
        private void Workers(SiegeCamp camp, BesiegerCamp bc)
        {
            bool work = !SiegeModule.FightRunning && CampaignTime.Now.IsDayTime && ((bc.SiegeEngines?.SiegePreparations?.Progress ?? 1f) < 1f ||
                        (bc.SiegeEngines?.DeployedSiegeEngines?.Any(e => e != null && !e.IsConstructed) ?? false));
            camp.Workers.RemoveAll(w => !w.Agent.IsActive());
            if (!work)
            {
                if (camp.Workers.Count > 0) DismissWorkers(camp, "the day's work is over");
                return;
            }
            foreach (Worker w in camp.Workers.Where(w => !w.Fallback && w.Agent.CurrentlyUsedGameObject == null && Mission.CurrentTime - w.Since > 6f).ToList())
            {
                string loop = w.Spot?.GetFirstScriptOfType<UsableMachine>()?.StandingPoints?.OfType<SandBox.Objects.AnimationPoints.AnimationPoint>().FirstOrDefault()?.LoopStartAction ?? "";
                if (loop.Length > 0) w.Agent.SetActionChannel(0, ActionIndexCache.Create(loop), true);
                w.Fallback = true;
            }
            int want = SiegeCrew.WorkersWanted(Men(bc), BattleSettings.SiegeWorksMaxWorkers);
            if (camp.Workers.Count >= want) return;
            CharacterObject troop = bc.LeaderParty.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > e.WoundedNumber)
                .OrderBy(e => e.Character.Tier).Select(e => e.Character).FirstOrDefault();
            if (troop == null) return;
            Vec2 line = camp.Centre + camp.Out * -(CampOut * 0.55f) + camp.Out * 6f;
            Vec2 yard = camp.Centre - camp.Out * (CampOut * 0.3f);
            for (int i = camp.Workers.Count; i < want; i++)
            {
                bool digger = i % 3 != 2;
                string prefab = digger ? (i % 2 == 0 ? "sp_npc_villager_shoveling" : "sp_npc_farmer_digging") : "sp_villager_woodcutter";
                Vec2 at = digger ? line + camp.Side * ((i - want / 2f) * 6f) : yard + camp.Side * ((i - want / 2f) * 5f) + camp.Out * 3f;
                Worker w = NewWorker(troop, prefab, at, camp.Out);
                if (w != null) camp.Workers.Add(w);
            }
        }

        private Worker NewWorker(CharacterObject troop, string prefab, Vec2 at, Vec2 facing, string loop = null)
        {
            if (Slope(at) > MaxSlope || !GameEntity.PrefabExists(prefab)) return null;
            try
            {
                Vec3 p = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                MatrixFrame f = MatrixFrame.Identity;
                Vec2 d = -facing;
                f.rotation.RotateAboutUp((float)Math.Atan2(-d.x, d.y));
                f.origin = p;
                GameEntity spot = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                UsableMachine machine = spot?.GetFirstScriptOfType<UsableMachine>();
                Equipment clothes = (troop.RandomCivilianEquipment ?? troop.FirstBattleEquipment).Clone();
                for (EquipmentIndex i = EquipmentIndex.WeaponItemBeginSlot; i < EquipmentIndex.NumAllWeaponSlots; i++) clothes[i] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                clothes[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                var pair = SandBox.CampaignBehaviors.CommonTownsfolkCampaignBehavior.GetRandomTownsManActionSetAndMonster(troop.Race);
                string actionSet = pair.Item1;
                Monster monster = pair.Item2;
                var data = new AgentBuildData(troop).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(troop)).Equipment(clothes).Monster(monster)
                    .InitialPosition(in p).InitialDirection(in d).Controller(AgentControllerType.AI).NoHorses(true).CivilianEquipment(true);
                Agent a = Mission.SpawnAgent(data);
                if (a == null)
                {
                    spot?.Remove(0);
                    return null;
                }
                AnimationSystemData anim = monster.FillAnimationSystemData(MBGlobals.GetActionSet(actionSet), troop.GetStepSize(), false);
                a.SetActionSet(ref anim);
                Alive.AlivePeople.NavigatorOf(a);
                var points = machine?.StandingPoints?.OfType<SandBox.Objects.AnimationPoints.AnimationPoint>();
                // A set (the repair and pick-up sets) has a working point and a standing helper: take the one whose loop is the work.
                StandingPoint sp = (loop != null ? points?.FirstOrDefault(x => !x.HasUser && x.LoopStartAction == loop) : null) ?? points?.FirstOrDefault(x => !x.HasUser);
                if (sp != null && !sp.IsDisabledForAgent(a)) a.UseGameObject(sp);
                return new Worker { Agent = a, Spot = spot, Since = Mission.CurrentTime, Loop = loop ?? "" };
            }
            catch (Exception e)
            {
                Log.Info($"siege camp: a worker at {prefab} not set: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        // ------------------------------------------------------------------ R-136: the works as the player sees them

        /// <summary>How a queued prop is dressed when placed: as it is, a bare engine (<see cref="Inert"/>), or (0 to 3) native's
        /// scaffold at that building stage (<see cref="ScaffoldAt"/>).</summary>
        private const int Plain = -1, Bare = -2;

        /// <summary>Native's scaffold (castle_scaffold_a) at a building stage: the stage children it does not show at that stage
        /// hidden and their bodies off (SiegeWorksPlan.ScaffoldShows).</summary>
        private static void ScaffoldAt(GameEntity e, int stage)
        {
            for (int i = 0; i < e.ChildCount; i++)
            {
                try
                {
                    GameEntity c = e.GetChild(i);
                    string name = c?.Name ?? "";
                    for (int k = 0; k < 4; k++)
                    {
                        if (name != SiegeWorksPlan.ScaffoldChild(k) || SiegeWorksPlan.ScaffoldShows(k, stage)) continue;
                        c.SetVisibilityExcludeParents(false);
                        c.SetPhysicsStateOnlyVariable(false, true);
                    }
                }
                catch (Exception) { }
            }
        }

        /// <summary>A bare native engine prefab made an inert prop (siege_works_finished_engines): its editor markers (the men's
        /// marks, targeting and collider volumes) hidden, as its scripts would at init; the marks' and targeting volumes' bodies
        /// and its broken parts' bodies (hidden in the prefab, dynamic) switched off.</summary>
        private static void Inert(GameEntity e)
        {
            var all = new List<GameEntity>();
            e.GetChildrenRecursive(ref all);
            foreach (GameEntity c in all)
            {
                try
                {
                    if (Array.IndexOf(SiegeWorksPlan.BrokenChildren, c.Name) >= 0) { c.SetPhysicsStateOnlyVariable(false, true); continue; }
                    if (c.MultiMeshComponentCount <= 0) continue;
                    string mesh = c.GetMetaMesh(0)?.GetName() ?? "";
                    if (Array.IndexOf(SiegeWorksPlan.MarkerMeshes, mesh) < 0) continue;
                    c.SetVisibilityExcludeParents(false);
                    if (Array.IndexOf(SiegeWorksPlan.MarkerNoBody, mesh) >= 0) c.SetPhysicsStateOnlyVariable(false, false);
                }
                catch (Exception) { }
            }
        }

        /// <summary>The engine yard by shape (siege_works_engines): the engines side by side by their widths (SiegeWorksPlan.
        /// YardOffsets), each dressed by its stage (EnginePieces) and re-dressed alone when that changes -- only while it is out
        /// of the player's view (AlivePeople.Hidden), so nothing pops. A new engine list re-lays the yard, also out of view.</summary>
        private void ShapedYard(SiegeCamp camp, BesiegerCamp bc)
        {
            var engines = bc.SiegeEngines?.DeployedSiegeEngines?.Where(e => e != null && e.SiegeEngine != null).ToList();
            if (engines == null) return;
            string key = string.Join(";", engines.Select(e => e.SiegeEngine.StringId));
            Vec2 row = camp.Centre - camp.Out * (CampOut * 0.3f);
            if (key != camp.EnginesKey)
            {
                if (camp.Engines.Count > 0 && !Alive.AlivePeople.Hidden(Ground(row))) return;   // re-lay it when unseen
                foreach (YardEngine y in camp.Engines) foreach (GameEntity e in y.Props) _toRemove.Enqueue(e);
                foreach (GameEntity e in camp.Yard) _toRemove.Enqueue(e);   // the old yard's, if the switch came on mid-siege
                camp.Yard.Clear();
                camp.Engines.Clear();
                camp.EnginesKey = key;
                var shapes = engines.Select(e => SiegeWorksPlan.ShapeOf(e.SiegeEngine.StringId)).ToList();
                float[] at = SiegeWorksPlan.YardOffsets(shapes);
                Vec2 fwd = -camp.Out, right = new Vec2(fwd.y, -fwd.x);
                for (int i = 0; i < engines.Count; i++)
                    camp.Engines.Add(new YardEngine
                    {
                        Id = engines[i].SiegeEngine.StringId, Shape = shapes[i], At = row + camp.Side * at[i], Fwd = fwd, Right = right,
                        Finished = BattleSettings.SiegeWorksFinishedEngines ? SiegeWorksPlan.FinishedPrefab(engines[i].SiegeEngine.StringId) : null,
                    });
                Log.Info($"siege camp: {camp.Id} -- engine yard laid by shape: {string.Join(", ", camp.Engines.Select(y => $"{y.Id} ({y.Shape})"))}");
            }
            float facing = MathF.Atan2(-camp.Out.y, -camp.Out.x);
            for (int i = 0; i < camp.Engines.Count && i < engines.Count; i++)
            {
                YardEngine y = camp.Engines[i];
                y.Want = SiegeWorksPlan.StageOf(engines[i].IsConstructed, engines[i].Progress);
                if (y.Want == y.Shown || !Alive.AlivePeople.Hidden(Ground(y.At))) continue;
                foreach (GameEntity e in y.Props) _toRemove.Enqueue(e);
                y.Props.Clear();
                foreach (SiegeWorksPlan.Piece p in SiegeWorksPlan.EnginePieces(y.Shape, y.Want, y.Finished, BattleSettings.SiegeWorksPbYard))
                {
                    bool engine = p.Kind == SiegeWorksPlan.PieceKind.Engine;
                    Queue(camp, y.Props, p.Prefab, y.At + y.Fwd * p.A + y.Right * p.B, facing + p.Yaw + (engine ? SiegeWorksPlan.EngineYaw : 0f),
                          SiegeWorksPlan.PlaceBare(p) ? Bare : p.Stage >= 0 ? p.Stage : Plain);
                }
                Log.Info($"siege camp: {camp.Id} -- {y.Id} ({y.Shape}) at stage {y.Shown} -> {y.Want}/{SiegeWorksPlan.Built}{(y.Want >= 3 && y.Finished != null ? $" ({y.Finished})" : "")}");
                y.Shown = y.Want;
            }
        }

        /// <summary>The front (siege_works_barricades): the stakes and flank palisade of each new quarter of the works
        /// (SiegeWorksPlan.FrontPieces), each piece raised when it is out of the player's view.</summary>
        private void Front(SiegeCamp camp)
        {
            if (camp.Stage > camp.FrontStage)
            {
                Vec2 line = camp.Centre + camp.Out * -(CampOut * 0.55f);
                float facing = MathF.Atan2(-camp.Out.y, -camp.Out.x);
                foreach (SiegeWorksPlan.Piece p in SiegeWorksPlan.FrontPieces(camp.FrontStage, camp.Stage, BattleSettings.SiegeWorksPbFront))
                    camp.FrontPending.Add((p.Prefab, line + camp.Side * p.A + camp.Out * p.B, facing + p.Yaw));
                camp.FrontStage = camp.Stage;
            }
            int raised = 0;
            for (int i = camp.FrontPending.Count - 1; i >= 0; i--)
            {
                var (prefab, at, yaw) = camp.FrontPending[i];
                if (!Alive.AlivePeople.Hidden(Ground(at))) continue;
                Queue(camp, camp.Front, prefab, at, yaw, SiegeWorksPlan.IsPb(prefab) ? Bare : Plain);
                camp.FrontPending.RemoveAt(i);
                raised++;
            }
            if (raised > 0) Log.Info($"siege camp: {camp.Id} -- the front at stage {camp.Stage}/4: {raised} stakes and palisade raised, {camp.FrontPending.Count} waiting out of view");
        }

        /// <summary>The men at work (siege_works_engines / siege_works_barricades): SiegeWorksPlan.Assign gives each of the
        /// camp's workers a task (an engine's place, the works, the timber); a man keeps his task while it stands, a task
        /// with no man gets one when its place is out of view, and a man whose task went leaves when he is out of view (or
        /// after a minute). The day and the work decide as before (SiegeCrew.WorkDay).</summary>
        private void Crews(SiegeCamp camp, BesiegerCamp bc)
        {
            float prep = bc.SiegeEngines?.SiegePreparations?.Progress ?? 1f;
            bool engineOpen = bc.SiegeEngines?.DeployedSiegeEngines?.Any(e => e != null && !e.IsConstructed) ?? false;
            bool work = SiegeCrew.WorkDay(SiegeModule.FightRunning, CampaignTime.Now.IsDayTime, prep < 1f, engineOpen);
            camp.Workers.RemoveAll(w => !w.Agent.IsActive());
            if (!work)
            {
                if (camp.Workers.Count > 0) DismissWorkers(camp, "the day's work is over");
                return;
            }
            FallbackLoops(camp);
            int want = SiegeCrew.WorkersWanted(Men(bc), BattleSettings.SiegeWorksMaxWorkers);
            List<List<SiegeWorksPlan.Place>> places = BattleSettings.SiegeWorksEngines
                ? camp.Engines.Select(y => SiegeWorksPlan.EnginePlaces(y.Shape, y.Shown < 0 ? y.Want : y.Shown)).ToList()
                : new List<List<SiegeWorksPlan.Place>>();
            List<SiegeWorksPlan.Task> tasks = SiegeWorksPlan.Assign(want, places, prep < 1f, BattleSettings.SiegeWorksBarricades);
            var keys = new HashSet<string>(tasks.Select(t => t.Key));
            float now = Mission.CurrentTime;
            for (int i = camp.Workers.Count - 1; i >= 0; i--)
            {
                Worker w = camp.Workers[i];
                if (keys.Contains(w.Key)) { w.GoneSince = -1f; continue; }
                if (w.GoneSince < 0f) w.GoneSince = now;
                if (!Alive.AlivePeople.Hidden(w.Agent.Position) && now - w.GoneSince < 60f) continue;
                Dismiss(w);
                camp.Workers.RemoveAt(i);
            }
            var have = new HashSet<string>(camp.Workers.Select(w => w.Key));
            CharacterObject troop = null;
            int diggers = tasks.Count(t => t.Job == SiegeWorksPlan.Job.Digger), timber = tasks.Count(t => t.Engine == SiegeWorksPlan.AtTimber);
            int stakesAt = 0, added = 0;
            List<SiegeWorksPlan.Place> stakes = BattleSettings.SiegeWorksBarricades ? SiegeWorksPlan.StakePlaces(Math.Max(0, camp.Stage)) : null;
            Vec2 line = camp.Centre + camp.Out * -(CampOut * 0.55f);
            Vec2 yard = camp.Centre - camp.Out * (CampOut * 0.3f);
            foreach (SiegeWorksPlan.Task t in tasks)
            {
                Vec2 at, face;
                if (t.Engine >= 0)
                {
                    if (t.Engine >= camp.Engines.Count) continue;
                    YardEngine y = camp.Engines[t.Engine];
                    var p = places[t.Engine][t.Slot];
                    at = y.At + y.Fwd * p.A + y.Right * p.B;
                    face = y.At + y.Fwd * p.FaceA + y.Right * p.FaceB;
                }
                else if (t.Engine == SiegeWorksPlan.AtTimber)
                {
                    at = yard + camp.Out * 12f + camp.Side * ((t.Slot - timber / 2f) * 5f);
                    face = at - camp.Out;
                }
                else if (t.Job == SiegeWorksPlan.Job.StakeDriver && stakes != null && stakes.Count > 0)
                {
                    var p = stakes[stakesAt++ % stakes.Count];
                    at = line + camp.Side * p.A + camp.Out * p.B;
                    face = line + camp.Side * p.FaceA + camp.Out * p.FaceB;
                }
                else
                {
                    int d = t.Slot / (BattleSettings.SiegeWorksBarricades ? 2 : 1);
                    at = line + camp.Out * 6f + camp.Side * ((d - diggers / 2f) * 6f);
                    face = at - camp.Out;
                }
                if (have.Contains(t.Key) || !Alive.AlivePeople.Hidden(Ground(at))) continue;
                troop = troop ?? WorkTroop(bc);
                if (troop == null) return;
                SiegeWorksPlan.Spot spot = SiegeWorksPlan.SpotOf(t.Job, t.Slot);
                Vec2 look = face - at;
                if (look.LengthSquared < 1e-4f) look = -camp.Out;
                Worker w = NewWorker(troop, spot.Prefab, at, -look.Normalized(), spot.Loop);
                if (w == null) continue;
                w.Key = t.Key;
                w.Foley = SiegeWorksPlan.FoleyOf(t.Job, t.Slot);
                camp.Workers.Add(w);
                have.Add(t.Key);
                added++;
            }
            if (added > 0) Log.Info($"siege camp: {camp.Id} -- {added} men set to work, {camp.Workers.Count} of {tasks.Count} at it: " +
                                    string.Join(" ", camp.Workers.Select(w => w.Key)));
        }

        /// <summary>A man whose AnimationPoint never took him gets its loop played on him (as Workers does).</summary>
        private void FallbackLoops(SiegeCamp camp)
        {
            foreach (Worker w in camp.Workers)
            {
                if (w.Fallback || w.Agent.CurrentlyUsedGameObject != null || Mission.CurrentTime - w.Since <= 6f) continue;
                string loop = w.Loop.Length > 0 ? w.Loop
                    : w.Spot?.GetFirstScriptOfType<UsableMachine>()?.StandingPoints?.OfType<SandBox.Objects.AnimationPoints.AnimationPoint>().FirstOrDefault()?.LoopStartAction ?? "";
                if (loop.Length > 0) w.Agent.SetActionChannel(0, ActionIndexCache.Create(loop), true);
                w.Fallback = true;
            }
        }

        private static CharacterObject WorkTroop(BesiegerCamp bc) =>
            bc.LeaderParty.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number > e.WoundedNumber)
                .OrderBy(e => e.Character.Tier).Select(e => e.Character).FirstOrDefault();

        /// <summary>The work's sound (siege_works_sound): each man's native foley loop at him while the player is within
        /// SiegeWorksPlan.FoleyReach (restarted when a finite one ends, stopped beyond FoleyStop), and a foreman's shout now and
        /// then while the player is within ShoutReach of the yard.</summary>
        private void Sounds(SiegeCamp camp, Agent me)
        {
            Vec3 player = me.Position;
            int playing = 0;
            foreach (Worker w in camp.Workers)
            {
                if (w.Foley == null || !w.Agent.IsActive()) continue;
                float d = (w.Agent.Position - player).Length;
                if (d > SiegeWorksPlan.FoleyStop) { StopSound(w); continue; }
                if (w.Sound != null && w.Sound.IsPlaying()) { playing++; continue; }
                if (d > SiegeWorksPlan.FoleyReach) continue;
                StopSound(w);
                try
                {
                    SoundEvent e = SoundEvent.CreateEventFromString(w.Foley, Mission.Scene);
                    if (e == null || !e.IsValid) { Log.Info($"siege camp: the engine has no {w.Foley}"); w.Foley = null; continue; }
                    e.SetPosition(w.Agent.Position);
                    if (!e.Play()) { e.Release(); Log.Info($"siege camp: {w.Foley} would not play"); w.Foley = null; continue; }
                    w.Sound = e;
                    playing++;
                }
                catch (Exception ex) { Log.Info($"siege camp: {w.Foley} failed: {ex.GetType().Name}: {ex.Message}"); w.Foley = null; }
            }
            float now = Mission.CurrentTime;
            Vec2 yard = camp.Centre - camp.Out * (CampOut * 0.3f);
            if (camp.Workers.Count == 0 || (yard - player.AsVec2).Length > SiegeWorksPlan.ShoutReach) return;
            if (camp.NextShout <= 0f) { camp.NextShout = now + SiegeWorksPlan.ShoutGap(MBRandom.RandomFloat); return; }
            if (now < camp.NextShout) return;
            camp.NextShout = now + SiegeWorksPlan.ShoutGap(MBRandom.RandomFloat);
            Worker foreman = camp.Workers[MBRandom.RandomInt(camp.Workers.Count)];
            try { if (foreman.Agent.IsActive()) foreman.Agent.MakeVoice(SkinVoiceManager.VoiceType.Yell, SkinVoiceManager.CombatVoiceNetworkPredictionType.NoPrediction); } catch (Exception) { }
            Log.Info($"siege camp: {camp.Id} -- the foreman shouts ({playing} work sounds on)");
        }

        private static void StopSound(Worker w)
        {
            if (w.Sound == null) return;
            try { w.Sound.Stop(); w.Sound.Release(); } catch (Exception) { }
            w.Sound = null;
        }

        private void Dismiss(Worker w)
        {
            StopSound(w);
            try
            {
                if (w.Agent.IsActive()) w.Agent.FadeOut(true, true);
            }
            catch (Exception) { }
            if (w.Spot != null) _toRemove.Enqueue(w.Spot);
        }

        private Vec3 Ground(Vec2 at) => new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));

        private void DismissWorkers(SiegeCamp camp, string why)
        {
            foreach (Worker w in camp.Workers) Dismiss(w);
            if (camp.Workers.Count > 0) Log.Info($"siege camp: {camp.Id} -- {camp.Workers.Count} workers off ({why})");
            camp.Workers.Clear();
        }

        /// <summary>The sick lines beside the camp: one bedroll per 4 wounded men of the besiegers, redone when that changes
        /// by a row (6).</summary>
        private void SickLines(SiegeCamp camp, BesiegerCamp bc)
        {
            int wounded = bc.GetInvolvedPartiesForEventType().Sum(p => p.MemberRoster?.TotalWounded ?? 0);
            int beds = Math.Min(MaxSickBeds, wounded / 4);
            if (camp.SickBeds >= 0 && Math.Abs(beds - camp.SickBeds) < 6) return;
            foreach (GameEntity e in camp.Sick) _toRemove.Enqueue(e);
            camp.Sick.Clear();
            camp.SickBeds = beds;
            Vec2 lines = camp.Centre + camp.Side * 52f - camp.Out * 6f;
            float yaw = MathF.Atan2(camp.Side.y, camp.Side.x);
            for (int i = 0; i < beds; i++)
            {
                int row = i / 6, col = i % 6;
                Queue(camp, camp.Sick, "bed_ground_" + (char)('a' + i % 5), lines + camp.Out * (row * 3f) + camp.Side * (col * 2.2f), yaw);
            }
            if (beds > 0) Log.Info($"siege camp: {camp.Id} -- {wounded} wounded among the besiegers: {beds} beds in the sick lines");
        }

        private static int Men(BesiegerCamp bc) => bc.GetInvolvedPartiesForEventType().Sum(p => p.MemberRoster?.TotalHealthyCount ?? 0);

        private bool Queue(SiegeCamp camp, List<GameEntity> into, string prefab, Vec2 at, float yaw, int dress = Plain)
        {
            if (Slope(at) > MaxSlope) return false;
            if (Society.LawLogic.SettlementHere(at) != null) return false;   // never inside a settlement's grounds
            if (BattleSettings.SiegeCampGroundGuard && OffGround(at)) return false;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
            _toPlace.Enqueue((camp, into, prefab, f, dress));
            return true;
        }

        private int _offGround;

        /// <summary>siege_camp_ground_guard: a road (the network's tier) or water over 0.2 m deep there.</summary>
        private bool OffGround(Vec2 at)
        {
            try
            {
                Roads.RoadNetwork net = Roads.RoadNetwork.Current;
                bool road = net != null && net.TierAt(at) > 0;
                bool wet = !road && Naval.WorldWater.DepthAt(Mission.Scene, at) > 0.2f;
                if ((road || wet) && _offGround++ < 20) Log.Info($"siege camp: nothing placed at ({at.x:F0},{at.y:F0}): {(road ? "a road" : "water")}");
                return road || wet;
            }
            catch (Exception) { return false; }
        }

        private float Slope(Vec2 at)
        {
            Scene s = Mission.Scene;
            float h = s.GetTerrainHeight(at, true);
            float dx = s.GetTerrainHeight(at + new Vec2(2f, 0f), true) - h, dy = s.GetTerrainHeight(at + new Vec2(0f, 2f), true) - h;
            return MathF.Atan(MathF.Sqrt(dx * dx + dy * dy) / 2f) * 180f / MathF.PI;
        }

        private void Strike(SiegeCamp c, string why)
        {
            _camps.Remove(c.Id);
            DismissWorkers(c, why);
            foreach (GameEntity e in c.Base.Concat(c.Sick).Concat(c.WorksPlaced).Concat(c.Yard).Concat(c.Front).Concat(c.Engines.SelectMany(y => y.Props))) _toRemove.Enqueue(e);
            c.FrontPending.Clear();
            Log.Info($"siege camp: {c.Id}'s camp struck ({why}) -- {c.Base.Count + c.Sick.Count + c.WorksPlaced.Count + c.Yard.Count + c.Front.Count + c.Engines.Sum(y => y.Props.Count)} props");
        }

        protected override void OnEndMission()
        {
            foreach (SiegeCamp c in _camps.Values.ToList()) Strike(c, "the world closes");
            while (_toRemove.Count > 0)
            {
                GameEntity e = _toRemove.Dequeue();
                World.ProbeTiles.Unplace(e);
                try { e?.Remove(0); } catch (Exception) { }
            }
        }
    }
}
