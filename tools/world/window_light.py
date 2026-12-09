"""A window world's own-settlement light files, from its parent world's (R-121 light; baked_gi, light_window).

A window build (build_native_scene.py on a few of the map's nodes, e.g. cwe_naval_rm89 = Sargot's 6 x 6 nodes of hw4) plays in
window-local metres: scene = map * scale - (cx0, cy0), from native_scene_map_<world>.txt. Window builds drop --prt-pilot, so
they carry no prt_data.bin: baked_gi then loads nothing ("baked GI ON: not loaded, no prt_data.bin"), the light window and
its tiles never start, and the whole slice is lit by the no-GI fallback. The parent's grid is native's own probes for the
pilot settlement in the parent's axes; a window of the same tree places that settlement at the same place less the origin, so
the window's grid is the parent's shifted by the origin, probe for probe (the cells' 2 m lattice stays aligned when the
origin is a whole number of cells, which the node size gives).

Writes into --out (default: the window's SceneObj folder):
- prt_data.bin: every variant of the parent's, its box and probe positions shifted;
- prt_window.bin: light_window's raw probes (prt_window.write), from the shifted grid;
- prt_pilot.txt: the parent's (its fallback probe is a cell index, not a place).
And sets gi_data_exists=false in the window's scene.xscene and its .baked copy (stream_settlements.py's source), as
prt_regrid.install does (2026-11-22: the first version did not, so rm89c, c2, c3 and w1 took 0.70 of their probe sky light).
Without it the engine loads the grid itself at scene load, with the xscene's own prt_multiplier (the template's 0.70) and
fallback probe, instead of BakedGi.cs loading it with prt_pilot.txt's (1.00, the open-sky corner). Only when --out is the
window's own scene folder; with another --out it says the scene is untouched. Run it BEFORE the world's first load: the
terrain shader cache is stamped with both files' length and write time, so a later edit costs a shader-cold load.
--check reads a window back and fails (exit 1) on any missing piece: a window build should end with it.
Refuses unless the pilot settlement's row in both native_settlements tables differs by exactly the origin in x and y and has
the same level offset (column 16): otherwise the window is not a shift of its parent there.

The two other light files a window needs come from the builder's own stages, which work in window-local metres as they are:
- prt_proxies_<world>.bin (light_tiles' geometry): python -I tools/baker/proxy_stage.py <module> <world> [--out FILE]
- prt_native_<world>.bin (light_native_probes): python -I tools/world/prt_native_stage.py <module> <world>
  (it reads this tool's prt_window.bin header and prt_pilot.txt, so run it after this one).

    python -I tools/world/window_light.py --module <Modules/CalradiaWorldEngineHybrid> --parent cwe_naval_hw4 --window cwe_naval_rm89
"""
import argparse
import os
import re
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import prt_regrid   # noqa: E402
import prt_window   # noqa: E402


def scene_map(module, world):
    """(scale, cx0, cy0) of native_scene_map_<world>.txt."""
    v = {}
    for line in open(os.path.join(module, f'native_scene_map_{world}.txt'), encoding='utf-8'):
        if '=' in line:
            k, x = line.strip().split('=', 1)
            v[k] = float(x)
    return v.get('scale', 0.0), v.get('cx0', 0.0), v.get('cy0', 0.0)


def settlement_row(module, world, sid):
    for line in open(os.path.join(module, f'native_settlements_{world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if f and f[0] == sid:
            return f
    return None


def pilot_settlement(scene_dir):
    for line in open(os.path.join(scene_dir, 'prt_pilot.txt'), encoding='utf-8'):
        if line.startswith('settlement '):
            return line.split()[1]
    return ''


def shifted(g, ox, oy):
    """A grid (prt_regrid.read) moved by (-ox, -oy): its box and its probes' stored positions."""
    out = dict(g)
    d = np.array([ox, oy, 0.0])
    out['min'] = np.asarray(g['min'], dtype=np.float64) - d
    out['max'] = np.asarray(g['max'], dtype=np.float64) - d
    pos = np.asarray(g['positions'], dtype=np.float64).copy()
    pos[..., 0] -= ox
    pos[..., 1] -= oy
    out['positions'] = pos
    return out


SCENE_FILES = ('scene.xscene', 'scene.xscene.baked')   # what the engine reads, and the builder's copy it is made from


def gi_off_file(path):
    """gi_data_exists=false in one scene file, the rest kept byte for byte. True when it had to be written."""
    with open(path, encoding='utf-8', newline='') as fh:
        text = fh.read()
    new = prt_regrid.gi_off(text)
    if new == text:
        return False
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(new)
    return True


def gi_state(path):
    """The gi_data_exists value in a scene file ('false', 'true'), or None when the property is not there."""
    with open(path, encoding='utf-8', newline='') as fh:
        m = re.search(r'<property name="gi_data_exists" value="([^"]*)"', fh.read())
    return m.group(1) if m else None


def check(module, window):
    """The faults of a built window's light; [] when it has all of it."""
    faults = []
    d = os.path.join(module, 'SceneObj', window)
    for f in ('prt_data.bin', 'prt_window.bin', 'prt_pilot.txt'):
        if not os.path.exists(os.path.join(d, f)):
            faults.append(f'{f} missing: baked_gi loads nothing')
    for f in SCENE_FILES:
        p = os.path.join(d, f)
        if not os.path.exists(p):
            if f == 'scene.xscene':
                faults.append(f'{f} missing')
            continue
        v = gi_state(p)
        if v != 'false':
            faults.append(f'{f}: gi_data_exists is {v or "not there"}, not false, so the engine loads the grid itself with the '
                          "template's prt_multiplier and fallback probe")
    for f in (f'prt_proxies_{window}.bin', f'prt_native_{window}.bin'):
        if not os.path.exists(os.path.join(module, f)):
            faults.append(f'{f} missing')
    return faults


def install(module, parent, window, out=None, pilot_id=None):
    """Returns the lines for the log. Raises ValueError when the window is not its parent shifted at the pilot settlement."""
    pdir = os.path.join(module, 'SceneObj', parent)
    out = out or os.path.join(module, 'SceneObj', window)
    os.makedirs(out, exist_ok=True)
    ps, pcx, pcy = scene_map(module, parent)
    ws, wcx, wcy = scene_map(module, window)
    if ps != ws:
        raise ValueError(f'scale {ps} (parent) vs {ws} (window)')
    ox, oy = wcx - pcx, wcy - pcy
    sid = pilot_id or pilot_settlement(pdir)
    pr, wr = settlement_row(module, parent, sid), settlement_row(module, window, sid)
    if pr is None or wr is None:
        raise ValueError(f'{sid} not in both native_settlements tables (parent {pr is not None}, window {wr is not None})')
    dx, dy = float(pr[2]) - float(wr[2]), float(pr[3]) - float(wr[3])
    if abs(dx - ox) > 0.01 or abs(dy - oy) > 0.01 or pr[15] != wr[15]:
        raise ValueError(f'{sid}: the window has it at ({wr[2]}, {wr[3]}) dz {wr[15]}, the parent at ({pr[2]}, {pr[3]}) dz {pr[15]}: '
                         f'a shift of ({dx:.3f}, {dy:.3f}), not the origin ({ox:.3f}, {oy:.3f}) with the same level')
    src = os.path.join(pdir, 'prt_data.bin')
    magic, _, variants = prt_regrid.table(open(src, 'rb').read())
    names = [n for n, _ in variants]
    # Names sharing one copy of the data in the parent (the same offset) share it here too: one read, one object.
    by_offset = {}
    grids = []
    for n, at in variants:
        if at not in by_offset:
            by_offset[at] = shifted(prt_regrid.read(src, n), ox, oy)
        grids.append(by_offset[at])
    spacing = np.asarray(grids[0]['spacing'], dtype=np.float64)
    cells = np.array([ox, oy]) / spacing[:2]
    if np.abs(cells - np.round(cells)).max() > 1e-6:
        raise ValueError(f'the origin ({ox}, {oy}) is not a whole number of {tuple(spacing[:2])} m cells: re-grid instead (prt_regrid.py --frame)')
    data = os.path.join(out, 'prt_data.bin')
    prt_regrid.write(data, magic, list(zip(names, grids)))
    lines = [f'{data}: {len(names)} variants of {src} shifted by ({-ox:.3f}, {-oy:.3f}); box {tuple(np.round(grids[0]["min"], 3))} .. '
             f'{tuple(np.round(grids[0]["max"], 3))}, {int(np.count_nonzero(grids[0]["active"]))} active probes ({os.path.getsize(data) / 1e6:.1f} MB)']
    lines.append(prt_window.write(grids[0], os.path.join(out, 'prt_window.bin')))
    with open(os.path.join(pdir, 'prt_pilot.txt'), encoding='utf-8') as fh:
        pilot = fh.read()
    with open(os.path.join(out, 'prt_pilot.txt'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(pilot)
    lines.append(f'{os.path.join(out, "prt_pilot.txt")}: the parent\'s ({sid})')
    if os.path.normcase(os.path.abspath(out)) == os.path.normcase(os.path.abspath(os.path.join(module, 'SceneObj', window))):
        for f in SCENE_FILES:
            p = os.path.join(out, f)
            if os.path.exists(p):
                lines.append(f'{p}: gi_data_exists false ({"set" if gi_off_file(p) else "already"})')
            elif f == 'scene.xscene':
                raise ValueError(f'{p} is not there: nothing to set gi_data_exists in')
    else:
        lines.append("the window's scene is NOT touched (--out is elsewhere): its scene.xscene needs gi_data_exists false")
    return lines


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True)
    ap.add_argument('--parent', help='the full-map world the window was cut from (e.g. cwe_naval_hw4)')
    ap.add_argument('--window', required=True, help='the window world (e.g. cwe_naval_rm89)')
    ap.add_argument('--check', action='store_true', help="only read the window's light back; exit 1 on any fault")
    ap.add_argument('--out', help="default: the window's SceneObj folder")
    ap.add_argument('--settlement', help="the pilot settlement (default: the parent's prt_pilot.txt)")
    a = ap.parse_args()
    if a.check:
        faults = check(a.module, a.window)
        for f in faults:
            print(f'window light: FAULT: {a.window}: {f}')
        if not faults:
            print(f'window light: {a.window}: all there (grid, pilot, proxies, store; gi_data_exists false in its scene)')
        return 1 if faults else 0
    if not a.parent:
        ap.error('--parent is required (or --check)')
    try:
        for line in install(a.module, a.parent, a.window, a.out, a.settlement):
            print(line)
    except ValueError as e:
        print(f'window light: REFUSED: {e}')
        return 1
    return 0


if __name__ == '__main__':
    sys.exit(main())
