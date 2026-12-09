"""--paint-node-keys (builder speed 11-26): native_ground.lgnode_digest keys a node on what of the land growth reaches it.

A change inside a node (or within LG_NODE_MARGIN of it, radii added) changes that node's digest; a change elsewhere does not.
Both frames count (map metres and window metres = map minus cx0, cy0). Elements without coordinates and scalars count for
every node, the islands raster by the node's own cells, the window's 'digest' not at all.
    python paint_node_keys_test.py
"""
import copy
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import native_ground as ng  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


CX0, CY0, NS = 10000.0, 20000.0, 1600.0
A = (CX0 + 0 * NS, CY0 + 0 * NS)          # node (0, 0), map metres
B = (CX0 + 3 * NS, CY0 + 3 * NS)          # node (3, 3), far from A
base = dict(cx0=CX0, cy0=CY0, sp=12.5, digest='window-abc', olives=True, verge_texel=True,
            pieces=[(A[0] + 100.0, A[1] + 100.0, 12.0), (B[0] + 100.0, B[1] + 100.0, 12.0)],            # map metres (x, y, r)
            ruins=[(A[0] + 300.0, A[1] + 300.0, 20.0, None, (1.0, 2.0)), (B[0] + 300.0, B[1] + 300.0, 20.0, None, None)],
            paths=[[(A[0] + 10.0, A[1] + 10.0), (A[0] + 900.0, A[1] + 50.0)], [(B[0] + 5.0, B[1] + 5.0), (B[0] + 50.0, B[1] + 900.0)]],
            woods=np.array([[100.0, 100.0], [3 * NS + 100.0, 3 * NS + 100.0]], np.float32),                # window metres
            islands=np.zeros((int(6 * NS / 4), int(6 * NS / 4)), bool), islands_step=4.0)
D = lambda cfg, n: ng.lgnode_digest(cfg, n[0], n[1], NS)
a0, b0 = D(base, A), D(base, B)
ng._LG_RUN_DIGEST.clear()

# the window digest alone changes nothing
c = copy.deepcopy(base)
c['digest'] = 'window-xyz'
check("the window's own digest is no input", D(c, A) == a0 and D(c, B) == b0)
# a piece inside B moves: B changes, A doesn't
c = copy.deepcopy(base)
c['pieces'][1] = (B[0] + 140.0, B[1] + 100.0, 12.0)
check('a piece moved in node B: B repaints, A does not', D(c, B) != b0 and D(c, A) == a0)
# a ruin's tree changes in A (a nested element)
c = copy.deepcopy(base)
c['ruins'][0] = (A[0] + 300.0, A[1] + 300.0, 20.0, (5.0, 6.0), (1.0, 2.0))
check("a ruin's own tree changed in A: A repaints, B does not", D(c, A) != a0 and D(c, B) == b0)
# a path through A changes one vertex
c = copy.deepcopy(base)
c['paths'][0][1] = (A[0] + 905.0, A[1] + 50.0)
check('a path in A moved: A repaints, B does not', D(c, A) != a0 and D(c, B) == b0)
# window-frame rows (woods): a tree in B's window cell
c = copy.deepcopy(base)
c['woods'] = base['woods'].copy()
c['woods'][1, 0] += 3.0
check('a tile tree (window metres) moved in B: B repaints, A does not', D(c, B) != b0 and D(c, A) == a0)
# an element just outside A but within the margin counts for A
c = copy.deepcopy(base)
c['pieces'] = base['pieces'] + [(A[0] + NS + ng.LG_NODE_MARGIN - 50.0, A[1] + 500.0, 5.0)]
check('a new piece within the margin past A\'s edge: A repaints', D(c, A) != a0)
c['pieces'] = base['pieces'] + [(A[0] + NS + ng.LG_NODE_MARGIN + 200.0, A[1] + 500.0, 5.0)]
check('a new piece well past the margin: A does not', D(c, A) == a0)
# a big radius reaches across
c['pieces'] = base['pieces'] + [(A[0] + NS + 600.0, A[1] + 500.0, 500.0)]
check("a piece whose radius reaches A: A repaints", D(c, A) != a0)
# islands raster: a cell in B
c = copy.deepcopy(base)
c['islands'] = base['islands'].copy()
c['islands'][int((3 * NS + 50) / 4), int((3 * NS + 50) / 4)] = True
check('an island cell in B: B repaints, A does not', D(c, B) != b0 and D(c, A) == a0)
# scalars and switches count for every node
c = copy.deepcopy(base)
c['olives'] = False
check('a scalar (olives off): every node repaints', D(c, A) != a0 and D(c, B) != b0)
c = copy.deepcopy(base)
c['new_switch'] = 3
check('a key the digest has never seen: every node repaints', D(c, A) != a0 and D(c, B) != b0)
# an element with no coordinates counts everywhere
c = copy.deepcopy(base)
c['pieces'] = base['pieces'] + ['a label']
check('an element without coordinates: every node repaints', D(c, A) != a0 and D(c, B) != b0)
# code_reach: the painter-reachable part of a module
import tempfile  # noqa: E402

MOD = '''import numpy as np
K = 3.0
UNUSED = 1


def helper(x):
    return x * K


def paint(a):
    return helper(a) + masks(a)


def masks(a):
    return a


def pieces(a):
    return a + UNUSED
'''
with tempfile.TemporaryDirectory() as td:
    p = os.path.join(td, 'mod_.py')

    def reach(text):
        open(p, 'w', encoding='utf-8').write(text)
        return ng.code_reach(p, ('paint', 'masks'))
    r0 = reach(MOD)
    check('code_reach: a builder-side function edited (pieces) leaves the key', reach(MOD.replace('return a + UNUSED', 'return a - UNUSED')) == r0)
    check('code_reach: a constant only builder-side code reads (UNUSED) leaves the key', reach(MOD.replace('UNUSED = 1', 'UNUSED = 2')) == r0)
    check('code_reach: a helper the painter calls edited changes it', reach(MOD.replace('return x * K', 'return x * K + 1')) != r0)
    check('code_reach: a constant the painter reads (K) changes it', reach(MOD.replace('K = 3.0', 'K = 4.0')) != r0)
    check('code_reach: a root edited changes it', reach(MOD.replace('    return a\n', '    return -a\n', 1)) != r0)
    open(os.path.join(td, 'side_.py'), 'w', encoding='utf-8').write('V = 1\n')
    r1 = reach(MOD.replace('def masks(a):\n', 'def masks(a):\n    import side_\n'))
    open(os.path.join(td, 'side_.py'), 'w', encoding='utf-8').write('V = 22  # (another size: file digests are memoised by size and mtime)\n')
    check('code_reach: a sibling module imported inside a reached function counts whole',
          reach(MOD.replace('def masks(a):\n', 'def masks(a):\n    import side_\n')) != r1)
# and the real file: its roots exist
lg_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'land_growth_build.py')
check('code_reach on land_growth_build.py: paint and masks found', len(ng.code_reach(lg_path, ('paint', 'masks'))) > 0)
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
