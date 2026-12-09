"""World binding gate (D067 follow-up, 11-26): fails when the side files the DLL will bind for a world are not that world's.

The DLL (WorldFiles.Pick) takes, in the RUNNING module (ModulePaths.Own): a test file named <prefix><ext> first, then
<prefix>_<world><ext> for world_scene.txt's world, else the ordinally first <prefix>*<ext> -- another world's, in a module
holding several (first-palette-file-wins, 11-09). This gate replays that rule offline and checks what it picks:
  - world_scene.txt names a world whose SceneObj folder exists in the data module (world_data.txt, else the module);
    with --scene it must be that one;
  - terrain_palettes / terrain_flora_masks / terrain_flora_palette: when the module has any, the pick is the world's own
    (no test file in front of it, no fallback to another world's);
  - the palettes file is for this world: its 'world nx ny size' line equals the xscene's terrain, every node has a
    'node' line, every palette a node names is in the file;
  - the palettes and flora masks are from the world's build: not older than its terrain.bin by more than STALE_S;
  - the running module opts in: node_cap.txt (nodes per axis over 16 crash without it) and terrain_weight_lists.txt (the
    ground draws at 1K lists without it) -- module-opt-in-files;
  - with --log (a run's cwe_log.txt): the loaders' lines name these files "named for the loaded world <world>", every
    node took its palette, the weight lists ran at the file's slices, NodeCapPatch at the cap, the world opened is <world>.
    python binding_gate.py --module <run module dir> [--scene S] [--log cwe_log.txt]
Exit 0 = PASS, 1 = FAIL (each failing check printed)."""
import argparse
import os
import re
import sys

STALE_S = 3600.0
PREFIXES = (('terrain_palettes', '.txt'), ('terrain_flora_masks', '.bin'), ('terrain_flora_palette', '.bin'),
            ('terrain_flora_palette', '.txt'))


def data_root(own):
    p = os.path.join(own, 'world_data.txt')
    if not os.path.exists(p):
        return own
    other = open(p, encoding='utf-8-sig').read().strip()
    return own if not other else os.path.normpath(os.path.join(own, '..', other))


def named_world(own, root):
    """world_scene.txt's world as WorldFiles.NamedWorld reads it (the module's copy first, then the data root's)."""
    for d in (own, root):
        p = os.path.join(d, 'world_scene.txt')
        if os.path.exists(p):
            name = open(p, encoding='utf-8-sig').read().strip()
            if name and os.path.isdir(os.path.join(root, 'SceneObj', name)):
                return name
    return None


def pick(own, prefix, ext, world):
    """(path or None, why) by WorldFiles.Pick's rule."""
    allf = sorted(f for f in os.listdir(own) if f.startswith(prefix) and f.endswith(ext) and os.path.isfile(os.path.join(own, f)))
    if not allf:
        return None, 'none in the module'
    if prefix + ext in allf:
        return prefix + ext, 'the test file'
    if world and f'{prefix}_{world}{ext}' in allf:
        return f'{prefix}_{world}{ext}', 'named for the loaded world'
    return allf[0], f'the first of {len(allf)} (ordinal)'


def terrain_dims(root, world):
    xs = os.path.join(root, 'SceneObj', world, 'scene.xscene')
    with open(xs, encoding='utf-8', errors='replace') as fh:
        head = fh.read(1 << 20)
    m = re.search(r'<terrain [^>]*>', head)
    if not m:
        with open(xs, encoding='utf-8', errors='replace') as fh:
            m = re.search(r'<terrain [^>]*>', fh.read())
    t = m.group(0)
    g = lambda k: re.search(k + r'="([-\d.]+)"', t).group(1)
    return int(g('node_dimension_x')), int(g('node_dimension_y')), float(g('node_size'))


def check_palettes(path, dims):
    """[failure strings] for a palettes file against the world's (nx, ny, size)."""
    bad = []
    lines = open(path, encoding='utf-8').read().splitlines()
    w = [l.split() for l in lines if l.startswith('world ')]
    if not w:
        return [f'{os.path.basename(path)}: no world line']
    nx, ny, size = int(w[0][1]), int(w[0][2]), float(w[0][3])
    if (nx, ny) != dims[:2] or abs(size - dims[2]) > 0.01:
        bad.append(f'{os.path.basename(path)}: world {nx}x{ny} of {size:g} m, the scene is {dims[0]}x{dims[1]} of {dims[2]:g} m')
    nodes = {(int(p[1]), int(p[2])): int(p[3]) for p in (l.split() for l in lines if l.startswith('node '))}
    missing = [(x, y) for x in range(dims[0]) for y in range(dims[1]) if (x, y) not in nodes]
    if missing:
        bad.append(f'{os.path.basename(path)}: {len(missing)} node(s) without a palette line, first {missing[:4]}')
    pals = {int(l.split()[1]) for l in lines if l.startswith('palette ')}
    unknown = sorted({p for p in nodes.values() if p not in pals})
    if unknown:
        bad.append(f'{os.path.basename(path)}: nodes name palette(s) {unknown[:6]} the file does not hold')
    return bad


def check_log(text, world, files, cap, lists):
    """[failure strings] for a run's cwe_log against the world and the files the gate expects bound."""
    bad = []
    m = re.search(r'living world: opened (\S+)', text)
    if not m:
        bad.append('log: no "living world: opened" line (the run did not open a world)')
    elif m.group(1) != world:
        bad.append(f'log: the run opened {m.group(1)}, the module binds {world}')
    for label, prefix in (('terrain palettes', 'terrain_palettes'), ('terrain flora masks', 'terrain_flora_masks')):
        want = files.get(prefix)
        lines = re.findall(re.escape(label) + r': (\S+) -- (.*)', text)
        if want is None:
            continue
        if not lines:
            bad.append(f'log: no "{label}: <file> --" line (the loader did not pick {want})')
            continue
        got, why = lines[-1]
        if got != want or 'named for the loaded world ' + world not in why:
            bad.append(f'log: {label} bound {got} ({why.strip()}), not {want} named for {world}')
    if files.get('terrain_palettes'):
        m = re.findall(r'terrain palettes: (\d+) nodes took their palettes, (\d+) didn\'t', text)
        if not m:
            bad.append('log: no "nodes took their palettes" line (the palettes never armed on the nodes)')
        elif int(m[-1][1]) != 0:
            bad.append(f'log: {m[-1][1]} node(s) did not take their palettes ({m[-1][0]} did)')
    if lists:
        m = re.findall(r'terrain weight lists at (\d+) slices', text)
        if not m or int(m[-1]) != lists:
            bad.append(f'log: terrain weight lists {"not patched" if not m else "at " + m[-1]}, the module asks {lists}')
    if cap:
        m = re.findall(r'NodeCapPatch \(terrain nodes per axis\): (\d+)x(\d+) nodes', text)
        if not m or int(m[-1][0]) != cap:
            bad.append(f'log: NodeCapPatch {"not applied" if not m else "at " + m[-1][0]}, node_cap.txt asks {cap}')
    return bad


def gate(own, scene=None, log_text=None):
    """(failures, notes) for the running module own."""
    bad, notes = [], []
    root = data_root(own)
    world = named_world(own, root)
    if world is None:
        return ['world_scene.txt names no world with a SceneObj folder (in the module or its data module)'], notes
    notes.append(f'world {world} (data {os.path.basename(root)})')
    if scene and scene != world:
        bad.append(f'world_scene.txt names {world}, the gate was asked for {scene}')
    files = {}
    for prefix, ext in PREFIXES:
        got, why = pick(own, prefix, ext, world)
        if got is None:
            continue
        files.setdefault(prefix, got)
        if why != 'named for the loaded world':
            bad.append(f'{prefix}*{ext}: the DLL would bind {got} ({why}), not {prefix}_{world}{ext}')
        else:
            notes.append(f'{got} bound')
    tb_ = os.path.join(root, 'SceneObj', world, 'terrain.bin')
    pal = files.get('terrain_palettes')
    if pal and pal == f'terrain_palettes_{world}.txt':
        try:
            bad += check_palettes(os.path.join(own, pal), terrain_dims(root, world))
        except (OSError, AttributeError) as e:
            bad.append(f'{pal}: could not check against the scene ({e})')
    if os.path.exists(tb_):
        t_ = os.path.getmtime(tb_)
        for prefix in ('terrain_palettes', 'terrain_flora_masks'):
            f = files.get(prefix)
            if f and f.startswith(prefix + '_' + world) and os.path.getmtime(os.path.join(own, f)) < t_ - STALE_S:
                bad.append(f'{f}: {(t_ - os.path.getmtime(os.path.join(own, f))) / 3600:.1f} h older than {world}\'s terrain.bin '
                           '(an earlier build\'s)')
    nx = terrain_dims(root, world)[0] if os.path.exists(os.path.join(root, 'SceneObj', world, 'scene.xscene')) else 0
    cap = lists = None
    p = os.path.join(own, 'node_cap.txt')
    if os.path.exists(p):
        cap = int(open(p, encoding='utf-8-sig').read().split()[0])
    elif nx > 16:
        bad.append(f'node_cap.txt missing in the running module: {world} has {nx} nodes a side (over 16 crashes on load)')
    p = os.path.join(own, 'terrain_weight_lists.txt')
    if os.path.exists(p):
        lists = int(open(p, encoding='utf-8-sig').read().split()[0])
    elif pal:
        bad.append('terrain_weight_lists.txt missing in the running module (the ground draws at 1K lists)')
    if log_text is not None:
        bad += check_log(log_text, world, files, cap, lists)
    return bad, notes


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--module', required=True, help='the running module folder (ModulePaths.Own)')
    ap.add_argument('--scene', help='the world the run is for (must be world_scene.txt\'s)')
    ap.add_argument('--log', help="a run's cwe_log.txt: its loader lines must name the world's files")
    a = ap.parse_args(argv)
    text = open(a.log, encoding='utf-8', errors='replace').read() if a.log else None
    bad, notes = gate(a.module, a.scene, text)
    for n in notes:
        print('  ' + n)
    for b in bad:
        print('FAIL  ' + b)
    print('BINDING GATE PASS' if not bad else f'BINDING GATE FAIL ({len(bad)})')
    return 0 if not bad else 1


if __name__ == '__main__':
    sys.exit(main())
