using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Compat;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// The map-UI adapter (R-163 B2, switch mod_map_ui; tools/design/MOD_MAP_UI.md): whatever a quest or another author's mod asks the game to
    /// track, read as the game holds it, so the minimap and the people who tell the way can show it. There is no campaign map screen in our
    /// world, so a mod's <c>VisualTrackerManager.RegisterObject</c> (Better Bandits Plus, Healthy Relationships, Education, Improved
    /// Garrisons, the Bellum-AII bridge...), a quest's <c>MapTrackerManager.CreateMapMarker</c> and a mod's <c>AddMapTracker</c> would draw
    /// nothing. Nothing here is per mod and nothing is patched: three game lists are read, at most twice a second, by the minimap:
    /// <list type="bullet">
    /// <item><c>VisualTrackerManager._trackedObjects</c> (every tracked quest target, map marker and mod registration; the world map's own read);</item>
    /// <item><c>MapTrackerManager._manualTrackers</c> (parties and armies a mod asked the map to follow; the game's automatic ones, the player's
    /// clan's parties and the realm's armies, are not read);</item>
    /// <item><c>ModPlacesBehavior.Markers</c> (mod_places: the places a mod's quest names, with the quest's title and the mod's name).</item>
    /// </list>
    /// A thing's mod is known where its own type is the mod's (a custom ITrackableCampaignObject) or mod_places names it.
    /// </summary>
    public static class TrackedMarks
    {
        public static bool On => BattleSettings.ModMapUi;

        private static readonly FieldInfo VisualField = typeof(VisualTrackerManager).GetField("_trackedObjects", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ManualField = typeof(MapTrackerManager).GetField("_manualTrackers", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly List<TrackedThing> _trackers = new List<TrackedThing>();
        private static readonly List<TrackedThing> _places = new List<TrackedThing>();
        private static readonly HashSet<object> _seen = new HashSet<object>();
        private static List<TrackedThing> _merged = new List<TrackedThing>();
        private static bool _warned;

        /// <summary>The last read, merged and nearest first (the minimap's marks; the errand topic's list).</summary>
        public static IReadOnlyList<TrackedThing> Current => _merged;

        /// <summary>Counts for the log and the tests: things read from each list on the last read, and those a mod's own type tracks.</summary>
        public static int FromVisual, FromManual, FromModPlaces, FromModTypes;

        /// <summary>Reads the three lists again; <paramref name="playerX"/>, <paramref name="playerY"/> in scene metres (nearest first).</summary>
        public static IReadOnlyList<TrackedThing> Read(float playerX, float playerY, int cap = MinimapRules.MaxTracked)
        {
            _trackers.Clear();
            _places.Clear();
            _seen.Clear();
            FromVisual = FromManual = FromModPlaces = FromModTypes = 0;
            Campaign c = Campaign.Current;
            if (!On || c == null)
            {
                _merged = new List<TrackedThing>();
                return _merged;
            }
            try
            {
                if (VisualField?.GetValue(c.VisualTrackerManager) is IDictionary visual)
                    foreach (object k in visual.Keys)
                        if (Add(k)) FromVisual++;
                if (ManualField?.GetValue(c.MapTrackerManager) is IList manual)
                    foreach (object k in manual)
                        if (Add(k)) FromManual++;
                IReadOnlyList<ModPlaceRules.Marker> marks = BattleSettings.ModPlaces ? ModPlacesBehavior.Markers : null;
                if (marks != null)
                    foreach (ModPlaceRules.Marker m in marks)
                    {
                        Vec2 at = LivingWorld.MapToScene(new Vec2(m.MapX, m.MapY));
                        _places.Add(new TrackedThing
                        {
                            Key = null, Kind = m.Kind == ModPlaceRules.Kind.Settlement ? TrackKind.Settlement : m.Kind == ModPlaceRules.Kind.Hero ? TrackKind.Hero : TrackKind.Party,
                            X = at.x, Y = at.y, Label = m.Label, Source = m.Source, IsGiver = m.IsGiver,
                        });
                        FromModPlaces++;
                    }
            }
            catch (Exception e)
            {
                if (!_warned) Log.Info($"mod map ui: a tracker read failed: {e.GetType().Name}: {e.Message}");
                _warned = true;
            }
            _merged = MinimapRules.Merge(_trackers, _places, playerX, playerY, cap);
            return _merged;
        }

        private static bool Add(object o)
        {
            if (!(o is ITrackableBase t) || !_seen.Add(o)) return false;
            if (ReferenceEquals(o, MobileParty.MainParty) || ReferenceEquals(o, Hero.MainHero)) return false;
            TrackKind kind;
            string key, source = null;
            switch (o)
            {
                case Settlement s: kind = TrackKind.Settlement; key = s.StringId; break;
                case Hero h:
                    if (!h.IsAlive) return false;
                    kind = TrackKind.Hero; key = h.StringId; break;
                case MobileParty p:
                    if (!p.IsActive) return false;
                    kind = TrackKind.Party; key = p.StringId; break;
                case Army a: kind = TrackKind.Army; key = "army:" + (a.LeaderParty?.StringId ?? a.Name?.ToString()); break;
                case MapMarker mk:
                    if (!mk.IsVisibleOnMap) return false;   // the quest keeps it off the map
                    kind = TrackKind.Marker; key = "marker:" + mk.QuestId + ":" + mk.Name; break;
                default:
                    kind = TrackKind.Other;
                    key = o.GetType().FullName + ":" + t.GetName();
                    source = MinimapRules.SourceOfAssembly(o.GetType().Assembly.GetName().Name);
                    if (source != null) FromModTypes++;
                    break;
            }
            try
            {
                Vec3 mp = t.GetPosition();
                if (mp.x == 0f && mp.y == 0f) return false;   // a thing with no place yet (NaN: dropped by the merge)
                Vec2 w = LivingWorld.MapToScene(new Vec2(mp.x, mp.y));
                _trackers.Add(new TrackedThing { Key = key, Kind = kind, X = w.x, Y = w.y, Label = t.GetName()?.ToString(), Source = source });
                return true;
            }
            catch (Exception e)
            {
                if (!_warned) Log.Info($"mod map ui: {o.GetType().Name} has no place: {e.GetType().Name}: {e.Message}");
                _warned = true;
                return false;
            }
        }

        /// <summary>The live object behind a mark, for the errand topic (a settlement, hero or party by id); null for the rest.</summary>
        public static object Resolve(TrackedThing t)
        {
            if (t.Key == null) return null;
            switch (t.Kind)
            {
                case TrackKind.Settlement: return Settlement.Find(t.Key);
                case TrackKind.Hero: return Hero.Find(t.Key);
                case TrackKind.Party:
                    foreach (MobileParty p in MobileParty.All) if (p.StringId == t.Key) return p;
                    return null;
                default: return null;
            }
        }

        /// <summary>One line for the log: how many of each, and the mods named.</summary>
        public static string Describe()
        {
            var mods = new SortedSet<string>(StringComparer.Ordinal);
            foreach (TrackedThing t in _merged) if (t.Source != null) mods.Add(t.Source);
            return $"{_merged.Count} marks (tracked {FromVisual}, followed {FromManual}, mod places {FromModPlaces}, mods' own types {FromModTypes})" +
                   (mods.Count > 0 ? "; from " + string.Join(", ", mods) : "");
        }
    }
}
