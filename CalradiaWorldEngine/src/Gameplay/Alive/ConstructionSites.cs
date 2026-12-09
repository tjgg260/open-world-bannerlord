using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// A town building something shows it (ALIVE_WORLD 8.4a; battle_settings town_construction). When the visited town has a project in
    /// hand (Town.CurrentBuilding: BuildingProgress against its construction cost) a building site stands on open ground inside the
    /// town -- the most isolated of its people's spots, at least <see cref="FromCentre"/> m from the centre, ground checked free of any
    /// roof -- a native scaffold in the stage the work has reached (castle_scaffold_a_00..03 by quarters of the cost), timber and
    /// sacks beside it, and two or three of the town's men at work (the repair pose). When the project is finished or another is
    /// begun the site is taken up and made afresh. Only the visited town; laid out of the player's sight. This is the first cut: a
    /// single site, not on the builder's slots (that is a world rebuild).
    /// </summary>
    public class ConstructionSites : MissionLogic
    {
        public const float FromCentre = 25f, Isolation = 14f, Every = 3f;
        public static readonly string[] Stages = { "castle_scaffold_a_00", "castle_scaffold_a_01", "castle_scaffold_a_02", "castle_scaffold_a_03" };

        private string _town = "";
        private int _stage = -1;
        private string _project = "";
        private Vec2 _at = Vec2.Invalid;
        private readonly List<GameEntity> _props = new List<GameEntity>();
        private readonly List<Agent> _workers = new List<Agent>();
        private float _timer = 3f;

        public static ConstructionSites Instance => Mission.Current?.GetMissionBehavior<ConstructionSites>();
        public string Occasion { get; private set; } = "";
        public int Stage => _stage;
        public int PropsNow => _props.Count;
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        protected override void OnEndMission() => Take();

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"construction: {e.GetType().Name}: {e.Message}");
                _timer = 20f;
            }
        }

        private void Update()
        {
            Settlement s = Settlements.SettlementPresence.Instance?.Inside;
            Agent me = Mission.MainAgent;
            Building b = BattleSettings.TownConstruction && s != null && s.IsTown && me != null && me.IsActive() && !s.IsUnderSiege && !Interiors.Interiors.IsInside && s.Town != null && s.Town.BuildingsInProgress.Count > 0 ? s.Town.BuildingsInProgress.Peek() : null;
            if (b == null) { if (_town.Length > 0) { Take(); _town = ""; _project = ""; _stage = -1; Occasion = ""; } return; }
            int cost = Math.Max(1, b.GetConstructionCost());
            int stage = Math.Min(Stages.Length - 1, (int)(4f * Math.Min(0.999f, b.BuildingProgress / cost)));
            string project = b.BuildingType?.StringId ?? "";
            if (s.StringId == _town && project == _project && stage == _stage && _props.Count > 0) { Tend(); return; }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            var table = AliveSpots.Table(Mission);
            if (loader == null || table == null || !loader.StreamComplete(s.StringId) || !table.TryGetValue(s.StringId, out List<Spot> spots)) return;
            if (s.StringId != _town || project != _project || !_at.IsValid)
            {
                // construction_site_once: a town and project whose search found no site is not searched again this
                // mission (the spot table is static and the town has finished streaming): the failed O(n^2) search
                // cost 11-14 ms every 30 s for the whole visit in Sargot (relay audit 11-12 item 8)
                bool once = BattleSettings.ConstructionSiteOnce;
                string key = s.StringId + "|" + project;
                if (once && _noSite.Contains(key)) { _timer = 30f; return; }
                Take();
                _at = once ? SiteFast(s.StringId, spots) : Site(s.StringId, spots);
                if (!_at.IsValid)
                {
                    if (once && _noSite.Add(key)) Log.Info($"construction: no open site at {s.Name} for {project}; not searched again this visit (construction_site_once)");
                    _timer = 30f;
                    return;
                }
                _town = s.StringId;   // (the site is chosen once; the laying waits for an unseen moment)
                _project = project;
            }
            Vec3 ground = new Vec3(_at.x, _at.y, Mission.Scene.GetTerrainHeight(_at, true));
            if (!AlivePeople.Hidden(ground)) return;   // laid out of sight
            // (a changed stage: the old scaffold is swapped where it stands, once out of sight)
            foreach (GameEntity e in _props) { World.ProbeTiles.Unplace(e); try { e.Remove(0); } catch (Exception) { } }
            _props.Clear();
            _stage = stage;
            Lay(s, b, stage);
            Occasion = $"{b.BuildingType?.Name} at {s.Name}, stage {stage + 1} of {Stages.Length} ({b.BuildingProgress:F0} of {cost})";
            Log.Info($"construction: {Occasion} at ({_at.x:F0},{_at.y:F0}), {_props.Count} props, {_workers.Count} workers");
        }

        /// <summary>The most isolated spot of the town's people that is open ground: nothing standing over a 3 x 3 grid of its square.</summary>
        private Vec2 Site(string id, List<Spot> spots)
        {
            var (centre, reach) = AliveSpots.Of(id, spots);
            Vec2 best = Vec2.Invalid;
            float bestIso = Isolation;
            var pts = spots.Select(x => x.At.AsVec2).ToList();
            foreach (Vec2 p in pts)
            {
                if ((p - centre).Length < FromCentre) continue;
                float iso = pts.Where(q => q != p).Select(q => (q - p).Length).DefaultIfEmpty(100f).Min();
                if (iso <= bestIso) continue;
                if (!Clear(p)) continue;
                bestIso = iso;
                best = p;
            }
            return best;
        }

        private readonly HashSet<string> _noSite = new HashSet<string>();

        /// <summary>Site's answer by a plain loop: squared distances, and a spot's neighbour scan stops as soon as one
        /// neighbour is no farther than the best isolation so far (that spot cannot win). The same spot as Site.</summary>
        private Vec2 SiteFast(string id, List<Spot> spots)
        {
            var (centre, reach) = AliveSpots.Of(id, spots);
            Vec2 best = Vec2.Invalid;
            float bestIso = Isolation;
            int n = spots.Count;
            var pts = new Vec2[n];
            for (int i = 0; i < n; i++) pts[i] = spots[i].At.AsVec2;
            float fromSq = FromCentre * FromCentre;
            for (int i = 0; i < n; i++)
            {
                Vec2 p = pts[i];
                if ((p - centre).LengthSquared < fromSq) continue;
                float bestSq = bestIso * bestIso, minSq = float.MaxValue;
                bool any = false;
                for (int j = 0; j < n; j++)
                {
                    Vec2 q = pts[j];
                    if (q == p) continue;
                    any = true;
                    float d = (q - p).LengthSquared;
                    if (d < minSq) { minSq = d; if (minSq <= bestSq) break; }
                }
                float iso = any ? (float)Math.Sqrt(minSq) : 100f;
                if (iso <= bestIso) continue;
                if (!Clear(p)) continue;
                bestIso = iso;
                best = p;
            }
            return best;
        }

        private static bool Clear(Vec2 p)
        {
            Scene scene = Mission.Current.Scene;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vec2 q = p + new Vec2(i * 4f, j * 4f);
                    float ground = scene.GetTerrainHeight(q, true);
                    float level = scene.GetWaterLevelAtPosition(q, true, true);
                    if (level > -1000f && level > ground - 0.3f) return false;
                    var from = new Vec3(q.x, q.y, ground + 14f);
                    var to = new Vec3(q.x, q.y, ground + 0.4f);
                    if (scene.RayCastForClosestEntityOrTerrain(from, to, out float dist, out WeakGameEntity hit, 0.01f, BodyFlags.None) && hit.IsValid && dist < 13f) return false;   // a roof, a wall, a cart
                }
            return true;
        }

        private void Lay(Settlement s, Building b, int stage)
        {
            Place(Stages[stage], _at, 0f);
            Place("bd_planks_a", _at + new Vec2(7f, 2f), 0.4f);
            Place("bd_planks_a", _at + new Vec2(7.5f, 4f), 0.2f);
            Place("bd_sack_a", _at + new Vec2(-6f, 3f), 1.1f);
            Place("bd_sack_a", _at + new Vec2(-6.8f, 4.2f), 0.4f);
            if (_workers.Count == 0)
            {
                for (int i = 0; i < 3; i++)
                {
                    Vec2 w = _at + new Vec2(-3f + 3f * i, -5.5f);
                    Agent a = AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, new Vec3(w.x, w.y, Mission.Scene.GetTerrainHeight(w, true))), new Vec2(0f, 1f), true);
                    if (a == null) continue;
                    a.SetMaximumSpeedLimit(0.01f, false);
                    var act = ActionIndexCache.Create("act_repair");
                    if (MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) a.SetActionChannel(0, in act, true);
                    _workers.Add(a);
                }
            }
        }

        private void Place(string prefab, Vec2 at, float yaw)
        {
            try
            {
                if (!GameEntity.PrefabExists(prefab)) return;
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(yaw);
                f.origin = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true));
                GameEntity e = GameEntity.Instantiate(Mission.Scene, prefab, f, true);
                if (e != null) { _props.Add(e); World.ProbeTiles.Place(e, prefab); }
            }
            catch (Exception ex) { Log.Info($"construction: {prefab} not placed: {ex.Message}"); }
        }

        /// <summary>Workers lost (a fight, a fade) are not replaced mid-visit; their count is only for the log.</summary>
        private void Tend() => _workers.RemoveAll(a => a == null || !a.IsActive());

        private void Take()
        {
            foreach (GameEntity e in _props) { World.ProbeTiles.Unplace(e); try { e.Remove(0); } catch (Exception) { } }
            _props.Clear();
            foreach (Agent a in _workers) { try { if (a != null && a.IsActive()) a.FadeOut(false, true); } catch (Exception) { } }
            _workers.Clear();
            _at = Vec2.Invalid;
        }
    }
}
