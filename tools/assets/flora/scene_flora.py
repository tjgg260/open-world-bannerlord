"""One scene's terrain layers with their summer flora: python -I scene_flora.py <scene.xscene> [layer regex]"""
import re
import sys

text = open(sys.argv[1], encoding='utf-8', errors='replace').read()
pat = re.compile(sys.argv[2] if len(sys.argv) > 2 else '.')
a = text.find('<layers'); b = text.find('</layers>', a)
for lm in re.finditer(r'<layer name="([^"]*)"\s*>\s*(<summer\b.*?</summer>)', text[a:b], re.S):
    if not pat.search(lm.group(1)):
        continue
    d = re.search(r'<texture type="diffusemap" name="([^"]*)"', lm.group(2))
    fl = re.search(r'is_flora_layer="(\w+)"', lm.group(2))
    ms = re.findall(r'<mesh ([^>]*)/>', lm.group(2))
    print(f'{lm.group(1)}  texture {d.group(1) if d else None}  flora layer {fl.group(1) if fl else None}  {len(ms)} meshes')
    for m in ms:
        at = dict(re.findall(r'(\w+)="([^"]*)"', m))
        print(f'   {at["name"]:36s} d {float(at["density"]):6.2f} col {at["colony_radius"]}/{at["colony_threshold"]} size {at["size_min"].split(",")[0]}..{at["size_max"]} alb {at["albedo_multiplier"]}')
