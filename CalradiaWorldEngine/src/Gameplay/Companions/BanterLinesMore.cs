using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>
    /// The writing pass on the banter (WISHLIST_SOCIETY_WAR 5.4, "a far larger dialogue tree"): more remarks for every trigger and more
    /// exchanges between companions of opposed character, merged into <see cref="BanterLines"/> at start-up. Same voice as the
    /// starter set: short, unvoiced, lore-neutral; placeholders {PLAYER}, {TOWN}, {REGION}, {WHO}.
    /// </summary>
    internal static class BanterLinesMore
    {
        private static BanterLine L(string text, string trait = null, int sign = 1) => new BanterLine { Text = text, Trait = trait, Sign = sign };

        public static readonly Dictionary<BanterTrigger, BanterLine[]> Lines = new Dictionary<BanterTrigger, BanterLine[]>
        {
            [BanterTrigger.Dusk] = new[]
            {
                L("Last light. Water the horses before the dark takes the road."),
                L("Look at that sky. Red at night, they say. I never learned what that means."),
                L("We make camp soon, I hope. My feet have opinions."),
                L("Dusk is when bandits wake. Keep the column close.", "calculating"),
                L("Good light for a charge. Bad light for walking.", "valor"),
                L("Someone check the wounded have blankets.", "mercy"),
            },
            [BanterTrigger.Dawn] = new[]
            {
                L("Cold ground, cold porridge, cold sky. And still I'd rather be here than a barracks."),
                L("Birds are up. They have it easy."),
                L("Mist's lifting. We'll see what the day has for us."),
                L("An early start is a day in hand.", "calculating"),
                L("Good morning, {PLAYER}. I dreamt of a roof.", "generosity"),
            },
            [BanterTrigger.Rain] = new[]
            {
                L("My cloak has given up. So have I."),
                L("This is what the farmers pray for, and I curse."),
                L("Every road is a river when it rains like this."),
                L("The wet gets in the mail. We'll be oiling it for a week.", "calculating"),
                L("A little rain never killed a man. Fevers do.", "mercy"),
                L("Rain's a good day to be an ambusher, so stay sharp.", "valor"),
            },
            [BanterTrigger.Snow] = new[]
            {
                L("Snow on the road, snow in my beard. Soldiering is a glamorous life."),
                L("Look at the horses' breath. We should walk, spare them."),
                L("A white world. Pretty, until you have to cross it."),
                L("No tracks in the snow but ours. Nobody is fool enough to be out here.", "calculating"),
                L("Share your blanket with the boy at the back, he's blue.", "generosity"),
            },
            [BanterTrigger.HomeRegion] = new[]
            {
                L("That accent in the next village, I'd know it anywhere. Home."),
                L("They'll want news from us here, {PLAYER}. They always do."),
                L("Mother's cooking is a day's ride from here. Don't tempt me."),
                L("{REGION} folk are proud and poor. Be gentle with the prices.", "honor"),
            },
            [BanterTrigger.NearTown] = new[]
            {
                L("{TOWN}! A bath, if there's any justice."),
                L("I can smell the bread from here. Or the tannery. Hard to tell."),
                L("Let's see if {TOWN} remembers us, or owes us."),
                L("{TOWN} will have news. And news is worth more than silver.", "calculating"),
                L("Mind the gate guards in {TOWN}. They like a quarrel.", "honor"),
                L("{TOWN}. If we stay a night, buy the lads a round.", "generosity"),
            },
            [BanterTrigger.LowFood] = new[]
            {
                L("Hard bread and no butter. We're not eating, we're surviving."),
                L("My stomach has started its own conversation."),
                L("We could forage. It'll cost us a half day, but it beats the horses."),
                L("Better to be hungry on the road than dead in a town we couldn't pay.", "calculating"),
                L("Feed the children in the baggage first. I mean it.", "mercy"),
            },
            [BanterTrigger.Victory] = new[]
            {
                L("Tell it right in the tavern: we were outnumbered."),
                L("The grass will be green there next spring."),
                L("{WHO} fought well. I'll say that."),
                L("A victory is only a delay. But it's a good delay.", "calculating"),
                L("Let's honour our dead before we count the loot.", "honor"),
                L("That was a good fight. Let's have another.", "valor"),
            },
            [BanterTrigger.Defeat] = new[]
            {
                L("We lived. That's the whole of the good news."),
                L("{WHO} had the better ground. Remember that."),
                L("I lost friends there. I'll not forget."),
                L("A bad day. They happen. The bad captains are the ones who pretend otherwise.", "honor"),
                L("Write down what went wrong. Then burn it, and don't do it again.", "calculating"),
            },
            [BanterTrigger.Raid] = new[]
            {
                L("The smoke will be seen for days."),
                L("They'll sing about {WHO} for years, and not kindly."),
                L("A fine haul. I've no appetite for it."),
                L("Take what we need and leave the children their roof next time.", "mercy"),
            },
            [BanterTrigger.Execution] = new[]
            {
                L("Fewer words next time. The wait is the cruelty."),
                L("A man's last hour. I looked away."),
                L("The crowd will remember {WHO}'s face and forget the reason."),
                L("A clean end. The law is the law.", "honor", -1),
            },
            [BanterTrigger.Wounded] = new[]
            {
                L("Too many limping. A fight now would end us."),
                L("The surgeon's out of cloth. We need linen and clean water."),
                L("Rest them, {PLAYER}. A wounded man who walks too soon is a dead man later.", "mercy"),
            },
            [BanterTrigger.Silence] = new[]
            {
                L("Horses and leather. That's what a march smells like."),
                L("Do you ever wonder what the farmers think we are?"),
                L("Three days ago I knew my name. Now I'm only \"you there\"."),
                L("This wouldn't be so bad if they'd stop sending us uphill."),
                L("A coin for what you're thinking, {PLAYER}.", "generosity"),
                L("I'll tell you what bothers me: it's too quiet. Always is, before.", "valor"),
            },
            [BanterTrigger.BurntVillage] = new[]
            {
                L("The well's still there. That's how you know someone lived here."),
                L("Chimneys. Only the chimneys stand."),
                L("It could be our village next. Remember that."),
                L("Forty winters of work, gone in an afternoon.", "mercy"),
            },
            [BanterTrigger.Battlefield] = new[]
            {
                L("Broken spears in the grass. A bad place to camp."),
                L("Whoever lost here lost everything."),
                L("They didn't even get a proper burial. That bothers me.", "honor"),
                L("Look for anything worth carrying. They won't mind.", "calculating", -1),
            },
            [BanterTrigger.Helped] = new[]
            {
                L("Not many would have stopped. I'm glad you did."),
                L("That's one good story the road will tell about us."),
                L("It cost us little, and it meant a good deal to them."),
                L("Word of kindness travels faster than word of a victory, {PLAYER}.", "calculating"),
                L("That was well done. Truly.", "mercy"),
                L("A fair deed. It does us credit.", "honor"),
            },
            [BanterTrigger.Misdeed] = new[]
            {
                L("We'll hear about that one again."),
                L("I'd not have done it, {PLAYER}. But I won't say it twice."),
                L("There was no need. There was a better way.", "mercy"),
                L("A thief's trade, that. Not a captain's.", "honor"),
                L("Well, it's done. Just make sure nobody saw.", "calculating"),
            },
            [BanterTrigger.Fog] = new[]
            {
                L("I can hear the column but not see it. Call out, lads."),
                L("Fog is the best cloak a coward ever had. And the worst trap for a fool."),
                L("Slow pace. Hands on hilts.", "calculating"),
            },
            [BanterTrigger.Mud] = new[]
            {
                L("My boots have left me. They're somewhere back there."),
                L("A cart axle-deep means twenty men pulling. I'll pass."),
                L("Everything we own is mud now. Even the bread."),
            },
        };

        public static readonly BanterExchange[] Exchanges =
        {
            new BanterExchange
            {
                When = BanterTrigger.Rain, Trait = "calculating",
                Lines = new[]
                {
                    "If this keeps up, the river crossing will be a swamp.",
                    "Then we'll swim.",
                    "With the baggage? No. We'll wait.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Snow, Trait = "mercy",
                Lines = new[]
                {
                    "The boy at the back has no gloves.",
                    "He'll learn to stuff straw in his boots like the rest of us.",
                    "Give him mine. I don't need them.",
                    "You'll need them. Give him your scarf, then.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Victory, Trait = "valor",
                Lines = new[]
                {
                    "Did you see me take the standard?",
                    "I saw you take a spear in the leg.",
                    "A scratch. It adds to the story.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.LowFood, Trait = "generosity",
                Lines = new[]
                {
                    "I've set my share aside for the wounded.",
                    "Then you'll have none for the march.",
                    "I've fasted before. It builds character.",
                    "It builds a corpse.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Dusk, Trait = "valor",
                Lines = new[]
                {
                    "Night march. The enemy won't expect it.",
                    "Neither will our horses.",
                    "They'll follow where the captain leads.",
                    "Into a ditch, most likely.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.BurntVillage, Trait = "mercy",
                Lines = new[]
                {
                    "Someone should bury what's left.",
                    "We haven't the time.",
                    "We have the hands. Time is a choice.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Battlefield, Trait = "honor",
                Lines = new[]
                {
                    "These men deserve a prayer.",
                    "These men deserve a boot cleaner than they had. Don't waste your breath.",
                    "Say it anyway. I'll listen.",
                },
            },
            new BanterExchange
            {
                When = BanterTrigger.Silence, Trait = "honor",
                Lines = new[]
                {
                    "Do you think the captain knows where we're going?",
                    "The captain always knows. It's the rest of us who wander.",
                    "That isn't comforting.",
                    "It isn't meant to be.",
                },
            },
        };
    }
}
