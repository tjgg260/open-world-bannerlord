"""R-139: shared readers for the Persistent Bannerlord intake (PB 1.8.0, used with the PB team's permission).

Reads only: the extracted PB copy (data, never run), the game's own module data and package headers (read-only), and our
repo. Nothing here loads a PB DLL or script. Run every tool with `python -I`.
"""
import json
import os
import re
import struct

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, '..', '..', '..'))
PB = os.environ.get('CWE_PB_SRC', r'C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_1.8.0')
WORK = os.environ.get('CWE_PB_WORK', r'C:\Users\tjgg2\cwe_fb2\ext_persistent')
GAME = os.environ.get('CWE_GAME', r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord')
NATIVE_MODULES = ('Native', 'SandBoxCore', 'Sandbox', 'StoryMode', 'CustomBattle', 'Multiplayer', 'NavalDLC')
OUR_MODULES = (os.path.join(REPO, 'CalradiaWorldEngine'), os.path.join(REPO, 'companion', 'CalradiaWorldEngineAnimals'))

# tpac asset type guids (read off the files 2026-11-29; counts match each package's declared asset count)
TYPES = {
    'cbcb74c91c5ff6499a322b5b6c92c2e8': 'texture',
    '978b8fa07c19ea4bb95b53846cae834e': 'mesh',
    '9313b01d0269194f83bab37a39830717': 'material',
    '0e8e52e8b664614ebae07569c0452aea': 'physics_shape',
    '7936ba3ebdde7a4c8634f121f6325e33': 'mesh_source',
    'c809655063e5a44cb166a53b92e913a7': 'animation_clip',
    '07b0faba3f7e3f45bac6e7640043112b': 'skeleton_anim_map',
}
FORMATS = (b'DXT1', b'DXT3', b'DXT5', b'BC4', b'BC5', b'BC6H', b'BC7', b'A8R8G8B8', b'R8G8B8A8', b'L8', b'A8')
BPP = {'DXT1': 4, 'BC4': 4, 'DXT3': 8, 'DXT5': 8, 'BC5': 8, 'BC6H': 8, 'BC7': 8, 'A8R8G8B8': 32, 'R8G8B8A8': 32, 'L8': 8, 'A8': 8}
_NAME = re.compile(rb'^[\x20-\x7e]+$')


def tpac_assets(path):
    """Every asset in a package's header table: kind, name, size (unpacked first segment), disk share, GPU bytes for
    textures. Scan, not a fixed walk: the per-segment record length varies between asset types."""
    with open(path, 'rb') as fh:
        head = fh.read(0x24)
        if head[:4] != b'TPAC':
            return [], 0
        n, t = struct.unpack_from('<II', head, 0x18)
        tb = head + fh.read(t)
        flen = os.fstat(fh.fileno()).st_size
    out = []
    p = 0x24
    while p < len(tb) - 48:
        z, nl = struct.unpack_from('<II', tb, p + 32)
        if z < 16 and 1 < nl < 200:
            name = tb[p + 40:p + 40 + nl]
            q = p + 40 + nl
            if _NAME.match(name) and q + 8 <= len(tb):
                ml = struct.unpack_from('<Q', tb, q)[0]
                if ml < len(tb) and q + 8 + ml + 12 + 24 <= len(tb):
                    meta = tb[q + 8:q + 8 + ml]
                    r = q + 8 + ml + 8
                    ns = struct.unpack_from('<I', tb, r)[0]
                    off, size, stored = struct.unpack_from('<QQQ', tb, r + 4)
                    if not (0 < ns < 100000 and 0x24 + t <= off <= flen):
                        off, size, stored = None, 0, 0
                    a = dict(kind=TYPES.get(tb[p:p + 16].hex(), 'other:' + tb[p:p + 4].hex()), name=name.decode(),
                             off=off, size=size, disk=0, gpu=0)
                    if a['kind'] == 'texture':
                        a.update(_tex(meta))
                    out.append(a)
                    p = q + 8 + ml
                    continue
        p += 1
    o = sorted([a for a in out if a['off']], key=lambda a: a['off'])
    for i, a in enumerate(o):
        a['disk'] = (o[i + 1]['off'] if i + 1 < len(o) else flen) - a['off']
    return out, n


def _tex(meta):
    best = None
    for f in FORMATS:
        k = meta.rfind(struct.pack('<I', len(f)) + f)
        if k >= 15 and (best is None or k > best[0]):
            best = (k, f.decode())
    if best is None:
        return {}
    k, fmt = best
    w, h, d = struct.unpack_from('<III', meta, k - 15)
    mips = max(1, meta[k - 3])
    if not (0 < w <= 16384 and 0 < h <= 16384):
        return {}
    g, ww, hh = 0, w, h
    for _ in range(mips):
        g += max(ww * hh, 16) * BPP.get(fmt, 8) // 8
        ww, hh = max(1, ww // 2), max(1, hh // 2)
    return dict(fmt=fmt, w=w, h=h, gpu=g * max(1, d))


def module_dirs():
    return [os.path.join(GAME, 'Modules', m) for m in NATIVE_MODULES] + list(OUR_MODULES)


ID_PATTERNS = {
    'item': r'<(?:Item|CraftedItem)\b[^>]*?\sid="([^"]+)"',
    'crafting_piece': r'<CraftingPiece\b[^>]*?\sid="([^"]+)"',
    'crafting_template': r'<CraftingTemplate\b[^>]*?\sid="([^"]+)"',
    'weapon_description': r'<WeaponDescription\b[^>]*?\sid="([^"]+)"',
    'action_type': r'<action\s+name="([^"]+)"\s*/>',
    'action_set': r'<action_set\b[^>]*?\sid="([^"]+)"',
    'movement_set': r'<movement_set\b[^>]*?\sid="([^"]+)"',
    'item_usage_set': r'<item_usage_set\b[^>]*?\sid="([^"]+)"',
    'item_holster': r'<item_holster\b[^>]*?\sid="([^"]+)"',
    'monster': r'<Monster\b[^>]*?\sid="([^"]+)"',
    'monster_usage_set': r'<monster_usage_set\b[^>]*?\sid="([^"]+)"',
    'module_sound': r'<module_sound\b[^>]*?\sname="([^"]+)"',
    'atmosphere': r'<value name="name" value="([^"]+)"',
}
_RX = {k: re.compile(v) for k, v in ID_PATTERNS.items()}
_EFFECT_DEF = re.compile(r'<effect\s+name="([^"]+)"\s+guid="\{([0-9A-Fa-f-]+)\}"')
_EFFECT_USE = re.compile(r'base_effect="\{([0-9A-Fa-f-]+)\}"')


def prefab_roots(text):
    """Top-level game_entity names of a prefabs file (depth 1 under <prefabs>)."""
    names, depth = [], 0
    for m in re.finditer(r'<(/?)game_entity\b([^>]*?)(/?)>', text):
        close, attrs, selfclose = m.group(1), m.group(2), m.group(3)
        if close:
            depth -= 1
            continue
        if depth == 0:
            n = re.search(r'\sname="([^"]*)"', ' ' + attrs)
            if n:
                names.append(n.group(1))
        if not selfclose:
            depth += 1
    return names


def native_index(refresh=False):
    """{kind: {name: module}} over the game's own modules and ours; cached (headers and XML only)."""
    cache = os.path.join(WORK, 'native_index.json')
    if os.path.exists(cache) and not refresh:
        with open(cache) as f:
            return json.load(f)
    idx = {}

    def add(kind, name, mod):
        idx.setdefault(kind, {}).setdefault(name, mod)
    for d in module_dirs():
        mod = os.path.basename(d)
        if not os.path.isdir(d):
            continue
        for sub in ('ModuleData', 'Prefabs', 'Atmospheres'):
            root = os.path.join(d, sub)
            for dp, dn, fn in os.walk(root):
                if 'Languages' in dp.split(os.sep):
                    continue
                for f in fn:
                    if not f.lower().endswith('.xml'):
                        continue
                    try:
                        with open(os.path.join(dp, f), encoding='utf-8', errors='replace') as fh:
                            text = fh.read()
                    except OSError:
                        continue
                    if sub == 'Prefabs':
                        for n in prefab_roots(text):
                            add('prefab', n, mod)
                    for k, rx in _RX.items():
                        for n in rx.findall(text):
                            add(k, n, mod)
                    for n in re.findall(r'<script\s+name="([^"]+)"', text):
                        add('script', n, mod)
                    for n, g in _EFFECT_DEF.findall(text):
                        add('particle', g.upper(), mod + ':' + n)
                    for g in _EFFECT_USE.findall(text):
                        add('particle', g.upper(), mod + ':used')
        ap = os.path.join(d, 'AssetPackages')
        if os.path.isdir(ap):
            for f in os.listdir(ap):
                if f.endswith('.tpac'):
                    for a in tpac_assets(os.path.join(ap, f))[0]:
                        add('asset:' + a['kind'], a['name'], mod)
    os.makedirs(WORK, exist_ok=True)
    with open(cache, 'w') as f:
        json.dump(idx, f)
    return idx


if __name__ == '__main__':
    ix = native_index(refresh=True)
    print({k: len(v) for k, v in sorted(ix.items())})
