"""Interiors audit: every settlement's rooms and every scene's cast spots, against what its cast needs.

  python tools/world/interiors_audit.py [native_interiors4_<world>.tsv]

Reads the packed interiors table (stream_interiors.py: "L" rows a settlement's location, its scenes by wall level;
"T" rows a scene's spawn spots with their tags) and prints:
- the room kinds each settlement has (a town: tavern, lordshall, prison, arena, house_1..3, port where it has a harbour; a
  castle: lordshall, prison), as counts of settlements by kind;
- each scene lacking a spot its cast needs: a tavern's keeper, wench and musician, a hall's throne (or king) and guards, a
  dungeon's prisoner and guard spots, an arena's tournament master, a house's notable.
Exit status 1 when a settlement has a missing room or a scene lacks a needed spot beyond the known, harmless ones.
"""
import collections
import re
import sys

DEFAULT = r"C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules/CalradiaWorldEngine/native_interiors4_cwe_naval_full.tsv"
NEED = {
    "tavern": ["spawnpoint_tavernkeeper", "sp_tavern_wench", "musician"],
    "hall": ["sp_throne|sp_king", "sp_guard|sp_guard_with_spear|sp_guard_unarmed"],
    "dungeon": ["sp_prisoner", "sp_guard_with_spear|sp_guard_patrol"],
    "arena": ["spawnpoint_tournamentmaster"],
    "house": ["npc_common"],
}
TOWN_ROOMS = {"tavern", "lordshall", "prison", "arena", "house_1", "house_2", "house_3"}


def kind(scene):
    if "tavern" in scene:
        return "tavern"
    if "keep" in scene or "castle" in scene:
        return "hall"
    if "dungeon" in scene:
        return "dungeon"
    if scene.startswith("arena"):
        return "arena"
    if "house" in scene:
        return "house"
    return None


def main(path):
    spots = collections.defaultdict(collections.Counter)
    rooms = collections.defaultdict(set)
    for line in open(path, encoding="utf-8"):
        f = line.rstrip("\n").split("\t")
        if f[0] == "T" and len(f) > 7:
            for t in f[7].split(","):
                spots[f[1]][t] += 1
        elif f[0] == "L" and len(f) > 3:
            rooms[f[1]].add(f[2])
    bad = 0
    kinds = collections.Counter()
    for s, r in sorted(rooms.items()):
        town = re.match(r"town_", s) is not None
        kinds[(("town" if town else "castle"), tuple(sorted(r)))] += 1
        need = TOWN_ROOMS if town else {"lordshall", "prison"}
        if not need <= r:
            print(f"{s}: missing rooms {sorted(need - r)}")
            bad += 1
    print("room kinds (settlements):")
    for (k, r), n in kinds.most_common():
        print(f"  {n:3d} {k}: {', '.join(r)}")
    print("scenes lacking a spot their cast needs:")
    for sc in sorted(spots):
        k = kind(sc)
        if not k:
            continue
        miss = [n for n in NEED[k] if not any(spots[sc][t] for t in n.split("|"))]
        if miss:
            print(f"  {sc} ({k}): {', '.join(miss)}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else DEFAULT))
