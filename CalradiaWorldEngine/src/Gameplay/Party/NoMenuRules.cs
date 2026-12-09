using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>Audit 1201 item 13 (tools/design/NO_MENU_SWEEP.md): the pure rules of the no-menu sweep, tested offline
    /// (xUnit NoMenuRulesTests). The hail (hail_no_menu), the hunt's talk (hunt_talk), the board's reader (board_talk).</summary>
    public static class HailRules
    {
        /// <summary>The menu native opens to hold a meeting talk.</summary>
        public const string MeetingMenu = "encounter_meeting";

        /// <summary>The meeting menu is kept unseen while a hail of a party at peace is open (the talk is held in the world).</summary>
        public static bool HideMenu(string menuId, bool hailOpen, bool peaceful) => hailOpen && peaceful && menuId == MeetingMenu;

        /// <summary>When a peaceful hail's talk is over, native's meeting menu would start a battle and show the encounter menu
        /// unless the encounter is being left. Leave it when: the encounter is still open on the party hailed, no battle has
        /// started, the party is still at peace (no hostile choice was taken in the talk), the player is not leaving anyway, and
        /// no quest holds the party.</summary>
        /// <summary>D171 (party_talk_same_man): whether the man the player hailed may speak for his party in place of its conversation
        /// character: neither is a hero and both have the same occupation, so native's meeting lines (read off the speaker's character)
        /// still fit.</summary>
        public static bool AddressedSpeaks(bool partnerIsHero, bool addressedIsHero, bool sameOccupation) =>
            !partnerIsHero && !addressedIsHero && sameOccupation;

        /// <summary>D167 (party_strike_reaction): how long damaging blows on a peaceful party's men add up (s).</summary>
        public const float StrikeWindow = 60f;

        /// <summary>D167: whether the player's blows on a peaceful party have become an attack: a man knocked down or killed, or a
        /// second damaging blow within <see cref="StrikeWindow"/>. The first only warns, so one stray swing starts no war.</summary>
        public static bool StrikeIsAttack(int damagingBlows, bool downed) => downed || damagingBlows >= 2;

        public static bool Leave(bool encounterOnHailed, bool battleStarted, bool atWarNow, bool leavingAlready, bool questParty) =>
            encounterOnHailed && !battleStarted && !atWarNow && !leavingAlready && !questParty;
    }

    /// <summary>D167 (party_carcass_loot): how much of a party's goods a dead pack animal carried.</summary>
    public static class CarcassRules
    {
        /// <summary>The weight one animal carried: the goods shared over the animals, at most <paramref name="mostPerAnimal"/>.</summary>
        public static float Share(float goodsWeight, int animals, float mostPerAnimal) =>
            Math.Max(0f, Math.Min(mostPerAnimal, goodsWeight / Math.Max(1, animals)));

        /// <summary>How many of one good go into <paramref name="room"/> of weight: all that fit, and at least one of the first good
        /// when nothing else was taken, so a dead mule is not empty because its goods are heavy.</summary>
        public static int Units(int have, float unitWeight, float room, bool nothingTakenYet)
        {
            if (have <= 0) return 0;
            if (unitWeight <= 0f) return have;
            int fit = (int)Math.Floor(room / unitWeight);
            if (fit <= 0) return nothingTakenYet && room > 0f ? 1 : 0;
            return Math.Min(have, fit);
        }
    }

    public static class HuntJoinRules
    {
        public enum Line { Welcome, Late, Refused, Already }

        /// <summary>How far a hunt looks for game: a joined hunt looks twice as far (the player came to hunt, not to wander).</summary>
        public const float SearchJoined = 600f;
        /// <summary>A joined hunt that has found no game for this long says so and goes home.</summary>
        public const float GiveUpSeconds = 180f;

        /// <summary>The hunter's answer: already with us; refused (a lord's chase without leave); late (a beast is already down:
        /// a share for carrying it); welcome.</summary>
        public static Line Answer(bool already, bool permitted, int kills)
        {
            if (already) return Line.Already;
            if (!permitted) return Line.Refused;
            return kills >= 1 ? Line.Late : Line.Welcome;
        }

        /// <summary>The radius the hunt looks for game in: the unjoined rules as before (150 m held inside the drive's range
        /// without the stalk, else 300 m); joined, 600 m.</summary>
        public static float SearchRadius(bool joined, bool stalk, bool rangeHeld)
        {
            if (joined) return SearchJoined;
            return !stalk && rangeHeld ? 150f : 300f;
        }

        public static bool GiveUp(bool joined, float secondsWithoutGame) => joined && secondsWithoutGame >= GiveUpSeconds;
    }

    public static class BoardTalkRules
    {
        public struct Candidate
        {
            public float Distance;
            public bool Hostile, InTalk, Child, IsPlayer, TownPerson, Guard, Mounted;
        }

        /// <summary>How near the board a reader must stand.</summary>
        public const float ReachMetres = 25f;
        /// <summary>The most sheets a reader goes through in one talk.</summary>
        public const int MaxLines = 6;
        /// <summary>The town's own people first, then the gate's guards, then anyone else: metres added to the distance.</summary>
        public const float GuardPenalty = 5f, OtherPenalty = 10f;

        /// <summary>The reader: the best of those in reach who can talk now; -1 when there is none.</summary>
        public static int PickReader(IList<Candidate> c, int count)
        {
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Candidate x = c[i];
                if (x.IsPlayer || x.Hostile || x.InTalk || x.Child || x.Mounted || x.Distance > ReachMetres) continue;
                float score = x.Distance + (x.TownPerson ? 0f : x.Guard ? GuardPenalty : OtherPenalty);
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }

        /// <summary>Which sheets are offered, in order: the notices (jobs) first, then the sheets of places, up to the cap.
        /// Returns the number of notices and of place sheets offered.</summary>
        public static void Offered(int notices, int sheets, out int noticesOffered, out int sheetsOffered)
        {
            noticesOffered = Math.Min(Math.Max(0, notices), MaxLines);
            sheetsOffered = Math.Min(Math.Max(0, sheets), MaxLines - noticesOffered);
        }
    }
}
