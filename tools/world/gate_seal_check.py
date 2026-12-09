"""For every town and castle: with its gate passage faces removed, can the settlement centre still reach the
footprint rim (i.e. walk out without a gate)? 'sealed' is what a siege needs. Usage: python -I gate_seal_check.py"""
import os, sys
from collections import defaultdict, deque
import numpy as np
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE); sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import nmg, rnm, settlements as stl

G = r"C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules"


def leak(st):
    V = np.array(st.nav.vertices); gates = {x for x, _ in st.gate_ids}
    dist = np.hypot(V[:, 0] - st.center[0], V[:, 1] - st.center[1])
    F = [f for f in st.nav.faces if all(dist[i] <= st.radius for i in f['verts']) and (f['ints'][2] < 100 or f['ints'][2] in gates)]
    if not F:
        return None
    ids = [f['ints'][2] for f in F]; cen = np.array([V[f['verts']].mean(0) for f in F])
    edge = defaultdict(list)
    for k, f in enumerate(F):
        n = len(f['verts'])
        for a in range(n):
            edge[tuple(sorted((f['verts'][a], f['verts'][(a + 1) % n])))].append(k)
    adj = defaultdict(set)
    for ks in edge.values():
        for a in ks:
            adj[a].update(b for b in ks if b != a)
    rim = {k for e, ks in edge.items() if len(ks) == 1 and dist[e[0]] > st.radius - 25 and dist[e[1]] > st.radius - 25 for k in ks}
    c = int(np.argmin(np.hypot(*(cen[:, :2] - st.center).T))); seen = {c}; q = deque([c])
    while q:
        x = q.popleft()
        for y in adj[x]:
            if y not in seen and ids[y] not in gates:
                seen.add(y); q.append(y)
    return len(rim & seen), len(rim), len(gates)


if __name__ == '__main__':
    dirs = [os.path.join(G, m, 'SceneObj') for m in ('SandBoxCore', 'SandBox', 'Native')]
    ids = [l.split('\t')[0] for l in open(os.path.join(G, 'CalradiaWorldEngine', 'native_settlements_cwe_native_17km.tsv'), encoding='utf-8') if l.strip()]
    ss = [s for s in stl.load(G, os.path.join(G, 'CalradiaWorldEngine'), 20.0, dirs, nmg, rnm, set(ids)) if s.kind in ('town', 'castle')]
    sealed, leaky = 0, []
    for s in ss:
        r = leak(s)
        if r and r[0] == 0 and r[2]:
            sealed += 1
        else:
            leaky.append((s.id, s.scene, r))
    print(f'{sealed} of {len(ss)} towns/castles sealed when their gates shut')
    for x in leaky:
        print('  open:', x)
