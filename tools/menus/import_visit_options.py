"""Mod menus as talk (workstream 2; tools/design/MOD_MENUS_AS_TALK.md): the adapter's table from aii-wave1's menu scan.

    python -I tools/menus/import_visit_options.py <scan tsv> [--out CalradiaWorldEngine/ModuleData/ModMenuTalk/mod_menu_talk.tsv]

The scan (tools/design/mod_menu_visit_options.tsv on claude/mod-menus-scan: mod, menu, option, speaker, text, leads_to, note) lists every
option a mod adds to a visit menu or a submenu below one. Only options in the game's own settlement menus that the world never shows need
a line of talk: an option in a mod's own submenu is reached through that mod's entry option, whose code opens the submenu over the world.
So the table takes the rows whose menu is one of HIDDEN, drops exact duplicates (several mods list the same option more than once), puts the
speaker right where the menu says who it is (the arena's master, the back streets' notable, the keep's lord or guard, the tavern's keeper,
a village's notable), and leaves the line and answer blank (the option's own text, a stock answer) until a row is worded by hand.
Writes the table and prints what it kept and left out, by reason.
"""
import argparse
import collections
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(REPO, "CalradiaWorldEngine", "ModuleData", "ModMenuTalk", "mod_menu_talk.tsv")

# The game's settlement menus the world never shows (SettlementPresence hides town, castle and village; the world reaches the arena,
# the back streets, the keep, the dungeon and the tavern on foot, so their native menus are never opened either).
HIDDEN = {"town", "castle", "village", "town_arena", "town_backstreet", "town_keep", "town_keep_dungeon", "castle_dungeon",
          "town_tavern", "town_guard"}
# Who the menu itself says the speaker is (None: the scan's guess stands).
BY_MENU = {
    "town_arena": "arena",
    "town_backstreet": "notable",
    "town_keep": "lord|guard",
    "town_keep_dungeon": "guard",
    "castle_dungeon": "guard",
    "town_guard": "guard",
    "town_tavern": "innkeeper",
    "village": "notable",
}
KINDS = {"merchant", "notable", "innkeeper", "lord", "guard", "arena"}
# Rows whose person is set here, over the menu and the scan: (speaker, line, answer). R-163 B3 (shown_money_changer,
# tools/design/MOD_SHOWN_IN_WORLD.md): the town bank options are the money-changer's (kind mod_moneychanger, registered by
# Alive.ShownInWorld; with the switch off it accepts any merchant, as before).
MONEY = ("mod_moneychanger", "", "Of course. The ledger is right here.")
BY_ROW = {
    ("BannerKings-AD1259", "town", "bk_visit_bank"): MONEY,
    ("BannerLord.Banks", "town", "town_bank"): MONEY,
    ("DynamicWarBanks", "town", "dwb_visit_bank"): MONEY,
    ("XorberaxLegacy", "town", "town_go_to_bank"): MONEY,
}

HEAD_COMMENT = """# Other mods' visit-menu options, offered in talk (mod compatibility workstream 2; switch mod_menus_as_talk; tools/design/MOD_MENUS_AS_TALK.md).
# One row per option that a mod adds to a settlement menu our world never shows (town, castle, village, the arena, back streets, keep, dungeon, tavern).
# Columns, tab-separated:
#   mod      the mod's module id (SubModule.xml Id), for the log and the README; the row is offered only if its option exists in the game
#   menu     the menu id the option was added to (AddGameMenuOption's menuId)
#   option   the option id
#   speaker  who offers it: merchant | notable | innkeeper | lord | guard | arena (several joined by |)
#   line     what the player says (blank: the option's own text)
#   answer   what the person answers (blank: a stock answer by kind)
#   how      run (default: its code runs when the talk ends) | menu (its menu opens over the world and the player picks it there:
#            for options whose code needs their own menu; never on town, castle or village themselves)
#   note     anything odd, and where the row came from
# Made by tools/menus/import_visit_options.py from aii-wave1's scan (tools/design/mod_menu_visit_options.tsv on claude/mod-menus-scan).
# A row not yet checked by hand says "scan" in its note; xUnit ModMenuTalkRulesTests reads this file: every row must parse.
"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("scan")
    ap.add_argument("--out", default=OUT)
    a = ap.parse_args()
    with open(a.scan, encoding="utf-8") as f:
        head = f.readline().rstrip("\r\n").split("\t")
        rows = [dict(zip(head, l.rstrip("\r\n").split("\t"))) for l in f if l.strip()]
    kept, why = [], collections.Counter()
    seen = set()
    for r in rows:
        mod, menu, opt = r.get("mod", "").strip(), r.get("menu", "").strip(), r.get("option", "").strip()
        if not mod or not menu or not opt or "?" in menu or "?" in opt or "{" in menu:
            why["menu or option id not read by the scan"] += 1
            continue
        if opt in HIDDEN or "debug" in opt.lower() or opt.lower().startswith("test") or "_test" in opt.lower():
            why["a debug or test option, or an id the scan misread"] += 1
            continue
        if menu not in HIDDEN:
            why["in a mod's own menu (reached through its entry option)" if not menu.startswith(("party_wait", "port")) else
                "a wait or port menu (not a visit)"] += 1
            continue
        key = (mod, menu, opt)
        if key in seen:
            why["the same row again"] += 1
            continue
        seen.add(key)
        speaker = BY_MENU.get(menu) or r.get("speaker", "").strip()
        if menu == "castle" and speaker not in ("lord", "guard"):
            speaker = "lord|guard"
        if not speaker or any(s not in KINDS for s in speaker.split("|")):
            why["no speaker"] += 1
            continue
        note = "scan" + ("; leads to " + r["leads_to"] if r.get("leads_to") else "") + ("; " + r["note"] if r.get("note") else "")
        line, answer = "", ""
        if key in BY_ROW:
            speaker, line, answer = BY_ROW[key]
            note += " (R-163 B3: the money-changer, shown_money_changer; with it off, any merchant)"
        kept.append((mod, menu, opt, speaker, line, answer, "run", note.replace("\t", " ")))
    kept.sort(key=lambda k: (k[0].lower(), k[1], k[2]))
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        f.write(HEAD_COMMENT)
        f.write("mod\tmenu\toption\tspeaker\tline\tanswer\thow\tnote\n")
        for k in kept:
            f.write("\t".join(k) + "\n")
    by_menu = collections.Counter(k[1] for k in kept)
    by_kind = collections.Counter(s for k in kept for s in k[3].split("|"))
    mods = sorted({k[0] for k in kept}, key=str.lower)
    print("scan rows %d; kept %d from %d mods" % (len(rows), len(kept), len(mods)))
    print("left out: " + "; ".join("%s %d" % (w, n) for w, n in why.most_common()))
    print("by menu: " + " ".join("%s=%d" % kv for kv in by_menu.most_common()))
    print("by speaker: " + " ".join("%s=%d" % kv for kv in by_kind.most_common()))
    print("mods: " + ", ".join(mods))
    return 0


if __name__ == "__main__":
    sys.exit(main())
