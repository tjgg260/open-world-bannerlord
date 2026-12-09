"""The new assets by wilderness site (WILDERNESS_DESIGN 3.2, NEW_ASSETS.md 1), for the world builder's wilderness
wiring (tools/world/wild_build.py on claude/assets-pipeline): which asset, or which composite of assets, stands at a
site of a given kind, culture and template. Writes placement.tsv.

    python -I tools/assets/models/placement.py [out.tsv]

Columns (agreed with the builder): kind, culture, template, piece, asset, dx, dy, dyaw_deg, flags.
- kind and template are wilderness.py's (TEMPLATES there; template * matches any); roads.py's ferry sites are kind
  ferry. culture * matches any culture without a row of its own.
- piece numbers the rows of one composite (the inn, then its fence sections; a fort's motte, keep, palisade, gate).
- dx, dy: metres in the site's frame (it faces its heading, its front along -y as in the models); dyaw_deg: degrees.
- flags (comma-separated): "nonav" for pieces that don't cut the navmesh (collision only: fences, palisades, gates,
  signposts, small markers; the builder unions a site's other pieces into one navmesh obstacle, so the solid pieces stay
  near the centre and a yard stays walkable); "dz=<m>" for a piece that stands that high above the site (the keep on
  its motte).
Not here: sites whose culture keeps a native piece (the Aserai caravanserai, the Nord tavern hall, Battania's native
watermill), and
features not modelled yet (ruins). Modelled but without a site kind of their own yet: the monastery (a 20 m cloister for
the pilgrims' hostels at the passes), the Empire bath house (towns), the workshop props (the Towns lane's interiors).
"""
import math
import os
import sys

PI = math.pi
rows = []
_piece = {}


def add(kind, culture, template, asset, dx=0.0, dy=0.0, dyaw=0.0, nonav=False, dz=None):
    key = (kind, culture, template)
    _piece[key] = _piece.get(key, 0) + 1
    flags = (["nonav"] if nonav else []) + ([f"dz={dz:g}"] if dz is not None else [])
    rows.append((kind, culture, template, _piece[key], asset, round(dx, 3), round(dy, 3), round(math.degrees(dyaw), 2), ",".join(flags)))


def fence_run(kind, culture, template, asset, x0, y0, x1, y1):
    """4 m sections (their chain anchors at x = +-2) from (x0, y0) to (x1, y1), each turned along the run."""
    L = math.hypot(x1 - x0, y1 - y0)
    n = max(1, int(round(L / 4.0)))
    yaw = math.atan2(y1 - y0, x1 - x0)
    for k in range(n):
        f = (k + 0.5) / n
        add(kind, culture, template, asset, x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, yaw, nonav=True)


def ring(kind, culture, template, asset, r, gap=0.3):
    """Sections round a circle of radius r, leaving the gap at the front (-y) for the gate."""
    n = max(8, int(round(2 * PI * r / 4.0)))
    for k in range(n):
        a = 2 * PI * (k + 0.5) / n
        if abs(math.atan2(math.sin(a + PI / 2), math.cos(a + PI / 2))) < gap:
            continue
        add(kind, culture, template, asset, r * math.cos(a), r * math.sin(a), a + PI / 2, nonav=True)


# ---- inns (wilderness.py TEMPLATES['inn']) ----------------------------------------------------------------------------
add("inn", "vlandia", "coaching_inn", "cwe_inn_vlandia")
add("inn", "empire", "mansio", "cwe_inn_empire")
add("inn", "sturgia", "posting_house", "cwe_inn_sturgia")
add("inn", "battania", "hall_inn", "cwe_inn_battania")
add("inn", "khuzait", "yam_station", "cwe_inn_khuzait")
for culture, template, at in (("vlandia", "coaching_inn", (-9.5, -13.5)), ("empire", "mansio", (5.0, -10.5)),
                              ("sturgia", "posting_house", (-5.0, -18.0)), ("battania", "hall_inn", (-6.0, -19.5))):
    fence_run("inn", culture, template, "cwe_fence_hitching", at[0] - 2.0, at[1], at[0] + 2.0, at[1])
add("inn", "khuzait", "yam_station", "cwe_signpost", 7.0, -14.0, nonav=True)

# ---- relay posts: the alehouse (its stable a lean-to), the mutatio, the well station, the minor yam (a ger and a horse line) -----
add("relay_post", "vlandia", "alehouse", "cwe_alehouse_vlandia")
add("relay_post", "empire", "mutatio", "cwe_relay_empire")
add("relay_post", "aserai", "well_station", "cwe_well_station_aserai")
add("relay_post", "khuzait", "minor_yam", "cwe_tent_khuzait")
fence_run("relay_post", "khuzait", "minor_yam", "cwe_fence_hitching", 4, -5, 12, -5)

# ---- trading posts ------------------------------------------------------------------------------------------------------------------
for culture, template in (("empire", "customs_post"), ("vlandia", "fairground"), ("sturgia", "pogost"), ("nord", "beach_market"),
                          ("battania", "border_market"), ("khuzait", "steppe_market"), ("aserai", "oasis_market")):
    add("trading_post", culture, template, "cwe_trading_post")
add("trading_post", "khuzait", "steppe_market", "cwe_tent_khuzait", -16.0, 6.0)
add("trading_post", "khuzait", "steppe_market", "cwe_tent_khuzait", -16.0, -3.0)
add("trading_post", "aserai", "oasis_market", "cwe_tent_aserai", -16.0, 4.0, 0.2)

# ---- towers and beacons ----------------------------------------------------------------------------------------------------------------
for culture, template, asset in (("empire", "burgus_tower", "cwe_watchtower_empire"), ("vlandia", "timber_tower_mound", "cwe_watchtower_vlandia"),
                                 ("battania", "crag_tower", "cwe_watchtower_battania"), ("sturgia", "timber_tower", "cwe_watchtower_sturgia"),
                                 ("nord", "shore_tower", "cwe_watchtower_nord"), ("aserai", "ribat_tower", "cwe_watchtower_empire"),
                                 ("khuzait", "wooden_lookout", "cwe_watchtower_khuzait")):
    add("tower", culture, template, asset)
add("beacon", "empire", "fire_tower", "cwe_watchtower_empire")
add("beacon", "aserai", "tower_fire", "cwe_watchtower_empire")
add("beacon", "battania", "hill_fire", "cwe_beacon_pyre")
add("beacon", "nord", "vardha", "cwe_beacon_varda")
add("beacon", "*", "*", "cwe_beacon_pyre")

# ---- forts: the solid core (motte and keep, or a stone tower) cuts the navmesh; palisade and gate are collision only ----------------------
FORTS = {
    ("vlandia", "motte_and_bailey"): ("motte", 22.0),
    ("sturgia", "log_fort"): ("keep", 18.0),
    ("nord", "ring_fort"): ("keep", 20.0),
    ("empire", "burgus_fort"): ("tower_empire", 16.0),
    ("battania", "hillfort"): ("tower_battania", 20.0),
    ("aserai", "ribat"): ("tower_empire", 16.0),
}
for (culture, template), (core, R) in FORTS.items():
    if core == "motte":
        add("fort", culture, template, "cwe_motte")
        add("fort", culture, template, "cwe_timber_keep", 0, 0, dz=5.0)   # on the motte's top: flags dz=5 (metres above the site)
    elif core == "keep":
        add("fort", culture, template, "cwe_timber_keep", 0, 4.0)
    else:
        add("fort", culture, template, f"cwe_watch{core}" if core.startswith("tower") else core)
    wall = "cwe_fence_drystone" if culture == "aserai" else "cwe_fence_palisade"
    ring("fort", culture, template, wall, R)
    add("fort", culture, template, "cwe_gate_tower", 0, -R, 0.0, nonav=True)

# ---- mills (watermills: the wheel at the footprint's +x edge, the builder turns +x to the channel) ---------------------------------------
add("mill", "empire", "watermill", "cwe_watermill_empire")
add("mill", "vlandia", "watermill", "cwe_watermill_vlandia")
add("mill", "*", "watermill", "cwe_watermill_vlandia")
add("mill", "vlandia", "windmill", "cwe_windmill_vlandia")      # its sails: cwe_windmill_sails, hung and turned by CustomAssets
add("mill", "empire", "windmill", "cwe_windmill_vlandia")       # (2dc43272 added the row to the table only; the script now writes it)
add("mill", "aserai", "animal_mill", "cwe_animal_mill_aserai")
# Sturgia keeps native's windmill: the mill and its fan as SandBox's sturgia_village_a has them (the fan 2.57 m in front,
# 10.88 m up, turned -6.2 degrees; wild_build stands a native piece with dz on the piece before it). The fan does not turn:
# the village scene gives it a WindMill script the prefab lacks.
add("mill", "sturgia", "windmill", "native:sturgia_windmill_a")
add("mill", "sturgia", "windmill", "native:sturgia_windmill_fan_a_open", 0.0, -2.57, math.radians(-6.2), nonav=True, dz=10.88)

# ---- working sites (wilderness.py WORK: the village's produce) and tolls ---------------------------------------------------------------
add("working_site", "*", "logging", "cwe_charcoal_clamp")
add("working_site", "*", "mine", "cwe_mine_mouth")
add("working_site", "*", "salt_works", "cwe_salt_pans")
add("working_site", "*", "olive_press", "cwe_olive_press")
add("toll", "empire", "*", "cwe_toll_empire")
add("toll", "*", "*", "cwe_toll_booth")

# ---- ferries (roads.py's 36 ferry sites: the origin at the landing, -y toward the water) ----------------------------------------------------
add("ferry", "*", "*", "cwe_ferry_landing")
add("ferry", "*", "*", "cwe_signpost", -4.0, 12.0, nonav=True)

# ---- landmarks, hermitages (chapels), shrines and road markers ---------------------------------------------------------------------------------
for culture, template, asset in (("battania", "standing_stone", "cwe_standing_stone_battania"), ("sturgia", "wooden_idol", "cwe_idol_sturgia"),
                                 ("nord", "rune_stone", "cwe_runestone_nord"), ("khuzait", "ovoo", "cwe_ovoo_khuzait"),
                                 ("vlandia", "wayside_cross", "cwe_wayside_cross_vlandia"), ("empire", "old_shrine", "cwe_chapel_empire")):
    add("landmark", culture, template, asset, nonav=asset != "cwe_chapel_empire")
for culture, template, asset in (("empire", "monastery_cell", "cwe_chapel_empire"), ("vlandia", "hermitage", "cwe_chapel_vlandia"),
                                 ("sturgia", "skete", "cwe_chapel_sturgia"), ("aserai", "zawiya", "cwe_zawiya_aserai"),
                                 ("battania", "island_cell", "cwe_clochan_battania")):
    add("hermitage", culture, template, asset)
for culture, template in (("vlandia", "hermitage"), ("empire", "monastery_cell")):     # the hermit's bees
    add("hermitage", culture, template, "cwe_beehives", 6.5, 3.0, -0.4, nonav=True)
# R-134: a grown hamlet's chapel and a parish's church (tools/world/land_growth_own.py: kind hermitage, so the game's Places know it)
for culture, asset in (("vlandia", "cwe_chapel_vlandia"), ("empire", "cwe_chapel_empire"), ("sturgia", "cwe_chapel_sturgia")):
    add("hermitage", culture, "chapel_of_ease", asset)
add("hermitage", "battania", "holy_well", "cwe_holy_well_battania")
add("hermitage", "khuzait", "spirit_shrine", "cwe_shrine_khuzait")
add("hermitage", "aserai", "qubba", "cwe_qubba_aserai")
for culture in ("vlandia", "empire", "sturgia", "nord"):
    add("hermitage", culture, "parish_church", f"cwe_church_{culture}")
# R-134 round 2: the well's keeper lives beside it; a town's abbey; a mansio's bath; a watch where outlaws lurk on the road
add("hermitage", "battania", "holy_well", "cwe_clochan_battania", 7.5, 3.0, 0.3)
for culture in ("vlandia", "empire"):
    add("hermitage", culture, "abbey", f"cwe_monastery_{culture}")
add("landmark", "empire", "bath_house", "cwe_bath_house_empire")
add("tower", "*", "road_watch", "cwe_watchtower_a")
# R-134 whole map (wilderness.worship): an Aserai town's musalla, the Friday mosque outside its walls, its minaret at the corner
add("hermitage", "aserai", "musalla", "cwe_mosque_aserai")
add("hermitage", "aserai", "musalla", "cwe_minaret_aserai", 19.5, -11.0, 0.0)
add("milestone", "*", "*", "cwe_milestone_empire", nonav=True)
add("signpost", "*", "*", "cwe_signpost", nonav=True)
add("shrine", "aserai", "*", "cwe_qubba_aserai")

# ---- campgrounds and herders' camps (shieling) ---------------------------------------------------------------------------------------------------
CAMP = {"vlandia": ["cwe_tent_vlandia", "cwe_tent_vlandia", "cwe_tent_pavilion"], "empire": ["cwe_tent_vlandia", "cwe_tent_vlandia", "cwe_tent_pavilion"],
        "sturgia": ["cwe_tent_sturgia"] * 3, "nord": ["cwe_tent_sturgia"] * 2, "battania": ["cwe_tent_battania"] * 3,
        "khuzait": ["cwe_tent_khuzait"] * 2, "aserai": ["cwe_tent_aserai"] * 2}
for culture, tents in CAMP.items():
    for k, t in enumerate(tents):
        a = 2 * PI * k / len(tents)
        add("campground", culture, "*", t, 7.0 * math.cos(a), 7.0 * math.sin(a), a + PI / 2, nonav=True)
    fence_run("campground", culture, "*", "cwe_fence_hitching", 10, -3, 14, -3)
for culture, template, tents in (("khuzait", "yurt_camp", ["cwe_tent_khuzait"] * 2), ("aserai", "bedouin_tents", ["cwe_tent_aserai"] * 2)):
    for k, t in enumerate(tents):
        add("shieling", culture, template, t, -5.0 + 10.0 * k, 0.0, 0.3 * k, nonav=True)
    fence_run("shieling", culture, template, "cwe_fence_rail", -8, -9, 8, -9)

out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "placement.tsv")
with open(out, "w", encoding="utf-8", newline="\n") as fh:
    fh.write("kind\tculture\ttemplate\tpiece\tasset\tdx\tdy\tdyaw_deg\tflags\n")
    for r in rows:
        fh.write("\t".join(str(v) for v in r) + "\n")
print(f"placement: {len(rows)} rows, {len(_piece)} kind/culture/template entries -> {out}")
