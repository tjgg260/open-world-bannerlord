"""Simulates how the engine joins a settlement's runtime navmesh pieces: faces inside one piece are joined along
shared edges; across pieces only 'connected' faces (group id 2, or scripted ids >= 3) join, along identical edges.
Reports the connected components. Usage: python -I sim_join.py <NavMeshPrefabs dir> <settlement id>"""
import glob, os, sys
from collections import defaultdict
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
import nmg


def components(pre, sid):
    files = sorted(glob.glob(os.path.join(pre, f'cwe_s_{sid}_*.bin'))) + glob.glob(os.path.join(pre, f'cwe_b_{sid}.bin'))
    par = {}
    def find(x):
        while par[x] != x:
            par[x] = par[par[x]]; x = par[x]
        return x
    def union(a, b):
        par[find(a)] = find(b)
    cross = defaultdict(list)
    sizes = {}
    for fi, p in enumerate(files):
        m = nmg.read(open(p, 'rb').read())
        local = defaultdict(list)
        for k, f in enumerate(m.faces):
            node = (fi, k); par[node] = node
            n = len(f['verts'])
            for a in range(n):
                i, j = f['verts'][a], f['verts'][(a + 1) % n]
                local[(min(i, j), max(i, j))].append(node)
                if f['ints'][2] != 1:
                    pa, pb = tuple(round(c, 3) for c in m.vertices[i]), tuple(round(c, 3) for c in m.vertices[j])
                    cross[tuple(sorted((pa, pb)))].append(node)
        for nodes in local.values():
            for x in nodes[1:]: union(nodes[0], x)
    for nodes in cross.values():
        for x in nodes[1:]: union(nodes[0], x)
    comp = defaultdict(int)
    for x in par: comp[find(x)] += 1
    return sorted(comp.values(), reverse=True), len(files)


if __name__ == '__main__':
    sizes, n = components(sys.argv[1], sys.argv[2])
    print(f'{sys.argv[2]}: {n} pieces, {sum(sizes)} faces in {len(sizes)} components; largest {sizes[:6]}')
