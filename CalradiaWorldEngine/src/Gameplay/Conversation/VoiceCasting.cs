using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Conversation
{
    /// <summary>
    /// Casting a voice from the speaker (R-94; the user, 2026-12-01: "I just think every line should sound like the character they're supposed
    /// to be"; tools/design/VOICE_VARIETY.md, section "Casting rules"; voice_casting). Pure, for the offline tests (VoiceCastingTests).
    ///
    /// A voice fits a speaker only when all four agree:
    /// - accent: the speaker's culture's own (never another culture's voice);
    /// - sex;
    /// - age: the same band or the next (a young voice may serve a man of 40, never a man of 60; a child only a child's voice);
    /// - class: the voice is cast for the speaker's class (a peasant's rough voice, a merchant's, a guard's bark, a keeper's).
    /// Of the voices that fit, those of the speaker's own age band come first; within them the person's stable seed picks, skipping voices
    /// neighbours already have (VoicePick). No voice fits: null, and the line stays on screen, unspoken, rather than in the wrong voice.
    /// </summary>
    public static class VoiceCasting
    {
        public enum AgeBand { Child = 0, Young = 1, Middle = 2, Old = 3 }

        public static class Classes
        {
            public const string Peasant = "peasant", Townsfolk = "townsfolk", Merchant = "merchant", Keeper = "keeper", Guard = "guard", Noble = "noble", Child = "child";
        }

        /// <summary>A voice of the pack as the cast describes it.</summary>
        public sealed class Voice
        {
            public string Accent, Name;
            public bool Female;
            public AgeBand Age;
            public HashSet<string> Classes = new HashSet<string>(StringComparer.Ordinal);

            public override string ToString() => $"{Accent}/{Name} ({(Female ? "female" : "male")}, {Age}, {string.Join(" ", Classes)})";
        }

        /// <summary>A speaker as casting sees them.</summary>
        public struct Speaker
        {
            public string Accent;
            public bool Female;
            public float Age;
            public string Class;
        }

        /// <summary>Under 16 a child; under 35 young; under 50 middle-aged; 50 and over old (the elder voices' age, as before).</summary>
        public static AgeBand BandOf(float years) => years < 16f ? AgeBand.Child : years < 35f ? AgeBand.Young : years < 50f ? AgeBand.Middle : AgeBand.Old;

        public static AgeBand ParseAge(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "child": return AgeBand.Child;
                case "young": return AgeBand.Young;
                case "old": return AgeBand.Old;
                default: return AgeBand.Middle;
            }
        }

        public static bool AgeFits(AgeBand voice, AgeBand speaker)
        {
            if (voice == AgeBand.Child || speaker == AgeBand.Child) return voice == speaker;
            return Math.Abs((int)voice - (int)speaker) <= 1;
        }

        public static bool Fits(Voice v, Speaker s) =>
            v != null && string.Equals(v.Accent, s.Accent, StringComparison.Ordinal) && v.Female == s.Female && s.Class != null && v.Classes.Contains(s.Class)
            && AgeFits(v.Age, BandOf(s.Age));

        /// <summary>
        /// The speaker's class, from native's occupation name (CharacterObject.Occupation.ToString()) and where they stand: tavern keepers;
        /// traders and craftsmen are merchants; guards and soldiers; lords, ladies and wanderers are nobles (native's own actors voice them, so
        /// our cast has none); under 16 a child; anyone else is a peasant in a village or on the road and townsfolk in a town.
        /// </summary>
        public static string ClassOf(string occupation, float age, bool inTown)
        {
            if (age < 16f) return Classes.Child;
            switch (occupation ?? "")
            {
                case "Tavernkeeper": return Classes.Keeper;
                case "Merchant": case "GoodsTrader": case "Weaponsmith": case "Armorer": case "HorseTrader": case "Blacksmith": case "ShopWorker": case "Artisan":
                    return Classes.Merchant;
                case "Guard": case "PrisonGuard": case "Soldier": case "Mercenary": case "CaravanGuard":
                    return Classes.Guard;
                case "Lord": case "Lady": case "Wanderer": case "GangLeader": case "RuralNotable": case "Headman": case "Preacher":
                    // Notables keep a voice of their place (a headman is a villager, a gang leader a townsman); lords and wanderers are native's.
                    if (occupation == "Lord" || occupation == "Lady" || occupation == "Wanderer") return Classes.Noble;
                    return inTown ? Classes.Townsfolk : Classes.Peasant;
                case "Villager": case "Farmer": return Classes.Peasant;
                case "Townsfolk": return inTown ? Classes.Townsfolk : Classes.Peasant;
                default: return inTown ? Classes.Townsfolk : Classes.Peasant;
            }
        }

        /// <summary>A pack with no cast table (an older pack): a voice's traits from its name, as the old roles meant them.</summary>
        public static Voice FromName(string accent, string name, bool female)
        {
            var v = new Voice { Accent = accent, Name = name, Female = female };
            string role = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            switch (role)
            {
                case "guard": v.Age = AgeBand.Middle; v.Classes.Add(Classes.Guard); break;
                case "keeper": v.Age = AgeBand.Middle; v.Classes.Add(Classes.Keeper); v.Classes.Add(Classes.Merchant); break;
                case "merchant": v.Age = AgeBand.Middle; v.Classes.Add(Classes.Merchant); v.Classes.Add(Classes.Keeper); break;
                case "townsold": v.Age = AgeBand.Old; v.Classes.Add(Classes.Townsfolk); v.Classes.Add(Classes.Peasant); break;
                // the captain's report voices (CaptainVoice asks for them by name): no class, so never cast for anyone else
                case "captain": case "captainf": v.Age = AgeBand.Middle; break;
                default: v.Age = AgeBand.Young; v.Classes.Add(Classes.Townsfolk); v.Classes.Add(Classes.Peasant); break;
            }
            return v;
        }

        /// <summary>One row of the pack's cast table (accent, name, gender, age, classes), or null.</summary>
        public static Voice ParseRow(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) return null;
            string[] p = line.Split('\t');
            if (p.Length < 5 || p[0] == "accent") return null;
            var v = new Voice { Accent = p[0].Trim(), Name = p[1].Trim(), Female = p[2].Trim() == "female", Age = ParseAge(p[3]) };
            foreach (string c in p[4].Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries)) v.Classes.Add(c.Trim().ToLowerInvariant());
            return v;
        }

        /// <summary>The voice to cast, or null (nothing fits: on screen only). <paramref name="scratch"/> is cleared and used, so a call allocates
        /// nothing once warm.</summary>
        public static Voice Cast(IList<Voice> voices, Speaker s, uint seed, ICollection<string> avoid, List<Voice> scratch)
        {
            scratch.Clear();
            AgeBand band = BandOf(s.Age);
            bool exact = false;
            for (int i = 0; i < voices.Count; i++)
            {
                Voice v = voices[i];
                if (!Fits(v, s)) continue;
                if (v.Age == band && !exact) { scratch.Clear(); exact = true; }
                if (exact && v.Age != band) continue;
                scratch.Add(v);
            }
            if (scratch.Count == 0) return null;
            scratch.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            int n = scratch.Count, start = (int)(seed % (uint)n);
            if (avoid != null && avoid.Count > 0)
                for (int i = 0; i < n; i++)
                {
                    Voice v = scratch[(start + i) % n];
                    if (!avoid.Contains(v.Name)) return v;
                }
            return scratch[start];
        }
    }
}
