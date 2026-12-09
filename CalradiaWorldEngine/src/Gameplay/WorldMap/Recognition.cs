using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// "Eventually you recognise your surroundings" (MAP_UI_DESIGN.md 9.5; user decision 2026-10-15: a quiet "X, ahead"
    /// line). In a region where the player has spent 12 hours or more:
    /// - a settlement within 2 km in front of them reads "Epicrotea, ahead" once visited, else "a walled town ahead"
    ///   ("a castle ahead", "a village ahead") until they enter it;
    /// - on a road whose next town (the sheet's road links) lies ahead and has been visited: "You recognise the road to
    ///   Epicrotea".
    /// Elsewhere nothing: only the eyes and the companions. Each line once per place per campaign day; shown as a plain
    /// log line (bottom left), never on the map. Checked every second, not inside settlements or interiors.
    /// </summary>
    internal sealed class Recognition
    {
        public const float FamiliarHours = 12f, AheadMetres = 2000f;
        private readonly Dictionary<string, float> _said = new Dictionary<string, float>();
        private float _timer;
        public string LastLine { get; private set; }
        public int Lines { get; private set; }

        public void Tick(float dt, Agent me, Vec2 at, bool inSettlement)
        {
            if ((_timer -= dt) > 0f) return;
            _timer = 1f;
            TravelFamiliarityBehavior fam = TravelFamiliarityBehavior.Instance;
            if (fam == null || me == null || inSettlement) return;
            Place region = WorldPlaces.RegionOf(at);
            if (region == null || fam.RegionHours("main", region.Id) < FamiliarHours) return;
            Vec2 facing = (me.HasMount ? me.MountAgent.LookDirection : me.LookDirection).AsVec2.Normalized();
            float day = (float)CampaignTime.Now.ToDays;
            // A settlement ahead.
            Place ahead = WorldPlaces.All.Where(q => q.Kind == "town" || q.Kind == "castle" || q.Kind == "village")
                .Select(q => (q, d: (q.Centre - at).Length)).Where(x => x.d < AheadMetres && x.d > x.q.Radius && Ahead(facing, x.q.Centre - at, 0.5f))
                .OrderBy(x => x.d).Select(x => x.q).FirstOrDefault();
            if (ahead != null)
            {
                string line = fam.Visits(ahead.Id) > 0 ? $"{ahead.Settlement.Name}, ahead"
                    : ahead.Kind == "town" ? "A walled town ahead" : ahead.Kind == "castle" ? "A castle ahead" : "A village ahead";
                Say("place:" + ahead.Id, line, day);
                return;
            }
            // The road to a town you know.
            WorldMapSheet s = WorldMapState.Sheet;
            if (s == null || !WorldPlaces.OnRoad(at)) return;
            MapRoadLink link = null;
            float best = 200f;
            foreach (MapRoadLink l in s.Links)
                for (int k = 1; k < l.Points.Length; k++)
                {
                    float d = SegmentDistance(at, l.Points[k - 1], l.Points[k]);
                    if (d < best)
                    {
                        best = d;
                        link = l;
                    }
                }
            if (link == null) return;
            Place a = WorldPlaces.ById.TryGetValue(link.A, out Place pa) ? pa : null, c = WorldPlaces.ById.TryGetValue(link.C, out Place pc) ? pc : null;
            Place toward = new[] { a, c }.Where(q => q != null && q.Kind == "town" && Ahead(facing, q.Centre - at, 0.3f)).OrderBy(q => (q.Centre - at).Length).FirstOrDefault();
            if (toward != null && fam.Visits(toward.Id) > 0) Say("road:" + toward.Id, $"You recognise the road to {toward.Settlement.Name}", day);
        }

        private static bool Ahead(Vec2 facing, Vec2 to, float minCos) => to.LengthSquared > 1f && Vec2.DotProduct(facing, to.Normalized()) > minCos;

        private static float SegmentDistance(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float t = MathF.Clamp(Vec2.DotProduct(p - a, ab) / Math.Max(1e-3f, ab.LengthSquared), 0f, 1f);
            return (a + ab * t - p).Length;
        }

        private void Say(string key, string line, float day)
        {
            if (_said.TryGetValue(key, out float last) && day - last < 1f) return;
            _said[key] = day;
            LastLine = line;
            Lines++;
            InformationManager.DisplayMessage(new InformationMessage(line, new Color(0.85f, 0.8f, 0.68f)));
            Log.Info("world map: recognition: " + line);
        }
    }
}
