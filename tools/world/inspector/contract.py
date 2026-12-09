"""The world inspector's contract checks (R-132 M2; plan 8.1 C1): every file a world build writes is claimed.

C1 walks what a build writes for a world (the module's root entries named for it, its scene folder, its stream, flora,
interior and siege packs, its fine ground and the chunk scenes in SceneObj) and matches each path against claims.tsv. A path
no row claims fails. A 'read' claim names the inspector part that reads it (module.function): one that does not exist fails.
A 'copy' (a piece the game unpacks at run time) must copy a pack that is there. 'later' rows are listed with their milestone
(the player sees what they place, and nothing judges it yet); 'invisible' rows are counted with their reason."""
import importlib
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from rules import Result  # noqa: E402

NL, TAB = chr(10), chr(9)
NLB = bytes([10])
CLAIMS = os.path.join(HERE, 'claims.tsv')
STATUS = ('read', 'copy', 'later', 'invisible')


def load_claims(path=CLAIMS):
    rows = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + ['', '', '', ''])[:4]
        if f[1] not in STATUS:
            raise ValueError(f'claims.tsv: status {f[1]!r} on {f[0]!r} (one of {STATUS})')
        rows.append(dict(pattern=f[0], status=f[1], by=f[2], why=f[3]))
    return rows


def world_files(M, w):
    """Every path (relative, '/') a build wrote for world w: root entries named for it (a folder is walked), and in SceneObj,
    StreamPacks and SiegeLayers the folders named for it, walked."""
    out = []

    def walk(rel):
        p = os.path.join(M, rel)
        if os.path.isdir(p):
            for n in sorted(os.listdir(p)):
                walk(rel + '/' + n)
        else:
            out.append(rel)
    pat = re.compile(r'(^|[_.])' + re.escape(w) + r'($|[_.])')
    for n in sorted(os.listdir(M)):
        if pat.search(n) or n.startswith(w + '_') or n.startswith(w + '.'):
            walk(n)
    for sub in ('SceneObj', 'StreamPacks', 'SiegeLayers'):
        d = os.path.join(M, sub)
        if not os.path.isdir(d):
            continue
        for n in sorted(os.listdir(d)):
            if n == w or n.startswith(w + '_'):
                walk(sub + '/' + n)
    return out


def check_reader(by, cache={}):
    """True when by (module.function or module.Class.method) exists among the inspector's modules."""
    if by in cache:
        return cache[by]
    parts = by.split('.')
    ok = False
    try:
        obj = importlib.import_module(parts[0])
        for p in parts[1:]:
            obj = getattr(obj, p)
        ok = callable(obj)
    except (ImportError, AttributeError):
        ok = False
    cache[by] = ok
    return ok


def pack_pieces(M, w, packdir):
    """The piece scene names the packs in StreamPacks/<packdir> hold (each record: its name line, its byte count, its xml), for
    a copy claim's check; for a flora pack folder, its region files' names."""
    d = os.path.join(M, 'StreamPacks', packdir.replace('{w}', w))
    out = set()
    for n in (sorted(os.listdir(d)) if os.path.isdir(d) else ()):
        if not n.endswith('.pack'):
            out.add(n)
            continue
        data = open(os.path.join(d, n), 'rb').read()
        i = 0
        while i < len(data):
            j = data.index(NLB, i); name = data[i:j].decode('latin1'); i = j + 1
            j = data.index(NLB, i); nb = int(data[i:j]); i = j + 1 + nb
            out.add(name)
    return out


def c1(M, w, claims=None, files=None):
    r = Result('C1', 'every file the build writes for the world is claimed')
    claims = load_claims() if claims is None else claims
    rx = [(re.compile(c['pattern'].replace('{w}', re.escape(w)) + r'\Z'), c) for c in claims]
    files = world_files(M, w) if files is None else files
    by_claim, unclaimed = {}, []
    packs = {}
    for f in files:
        r.cov['eligible'] += 1
        hit = next((c for x, c in rx if x.match(f)), None)
        if hit is None:
            unclaimed.append(f)
            continue
        by_claim.setdefault(id(hit), [hit, []])[1].append(f)
    for c, fs in by_claim.values():
        n = len(fs)
        if c['status'] == 'read':
            if check_reader(c['by']):
                r.cov['judged'] += n
            else:
                r.cov['unjudged'] += n
                r.add('fail', c['pattern'], fs[0], f"{n} files claimed as read by {c['by']}, which does not exist", key='reader:' + c['pattern'])
        elif c['status'] == 'copy':
            ids = packs.setdefault(c['by'], pack_pieces(M, w, c['by'].split('/', 1)[1] if '/' in c['by'] else c['by']))
            flora = c['by'].endswith('_flora')
            bad = []
            for f in fs:
                scene = f.split('/')[1]
                ok = bool(ids) if flora else (scene in ids or (scene.endswith('_m') and scene[:-2] in ids))
                if not ok:
                    bad.append(f)
            r.cov['judged'] += n - len(bad)
            for f in bad[:20]:
                r.add('fail', f, '-', f"claimed as a run-time copy of {c['by']}, but no such pack is there", key='copy:' + f)
            if len(bad) > 20:
                r.add('fail', c['pattern'], '-', f'{len(bad) - 20} more copies with no pack', key='copy:more:' + c['pattern'])
        elif c['status'] == 'later':
            r.cov['exempt'] += n
            r.add('finding', c['pattern'], fs[0], f"{n} files the player sees placed, not judged yet: {c['by']} ({c['why']})", key='later:' + c['pattern'])
        else:
            r.cov['exempt'] += n
    groups = {}
    for f in unclaimed:
        g = re.sub(r'\d+', 'N', f.replace(w, '{w}'))
        groups.setdefault(g, []).append(f)
    for g, fs in sorted(groups.items(), key=lambda kv: -len(kv[1])):
        r.add('fail', g, fs[0], f'{len(fs)} files nobody claims (add a row to claims.tsv: read, copy, later or invisible)', key='unclaimed:' + g)
    st = {}
    for c, fs in by_claim.values():
        st[c['status']] = st.get(c['status'], 0) + len(fs)
    r.notes.append(f"{len(files):,} files: " + ', '.join(f'{k} {v:,}' for k, v in sorted(st.items())) + f', unclaimed {len(unclaimed)}')
    return r
