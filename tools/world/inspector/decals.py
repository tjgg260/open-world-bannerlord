"""P6: the decal materials the mod makes at run time, judged before a run (R-132, 11-30; D079 reached a game run twice).

Each recipe of decal_recipes.tsv is a copy of a base material (deferred_decal_material by default) with its own textures and flags,
laid by C# behind a switch. Per recipe the world would draw (its texture table or files present):
  - every texture is in a package (tpac index) or on disk: else it draws black or nothing (fail);
  - a texture with a clear area (alpha under CLEAR_ALPHA on over CLEAR_SHARE of its texels) under a blend that ignores alpha (the
    base's Modulate: blend key '-' or -1): the clear area draws, a dark box over the ground (fail; D079's black squares);
  - an alpha test asked of a shader with no alpha_test material flag (the deferred decal shader source names none): the test does
    nothing (finding);
  - its class status: 'bad' (a proven fault) fails when its switch is on; when off, the switch=1 must be on tools/never_set.tsv
    (the run-word lint refuses it), else a finding; 'unverified' is a finding (look unverified: no game crop).
The settings come from the shipping profile with --set overrides, so `wi rules --only P6 --set road_ruts=1` judges a run's words."""
import os
import re

import numpy as np

import rules

HERE = os.path.dirname(os.path.abspath(__file__))
RECIPES = os.path.join(HERE, 'decal_recipes.tsv')
REPO = os.path.normpath(os.path.join(HERE, '..', '..', '..'))
NEVER = os.path.join(REPO, 'tools', 'never_set.tsv')
SHADER = os.path.join('Shaders', 'Sources', 'deferred_decal.rsh')
CLEAR_ALPHA = 0.1
CLEAR_SHARE = 0.05
ALPHA_BLENDS = {'10'}             # Material.MBAlphaBlendMode values that honour alpha in the G-buffer (GbufferAlphaBlend)


def recipes(path=RECIPES):
    out = []
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = l.split('\t')
        out.append(dict(id=f[0], cs=f[1], switch=f[2], base=f[3], textures=f[4], blend=f[5], alpha_test=f[6], status=f[7],
                        evidence=f[8] if len(f) > 8 else ''))
    return out


def never_set(path=NEVER):
    out = set()
    for l in (open(path, encoding='utf-8').read().splitlines() if os.path.exists(path) else ()):
        if l.strip() and not l.startswith('#'):
            f = l.split('\t')
            out.add((f[0].strip(), f[1].strip()))
    return out


def shader_has_alpha_test(game):
    """True / False from the deferred decal shader's source (a material flag named alpha_test), None without the source."""
    p = os.path.join(game, SHADER)
    if not os.path.exists(p):
        return None
    return bool(re.search(r'alpha_test', open(p, encoding='utf-8', errors='replace').read(), re.I))


def texture_names(M, world, spec):
    """(kind, [names]) of a recipe's textures in this world: ('table', ...) package textures, ('files', ...) paths, ('procedural', [])
    or (kind, None) when the world has no table (the recipe draws nothing here)."""
    kind, _, rest = spec.partition(':')
    if kind == 'procedural':
        return kind, []
    if kind == 'table':
        pat, _, col = rest.rpartition(':')
        p = os.path.join(M, pat.format(world=world))
        if not os.path.exists(p):
            return kind, None
        names = set()
        for l in open(p, encoding='utf-8'):
            if l.startswith('#') or not l.strip():
                continue
            f = l.rstrip('\n').split('\t')
            if len(f) > int(col):
                names.add(f[int(col)])
        return kind, sorted(names)
    if kind == 'files':
        p = os.path.join(M, rest.format(world=world))
        if not os.path.exists(p):
            return kind, None
        names = set()
        for l in open(p, encoding='utf-8'):
            if l.startswith('#') or not l.strip():
                continue
            names.update(t for t in l.rstrip('\n').split('\t') if re.search(r'\.(png|dds)$', t, re.I))
        return kind, sorted(os.path.join(os.path.dirname(p), n) if not os.path.isabs(n) else n for n in names)
    return kind, None


def clear_share(rgba):
    a = np.asarray(rgba, np.float32)
    if a.ndim != 3 or a.shape[-1] < 4:
        return 0.0
    al = a[..., 3] / (255.0 if a.max() > 1.0 else 1.0)
    return float((al < CLEAR_ALPHA).mean())


def package_pixels(index, name, px=128):
    import tpac
    e = index.get(name)
    if e is None:
        return None
    mip = 0
    while mip < e['mips'] - 1 and max(e.get('w', 2048), e.get('h', 2048)) >> mip > px:
        mip += 1
    return np.asarray(tpac.read(e, mip))


def file_pixels(path):
    if not os.path.exists(path):
        return None
    if path.lower().endswith('.png'):
        from PIL import Image
        im = Image.open(path).convert('RGBA')
        im.thumbnail((128, 128))
        return np.asarray(im)
    return np.zeros((1, 1, 4), np.uint8) + 255          # (a .dds: present; its alpha is not read here)


def judge(rc, S, kind, names, pixels, has_alpha_test, never, r):
    """Findings for one recipe into r (a rules.Result). pixels(name) -> rgba array or None (missing)."""
    on = str(S.get(rc['switch'], '0')).strip() == '1'
    tag = f"{rc['id']} ({rc['switch']}={'1' if on else '0'})"
    if names is None:
        r.exempt('no table in this world: ' + rc['id'])
        return
    r.cov['judged'] += 1
    blend = S.get(rc['blend'], '-1') if rc['blend'] != '-' else '-1'
    ignores_alpha = str(blend).strip() not in ALPHA_BLENDS
    for n in names:
        px = pixels(n)
        if px is None:
            r.add('fail', tag, '-', f"its texture {os.path.basename(n)} is in no package and no file: the decal draws black or nothing",
                  key=f"{rc['id']}:missing:{os.path.basename(n)}")
            continue
        c = clear_share(px)
        if c > CLEAR_SHARE and ignores_alpha:
            r.add('fail' if on else 'finding', tag, '-',
                  f"{os.path.basename(n)} is {c:.0%} clear (alpha under {CLEAR_ALPHA:g}) under blend {blend} (the base's Modulate ignores "
                  f"alpha): the clear area draws, a dark box on the ground (D079's black squares)", key=f"{rc['id']}:clear:{os.path.basename(n)}")
    if rc['alpha_test'] != '-' and has_alpha_test is False:
        try:
            t = float(S.get(rc['alpha_test'], '0'))
        except ValueError:
            t = 0.0
        if t > 0:
            r.add('finding', tag, '-', f"{rc['alpha_test']}={t:g} asks an alpha test, but {SHADER} has no alpha_test material flag: "
                  f"the test does nothing", key=f"{rc['id']}:alpha_test")
    if rc['status'] == 'bad':
        if on:
            r.add('fail', tag, '-', f"a decal class proven to draw wrong is switched on: {rc['evidence']}", key=f"{rc['id']}:bad")
        elif (rc['switch'], '1') not in never:
            r.add('finding', tag, '-', f"a decal class proven to draw wrong, off, but {rc['switch']}=1 is not on tools/never_set.tsv "
                  f"(a run's words could turn it on): {rc['evidence']}", key=f"{rc['id']}:never")
    elif rc['status'] != 'proven':
        r.add('finding', tag, '-', f"look unverified: {rc['evidence']}", key=f"{rc['id']}:unverified")


def p6(M, scene, game, overrides=(), recipes_=None, index=None):
    import paint
    import spawned
    r = rules.Result('P6', 'decal materials made at run time: textures present, no clear area under a blend that ignores alpha, '
                     'no dead alpha test, proven classes only')
    S = spawned.settings(overrides=overrides)
    has_at = shader_has_alpha_test(game)
    if has_at is None:
        r.notes.append(f'no {SHADER} under the game: the alpha-test check is not made')
    never = never_set()
    ix = [index]

    def pixels(n):
        if os.path.isabs(n) or os.sep in n:
            return file_pixels(n)
        if ix[0] is None:
            ix[0] = paint.texture_index(os.path.join(game, 'Modules'))
        return package_pixels(ix[0], n)

    for rc in (recipes_ or recipes()):
        r.cov['eligible'] += 1
        kind, names = texture_names(M, scene, rc['textures'])
        judge(rc, S, kind, names, pixels, has_at, never, r)
    return r
