"""Concept sheets for NEW_ASSETS.md: the blockouts' two renders (blockouts.py) with each asset's notes, one PNG each.

    python -I tools/design/new_assets/sheets.py <renders dir> <out dir>
"""
import json
import os
import sys
import textwrap

from PIL import Image, ImageDraw, ImageFont

RENDERS, OUT = sys.argv[1], sys.argv[2]
meta = json.load(open(os.path.join(RENDERS, "meta.json")))

# The short version of each NEW_ASSETS.md entry.
NOTES = {
    "watchtower": [
        ("Purpose", "Frontier and coast lookout; in line of sight of the next tower or beacon. Beacon variant: an iron fire basket on the platform."),
        ("Used by", "WILDERNESS watchtowers (100-130), fort corners, signal chain (Phase D), roads' pass towers, ambush scouting (SOCIETY 7)."),
        ("Variants", "Vlandia: on a mound, plank parapet. Sturgia: log-built, shingle roof. Nord: by the shore, carved ridge. Battania: lashed poles, thatch."),
        ("Interior", "No (the platform is walkable, the ladder is decor; a guard spot on top)."),
        ("Budget", "LOD0 4-6k tris, LOD1 2k, LOD2 600, LOD3 120 (billboard beyond 600 m)."),
        ("Materials", "Native wood_plank / log tiling sets, shingle from sturgia roofs, iron from weapon racks."),
    ],
    "chapel": [
        ("Purpose", "Roadside chapel with a bell-cote; a wayside cross at the road. A rest and pray spot, a pilgrim stage, a meeting place."),
        ("Used by", "ROADS 6 road dressing (~120 shrines), WILDERNESS hermitages and landmarks, routines (WORLD 1: villagers at prayer), messengers' meeting points."),
        ("Variants", "Vlandia: stone, shingle. Sturgia: log chapel with an onion cupola. Empire: small basilica, tiles. Aserai: zawiya (see markers)."),
        ("Interior", "Yes, one small room (altar, benches, candles): a 1-room interior pocket."),
        ("Budget", "LOD0 5k, LOD1 2k, LOD2 500, LOD3 100. Cross: 300 / 100."),
        ("Materials", "Native vlandia stone wall and roof sets; wood_dark for the cross."),
    ],
    "inn": [
        ("Purpose", "Coaching inn / way station: a two-storey hall, stables, a walled yard with a gate. Sleep, eat, hear news, change horses."),
        ("Used by", "WILDERNESS inns (60-70, the biggest gap native leaves), knowledge and rumours (SOCIETY 0-1), messengers' relays, night travel (WORLD 8)."),
        ("Variants", "Vlandia (shown), Empire mansio, Sturgia posting house, Battania hall-inn, Khuzait yam station. Aserai uses native's caravanserai kit."),
        ("Interior", "Yes: the culture's tavern interior pocket (native scenes), plus upstairs rooms (new, 1 pocket)."),
        ("Budget", "LOD0 18-25k, LOD1 8k, LOD2 2.5k, LOD3 400."),
        ("Materials", "Native plaster + timber-frame trim sheets (european_house), thatch from village roofs, stone from castle walls."),
    ],
    "watermill": [
        ("Purpose", "Watermill on a leat with an undershot wheel that turns (the native WindMill rotating script)."),
        ("Used by", "WILDERNESS mills (80-100) at wheat and flax villages; rivers W0 (wheels on river faces); village economy dressing; routines (millers)."),
        ("Variants", "Empire (shown: tiles, render), Vlandia (timber-framed, thatch). Battania keeps native battania_watermill."),
        ("Interior", "Optional: a ground-floor room with the millstones (later)."),
        ("Budget", "LOD0 8-10k (wheel 1.5k), LOD1 3.5k, LOD2 900, LOD3 150."),
        ("Materials", "Native empire plaster and tile roof sets, wood for the wheel, water from the river shader."),
    ],
    "ferry": [
        ("Purpose", "Ferry landing: a jetty on piles, a cable raft on a rope, the ferryman's hut. Crossing rivers where no bridge is."),
        ("Used by", "Rivers W0 crossings (fords and ferries), roads at river gaps, toll points (a fee), portage and embark (naval)."),
        ("Variants", "All cultures share it; Nord and Sturgia with a log raft, Aserai with a reed-and-plank raft."),
        ("Interior", "No (the hut is closed)."),
        ("Budget", "Jetty 2k, raft 1.2k, hut 1.5k; LOD1 half, LOD2 300 each."),
        ("Materials", "Native port_a / bd_village_bridge timber, rope from ship rigging, thatch."),
    ],
    "markers": [
        ("Purpose", "Roadside and hill markers: a Roman milestone (distances), a Nord rune stone, a Khuzait ovoo (cairn with a pole and blue khadag cloths), an Aserai domed tomb (qubba)."),
        ("Used by", "ROADS 6 dressing (~130 milestones, ~250 cairns), WILDERNESS hill landmarks (~100), the world map's recognition (landmarks you can name)."),
        ("Variants", "Plus a Vlandian wayside cross, a Battanian standing stone and a Sturgian idol (native has only an indoor one)."),
        ("Interior", "No (the qubba's door is shut)."),
        ("Budget", "Milestone 400, rune stone 600, ovoo 1.5k (cloth strips cards), qubba 3k; LOD1 a third."),
        ("Materials", "Native rock and stone tiling, plaster_white from Aserai houses, banner cloth for the khadag."),
    ],
    "deer": [
        ("Behaviour", "Herds of 3-8 at forest edges at dawn and dusk; long flight range (60 m); bolt as a herd; stags bell in autumn. WildlifeLogic herd + flight."),
        ("Hunting", "Bow and javelin; butchered for meat and hides (more with Scouting); royal forests make it poaching (WILDERNESS hunting lodges)."),
        ("Skeleton", "The native horse skeleton scaled (skeleton_scales: 0.75 body, longer neck), as_horse's walk, trot, gallop and rear; antlers as a separate mesh on the head bone."),
        ("Size", "1.2 m at the shoulder, ~2 m long, 120-180 kg."),
        ("Sounds", "Native horse snorts pitched up; a bell (roar) and alarm bark: new FMOD events."),
        ("Budget", "LOD0 6k, LOD1 2.5k, LOD2 800, LOD3 200."),
    ],
    "wolf": [
        ("Behaviour", "Packs of 3-7 in forest and hills; follow a lone traveller at 40-80 m, attack the weak (a lone or wounded man, livestock), flee from a group or fire. Night travel risk."),
        ("Hunting", "Pelts; a bounty from villages that lose sheep. A threat the camp's fire and watch keep off (WORLD 6, 8)."),
        ("Skeleton", "The native dog skeleton and action set (as_dog) scaled 1.3x; attack as a lunge plus a hit on the target."),
        ("Size", "0.8 m at the shoulder, 1.4 m nose to rump, 40 kg."),
        ("Sounds", "Howl, growl, yelp: new FMOD events (native has none for dogs either)."),
        ("Budget", "LOD0 5k, LOD1 2k, LOD2 600, LOD3 150."),
    ],
    "boar": [
        ("Behaviour", "Sounders of 2-6 in oak and beech forest; root and wallow; a cornered or hit boar charges. WildlifeLogic flight, then a charge when hit."),
        ("Hunting", "Spear and bow; a dangerous hunt (a noble's sport: hunting lodges); meat and hides."),
        ("Skeleton", "The native hog skeleton and action set, with native's 'boar' sound class already defined for it."),
        ("Size", "0.9 m at the shoulder, 1.5 m long, 100 kg."),
        ("Sounds", "Native boar (the hog's) grunts and squeals."),
        ("Budget", "LOD0 5k, LOD1 2k, LOD2 600, LOD3 150."),
    ],
}

try:
    font_t = ImageFont.truetype("C:/Windows/Fonts/georgiab.ttf", 46)
    font_h = ImageFont.truetype("C:/Windows/Fonts/arialbd.ttf", 24)
    font = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 22)
    font_s = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 18)
except OSError:
    font_t = font_h = font = font_s = ImageFont.load_default()

INK, PAPER, RULE = (40, 34, 28), (243, 238, 226), (170, 155, 130)
os.makedirs(OUT, exist_ok=True)
for key, m in meta.items():
    W, H = 2400, 1560
    sheet = Image.new("RGB", (W, H), PAPER)
    d = ImageDraw.Draw(sheet)
    d.text((40, 26), m["title"], font=font_t, fill=INK)
    sx, sy, sz = m["size"]
    d.text((40, 86), f"Blockout, real scale (the grey figure is 1.8 m). Bounds {sx} x {sy} x {sz} m.  NEW_ASSETS.md -- concept sheet",
           font=font_s, fill=(110, 98, 80))
    d.line((40, 120, W - 40, 120), fill=RULE, width=2)
    persp = Image.open(os.path.join(RENDERS, f"{key}_persp.png")).convert("RGB")
    front = Image.open(os.path.join(RENDERS, f"{key}_front.png")).convert("RGB").resize((760, 540))
    sheet.paste(persp.resize((1400, 1000)), (40, 150))
    d.rectangle((40, 150, 1440, 1150), outline=RULE, width=2)
    d.text((40, 1160), "3/4 view", font=font_s, fill=(110, 98, 80))
    sheet.paste(front, (1500, 150))
    d.rectangle((1500, 150, 2260, 690), outline=RULE, width=2)
    d.text((1500, 696), "front (orthographic)", font=font_s, fill=(110, 98, 80))
    y = 740
    for head, body in NOTES.get(key, []):
        d.text((1500, y), head, font=font_h, fill=INK)
        y += 30
        for line in textwrap.wrap(body, 62):
            d.text((1500, y), line, font=font, fill=INK)
            y += 26
        y += 8
    path = os.path.join(OUT, f"{key}.png")
    sheet.save(path, optimize=True)
    print(path)
