"""Offline test of dry_draw_pair_check.py on made-up arms over a real window field (S5, 2026-11-30).
The off arm's shots are sea everywhere; the on arm's show ground on the field's DRY cells (good), or nothing changed (bad),
or a changed control (bad). python -I tools/water/dry_draw_pair_check_test.py <module dir> <scene>"""
import os
import subprocess
import sys
import tempfile

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'world'))
import dry_draw_pair_check as pc  # noqa: E402
import water_field as wf  # noqa: E402

mod, scene = sys.argv[1], sys.argv[2]
rd = wf.Reader(open(os.path.join(mod, f'water_field_{scene}.bin'), 'rb').read())
W, H = 480, 300
SPOTS = {'dry_v6_3': (330, 4288, -89.5), 'dry_hm3': (1141, 7969, -89.5), 'mareiven': (2434, 9034, -89.5), 'ctl_coast': (3382, 2425, -89.5)}
LOGS = {
    'off': "water dry draw: probe only (water_dry_probe_only=1)\nwater create hook: ARMED on the device's CreatePixelShader\n"
           "water create hook: probe -- CreatePixelShader 42516 B DXBC dbe0b82cd5b4a80a83e2597040114041 sig 'SV_POSITION0,COLOR1,COLOR2,SV_ClipDistance0,SV_IsFrontFace0', loading screen UP\n"
           "water field: water_field_x.bin published (900 KB, 12 full tiles); cave A ok\n",
    'on': "water dry draw: on, reach 2500 m, window 8192 m at 8 m; pack targets '42516:dbe0b82cd5b4a80a83e2597040114041'\n"
          "water create hook: HIT -- failed CreatePixelShader once\nwater shader hook: our water compiled (main_ps)\n"
          "water dry draw: mask 1 bound round (330,4288); slot 4 holds it: True\n",
    'stale': "water dry draw: on, reach 2500 m, window 8192 m at 8 m; pack targets '42516:dbe0b82cd5b4a80a83e2597040114041'\n",
}


def arm(root, name, log, dry_value, ctl_bump=0.0):
    d = os.path.join(root, name)
    os.makedirs(d)
    open(os.path.join(d, 'cwe_log.txt'), 'w', encoding='utf-8').write(LOGS[log])
    rng = np.random.default_rng(len(name))
    for s, (x, y, p) in SPOTS.items():
        cam = {'x': x, 'y': y, 'z': rd.sea + 300.0, 'yaw': 0.0, 'pitch': p, 'fov': 60.0}
        X, Y = pc.ground_xy(cam, (H, W), rd.sea, 0)
        c = pc.classes(rd, X, Y)
        for tag in 'ab':
            img = np.full((H, W), 100.0) + rng.normal(0, 2, (H, W))
            if dry_value is not None:
                img[c == wf.DRY] = dry_value
            if s == 'ctl_coast':
                img += ctl_bump
            Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)).convert('RGB').save(os.path.join(d, f'pair_hero@w_{s}_12_{tag}_world.png'))
            open(os.path.join(d, f'pair_hero@w_{s}_12_{tag}_world.txt'), 'w').write(
                f'pair x: scene {scene}, camera ({x:.2f},{y:.2f},{cam["z"]:.2f}) yaw 0.0 pitch {p} fov 60, time of day 12.00')


def run(root):
    r = subprocess.run([sys.executable, '-I', os.path.join(HERE, 'dry_draw_pair_check.py'), root, mod, scene], capture_output=True, text=True)
    return r.returncode, r.stdout


FAILS = []


def expect(name, ok, out=''):
    print(('PASS ' if ok else 'FAIL ') + name)
    if not ok:
        FAILS.append(name)
        print(out[-3000:])


with tempfile.TemporaryDirectory() as t:
    good = os.path.join(t, 'good'); arm(good, 'off', 'off', None); arm(good, 'on', 'on', 160.0)
    rc, out = run(good)
    expect('a real dry draw passes (DRY changed, the rest and the controls unchanged, the frame found)', rc == 0, out)
    none = os.path.join(t, 'none'); arm(none, 'off', 'off', None); arm(none, 'on', 'on', None)
    rc, out = run(none)
    expect('nothing drawn differently fails P1', rc == 1 and 'FAIL P1 dry_v6_3: the sea gone' in out, out)
    ctl = os.path.join(t, 'ctl'); arm(ctl, 'off', 'off', None); arm(ctl, 'on', 'on', 160.0, ctl_bump=30.0)
    rc, out = run(ctl)
    expect('a changed control fails P2', rc == 1 and 'FAIL P2 ctl_coast: unchanged' in out, out)
    st = os.path.join(t, 'stale'); arm(st, 'off', 'off', None); arm(st, 'on', 'stale', None)
    rc, out = run(st)
    expect('a stale pack list is a RERUN, not a pass', rc == 2 and 'VERDICT RERUN' in out, out)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
