"""Marks the talk that fits any place with the tag `anywhere` (R-94, VALLEY_SOUND_TALK.md).

    python -I tools/voice/tag_anywhere.py vlandia [more cultures] [--dry]

Outside a town (on a road, in a village, by a field) a line may only be said if its condition names a place tag: the street's market talk must
not be said in a field. But most small talk, news and passing greetings fit anywhere, and without a tag they could never be heard in the
valley. This adds `anywhere` to a body set or a bark only when the rule is sure: the family is small_, news_, bark_ or frame_; its condition
names no place (street, market, castle, port, tavern, road, village, field, vines, pasture, mill, inn); and none of its lines holds a word of
the street, the shop, the tavern, the gate, the harbour or the church. Idempotent. Everything else stays where it is. Writes LF; the clip keys
are of the words, so nothing already voiced changes.
"""
import os
import re
import sys

PLACE = {"street", "market", "castle", "port", "tavern", "road", "village", "field", "vines", "pasture", "mill", "inn", "anywhere"}
FAMILIES = ("small_", "news_", "bark_", "frame_")
# Words of a place: if a line says one, it belongs to that place.
STREET = re.compile(r"\b(market|markets|stall|stalls|square|shop|shops|baker|bakers|bakery|guard|guards|gate|gates|wall|walls|tavern|taverns|inn|inns|"
                    r"alehouse|ale|cup|cups|pint|barrel|barrels|street|streets|lane|lanes|alley|alleys|cobbles|cobblestones|fishmonger|fishmongers|fish|"
                    r"harbou?rs?|quay|quays|dock|docks|ship|ships|boat|boats|church|churches|bell|bells|priest|priests|sermon|crier|notice|board|toll|tolls|"
                    r"customs|curfew|watch|watchmen|prison|gallows|arena|tourney|procession|feast|stalls|counter|ledger|customer|customers|apprentice|"
                    r"workshop|forge|smithy|smith|mason|cart|carts|porter|tanner|weaver|weavers|cloth|butcher|butchers|merchant|merchants|town|city|gutter|gutters|roof|roofs|eaves|doorstep|doorsteps|chimney|chimneys|stairs|cellar|cellars|hall|halls|courtyard|bridge|bridges)\b", re.I)


def tokens(when):
    return [a.lstrip("!") for t in when.split() for a in t.split("|")]


def process(path, dry):
    raw = open(path, encoding="utf-8", newline="").read()
    lines = raw.split("\n")
    rows = []
    for i, l in enumerate(lines):
        c = l.split("\t")
        if l.startswith("#") or len(c) != 7 or c[0] == "set":
            rows.append(None)
        else:
            rows.append(c)
    # a body set stands or falls as a whole; a bark or a hawk's call alone
    sets = {}
    for i, c in enumerate(rows):
        if c is None or not c[0].startswith(FAMILIES): continue
        key = c[0] if c[1] == "convo" else "%s#%d" % (c[0], i)
        sets.setdefault(key, []).append(i)
    changed = {}
    for key, idx in sets.items():
        cs = [rows[i] for i in idx]
        if any(set(tokens(c[5])) & PLACE for c in cs): continue
        if any(STREET.search(c[6]) for c in cs): continue
        if cs[0][1] == "convo" and len({c[5] for c in cs}) != 1: continue
        for i in idx:
            c = rows[i]
            c[5] = ("anywhere" if c[5] in ("", "-") else c[5] + " anywhere")
            changed[c[0]] = changed.get(c[0], 0) + 1
    if changed and not dry:
        out = ["\t".join(c) if c is not None else l for c, l in zip(rows, lines)]
        open(path, "w", encoding="utf-8", newline="").write("\n".join(out))
    return changed


def main():
    dry = "--dry" in sys.argv
    here = os.path.dirname(os.path.abspath(__file__))
    root = os.path.normpath(os.path.join(here, "..", "..", "CalradiaWorldEngine", "ModuleData", "AmbientTalk"))
    for culture in [a for a in sys.argv[1:] if not a.startswith("--")]:
        ch = process(os.path.join(root, culture + ".tsv"), dry)
        fam = {}
        for set_id, n in ch.items():
            f = set_id.split("_")[0] + "_"
            fam[f] = fam.get(f, 0) + n
        print("%s: %d lines tagged anywhere %s%s" % (culture, sum(ch.values()), fam, " (dry run)" if dry else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
