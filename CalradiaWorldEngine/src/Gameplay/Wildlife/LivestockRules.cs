using System;

namespace CalradiaWorldEngine.Gameplay.Wildlife
{
    /// <summary>
    /// The pure rules of the farms' beasts (R-145, switch farm_livestock; tools/design/LIVESTOCK.md): where each kind is at an
    /// hour and season, how far along its walk it should be, how many come near the player, and which native call each makes.
    /// No game types, so tools/tests runs it, and tools/world/livestock_timetable.py is its port for R-140's timetable (both read
    /// tools/tests/data/livestock_timetable.tsv). Seasons are CampaignTime.Seasons' order: 0 spring, 1 summer, 2 autumn, 3 winter.
    /// Kinds are the table's: hens, geese, cows, pigs (the farms') and sheep (the village flock, pasture_flocks_seasons).
    /// </summary>
    public static class LivestockRules
    {
        public enum State { In, Out, Going, Coming }

        public const int Spring = 0, Summer = 1, Autumn = 2, Winter = 3;

        /// <summary>A farm's beasts come within this many metres of the player (out of view), and go when farther than <see cref="Far"/> and out of view.</summary>
        public const float Near = 200f, Far = 280f;

        /// <summary>A farm beast never comes in closer than this (metres); past it the camera decides (out of view, under 4 px with pop_view,
        /// or behind the land). Not the game's 200 m (Logic.PackRules.GameMin): that equals <see cref="Near"/>, so no farm would ever be
        /// stocked (the trap memory wolves-never-come names).</summary>
        public const float SpawnMin = 60f;

        /// <summary>Farther than this and out of view a group sleeps: it is given no orders and thinks every <see cref="SleepThink"/> s.</summary>
        public const float Awake = 120f, SleepThink = 5f;

        /// <summary>At most this many farms stocked round the player, and this many farm beasts in all (the budget: 30 agents, about the
        /// cost of a WorkLife gang; WildlifeLogic's own cap still holds over it).</summary>
        public const int FarmsNear = 6, BeastsCap = 30;

        /// <summary>A call is heard within this many metres; each group calls at most once in <see cref="CallEvery"/> seconds (its own spread on top).</summary>
        public const float CallNear = 45f, CallEvery = 14f;

        /// <summary>The hours (out-walk starts, at the day spot, the walk home starts, in) of a kind in a season; a kind that stays
        /// in all day gives Out == Home (no walk). One walk takes <see cref="Walk"/> hours.</summary>
        public const float Walk = 1f;

        /// <summary>The day's frame of a kind: leave the night place at <paramref name="leave"/>, start home at <paramref name="home"/>
        /// (in by home + Walk). False: the kind stays in all day this season (the winter byre, the winter sty).</summary>
        public static bool Day(string kind, int season, out float leave, out float home)
        {
            leave = home = 0f;
            bool winter = season == Winter;
            switch (kind)
            {
                case "hens": leave = winter ? 7.5f : 5.5f; home = winter ? 16.5f : 19.5f; return true;      // out of the coop at first light, in before dark
                case "geese": leave = winter ? 8f : 6.5f; home = winter ? 15.5f : 18f; return true;           // down to the water
                case "cows": if (winter) return false; leave = 6f; home = 18f; return true;                  // the byre all winter; milked, out, in for the evening milking
                case "pigs":
                    if (winter) return false;
                    leave = season == Autumn ? 7f : 8f; home = season == Autumn ? 17f : 16f; return true;   // autumn: the long pannage days in the wood
                case "sheep":
                    // the village flock's (pasture_flocks_seasons): summer long days on the high pasture, winter short ones near the fold
                    if (season == Summer) { leave = 5f; home = 18.5f; return true; }
                    if (winter) { leave = 8.5f; home = 15f; return true; }
                    leave = 5.5f; home = 17.5f; return true;
            }
            return false;
        }

        /// <summary>Where a kind is at an hour of a season: In its pen, coop, sty or fold; Going out; Out at its day spot; Coming home.</summary>
        public static State At(string kind, float hour, int season)
        {
            if (!Day(kind, season, out float leave, out float home)) return State.In;
            hour = Wrap(hour);
            if (hour < leave || hour >= home + Walk) return State.In;
            if (hour < leave + Walk) return State.Going;
            if (hour < home) return State.Out;
            return State.Coming;
        }

        /// <summary>How far along its walk a group should be (0 at the night place, 1 at the day spot): 0 In, 1 Out, and the share of
        /// the walk's hour while Going or Coming. A group behind this and out of view is caught up out of sight.</summary>
        public static float Along(string kind, float hour, int season)
        {
            if (!Day(kind, season, out float leave, out float home)) return 0f;
            hour = Wrap(hour);
            switch (At(kind, hour, season))
            {
                case State.Going: return Clamp01((hour - leave) / Walk);
                case State.Out: return 1f;
                case State.Coming: return 1f - Clamp01((hour - home) / Walk);
                default: return 0f;
            }
        }

        /// <summary>The ring (metres) a group grazes or scratches in round its spot: tight in the pen at night, wider by day.</summary>
        public static float Roam(string kind, State s)
        {
            bool inside = s == State.In;
            switch (kind)
            {
                case "hens": return inside ? 1.5f : 7f;
                case "geese": return inside ? 2f : 9f;
                case "cows": return inside ? 2.5f : 14f;
                case "pigs": return inside ? 2f : 12f;
                default: return inside ? 3f : 10f;
            }
        }

        /// <summary>The summer high pasture (pasture_flocks_seasons): in summer the flock takes the farthest of its rotation, in winter the
        /// nearest, in spring and autumn the day's pick as before (PastureRules.Pick). <paramref name="rotation"/> is the nearest-first
        /// count kept (1-3); returns the rank to graze (0 the nearest).</summary>
        public static int PastureRank(int season, int rotation, int dayPick)
        {
            if (rotation <= 0) return -1;
            if (season == Summer) return rotation - 1;
            if (season == Winter) return 0;
            return Math.Min(Math.Max(dayPick, 0), rotation - 1);
        }

        /// <summary>May a farm's beasts come in: fewer than <see cref="FarmsNear"/> farms stocked, and room under <see cref="BeastsCap"/> for <paramref name="count"/>.</summary>
        public static bool MayStock(int farmsStocked, int beastsNow, int count) => farmsStocked < FarmsNear && count > 0 && beastsNow + count <= BeastsCap;

        /// <summary>A group sleeps: out of view and farther than <see cref="Awake"/>.</summary>
        public static bool Sleeps(float metres, bool hidden) => hidden && metres > Awake;

        /// <summary>The native call a kind makes (native sound events; empty: none). Cows have no native idle call (only footsteps,
        /// pain and death): they stay silent but for their native steps. Pigs use the boar's grazing grunt (native has no hog call).</summary>
        public static string Call(string kind, int pick)
        {
            switch (kind)
            {
                case "hens": return "event:/mission/movement/foley/animals/chicken/idle";
                case "geese": return (pick & 1) == 0 ? "event:/mission/movement/foley/animals/goose/idle" : "event:/mission/movement/foley/animals/goose/idle_02";
                case "pigs": return (pick & 1) == 0 ? "event:/mission/movement/foley/animals/boar/idle_graze" : "event:/mission/movement/foley/animals/boar/idle";
                case "sheep": return "event:/mission/movement/foley/animals/sheep/idle";
                case "dog": return (pick & 1) == 0 ? "event:/mission/movement/foley/animals/dog/idle" : "event:/mission/movement/foley/animals/dog/idle_2";
            }
            return "";
        }

        /// <summary>Calls are of the day: none at night in the pen (a coop is quiet after dark), and only within <see cref="CallNear"/>.</summary>
        public static bool Calls(string kind, State s, float metres, float sinceLast, float spread) =>
            Call(kind, 0).Length > 0 && s != State.In && metres <= CallNear && sinceLast >= CallEvery + spread;

        /// <summary>The native monster item a kind spawns as.</summary>
        public static string Item(string kind)
        {
            switch (kind)
            {
                case "hens": return "chicken";
                case "geese": return "goose";
                case "cows": return "cow";
                case "pigs": return "hog";
                case "sheep": return "sheep";
            }
            return "";
        }

        public static string Season(int s) => s == Spring ? "spring" : s == Summer ? "summer" : s == Autumn ? "autumn" : s == Winter ? "winter" : "?";

        private static float Wrap(float h)
        {
            if (float.IsNaN(h)) return 0f;
            h %= 24f;
            return h < 0f ? h + 24f : h;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }

    /// <summary>
    /// One row of native_livestock_&lt;world&gt;.tsv (tools/world/livestock.py, builder --livestock), scene metres, tab-separated:
    /// <c>kind  night_x night_y night_z  day_x day_y day_z  count  farm  village</c>. kind is hens | geese | cows | pigs; the night
    /// place is the coop, byre, sty or yard; the day spot the yard, the water's edge, the grazing or the wood's edge. Pure (tests).
    /// </summary>
    public struct LivestockRow
    {
        public string Kind, Farm, Village;
        public float NightX, NightY, NightZ, DayX, DayY, DayZ;
        public int Count;

        public static bool TryParse(string line, out LivestockRow row)
        {
            row = default;
            if (string.IsNullOrEmpty(line) || line[0] == '#') return false;
            string[] f = line.Split('\t');
            if (f.Length < 9) return false;
            if (LivestockRules.Item(f[0]).Length == 0 || f[0] == "sheep") return false;   // (the village flock is WorkLife's, not a farm row)
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            const System.Globalization.NumberStyles num = System.Globalization.NumberStyles.Float;
            float[] v = new float[6];
            for (int i = 0; i < 6; i++)
                if (!float.TryParse(f[1 + i], num, inv, out v[i]) || float.IsNaN(v[i]) || float.IsInfinity(v[i])) return false;
            if (!int.TryParse(f[7], System.Globalization.NumberStyles.Integer, inv, out int n) || n <= 0 || n > 12) return false;
            row = new LivestockRow
            {
                Kind = f[0], NightX = v[0], NightY = v[1], NightZ = v[2], DayX = v[3], DayY = v[4], DayZ = v[5], Count = n,
                Farm = f[8], Village = f.Length > 9 ? f[9] : "",
            };
            return true;
        }
    }
}
