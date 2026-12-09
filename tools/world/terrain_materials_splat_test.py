"""terrain_materials.drawn (--palette-splat-mean, D033) offline: python -I terrain_materials_splat_test.py"""
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import terrain_materials as tm  # noqa: E402

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(('PASS  ' if cond else 'FAIL  ') + name + (f': {detail}' if detail else ''))


def layer(splat='b', mode='2', albedo='', fall=''):
    return (f'<layer name="x"><summer name="x" scale="10.000, 10.000" bigdetailmap_mode="{mode}" bigdetailmap_weight="0.200" {albedo}><textures>'
            f'<texture type="diffusemap" name="d"/><texture type="areamap" name="a"/><texture type="normalmap" name="n"/><texture type="specularmap" name="s"/>'
            f'<texture type="splattingmap" name="{splat}"/></textures><layer_flags><flag name="use_parallax" value="true"/></layer_flags></summer>{fall}</layer>')


M = dict(a=[0.264, 0.334, 0.061], b=[0.456, 0.428, 0.333])
F = sum(p * q for p, q in zip(M['a'], M['b']))
x = layer()
off = {s: tm.material('m', x, s) for s in tm.SEASONS}
check('off: drawn is merged, the material as before', all(tm.drawn(x, s) == tm.merged(x, s) for s in tm.SEASONS) and 'type="splattingmap" name="b"' in off['summer'])
tm.SPLAT_MEAN[0] = M
a, t, f = tm.drawn(x, 'summer')
check('on: no splatting map, no big-detail mode, the native mean as a multiplied albedo factor',
      t['splattingmap'] == 'none' and a['bigdetailmap_mode'] == '0' and a['albedo_factor_mode'] == '2' and
      all(abs(float(v) - F) < 6e-4 for v in a['albedo_factor_color'].split(',')), a['albedo_factor_color'])
check('on: the rest kept (diffuse, normal, specular, scale, flags)', all(t[k] == v for k, v in dict(diffusemap='d', normalmap='n', specularmap='s').items())
      and a['scale'] == '10.000, 10.000' and f == {'use_parallax': 'true'})
m = tm.material('m', x, 'winter')
check('on: every season written so, one attribute each', 'name="b"' not in m and len(re.findall('albedo_factor_mode=', m)) == 1 and len(re.findall('bigdetailmap_mode=', m)) == 1)
a2 = tm.drawn(layer(albedo='albedo_factor_mode="2" albedo_factor_color="0.500, 0.400, 0.300"'), 'summer')[0]
check('on: an albedo factor already multiplied keeps its tint', all(abs(float(v) - F * c) < 6e-4 for v, c in zip(a2['albedo_factor_color'].split(','), (0.5, 0.4, 0.3))), a2['albedo_factor_color'])
a3 = tm.drawn(layer(albedo='albedo_factor_mode="0" albedo_factor_color="0.500, 0.400, 0.300"'), 'summer')[0]
check('on: a factor that is off counts as 1', all(abs(float(v) - F) < 6e-4 for v in a3['albedo_factor_color'].split(',')))
for what, q in (('an added albedo factor', layer(albedo='albedo_factor_mode="1" albedo_factor_color="0.010, 0.009, 0.007"')), ('no splatting map', layer(splat='none')),
                ('big-detail mode 0 (the shader skips it)', layer(mode='0')), ('a splatting map of unknown mean', layer(splat='zzz'))):
    check(f'on: {what}: untouched', all(tm.drawn(q, s) == tm.merged(q, s) for s in tm.SEASONS))
xf = layer(fall='<fall bigdetailmap_mode="0"></fall>')
check('on: a season that turns the mode off is untouched, summer is not', tm.drawn(xf, 'fall') == tm.merged(xf, 'fall') and tm.drawn(xf, 'summer')[1]['splattingmap'] == 'none')
check('the texture id does not change with the switch', tm.texture_id(x) == (setattr(sys, '_x', tm.texture_id(x)), tm.SPLAT_MEAN.__setitem__(0, None), tm.texture_id(x))[2])
check('off again: the same bytes', all(tm.material('m', x, s) == off[s] for s in tm.SEASONS))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
