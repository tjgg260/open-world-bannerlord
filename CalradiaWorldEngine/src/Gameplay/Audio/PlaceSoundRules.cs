using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Audio
{
    // The sound of the land's own places (R-94 "no silence" pillar, the user's valley; tools/design/VALLEY_SOUND_TALK.md): a windmill's
    // sails, an inn's yard, a farm's chickens and dogs, bees, a ruin's crow. The rules, with no game types, so the offline tests
    // (tools/tests) compile this file as it is: which place plays what, when (hour, season, weather), how near, how many at once and
    // how often. PlaceSounds (the mission logic) feeds it the places table and the player and plays what it decides. R-116's zone
    // loops (SoundscapePlan) are the land's; these are the places', which that plan leaves empty by design.
    // Every event named here is one the game's own data names (event:/mission/ambient/detail/..., event:/mission/movement/foley/animals/...).

    public enum PlaceSoundMode { Loop, Accent }

    /// <summary>One sound a kind of place can make.</summary>
    public sealed class PlaceSoundSpec
    {
        public string Kind, Event;
        public PlaceSoundMode Mode;
        /// <summary>Hours of the day it plays (the clock hour, 0-24); From > To wraps midnight (22-2).</summary>
        public float FromHour, ToHour;
        /// <summary>Metres from the player within which a loop starts or an accent may fire; a loop stops beyond Reach * StopFactor.</summary>
        public float Reach;
        /// <summary>One place in Share plays it (by a hash of the place's id: the same place always does or does not): 1 = every one.</summary>
        public int Share = 1;
        public bool OnlyWarm, NotWet, NotDark;
        /// <summary>Accents: seconds between two at one place (a random value in [MinGap, MaxGap]).</summary>
        public float MinGap, MaxGap;
        /// <summary>Only places lived in (a farm with people; "lived_in" fate or households), for the farms' animals.</summary>
        public bool NeedsPeople;
        /// <summary>Only places abandoned (a deserted holding's crow).</summary>
        public bool OnlyDeserted;
        public const float StopFactor = 1.3f;
        public string Id => Kind + ":" + Event.Substring(Event.LastIndexOf('/') + 1);

        public bool HourFits(float hour) => FromHour <= ToHour ? hour >= FromHour && hour < ToHour : hour >= FromHour || hour < ToHour;
    }

    /// <summary>A place of the land table, as the sound sees it.</summary>
    public struct SoundPlace
    {
        public string Id, Kind, Fate;
        public float X, Y, Z;
        public float Households;   // NaN: unknown
        public bool Lived => !Deserted && (Fate == "lived_in" || (!float.IsNaN(Households) && Households >= 1f));
        public bool Deserted => Kind == "deserted" || Kind == "deserted_hamlet" || Fate == "deserted" || Fate == "left";
    }

    /// <summary>What the world is doing now.</summary>
    public struct SoundContext
    {
        public float Hour;
        public bool Warm, Wet, Dark;
    }

    /// <summary>A sound that should be on: a place and the spec it plays.</summary>
    public struct PlaceWant
    {
        public SoundPlace Place;
        public PlaceSoundSpec Spec;
        public float Distance;
        public string Key;
    }

    public static class PlaceSoundTable
    {
        private const string Detail = "event:/mission/ambient/detail/";
        private const string Animals = "event:/mission/movement/foley/animals/";

        public static readonly PlaceSoundSpec[] All =
        {
            // Mills: a windmill's sails by day; a watermill's running water.
            new PlaceSoundSpec { Kind = "windmill", Event = Detail + "building/windmill", Mode = PlaceSoundMode.Loop, FromHour = 5, ToHour = 20, Reach = 150f },
            new PlaceSoundSpec { Kind = "mill", Event = Detail + "river_02", Mode = PlaceSoundMode.Loop, FromHour = 5, ToHour = 20, Reach = 100f },
            // The road's houses: an inn's yard from the middle of the morning to the small hours, an alehouse's from the afternoon.
            new PlaceSoundSpec { Kind = "inn", Event = Detail + "tavern_exterior", Mode = PlaceSoundMode.Loop, FromHour = 11, ToHour = 1, Reach = 120f },
            new PlaceSoundSpec { Kind = "alehouse", Event = Detail + "tavern_exterior", Mode = PlaceSoundMode.Loop, FromHour = 15, ToHour = 23, Reach = 90f },
            // Farms and hamlets with people: chickens by day, a dog at any hour; bees at one farm in three in the warm months.
            new PlaceSoundSpec { Kind = "farmstead", Event = Animals + "chicken/idle", Mode = PlaceSoundMode.Accent, FromHour = 6, ToHour = 19, Reach = 80f, NotWet = true, NeedsPeople = true, MinGap = 25f, MaxGap = 70f },
            new PlaceSoundSpec { Kind = "farmstead", Event = Animals + "dog/idle", Mode = PlaceSoundMode.Accent, FromHour = 0, ToHour = 24, Reach = 110f, NotWet = true, NeedsPeople = true, Share = 2, MinGap = 60f, MaxGap = 160f },
            new PlaceSoundSpec { Kind = "farmstead", Event = Detail + "beehive", Mode = PlaceSoundMode.Loop, FromHour = 8, ToHour = 18, Reach = 25f, Share = 3, OnlyWarm = true, NotWet = true, NotDark = true, NeedsPeople = true },
            new PlaceSoundSpec { Kind = "hamlet", Event = Animals + "chicken/idle", Mode = PlaceSoundMode.Accent, FromHour = 6, ToHour = 19, Reach = 90f, NotWet = true, NeedsPeople = true, MinGap = 20f, MaxGap = 55f },
            new PlaceSoundSpec { Kind = "hamlet", Event = Animals + "dog/idle_2", Mode = PlaceSoundMode.Accent, FromHour = 0, ToHour = 24, Reach = 120f, NotWet = true, NeedsPeople = true, MinGap = 50f, MaxGap = 130f },
            new PlaceSoundSpec { Kind = "hamlet", Event = Animals + "goose/idle", Mode = PlaceSoundMode.Accent, FromHour = 6, ToHour = 19, Reach = 90f, NotWet = true, NeedsPeople = true, Share = 2, MinGap = 45f, MaxGap = 120f },
            new PlaceSoundSpec { Kind = "cottage", Event = Animals + "dog/idle", Mode = PlaceSoundMode.Accent, FromHour = 0, ToHour = 24, Reach = 80f, NotWet = true, NeedsPeople = true, Share = 4, MinGap = 80f, MaxGap = 200f },
            // A deserted holding is not silent either: a crow on the ridge by day.
            new PlaceSoundSpec { Kind = "deserted", Event = Animals + "crow/idle_01", Mode = PlaceSoundMode.Accent, FromHour = 6, ToHour = 19, Reach = 100f, NotWet = true, OnlyDeserted = true, Share = 2, MinGap = 50f, MaxGap = 140f },
            new PlaceSoundSpec { Kind = "deserted_hamlet", Event = Animals + "crow/idle_02", Mode = PlaceSoundMode.Accent, FromHour = 6, ToHour = 19, Reach = 100f, NotWet = true, OnlyDeserted = true, MinGap = 40f, MaxGap = 110f },
        };

        /// <summary>The flock's bleating, played at a pasture flock the shepherd has out (PlaceSounds, place_sounds_flocks).</summary>
        public static readonly PlaceSoundSpec Flock = new PlaceSoundSpec
        {
            Kind = "flock", Event = Animals + "sheep/idle", Mode = PlaceSoundMode.Accent, FromHour = 5, ToHour = 20, Reach = 100f, NotWet = true, MinGap = 14f, MaxGap = 38f,
        };

        private static readonly Dictionary<string, PlaceSoundSpec[]> ByKind = Build();
        private static readonly PlaceSoundSpec[] None = new PlaceSoundSpec[0];

        private static Dictionary<string, PlaceSoundSpec[]> Build()
        {
            var lists = new Dictionary<string, List<PlaceSoundSpec>>();
            foreach (PlaceSoundSpec s in All)
            {
                if (!lists.TryGetValue(s.Kind, out List<PlaceSoundSpec> l)) lists[s.Kind] = l = new List<PlaceSoundSpec>();
                l.Add(s);
            }
            var by = new Dictionary<string, PlaceSoundSpec[]>();
            foreach (var kv in lists) by[kv.Key] = kv.Value.ToArray();
            return by;
        }

        /// <summary>The sounds a kind of place can make (a shared array, never null).</summary>
        public static PlaceSoundSpec[] For(string kind) => kind != null && ByKind.TryGetValue(kind, out PlaceSoundSpec[] a) ? a : None;

        /// <summary>FNV-1a of a string: the stable per-place choice for Share (the same place always plays or never does).</summary>
        public static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s ?? "") { h ^= c; h *= 16777619; }
            return h;
        }

        /// <summary>Whether this place is one of the Share a spec plays at (a fixed choice by the place's id).</summary>
        public static bool InShare(PlaceSoundSpec s, string placeId) => s.Share <= 1 || Hash(placeId + s.Event) % (uint)s.Share == 0;

        /// <summary>Whether the spec plays at the place under these conditions (the place's own share is checked by the plan, once).</summary>
        public static bool Plays(PlaceSoundSpec s, SoundPlace p, SoundContext c)
        {
            if (!s.HourFits(c.Hour)) return false;
            if (s.OnlyWarm && !c.Warm) return false;
            if (s.NotWet && c.Wet) return false;
            if (s.NotDark && c.Dark) return false;
            if (s.NeedsPeople && !p.Lived) return false;
            if (s.OnlyDeserted && !p.Deserted) return false;
            return true;
        }
    }

    /// <summary>
    /// Which loops should be on and which accent comes next. The places are given once (<see cref="SetPlaces"/>): the sounds each can make
    /// and their keys are worked out then, so a call every couple of seconds allocates nothing. Loops: the nearest places that play
    /// something now, within reach (a loop already on is kept to Reach x StopFactor: no flicker at the edge), at most
    /// <see cref="MaxLoops"/>. Accents: one at a time near the player, a place's own gap between two, at most one fired every
    /// <see cref="AccentGap"/> seconds overall.
    /// </summary>
    public sealed class PlaceSoundPlan
    {
        public const int MaxLoops = 3;
        public const float AccentGap = 6f;

        private sealed class Entry
        {
            public SoundPlace Place;
            public PlaceSoundSpec[] Specs;   // only those this place is in the share of
            public string[] Keys;
            public float[] Next;             // accents: when next (NaN: not yet heard)
        }

        private readonly Random _rng;
        private Entry[] _entries = new Entry[0];
        private readonly Dictionary<string, float> _flockNext = new Dictionary<string, float>();
        private float _lastAccent = -100f;
        private readonly List<PlaceWant> _scratch = new List<PlaceWant>(16);

        public PlaceSoundPlan(int seed = 94) { _rng = new Random(seed); }

        public int PlaceCount => _entries.Length;
        /// <summary>Places that can make a sound at some time (the others cost nothing).</summary>
        public int Sounding { get; private set; }

        /// <summary>The places of the land table (read once a world). Only places with a sound are kept.</summary>
        public void SetPlaces(IList<SoundPlace> places)
        {
            var list = new List<Entry>();
            for (int i = 0; i < places.Count; i++)
            {
                SoundPlace p = places[i];
                PlaceSoundSpec[] all = PlaceSoundTable.For(p.Kind);
                var specs = new List<PlaceSoundSpec>();
                foreach (PlaceSoundSpec s in all) if (PlaceSoundTable.InShare(s, p.Id)) specs.Add(s);
                if (specs.Count == 0) continue;
                var e = new Entry { Place = p, Specs = specs.ToArray(), Keys = new string[specs.Count], Next = new float[specs.Count] };
                for (int k = 0; k < e.Specs.Length; k++) { e.Keys[k] = p.Id + "|" + e.Specs[k].Id; e.Next[k] = float.NaN; }
                list.Add(e);
            }
            _entries = list.ToArray();
            Sounding = _entries.Length;
        }

        public static float Dist(SoundPlace p, float px, float py)
        {
            float dx = p.X - px, dy = p.Y - py;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>The loops that should be on now, nearest first, into <paramref name="into"/> (cleared). <paramref name="alive"/>: the keys already playing.</summary>
        public void Loops(float px, float py, SoundContext c, ICollection<string> alive, List<PlaceWant> into)
        {
            into.Clear();
            for (int i = 0; i < _entries.Length; i++)
            {
                Entry e = _entries[i];
                float d = float.NaN;
                for (int k = 0; k < e.Specs.Length; k++)
                {
                    PlaceSoundSpec s = e.Specs[k];
                    if (s.Mode != PlaceSoundMode.Loop) continue;
                    if (float.IsNaN(d)) d = Dist(e.Place, px, py);
                    if (d > s.Reach * PlaceSoundSpec.StopFactor) continue;   // the cheap test first
                    if (!PlaceSoundTable.Plays(s, e.Place, c)) continue;
                    float reach = alive != null && alive.Contains(e.Keys[k]) ? s.Reach * PlaceSoundSpec.StopFactor : s.Reach;
                    if (d <= reach) into.Add(new PlaceWant { Place = e.Place, Spec = s, Distance = d, Key = e.Keys[k] });
                }
            }
            if (into.Count > 1) into.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            if (into.Count > MaxLoops) into.RemoveRange(MaxLoops, into.Count - MaxLoops);
        }

        /// <summary>The next accent to fire at <paramref name="now"/> (seconds of play), or false. Sets its place's next time.</summary>
        public bool NextAccent(float px, float py, SoundContext c, float now, out PlaceWant want)
        {
            want = default(PlaceWant);
            if (now - _lastAccent < AccentGap) return false;
            float bestD = float.MaxValue;
            int bestE = -1, bestK = -1;
            for (int i = 0; i < _entries.Length; i++)
            {
                Entry e = _entries[i];
                float d = float.NaN;
                for (int k = 0; k < e.Specs.Length; k++)
                {
                    PlaceSoundSpec s = e.Specs[k];
                    if (s.Mode != PlaceSoundMode.Accent) continue;
                    if (float.IsNaN(d)) d = Dist(e.Place, px, py);
                    if (d > s.Reach || !PlaceSoundTable.Plays(s, e.Place, c)) continue;
                    if (float.IsNaN(e.Next[k]))
                    {
                        // First heard: not at once but a random part of a gap away, so walking up to a farm does not start with a bark.
                        e.Next[k] = now + (float)(_rng.NextDouble() * s.MaxGap);
                        continue;
                    }
                    if (now < e.Next[k] || d >= bestD) continue;
                    bestD = d; bestE = i; bestK = k;
                }
            }
            if (bestE < 0) return false;
            Entry b = _entries[bestE];
            PlaceSoundSpec chosen = b.Specs[bestK];
            b.Next[bestK] = now + chosen.MinGap + (float)(_rng.NextDouble() * (chosen.MaxGap - chosen.MinGap));
            _lastAccent = now;
            want = new PlaceWant { Place = b.Place, Spec = chosen, Distance = bestD, Key = b.Keys[bestK] };
            return true;
        }

        /// <summary>A flock's bleat: its own timer (the flock's key), within the spec's reach of the player.</summary>
        public bool FlockDue(string flockKey, float distance, SoundContext c, float now)
        {
            PlaceSoundSpec s = PlaceSoundTable.Flock;
            if (distance > s.Reach || !s.HourFits(c.Hour) || (s.NotWet && c.Wet)) return false;
            if (now - _lastAccent < AccentGap * 0.5f) return false;
            if (!_flockNext.TryGetValue(flockKey, out float at)) { _flockNext[flockKey] = now + (float)(_rng.NextDouble() * s.MaxGap); return false; }
            if (now < at) return false;
            _flockNext[flockKey] = now + s.MinGap + (float)(_rng.NextDouble() * (s.MaxGap - s.MinGap));
            _lastAccent = now;
            return true;
        }
    }

    /// <summary>Why the place sounds are closed (null: open). Batch 4 (vc10, run 20261127_164407): things_valley_ear heard nothing at a mill, an inn, a hamlet or
    /// a gang, and nothing in the log said why; the word followed a tavern word that left the player standing in an interior pocket, which closes both
    /// PlaceSounds and the valley talk. The reason is now named in the log whenever it changes.</summary>
    public static class PlaceSoundGate
    {
        public static string Reason(bool switchOn, bool playerAlive, bool campaignUp, bool inInterior, bool inFight, bool atSea)
        {
            if (!switchOn) return "switch off";
            if (!playerAlive) return "no player agent";
            if (!campaignUp) return "no campaign";
            if (inInterior) return "the player is inside an interior";
            if (inFight) return "a player fight is on";
            if (atSea) return "at sea";
            return null;
        }
    }
}
