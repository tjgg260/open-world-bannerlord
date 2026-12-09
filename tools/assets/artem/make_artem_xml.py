"""The companion module CalradiaWorldEngineAnimals (R-127): Artem's deer, boar, wolf and bear (ArtemsHunts v1.2.0, used
with the author's permission) under our own ids, so neither his mod's XML nor native's is touched or clashed with.

Reads his XML from the durable copy (C:\\Users\\tjgg2\\cwe_asset_sources\\artemshunts_1.2.0\\ModuleData, as data) and
writes the companion's SubModule.xml and ModuleData. His pack (AssetPackages/pack0.tpac, 184 MB) and sounds are not in
the repo: stage_artem_animals.ps1 copies them in.

Renames: monsters, items, skeleton scales and action sets X -> cwe_artem_X; his own action types act_X -> act_cwa_X (the
native act_horse_* types his sets drive stay); module sounds X -> cwe_artem_X. Resource names inside his pack (meshes,
skeletons, clips, materials) cannot be renamed and stay his: a player running his mod too unticks ours (README).

    python -I make_artem_xml.py <his ModuleData dir> <companion module dir>
"""
import os
import sys
import xml.etree.ElementTree as ET

KEEP = ["deer", "boar", "wolf", "bear"]          # the valley's animals (hyena, lion, black and polar bears left out)
SRC, OUT = sys.argv[1], sys.argv[2]
# Health in our world (monster hit_points + the item's extra_health), not his: his boar, wolf and bear have 500, which our
# hunting bow (33-55 a hit) needs 10+ arrows for (run 20261125_014037: a boar at 327 hp after 4 hits). Ours match the
# stand-ins they replace and the hunt's measure, "a boar drops to 2-3 good arrows, a wolf to 1-2" (relay, 2026-11-25):
# boar 100 = native hog, deer 31 = his (any hit kills, as before), bear 200 = native horse (4-5 arrows; no bear walks
# the valley yet). Wolf 40 (relay, 2026-11-25, "two good body hits must kill a wolf, even one running away"): native's
# missile model gives a non-human body hit x0.8, ~23-26 from the hunting bow (vc7 run 20261125_094441: 60 -> 34 -> 9),
# so 60 took three. Our own wolves (cwe_wolf, cwe_wolf_standin) are 40 too. tools/check_data.py section 3b bounds every
# animal's health.
HEALTH = {"deer": 31, "boar": 100, "wolf": 40, "bear": 200}
# Standing chest / pelvis / eye heights (m). His monsters have none and no base_monster, so Monster.StandingChestHeight
# stays 0: the agent's chest point lies on the ground, and whatever aims at it (the hunt test, AI archers) shoots at the
# animal's feet (vc6's deer: 0 hits in 30 arrows). From his meshes' LOD0 heights (deer_mesh 1.20 m to the head top,
# boar_mesh1 0.97, wolf 0.93, bear_mesh 1.53; tools/baker/native_geom.py on his pack) in native's proportions (hog
# 0.65 / 0.61 / 0.50, horse 1.30 / 1.40 / 1.85, our cwe_dog 0.55 / 0.55 / 0.70). check_data section 3b bounds them.
STANCE = {"deer": (0.80, 0.85, 1.10), "boar": (0.62, 0.65, 0.65), "wolf": (0.55, 0.55, 0.70), "bear": (0.95, 1.00, 1.15)}


def read(name):
    return open(os.path.join(SRC, name), encoding="utf-8-sig").read()


def root(name):
    return ET.parse(os.path.join(SRC, name)).getroot()


def by_id(r, tag, key="id"):
    return {e.get(key): e for e in r.iter(tag) if e.get(key)}


def text(e):
    ET.indent(e, space="  ")
    return ET.tostring(e, encoding="unicode")


monsters = by_id(root("monsters_Animals.xml"), "Monster")
items = by_id(root("items_Animals.xml"), "Item")
sets = by_id(root("action_sets.xml"), "action_set")
scales = by_id(root("skeleton_scales.xml"), "Scale")
his_types = [e.get("name") for e in root("action_types.xml").iter("action") if e.get("name")]

keep_sets = [s for s in sets if any(s == f"as_{k}" or s.startswith(f"as_{k}_") for k in KEEP)]
used_types = {a.get("type") for s in keep_sets for a in sets[s].iter("action")}
cust = sorted(t for t in his_types if t in used_types)


def rn_type(t):
    return "act_cwa_" + t[4:] if t in cust else t


def rn_set(s):
    return "cwe_artem_" + s


scale_ids = set()
out_monsters, out_items, out_sets = [], [], []
for k in KEEP:
    m = monsters[k]
    m.set("id", "cwe_artem_" + k)
    for a in ("action_set", "female_action_set"):
        if m.get(a):
            m.set(a, rn_set(m.get(a)))
    it = items[k]
    extra = sum(int(h.get("extra_health", "0")) for h in it.iter("Horse"))
    m.set("hit_points", str(HEALTH[k] - extra))
    for a, v in zip(("standing_chest_height", "standing_pelvis_height", "standing_eye_height"), STANCE[k]):
        m.set(a, f"{v:.2f}")
    out_monsters.append(text(m))
    it.set("id", "cwe_artem_" + k)
    nm = it.get("name") or k
    it.set("name", nm.split("}", 1)[1] if nm.startswith("{=") else nm)      # his GameText ids are his: plain names
    for h in it.iter("Horse"):
        if h.get("monster") == "Monster." + k:
            h.set("monster", "Monster.cwe_artem_" + k)
        if h.get("skeleton_scale"):
            scale_ids.add(h.get("skeleton_scale"))
            h.set("skeleton_scale", "cwe_artem_" + h.get("skeleton_scale"))
    out_items.append(text(it))
for s in keep_sets:
    b = sets[s]
    b.set("id", rn_set(s))
    if b.get("base_set"):
        b.set("base_set", rn_set(b.get("base_set")))
    for a in b.iter("action"):
        if a.get("type"):
            a.set("type", rn_type(a.get("type")))
    out_sets.append(text(b))
out_scales = []
for s in sorted(scale_ids):
    if s in scales:
        scales[s].set("id", "cwe_artem_" + s)
        out_scales.append(text(scales[s]))

# module sounds: every entry, renamed (wolves howl, boars squeal, bears roar; whistles and eagles kept for later)
snd = []
for e in root("module_sounds.xml").iter("module_sound"):
    e.set("name", "cwe_artem_" + e.get("name"))
    snd.append(text(e))

md = os.path.join(OUT, "ModuleData")
os.makedirs(md, exist_ok=True)
HEAD = "<!-- Generated by tools/assets/artem/make_artem_xml.py from ArtemsHunts v1.2.0 (Artem), used with permission. -->\n"


def write(name, body):
    with open(os.path.join(md, name), "w", encoding="utf-8", newline="\n") as fh:
        fh.write('<?xml version="1.0" encoding="utf-8"?>\n' + HEAD + body)


write("cwe_artem_monsters.xml", "<Monsters>\n" + "\n".join(out_monsters) + "\n</Monsters>\n")
write("cwe_artem_items.xml", "<Items>\n" + "\n".join(out_items) + "\n</Items>\n")
write("cwe_artem_skeleton_scales.xml", "<Scales>\n" + "\n".join(out_scales) + "\n</Scales>\n")
write("cwe_artem_action_sets.xml", "<action_sets>\n" + "\n".join(out_sets) + "\n</action_sets>\n")
write("cwe_artem_action_types.xml", "<action_types>\n" + "".join('  <action name="%s" />\n' % rn_type(t) for t in cust) + "</action_types>\n")
write("cwe_artem_module_sounds.xml", '<base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="module_sound">\n'
      "  <module_sounds>\n" + "\n".join(snd) + "\n  </module_sounds>\n</base>\n")
with open(os.path.join(md, "project.mbproj"), "w", encoding="utf-8", newline="\n") as fh:
    fh.write('<?xml version="1.0" encoding="utf-8"?>\n<base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="solution">\n'
             '  <file id="soln_action_sets" name="ModuleData/cwe_artem_action_sets.xml" type="action_set" />\n'
             '  <file id="soln_action_types" name="ModuleData/cwe_artem_action_types.xml" type="action_type" />\n'
             '  <file id="soln_module_sound" name="ModuleData/cwe_artem_module_sounds.xml" type="module_sound" />\n</base>\n')
with open(os.path.join(OUT, "SubModule.xml"), "w", encoding="utf-8", newline="\n") as fh:
    fh.write('<?xml version="1.0" encoding="UTF-8"?>\n' + HEAD +
             '<Module>\n  <Name value="Calradia World Engine: Animals (by Artem)"/>\n  <Id value="CalradiaWorldEngineAnimals"/>\n'
             '  <Version value="v1.2.0"/>\n  <SingleplayerModule value="true"/>\n  <MultiplayerModule value="false"/>\n'
             '  <DependedModules>\n    <DependedModule Id="Native"/>\n    <DependedModule Id="SandBoxCore"/>\n    <DependedModule Id="Sandbox"/>\n  </DependedModules>\n'
             '  <SubModules/>\n  <Xmls>\n'
             '    <XmlNode><XmlName id="SkeletonScales" path="cwe_artem_skeleton_scales"/><IncludedGameTypes><GameType value="Campaign"/><GameType value="CampaignStoryMode"/><GameType value="CustomGame"/></IncludedGameTypes></XmlNode>\n'
             '    <XmlNode><XmlName id="Monsters" path="cwe_artem_monsters"/><IncludedGameTypes><GameType value="Campaign"/><GameType value="CampaignStoryMode"/><GameType value="CustomGame"/></IncludedGameTypes></XmlNode>\n'
             '    <XmlNode><XmlName id="Items" path="cwe_artem_items"/><IncludedGameTypes><GameType value="Campaign"/><GameType value="CampaignStoryMode"/><GameType value="CustomGame"/></IncludedGameTypes></XmlNode>\n'
             '  </Xmls>\n</Module>\n')
print(f"{len(out_monsters)} monsters, {len(out_items)} items, {len(out_sets)} action sets, {len(cust)} own action types, "
      f"{len(out_scales)} skeleton scales ({sorted(scale_ids)}), {len(snd)} sounds -> {OUT}")
