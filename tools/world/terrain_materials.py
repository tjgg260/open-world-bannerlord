"""Native <layer> blocks as engine terrain materials (TERRAIN_PER_PLACE.md section 12): ModuleData/terrain_materials.xml, which the
engine reads from every module at start-up (0x144df0), one material per texture and season, for the palettes of TerrainPalettes.cs.

A layer's fall, winter and spring blocks override its summer block field by field (a season material's parent is the summer one,
0x218280), so each material here is written whole, with the summer values filled in. The flora stays out: palette slots only texture.

python -I terrain_materials.py experiment2 <modules> <out folder>: experiment 2's two files, for the live world (section 12).
"""
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

SEASONS = ('summer', 'fall', 'winter', 'spring')   # the engine's order (0x1506d0)
NL = chr(10)
TAB = chr(9)


def _block(layer_xml, season):
    return re.search(rf'<{season}\b([^>]*?)(/>|>(.*?)</{season}>)', layer_xml, re.S)


def _attrs(tag):
    return dict(re.findall(r'([\w]+)="([^"]*)"', tag))


def merged(layer_xml, season):
    """(attributes, {texture type: name}, {flag: value}) of a season: its block over the summer block."""
    attrs, tex, flags = {}, {}, {}
    for s in ('summer', season) if season != 'summer' else ('summer',):
        b = _block(layer_xml, s)
        if not b:
            continue
        attrs.update(_attrs(b.group(1)))
        body = b.group(3) or ''
        tex.update(dict(re.findall(r'<texture type="(\w+)" name="([^"]*)"', body)))
        flags.update(dict(re.findall(r'<flag name="(\w+)" value="(\w+)"', body)))
    return attrs, tex, flags


SPLAT_MEAN = [None]     # --palette-splat-mean: {texture: mean sRGB}, or None (off): drawn() below


def drawn(layer_xml, season):
    """merged(), as an extra's material is written. With --palette-splat-mean a layer that has a splatting map and a big-detail mode
    loses both and takes the native mean of what they do as an albedo factor. The shader (terrain_pixel_functions.rsh) then multiplies
    the diffuse by dot(area map, splatting map) instead of blending by the mode's weight, and samples the splatting map once over the
    whole terrain: 1200 m in vlandia_village_k, all of the map here. For ground_forest_b (cwe_t98aa2f19b7) the lookup came out empty at
    run time, so the factor was 0 and the ground black (D033: 32p / 35p of rm89d1 sample no diffuse in that slot; all 6 nodes of
    v0.1.3's hyw too). A layer whose albedo factor is added (mode 1) stays as it is: one field can't do both."""
    attrs, tex, flags = merged(layer_xml, season)
    means = SPLAT_MEAN[0]
    none = ('', 'none', None)
    if means is None or tex.get('splattingmap') in none or attrs.get('bigdetailmap_mode', '0').strip() in ('', '0'):
        return attrs, tex, flags
    a, b, mode = means.get(tex.get('areamap')), means.get(tex['splattingmap']), attrs.get('albedo_factor_mode', '0').strip()
    if not a or not b or mode == '1':
        return attrs, tex, flags
    f = sum(p * q for p, q in zip(a, b))      # (the shader's own dot: neither map is taken out of gamma in that branch)
    c = [float(v) for v in attrs['albedo_factor_color'].split(',')[:3]] if mode == '2' and attrs.get('albedo_factor_color') else [1.0] * 3
    attrs = dict(attrs, bigdetailmap_mode='0', albedo_factor_mode='2', albedo_factor_color=', '.join(f'{v * f:.3f}' for v in c))
    return attrs, dict(tex, splattingmap='none'), flags


def texture_id(layer_xml, season='summer'):
    """What makes two layers the same palette texture: their textures, tiling, parallax and detail settings; not the flora."""
    attrs, tex, flags = merged(layer_xml, season)
    skip = {'name', 'is_enabled', 'is_flora_layer', 'is_mesh_blend_layer', 'physics_material'}
    return (tuple(sorted(tex.items())), tuple(sorted((k, v) for k, v in attrs.items() if k not in skip)), tuple(sorted(flags.items())))


def material(name, layer_xml, season):
    attrs, tex, flags = drawn(layer_xml, season)
    attrs.update(name=name, is_enabled='true', is_flora_layer='false', is_mesh_blend_layer='false')
    head = ' '.join(f'{k}="{v}"' for k, v in attrs.items())
    t = ''.join(f'{TAB}{TAB}{TAB}<texture type="{k}" name="{v}"/>{NL}' for k, v in tex.items())
    f = ''.join(f'{TAB}{TAB}{TAB}<flag name="{k}" value="{v}"/>{NL}' for k, v in flags.items())
    return (f'{TAB}<terrain_material {head}>{NL}{TAB}{TAB}<textures>{NL}{t}{TAB}{TAB}</textures>{NL}'
            f'{TAB}{TAB}<layer_flags>{NL}{f}{TAB}{TAB}</layer_flags>{NL}{TAB}{TAB}<meshes/>{NL}{TAB}</terrain_material>{NL}')


def write_materials(path, layers):
    """layers: [(base name, native <layer> xml)]: four materials each, base_0 .. base_3."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(f'<?xml version="1.0" encoding="utf-8"?>{NL}<terrain_materials>{NL}')
        for base, xml in layers:
            for k, s in enumerate(SEASONS):
                fh.write(material(f'{base}_{k}', xml, s))
        fh.write(f'</terrain_materials>{NL}')


def update_materials(path, layers):
    """write_materials, keeping the materials the file already has."""
    kept = {}
    if os.path.exists(path):
        with open(path, encoding='utf-8') as fh:
            text = fh.read()
        for m in re.finditer(r'[ \t]*<terrain_material [^>]*?name="([^"]+)_0".*?(?=[ \t]*<terrain_material [^>]*?name="(?!\1_)|</terrain_materials>)', text, re.S):
            kept[m.group(1)] = m.group(0)
    new = dict(layers)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(f'<?xml version="1.0" encoding="utf-8"?>{NL}<terrain_materials>{NL}')
        for base, block in kept.items():
            if base not in new:
                fh.write(block)
        for base, xml in layers:
            for k, s in enumerate(SEASONS):
                fh.write(material(f'{base}_{k}', xml, s))
        fh.write(f'</terrain_materials>{NL}')


FILED_TYPES = ('diffusemap', 'normalmap', 'specularmap', 'areamap', 'splattingmap', 'displacementmap')
FILL_FORMATS = ('DXT1', 'BC4', 'BC5', 'BC7')
FILL_SKIP = re.compile(r'editor|debug|test|grid|mipmap', re.I)
FILL_SPARE = 8      # more than the counts ask, since the filer's count can differ from season_census by one or two
LOW_QUALITY_EXTRAS = 939   # past this many extras a whole-map world files square 2048 px extras at 1024 (TerrainPalettes.cs)


def split_lists(n):
    """How many lists 0x450800 makes of n same-sized textures of 1024 px or more: a power of two off the top while more is left, none at 2 or under."""
    k = 1
    while n > 0:
        top = 1 << (n.bit_length() - 1)
        if top <= 2 or n - top <= 0:
            break
        n -= top
        k += 1
    return k


def filed_names(attrs, tex):
    """The textures 0x454630 files for a layer or material: an area map only at a bigdetailmap mode (layer+0x110)."""
    for t in FILED_TYPES:
        if t == 'areamap' and attrs.get('bigdetailmap_mode', '0') in ('0', ''):
            continue
        n = tex.get(t)
        if n and n != 'none':
            yield n


def season_census(world, extras, index, low):
    """{texture: (format, w, h)} as a season files them. world, extras: [(attributes, {type: name})] of that season. Filing dedupes by texture, the world's layers first;
    low: square 2048 px extras file at 1024. [M] Against four seasons' logs of build 58's world: BC4 and BC5 exact, DXT1 1024, DXT1 4096, DXT1 64, DXT1 512 and BC7 1024 within 1, DXT1 2048 2-4 high."""
    seen = {}
    for attrs, tex in world:
        for n in filed_names(attrs, tex):
            if n in index and n not in seen:
                seen[n] = (index[n]['fmt'], index[n]['w'], index[n]['h'])
    for attrs, tex in extras:
        for n in filed_names(attrs, tex):
            if n in index and n not in seen:
                e = index[n]
                w, h = (1024, 1024) if low and e['w'] == 2048 and e['h'] == 2048 else (e['w'], e['h'])
                seen[n] = (e['fmt'], w, h)
    return seen


def lists_of(kinds):
    """{(format, w, h): textures} -> (texture lists, the same after the fill). TerrainPalettes pads a 1024 px kind of FILL_FORMATS to its next power of two, which makes it one list."""
    now = padded = 0
    for (f, w, h), n in kinds.items():
        k = split_lists(n) if w >= 1024 and h >= 1024 else 1
        now += k
        padded += 1 if f in FILL_FORMATS and w == 1024 and h == 1024 else k
    return now, padded


def fill_layer(texture):
    """A native <layer> holding only a diffuse: a filler is filed and never drawn."""
    return (f'<layer><summer pitch_roll_yaw="0.000, 0.000, 0.000" scale="1.000, 1.000" shear="0.000, 0.000" position_offset="0.000, 0.000" physics_material="soil" '
            f'detail_level_adjustment="0" elevation_amount="0.000" parallax_amount="0.000" ground_slope_scale="1.000" bigdetailmap_scale_x="0.080" bigdetailmap_scale_y="0.080" '
            f'bigdetailmap_bias_x="0.080" bigdetailmap_bias_y="0.080"><textures><texture type="diffusemap" name="{texture}"/></textures></summer></layer>')


def pick_fill(censuses, index):
    """Real textures to pad the lists with: the most any season asks for and a few over, filed in fewest seasons first. A filler is a terrain texture (for_terrain,
    as every texture filed today is) with a full mip chain, since an array takes the fewest mips of its sources (0x453b88). A season files what the others use, so one
    not free in every season still pads the seasons it is free in. -> ([(format, px, name)], [shortfall lines])."""
    fills, short = [], []
    for fmt in FILL_FORMATS:
        counts = [sum(1 for k in c.values() if k == (fmt, 1024, 1024)) for c in censuses]
        need = max([(1 << n.bit_length()) - n for n in counts if n and split_lists(n) > 1] or [0])
        if not need:
            continue
        pool = []
        for name, e in index.items():
            if e['fmt'] != fmt or e['w'] != e['h'] or e['w'] not in (1024, 2048) or not e.get('for_terrain') or FILL_SKIP.search(name):
                continue
            if e['mips'] != e['w'].bit_length():
                continue
            filed_in = sum(1 for c in censuses if name in c)
            if filed_in < len(censuses):
                pool.append((filed_in, e['w'], name))
        pool.sort()
        picked = pool[:need + FILL_SPARE]
        fills += [(fmt, w, name) for _, w, name in picked]
        if len(picked) < need:
            short.append(f'{fmt}: {len(picked)} textures to fill with, {need} asked for')
    return fills, short


def experiment2(modules, out):
    """About 30 native textures that today's palette lacks, from the scenes round Sargot; node 4,6 draws the first 11 in its
    textured slots and node 5,6 the next 11, on today's weights: a seam on both of the nodes' borders proves the extras draw."""
    import native_ground as ng
    import ground_stats as gs
    pal = ng.Palette.default(modules)
    have = set(pal.tex.values())
    picks, seen = [], set()
    for sid in ('battle_terrain_003', 'battle_terrain_biome_030', 'battle_terrain_t', 'battle_terrain_biome_012', 'battle_terrain_020', 'vlandia_town_e',
                'battle_terrain_biome_034', 'battle_terrain_025', 'battle_terrain_z', 'battle_terrain_011', 'battle_terrain_023', 'battle_terrain_biome_085',
                'battle_terrain_012', 'battle_terrain_021', 'battle_terrain_026', 'battle_terrain_L'):
        xml = ng.scene_xml(modules, sid)
        if not xml:
            continue
        for block in re.findall(r'<layer name="[^"]+">.*?</layer>', xml, re.S):
            attrs, tex, _ = merged(block, 'summer')
            d = tex.get('diffusemap', 'none')
            if attrs.get('is_flora_layer') == 'true' or d in ('none', '') or d in have or d in seen:
                continue
            seen.add(d)
            picks.append((f'cwe_t{len(picks)}', block, sid, d))
    picks = picks[:30]
    write_materials(os.path.join(out, 'ModuleData', 'terrain_materials.xml'), [(b, x) for b, x, _, _ in picks])
    textured = [k for k, r in enumerate(pal.roles) if not pal.flora_layer[r]]
    lines = ['world 16 16 3256']
    lines += [f'extra {b}' for b, _, _, _ in picks]
    for pid, first in ((1, 0), (2, 11)):
        words = ['-'] * 16
        for n, k in enumerate(textured):
            words[k] = f'e{first + n}'
        lines.append(f'palette {pid} ' + ' '.join(words))
    lines += ['node 4 6 1', 'node 5 6 2']
    with open(os.path.join(out, 'terrain_palettes.txt'), 'w', encoding='utf-8', newline='') as fh:
        fh.write(NL.join(lines) + NL)
    for n, (b, _, sid, d) in enumerate(picks):
        print(f'e{n} {sid} {d}')
    _ = gs
    print(f'{len(picks)} extras, textured slots {textured}')


if __name__ == '__main__':
    if sys.argv[1] == 'experiment2':
        experiment2(sys.argv[2], sys.argv[3])
