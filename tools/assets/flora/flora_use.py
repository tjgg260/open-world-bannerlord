"""How native layers use the flora kinds matching a pattern: python -I flora_use.py layer_flora.tsv <regex> [detail]
Per kind: layers using it, density quartiles, colony radius / threshold and albedo seen, example scenes. With 'detail',
every row of Vlandian and battle scenes."""
import collections
import re
import sys

sys.stdout.reconfigure(encoding="utf-8", errors="replace")
rows = [l.rstrip('\n').split('\t') for l in open(sys.argv[1], encoding='utf-8')]
pat = re.compile(sys.argv[2], re.I)
detail = len(sys.argv) > 3
by = collections.defaultdict(list)
for scene, layer, tex, name, dens, rest in rows:
    if pat.search(name):
        by[name].append((scene, layer, tex, float(dens), dict(kv.split('=', 1) for kv in re.findall(r'\w+=[^=]*(?= \w+=|$)', rest))))
for name, rs in sorted(by.items(), key=lambda kv: -len(kv[1])):
    d = sorted(r[3] for r in rs)
    q = lambda f: d[min(len(d) - 1, int(f * len(d)))]
    col = collections.Counter((r[4].get('colony_radius', '?').strip(), r[4].get('colony_threshold', '?').strip()) for r in rs).most_common(3)
    alb = collections.Counter(r[4].get('albedo_multiplier', '?').strip() for r in rs).most_common(3)
    smax = collections.Counter(r[4].get('size_max', '?').strip() for r in rs).most_common(2)
    print(f'{name}: {len(rs)} layers in {len({r[0] for r in rs})} scenes; density q25/50/75 {q(.25):g}/{q(.5):g}/{q(.75):g}; '
          f'colony (r, thr) {col}; albedo {alb}; size_max {smax}; e.g. {", ".join(sorted({r[0].split("/")[1] + ":" + r[1] for r in rs})[:5])}')
    if detail:
        for r in rs:
            if re.search(r'vlandia|battle_terrain', r[0]):
                print(f'    {r[0]} {r[1]} ({r[2]}) {r[3]:g} col {r[4].get("colony_radius")}/{r[4].get("colony_threshold")} alb {r[4].get("albedo_multiplier")} '
                      f'size {r[4].get("size_min")} .. {r[4].get("size_max")}')
