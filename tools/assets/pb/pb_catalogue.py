"""R-139: catalogue every piece of Persistent Bannerlord 1.8.0 (used with the PB team's permission, 2026-11-29).

    python -I tools/assets/pb/pb_catalogue.py [--out <dir>]

Writes PB_CATALOGUE.tsv (one row per piece) and pb_catalogue.json (the same rows plus what the module maker needs) to
--out (default tools/assets/pb). Reads the extracted PB copy as data only; never runs or loads anything from it.
"""
import argparse
import collections
import json
import os
import re
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pb_common as C  # noqa: E402

COLS = ('kind', 'id', 'what', 'pb_file', 'source', 'tpac', 'disk_kb', 'mem_kb', 'period', 'owner', 'status', 'our_id', 'notes')

OWN = {
    'siege': 'siege works R-136 (local_36550c00)',
    'variety': 'variety R-138 (local_0ed9296c)',
    'interiors': 'interiors R-135 (local_ffee2d62)',
    'town': 'town life R-94 (local_0c0b8319)',
    'water': 'water and ships R-133 (local_cc13e3ce)',
    'aftermath': 'relay: battle aftermath and hunting',
    'marks': 'relay: lasting marks (design first)',
    'gear': 'relay: gear pack',
    'guns': 'relay: guns and cannons design (R-139)',
    'music': 'relay: music',
    'light': 'relay: light and atmosphere',
    'mp': 'relay: multiplayer-only (parked)',
}
PREFAB_OWNER = {
    'siege': 'pb_ballista pb_buildable_siege pb_buildable_trench pb_constructor pb_deployed_pavise pb_destructable_structures '
             'pb_destructable_walls pb_door_sally_destructable_1 pb_drawbridge pb_gates pb_onager pb_portcullis '
             'pb_portcullis_destructable pb_siege_equipment pb_siege_ladders pb_trebuchet pb_war_wagon pb_nondest_walls '
             'pb_rock_debris_effect pb_wide_fire_effect',
    'guns': 'pb_cannon pb_limber pb_musket_effect',
    'water': 'pb_cog_ship pb_carrack_ship pb_ships pb_siege_cog_ship pb_water_bodies pb_water_splash',
    'variety': 'PB_European_Buildings pb_arena_empire pb_bridges pb_cart pb_empire_buildings pb_factions pb_farm_prefabs '
               'pb_ferries pb_flora pb_fortress pb_handcart pb_keeps pb_markets pb_occluders pb_plants pb_trading pb_trough '
               'pb_use_moveable pb_elevator',
    'interiors': 'pb_architecture pb_misc pb_prisoner_cell pb_armory pb_armory_torrhen_v2 pb_workstations',
    'aftermath': 'pb_lootbags pb_moneybag pb_medic_tent pb_prisoner_wagon',
    'marks': 'pb_crops pb_mineables pb_charcoal_kiln pb_smelter_machine',
}
PREFAB_OWNER = {f: o for o, fs in PREFAB_OWNER.items() for f in fs.split()}
TPAC_OWNER = {
    'Corpse_and_carcass': 'aftermath', 'pb_prisonwagon': 'aftermath', 'pb_dombra': 'town', 'animations': 'town',
    'animations_2': 'town', 'pb_handgonner_animation_client': 'guns', 'pb_architectural': 'variety', 'pb_keeps': 'variety',
    'Age3-ArmorPack': 'gear', 'Landsknecht and Gun': 'gear', 'kume_helmet': 'gear', 'belt': 'gear', 'the_weapon_pack': 'gear',
    'pb_wolfmensch_stash': 'gear', 'gauntlet_ui_sandbox': 'mp', 'pb_identity': 'mp', 'pb_mapbackground_1': 'mp',
    'pb_mapicons': 'mp',
}
UI_TPACS = {'gauntlet_ui_sandbox', 'pb_identity', 'pb_mapbackground_1', 'pb_mapicons'}
LATE_TPACS = {'Age3-ArmorPack', 'Landsknecht and Gun', 'pb_handgonner_animation_client'}
GUN_RX = re.compile(r'gun|musket|arquebus|harquebus|handgon|cannon|limber|powder|ramrod|bullet|matchlock|grenad|firearm|_shot\b', re.I)
LATE_RX = re.compile(r'landsknecht|musketeer|tricorn|bicorn|age3|carrack|cuirassier|morion|plate_late|armorlate|late_', re.I)
KEYWORD_OWNER = [
    (GUN_RX, 'guns'),
    (re.compile(r'warwagon|war_wagon|ballista|onager|mangonel|trebuchet|siege|ladder|pavise|ram\b', re.I), 'siege'),
    (re.compile(r'ship|cog|boat|sail|ferry|oar|water', re.I), 'water'),
    (re.compile(r'ore\b|_ore|mine|coal|kiln|smelt|crop|cabbage|flax|wheat|orchard', re.I), 'marks'),
    (re.compile(r'corpse|carcass|meat|loot|prison|medic', re.I), 'aftermath'),
    (re.compile(r'cart|wagon|wheel|barrel|crate|sack', re.I), 'variety'),
]
# R-136 already copied these into CalradiaWorldEngine/Prefabs/pb_siege_works.xml (branch claude/r-136-siege-works)
TAKEN_BY_R136 = {'pb_buildable_earth_baskets', 'pb_buildable_earth_sack', 'pb_buildable_constructor', 'pb_deployed_pavise',
                 'pb_wood_watch_tower_destroyable'}
IN_PERIOD_SONGS = {'a_lentrada', 'kalenda_maya', 'quarte_estampie', 'stella_splendens', 'saltarello', 'palastinalied',
                   'herr_mannelig'}
# songs whose composition (or the recording/cue they copy) is under someone else's copyright today, from SONGS.md credits
RIGHTS_RISK = {
    'aoe2': 'an Age of Empires II cue (Microsoft); PB does not know its source',
    'swadian_hall': "a Warband track (TaleWorlds); PB does not know its source",
    'la_boheme': 'Charles Aznavour / Jacques Plante (1965), MIDI by Editions Midisong',
    'piaf_la_foule': 'Edith Piaf repertoire (La foule, 1957)',
    'thoughts': "System of a Down, 'Suggestions'",
    'dark_night': "'Dark Night' (Bogoslovsky, 1943)",
    'csardas': 'Vittorio Monti (died 1922; public domain in most places, check)',
    'fado_serenata': 'Augusto Hilario (died 1896): public domain; the INET-md transcription has its own terms',
}


def humanize(s):
    s = re.sub(r'^(pb|PB|pe|PE)_', '', s)
    return re.sub(r'[_\-]+', ' ', s).strip()


def owner_by_keyword(text, default):
    for rx, o in KEYWORD_OWNER:
        if rx.search(text):
            return o
    return default


def period_of(text, late_default=False):
    if GUN_RX.search(text):
        return 'out of period: gun or cannon (taken on the user\'s word, 11-29)'
    if late_default or LATE_RX.search(text):
        return 'late period (after 1300): taken on the user\'s word, 11-29'
    return 'fits 1100-1300'


def kb(n):
    return int(round((n or 0) / 1024))


class Cat:
    def __init__(self):
        self.ix = C.native_index()
        self.rows = []
        self.pb_assets = collections.defaultdict(dict)   # kind -> name -> tpac
        self.extra = {}

    def row(self, **r):
        for c in COLS:
            r.setdefault(c, '')
        self.rows.append(r)
        return r

    def native_has(self, kind, name):
        return name in self.ix.get(kind, {})

    # ---- asset packages -------------------------------------------------------------------------------------------
    def tpacs(self):
        ap = os.path.join(C.PB, 'AssetPackages')
        per = {}
        for f in sorted(os.listdir(ap)):
            if not f.endswith('.tpac'):
                continue
            stem = f[:-5]
            assets, declared = C.tpac_assets(os.path.join(ap, f))
            per[stem] = dict(declared=declared, found=len(assets), bytes=os.path.getsize(os.path.join(ap, f)), clashes=[])
            for a in assets:
                self.pb_assets[a['kind']].setdefault(a['name'], stem)
            for a in assets:
                text = a['name'] + ' ' + stem
                own = TPAC_OWNER.get(stem) or owner_by_keyword(text, 'variety')
                if stem in ('pack0', 'Pb_cannons_wagons_ores_ships'):
                    own = owner_by_keyword(a['name'], 'gear' if stem == 'pack0' else 'variety')
                clash = self.native_has('asset:' + a['kind'], a['name'])
                notes, status = [], 'taken'
                if clash:
                    notes.append('same name as a native %s in %s: loading this pack replaces it' % (a['kind'], self.ix['asset:' + a['kind']][a['name']]))
                    per[stem]['clashes'].append(a['name'])
                if stem in UI_TPACS:
                    status = 'parked: multiplayer UI art, not staged'
                # mixed packs: judge each asset by its own name (ores and ships share a pack with the cannons)
                mixed = ('pack0', 'Pb_cannons_wagons_ores_ships', 'Landsknecht and Gun', 'Age3-ArmorPack')
                period = period_of(a['name'] if stem in mixed else text, stem in LATE_TPACS)
                if 'gun' in period or 'late' in period:
                    status = 'taken (%s)' % ('gun/cannon, design pending' if 'gun' in period else 'late period')
                what = '%s: %s' % (a['kind'].replace('_', ' '), humanize(a['name']))
                if a['kind'] == 'texture' and a.get('w'):
                    what += ' (%dx%d %s)' % (a['w'], a['h'], a.get('fmt', ''))
                # textures: exact GPU bytes from size, format and mips; the rest: an estimate (LZ4 data x1.5 unpacked)
                mem = a.get('gpu') or int(max(a['size'], a['disk']) * 1.5)
                self.row(kind='tpac_' + a['kind'], id=a['name'], what=what, pb_file='AssetPackages/' + f,
                         source="PB's own (%s)" % f, tpac=f, disk_kb=kb(a['disk']), mem_kb=kb(mem), period=period,
                         owner=OWN[own], status=status, our_id=a['name'], notes='; '.join(notes))
        self.extra['tpacs'] = per
        replacing = {s for s, v in per.items() if v['clashes'] and s not in UI_TPACS}
        self.extra['native_replacing_tpacs'] = {s: per[s]['clashes'] for s in sorted(replacing)}
        for r in self.rows:
            stem = r['tpac'][:-5]
            if stem in replacing:
                r['status'] = ('parked: its pack replaces native %s; in the durable copy, not staged until repacked under new '
                               'names (guarded editor session)' % ', '.join(per[stem]['clashes']))

    # ---- prefabs --------------------------------------------------------------------------------------------------
    def prefabs(self):
        pf = os.path.join(C.PB, 'Prefabs')
        native_scripts = set(self.ix.get('script', {}))
        self.extra['prefab_scripts_stripped'] = collections.Counter()
        self.extra['prefab_renames'] = {}
        seen = {}
        for f in sorted(os.listdir(pf)):
            if not f.endswith('.xml'):
                continue
            stem = f[:-4]
            try:
                root = ET.parse(os.path.join(pf, f)).getroot()
            except ET.ParseError as e:
                self.row(kind='prefab_file', id=stem, what='prefab file that does not parse', pb_file='Prefabs/' + f,
                         status='parked: XML error %s' % e, owner=OWN.get(PREFAB_OWNER.get(stem, 'variety')))
                continue
            for ent in root.findall('game_entity'):
                name = ent.get('name', '')
                metas, shapes, scripts, effects, subs = set(), set(), set(), set(), set()
                for e in ent.iter():
                    if e.tag == 'meta_mesh_component' and e.get('name'):
                        metas.add(e.get('name'))
                    elif e.tag == 'mesh' and e.get('name'):
                        subs.add(e.get('name').split('.')[0])
                    elif e.tag == 'physics' and e.get('shape'):
                        shapes.add(e.get('shape'))
                    elif e.tag == 'script' and e.get('name'):
                        scripts.add(e.get('name'))
                    elif e.tag in ('effect', 'effect_ref') and e.get('base_effect'):
                        effects.add(e.get('base_effect').strip('{}').upper())
                pb_meshes = sorted(m for m in metas | subs if m in self.pb_assets['mesh'])
                pb_shapes = sorted(s for s in shapes if s in self.pb_assets['physics_shape'])
                missing = sorted(m for m in metas if m not in self.pb_assets['mesh'] and not self.native_has('asset:mesh', m))
                missing_sh = sorted(s for s in shapes if s not in self.pb_assets['physics_shape'] and not self.native_has('asset:physics_shape', s))
                pb_scripts = sorted(s for s in scripts if s not in native_scripts)
                unk_fx = sorted(g for g in effects if g not in self.ix.get('particle', {}))
                packs = sorted({self.pb_assets['mesh'][m] for m in pb_meshes} | {self.pb_assets['physics_shape'][s] for s in pb_shapes})
                source = "PB's own meshes (%s)" % ', '.join(p + '.tpac' for p in packs) if packs else 'native meshes rearranged (free)'
                own = PREFAB_OWNER.get(stem) or owner_by_keyword(name, 'variety')
                if GUN_RX.search(name):
                    own = 'guns'
                period = period_of(name + ' ' + stem + ' ' + ' '.join(pb_meshes))
                status, our = 'taken', name
                notes = []
                if name in TAKEN_BY_R136:
                    status = 'taken by R-136 (CalradiaWorldEngine/Prefabs/pb_siege_works.xml); not copied again'
                elif self.native_has('prefab', name):
                    our = 'pb_' + name if not name.lower().startswith('pb_') else 'pb_x_' + name
                    notes.append('native %s has a prefab of this name: renamed so it cannot replace it' % self.ix['prefab'][name])
                    self.extra['prefab_renames'][stem + '|' + name] = our
                elif name in seen:
                    our = name + '_' + re.sub(r'^pb_', '', stem.lower())
                    notes.append('PB defines this name twice (also in %s, a different version): this copy renamed' % seen[name])
                    self.extra['prefab_renames'][stem + '|' + name] = our
                elif not name.lower().startswith('pb_'):
                    notes.append('no pb_ prefix in PB; kept as is (no clash)')
                seen.setdefault(name, f)
                if pb_scripts:
                    notes.append('PB code components stripped in our copy: ' + ', '.join(pb_scripts))
                    self.extra['prefab_scripts_stripped'].update(pb_scripts)
                if missing:
                    notes.append('meshes in neither native nor PB packs: ' + ', '.join(missing[:6]) + (' ...' if len(missing) > 6 else ''))
                if missing_sh:
                    notes.append('physics shapes missing: ' + ', '.join(missing_sh[:4]))
                if unk_fx:
                    notes.append('particle effects not found in native XML (may live in packs): %d' % len(unk_fx))
                if 'gun' in period or 'late' in period:
                    status = 'taken (%s)' % ('gun/cannon, design pending' if 'gun' in period else 'late period') if status == 'taken' else status
                kind = 'particle_prefab' if (effects and not metas) or stem.endswith('_effect') else 'prefab'
                what = '%s from %s: %s' % ('particle effect' if kind == 'particle_prefab' else 'prefab', stem, humanize(name))
                if scripts:
                    what += ' [' + ', '.join(sorted(scripts))[:80] + ']'
                self.row(kind=kind, id=name, what=what, pb_file='Prefabs/' + f, source=source, tpac=', '.join(packs),
                         period=period, owner=OWN[own], status=status, our_id=our, notes='; '.join(notes))

    # ---- module data ----------------------------------------------------------------------------------------------
    def _xml(self, rel):
        p = os.path.join(C.PB, rel)
        try:
            return ET.parse(p).getroot()
        except ET.ParseError:
            with open(p, encoding='utf-8-sig', errors='replace') as f:
                return ET.fromstring(f.read())

    def items(self):
        md = os.path.join(C.PB, 'ModuleData')
        files = [os.path.join('Items', f) for f in sorted(os.listdir(os.path.join(md, 'Items')))] + \
                [os.path.join('Animals', f) for f in sorted(os.listdir(os.path.join(md, 'Animals')))]
        self.extra['item_renames'] = {}
        for rel in files:
            stem = os.path.basename(rel)[:-4]
            root = self._xml(os.path.join('ModuleData', rel))
            for it in root:
                if it.tag not in ('Item', 'CraftedItem'):
                    continue
                iid = it.get('id', '')
                mesh = it.get('mesh', '')
                typ = it.get('Type', it.get('crafting_template', it.tag))
                pack = self.pb_assets['mesh'].get(mesh)
                source = "PB's own mesh (%s.tpac)" % pack if pack else ('native mesh' if mesh and self.native_has('asset:mesh', mesh) else
                                                                       ('crafted from pieces' if it.tag == 'CraftedItem' else 'mesh not found: ' + mesh))
                own = {'pb_instruments': 'town', 'pb_food': 'marks', 'pb_resources': 'marks', 'pb_tools': 'marks',
                       'pb_banners': 'variety', 'pb_animals': 'aftermath'}.get(stem, 'gear')
                text = iid + ' ' + mesh  # not the pack name: ores share a pack with the cannons
                if GUN_RX.search(text):
                    own = 'guns'
                period = period_of(text, pack in LATE_TPACS)
                notes, our = [], iid
                if self.native_has('item', iid):
                    our = 'pb_' + iid if not iid.startswith('pb_') else 'pb_x_' + iid
                    self.extra['item_renames'][iid] = our
                    notes.append('native %s has an item with this id: renamed' % self.ix['item'][iid])
                status = 'taken (data copied, not loaded: no troop or shop may use it until a design says)'
                if 'gun' in period or 'late' in period:
                    status = 'taken (%s; not loaded)' % ('gun, design pending' if 'gun' in period else 'late period')
                self.row(kind='item', id=iid, what='%s: %s (%s)' % (stem.replace('pb_', '').replace('_', ' '), it.get('name', humanize(iid)).split('}')[-1], typ),
                         pb_file='ModuleData/' + rel.replace(os.sep, '/'), source=source, tpac=(pack + '.tpac') if pack else '',
                         period=period, owner=OWN[own], status=status, our_id=our, notes='; '.join(notes))

    def simple(self, rel, tag, key, kind, what, owner, idx_kind=None, attr_what=None):
        root = self._xml(os.path.join('ModuleData', rel))
        n = 0
        for e in root.iter(tag):
            iid = e.get(key, '')
            if not iid:
                continue
            n += 1
            clash = self.native_has(idx_kind or kind, iid)
            text = iid + ' ' + ' '.join(str(v) for v in e.attrib.values())
            own = 'guns' if GUN_RX.search(text) else owner
            period = period_of(text)
            notes = []
            status = 'taken (copied, not loaded)'
            if clash:
                notes.append('same id as native (%s): loading it would change native\'s; copied, never loaded as is' % self.ix[idx_kind or kind][iid])
                status = 'taken (copied, not loaded: overrides native)'
            if 'gun' in period or 'late' in period:
                status += '; ' + ('gun, design pending' if 'gun' in period else 'late period')
            extra = ''
            if attr_what:
                extra = attr_what(e)
            self.row(kind=kind, id=iid, what=what + ': ' + humanize(iid) + extra, pb_file='ModuleData/' + rel.replace(os.sep, '/'),
                     source='PB data', period=period, owner=OWN[own], status=status, our_id=iid, notes='; '.join(notes))
        return n

    def module_data(self):
        self.items()
        self.simple('pb_crafting_pieces.xml', 'CraftingPiece', 'id', 'crafting_piece', 'crafting piece', 'gear',
                    attr_what=lambda e: ' (%s, mesh %s)' % (e.get('piece_type', ''), e.get('mesh', '')))
        self.simple('pb_crafting_template.xml', 'CraftingTemplate', 'id', 'crafting_template', 'crafting template', 'gear')
        self.simple('pb_weapon_descriptions.xml', 'WeaponDescription', 'id', 'weapon_description', 'weapon description', 'gear')
        self.simple('pb_action_types.xml', 'action', 'name', 'action_type', 'action', 'town')
        self.simple('pb_action_sets.xml', 'action_set', 'id', 'action_set', 'action set', 'town',
                    attr_what=lambda e: ' (%d actions)' % len(e.findall('action')))
        self.simple('pb_movement_sets.xml', 'movement_set', 'id', 'movement_set', 'movement set', 'town')
        self.simple('pb_item_usage_sets.xml', 'item_usage_set', 'id', 'item_usage_set', 'weapon handling set', 'gear')
        self.simple('pb_item_holsters.xml', 'item_holster', 'id', 'item_holster', 'holster', 'gear')
        self.simple('pb_monsters.xml', 'Monster', 'id', 'monster', 'creature body', 'aftermath')
        self.simple('pb_monster_usage_sets.xml', 'monster_usage_set', 'id', 'monster_usage_set', 'creature movement set', 'aftermath')
        # PB's own idle menu (read by their C#): the actions a player picks; ours to rebuild as town life
        root = self._xml('ModuleData/Animations/pb_animations_1.xml')
        for cat in root.iter('Category'):
            for a in cat:
                if a.get('id'):
                    self.row(kind='idle_menu_entry', id=a.get('id'), what='idle menu "%s": %s' % (cat.get('name', ''), a.get('name', '')),
                             pb_file='ModuleData/Animations/pb_animations_1.xml', source='PB data (their C# menu)',
                             period=period_of(a.get('id')), owner=OWN['guns' if GUN_RX.search(a.get('id')) else 'town'],
                             status='taken (rule reference: their menu is C#, ours is TOWN_IDLES)', our_id=a.get('id'))
        self.sounds()
        self.rules()

    def sounds(self):
        root = self._xml('ModuleData/pb_sounds.xml')
        used = set()
        for s in root.iter('module_sound'):
            nm = s.get('name')
            path = s.get('path', '')
            used.add(path.replace('\\', '/').lower())
            fp = os.path.join(C.PB, 'ModuleSounds', path)
            size = os.path.getsize(fp) if os.path.exists(fp) else 0
            text = nm + ' ' + path
            own = 'guns' if GUN_RX.search(text) else ('siege' if 'horn' in text.lower() else
                  ('marks' if 'mining' in text.lower() or 'stone' in text.lower() else 'town'))
            notes = [] if size else ['sound file not in the zip: ' + path]
            if self.native_has('module_sound', nm):
                notes.append('same name as native: would replace it')
            period = period_of(text)
            self.row(kind='sound', id=nm, what='sound (%s): %s' % (s.get('sound_category', ''), humanize(os.path.splitext(os.path.basename(path))[0])),
                     pb_file='ModuleSounds/' + path, source="PB's own file", disk_kb=kb(size), mem_kb=kb(size), period=period,
                     owner=OWN[own], status='taken (copied, not loaded)' + ('; gun, design pending' if 'gun' in period else ''),
                     our_id=nm, notes='; '.join(notes))
        for dp, dn, fn in os.walk(os.path.join(C.PB, 'ModuleSounds')):
            for f in fn:
                rel = os.path.relpath(os.path.join(dp, f), os.path.join(C.PB, 'ModuleSounds')).replace(os.sep, '/')
                if rel.lower() in used:
                    continue
                size = os.path.getsize(os.path.join(dp, f))
                self.row(kind='sound_file', id=rel, what='sound file no PB sound entry names: ' + humanize(os.path.splitext(f)[0]),
                         pb_file='ModuleSounds/' + rel, source="PB's own file", disk_kb=kb(size), mem_kb=kb(size),
                         period=period_of(rel), owner=OWN['guns' if GUN_RX.search(rel) else 'town'], status='taken (copied, not loaded)', our_id=rel)
        # music
        mus = os.path.join(C.PB, 'ModuleData', 'Music')
        credits = {}
        with open(os.path.join(mus, 'SONGS.md'), encoding='utf-8') as f:
            for line in f:
                m = re.match(r'\|\s*`([^`]+)\.mid`\s*\|\s*([^|]+)\|\s*([^|]+)\|', line)
                if m:
                    credits.setdefault(m.group(1), []).append((m.group(2).strip(), m.group(3).strip()))
        for f in sorted(os.listdir(os.path.join(mus, 'Songs'))):
            stem = f[:-4]
            size = os.path.getsize(os.path.join(mus, 'Songs', f))
            c = credits.get(stem, [])
            title = c[0][0] if c else stem
            who = c[1][1] if len(c) > 1 else (c[0][1] if c else '')
            rights = RIGHTS_RISK.get(stem)
            notes = ['credit in PB SONGS.md: ' + who[:120]] if who else []
            if rights:
                notes.insert(0, 'RIGHTS RISK before any release: ' + rights)
            self.row(kind='music', id=stem, what='MIDI tune: ' + title, pb_file='ModuleData/Music/Songs/' + f,
                     source='PB arrangement collection (MIDI; plays only through a soundfont synth: PB C#)', disk_kb=kb(size), mem_kb=kb(size),
                     period='fits 1100-1300' if stem in IN_PERIOD_SONGS else 'late period or modern tune',
                     owner=OWN['music'], status='taken (copied; the user 11-29: PB confirmed it is theirs)', our_id='pb_' + stem if not stem.startswith('pb_') else stem,
                     notes='; '.join(notes))
        for f in sorted(os.listdir(mus)):
            if f.endswith('.sf2'):
                size = os.path.getsize(os.path.join(mus, f))
                self.row(kind='music_soundfont', id=f, what='soundfont (instrument samples for the MIDI tunes): ' + f[:-4],
                         pb_file='ModuleData/Music/' + f, source='third-party soundfont bundled by PB', disk_kb=kb(size), mem_kb=kb(size),
                         period='n/a', owner=OWN['music'], status='taken (copied)',
                         notes='licence of the soundfont itself not stated by PB' + ('; TimGM6mb is GPL-2 (Tim Brechbill)' if 'TimGM' in f else ''))

    def rules(self):
        md = os.path.join(C.PB, 'ModuleData')
        rule_files = {
            'Serfing/pb_resources.xml': ('marks', 'resource rules: yields, health and regrowth of trees, mines, orchards'),
            'Crafting': ('marks', 'crafting recipes (what makes what, at which station)'),
            'Markets': ('marks', 'market prices and stock rules'),
            'Factions/pb_class_prices.xml': ('mp', 'multiplayer class prices'),
            'pb_heroes.xml': ('mp', 'multiplayer characters'), 'pb_classes.xml': ('mp', 'multiplayer classes'),
            'pb_spawn_equipment.xml': ('mp', 'multiplayer spawn kits'), 'pb_strings.xml': ('mp', 'PB UI strings'),
            'multiplayer_strings.xml': ('mp', 'multiplayer UI strings'),
        }
        for rel, (own, what) in rule_files.items():
            p = os.path.join(md, rel)
            files = [os.path.join(rel, f) for f in sorted(os.listdir(p)) if f.endswith('.xml')] if os.path.isdir(p) else [rel]
            for r in files:
                fp = os.path.join(md, r)
                size = os.path.getsize(fp)
                with open(fp, encoding='utf-8', errors='replace') as f:
                    n = len(re.findall(r'<[A-Za-z]+\s+[^>]*\bid="', f.read()))
                self.row(kind='rules_data', id=r.replace(os.sep, '/'), what='%s (%d entries)' % (what, n), pb_file='ModuleData/' + r.replace(os.sep, '/'),
                         source='PB data', disk_kb=kb(size), period='n/a', owner=OWN[own],
                         status='taken (rule reference: we write our own C#; their C# is multiplayer)' if own != 'mp' else 'parked: multiplayer only',
                         our_id='')
        # atmosphere, scene, GUI
        self.row(kind='atmosphere', id='pb_scene_atmosphere', what='atmosphere: morning (8:00), light cloud, warm, colour grade cg_50c_5b',
                 pb_file='Atmospheres/pb_scene_atmosphere.xml', source='PB data on native atmosphere keys', period='n/a',
                 owner=OWN['light'], status='taken (copied, not loaded)', our_id='pb_scene_atmosphere',
                 notes='same name as native' if self.native_has('atmosphere', 'pb_scene_atmosphere') else '')
        so = os.path.join(C.PB, 'SceneObj', 'pb_Velen_1.1.6')
        size = sum(os.path.getsize(os.path.join(dp, f)) for dp, dn, fn in os.walk(so) for f in fn)
        self.row(kind='scene', id='pb_Velen_1.1.6', what='multiplayer map scene "Velen" (terrain, flora, no navmesh)', pb_file='SceneObj/pb_Velen_1.1.6',
                 source="PB's own scene", disk_kb=kb(size), period='n/a', owner=OWN['mp'],
                 status='parked: a multiplayer map; kept in the durable copy for reference, not staged', our_id='')
        gui = os.path.join(C.PB, 'GUI')
        n = sum(len(fn) for dp, dn, fn in os.walk(gui))
        self.row(kind='gui', id='GUI', what='multiplayer UI screens, brushes and sprite sheet data (%d files)' % n, pb_file='GUI/',
                 source='PB data', period='n/a', owner=OWN['mp'], status='parked: multiplayer UI', our_id='')

    def write(self, out):
        os.makedirs(out, exist_ok=True)
        with open(os.path.join(out, 'PB_CATALOGUE.tsv'), 'w', encoding='utf-8', newline='\n') as f:
            f.write('\t'.join(COLS) + '\n')
            for r in self.rows:
                f.write('\t'.join(str(r[c]).replace('\t', ' ').replace('\n', ' ') for c in COLS) + '\n')
        ex = dict(self.extra)
        ex['prefab_scripts_stripped'] = dict(ex.get('prefab_scripts_stripped', {}))
        with open(os.path.join(out, 'pb_catalogue.json'), 'w', encoding='utf-8', newline='\n') as f:
            json.dump(dict(extra=ex, rows=self.rows), f, indent=0)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default=C.HERE)
    a = ap.parse_args()
    c = Cat()
    c.tpacs()
    c.prefabs()
    c.module_data()
    c.write(a.out)
    k = collections.Counter(r['kind'] for r in c.rows)
    print(len(c.rows), 'rows', dict(k))


if __name__ == '__main__':
    main()
