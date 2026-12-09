"""R-140: every native scene's authored navmesh, filtered as the builder bakes it (settlements.variant_filter at the
siege variant, then the raid-level keep): how many kept faces lie stacked on a face of another level mask, before and
after the raid fix. A scene listed here would stop the build (settlements._scene_nav raises on any stacked face).

  python -I raid_nav_census.py <SceneObj dir> [<SceneObj dir> ...] [--only prefix]

Read-only; about 1-3 s a scene (the navmesh is parsed in Python)."""
import argparse
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import nmg  # noqa: E402
import rnm  # noqa: E402
import settlements as stl  # noqa: E402


def census(scene_dir, variant=stl.SIEGE_VARIANT):
    """(faces, kept before the fix, stacked before, kept after, stacked after, raid bits) for one scene folder."""
    bits, _, _ = stl.scene_levels(os.path.join(scene_dir, 'scene.xscene'))
    nav = nmg.read(rnm.read(os.path.join(scene_dir, 'navmesh.bin')), prefixed=False)
    ok = stl.variant_filter(bits, variant)
    kept = [f for f in nav.faces if ok(f['ints'][4])] or nav.faces
    after = [f for f in kept if stl.raid_nav_keep(f['ints'][4], ok.raid)]
    return (len(nav.faces), len(kept), stl.stacked_alternatives(kept, nav.vertices), len(after),
            stl.stacked_alternatives(after, nav.vertices), ok.raid)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dirs', nargs='+')
    ap.add_argument('--only', default='')
    ap.add_argument('--settlements', default=None, help="a world's native_settlements_<w>.tsv: judge only the scenes it bakes "
                    '(column 9), as the builder reads them')
    a = ap.parse_args()
    want = None
    if a.settlements:
        want = {ln.split('\t')[8] for ln in open(a.settlements, encoding='utf-8') if len(ln.split('\t')) > 8}
    n = bad_before = bad_after = 0
    for d in a.dirs:
        for s in sorted(os.listdir(d)):
            p = os.path.join(d, s)
            if (want is not None and s not in want) or not s.startswith(a.only) or not os.path.exists(os.path.join(p, 'navmesh.bin')) or not os.path.exists(os.path.join(p, 'scene.xscene')):
                continue
            try:
                r = census(p)
            except Exception as e:  # a scene the readers do not take: named, not judged
                print(f'{s}\tunread\t{type(e).__name__}: {e}')
                continue
            n += 1
            bad_before += r[2] > 0
            bad_after += r[4] > 0
            if r[2] or r[4] or r[5][0]:
                print(f'{s}\tfaces {r[0]}\tkept {r[1]} stacked {r[2]}\t-> kept {r[3]} stacked {r[4]}\traid {r[5]}', flush=True)
    print(f'{n} scenes: {bad_before} with stacked faces before the raid fix, {bad_after} after')
    return 1 if bad_after else 0


if __name__ == '__main__':
    sys.exit(main())
