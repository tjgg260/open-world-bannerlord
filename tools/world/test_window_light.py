"""window_light.py's scene step and its check, on a made-up module (no game data): python -I tools/world/test_window_light.py

2026-11-22: the first window_light.py copied the grid files and left gi_data_exists out of the window's scene, so four window
worlds were lit at 0.70 of their probe sky light and the run logs' "gi_data_exists 1" read as good news."""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import window_light   # noqa: E402

SCENE = ('<?xml version="1.0"?>\n<scene name="w" version="2">\n\t<properties>\n\t\t<property name="prt_multiplier" value="0.700"/>\n'
         '\t\t<property name="prt_fallback_probe_index" value="28, 8, 27"/>\n\t</properties>\n</scene>\n')


def module(root, scene=SCENE, baked=SCENE, files=True):
    d = os.path.join(root, 'SceneObj', 'w')
    os.makedirs(d)
    for name, text in (('scene.xscene', scene), ('scene.xscene.baked', baked)):
        if text is not None:
            open(os.path.join(d, name), 'w', encoding='utf-8', newline='').write(text)
    if files:
        for f in ('prt_data.bin', 'prt_window.bin', 'prt_pilot.txt'):
            open(os.path.join(d, f), 'wb').write(b'x')
        for f in ('prt_proxies_w.bin', 'prt_native_w.bin'):
            open(os.path.join(root, f), 'wb').write(b'x')
    return d


def main():
    failed = 0

    def check(name, ok, got=''):
        nonlocal failed
        print(('ok   ' if ok else 'FAIL ') + name + ('' if ok else f': {got}'))
        failed += 0 if ok else 1

    with tempfile.TemporaryDirectory() as t:
        d = module(os.path.join(t, 'a'))
        faults = window_light.check(os.path.join(t, 'a'), 'w')
        check('the 11-22 window (files there, property missing) fails, in both scene files', len(faults) == 2 and all('gi_data_exists' in f for f in faults), faults)
        p = os.path.join(d, 'scene.xscene')
        check('a scene without the property gets it', window_light.gi_off_file(p) and window_light.gi_state(p) == 'false', window_light.gi_state(p))
        check('setting it again writes nothing', not window_light.gi_off_file(p))
        text = open(p, encoding='utf-8', newline='').read()
        check('the rest of the scene is unchanged', text.replace('\n\t\t<property name="gi_data_exists" value="false"/>', '') == SCENE, text)
        check('the baked copy alone still fails', len(window_light.check(os.path.join(t, 'a'), 'w')) == 1)
        window_light.gi_off_file(p + '.baked')
        check('both set: no faults', window_light.check(os.path.join(t, 'a'), 'w') == [], window_light.check(os.path.join(t, 'a'), 'w'))

        crlf = SCENE.replace('\n', '\r\n')
        d = module(os.path.join(t, 'b'), scene=crlf, baked=None)
        p = os.path.join(d, 'scene.xscene')
        window_light.gi_off_file(p)
        raw = open(p, 'rb').read()
        check('a CRLF scene stays CRLF', raw.count(b'\n') == raw.count(b'\r\n') and b'gi_data_exists' in raw)

        d = module(os.path.join(t, 'c'), scene=SCENE.replace('value="0.700"/>', 'value="0.700"/>\n\t\t<property name="gi_data_exists" value="true"/>'), baked=None)
        p = os.path.join(d, 'scene.xscene')
        check('a scene with it true is set to false', window_light.gi_off_file(p) and window_light.gi_state(p) == 'false')

        module(os.path.join(t, 'd'), files=False)
        check('no light files: five of them named', sum('missing' in f for f in window_light.check(os.path.join(t, 'd'), 'w')) == 5, window_light.check(os.path.join(t, 'd'), 'w'))
    print('FAILED' if failed else 'PASS')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
