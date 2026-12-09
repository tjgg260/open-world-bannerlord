"""Offline tests for stage_alpha.py's audit B10 parts (12-03): the account-name scan, cwe_version.txt and the release build line.
No game, no build: python -I tools/package/stage_alpha_test.py  (exit 0 = pass)."""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import stage_alpha as sa  # noqa: E402

fails = []


def check(cond, what):
    if not cond:
        fails.append(what)


NAME = 'zqxwvu7'   # a made-up account name, so the test never depends on (or prints) the real one
with tempfile.TemporaryDirectory() as d:
    files = {
        'clean.bin': os.urandom(1000).replace(b'zq', b'..').replace(b'ZQ', b'..'),
        'utf8.txt': b'C:\\Users\\ZQXwvu7\\Openworldbannerlord\\x.cs',
        'utf16.pdb': b'\x01\x02' + 'C:\\Users\\zqxwvu7\\src'.encode('utf-16-le') + b'\x00\x00',
        'edge.bin': b'a' * (64 - 3) + NAME.encode() + b'b' * 50,     # across a 64-byte block edge
        'sub/two.xml': b'<x p="/home/' + NAME.encode() + b'/"/>',
    }
    for rel, body in files.items():
        p = os.path.join(d, rel.replace('/', os.sep))
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, 'wb') as fh:
            fh.write(body)
    pats = sa.name_patterns([NAME])
    check(sa.file_name_hits(os.path.join(d, 'clean.bin'), pats) == [], 'clean file has no hit')
    h = sa.file_name_hits(os.path.join(d, 'utf8.txt'), pats)
    check([x[1] for x in h] == ['utf-8'] and h[0][2] == 9, 'utf-8 hit, case-insensitive, offset 9: %r' % h)
    h = sa.file_name_hits(os.path.join(d, 'utf16.pdb'), pats)
    check([x[1] for x in h] == ['utf-16le'] and h[0][2] == 2 + 18, 'utf-16le hit at 20: %r' % h)
    h = sa.file_name_hits(os.path.join(d, 'edge.bin'), pats, block=64)
    check(len(h) == 1 and h[0][2] == 61, 'hit across a block edge at 61: %r' % h)
    faults, allowed = sa.name_scan(d, sorted(files) + ['not_there.txt'], [NAME], allow=['sub\\two.xml'])
    check(len(faults) == 3 and not any('clean.bin' in f for f in faults), '3 faults (utf8, utf16, edge): %r' % faults)
    check(len(allowed) == 1 and 'sub/two.xml' in allowed[0], 'the allowed file is reported, not failed: %r' % allowed)
    check(all(len(n) >= 3 for n in sa.scan_names(['ab', 'longer'])) and 'longer' in sa.scan_names(['longer']),
          'scan_names drops names under 3 characters and keeps extras')

# cwe_version.txt: CRLF, the four keys, the version whole
v = sa.version_text('0.2.0-alpha', sa.REPO, 'cwe_naval_rm89vc18').decode('utf-8')
keys = [l.split('=')[0] for l in v.split('\r\n') if l]
check(keys == ['mod', 'git', 'world', 'built'], 'cwe_version.txt keys: %r' % keys)
check('mod=0.2.0-alpha\r\n' in v and 'world=cwe_naval_rm89vc18\r\n' in v, 'cwe_version.txt values: %r' % v)
check('\n' not in v.replace('\r\n', ''), 'cwe_version.txt is CRLF only')


class A:
    version = '0.2.0-alpha'
    tree = sa.REPO
    game = r'C:\Game'
    dest_module = 'CalradiaWorldEngineAlpha'


cmd = sa.release_build_cmd(A)
for want in ('-p:CweRelease=true', '-p:ModuleVersion=v0.2.0-alpha', '-p:ModuleName=CalradiaWorldEngineAlpha', '-p:Version=0.2.0',
             '-p:AssemblyVersion=0.2.0.0', '-p:GenerateAssemblyInfo=true', '-c'):
    check(want in cmd, 'build line has %s' % want)
check(any(c.startswith('-p:InformationalVersion=0.2.0-alpha+g') for c in cmd), 'informational version carries the label')

# The csproj: a release build maps its paths away, and SubModule.xml gets the numeric version
csproj = open(os.path.join(sa.REPO, 'CalradiaWorldEngine', 'CalradiaWorldEngine.csproj'), encoding='utf-8').read()
check("<PropertyGroup Condition=\"'$(CweRelease)' == 'true'\">" in csproj and '<PathMap>$(MSBuildThisFileDirectory)=' in csproj,
      'csproj: PathMap under CweRelease')
check('&lt;Version value=&quot;$(ModuleVersionLauncher)&quot;/&gt;' in csproj, 'csproj: SubModule.xml gets ModuleVersionLauncher')

# the build also deploys the own sky's cloud noise: the zip must carry it
check('RuntimeAssets/sky/cwe_cloud_noise.dds' in sa.deployed_names(sa.REPO), 'sky .dds is a deployed name')

if fails:
    print('FAIL %d: %s' % (len(fails), '; '.join(fails)))
    sys.exit(1)
print('stage_alpha_test: PASS')
