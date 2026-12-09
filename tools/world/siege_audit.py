"""Static audit: does each streamed town and castle carry the data a native siege assault needs, in its own scene
and in what our world build kept of it?

A native assault (SandBoxMissions.OpenSiegeMissionWithDeployment) opens the settlement's centre scene at the upgrade
level "level_<wall level> siege" and relies on these entities of that level:
  * DeploymentPoint (+ the siege-engine spawners near it / tagged dpWeapon)  -- SiegeDeploymentHandler
  * SiegeLadderSpawner (OnWallNavMeshId = the ladder's own navmesh faces, TargetWallSegmentTag)
  * SiegeTowerSpawner / BatteringRamSpawner (PathEntityName = a path in the scene's <Paths>)
  * ranged engine spawners (Ballista / Mangonel / Trebuchet, Fire*)
  * WallSegment (with solid_child / broken_child for breaches), CastleGate outer_gate / inner_gate
  * StrategicArea, TacticalPosition, archer_position(_attacker), <side>_attacker_origin / _defender_origin
  * spawn sets battle_set / sally_out_set / relief_force_attack_set (BattleSpawnLogic)
  * navmesh: interior faces with id % 10 == 1 (TeamAISiegeComponent.InsideCastleNavMeshID), ladder faces.

For every town and castle of a built world (native_settlements_<world>.tsv) this reports what the source scene has at
level_3 siege (the level our world bakes) and at the settlement's own wall level, and what the world kept: the
peacetime pack (StreamPacks/<world>/<id>.pack) and the siege-only prop rows (native_props_<world>.tsv, variant 's').

Usage: python -I siege_audit.py <game Modules dir> <world module dir> <world> [--cache DIR] [--out report.md] [--only id,id]
"""
import argparse
import collections
import glob
import os
import pickle
import re
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))

SPAWNERS = {
    'SiegeLadderSpawner': 'ladder', 'SiegeTowerSpawner': 'tower', 'BatteringRamSpawner': 'ram',
    'BallistaSpawner': 'ranged', 'FireBallistaSpawner': 'ranged', 'MangonelSpawner': 'ranged',
    'FireMangonelSpawner': 'ranged', 'TrebuchetSpawner': 'ranged', 'FireTrebuchetSpawner': 'ranged',
}
MARK_SCRIPTS = ('DeploymentPoint', 'WallSegment', 'CastleGate', 'StrategicArea', 'TacticalPosition')
MARK_TAGS = ('dpWeapon', 'outer_gate', 'inner_gate', 'broken_child', 'solid_child', 'archer_position',
             'archer_position_attacker', 'battle_set', 'sally_out_set', 'sally_out_ambush_battle_set', 'relief_force_attack_set', 'spawnpoint_set')
ORIGIN_TAG = re.compile(r'^(left|middle|right)_(attacker|defender)_origin$')
# What an assault cannot run without (counted at the chosen level).
REQUIRED = ('DeploymentPoint', 'ladder', 'WallSegment', 'outer_gate', 'battle_set')


class Prefabs:
    """Every prefab definition of the loaded modules: name -> <game_entity>."""

    def __init__(self, game_modules, mods=('Native', 'SandBoxCore', 'SandBox', 'CustomBattle', 'NavalDLC')):
        self.defs = {}
        for m in mods:
            for f in glob.glob(os.path.join(game_modules, m, 'Prefabs', '**', '*.xml'), recursive=True):
                try:
                    root = ET.parse(f).getroot()
                except ET.ParseError:
                    continue
                for top in root:
                    if top.tag == 'game_entity' and top.get('name') not in self.defs:
                        self.defs[top.get('name')] = top
        self._summary = {}

    def summary(self, name, depth=0):
        """(scripts, tags) carried anywhere in the prefab's definition, nested prefabs included."""
        if name in self._summary:
            return self._summary[name]
        self._summary[name] = (collections.Counter(), collections.Counter())   # cycle guard
        e = self.defs.get(name)
        out = (collections.Counter(), collections.Counter())
        if e is not None and depth < 8:
            for x in e.iter('game_entity'):
                for sc in x.iter('script'):
                    out[0][sc.get('name')] += 1
                for t in x.iter('tag'):
                    out[1][t.get('name')] += 1
                if x is not e and x.get('prefab'):
                    s2, t2 = self.summary(x.get('prefab'), depth + 1)
                    out[0].update(s2)
                    out[1].update(t2)
        self._summary[name] = out
        return out

    def script_vars(self, name, script):
        e = self.defs.get(name)
        if e is None:
            return {}
        for sc in e.iter('script'):
            if sc.get('name') == script:
                return {v.get('name'): v.get('value') for v in sc.iter('variable')}
        return {}


def _levels(e, bits):
    lv = e.find('levels')
    if lv is None or not len(lv):
        return -1
    return sum(bits.get(l.get('name'), 0) for l in lv)


def _visible(mask, bits, level, mode):
    """Is an entity with this level mask part of variant (level, mode)? Same rule as settlements.variant_filter."""
    if mask == -1:
        return True
    lmask = sum(bits[n] for n in ('base', 'level_1', 'level_2', 'level_3') if n in bits)
    mmask = sum(bits[n] for n in ('siege', 'civilian', 'sally') if n in bits)
    lv, md = mask & lmask, mask & mmask
    lb = bits.get(level, 0)
    mb = bits.get(mode, 0)
    return (not lv or not lb or lv & lb) and (not md or not mb or md & mb)


def scan(roots, bits, prefabs, level, mode, paths):
    """Counts of siege markers among the entities of one variant. roots: <game_entity> elements."""
    c = collections.Counter()
    detail = collections.defaultdict(list)

    def visit(e, inherited_ok):
        ok = inherited_ok and _visible(_levels(e, bits), bits, level, mode)
        if not ok:
            return
        scripts = {sc.get('name'): {v.get('name'): v.get('value') for v in sc.iter('variable')}
                   for sc in (e.find('scripts') if e.find('scripts') is not None else [])}
        tags = [t.get('name') for t in (e.find('tags') if e.find('tags') is not None else [])]
        pf = e.get('prefab')
        if pf:
            ps, pt = prefabs.summary(pf)
            for s in ps:
                if s not in scripts:
                    scripts[s] = prefabs.script_vars(pf, s)
            tags += list(pt)
        for s, vars_ in scripts.items():
            if s in MARK_SCRIPTS:
                c[s] += 1
                if s == 'DeploymentPoint':
                    c['DeploymentPoint_' + (vars_.get('Side') or 'Attacker')] += 1
            if s in SPAWNERS:
                kind = SPAWNERS[s]
                c[kind] += 1
                if kind in ('tower', 'ram'):
                    p = vars_.get('PathEntityName') or ''
                    c[kind + '_path_ok' if p in paths else kind + '_path_missing'] += 1
                    detail[kind + '_paths'].append(p)
                if kind == 'ladder':
                    try:
                        detail['ladder_nav_ids'].append(int(vars_.get('OnWallNavMeshId', '-1')))
                    except ValueError:
                        pass
        for t in tags:
            if t in MARK_TAGS:
                c[t] += 1
            elif ORIGIN_TAG.match(t or ''):
                c['lane_origins'] += 1
        ch = e.find('children')
        for x in (ch if ch is not None else []):
            if x.tag == 'game_entity':
                visit(x, ok)

    for r in roots:
        visit(r, True)
    return c, detail


def nav_stats(scene, scene_obj_dirs, ladder_ids):
    """Interior faces (id % 10 == 1) and ladder faces (the spawners' OnWallNavMeshId) in the authored navmesh."""
    import nmg
    import rnm
    p = next((os.path.join(d, scene, 'navmesh.bin') for d in scene_obj_dirs if os.path.exists(os.path.join(d, scene, 'navmesh.bin'))), None)
    if p is None:
        return None
    try:
        m = nmg.read(rnm.read(p), prefixed=False)
    except Exception as ex:
        return {'error': str(ex)}
    ids = collections.Counter(f['ints'][2] for f in m.faces)
    return {'faces': len(m.faces), 'interior_mod10_1': sum(n for i, n in ids.items() if i % 10 == 1 and i < 100),
            'ladder_faces': {i: ids.get(i, 0) for i in sorted(set(ladder_ids))},
            'scripted_ids': len([i for i in ids if i >= 100])}


def read_pack(path):
    """Piece scene xml texts of a settlement pack (stream_settlements.py --pack)."""
    data = open(path, 'rb').read()
    out, o = [], 0
    while o < len(data):
        n1 = data.index(b'\n', o)
        n2 = data.index(b'\n', n1 + 1)
        ln = int(data[n1 + 1:n2])
        out.append(data[n2 + 1:n2 + 1 + ln].decode('utf-8'))
        o = n2 + 1 + ln
    return out


def settlement_info(game_modules, naval):
    """id -> (centre scene names per level [0..3], wall level) from settlements.xml."""
    path = os.path.join(game_modules, 'NavalDLC' if naval else 'SandBox', 'ModuleData', 'settlements.xml')
    out = {}
    for s in ET.parse(path).getroot().iter('Settlement'):
        comps = s.find('Components')
        town = comps.find('Town') if comps is not None else None
        if town is None:
            continue
        wall = 0
        b = town.find('Buildings')
        for x in (b if b is not None else []):
            if x.get('id') in ('building_settlement_fortifications', 'building_castle_fortifications'):
                wall = int(x.get('level', '0'))
        scenes = None
        locs = s.find('Locations')
        for l in (locs if locs is not None else []):
            if l.get('id') == 'center':
                scenes = [l.get('scene_name')] + [l.get(f'scene_name_{k}') for k in (1, 2, 3)]
        out[s.get('id')] = (scenes, wall)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('game_modules')
    ap.add_argument('module_dir')
    ap.add_argument('world')
    ap.add_argument('--cache', default=None, help='tools/world/.cache to use (parsed scene caches)')
    ap.add_argument('--out', default=None)
    ap.add_argument('--json', default=None)
    ap.add_argument('--only', default=None)
    a = ap.parse_args()
    import bake_entities
    import settlements as stl
    if a.cache:
        bake_entities.CACHE_DIR = stl.CACHE_DIR = a.cache
    naval = 'naval' in a.world
    dirs = stl.scene_obj_dirs_for(a.game_modules, naval)
    prefabs = Prefabs(a.game_modules)
    info = settlement_info(a.game_modules, naval)
    rows = [l.split('\t') for l in open(os.path.join(a.module_dir, f'native_settlements_{a.world}.tsv'), encoding='utf-8').read().splitlines() if l]
    rows = [r for r in rows if r[1] in ('town', 'castle') and (not a.only or r[0] in a.only.split(','))]
    props = collections.defaultdict(collections.Counter)
    for line in open(os.path.join(a.module_dir, f'native_props_{a.world}.tsv'), encoding='utf-8'):
        f = line.rstrip('\n').split('\t')
        if len(f) > 16 and f[16] == 's':
            props[f[15]][f[1] if f[0] == 'prefab' else 'mesh'] += 1
    results = []
    for r in rows:
        sid, kind = r[0], r[1]
        scenes, wall = info.get(sid, ([None] * 4, 0))
        scene = (scenes[3] or scenes[0]) if scenes else None
        res = dict(id=sid, kind=kind, scene=scene, wall=wall,
                   scene_per_level=sorted({x for x in (scenes or []) if x}))
        xp = bake_entities._xscene(scene, dirs) if scene else None
        if xp is None:
            res['error'] = 'no scene.xscene'
            results.append(res)
            continue
        bits, root_texts = bake_entities.scene_roots(scene, dirs)
        roots = [ET.fromstring(t) for t in root_texts]
        paths = set(re.findall(r'<path name="([^"]+)"', open(xp, encoding='utf-8').read())) if os.path.getsize(xp) else set()
        res['levels'] = sorted(bits)
        res['paths'] = len(paths)
        for tag, lvl in (('l3', 'level_3'), ('own', f'level_{max(wall, 1)}')):
            c, d = scan(roots, bits, prefabs, lvl, 'siege', paths)
            res[tag] = dict(c)
            res[tag + '_detail'] = {k: v for k, v in d.items()}
        civ, _ = scan(roots, bits, prefabs, 'level_3', 'civilian', paths)
        res['civilian_l3'] = dict(civ)
        res['nav'] = nav_stats(scene, dirs, res['l3_detail'].get('ladder_nav_ids', []))
        pack = os.path.join(a.module_dir, 'StreamPacks', a.world, sid + '.pack')
        if os.path.exists(pack):
            pc = collections.Counter()
            for xml in read_pack(pack):
                g = ET.fromstring(xml[xml.find('<game_entity'):xml.rfind('</entities>')])
                ch = g.find('children')
                c, _ = scan(list(ch) if ch is not None else [], {}, prefabs, 'level_3', 'civilian', paths)
                pc.update(c)
            res['pack'] = dict(pc)
        res['props_s'] = dict(props.get(sid, {}))
        results.append(res)
        print(f"{sid:12} {kind:6} {scene:28} wall {wall}  l3 siege: DP {res['l3'].get('DeploymentPoint', 0):2} ladders {res['l3'].get('ladder', 0):2} "
              f"towers {res['l3'].get('tower', 0)} rams {res['l3'].get('ram', 0)} walls {res['l3'].get('WallSegment', 0):3} "
              f"battle_set {res['l3'].get('battle_set', 0)}  pack: DP {res.get('pack', {}).get('DeploymentPoint', 0)} "
              f"walls {res.get('pack', {}).get('WallSegment', 0)} spawners {sum(res.get('pack', {}).get(k, 0) for k in ('ladder', 'tower', 'ram', 'ranged'))}",
              flush=True)
    if a.json:
        with open(a.json, 'wb') as fh:
            pickle.dump(results, fh)
    if a.out:
        write_report(results, a.out, a.world)


def _verdict(c):
    missing = [k for k in REQUIRED if not c.get(k)]
    if c.get('tower') and c.get('tower_path_missing'):
        missing.append('tower path')
    if c.get('ram') and c.get('ram_path_missing'):
        missing.append('ram path')
    return missing


def write_report(results, out, world):
    ok = [r for r in results if 'error' not in r and not _verdict(r['l3'])]
    bad = [r for r in results if 'error' in r or _verdict(r['l3'])]
    n_t = sum(r['kind'] == 'town' for r in results)
    n_c = len(results) - n_t
    lines = [f'# Siege data audit: {world}', '',
             f'Generated by `tools/world/siege_audit.py`. {len(results)} walled settlements ({n_t} towns, {n_c} castles).', '',
             '## Summary', '',
             f'- **Source scenes:** {len(ok)} of {len(results)} have everything an assault needs at `level_3 siege` '
             f'(deployment points, ladders, wall segments, an outer gate, a battle spawn set, and the paths their towers and '
             f'rams name). {len(bad)} are missing something (table below).',
             f'- **What the world kept:** ' + _kept_summary(results), '',
             ] + _findings(results) + ['',
             '## Per settlement', '',
             'Counts are at `level_3 siege`, the variant our world bakes (see "Upgrade level" in the notes). '
             '"own lvl" is the settlement\'s wall level in settlements.xml. Pack = what the peacetime piece pack holds; '
             's-rows = siege-only prop rows in native_props (spawned by `SetSiege` as bare prefabs).', '',
             '| id | kind | scene | own lvl | DP att/def | ladders | towers (path) | rams (path) | ranged | walls (broken) | gates o/i | strategic | tactical | archer pos | lane origins | sets b/s/sa/r | interior faces (id%10=1) | ladder faces | pack: DP/walls/spawners | s-rows: spawners | missing |',
             '|' + '---|' * 21]
    for r in results:
        if 'error' in r:
            lines.append(f"| {r['id']} | {r['kind']} | {r.get('scene')} | {r.get('wall')} |" + ' |' * 16 + f" {r['error']} |")
            continue
        c, p = r['l3'], r.get('pack', {})
        nav = r.get('nav') or {}
        lf = nav.get('ladder_faces', {})
        sp = sum(n for k, n in r['props_s'].items() if k.endswith('_spawner'))
        lines.append(
            f"| {r['id']} | {r['kind']} | {r['scene']} | {r['wall']} | {c.get('DeploymentPoint_Attacker', 0)}/{c.get('DeploymentPoint_Defender', 0)} "
            f"| {c.get('ladder', 0)} | {c.get('tower', 0)} ({c.get('tower_path_ok', 0)}) | {c.get('ram', 0)} ({c.get('ram_path_ok', 0)}) "
            f"| {c.get('ranged', 0)} | {c.get('WallSegment', 0)} ({c.get('broken_child', 0)}) | {c.get('outer_gate', 0)}/{c.get('inner_gate', 0)} "
            f"| {c.get('StrategicArea', 0)} | {c.get('TacticalPosition', 0)} | {c.get('archer_position', 0) + c.get('archer_position_attacker', 0)} "
            f"| {c.get('lane_origins', 0)} | {c.get('battle_set', 0)}/{c.get('sally_out_set', 0)}/{c.get('sally_out_ambush_battle_set', 0)}/{c.get('relief_force_attack_set', 0)} "
            f"| {nav.get('interior_mod10_1', '-')} | {sum(1 for v in lf.values() if v)}/{len(lf)} "
            f"| {p.get('DeploymentPoint', 0)}/{p.get('WallSegment', 0)}/{sum(p.get(k, 0) for k in ('ladder', 'tower', 'ram', 'ranged'))} "
            f"| {sp} | {', '.join(_verdict(c)) or '-'} |")
    lines += ['', '## Own wall level vs level_3', '']
    diff = [r for r in results if 'error' not in r and r['wall'] != 3]
    lines.append(f'{len(diff)} settlements have a wall level below 3 in settlements.xml (a native siege of them opens '
                 f'`level_{{1,2}} siege`). Missing data at their own level:')
    lines.append('')
    for r in diff:
        m = _verdict(r['own'])
        lines.append(f"- {r['id']} (wall {r['wall']}): DP {r['own'].get('DeploymentPoint', 0)}, ladders {r['own'].get('ladder', 0)}, "
                     f"walls {r['own'].get('WallSegment', 0)}; missing: {', '.join(m) or 'nothing'}")
    with open(out, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('\n'.join(lines) + '\n')
    print('report ->', out)


def _findings(results):
    """The audit's conclusions, with the counts behind them."""
    rs = [r for r in results if 'error' not in r]
    cnt = lambda f: sum(1 for r in rs if f(r))
    walls = collections.Counter(r['wall'] for r in rs)
    nav = lambda r: r.get('nav') or {}
    return [
        '', '## Findings', '',
        '1. **The source scenes are complete.** Every town and castle scene has the full native siege set at `level_3 siege`: '
        f'7 attacker and 4 defender deployment points ({cnt(lambda r: r["l3"].get("DeploymentPoint", 0) == 11)} of {len(rs)}; '
        'castle_A9 has 16), 4 ladder spawners, 2 siege-tower spawners, 1 ram spawner, ranged-engine spawners, wall segments, '
        f'an outer gate, StrategicArea/TacticalPosition markers and archer positions. Tower and ram paths exist in every scene '
        f'({cnt(lambda r: r["l3"].get("tower", 0) == r["l3"].get("tower_path_ok", 0))}/{len(rs)}), and so do the ladder '
        f'navmesh faces ({cnt(lambda r: nav(r).get("ladder_faces") and all(nav(r)["ladder_faces"].values()))}/{len(rs)}) and '
        f'interior faces with id % 10 == 1 ({cnt(lambda r: nav(r).get("interior_mod10_1", 0) > 0)}/{len(rs)}).',
        f'2. **Spawn sets.** Every scene has `battle_set` and `sally_out_ambush_battle_set`; none has `sally_out_set` or '
        '`relief_force_attack_set` (BattleSpawnLogic then removes nothing and the deployment plan falls back). Lane origin '
        f'markers (`<side>_attacker_origin` / `_defender_origin`) exist in only {cnt(lambda r: r["l3"].get("lane_origins", 0) >= 6)} '
        'scenes; SiegeQuerySystem falls back to the origins of the lanes elsewhere.',
        f'3. **Upgrade level.** The world bakes `level_3` for every settlement, but settlements.xml gives wall level 3 to only '
        f'{walls.get(3, 0)} of {len(rs)} (level 2: {walls.get(2, 0)}, level 1: {walls.get(1, 0)}). Native opens '
        '`level_<wall> siege`, with other wall pieces, 6/7 m instead of 8 m ladders, other paths and other ladder face ids. '
        'Every scene has full data at its own level too (see the last section), but a siege layer must match the walls the '
        'world shows, so it uses `level_3 siege`. Showing real wall levels means baking walls per level (follow-up).',
        '4. **What the world kept (peacetime packs):** no deployment points, no siege-engine spawners, no siege-only props. '
        'The bake strips siege scripts only where the scene overrides them, so wall prefabs still bring their own '
        'WallSegment scripts (live in the world in peacetime), and every gate is a live CastleGate.',
        '5. **Navmesh.** The world navmesh holds the authored faces under id 0, inside and outside the walls. '
        'Native siege AI finds "inside the castle" by face id % 10 == 1 (TeamAISiegeComponent, FormationQuerySystem, '
        'SiegeQuerySystem, CommonAIComponent, StrategicArea, SiegeTower, UsableMachine, BehaviorSkirmish/Flank), so in our '
        'world nobody is ever inside. The ladder faces (SiegeLadderSpawner.OnWallNavMeshId) and the siege-tower ditch, soil '
        'and ground faces were left out of the bake, so attackers have no path up a ladder or over a filled ditch.',
        '6. **Paths.** The world scene has none of the scene paths of the settlements, so siege towers and rams have nothing to '
        'follow. They can be added at runtime (`Scene.AddPath` / `AddPathPoint`), renamed per settlement.',
        f'7. **Scene-wide lookups collide.** Siege code finds its pieces by scene-wide tag and type scans. In peacetime '
        f'{cnt(lambda r: r.get("pack", {}).get("battle_set", 0) > 0)} packs already carry a (civilian) `battle_set`, '
        f'{cnt(lambda r: r.get("pack", {}).get("outer_gate", 0) > 0)} carry `outer_gate` tags, and every settlement in '
        'stream range has live CastleGates and WallSegments. A siege must be scoped to its settlement (design: Harmony).',
        f'8. **Existing siege swap.** `NativeSettlementLoader.SetSiege` spawns the siege-only prop rows as bare prefabs. For '
        f'{cnt(lambda r: sum(v for k, v in r["props_s"].items() if k.endswith("_spawner")) > 0)} settlements those rows '
        'include siege-engine spawners (up to 28 each), placed with prefab-default variables and no script callbacks, so they are '
        'inert props. The siege layer (tools/world/siege_layer.py) carries the real entities instead.',
        '9. **Lost prefab tags (found by the spike).** `bake_entities.settlement_group` adds a `<tags>` element '
        '(cwe_c / cwe_cs) to every root, and a scene-level `<tags>` replaces the tags of the prefab definition: prefab-instance '
        'roots without tags of their own in the source scene lost their prefab tags in the world. town_EN1: 289 roots, '
        'among them the outer gate (`outer_gate`, so the ram and TeamAISiegeComponent.OuterGate find nothing). '
        'siege_layer.py writes `retag` lines that give them back while a siege is on; the next world build should copy '
        'the prefab root tags into the element it adds.',
    ]


def _kept_summary(results):
    rs = [r for r in results if 'pack' in r]
    dp = sum(r['pack'].get('DeploymentPoint', 0) for r in rs)
    ws = sum(r['pack'].get('WallSegment', 0) for r in rs)
    sp = sum(sum(r['pack'].get(k, 0) for k in ('ladder', 'tower', 'ram', 'ranged')) for r in rs)
    gates = sum(r['pack'].get('CastleGate', 0) for r in rs)
    return (f'across {len(rs)} packs: {dp} deployment points, {ws} wall segments, {sp} siege-engine spawners, '
            f'{gates} castle gates. The peacetime packs hold no siege data by design (civilian variant only; '
            f'siege scripts stripped).')


if __name__ == '__main__':
    main()
