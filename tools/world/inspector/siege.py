"""The siege layer (R-132 M2): what a besieged settlement adds, as the game loads it (SiegeLayer.LayerDir/Begin:
SiegeLayers/<world>/<id>.pack, the same record format as the stream packs, and <id>.tsv, its manifest). Its pieces resolve as
their own layer (src 'siege:<id>', kind 'siege', levels in siege mode); the peace world's rules do not judge them, and views
draw them only with siege=True. rules --siege judges them on their own (S1s, S2s, W8s) against the ground and the peace pieces
they stand on (a ladder against a wall, a plank wall on a wall walk). The manifest's 'replace' rows name peace roots the layer
hides while it is in: they are the peace form of the same piece and stay in the support scene.

C3s cross-checks the packs against native_props' variant 's' rows (the builder's table of the siege props)."""
import os
import re
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

NL, TAB = chr(10), chr(9)
NLB = bytes([10])


def layer_dir(w):
    return w.path(os.path.join('SiegeLayers', w.scene))


def resolve(w, log=None):
    """Adds every siege pack's entities to the kit.World w (instances and markers, src 'siege:<id>', owner <id> without _port).
    Returns the number of pieces read."""
    d = layer_dir(w)
    n = 0
    for fn in (sorted(os.listdir(d)) if os.path.isdir(d) else ()):
        if not fn.endswith('.pack'):
            continue
        sid = fn[:-5]
        owner = sid[:-5] if sid.endswith('_port') else sid
        data = open(w.path(os.path.join('SiegeLayers', w.scene, fn)), 'rb').read()   # (a plan's copy: the module's own -- 78 s of fresh reads on vc11)
        i = 0
        while i < len(data):
            j = data.index(NLB, i); pname = data[i:j].decode('latin1'); i = j + 1
            j = data.index(NLB, i); nb = int(data[i:j]); i = j + 1
            try:
                r = ET.fromstring(data[i:i + nb])
            except ET.ParseError:
                w.ledger.add('siege', 'unresolved', 'xml:' + pname)
                i += nb
                continue
            i += nb
            es = r.find('entities')
            for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
                w._entity(e, np.eye(4), 'siege:' + sid, f'siege/{pname}/{k}', owner, 'siege')
            n += 1
    if log:
        log(f'siege layer: {n} pieces from {d}')
    return n


def manifest(M, scene, sid):
    """The manifest rows of one layer, by kind: {kind: [fields...]}."""
    p = os.path.join(M, 'SiegeLayers', scene, sid + '.tsv')
    out = {}
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        out.setdefault(f[0], []).append(f[1:])
    return out


def table_rows(M, scene):
    """native_props' siege rows (variant 's'): (owner, name, x, y, z)."""
    p = os.path.join(M, f'native_props_{scene}.tsv')
    out = []
    for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = l.rstrip(NL).split(TAB)
        if len(f) >= 17 and f[16] == 's':
            out.append((f[15], f[1], float(f[2]), float(f[3]), float(f[4])))
    return out


ROOT_KEY = re.compile(r'^siege/[^/]+/\d+/\+\d+$')      # a prop placed directly under its piece's root entity


def c3s(M, scene, W, tol=0.05):
    """C3 for the siege layer: every prop root a siege pack places (an instance or a marker under a piece's root) is a native_props
    's' row of the same name and owner within tol m, and back."""
    from rules import Result
    r = Result('C3s', f'the siege packs against native_props s rows ({tol * 100:.0f} cm)')
    table = {}
    for owner, name, x, y, z in table_rows(M, scene):
        table.setdefault((owner, name), []).append((x, y))
    packs, seen = {}, set()
    for k, row in enumerate(W.rows):
        if not row[1].startswith('siege:') or row[2] in seen or not ROOT_KEY.match(row[2]):
            continue
        seen.add(row[2])
        packs.setdefault((row[3], row[5]), []).append((float(W.M[k][0, 3]), float(W.M[k][1, 3])))
    for m in W.markers:
        if m[5].startswith('siege:') and ROOT_KEY.match(m[6]) and m[6] not in seen:
            seen.add(m[6])
            packs.setdefault((m[7], m[1]), []).append((float(m[2]), float(m[3])))
    if not os.path.exists(os.path.join(M, f'native_props_{scene}.tsv')):
        r.cant('native_props', '-', 'no native_props table')
        return r
    n_t = sum(len(v) for v in table.values()); n_p = sum(len(v) for v in packs.values())
    r.cov['eligible'] = r.cov['judged'] = n_t + n_p
    by = {}
    for key in sorted(set(table) | set(packs)):
        a = np.array(table.get(key, []), np.float64).reshape(-1, 2)
        b = np.array(packs.get(key, []), np.float64).reshape(-1, 2)
        if len(a) and len(b):
            d = np.hypot(a[:, None, 0] - b[None, :, 0], a[:, None, 1] - b[None, :, 1])
            ma, mb = d.min(1) <= tol, d.min(0) <= tol
        else:
            ma, mb = np.zeros(len(a), bool), np.zeros(len(b), bool)
        for i in np.nonzero(~ma)[0]:
            by.setdefault(('table only', key[0]), []).append((key[1], a[i]))
        for i in np.nonzero(~mb)[0]:
            by.setdefault(('pack only', key[0]), []).append((key[1], b[i]))
    for (what, sid), ks in sorted(by.items(), key=lambda kv: -len(kv[1])):
        names = {}
        for n_, _ in ks:
            names[n_] = names.get(n_, 0) + 1
        top = ', '.join(f'{k} {v}' for k, v in sorted(names.items(), key=lambda kv: (-kv[1], kv[0]))[:3])
        r.add('finding', sid, f'e.g. ({ks[0][1][0]:.0f},{ks[0][1][1]:.0f})', f'{len(ks)} siege roots {what}: {top}', key=f'{what}:{sid}')
    r.notes.append(f'native_props s rows {n_t}, siege pack roots {n_p}; ' + ', '.join(f'{w_} {sum(len(v) for (w2, _), v in by.items() if w2 == w_)}' for w_ in ('table only', 'pack only')))
    return r


def native_ground_gap(M, scene, W, ks):
    """{instance: the native scene's terrain minus our fine ground under it (m)} for siege pieces ks: where a settlement's own
    TaleWorlds terrain stands over ours, its siege camp (authored on that terrain) hangs over our ground. The builder carries the
    native ground over the settlement's disc only (vc11, 28 Nov: 745 siege pieces over 0.5 m, castle_B2's camp 21 m)."""
    import baseline
    import grounds
    out = {}
    by = {}
    for k in ks:
        by.setdefault(W.rows[k][3], []).append(k)
    scenes = dict(baseline.settlements(M, scene))
    G = grounds.fine(M, scene)
    for sid, kk in by.items():
        sd = baseline.scene_dir(scenes.get(sid, ''))[1] if sid in scenes else None
        F = baseline.root_frame(M, scene, sid)
        Gn = baseline.native_ground(sd) if sd else None
        if Gn is None or F is None:
            continue
        P = W.M[kk][:, :, 3]
        L = np.linalg.inv(F) @ np.c_[P, np.ones(len(P))].T
        d = (Gn.at(L[0], L[1]) + F[2, 3]) - G.at(P[:, 0], P[:, 1])
        for k, v in zip(kk, d):
            if v == v:
                out[int(k)] = float(v)
    return out
