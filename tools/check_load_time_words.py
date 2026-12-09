"""Refuse a test run whose set: words ask a key read only at load for something set: cannot do (S5 12-01; every escaped bug leaves a
check). The 15a pair's on arm asked set:terrain_lod_fine_scale=1, a key the DLL reads once at load: the game ran with it off and wrote
"VOID: ... (loaded 0, asked 1)" only after the run's 50 minutes.

    python -I tools/check_load_time_words.py --mode "<the run's words>" [--file run_file ...]
    python -I tools/check_load_time_words.py --verify     (tools/load_time_keys.txt against src/SettingsLoadTime.cs; exit 1 on a drift)

tools/load_time_keys.txt (beside test_module_keys.txt): key, kind -- SettingsLoadTime's registry:
  Fixed       read only at load: no set: word changes it;
  OnLate      put in at load when on, late by AutoTest when set: turns it on: set: cannot turn it off;
  OffPerCall  put in at load only when on, read per call: set: can turn it off, not on.
(TestPrepared keys switch in a test run either way: not listed.) A set: word is allowed when it asks what the module loads anyway: a
run file battle_settings.txt=...;key=value...; or key=value line with the same value. Exit 1 and one line per refused word; 0 clean."""
import argparse
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TABLE = ROOT / 'tools' / 'load_time_keys.txt'
REGISTRY = ROOT / 'CalradiaWorldEngine' / 'src' / 'SettingsLoadTime.cs'
PROFILE = ROOT / 'CalradiaWorldEngine' / 'battle_settings.shipping.txt'   # the DLL's own profile: what loads when nothing else says
SET_RX = re.compile(r'(?:^|\s)set:([A-Za-z][\w]*)=(\S*)')
ENTRY_RX = re.compile(r'\["([a-z][a-z0-9_]*)"\]\s*=\s*new Entry\(Kind\.(\w+)')
KINDS = ('Fixed', 'OnLate', 'OffPerCall')


def on(v):
    v = (v or '').strip().strip('"').lower()
    return v not in ('', '0', 'false', 'off', 'no', '0.0')


def load(table=TABLE):
    out = {}
    for line in Path(table).read_text(encoding='utf-8').splitlines():
        line = line.split('#', 1)[0].strip()
        if not line:
            continue
        f = line.split()
        out[f[0]] = f[1] if len(f) > 1 else 'Fixed'
    return out


def registry(cs=REGISTRY):
    return {k: kind for k, kind in ENTRY_RX.findall(Path(cs).read_text(encoding='utf-8')) if kind in KINDS}


def loaded_values(texts):
    """key -> value a run file's battle_settings.txt gives the module at load (the last one wins); texts: run_autotest's -RunFiles
    strings ("battle_settings.txt=k=v;k=v") or a file's text."""
    vals = {}
    for text in texts or ():
        if not text.startswith('battle_settings.txt=') and re.match(r'^[\w.]+\.\w+=', text):
            continue                                    # (another run file: world_scene.txt=, pairs.tsv=)
        for line in text.splitlines():
            body = line.split('=', 1)[1] if line.startswith('battle_settings.txt=') else line
            for part in body.split(';'):
                m = re.match(r'^\s*([A-Za-z][\w]*)\s*=\s*(.*?)\s*$', part)
                if m:
                    vals[m.group(1)] = m.group(2)
    return vals


def refusals(mode, texts=(), table=None, profile=PROFILE):
    keys = load() if table is None else table
    base = [Path(profile).read_text(encoding='utf-8', errors='replace')] if profile and Path(profile).exists() else []
    loaded = loaded_values(base + list(texts))
    out = []
    for k, v in SET_RX.findall(mode or ''):
        kind = keys.get(k)
        if kind is None:
            continue
        if k in loaded and on(loaded[k]) == on(v):
            continue                                    # (asks what the module loads anyway)
        if kind == 'Fixed' or (kind == 'OnLate' and not on(v)) or (kind == 'OffPerCall' and on(v)):
            can = {'Fixed': 'nothing', 'OnLate': 'turn it on only', 'OffPerCall': 'turn it off only'}[kind]
            out.append(f'refused: set:{k}={v} -- {k} is read at load ({kind}: set: can do {can}); give the run a battle_settings.txt '
                       f'line instead (-RunFiles "battle_settings.txt=...;{k}={v}"). tools/load_time_keys.txt, SettingsLoadTime.cs')
    return out


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument('--mode', default='')
    ap.add_argument('--file', action='append', default=[])
    ap.add_argument('--runfile', action='append', default=[], help='a -RunFiles string, name=content')
    ap.add_argument('--verify', action='store_true')
    a = ap.parse_args(argv)
    if a.verify:
        t, r = load(), registry()
        bad = [f'{k}: list {t.get(k)}, registry {r.get(k)}' for k in sorted(set(t) | set(r)) if t.get(k) != r.get(k)]
        for b in bad:
            print('drift: ' + b)
        print(f'{len(t)} keys listed, {len(r)} in the registry: ' + ('the same' if not bad else f'{len(bad)} differ'))
        return 1 if bad else 0
    texts = [Path(f).read_text(encoding='utf-8', errors='replace') for f in a.file if Path(f).exists()] + list(a.runfile)
    out = refusals(a.mode, texts)
    for line in out:
        print(line)
    return 1 if out else 0


if __name__ == '__main__':
    sys.exit(main())
