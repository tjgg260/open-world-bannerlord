"""Every default-off feature flag of the world builder is either in a batch's build line or excluded with a reason.

    python -I tools/world/check_build_flags.py <build line file> [--exclusions <tsv>] [--list]

The DLL's switches have check_settings_profile.py; the builder's flags had nothing, and vc13's "all on" build missed
--graph-roads (D067: roads unreadable, grass on the carriageway at Sargot) though it was in the tree (relay, 2026-11-30).

A feature flag is an option of build_native_scene.py's parser (main()'s ap.add_argument calls, read with ast, nothing run)
that is action='store_true' without default=True, or whose help says "off by default". The build line file is any text
(a .ps1, .txt, .md) whose --flag tokens are the line; a flag counts as in the line under any of its option strings.

Exclusions (default tools/world/build_flag_exclusions.tsv): one flag per line, "<--flag>\t<reason>", '#' comments. A reason
must be at least 8 characters. An exclusion for a flag that is also in the line, or that no longer exists, is an error:
the list stays true.

--maps <weight_maps_<scene>.tsv> (12-06): with --weight-lists-exact on the line, each weight level of 1024 px or more must
file a power of two of maps, summed from an earlier build's record of the scene's maps per node over this line's
--weight-level-nodes. No record (a scene's first build): NOT JUDGED, said so.

Exit 1 on a flag neither in the line nor excluded, a bad exclusion, a weight list the builder would stop on, or a parser
that yields no flags (the scan broke).
--list prints every feature flag with where it stands (line / excluded / MISSING).
"""
import ast
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
BUILDER = HERE / 'build_native_scene.py'
EXCLUSIONS = HERE / 'build_flag_exclusions.tsv'
TOKEN = re.compile(r'(?<![\w-])(--[a-z0-9][a-z0-9-]*)')


def _const(node):
    return node.value if isinstance(node, ast.Constant) else None


def _help_text(node):
    """The help= string, joining implicit concatenation (ast folds it) and '+' of constants."""
    if isinstance(node, ast.Constant) and isinstance(node.value, str):
        return node.value
    if isinstance(node, ast.BinOp) and isinstance(node.op, ast.Add):
        return _help_text(node.left) + _help_text(node.right)
    if isinstance(node, ast.JoinedStr):
        return ''.join(v.value for v in node.values if isinstance(v, ast.Constant) and isinstance(v.value, str))
    return ''


def feature_flags(source):
    """{primary option string: set of all its option strings} for the parser's default-off feature flags."""
    tree = ast.parse(source)
    out = {}
    for node in ast.walk(tree):
        if not (isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'add_argument'):
            continue
        names = [_const(a) for a in node.args]
        names = [n for n in names if isinstance(n, str) and n.startswith('--')]
        if not names:
            continue
        kw = {k.arg: k.value for k in node.keywords if k.arg}
        action = _const(kw['action']) if 'action' in kw else None
        default = _const(kw['default']) if 'default' in kw else None
        help_ = _help_text(kw['help']).lower() if 'help' in kw else ''
        store_true_off = action == 'store_true' and default is not True
        if store_true_off or 'off by default' in help_:
            out[names[0]] = set(names)
    return out


def all_options(source):
    """Every option string of the parser (feature flags or not)."""
    out = set()
    for node in ast.walk(ast.parse(source)):
        if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'add_argument':
            out |= {a.value for a in node.args if isinstance(a, ast.Constant) and isinstance(a.value, str) and a.value.startswith('--')}
    return out


def line_flags(text):
    """--flag tokens outside comment lines ('#' in .ps1 / .py, '::' / 'rem' in .cmd): a flag named only in a comment is not on."""
    code = [l for l in text.splitlines() if not re.match(r'\s*(#|::|rem\s)', l, re.I)]
    return set(TOKEN.findall('\n'.join(code)))


def read_exclusions(text):
    """[(flag, reason, line number)]"""
    rows = []
    for i, raw in enumerate(text.splitlines(), 1):
        s = raw.strip()
        if not s or s.startswith('#'):
            continue
        flag, _, reason = s.partition('\t')
        rows.append((flag.strip(), reason.strip(), i))
    return rows


def judge(flags, in_line, exclusions):
    """(missing [primary flags], errors [str], table [(flag, state)])"""
    errors = []
    every = {o: p for p, opts in flags.items() for o in opts}
    excluded = {}
    for flag, reason, n in exclusions:
        if flag not in every:
            errors.append(f'exclusions line {n}: {flag} is not a feature flag of the builder (gone or renamed): drop the row')
            continue
        if len(reason) < 8:
            errors.append(f'exclusions line {n}: {flag} needs a reason (owner and why it stays off)')
        p = every[flag]
        if p in excluded:
            errors.append(f'exclusions line {n}: {flag} listed twice')
        excluded[p] = reason
    missing, table = [], []
    for p in sorted(flags):
        on = bool(flags[p] & in_line)
        if on and p in excluded:
            errors.append(f'{p} is in the build line and excluded: drop its exclusion')
        state = 'line' if on else ('excluded' if p in excluded else 'MISSING')
        if state == 'MISSING':
            missing.append(p)
        table.append((p, state))
    return missing, errors, table


def _flag_value(text, flag):
    """The last value given to flag in a build line (argparse keeps the last): the token after it, past '|', spaces or quotes."""
    code = '\n'.join(l for l in text.splitlines() if not re.match(r'\s*(#|::|rem\s)', l, re.I))
    vals = re.findall(r'(?<![\w-])' + re.escape(flag) + r'[|\s"\'=]+([^|\s"\']+)', code)
    return vals[-1] if vals else None


def level_nodes(spec):
    """--weight-level-nodes X0,Y0..X1,Y1:L;X,Y:L -> {(x, y): level}, later parts over earlier (build_native_scene.py's reading)."""
    out = {}
    for part in (spec or '').split(';'):
        part = part.strip()
        if not part:
            continue
        rng, lv = part.rsplit(':', 1)
        a, _, b = rng.partition('..')
        x0, y0 = (int(v) for v in a.split(','))
        x1, y1 = (int(v) for v in (b or a).split(','))
        for y in range(min(y0, y1), max(y0, y1) + 1):
            for x in range(min(x0, x1), max(x0, x1) + 1):
                out[(x, y)] = int(lv)
    return out


def read_maps(text):
    """weight_maps_<scene>.tsv (the builder's palette plan, native_ground.py) -> {(x, y): maps}."""
    out = {}
    for raw in text.splitlines():
        if raw.strip() and not raw.startswith('#'):
            x, y, n = raw.split('\t')[:3]
            out[(int(x), int(y))] = int(n)
    return out


def weight_list_errors(line, maps):
    """--weight-lists-exact (native_ground.py): a weight level of 1024 px or more (level >= 10) files one list only when its maps
    add up to a power of two, else the builder stops after hours of work (12-06, the whole map's run 1: 1005 maps at level 10, 7.5 h).
    Judged from the line's levels and a maps record of an earlier build of the scene. -> [error lines]"""
    if not re.search(r'(?<![\w-])--weight-lists-exact(?![\w-])', '\n'.join(l for l in line.splitlines() if not re.match(r'\s*(#|::|rem\s)', l, re.I))):
        return []
    base = _flag_value(line, '--weight-level')
    base = int(base) if base and base.isdigit() else 0
    lv = level_nodes(_flag_value(line, '--weight-level-nodes'))
    filed = {}
    for nd, n in maps.items():
        L = lv.get(nd, base)
        if L >= 10:
            filed[L] = filed.get(L, 0) + n
    errs = []
    for L, n in sorted(filed.items()):
        if n & (n - 1):
            up = 1 << n.bit_length()
            errs.append(f'--weight-lists-exact: weight level {L} files {n} maps (no power of two: the builder would stop); '
                        f'{up - n} more or {n - (up >> 1)} fewer make one list of {up} or {up >> 1}')
    missing = sorted(nd for nd, L in lv.items() if L >= 10 and nd not in maps)
    if missing:
        errs.append(f'--weight-lists-exact: {len(missing)} level-10+ nodes are not in the maps record (another window?): '
                    + ';'.join(f'{x},{y}' for x, y in missing[:8]))
    return errs


def main(argv):
    args = [a for a in argv if not a.startswith('--')]
    if not args:
        print(__doc__)
        return 2
    exc = EXCLUSIONS
    if '--exclusions' in argv:
        exc = Path(argv[argv.index('--exclusions') + 1])
        args = [a for a in args if a != str(exc)]
    maps_file = None
    if '--maps' in argv:
        maps_file = Path(argv[argv.index('--maps') + 1])
        args = [a for a in args if a != str(maps_file)]
    line = Path(args[0]).read_text(encoding='utf-8', errors='replace')
    flags = feature_flags(BUILDER.read_text(encoding='utf-8'))
    if len(flags) < 10:
        print(f'FAIL: only {len(flags)} feature flags read from {BUILDER}: the scan is broken')
        return 1
    rows = read_exclusions(exc.read_text(encoding='utf-8')) if exc.exists() else []
    missing, errors, table = judge(flags, line_flags(line), rows)
    unknown = sorted(line_flags(line) - all_options(BUILDER.read_text(encoding='utf-8')))
    for u in unknown:   # a flag the tree's builder does not have (its branch not merged): argparse would stop the build in the slot
        errors.append(f'{u} is in the line but this tree\'s builder has no such option (is its branch merged?)')
    if maps_file is not None:
        if maps_file.exists():
            errors += weight_list_errors(line, read_maps(maps_file.read_text(encoding='utf-8')))
        else:   # a scene's first build: only the builder's --palette-plan-only judges it (all the stages before the ground)
            print(f'NOT JUDGED: --weight-lists-exact: no maps record {maps_file.name} (a first build of the scene; --palette-plan-only judges it)')
    if '--list' in argv:
        for p, s in table:
            print(f'{s:9} {p}')
    n_line = sum(1 for _, s in table if s == 'line')
    n_exc = sum(1 for _, s in table if s == 'excluded')
    for e in errors:
        print('ERROR', e)
    for p in missing:
        print('MISSING', p, '(add it to the build line, or to', exc.name, 'with a reason)')
    unrev = [f for f, r, _ in rows if r.upper().startswith('UNREVIEWED')]
    ok = not missing and not errors
    print(f'{"PASS" if ok else "FAIL"}: {len(flags)} feature flags: {n_line} in the line, {n_exc} excluded '
          f'({len(unrev)} of them UNREVIEWED: their owners owe a reason), {len(missing)} missing, {len(errors)} errors '
          f'({Path(args[0]).name})')
    return 0 if ok else 1


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
