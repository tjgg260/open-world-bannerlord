"""Checks ambient talk line tables (R-94, tools/design/AMBIENT_TALK.md section 4): CalradiaWorldEngine/ModuleData/AmbientTalk/*.tsv.

    python -I tools/voice/check_ambient.py [files...]        # default: every culture's table; exit 1 on any problem

The same rules as the game's parser (Gameplay/Alive/AmbientTalkRules.cs TalkTable.Parse) plus the writing bar the user set
(2026-11-14: "realistic and similar to KCD2"): whole sentences, no names or {variables}, 2-20 words a line, nothing modern,
no line twice in a culture, and each family's budget. The xUnit test AmbientTalkRulesTests checks the same tables in C#.
"""
import glob
import os
import re
import sys

HEADER = "set\tkind\tpart\tspeaker\troles\twhen\ttext"
TAGS = {"war", "peace", "siege", "battle", "raid", "famine", "unrest", "riot", "prosper", "poor", "festival",
        "rain", "snow", "clear", "hot", "cold", "morning", "day", "evening", "night", "market",
        "fame0", "fame1", "fame2", "fame3", "crime", "noble", "armed", "mounted", "stranger", "local", "female", "male",
        "street", "tavern", "road", "village", "castle", "port",
        "field", "vines", "pasture", "mill", "inn", "anywhere", "spring", "summer", "autumn", "winter",
        "tell",   # said only as the answer to "What news?" (news_ask, Knowledge/NewsTellRules): never true in passing
        "answer", "threatened"}   # R-148 react_ sets: the reaction answers the player's greeting key, the rough one (never true in passing)
VALLEY_TAGS = {"field", "vines", "pasture", "mill", "inn"}
# Frames (section 4b): a line with {slots}, filled live from a fact the town has heard; its condition names one fact_ tag.
SLOTS_OF = {"war": {"kingdom", "kingdom2", "when"}, "peace": {"kingdom", "kingdom2", "when"},
            "siege": {"place", "town", "castle", "kingdom", "when"}, "battle": {"place", "kingdom", "kingdom2", "when"},
            "raid": {"place", "village", "kingdom", "when"}, "taken": {"place", "town", "castle", "kingdom", "kingdom2", "when"},
            "death": {"kingdom", "when", "lord"}, "marriage": {"kingdom", "when", "lord"}, "deed": {"place", "when"}, "famine": {"place", "town"}}
TAGS |= {"fact_" + k for k in SLOTS_OF} | {"ours", "ourlord", "lady"}
SLOT = re.compile(r"\{([a-z0-9]+)\}")
NEWS = {"war", "siege", "battle", "raid", "famine", "unrest", "riot", "festival"}
STATE = {"peace", "prosper", "poor"}   # the town's state: a news_ set may be about these too (they are not weighted up)
ROLES = {"towns", "merchant", "guard", "keeper", "any"}
# Family by set-id prefix, and the least lines each culture's table holds (section 4's budget, about 255 lines).
FAMILIES = [("open", 10), ("close", 8), ("small_", 36), ("news_", 48), ("bark_", 40), ("guard_", 25), ("hawk", 20),
            ("tavern_", 30), ("road_", 20), ("work_", 20), ("frame_", 36), ("valley_", 0),
            ("react_", 0)]   # R-148: said as someone reacts to the player passing (PassReactions' tags); Vlandia first
# The valley family (VALLEY_SOUND_TALK.md): talk of the land's own work and places, for the cultures whose land is built (Vlandia's valley first).
VALLEY_MIN = {"vlandia": 60}
VALLEY_PER_TAG = 8
# Words that break the period (the realism bar): modern idiom, slang, anachronism.
MODERN = re.compile(r"\b(ok|okay|guys?|awesome|cool|stress(ed)?|weekend|deal with it|no problem|literally|basically|totally|"
                    r"kids?|hello|hi|bye|yeah|yep|nope|wow|mom|dad|mum|minutes?|seconds?|o'clock|clock|watch out|"
                    r"job|boss|cash|dollars?|police|cops?|gun|tea|coffee|potato(es)?|tomato(es)?|sugar)\b", re.I)
WORD = re.compile(r"[A-Za-z']+")


def culture_of(path):
    return os.path.splitext(os.path.basename(path))[0]


def check(path, slice_lines=None):
    problems = []
    rows = []
    with open(path, encoding="utf-8") as f:
        raw = f.read()
    if "\r" in raw:
        problems.append("CRLF line endings (the repo is LF)")
    header = False
    for n, line in enumerate(raw.replace("\r", "").split("\n"), 1):
        if not line.strip() or line.lstrip().startswith("#"):
            continue
        if not header:
            header = True
            if line.strip() != HEADER:
                problems.append("line %d: header is not %r" % (n, HEADER))
            continue
        c = line.split("\t")
        if len(c) != 7:
            problems.append("line %d: %d columns, not 7" % (n, len(c)))
            continue
        rows.append((n, [x.strip() for x in c]))
    texts = {}
    sets = {}
    fam_lines = {p: 0 for p, _ in FAMILIES}
    fam_sets = {p: set() for p, _ in FAMILIES}
    news_bodies = set()
    frame_facts = set()
    frame_sets_slotted = {}
    valley_lines = {}
    for n, (set_id, kind, part, sp, roles, when, text) in rows:
        where = "line %d (%s)" % (n, set_id)
        if kind not in ("convo", "bark", "hawk"):
            problems.append("%s: kind %r" % (where, kind))
        fam = next((p for p, _ in FAMILIES if set_id == p or set_id.startswith(p)), None)
        if fam is None:
            problems.append("%s: set id starts with none of %s" % (where, [p for p, _ in FAMILIES]))
        else:
            fam_lines[fam] += 1
            fam_sets[fam].add(set_id)
        if kind == "convo" and part == "body":
            if sp not in ("A", "B"):
                problems.append("%s: body speaker %r" % (where, sp))
            if roles.count("/") != 1:
                problems.append("%s: body roles must be 'A roles/B roles'" % where)
            s = sets.setdefault(set_id, {"when": when, "lines": []})
            if s["when"] != when:
                problems.append("%s: a set's lines share one condition" % where)
            s["lines"].append(sp)
        elif kind == "convo" and part in ("open", "close"):
            pass
        elif kind in ("bark", "hawk") and part == "line":
            if "/" in roles:
                problems.append("%s: a bark's roles are one list, not 'A/B': %r" % (where, roles))
        else:
            problems.append("%s: part %r for kind %s" % (where, part, kind))
        for r in re.split(r"[,/\s]+", roles.lower()):
            if r and r not in ROLES:
                problems.append("%s: unknown role %r" % (where, r))
        toks = [] if when in ("", "-") else when.split()
        for t in toks:
            for alt in t.split("|"):
                tag = alt.lstrip("!").lower()
                if tag not in TAGS:
                    problems.append("%s: unknown tag %r" % (where, tag))
                if kind == "convo" and part == "body" and not alt.startswith("!") and tag in NEWS:
                    news_bodies.add(tag)
        # A lord's title and pronouns match the tag (the game knows whether the lord is a woman: "lady"): never "Lord" of a lady.
        wtoks = set(toks)
        if set_id.startswith("frame_lord_"):
            if re.search(r"\bLord \{lord\}", text) and "!lady" not in wtoks:
                problems.append("%s: 'Lord {lord}' needs !lady: %r" % (where, text))
            if re.search(r"\bLady \{lord\}", text) and "lady" not in wtoks:
                problems.append("%s: 'Lady {lord}' needs lady: %r" % (where, text))
            if re.search(r"\b(he|his|him|wife)\b", text, re.I) and not ({"!lady", "lady"} & wtoks):
                problems.append("%s: he/his/wife needs lady or !lady: %r" % (where, text))
            if re.search(r"\b(she|her|husband)\b", text, re.I) and not ({"!lady", "lady"} & wtoks):
                problems.append("%s: she/her/husband needs lady or !lady: %r" % (where, text))
        if fam == "valley_":
            vt = [a.lstrip("!") for t in toks for a in t.split("|") if not a.startswith("!") and a.lstrip("!") in VALLEY_TAGS]
            if not vt:
                problems.append("%s: a valley_ line names one of %s in its condition" % (where, sorted(VALLEY_TAGS)))
            for v in vt:
                valley_lines[v] = valley_lines.get(v, 0) + 1
        if fam == "frame_" and kind == "hawk":
            problems.append("%s: no hawker's call is a frame" % where)
        if fam == "news_" and not any(a.lstrip("!") in NEWS | STATE and not a.startswith("!") for t in toks for a in t.split("|")):
            problems.append("%s: a news_ set names a news or town-state tag (%s)" % (where, sorted(NEWS | STATE)))
        if fam == "tavern_" and "tavern" not in when:
            problems.append("%s: a tavern_ line needs the tavern tag" % where)
        if fam == "road_" and not re.search(r"\b(road|village)\b", when):
            problems.append("%s: a road_ line needs road or village" % where)
        if fam == "guard_" and roles != "guard":
            problems.append("%s: a guard_ line is the guard's" % where)
        if fam == "hawk" and kind != "hawk":
            problems.append("%s: hawk lines are kind hawk" % where)
        facts = [a.lstrip("!")[5:] for t in toks for a in t.split("|") if a.lstrip("!").startswith("fact_")]
        slots = SLOT.findall(text)
        if text.replace("{" + "}", "").count("{") != len(slots) or text.count("}") != len(slots):
            problems.append("%s: a broken {slot}: %r" % (where, text))
        for m in SLOT.finditer(text):
            nxt = text[m.end():m.end() + 1]
            if nxt and nxt not in ".,!?;":
                problems.append("%s: {%s} must end its clause (only . , ! ? ; may follow): %r" % (where, m.group(1), text))
        if slots:
            if fam != "frame_":
                problems.append("%s: slots only in frame_ sets" % where)
            if part in ("open", "close"):
                problems.append("%s: openers and closers have no slots" % where)
            if len(facts) != 1 or facts[0] not in SLOTS_OF:
                problems.append("%s: a frame names exactly one fact_ tag: %r" % (where, when))
            else:
                for sl in slots:
                    if sl not in SLOTS_OF[facts[0]]:
                        problems.append("%s: a %s fact cannot fill {%s}" % (where, facts[0], sl))
            if not SLOT.sub("", text).strip(" .,!?;"):
                problems.append("%s: a frame has words of its own: %r" % (where, text))
            frame_facts.add(facts[0] if facts else "")
        elif facts and not (kind == "convo" and part == "body"):
            problems.append("%s: a fact_ tag on a line with no slot: %r" % (where, text))
        if fam == "frame_" and not facts:
            problems.append("%s: a frame_ line names its fact_ tag" % where)
        if kind == "convo" and part == "body" and set_id.startswith("frame_"):
            frame_sets_slotted.setdefault(set_id, False)
            if slots:
                frame_sets_slotted[set_id] = True
        words = WORD.findall(SLOT.sub("Name", text))
        if not 1 <= len(words) <= 20:
            problems.append("%s: %d words (1-20): %r" % (where, len(words), text))
        if text and text[-1] not in ".!?":
            problems.append("%s: a whole sentence ends with . ! or ?: %r" % (where, text))
        m = MODERN.search(text)
        if m:
            problems.append("%s: modern or out of period: %r in %r" % (where, m.group(0), text))
        if re.search(r"\bmy (wife|husband)\b", text, re.I):
            problems.append("%s: 'my wife/husband' (any voice may say it, man or woman): %r" % (where, text))
        low = " ".join(words).lower()
        if low in texts:
            problems.append("%s: said twice in the table (also line %d): %r" % (where, texts[low], text))
        texts[low] = n
    for sid, s in sets.items():
        if len(s["lines"]) < 2:
            problems.append("set %s: a body needs two lines or more" % sid)
        for a, b in zip(s["lines"], s["lines"][1:]):
            if a == b:
                problems.append("set %s: the same speaker twice in a row" % sid)
                break
    for sid, slotted in frame_sets_slotted.items():
        if not slotted:
            problems.append("set %s: a frame_ conversation names its news: at least one line with a slot" % sid)
    for k in sorted(SLOTS_OF):
        if k not in frame_facts:
            problems.append("no frame about a %r fact" % k)
    need = VALLEY_MIN.get(culture_of(path), 0)
    if need and fam_lines["valley_"] < need:
        problems.append("family valley_: %d lines, at least %d" % (fam_lines["valley_"], need))
    if need:
        for v in sorted(VALLEY_TAGS):
            if valley_lines.get(v, 0) < VALLEY_PER_TAG:
                problems.append("valley_ lines for %r: %d, at least %d" % (v, valley_lines.get(v, 0), VALLEY_PER_TAG))
    for p, least in FAMILIES:
        if fam_lines[p] < least:
            problems.append("family %s: %d lines, at least %d" % (p, fam_lines[p], least))
    for tag in sorted(NEWS - {"riot"}):
        if tag not in news_bodies:
            problems.append("no conversation body for the news %r" % tag)
    if slice_lines:
        have = {t for t in texts}
        for t in slice_lines:
            if " ".join(WORD.findall(t)).lower() not in have:
                problems.append("the voiced slice's line is missing (its clips exist): %r" % t)
    summary = "%s: %d lines, %d bodies; %s" % (culture_of(path), len(rows), len(sets),
                                               ", ".join("%s %d" % (p.rstrip("_"), fam_lines[p]) for p, _ in FAMILIES))
    return problems, summary


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    root = os.path.normpath(os.path.join(here, "..", ".."))
    files = sys.argv[1:] or sorted(f for f in glob.glob(os.path.join(root, "CalradiaWorldEngine", "ModuleData", "AmbientTalk", "*.tsv"))
                                   if os.path.basename(f) != "names.tsv")
    slice_path = os.path.join(here, "ambient_slice_sargot.txt")
    slice_lines = [l.strip() for l in open(slice_path, encoding="utf-8") if l.strip()] if os.path.exists(slice_path) else []
    bad = 0
    for f in files:
        problems, summary = check(f, slice_lines if culture_of(f) == "vlandia" else None)
        print(summary)
        for p in problems:
            print("  " + p)
        bad += len(problems)
    print("%d problems" % bad)
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
