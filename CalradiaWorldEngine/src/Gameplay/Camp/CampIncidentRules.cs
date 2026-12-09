using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// The rules of R-151's native incidents at the fire (camp_incidents; tools/design/CAMP_EVENING.md section 4), game-free for
    /// the xUnit tests. Which incidents are R-151's (the 30 ids of things-todo-wild's table, roadmap/R147_INCIDENTS_TABLE.md,
    /// "The split": registered by id, never by type), who of the party plays each one at the evening fire, the speaker's opening
    /// lines (our words; the player's answers stay native's option texts), and the hold of one incident until the evening.
    /// </summary>
    public static class CampIncidentRules
    {
        /// <summary>Who stands up at the fire: one man; two men face to face, arguing; a few men in a knot; one man by the sick.</summary>
        public enum Cast { One, Two, Group, Sick }

        /// <summary>An incident is held this many days for an evening; then it is resolved unseen (native's cooldown, no effect).</summary>
        public const double HoldDays = 2.0;


        /// <summary>Seconds the actors play at the fire before the speaker walks to the player.</summary>
        public const float SceneSeconds = 8f;
        /// <summary>Seconds after which an incident the player never comes to hear is resolved unseen.</summary>
        public const float GiveUpSeconds = 150f;
        /// <summary>The speaker opens the talk this close to the player (metres).</summary>
        public const float TalkRange = 3.5f;

        public struct Row
        {
            public string Id;
            public Cast Cast;
            public bool Field;      // a post-battle row (table kit K5): played at the next evening's fire for now
            public string Opening;  // the speaker's first line, in our words
        }

        private static readonly Row[] Rows =
        {
            R("spoiled_food_supplies", Cast.One, false, "Captain, look at this. Maggots, in the bread we bought. The men won't touch it, and I can't blame them."),
            R("veterans_demand_privileges", Cast.Two, false, "Captain, the old hands take the best of the pot every night and leave us the scrapings. It isn't right."),
            R("an_affair_of_honor", Cast.Two, false, "Captain, these two have been at each other since noon. One called the other a liar before the whole company. They want it settled with steel, and they want you to say how."),
            R("troops_fight_over_insult", Cast.Two, false, "Captain! The horseman says we foot are only good for holding his reins. Say the word and I'll teach him otherwise."),
            R("arrow_proofing", Cast.One, false, "Captain, see this? A pedlar in the village sold it me. Rub it on and no arrow will bite. I'll be the last man standing, you'll see."),
            R("purebred_horse", Cast.One, false, "Captain, come and look at my new mount! Spent every coin I had. Spirited, the man said. A real war-horse."),
            R("camp_fever", Cast.Sick, false, "Captain, two of the lads are burning up. Sweating, shaking, and one has spots coming. I don't like the look of it."),
            R("lice_and_fleas", Cast.One, false, "Captain, half the company is scratching itself raw. Lice, the lot of them. It'll be all of us by the week's end."),
            R("saint_of_the_woods", Cast.One, true, "Captain, an old man in white came out of the trees after the fight. He says a saint of the wood gave us the day, and the saint will want his share."),
            R("servants_of_mercy", Cast.Sick, true, "Captain, there are holy sisters at the edge of camp. They saw the fighting and they've come to tend our wounded, if you'll let them."),
            R("right_of_pillage", Cast.Group, false, "Captain, we bled for that town. The custom is three days for the men who took the walls. The lads want what's theirs."),
            R("donative_demand", Cast.Group, false, "Captain, we've talked it over. In the old empire, a commander shared his good fortune when his chest was full. Yours is full."),
            R("vedmaks_treasure", Cast.One, false, "Captain, the villagers have a witch-man in the woods who sits on a hoard. They'd thank us for taking it off him. Just say the word."),
            R("wedding_celebration", Cast.Group, false, "Captain... it's like this. Our friend here got married. Today. Bit sudden, like. We were hoping for something to drink his health with."),
            R("kannic_splendors", Cast.One, false, "Captain, look! A map, from a pedlar. The old Kannic kings buried their gold out there in the sand. A day's digging, that's all I ask."),
            R("honor_the_slain_foe", Cast.One, true, "Captain, some of the men we fought today were our own folk, from our own hills. We would bury them properly, the old way."),
            R("coin_clipping", Cast.Group, true, "Captain? We were only... the edges of the coins were rough, see. We were smoothing them. That's all."),
            R("vintage_of_victory", Cast.One, true, "Captain, look what we found in their baggage. A whole cask of wine, and good wine at that. The lads are watching it like hungry dogs."),
            R("no_time_to_mourn", Cast.One, true, "Captain, the ground is frozen hard and the wood is too wet to burn. We can't bury our dead here as they deserve."),
            R("no_mood_for_mercy", Cast.Group, true, "Captain, they killed him. You saw it. And now we're to feed and guard the men who did it? The lads won't stand for it."),
            R("misplaced_vengeance", Cast.Group, true, "Captain, you saw what was done in that village. These prisoners are no better than the men who did it. Let us settle it."),
            R("sleeping_sentry", Cast.Two, false, "Captain, we found this one asleep at his post. Snoring, with the whole company's lives in his hands. The men want the gauntlet for him."),
            R("ennoble_a_fighter", Cast.One, true, "Captain, a word? I held the line today when the riders came. I'd ride with them, if you'd let me. I've earned a horse."),
            R("gnostic_boys", Cast.Two, false, "Captain, these two have been preaching at the fires all evening. The world is a lie, they say, and nothing in it matters. The men are listening."),
            R("mad_dog", Cast.Group, false, "Captain, the lads at the fire have been telling the tale of you in the last fight. The way they tell it, you're more devil than man. They mean it kindly."),
            R("ill_conceived_plans", Cast.Group, false, "Captain, we've a plan. We hide in a wagon, see, and when the bandits come to rob it, out we jump. It can't fail."),
            R("souvenirs", Cast.Group, true, "Captain, look what we took from them! Something to remember the day by."),
            R("failed_inspection", Cast.One, false, "Captain, I went down the lines this morning. Straps frayed, bridles cracked, half the buckles held with string. It's a disgrace."),
            R("job_offer", Cast.One, false, "Captain, a word? The arena master in town saw me fight. He's offered me a place, with good pay. I wanted to tell you myself."),
            R("just_rewards", Cast.Group, true, "Captain, that was a hard day. We held, and we won. The lads were wondering if there'd be something for it."),
        };

        private static Row R(string id, Cast cast, bool field, string opening) =>
            new Row { Id = Prefix + id, Cast = cast, Field = field, Opening = opening };

        /// <summary>Native's ids carry this prefix.</summary>
        public const string Prefix = "incident_";

        private static readonly Dictionary<string, int> Index = BuildIndex();

        private static Dictionary<string, int> BuildIndex()
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < Rows.Length; i++) d[Rows[i].Id] = i;
            return d;
        }

        /// <summary>The ids R-151 registers (with the prefix), in the table's order.</summary>
        public static IEnumerable<string> Ids
        {
            get { for (int i = 0; i < Rows.Length; i++) yield return Rows[i].Id; }
        }

        public static int Count => Rows.Length;

        /// <summary>Whether an incident is R-151's (by id; types are never used).</summary>
        public static bool Ours(string id) => id != null && Index.ContainsKey(id);

        /// <summary>The row of one of R-151's incidents; false for any other id.</summary>
        public static bool For(string id, out Row row)
        {
            row = default;
            if (id == null || !Index.TryGetValue(id, out int i)) return false;
            row = Rows[i];
            return true;
        }

        /// <summary>How many men a cast needs standing (the speaker first).</summary>
        public static int Actors(Cast c) => c == Cast.Two ? 2 : c == Cast.Group ? 3 : 1;

        /// <summary>The fewest the cast can be played with (a knot of two will do).</summary>
        public static int MinActors(Cast c) => c == Cast.Two || c == Cast.Group ? 2 : 1;
    }

    /// <summary>One incident held until the evening: a newer one takes its place (the old one is handed back to be resolved unseen),
    /// and one held <see cref="CampIncidentRules.HoldDays"/> days runs out.</summary>
    public sealed class CampHold<T> where T : class
    {
        public T Item { get; private set; }
        public double Since { get; private set; }

        /// <summary>Holds <paramref name="item"/> from <paramref name="nowDays"/>; returns the one it displaced, or null.</summary>
        public T Offer(T item, double nowDays)
        {
            T old = Item;
            Item = item;
            Since = nowDays;
            return ReferenceEquals(old, item) ? null : old;
        }

        /// <summary>The held one if it has run out (and lets it go), else null.</summary>
        public T Expired(double nowDays)
        {
            if (Item == null || nowDays - Since < CampIncidentRules.HoldDays) return null;
            T old = Item;
            Item = null;
            return old;
        }

        /// <summary>Takes the held one for tonight (null if none).</summary>
        public T Take()
        {
            T old = Item;
            Item = null;
            return old;
        }
    }
}
