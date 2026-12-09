"""The captain's report voices (tools/design/CAPTAIN_REPORT_VOICE.md; R-146 battle_summary_in_world): one hardened soldier per culture,
a man and a woman (the captain is the player's first companion, who may be either), cast as the culture's other voices are (no real
person; each voice designed from its written description and its seed line, the only reference for its other lines). Writes
tools/voice/casts/captain_<culture>.json for voice_pack.py with tools/voice/captain_lines.tsv. Run: python -I make_captain_casts.py
"""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))

# culture -> (accent class, how the accent is described: the same words as that culture's own cast, so the captain sounds of his land)
ACCENTS = {
    "vlandia": ("vlandian", "plain English accent"),
    "empire": ("imperial_low", "a Mediterranean-tinged English accent"),
    "sturgia": ("sturgian", "a low northern English accent with a Slavic tinge"),
    "battania": ("battanian", "a lilting Celtic-tinged English accent"),
    "khuzait": ("khuzait", "a clipped Central Asian-tinged English accent"),
    "aserai": ("aserai", "a warm Arabic-tinged English accent"),
    "nord": ("nord", "a weathered Norse-tinged English accent"),
}

SEED_MALE = "It's done. We lost four, and two more won't walk tomorrow. The rest of the lads are stripping the dead."
SEED_FEMALE = "It's done. We lost four, and two more won't walk tomorrow. The rest are stripping the dead."
GROUPS = ["capt_open", "capt_count", "capt_ask", "capt_ack"]


def cast_for(culture):
    accent, tinge = ACCENTS[culture]
    return {
        "_about": "The captain's report after a fight (R-146 battle_summary_in_world; tools/design/CAPTAIN_REPORT_VOICE.md), %s. Written by "
                  "tools/voice/make_captain_casts.py; lines tools/voice/captain_lines.tsv. role captain: never given to anyone by the "
                  "game's voice model (VoiceLines.RoleOf); the report's own player (CaptainVoice) asks for it by name." % culture,
        "accent": accent,
        "voices": [
            {"name": "captain", "gender": "male", "persona": "curt", "role": "captain", "age": "middle", "classes": "captain",
             "describe": "A man in his forties, a hardened soldier and captain of a lord's men, just out of a fight, measured and tired, "
                         "low steady voice a little hoarse from shouting, %s, plain and unhurried" % tinge,
             "seed": SEED_MALE},
            {"name": "captainf", "gender": "female", "persona": "curt", "role": "captain", "age": "middle", "classes": "captain",
             "describe": "A woman in her thirties, a hardened soldier and captain of a lord's men, just out of a fight, measured and tired, "
                         "low steady voice a little hoarse from shouting, %s, plain and unhurried" % tinge,
             "seed": SEED_FEMALE},
        ],
        "groups": {g: ["captain", "captainf"] for g in GROUPS},
    }


def main():
    out = os.path.join(HERE, "casts")
    for culture in ACCENTS:
        p = os.path.join(out, "captain_%s.json" % culture)
        with open(p, "w", encoding="utf-8", newline="\n") as f:
            json.dump(cast_for(culture), f, indent=1, ensure_ascii=False)
            f.write("\n")
        print(p)


if __name__ == "__main__":
    main()
