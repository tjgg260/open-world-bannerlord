using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// Scaffolds on the walls a siege broke (battle_settings war_wall_scaffolds; WISHLIST_WORLD 2, "town walls' scaffolds"). The campaign keeps
    /// a hit-point ratio for each of a town's or castle's wall sections (Settlement.SettlementWallSectionHitPointsRatioList; the siege
    /// layer breaks the sections that reach 0, and native's Town daily tick brings each back by a few per cent a day). While a section is
    /// under full health and the settlement is at peace, the wall pieces of its stretch of the circuit -- the sections are taken in
    /// order round from the outer gate, as the siege layer maps them (Sieges/Breach/WallBreaches.MapHitPoints) -- stand in native's
    /// castle scaffolds (castle_scaffold_a_00..03: the more of the health is back, the further the scaffold has risen) pulled in against
    /// their inner face, with timber and sacks beside them. They come and go as the ratios change (re-laid out of sight), and the
    /// repair crews (<see cref="RepairCrews"/>) work at them. Only settlements near the player and fully streamed.
    /// </summary>
    public class WallScaffolds : MissionLogic
    {
        public const float ShowMetres = 650f, Whole = 0.98f, Inward = 2.6f, Every = 3f;
        public const int MaxScaffolds = 12;

        private static readonly Regex WallPiece = new Regex(@"^[a-z]+_castle_(wall|corner|tower)_[a-z0-9_]*l[1-3]$", RegexOptions.Compiled);

        /// <summary>A scaffold laid, and the two places beside it where its workers stand.</summary>
        public sealed class Site
        {
            public Vec2 At, Facing;
            public Vec2 Left, Right;
        }

        private sealed class Dressing
        {
            public string Key;
            public readonly List<GameEntity> Props = new List<GameEntity>();
            public readonly List<Site> Sites = new List<Site>();
        }

        private readonly Dictionary<Settlement, Dressing> _shown = new Dictionary<Settlement, Dressing>();
        private float _timer = 3f;

        public static WallScaffolds Instance => Mission.Current?.GetMissionBehavior<WallScaffolds>();
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;
        public int PropsShown => _shown.Values.Sum(d => d.Props.Count);
        public int Standing => _shown.Values.Sum(d => d.Sites.Count);

        /// <summary>The scaffolds standing at a settlement now (the repair crews work at them).</summary>
        public IReadOnlyList<Site> SitesOf(Settlement s) => s != null && _shown.TryGetValue(s, out Dressing d) ? d.Sites : (IReadOnlyList<Site>)new Site[0];

        internal static bool IsWallPiece(string prefab) =>
            !prefab.Contains("damaged") && !prefab.Contains("heap") && !prefab.Contains("ruinous") && !prefab.Contains("stair") && WallPiece.IsMatch(prefab);

        protected override void OnEndMission()
        {
            foreach (Settlement s in _shown.Keys.ToList()) Take(s);
            base.OnEndMission();
        }

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"wall scaffolds: {e.GetType().Name}: {e.Message}");
                _timer = 20f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!BattleSettings.WarMarks || !BattleSettings.WarWallScaffolds || me == null || !me.IsActive() || Campaign.Current == null || OpenWorldCampaignContext.Current == null)
            {
                foreach (Settlement s in _shown.Keys.ToList()) Take(s);
                return;
            }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            if (loader == null) return;
            Vec2 here = me.Position.AsVec2;
            foreach (Place p in WorldPlaces.All)
            {
                Settlement s = p.Settlement;
                if (s == null || !(s.IsTown || s.IsCastle)) continue;
                string key = null;
                if ((p.Centre - here).Length < ShowMetres && !s.IsUnderSiege && loader.StreamComplete(p.Id)) key = KeyOf(s);
                _shown.TryGetValue(s, out Dressing had);
                if (key == null)
                {
                    if (had != null) Take(s);
                    continue;
                }
                if (had != null && had.Key == key) continue;
                // A change of stage is laid out of sight; the first dressing goes up with the streamed town.
                if (had != null && had.Props.Count > 0 && !AlivePeople.Hidden(new Vec3(p.Centre.x, p.Centre.y, me.Position.z))) continue;
                if (had != null) Take(s);
                _shown[s] = Dress(p, loader, key);
            }
        }

        /// <summary>The wall sections' health in eighths, or null when the walls are whole.</summary>
        private static string KeyOf(Settlement s)
        {
            var ratios = s.SettlementWallSectionHitPointsRatioList;
            if (ratios == null || ratios.Count == 0) return null;
            bool any = false;
            for (int i = 0; i < ratios.Count; i++) if (ratios[i] < Whole) { any = true; break; }
            if (!any) return null;
            var chars = new char[ratios.Count];
            for (int i = 0; i < chars.Length; i++) chars[i] = (char)('a' + Math.Min(8, (int)(ratios[i] * 8f)));
            return new string(chars);
        }

        private Dressing Dress(Place p, NativeSettlementLoader loader, string key)
        {
            var d = new Dressing { Key = key };
            var ratios = p.Settlement.SettlementWallSectionHitPointsRatioList;
            List<(string Prefab, MatrixFrame Frame)> pieces = loader.PropFrames(p.Id, IsWallPiece);
            if (pieces.Count == 0 || ratios.Count == 0) { Log.Info($"wall scaffolds: {p.Settlement.Name} -- no wall pieces in the world data"); return d; }
            Vec2 centre = loader.Centre(p.Id);
            if (!centre.IsValid) centre = p.Centre;
            // The outer gate: the one farthest from the centre; the sections run round from it, as the siege layer maps them.
            double a0 = 0.0;
            List<Vec3> gates = loader.GatePositions(p.Id);
            if (gates.Count > 0) a0 = Bearing(centre, gates.OrderByDescending(g => (g.AsVec2 - centre).LengthSquared).First().AsVec2);
            var ordered = pieces.OrderBy(x => Mod(a0 - Bearing(centre, x.Frame.origin.AsVec2), 2 * Math.PI)).ToList();
            int n = ratios.Count;
            var rng = new Random(p.Id.GetHashCode());
            for (int section = 0; section < n && d.Sites.Count < MaxScaffolds; section++)
            {
                float ratio = ratios[section];
                if (ratio >= Whole) continue;
                // This section's stretch of the circuit: pieces j with floor(j * n / count) == section.
                var mine = new List<(string Prefab, MatrixFrame Frame)>();
                for (int j = 0; j < ordered.Count; j++) if (Math.Min(n - 1, j * n / ordered.Count) == section) mine.Add(ordered[j]);
                if (mine.Count == 0) continue;
                int take = ratio < 0.5f && mine.Count > 2 ? 2 : 1;
                for (int k = 0; k < take; k++)
                {
                    var piece = mine[Math.Min(mine.Count - 1, mine.Count / 2 + (k == 0 ? 0 : 1))];
                    Vec2 o = piece.Frame.origin.AsVec2;
                    Vec2 inward = (centre - o).LengthSquared > 1f ? (centre - o).Normalized() : new Vec2(0f, 1f);
                    Vec2 at = o + inward * Inward;
                    Vec3 fwd = piece.Frame.rotation.f;
                    float yaw = MathF.Atan2(-fwd.x, fwd.y);
                    int stage = Math.Max(0, Math.Min(ConstructionSites.Stages.Length - 1, (int)(ratio * ConstructionSites.Stages.Length)));
                    Put(d, ConstructionSites.Stages[stage], at, yaw);
                    Vec2 along = new Vec2(-inward.y, inward.x);
                    Put(d, rng.Next(2) == 0 ? "bd_planks_a" : "bd_wood_heap_a", at + along * 6f + inward * 0.5f, yaw + 0.4f);
                    Put(d, "bd_sack_a", at - along * 5.5f + inward * 0.8f, yaw + 1.1f);
                    d.Sites.Add(new Site { At = at, Facing = -inward, Left = at + inward * 1.6f + along * 2.4f, Right = at + inward * 1.6f - along * 2.4f });
                }
            }
            Log.Info($"wall scaffolds: {p.Settlement.Name} -- {d.Sites.Count} scaffolds, {d.Props.Count} pieces ({key}: {ratios.Count} sections, {pieces.Count} wall pieces)");
            return d;
        }

        private static double Bearing(Vec2 c, Vec2 p) => Math.Atan2(p.y - c.y, p.x - c.x);
        private static double Mod(double a, double m) => ((a % m) + m) % m;

        private static void Put(Dressing d, string prefab, Vec2 at, float yaw)
        {
            try
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.rotation.RotateAboutUp(yaw);
                f.origin = new Vec3(at.x, at.y, Mission.Current.Scene.GetTerrainHeight(at, true));
                GameEntity e = BattleSites.Make(prefab, f);
                if (e != null) d.Props.Add(e);
            }
            catch (Exception ex) { Log.Info($"wall scaffolds: {prefab} not placed: {ex.Message}"); }
        }

        private void Take(Settlement s)
        {
            if (!_shown.TryGetValue(s, out Dressing d)) return;
            foreach (GameEntity e in d.Props) { try { e.Remove(0); } catch (Exception) { } }
            _shown.Remove(s);
        }
    }

    /// <summary>
    /// Repair crews (battle_settings war_repair_crews; WISHLIST_WORLD 2, "repair workers at sp_npc_repair_set"). By day, workers of the
    /// settlement hammer at its repairs, in the repair pose of a building site (act_repair): two at each wall scaffold
    /// (<see cref="WallScaffolds"/>), and at the settlement's own repair spots (sp_npc_repair_set / _upside_set of the native scene)
    /// while it shows a sack (<see cref="TownScarsBehavior"/>: up to five, fewer as the scars fade) or, a village, while it is being
    /// rebuilt (four, then two). They appear out of the player's sight, go at dusk, when the settlement is besieged or raided or when the
    /// player leaves. Only the settlements near the player.
    /// </summary>
    public class RepairCrews : MissionLogic
    {
        public const float ShowMetres = 500f, KeepMetres = 650f, Every = 3f;
        public const int MaxSpots = 5;

        private sealed class Crew
        {
            public readonly List<(Vec3 At, Vec2 Facing, Agent Agent)> Posts = new List<(Vec3, Vec2, Agent)>();
        }

        private readonly Dictionary<Settlement, Crew> _crews = new Dictionary<Settlement, Crew>();
        private float _timer = 3f;

        public static RepairCrews Instance => Mission.Current?.GetMissionBehavior<RepairCrews>();
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;
        public int Working => _crews.Values.Sum(c => c.Posts.Count(p => p.Agent != null && p.Agent.IsActive()));
        public int Posts => _crews.Values.Sum(c => c.Posts.Count);

        protected override void OnEndMission()
        {
            foreach (Settlement s in _crews.Keys.ToList()) Release(s);
            base.OnEndMission();
        }

        public override void OnMissionTick(float dt)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = Every;
            try { Update(); }
            catch (Exception e)
            {
                Log.Info($"repair crews: {e.GetType().Name}: {e.Message}");
                _timer = 20f;
            }
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (!BattleSettings.WarMarks || !BattleSettings.WarRepairCrews || me == null || !me.IsActive() || Campaign.Current == null || OpenWorldCampaignContext.Current == null || Interiors.Interiors.IsInside)
            {
                foreach (Settlement s in _crews.Keys.ToList()) Release(s);
                return;
            }
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            var table = AliveSpots.Table(Mission);
            if (loader == null || table == null) return;
            bool day = !Weather.Darkness.IsDark;
            Vec2 here = me.Position.AsVec2;
            foreach (Settlement gone in _crews.Keys.ToList())
            {
                Place pl = WorldPlaces.All.FirstOrDefault(x => x.Settlement == gone);
                if (!day || pl == null || (pl.Centre - here).Length > KeepMetres || Busy(gone, loader)) Release(gone);
            }
            if (!day) return;
            foreach (Place p in WorldPlaces.All)
            {
                Settlement s = p.Settlement;
                if (s == null || (p.Centre - here).Length > ShowMetres || Busy(s, loader) || !loader.StreamComplete(p.Id)) continue;
                if (!_crews.TryGetValue(s, out Crew crew)) crew = null;
                List<(Vec3 At, Vec2 Facing)> want = Wanted(s, p, table);
                if (want.Count == 0)
                {
                    if (crew != null) Release(s);
                    continue;
                }
                if (crew == null) { crew = new Crew(); _crews[s] = crew; }
                // The posts: those no longer wanted go; new ones are manned one at a time, out of sight.
                foreach (var post in crew.Posts.ToList())
                {
                    if (!want.Any(w => (w.At - post.At).LengthSquared < 4f)) { Dismiss(post.Agent); crew.Posts.Remove(post); }
                }
                for (int i = 0; i < crew.Posts.Count; i++)
                {
                    var post = crew.Posts[i];
                    if (post.Agent != null && post.Agent.IsActive()) continue;
                    // (A worker lost in a fight or faded is not replaced this visit.)
                    crew.Posts[i] = (post.At, post.Facing, null);
                }
                foreach (var w in want)
                {
                    if (crew.Posts.Any(x => (x.At - w.At).LengthSquared < 4f)) continue;
                    if (!AlivePeople.Hidden(w.At)) continue;
                    Agent a = AlivePeople.Spawn(Mission, s, AlivePeople.Kind.Adult, AlivePeople.Ground(Mission, w.At), w.Facing, true);
                    if (a == null) continue;
                    a.SetMaximumSpeedLimit(0.01f, false);
                    var act = ActionIndexCache.Create("act_repair");
                    if (MBActionSet.CheckActionAnimationClipExists(a.ActionSet, in act)) a.SetActionChannel(0, in act, true);
                    crew.Posts.Add((w.At, w.Facing, a));
                    Log.Info($"repair crews: a worker of {s.Name} at ({w.At.x:F0},{w.At.y:F0})");
                    break;   // one a visit of the timer
                }
            }
        }

        private static bool Busy(Settlement s, NativeSettlementLoader loader) =>
            s.IsUnderSiege || loader.IsUnderSiege(s.StringId) || Raids.RaidPresence.Emptied(s.StringId) || (s.IsVillage && s.Village.VillageState != Village.VillageStates.Normal && s.Village.VillageState != Village.VillageStates.Looted);

        /// <summary>Where the settlement's workers would stand now: at its wall scaffolds, and at its repair spots while it shows damage.</summary>
        private List<(Vec3 At, Vec2 Facing)> Wanted(Settlement s, Place p, Dictionary<string, List<Spot>> table)
        {
            var list = new List<(Vec3, Vec2)>();
            WallScaffolds walls = WallScaffolds.Instance;
            if (walls != null && BattleSettings.WarWallScaffolds)
            {
                foreach (WallScaffolds.Site site in walls.SitesOf(s))
                {
                    list.Add((GroundAt(site.Left), site.Facing));
                    list.Add((GroundAt(site.Right), site.Facing));
                }
            }
            int spots = 0;
            if (s.IsTown || s.IsCastle)
            {
                TownScarsBehavior scars = TownScarsBehavior.Instance;
                if (scars != null && scars.Scarred(s, out float age, out float lasts)) spots = Math.Max(1, (int)Math.Ceiling(MaxSpots * (1f - age / lasts)));
            }
            else if (s.IsVillage)
            {
                VillageScars.Scar scar = VillageScars.Instance?.Of(s);
                if (scar != null) spots = scar.Phase == VillageScars.Phase.Rebuilding ? 4 : scar.Phase == VillageScars.Phase.NewTimber ? 2 : 0;
            }
            if (spots > 0 && table.TryGetValue(s.StringId, out List<Spot> all))
            {
                var rng = new Random(s.StringId.GetHashCode());
                foreach (Spot sp in all.Where(x => x.Name == "sp_npc_repair_set" || x.Name == "sp_npc_repair_upside_set").OrderBy(_ => rng.Next()).Take(spots))
                    list.Add((sp.At, sp.Facing.LengthSquared > 0.01f ? sp.Facing.Normalized() : new Vec2(0f, 1f)));
            }
            return list;
        }

        private static Vec3 GroundAt(Vec2 at) => new Vec3(at.x, at.y, Mission.Current.Scene.GetTerrainHeight(at, true));

        private static void Dismiss(Agent a)
        {
            try { if (a != null && a.IsActive()) a.FadeOut(false, true); } catch (Exception) { }
        }

        private void Release(Settlement s)
        {
            if (!_crews.TryGetValue(s, out Crew c)) return;
            foreach (var post in c.Posts) Dismiss(post.Agent);
            _crews.Remove(s);
        }
    }
}
