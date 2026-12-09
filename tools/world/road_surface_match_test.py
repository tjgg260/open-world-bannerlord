"""--road-surface-match-flags SCENE:LAYER (12-03): the --road-surface layer takes that native layer's blend flags (is_mesh_blend_layer,
use_transparency_of_ground_slope / _diffuse_alpha), so a road colour trial changes the colour only. Reads the real native layers;
skipped without the game's modules.
    python road_surface_match_test.py
"""
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import native_ground as ng

FAIL = []
M = r'C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules'
TRIAL = 'mp_sergeant_map_011:mud_foodsteps'      # the colour trial (ground_earth)
BASE = 'battle_terrain_005:default_2'            # p17f's road layer (ground_mud_b_d), the world the trial is judged against
MB = re.compile(r'is_mesh_blend_layer="(\w+)"')


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


def flags(xml):
    """{season: {flag: value}} (the seasons' blend flags differ in native layers)."""
    out = {}
    for season in ('summer', 'fall', 'winter', 'spring'):
        b = ng._season_block(xml, season)
        if not b:
            continue
        d = {}
        for n in ng.ROAD_SURFACE_FLAGS:
            v = re.findall(r'\b%s="([^"]*)"' % n, b.group(0)) + re.findall(r'name="%s" value="([^"]*)"' % n, b.group(0))
            d[n] = v[0] if v else 'false'   # (a missing row is off)
        out[season] = d
    return out


def mesh_blend(xml):
    return {s: d['is_mesh_blend_layer'] for s, d in flags(xml).items()}


if not os.path.isdir(M):
    print('SKIP: no game modules')
    sys.exit(0)
base = ng.source_layer(M, *BASE.split(':'))['xml']
trial = ng.source_layer(M, *TRIAL.split(':'))['xml']
fb, ft = flags(base), flags(trial)
check(fb != ft, f'before: the trial {ft} differs from {BASE} {fb}')
m = ng.match_layer_flags(trial, base)
check(flags(m) == fb, f'after: the trial has the base layer\'s flags {flags(m)}')
tex = lambda x: re.findall(r'<texture type="diffusemap" name="([^"]*)"', x)
check(bool(tex(m)) and tex(m) == tex(trial), f'and keeps its own diffuse {tex(m)[:1]}')
check(re.sub(r'="(true|false)"', '=""', m) == re.sub(r'="(true|false)"', '=""', trial), 'nothing but true/false values changed')

# the palette's road block, off and on
saved = (ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0])
try:
    ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0] = TRIAL, BASE
    on = ng.Palette(M).blocks['road']
    ng.ROAD_SURFACE_MATCH[0] = None
    off = ng.Palette(M).blocks['road']
finally:
    ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0] = saved
check('ground_earth' in on and 'ground_earth' in off, 'the palette road block draws the trial texture, off and on')
check(mesh_blend(on) == mesh_blend(base), f'on: its mesh-blend flag by season is the base layer\'s {mesh_blend(on)}')
check(mesh_blend(off) == mesh_blend(trial), f'off: the trial layer\'s own {mesh_blend(off)}, as before')
# a native layer drawing the trial's diffuse is not filed to the road slot (p17g: native ground_earth patches took it off-road)
saved = (ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0])
L_earth = dict(tex='ground_earth')
try:
    # (texture_role reads the switch when called: each palette is asked with its own setting in force)
    ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0] = TRIAL, None
    P_off = ng.Palette(M)
    k_off = P_off.texture_role(L_earth, 'plain')
    ng.ROAD_SURFACE_MATCH[0] = BASE
    P_on = ng.Palette(M)
    k_on = P_on.texture_role(L_earth, 'plain')
finally:
    ng.ROAD_SURFACE[0], ng.ROAD_SURFACE_MATCH[0] = saved
check(k_off == P_off.slot['road'], 'without the trial switch, a native ground_earth layer files to the road slot (p17g)')
check(k_on != P_on.slot['road'], f'with it, the road slot is ours only: ground_earth goes to {P_on.roles[k_on]}')
print('road_surface_match_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
