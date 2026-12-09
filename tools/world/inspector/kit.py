"""The world inspector's kit (R-132, roadmap/WORLD_PREVIEW_PLAN.md section 3; WP1a): the mesh library from the game's packs, the
resolver that turns what the engine loads (the stream packs and scene.xscene) into instances, and the coverage ledger.

Coordinates: a world's scene metres (window-local for a window build); the fine and coarse grounds are read in their own frame
(map metres = scene + the window's corner, native_scene_map_<w>.txt), which C7 cross-checks.

Library (cache C:\\Users\\tjgg2\\cwe_inspect\\lib, built once per game version, only the meta meshes a world uses):
  meshes.json   {meta mesh: {"meshes": {mesh name: [lod, start, count]}, "lods": [..]}}
  tris.f32      float32 triangles (n, 9) in each meta mesh's own frame, appended per mesh
A shape is a meta mesh at a level of detail (all its meshes of that lod), or an inline component's listed meshes.

Resolver: every entity of every pack piece and of scene.xscene, with prefab templates expanded (the instance's transform, the
template's components and children, the instance's _index_ child overrides: visible="false", a transform, deeper overrides),
meta_mesh_component frames (position, rotation, scale), non-orthogonal rotation matrices, the settlement's own wall level for
nested <levels> (civilian mode). Each meta_mesh_component becomes an INSTANCE (shape, 3 x 4 world matrix, source, entity key,
owner); an entity with no mesh but a decal, light, particle or marker name is a MARKER; a name that resolves to nothing is
UNRESOLVED; a name the skip list holds (editor and volume meshes) is SKIPPED. The ledger counts each, per source and kind.
"""
import glob
import json
import math
import os
import re
import struct
import sys
import xml.etree.ElementTree as ET

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'baker'))
sys.path.insert(0, os.path.join(HERE, '..', '..', 'navmesh'))

GAME = r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'
CACHE = r'C:\Users\tjgg2\cwe_inspect'
NL = chr(10)
_COPIES = {}


def norm_rel(rel):
    return os.path.normcase(os.path.normpath(rel)).replace(os.sep, '/')


def overlay_copies(overlay):
    """The module-relative paths (normalised) a plan's overlay holds only as copies of the last build's files: the 'copy' rows of its
    plan_manifest.tsv (beside the overlay, or inside it). Empty for an overlay with no manifest."""
    k = os.path.normcase(os.path.abspath(overlay))
    if k not in _COPIES:
        s = set()
        for p in (os.path.join(os.path.dirname(os.path.normpath(overlay)), 'plan_manifest.tsv'), os.path.join(overlay, 'plan_manifest.tsv')):
            if os.path.exists(p):
                for l in open(p, encoding='utf-8').read().splitlines():
                    if l.startswith('copy\t'):
                        s.add(norm_rel(l.split('\t')[2]))
                break
        # ... and what the plan wrote byte for byte as the build had it: wi plan's 'same' rows (plan_report.tsv) -- the far shells' 522
        # chunk scenes, written fresh by the plan's stream cut, cost 91 s to read the first time (vc11 dry run 13)
        rp = os.path.join(os.path.dirname(os.path.normpath(overlay)), 'plan_report.tsv')
        if os.path.exists(rp):
            for l in open(rp, encoding='utf-8').read().splitlines():
                f = l.split('\t')
                if len(f) > 1 and f[1] == 'same':
                    s.add(norm_rel(f[0]))
        _COPIES[k] = s
    return _COPIES[k]


# Not geometry the game draws for a player: editor markers, gameplay volumes (native_geom's own list, kept as data and counted)
sys.path.insert(0, HERE)
import kinds  # noqa: E402  (the name lists are data: kinds.tsv)
SKIP_MESH, MARKER_NAME = kinds.rx('skip_mesh'), kinds.rx('marker_name')


# ---------------------------------------------------------------------------------------------------------------- frames

def euler_matrix(e):
    """The engine's rotation order (native_geom.matrix: Mat3.ApplyEulerAngles): R = Rz Rx Ry, radians."""
    cz, sz = math.cos(e[2]), math.sin(e[2]); cx, sx = math.cos(e[0]), math.sin(e[0]); cy, sy = math.cos(e[1]), math.sin(e[1])
    Rz = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    Rx = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    Ry = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    return Rz @ Rx @ Ry


def _nums(s):
    return [float(v) for v in s.replace(',', ' ').split()]


def frame(tr, pos='position', rot='rotation_euler', scl='scale'):
    """4 x 4 from a <transform> (or a component's own attributes); identity for None."""
    M = np.eye(4)
    if tr is None:
        return M
    if tr.get('non_orthogonal_rotation_mat'):
        R = np.array(_nums(tr.get('non_orthogonal_rotation_mat'))).reshape(3, 3).T   # rows s, f, u -> columns
    elif tr.get(rot):
        R = euler_matrix(_nums(tr.get(rot)))
    else:
        R = np.eye(3)
    s = np.array(_nums(tr.get(scl))) if tr.get(scl) else np.ones(3)
    M[:3, :3] = R * s
    if tr.get(pos):
        M[:3, 3] = _nums(tr.get(pos))
    return M


# ---------------------------------------------------------------------------------------------------------------- library

class Library:
    """The mesh library (module doc). get(shape) -> (lod0 triangles (n, 3, 3), coarsest triangles) in the shape's own frame."""

    def __init__(self, cache=os.path.join(CACHE, 'lib')):
        self.dir = cache
        os.makedirs(cache, exist_ok=True)
        self.jp, self.tp = os.path.join(cache, 'meshes.json'), os.path.join(cache, 'tris.f32')
        self.meta = json.load(open(self.jp, encoding='utf-8')) if os.path.exists(self.jp) else {}
        self._mm = None
        self._idx = None

    def _tris(self):
        if self._mm is None or self._mm.shape[0] * 36 != os.path.getsize(self.tp):
            self._mm = np.memmap(self.tp, dtype='<f4', mode='r').reshape(-1, 9) if os.path.exists(self.tp) else np.zeros((0, 9), np.float32)
        return self._mm

    def index(self):
        if self._idx is None:
            import native_geom as ng
            ng.MODULES_EXTRA = EXTRA_MODULE[0]          # (our own models: the world's module AssetPackages)
            p = os.path.join(CACHE, 'tpac_index.pkl')
            src = r'C:\Users\tjgg2\cwe_fb2\piece\tpac_index.pkl'
            if not os.path.exists(p) and os.path.exists(src):
                import shutil
                shutil.copyfile(src, p)
            self._idx = ng.index(p)
        return self._idx

    def extract(self, names, log=print):
        """Read every meta mesh of `names` not yet in the library from the packs; returns (added, not found)."""
        import native_geom as ng
        idx = self.index()
        todo = sorted(n for n in set(names) if n not in self.meta)
        added, missing = 0, []
        with open(self.tp, 'ab') as fh:
            at = os.path.getsize(self.tp) // 36 if os.path.exists(self.tp) else 0
            for n in todo:
                e = idx.get(n)
                if e is None or e[1] != 'meta':
                    missing.append(n)
                    self.meta[n] = {'missing': True}
                    continue
                meshes, lods = {}, set()
                for s in e[3]:
                    if s[4] != ng.STREAM:
                        continue
                    k = e[2].find(s[3])
                    mname, lod = n, 0
                    if k >= 0:
                        L = struct.unpack_from('<I', e[2], k + 16)[0]
                        mname = e[2][k + 20:k + 20 + L].decode('latin1')
                        m = re.search(r'\.lod(\d)', mname)
                        lod = int(m.group(1)) if m else 0
                    try:
                        r = ng._stream(ng._seg(e[0], s))
                    except Exception:
                        r = None
                    if r is None or len(r[1]) < 3:
                        continue
                    pos, ix = r
                    ix = ix[:len(ix) // 3 * 3]
                    if ix.max() >= len(pos):
                        continue
                    t = pos[ix].reshape(-1, 9).astype('<f4')
                    fh.write(t.tobytes())
                    key = mname if mname not in meshes else f'{mname}#{len(meshes)}'
                    meshes[key] = [lod, at, len(t)]
                    at += len(t)
                    lods.add(lod)
                self.meta[n] = {'meshes': meshes, 'lods': sorted(lods)}
                added += 1
        json.dump(self.meta, open(self.jp, 'w', encoding='utf-8'))
        self._mm = None
        if log:
            log(f'library: {added} meta meshes added, {len(missing)} not in the packs; {len(self.meta)} known, {self._tris().shape[0]:,} triangles')
        return added, missing

    def has(self, meta):
        e = self.meta.get(meta)
        return bool(e) and not e.get('missing') and bool(e.get('meshes'))

    def shape(self, meta, meshes=None, coarse=False):
        """Triangles (n, 3, 3) of a meta mesh at its full detail (or its coarsest lod), or of the listed meshes only."""
        e = self.meta.get(meta)
        if not e or e.get('missing'):
            return np.zeros((0, 3, 3), np.float32)
        T = self._tris()
        lods = e['lods']
        want = (max(lods) if coarse else min(lods)) if lods else 0
        parts = []
        for mn, (lod, s, c) in e['meshes'].items():
            if meshes is not None:
                if mn.split('#')[0] not in meshes:
                    continue
                if (coarse and lod != max(m[0] for k, m in e['meshes'].items() if k.split('#')[0] in meshes)) or \
                        (not coarse and lod != min(m[0] for k, m in e['meshes'].items() if k.split('#')[0] in meshes)):
                    continue
            elif lod != want:
                continue
            parts.append(np.asarray(T[s:s + c]))
        return (np.concatenate(parts) if parts else np.zeros((0, 9), np.float32)).reshape(-1, 3, 3)


# ---------------------------------------------------------------------------------------------------------------- prefabs

_PREFABS = {}


EXTRA_MODULE = [None]   # the world's own module folder: its Prefabs (cwe_vineyard_*, ...) and AssetPackages count too
# our module's Prefabs as the next DLL build copies them into the world's module (R-138: a plan's cwe_pb_* farm pieces, which a
# module built before them does not hold yet); read after the world's own, so a world's copy wins
OWN_PREFABS = [os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', '..', 'CalradiaWorldEngine'))]


def prefabs(modules=('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC')):
    """The prefabs by name: the <prefabs> file's top-level entries only, as the engine registers them (first file wins). A nested
    child's name is not a prefab: indexing every game_entity let 594 children shadow the real prefab of the same name in a later
    file (khuzait_platform_wooden_c resolved to a child in archhitecture_aserai.xml whose mesh is arrow_new_icon, so 41 of V1's
    platforms went undrawn; referee run 20261128_191715)."""
    if not _PREFABS:
        roots = [os.path.join(GAME, m) for m in modules] + ([EXTRA_MODULE[0]] if EXTRA_MODULE[0] else []) + [r for r in OWN_PREFABS if r]
        for m in roots:
            for f in sorted(glob.glob(os.path.join(m, 'Prefabs', '**', '*.xml'), recursive=True)):
                try:
                    for e in ET.parse(f).getroot().findall('game_entity'):
                        if e.get('name') and e.get('name') not in _PREFABS:
                            _PREFABS[e.get('name')] = e
                except ET.ParseError:
                    pass
    return _PREFABS


# ---------------------------------------------------------------------------------------------------------------- resolver

class Ledger:
    """Every entity the resolver saw is counted once as shape, marker, skipped or unresolved, per source family and kind (C2, C6)."""

    def __init__(self):
        self.rows = {}
        self.unresolved = {}
        self.skipped = {}

    def add(self, fam, what, name=None):
        k = (fam, what)
        self.rows[k] = self.rows.get(k, 0) + 1
        if what == 'unresolved' and name:
            self.unresolved[name] = self.unresolved.get(name, 0) + 1
        if what == 'skipped' and name:
            self.skipped[name] = self.skipped.get(name, 0) + 1

    def totals(self):
        t = {}
        for (fam, what), n in self.rows.items():
            t[what] = t.get(what, 0) + n
        return t


def family(source):
    s = re.sub(r'(_\d+)+$', '', source)
    s = re.sub(r'\d+$', '', s)
    return s


class World:
    """A world's instances (module doc): resolve(M, scene) fills .inst (list of dicts) and .ledger."""

    def __init__(self, M, scene, overlay=None):
        self.M, self.scene, self.overlay = M, scene, overlay
        if EXTRA_MODULE[0] != M:
            EXTRA_MODULE[0] = M
            _PREFABS.clear()
        self.inst = []          # dict(shape=(meta, meshes or None), M=4x4, src, key, owner, kind, name)
        self.markers = []       # dict(kind, name, pos, src, key, owner)
        self.ledger = Ledger()
        self.levels = {}
        self.mode = None        # 'siege': every entity in siege mode (baseline.py: a native scene as besieged)
        p = self.path(f'native_wall_levels_{scene}.tsv')
        for l in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
            f = l.rstrip(NL).split('\t')
            if len(f) >= 2:
                self.levels[f[0]] = f[1]

    def path(self, rel):
        """A world file, from the overlay folder when it shadows the module's -- but the module's own when the overlay holds only a
        copy of it (a plan's completion: preview_build.py --plan's 'copy' rows): the same bytes, and the module's are read already
        (vc11 dry run 12: the plan's kit took 104 s reading 1 GB of freshly written copies, 12 s once they had been read)."""
        if self.overlay and os.path.exists(os.path.join(self.overlay, rel)):
            if norm_rel(rel) in overlay_copies(self.overlay):
                return os.path.join(self.M, rel)
            return os.path.join(self.overlay, rel)
        return os.path.join(self.M, rel)

    # -- one entity, recursively
    def _on(self, e, owner, mode='civilian'):
        lv = e.find('levels')
        if lv is None or not len(lv):
            return True
        names = {x.get('name') for x in lv}
        lvp = names & {'base', 'level_1', 'level_2', 'level_3'}
        mdp = names & {'civilian', 'siege', 'sally'}
        want = self.levels.get(owner, 'level_3')
        return (not lvp or want in lvp or 'base' in lvp) and (not mdp or mode in mdp)

    def _entity(self, e, P, src, key, owner, fam, override=None):
        if not self._on(e, owner, 'siege' if (fam == 'siege' or self.mode == 'siege') else 'civilian'):
            self.ledger.add(fam, 'level_hidden')
            return
        if e.get('visible') == 'false' or (override is not None and override.get('visible') == 'false'):
            self.ledger.add(fam, 'hidden')
            return
        name = e.get('prefab')
        tpl = None
        if name:
            tpl = prefabs().get(name)
            if tpl is None:
                self.ledger.add(fam, 'unresolved', 'prefab:' + name)
                return
        src_e = tpl if tpl is not None else e
        tr = override.find('transform') if override is not None and override.find('transform') is not None else e.find('transform')
        if tr is None and tpl is not None:
            tr = tpl.find('transform')
        M = P @ frame(tr)
        label = name or e.get('old_prefab_name') or e.get('name') or '?'
        any_shape = False
        comps = src_e.find('components')
        for c in (list(comps) if comps is not None else []):
            if c.tag == 'meta_mesh_component':
                Mc = M @ frame(c, pos='position', rot='rotation', scl='scale')
                n = c.get('name')
                listed = [m.get('name') for m in c.findall('mesh') if m.get('name')]
                if n:
                    if SKIP_MESH.search(n):
                        self.ledger.add(fam, 'skipped', n)
                        continue
                    self.inst.append(dict(shape=(n, None), M=Mc, src=src, key=key, owner=owner, kind=fam, name=label))
                    any_shape = True
                elif listed:
                    metas = {}
                    for mn in listed:
                        metas.setdefault(mn.split('.')[0], []).append(mn)
                    for meta, ms in metas.items():
                        if SKIP_MESH.search(meta):
                            self.ledger.add(fam, 'skipped', meta)
                            continue
                        self.inst.append(dict(shape=(meta, tuple(ms)), M=Mc, src=src, key=key, owner=owner, kind=fam, name=label))
                        any_shape = True
            elif c.tag in ('decal_component', 'light_component', 'particle_system_instanced_component', 'particle_system_component'):
                self.markers.append(dict(kind=c.tag.replace('_component', ''), name=label, pos=M[:3, 3].copy(), src=src, key=key, owner=owner))
                any_shape = True
        if any_shape:
            self.ledger.add(fam, 'shape')
        elif MARKER_NAME.search(label) or e.find('scripts') is not None or (tpl is not None and tpl.find('scripts') is not None):
            self.markers.append(dict(kind='marker', name=label, pos=M[:3, 3].copy(), src=src, key=key, owner=owner))
            self.ledger.add(fam, 'marker')
        else:
            self.ledger.add(fam, 'group')       # a plain group: its children carry the shapes
        # children: the template's (with the instance's _index_ overrides) and the entity's own
        ovr = {}
        own_kids = []
        for k in (e.find('children') if e.find('children') is not None else []):
            if k.tag != 'game_entity':
                continue
            if k.get('_index_') is not None and tpl is not None:
                ovr[int(k.get('_index_'))] = k
            else:
                own_kids.append(k)
        sub = override.find('children') if override is not None and override.find('children') is not None else None
        if sub is not None:
            for k in sub:
                if k.tag == 'game_entity' and k.get('_index_') is not None:
                    ovr.setdefault(int(k.get('_index_')), k)
        if tpl is not None:
            tk = [k for k in (tpl.find('children') if tpl.find('children') is not None else []) if k.tag == 'game_entity']
            for i, k in enumerate(tk):
                self._entity(k, M, src, f'{key}/{i}', owner, fam, override=ovr.get(i))
        for i, k in enumerate(own_kids):
            self._entity(k, M, src, f'{key}/+{i}', owner, fam)

    def resolve(self, log=print, only=None, scene_xscene=True, siege=True):
        packs = self.path(os.path.join('StreamPacks', self.scene))
        n_p = 0
        for fn in sorted(os.listdir(packs)) if os.path.isdir(packs) else ():
            if not fn.endswith(".pack") or (only and fn[:-5] not in only):
                continue
            src = fn[:-5]
            owner = src[:-5] if src.endswith('_port') else src
            fam = family(src)
            data = open(self.path(os.path.join('StreamPacks', self.scene, fn)), 'rb').read()   # (a copied pack: the module's own)
            i = 0
            while i < len(data):
                j = data.index(b'\n', i); pname = data[i:j].decode('latin1'); i = j + 1
                j = data.index(b'\n', i); nb = int(data[i:j]); i = j + 1
                try:
                    r = ET.fromstring(data[i:i + nb])
                except ET.ParseError:
                    self.ledger.add(fam, 'unresolved', 'xml:' + pname)
                    i += nb
                    continue
                i += nb
                es = r.find('entities')
                for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
                    self._entity(e, np.eye(4), src, f'{pname}/{k}', src if fam != 'tile_c' else '', fam)
                n_p += 1
        # the far shells: each settlement's largest pieces in chunk scenes (native_far_shells_<world>.tsv: id, scene, group, x, y, n)
        fp = self.path(f'native_far_shells_{self.scene}.tsv')
        n_s = 0
        for l in (open(fp, encoding='utf-8').read().splitlines() if os.path.exists(fp) else ()):
            f = l.split('\t')
            if l.startswith('#') or len(f) < 2:
                continue
            sx = self.path(os.path.join('SceneObj', f[1], 'scene.xscene'))
            if not os.path.exists(sx):
                self.ledger.add('farshell', 'unresolved', 'scene:' + f[1])
                continue
            es = ET.parse(sx).getroot().find('entities')
            for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
                self._entity(e, np.eye(4), 'farshell:' + f[0], f'{f[1]}/{k}', f[0], 'farshell')
            n_s += 1
        # the siege layer: what a besieged settlement adds, from the packs the game loads (siege.py: SiegeLayers/<world>/<id>.pack);
        # its own layer, src 'siege:<id>', judged on its own (rules --siege)
        n_siege = 0
        if siege:
            import siege as siege_
            n_siege = siege_.resolve(self)
        xs = self.path(os.path.join("SceneObj", self.scene, "scene.xscene")) if scene_xscene else None
        root = ET.parse(xs).getroot() if xs else None
        es = root.find('entities') if root is not None else None
        for k, e in enumerate(es.findall('game_entity') if es is not None else ()):
            nm = e.get('name') or ''
            fam = 'scene:' + (re.sub(r'(_-?\d+)+$', '', nm) or '?')
            if nm.startswith('cwe_far_'):
                fam = 'scene:cwe_far'
            self._entity(e, np.eye(4), 'scene.xscene', f'scene/{k}:{nm}', '', fam)
        if log:
            t = self.ledger.totals()
            log(f'resolver: {n_p} pack pieces, {n_s} far shell chunks, {n_siege} siege pieces and scene.xscene: {len(self.inst):,} mesh instances, {len(self.markers):,} markers; ledger {t}')
        return self

    def metas(self):
        return sorted({i['shape'][0] for i in self.inst})


def window_origin(M, scene):
    o = {}
    p = os.path.join(M, f'native_scene_map_{scene}.txt')
    for line in (open(p, encoding='utf-8') if os.path.exists(p) else ()):
        k, _, v = line.strip().partition('=')
        if k in ('cx0', 'cy0'):
            o[k] = float(v)
    return o.get('cx0', 0.0), o.get('cy0', 0.0)
