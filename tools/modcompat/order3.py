"""Final load order + per-batch launcher lists (read-only on Modules).
python -I order3.py <Modules> MOD_AUDIT.md all_dlls.tsv all.tsv <outdir>
Order = the audit's load order, re-sorted only as far as two kinds of edge require:
  1. dependencies (DependedModule, and DependedModuleMetadatas order="LoadBeforeThis");
  2. rule stacking (1.5.7 AddModel stacks models in load order; the game uses the top): on each rule method, a mod whose
     model does not call down (it derives from native's Default, or replaces) must load BEFORE every mod whose model calls
     down, or it cuts them off. Two non-calling mods on one rule method are a true clash: the later one wins; listed.
Writes final_order.tsv, batch1..5.txt (one -ExtraModules line each: batches 1..N, in final order), clashes.tsv."""
import os, re, sys, json
import xml.etree.ElementTree as ET
from collections import defaultdict
M, AUDIT, DL, SCAN, OUT = sys.argv[1:6]
OFF = {'LevelUpNotifications': 'alternative (map only: a map-bar MapView tick that never runs in our world; R-163 B2, MOD_MAP_UI.md)', 'Bannerlord.LeaveOnClick': 'alternative (map only: leaves a settlement on a map click; R-163 B2, MOD_MAP_UI.md)', 'BetterPartyTooltip': 'alternative (map only: the map bar party tooltips; R-163 B2, MOD_MAP_UI.md)', 'Accompany': 'alternative (map only: acts only while the map screen is on top; R-163 B2, MOD_MAP_UI.md)', 'MLWReforged': 'alternative (save id 1436500013 clashes with ServeAsSoldier: the game throws at start; MOD_SAVES_1206.md, relay 12-06)', 'BellumCivile.NavalDLCPatch': 'bundled in Bellum 1.5.5', 'MBFastDialogue': 'alternative (ambient-talk 12-06: swaps the encounter menu id 16 of our hooks key on)'}
# Held out of the launch batches until updated or ported: each fails at load or start-up on 1.5.7 (metadata scan 12-06), so
# its batch would stop at the first launch. Their place in final_order.tsv stays, for when the fix lands.
HELD = {'Fourberie': 'TypeLoad: FModelCrime/FModelDiplo/FModelMapSpeed lack 1.5.7 abstract members; get Fourberie v1.5.7.2 (FourberieNaval asks for it)',
        'FourberieNaval': 'depends on Fourberie v1.5.7.2; the installed Fourberie is 1.4.5.1',
        'JackOfAllTrades': 'start-up: CampaignEvents.OnCharacterCreationIsOverEvent changed type; and 6 Harmony patches whose targets 1.5.7 removed',
        'WorkshopsAdvanced': 'start-up: a workshop event on CampaignEvents whose signature changed in 1.5.7; 12 missing members',
        'TakeHideouts': 'patches types 1.5.7 moved or removed (BanditsCampaignBehavior, HideoutMissionController, MapMobilePartyTrackerVM, PartyScreenManager); 55 missing refs'}
# 12-06: ClanControl and CustomFamily were false breakers (their loaders pick the clean v1.5 build); Living Wanderers and Promoted
# load through our CalradiaWorldEngine.Compat rewriter, which every batch carries right after the Bannerlord.* libraries.
COMPAT = 'CalradiaWorldEngine.Compat'
GAME = {'Bannerlord.Harmony', 'Native', 'SandBoxCore', 'BirthAndDeath', 'CustomBattle', 'Sandbox', 'StoryMode', 'NavalDLC', 'CalradiaWorldEngine'}
# 1. the audit's order and batches
BYNAME = {}
for l in open(os.environ.get('INSTALLED_TSV', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'installed_1205.tsv')), encoding='utf-8'):
    f = l.rstrip('\n').split('\t')
    if len(f) >= 6 and f[1] not in ('-', ''): BYNAME.setdefault(f[5].strip(), []).append(f[1])
base, batch, inorder, b = [], {}, False, 0
for l in open(AUDIT, encoding='utf-8'):
    if l.startswith('### The full load order'): inorder = True; continue
    if inorder and l.startswith('## '): break
    if not inorder: continue
    m = re.match(r'\*\*Batch (\d)', l)
    if m: b = int(m.group(1)); continue
    m = re.match(r'\| (\d+) \| (~~)?`([^`]*)` \| ([^|]*) \|', l)
    if m and not m.group(2):
        ids = m.group(3)
        if ids == '(module id not read)': ids = ', '.join(BYNAME.get(m.group(4).strip(), [])) or ids
        for mid in ids.split(', '):
            mid = mid.strip()
            if mid and mid not in batch and mid not in OFF: base.append(mid); batch[mid] = b
# installed modules: id -> folder, deps
inst, deps = {}, defaultdict(set)
for d in os.listdir(M):
    p = os.path.join(M, d, 'SubModule.xml')
    if not os.path.isfile(p): continue
    try: r = ET.fromstring(re.sub(r'^\s*<\?xml[^>]*\?>', '', open(p, 'rb').read().decode('utf-8-sig', errors='replace')))
    except Exception: continue
    i = r.find('Id')
    if i is None: continue
    mid = i.get('value'); inst.setdefault(mid, d)
    for x in r.iter('DependedModule'):
        if x.get('Optional', 'false').lower() != 'true': deps[mid].add(x.get('Id'))
    for x in r.iter('DependedModuleMetadata'):
        if (x.get('order') or '') == 'LoadBeforeThis' and (x.get('optional') or 'false').lower() != 'true': deps[mid].add(x.get('id'))
norm = lambda x: re.sub(r'[^a-z0-9]', '', x.lower())
byfolder = {}
for i, d in inst.items(): byfolder.setdefault(norm(d), i); byfolder.setdefault(norm(i), i)
for k, m in enumerate(base):
    if m not in inst and norm(m) in byfolder and byfolder[norm(m)] not in batch:
        nb = batch.pop(m); base[k] = byfolder[norm(m)]; batch[base[k]] = nb
ALIAS = {'zzzzzUniversal-Patch': 'zzzUniversalPatch', 'SpearRework Reforged': 'SpearRework'}  # 12-06 installs: new id; same id as Spear Rework 1.3.0
for k, m in enumerate(base):
    if m in ALIAS and ALIAS[m] not in batch:
        nb = batch.pop(m); base[k] = ALIAS[m]; batch[base[k]] = nb
base = [m for m in base if m in batch]
missing = [m for m in base if m not in inst and m not in GAME]
order0 = [m for m in base if m in inst or m in GAME]
pos0 = {m: i for i, m in enumerate(order0)}
# 2. rule-stacking edges
mod_of = {}
for l in open(DL, encoding='utf-8'):
    f = l.rstrip('\n').split('\t'); mod_of[f[3]] = f[1]
calls = defaultdict(lambda: defaultdict(set))  # (root, meth) -> kind -> modules
cur = None
for l in open(SCAN, encoding='utf-8'):
    f = l.rstrip('\n').split('\t')
    if f[0] == 'DLL': cur = f[1]; continue
    if f[0] != 'MODELM' or cur not in mod_of or re.search(r'\.v1\.4\.\d\.dll$', cur): continue
    mid = mod_of[cur]
    if mid not in pos0: continue
    calls[(f[2].split('.')[-1], f[4])][f[5]].add(mid)
edges = defaultdict(set)   # a -> b: a loads before b
depe = set()   # (a, b) that are dependencies, never broken
clashes = []
for (root, meth), k in calls.items():
    cutters = k.get('replace', set()) | k.get('base', set())
    for c in cutters:
        for s in k.get('stack', set()) - cutters: edges[c].add(s)
    if len(cutters) > 1:
        win = max(cutters, key=lambda m: pos0[m])
        clashes.append((root, meth, win, ', '.join(sorted(cutters - {win}, key=lambda m: pos0[m]))))
for m in order0:
    if m != 'CalradiaWorldEngine' and 'CalradiaWorldEngine' in pos0: edges[m].add('CalradiaWorldEngine'); depe.add((m, 'CalradiaWorldEngine'))
for m in order0:
    for d in deps[m]:
        if d in pos0: edges[d].add(m); depe.add((d, m))
def sccs():
    idx, low, st, on, out, n = {}, {}, [], set(), [], [0]
    sys.setrecursionlimit(10000)
    def go(v):
        idx[v] = low[v] = n[0]; n[0] += 1; st.append(v); on.add(v)
        for w in edges[v]:
            if w not in idx: go(w); low[v] = min(low[v], low[w])
            elif w in on: low[v] = min(low[v], idx[w])
        if low[v] == idx[v]:
            c = []
            while True:
                w = st.pop(); on.discard(w); c.append(w)
                if w == v: break
            if len(c) > 1: out.append(set(c))
    for v in order0:
        if v not in idx: go(v)
    return out
broken = []
for comp in sccs():
    for a in comp:
        for c in list(edges[a]):
            if c in comp and (a, c) not in depe and pos0[a] > pos0[c]:
                edges[a].discard(c); broken.append((a, c))
# 3. stable topological sort (Kahn, ties by the audit's position); a cycle keeps the audit's order for its members
indeg = defaultdict(int)
for a in edges:
    for c in edges[a]: indeg[c] += 1
import heapq
heap = [(pos0[m], m) for m in order0 if indeg[m] == 0]; heapq.heapify(heap)
final, done = [], set()
while len(final) < len(order0):
    if not heap:
        # stalled in a cycle: release the earliest module whose unmet edges are all rule edges
        left = [x for x in order0 if x not in done]
        unmet = {x: [a for a in edges if x in edges[a] and a not in done] for x in left}
        cand = [x for x in left if all((a, x) not in depe for a in unmet[x])] or left
        x = min(cand, key=lambda x: pos0[x])
        broken += [(a, x) for a in unmet[x]]
        indeg[x] = 0; heapq.heappush(heap, (pos0[x], x))
    _, m = heapq.heappop(heap)
    if m in done: continue
    done.add(m); final.append(m)
    for c in edges[m]:
        indeg[c] -= 1
        if indeg[c] == 0: heapq.heappush(heap, (pos0[c], c))
cyc = [f'{a} before {c} (rule edge given up in a cycle)' for a, c in broken]
moved = sum(1 for a in edges for c in edges[a] if pos0[a] > pos0[c])
os.makedirs(OUT, exist_ok=True)
with open(os.path.join(OUT, 'final_order.tsv'), 'w', encoding='utf-8', newline='\n') as o:
    o.write('pos\tmodule\tfolder\tbatch\taudit_pos\theld\n')
    for i, m in enumerate(final, 1): o.write(f'{i}\t{m}\t{inst.get(m, m)}\t{batch[m]}\t{pos0[m] + 1}\t{HELD.get(m, "")}\n')
for n in range(1, 6):
    ids = [m for m in final if batch[m] <= n and m not in GAME and m not in HELD]
    libs = 0
    while libs < len(ids) and ids[libs].startswith('Bannerlord.'): libs += 1
    ids.insert(libs, COMPAT)   # before every other author's mod: it rewrites the allowlisted ones as they load
    open(os.path.join(OUT, f'batch{n}.txt'), 'w', encoding='utf-8', newline='\n').write('*'.join(ids) + '\n')
with open(os.path.join(OUT, 'clashes.tsv'), 'w', encoding='utf-8', newline='\n') as o:
    o.write('rule\tmethod\twinner (loads later)\tlosers\n')
    for c in sorted(clashes): o.write('\t'.join(c) + '\n')
json.dump({'missing': missing, 'cycle': cyc, 'off': OFF, 'held': HELD}, open(os.path.join(OUT, 'order_notes.json'), 'w'), indent=1)
print(len(final), 'modules;', moved, 'edges that reordered the audit order;', len(clashes), 'true clashes;', len(cyc), 'in cycles;', 'not installed:', missing)
