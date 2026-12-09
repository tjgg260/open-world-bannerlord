using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.WorldMap;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The valley's places in a town's mouth (VALLEY_RPG_PLAN.md items 1 and 2; battle_settings tavern_place_rumours and board_places): S5's land table
    /// (<see cref="LandMeetings.Table"/>) turned into what a patron lets slip and what a notice board carries, each place with the village it is by and the
    /// way there from the town (<see cref="PlaceRumours"/>, the rules, tested without the game). A place told is pencilled on the player's map.
    /// Nothing is made up: a world with no land table has no such rumours, and a patron then tells the town's news as before.
    /// </summary>
    public static class ValleyLeads
    {
        private static string _scene;
        private static readonly Dictionary<string, List<PlaceLead>> By = new Dictionary<string, List<PlaceLead>>();
        private static readonly List<PlaceLead> None = new List<PlaceLead>();

        /// <summary>Places a patron has named this scene (ids): each is told once before any is told again.</summary>
        public static readonly HashSet<string> Told = new HashSet<string>();
        /// <summary>The last place a patron named, for the tests and the log.</summary>
        public static PlaceLead LastTold { get; private set; }
        /// <summary>How many places patrons have named in all this run.</summary>
        public static int Tellings { get; private set; }

        /// <summary>A village or castle owns a place for the purpose of a "by" when it is within this many metres; a place with no such owner is named for the nearest
        /// other settlement within <see cref="NearestMetres"/>, else it is nameless.</summary>
        private const float OwnerMetres = 2500f, NearestMetres = 1500f;

        /// <summary>The leads of a town: every place that stands and is told of within the valley's reach, nearest first. Cached for the scene.</summary>
        public static List<PlaceLead> For(Settlement town)
        {
            if (town == null) return None;
            string scene = LivingWorld.Scene;
            if (_scene != scene) { By.Clear(); Told.Clear(); LastTold = null; _scene = scene; }
            if (By.TryGetValue(town.StringId, out List<PlaceLead> done)) return done;
            LandPlaceTable t = LandMeetings.Table;
            if (t == null) { By[town.StringId] = None; return None; }
            Vec2 at = LivingWorld.MapToScene(town.Position.ToVec2());
            float[] window = Window();
            List<PlaceLead> leads = PlaceRumours.Leads(t, at.x, at.y, PlaceRumours.Reach, town.Name.ToString(), p => AnchorName(p, town), window);
            By[town.StringId] = leads;
            Log.Info($"valley leads: {town.Name}: {leads.Count} places to tell of within {PlaceRumours.Reach:F0} m, window {(window == null ? "none (the table's whole map)" : string.Join(",", window))} ({string.Join(", ", Counts(leads))})");
            return leads;
        }

        /// <summary>The playable window: the setting valley_window ("x0,y0,x1,y1" in the table's metres) or the table file's own header comment "# window=x0,y0,x1,y1"; null: the
        /// whole table (S5's covers the whole map, a window build only its valley, so a build without either would name places nobody can ride to).</summary>
        /// <summary>True when the valley window is known and the point (scene metres) is outside it; a world with no window is all playable.</summary>
        public static bool OutsideWindow(Vec2 scene)
        {
            float[] w = Window();
            return w != null && (scene.x < w[0] || scene.y < w[1] || scene.x > w[2] || scene.y > w[3]);
        }

        private static float[] Window()
        {
            float[] w = PlaceRumours.ParseWindow(BattleSettings.ValleyWindow);
            if (w != null) return w;
            try
            {
                string file = System.IO.Path.Combine(WorldData.Root, $"land_places_{LivingWorld.Scene}.tsv");
                if (!System.IO.File.Exists(file)) return null;
                using (var r = new System.IO.StreamReader(file))
                {
                    for (int i = 0; i < 12; i++)
                    {
                        string line = r.ReadLine();
                        if (line == null || !line.StartsWith("#")) break;
                        if ((w = PlaceRumours.ParseWindow(line.Contains("window=") ? line : null)) != null) return w;
                    }
                }
            }
            catch (Exception e) { Log.Info($"valley leads: the table's window: {e.GetType().Name}: {e.Message}"); }
            return null;
        }

        private static IEnumerable<string> Counts(List<PlaceLead> leads)
        {
            var by = new SortedDictionary<string, int>();
            foreach (PlaceLead l in leads) by[l.Kind] = by.TryGetValue(l.Kind, out int n) ? n + 1 : 1;
            foreach (KeyValuePair<string, int> kv in by) yield return $"{kv.Value} {kv.Key}";
        }

        /// <summary>The village, castle or town a place is by: its owner when that is near, else the nearest other settlement; "" when none is.</summary>
        private static string AnchorName(LandPlace p, Settlement town)
        {
            var at = new Vec2(p.X, p.Y);
            if (p.Owner.Length > 0)
            {
                Settlement own = Settlement.Find(p.Owner);
                if (own != null && own != town && (LivingWorld.MapToScene(own.Position.ToVec2()) - at).Length <= OwnerMetres) return own.Name.ToString();
            }
            Settlement best = null;
            float bd = NearestMetres * NearestMetres;
            foreach (Settlement s in Settlement.All)
            {
                if (s == town || !(s.IsVillage || s.IsCastle || s.IsTown)) continue;
                float d = (LivingWorld.MapToScene(s.Position.ToVec2()) - at).LengthSquared;
                if (d >= bd) continue;
                bd = d;
                best = s;
            }
            return best?.Name.ToString() ?? "";
        }

        /// <summary>A patron lets one slip: a place not yet told (or, all told, one again) from this town's leads, pencilled on the map; null when the land tells of none.</summary>
        public static PlaceLead Tell(Settlement town, string who)
        {
            List<PlaceLead> leads = For(town);
            if (BattleSettings.RumourPinsOnce && WorldMap.TravelFamiliarityBehavior.Instance != null)
            {
                // rumour_pins_once (D088): told = pinned on the player's map (saved with the campaign), not this session's memory.
                var places = new List<(string Id, float X, float Y)>(leads.Count);
                foreach (PlaceLead x in leads) places.Add((x.PlaceId, x.X, x.Y));
                Logic.PinRules.ToldFromPins(places, WorldMap.TravelFamiliarityBehavior.Instance.PinPoints(), Told);
            }
            PlaceLead l = PlaceRumours.Pick(leads, Told, TaleWorlds.Core.MBRandom.RandomInt(0, 100000));
            if (l == null) return null;
            Told.Add(l.PlaceId);
            LastTold = l;
            Tellings++;
            Pencil(town, l);
            Log.Info($"valley leads: {who} in {town.Name} tells of {l.PlaceId} ({l.What}), {l.Distance:F0} m; {Told.Count} of {leads.Count} places told");
            return l;
        }

        /// <summary>A place pencilled on the player's map, said as seen from the town.</summary>
        public static void Pencil(Settlement town, PlaceLead l) =>
            LandMeetings.PencilAt(LivingWorld.MapToScene(town.Position.ToVec2()), new Vec2(l.X, l.Y), l.What);

        /// <summary>The sheets of a town's notice board: at most three, one of a kind, the nearest of each (<see cref="PlaceRumours.Sheets"/>).</summary>
        public static List<PlaceLead> Sheets(Settlement town) => PlaceRumours.Sheets(For(town), 3);
    }
}
