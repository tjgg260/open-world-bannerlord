r"""Placed-layer gate (the Relay 12-03, after S5 found the road fringe erased in five builds with nothing failing): a placing switch on
the builder's line whose output came out empty -- or under its floor -- FAILS the build. Reads the build log only.

  python -I placed_gate.py <build log> [--world] [--b11-known TSV] [--json OUT]   exit 0 PASS, 1 FAIL, 2 the log is unreadable

--world (the Relay 12-03: B5 and B11 blocking so they can't come back) also judges the written world (the module and scene of the
builder args line): B5 -- no tree texel over fine water when --flora-fine-dry is on (checks/flora_fine_water, max_trees 0);
B11 -- no root standing over 1 m above the ground the game draws, unsupported (checks/footprint_gap), but for --b11-known's dated
rows (source, kind, x, y, owner, date) until they are fixed.

Sources in the log (the builder prints them):
  builder args: ...                          the switches
  native ground: placed layers: ...          each flora extra and placed share, to 4 decimals, 'of N nodes' (native_ground)
  countryside pieces by tag: ...             countryside's pieces per tag (bank stones, bank reeds, ...)
  road kits: N pieces placed / road kit: N puddles
A check whose line is missing, or whose layer only some nodes reported (nodes from the build cache made before the line), is
UNKNOWN: it does not fail the build, it says so. Floors: about a third of rm89p17h's numbers (12-03: road_verge 0.556 %, regional
fringe 0.113 %, bank reeds 0.0071 %, never-bare 6.23 %, patches 4.00 %; way_flora 3.66 % against a ceiling of 8); a whole-map world
may sit elsewhere -- re-read them on its first build.
"""
import json
import re
import sys

# (switch, what, kind, key, floor, why) -- kind: 'placed' (share of the map, %), 'tag' (countryside pieces), 'kits', 'puddles'
CHECKS = [
    ('--road-kit', 'road verge fringe', 'placed', 'road_verge', 0.05,
     'the fringe along roads and highways (road_kit.fringe); vc13-p17g had 0.0-0.1 %: erased by the flora palettes\' keep'),
    ('--road-edges', 'road verge fringe (edges)', 'placed', 'road_verge', 0.3,
     'the fringe on ~85 % of every way\'s edge, 2.5-3.25 m bands: ~1 % of the map expected'),
    ('--road-edges', 'regional fringe grass', 'placed', 'fringe_region', 0.03,
     'meadow grass (Battania / Sturgia / Nord) or dry grass (Empire / Aserai / Khuzait) in the fringe; 0 is right only in a window of '
     'Vlandian roads'),
    ('--bank-kit', 'bank reed beds', 'placed', 'bank_reeds', 0.002, 'reed beds in the shallows and on the low bank'),
    ('--bank-edge', 'bank wet band', 'placed', 'bank_band', 0.0005, 'the wet band of mud / stony grass along the water\'s edge'),
    ('--bank-edge', 'bank stones', 'tag', 'bank stones', 5, 'clusters of native stones at the waterline'),
    ('--ground-never-bare', 'never-bare grass', 'placed', 'never_bare_grass', 2.0, 'grass clumps on bare tile ground'),
    ('--ground-patches', 'ground patches', 'placed', 'ground_patches', 1.0, 'soil / grass patches in the open ground'),
    ('--road-edges', 'flora on the ways', 'ceiling', 'way_flora', 8.0,
     'the densest flora mask on way texels (carriageway, margin, trodden shoulder), mean %: p17g grew 68-96 % fringe beside the '
     'carriageway; a ceiling, not a floor (first guess: tighten from p17h)'),
    ('--road-kit-place', 'road kit pieces', 'kits', None, 20, 'junction markers, waymarks, troughs, shrines along the road graph'),
    ('--road-kit', 'road puddles', 'puddles', None, 1, 'puddles in the wet hollows of the ways'),
    ('--countryside', 'countryside fences', 'tag', None, 100, 'fence pieces (any fence tag)'),
]


def parse(text):
    args = re.search(r'^builder args: (.*)$', text, re.M)
    flags = set(re.findall(r'(?<!\S)(--[a-z][a-z0-9-]+)', args.group(1))) if args else None
    placed = {}
    m = re.findall(r'^native ground: placed layers: (.*)$', text, re.M)
    if m:
        tot = re.search(r'\((\d+) nodes\)\s*$', m[-1])
        total = int(tot.group(1)) if tot else None
        for k, v, n in re.findall(r'(\w+) ([0-9.]+)% of (\d+) nodes', m[-1]):
            placed[k] = (float(v), int(n), total)
    tags = {}
    m = re.findall(r'^countryside pieces by tag: (.*)$', text, re.M)
    if m:
        for part in m[-1].split(', '):
            k, _, v = part.rpartition(' ')
            if v.isdigit():
                tags[k] = int(v)
    kits = re.findall(r'^road kits: (\d+) pieces placed', text, re.M)
    puddles = re.findall(r'^road kit: (\d+) puddles', text, re.M)
    cover = re.findall(r'^native ground: coverage (.*)$', text, re.M)
    cov = {k: float(v) for k, v in re.findall(r'(\w+) ([0-9.]+)%', cover[-1])} if cover else {}
    return dict(flags=flags, placed=placed, tags=tags, kits=int(kits[-1]) if kits else None,
                puddles=int(puddles[-1]) if puddles else None, cover=cov, has_placed_line=bool(placed))


def judge(p):
    rows = []
    for sw, what, kind, key, floor, why in CHECKS:
        if p['flags'] is None or sw not in p['flags']:
            continue
        val, state, note = None, 'UNKNOWN', ''
        if kind == 'placed':
            if key in p['placed']:
                v, n, total = p['placed'][key]
                val = v
                if total and n < total:
                    note = (f'{n} of {total} nodes reported (the rest had none of it -- sea, no ways, no palette -- or came from the build '
                            f'cache before the placed-layers line)')
                    state = 'PASS' if v >= floor else 'UNKNOWN'   # (a partial sum under-counts: reaching the floor proves it)
                else:
                    state = 'PASS' if v >= floor else 'FAIL'
            elif p['has_placed_line']:
                val, state = 0.0, 'FAIL'
                note = 'the switch is on but the layer is not in the placed-layers line (no node painted it)'
            elif key in p['cover']:
                val = p['cover'][key]
                note = 'from the 0.1 % coverage line (a log before the placed-layers line)'
                state = 'FAIL' if val == 0.0 else ('PASS' if val >= floor else 'UNKNOWN')
            else:
                note = 'no line reports it (a log before the placed-layers line)'
        elif kind == 'ceiling':
            if key in p['placed']:
                val = p['placed'][key][0]
                state = 'PASS' if val <= floor else 'FAIL'
            else:
                note = 'no way_flora in the placed-layers line (a log before it, or no side masks)'
        elif kind == 'tag':
            if p['tags']:
                val = sum(v for k, v in p['tags'].items() if (key is None and 'fence' in k) or k == key)
                state = 'PASS' if val >= floor else 'FAIL'
            else:
                note = 'no "countryside pieces by tag" line (a log before it)'
        elif kind == 'kits':
            val = p['kits']
            state = 'UNKNOWN' if val is None else ('PASS' if val >= floor else 'FAIL')
        elif kind == 'puddles':
            val = p['puddles']
            state = 'UNKNOWN' if val is None else ('PASS' if val >= floor else 'FAIL')
        rows.append(dict(switch=sw, what=what, state=state, value=val, floor=floor, unit='%' if kind in ('placed', 'ceiling') else 'pieces',
                         note=note, why=why))
    return rows


def world_checks(text, flags, known=None):
    """--world: B5 and B11 on the written world. Rows as judge()'s."""
    import os
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, os.path.join(here, 'checks'))
    sys.path.insert(0, here)
    m = re.search(r'^builder args: (.+?) (cwe_\S+)(?: |$)', text, re.M)
    rows = []
    if not m or not os.path.isdir(m.group(1)):
        return [dict(switch='--world', what='written world', state='UNKNOWN', value=None, floor=0, unit='', note='module dir not found',
                     why='')]
    M, scene = m.group(1), m.group(2)
    lines = []
    if '--flora-fine-dry' in flags:
        import flora_fine_water
        bad = flora_fine_water.run(M, scene, max_trees=0, out=lines.append)
        v = next((l for l in lines if 'flora over fine water' in l), '')
        rows.append(dict(switch='--flora-fine-dry', what='B5 trees over fine water', state='FAIL' if bad else 'PASS', value=None,
                         floor=0, unit='', note=v.strip()[:160], why='no tree on fine ground under the sea or drawn water'))
    import footprint_gap
    lines = []
    bad = footprint_gap.run(M, scene, max_gap=1.0, known=known, out=lines.append)
    v = next((l for l in lines if l.startswith('footprint gap:')), '')
    rows.append(dict(switch='(always)', what='B11 footprint gap', state='FAIL' if bad else 'PASS', value=None, floor=1.0, unit='',
                     note=v.strip()[:200], why='every root the builder places stands on the ground the game draws (or is supported)'))
    return rows


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return 2
    try:
        text = open(sys.argv[1], encoding='utf-8', errors='replace').read()
    except OSError as e:
        print(f'placed_gate: cannot read {sys.argv[1]}: {e}')
        return 2
    p = parse(text)
    if p['flags'] is None:
        print('placed_gate: no "builder args:" line')
        return 2
    rows = judge(p)
    if '--world' in sys.argv:
        kn = sys.argv[sys.argv.index('--b11-known') + 1] if '--b11-known' in sys.argv else None
        rows += world_checks(text, p['flags'], kn)
    for r in rows:
        v = '-' if r['value'] is None else (f"{r['value']:.4f} %" if r['unit'] == '%' else f"{r['value']}")
        if r['switch'] in ('--flora-fine-dry', '(always)', '--world'):
            print(f"{r['state']:7s} {r['switch']:22s} {r['what']:28s} {r['note']}")
            continue
        print(f"{r['state']:7s} {r['switch']:22s} {r['what']:28s} {v:>12s} ({'ceiling' if r['what'] == 'flora on the ways' else 'floor'} {r['floor']}{' %' if r['unit'] == '%' else ''})"
              + (f"  -- {r['note']}" if r['note'] else ''))
    fails = [r for r in rows if r['state'] == 'FAIL']
    unk = [r for r in rows if r['state'] == 'UNKNOWN']
    print(f'placed_gate: {"FAIL" if fails else "PASS"} -- {len(rows)} checks, {len(fails)} fail, {len(unk)} unknown')
    if '--json' in sys.argv:
        with open(sys.argv[sys.argv.index('--json') + 1], 'w', encoding='utf-8') as fh:
            json.dump(rows, fh, indent=1)
    return 1 if fails else 0


if __name__ == '__main__':
    sys.exit(main())
