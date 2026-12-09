using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using CalradiaWorldEngine.Gameplay.Interaction;
using SandBox.Objects.AnimationPoints;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// Felling a standing tree (R-137, tree_felling, off by default; TREE_FELLING_STUDY.md, cell trees only). Player moment: "on foot at
    /// the wood's edge I face a pine and press F; my man swings the axe into the trunk, chips fly and the blows ring; then a crack, the
    /// tree leans away from me and comes down with a thud and a cloud of dust, and a stump is left. When I ride back days later the
    /// stump is still there."
    ///
    /// Only the mod's own cell trees (FloraTrees, the land-growth records): the prompt shows only when the player faces one within
    /// 2.6 m, so he never swings at a painter tree that cannot fall. Native's work spot sp_npc_villager_lumberjack (invisible) is put
    /// at the trunk facing it; its native axe loop gives the blows (as WoodChop; alive_woodchop_hit_at), 8-24 by the tree's height,
    /// each with native's metal-on-wood sound and wood chips. The fall is scripted, no body: a copy of the tree's own mesh (its
    /// flora_kinds variation) turns about its base away from the player, easing in, to the ground's pitch along it, with a short bounce;
    /// native's wood-break crack at the start, a thud and forest dust where it lands. The record is taken out of its flora manager on
    /// the same frame (NativeSettlementLoader.FellCellTree) and kept out by the felled set as its cell streams back. A beech stump
    /// (native has no conifer stump) stands at the base; the trunk lies where it fell until the player is far off. The felled list is
    /// saved (FellingBehavior); stumps come back out of sight; after 84 days the tree grows back the next time its cell streams in.
    /// </summary>
    public sealed class Felling : MissionLogic
    {
        public const string PointPrefab = WoodChop.PointPrefab;
        public static readonly string[] StumpPrefabs = { "forest_ruinous_tree_beech__cutted_a", "forest_ruinous_tree_beech__cutted_b" };
        public const string CrackSound = "event:/mission/siege/generic/wood_destroy";
        public const string ThudSound = "event:/physics/boulder/wood";
        public const string LeavesPsys = "falling_leaves", DustPsys = "psys_dust_env_forest";

        public static Felling Instance => Mission.Current?.GetMissionBehavior<Felling>();

        private sealed class Fall
        {
            public GameEntity Trunk;
            public MatrixFrame Start;
            public FellVec Axis, Dir;
            public float T, Seconds, Rest, Height;
            public bool Landed, Hinged;   // Hinged: anim_fell_physics (FellingFall), read once at the fall's start
            public string Mesh;
        }

        private sealed class Stump
        {
            public FelledRow Row;
            public GameEntity Entity;
            public GameEntity Sapling;   // R-142 felling_saplings: the sprout beside the stump
        }

        private float _t, _nextLook, _startedAt, _prevProgress = -1f, _checkAt, _nextStumps;
        private GameEntity _pointEntity;
        private AnimationPoint _point;
        private CellTree _target;
        private bool _hasTarget, _chopping, _loopChecked, _loopKnown, _retaken;
        private Vec2 _facing = Vec2.Invalid;
        private readonly WoodChopRules.SwingTracker _swing = new WoodChopRules.SwingTracker();
        private int _blows, _needed;
        private ActionIndexCache _loop;
        private readonly List<Fall> _falls = new List<Fall>();
        private readonly List<GameEntity> _lying = new List<GameEntity>();
        private readonly List<GameEntity> _lyingBodies = new List<GameEntity>();   // the lying trunks' bodies (null: none), by _lying's index
        private readonly Dictionary<string, Stump> _stumps = new Dictionary<string, Stump>();

        // Tests and reports.
        public bool Chopping => _chopping;
        public bool HasTarget => _hasTarget;
        public CellTree Target => _target;
        public AnimationPoint Point => _point;
        public int Blows => _blows;
        public int Needed => _needed;
        public int Felled { get; private set; }
        public int Landed { get; private set; }
        public int StumpsPlaced { get; private set; }
        public int StumpsRemoved { get; private set; }
        public int Falling => _falls.Count;
        public string LastFell { get; private set; } = "";
        public string LastStop { get; private set; } = "";
        public double LastFellMs { get; private set; }
        public double WorstFallTickMs { get; private set; }
        public bool? LoopOnPlayer { get; private set; }
        public Vec3 LastBase { get; private set; } = Vec3.Invalid;
        public Vec3 LastTip { get; private set; } = Vec3.Invalid;
        public bool StumpAt(Vec3 p) { foreach (Stump s in _stumps.Values) if (s.Entity != null && (s.Entity.GlobalPosition.AsVec2 - p.AsVec2).Length < 0.5f) return true; return false; }
        public GameEntity StumpEntityAt(Vec3 p) { foreach (Stump s in _stumps.Values) if (s.Entity != null && (s.Entity.GlobalPosition.AsVec2 - p.AsVec2).Length < 0.5f) return s.Entity; return null; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            if (BattleSettings.TreeFelling) KindMeshes.Begin();
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Agent me = Mission.MainAgent;
                if (!BattleSettings.TreeFelling || me == null || !me.IsActive() || Campaign.Current == null) { DropAll(); return; }
                if (_falls.Count > 0) TickFalls(dt);
                if (_chopping) Chop(me);
                else if (_t > _nextLook) { _nextLook = _t + 0.5f; Look(me); }
                if (_t > _nextStumps) { _nextStumps = _t + 2f; Stumps(me); }
            }
            catch (Exception e)
            {
                Log.Info($"felling: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                _nextLook = _t + 10f;
            }
        }

        // ---------------------------------------------------------------- the tree faced

        private void Look(Agent me)
        {
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            bool ok = loader != null && me.MountAgent == null && !Interiors.Interiors.IsInside && Mission.Mode != MissionMode.Battle && Mission.Mode != MissionMode.Conversation;
            Vec2 look = me.LookDirection.AsVec2;
            if (ok && look.Length > 0.1f) look = look.Normalized(); else ok = false;
            if (!ok || !loader.NearestCellTree(me.Position.AsVec2, look, FellingRules.ReachMetres, FellingRules.FacingCos, out CellTree t)) { ClearTarget(); return; }
            if (_hasTarget && t.Cell == _target.Cell && (t.Base.AsVec2 - _target.Base.AsVec2).Length < 0.02f) return;
            ClearTarget();
            if (_falls.Count >= FellingRules.MaxFallsAtOnce) return;
            // The native point (visible only in the editor: placing it shows nothing) where a man stands to chop this trunk, facing it.
            Vec2 toTree = (t.Base.AsVec2 - me.Position.AsVec2);
            toTree = toTree.Length > 0.05f ? toTree.Normalized() : look;
            Vec2 stand = t.Base.AsVec2 - toTree * WoodChopRules.BlockAhead;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)Math.Atan2(toTree.y, toTree.x) - (float)Math.PI / 2f);
            f.origin = new Vec3(stand.x, stand.y, Mission.Scene.GetTerrainHeight(stand, true));
            GameEntity e = GameEntity.Instantiate(Mission.Scene, PointPrefab, f);
            AnimationPoint p = e == null ? null : MBExtensions.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>(e).FirstOrDefault();
            if (p == null) { e?.Remove(0); return; }
            _pointEntity = e;
            _point = p;
            _target = t;
            _hasTarget = true;
        }

        private void ClearTarget()
        {
            if (_chopping) Stop("lost the tree");
            if (_pointEntity != null) { try { _pointEntity.Remove(0); } catch (Exception) { } }
            _pointEntity = null;
            _point = null;
            _hasTarget = false;
        }

        /// <summary>The tree's height (m) from its variation's bounding radius and the record's scale; 12 m when unknown.</summary>
        private static float HeightOf(CellTree t)
        {
            float scale = t.Frame.rotation.u.Length;
            float r = KindMeshes.Radius(t.Kind, Season(), t.Variation);
            return r > 0f ? MathF.Clamp(1.8f * r * scale, 3f, 40f) : 12f * Math.Max(0.5f, scale);
        }

        internal static string Season()
        {
            switch (CampaignTime.Now.GetSeasonOfYear)
            {
                case CampaignTime.Seasons.Spring: return "spring";
                case CampaignTime.Seasons.Autumn: return "fall";
                case CampaignTime.Seasons.Winter: return "winter";
                default: return "summer";
            }
        }

        // ---------------------------------------------------------------- the blows

        public bool Start(Agent me)
        {
            if (!_hasTarget || _point == null || _chopping || me.MountAgent != null || _point.HasUser) return false;
            bool fitted = Animation.PlayerAxe.Fit(_point, me);   // (anim_player_axe, R-144: the player's own swing)
            _loop = ActionIndexCache.Create(Animation.PlayerAxe.LoopFor(me)); _loopKnown = _loop.Index >= 0;   // (at use: action-cache-static-trap)
            me.TeleportToPosition(_pointEntity.GlobalPosition);
            _facing = WorkSpot.Facing(_point, me);
            WorkSpot.Face(me, _facing);   // (native starts the loop only for a user facing the point: WorkSpotRules)
            me.UseGameObject(_point);
            _retaken = false;
            _chopping = true;
            _blows = 0;
            _needed = FellingRules.BlowsToFell(HeightOf(_target));
            _startedAt = _t;
            _checkAt = _t + 3f;
            _loopChecked = false;
            _prevProgress = -1f;
            _swing.Reset();
            Log.Info($"felling: at a {_target.Kind} in {_target.Cell} ({_target.Base.x:F1},{_target.Base.y:F1}), {_needed} blows to fell it (height {HeightOf(_target):F0} m), player axe {fitted}");
            return true;
        }

        private void Chop(Agent me)
        {
            if (_point == null || me.MountAgent != null) { Stop("mounted"); return; }
            if (Mission.Mode == MissionMode.Battle || Mission.Mode == MissionMode.Conversation) { Stop("interrupted"); return; }
            if (me.CurrentlyUsedGameObject != _point && _t > _startedAt + 2f) { Stop("got up"); return; }
            if ((me.Position.AsVec2 - _pointEntity.GlobalPosition.AsVec2).Length > WoodChopRules.WalkOffMetres) { Stop("walked off"); return; }
            ActionIndexCache act = me.GetCurrentAction(0);
            bool looping = _loopKnown && act == _loop;
            if (WorkSpotRules.HoldFacing(looping, _t - _startedAt)) WorkSpot.Face(me, _facing);
            if (WorkSpotRules.Retake(me.CurrentlyUsedGameObject == _point, looping, _t - _startedAt, _retaken))
            {
                _retaken = true;
                Log.Info($"felling: no loop {_t - _startedAt:F1} s after taking the point ({act.GetName()}): taken again, facing it");
                me.StopUsingGameObject(false);
                me.TeleportToPosition(_pointEntity.GlobalPosition);
                WorkSpot.Face(me, _facing);
                me.UseGameObject(_point);
                _startedAt = _t;
                _checkAt = _t + 3f;
                return;
            }
            if (!_loopChecked && _t >= _checkAt)
            {
                _loopChecked = true;
                LoopOnPlayer = looping;
                Log.Info($"felling: the native loop on the player: {(looping ? "yes" : "NO")} (action {act.GetName()})");
                if (!looping) { InformationManager.DisplayMessage(new InformationMessage("You can't get a swing going here.")); Stop("no loop on the player"); return; }
            }
            if (!looping) { _prevProgress = -1f; _swing.Reset(); return; }
            if (WorkSpot.Blow(me, ref _prevProgress, _swing, _t, "felling", true)) Blow(me);
        }

        private void Blow(Agent me)
        {
            _blows++;
            Vec3 at = _target.Base + new Vec3(0f, 0f, 0.8f);
            Sound(WoodChop.BlowSound, at, me.Index);
            Burst(WoodChop.Chips, at);
            if (_blows >= _needed) Fell(me);
        }

        public void Stop(string why)
        {
            if (!_chopping) return;
            _chopping = false;
            LastStop = why;
            Agent me = Mission.MainAgent;
            if (me != null && me.IsActive() && me.IsUsingGameObject && me.CurrentlyUsedGameObject == _point) me.StopUsingGameObject(true);
            Log.Info($"felling: stopped ({why}) after {_blows} of {_needed} blows");
        }

        // ---------------------------------------------------------------- the fall

        private void Fell(Agent me)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            CellTree t = _target;
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            // The copy first, then the record out: the trunk is never missing for a frame (the rewrite runs on the next flora tick).
            GameEntity trunk = null;
            string mesh = KindMeshes.Mesh(t.Kind, Season(), t.Variation);
            MetaMesh mm = mesh != null ? MetaMesh.GetCopy(mesh, false, true) : null;
            if (mm != null)
            {
                trunk = GameEntity.CreateEmpty(Mission.Scene, false, false, false);
                trunk.AddMultiMesh(mm);
                MatrixFrame f0 = t.Frame;
                trunk.SetGlobalFrame(in f0);
            }
            if (trunk == null) { Log.Info($"felling: no mesh for {t.Kind} (variation {t.Variation}, {Season()}): not felled"); Stop("no mesh"); return; }
            if (loader == null || !loader.FellCellTree(t)) { trunk.Remove(0); Log.Info("felling: the record was not in its cell: not felled"); Stop("not in"); return; }
            Stop("felled");
            ClearTarget();
            FellingBehavior.Instance?.Note(new FelledRow { Cell = t.Cell, Kind = t.Kind, X = t.Base.x, Y = t.Base.y, Z = t.Base.z, FellHours = CampaignTime.Now.ToHours });
            Felled++;
            float height = HeightOf(t);
            FellVec dir = FellingRules.FallDirection(new FellVec(me.Position.x, me.Position.y, 0f), new FellVec(t.Base.x, t.Base.y, 0f));
            // Ground along the fall, five samples over the trunk: the pitch it comes to rest at.
            var hs = new float[6];
            float step = height / 5f;
            for (int i = 0; i < hs.Length; i++) hs[i] = Mission.Scene.GetTerrainHeight(new Vec2(t.Base.x + dir.X * step * i, t.Base.y + dir.Y * step * i), true);
            var fall = new Fall { Trunk = trunk, Start = t.Frame, Dir = dir, Axis = FellingRules.Axis(dir), Seconds = FellingRules.FallSeconds(height), Rest = FellingRules.RestAngle(hs, step), Height = height, Mesh = mesh };
            if (BattleSettings.AnimFellPhysics) { fall.Hinged = true; fall.Seconds = FellingFall.Seconds(height, fall.Rest); }
            _falls.Add(fall);
            Sound(CrackSound, t.Base + new Vec3(0f, 0f, 1f), -1);
            Burst(new[] { LeavesPsys }, t.Base + new Vec3(0f, 0f, height * 0.7f));
            PlaceStump(new FelledRow { Cell = t.Cell, Kind = t.Kind, X = t.Base.x, Y = t.Base.y, Z = t.Base.z, FellHours = CampaignTime.Now.ToHours }, t.Frame.rotation.u.Length);
            LastBase = t.Base;
            LastFellMs = w.Elapsed.TotalMilliseconds;
            LastFell = $"a {t.Kind} in {t.Cell} at ({t.Base.x:F1},{t.Base.y:F1}), {height:F0} m, falling {fall.Seconds:F1} s to {fall.Rest * 180f / Math.PI:F0} deg, mesh {mesh}";
            InformationManager.DisplayMessage(new InformationMessage("Timber!"));
            Log.Info($"felling: felled {LastFell} ({LastFellMs:F1} ms; {loader.FellingReport()})");
        }

        private void TickFalls(float dt)
        {
            var w = System.Diagnostics.Stopwatch.StartNew();
            for (int i = _falls.Count - 1; i >= 0; i--)
            {
                Fall f = _falls[i];
                f.T += dt;
                float a = f.Hinged ? FellingFall.Angle(f.T, f.Height, f.Rest) : FellingRules.Angle(f.T, f.Seconds, f.Rest);
                MatrixFrame m = f.Start;
                m.rotation.s = Turn(f.Start.rotation.s, f.Axis, a);
                m.rotation.f = Turn(f.Start.rotation.f, f.Axis, a);
                m.rotation.u = Turn(f.Start.rotation.u, f.Axis, a);
                f.Trunk.SetGlobalFrame(in m, false);
                if (!f.Landed && f.T >= f.Seconds)
                {
                    f.Landed = true;
                    Landed++;
                    Vec3 mid = f.Start.origin + new Vec3(f.Dir.X, f.Dir.Y, 0f) * (f.Height * 0.5f);
                    mid.z = Mission.Scene.GetTerrainHeight(mid.AsVec2, true);
                    Sound(ThudSound, mid, -1);
                    Burst(new[] { DustPsys }, mid);
                    LastTip = f.Start.origin + new Vec3(f.Dir.X, f.Dir.Y, 0f) * f.Height;
                }
                if (FellingRules.Done(f.T, f.Seconds))
                {
                    // At rest: the trunk as it lies takes its kind's own body (one static body, made once, gone with the trunk), so
                    // riders and troops go round it, as round a standing one.
                    _lying.Add(f.Trunk);
                    GameEntity body = NativeSettlementLoader.CurrentLoader?.LyingTrunkBody(f.Mesh, m);
                    _lyingBodies.Add(body);
                    if (body != null) LyingBodies++;
                    _falls.RemoveAt(i);
                }
            }
            WorstFallTickMs = Math.Max(WorstFallTickMs, w.Elapsed.TotalMilliseconds);
        }

        private static Vec3 Turn(Vec3 v, FellVec axis, float angle)
        {
            FellVec r = FellingRules.Rotate(new FellVec(v.x, v.y, v.z), axis, angle);
            return new Vec3(r.X, r.Y, r.Z);
        }

        // ---------------------------------------------------------------- stumps, kept and come back

        private void PlaceStump(FelledRow r, float scale)
        {
            string key = FellingRules.Key(r);
            if (_stumps.ContainsKey(key)) return;
            string prefab = null;
            foreach (string p in StumpPrefabs) if (GameEntity.PrefabExists(p)) { prefab = p; break; }
            if (prefab == null) return;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)(FellingRules.Hash01(key) * Math.PI * 2.0));
            float s = MathF.Clamp(scale, 0.6f, 1.4f);
            f.rotation.ApplyScaleLocal(new Vec3(s, s, s));
            f.origin = new Vec3(r.X, r.Y, Mission.Scene.GetTerrainHeight(new Vec2(r.X, r.Y), true));
            GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f);
            if (e == null) return;
            _stumps[key] = new Stump { Row = r, Entity = e };
            StumpsPlaced++;
        }

        private readonly HashSet<string> _cellsIn = new HashSet<string>();
        public int LyingBodies { get; private set; }
        public int Lying => _lying.Count;   // (trunks lying where they fell, now)

        /// <summary>Every 2 s: the stumps of saved fells stream with their cells (FellingRules.StumpStep): one stands while its
        /// cell's trees are in (they come in far off, so the stump comes with them as the tree would have), and goes once its cell
        /// is out and it is unseen. Without the cell streamer (flora_cells_trees_native off) the old rule: near and unseen. A
        /// trunk lying where it fell goes once he is far off and cannot see it, its body with it.
        /// (vc12 run 20261130_071909: the old rule asked the camera only, and the stump never came back by the test's 40 m spot.)</summary>
        private void Stumps(Agent me)
        {
            FellingBehavior b = FellingBehavior.Instance;
            if (b == null) return;
            Vec2 here = me.Position.AsVec2;
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            bool cells = loader != null && BattleSettings.FloraCellsTreesNative;
            _cellsIn.Clear();
            if (cells) loader.CellsIn(_cellsIn);
            double now = CampaignTime.Now.ToHours;
            foreach (FelledRow r in b.Rows)
            {
                if (_stumps.ContainsKey(FellingRules.Key(r))) continue;
                float d = (new Vec2(r.X, r.Y) - here).Length;
                bool cellIn = cells && _cellsIn.Contains(r.Cell ?? "");
                bool hidden = !cells && d <= FellingRules.StumpNearMetres && Hidden(new Vec3(r.X, r.Y, r.Z));
                if (FellingRules.StumpStep(false, cells, cellIn, FellingRules.Regrown(r, now), hidden, d) == FellingRules.StumpMove.Place) PlaceStump(r, 1f);
            }
            List<string> gone = null;
            foreach (KeyValuePair<string, Stump> kv in _stumps)
            {
                if (BattleSettings.FellingSaplings && kv.Value.Sapling == null && kv.Value.Entity != null) Sapling(kv.Key, kv.Value);
                Vec3 at = kv.Value.Entity.GlobalPosition;
                float d = (at.AsVec2 - here).Length;
                bool cellIn = cells && _cellsIn.Contains(kv.Value.Row.Cell ?? "");
                bool regrown = FellingRules.Regrown(kv.Value.Row, now);
                // (the camera asked only when the rule could take it away: the ray budget is shared)
                bool mayGo = cells ? !cellIn : (d > FellingRules.StumpFarMetres || regrown);
                if (mayGo && FellingRules.StumpStep(true, cells, cellIn, regrown, Hidden(at), d) == FellingRules.StumpMove.Remove) (gone ??= new List<string>()).Add(kv.Key);
            }
            if (gone != null) foreach (string k in gone) { _stumps[k].Sapling?.Remove(0); _stumps[k].Entity.Remove(0); _stumps.Remove(k); StumpsRemoved++; }
            for (int i = _lying.Count - 1; i >= 0; i--)
                if ((_lying[i].GlobalPosition.AsVec2 - here).Length > 550f && Hidden(_lying[i].GlobalPosition)) { RemoveLying(i); }
        }

        private void RemoveLying(int i)
        {
            _lying[i]?.Remove(0);
            if (i < _lyingBodies.Count)
            {
                GameEntity body = _lyingBodies[i];
                if (body != null) { body.Remove(0); body.ManualInvalidate(); }   // (as the flora bodies go: our reference with it)
                _lyingBodies.RemoveAt(i);
            }
            _lying.RemoveAt(i);
        }

        private static bool Hidden(Vec3 p) => Party.PartyPresence.Instance?.Hidden(p, 1.5f) ?? true;

        public int SaplingsPlaced { get; private set; }

        /// <summary>R-142 felling_saplings: after its first 21 days a stump gets a native sprout beside it, sized by the days since the
        /// fell (LandMarksRules.SaplingScale), placed only out of sight; it goes with the stump.</summary>
        private void Sapling(string key, Stump s)
        {
            float scale = LandMarksRules.SaplingScale((CampaignTime.Now.ToHours - s.Row.FellHours) / 24.0);
            if (scale <= 0f) return;
            string prefab = LandMarksRules.SaplingPrefab(key);
            if (!GameEntity.PrefabExists(prefab)) return;
            var off = LandMarksRules.SaplingOffset(key);
            var at = new Vec2(s.Row.X + off.X, s.Row.Y + off.Y);
            Vec3 p = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
            if (!Hidden(p)) return;
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp((float)(LandMarksRules.Hash01(key + "#yaw") * Math.PI * 2.0));
            f.rotation.ApplyScaleLocal(new Vec3(scale, scale, scale));
            f.origin = p;
            s.Sapling = GameEntity.Instantiate(Mission.Scene, prefab, f);
            if (s.Sapling != null) SaplingsPlaced++;
        }

        /// <summary>The mission's end: the scene goes with everything in it, so what we placed (falling and lying trunks, the lying
        /// trunks' bodies, stumps, saplings, the chopping point) is left to the scene's own clear, as the flora bodies are; we only
        /// let go of it. Removing them here ran after the world exit had turned the scene's entity-removed callback off
        /// (exit_skip_agent_notify), and a lying trunk's body (a variable-rate physics body) then crashed the exit: vc16 run
        /// 20261202_135634, read of 0x0 at Native+0x4B1261 (an entity's frame read, the entity's +0x28 gone) in
        /// Mission.OnMissionStateFinalize, with one trunk lying at the exit. Removals in play (RemoveLying, stumps out) are unchanged.</summary>
        private void DropAll()
        {
            if (_chopping) Stop("off");
            _pointEntity = null;
            _point = null;
            _hasTarget = false;
            _falls.Clear();
            _lying.Clear();
            _lyingBodies.Clear();
            _stumps.Clear();
        }

        protected override void OnEndMission() => DropAll();

        private void Sound(string ev, Vec3 at, int agent)
        {
            try { Mission.MakeSound(SoundEvent.GetEventIdFromString(ev), at, false, true, agent, -1); } catch (Exception) { }
        }

        private void Burst(string[] systems, Vec3 at)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = at;
                foreach (string ps in systems) Mission.AddParticleSystemBurstByName(ps, f, false);
            }
            catch (Exception) { }
        }
    }

    /// <summary>flora_kinds.xml's variations per (kind, season): the meta mesh a felled tree's copy is made of and its bounding
    /// radius. Read once on a worker when tree_felling is on (1.5 MB; never on the main thread).</summary>
    internal static class KindMeshes
    {
        private static volatile Dictionary<string, List<(string Mesh, float Radius)>> _table;
        private static Task _reading;

        /// <summary>Whether the table is read (until then every lookup is null).</summary>
        public static bool Ready => _table != null;

        public static void Begin()
        {
            if (_table != null || _reading != null) return;
            _reading = Task.Run(() =>
            {
                var t = new Dictionary<string, List<(string, float)>>(StringComparer.Ordinal);
                try
                {
                    foreach (string m in new[] { "Native", "SandBoxCore", "SandBox", "NavalDLC" })
                    {
                        string f = Path.Combine(BasePath.Name, "Modules", m, "ModuleData", "flora_kinds.xml");
                        if (File.Exists(f)) Read(f, t);
                    }
                    // (far_tree_bodies_near: our module's own kinds, the map-wide woods; see FloraBodiesInit)
                    string own = Path.Combine(ModulePaths.Own, "ModuleData", "flora_kinds.xml");
                    if (BattleSettings.FarTreeBodiesNear && File.Exists(own)) Read(own, t);
                    _table = t;
                    Log.Info($"felling: flora_kinds read, {t.Count} (kind, season) pairs");
                }
                catch (Exception e) { Log.Info($"felling: flora_kinds unreadable: {e.GetType().Name}: {e.Message}"); _table = t; }
            });
        }

        private static void Read(string file, Dictionary<string, List<(string, float)>> into)
        {
            var inv = CultureInfo.InvariantCulture;
            string kind = null, season = null;
            using (XmlReader r = XmlReader.Create(file, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true }))
            {
                while (r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element) continue;
                    if (r.Name == "flora_kind") kind = r.GetAttribute("name");
                    else if (r.Name == "seasonal_kind") season = r.GetAttribute("season");
                    else if (r.Name == "flora_variation" && kind != null)
                    {
                        string key = kind + "|" + (season ?? "summer");
                        if (!into.TryGetValue(key, out var list)) into[key] = list = new List<(string, float)>();
                        float.TryParse(r.GetAttribute("bb_radius"), NumberStyles.Float, inv, out float bb);
                        list.Add((r.GetAttribute("name"), bb));
                    }
                }
            }
        }

        private static (string Mesh, float Radius)? Of(string kind, string season, int variation)
        {
            var t = _table;
            if (t == null || kind == null) return null;
            if (!t.TryGetValue(kind + "|" + season, out var list) && !t.TryGetValue(kind + "|summer", out list)) return null;
            if (list.Count == 0) return null;
            return list[variation >= 0 && variation < list.Count ? variation : 0];
        }

        public static string Mesh(string kind, string season, int variation) => Of(kind, season, variation)?.Mesh;
        public static float Radius(string kind, string season, int variation) => Of(kind, season, variation)?.Radius ?? 0f;
    }

    /// <summary>"[F] Fell the tree" at a cell tree the player faces (the interaction framework).</summary>
    public class FellHandler : IInteractionHandler
    {
        public string Id => "fell";

        public bool CanInteract(Agent player, IFocusable target, out TextObject verb)
        {
            verb = new TextObject("{=cwe_fell_tree}Fell the tree");
            Felling f = Felling.Instance;
            if (!BattleSettings.TreeFelling || f == null || f.Chopping || f.Point == null || player.MountAgent != null) return false;
            return target is UsableMissionObject u && u == f.Point;
        }

        public bool Interact(Agent player, IFocusable target) => Felling.Instance?.Start(player) == true;
    }

    /// <summary>The felled trees, saved (one string, FellingRules.Write; at most 300, regrown ones dropped daily), and the set the flora
    /// worker filters by swapped in on load and on each fell.</summary>
    public sealed class FellingBehavior : CampaignBehaviorBase
    {
        private List<FelledRow> _rows = new List<FelledRow>();
        private string _saved = "";

        public static FellingBehavior Instance => Campaign.Current?.GetCampaignBehavior<FellingBehavior>();
        public IReadOnlyList<FelledRow> Rows => _rows;

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
        }

        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving) _saved = FellingRules.Write(SceneName(), _rows);
            dataStore.SyncData("cwe_felled", ref _saved);
            if (!dataStore.IsLoading) return;
            _rows = FellingRules.Trim(FellingRules.Parse(_saved, out string scene), CampaignTime.Now.ToHours);
            if (scene.Length > 0 && scene != SceneName()) Log.Info($"felling: the save's {_rows.Count} felled trees were cut in {scene}, this world is {SceneName()}: kept, a row matching no tree here does nothing");
            Publish();
        }

        internal void Note(FelledRow r)
        {
            _rows.Add(r);
            _rows = FellingRules.Trim(_rows, CampaignTime.Now.ToHours);
            Publish();
        }

        private void Daily()
        {
            int n = _rows.Count;
            _rows = FellingRules.Trim(_rows, CampaignTime.Now.ToHours);
            if (_rows.Count != n) { Log.Info($"felling: {n - _rows.Count} felled trees grown back"); Publish(); }
        }

        private void Publish() => NativeSettlementLoader.Felled = new FelledSet(_rows);

        private static string SceneName()
        {
            try { return Mission.Current?.SceneName ?? ""; } catch (Exception) { return ""; }
        }
    }
}
