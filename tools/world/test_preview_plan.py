"""preview_build.py --plan (R-132 M5), with stand-ins for the builder, stream_settlements and water_field: the plan's writes land in
<out>/<module folder> (the overlay) and none under Modules, the stream and field stages run in-process after the builder, and
plan_manifest.tsv lists each write with its stage and sha1 and each input read outside Modules. Run in a child process (the
preview's audit hook cannot be removed). The module folder named here does not exist under Modules, so nothing can land there.

  python -I test_preview_plan.py"""
import hashlib
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
MODULES = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
MOD_NAME = 'CalradiaWorldEngineM5PlanTest'
W = 'cwe_m5_test'
FAILS = []

CHILD = r'''
import os, sys, types, runpy
inp = os.environ['M5_INPUT']
b = types.ModuleType('build_native_scene')
def main():
    mod, scene = sys.argv[1], sys.argv[2]
    assert '--stop-after-plan' in sys.argv
    open(inp).read()                                                # an input outside Modules
    import shutil
    fd = os.path.join(mod, f'terrain_fine_{scene}')                # fine_heights.write: the folder cleared, then made again
    os.makedirs(fd, exist_ok=True)
    for n in ('0_0', '9_9'):
        open(os.path.join(fd, n + '.u16'), 'wb').write(b'old')
    shutil.rmtree(fd)
    assert not os.path.exists(os.path.join(fd, '9_9.u16')), 'a file in a cleared folder reads as gone'
    os.makedirs(fd)
    open(os.path.join(fd, '0_0.u16'), 'wb').write(b'new')
    open(os.path.join(mod, f'water_planes_{scene}.tsv'), 'w').write('p\t1.0\n')
    os.makedirs(os.path.join(mod, 'SceneObj', scene), exist_ok=True)
    for f in ('scene.xscene', 'scene.xscene.baked'):
        open(os.path.join(mod, 'SceneObj', scene, f), 'w').write('<scene>plan</scene>')
    print('builder: planned')
b.main = main
s = types.ModuleType('stream_settlements')
s.PLAN = [False]
def stream_out(text, scene, mod, tgt, **kw):
    assert s.PLAN[0] and text == '<scene>plan</scene>' and kw.get('pack') and kw.get('shell_keeps')
    os.makedirs(os.path.join(mod, 'StreamPacks', scene), exist_ok=True)
    open(os.path.join(mod, 'StreamPacks', scene, 'town_A.pack'), 'wb').write(b'pack')
    return '<scene>streamed</scene>'
s.stream_out = stream_out
f = types.ModuleType('water_field')
def fmain():
    a = sys.argv
    out = a[a.index('--out') + 1]
    assert os.path.exists(a[a.index('--build-log') + 1]) and '--dry-grow' in a
    open(os.path.join(out, f'water_field_{a[2]}.bin'), 'wb').write(b'field')
f.main = fmain
sys.modules.update({'build_native_scene': b, 'stream_settlements': s, 'water_field': f})
sys.argv = [sys.argv[1]] + sys.argv[2:]
runpy.run_path(sys.argv[0], run_name='__main__')
'''


def check(ok, what):
    print(('ok   ' if ok else 'FAIL ') + what)
    if not ok:
        FAILS.append(what)


def main():
    if os.path.exists(os.path.join(MODULES, MOD_NAME)):
        print(f'SKIP: {MOD_NAME} exists under Modules (this test needs a folder name nobody uses)')
        return 1
    tmp = tempfile.mkdtemp(prefix='m5_plan_')
    try:
        out = os.path.join(tmp, 'plan')
        inp = os.path.join(tmp, 'input.tsv')
        open(inp, 'w').write('x')
        child = os.path.join(tmp, 'child.py')
        open(child, 'w').write(CHILD)
        mod = os.path.join(MODULES, MOD_NAME)
        env = dict(os.environ, M5_INPUT=inp, CWE_PREVIEW_MIN_FREE_MB='100')
        r = subprocess.run([sys.executable, '-I', child, os.path.join(HERE, 'preview_build.py'), out, '--plan', '--stream', '--shell-keeps',
                            '--field', '--dry-grow|48', mod, W, '--nodes', '2', '--stop-after-plan'],
                           capture_output=True, text=True, env=env, cwd=HERE, timeout=120)
        if r.returncode == 2 and 'not starting' in r.stdout:
            print('SKIP: under 100 MB free (the preview will not start)')
            return 0
        check(r.returncode == 0, f'the plan runs (exit {r.returncode}){"" if r.returncode == 0 else ": " + (r.stdout + r.stderr)[-600:]}')
        check(not os.path.exists(mod), 'nothing landed under Modules')
        ov = os.path.join(out, MOD_NAME)
        for rel in (f'water_planes_{W}.tsv', f'SceneObj/{W}/scene.xscene', f'StreamPacks/{W}/town_A.pack', f'water_field_{W}.bin'):
            check(os.path.exists(os.path.join(ov, rel)), f'the overlay holds {rel}')
        fdo = os.path.join(ov, f'terrain_fine_{W}')
        check(os.path.exists(os.path.join(fdo, '0_0.u16')) and open(os.path.join(fdo, '0_0.u16'), 'rb').read() == b'new'
              and not os.path.exists(os.path.join(fdo, '9_9.u16')), 'a folder cleared with shutil.rmtree and made again holds only the new files')
        sc = open(os.path.join(ov, 'SceneObj', W, 'scene.xscene')).read() if os.path.exists(os.path.join(ov, 'SceneObj', W, 'scene.xscene')) else ''
        check(sc == '<scene>streamed</scene>', 'the stream stage replaced the plan scene with its cut')
        mp = os.path.join(out, 'plan_manifest.tsv')
        check(os.path.exists(mp) and os.path.exists(os.path.join(out, 'plan_build.log')), 'the manifest and the log are written')
        if os.path.exists(mp):
            rows = [l.split('\t') for l in open(mp, encoding='utf-8').read().splitlines() if not l.startswith('#')]
            heads = {l.split('\t')[0][2:]: l.split('\t', 1)[1] for l in open(mp, encoding='utf-8').read().splitlines() if l.startswith('# ') and '\t' in l}
            check(os.path.normcase(heads.get('overlay', '')) == os.path.normcase(ov) and heads.get('world') == W
                  and '--stop-after-plan' in heads.get('args', ''), 'the manifest names the module, overlay, world and args')
            w = {r_[2].replace(os.sep, '/'): r_ for r_ in rows if r_[0] == 'write'}
            check(w.get(f'water_planes_{W}.tsv', [None, ''])[1] == 'builder' and w.get(f'StreamPacks/{W}/town_A.pack', [None, ''])[1] == 'stream'
                  and w.get(f'water_field_{W}.bin', [None, ''])[1] == 'field', f'each write has its stage ({sorted((k, v[1]) for k, v in w.items())})')
            check(f'terrain_fine_{W}/0_0.u16' in w and f'terrain_fine_{W}/9_9.u16' not in w, 'the cleared file is not a write; the new one is')
            p = os.path.join(ov, 'StreamPacks', W, 'town_A.pack')
            check(f'StreamPacks/{W}/town_A.pack' in w and w[f'StreamPacks/{W}/town_A.pack'][4] == hashlib.sha1(open(p, 'rb').read()).hexdigest(),
                  "a write's sha1 is its file's")
            reads = [r_ for r_ in rows if r_[0] == 'read']
            check(any(os.path.normcase(r_[2]) == os.path.normcase(inp) and r_[1] == 'builder' for r_ in reads), "the builder's input is listed")
            check(not any(os.path.normcase(r_[2]).startswith(os.path.normcase(out)) for r_ in reads), 'no read inside the plan folder is an input')
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
    print(f'{"FAIL" if FAILS else "PASS"}: {len(FAILS)} failed')
    return 1 if FAILS else 0


if __name__ == '__main__':
    sys.exit(main())
