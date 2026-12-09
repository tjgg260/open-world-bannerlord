using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Camp;
using CalradiaWorldEngine.Gameplay.Interaction;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The chopping block (R-137, alive_woodchop, off by default). Player moment: "I get down in the village yard where a log stands
    /// with an axe in it beside a heap of rounds; I press F, my man takes the axe and splits wood, chips fly at each blow, and after
    /// a while the headman's people pay me a few coins for the bundles." Once the village has wood enough for the day (four bundles),
    /// further bundles go on a pack horse (six at most), and the next camp is made with a heap of that wood by its fire and the men
    /// glad of it (+1 morale a bundle, three at most). (Not a block in camp: a pitched camp is a menu, and leaving the menu strikes the
    /// camp, so the player is never on foot there; cut 11-29.)
    ///
    /// Fishing.cs's pattern: native's own work spot sp_npc_villager_lumberjack (an AnimationPoint looping act_npc_villager_lumberjack
    /// with lumberjack_axe in the right hand; SandBox sp_editor_spawnpoints.xml) is placed with native's log bd_log_and_axe 1.05 m
    /// ahead of it and a wood heap bd_wood_heap_a beside it (the layout of native's 47 lumberjack points in SandBoxCore scenes).
    /// A village's block is placed when the player comes within 300 m and only where he cannot see it happen (PartyPresence.Hidden:
    /// out of view, tiny or behind the land), and goes the same way past 450 m. The use key takes the point; each pass of the clip
    /// over its hit point (alive_woodchop_hit_at) is a blow: native's metal-on-wood impact sound and a burst of wood splinters at the
    /// log. Ten blows a bundle; six bundles and the arms are spent (two hours' rest). Moving off, getting up (the use key again),
    /// mounting or a fight ends it. Rules: WoodChopRules (unit-tested).
    /// </summary>
    public sealed class WoodChop : MissionLogic
    {
        public const string PointPrefab = "sp_npc_villager_lumberjack";
        public const string LoopAction = "act_npc_villager_lumberjack";
        public static readonly string[] BlockPrefabs = { "bd_log_and_axe", "forest_ruinous_tree_beech__cutted_a" };
        public static readonly string[] HeapPrefabs = { "bd_wood_heap_a", "bd_stacked_wood" };
        public const string BlowSound = "event:/mission/combat/impact/metal_weapon/wood";
        public static readonly string[] Chips = { "psys_game_wood_splinter_a", "psys_game_metal_wood_coll" };

        public static WoodChop Instance => Mission.Current?.GetMissionBehavior<WoodChop>();

        /// <summary>A block in the world: its point, the log and the heap, and where it belongs.</summary>
        public sealed class Block
        {
            public string Key;           // the village's StringId
            public string Name;          // the village's name
            public Settlement Village;
            public Vec3 At;              // the point's ground position
            public GameEntity Point, Log, Heap;
            public AnimationPoint Use;
        }

        private GameEntity _campHeap;
        private bool _campSeen;

        private readonly List<Block> _blocks = new List<Block>();
        private readonly Dictionary<string, Vec2> _spotOf = new Dictionary<string, Vec2>();   // a village's spot, once found (none: Vec2.Invalid)
        private readonly Dictionary<string, int> _toldDay = new Dictionary<string, int>();
        private readonly ChopLedger _ledger = new ChopLedger();
        private List<Settlement> _villages;
        private List<Vec2> _centres;
        private float _t, _nextLook, _startedAt, _prevProgress = -1f, _checkLoopAt;
        private ActionIndexCache _loop;
        private bool _loopKnown, _loopChecked, _retaken;
        private Vec2 _facing = Vec2.Invalid;
        private readonly WoodChopRules.SwingTracker _swing = new WoodChopRules.SwingTracker();
        private ChopSession _session;
        private Block _at;

        // Tests and reports.
        public bool Active => _at != null;
        public Block Current => _at;
        public IReadOnlyList<Block> Blocks => _blocks;
        public int Placed { get; private set; }
        public int Removed { get; private set; }
        public int Told { get; private set; }
        public int Sessions { get; private set; }
        public int TotalBlows { get; private set; }
        public int TotalBundles { get; private set; }
        public int Paid { get; private set; }
        public int MoraleGiven { get; private set; }
        public int CampBurnt { get; private set; }
        public int Carried => _ledger.Carried;
        public bool CampHeap => _campHeap != null;
        public int Bursts { get; private set; }
        public int Sounds { get; private set; }
        public string LastStop { get; private set; } = "";
        public string LastBundle { get; private set; } = "";
        /// <summary>Whether the native loop was found playing on the player (null until a go has been checked).</summary>
        public bool? LoopOnPlayer { get; private set; }
        public string LoopReport { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.AliveWoodchop || me == null || !me.IsActive() || Campaign.Current == null) { DropAll(); return; }
                if (_at != null) Chop(me);
                if (_t > _nextLook) { _nextLook = _t + 1f; Look(me); }
            }
            catch (Exception e)
            {
                Log.Info($"woodchop: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextLook = _t + 10f;
            }
        }

        // ---------------------------------------------------------------- where blocks stand

        private void Look(Agent me)
        {
            Vec2 here = me.Position.AsVec2;
            // (1 Hz, a handful of blocks and the map's villages: plain loops, no LINQ, nothing made unless a block comes or goes.)
            // Camp: the carried wood goes on the fire when a camp is made, its heap laid with the tents; it goes when the camp is struck.
            PlayerCamp camp = PlayerCamp.Instance;
            bool pitched = camp != null && camp.Pitched;
            if (pitched && !_campSeen) MadeCamp(camp);
            else if (!pitched && _campSeen) StruckCamp();
            _campSeen = pitched;

            // Villages: near ones get their block where it cannot be seen appearing; far ones lose it the same way.
            if (_villages == null)
            {
                _villages = new List<Settlement>();
                _centres = new List<Vec2>();
                foreach (Settlement s in Settlement.All)
                    if (s.IsVillage) { _villages.Add(s); _centres.Add(LivingWorld.MapToScene(s.Position.ToVec2())); }
            }
            for (int i = _blocks.Count - 1; i >= 0; i--)
            {
                Block b = _blocks[i];
                if (b != _at && (b.At.AsVec2 - here).Length > WoodChopRules.KeepMetres && Hidden(b.At)) Remove(b, "far");
            }
            if (!Interiors.Interiors.IsInside)
            {
                for (int i = 0; i < _villages.Count; i++)
                {
                    Settlement v = _villages[i];
                    Vec2 c = _centres[i];
                    if ((c - here).Length > WoodChopRules.ApproachMetres) continue;
                    if (Find(v.StringId) != null) continue;
                    if (!_spotOf.TryGetValue(v.StringId, out Vec2 spot)) _spotOf[v.StringId] = spot = FindSpot(v.StringId, c);
                    if (!spot.IsValid) continue;
                    Vec3 at = new Vec3(spot.x, spot.y, Mission.Scene.GetTerrainHeight(spot, true));
                    if (!Hidden(at)) continue;   // not where he can see it come; next look
                    Vec2 face = (c - spot).Normalized();   // he chops facing the village
                    Place(new Block { Key = v.StringId, Name = v.Name?.ToString() ?? v.StringId, Village = v }, spot, face);
                }
            }

            // Told once a block a day, on foot and near.
            if (_at != null || me.MountAgent != null) return;
            int day = (int)Math.Floor(CampaignTime.Now.ToDays);
            foreach (Block b in _blocks)
            {
                if ((b.At.AsVec2 - here).Length > WoodChopRules.OfferMetres) continue;
                if (_toldDay.TryGetValue(b.Key, out int d) && d == day) continue;
                if (!MeetingDirector.May("woodchop")) return;
                MeetingDirector.Told("woodchop");
                _toldDay[b.Key] = day;
                Told++;
                InformationManager.DisplayMessage(new InformationMessage($"A chopping block in {b.Name}'s yard, and a heap of rounds waiting. They'd pay a few coins for split wood."));
                Log.Info($"woodchop: told of the block at {b.Name} ({(b.At.AsVec2 - here).Length:F0} m)");
            }
        }

        private Block Find(string key)
        {
            for (int i = 0; i < _blocks.Count; i++) if (_blocks[i].Key == key) return _blocks[i];
            return null;
        }

        private static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p, 1.2f) ?? true;

        /// <summary>The first candidate round a village that takes a block (WoodChopRules.Candidate, SpotQualifies), or invalid.</summary>
        private Vec2 FindSpot(string id, Vec2 centre)
        {
            Scene s = Mission.Scene;
            for (int i = 0; i < WoodChopRules.SpotAttempts; i++)
            {
                (float a, float r) = WoodChopRules.Candidate(id, i);
                Vec2 p = centre + new Vec2(MathF.Cos(a), MathF.Sin(a)) * r;
                // The log and the heap stand ahead of the point: the whole footprint must be clear.
                Vec2 face = (centre - p).Normalized();
                bool ok = WoodChopRules.InRing((p - centre).Length);
                foreach (Vec2 q in new[] { p, p + face * WoodChopRules.BlockAhead, p + face * WoodChopRules.HeapAhead + face.LeftVec() * WoodChopRules.HeapSide })
                {
                    if (!ok) break;
                    float terrain = s.GetTerrainHeight(q, true);
                    float ground = s.GetGroundHeightAtPosition(new Vec3(q.x, q.y, terrain + 6f));
                    float water = s.GetWaterLevelAtPosition(q, true, true);
                    bool wet = water > -1000f && water > terrain - 0.2f;
                    ok = WoodChopRules.GroundClear(Slope(q), Math.Max(0f, ground - terrain), wet);
                }
                if (ok) { Log.Info($"woodchop: {id}: a spot at ({p.x:F0},{p.y:F0}), try {i + 1}"); return p; }
            }
            Log.Info($"woodchop: {id}: no clear, level spot round the village in {WoodChopRules.SpotAttempts} tries");
            return Vec2.Invalid;
        }

        private float Slope(Vec2 at)
        {
            Scene s = Mission.Scene;
            float h = s.GetTerrainHeight(at, true);
            float dx = s.GetTerrainHeight(at + new Vec2(1.5f, 0f), true) - h, dy = s.GetTerrainHeight(at + new Vec2(0f, 1.5f), true) - h;
            return MathF.Atan(MathF.Sqrt(dx * dx + dy * dy) / 1.5f) * 180f / MathF.PI;
        }

        /// <summary>A camp is made: the wood carried from the villages goes on its fire (morale) and lies in a heap by it.</summary>
        private void MadeCamp(PlayerCamp camp)
        {
            (int bundles, int morale) = _ledger.Burn();
            if (bundles == 0) return;
            if (morale > 0) { MobileParty.MainParty.RecentEventsMorale += morale; MoraleGiven += morale; }
            CampBurnt += bundles;
            // Clear of the first fire (the centre + 3 m) and its bedrolls (2.6-4.2 m round it), inside the tents' 10 m ring; laid as the
            // camp's own props are, the moment the camp is made.
            Vec2 at = camp.Centre + new Vec2(-3f, 2f);
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(0.6f);
            _campHeap = Prop(HeapPrefabs, f, at);
            string words = WoodChopRules.CampWords(bundles, morale);
            if (words.Length > 0) InformationManager.DisplayMessage(new InformationMessage(words, Colors.Green));
            Log.Info($"woodchop: a camp made with {bundles} carried bundles: morale +{morale}, heap {_campHeap != null}");
        }

        private void StruckCamp()
        {
            try { _campHeap?.Remove(0); } catch (Exception e) { Log.Info($"woodchop: {e.Message}"); }
            _campHeap = null;
        }

        private void Place(Block b, Vec2 spot, Vec2 face)
        {
            Scene scene = Mission.Scene;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(face.y, face.x) - (float)Math.PI / 2f);
            f.origin = new Vec3(spot.x, spot.y, scene.GetTerrainHeight(spot, true));
            GameEntity p = GameEntity.Instantiate(scene, PointPrefab, f);
            if (p == null) { Log.Info($"woodchop: the native point {PointPrefab} could not be instantiated"); return; }
            AnimationPoint use = MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(p).FirstOrDefault();
            if (use == null) { p.Remove(0); Log.Info($"woodchop: {PointPrefab} has no AnimationPoint"); return; }
            b.Point = p;
            b.Use = use;
            b.At = f.origin;
            b.Log = Prop(BlockPrefabs, f, spot + face * WoodChopRules.BlockAhead);
            b.Heap = Prop(HeapPrefabs, f, spot + face * WoodChopRules.HeapAhead + face.LeftVec() * WoodChopRules.HeapSide);
            _blocks.Add(b);
            Placed++;
            if (PopIn.PopLog.On) PopIn.PopLog.Event("piece", true, b.At, 1.2f, 2f, 0f);
            Log.Info($"woodchop: a block at {b.Name} ({spot.x:F0},{spot.y:F0}) log {b.Log != null} heap {b.Heap != null}");
        }

        private GameEntity Prop(string[] prefabs, MatrixFrame f, Vec2 at)
        {
            string prefab = prefabs.FirstOrDefault(GameEntity.PrefabExists);
            if (prefab == null) return null;
            f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
            return GameEntity.Instantiate(Mission.Scene, prefab, f);
        }

        private void Remove(Block b, string why)
        {
            if (_at == b) Stop(why);
            try { b.Log?.Remove(0); b.Heap?.Remove(0); b.Point?.Remove(0); } catch (Exception e) { Log.Info($"woodchop: {e.Message}"); }
            _blocks.Remove(b);
            Removed++;
            if (PopIn.PopLog.On) PopIn.PopLog.Event("piece", false, b.At, 1.2f, 2f, 0f);
        }

        private void DropAll()
        {
            // (Called every tick while the switch is off or there is no player: nothing made when there is nothing to drop.)
            if (_at != null) Stop("off");
            for (int i = _blocks.Count - 1; i >= 0; i--) Remove(_blocks[i], "off");
            if (_campHeap != null) StruckCamp();
        }

        // ---------------------------------------------------------------- the chopping

        /// <summary>The block whose point this is, or null.</summary>
        public Block BlockOf(IFocusable target)
        {
            if (!(target is UsableMissionObject u)) return null;
            for (int i = 0; i < _blocks.Count; i++) if (_blocks[i].Use == u) return _blocks[i];
            return null;
        }

        public bool CanStart(Agent me, Block b, out string why)
        {
            why = "";
            if (b == null || me == null) { why = "no block"; return false; }
            if (_at != null) { why = "already chopping"; return false; }
            if (me.MountAgent != null) { why = "mounted"; return false; }
            if (b.Use.HasUser) { why = "someone is at it"; return false; }
            if (!_ledger.Rested(CampaignTime.Now.ToHours)) { why = "spent"; return false; }
            return true;
        }

        public bool Start(Agent me, Block b)
        {
            if (!CanStart(me, b, out string why))
            {
                if (why == "spent") InformationManager.DisplayMessage(new InformationMessage("Your arms are spent. Rest a while before you take up the axe again."));
                return false;
            }
            // The player's own swing (anim_player_axe, R-144: native's clip under our action in his set; else native's action).
            bool fitted = Animation.PlayerAxe.Fit(b.Use, me);
            _loop = ActionIndexCache.Create(Animation.PlayerAxe.LoopFor(me));   // (at use, never a static field: memory action-cache-static-trap)
            _loopKnown = _loop.Index >= 0;
            bool clip = _loopKnown && MBActionSet.CheckActionAnimationClipExists(me.ActionSet, in _loop);
            me.TeleportToPosition(b.At);
            _facing = WorkSpot.Facing(b.Use, me);
            WorkSpot.Face(me, _facing);   // (native starts the loop only for a user facing the point: WorkSpotRules)
            me.UseGameObject(b.Use);
            _retaken = false;
            _at = b;
            _session = new ChopSession();
            _startedAt = _t;
            _prevProgress = -1f;
            _swing.Reset();
            _checkLoopAt = _t + 3f;
            _loopChecked = false;
            Sessions++;
            Log.Info($"woodchop: started at {b.Name} (loop index {_loop.Index}, clip in the player's action set: {clip}, player axe {fitted}, using the point: {b.Use.UserAgent == me})");
            return true;
        }

        private void Chop(Agent me)
        {
            Block b = _at;
            if (b.Use == null || me.MountAgent != null) { Stop("mounted"); return; }
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation) { Stop("interrupted"); return; }
            if (me.CurrentlyUsedGameObject != b.Use && _t > _startedAt + 2f) { Stop("got up"); return; }
            if ((me.Position.AsVec2 - b.At.AsVec2).Length > WoodChopRules.WalkOffMetres) { Stop("walked off"); return; }

            ActionIndexCache act = me.GetCurrentAction(0);
            bool looping = _loopKnown && act == _loop;
            if (WorkSpotRules.HoldFacing(looping, _t - _startedAt)) WorkSpot.Face(me, _facing);
            if (WorkSpotRules.Retake(me.CurrentlyUsedGameObject == b.Use, looping, _t - _startedAt, _retaken))
            {
                // Native's point took him but never started its loop (it waits for a facing within 8 degrees): taken again, facing it.
                _retaken = true;
                Log.Info($"woodchop: no loop {_t - _startedAt:F1} s after taking the point ({act.GetName()}): taken again, facing it");
                me.StopUsingGameObject(false);
                me.TeleportToPosition(b.At);
                WorkSpot.Face(me, _facing);
                me.UseGameObject(b.Use);
                _startedAt = _t;
                _checkLoopAt = _t + 3f;
                return;
            }
            if (!_loopChecked && _t >= _checkLoopAt)
            {
                _loopChecked = true;
                LoopOnPlayer = looping;
                LoopReport = $"action after 3 s: {act.GetName()}";
                Log.Info($"woodchop: the native loop on the player: {(looping ? "yes" : "NO")} ({LoopReport})");
                if (!looping)
                {
                    // No swing to show for it: no wood either (a blow without the axe moving would be a placeholder).
                    InformationManager.DisplayMessage(new InformationMessage("You can't get a swing going here."));
                    Stop("no loop on the player");
                    return;
                }
            }
            if (!looping) { _prevProgress = -1f; _swing.Reset(); return; }
            if (WorkSpot.Blow(me, ref _prevProgress, _swing, _t, "woodchop", BattleSettings.AliveChopHandBlows)) Blow(me, b);
        }

        private void Blow(Agent me, Block b)
        {
            TotalBlows++;
            Vec3 at = b.Log != null ? b.Log.GlobalPosition + new Vec3(0f, 0f, 0.55f) : b.At + b.Point.GetGlobalFrame().rotation.f * WoodChopRules.BlockAhead + new Vec3(0f, 0f, 0.55f);
            try { Mission.MakeSound(SoundEvent.GetEventIdFromString(BlowSound), at, false, true, me.Index, -1); Sounds++; } catch (Exception) { }
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = at;
                foreach (string ps in Chips) Mission.AddParticleSystemBurstByName(ps, f, false);
                Bursts++;
            }
            catch (Exception) { }
            if (_session.Blow()) Bundle(b);
            if (_session.Spent)
            {
                _ledger.Spend(CampaignTime.Now.ToHours);
                InformationManager.DisplayMessage(new InformationMessage("Your arms are spent. Rest a while before you take up the axe again."));
                Stop("spent");
            }
        }

        private void Bundle(Block b)
        {
            TotalBundles++;
            int day = (int)Math.Floor(CampaignTime.Now.ToDays);
            (int pay, bool carried) = _ledger.Bundle(b.Key, day, b.Village?.Village?.Hearth ?? 0f);
            if (pay > 0) { Hero.MainHero.ChangeHeroGold(pay); Paid += pay; }
            Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, 5f);
            LastBundle = WoodChopRules.BundleWords(pay, carried, _ledger.Carried);
            InformationManager.DisplayMessage(new InformationMessage(LastBundle, Colors.Green));
            Log.Info($"woodchop: a bundle at {b.Name}: pay {pay}, carried {carried} ({_ledger.Carried} carried; bundle {_session.Bundles} of the go, {TotalBlows} blows in all)");
        }

        public void Stop(string why)
        {
            if (_at == null) return;
            Block b = _at;
            _at = null;
            LastStop = why;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && me.IsUsingGameObject && me.CurrentlyUsedGameObject == b.Use) me.StopUsingGameObject(true);
            Animation.PlayerAxe.Unfit(b.Use);   // (a villager after him plays native's own)
            Log.Info($"woodchop: stopped at {b.Name} ({why}): {_session?.Blows ?? 0} blows, {_session?.Bundles ?? 0} bundles");
        }

        protected override void OnEndMission() => DropAll();
    }

    /// <summary>"[F] Split firewood" at a chopping block (the interaction framework).</summary>
    public class WoodChopHandler : IInteractionHandler
    {
        public string Id => "woodchop";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_alive_woodchop}Split firewood");
            WoodChop w = WoodChop.Instance;
            if (!BattleSettings.AliveWoodchop || w == null || w.Active || player.MountAgent != null) return false;
            return w.BlockOf(target) != null;
        }

        public bool Interact(Agent player, IFocusable target)
        {
            WoodChop w = WoodChop.Instance;
            return w != null && w.Start(player, w.BlockOf(target));
        }
    }
}
