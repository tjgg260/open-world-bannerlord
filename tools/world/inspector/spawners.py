"""Props made by game code (R-132 M7, plan 8.1 T1): every call site in the mod's source that makes an entity at run time
(GameEntity.Instantiate / GameEntity.CreateEmpty, and War Sails' VisualShipFactory.CreateVisualShip: a whole ship, found missing by
referee run 20261128_191715 at V7's port) has a row in spawners.tsv, its contract:

  file    the source file (CalradiaWorldEngine/src, forward slashes)
  method  the method the call sits in (the nearest enclosing member's name)
  n       its ordinal among that method's calls (1, 2, ...), so a row survives edits elsewhere in the file
  class   fixed   the place is a function of the world's tables and constants: run offline (spawned.py), judged as a piece
          state   the place or the prefab depends on run-time state (parties, the player, battles, weather, the clock):
                  outside, the reason says which state
          world   it draws the world's own data already held by the kit (packs, flora, water, ground): no new piece
          engine  an empty entity that carries no mesh of its own (a navmesh holder, a parent, a probe): no shape
          test    test or diagnostic code, never in play
          fixed_gap a fixed-place spawner whose inputs the inspector cannot read offline yet (the navmesh, the campaign map):
                  a T1 finding, kept on the known-red list with an owner and an end date; reason says what it needs
  what    what it makes, in a few words
  switch  the switch that gates it ('-' none)
  port    the spawned.py function that runs it offline ('-' none: class not fixed)
  reason  for an outside row: which run-time state decides it

T1 (rules.t1): every call site has a row, every row a call site, and every fixed row a port. A fixed row with no port is
"could not judge" (C6 fails it).

  python -I spawners.py [--src CalradiaWorldEngine/src] [--new]   (--new prints rows for the sites with none)"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
SRC = os.path.join(REPO, 'CalradiaWorldEngine', 'src')
TABLE = os.path.join(HERE, 'spawners.tsv')
NL, TAB = chr(10), chr(9)

CALL = re.compile(r'(?:GameEntity\s*\.\s*(?:Instantiate|CreateEmpty)|VisualShipFactory\s*\.\s*CreateVisualShip)\s*\(')
# A member header: modifiers, a return type, a name and an opening parenthesis (methods, local functions), or a property
# with a getter body (=> or {). Lambdas and calls are not headers: they have no type before the name.
MEMBER = re.compile(r'^\s*(?:(?:public|private|protected|internal|static|override|virtual|async|unsafe|sealed|new|extern|partial)\s+)*'
                    r'[A-Za-z_][\w<>\[\],\.\? ]*?\s+([A-Za-z_]\w*)\s*(?:<[^>]*>)?\s*\(')
LOCAL_FN = re.compile(r'^\s*(?:static\s+)?[A-Za-z_][\w<>\[\],\.\?]*\s+([A-Za-z_]\w*)\s*\([^;]*\)\s*(?:\{|=>|$)')
NOT_NAMES = {'if', 'for', 'foreach', 'while', 'switch', 'using', 'lock', 'catch', 'return', 'new', 'else', 'nameof', 'typeof', 'when'}
CLASSES = ('fixed', 'fixed_gap', 'state', 'outside', 'world', 'engine', 'test')


def _strip(line):
    """The line without // comments and string contents (a quote in a string must not open a member)."""
    out, q, i = [], None, 0
    while i < len(line):
        c = line[i]
        if q:
            if c == '\\':
                i += 2
                continue
            if c == q:
                q = None
            i += 1
            continue
        if c in '"\'':
            q = c
            out.append(c)
        elif line.startswith('//', i):
            break
        else:
            out.append(c)
        i += 1
    return ''.join(out)


def sites(src=SRC):
    """[(file, method, n, line)] of every call, in file order."""
    out = []
    for root, _dirs, files in os.walk(src):
        for fn in sorted(files):
            if not fn.endswith('.cs'):
                continue
            p = os.path.join(root, fn)
            rel = os.path.relpath(p, src).replace(os.sep, '/')
            lines = open(p, encoding='utf-8-sig', errors='replace').read().splitlines()
            method, count = '?', {}
            for li, raw in enumerate(lines, 1):
                s = _strip(raw)
                m = MEMBER.match(s) or LOCAL_FN.match(s)
                if m and m.group(1) not in NOT_NAMES and not s.lstrip().startswith(('return ', 'var ', 'else')) and '=' not in s.split('(')[0]:
                    method = m.group(1)
                for _ in CALL.finditer(s):
                    count[method] = count.get(method, 0) + 1
                    out.append((rel, method, count[method], li))
    return sorted(out)


def load(path=TABLE):
    rows = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + [''] * 9)[:9]
        rows.append(dict(file=f[0], method=f[1], n=int(f[2]), cls=f[3], what=f[4], switch=f[5], port=f[6], reason=f[7]))
    return rows


def check(rows, found):
    """-> (missing sites, stale rows, bad rows): sites with no row, rows with no site, rows that break the contract."""
    have = {(r['file'], r['method'], r['n']) for r in rows}
    at = {(f, m, n) for f, m, n, _ in found}
    missing = [s for s in found if s[:3] not in have]
    stale = [r for r in rows if (r['file'], r['method'], r['n']) not in at]
    bad = []
    for r in rows:
        if r['cls'] not in CLASSES:
            bad.append((r, f"class {r['cls']!r} is not one of {', '.join(CLASSES)}"))
        elif r['cls'] in ('state', 'outside', 'fixed_gap') and r['reason'] in ('', '-'):
            bad.append((r, 'an outside (state) row needs the run-time state that decides it'))
        elif r['cls'] != 'fixed' and r['port'] not in ('', '-'):
            bad.append((r, 'only a fixed row has a port'))
    return missing, stale, bad


def main():
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('--src', default=SRC)
    ap.add_argument('--new', action='store_true')
    a = ap.parse_args()
    found = sites(a.src)
    rows = load() if os.path.exists(TABLE) else []
    missing, stale, bad = check(rows, found)
    by = {}
    for r in rows:
        by[r['cls']] = by.get(r['cls'], 0) + 1
    print(f'{len(found)} call sites in {len({s[0] for s in found})} files; {len(rows)} rows ({by}); '
          f'{len(missing)} sites with no row, {len(stale)} rows with no site, {len(bad)} rows that break the contract')
    for f, m, n, li in missing:
        print(f'  no row: {f}:{li} {m} #{n}' if not a.new else TAB.join([f, m, str(n), '?', '?', '-', '-', '-']))
    for r in stale:
        print(f"  stale: {r['file']} {r['method']} #{r['n']}")
    for r, why in bad:
        print(f"  bad: {r['file']} {r['method']} #{r['n']}: {why}")
    return 1 if missing or stale or bad else 0


if __name__ == '__main__':
    sys.exit(main())
