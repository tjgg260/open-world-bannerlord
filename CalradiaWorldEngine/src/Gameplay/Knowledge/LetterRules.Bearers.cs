using System;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 delta 12-06, "anyone can carry it" (tools/design/LIVING_LETTERS.md; switch living_letters_any_bearer), and the AI
    /// Influence letters bridge (switch living_letters_aii): the pure rules, no game types (tests: LetterBearerRulesTests).
    /// Who carries the letter sets its cost, its pace, who may stop it, how far it may go, and how it is lost.
    /// </summary>
    public static partial class LetterRules
    {
        /// <summary>The bearers. A companion is the shipped bearer (Errand.Bearer); the rest are Errand.BearerKind.</summary>
        public const string ByCompanion = "companion", BySoldier = "soldier", ByRunner = "runner", ByBoy = "boy", ByPilgrim = "pilgrim",
                            ByLordsMan = "lordsman";

        /// <summary>A lord lends one of his men from this relation up.</summary>
        public const int LendRelation = 5;
        /// <summary>What the favour costs in relation: a lord's 1, a notable's 2.</summary>
        public const int LordFavour = 1, NotableFavour = 2;
        /// <summary>A village boy runs no further than this many days there and back.</summary>
        public const double BoyReachDays = 2;
        /// <summary>A runner's letter sold on the road: the chance, in peace and when a realm the road crosses is at war with the
        /// recipient's. Only a hired runner sells a letter.</summary>
        public const double BribePeace = 0.08, BribeWar = 0.20;
        /// <summary>A sold letter still arrives, this many hours late.</summary>
        public const double BribeDelayHours = 12;
        /// <summary>A runner, boy or lord's man back with the answer rides off home this long after the talk.</summary>
        public const double LeaveAfterHours = 2;
        /// <summary>At most this many hired letters on the roads at once (the companions' three are apart).</summary>
        public const int MaxHired = 6;

        public static bool IsBearerKind(string kind) =>
            kind == ByCompanion || kind == BySoldier || kind == ByRunner || kind == ByBoy || kind == ByPilgrim || kind == ByLordsMan;

        /// <summary>What it costs the player in denars. letterCost: the shipped companion cost for the distance; days: the days away.</summary>
        public static int Cost(string bearer, int letterCost, int days)
        {
            switch (bearer)
            {
                case BySoldier: return Math.Max(1, letterCost / 2);
                case ByRunner: return 3 + Math.Max(1, days);
                case ByBoy: return days <= 1 ? 1 : 2;
                case ByPilgrim: return 5;
                case ByLordsMan: return 0;   // (a favour: relation, not coin)
                default: return letterCost;
            }
        }

        /// <summary>The relation a lord's man costs: a lord 1, a notable 2; nothing for anyone else.</summary>
        public static int Favour(string bearer, bool notable) => bearer == ByLordsMan ? (notable ? NotableFavour : LordFavour) : 0;

        /// <summary>The bearer's pace against the shipped courier's: a runner is fastest, a mounted man as a courier, a man on foot slow.</summary>
        public static float Pace(string bearer, bool mounted)
        {
            switch (bearer)
            {
                case ByRunner: return 1.3f;
                case ByBoy:
                case ByPilgrim: return 0.4f;
                case BySoldier: return mounted ? 1f : 0.45f;
                default: return 1f;
            }
        }

        /// <summary>The hourly chance of being seen, as a share of the shipped one: two armed men half, a boy a quarter.</summary>
        public static float InterceptFactor(string bearer)
        {
            switch (bearer)
            {
                case BySoldier: return 0.5f;
                case ByBoy: return 0.25f;
                default: return 1f;
            }
        }

        /// <summary>Whether a party near the bearer can stop him. bandit: outlaws; enemyOfSender: at war with the player; enemyOfOwner:
        /// at war with the lord whose man it is. A pilgrim is let pass by lords; a lord's man is stopped only by his lord's enemies
        /// (outlaws are everyone's).</summary>
        public static bool StoppedBy(string bearer, bool bandit, bool enemyOfSender, bool enemyOfOwner)
        {
            switch (bearer)
            {
                case ByPilgrim: return bandit;
                case ByLordsMan: return bandit || enemyOfOwner;
                default: return bandit || enemyOfSender;
            }
        }

        /// <summary>The chance a runner sells the letter (no one else does).</summary>
        public static double BribeChance(string bearer, bool warOnTheRoad) => bearer != ByRunner ? 0 : warOnTheRoad ? BribeWar : BribePeace;

        /// <summary>Whether this bearer can take a letter there. days: there and back; inSettlement: the recipient is in a settlement
        /// (a pilgrim goes from house to house, not after armies). why: in the asker's words.</summary>
        public static bool InReach(string bearer, double days, bool inSettlement, out string why)
        {
            why = "";
            if (bearer == ByBoy && days > BoyReachDays) { why = "that is too far for a boy"; return false; }
            if (bearer == ByPilgrim && !inSettlement) { why = "a pilgrim goes from town to town, not after armies"; return false; }
            return true;
        }

        /// <summary>Whether the bearer rides back with the answer himself. A boy and a pilgrim don't: the answer comes by the
        /// shipped nameless rider.</summary>
        public static bool ComesBack(string bearer) => bearer != ByBoy && bearer != ByPilgrim;

        /// <summary>After the answer is told: a soldier falls back in, a companion too; a runner and a lord's man ride off home.</summary>
        public static bool RejoinsRoster(string bearer) => bearer == null || bearer == ByCompanion || bearer == BySoldier;

        /// <summary>What a load or a fight does to a heroless bearer.</summary>
        public enum Loss { Taken, Robbed, RanHome }

        /// <summary>How a heroless bearer is lost: men taken (soldiers, a lord's man: native captivity of the troops), a runner or a
        /// pilgrim robbed (the letter gone, he not seen again or walking on), a boy running home.</summary>
        public static Loss LostHow(string bearer)
        {
            switch (bearer)
            {
                case BySoldier:
                case ByLordsMan: return Loss.Taken;
                case ByBoy: return Loss.RanHome;
                default: return Loss.Robbed;
            }
        }

        /// <summary>The news of a lost heroless bearer, as people tell it. who: "Hardred, your spearman" / "a runner"; near: a place;
        /// by: who did it (may be empty).</summary>
        public static string LostNews(string bearer, string who, string near, string by)
        {
            string byWhom = string.IsNullOrEmpty(by) ? "" : " by " + by;
            switch (LostHow(bearer))
            {
                case Loss.Taken: return $"{who}, riding with a letter, was taken near {near}{byWhom}";
                case Loss.RanHome: return $"the boy sent with a letter came back crying to {near}: he was stopped on the road{byWhom}";
                default: return $"{who}, carrying a letter, was robbed near {near}{byWhom}, and the letter is gone";
            }
        }

        /// <summary>A sold letter's answer: it came late, and he knew it already.</summary>
        public static string Bribed(string name, string he)
        {
            string He = string.IsNullOrEmpty(he) ? "They" : char.ToUpperInvariant(he[0]) + he.Substring(1);
            return $"{name} writes that your letter came late and opened. {He} heard it already, from another.";
        }

        /// <summary>The name a heroless bearer goes by: "Hardred, your spearman", "a runner from Sargot", "Garios's man".</summary>
        public static string Called(string bearer, string name, string troop, string owner, string place)
        {
            switch (bearer)
            {
                case BySoldier: return string.IsNullOrEmpty(name) ? $"one of your {troop}" : $"{name}, your {troop}";
                case ByRunner: return string.IsNullOrEmpty(place) ? "a runner" : $"a runner from {place}";
                case ByBoy: return string.IsNullOrEmpty(place) ? "a village boy" : $"a boy from {place}";
                case ByPilgrim: return "a pilgrim";
                case ByLordsMan: return string.IsNullOrEmpty(owner) ? "a lord's man" : $"{owner}'s man";
                default: return name ?? "your courier";
            }
        }

        /// <summary>What the bearer says to the player as he sets out (days: expected away).</summary>
        public static string SetsOut(string bearer, int days)
        {
            string when = days <= 1 ? "by tomorrow night" : $"in {days} days or so";
            switch (bearer)
            {
                case ByRunner: return $"Paid and gone. He'll be back {when}.";
                case ByBoy: return "He's off already. Someone will bring the answer back.";
                case ByPilgrim: return "I'll take it on my way, and God speed it. The answer will find you.";
                case ByLordsMan: return $"My man rides at once. Look for him {when}.";
                case BySoldier: return $"They'll ride at once. Look for them {when}.";
                default: return $"I'll ride at once. Look for me again {when}.";
            }
        }

        // ---------------------------------------------------------------- AI Influence's letters (living_letters_aii)

        /// <summary>A bearer waits at the recipient this long for an AI-written reply, then rides home with what he has.</summary>
        public const double AiiWaitHours = 4;
        /// <summary>A letter AI Influence posts to the player is held at most this long for a bearer to bring it.</summary>
        public const double AiiHoldHours = 18;
        /// <summary>A reply that comes after the hand-over is dropped within this window (the hero remembers it anyway).</summary>
        public const double AiiLateHours = 48;

        /// <summary>Whether the bearer still waits at the recipient: an AI reply was asked for, none has come, and the wait is not over.</summary>
        public static bool AiiWait(bool asked, bool replied, double askedAt, double now) => asked && !replied && now - askedAt < AiiWaitHours;

        /// <summary>What becomes of an AI reply that comes. Carry: it is the answer (on time, or on the road home, replacing the
        /// template). Drop: the answer was already handed over (never two). Pass: no letter of ours waits for it.</summary>
        public enum AiiReplyFate { Carry, Drop, Pass }

        public static AiiReplyFate AiiAnswer(bool ours, bool handedOver, double handedAt, double now)
        {
            if (!ours) return AiiReplyFate.Pass;
            if (!handedOver) return AiiReplyFate.Carry;
            return now - handedAt <= AiiLateHours ? AiiReplyFate.Drop : AiiReplyFate.Pass;
        }

        /// <summary>Why a held AI Influence letter is released at once (shown natively), or null to keep holding it for a bearer.</summary>
        public static string ReleaseWhy(bool switchOn, bool atSea, bool inFight, bool besieging, bool prisoner, bool senderWithPlayer, bool bearerLost,
                                        double heldAt, double now)
        {
            if (!switchOn) return "the switch is off";
            if (bearerLost) return "its bearer was lost";
            if (now - heldAt >= AiiHoldHours) return "held too long";
            if (prisoner) return "the player is a prisoner";
            if (atSea) return "the player is at sea";
            if (inFight) return "the player is in a fight";
            if (besieging) return "the player is in a siege";
            if (senderWithPlayer) return "the sender rides with the player";
            return null;
        }
    }
}
