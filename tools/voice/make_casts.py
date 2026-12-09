"""Seven-voice casts for the other cultures' towns (R-94; VOICE_LIPSYNC.md section 11c step 2: "each is 7 voices described
anew (no reuse of Vlandia's)"), written to tools/voice/casts/<culture>_cast.json in sargot_cast.json's form: the same seven roles
and names (guard1, keeper1, merchant1, towns1, townsold1, towns2, townsold2) so VoiceLines' voice choice needs no change, the
accent the game's model gives the culture (VoiceOverModel.GetAccentClass), and each voice designed from a written description
(no real person, no native clip). Applied overnight under the user's 11-14 instruction (recommended option); the voice lane's
gate 0, the user's ear, still judges them. Run: python -I tools/voice/make_casts.py
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
BASE = json.load(open(os.path.join(HERE, "sargot_cast.json"), encoding="utf-8"))

# accent, an accent phrase for the descriptions, and seven (describe, seed) pairs in the cast's order of roles.
CULTURES = {
    "empire": ("imperial_low", "a Mediterranean-tinged English accent, streetwise city speech", [
        ("A man in his thirties, a city watchman at a magistrate's door, weary and clipped, low dry voice", "Papers, or move along. The magistrate sees no one before the third bell."),
        ("A broad middle-aged man, a tavern keeper in an old city, genial and talkative, warm rounded voice", "Sit, sit. The wine is watered no more than anywhere else in this city."),
        ("A man in his forties, a market trader, fast and persuasive, bright nasal voice, always selling", "Oil from the south, cloth from the east, and a fair price for a friend."),
        ("A young man in his twenties, a city labourer, cheerful and quick, light voice", "The procession blocked the whole street again. Took me an hour to cross it."),
        ("An old man in his sixties, a retired soldier, gravelly and slow, proud and bitter", "I marched with the legions when they still meant something."),
        ("A woman in her thirties, a city wife with a market basket, sharp and practical, clear voice", "Two coppers more for bread, and they call it the price of glory."),
        ("An old woman in her sixties, a city widow, wry and knowing, thin dry voice", "Emperors come and go. The tax collector never misses a year."),
    ]),
    "sturgia": ("sturgian", "a low northern English accent with a Slavic tinge", [
        ("A man in his thirties, a boyar's gate guard, blunt and heavy, deep slow voice", "State your business. The boyar is at table and will not be troubled."),
        ("A big middle-aged man, a tavern keeper in a timber town, hearty and loud, rough warm voice", "Come in from the cold. There's mead, and there's kvass, and there's the fire."),
        ("A man in his forties, a fur trader, shrewd and dry, steady low voice", "Fox, marten, beaver. Good pelts, and the river is open again."),
        ("A young man in his twenties, a river boatman, easy and wry, clear voice", "The ice went out last night. You could hear it cracking from the quay."),
        ("An old man in his sixties, a woodsman, slow and grave, deep cracked voice", "Hard winters make hard men. Soft ones go under the snow."),
        ("A woman in her thirties, a townswoman carrying rye bread, brisk and no-nonsense, firm voice", "Rye again. Always rye. My mother said it was good for the bones."),
        ("An old woman in her sixties, a widow by the stove, dry and sharp-tongued, creaky voice", "I've buried two husbands and three princes. I'll see this one out too."),
    ]),
    "battania": ("battanian", "a lilting Celtic-tinged English accent", [
        ("A man in his thirties, a clan warrior at a chief's hall, proud and terse, low ringing voice", "No blades past this door. The chief's hospitality has its rules."),
        ("A stout middle-aged man, a hall keeper and brewer, merry and loud, warm voice", "Ale from our own barley, and a song if you've the throat for it."),
        ("A man in his forties, a drover and trader, canny and cheerful, quick lilting voice", "Fine cattle, fine wool. I'll not cheat you, not much anyway."),
        ("A young man in his twenties, a herdsman, easy and teasing, light lilting voice", "The rain came over the hill at dawn and hasn't stopped since."),
        ("An old man in his sixties, a former fian, slow and storied, deep weathered voice", "My father's father held the lowlands. We'll have them back one day."),
        ("A woman in her thirties, a farm wife at market, quick and warm, clear lilting voice", "The oats are thin this year, but the children are fat, thank the gods."),
        ("An old woman in her sixties, a wise woman of the clan, wry and soft, thin musical voice", "Every feud is a fire. Somebody always has to sit in the ashes."),
    ]),
    "khuzait": ("khuzait", "a clipped Central Asian-tinged English accent", [
        ("A man in his thirties, a noyan's guard, hard and curt, flat low voice", "Stand aside. The noyan's men ride through here, not walk."),
        ("A middle-aged man, a keeper of a caravan inn, friendly and practical, warm steady voice", "Kumis for the riders, wine for the townsmen. Sit where you like."),
        ("A man in his forties, a caravan trader, sharp and quick, bright clipped voice", "Silk from the east, horses from the steppe, and salt from the south."),
        ("A young man in his twenties, a horse herder in town, cocky and easy, light clipped voice", "My horses are faster than any in this market, ask anyone."),
        ("An old man in his sixties, a settled townsman under the khan, careful and tired, slow dry voice", "The riders came in my father's time. We learned to bow and to count."),
        ("A woman in her thirties, a herder's wife at market, blunt and capable, firm voice", "The flock is thin after the cold. I'll sell two and keep the rest."),
        ("An old woman in her sixties, a grandmother of the tents, wry and patient, husky voice", "The sky is wide and the khan is far. Only the wind gets here quickly."),
    ]),
    "aserai": ("aserai", "a warm Arabic-tinged English accent", [
        ("A man in his thirties, a guard at an emir's gate, stern and courteous, deep measured voice", "Peace upon you, but the emir receives no one in the heat of the day."),
        ("A plump middle-aged man, a keeper of a caravanserai, hospitable and talkative, warm rich voice", "Sit in the shade, friend. Water first, then we talk of prices."),
        ("A man in his forties, a souq merchant, honeyed and shrewd, bright persuasive voice", "Indigo, spice, and brass, finest in the souq, and for you a special price."),
        ("A young man in his twenties, a camel driver, joking and easy, light warm voice", "The caravan came in at dawn, and the camels are in a worse mood than me."),
        ("An old man in his sixties, a well keeper, slow and proverbial, deep worn voice", "A man who owns the well owns the village. Remember that."),
        ("A woman in her thirties, a townswoman with a water jar, sensible and quick, clear warm voice", "The dates are heavy this year. Heaven is kind, for once."),
        ("An old woman in her sixties, a grandmother in the courtyard, wry and sharp, thin warm voice", "I have seen three sultans and one honest tax collector. He did not last."),
    ]),
    "nord": ("nord", "a weathered Norse-tinged English accent", [
        ("A man in his thirties, a jarl's housecarl at the hall door, blunt and grim, deep rough voice", "The jarl drinks with his own tonight. Come back when the horn sounds."),
        ("A big middle-aged man, a mead hall keeper, booming and cheerful, gravelly voice", "Mead for the living, and a cup poured out for the drowned."),
        ("A man in his forties, a trader off the ships, dry and calculating, steady low voice", "Walrus ivory, seal oil and amber. Good goods, sea-tested."),
        ("A young man in his twenties, a fisherman, cocky and salty, light rough voice", "The herring came in thick this morning. The gods are in a good mood."),
        ("An old man in his sixties, an old sea raider, slow and grim, deep cracked voice", "I rowed a longship before your father was born. The sea took the rest."),
        ("A woman in her thirties, a fisherman's wife mending nets, blunt and strong, firm voice", "Nets don't mend themselves, and the men are all in the hall again."),
        ("An old woman in her sixties, a widow who has buried sons at sea, dry and fatalistic, thin raw voice", "The sea gives and the sea takes. Mostly it takes."),
    ]),
}
# The imperial high register (native: noble clans and merchants of the Empire speak "imperial_high"): a merchant voice of its own,
# so an imperial merchant notable is not left silent.
HIGH = ("imperial_high", "a formal, measured, educated English accent", [
    ("A man in his fifties, a wealthy city merchant of an old family, polished and measured, smooth low voice", "Quality is remembered long after the price is forgotten, my friend."),
])


def cast_for(culture, accent, phrase, people):
    voices = []
    for (desc, seed), base in zip(people, BASE["voices"]):
        v = dict(base)
        v["describe"] = "%s, %s" % (desc, phrase)
        v["seed"] = seed
        voices.append(v)
    names = [v["name"] for v in voices]
    groups = {g: [n for n in members if n in names] for g, members in BASE["groups"].items()}
    return {"_about": "R-94 %s town cast (tools/voice/make_casts.py): seven voices designed from descriptions, the same roles and "
                      "names as sargot_cast.json; accent %s as the game's model gives it." % (culture, accent),
            "accent": accent, "voices": voices, "groups": groups}


def main():
    out = os.path.join(HERE, "casts")
    os.makedirs(out, exist_ok=True)
    for culture, (accent, phrase, people) in CULTURES.items():
        assert len(people) == 7, culture
        c = cast_for(culture, accent, phrase, people)
        json.dump(c, open(os.path.join(out, culture + "_cast.json"), "w", encoding="utf-8", newline="\n"), indent=1, ensure_ascii=False)
    hv = dict(next(v for v in BASE["voices"] if v["name"] == "merchant1"))
    hv["describe"] = "%s, %s" % (HIGH[2][0][0], HIGH[1])
    hv["seed"] = HIGH[2][0][1]
    high = {"_about": "R-94 imperial high register: an imperial merchant notable's voice (accent imperial_high).", "accent": HIGH[0],
            "voices": [hv], "groups": {g: [n for n in m if n == "merchant1"] for g, m in BASE["groups"].items()}}
    json.dump(high, open(os.path.join(out, "empire_high_cast.json"), "w", encoding="utf-8", newline="\n"), indent=1, ensure_ascii=False)
    print("casts:", sorted(os.listdir(out)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
