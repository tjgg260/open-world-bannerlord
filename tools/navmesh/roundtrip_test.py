import sys, glob, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nmg
ok = bad = 0; ints = collections.Counter(); flags = collections.Counter(); trailers = collections.Counter()
for f in glob.glob(sys.argv[1] + '/*/NavMeshPrefabs/*.bin'):
    d = open(f, 'rb').read()
    if d[4:8] != b'NMG9': continue
    try:
        m = nmg.read(d)
        assert nmg.write(m) == d
        # sanity: every face edge joins consecutive face vertices
        for fc in m.faces:
            n = len(fc['verts'])
            for i in range(n):
                e = m.edges[fc['edges'][i]]
                assert {e[1], e[2]} == {fc['verts'][i], fc['verts'][(i + 1) % n]}, (os.path.basename(f), fc)
        for fc in m.faces: ints[fc['ints']] += 1; flags[fc['flag']] += 1
        trailers[(len(m.trailer), m.trailer[:4].hex())] += 1
        ok += 1
    except Exception as e:
        bad += 1; print('FAIL', os.path.basename(f), e)
print('roundtrip ok', ok, 'fail', bad)
print('face int tuples', ints.most_common(8)); print('face flags', flags.most_common(5)); print('trailers', trailers.most_common(6))
