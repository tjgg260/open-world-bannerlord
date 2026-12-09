import os, re, collections, json, csv, sys
csv.field_size_limit(10**9)
H = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules\CalradiaWorldEngine\harvest'
rows = json.load(open('settl.json'))
town_scenes = collections.defaultdict(set)
for r in rows:
    if r['kind'] == 'town' and r['scene']: town_scenes[r['culture'].split('.')[-1]].add(r['scene'])
BUILD = re.compile(r'house|church|chapel|temple|mosque|minaret|monaster|basilica|hall|keep|palace|bazaar|caravanserai|shop|workshop|smith|forge|mill|tannery|kiln|warehouse|granary|stable|tavern|inn_|bath|arch|column|statue|fountain|aqueduct|arena|hippodrome|obelisk|wall|tower|gate|bridge|plaza|market|stall|tent|awning|dome|portico|arcade|facade|fake|roman|insula|courtyard|garden|stair|well|cistern|shrine|altar|cross|bell', re.I)
res = {}
for cult, scenes in sorted(town_scenes.items()):
    cnt = collections.Counter(); per = collections.defaultdict(set)
    for sc in scenes:
        p = os.path.join(H, sc, 'entities.tsv')
        if not os.path.exists(p): continue
        with open(p, encoding='utf-8') as fh:
            rd = csv.DictReader(fh, delimiter='\t')
            for e in rd:
                if e.get('parent_is_root') != '1': continue
                key = e['prefab'] or (e['meshes'].split(',')[0].split(';')[0] if e['meshes'] else e['name'])
                key = re.sub(r'\.\d+$', '', key)
                if BUILD.search(key):
                    cnt[key] += 1; per[key].add(sc)
    res[cult] = (len(scenes), cnt.most_common(400), {k: len(v) for k, v in per.items()})
json.dump(res, open('inv.json', 'w'))
for cult, (n, mc, per) in res.items():
    print(f'== {cult} ({n} town scenes) distinct building keys {len(mc)}')
    print(', '.join(f'{k}:{v}/{per[k]}' for k, v in mc[:70]))
