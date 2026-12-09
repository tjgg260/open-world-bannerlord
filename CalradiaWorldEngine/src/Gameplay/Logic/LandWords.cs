using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11): the words a lead is written in, as a countryman gives them: how far on foot, which way, how
    /// long ago, how many pass. No game types: the xUnit project compiles it (LandMeetTests).
    /// </summary>
    public static class LandWords
    {
        private static readonly string[] Eight = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
        private static readonly string[] Small = { "no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" };
        private static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

        /// <summary>The way from here to there (x east, y north).</summary>
        public static string Compass(float dx, float dy)
        {
            double a = Math.Atan2(dx, dy) * 180.0 / Math.PI;
            if (a < 0) a += 360.0;
            return Eight[(int)Math.Round(a / 45.0) % 8];
        }

        /// <summary>How far, as walked at 84 m a minute.</summary>
        public static string Far(float metres)
        {
            if (metres < 120f) return "a stone's throw";
            if (metres < 400f) return "a few hundred paces";
            if (metres < 900f) return "ten minutes' walk";
            if (metres < 1600f) return "a quarter of an hour's walk";
            if (metres < 3000f) return "half an hour's walk";
            if (metres < 6000f) return "an hour's walk";
            return "more than an hour's walk";
        }

        /// <summary>"half an hour's walk to the north-east".</summary>
        public static string Where(float dx, float dy) => $"{Far((float)Math.Sqrt(dx * dx + dy * dy))} to the {Compass(dx, dy)}";

        /// <summary>A number under a hundred in words; digits from there.</summary>
        public static string Count(int n)
        {
            if (n < 0 || n >= 100) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (n <= 12) return Small[n];
            if (n < 20) return n == 13 ? "thirteen" : n == 15 ? "fifteen" : n == 18 ? "eighteen" : Small[n - 10] + "teen";
            return n % 10 == 0 ? Tens[n / 10] : Tens[n / 10] + "-" + Small[n % 10];
        }

        /// <summary>Days since, as told: "today", "yesterday", "three days ago".</summary>
        public static string Ago(double days)
        {
            if (days < 0.6) return "today";
            if (days < 1.6) return "yesterday";
            return $"{Count((int)Math.Round(days))} days ago";
        }

        /// <summary>Years since, rounded as people round them.</summary>
        public static string Years(int years)
        {
            if (years <= 0) return "this year";
            if (years == 1) return "a year ago";
            if (years <= 12) return $"{Count(years)} years ago";
            if (years < 20) return "some fifteen years ago";
            if (years < 100) return $"some {Count(years / 10 * 10)} years ago";
            return "longer ago than anyone living remembers";
        }

        /// <summary>How many pass a day.</summary>
        public static string Passers(float perDay)
        {
            if (perDay < 8f) return "a handful";
            if (perDay < 18f) return "a dozen or so";
            if (perDay < 35f) return "a score or more";
            if (perDay < 75f) return "some fifty";
            if (perDay < 150f) return "a hundred or so";
            return "some hundreds";
        }
    }
}
