"""Rule winners in load order, and whether our Default* postfixes still run. python -I rules.py all_dlls.tsv all.tsv MOD_AUDIT.md rules.md rules.json
1.5.7: AddModel(MBGameModel<T>) initialises the new model with the previous one as BaseModel; the game uses the top (last loaded).
Walking down from the top for one method: 'replace' stops the walk; 'base' jumps straight to native's Default (skipping mods in
between); 'stack' goes to the next model down; a class that doesn't override the method inherits its game parent (Default)."""
import sys, re, json
from collections import defaultdict
DL, SCAN, AUDIT, OUT, OUTJ = sys.argv[1:6]
mod_of = {}
for l in open(DL, encoding='utf-8'):
    f = l.rstrip('\n').split('\t'); mod_of[f[3]] = f[1]
# load order from the audit's full load order table
order, inorder = {}, False
if AUDIT.endswith('.tsv'):  # tools/mods/final_order.tsv: pos, module, ...
    for l in open(AUDIT, encoding='utf-8'):
        f = l.split('	')
        if f[0].isdigit(): order[f[1]] = int(f[0])
for l in ([] if AUDIT.endswith('.tsv') else open(AUDIT, encoding='utf-8')):
    if l.startswith('### The full load order'): inorder = True
    elif inorder and l.startswith('## '): break
    m = re.match(r'\| (\d+) \| (~~)?`([^`]*)`', l) if inorder else None
    if m and not m.group(2):
        for mid in m.group(3).split(', '): order.setdefault(mid.strip(), int(m.group(1)))
OURS = {('PartySpeedModel', 'CalculateFinalSpeed'), ('PartySpeedModel', 'CalculateBaseSpeed'), ('MapVisibilityModel', 'GetPartySpottingRange'),
        ('VolunteerModel', 'GetDailyVolunteerProductionProbability'), ('VillageProductionCalculatorModel', 'CalculateDailyProductionAmount'),
        ('SettlementTaxModel', 'CalculateTownTax'), ('SettlementProsperityModel', 'CalculateProsperityChange'), ('SettlementProsperityModel', 'CalculateHearthChange'),
        ('SettlementLoyaltyModel', 'CalculateLoyaltyChange'), ('PartyMoraleModel', 'GetEffectivePartyMorale'), ('MobilePartyAIModel', 'GetBestInitiativeBehavior'),
        ('MapTrackModel', 'TrackTitle'), ('MapTrackModel', 'GetTrackScale'), ('MapTrackModel', 'GetTrackLife'), ('MapTrackModel', 'GetTrackDescription'),
        ('MapTrackModel', 'GetSkipTrackChance'), ('HeroAgentLocationModel', 'GetLocationForHero')}
classes = {}  # class -> (module id, root short, default base, {method: kind})
cur = None
for l in open(SCAN, encoding='utf-8'):
    f = l.rstrip('\n').split('\t')
    if f[0] == 'DLL': cur = f[1]; continue
    if f[0] != 'MODELM' or cur not in mod_of or re.search(r'\.v1\.4\.\d\.dll$', cur) \
            or re.search(r'/(TaleWorlds|SandBox|StoryMode|NavalDLC)[^/]*\.dll$', cur): continue  # some mods ship copies of the game's DLLs in bin (WarCryWarHornOrderHorns)
    cls, root, dflt, meth, kind = f[1:6]
    c = classes.setdefault(cls, [mod_of[cur], root.split('.')[-1], dflt.split('.')[-1], {}])
    c[3][meth] = kind
stacks = defaultdict(list)
for cls, (mid, root, dflt, meths) in classes.items():
    if mid in order: stacks[root].append((order[mid], mid, cls, dflt, meths))
for r in stacks: stacks[r].sort()
def walk(root, meth):
    """Top-down walk for one method: (winner text, does our Default postfix run, who is skipped)."""
    st = stacks.get(root, [])
    if not st: return 'native', True, []
    path = []
    for pos, mid, cls, dflt, meths in reversed(st):
        k = meths.get(meth)
        if k is None: k = 'inherit' if dflt != '-' else 'replace'
        path.append(f'{mid}:{k}')
        if k == 'replace': return path, False, []
        if k in ('base', 'inherit'): return path, True, [x[1] for x in st if x[0] < pos]
    return path, True, []
lines = ['| Rule (model) | Stack, bottom to top (load order) | Top for most methods |', '|---|---|---|']
for root in sorted(stacks):
    st = stacks[root]
    def summ(m):
        ks = list(m.values()); return 'stack' if ks.count('stack') >= max(ks.count('replace'), ks.count('base')) and ks else ('base' if ks.count('base') > ks.count('replace') else 'replace')
    lines.append(f"| {root} | " + ' → '.join(f'{mid} ({summ(m)})' for pos, mid, cls, d, m in st) + f" | {st[-1][1]} |")
lines += ['', '| Our postfix | Walk from the top | Does ours run? | Mods skipped below |', '|---|---|---|---|']
res = {}
for root, meth in sorted(OURS):
    path, runs, skipped = walk(root, meth)
    res[f'{root}.{meth}'] = {'runs': runs, 'path': path}
    lines.append(f"| {root}.{meth} | {' ↓ '.join(path) if isinstance(path, list) else path} | {'yes' if runs else '**no: re-attach**'} | {', '.join(skipped) or '-'} |")
open(OUT, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines) + '\n')
json.dump({'stacks': {r: [[p, m, c] for p, m, c, d, x in s] for r, s in stacks.items()}, 'ours': res}, open(OUTJ, 'w'), indent=1)
print(len(order), 'modules in order;', len(stacks), 'rules with mod models;', sum(1 for v in res.values() if not v['runs']), 'of', len(res), 'of our postfixes lost')
# every rule method: which mods' lines are silently lost (a replace above them, or a 'base' jump over them)
lost = []
for root, st in sorted(stacks.items()):
    meths = sorted(set(m for x in st for m in x[4]))
    for meth in meths:
        if meth.startswith('get_') and meth[4:5].isupper() and all(x[4].get(meth) in (None, 'replace') for x in st): pass
        path, runs, skipped = walk(root, meth)
        if not isinstance(path, list): continue
        depth = len(path)
        below = [x[1] for x in st[:len(st) - depth] if meth in x[4]]
        if path[-1].endswith(':replace'): below = [x[1] for x in st[:len(st) - depth] if meth in x[4]]
        elif skipped: below = [m for m in skipped if any(x[1] == m and meth in x[4] for x in st)]
        else: below = []
        if below: lost.append((root, meth, ' ↓ '.join(path), ', '.join(dict.fromkeys(below))))
with open(OUT, 'a', encoding='utf-8', newline='\n') as o:
    o.write('\n| Rule.method | Walk from the top | Mods whose line is lost |\n|---|---|---|\n')
    for r in lost: o.write(f'| {r[0]}.{r[1]} | {r[2]} | {r[3]} |\n')
print(len(lost), 'rule methods lose a mod line')
