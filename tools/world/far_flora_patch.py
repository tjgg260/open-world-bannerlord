"""A copy of a built world's scene.xscene with its far-view flora (trees and shrubs, view > 300 m) at another density, for
a load test without a rebuild (the coordinator's flora plan, 2026-10-26, step 4a).

The builder's far-flora budget (--far-flora-budget, 0.45 M) scales every far-view mesh density in the scene's <layers>
by sqrt(budget / native instances) (native_ground.fit_flora: x0.114 on build 47-48); instances go with density^2. This
multiplies those densities by FACTOR again, in a copy: x2 is a 1.8 M budget (x0.227 of native density). The near-tree
clones (cwe_near_*, already native density, streamed by FloraStream) and the short-view grass are left as they are.

  python -I far_flora_patch.py <scene.xscene> <out.xscene> [factor=2] [modules dir] [--trees-only [--other F]]
--trees-only scales only the tree-flagged far-view kinds (they alone ignore the flora rect, so only they stand over the whole
map); --other F scales the rest (small rocks, leaf litter: placed only near the camera) by F, e.g. 4.4 to undo build 59's
x0.227 on them. The world as --far-budget-trees would build it, without a rebuild.
(the game's Modules folder is found from the scene's path, Modules/<module>/SceneObj/<scene>/scene.xscene; give it for a
copy kept elsewhere -- without the flora kinds nothing is doubled, and the script stops)
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'navmesh')]
import ground_stats as gs  # noqa: E402


def patch(xs, modules, factor, trees_only=False, other=1.0):
    fk = gs.flora_kinds(modules)
    i0, i1 = xs.find('<layers'), xs.find('</layers>')
    n = [0, 0]

    def sc(m):
        name = m.group(2)
        f = fk.get(name)
        if name.startswith('cwe_near_') or not f or f['vd'] <= 300:
            return m.group(0)
        k = factor if (f['tree'] or not trees_only) else other
        n[0] += 1
        n[1] += float(m.group(3))
        return f'{m.group(1)}{float(m.group(3)) * k:.3f}'
    out = xs[:i0] + re.sub(r'(<mesh name="([^"]+)"[^>]*?density=")([-\d.]+)', sc, xs[i0:i1]) + xs[i1:]
    return out, n[0]


def main():
    args = sys.argv[1:]
    trees_only = '--trees-only' in args
    other = 1.0
    if '--other' in args:
        other = float(args[args.index('--other') + 1])
        del args[args.index('--other'):args.index('--other') + 2]
    args = [a for a in args if a != '--trees-only']
    src, dst = args[0], args[1]
    factor = float(args[2]) if len(args) > 2 else 2.0
    modules = args[3] if len(args) > 3 else os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(src)))))
    xs = open(src, encoding='utf-8').read()
    out, n = patch(xs, modules, factor, trees_only, other)
    if n == 0:
        sys.exit(f'far_flora_patch: no far-view densities found (flora kinds read from {modules}): nothing written')
    with open(dst, 'w', encoding='utf-8', newline='') as fh:
        fh.write(out)
    print(f'{dst}: {n} far-view mesh densities x{factor:g} (instances x{factor * factor:g})' + (f', tree-flagged only; the rest x{other:g}' if trees_only else '') +
          '; near-tree clones and grass unchanged')


if __name__ == '__main__':
    main()
