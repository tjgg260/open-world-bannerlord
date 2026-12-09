"""A bigger world beside today's one (BIGGER_MAP_PLAN step 3; switchable, offline).

Takes the two command lines that build today's world -- the heights (build_stitched_world.py) and the scene
(build_native_scene.py) -- and writes the same pair for a world k times wider (default 1.5x; mountains only wider:
--vscale is kept), under new names so nothing of today's world is touched:

    cells:  --scale x k,  --cells-dir <dir>_x15,  --tiles-file battle_tiles_naval_x15.tsv
    scene:  <scene>_x15,  the same --cells-dir / --tiles-file,  --node-size x k (same node count),
            --verts 2^level+1 for the height level asked (default 9: 9.5 m at 4,884 m nodes), --weight-level

Every flag in metres stays as it is (spacings, blends, radii: settlements and roads keep their real size; only the
land between them grows). The output is a PowerShell script to run under the build lock, then the game picks the new
world with world_scene.txt (LivingWorld.ResolveScene):

    run_autotest.ps1 ... -RunFiles "world_scene.txt=cwe_naval_x15"     (one run)
    echo cwe_naval_x15 > <module>\\world_scene.txt                    (every run; delete the file to go back)

    python -I tools/world/bigmap/scaled_world.py --cells-cmd cells.txt --scene-cmd scene.txt [--scale 1.5] --out build_x15.ps1

cells.txt / scene.txt: the command lines as run (one line each; "python -I tools\\world\\..." and its arguments).
--check prints the derived pair and terrain_budget.py's projection for it, and writes nothing.
"""
import argparse
import os
import re
import shlex
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
WORLD = os.path.dirname(HERE)


def split(cmd):
    return shlex.split(cmd.strip(), posix=False)


def tag(scale):
    return 'x' + f'{scale:g}'.replace('.', '')


def get(args, flag, default=None):
    return args[args.index(flag) + 1] if flag in args else default


def put(args, flag, value):
    if flag in args:
        args[args.index(flag) + 1] = value
    else:
        args += [flag, value]


def script_index(args, name):
    for i, x in enumerate(args):
        if x.replace('\\', '/').endswith(name):
            return i
    raise SystemExit(f'not a {name} command line: {" ".join(args)}')


def scaled_cells(cmd, k, suffix):
    a = split(cmd)
    s = script_index(a, 'build_stitched_world.py')
    head, args = a[:s + 1], a[s + 1:]
    scale = float(get(args, '--scale', '10'))
    put(args, '--scale', f'{scale * k:g}')
    cells = get(args, '--cells-dir', 'cells_naval' if '--naval' in args else 'cells')
    put(args, '--cells-dir', f'{cells}_{suffix}')
    tiles = get(args, '--tiles-file', 'battle_tiles_naval.tsv' if '--naval' in args else 'battle_tiles.tsv')
    root, ext = os.path.splitext(tiles)
    if '--tiles' in args or '--tiles-only' in args:
        put(args, '--tiles-file', f'{root}_{suffix}{ext}')
    return head + args, dict(scale=scale, cells=f'{cells}_{suffix}', tiles=f'{root}_{suffix}{ext}')


def scene_node_size(module, scene):
    xs = os.path.join(module, 'SceneObj', scene, 'scene.xscene')
    m = None
    with open(xs, encoding='utf-8', errors='replace') as fh:   # (the terrain element follows the entities: read on to it)
        for line in fh:
            if '<terrain ' in line:
                m = re.search(r'<terrain [^>]*node_dimension_x="(\d+)"[^>]*node_size="([\d.]+)"', line)
                break
    if not m:
        raise SystemExit(f'{xs}: no terrain element')
    return int(m.group(1)), float(m.group(2))


def scaled_scene(cmd, k, suffix, cells, level, weight_level):
    a = split(cmd)
    s = script_index(a, 'build_native_scene.py')
    head, args = a[:s + 1], a[s + 1:]
    module, scene = args[0].strip('"'), args[1]
    nodes0, size0 = scene_node_size(module, scene)
    nodes = int(get(args, '--nodes', str(nodes0)))
    size = float(get(args, '--node-size', f'{size0:g}'))
    args[1] = f'{scene}_{suffix}'
    put(args, '--nodes', str(nodes))
    put(args, '--node-size', f'{size * k:g}')
    put(args, '--verts', str(2 ** level + 1))
    put(args, '--weight-level', str(weight_level))
    put(args, '--cells-dir', cells['cells'])
    # The centre of the terrain: half the (new) map side.
    if '--center-x' in args or '--center-y' in args:
        put(args, '--center-x', f'{nodes * size * k / 2:g}')
        put(args, '--center-y', f'{nodes * size * k / 2:g}')
    # Tiles files: the one the cells build writes is renamed with it; any other (a pilot subset) is a scaled copy.
    tiles_copies = []
    for flag in ('--tiles-file', '--ground-tiles-file'):
        name = get(args, flag)
        if name is None:
            continue
        root, ext = os.path.splitext(name)
        new = f'{root}_{suffix}{ext}'
        put(args, flag, new)
        if new != cells['tiles'] and (name, new) not in tiles_copies:
            tiles_copies.append((name, new))
    # World positions (metres) of hand-placed assets: name,x,y,yaw;...
    if '--custom-assets' in args:
        items = []
        for it in get(args, '--custom-assets').strip('"').split(';'):
            f = it.split(',')
            if len(f) >= 3:
                f[1], f[2] = f'{float(f[1]) * k:g}', f'{float(f[2]) * k:g}'
            items.append(','.join(f))
        put(args, '--custom-assets', '"' + ';'.join(items) + '"')
    # Whole-map instance budgets: by area.
    for flag in ('--near-flora-budget', '--far-flora-budget'):
        if flag in args:
            put(args, flag, str(int(round(float(get(args, flag)) * k * k))))
    return head + args, dict(module=module, scene=scene, new=f'{scene}_{suffix}', nodes=nodes, size=size * k,
                             spacing=size * k / 2 ** level, tiles_copies=tiles_copies)


def scale_tiles(module, src, dst, k):
    """A tiles file at k times the map: centre x, y scaled; angle, scene and its window kept."""
    out = []
    with open(os.path.join(module, src), encoding='utf-8') as fh:
        for line in fh:
            f = line.rstrip('\n').split('\t')
            if len(f) >= 2 and f[0] and not f[0].startswith('#'):
                f[0], f[1] = f'{float(f[0]) * k:.1f}', f'{float(f[1]) * k:.1f}'
            out.append('\t'.join(f))
    with open(os.path.join(module, dst), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(out) + '\n')
    return len(out)


def scaled_after(cmd, scene, new, cells_old, cells_new):
    """One of the after-build steps (stream_settlements, siege_layer, ...) on the new scene."""
    a = split(cmd)
    return [new if x == scene else cells_new if x == cells_old else x for x in a]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--cells-cmd', required=True, help='file with the cells command line as run')
    ap.add_argument('--scene-cmd', required=True, help='file with the scene command line as run')
    ap.add_argument('--scale', type=float, default=1.5, help='how much wider (default 1.5; mountains keep their height)')
    ap.add_argument('--level', type=int, default=9, help='height level per node (2^k+1 vertices; 9 = 9.5 m at 1.5x)')
    ap.add_argument('--weight-level', type=int, default=9)
    ap.add_argument('--sea-level', type=int, default=5, help='node_levels.py post-pass: open-sea nodes at this level (0 = none)')
    ap.add_argument('--after-cmds', default=None, help='file: the after-build steps, one command line each (scene and cells names replaced)')
    ap.add_argument('--wilderness-cmd', default=None, help='file: the wilderness sites command (run on a first build, then the scene is rebuilt)')
    ap.add_argument('--world-dir', default=WORLD, help='tools/world of the checkout the script runs from (default: this one)')
    ap.add_argument('--out', default=None, help='the build script to write (.ps1)')
    ap.add_argument('--check', action='store_true', help='print the pair and the budget, write nothing')
    a = ap.parse_args()
    suffix = tag(a.scale)
    with open(a.cells_cmd, encoding='utf-8') as fh:
        cells_cmd, cells = scaled_cells(fh.read(), a.scale, suffix)
    with open(a.scene_cmd, encoding='utf-8') as fh:
        scene_cmd, scene = scaled_scene(fh.read(), a.scale, suffix, cells, a.level, a.weight_level)
    post = []
    if a.sea_level:
        # (The scene command's own interpreter and working folder; no --out: the scene is lowered in place.)
        interp = scene_cmd[:script_index(scene_cmd, 'build_native_scene.py')]
        post = interp + [os.path.join('bigmap', 'node_levels.py'), f'"{os.path.join(scene["module"], "SceneObj", scene["new"])}"',
                         '--levels', f'sea={a.sea_level}']
    print(f'{a.scale:g}x: heights scale {cells["scale"]:g} -> {cells["scale"] * a.scale:g} m a map unit, cells {cells["cells"]}, '
          f'tiles {cells["tiles"]}; scene {scene["new"]}: {scene["nodes"]} x {scene["nodes"]} nodes of {scene["size"]:.0f} m '
          f'({scene["nodes"] * scene["size"] / 1000:.1f} km), heights every {scene["spacing"]:.1f} m')
    cells_old = cells['cells'][:-len(suffix) - 1]
    after = []
    if a.after_cmds:
        with open(a.after_cmds, encoding='utf-8') as fh:
            after = [scaled_after(ln, scene['scene'], scene['new'], cells_old, cells['cells']) for ln in fh if ln.strip() and not ln.startswith('#')]
    wild = None
    if a.wilderness_cmd:
        with open(a.wilderness_cmd, encoding='utf-8') as fh:
            wild = scaled_after(fh.read(), scene['scene'], scene['new'], cells_old, cells['cells'])
    for src, dst in scene['tiles_copies']:
        print(f'  tiles: {src} -> {dst} (centres x {a.scale:g})')
    print('  cells: ' + ' '.join(cells_cmd))
    print('  scene: ' + ' '.join(scene_cmd))
    if post:
        print('  after: ' + ' '.join(post))
    for c in after:
        print('  after: ' + ' '.join(c))
    if wild:
        print('  wilderness (then the scene again): ' + ' '.join(wild))
    if a.check:
        subprocess.call([sys.executable, '-I', os.path.join(WORLD, 'terrain_budget.py'), '--scene', os.path.join(scene['module'], 'SceneObj', scene['scene'], 'scene.xscene'), '--scale', f'{a.scale:g}',
                         '--nodes', str(scene['nodes']), '--levels', f'sea={a.sea_level},*={a.level}' if a.sea_level else f'*={a.level}',
                         '--weight-level', str(a.weight_level)])
        return
    if a.out:
        q = lambda xs: ' '.join(x if x.startswith('"') or ' ' not in x else f'"{x}"' for x in xs)
        for src, dst in scene['tiles_copies']:
            n = scale_tiles(scene['module'], src, dst, a.scale)
            print(f'wrote {dst} ({n} tiles)')
        step = lambda c, what: [q(c), f'if ($LASTEXITCODE -ne 0) {{ throw "{what} failed" }}']
        lines = [f'# {a.scale:g}x world beside {scene["scene"]} (tools/world/bigmap/scaled_world.py). Run under the build lock,',
                 '# from any folder (it runs in tools/world, as the original commands do).',
                 f'param([string]$World = "{a.world_dir}")', '$ErrorActionPreference = "Stop"', 'Push-Location $World', 'try {']
        lines += step(cells_cmd, 'cells build') + step(scene_cmd, 'scene build')
        if wild:
            lines += ['# Wilderness sites need the built roads and terrain: made now, then the scene again with them.']
            lines += step(wild, 'wilderness sites') + step(scene_cmd, 'scene rebuild')
        if post:
            lines += step(post, 'node levels')
        for c in after:
            # gate_scan exits 1 on a blocked gate: reported, not fatal.
            if any(x.endswith('gate_scan.py') for x in c):
                lines += [q(c), 'if ($LASTEXITCODE -ne 0) { Write-Output "gate_scan: a blocked gate (exit $LASTEXITCODE) -- see its report" }']
            else:
                lines += step(c, os.path.basename(next((x for x in c if x.endswith('.py')), 'step')))
        lines += ['} finally { Pop-Location }']
        lines += [f'Write-Output "built {scene["new"]}: switch with world_scene.txt={scene["new"]}"']
        with open(a.out, 'w', encoding='utf-8') as fh:
            fh.write('\n'.join(lines) + '\n')
        print(f'wrote {a.out}')


if __name__ == '__main__':
    main()
