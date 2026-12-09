"""R-122 / R-125, the daily walk to work (the relay, 2026-11-23): who works which furlong, pasture, garden and wood, on which days of the campaign's year of 84
and at which hours. The land is the run's; the hands are the households the world shows (a village's scene houses and its dwellings outside); every
operation asks so many days' work a hectare in its window of the year; a village gives its hands to the operation that must end first, nearest land
first, a gang a furlong, until the land is done or the hands are used up. What is not done is idle and is said so. Nothing is a count along a road.

    python -I land_growth_labour.py <run dir> <out dir> [--ride <window road graph> <cx0> <cy0>]
land_work_<scene>.tsv (scene metres): id kind crop x y radius village op day_from day_to hour_from hour_to people carts teams area_ha walk_m furlong
  furlong = the same id as the ninth column of native_worksites' field and pasture rows (land_growth_work.row_lines).
  day 0 = the first of spring (spring 0-20, summer 21-41, autumn 42-62, winter 63-83), both ends included."""
import collections
import json
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth as lg   # noqa: E402
import land_growth_fields as lgf   # noqa: E402

YEAR = 84
HANDS = 2.0             # field workers a household sends on a working day (man and wife or a grown child; at harvest)
GANG = 6                # people of one gang (the runtime's cap a furlong)
PLOUGH_GANG = 3         # ploughman, driver and half a sower or harrower a team: 0.4 ha a day at 6 man-days a hectare
TEAM_HOUSEHOLDS = 4.0   # households that yoke one team between them (a full team is eight oxen; soft)
STEADY = {'garden work', 'picking leaves'}   # what is done every day of its window, not once: a garden is tended, silkworms eat daily
WALK_MAX = 1800.0       # m straight from home at which nobody goes to the field and home in a day
MIN_HA = {'field': 1.0, 'pasture': 2.0, 'meadow': 1.0, 'garden': 0.3, 'vine': 0.3, 'olive': 0.3, 'flax': 0.5, 'mulberry': 0.3, 'wood': 3.0}
# kind, crop: [(operation, first day, last day, man-days a hectare, hours, carts a gang, plough teams a gang)] -- the farming year of three fields (days
# are the calendar's: harvest late summer and early autumn, the runtime's WorkCalendar); man-days from the manorial accounts' rates (a team
# ploughs 0.4 ha a day with two men, a reaper 0.15 ha, a mower 0.4 ha), orchards and vines from the same kind of source: soft, about +-40 %
OPS = {
    ('field', 'winter'): [('weeding', 14, 30, 2.5, (6, 18), 0, 0), ('reaping', 31, 47, 7.5, (5, 19), 1, 0), ('ploughing and sowing', 52, 62, 6.0, (6, 18), 0, 1)],
    ('field', 'spring'): [('ploughing and sowing', 0, 9, 6.0, (6, 18), 0, 1), ('hoeing', 18, 30, 3.0, (6, 18), 0, 0), ('reaping', 38, 51, 7.0, (5, 19), 1, 0)],
    ('field', 'fallow'): [('ploughing the fallow', 15, 40, 10.0, (6, 18), 0, 1), ('carting dung', 63, 83, 3.0, (8, 16), 1, 0)],
    ('meadow', ''): [('haymaking', 24, 36, 5.0, (5, 19), 1, 0)],
    ('garden', ''): [('garden work', 0, 50, 60.0, (7, 18), 0, 0)],
    ('vine', 'vine'): [('pruning', 70, 83, 18.0, (8, 16), 0, 0), ('digging the vines', 0, 18, 28.0, (6, 18), 0, 0), ('tying and weeding', 21, 40, 18.0, (6, 18), 0, 0), ('the vintage', 44, 56, 30.0, (6, 18), 1, 0)],
    ('olive', 'olive'): [('digging round the trees', 3, 20, 14.0, (6, 18), 0, 0), ('weeding', 24, 38, 6.0, (6, 18), 0, 0), ('beating the olives', 56, 76, 30.0, (8, 16), 1, 0)],
    ('flax', 'flax'): [('sowing', 2, 10, 8.0, (6, 18), 0, 1), ('weeding', 14, 26, 18.0, (6, 18), 0, 0), ('pulling flax', 33, 42, 24.0, (6, 18), 1, 0)],
    ('mulberry', 'mulberry'): [('picking leaves', 8, 36, 40.0, (6, 18), 0, 0)],
    ('wood', ''): [('felling and faggots', 56, 83, 8.0, (8, 16), 1, 0)],
}
FLOCK_HA = 80.0         # ha of grazing a shepherd's flock needs; every village with MIN_FLOCK_HA of it keeps at least one
GRAZING = ('pasture', 'rough', 'scrub')   # what a flock grazes: the pasture and the commons (heath, scrub), not the fields' furlongs
MIN_FLOCK_HA = 20.0
FLOCK_HOURS = (5, 20)


def units(run):
    """[dict(id, kind, crop, x, y, radius, ha, owner index)] the land that is worked, by furlong and class, from the run."""
    lu = np.load(os.path.join(run, 'land_growth_landuse.npy'))
    crop = np.load(os.path.join(run, 'land_growth_crop.npy'))
    tab = lgf.load(os.path.join(run, 'land_growth_furlongs.npz'))
    sp = float(json.load(open(os.path.join(run, 'land_growth_landuse.json')))['sp'])
    cell = sp * sp / 1e4
    ii, jj = np.mgrid[0:lu.shape[0], 0:lu.shape[1]]
    fi, fj = lgf.furlong_of(jj * sp, ii * sp)
    idx = lgf.lookup(tab, fi, fj)
    L = {n: lg.LU.index(n) for n in lg.LU}
    kind = np.full(lu.shape, -1, np.int16)
    names = ['field', 'pasture', 'meadow', 'garden', 'vine', 'olive', 'flax', 'mulberry', 'wood']
    q = np.maximum(idx, 0)
    isfield = (idx >= 0) & tab['field'][q]
    kind[(lu == L['arable']) | (isfield & np.isin(lu, [L['rough'], L['scrub']]))] = 0
    kind[(lu == L['pasture']) & ~isfield] = 1
    kind[lu == L['meadow']] = 2
    kind[lu == L['garden']] = 3
    for k, c in ((4, 1), (5, 2), (6, 3), (7, 4)):
        kind[(crop == c) & np.isin(lu, [L['garden'], L['arable']])] = k
    kind[lu == L['managed_wood']] = 8
    out = []
    ok = (idx >= 0) & (kind >= 0)
    key = np.where(ok, idx * 16 + kind, -1).ravel()
    order = np.argsort(key, kind='stable')
    key_s = key[order]
    for s, e in zip(*(lambda b: (b[:-1], b[1:]))(np.concatenate([[0], np.nonzero(np.diff(key_s))[0] + 1, [len(key_s)]]))):
        k = int(key_s[s])
        if k < 0:
            continue
        cells = order[s:e]
        ha = len(cells) * cell
        kd = names[k % 16]
        if ha < MIN_HA[kd]:
            continue
        f = k // 16
        ci, cj = cells // lu.shape[1], cells % lu.shape[1]
        m = np.argmin((ci - ci.mean()) ** 2 + (cj - cj.mean()) ** 2)
        x, y = (cj[m] + 0.5) * sp, (ci[m] + 0.5) * sp
        c = ''
        if kd == 'field':
            c = ('winter', 'spring', 'fallow')[int(tab['crop'][f])]
        elif kd in ('vine', 'olive', 'flax', 'mulberry'):
            c = kd
        fk = int(tab['key'][f])
        fid = f'{fk // 100003 - 1000}_{fk % 100003 - 1000}'
        out.append(dict(furlong=fid, kind=kd, crop=c, x=float(x), y=float(y), ha=ha, radius=round(min(90.0, math.sqrt(ha * 1e4 / math.pi))), owner=int(tab['owner'][f])))
    return out


def grazing(run, H):
    """{village: (ha, x, y)}: the grazing (GRAZING, outside the field furlongs) within WALK_MAX of each village with hands and nearer to it than to
    any other, and where its nearest tenth lies (the flock's ground). Run 7 counted pasture furlongs only and kept 3 flocks in the valley window."""
    lu = np.load(os.path.join(run, 'land_growth_landuse.npy'))
    tab = lgf.load(os.path.join(run, 'land_growth_furlongs.npz'))
    sp = float(json.load(open(os.path.join(run, 'land_growth_landuse.json')))['sp'])
    ii, jj = np.mgrid[0:lu.shape[0], 0:lu.shape[1]]
    fi, fj = lgf.furlong_of(jj * sp, ii * sp)
    idx = lgf.lookup(tab, fi, fj)
    isfield = (idx >= 0) & tab['field'][np.maximum(idx, 0)]
    ci, cj = np.nonzero(np.isin(lu, [lg.LU.index(n) for n in GRAZING]) & ~isfield)
    vs = [k for k in H if H[k][2] > 0]
    if not vs or not len(ci):
        return {}
    X, Y = (cj + 0.5) * sp, (ci + 0.5) * sp
    best, who = np.full(len(X), np.inf), np.full(len(X), -1)
    for n, k in enumerate(vs):
        d = np.hypot(X - H[k][0], Y - H[k][1])
        m = d < best
        best[m], who[m] = d[m], n
    out = {}
    for n, k in enumerate(vs):
        m = (who == n) & (best <= WALK_MAX)
        if not m.any():
            continue
        near = np.argsort(best[m])[:max(1, int(m.sum() * 0.1))]
        out[k] = (float(m.sum() * sp * sp / 1e4), float(X[m][near].mean()), float(Y[m][near].mean()))
    return out


def homes(run, rule='floor', camp=None, k=0.048):
    """(seeds by index, {village id: (x, y, households, kind)}) who can go to work. rule: 'floor' = every house the scene shows is lived in (the
    player sees their smoke); 'hearths' = only the campaign's hearths at k houses a hearth, the rest of the houses empty; 'weighted' = the houses
    shown times the village's hearths over the median's. The dwellings outside are the run's own in each."""
    d = json.load(open(os.path.join(run, 'land_growth.json')))
    seeds = d['seeds']
    out = {}
    for s in seeds:
        if not s.get('alive', True) or s['kind'] not in ('village', 'castle', 'town'):
            continue
        n = float(s.get('scene_houses') or (0.0 if s['kind'] == 'castle' else 14.0))
        if rule == 'hearths' and camp and s['id'] in camp:
            n = min(n, camp[s['id']]['hearth'] * k)
        elif rule == 'weighted' and camp and s['id'] in camp:
            n = min(n, n * camp[s['id']]['hearth'] / 304.0)
        out[s['id']] = [s['x'], s['y'], n if s['kind'] == 'village' else 0.0, s['kind']]
    out_home = collections.Counter(f.get('of') for f in d['features'] if f['kind'] in ('farmstead', 'cottage'))
    for k, n in out_home.items():
        if k in out:
            out[k][2] += n
    return seeds, {k: (v[0], v[1], v[2], v[3]) for k, v in out.items()}


def plan(run, log=print, rule='floor', camp=None, k=0.048):
    """[dict(unit..., village, walk, work=[(op, d0, d1, hours, people, carts, teams)])]; a summary."""
    us = units(run)
    seeds, H = homes(run, rule, camp, k)
    byv = collections.defaultdict(list)
    for n, u in enumerate(us):
        u['id'] = f'{u["furlong"]}_{u["kind"]}'
        s = seeds[u['owner']] if 0 <= u['owner'] < len(seeds) else None
        v = s['id'] if s and s['id'] in H else (s.get('parent') if s and s.get('parent') in H else None)
        if v is None:
            # a castle or town's own or a hamlet's: the nearest village with hands
            v = min((k for k in H if H[k][2] > 0), key=lambda k: math.hypot(H[k][0] - u['x'], H[k][1] - u['y']), default=None)
        if v is None:
            continue
        if H[v][2] <= 0:
            v = min((k for k in H if H[k][2] > 0), key=lambda k: math.hypot(H[k][0] - u['x'], H[k][1] - u['y']), default=v)
        u['village'], u['walk'] = v, math.hypot(H[v][0] - u['x'], H[v][1] - u['y'])
        u['work'] = []
        byv[v].append(u)
    idle = collections.Counter()
    asked = collections.Counter()
    rows = []
    G = grazing(run, H)
    for v in G:
        byv.setdefault(v, [])
    for v, U in sorted(byv.items()):
        hands = int(H[v][2] * HANDS)
        teams_had = max(1, int(H[v][2] / TEAM_HOUSEHOLDS))
        jobs = []
        for u in U:
            if u['walk'] > WALK_MAX:
                idle[f'{u["kind"]}: too far'] += u['ha']
                continue
            for op in OPS.get((u['kind'], u['crop']), ()):
                jobs.append(dict(u=u, op=op, left=op[3] * u['ha'], done=0, days={}))
        # the year, day by day: first what must end first, nearest land first
        for d in range(YEAR):
            free, teams_free = hands, teams_had
            for j in sorted((j for j in jobs if j['op'][1] <= d <= j['op'][2] and j['left'] > 0.5), key=lambda j: (j['op'][2], j['u']['walk'], j['u']['id'])):
                if free <= 0:
                    break
                n = min(GANG, free, max(1, int(math.ceil(j['left']))))
                if j['op'][0] in STEADY:            # so much a day that it lasts its window: one is there on as many days as the work asks
                    due = j['op'][3] * j['u']['ha'] * (d - j['op'][1] + 1) / (j['op'][2] - j['op'][1] + 1)
                    n = min(n, int(math.ceil(due - j['done'] - 1e-6)))
                    if n <= 0:
                        continue
                elif j['op'][6]:                    # a plough team a gang, and the village has only its own
                    if teams_free <= 0:
                        continue
                    n = min(n, PLOUGH_GANG)
                    teams_free -= 1
                j['days'][d] = n
                j['left'] -= n
                j['done'] += n
                free -= n
        for j in jobs:
            asked[(j['u']['kind'], j['op'][0])] += j['op'][3] * j['u']['ha']
            if j['left'] > 0.5:
                idle[f'{j["u"]["kind"]}: {j["op"][0]} not finished'] += j['left'] / j['op'][3]
            ds = sorted(j['days'])
            k = 0
            while k < len(ds):
                m = k
                while m + 1 < len(ds) and ds[m + 1] == ds[m] + 1 and j['days'][ds[m + 1]] == j['days'][ds[k]]:
                    m += 1
                op = j['op']
                j['u']['work'].append((op[0], ds[k], ds[m], op[4], j['days'][ds[k]], op[5], op[6]))
                k = m + 1
        # the flocks: not a furlong's work but every day's, on the village's grazing (its pasture and commons in reach), its pastures in turn;
        # a village with commons and no pasture furlong grazes its nearest common ground (a row of its own, furlong 'common_<village>')
        P = sorted((u for u in U if u['kind'] == 'pasture' and u['walk'] <= WALK_MAX), key=lambda u: u['walk'])
        ha = max(G[v][0] if v in G else 0.0, sum(u['ha'] for u in P))
        if ha >= MIN_FLOCK_HA:
            if not P and v in G:
                gx, gy = G[v][1], G[v][2]
                c = dict(furlong=f'common_{v}', id=f'common_{v}_pasture', kind='pasture', crop='', x=gx, y=gy, ha=G[v][0], radius=90, owner=-1, village=v,
                         walk=math.hypot(H[v][0] - gx, H[v][1] - gy), work=[])
                us.append(c)
                U.append(c)
                P = [c]
            for f in range(max(1, int(ha // FLOCK_HA))):
                u = P[f % len(P)]
                u['work'].append(('grazing a flock', 0, 62, FLOCK_HOURS, 1, 0, 0))
    n_w = 0
    for u in us:
        for w in u.get('work', ()):
            n_w += 1
            rows.append((u['id'], u['kind'], u['crop'], f'{u["x"]:.1f}', f'{u["y"]:.1f}', u['radius'], u['village'], w[0], w[1], w[2], w[3][0], w[3][1], w[4], w[5], w[6], f'{u["ha"]:.1f}', f'{u["walk"]:.0f}', u['furlong']))
    log(f'labour: {len(us)} pieces of land, {sum(H[v][2] for v in H):.0f} households, {n_w} stretches of work; idle: ' + (', '.join(f'{k} {v:.0f} ha' for k, v in sorted(idle.items(), key=lambda t: -t[1])[:8]) or 'none'))
    return us, H, rows, idle


def at_work(us, day, hour):
    """[(x, y, people, operation, village)] at that day and hour; noon is rest in the field but the people are there."""
    out = []
    for u in us:
        for op, a, b, h, n, carts, teams in u.get('work', ()):
            if a <= day <= b and h[0] <= hour < h[1]:
                out.append((u['x'], u['y'], n, op, u['village'], u['kind'], carts, teams))
    return out


def code_hash():
    """The first 12 hex digits of this file's md5: the labour code a land_work table was made by (land_growth_places.check_run)."""
    import hashlib
    return hashlib.md5(open(os.path.abspath(__file__), 'rb').read()).hexdigest()[:12]


def write(out, scene, rows):
    with open(os.path.join(out, f'land_work_{scene}.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('# id\tkind\tcrop\tx\ty\tradius\tvillage\top\tday_from\tday_to\thour_from\thour_to\tpeople\tcarts\tteams\tarea_ha\twalk_m\tfurlong\n')
        fh.write(''.join('\t'.join(str(v) for v in r) + '\n' for r in rows))
        fh.write(f'# made_by land_growth_labour.py {code_hash()}\n')


def main():
    run, out = sys.argv[1:3]
    os.makedirs(out, exist_ok=True)
    us, H, rows, idle = plan(run)
    write(out, 'window', rows)
    for day, name in ((2, 'spring 3'), (23, 'summer 3'), (33, 'summer 13'), (45, 'autumn 4'), (70, 'winter 8')):
        a = at_work(us, day, 10)
        print(f'{name:10s}: {sum(v[2] for v in a)} people at work in the window at 10:00, {len(a)} gangs, {sum(v[6] for v in a)} carts, {sum(v[7] for v in a)} teams')
    json.dump(dict(idle={k: round(v, 1) for k, v in idle.items()}, hands={v: H[v][2] * HANDS for v in H if H[v][2] > 0}), open(os.path.join(out, 'land_work.json'), 'w'), indent=1)


if __name__ == '__main__':
    main()
