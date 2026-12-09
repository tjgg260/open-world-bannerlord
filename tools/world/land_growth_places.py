"""R-122, the run's own places built (--land-growth-places, off by default): an inn, alehouse, mill, windmill or cross of the land run is a site of
wild_build (our own buildings, fitted to this world's ground within 60 m, cut from the navmesh), and the game's wilderness_sites file holds the run's
places instead of the older rule set's. After the build finish() writes the game's tables: land_places (only what stands, where it stands),
land_causes, land_trips, land_ways."""
import collections
import hashlib
import json
import math
import os
import shutil

TAB = '\t'
# the run's kind: (the game's kind, its template by culture, radius); a culture without one of its own builds as Vlandia does
KINDS = {
    'inn': ('inn', {'vlandia': 'coaching_inn', 'empire': 'mansio', 'battania': 'hall_inn', 'sturgia': 'posting_house', 'khuzait': 'yam_station'}, 30),
    'alehouse': ('relay_post', {'vlandia': 'alehouse', 'empire': 'mutatio', 'khuzait': 'minor_yam', 'aserai': 'well_station'}, 20),
    'mill': ('mill', {'vlandia': 'watermill', 'empire': 'watermill', 'battania': 'watermill', 'aserai': 'animal_mill'}, 25),
    'windmill': ('mill', {'vlandia': 'windmill', 'empire': 'windmill', 'sturgia': 'windmill'}, 20),
    'cross': ('landmark', {'vlandia': 'wayside_cross', 'empire': 'old_shrine', 'battania': 'standing_stone', 'sturgia': 'wooden_idol', 'khuzait': 'ovoo', 'nord': 'rune_stone'}, 8),
}
NATURAL = ('ford', 'lurk')          # nothing is built for these: the row stands as it is
# the run's tables the build reads or copies, and the code that makes a table from the run (its hash in a '# made_by' line)
TABLES = ('land_growth.json', 'land_places_window.tsv', 'land_causes.tsv', 'land_trips_window.tsv', 'land_ways_window.tsv', 'land_work_window.tsv')
MAKERS = {'land_work_window.tsv': 'land_growth_labour.py'}


def _md5(p):
    return hashlib.md5(open(p, 'rb').read()).hexdigest()


def check_run(run_dir, log=print):
    """The land tables of the run named on the command line: each one's hash in the log ({table: md5}). A table made from the run by code
    (MAKERS) must say it was made by this builder's copy of that code, else the build stops: rm89v2 shipped run7_w1's land_work, made
    by the labour code before the plough teams, though the build's tree had them."""
    here = os.path.dirname(os.path.abspath(__file__))
    out = {}
    for t in TABLES:
        p = os.path.join(run_dir, t)
        if not os.path.exists(p):
            continue
        out[t] = _md5(p)
        mk = MAKERS.get(t)
        if mk:
            want = _md5(os.path.join(here, mk))[:12]
            made = None
            for line in open(p, encoding='utf-8'):
                if line.startswith('# made_by '):
                    made = line.split()[-1]
            if made != want:
                raise SystemExit(f'land tables: {t} in {run_dir} was made by {mk} {made or "(no made_by line: older code)"}, this builder\'s is '
                                 f'{want}: make the table again from the run (land_growth_labour.plan + write) before the build')
    log(f'land tables: run {os.path.basename(os.path.normpath(run_dir))} ({run_dir}): ' + ', '.join(f'{t} {h[:12]}' for t, h in out.items()))
    return out


def ids(features):
    """The table id of each feature, as land_growth_tables.places numbers them (the lurks follow the features there)."""
    n, out = collections.Counter(), []
    for f in features:
        out.append(f'lp_{f["kind"]}_{n[f["kind"]]}')
        n[f['kind']] += 1
    return out


def sites(run_dir, cx0, cy0, camp=None):
    """The run's places as wild_build's sites (map metres)."""
    d = json.load(open(os.path.join(run_dir, 'land_growth.json')))
    seeds = [s for s in d['seeds'] if s.get('alive', True) and s.get('kind') != 'port']
    out = []
    for pid, f in zip(ids(d['features']), d['features']):
        if f['kind'] not in KINDS:
            continue
        kind, by, r = KINDS[f['kind']]
        x, y = float(f['x']), float(f['y'])
        o = min(seeds, key=lambda s: math.hypot(s['x'] - x, s['y'] - y)) if seeds else {}
        cul = o.get('culture') or 'vlandia'
        if cul not in by:
            cul = 'vlandia'
        road = f.get('road')
        head = math.degrees(math.atan2(y - road[1], x - road[0])) if isinstance(road, (list, tuple)) and (abs(x - road[0]) + abs(y - road[1]) > 1e-6) else 0.0
        own = o.get('id', '') if not str(o.get('id', '')).startswith('hamlet') else o.get('parent', '')
        row = [pid, kind, cul, own or '', f'{x + cx0:.1f}', f'{y + cy0:.1f}', '0.00', f'{head:.1f}', str(r), 'land_growth', by[cul]]
        out.append(dict(id=pid, kind=kind, culture=cul, owner=own or '', x=x + cx0, y=y + cy0, heading=head, radius=float(r), template=by[cul], line=TAB.join(row)))
    return out


def finish(M, scene, run_dir, moved, farms, ground, log=print):
    """The game's tables of a window build. moved: {site id: (x, y)} what wild_build laid; farms: {feature index: (x, y, pieces)} the farm pieces laid."""
    stamp = check_run(run_dir, log)
    d = json.load(open(os.path.join(run_dir, 'land_growth.json')))
    by_index = {pid: k for k, pid in enumerate(ids(d['features']))}
    members = collections.defaultdict(list)          # a hamlet stands where its built houses do
    for k, f in enumerate(d['features']):
        if f.get('hamlet') and k in farms:
            members['lp_' + f['hamlet']].append(farms[k])
    src = os.path.join(run_dir, 'land_places_window.tsv')
    out, n, gone = [], collections.Counter(), collections.Counter()
    cols = None
    for line in open(src, encoding='utf-8'):
        line = line.rstrip('\n')
        if line.startswith('#'):
            out.append(line)
            if TAB in line:
                cols = line[1:].strip().split(TAB)
            continue
        r = dict(zip(cols, line.split(TAB)))
        k = r['kind']
        at, built = None, 0
        if r['id'] in moved:
            at, built = moved[r['id']], 1
        elif by_index.get(r['id']) in farms:
            x, y, built = farms[by_index[r['id']]]
            at = (x, y)
        elif r['id'] in members:
            m = members[r['id']]
            at, built = (sum(p[0] for p in m) / len(m), sum(p[1] for p in m) / len(m)), sum(p[2] for p in m)
            r['households'] = str(len(m))
        elif k in NATURAL:
            at, built = (float(r['x']), float(r['y'])), 1
        if at is None:
            gone[k] += 1
            continue
        r.update(x=f'{at[0]:.1f}', y=f'{at[1]:.1f}', z=f'{ground(*at):.2f}', built=str(built))
        out.append(TAB.join(r.get(c, '') for c in cols))
        n[k] += 1
    with open(os.path.join(M, f'land_places_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(out) + '\n')
    copies = [('land_causes.tsv', 'land_causes.tsv')] + [(f'land_{t}_window.tsv', f'land_{t}_{scene}.tsv') for t in ('trips', 'ways', 'work')]
    for src_, dst_ in copies:
        p = os.path.join(run_dir, src_)
        if os.path.exists(p):
            shutil.copyfile(p, os.path.join(M, dst_))
            if _md5(os.path.join(M, dst_)) != stamp.get(src_):
                raise SystemExit(f'land tables: {dst_} in the module is not {src_} of run {run_dir} (hash {stamp.get(src_, "none")[:12]})')
    log(f'land tables: {sum(1 for s_, _ in copies if s_ in stamp)} copied from run {os.path.basename(os.path.normpath(run_dir))}, each the run\'s own by hash')
    log(f'land places: {sum(n.values())} stand ({dict(n)}); no row for {dict(gone)} (the builder could not stand them: a gap of the model)')
    return dict(n), dict(gone)
