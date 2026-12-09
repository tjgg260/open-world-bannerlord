"""The names ambient talk can say (R-94, tools/design/AMBIENT_TALK.md section 4b): every settlement and kingdom of the War Sails
world, plus the time words, into CalradiaWorldEngine/ModuleData/AmbientTalk/names.tsv.

    python -I tools/voice/ambient_names.py [--game <Bannerlord folder>]

Read from the game's own data (NavalDLC's settlements.xml, the world we build on; SandBox's spkingdoms.xml and NavalDLC's
kingdoms.xml). No people: the user's decision 6 keeps people's names out of speech. Bannerlord names no regions or rivers, so
there are none here (AMBIENT_TALK.md decision 11).
Columns: id, kind (town, castle, village, kingdom, when), culture, x, y, text (shown), spoken (voiced, said as a clause's end).
"""
import argparse
import os
import re
import sys
import xml.etree.ElementTree as ET

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
STRIP = re.compile(r"\{=[^}]*\}")
# How a kingdom is said at a clause's end ("We're at war with ..."): a land's name, or its people for those named so.
KINGDOM_SPOKEN = {"empire": "the Northern Empire", "empire_w": "the Western Empire", "empire_s": "the Southern Empire",
                  "sturgia": "Sturgia", "aserai": "the Aserai", "vlandia": "Vlandia", "battania": "Battania",
                  "khuzait": "the Khuzaits", "nord": "the Nords"}
# Time words, by hours ago (AmbientTalkRules.WhenWord picks one): said at a clause's end ("It happened ...").
WHEN = [("when_today", "today"), ("when_yesterday", "yesterday"), ("when_2d", "two days ago"), ("when_3d", "three days ago"),
        ("when_4d", "four days ago"), ("when_5d", "five days ago"), ("when_week", "a week ago"), ("when_lastweek", "last week"),
        ("when_fortnight", "a fortnight ago"), ("when_month", "a month ago"), ("when_long", "a while back")]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--game", default=GAME)
    ap.add_argument("--out", default=os.path.join(os.path.dirname(__file__), "..", "..", "CalradiaWorldEngine", "ModuleData", "AmbientTalk", "names.tsv"))
    a = ap.parse_args()
    rows = []
    root = ET.parse(os.path.join(a.game, "Modules", "NavalDLC", "ModuleData", "settlements.xml")).getroot()
    for s in root.iter("Settlement"):
        comp = s.find("Components")
        first = comp[0].tag if comp is not None and len(comp) else ""
        sid = s.get("id")
        if first == "Town":
            kind = "castle" if sid.startswith("castle") else "town"
        elif first == "Village":
            kind = "village"
        else:
            continue
        name = STRIP.sub("", s.get("name", "")).strip()
        culture = (s.get("culture") or "").replace("Culture.", "")
        rows.append((sid, kind, culture, float(s.get("posX")), float(s.get("posY")), name, name + "."))
    for f in (os.path.join("SandBox", "ModuleData", "spkingdoms.xml"), os.path.join("NavalDLC", "ModuleData", "kingdoms.xml")):
        for k in ET.parse(os.path.join(a.game, "Modules", f)).getroot():
            kid = k.get("id")
            name = STRIP.sub("", k.get("name", "")).strip()
            spoken = KINGDOM_SPOKEN.get(kid, name)
            rows.append((kid, "kingdom", (k.get("culture") or "").replace("Culture.", ""), 0.0, 0.0, name, spoken[0].upper() + spoken[1:] + "."))
    for wid, words in WHEN:
        rows.append((wid, "when", "", 0.0, 0.0, words, words[0].upper() + words[1:] + "."))
    # Lords (the user's decision 12, 11-14: "lord names should be used where realistic"): every living lord of the War Sails world,
    # with the culture of their clan and the place of their clan's first fief (0,0 for a clan with none): ambient_pack.py records a
    # culture's own lords and those whose fief lies near its lands; the game says a name only when the town would know it
    # (AmbientTalkFrames.KnownLords), and falls back to "a lord of {kingdom}" for anyone else or a name never recorded.
    clans = {}
    for f in (os.path.join("SandBox", "ModuleData", "spclans.xml"), os.path.join("NavalDLC", "ModuleData", "clans.xml")):
        for c in ET.parse(os.path.join(a.game, "Modules", f)).getroot():
            if c.get("id"):
                clans[c.get("id")] = (c.get("culture") or "").replace("Culture.", "")
    home = {}
    for s in root.iter("Settlement"):
        owner = (s.get("owner") or "").replace("Faction.", "")
        if owner and owner not in home and s.find("Components") is not None and len(s.find("Components")) and s.find("Components")[0].tag == "Town":
            home[owner] = (float(s.get("posX")), float(s.get("posY")))
    names = {}
    for f in (os.path.join("SandBox", "ModuleData", "lords.xml"), os.path.join("NavalDLC", "ModuleData", "naval_lords.xml")):
        for c in ET.parse(os.path.join(a.game, "Modules", f)).getroot().iter("NPCCharacter"):
            if c.get("is_hero") == "true":
                names[c.get("id")] = STRIP.sub("", c.get("name", "")).strip()
    for f in (os.path.join("SandBox", "ModuleData", "heroes.xml"), os.path.join("NavalDLC", "ModuleData", "heroes.xml")):
        for h in ET.parse(os.path.join(a.game, "Modules", f)).getroot().iter("Hero"):
            hid = h.get("id")
            clan = (h.get("faction") or "").replace("Faction.", "")
            if hid == "main_hero" or h.get("alive") == "false" or hid not in names or not names[hid] or clan not in clans:
                continue
            x, y = home.get(clan, (0.0, 0.0))
            rows.append((hid, "lord", clans[clan], x, y, names[hid], names[hid] + "."))
    seen = set()
    for r in rows:
        if r[0] in seen:
            raise SystemExit("duplicate id " + r[0])
        seen.add(r[0])
        if "\t" in r[5] or "{" in r[5]:
            raise SystemExit("bad name %r" % (r,))
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("# Names ambient talk may say (R-94): made by tools/voice/ambient_names.py from the game's data; do not edit by hand.\n")
        f.write("id\tkind\tculture\tx\ty\ttext\tspoken\n")
        for r in rows:
            f.write("%s\t%s\t%s\t%.1f\t%.1f\t%s\t%s\n" % r)
    kinds = {}
    for r in rows:
        kinds[r[1]] = kinds.get(r[1], 0) + 1
    print("wrote %s: %d names %s" % (os.path.normpath(a.out), len(rows), kinds))
    return 0


if __name__ == "__main__":
    sys.exit(main())
