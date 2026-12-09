using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// incidents_dialogue (D153; relay 12-02: "As you ride off..." must never be spoken): every native land incident's spoken
    /// opening, in the speaker's own voice, short, fitting their role (VOICE_VARIETY.md "Lines fit the speaker"). Native's
    /// description is second-person narration; the person who brings the incident says this instead, and native's choices
    /// follow as the player's lines. Lines carry no game variables, so each can be recorded once (the voice list for
    /// ambient-talk: tools/design/INCIDENT_OPENINGS_VOICES.tsv). Rows: shared notes roadmap/R147_INCIDENTS_TABLE.md (101).
    /// IncidentOpeningsTests: every row, no narration, no variables, under the cap, a known voice.
    /// </summary>
    public static class IncidentOpenings
    {
        public const int LineCap = 200;

        /// <summary>Who brings it: one of the player's own men, or a local (of the place, or met on the road).</summary>
        public enum Who { OwnMan, Local }

        /// <summary>The voices to record (ambient-talk casts them): role and sex.</summary>
        public static readonly string[] Voices =
        {
            "soldier", "sergeant", "veteran", "surgeon", "steward",
            "villager_man", "villager_woman", "elder", "townsman", "townswoman", "merchant", "headman",
            "hermit", "sister", "minstrel", "servant", "young_man", "child",
        };

        public struct Opening
        {
            public string Id;      // native's id without "incident_"
            public Who Speaker;
            public string Voice;
            public string Line;
            public Opening(string id, Who who, string voice, string line) { Id = id; Speaker = who; Voice = voice; Line = line; }
        }

        private static Opening O(string id, Who who, string voice, string line) => new Opening(id, who, voice, line);
        private const Who Own = Who.OwnMan, Loc = Who.Local;

        public static readonly Opening[] All =
        {
            // ---- villages and towns, leaving or arriving
            O("rooster_theft", Loc, "villager_man", "Hey! Hold there! That man of yours has my best hen under his arm. I'll have it back, or the price of it!"),
            O("suitable_boy", Loc, "villager_woman", "That one. Yes, you, in your company. He's the father, and he knows it. Now what's to be done about it?"),
            O("desperate_times", Loc, "villager_man", "Please, a moment. We walked in from the farms with nothing. The children haven't eaten in days."),
            O("no_country_for_the_afflicted", Loc, "townsman", "You've seen them under the walls, the lepers by that lean-to. The whole town's uneasy. Will you speak for us?"),
            O("veteran_mentor", Loc, "elder", "You there, captain. I've fought in more lines than your whole company. Want to learn a trick that'll save their necks?"),
            O("glanders_outbreak", Own, "soldier", "Captain, look at his head, swollen like that, and the blood at his nose. If it's the glanders, it'll take them all."),
            O("colicky_horses", Own, "soldier", "He just went down in the road, captain. Rolling and groaning. I can walk him out of it, if you'll let me."),
            O("solider_is_wanted_criminal", Loc, "headman", "That man rides with you. He killed one of ours and ran. The village wants him given up to us."),
            O("soldier_in_debt", Loc, "merchant", "Your man borrowed from me and never paid. I have it here, written and sealed. Someone owes me that silver."),
            O("hunters_paradise", Loc, "villager_man", "See the deer there, at the edge of the fields? Our hunters won't go out with bandits about. They're yours, if you'll hunt them."),
            O("local_hero", Loc, "headman", "My nephew is wed today, and the whole village is gathered. Your blessing would honour them, if you'd give it."),
            O("false_money", Loc, "merchant", "Your men paid me in this! Look at it, rust under the silver. I want honest coin."),
            O("singing_for_supper", Loc, "minstrel", "I've heard of your deeds on the road, captain. Shall I make a song of them? For a little silver it'll be sung in every hall."),
            O("deadly_reputation", Loc, "merchant", "Here comes the one who's slain their tens of thousands! Tell me, is it all true, what they say of you?"),
            O("intriguing_rumors", Loc, "servant", "A quiet word, if you please. I serve in a certain lord's house, and I know things he'd pay to keep hidden."),
            O("charitable_acts_recognition", Loc, "townsman", "Alms, my lord, alms! There's more of us at the gate than ever. Spare something for the poor?"),
            O("the_pavillon", Loc, "townswoman", "Music, wine and spiced meat in the painted tents, just past the walls. Your men look like they've earned a night of it."),
            O("abundance_of_troublemakers", Loc, "headman", "I've four lads who'd sooner brawl than plough. Take them into your company and you'd do us all a kindness."),
            O("family_claims_bandit", Loc, "villager_woman", "My son! You have my son among your prisoners. He's young and foolish. Let him go, I beg you."),
            O("back_taxes", Loc, "townsman", "Market fees, captain, all owed and written out. Gate toll, stall money, and what's behind. Pay here, if you please."),
            O("third_party_arbitration", Loc, "merchant", "You have a fair name. We have a contract for wine, and we can't agree what it says. Will you judge between us?"),
            O("tipping_the_scales", Loc, "merchant", "Grain, fresh-milled, best in the market! Weighed true, I swear it."),
            O("injury_accident", Loc, "townswoman", "Your horse threw him down and trampled him! My husband can't stand, and his goods are ruined. Who pays for this?"),
            O("respect_for_the_slain", Own, "veteran", "Look at that stall. Helmets off the battlefield, captain, our dead lads' helmets, sold like pots. I won't stand for it."),
            O("feeling_the_bite", Loc, "villager_man", "Mind the ponds past the village, the biters are thick there this time of year. I've an ointment that keeps them off."),
            O("nearly_a_gift_horse", Loc, "young_man", "Look at this horse! Finest you'll see. Found him wandering, I did. Five hundred and he's yours."),
            O("trade_proposal", Loc, "merchant", "Good day! I'll pay well for some of what you carry, more than it's worth, I'll be honest. Shall we deal?"),
            O("sorrows_of_war", Loc, "villager_woman", "Stop! Stop your horse! My husband went to war and never came home. Is there no one who'll answer for it?"),
            O("riddles_on_the_road", Loc, "elder", "Hold, soldier. Before you pass, tell an old man this. What is a sword for, truly?"),
            O("boar_in_a_thicket", Loc, "villager_man", "There's a boar in that thicket killed two of my dogs. I'll lead you to him, if you've the stomach for it."),
            O("broken_wagon", Loc, "merchant", "My wagon's stuck fast and the horse is lame. My goods will spoil before I get to market. Can you help me?"),
            O("apples_from_heaven", Own, "soldier", "Captain, there's wild apple trees by the stream, loaded with fruit. Shall we help ourselves?"),
            O("tempting_berries", Own, "soldier", "These bushes are heavy with berries, captain. Never seen the kind, but they smell sweet."),
            O("the_deer_departed", Loc, "elder", "Your man has shot the deer that's sacred to us. Please, do not eat it. Let us give it to the earth."),
            O("sleeping_sentry", Own, "soldier", "This one slept on watch, captain. We could all have had our throats cut. The lads want him run through the gauntlet."),
            O("cries_in_the_mist", Own, "sergeant", "Did you hear that, captain? A shriek, out in the woods, in this fog. The men are muttering about spirits."),
            O("swaggering_shield_brothers", Loc, "soldier", "Need two good swords? We've fought from the frozen north to here. Hire us for a token, and see what we're worth."),
            O("ill_conceived_plans", Own, "soldier", "Captain, the lads have a plan. Hide in a wagon, see, and when the bandits come for it, out we jump."),
            O("dodgy_spice", Own, "soldier", "Captain, I know a trick with spices. Buy the cheap stuff, dress it up, sell it dear. Want to see?"),
            O("haunted_dreams", Loc, "townsman", "You slept poorly, didn't you? Cried out in the night. Something about blood. What troubles you?"),
            O("gnostic_boys", Own, "sergeant", "Captain, two of our riders are preaching to the men that the world is only an illusion. They're spreading it fast."),
            O("speculative_investment", Loc, "merchant", "A village up the road was looted, grain will be dear. Put your coin with mine now, and we'll both do well."),
            O("ice_march", Own, "sergeant", "This wind cuts to the bone, captain. The stragglers are falling back. We'll lose men if we keep this pace."),
            O("sandstorm_warning", Own, "sergeant", "There's a wall of dust coming over the road, captain. We shelter, or we march through it?"),
            O("heat_and_dust", Own, "soldier", "Captain, that herder has camels for sale. In this heat, the men say they'd be worth every coin."),
            O("hammer_of_the_sun", Own, "soldier", "Captain, the men are drinking wine instead of water in this heat. In my country that kills people."),
            O("kannic_splendors", Own, "soldier", "Captain, look! A pedlar sold me this map. There's treasure buried in these hills, I'm sure of it."),
            O("vedmaks_treasure", Own, "soldier", "Captain, the villagers say the old vedmak hoards silver, and they'd see him robbed. They'd share it with us."),
            O("purebred_horse", Own, "soldier", "Captain, look what I bought! Spirited, the man said. Finest blood. What do you think of him?"),
            O("arrow_proofing", Own, "soldier", "Captain, look at this. Arrow-proof oil! The pedlar swore by it. Rub it on and no shaft will touch you."),
            O("horsefly_plague", Own, "sergeant", "The horses are sick, captain, flies all over them, bellies swollen. If it spreads we'll be on foot."),
            O("camp_fever", Own, "surgeon", "Two men down with fever, captain, and one has the pox on him. We can't leave them, and we can't stay."),
            O("lice_and_fleas", Own, "sergeant", "The whole company's crawling with lice, captain. They scratch more than they march."),
            O("spoiled_food_supplies", Own, "soldier", "Captain, look at this bread. Maggots. The quartermaster's been sitting on rotten stores."),
            O("veterans_demand_privileges", Own, "soldier", "Captain, the old hands take the best of the pot and leave us scraps. It's not fair, and the new lads say so."),
            O("an_affair_of_honor", Own, "sergeant", "Captain, two of the riders want to settle a quarrel with steel. They've asked you to judge it."),
            O("troops_fight_over_insult", Own, "sergeant", "Captain, a footman and a rider are at each other's throats over an insult. Say the word before blood's drawn."),
            O("wedding_celebration", Own, "veteran", "Captain, our comrade's to be wed, sudden like. Could you spare us a little wine for the feast?"),
            O("mad_dog", Own, "soldier", "Captain, the men tell such tales of you in battle. They call you the mad dog. Shall I tell them to hush?"),
            O("donative_demand", Own, "soldier", "Captain, the men have a request. Under the old emperors, a victory meant a gift to the soldiers. Your chest is full."),
            O("job_offer", Own, "soldier", "Captain, the arena master has offered me work, good money. I wanted to ask you first."),
            O("love_marriage", Own, "veteran", "Captain, a word. My daughter means to run off with a worthless layabout. I need your help to stop her."),
            O("coin_clipping", Own, "sergeant", "Captain, I caught the men scraping silver off their pay. Clipping coins, on a rock by the fire."),
            O("failed_inspection", Own, "sergeant", "Morning muster, captain, and it's a disgrace. Frayed straps, rotten bridles, half the kit wants mending."),
            O("ennoble_a_fighter", Own, "soldier", "Captain, I fought well today, you saw it. I'd ride with the knights, if you'd have me."),
            O("just_rewards", Own, "veteran", "That was hard won, captain. The men look to you now, and they're waiting to hear what it's worth."),
            O("the_quiet_life", Own, "veteran", "Captain, we've been talking, the three of us. This is good land. We'd settle here, if you'd let us go."),
            O("honor_the_slain_foe", Own, "soldier", "Captain, some of those we fought were our own people, kin of ours. Let us give them a proper burial."),
            O("no_time_to_mourn", Own, "sergeant", "The ground's frozen, captain, and the wood's too wet to burn. We can't give the dead a proper burial here."),
            O("no_mood_for_mercy", Own, "soldier", "They killed one of our best, captain. And now their wounded lie here at our feet. The lads want blood."),
            O("misplaced_vengeance", Own, "sergeant", "The men are turning on the prisoners, captain. They blame them for the burned village. It'll be murder."),
            O("vintage_of_victory", Own, "soldier", "Captain, there's a vat of fine wine in the loot. The men are looking at it, and then at you."),
            O("souvenirs", Own, "sergeant", "Captain, some of the men are wearing trophies off the dead. Ears, teeth. It's not right."),
            O("right_of_pillage", Own, "sergeant", "Captain, the men are blocking the road out. They say the town is theirs to sack, by right of war."),
            O("saint_of_the_woods", Loc, "hermit", "Peace upon you. The saint of these woods watched over your fight today. The saint should have a share of what you took."),
            O("servants_of_mercy", Loc, "sister", "We are sisters of mercy. Let us tend your wounded. We ask nothing for it."),
            // ---- your fiefs, estates and workshops
            O("turn_pike", Own, "steward", "My lord, the footpath across your estate is well used. Make it a toll road, and it would pay for itself."),
            O("endebted_farmers", Loc, "villager_man", "My lord, the free farmers are deep in debt this year. We beg a little time on the taxes."),
            O("fertility_festival", Loc, "villager_woman", "My lord, we'd keep the old festival for our saint this spring, with your leave. The priest won't like it."),
            O("migrant_influx", Loc, "villager_man", "My lord, we lost our fields to the war. We're camped outside your village. Let us stay and work the land."),
            O("nomads_wish_to_settle", Loc, "elder", "Our herds are dead, my lord. We would settle by your village and farm, if you will have us."),
            O("conflict_over_commons_both_yours", Loc, "headman", "My lord, my village has grazed that heath since my grandfather's day. They say it's theirs. You must judge it."),
            O("conflict_over_commons", Loc, "headman", "My lord, a neighbour lord's hunters drove our reed-cutters off the marsh. Will you stand for our rights?"),
            O("educational_advancements", Loc, "villager_man", "My lord, a wandering scholar has been teaching our children to read. Some say it's good, some say it's trouble."),
            O("gold_rush", Loc, "villager_man", "My lord, a quiet word. There's gold in the stream. Flakes of it, in the net. No one else knows yet."),
            O("wages_of_war_and_diseases", Own, "steward", "My lord, half the fields lie fallow. The war and the sickness took the men who worked them."),
            O("successful_harvest", Loc, "villager_man", "My lord, the best harvest in living memory! The barns are full. How shall we mark it?"),
            O("preemptive_work", Loc, "villager_man", "My lord, we've drained the marsh by the river and made a field of it. We'd ask to keep it."),
            O("through_proper_channels", Loc, "villager_man", "My lord, I'd dig a water channel into the hillside, for the fields. With your leave."),
            O("tiller_and_wanderer", Loc, "villager_man", "My lord, nomads have driven their herds into our crops! Half the barley's trampled."),
            O("secession_of_the_plebs", Loc, "townsman", "The hands have downed their tools, my lord. They won't work another day without better pay."),
            O("occupational_safety", Loc, "townsman", "My lord, I lost my hand at your workshop. I can't work now. What becomes of my family?"),
            O("hand_in_the_strongbox", Loc, "townsman", "My lord, I've caught the foreman with his hand in the strongbox. What would you have me do?"),
            O("jobs_for_the_lads", Loc, "merchant", "Your workshop hires outsiders while local lads go hungry. Turn them off, and the guild will remember it."),
            O("letter_of_reference", Loc, "merchant", "A favour, if I may. My cousin needs a letter of reference, and your name carries weight."),
            O("market_manipulation", Loc, "merchant", "A quiet word. Swear one of my caravans was lost to bandits, and prices rise. There's a share in it for you."),
            // ---- a siege
            O("besiegers_blues", Own, "sergeant", "The siege drags on, captain. Dice and gossip all day. The men are going sour."),
            O("water_supplies", Own, "soldier", "Captain, I watched their men slip out at night. There's a hidden spring outside the walls."),
            O("mining", Own, "soldier", "Captain, the ground here is right for a mine under the wall. Give the order and we'll dig."),
            O("at_the_breach", Own, "sergeant", "Captain, there's a crack in the wall our engines can't reach. Someone has to go up and work at it."),
            O("bloody_flux", Own, "surgeon", "Captain, it's the bloody flux. Three men down this morning. If it runs through the camp, we'll lose more than to the walls."),
        };

        private static Dictionary<string, Opening> _byId;

        /// <summary>The opening for native's incident id (with or without "incident_"), or false.</summary>
        public static bool TryGet(string incidentId, out Opening o)
        {
            o = default(Opening);
            if (string.IsNullOrEmpty(incidentId)) return false;
            if (_byId == null)
            {
                var d = new Dictionary<string, Opening>(StringComparer.Ordinal);
                foreach (Opening x in All) d[x.Id] = x;
                _byId = d;
            }
            string id = incidentId.StartsWith("incident_", StringComparison.Ordinal) ? incidentId.Substring(9) : incidentId;
            return _byId.TryGetValue(id, out o);
        }

        /// <summary>A line as said to a woman player: "my lord" becomes "my lady". Recorded as its own row (the voice list's
        /// "&lt;id&gt;_lady"), since a clip is keyed by the exact text shown (VoiceLines.Key).</summary>
        public static string Lady(string line) => (line ?? "").Replace("My lord", "My lady").Replace("my lord", "my lady");

        /// <summary>Does this row have a woman player's own line?</summary>
        public static bool HasLady(Opening o) => o.Line != null && Lady(o.Line) != o.Line;

        /// <summary>The words shown (and voiced) for this player.</summary>
        public static string LineFor(Opening o, bool playerFemale) => playerFemale ? Lady(o.Line) : o.Line;

        /// <summary>Is the voice one a man speaks (a woman's voice, a child's: the bridge brings a woman or a child)?</summary>
        public static bool Female(string voice) => voice == "villager_woman" || voice == "townswoman" || voice == "sister";
    }
}
