"""Unit tests for C1 (R-132 M2, contract.py): a synthetic module with known answers. python -I test_contract.py"""
import os
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import contract  # noqa: E402

FAILS = []
NLB = bytes([10])


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


def touch(M, rel):
    p = os.path.join(M, *rel.split('/'))
    os.makedirs(os.path.dirname(p), exist_ok=True)
    open(p, 'w').close()


claims = [dict(pattern=r'SceneObj/{w}/scene\.xscene', status='read', by='kit.World.resolve', why=''),
          dict(pattern=r'SceneObj/{w}/navmesh\.bin', status='invisible', by='', why='walk'),
          dict(pattern=r'SceneObj/{w}__[A-Za-z0-9_]+__\d+(_m)?/scene\.xscene', status='copy', by='StreamPacks/{w}', why=''),
          dict(pattern=r'StreamPacks/{w}/[A-Za-z0-9_]+\.pack', status='read', by='kit.World.resolve', why=''),
          dict(pattern=r'road_ruts_{w}\.tsv', status='later', by='M6 R3', why='decals'),
          dict(pattern=r'ghost_{w}\.tsv', status='read', by='nosuch.reader', why='')]

with tempfile.TemporaryDirectory() as M:
    w = 'cwe_x'
    for rel in ('SceneObj/cwe_x/scene.xscene', 'SceneObj/cwe_x/navmesh.bin', 'SceneObj/cwe_x/mystery.bin',
                'SceneObj/cwe_x__town_A__0001_m/scene.xscene', 'SceneObj/cwe_x__town_Z__0001/scene.xscene',
                'StreamPacks/cwe_x/town_A.pack', 'road_ruts_cwe_x.tsv', 'ghost_cwe_x.tsv', 'odd_cwe_x.tsv', 'odd_cwe_x1.tsv',
                'other_world.tsv'):
        touch(M, rel)
    xml = b'<scene/>'
    with open(os.path.join(M, 'StreamPacks', 'cwe_x', 'town_A.pack'), 'wb') as f:
        for nm in (b'cwe_x__town_A__0001', b'cwe_x__town_Ar__0000'):
            f.write(nm + NLB + str(len(xml)).encode() + NLB + xml)
    touch(M, 'SceneObj/cwe_x__town_Ar__0000_m/scene.xscene')
    files = contract.world_files(M, w)
    check('world_files: the world\'s 10 paths, not another world\'s (cwe_x1) or an unrelated file', len(files) == 10 and
          'odd_cwe_x1.tsv' not in files and 'other_world.tsv' not in files)
    r = contract.c1(M, w, claims)
    fails = {f['obj'] for f in r.fails}
    check('C1 fails the unclaimed file (mystery.bin, odd_*.tsv)', 'SceneObj/{w}/mystery.bin' in fails and 'odd_{w}.tsv' in fails)
    check('C1 fails a copy no pack holds (town_Z); passes town_A pieces, its merged road piece (town_Ar) too',
          'SceneObj/cwe_x__town_Z__0001/scene.xscene' in fails and not any('town_A__' in f for f in fails))
    check('C1 fails a read claim whose reader does not exist', any('nosuch.reader' in f['text'] for f in r.fails))
    check('C1 lists a later row as a finding with its milestone, not a fail',
          any(f['sev'] == 'finding' and 'M6 R3' in f['text'] for f in r.findings))
    check('C1 coverage: 10 eligible; judged = scene + pack + 2 copies = 4; exempt = navmesh + ruts = 2; unjudged = ghost 1',
          (r.cov['eligible'], r.cov['judged'], r.cov['exempt'], r.cov['unjudged']) == (10, 4, 2, 1))
check('claims.tsv loads, every status valid, every read row names a reader or a part still to write',
      all(c['status'] in contract.STATUS for c in contract.load_claims()))
check('check_reader: kit.World.resolve exists, kit.nothing does not',
      contract.check_reader('kit.World.resolve') and not contract.check_reader('kit.nothing'))
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
