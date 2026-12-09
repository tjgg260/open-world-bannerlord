"""Inspect before the build (R-132 M5; roadmap/WORLD_PREVIEW_PLAN.md section 5 M5 and 8.5).

The plan is the builder's dry run, made by tools/world/preview_build.py --plan ... --stop-after-plan: its folder holds the world as
proposed (wi.py's --overlay: <out>/<module folder>) and plan_manifest.tsv (what it wrote, with sha1, and what it read).

  python -I wi.py stages <module> <world>                         the stage -> files -> parts -> rules table (stages.tsv x claims.tsv x part_rules.tsv)
  python -I wi.py plan   <module> <world> --overlay DIR           what the plan changes against the module: files, stages, parts, rules
  python -I wi.py ab     <module> <world> --overlay DIR           plan against build: the pieces (1 cm, 0.01 deg), the fine ground (1 cm),
                                                                  the water tables; the changed-tile sheet (changed_tiles.png)
  python -I wi.py pass   <module> <world> --overlay DIR [--base findings.tsv] [--all]
                                                                  the rules the plan's changes call for (or all) on the plan, against the last
                                                                  build's findings; writes the PASS line (wi_pass_<world>.txt beside the module)
  python -I wi.py passcheck <module> <world> --args "<builder args>" [--enforce]
                                                                  the build wrapper's check: is there a PASS for this code, these flags and inputs?

The PASS line's hash is sha1 over: the code (git tree id of tools/world at HEAD, '+dirty' with changes under it), the builder's
args (as the plan's manifest records them, '--stop-after-plan' taken out), and each input the plan read outside Modules (its path,
bytes and mtime). passcheck recomputes it from the same three. Report-only by default (exit 0): the plan's 8.5, "report-only for the
next two real builds, then enforced"."""
import hashlib
import os
import re
import subprocess
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
NL, TAB = chr(10), chr(9)
TOL_M, TOL_DEG = 0.01, 0.01
SCENE_OWNER = 'scene.xscene'   # the source the resolver gives the world scene's own entities (not the settlements' packs)
# The world scene's groups a plan makes again (build_native_scene.PLAN_GROUPS beyond the packs and water): their pieces have no
# settlement, so a pass judges them by their group, the kind the resolver gives them (rules.OWNERS takes it as an owner).
PLANNED_SCENE = ('scene:cwe_lg_farms', 'scene:cwe_road_puddles')


def owner_of(row):
    """The owner a pass judges a piece under: its settlement or tile, or its planned scene group (PLANNED_SCENE)."""
    return row[4] if row[1] == SCENE_OWNER and row[4] in PLANNED_SCENE else row[3]
SCENE_KEY = re.compile(r'^scene/\d+:')
PLAN_FLAG = '--stop-after-plan'


# ---------------------------------------------------------------- the tables

def load_tsv(name):
    rows = []
    for l in open(os.path.join(HERE, name), encoding='utf-8').read().splitlines():
        if l.strip() and not l.startswith('#'):
            rows.append(l.split(TAB))
    return rows


def part_rules():
    """{part: [rules]} from part_rules.tsv."""
    return {r[0]: [x for x in r[1].split(',') if x] for r in load_tsv('part_rules.tsv')}


def stages():
    """[dict(stage, in_plan, writes [regex], note)] from stages.tsv."""
    return [dict(stage=r[0], in_plan=r[1] == 'yes', writes=[w.strip() for w in r[2].split(' | ') if w.strip()], note=(r + [''])[3])
            for r in load_tsv('stages.tsv')]


def _rx(pattern, world):
    return re.compile(pattern.replace('{w}', re.escape(world)) + r'\Z')


def claim_of(rel, world, claims):
    """The first claims.tsv row whose pattern matches the module-relative path (with '/'), or None."""
    rel = rel.replace(os.sep, '/')
    for c in claims:
        if _rx(c['pattern'], world).match(rel):
            return c
    return None


def stage_of(rel, world, st):
    rel = rel.replace(os.sep, '/')
    return [s['stage'] for s in st if any(_rx(w, world).match(rel) for w in s['writes'])]


def stage_table(world):
    """The joined table: one row per stage and file pattern -> claim status, part, rules."""
    import contract
    claims, pr = contract.load_claims(), part_rules()
    out = []
    for s in stages():
        for w in s['writes']:
            sample = w.replace('{w}', world).replace(r'\.', '.').replace(r'-?\d+_-?\d+', '0_0').replace(r'r_-?\d+_-?\d+', 'r_0_0')
            sample = re.sub(r'\[A-Za-z0-9_\]\+', 'x', sample).replace(r'\d*', '').replace('.*', 'x')
            c = claim_of(sample, world, claims)
            part = c['by'] if c and c['status'] == 'read' else ''
            out.append(dict(stage=s['stage'], in_plan=s['in_plan'], file=w, status=c['status'] if c else 'UNCLAIMED',
                            part=part or (c['by'] if c else ''), rules=pr.get(part, [])))
    return out


# ---------------------------------------------------------------- the plan's manifest

class Manifest:
    def __init__(self, path):
        self.path = path
        self.module = self.overlay = self.world = self.args = ''
        self.writes, self.deletes, self.reads, self.mreads = [], [], [], []
        for l in open(path, encoding='utf-8').read().splitlines():
            if l.startswith('# '):
                k, _, v = l[2:].partition(TAB)
                if k in ('module', 'overlay', 'world', 'args'):
                    setattr(self, k, v)
                continue
            if not l.strip() or l.startswith('#'):
                continue
            f = l.split(TAB)
            if f[0] == 'write':
                self.writes.append(dict(stage=f[1], rel=f[2], bytes=int(f[3]), sha1=f[4]))
            elif f[0] == 'delete':
                self.deletes.append(f[2])
            elif f[0] == 'read':
                self.reads.append(dict(stage=f[1], path=f[2], bytes=int(f[3]), mtime=int(f[4])))
            elif f[0] == 'mread':
                self.mreads.append(dict(stage=f[1], rel=f[2], bytes=int(f[3]), mtime=int(f[4])))


def manifest_of(overlay):
    """plan_manifest.tsv beside the overlay (the plan's <out>), or inside it."""
    for p in (os.path.join(os.path.dirname(os.path.normpath(overlay)), 'plan_manifest.tsv'), os.path.join(overlay, 'plan_manifest.tsv')):
        if os.path.exists(p):
            return Manifest(p)
    raise SystemExit(f'no plan_manifest.tsv beside {overlay}: make the plan with preview_build.py --plan')


def sha1_file(p):
    h = hashlib.sha1()
    with open(p, 'rb') as f:
        for b in iter(lambda: f.read(1 << 22), b''):
            h.update(b)
    return h.hexdigest()


def changes(module, world, man):
    """Each file the plan wrote, against the module's: new, changed or same; with its stage(s), claim, part and rules."""
    import contract
    claims, pr, st = contract.load_claims(), part_rules(), stages()
    out = []
    for w in man.writes:
        mp = os.path.join(module, w['rel'])
        if not os.path.exists(mp):
            ch = 'new'
        elif os.path.getsize(mp) != w['bytes'] or sha1_file(mp) != w['sha1']:
            ch = 'changed'
        else:
            ch = 'same'
        c = claim_of(w['rel'], world, claims)
        part = c['by'] if c and c['status'] == 'read' else ''
        out.append(dict(rel=w['rel'].replace(os.sep, '/'), change=ch, stage=','.join(stage_of(w['rel'], world, st)) or w['stage'],
                        status=c['status'] if c else 'UNCLAIMED', part=part or (c['by'] if c else ''), rules=pr.get(part, [])))
    return out


def build_started(module, man):
    """When the module's last build began, as near as its files tell: the earliest mtime of the module's own copies of the files the
    plan writes (the build wrote them all). None with none."""
    ts = [os.path.getmtime(os.path.join(module, w['rel'])) for w in man.writes if os.path.exists(os.path.join(module, w['rel']))]
    return min(ts) if ts else None


def rewritten_inputs(module, man, slack=120):
    """The module files the plan read that the last build (or anything since) wrote: a build read them as they were before it, the
    plan reads them as it left them, so the plan may not match its build there. -> [mread rows], newest first."""
    t0 = build_started(module, man)
    if t0 is None:
        return []
    return sorted((r for r in man.mreads if r['mtime'] >= t0 - slack), key=lambda r: -r['mtime'])


def rules_for(rows):
    """The rules a plan's changed files call for, in wi rules' default order."""
    want = {r for x in rows if x['change'] != 'same' for r in x['rules']}
    order = default_rules()
    return [r for r in order if r in want] + sorted(want - set(order))


def default_rules():
    import inspect
    import rules as R
    m = re.search(r"--only', default='([^']+)'", inspect.getsource(R.main))
    return m.group(1).split(',') if m else []


def changed_owners(rows, world):
    """The settlements and tiles whose packs the plan changed (the pack's name without the world): S1 / S2 / W8 judge only these."""
    out = set()
    for x in rows:
        m = re.match(r'StreamPacks/' + re.escape(world) + r'/([A-Za-z0-9_]+)\.pack\Z', x['rel'])
        if m and x['change'] != 'same':
            out.add(m.group(1))
    return out


# ---------------------------------------------------------------- plan against build

def rot_deg(A, B):
    """The angle between two frames' rotations (their 3 x 3 parts, scale taken out), in degrees."""
    def unit(R):
        R = np.asarray(R, np.float64)[:3, :3]
        n = np.linalg.norm(R, axis=0)
        n[n < 1e-12] = 1.0
        return R / n
    D = unit(A).T @ unit(B)
    c = (np.trace(D) - 1.0) / 2.0
    return float(np.degrees(np.arccos(np.clip(c, -1.0, 1.0))))


def scale_of(R):
    return np.linalg.norm(np.asarray(R, np.float64)[:3, :3], axis=0)


def pair(rows_a, rows_b):
    """Pairs of row indices by (src, key) and the order within each repeated key; and the unpaired of each side."""
    def keyed(rows):
        seen, out = {}, {}
        for i, r in enumerate(rows):
            # (the world scene's own entities are keyed by their index among the scene's top-level ones, which a plan's re-made groups
            # shift: paired by their name and order instead -- vc11 dry run 12: 7,547 unpaired on each side)
            k = (r[1], SCENE_KEY.sub('scene/', r[2]) if r[1] == SCENE_OWNER else r[2])
            n = seen.get(k, 0)
            seen[k] = n + 1
            out[(k[0], k[1], n)] = i
        return out
    A, B = keyed(rows_a), keyed(rows_b)
    both = sorted(set(A) & set(B), key=lambda k: A[k])
    return [(A[k], B[k], k) for k in both], [A[k] for k in A if k not in B], [B[k] for k in B if k not in A]


def instance_diffs(rows_p, M_p, rows_b, M_b, tol_m=TOL_M, tol_deg=TOL_DEG, groups=None):
    """Plan (p) against build (b), each a list of rows (#, src, key, owner, kind, name) and an (n, 3, 4) array of frames. Only the
    source groups in both are compared (groups: or these); a group only the build has is 'not planned'. ->
    dict(pairs, diffs [(src, key, name, dt_m, rot_deg, scale_rel, at)], plan_only [(src, key, name, at)], build_only [...],
    not_planned {src: n})."""
    gp, gb = {r[1] for r in rows_p}, {r[1] for r in rows_b}
    keep = (gp & gb) if groups is None else set(groups)
    ip = [i for i, r in enumerate(rows_p) if r[1] in keep]
    ib = [i for i, r in enumerate(rows_b) if r[1] in keep]
    prs, only_p, only_b = pair([rows_p[i] for i in ip], [rows_b[i] for i in ib])
    diffs, owners = [], set()
    for a, b, k in prs:
        pa, pb = ip[a], ib[b]
        A, B = M_p[pa], M_b[pb]
        dt = float(np.linalg.norm(np.asarray(A[:3, 3], np.float64) - np.asarray(B[:3, 3], np.float64)))
        dr = rot_deg(A, B)
        sa, sb = scale_of(A), scale_of(B)
        ds = float(np.max(np.abs(sa - sb) / np.maximum(sb, 1e-9)))
        if dt > tol_m or dr > tol_deg or ds > 1e-4:
            diffs.append((k[0], k[1], rows_p[pa][5], dt, dr, ds, tuple(float(v) for v in B[:3, 3])))
            owners.add(owner_of(rows_p[pa]))
    owners |= {owner_of(rows_p[ip[i]]) for i in only_p} | {owner_of(rows_b[ib[i]]) for i in only_b}
    owners.discard('')
    owners.discard(SCENE_OWNER)    # (the world scene's own pieces are not planned: roads, countryside, the template's spawn sets)
    not_planned = {}
    for r in rows_b:
        if r[1] not in keep:
            not_planned[r[1]] = not_planned.get(r[1], 0) + 1
    return dict(pairs=len(prs), diffs=diffs, owners=owners,
                plan_only=[(rows_p[ip[i]][1], rows_p[ip[i]][2], rows_p[ip[i]][5], tuple(float(v) for v in M_p[ip[i]][:3, 3])) for i in only_p],
                build_only=[(rows_b[ib[i]][1], rows_b[ib[i]][2], rows_b[ib[i]][5], tuple(float(v) for v in M_b[ib[i]][:3, 3])) for i in only_b],
                not_planned=not_planned)


def _fine_meta(d):
    return dict(l.split(' ', 1) for l in open(os.path.join(d, 'meta.txt'), encoding='utf-8').read().splitlines() if ' ' in l)


def node_heights(d, name):
    """One fine node's heights (metres, x-major as stored), decoded with that folder's own meta."""
    m = _fine_meta(d)
    V, hmin, hmax = int(m['V']), float(m['hmin']), float(m['hmax'])
    a = np.fromfile(os.path.join(d, name), dtype='<u2').reshape(V, V).astype(np.float64)
    return hmin + a / 65535.0 * (hmax - hmin)


def ground_diffs(module, overlay, world, tol=TOL_M):
    """Each fine node the plan wrote, against the module's: its largest height difference and how many samples differ by over tol.
    -> [(node, max_dz, n_over, n, dz array or None)]."""
    dp, db = os.path.join(overlay, f'terrain_fine_{world}'), os.path.join(module, f'terrain_fine_{world}')
    out = []
    if not os.path.isdir(dp):
        return out
    for name in sorted(f for f in os.listdir(dp) if f.endswith('.u16')):
        node = name[:-4]
        if not os.path.exists(os.path.join(db, name)):
            out.append((node, float('inf'), -1, 0, None))
            continue
        hp, hb = node_heights(dp, name), node_heights(db, name)
        if hp.shape != hb.shape:
            out.append((node, float('inf'), -1, hp.size, None))
            continue
        dz = hp - hb
        out.append((node, float(np.max(np.abs(dz))), int(np.sum(np.abs(dz) > tol)), dz.size, dz))
    return out


NUMC = re.compile(r'-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?')


def table_diffs(path_p, path_b, tol=TOL_M):
    """Two TSV tables row by row: rows whose numbers differ by over tol, or whose text differs; counts of rows only on one side.
    -> (n_rows_p, n_rows_b, [(row, field, plan, build)])."""
    def rows(p):
        return [l for l in open(p, encoding='utf-8').read().splitlines() if l.strip() and not l.startswith('#')] if os.path.exists(p) else []
    a, b = rows(path_p), rows(path_b)
    diffs = []
    for i, (x, y) in enumerate(zip(a, b)):
        fx, fy = x.split(TAB), y.split(TAB)
        for j, (u, v) in enumerate(zip(fx, fy)):
            if u == v:
                continue
            if NUMC.fullmatch(u) and NUMC.fullmatch(v):
                if abs(float(u) - float(v)) > tol:
                    diffs.append((i, j, u, v))
            else:
                diffs.append((i, j, u, v))
        if len(fx) != len(fy):
            diffs.append((i, -1, len(fx), len(fy)))
    return len(a), len(b), diffs


def node_of(x, y, node_size, origin=(0.0, 0.0)):
    return f'{int((x - origin[0]) // node_size)}_{int((y - origin[1]) // node_size)}'


def tile_sheet(gd, moved, out, node_size, origin=(0.0, 0.0), cols=4, px=240):
    """The changed-tile sheet: one picture per changed fine node -- its height change (blue lower, red higher, white within 1 cm;
    full colour at 0.5 m) and the pieces that moved in it (black dots) -- labelled; and nodes with moved pieces but no ground change.
    -> the number of tiles drawn (0: nothing written)."""
    from PIL import Image, ImageDraw
    tiles = {}
    for node, mx, n_over, n, dz in gd:
        if n_over != 0:
            tiles[node] = dict(dz=dz, label=f'{node}  ground: {"new" if dz is None else f"{n_over:,} samples, up to {mx:.2f} m"}', dots=[])
    for d in moved:
        x, y = d[-1][0], d[-1][1]
        node = node_of(x, y, node_size, origin)
        t = tiles.setdefault(node, dict(dz=None, label=f'{node}', dots=[]))
        t['dots'].append((x, y))
    if not tiles:
        return 0
    imgs = []
    for node in sorted(tiles, key=lambda k: tuple(int(v) for v in k.split('_'))):
        t = tiles[node]
        im = Image.new('RGB', (px, px + 20), (255, 255, 255))
        if t['dz'] is not None:
            dz = np.clip(t['dz'].T[::-1, :] / 0.5, -1.0, 1.0)            # stored x-major; north up
            small = dz < -TOL_M / 0.5
            big = dz > TOL_M / 0.5
            rgb = np.full(dz.shape + (3,), 255, np.uint8)
            rgb[big, 1] = rgb[big, 2] = (255 * (1 - dz[big])).astype(np.uint8)
            rgb[small, 0] = rgb[small, 1] = (255 * (1 + dz[small])).astype(np.uint8)
            im.paste(Image.fromarray(rgb).resize((px, px)), (0, 20))
        dr = ImageDraw.Draw(im)
        nx_, ny_ = (int(v) for v in node.split('_'))
        for x, y in t['dots']:
            u = (x - origin[0] - nx_ * node_size) / node_size * px
            v = px - (y - origin[1] - ny_ * node_size) / node_size * px + 20
            dr.ellipse((u - 2, v - 2, u + 2, v + 2), fill=(0, 0, 0))
        if t['dots']:
            t['label'] += f'  pieces moved: {len(t["dots"])}'
        dr.text((3, 3), t['label'][:46], fill=(0, 0, 0))
        dr.rectangle((0, 20, px - 1, px + 19), outline=(120, 120, 120))
        imgs.append(im)
    rows_ = (len(imgs) + cols - 1) // cols
    sheet = Image.new('RGB', (cols * px, rows_ * (px + 20)), (230, 230, 230))
    for k, im in enumerate(imgs):
        sheet.paste(im, ((k % cols) * px, (k // cols) * (px + 20)))
    sheet.save(out)
    return len(imgs)


# ---------------------------------------------------------------- the PASS line

def code_id(root):
    """The code the build runs: git tree id of tools/world at HEAD, '+dirty' if anything under it is changed or new."""
    def git(*a):
        return subprocess.run(['git', '-C', root] + list(a), capture_output=True, text=True).stdout.strip()
    tree = git('rev-parse', 'HEAD:tools/world') or 'nogit'
    dirty = git('status', '--porcelain', '--', 'tools/world')
    return tree + ('+dirty' if dirty else '')


def norm_args(args):
    """The builder's args as a build would run them: the plan's flag out, whitespace collapsed."""
    return ' '.join(x for x in (args or '').split() if x != PLAN_FLAG)


def inputs_now(reads):
    """[(path, bytes, mtime)] of the plan's inputs as they are now (missing: -1, -1)."""
    out = []
    for r in reads:
        p = r['path']
        out.append((p, os.path.getsize(p), int(os.path.getmtime(p))) if os.path.exists(p) else (p, -1, -1))
    return out


def pass_hash(code, args, inputs):
    h = hashlib.sha1()
    h.update(('code ' + code + NL).encode())
    h.update(('args ' + norm_args(args) + NL).encode())
    for p, n, t in sorted(inputs):
        h.update(f'in {os.path.normcase(p)} {n} {t}{NL}'.encode())
    return h.hexdigest()


def pass_file(module, world):
    return os.path.join(module, f'wi_pass_{world}.txt')


def write_pass(path, verdict, digest, code, args, inputs, detail):
    with open(path, 'w', encoding='utf-8', newline='') as f:
        f.write(f'{verdict} {digest}{NL}')
        f.write(f'# code{TAB}{code}{NL}# args{TAB}{norm_args(args)}{NL}')
        for line in detail:
            f.write(f'# {line}{NL}')
        for p, n, t in sorted(inputs):
            f.write(f'in{TAB}{p}{TAB}{n}{TAB}{t}{NL}')


def read_pass(path):
    """-> dict(verdict, hash, code, args, inputs [(path, bytes, mtime)]) or None."""
    if not os.path.exists(path):
        return None
    lines = open(path, encoding='utf-8').read().splitlines()
    if not lines:
        return None
    v, _, h = lines[0].partition(' ')
    d = dict(verdict=v, hash=h.strip(), code='', args='', inputs=[], settings=None)
    for l in lines[1:]:
        if l.startswith('# settings' + TAB):
            d['settings'] = l.split(TAB, 1)[1]
        elif l.startswith('# code' + TAB):
            d['code'] = l.split(TAB, 1)[1]
        elif l.startswith('# args' + TAB):
            d['args'] = l.split(TAB, 1)[1]
        elif l.startswith('in' + TAB):
            f = l.split(TAB)
            d['inputs'].append((f[1], int(f[2]), int(f[3])))
    return d


def settings_verdict(verdict, d, need):
    """D137: an OK pass judged with the shipping profile only (no '# settings' line, or 'shipping profile only') warns; for a batch
    build (need) it is refused."""
    if d is None or verdict != 'OK':
        return verdict
    s = d.get('settings')
    if s and s != 'shipping profile only':
        return verdict
    why = 'the pass judged the shipping profile only (wi pass --settings <the batch file>)'
    return f'NO SETTINGS: {why}' if need else f'OK (WARNING: {why})'


def check_pass(pf, code, args):
    """The wrapper's verdict: ('OK' | 'NO PASS' | 'FAIL' | 'STALE: ...', detail)."""
    d = read_pass(pf)
    if d is None:
        return 'NO PASS', f'no {os.path.basename(pf)}: run wi.py pass on the plan first'
    now = [(p, os.path.getsize(p), int(os.path.getmtime(p))) if os.path.exists(p) else (p, -1, -1) for p, _, _ in d['inputs']]
    why = []
    if d['code'] != code:
        why.append(f'code {d["code"]} -> {code}')
    if norm_args(d['args']) != norm_args(args):
        why.append('builder args differ')
    changed = [p for (p, n, t), (_, n2, t2) in zip(sorted(d['inputs']), sorted(now)) if (n, t) != (n2, t2)]
    if changed:
        why.append(f'{len(changed)} inputs changed (e.g. {changed[0]})')
    if why:
        return 'STALE: ' + '; '.join(why), d['hash']
    if pass_hash(code, args, now) != d['hash']:
        return 'STALE: hash', d['hash']
    return ('OK' if d['verdict'] == 'PASS' else 'FAIL'), d['hash']


# ---------------------------------------------------------------- commands

def cmd_stages(a, rest):
    t = stage_table(a.world)
    print(f'{"stage":40s} {"plan":4s} {"status":10s} {"part":22s} rules  -- file')
    for r in t:
        print(f'{r["stage"][:40]:40s} {"yes" if r["in_plan"] else "no":4s} {r["status"]:10s} {r["part"][:22]:22s} {",".join(r["rules"]) or "-"}  -- {r["file"]}')
    bad = [r for r in t if r['status'] == 'UNCLAIMED']
    if bad:
        print(f'stages: {len(bad)} file patterns no claim covers (contract C1 would fail them)')
    return 1 if bad else 0


GATE_FILE = 'plan_gate.tsv'


def gate_of(world, findings, base, whole, owners, settings=None):
    """The pass's whole gate from its files, with today's accept rows: (code, lines). findings: the plan's findings.tsv; base: the
    run it is compared with (None: every unknown fail counts); whole: the whole built world's S1/S2/W8 (None: not run); owners: the
    settlements and tiles the plan judged (None: all, so whole adds nothing). wi pass ends on it and wi plan prints it again, so a
    lane files its accept rows before a build slot claims (coordinator-3 11-30: vc13's noown gate hid 120 new findings)."""
    import findings as fz
    known = fz.load_known()
    new, old, expired, nf, buckets = [], [], [], None, None
    if findings and os.path.exists(findings):
        F = fz.read_tsv(findings)
        fz.with_ids([g for g in F if not g.get('sid')], world)
        expired = fz.mark(F, known)
        if base and os.path.exists(base):
            B = fz.read_tsv(base)
            fz.with_ids([g for g in B if not g.get('sid')], world)
            c = fz.compare(B, F)
            new, old, buckets = c['new'], fz.old_blocking(c['kept']), c['buckets']
        else:
            nf = sum(1 for g in F if g['sev'] == 'fail' and not g.get('known'))
            old = fz.old_blocking([g for g in F if not g.get('known')])
    if whole and os.path.exists(whole) and owners is not None:
        wf = fz.read_tsv(whole)
        fz.with_ids([g for g in wf if not g.get('sid')], world)
        expired += [k for k in fz.mark(wf, known) if k not in expired]
        judged = set(owners)
        old = old + fz.old_blocking([g for g in wf if not g.get('known') and not judged & set(re.findall(r'\(([^()]*)\)', g['obj']))])
    return fz.gate(new, old, expired, nf, settings=settings, buckets=buckets)


def write_gate_file(out_dir, world, findings, base, whole, owners, settings=''):
    with open(os.path.join(out_dir, GATE_FILE), 'w', encoding='utf-8', newline='') as f:
        for k, v in (('world', world), ('findings', findings or ''), ('base', base or ''), ('whole', whole or ''),
                     ('owners', '*' if owners is None else ','.join(owners)), ('settings', settings)):
            f.write(f'{k}{TAB}{v}{NL}')


def plan_gate(out_dir, manifest_path):
    """wi plan's gate lines: the last wi pass of this plan judged again with today's accept rows, or why there is none."""
    p = os.path.join(out_dir, GATE_FILE)
    if not os.path.exists(p):
        return ['gate: not judged yet: wi pass on this plan counts its blocking new findings']
    d = dict(l.split(TAB, 1) for l in open(p, encoding='utf-8').read().splitlines() if TAB in l)
    fp = d.get('findings') or None
    stale = fp and os.path.exists(fp) and os.path.exists(manifest_path) and os.path.getmtime(fp) < os.path.getmtime(manifest_path)
    owners = None if d.get('owners') == '*' else [o for o in d.get('owners', '').split(',') if o]
    import spawned
    was = d.get('settings', '') or 'shipping profile only'
    _, lines = gate_of(d.get('world', ''), fp, d.get('base') or None, d.get('whole') or None, owners, settings=was)
    note = 'the last wi pass, with today\'s accept rows' + (' -- STALE: the plan is newer than it, wi pass again' if stale else '')
    warn = []
    if spawned.OVERLAY[0] and spawned.overlay_label() != was:
        warn.append(f'  WARNING: that pass judged with {was}; this call names {spawned.overlay_label()}: wi pass --settings again')
    if was == 'shipping profile only':
        warn.append("  WARNING: the pass judged the shipping profile only; a batch's gate needs wi pass --settings <its settings file> (D137)")
    return [lines[0] + f' ({note})'] + lines[1:-1] + warn + lines[-1:]     # (the GATE line stays last)


def cmd_plan(a, rest):
    if not a.overlay:
        raise SystemExit('wi plan needs --overlay (the plan folder)')
    man = manifest_of(a.overlay)
    rows = changes(a.module, a.world, man)
    rr = rules_for(rows)
    st = stages()
    unplanned = sorted({s['stage'] for s in st if not s['in_plan']})
    out = os.path.join(os.path.dirname(os.path.normpath(a.overlay)), 'plan_report.tsv')
    with open(out, 'w', encoding='utf-8', newline='') as f:
        f.write(f'# file{TAB}change{TAB}stage{TAB}claim{TAB}part{TAB}rules{NL}')
        for r in rows:
            f.write(f'{r["rel"]}{TAB}{r["change"]}{TAB}{r["stage"]}{TAB}{r["status"]}{TAB}{r["part"]}{TAB}{",".join(r["rules"])}{NL}')
    n = {k: sum(1 for r in rows if r['change'] == k) for k in ('new', 'changed', 'same')}
    print(f'plan: {len(rows)} files written ({n["new"]} new, {n["changed"]} changed, {n["same"]} same); '
          f'{len({r["part"] for r in rows if r["change"] != "same" and r["part"]})} parts changed; rules to run: {",".join(rr) or "none"}')
    for r in rows:
        if r['change'] != 'same':
            print(f'  {r["change"]:8s} {r["rel"][:70]:70s} {r["stage"][:36]:36s} {r["part"]}')
    owners = sorted(changed_owners(rows, a.world))
    print(f'plan: settlements and tiles changed: {len(owners)}{(" (" + ", ".join(owners[:12]) + (" ..." if len(owners) > 12 else "") + ")") if owners else ""}')
    print(f'plan: stays the last build\'s (not in a plan): {"; ".join(unplanned)}')
    rw = rewritten_inputs(a.module, man)
    if rw:
        import datetime
        print(f'plan: WARNING {len(rw)} of the {len(man.mreads)} module files the plan read were written by the last build or since '
              f'(the build read them as they were before it; the plan may differ from it there):')
        for r in rw[:40]:
            print(f'  {datetime.datetime.fromtimestamp(r["mtime"]).strftime("%m-%d %H:%M:%S")}  {r["stage"]:8s} {r["rel"]}')
    else:
        print(f'plan: none of the {len(man.mreads)} module files the plan read was written by the last build')
    for l in plan_gate(os.path.dirname(os.path.normpath(a.overlay)), man.path):
        print('plan: ' + l if not l.startswith(' ') else l)
    print(f'plan: report {out}')
    return 0


def cmd_ab(a, rest):
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--tol-m', type=float, default=TOL_M)
    ap.add_argument('--tol-deg', type=float, default=TOL_DEG)
    ap.add_argument('--build', default=None, help='the built world to compare with (default: the module itself, as kit read it)')
    b = ap.parse_args(rest)
    if not a.overlay:
        raise SystemExit('wi ab needs --overlay (the plan folder)')
    P = wi.Loaded(a.world, a.overlay, flora=False)
    B = wi.Loaded(a.world, None, flora=False)
    rows_p, rows_b = list(P.rows), list(B.rows)
    d = instance_diffs(rows_p, P.M, rows_b, B.M, b.tol_m, b.tol_deg)
    gd = ground_diffs(a.module, a.overlay, a.world, b.tol_m)
    tabs = []
    for t in (f'water_planes_{a.world}.tsv', f'water_ribbons_{a.world}.tsv', f'float_native_ground_{a.world}.tsv',
              f'native_settlements_{a.world}.tsv', f'native_props_{a.world}.tsv'):
        if os.path.exists(os.path.join(a.overlay, t)):
            tabs.append((t,) + table_diffs(os.path.join(a.overlay, t), os.path.join(a.module, t), b.tol_m))
    field = []
    fp, fb = os.path.join(a.overlay, f'water_field_{a.world}.bin'), os.path.join(a.module, f'water_field_{a.world}.bin')
    if os.path.exists(fp) and os.path.exists(fb):
        x, y = np.fromfile(fp, np.uint8), np.fromfile(fb, np.uint8)
        field = [(x.size, y.size, int(np.sum(x[:min(x.size, y.size)] != y[:min(x.size, y.size)])) + abs(x.size - y.size))]
    out_dir = os.path.dirname(os.path.normpath(a.overlay))
    with open(os.path.join(out_dir, 'ab.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write(f'# what{TAB}src{TAB}key{TAB}name{TAB}dt_m{TAB}rot_deg{TAB}scale_rel{TAB}x{TAB}y{TAB}z{NL}')
        for s, k, nm, dt, dr, ds, at in d['diffs']:
            f.write(f'moved{TAB}{s}{TAB}{k}{TAB}{nm}{TAB}{dt:.4f}{TAB}{dr:.4f}{TAB}{ds:.6f}{TAB}{at[0]:.2f}{TAB}{at[1]:.2f}{TAB}{at[2]:.2f}{NL}')
        for what, lst in (('plan_only', d['plan_only']), ('build_only', d['build_only'])):
            for s, k, nm, at in lst:
                f.write(f'{what}{TAB}{s}{TAB}{k}{TAB}{nm}{TAB}{TAB}{TAB}{TAB}{at[0]:.2f}{TAB}{at[1]:.2f}{TAB}{at[2]:.2f}{NL}')
        for node, mx, n_over, n, _dz in gd:
            if n_over:
                f.write(f'ground{TAB}terrain_fine{TAB}{node}{TAB}{TAB}{mx:.4f}{TAB}{TAB}{TAB}{n_over}{TAB}{n}{TAB}{NL}')
        for t, n_p, n_b, td in tabs:
            for i, j, u, v in td:
                f.write(f'table{TAB}{t}{TAB}row {i} field {j}{TAB}{TAB}{TAB}{TAB}{TAB}{u}{TAB}{v}{TAB}{NL}')
    import grounds
    meta = _fine_meta(os.path.join(a.module, f'terrain_fine_{a.world}')) if os.path.isdir(os.path.join(a.module, f'terrain_fine_{a.world}')) else {}
    node_size = float(meta.get('node_size', 1628.0))
    cx0, cy0 = grounds.window_origin(a.module, a.world)
    fox, foy = (float(v) for v in meta.get('origin', '0 0').split())
    ntiles = tile_sheet(gd, d['diffs'] + d['plan_only'] + d['build_only'], os.path.join(out_dir, 'changed_tiles.png'), node_size,
                        (fox - cx0, foy - cy0))
    n_ground = sum(1 for g in gd if g[2])
    n_tab = sum(len(t[3]) + abs(t[1] - t[2]) for t in tabs)
    agree = not d['diffs'] and not d['plan_only'] and not d['build_only'] and not n_ground and not n_tab and not (field and field[0][2])
    print(f'ab: {d["pairs"]:,} pieces paired; {len(d["diffs"])} moved by over {b.tol_m * 100:.0f} cm or {b.tol_deg} deg, '
          f'{len(d["plan_only"])} only in the plan, {len(d["build_only"])} only in the build')
    print(f'ab: fine ground: {len(gd)} nodes in the plan, {n_ground} differ by over {b.tol_m * 100:.0f} cm'
          + (f' (worst {max(g[1] for g in gd):.3f} m)' if gd else ''))
    for t, n_p, n_b, td in tabs:
        print(f'ab: {t}: {n_p} rows planned, {n_b} built, {len(td)} fields differ')
    if field:
        print(f'ab: water field: {field[0][0]:,} bytes planned, {field[0][1]:,} built, {field[0][2]:,} differ')
    if d['not_planned']:
        print(f'ab: not in the plan (the last build\'s): {sum(d["not_planned"].values()):,} pieces in {len(d["not_planned"])} groups '
              f'({", ".join(sorted(d["not_planned"])[:8])}{" ..." if len(d["not_planned"]) > 8 else ""})')
    print(f'ab: changed-tile sheet: {ntiles} tiles' + (f' -> {os.path.join(out_dir, "changed_tiles.png")}' if ntiles else ''))
    print(f'ab: {"AGREE: plan and build within " + str(b.tol_m * 100) + " cm and " + str(b.tol_deg) + " deg" if agree else "DIFFER: every difference is in " + os.path.join(out_dir, "ab.tsv")}')
    return 0 if agree else 1


def cmd_pass(a, rest):
    import argparse
    import wi
    ap = argparse.ArgumentParser()
    ap.add_argument('--base', default=None, help="the last build's findings.tsv (new findings fail); 'build': the same rules on the built world, cached per code")
    ap.add_argument('--all', action='store_true', help='every rule, not only the ones the plan calls for')
    ap.add_argument('--repo', default=os.path.abspath(os.path.join(HERE, '..', '..', '..')))
    ap.add_argument('--out', default=None, help='the PASS file (default: wi_pass_<world>.txt in the module)')
    ap.add_argument('--sameness-base', default=None, help="R-138: the sameness baseline every score must hold (default: "
                    "sameness_baseline_<world>.tsv beside this file, when there is one)")
    ap.add_argument('--no-sameness', action='store_true', help='skip the sameness gate (4-10 min on the valley)')
    ap.add_argument('--no-old', action='store_true', help="skip the whole built world's old visible floats and burials (a test's own world)")
    b, more = ap.parse_known_args(rest)
    if not a.overlay:
        raise SystemExit('wi pass needs --overlay (the plan folder)')
    man = manifest_of(a.overlay)
    rows = changes(a.module, a.world, man)
    rr = default_rules() if b.all else rules_for(rows)
    out_dir = os.path.dirname(os.path.normpath(a.overlay))
    d = wi.world_dir(a.world, a.overlay)
    if not os.path.exists(os.path.join(d, 'instances.npz')) or os.path.getmtime(os.path.join(d, 'instances.npz')) < os.path.getmtime(man.path):
        print('pass: the plan\'s tables are older than its manifest: wi kit on the plan first', flush=True)
        wi.cmd_kit(a)
    # The batch's settings (D137): the props game code makes are judged as the batch's switches make them. Their layer is named by
    # the settings file (spawned.layer_name), so the plan's and the build's are made here once per file when missing.
    import spawned
    if spawned.OVERLAY[0]:
        for ov in (a.overlay, None):
            if ov is None and not os.path.exists(os.path.join(wi.world_dir(a.world), 'instances.npz')):
                continue
            if spawned.load(wi.world_dir(a.world, ov)) is None:
                print(f"pass: the {'plan' if ov else 'build'}'s spawned layer with {spawned.overlay_tag()} first", flush=True)
                spawned.build(a.module, a.world, overlay=ov, variant='')
    else:
        print("pass: WARNING no --settings: the spawners judge the shipping profile's switches; a batch's gate needs its settings file (D137)")
    # The settlements and tiles the plan changes: those whose pieces moved, came or went against the build's (the packs' bytes are
    # no guide: the same pieces packed again never matched, vc11 dry run 9, and all 71 settlements were judged in 455 s).
    if os.path.exists(os.path.join(wi.world_dir(a.world), 'instances.npz')):
        Pw, Bw = wi.Loaded(a.world, a.overlay, flora=False), wi.Loaded(a.world, None, flora=False)
        owners = sorted(instance_diffs(list(Pw.rows), Pw.M, list(Bw.rows), Bw.M)['owners'])
        del Pw, Bw
    else:
        owners = sorted(changed_owners(rows, a.world))     # (no kit of the build: its changed packs, by their bytes)
    # A changed fine node changes the seat of whatever stands on it: its pieces' owners are judged too (and only they: with nothing
    # standing on the changed ground, S1 / S2 / W8 judge nothing rather than the whole world -- vc11 dry run 8 took 461 s so).
    gd = ground_diffs(a.module, a.overlay, a.world)
    chn = {g[0] for g in gd if g[2]}
    if chn:
        meta = _fine_meta(os.path.join(a.overlay, f'terrain_fine_{a.world}'))
        import grounds
        cx0, cy0 = grounds.window_origin(a.overlay, a.world)
        fox, foy = (float(v) for v in meta['origin'].split())
        Wp = wi.Loaded(a.world, a.overlay, flora=False)
        ns_, o_ = float(meta['node_size']), (fox - cx0, foy - cy0)
        for k, row in enumerate(Wp.rows):
            if owner_of(row) and node_of(float(Wp.M[k][0, 3]), float(Wp.M[k][1, 3]), ns_, o_) in chn:
                owners.append(owner_of(row))
        owners = sorted(set(owners))
    code = 0
    findings = os.path.join(out_dir, 'plan_findings.tsv')
    base = b.base
    if rr:
        import copy
        import rules
        sel = ['--only', ','.join(rr)] + ([] if b.all else ['--owners', ','.join(owners) or '__none__']) + more
        base = b.base
        if base == 'build':
            # The same rules, owners and code on the built world: run against run is then the plan's doing, not a rule-set's
            # (vc11 dry run 9 against an older merged table: 312 "new" findings from rules that had changed since). Cached per code.
            key = hashlib.sha1(('\t'.join([code_id(b.repo), spawned.overlay_tag()] + sel)).encode()).hexdigest()[:12]
            base = os.path.join(wi.world_dir(a.world), f'base_{key}.tsv')
            if not os.path.exists(base):
                print(f'pass: the same rules on the build first -> {base}', flush=True)
                ab_ = copy.copy(a)
                ab_.overlay = None
                rules.main(ab_, sel + ['--out', base])
        code = rules.main(a, sel + ['--out', findings] + (['--base', base] if base else [])) or 0
    same = sameness_gate(a, b, out_dir)
    if same and same[1]:
        code = code or 1
    # Old visible floats and burials fail the gate too (relay 11-30: the D050 stilt hut floated in vc12 through a pass): the plan
    # judges only the settlements and tiles it changes, so S1 and S2 run once on the whole built world (cached per code) and its
    # visible ones of the owners the plan did not judge are counted here (the judged ones are rules.main's: findings.old_blocking).
    whole = None
    if not b.no_old and os.path.exists(os.path.join(wi.world_dir(a.world), 'instances.npz')):
        import copy
        import findings as fz
        import rules
        full = ['--only', 'S1,S2,W8']     # (D134: native whole buildings standing in water a player sees block too)
        key = hashlib.sha1(('\t'.join([code_id(b.repo), spawned.overlay_tag()] + full)).encode()).hexdigest()[:12]
        whole = os.path.join(wi.world_dir(a.world), f'whole_{key}.tsv')
        if not os.path.exists(whole):
            print(f'pass: S1 and S2 on the whole built world first (old visible floats and burials) -> {whole}', flush=True)
            ab_ = copy.copy(a)
            ab_.overlay = None
            rules.main(ab_, full + ['--out', whole])
        wf = fz.read_tsv(whole)
        fz.with_ids([g for g in wf if not g.get('sid')], a.world)
        fz.mark(wf, fz.load_known())
        judged = set(owners) if not b.all else None
        rest = [g for g in wf if not g.get('known') and (judged is None or not judged & set(re.findall(r'\(([^()]*)\)', g['obj'])))]
        old = fz.old_blocking(rest)
        print(f'pass: the whole built world (S1, S2), owners the plan did not judge:')
        fz.print_old(rest, old, [])
        if old:
            code = code or 1
    # One last line with every cause (coordinator-3 11-30), and the same file wi plan reads to print it again.
    gowners = None if b.all else owners
    write_gate_file(out_dir, a.world, findings if rr else None, base, whole, gowners, spawned.overlay_label())
    gcode, glines = gate_of(a.world, findings if rr else None, base, whole, gowners, settings=spawned.overlay_label())
    print('pass: ' + glines[0])
    print(glines[-1])
    code = 1 if (code or gcode) else 0
    code_ = code_id(b.repo)
    ins = inputs_now(man.reads + ([dict(path=spawned.OVERLAY[0])] if spawned.OVERLAY[0] else []))   # (a changed settings file: STALE)
    digest = pass_hash(code_, man.args, ins)
    verdict = 'PASS' if code == 0 else 'FAIL'
    pf = b.out or pass_file(a.module, a.world)
    write_pass(pf, verdict, digest, code_, man.args, ins,
               [f'world\t{a.world}', f'plan\t{a.overlay}', f'rules\t{",".join(rr) or "none"}', f'owners\t{",".join(owners)}',
                f'base\t{base or "none (no run-against-run: every finding counts)"}', f'findings\t{findings if rr else "none"}',
                f'sameness\t{"none (no baseline)" if not same else os.path.basename(same[0]) + ": " + ("FELL " + str(len(same[1])) if same[1] else "held")}',
                f'settings\t{spawned.overlay_label()}'])
    print(f'wi pass: {verdict} {digest} ({len(rr)} rules{", " + str(len(owners)) + " settlements and tiles" if owners else ""}; '
          f'code {code_}; {len(ins)} inputs) -> {pf}')
    return 0 if verdict == 'PASS' else 1


def sameness_baseline(world, given=None):
    """The sameness baseline a plan of this world must hold: the one given, else sameness_baseline_<world>.tsv here, else None."""
    if given:
        return given
    p = os.path.join(HERE, f'sameness_baseline_{world}.tsv')
    return p if os.path.exists(p) else None


def sameness_gate(a, b, out_dir):
    """R-138 (the relay, 11-29: "no fall is accepted"): the plan's sameness score against its world's baseline. -> None (no
    baseline, or --no-sameness) or (baseline, [fallen (what, measure, base, now)]). A kind the plan does not hold is named, not a fall."""
    sb = None if b.no_sameness else sameness_baseline(a.world, b.sameness_base)
    if not sb:
        return None
    import sameness
    R = sameness.measure(a.module, a.world, a.overlay)
    out = os.path.join(out_dir, 'plan_sameness.tsv')
    sameness.write(R, out)
    now, base = sameness.load(out), sameness.load(sb)
    fell = sameness.against(now, base)
    for w, m, was, why in sameness.unjudged(now, base):
        print(f'pass: sameness NOT JUDGED {w} {m}: {was} -> {why} (not a fall)')
    for w, m, was, v in fell:
        print(f'pass: sameness FELL {w} {m}: {was} -> {v}')
    print(f"pass: sameness against {os.path.basename(sb)}: {'FELL ' + str(len(fell)) if fell else 'held'} -> {out}", flush=True)
    return sb, fell


def cmd_passcheck(a, rest):
    import argparse
    ap = argparse.ArgumentParser()
    ap.add_argument('--args', default='', help="the builder's args, as the build runs them")
    ap.add_argument('--repo', default=os.path.abspath(os.path.join(HERE, '..', '..', '..')))
    ap.add_argument('--pass-file', default=None)
    ap.add_argument('--enforce', action='store_true', help='exit 1 unless OK (report-only without it)')
    ap.add_argument('--need-settings', action='store_true', help="a batch build: a pass judged with the shipping profile only is refused (D137)")
    b = ap.parse_args(rest)
    pf = b.pass_file or pass_file(a.module, a.world)
    verdict, detail = check_pass(pf, code_id(b.repo), b.args)
    verdict = settings_verdict(verdict, read_pass(pf), b.need_settings)
    print(f'wi passcheck: {verdict} ({detail}){"" if b.enforce else " -- report-only"}')
    return 0 if (verdict.startswith('OK') or not b.enforce) else 1
