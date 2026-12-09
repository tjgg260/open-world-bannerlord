"""binding_gate.py on synthetic modules: the DLL's pick rule, the palettes file against the scene, stale files, the opt-in
files and a run log's loader lines.    python binding_gate_test.py"""
import os
import shutil
import sys
import tempfile
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import binding_gate as bg  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


def module(td, worlds=('w_a', 'w_b'), scene='w_b', nodes=2, size=1628.0, cap=True, lists=True):
    own = os.path.join(td, 'Mod')
    shutil.rmtree(own, ignore_errors=True)
    os.makedirs(own)
    for w in worlds:
        os.makedirs(os.path.join(own, 'SceneObj', w))
        open(os.path.join(own, 'SceneObj', w, 'scene.xscene'), 'w').write(
            f'<scene><terrain node_dimension_x="{nodes}" node_dimension_y="{nodes}" node_size="{size}" /></scene>')
        open(os.path.join(own, 'SceneObj', w, 'terrain.bin'), 'wb').write(b'x')
        pal = [f'world {nodes} {nodes} {size:g}', 'palette 1 - -'] + [f'node {x} {y} 1' for x in range(nodes) for y in range(nodes)]
        open(os.path.join(own, f'terrain_palettes_{w}.txt'), 'w').write('\n'.join(pal) + '\n')
        open(os.path.join(own, f'terrain_flora_masks_{w}.bin'), 'wb').write(b'm')
    open(os.path.join(own, 'world_scene.txt'), 'w').write(scene)
    if cap:
        open(os.path.join(own, 'node_cap.txt'), 'w').write('32')
    if lists:
        open(os.path.join(own, 'terrain_weight_lists.txt'), 'w').write('2048')
    return own


GOOD_LOG = '''code patch: terrain weight lists at 2048 slices a list
terrain palettes: terrain_palettes_w_b.txt -- named for the loaded world w_b (world_scene.txt), of 2 in the module
terrain flora masks: terrain_flora_masks_w_b.bin -- named for the loaded world w_b (world_scene.txt), of 2 in the module
  ok  NodeCapPatch (terrain nodes per axis): 32x32 nodes
living world: opened w_b from the campaign at map
terrain palettes: 4 nodes took their palettes, 0 didn't
'''

with tempfile.TemporaryDirectory() as td:
    own = module(td)
    bad, _ = bg.gate(own, 'w_b', GOOD_LOG)
    check('the second of two worlds, its own files, a good log: PASS', not bad, '; '.join(bad))
    bad, _ = bg.gate(own, 'w_a')
    check('asked for another world than world_scene.txt: FAIL', any('names w_b' in b for b in bad))
    os.remove(os.path.join(own, 'terrain_palettes_w_b.txt'))
    bad, _ = bg.gate(own, 'w_b')
    check("the world's palettes missing: the DLL would take the first world's: FAIL",
          any('terrain_palettes_w_a.txt' in b and 'ordinal' in b for b in bad), '; '.join(bad))
    own = module(td)
    open(os.path.join(own, 'terrain_flora_masks.bin'), 'wb').write(b't')
    bad, _ = bg.gate(own, 'w_b')
    check('a test file in front of the world\'s masks: FAIL', any('the test file' in b for b in bad))
    own = module(td)
    open(os.path.join(own, 'terrain_palettes_w_b.txt'), 'w').write('world 3 3 1628\npalette 1 -\nnode 0 0 1\nnode 0 1 7\n')
    bad, _ = bg.gate(own, 'w_b')
    check("a palettes file for another size: FAIL (dims, missing nodes, unknown palette)",
          any('world 3x3' in b for b in bad) and any('without a palette line' in b for b in bad) and any('[7]' in b for b in bad),
          '; '.join(bad))
    own = module(td)
    p = os.path.join(own, 'terrain_flora_masks_w_b.bin')
    old = time.time() - 3 * 3600
    os.utime(p, (old, old))
    bad, _ = bg.gate(own, 'w_b')
    check("flora masks 3 h older than the terrain.bin: FAIL", any('older than' in b for b in bad), '; '.join(bad))
    own = module(td, nodes=32, cap=False, lists=False)
    bad, _ = bg.gate(own, 'w_b')
    check('a 32-node world without node_cap.txt or terrain_weight_lists.txt: FAIL both',
          any('node_cap.txt' in b for b in bad) and any('terrain_weight_lists.txt' in b for b in bad), '; '.join(bad))
    own = module(td)
    for name, log, want in (
            ('the log bound the first world\'s palettes', GOOD_LOG.replace(
                'terrain palettes: terrain_palettes_w_b.txt -- named for the loaded world w_b',
                'terrain palettes: terrain_palettes_w_a.txt -- none named for the loaded world w_b'), 'bound terrain_palettes_w_a.txt'),
            ('the log opened another world', GOOD_LOG.replace('opened w_b', 'opened w_a'), 'opened w_a'),
            ('a node did not take its palette', GOOD_LOG.replace("4 nodes took their palettes, 0 didn't", "3 nodes took their palettes, 1 didn't"), 'did not take'),
            ('weight lists at 1024', GOOD_LOG.replace('at 2048 slices', 'at 1024 slices'), 'weight lists at 1024'),
            ('no NodeCapPatch line', GOOD_LOG.replace('NodeCapPatch', 'Other'), 'NodeCapPatch not applied'),
            ('no flora masks line', '\n'.join(l for l in GOOD_LOG.splitlines() if 'flora masks' not in l), 'no "terrain flora masks')):
        bad, _ = bg.gate(own, 'w_b', log)
        check(f'log: {name}: FAIL', any(want in b for b in bad), '; '.join(bad))
    own = module(td)
    os.remove(os.path.join(own, 'world_scene.txt'))
    bad, _ = bg.gate(own)
    check('no world_scene.txt: FAIL', bad and 'names no world' in bad[0])
    # a module reading its world from another (world_data.txt)
    data = module(td)
    run = os.path.join(td, 'Run')
    os.makedirs(run)
    open(os.path.join(run, 'world_data.txt'), 'w').write('Mod')
    open(os.path.join(run, 'node_cap.txt'), 'w').write('32')
    open(os.path.join(run, 'terrain_weight_lists.txt'), 'w').write('2048')
    for f in ('terrain_palettes_w_b.txt', 'terrain_flora_masks_w_b.bin'):
        shutil.copy2(os.path.join(data, f), os.path.join(run, f))
    bad, notes = bg.gate(run, 'w_b')
    check('a run module with world_data.txt: world from the data module, files its own: PASS', not bad and 'data Mod' in notes[0],
          '; '.join(bad + notes))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
