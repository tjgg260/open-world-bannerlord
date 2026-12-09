"""Build CalradiaWorldEngine/ModuleData/compat_manifest.tsv, the master list of every mod the world knows (the master compat patch,
tools/design/MASTER_COMPAT.md), from tools/design/MOD_AUDIT.md (the load order in section 1, the system tables in section 8) and the
menus-as-talk table (ModuleData/ModMenuTalk/mod_menu_talk.tsv).

Run from the repo root:  python -I tools/compat/make_compat_manifest.py   (add --check to fail when the file on disk differs)
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
AUDIT = os.path.join(ROOT, "tools", "design", "MOD_AUDIT.md")
MENUS = os.path.join(ROOT, "CalradiaWorldEngine", "ModuleData", "ModMenuTalk", "mod_menu_talk.tsv")
OUT = os.path.join(ROOT, "CalradiaWorldEngine", "ModuleData", "compat_manifest.tsv")

# Our own integration submods: module id -> the bridge names (CompatHub's gates; tools/design/MASTER_COMPAT.md)
SUBMODS = {
    "ServeAsSoldier": "sas",
    "Bannerlord.Diplomacy": "diplomacy",
    "BellumCivile": "bellum",
    "Fourberie": "fourberie",
    "BetterEconomy": "living_economy",
    "CustomSpawns": "customspawns",
    "CalradiaAtWar": "customspawns",
    "AIInfluence": "aii",
    "Retinues": "retinues",
    "FeastMod": "feastmod",
    "TournamentsXPanded": "tournaments",
    "ArenaOverhaulRedux": "tournaments",
    "MoreArenaEvents": "tournaments",
}
# System for rows the audit's section 8 has no row for (libraries, the game, the core mods)
CORE_SYSTEM = {
    "Bannerlord.Harmony": "Core libraries", "TrueController": "Core libraries", "MercWar": "Core libraries", "UnlimitedMC": "Core libraries",
    "Native": "game", "SandBoxCore": "game", "BirthAndDeath": "game", "CustomBattle": "game", "Sandbox": "game", "StoryMode": "game",
    "NavalDLC": "game", "Bannerlord.DiplomacyNavalDLCPatch": "Diplomacy & kingdoms", "BellumCivile": "Diplomacy & kingdoms",
    "BellumCivile.NavalDLCPatch": "Diplomacy & kingdoms", "Fourberie": "Diplomacy & kingdoms", "CustomSpawns": "Bandits & minor factions",
    "CalradiaAtWar": "Bandits & minor factions", "AIInfluence": "AI behaviour", "AIInfluenceDPL": "AI behaviour",
    "AIInfluenceBattleShout": "AI behaviour",
}
# The least version that loads on 1.5.7 where the audit named one (section 6)
MIN_VERSION = {"Fourberie": "1.5.7.2", "FourberieNaval": "1.5.7.2"}

# System (section 8 heading) -> the generic bridges that apply to every mod of that system
BY_SYSTEM = {
    "Party & army AI": ["mod_parties"],
    "Bandits & minor factions": ["mod_parties"],
    "Battle AI": ["battle_gate"],
    "Battle QoL": ["battle_gate"],
    "Battle camera/command": ["battle_gate"],
    "Battle reinforcements/size": ["battle_gate"],
    "Combat model": ["battle_gate"],
    "Combat gore/physics": ["battle_gate"],
    "Quests & events": ["mod_places"],
    "Quests": ["mod_places"],
    "Diplomacy & kingdoms": ["notices"],
    "Clans & lords": ["notices"],
    "Family & children": ["notices"],
    "Feudal overhaul": ["notices"],
    "Economy": ["model_reattach"],
    "Map / world presentation": ["map_only"],
    "Settlement life": ["mod_places"],
    "Prisoners & executions": ["notices"],
    "Companions": ["notices"],
    "Tournaments & arena": ["battle_gate"],
    "Siege AI": ["battle_gate"],
}
DATA_ONLY_SYSTEMS = {"Armour & weapons content", "Banners & heraldry", "Music", "Character looks", "Holsters/gear visuals"}

ROW = re.compile(r"^\|\s*(\d+)\s*\|\s*(~~)?`([^`]*)`(~~)?\s*\|\s*([^|]*?)\s*\|\s*(.*?)\s*\|\s*$")


def norm(name):
    name = re.sub(r"\(.*?\)", "", name)
    name = re.sub(r"[\d.]+$", "", name.strip())
    return re.sub(r"[^a-z0-9]", "", name.lower())


def clean(s):
    s = s.replace("\t", " ").replace("**", "").replace("`", "")
    return re.sub(r"\s+", " ", s).strip()


def read_systems(lines):
    """Section 8: mod name -> (system, verdict, reason)."""
    out = {}
    system = None
    in8 = False
    for ln in lines:
        if ln.startswith("## "):
            in8 = ln.startswith("## 8.")
            continue
        if not in8:
            continue
        if ln.startswith("### "):
            system = ln[4:].strip()
            continue
        if ln.startswith("| [") or (ln.startswith("| ") and system and not ln.startswith("| ID") and not ln.startswith("|---")):
            cells = [c.strip() for c in ln.strip().strip("|").split("|")]
            if len(cells) >= 9:
                out.setdefault(norm(cells[1]), (system, clean(cells[6]), clean(cells[8])))
    return out


def read_menu_mods():
    mods = set()
    if os.path.exists(MENUS):
        with open(MENUS, encoding="utf-8") as f:
            for ln in f:
                if ln.startswith("#") or not ln.strip():
                    continue
                mods.add(ln.split("\t")[0].strip())
    return mods


def build():
    with open(AUDIT, encoding="utf-8") as f:
        lines = f.read().splitlines()
    systems = read_systems(lines)
    menu_mods = read_menu_mods()
    rows = []
    systems_used = set()
    batch = 0
    seen = set()
    for ln in lines:
        m = re.match(r"^\*\*Batch (\d+)", ln)
        if m:
            batch = int(m.group(1))
            continue
        if ln.startswith("## 2."):
            break
        m = ROW.match(ln)
        if not m or batch == 0:
            continue
        order, struck, mid, _, name, note = m.groups()
        name = clean(name)
        note = clean(note)
        sysinfo = systems.get(norm(name))
        system = sysinfo[0] if sysinfo else CORE_SYSTEM.get(mid, "")
        if sysinfo:
            systems_used.add(norm(name))
        if mid == "CalradiaWorldEngine":
            verdict = "ours"
        elif system == "game":
            verdict = "game"
        elif struck or "leave it off" in note.lower():
            verdict = "alternative"
        elif "held out" in note.lower() or "needs-port" in note.lower():
            verdict = "needs-port"
        elif mid.startswith("(") or "not read" in note.lower():
            verdict = "in-unread"
        else:
            verdict = "in"
        mid = "" if mid.startswith("(") else mid
        if mid and mid in seen:
            continue
        if mid:
            seen.add(mid)
        bridges = []
        if system in DATA_ONLY_SYSTEMS:
            bridges.append("data")
        bridges += BY_SYSTEM.get(system, [])
        if mid in menu_mods:
            bridges.append("menus_as_talk")
        if verdict in ("in", "in-unread", "needs-port") and "data" not in bridges and system != "Core libraries":
            bridges.append("popups_as_talk")
        submod = SUBMODS.get(mid, "")
        rows.append([mid, name, str(batch), order, verdict, system, ",".join(dict.fromkeys(bridges)), submod,
                     MIN_VERSION.get(mid, ""), note])
    # Section 8's alternatives and skips that are not in the load order: matched by name (their module ids were not read)
    for key, (system, verdict, reason) in sorted(systems.items()):
        v = verdict.lower()
        if key in systems_used or not (v.startswith("alternative") or v.startswith("skip")):
            continue
        name = next((ln.split("|")[2].strip() for ln in lines if ln.startswith("| [") and norm(ln.split("|")[2]) == key), key)
        rows.append(["", clean(name), "0", "0", "alternative" if v.startswith("alternative") else "skip", system, "", "", "", reason])
    # Module folders the audit says to turn off (outside the downloaded list)
    for mid, why in (("RealisticWeather", "its own rain and fog in missions; our sky and weather own them"),
                     ("WeatherIndicators", "campaign map only"), ("ArtemsBetterMapVisuals", "campaign map only"),
                     ("Ferries", "our ferries are physical"), ("CalradiaTransitions", "the old experiment")):
        if mid not in seen:
            rows.append([mid, mid, "0", "0", "turn-off", "", "", "", "", why])
    return rows


HEADER = """# The master compat manifest (switch compat_hub; tools/design/MASTER_COMPAT.md). Generated by tools/compat/make_compat_manifest.py
# from tools/design/MOD_AUDIT.md: do not edit by hand, edit the audit and run the script.
# Columns, tab-separated:
#   id        the mod's module id (SubModule.xml Id); blank when the audit could not read it (D: offline)
#   name      the mod's name
#   batch     its launch batch (1-5; 0 = a folder to turn off)
#   order     its place in the load order
#   verdict   in | in-unread | needs-port | alternative | skip | turn-off | game | ours
#   system    the audit's system table
#   bridges   our generic bridges that serve it: data, menus_as_talk, popups_as_talk, mod_parties, mod_places, notices, battle_gate,
#             model_reattach, map_only
#   submod    our integration submod for it (sas, diplomacy, bellum, fourberie, living_economy, customspawns, aii, retinues, feastmod,
#             tournaments)
#   min       the least version that works on 1.5.7, where the audit named one
#   note      the audit's note
"""


def render(rows):
    out = [HEADER.rstrip("\n")]
    for r in rows:
        out.append("\t".join(r))
    return "\n".join(out) + "\n"


def main():
    text = render(build())
    if "--check" in sys.argv:
        with open(OUT, encoding="utf-8", newline="") as f:
            if f.read() != text:
                print("compat_manifest.tsv is stale: run python -I tools/compat/make_compat_manifest.py")
                return 1
        print("compat_manifest.tsv matches the audit")
        return 0
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)
    rows = text.count("\n") - HEADER.count("\n")
    print(f"wrote {OUT}: {rows} rows")
    return 0


if __name__ == "__main__":
    sys.exit(main())
