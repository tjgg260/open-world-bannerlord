"""Per installed module: will it load on 1.5.7? python -I breakage.py all_dlls.tsv all.tsv verdicts2.json > breakage.tsv
A module is BROKEN when a class it registers can't load (ABSTRACT) or a start-up method has a missing ref; DEGRADED when
only non-start-up methods miss refs. Version-suffixed DLL sets (X.v1.4.7.dll, X.v1.5.7.dll) count only the newest."""
import sys, json, re
from collections import defaultdict
dlls = [l.rstrip('\n').split('\t') for l in open(sys.argv[1], encoding='utf-8')]
mod_of = {d[3]: (d[0], d[1], d[2]) for d in dlls}
V = json.load(open(sys.argv[3], encoding='utf-8'))
verdict = {}
for r in V['rows']:
    for m in r['modules']: verdict[m] = r['verdict']
START = re.compile(r'(SubModule\.|OnSubModuleLoad|OnGameStart|OnBeforeInitialModuleScreenSetAsRoot|RegisterEvents|InitializeGameStarter|OnCampaignStart|OnNewGameCreated|OnGameLoaded|\.cctor)')
per = defaultdict(lambda: {'abstract': [], 'start': [], 'miss': 0, 'err': [], 'dlls': []})
cur = None
for l in open(sys.argv[2], encoding='utf-8'):
    f = l.rstrip('\n').split('\t')
    if f[0] == 'DLL': cur = f[1]; continue
    if cur not in mod_of: continue
    k = mod_of[cur][1]
    if f[0] == 'ABSTRACT' and re.search(r'[(,][A-Z]\w*[,)]', f[2]): continue  # a generic parameter (TEntity): Cecil signature, not a real gap
    if f[0] == 'ABSTRACT': per[(k, cur)]['abstract'].append(f[1].split('.')[-1] + ' lacks ' + f[2].split('::')[-1])
    elif f[0] == 'MISSREF':
        per[(k, cur)]['miss'] += 1
        if START.search(f[2]): per[(k, cur)]['start'].append(f[1][:110])
    elif f[0] == 'ERROR': per[(k, cur)]['err'].append(f[1][:80])
# newest of versioned sets
def vset(p):
    m = re.match(r'(.*)\.v(\d+)\.(\d+)\.(\d+)\.dll$', p, re.I)
    return (m.group(1), tuple(int(x) for x in m.groups()[1:])) if m else (p, None)
keep = {}
for p in mod_of:
    k = mod_of[p][1]
    base, v = vset(p)
    if v is None: continue
    if v > (1, 5, 7): continue
    if base not in keep or v > keep[base][0]: keep[base] = (v, p)
drop = {(k, p) for (k, p) in per if vset(p)[1] is not None and keep.get(vset(p)[0], (None, p))[1] != p}
rows = defaultdict(lambda: {'abstract': [], 'start': [], 'miss': 0, 'err': []})
for (k, p), d in per.items():
    if (k, p) in drop: continue
    r = rows[k]; r['abstract'] += d['abstract']; r['start'] += d['start']; r['miss'] += d['miss']; r['err'] += d['err']
vers = {d[1]: (d[0], d[2]) for d in dlls}
print('module\tfolder\tversion\taudit\tstatus\tabstract\tstartup_missing\tmissing_total')
for k in sorted(rows):
    r = rows[k]
    st = 'BROKEN' if r['abstract'] or r['start'] else ('DEGRADED' if r['miss'] else 'ok')
    if r['err'] and st == 'ok': st = 'UNREAD'
    print('\t'.join([k, vers[k][0], vers[k][1], verdict.get(k, 'not in audit'), st, ' ; '.join(sorted(set(r['abstract'])))[:400],
                     ' ; '.join(sorted(set(r['start'])))[:300], str(r['miss'])]))
