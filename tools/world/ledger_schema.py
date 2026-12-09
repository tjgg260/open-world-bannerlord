"""The settlement ledger's schema (roadmap/LAND_MODEL.md section 2; S5 is its keeper): the ONLY place the ledger's tables and
columns are defined. The Python gates (inspector/ledger.py), the adaptor (ledger_adapt.py), every producer and the runtime's
xUnit LedgerIndexTests read it; a column change goes through this file and its keeper.

Rules (LAND_MODEL 2.1):
- The root is a Settlement, and only a native campaign settlement is one. Every other row carries the `settlement` (sid) of the
  root it serves; nothing without a root is built. Hamlets are Ends of their parent village.
- Ids are stable by cause: `stable_id(kind, root, *cause)` hashes the root, the kind and what made the row (an ordinal along a
  way, a claim seed...), never a row number, so a rerun keeps an id while its cause stands.
- Coordinates are window scene metres (x, y; z where a door or seat needs it). Polylines are 'x,y;x,y;...'.
- Files: per scene, <module>/ModuleData/cwe/ledger_<scene>/<table>.tsv, UTF-8, tab-separated, LF, first line the header
  (column names exactly as below, in this order), then rows; '#' lines are comments ('# made_by <hash>' is read). Readers read
  by column name, so a column added at the end breaks none.
- One writer per table (WRITER: the lane and the step); `made_by` (in ledger_manifest.json) catches a foreign writer (gate G7).

  python -I ledger_schema.py                     # prints the tables and columns
  python -I ledger_schema.py --check <ledger dir>   # every table's header against this schema (exit 1 on a mismatch)
"""
import hashlib
import json
import os
import sys

NL, TAB = chr(10), chr(9)
VERSION = 1

# --- enumerations (a value outside these is a gate fault, not a crash) -------------------------------------------------
KINDS_ROOT = ('village', 'castle', 'town')
RANKS = ('main', 'lane', 'track', 'footpath')                      # R-154 / LAND_MODEL 3 "Roads"
NODE_KINDS = ('gate', 'junction', 'crossing', 'ford', 'door', 'field_gate', 'end')
BUILDING_KINDS = ('house', 'cottage', 'barn', 'shed', 'mill', 'windmill', 'inn', 'alehouse', 'chapel', 'church', 'abbey', 'grange',
                  'tower', 'beacon', 'toll', 'relay', 'bath', 'motte', 'forge', 'work_hut', 'native_piece', 'cross', 'shrine', 'standing_stone')
TENURES = ('holder', 'cottager', 'burgess', 'miller', 'innkeeper', 'keeper', 'garrison', 'brother', 'carter', 'gardener')
USES = ('core', 'croft', 'arable', 'close', 'pasture', 'meadow', 'common', 'managed_wood', 'wood', 'vine', 'olive', 'flax', 'garden',
        'yard', 'way', 'water', 'rock', 'waste', 'precinct')         # land use per raster cell and per holding (G12: each has a flora role)
BOUND_KINDS = ('parish', 'close_hedge', 'croft_fence', 'lane_hedge', 'headland', 'precinct_wall')
END_FORMS = ('row', 'green', 'assart')
PURPOSES = ('field', 'market', 'mill', 'church', 'kin', 'water', 'wood', 'garrison', 'levy', 'caravan', 'pilgrim', 'work', 'grazing',
            'lord', 'home')          # (land_trips' 'castle' maps to garrison, 'hamlet' to kin)
FATES = ('lived', 'deserted')
# how a row's root was found: 'run' (the land run's own claim, step 0b on), else the adaptor's order (R-140 ledger_adapt.py):
# the row's owner, founder, parent End or village column, then the nearest root (G1 reports 'nearest' apart)
OWNER_SRC = ('run', 'owner', 'founder', 'end', 'village', 'cause', 'nearest')   # cause: an R-134 building whose cause names its root or End

# --- tables: name -> (columns, writer, builder_only) -------------------------------------------------------------------
# A column's meaning is in LAND_MODEL 2.2; the comment names only what isn't plain.
TABLES = {
    'settlements': (('sid', 'kind', 'culture', 'bound', 'owner_clan', 'hearth_ref', 'prosperity_ref', 'village_type', 'notables_ref',
                     'x', 'y', 'core',            # core: the native extent polygon (never touched)
                     'gates',                     # 'x,y;x,y' of native_gates
                     'form', 'market', 'mill', 'parish', 'site_reason'),
                    'S5 L0 (land_growth_trade.campaign)', False),
    'ends': (('eid', 'settlement', 'way', 'form', 'fate', 'x', 'y', 'cells'), 'S5 L1 (land_growth.py: hamlets\' parent)', False),
    'households': (('hid', 'settlement', 'end', 'home', 'tenure', 'trade', 'people', 'hands', 'patron', 'stock', 'claim_ha', 'fate',
                    'routine', 'owner_src'), 'r138-variety L2 (land_growth_people.py)', False),
    'plots': (('pid', 'settlement', 'end', 'way', 'side', 'chain_m', 'front_m', 'depth_m', 'croft', 'enclosure'),
              'r138-variety L2 (land_growth_people.py)', False),
    'holdings': (('lid', 'settlement', 'household', 'use', 'enclosure', 'access_way', 'area_ha', 'x', 'y'),
                 'S5 L1 (land_growth.py claims; land_growth_fields.py)', False),
    'furlongs': (('fid', 'settlement', 'field', 'crop', 'strip_dir', 'headland', 'access_way', 'x', 'y', 'area_ha'),
                 'S5 L1 (land_growth_fields.py, per parish)', False),
    'buildings': (('bid', 'kind', 'settlement', 'household', 'plot', 'fronts', 'facing', 'door', 'asset', 'cause', 'hook', 'stood',
                   'native', 'x', 'y', 'owner_src', 'fate', 'end'),     # fate: lived / deserted (a ruin keeps its End for G13)
                  'r138-variety L2/L5 (houses), R-134 L3 (standalone kinds)', False),
    'sites': (('site_id', 'settlement', 'household', 'kind', 'crop', 'x', 'y', 'home', 'holding', 'owner_src'),   # work sites (native_worksites + D158 rows; G8)
              'r138-variety L6 (land_growth_labour.py, land_growth_work.py)', False),
    'stock': (('stock_id', 'settlement', 'household', 'kind', 'count', 'night_x', 'night_y', 'day_x', 'day_y', 'tender', 'owner_src'),   # G9
              'R-145 L6 (livestock.py)', False),
    'ways': (('wid', 'rank', 'polyline', 'joins', 'serves', 'carries_day', 'crossing', 'src', 'settlement', 'length_m'),
             'S5 L4 (land_growth_roads.py, graph_roads.py)', False),
    'nodes': (('nid', 'kind', 'x', 'y', 'ways', 'furniture', 'settlement'), 'S5 L4', False),
    'bounds': (('bid', 'kind', 'a', 'b', 'polyline', 'build'), 'S5 L6 (native_ground ledger readers)', False),
    'water': (('wfid', 'kind', 'x', 'y', 'way', 'fall_m', 'settlement'), 'S5 L1 (phase A fields: crossing, ford, spring, fall)', False),
    'trips': (('tid', 'from', 'to', 'purpose', 'who', 'per_day', 'season',
               'hours',          # the window it may run in, 'from-to' (6-20)
               'goods', 'people', 'beasts', 'ways', 'src', 'settlement',
               'travel_h'),      # its walk / ride time, hours
              'S5 L4 (land_growth_tables.py + dwelling trips)', False),
    'stations': (('bid', 'owner', 'watches', 'next_hop', 'sight_ok', 'keeper',
                  'top_m'),       # the watcher's eye above ground, m (R-134 fills it from the asset's template; the sight gate reads it)
                 'R-134 L3 (land_growth_own.py)', False),
    'hooks': (('hook_id', 'bid', 'model', 'target', 'effect', 'label', 'requires',
               'item'),           # the production item family a hook moves (grain, wool, olive, grape, ...); effect stays the amount, '+8%'
              'R-134 L3', False),
    'history': (('year', 'kind', 'ids', 'cause'), 'S5 L1 (run events; lore only, never a parameter)', False),
}
# The rasters (not tsv): parish.u16 ships (game copy, 12.7 m cells); the 8 m raster and the holdings raster stay with the builder.
RASTERS = {
    'parish.u16': dict(dtype='<u2', what='root index + 1 per cell (0 = no root), rows y, the settlements table\'s row order',
                       cell_m=12.71875, ships=True),
    'parish_8m.npz': dict(what='sid index (u16), use (u8, USES index), furlong (u16), holding (u16) per 8 m cell: the land run\'s '
                               'claim raster lab, saved', cell_m=8.0, ships=False),
    'land_holding.npy': dict(dtype='<i4', what='holding row index per land-run cell (-1 none)', ships=False),
}
MANIFEST = 'ledger_manifest.json'      # {table: {rows, md5, made_by}}, plus schema VERSION and the old-to-new id remap
# Old tables still written (by the ledger) with these columns added where they lack them (LAND_MODEL 2.3)
OLD_TABLE_ADDS = {t: ('settlement', 'household', 'ledger_id') for t in (
    'land_places', 'land_trips', 'land_ways', 'land_work', 'native_worksites', 'native_livestock', 'own_buildings',
    'wilderness_sites', 'native_road_graph')}
# Old tables whose runtime keys must BE a ledger id (not only carry it in ledger_id): wilderness_sites' site id is the building's bid
# for tower, beacon, fort, toll and relay_post rows, so BeaconChain's keys are the stations' (R-134 12-02)
OLD_TABLE_KEYS = {'wilderness_sites': dict(column='id', equals='buildings.bid', kinds=('tower', 'beacon', 'fort', 'toll', 'relay_post'))}
# One writer per file block (LAND_MODEL 5): land_growth_trade.py's siting of standalone kinds is R-134's (L3); the rest of the file
# (campaign() = L0, flows, crosses = road furniture, lurks) stays S5's. A block is named by its functions, not by line numbers.
FILE_BLOCKS = {
    ('land_growth_trade.py', 'siting'): dict(writer='R-134 L3', functions=('alehouses', 'mills', 'smiths')),
    ('land_growth_trade.py', 'rest'): dict(writer='S5 L0 / L4', functions=('campaign', 'kingdoms', 'flows', 'crosses', 'lurks', 'run', 'save')),
}


def columns(table):
    return TABLES[table][0]


def ledger_dir(module, scene):
    return os.path.join(module, 'ModuleData', 'cwe', f'ledger_{scene}')


def stable_id(kind, root, *cause):
    """A stable id: '<prefix>_<root>_<10 hex>' from the kind, its root and its cause (never a row number)."""
    h = hashlib.sha1('|'.join([kind, root] + [repr(c) for c in cause]).encode()).hexdigest()[:10]
    return f'{kind[:2]}_{root}_{h}'


def polyline(pts):
    return ';'.join(f'{x:.2f},{y:.2f}' for x, y in pts)


def parse_polyline(s):
    return [tuple(float(v) for v in p.split(',')) for p in s.split(';') if p]


def write(path, table, rows, made_by=''):
    """rows: dicts or sequences in the schema's order. Missing keys write empty. Returns (rows, md5)."""
    cols = columns(table)
    lines = []
    for r in rows:
        vals = [r.get(c, '') for c in cols] if isinstance(r, dict) else list(r)
        if len(vals) != len(cols):
            raise ValueError(f'{table}: a row of {len(vals)} values for {len(cols)} columns')
        lines.append(TAB.join('' if v is None else (f'{v:.2f}' if isinstance(v, float) else str(v)) for v in vals))
    body = TAB.join(cols) + NL + (f'# made_by {made_by}' + NL if made_by else '') + ''.join(l + NL for l in lines)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(body)
    return len(lines), hashlib.md5(body.encode('utf-8')).hexdigest()


def read(path):
    """(header, [dict rows]) by column name; '#' lines skipped."""
    with open(path, encoding='utf-8') as fh:
        lines = [l.rstrip('\r\n') for l in fh if not l.startswith('#')]
    if not lines:
        return [], []
    head = lines[0].split(TAB)
    return head, [dict(zip(head, l.split(TAB))) for l in lines[1:] if l]


def check(d):
    """Faults of a ledger folder against the schema: missing tables, headers that differ (an added column at the end is allowed)."""
    faults = []
    for t, (cols, _, _) in TABLES.items():
        p = os.path.join(d, t + '.tsv')
        if not os.path.exists(p):
            faults.append(f'{t}: missing')
            continue
        head, _ = read(p)
        if tuple(head[:len(cols)]) != cols:
            faults.append(f'{t}: header {head[:len(cols)]} is not {list(cols)}')
    return faults


def describe():
    return json.dumps({'version': VERSION, 'tables': {t: {'columns': list(c), 'writer': w, 'builder_only': b} for t, (c, w, b) in TABLES.items()},
                       'rasters': RASTERS, 'enums': dict(KINDS_ROOT=KINDS_ROOT, RANKS=RANKS, NODE_KINDS=NODE_KINDS, BUILDING_KINDS=BUILDING_KINDS,
                                                         TENURES=TENURES, USES=USES, BOUND_KINDS=BOUND_KINDS, END_FORMS=END_FORMS,
                                                         PURPOSES=PURPOSES, FATES=FATES, OWNER_SRC=OWNER_SRC)}, indent=1)


if __name__ == '__main__':
    if len(sys.argv) > 2 and sys.argv[1] == '--check':
        f = check(sys.argv[2])
        print('\n'.join(f) if f else 'ledger matches the schema')
        sys.exit(1 if f else 0)
    if len(sys.argv) > 1 and sys.argv[1] == '--json':
        print(describe())
    else:
        for t, (c, w, b) in TABLES.items():
            print(f'{t} ({w}{", builder only" if b else ""}): {", ".join(c)}')
