using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>What sets a companion talking on the march (tools/design/WISHLIST_SOCIETY_WAR.md 5).</summary>
    public enum BanterTrigger { Dusk, Dawn, Rain, Snow, HomeRegion, NearTown, LowFood, Victory, Defeat, Raid, Execution, Wounded, Silence, BurntVillage, Battlefield, Fog, Mud, Helped, Misdeed,
        RoadKind, RoadCheap, RoadCruel }   // (RoadKind..RoadCruel: after a roadside scene (Alive/Happenings): a kindness, a bargain, a robbery)

    /// <summary>One remark: anyone may say it (no trait), or only a companion whose trait has that sign.</summary>
    public sealed class BanterLine
    {
        public string Text;
        public string Trait;   // mercy, valor, honor, generosity, calculating (null: anyone)
        public int Sign;       // +1 / -1

        public bool Fits(Hero h) => Trait == null || h != null && System.Math.Sign(h.GetTraitLevel(Traits.Of(Trait))) == Sign;
    }

    /// <summary>Two companions of opposed character trading lines (A has the trait's sign, B the other or none).</summary>
    public sealed class BanterExchange
    {
        public BanterTrigger When;
        public string Trait;
        public string[] Lines;   // alternate: A, B, A, B
    }

    internal static class Traits
    {
        public static TraitObject Of(string name)
        {
            switch (name)
            {
                case "mercy": return DefaultTraits.Mercy;
                case "valor": return DefaultTraits.Valor;
                case "honor": return DefaultTraits.Honor;
                case "generosity": return DefaultTraits.Generosity;
                default: return DefaultTraits.Calculating;
            }
        }
    }

    /// <summary>
    /// The banter's lines: a starter set, unvoiced (decision 2, recommended), written lore-neutral and short enough for a
    /// subtitle. Placeholders: {PLAYER} (the player's first name), {TOWN} (the settlement in sight), {REGION} (the
    /// culture whose land this is), {WHO} (the other side of the last deed). More lines go here (the doc's 5-8 days of
    /// writing); every trigger keeps at least two lines anyone can say, so a pick never comes up empty.
    /// </summary>
    public static class BanterLines
    {
        private static BanterLine L(string text, string trait = null, int sign = 1) => new BanterLine { Text = text, Trait = trait, Sign = sign };

        public static readonly Dictionary<BanterTrigger, BanterLine[]> Lines = new Dictionary<BanterTrigger, BanterLine[]>
        {
            [BanterTrigger.Dusk] = new[]
            {
                L("Sun's going. We should think about where we sleep."),
                L("Dark soon. I'd rather not meet anyone on this road at night."),
                L("Light a torch or two, {PLAYER}. The road's harder to see than the men on it.", "calculating"),
                L("Night falls. Good. Let them come at us in the dark, if they dare.", "valor"),
                L("Another day gone. I hope the men in the back ate something.", "generosity"),
            },
            [BanterTrigger.Dawn] = new[]
            {
                L("Morning. My back says I slept on a root."),
                L("Light at last. Let's make some ground before the heat."),
                L("Dawn. Count the horses before we go. Twice.", "calculating"),
                L("A new day, {PLAYER}. Let's make it count.", "valor"),
            },
            [BanterTrigger.Rain] = new[]
            {
                L("Rain again. The road will be mud by noon."),
                L("Keep the bowstrings dry, lads, or you'll be throwing rocks."),
                L("Wet boots, wet bread, wet everything. Soldiering.", "honor", -1),
                L("Rain hides tracks. Ours and theirs.", "calculating"),
            },
            [BanterTrigger.Snow] = new[]
            {
                L("Snow. I can't feel my fingers on the reins."),
                L("If we stop too long out here, we won't start again."),
                L("Wrap the wounded well. The cold takes the weak first.", "mercy"),
            },
            // banter_more
            [BanterTrigger.BurntVillage] = new[]
            {
                L("That was {TOWN}. Look at it. Somebody's hearth, once."),
                L("Burnt to the ground. Whoever did it will do it again, if nobody stops them."),
                L("War is a fine thing in songs. {TOWN} is the real song.", "mercy"),
                L("They'll rebuild, if they're left alone. Timber is cheap; patience isn't.", "calculating"),
                L("Whoever did this will answer for it, {PLAYER}. I'd like to be there.", "valor"),
            },
            [BanterTrigger.Battlefield] = new[]
            {
                L("A fight was here, not long ago. Mind the ground, {PLAYER}."),
                L("Crows. There's always crows after."),
                L("Somebody should bury them. Somebody always says that, and then rides on.", "mercy"),
                L("Count the helmets left behind. Useful, if you don't mind whose they were.", "calculating"),
                L("They stood and fought here. That counts for something.", "honor"),
            },
            [BanterTrigger.Fog] = new[]
            {
                L("Can't see my own horse's ears. If anyone wants to jump us, it's the day for it."),
                L("Fog. Keep the column tight and talk low."),
                L("Fog like this, you hear them before you see them. Mostly.", "calculating"),
                L("Let them come out of the fog. I'll meet them.", "valor"),
            },
            [BanterTrigger.Mud] = new[]
            {
                L("Mud to the hocks. We'll be late wherever we're going."),
                L("The road's a bog. The horses hate it, and so do I."),
                L("Mind the carts in the mud: one wheel, and the whole column stops.", "calculating"),
                L("Walk the horses, lads. Spare them.", "mercy"),
            },
            [BanterTrigger.HomeRegion] = new[]
            {
                L("{REGION} land. I know these hills. I grew up a few days from here."),
                L("Smell that? Home. Never thought I'd miss it."),
                L("Back in {REGION} country. Mind your purse: I know how my own people bargain.", "calculating"),
                L("My people will feed us here, {PLAYER}, if we treat them right.", "generosity"),
            },
            [BanterTrigger.NearTown] = new[]
            {
                L("That's {TOWN} ahead. A bed and a hot meal, if the gods are kind."),
                L("{TOWN}. Let's not spend everything in the first tavern this time."),
                L("{TOWN}'s walls. I'd hate to be the one ordered to climb them.", "valor", -1),
                L("{TOWN}. Good market. We should sell before the prices turn.", "calculating"),
                L("Look at those towers on {TOWN}. Someone paid a fortune for them.", "honor"),
            },
            [BanterTrigger.LowFood] = new[]
            {
                L("The food won't last two days, {PLAYER}. Just so you know."),
                L("The men are counting crumbs. We need to buy grain."),
                L("If we don't eat soon, they'll start eating the horses.", "calculating"),
                L("I'll go short. Give my share to the wounded.", "generosity"),
            },
            [BanterTrigger.Victory] = new[]
            {
                L("We beat {WHO}. Drinks are on whoever's still standing."),
                L("That's that. Bind the cuts before they fester."),
                L("Did you see them run? That's a story for the tavern.", "valor"),
                L("Good work. Let's see what they were carrying.", "calculating"),
                L("We won. I still don't like the sight of it.", "mercy"),
            },
            [BanterTrigger.Defeat] = new[]
            {
                L("We'll be back for {WHO}. Not today, but we'll be back."),
                L("Count who's left. Then count again. I can't bear to do it."),
                L("No shame in living to fight again.", "valor", -1),
                L("We charged into that like fools. We'll plan next time.", "calculating"),
                L("I'd sooner have died than run.", "valor"),
            },
            [BanterTrigger.Raid] = new[]
            {
                L("{WHO} won't forget us."),
                L("Well. We've full bags and empty hearts."),
                L("Those were farmers, {PLAYER}. Farmers.", "mercy"),
                L("War feeds on villages. Better theirs than ours.", "mercy", -1),
            },
            [BanterTrigger.Execution] = new[]
            {
                L("Word of {WHO}'s end will travel ahead of us."),
                L("It's done. Let's not speak of it."),
                L("There was no honour in that.", "honor"),
                L("One enemy fewer. That's arithmetic, not cruelty.", "calculating"),
            },
            [BanterTrigger.Wounded] = new[]
            {
                L("Half the column is bandaged. We need a town and a surgeon."),
                L("The wounded slow us. We should rest a while."),
                L("Every groan from the carts is a man I fought beside.", "mercy"),
            },
            [BanterTrigger.RoadKind] = new[]
            {
                L("That was well done, {PLAYER}. People remember a hand on the road."),
                L("Not every captain would have stopped."),
                L("I couldn't have ridden past either.", "mercy"),
                L("Kindness is cheap, and costs us a morning.", "calculating"),
                L("A good deed on a bad road. It'll come back to us.", "honor"),
            },
            [BanterTrigger.RoadCheap] = new[]
            {
                L("A fair price, and no blood. I'll take that."),
                L("He sold too cheap. Did you see his face?", "mercy"),
                L("Good trade, {PLAYER}. That cart was worth twice what we paid.", "calculating"),
            },
            [BanterTrigger.RoadCruel] = new[]
            {
                L("Well. That's done, then."),
                L("They had little enough already, {PLAYER}.", "mercy"),
                L("A man of honour doesn't strip the helpless.", "honor"),
                L("Spoils are spoils. Don't look so grim.", "calculating"),
            },
            [BanterTrigger.Silence] = new[]
            {
                L("Quiet road."),
                L("Anyone know a song that isn't about dying?"),
                L("I had a dog once that walked better than this column."),
                L("When this is over, I'm buying a farm. A small one. No sheep.", "valor", -1),
                L("The quieter it is, the more I check the treeline.", "calculating"),
                L("You're a fair captain, {PLAYER}. Don't let it go to your head.", "honor"),
                L("Someone fetch the cook a better pot. Please.", "generosity"),
            },
        };

        /// <summary>Two companions at odds: A (the trait's sign) and B (anyone else) trade the lines.</summary>
        public static readonly BanterExchange[] Exchanges =
        {
            new BanterExchange
            {
                When = BanterTrigger.Raid, Trait = "mercy",
                Lines = new[]
                {
                    "We burned their seed grain. They'll starve this winter.",
                    "They'd have done the same to us. That's war.",
                    "That doesn't make it right.",
                    "No. It makes it war.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Victory, Trait = "mercy",
                Lines = new[]
                {
                    "Treat the prisoners decently. They fought well enough.",
                    "They'll fetch a good ransom whatever their bruises.",
                    "Is a ransom all you see in a man?",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Defeat, Trait = "valor",
                Lines = new[]
                {
                    "We should have held the line.",
                    "We'd be dead men holding it.",
                    "Better that than this.",
                    "Speak for yourself. I like breathing.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Execution, Trait = "honor",
                Lines = new[]
                {
                    "A lord's word should have been his life's ransom.",
                    "And now he'll never raise an army against us again.",
                    "We'll be judged for this, mark me.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.NearTown, Trait = "generosity",
                Lines = new[]
                {
                    "First round's mine when we get in.",
                    "You said that last time. And the time before.",
                    "And I paid! Mostly.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Silence, Trait = "calculating",
                Lines = new[]
                {
                    "If we sold the spare horses we'd clear a hundred denars.",
                    "And walk the rest of the way?",
                    "Some of us. Not me.",
                },
            },
        };

        static BanterLines()
        {
            // The writing pass (BanterLinesMore): more remarks for every trigger, more exchanges.
            foreach (var kv in BanterLinesMore.Lines)
                Lines[kv.Key] = Lines.TryGetValue(kv.Key, out BanterLine[] have) ? have.Concat(kv.Value).ToArray() : kv.Value;
            Exchanges = Exchanges.Concat(BanterLinesMore.Exchanges).ToArray();
        }

        /// <summary>The lines a hero may say for a trigger (his trait lines first, then anyone's).</summary>
        public static IEnumerable<BanterLine> For(BanterTrigger t, Hero h) =>
            Lines.TryGetValue(t, out BanterLine[] all) ? all.Where(l => l.Fits(h)) : Enumerable.Empty<BanterLine>();

        public static bool HasOwnLine(BanterTrigger t, Hero h) =>
            Lines.TryGetValue(t, out BanterLine[] all) && all.Any(l => l.Trait != null && l.Fits(h));
    }
}
