r"""The oddity gate (the user, 2026-11-05: "Can you not simulate what a build will look like and check for oddities?").
One offline report run by the wrapper after every build: PASS / FAIL per check with the worst examples (place, settlement id
and name) and a summary line. Report only -- it never stops or rolls back a build. Design: the coordinator's group notes,
s1_oddity_gate_design.md.

  python -I oddity_gate.py <module dir> <scene> [--logs DIR] [--wrapper-out FILE] [--state JSON] [--no-save] [--only A,B]

A. From the build's own logs (tools/handoff/<stage>_<scene>.log): gates, navmesh joins and islands, open water edges, dry
   bridges, ports on their water, ridge passes, the shelf, switches that ran, port road grades, falls, ship lanes, stage exits.
B. Offline scans of the written world: ships off their water (port packs), floating props (every pack), perched and buried
   water planes (water_planes_<scene>.tsv against the fine heights), flora in water and the ground gate (the stats log),
   ridge beds (the ridge lines' points against the fine heights).

Regressions: each run's numbers go to --state (default C:\Users\tjgg2\cwe_world_cache\oddity_<scene>.json); the one before is
kept as <state>.prev.json and read back, so a check with a baseline FAILs when it gets worse beyond its tolerance."""
import argparse, json, math, os, re, sys, time
import xml.etree.ElementTree as ET
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
TAB, NL = chr(9), chr(10)
SEA_DEFAULT = 26.9
RIDGE_ALLOW = {36}   # CLOSED ridge lines accepted (line 36 by village_A6_2, coordinator 2026-11-05)
DOORS_KNOWN = re.compile(r'541 doors, 357 moved more than 0\.25 m, 11 without a current passage')
# A switch on the builder's command line and the log line that shows it ran (A9: build 70's --water-sea-fine never ran).
SWITCH_LINES = {
    '--water-sea-fine': r'water fill: --water-sea-fine ',
    '--river-nav-cut': r'river nav cut: ',
    '--river-shelf-past-band': r'river shelf past the band: ',
    '--port-sea-from-map': r'\(coast from the map: --port-sea-from-map\)',
    '--ship-lanes-plan': r'ship lanes plan: ',
    '--water-falls': r'water falls: ',
    '--river-plan-dump': r'river plan: input dumped to ',
    '--water-fill-dump': r'water fill: ',
}
# Flags whose only print sites are branches a good build doesn't take (an error, a rare path): not expected in the log.
A9_IGNORE = {'--river-floodplain', '--flora-workers', '--weight-level-nodes', '--river-plan-stop', '--water-fill-stop',
             '--far-budget-trees'}   # (ground_stats prints that one only when the flag is OFF: a hint)
FLAG_RE = re.compile(r'--[a-z][a-z0-9-]+')


def flag_print_sites(src_dir):
    """{flag: [(file, line, the string's text)]}: every print / log / out call in tools/world/*.py whose string parts name the flag
    (the AST, so docstrings, comments and help texts don't count; write() into files doesn't either)."""
    import ast, glob
    sites = {}
    for fn in glob.glob(os.path.join(src_dir, '*.py')):
        if os.path.basename(fn) == 'oddity_gate.py':
            continue
        try:
            tree = ast.parse(open(fn, encoding='utf-8').read())
        except (SyntaxError, UnicodeDecodeError):
            continue
        for node in ast.walk(tree):
            if not isinstance(node, ast.Call):
                continue
            f = node.func
            name = f.id if isinstance(f, ast.Name) else f.attr if isinstance(f, ast.Attribute) else ''
            if name not in ('print', 'log', 'out'):
                continue
            for c in (c for a in node.args for c in ast.walk(a)):
                if isinstance(c, ast.Constant) and isinstance(c.value, str):
                    for fl in FLAG_RE.findall(c.value):
                        sites.setdefault(fl, []).append((os.path.basename(fn), node.lineno, c.value.strip()))
    return sites


FLOAT_SKIP = re.compile(r'(emitter|light|_fire|torch|smoke|bird|cloud|flag|banner|_rope|vfx|particle|sound|decal|_fog|water_)', re.I)


class Report:
    def __init__(self, prev):
        self.prev, self.now, self.rows = prev or {}, {}, []

    def check(self, key, ok, line, examples=(), value=None, name=None):
        if value is not None:
            self.now[name or key] = value   # (name: the key the next run's prev_of reads)
        self.rows.append((key, ok, line, list(examples)))

    def prev_of(self, key):
        return self.prev.get(key)

    def print(self, title):
        fails = [r for r in self.rows if r[1] is False]
        for key, ok, line, ex in self.rows:
            tag = 'PASS' if ok is True else 'FAIL' if ok is False else 'INFO'
            print(f'{tag}  {key}: {line}')
            for e in ex[:5]:
                print(f'        {e}')
        print(f'oddity gate {title}: {sum(1 for r in self.rows if r[1] is True)} pass, {len(fails)} FAIL, '
              f'{sum(1 for r in self.rows if r[1] is None)} info' + (': ' + ', '.join(r[0] for r in fails) if fails else ''))


def read(path):
    return open(path, encoding='utf-8', errors='replace').read() if os.path.exists(path) else None


def last(pattern, text, flags=re.M):
    m = None
    for m in re.finditer(pattern, text or '', flags):
        pass
    return m


def settlement_names(modules):
    names = {}
    for mod in ('SandBox', 'NavalDLC'):
        p = os.path.join(modules, mod, 'ModuleData', 'settlements.xml')
        t = read(p) or ''
        for m in re.finditer(r'id="([^"]+)"\s+name="\{=[^}]*\}([^"]*)"', t):
            names[m.group(1)] = m.group(2)
    return names


def settlement_points(M, scene):
    out = []
    p = os.path.join(M, f'native_settlements_{scene}.tsv')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        f = line.rstrip(NL).split(TAB)
        if len(f) >= 7 and not line.startswith('#'):
            try:
                out.append((f[0], float(f[2]), float(f[3]), f[1]))
            except ValueError:
                pass
    return out


class Places:
    def __init__(self, M, scene, modules):
        self.pts, self.names = settlement_points(M, scene), settlement_names(modules)

    def near(self, x, y):
        if not self.pts:
            return '-'
        sid, sx, sy, _ = min(self.pts, key=lambda q: (q[1] - x) ** 2 + (q[2] - y) ** 2)
        base = sid[:-5] if sid.endswith('_port') else sid
        nm = self.names.get(sid) or self.names.get(base) or ''
        return f'{sid}{" (" + nm + (" port" if sid.endswith("_port") else "") + ")" if nm else ""} {math.hypot(sx - x, sy - y):.0f} m'


# ---------------------------------------------------------------- A: the logs

def check_logs(R, logs, scene, wrapper_out, P, preview=False):
    L = lambda stage: read(os.path.join(logs, f'{stage}_{scene}.log'))
    build, gates_log, lanes_log, stats_log = L('build'), L('gates'), L('shiplanes'), L('stats')
    if build is None:
        R.check('A0 build log', False, f'no build_{scene}.log in {logs}')
        return
    # A1 gates (A1-A3, A12, A13 and B: full builds only -- the preview stops before the navmesh)
    m = last(r'^(\d+) gates, (\d+) broken', gates_log)
    if preview:
        pass
    elif m:
        n, b = int(m.group(1)), int(m.group(2))
        p = R.prev_of('gates')
        R.check('A1 gates', b == 0 and (p is None or n >= p), f'{n} gates, {b} broken' + (f' (previous {p})' if p is not None else ''), value=n, name='gates')
    else:
        R.check('A1 gates', False, 'no "N gates, B broken" line in the gates log')
    # A2 navmesh joined
    nj = re.findall(r'SETTLEMENT NAVMESH NOT JOINED[^\n]*', build)
    if not preview:
        R.check('A2 settlement navmesh joined', not nj, 'no NOT JOINED line' if not nj else f'{len(nj)} NOT JOINED lines', [s[:200] for s in nj], value=len(nj))
    # A3 islands
    m = last(r'navmesh islands: (\d+) towns / castles / villages / ports cut off from their land; (\d+) hideouts', build)
    if preview:
        pass
    elif m:
        k = int(m.group(1)) + int(m.group(2))
        R.check('A3 navmesh islands', k == 0, m.group(0)[16:], value=k)
    else:
        R.check('A3 navmesh islands', None, 'no islands line')
    # A4 open water edges (the last report: after the redo when there is one)
    m = last(r'^water edges (?:after the redo )?on the final heights: (\d+) planes with an open edge, ([\d.]+) km open', build)
    if m:
        km = float(m.group(2)); p = R.prev_of('open_edge_km')
        R.check('A4 open water edges', p is None or km <= p * 1.2 + 0.5, f'{m.group(1)} planes, {km:.2f} km open' + (f' (previous {p:.2f} km)' if p is not None else ''), value=km, name='open_edge_km')
    # A5 dry bridges (not counting those over sea-level ground, where the sea stands)
    m = last(r'^bridges (?:after the redo|on the final heights): (\d+) of (\d+) with water under their middle; dry: ([^\n]*)', build)
    if m:
        wet, n = int(m.group(1)), int(m.group(2))
        u = re.search(r'of the dry, (\d+) over ground under the sea', m.group(3))
        dry = n - wet - (int(u.group(1)) if u else 0)
        p = R.prev_of('dry_bridges')
        R.check('A5 dry bridges', p is None or dry <= p, f'{dry} of {n} dry, not over sea-level ground' + (f' (previous {p})' if p is not None else ''), value=dry, name='dry_bridges')
    # A6 ports on their water
    ports = re.findall(r'^settlement (\S+_port) \([^)]*\): [^\n]*level offset (-?[\d.]+) m([^\n]*)', build, re.M)
    off = [(pid, dz) for pid, dz, rest in ports if 'its water on the sea' not in rest]
    R.check('A6 ports on their water', bool(ports) and not off, f'{len(ports) - len(off)} of {len(ports)} ports levelled onto the sea',
            [f'{pid} level offset {dz} m, levelled to the land ({P.names.get(pid[:-5], "")} port)' for pid, dz in off], value=len(off))
    # A7 ridge passes
    ridges = re.findall(r'^  ridge line (\d+) \((\d+),(\d+)\)[^\n]*', build, re.M)
    closed = [(int(n), x, y, l) for (n, x, y), l in zip(ridges, re.findall(r'^  ridge line [^\n]*', build, re.M)) if '(CLOSED)' in l]
    bad = [c for c in closed if c[0] not in RIDGE_ALLOW]
    if ridges:
        R.check('A7 ridge passes', not bad, f'{len(ridges)} ridge lines, {len(closed)} CLOSED ({len(closed) - len(bad)} accepted)',
                [f'line {n} ({x},{y}) near {P.near(float(x), float(y))}: {l.strip()[:140]}' for n, x, y, l in bad], value=len(bad))
    # A8 the shelf kept off settlements and roads
    m = last(r'river shelf past the band: [^\n]*held by the lock within 70 m: (\d+) settlement, (\d+) road vertices \(never lowered\); lowered settlement / road vertices (\d+) / (\d+)', build)
    if m:
        k = int(m.group(3)) + int(m.group(4))
        R.check('A8 shelf off settlements and roads', k == 0, f'lowered settlement / road vertices {m.group(3)} / {m.group(4)}', value=k)
    # A9 switches that ran (generic, the coordinator 2026-11-05): every flag on the builder's command line whose code prints its
    # name (flag_print_sites) must show that text in some stage log; plus SWITCH_LINES for confirmations that don't name the flag.
    m = re.search(r'^builder args: ([^\n]*)', build, re.M)
    if m:
        args = set(m.group(1).split())
        logs_all = NL.join(read(os.path.join(logs, f)) or '' for f in os.listdir(logs) if f.endswith(f'_{scene}.log'))
        sites = flag_print_sites(HERE)
        checked, silent = 0, []
        for fl in sorted(a_ for a_ in args if a_.startswith('--') and a_ not in A9_IGNORE):
            pats = []
            if fl in SWITCH_LINES:
                pats.append(SWITCH_LINES[fl])
            # a site's text from its start up to the flag (the f-string's constant chunk), as the log shows it
            pats += [re.escape(t[:t.index(fl) + len(fl)].split(NL)[-1][-80:]) for _, _, t in sites.get(fl, ())]
            if not pats:
                continue
            checked += 1
            if not any(re.search(pt, logs_all) for pt in pats):
                where = sites.get(fl, [('(table)', 0, SWITCH_LINES.get(fl, ''))])[0]
                silent.append(f'{fl}: on, but no line of its in any stage log (e.g. {where[0]}:{where[1]} "{where[2][:70]}")')
        R.check('A9 switches that ran', (not silent) if not preview else None, f'{checked} of {sum(1 for a_ in args if a_.startswith("--"))} flags have a known line; '
                + (f'{len(silent)} silent' if silent else 'all printed'), silent, value=len(silent))
    else:
        R.check('A9 switches that ran', None, 'no "builder args:" line (a builder before the gate): not checked')
    # A10 port road grades
    gr = [(m_.group(1), float(m_.group(2)), m_.group(0)) for m_ in re.finditer(r'^port road grade: (\S+) [^\n]*steepest 20 m ([\d.]+) deg[^\n]*', build, re.M)]
    if gr:
        steep = [g for g in gr if g[1] > 15.0]
        R.check('A10 port road grades', not steep, f'{len(gr)} ports, steepest {max(g[1] for g in gr):.1f} deg', [g[2][:200] for g in steep], value=max(g[1] for g in gr))
    # A11 falls
    m = last(r'^water falls: (\d+) fall sheets', build)
    if m:
        n = int(m.group(1)); p = R.prev_of('falls')
        R.check('A11 falls', None if p is None or n <= p * 1.5 else False, f'{n} fall sheets' + (f' (previous {p})' if p is not None else ''), value=n, name='falls')
    if preview:
        return
    # A12 ship lanes
    m = last(r'ship lanes old \(campaign lines\) vs new \(the plan\) on the same world: ([\d.]+) km in \d+ nodes -> ([\d.]+) km', lanes_log)
    g = last(r'ship lanes \(plan\): GATE (\d+) chains \(([\d.]+) km\)', lanes_log)
    if m:
        a_, b_ = float(m.group(1)), float(m.group(2)); p = R.prev_of('lanes_km')
        R.check('A12 ship lanes', b_ >= a_ and (p is None or b_ >= p - 1.0), f'old {a_:.1f} km -> new {b_:.1f} km' + (f', GATE {g.group(1)} chains ({g.group(2)} km) reach no mouth' if g else '')
                + (f' (previous {p:.1f} km)' if p is not None else ''), value=b_, name='lanes_km')
    else:
        m = last(r'ship lanes[^\n]*?([\d.]+) km', lanes_log)
        R.check('A12 ship lanes', None, f'old lanes only: {m.group(0)[:120]}' if m else 'no ship lanes log line')
    # A13 stage exits
    if wrapper_out:
        wo = read(wrapper_out) or ''
        bad = []
        for mm in re.finditer(r'(\w+)_' + re.escape(scene) + r'\.log: exit (\d+)', wo):
            stage, code = mm.group(1), int(mm.group(2))
            if code != 0 and not (stage == 'doors' and DOORS_KNOWN.search(L('doors') or '')):
                bad.append(f'{stage}: exit {code}')
        R.check('A13 stage exits', not bad, 'every stage exit 0 (doors\' known exit 1 aside)' if not bad else ', '.join(bad), value=len(bad))
    # B7 / B5 from the stats log (ground_stats world)
    if stats_log:
        m = last(r'^gate: (\d+)/(\d+) gated regions pass', stats_log)
        if m:
            n = int(m.group(1)); p = R.prev_of('ground_gate')
            R.check('B7 ground gate', p is None or n >= p - 2, f'{n}/{m.group(2)} gated regions pass' + (f' (previous {p})' if p is not None else ''), value=n, name='ground_gate')


# ---------------------------------------------------------------- B: the written world

def fine_sampler(M, scene):
    from fine_heights import FineGrid
    try:
        fg = FineGrid(M, scene)
    except Exception as e:
        print(f'(no fine heights: {e})')
        return None
    return fg.height


def pack_pieces(path):
    data = open(path, 'rb').read()
    i = 0
    while i < len(data):
        j = data.index(b'\n', i); i = j + 1
        j = data.index(b'\n', i); n = int(data[i:j]); i = j + 1
        yield data[i:i + n]
        i += n


def pack_entities(path):
    """Every piece's top-level entities in a stream pack: (label, x, y, z, mobility) in world metres. A piece's transform carries
    the settlement's rotation (rotation_euler z, radians: town_B1 -1.634); its children are in the piece's frame."""
    num = lambda s: [float(v) for v in s.replace(',', ' ').split()]
    for xml in pack_pieces(path):
        try:
            root = ET.fromstring(xml)
        except ET.ParseError:
            continue
        for piece in root.iter('game_entity'):
            if not (piece.get('name') or '').startswith('cwe_piece_'):
                continue
            t = piece.find('transform')
            if t is None:
                continue
            px, py, pz = num(t.get('position'))
            rz = num(t.get('rotation_euler') or '0 0 0')[2]
            c, s_ = math.cos(rz), math.sin(rz)
            kids = piece.find('children')
            for e in (kids.findall('game_entity') if kids is not None else ()):
                te = e.find('transform')
                if te is None or te.get('position') is None:
                    continue
                x, y, z = num(te.get('position'))
                yield (e.get('old_prefab_name') or e.get('prefab') or e.get('name') or '?', px + c * x - s_ * y, py + s_ * x + c * y, pz + z, e.get('mobility'))


_RIVER_LEVELS = {}


def river_levels(logs, scene):
    """{port id: its river's level} from the build log's "river port: <id>: re-levelled ... onto its river at L m" lines."""
    if logs is None:
        return {}
    if (logs, scene) not in _RIVER_LEVELS:
        build = read(os.path.join(logs, f'build_{scene}.log')) or ''
        _RIVER_LEVELS[(logs, scene)] = {m.group(1): float(m.group(2)) for m in re.finditer(
            r'^river port: (\S+): re-levelled [-+][\d.]+ m onto its river at ([-\d.]+) m', build, re.M)}
    return _RIVER_LEVELS[(logs, scene)]


B2_FRAME = [False]   # --b2-frame (audit 11-27, default off)
B5_TREES_ZERO = [False]   # --b5-trees-zero (audit 11-27 (b), default off): B5 fails on any tree texel over fine water


def check_packs(R, M, scene, P, sea, height, logs=None):
    packs = os.path.join(M, 'StreamPacks', scene)
    if not os.path.isdir(packs):
        R.check('B1 ships on their water', None, f'no {packs}')
        return
    t0 = time.time()
    hull = re.compile(r'^(ship_[a-z]|ship_sled|ship_build_|boat|.*_boat)', re.I)
    off_ports, floating, nents = [], [], 0
    # (audit 11-27) the packs are scene metres, the fine grid map metres: a window build's props were looked up 11-16 km
    # off, so B2 judged only the props written past the window (its 80 m 'ruin' stood off the world). --b2-frame fixes it.
    ox, oy = window_origin(M, scene) if B2_FRAME[0] else (0.0, 0.0)
    span = None
    if B2_FRAME[0]:
        try:
            sys.path.insert(0, os.path.join(HERE, 'checks'))
            from fine_util import FineHeights
            fh_ = FineHeights(M, scene)
            span = (fh_.ox - ox, fh_.oy - oy, fh_.ox - ox + fh_.nodes * fh_.node, fh_.oy - oy + fh_.nodes * fh_.node)
        except Exception:
            span = None
    off_world = 0
    for fn in sorted(os.listdir(packs)):
        if not fn.endswith('.pack'):
            continue
        ents = list(pack_entities(os.path.join(packs, fn)))
        nents += len(ents)
        if fn.endswith('_port.pack'):
            # (a river port, --port-river-level: its hulls float on its river's level, from the build log's "river port:" line)
            lvl = river_levels(logs, scene).get(fn[:-5], sea)
            hs = [z - lvl for lab, x, y, z, mob in ents if hull.match(lab) and not lab.startswith('ship_build_scaffolding')]
            if hs:
                med = float(np.median(hs))
                if med > 3.0 or med < -8.0:
                    x_, y_ = np.mean([e[1] for e in ents]), np.mean([e[2] for e in ents])
                    off_ports.append((abs(med), f'{fn[:-5]}: {len(hs)} hulls, median {med:+.1f} m over ' + ('its river' if fn[:-5] in river_levels(logs, scene) else 'the sea') + ' ({P.near(x_, y_)})'))
        if height is None:
            continue
        pos = np.array([(x, y, z) for lab, x, y, z, mob in ents]) if ents else np.zeros((0, 3))
        for k, (lab, x, y, z, mob) in enumerate(ents):
            if FLOAT_SKIP.search(lab):
                continue
            if span is not None and not (span[0] <= x <= span[2] and span[1] <= y <= span[3]):
                off_world += 1
                continue
            g = height(x + ox, y + oy)
            if g is None:
                continue   # (no fine node here: not judged)
            over = z - max(g, sea)
            if over <= 4.0:
                continue
            d2 = (pos[:, 0] - x) ** 2 + (pos[:, 1] - y) ** 2
            under = (d2 < 36.0) & (pos[:, 2] >= z - 9.0) & (pos[:, 2] <= z + 0.5)
            under[k] = False
            if under.any():
                continue
            floating.append((over, lab, x, y, z, fn[:-5]))
    R.check('B1 ships on their water', not off_ports, f'{len(off_ports)} ports with their hulls off the water ({time.time() - t0:.0f} s for {nents} entities)',
            [s for _, s in sorted(off_ports, reverse=True)], value=len(off_ports))
    if height is not None:
        p = R.prev_of('floating')
        floating.sort(reverse=True)
        R.check('B2 floating props', None if p is None else len(floating) <= p + 10,
                f'{len(floating)} top-level props over 4 m above the ground or sea with nothing under them' + (f' (previous {p})' if p is not None else ' (no baseline yet)')
                + (f'; {off_world} props written past the fine ground (off the world, not judged)' if B2_FRAME[0] else ''),
                [f'{o:.1f} m: {lab} in {pk} at ({x:.0f},{y:.0f}) z {z:.1f} near {P.near(x, y)}' for o, lab, x, y, z, pk in floating], value=len(floating), name='floating')


def check_planes(R, M, scene, P, sea, height):
    p = os.path.join(M, f'water_planes_{scene}.tsv')
    if height is None or not os.path.exists(p):
        R.check('B4 buried water planes', None, 'no planes file or fine heights')
        return
    perched, buried, n = [], [], 0
    for line in open(p, encoding='utf-8'):
        f = line.rstrip(NL).split(TAB)
        try:
            cx, cy, z, sx, sy = (float(v) for v in f[:5])
        except ValueError:
            continue
        n += 1
        xs = np.linspace(cx - sx / 2 + 1, cx + sx / 2 - 1, max(2, int(sx / 6)))
        ys = np.linspace(cy - sy / 2 + 1, cy + sy / 2 - 1, max(2, int(sy / 6)))
        g = np.array([[height(x, y) if height(x, y) is not None else np.nan for x in xs] for y in ys], dtype=float)
        if np.isnan(g).all():
            continue
        over_sea = float(np.nanmean((g < sea) & (z > sea + 1.0)))
        bur = float(np.nanmean(g > z + 0.10))
        if over_sea > 0.2:
            perched.append((over_sea, cx, cy, z, sx, sy))
        if bur > 0.5:
            buried.append((bur, cx, cy, z, sx, sy))
    pb = R.prev_of('buried_planes')
    R.check('B4 buried water planes', None if pb is None else len(buried) <= pb, f'{len(buried)} planes over half under the drawn ground' + (f' (previous {pb})' if pb is not None else ''),
            [f'({cx:.0f},{cy:.0f}) z {z:.2f} {sx:.0f}x{sy:.0f} m, {o:.0%} buried, near {P.near(cx, cy)}' for o, cx, cy, z, sx, sy in sorted(buried, reverse=True)],
            value=len(buried), name='buried_planes')


def check_s5(R, M, scene, logs, P):
    """S5's checks (tools/world/checks, main e98ebae0): perched planes, ridge beds, flora over fine water, the written lanes. Each
    run(...) prints through `out`; its lines are the examples here and its verdict line the summary."""
    sys.path.insert(0, os.path.join(HERE, 'checks'))

    def call(fn, *args, **kw):
        lines = []
        try:
            res = fn(*args, out=lambda *a: lines.append(' '.join(str(x) for x in a)), **kw)
        except Exception as e:
            return None, [f'{type(e).__name__}: {e}']
        return res, lines

    def verdict(lines, pat):
        v = [l for l in lines if re.search(pat, l)]
        return v[-1] if v else (lines[0] if lines else '')
    import perched_planes, ridge_beds, flora_fine_water, lanes_check
    n, lines = call(perched_planes.run, M, scene)
    R.check('B3 perched water planes', None if n is None else n == 0, verdict(lines, r'planes?') if n is not None else lines[0],
            [l for l in lines if re.search(r'\(\d+,\d+\)', l)], value=n, name='perched')
    blog = os.path.join(logs, f'build_{scene}.log')
    if os.path.exists(blog):
        n, lines = call(ridge_beds.run, M, scene, blog)
        R.check('B6 ridge beds', None if n is None else n == 0, verdict(lines, r'ridge|sill|open') if n is not None else lines[0],
                [l for l in lines if 'sill' in l or 'CLOSED' in l or 'closed' in l], value=n, name='ridge_sills')
    bad, lines = call(flora_fine_water.run, M, scene, max_trees=0 if B5_TREES_ZERO[0] else None)
    v = verdict(lines, r'flora over fine water')
    m = re.search(r'wild ([\d,]+) texels, settlement ([\d,]+) texels', v)
    town = int(m.group(2).replace(',', '')) if m else None
    p = R.prev_of('flora_fine_town')
    R.check('B5 flora over fine water', None if bad is None else (not bad and (p is None or town is None or town <= p * 1.05 + 100)),
            v + (f' (previous settlement {p})' if p is not None else ''), [l for l in lines if 'near' in l][:5], value=town, name='flora_fine_town')
    bad, lines = call(lanes_check.run, M, scene)
    R.check('B8 written ship lanes', None if bad is None else not bad, verdict(lines, r'lanes: '), [l for l in lines if 'ground' in l and '(' in l][:5])


def check_footprints(R, M, scene):
    """B11 (audit 11-27, D050): the largest gap under any footprint (checks/footprint_gap.py) -- every root the builder places
    stands on the drawn ground, on water or on something that does."""
    sys.path.insert(0, os.path.join(HERE, 'checks'))
    import footprint_gap
    lines = []
    try:
        bad = footprint_gap.run(M, scene, 1.0, out=lambda *a: lines.append(' '.join(str(x) for x in a)))
    except Exception as e:
        R.check('B11 footprint gap', None, f'{type(e).__name__}: {e}')
        return
    v = lines[-1] if lines else ''
    m = re.search(r'(\d+) roots over', v)
    R.check('B11 footprint gap', not bad, v, [l.strip() for l in lines[:-2]][:5], value=int(m.group(1)) if m else None, name='footprint_gap')


def check_extra(R, M, scene, key, mod, name, **kw):
    """B12 bridges (checks/bridges_check.py) and B13 boulders (checks/boulders_check.py), audit 11-27 (c) and (d): the verdict
    line, the first examples, FAIL on the check's own exit."""
    sys.path.insert(0, os.path.join(HERE, 'checks'))
    import importlib
    m_ = importlib.import_module(mod)
    lines = []
    try:
        bad = m_.run(M, scene, out=lambda *a: lines.append(' '.join(str(x) for x in a)), **kw)
    except Exception as e:
        R.check(key, None, f'{type(e).__name__}: {e}')
        return
    R.check(key, not bad, lines[-1] if lines else '', [l.strip() for l in lines[:-1]][:5], name=name)


def load_known_red(path):
    """{gate key: (since, owner, until, note)} from the dated known-red list (tools/world/known_red.tsv)."""
    out = {}
    for line in (open(path, encoding='utf-8') if path and os.path.exists(path) else ()):
        if line.startswith('#') or not line.strip():
            continue
        f = line.rstrip(chr(10)).split(chr(9)) + [''] * 5
        out[f[0].strip()] = (f[1], f[2], f[3], f[4])
    return out


def check_ribbons(R, M, scene):
    """B10 (R-50 stage 3): a world built with --river-slope-reaches draws its sloped rivers only through WaterRibbons, so its
    module must switch water_ribbons on (else the channels show nav cuts with no water: the hybrid lane's review, 11-14), and
    its ribbon file must carry the field's vertex heights (water_field.py v2), or what is drawn is not what is felt."""
    p = os.path.join(M, f'water_ribbons_{scene}.tsv')
    if not os.path.exists(p):
        R.check('B10 sloped rivers drawn', None, 'no water_ribbons file (a world built without --river-slope-reaches)')
        return
    rows = [l.rstrip(NL).split(TAB) for l in open(p, encoding='utf-8') if l.strip() and not l.startswith('#')]
    no_z = sum(1 for f in rows if len(f) < 19)
    # "As shipped": the DLL's embedded profile (CalradiaWorldEngine/battle_settings.shipping.txt in this tree) with the
    # module's battle_settings.txt over it, key by key (the hybrid lane, 11-14).
    on = None
    for bs in (os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'battle_settings.shipping.txt'), os.path.join(M, 'battle_settings.txt')):
        if not os.path.exists(bs):
            continue
        for l in open(bs, encoding='utf-8', errors='replace'):
            m = re.match(r'\s*water_ribbons\s*=\s*(\d+)', l)
            if m:
                on = int(m.group(1)) != 0
    ok = bool(on) and no_z == 0
    R.check('B10 sloped rivers drawn', ok, f'{len(rows)} ribbon sections; water_ribbons as shipped (profile + module) {"=1" if on else "=0 or unset (the default 0)"}; '
            f'{no_z} sections without the field\'s vertex heights' + ('' if no_z == 0 else ' (run water_field.py v2 on this world)'))


B9_SILL_M = 2.0     # a port whose water needs a rise of more than this over the sea to join the open sea fails B9 (real land between)
# B9's ship test (the coordinator 2026-11-15, CLAUDE.md s1: the escaped defect leaves its check): a port is joined only when its
# lowest way out to the open sea stays B9_SHIP_DEPTH under the sea along the whole path. Makeb's window arm A passed B9 with a
# "+1 m" note while its way out topped at +0.58 m on its own shipyard's slipway -- land, no harbour.
B9_SHIP_DEPTH = 2.0
B9_LEVELS = (0.5, 1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 25, 30, 40, 50, 60, 80, 110)


def label_runs(mask):
    """4-connected components of a bool grid by row runs and a union-find (no scipy here; ~0.2 s on the 4097-square map):
    (comp of each run, per row (starts, ends, run ids), size of each component in cells, components touching the map edge)."""
    ny, nx = mask.shape
    parent, rows, rid, prev = [], [], 0, None

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    for i in range(ny):
        d = np.diff(np.concatenate(([0], mask[i].astype(np.int8), [0])))
        st, en = np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]
        ids = np.arange(rid, rid + len(st))
        parent.extend(ids.tolist())
        if prev is not None and len(st) and len(prev[0]):
            ps, pe, pid = prev
            a = b = 0
            while a < len(st) and b < len(ps):
                if st[a] < pe[b] and ps[b] < en[a]:
                    ra, rb = find(int(ids[a])), find(int(pid[b]))
                    if ra != rb:
                        parent[ra] = rb
                if en[a] < pe[b]:
                    a += 1
                else:
                    b += 1
        rows.append((st, en, ids))
        prev = (st, en, ids)
        rid += len(st)
    comp = np.array([find(k) for k in range(rid)], dtype=np.int64)
    size, border = {}, set()
    for i, (st, en, ids) in enumerate(rows):
        for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
            c = int(comp[k])
            size[c] = size.get(c, 0) + (e_ - s_)
            if i == 0 or i == ny - 1 or s_ == 0 or e_ == nx:
                border.add(c)
    return comp, rows, size, border


def port_outlets(H, hs, ports, sea, open_km2=25.0):
    """{port id: the rise over the sea (B9_LEVELS, m) at which its berths' water (its ground under sea - 1 m within its radius)
    first joins the open sea (a component over open_km2 or touching the map edge); None past the last level; 'dry' with no
    berth cell}. One labelling of the whole map per level."""
    seeds, out = {}, {}
    for pid, x, y, r in ports:
        i0, i1 = max(0, int((y - r) / hs)), min(H.shape[0], int((y + r) / hs) + 1)
        j0, j1 = max(0, int((x - r) / hs)), min(H.shape[1], int((x + r) / hs) + 1)
        yy, xx = np.mgrid[i0:i1, j0:j1]
        m = (np.hypot(xx * hs - x, yy * hs - y) <= r) & (H[i0:i1, j0:j1] < sea - 1.0)
        seeds[pid] = list(zip((yy[m]).tolist(), (xx[m]).tolist()))
        if not seeds[pid]:
            out[pid] = 'dry'
    lim = open_km2 * 1e6 / (hs * hs)
    for tol in B9_LEVELS:
        left = [p for p in seeds if p not in out]
        if not left:
            break
        comp, rows, size, border = label_runs(H < sea + tol)
        for p in left:
            for i, j in seeds[p]:
                st, en, ids = rows[i]
                k = np.searchsorted(st, j, side='right') - 1
                if k >= 0 and j < en[k]:
                    c = int(comp[ids[k]])
                    if c in border or size[c] > lim:
                        out[p] = tol
                        break
    return out


def water_drawn_at(x, y, r, lv, planes, ribbons, tol=1.0, out=200.0):
    """B9: a river port's water drawn at its level `lv` within its radius r + `out` m of (x, y): a fill plane (px, py, pz) or a
    sloped river's ribbon section (rx, ry, W). cwe_naval_hw2 (11-15, tour 20261115_162707): Rhotae's water reached the port as
    a ribbon at 33.16 m beside its 33.2 m level, but B9 read only the planes and failed it."""
    near = r + out
    return any(abs(pz - lv) < tol and math.hypot(px - x, py - y) < near for px, py, pz in planes) or \
        any(abs(w - lv) < tol and math.hypot(rx - x, ry - y) < near for rx, ry, w in ribbons)


def port_ship_ways(H, hs, ports, sea, depth=None, open_km2=25.0, window=1500.0):
    """{port id: None when its berths (ground under sea - depth within its radius) join the open sea through water at least `depth`
    deep all the way; else (top, x, y): the lowest way out's highest ground over the sea (m) and where -- a minimax flood from the
    open sea in a window round the port; (inf, x, y) with no deep berth or no open sea in the window}. One labelling of the map."""
    import heapq
    depth = B9_SHIP_DEPTH if depth is None else depth
    comp, rows, size, border = label_runs(H < sea - depth)
    lim = open_km2 * 1e6 / (hs * hs)
    good = {c for c, n in size.items() if n > lim} | set(border)

    def comp_at(i, j):
        st, en, ids = rows[i]
        k = np.searchsorted(st, j, side='right') - 1
        return int(comp[ids[k]]) if k >= 0 and j < en[k] else None
    out = {}
    for pid, x, y, r in ports:
        i0, i1 = max(0, int((y - r) / hs)), min(H.shape[0], int((y + r) / hs) + 1)
        j0, j1 = max(0, int((x - r) / hs)), min(H.shape[1], int((x + r) / hs) + 1)
        yy, xx = np.mgrid[i0:i1, j0:j1]
        deep = (np.hypot(xx * hs - x, yy * hs - y) <= r) & (H[i0:i1, j0:j1] < sea - depth)
        if any(comp_at(int(i), int(j)) in good for i, j in zip(yy[deep], xx[deep])):
            out[pid] = None
            continue
        # the minimax flood: from the open sea's cells in a window round the port to its berths (ground under sea - 1)
        a0, a1 = max(0, int((y - r - window) / hs)), min(H.shape[0], int((y + r + window) / hs) + 1)
        b0, b1 = max(0, int((x - r - window) / hs)), min(H.shape[1], int((x + r + window) / hs) + 1)
        S = H[a0:a1, b0:b1].astype(np.float64)
        n0, n1 = S.shape
        lvl = np.full(S.shape, np.inf)
        prev = -np.ones(S.shape + (2,), np.int64)
        pq = []
        for i in range(n0):
            st, en, ids = rows[a0 + i]
            for s_, e_, k in zip(st.tolist(), en.tolist(), ids.tolist()):
                if int(comp[k]) in good:
                    for j in range(max(s_, b0), min(e_, b1)):
                        lvl[i, j - b0] = S[i, j - b0]
                        pq.append((float(S[i, j - b0]), i, j - b0))
        berth = np.zeros(S.shape, bool)
        Y_, X_ = np.mgrid[a0:a1, b0:b1]
        berth = (np.hypot(X_ * hs - x, Y_ * hs - y) <= r) & (S < sea - 1.0)
        if not pq or not berth.any():
            out[pid] = (math.inf, x, y)
            continue
        heapq.heapify(pq)
        while pq:
            v, a, b = heapq.heappop(pq)
            if v > lvl[a, b]:
                continue
            for c, d in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                if 0 <= c < n0 and 0 <= d < n1:
                    nv = max(v, float(S[c, d]))
                    if nv < lvl[c, d]:
                        lvl[c, d] = nv
                        prev[c, d] = (a, b)
                        heapq.heappush(pq, (nv, c, d))
        bi, bj = np.nonzero(berth)
        k = int(np.argmin(lvl[bi, bj]))
        top = float(lvl[bi[k], bj[k]])
        if not math.isfinite(top):
            out[pid] = (math.inf, x, y)
            continue
        a, b = int(bi[k]), int(bj[k])        # walk back to the path's highest cell
        hx, hy, hz = (b + b0) * hs, (a + a0) * hs, float(S[a, b])
        while prev[a, b, 0] >= 0:
            a, b = int(prev[a, b, 0]), int(prev[a, b, 1])
            if S[a, b] > hz:
                hx, hy, hz = (b + b0) * hs, (a + a0) * hs, float(S[a, b])
        out[pid] = (top - sea, hx, hy)
    return out


# B9's berth test (D102, naval lane 12-01): B9 passes a port when ANY deep cell in its radius joins the open sea, but the game
# moors its ships (and a ship just bought there) at ONE spot: PortQuays.Berth -> NavalSpikeTest.FindSea, the first point on rings
# 60 m, 90 m ... out from the quay where it and 8 points 40 m round it lie over 6 m under the water. A deep pocket nearer the quay
# than the harbour's way out takes the ships, and they sit on water that doesn't reach the sea (D102, Charas, vc9-vc11).
BERTH_DEEP = 6.0
BERTH_REACH = (600.0, 1500.0)     # Berth's first FindSea, then its last (river lanes and shore water between: not judged here)


def height_at(H, hs, x, y):
    """The built ground at (x, y) scene metres, bilinear on H (rows = y); +inf off the grid (dry, as no water)."""
    fx, fy = x / hs, y / hs
    j, i = int(math.floor(fx)), int(math.floor(fy))
    if i < 0 or j < 0 or i + 1 >= H.shape[0] or j + 1 >= H.shape[1]:
        return math.inf
    tx, ty = fx - j, fy - i
    return float((H[i, j] * (1 - tx) + H[i, j + 1] * tx) * (1 - ty) + (H[i + 1, j] * (1 - tx) + H[i + 1, j + 1] * tx) * ty)


def find_berth(H, hs, x, y, sea, reach=BERTH_REACH[0], deep=BERTH_DEEP):
    """Where the game moors ships by the quay (x, y): FindSea's ring walk against the sea level (a sea port), or None."""
    def ok(px, py):
        return sea - height_at(H, hs, px, py) > deep
    r = 60.0
    while r < reach:
        n = max(8, int(2.0 * math.pi * r / 30.0))
        for i in range(n):
            a = 2.0 * math.pi * i / n
            px, py = x + math.cos(a) * r, y + math.sin(a) * r
            if ok(px, py) and all(ok(px + math.cos(2.0 * math.pi * k / 8) * 40.0, py + math.sin(2.0 * math.pi * k / 8) * 40.0)
                                  for k in range(8)):
                return px, py
        r += 30.0
    return None


def berth_ways(H, hs, quays, sea, depth=None):
    """{port id: (berth or None, way)}: each quay's berth (find_berth, its 600 m reach then 1.5 km) and port_ship_ways' answer for
    the water 40 m round it (None: joined at a ship's depth; (top, x, y) else). No berth: (None, None), not judged."""
    found = {}
    for pid, x, y in quays:
        b = find_berth(H, hs, x, y, sea) or find_berth(H, hs, x, y, sea, reach=BERTH_REACH[1])
        found[pid] = b
    ways = port_ship_ways(H, hs, [(pid, b[0], b[1], 40.0) for pid, b in found.items() if b], sea, depth=depth)
    return {pid: (b, ways.get(pid) if b else None) for pid, b in found.items()}


def window_origin(M, scene):
    """(cx0, cy0) of the built scene in map metres, from native_scene_map_<scene>.txt: (0, 0) for the whole map. A window build
    (--nodes N --center-x/y) plays window-local, while its build log's places are map metres."""
    o = {}
    p = os.path.join(M, f'native_scene_map_{scene}.txt')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        k, _, v = line.strip().partition('=')
        if k in ('cx0', 'cy0'):
            o[k] = float(v)
    return o.get('cx0', 0.0), o.get('cy0', 0.0)


def river_ports(build, origin=(0.0, 0.0)):
    """{port id: (its river's level, the river point's x, y in scene metres)} from the build log's re-levelled river ports. The log
    prints map metres: a window's origin is taken off (B9 crashed on cwe_naval_rm89c..c3, 11-22: the map point as a window row)."""
    return {m.group(1): (float(m.group(2)), float(m.group(3)) - origin[0], float(m.group(4)) - origin[1]) for m in re.finditer(
        r'^river port: (\S+): re-levelled [-+][\d.]+ m onto its river at ([-\d.]+) m at \((-?\d+),(-?\d+)\)', build, re.M)}


def check_port_water(R, M, scene, P, sea, logs, preview):
    """B9 (the coordinator 2026-11-05, Rhotae's harbour in a crater pond): every port's own water joins open water -- a flood at
    the sea surface from its berths (its ground under sea - 1 m) on the built heights must pass 25 km2 or reach the map's edge.
    A full build reads terrain.bin (ship_lanes.heights, ~12 m); the preview, the heights its stop saved. The river water near an
    enclosed port (water planes within 600 m) is named: a port at sea level beside a river standing higher sits in a pit."""
    H = hs = None
    src = M
    if preview:
        for root, _, files in os.walk(logs):
            if f'preview_heights_{scene}.npz' in files:
                z = np.load(os.path.join(root, f'preview_heights_{scene}.npz'))
                H, hs, src = z['H'], float(z['step']), root
                break
    else:
        try:
            sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))
            import ship_lanes
            H, hs = ship_lanes.heights(M, scene, os.path.join(HERE, '.cache'), target=ship_lanes.PLAN_STEP)
        except Exception as e:
            R.check('B9 ports joined to open water', None, f'no heights: {type(e).__name__}: {e}')
            return
    if H is None:
        R.check('B9 ports joined to open water', None, 'no heights (a preview from a builder before the gate saved them)')
        return
    pts = settlement_points(src, scene) or settlement_points(M, scene)
    ports = [(sid, x, y) for sid, x, y, kind in pts if kind == 'port']
    radius, quay = {}, {}
    for line in open(os.path.join(src if os.path.exists(os.path.join(src, f'native_settlements_{scene}.tsv')) else M, f'native_settlements_{scene}.tsv'), encoding='utf-8'):
        f = line.rstrip(NL).split(TAB)
        if len(f) > 6 and f[1] == 'port':
            radius[f[0]] = float(f[6])
            quay[f[0]] = (float(f[2]), float(f[3]))     # PortQuays.Quay: the shipyard scene's centre
    planes = []
    wp = os.path.join(M, f'water_planes_{scene}.tsv')
    for line in (open(wp, encoding='utf-8') if os.path.exists(wp) and not preview else ()):
        f = line.rstrip(NL).split(TAB)
        try:
            planes.append(tuple(float(v) for v in f[:3]))
        except ValueError:
            pass
    ribbons = []      # (--river-slope-reaches) the sloped rivers' sections as drawn (x, y, W): water too (cwe_naval_hw2, 11-15)
    wr = os.path.join(M, f'water_ribbons_{scene}.tsv')
    for line in (open(wr, encoding='utf-8') if os.path.exists(wr) and not preview else ()):
        if line.startswith('#'):
            continue
        f = line.rstrip(NL).split(TAB)
        try:
            ribbons.append((float(f[3]), float(f[4]), float(f[5])))
        except (ValueError, IndexError):
            pass
    t0 = time.time()
    # River ports (--port-river-level): their water stands at their river's level; joined when it reaches the river point
    build = read(os.path.join(logs, f'build_{scene}.log')) or ''
    river = river_ports(build, window_origin(M, scene))
    rjoined = {}
    for sid, (lv, bx, by) in river.items():
        x, y = next(((x_, y_) for s_, x_, y_ in ports if s_ == sid), (None, None))
        if x is None:
            continue
        r = radius.get(sid, 130.0)
        comp, rows, size, border = label_runs(H < lv + 0.5)
        i0, i1 = max(0, int((y - r) / hs)), min(H.shape[0], int((y + r) / hs) + 1)
        j0, j1 = max(0, int((x - r) / hs)), min(H.shape[1], int((x + r) / hs) + 1)
        cs = set()
        for i in range(i0, i1):
            for j in range(j0, j1):
                if H[i, j] < lv - 1.0 and (j * hs - x) ** 2 + (i * hs - y) ** 2 <= r * r:
                    st, en, ids = rows[i]
                    k = np.searchsorted(st, j, side='right') - 1
                    if k >= 0 and j < en[k]:
                        cs.add(int(comp[ids[k]]))
        bi, bj = int(round(by / hs)), int(round(bx / hs))
        cb = None
        if 0 <= bi < len(rows):     # (its river point past the window's edge: no joined water to name, the port fails by name)
            st, en, ids = rows[bi]
            k = np.searchsorted(st, bj, side='right') - 1
            cb = int(comp[ids[k]]) if k >= 0 and bj < en[k] else None
        # (and its water is drawn: a full build's planes at that level within the port's radius + 200 m -- build 71's Hargard was
        # raised to 52.6 m with its harbour joined by ground, but the only water near stood at its river's 45.6 m)
        drawn = (not planes and not ribbons) or water_drawn_at(x, y, r, lv, planes, ribbons)
        rjoined[sid] = (lv, bool(cs) and cb in cs and drawn, bool(cs), drawn)
    outl = port_outlets(H, hs, [(sid, x, y, radius.get(sid, 130.0)) for sid, x, y in ports if sid not in rjoined], sea)
    ways = port_ship_ways(H, hs, [(sid, x, y, radius.get(sid, 130.0)) for sid, x, y in ports if sid not in rjoined], sea)
    # (the hybrid lane 15-11: say what stands on a way out's top -- Makeb's +0.58 m bar was its own shipyard)
    bar_props = []
    pp_ = os.path.join(M, f'native_props_{scene}.tsv')
    if any(w_ is not None for w_ in ways.values()) and os.path.exists(pp_):
        for line in open(pp_, encoding='utf-8'):
            f = line.rstrip(NL).split(TAB)
            if len(f) > 4:
                try:
                    bar_props.append((float(f[2]), float(f[3]), f[1]))
                except ValueError:
                    pass
    bad, shallow = [], []
    for sid, x, y in ports:
        if sid in rjoined:
            lv, ok, wet, drawn = rjoined[sid]
            if not ok:
                why = (' with no water drawn at that level near it' if not drawn else
                       ' whose berths don\'t reach its river point at that level' if wet else ' with no berth under its level')
                bad.append((500, f'{sid} ({P.names.get(sid[:-5], "")} port): a river port at {lv:.1f} m' + why))
            continue
        o = outl.get(sid)
        nm = P.names.get(sid[:-5], '')
        if o == 'dry' or o is None or o > B9_SILL_M:
            near = sorted((math.hypot(px - x, py - y), pz) for px, py, pz in planes if math.hypot(px - x, py - y) < 600)
            river = f'; river water {near[0][1]:.1f} m {near[0][0]:.0f} m away ({near[0][1] - sea:+.1f} m over the sea)' if near else ''
            what = 'no berth under the sea' if o == 'dry' else ('cut off by over 110 m of land' if o is None else f'joins the open sea only once the water rises {o:g} m')
            bad.append((999 if o in ('dry', None) else o, f'{sid} ({nm} port): {what}' + river))
        elif ways.get(sid) is not None:
            # (B9's ship test: joined at the surface, but not at a ship's depth -- a FAIL with the top's height and place)
            top, hx, hy = ways[sid]
            on_ = [n_ for x_, y_, n_ in bar_props if abs(x_ - hx) <= 10.0 and abs(y_ - hy) <= 10.0 and math.hypot(x_ - hx, y_ - hy) <= 10.0] if math.isfinite(top) else []
            what = (f'no berth or no open sea at a ship\'s depth ({B9_SHIP_DEPTH:g} m) near it' if not math.isfinite(top) else
                    f'its lowest way out to the open sea tops at {top:+.2f} m (a ship needs {-B9_SHIP_DEPTH:+.1f}) at ({hx:.0f},{hy:.0f})'
                    + (f'; built on: {len(on_)} props within 10 m ({", ".join(sorted(set(on_))[:6])})' if on_ else ''))
            bad.append((B9_SILL_M if not math.isfinite(top) else max(0.01, top + B9_SHIP_DEPTH), f'{sid} ({nm} port): {what}'))
        elif o > 0.5:
            shallow.append(f'{sid} ({nm}) +{o:g} m')
    R.check('B9 ports joined to open water', not bad, f'{len(ports) - len(bad)} of {len(ports)} ports\' water joins the open sea within +{B9_SILL_M:g} m of the sea'
            f' and a ship\'s {B9_SHIP_DEPTH:g} m under it'
            + (f' or, {len(rjoined)} river ports, their river at its level' if rjoined else '')
            + (f' (shallow bars: {", ".join(shallow)})' if shallow else '') + f' ({time.time() - t0:.0f} s)',
            [b for _, b in sorted(bad, reverse=True)], value=len(bad), name='ports_enclosed')
    # B9b (D102): where the ships are moored (PortQuays.Berth, by the quay: the settlements table's centre) joins the open sea too.
    t0 = time.time()
    sea_ports = [(sid, x, y) for sid, (x, y) in quay.items() if sid not in rjoined]
    bw = berth_ways(H, hs, sea_ports, sea)
    # (naval_berth_table=1 in the shipping profile: the game moors at port_berths_<scene>.tsv's rows first; judge those)
    table, tp = {}, os.path.join(M, f'port_berths_{scene}.tsv')
    prof = os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'battle_settings.shipping.txt')
    on = os.path.exists(prof) and any(ln.strip() == 'naval_berth_table=1' for ln in open(prof, encoding='utf-8'))
    for line in (open(tp, encoding='utf-8') if on and os.path.exists(tp) else ()):
        f = line.rstrip(NL).split(TAB)
        if not line.startswith('#') and len(f) > 2 and f[0] in bw:
            table[f[0]] = (float(f[1]), float(f[2]))
    if table:
        tw = port_ship_ways(H, hs, [(sid, b[0], b[1], 40.0) for sid, b in table.items()], sea)
        bw.update({sid: (b, tw.get(sid)) for sid, b in table.items()})
    cut, unjudged = [], []
    for sid, (b, way) in sorted(bw.items()):
        nm = P.names.get(sid[:-5], '')
        if b is None:
            unjudged.append(sid)
        elif way is not None:
            top, hx, hy = way
            cut.append(f'{sid} ({nm} port): ships moor at ({b[0]:.0f},{b[1]:.0f}), ' + (
                'water that never reaches the open sea at a ship\'s depth' if not math.isfinite(top) else
                f'whose way out tops at {top:+.2f} m (a ship needs {-B9_SHIP_DEPTH:+.1f}) at ({hx:.0f},{hy:.0f})'))
    R.check('B9b berths joined to open water', not cut, f'{len(bw) - len(unjudged) - len(cut)} of {len(bw) - len(unjudged)} sea ports\' '
            f'berths (where the game moors ships: {BERTH_DEEP:g} m deep, nearest the quay) join the open sea at a ship\'s '
            f'{B9_SHIP_DEPTH:g} m' + (f'; {len(table)} from port_berths_{scene}.tsv (naval_berth_table=1)' if table else '')
            + (f'; no {BERTH_DEEP:g} m water within {BERTH_REACH[1]:g} m, not judged: {", ".join(unjudged)}'
                                      if unjudged else '') + f' ({time.time() - t0:.0f} s)',
            cut, value=len(cut), name='berths_enclosed')


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('module_dir'); ap.add_argument('scene')
    ap.add_argument('--logs', default=os.path.join(HERE, '..', 'handoff'))
    ap.add_argument('--wrapper-out', default='')
    ap.add_argument('--state', default='')
    ap.add_argument('--no-save', action='store_true')
    ap.add_argument('--only', default='A,B', help='A (logs), B (the written world), or both')
    ap.add_argument('--sea', type=float, default=SEA_DEFAULT)
    ap.add_argument('--preview', action='store_true', help="preview_build.py's log (--stop-after-water): the checks it can answer; its own state file")
    ap.add_argument('--strict', action='store_true', help='(audit 11-27, default off) exit 1 on any FAIL that is not on the known-red list')
    ap.add_argument('--known-red', default=os.path.join(HERE, 'known_red.tsv'),
                    help='the dated known-red list: gate key, since, owner, until, note (tab-separated); a listed FAIL prints KNOWN RED')
    ap.add_argument('--b2-frame', action='store_true', help='(audit 11-27, default off) B2 looks props up in the fine grid frame '
                    '(scene + window corner); without it a window build looked its props up 11-16 km off')
    ap.add_argument('--b5-trees-zero', action='store_true', help='(audit 11-27 (b), default off) B5 fails on any tree texel over the '
                    'fine water (the build\'s --flora-fine-dry rule), besides its wild / settlement texel limits')
    ap.add_argument('--bridges', action='store_true', help='(audit 11-27 (c), default off) B12: one bridge per crossing, span caps, '
                    'rank (checks/bridges_check.py)')
    ap.add_argument('--boulders', action='store_true', help='(audit 11-27 (d), default off) B13: no big rock on flat ground outside '
                    'the hideouts (checks/boulders_check.py)')
    ap.add_argument('--footprints', action='store_true', help='(audit 11-27, default off) B11: the largest gap under any footprint (checks/footprint_gap.py)')
    a = ap.parse_args()
    M = a.module_dir.strip('"')
    modules = os.path.dirname(os.path.abspath(M))
    state = a.state or os.path.join(r'C:\Users\tjgg2\cwe_world_cache', f'oddity_{a.scene}' + ('_preview' if a.preview else '') + '.json')
    prev = json.load(open(state, encoding='utf-8')) if os.path.exists(state) else None
    R = Report(prev)
    P = Places(M, a.scene, modules)
    t0 = time.time()
    if 'A' in a.only:
        check_logs(R, a.logs, a.scene, a.wrapper_out, P, preview=a.preview)
    if 'B' in a.only:
        check_port_water(R, M, a.scene, P, a.sea, a.logs, a.preview)
    if 'B' in a.only and not a.preview:
        B2_FRAME[0] = a.b2_frame
        B5_TREES_ZERO[0] = a.b5_trees_zero
        h = fine_sampler(M, a.scene)
        check_packs(R, M, a.scene, P, a.sea, h, a.logs)
        check_planes(R, M, a.scene, P, a.sea, h)
        check_s5(R, M, a.scene, a.logs, P)
        check_ribbons(R, M, a.scene)
        if a.footprints:
            check_footprints(R, M, a.scene)
        if a.bridges:
            check_extra(R, M, a.scene, 'B12 bridges', 'bridges_check', 'bridges')
        if a.boulders:
            check_extra(R, M, a.scene, 'B13 boulders', 'boulders_check', 'boulders')
    R.print(f'{a.scene} ({time.time() - t0:.0f} s; previous: {"none" if prev is None else prev.get("_when", "?")})')
    if not a.no_save:
        R.now['_when'] = time.strftime('%Y-%m-%d %H:%M')
        if os.path.exists(state):
            os.replace(state, state[:-5] + '.prev.json')
        os.makedirs(os.path.dirname(state), exist_ok=True)
        json.dump(R.now, open(state, 'w', encoding='utf-8', newline=''), indent=1)
    known = load_known_red(a.known_red)
    today = time.strftime('%Y-%m-%d')
    for k_, (_s, _o, until, _n) in list(known.items()):
        if until and until < today:   # past its date: the row no longer covers the gate
            print(f'KNOWN RED EXPIRED  {k_}: until {until}, owner {_o}')
            del known[k_]
    fails = [r[0] for r in R.rows if r[1] is False]
    for k in fails:
        if k.split(' ')[0] in known:
            since, owner, until, note = known[k.split(' ')[0]]
            print(f'KNOWN RED  {k}: since {since}, owner {owner}, until {until or "-"}' + (f' ({note})' if note else ''))
    new_fails = [k for k in fails if k.split(' ')[0] not in known]
    if new_fails:
        print(f'NEW FAIL  {", ".join(new_fails)}' + (' (exit 1: --strict)' if a.strict else ' (exit 0 without --strict)'))
    if a.strict and new_fails:
        sys.exit(1)


if __name__ == '__main__':
    main()
