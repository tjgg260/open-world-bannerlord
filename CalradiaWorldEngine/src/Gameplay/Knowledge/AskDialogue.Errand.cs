using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-163 B2, people tell the way (switch mod_map_ui; tools/design/MOD_MAP_UI.md): "I'm looking for someone, or somewhere, on an errand..."
    /// lists up to five things a quest or another author's mod tracks (WorldMap/TrackedMarks, nearest first), and the answer is the way to the
    /// one picked, in this speaker's words (Logic/TrackedWayRules): a place by its direction and distance, a man, a party or an army only if
    /// it passed within word of here ("rode off to the north this morning"). A liar turns it round; a few coins buy the true way, as for the
    /// other questions.
    /// </summary>
    public static partial class AskDialogue
    {
        private static List<object> Errands()
        {
            var list = new List<object>();
            if (!TrackedMarks.On) return list;
            IReadOnlyList<TrackedThing> things = TrackedMarks.Current;
            if (things.Count == 0)
            {
                Vec2 p = WorldMapView.PlayerWorldPosition();
                things = TrackedMarks.Read(p.x, p.y);
            }
            for (int i = 0; i < things.Count && list.Count < 5; i++)
                if (!string.IsNullOrEmpty(things[i].Label)) list.Add(things[i]);
            return list;
        }

        private static string ErrandLabel(object o) => o is TrackedThing t ? t.Label : "...";

        private static string Errand(Speaker s, object subject, bool paid)
        {
            if (!(subject is TrackedThing t)) return "Who?";
            Vec2 from = s.Where != null ? LivingWorld.MapToScene(s.Where.Position.ToVec2()) : WorldMapView.PlayerWorldPosition();
            float dx = t.X - from.x, dy = t.Y - from.y;
            float km = (float)Math.Sqrt(dx * dx + dy * dy) / 1000f;
            float fam = 1f;
            if (!paid)
            {
                Settlement known = TrackedMarks.Resolve(t) as Settlement ?? WorldPlaces.Nearest(new Vec2(t.X, t.Y), q => q.Kind != "hideout")?.Settlement;
                fam = known != null ? s.Familiarity(known) : 0.3f;
            }
            var rnd = new Random(s.Seed + (t.Key ?? t.Label ?? "").GetHashCode());
            bool lie = s.Lies(paid, 4);
            var (line, knew) = TrackedWayRules.Answer(t.Kind, t.Label, dx, dy, km, Distance(km), fam, rnd.NextDouble(), lie, paid, s.Seed + Asked);
            if (!knew) _lastUnknown = true;
            return line;
        }
    }
}
