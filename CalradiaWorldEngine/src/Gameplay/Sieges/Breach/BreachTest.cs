using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CampaignSettlement = TaleWorlds.CampaignSystem.Settlements.Settlement;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// The breach slices' checks inside the unattended siege test (SiegeCampaignTest, "siegecampaign"); each flag switches
    /// its slice on for the run (SiegeModule.TestSettings):
    /// <list type="bullet">
    /// <item>breachprobe (B1): 24 points round the walls probed, fit or reject with the reason logged; at least one fits.</item>
    /// <item>breachplan (B2-B4): the two best-fitting spots (different lanes where possible) planned and built as ladders;
    ///   the plan's save rows round-trip; in the assault the generated ladders are in the lanes, the climb's B0 join is
    ///   logged, and each ladder's state (raised, climbed) is followed. ladderat&lt;x&gt;,&lt;y&gt; plans that spot as well.</item>
    /// <item>breachtower (B5): one spot as a tower too.</item>
    /// <item>walls0 (W1): every campaign wall section at 0 before the assault: the layer's breachable sections break, the
    ///   lanes turn breaches.</item>
    /// <item>wallhp&lt;n&gt; (W3/W4): wall pools at n hit points; 60 s into the assault, if no stone has breached a wall, stones are
    ///   simulated on the first lane's wall until it breaks (native section or runtime breach), the face switch's time and
    ///   the lane's state logged.</item>
    /// </list>
    /// </summary>
    public static class BreachTest
    {
        private static bool Flag(string f) => AutoTest.Arguments.Contains(f);
        private static bool Any(string prefix) => AutoTest.Arguments.Any(a => a.StartsWith(prefix));
        private static List<BreachSpot> _fits = new List<BreachSpot>();
        private static bool _simulated, _lanesChecked, _wallsChecked;
        private static string _last = "";

        public static IEnumerable<float> Camp(Mission mission, CampaignSettlement s, SiegeLayer layer, Action<string> record, Action<bool, string> check)
        {
            if (layer == null) yield break;
            _fits.Clear();
            _simulated = _lanesChecked = _wallsChecked = false;
            if (Flag("probedump"))
            {
                record("--- breach points: probe dump at the native ladders' feet");
                foreach (SiegeLadder l in layer.Objects.OfType<SiegeLadder>())
                {
                    Vec2 at = l.GameEntity.GlobalPosition.AsVec2;
                    record("  " + WallProbe.Probe(mission, layer, at));
                    foreach (string line in WallProbe.Dump(mission, layer, at)) record("    " + line);
                    yield return 0.05f;
                }
            }
            if (Flag("breachprobe") || Flag("breachplan") || Flag("breachtower") || Any("ladderat"))
            {
                record("--- breach points: probe");
                int fit = 0;
                foreach (Vec2 p in WallProbe.Stretches(layer, 24))
                {
                    BreachSpot spot = WallProbe.Probe(mission, layer, p, _fits.Select(f => f.Foot));
                    record("  probe " + spot);
                    if (spot.Ok) { fit++; _fits.Add(spot); }
                    yield return 0.05f;
                }
                check(fit > 0, $"breach probe: {fit} of {WallProbe.Stretches(layer, 24).Count()} wall stretches fit a ladder");
            }
            if (Flag("breachplan") || Flag("breachtower") || Any("ladderat"))
            {
                record("--- breach points: plan and build");
                var picks = _fits.GroupBy(f => f.Side).Select(g => g.OrderBy(f => f.Slope).First()).Take(2).ToList();
                if (picks.Count < 2) picks = _fits.Take(2).ToList();
                var spots = picks.Select(p => (p.At, "ladder")).ToList();
                foreach (string a in AutoTest.Arguments.Where(a => a.StartsWith("ladderat")))
                {
                    string[] xy = a.Substring(8).Split(',');
                    if (xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
                        float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) spots.Add((new Vec2(x, y), "ladder"));
                }
                if (Flag("breachtower") && _fits.Count > 2) spots.Add((_fits.Last().At, "tower"));
                foreach ((Vec2 at, string kind) in spots) BreachPlan.Add(s.StringId, at, kind);
                long imports = BreachNav.Imports;
                List<BreachPoints.Built> built = BreachPoints.BuildPlannedNow(mission, layer);
                foreach (BreachPoints.Built b in built)
                {
                    record($"  {b.Kind} at ({b.Spot.At.x:F0},{b.Spot.At.y:F0}): {(b.Engine != null ? "BUILT" : "not built")} -- {b.Note}");
                    if (b.Kind == "ladder") check(b.Engine != null || !b.Spot.Ok, $"a fitting ladder spot is built ({b.Spot.Side} lane)");
                }
                check(BreachNav.Imports - imports <= 1, $"the spots' navmesh in one import ({BreachNav.Imports - imports} imports, {BreachNav.WorstImportMs} ms worst)");
                yield return 1f;
                List<string> rows = BreachPlan.Rows();
                int n = BreachPlan.SpotsOf(s.StringId).Count();
                check(BreachPlan.Load(rows) == rows.Count && BreachPlan.SpotsOf(s.StringId).Count() == n, $"the plan's save rows round-trip ({rows.Count} rows)");
            }
            if (Flag("walls0"))
            {
                for (int i = 0; i < s.SettlementWallSectionHitPointsRatioList.Count; i++) s.SetWallSectionHitPointsRatioAtIndex(i, 0f);
                record($"  walls0: every campaign wall section at 0 ({s.SettlementWallSectionHitPointsRatioList.Count} sections)");
            }
        }

        /// <summary>Every half second of the assault.</summary>
        public static void Tick(Mission mission, SiegeAssault a, float t, Action<string> record, Action<bool, string> check)
        {
            if (a == null) return;
            if (!_lanesChecked && t > 2f && BreachPoints.Of(a.Layer).Count > 0)
            {
                _lanesChecked = true;
                foreach (BreachPoints.Built b in BreachPoints.Of(a.Layer).Where(x => x.Engine != null))
                {
                    var side = ((IPrimarySiegeWeapon)b.Engine).WeaponSide;
                    SiegeLane lane = TeamAISiegeComponent.SiegeLanes?.FirstOrDefault(l => l.LaneSide == side);
                    check(lane != null && lane.PrimarySiegeWeapons.Contains((IPrimarySiegeWeapon)b.Engine), $"the {b.Kind} at ({b.Spot.Foot.x:F0},{b.Spot.Foot.y:F0}) is in lane {side}");
                }
            }
            if (!_wallsChecked && t > 5f && Flag("walls0"))
            {
                _wallsChecked = true;
                var lanes = TeamAISiegeComponent.SiegeLanes;
                check(lanes != null && lanes.Any(l => l.IsBreach), $"walls0: breach lanes {string.Join(", ", lanes?.Where(l => l.IsBreach).Select(l => l.LaneSide.ToString()) ?? new string[0])}");
            }
            if (BattleSettings.SiegeWallDamage && !_simulated && t > 60f && WallBreaches.All.All(p => !p.Breached) && Any("wallhp"))
            {
                _simulated = true;
                SiegeLane lane = TeamAISiegeComponent.SiegeLanes?.FirstOrDefault(l => l.DefensePoints.OfType<WallSegment>().Any());
                WallSegment w = lane?.DefensePoints.OfType<WallSegment>().FirstOrDefault();
                // A runtime breach first (a native one is native code), away from the ladders if there is one.
                var ladders = a.Layer.Objects.OfType<SiegeLadder>().Select(l => l.GameEntity.GlobalPosition).ToList();
                bool Clear(WallBreaches.Pool p) => ladders.All(l => (l.AsVec2 - p.Centre.AsVec2).Length >= WallBreaches.LadderGap);
                WallBreaches.Pool pool = WallBreaches.All.FirstOrDefault(p => p.Piece != null && Clear(p)) ?? WallBreaches.All.FirstOrDefault(p => p.Piece != null) ?? WallBreaches.All.FirstOrDefault();
                Vec3 at = pool?.Centre ?? w?.GameEntity.GlobalPosition ?? Vec3.Invalid;
                if (!at.IsValid) { record("  wallhp: no wall to hit"); return; }
                record($"  wallhp: no stone breached a wall in 60 s ({WallBreaches.StoneHits} hits); simulating stones at ({at.x:F0},{at.y:F0})");
                WallBreaches.Pool hit = null;
                for (int i = 0; i < 40 && (hit == null || !hit.Breached); i++) hit = WallBreaches.Hit(mission, at, null, BattleSettings.SiegeWallStoneDamage);
                check(hit != null && hit.Breached, $"the wall breaks under stones: {hit?.Note ?? "no wall pool there"}");
            }
            _last = BreachPoints.Of(a.Layer).Count == 0 && WallBreaches.All.Count == 0 ? "" :
                string.Join("; ", BreachPoints.Of(a.Layer).Where(b => b.Engine != null).Select(b =>
                    $"{b.Kind} {b.Spot.Side} ({b.Spot.Foot.x:F0},{b.Spot.Foot.y:F0}): {(b.Engine is SiegeLadder l ? l.State.ToString() : b.Engine is SiegeTower tw ? (tw.HasArrivedAtTarget ? "arrived" : "moving") : "")}" +
                    $"{(b.Engine.IsDisabled ? " disabled" : "")}, users {b.Engine.UserCountNotInStruckAction}")) + "; " + WallBreaches.Report();
        }

        public static void After(Action<string> record, Action<bool, string> check)
        {
            if (_last.Length > 0) record("  breach points and walls at the end: " + _last);
        }
    }
}
