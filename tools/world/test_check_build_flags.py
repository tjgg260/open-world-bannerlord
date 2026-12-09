"""check_build_flags.py: the builder's default-off flags against a build line and the exclusions.  python -I test_check_build_flags.py"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_build_flags as c  # noqa: E402

PARSER = '''
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('module_dir')
    ap.add_argument('--nodes', type=int, default=40)
    ap.add_argument('--graph-roads', action='store_true', help='off by default (S5): ' 'roads')
    ap.add_argument('--road-kit', '--rk', action='store_true')
    ap.add_argument('--keep-on', action='store_true', default=True)
    ap.add_argument('--boulder-rule', type=float, default=None, help='Off by default: boulders')
    ap.add_argument('--out', default='x', help='a path')
'''
fails = 0


def check(name, ok):
    global fails
    print(('PASS ' if ok else 'FAIL ') + name)
    fails += 0 if ok else 1


flags = c.feature_flags(PARSER)
check('store_true flags and "off by default" options are feature flags', set(flags) == {'--graph-roads', '--road-kit', '--boulder-rule'})
check('a store_true with default=True is not', '--keep-on' not in flags)
check('aliases are kept', flags['--road-kit'] == {'--road-kit', '--rk'})

line = '& python build_native_scene.py mod scene --rk --boulder-rule 12\n# --graph-roads named in a comment only\n'
m, e, _ = c.judge(flags, c.line_flags(line), [])
check('a flag named only in a comment is missing (the vc13 escape: --graph-roads)', m == ['--graph-roads'] and not e)
check('an alias counts as in the line', '--road-kit' not in m)

m, e, _ = c.judge(flags, c.line_flags(line), [('--graph-roads', 'S5: waits for its R4 proof', 3)])
check('an exclusion with a reason clears it', not m and not e)

m, e, _ = c.judge(flags, c.line_flags(line), [('--graph-roads', 'x', 3)])
check('an exclusion without a real reason is an error', any('needs a reason' in x for x in e))

m, e, _ = c.judge(flags, c.line_flags(line), [('--graph-roads', 'S5: waits for proof', 3), ('--rk', 'stays off for a reason', 4)])
check('a flag both in the line and excluded is an error', any('in the build line and excluded' in x for x in e))

m, e, _ = c.judge(flags, c.line_flags(line), [('--graph-roads', 'S5: waits for proof', 3), ('--gone-flag', 'it was removed long ago', 5)])
check('an exclusion for a flag that no longer exists is an error', any('--gone-flag' in x for x in e))

check('--boulder-rule-x does not count as --boulder-rule', '--boulder-rule' not in c.line_flags('--boulder-rule-x 3') )

check('all_options sees every option, feature or not', c.all_options(PARSER) == {'--nodes', '--graph-roads', '--road-kit', '--rk', '--keep-on', '--boulder-rule', '--out'})

# The real builder and the shipped exclusions: the parse finds the known flags and every exclusion row names a real flag.
real = c.feature_flags(c.BUILDER.read_text(encoding='utf-8'))
check('the real builder yields its flags (>= 150, --graph-roads among them)', len(real) >= 150 and '--graph-roads' in real)
rows = c.read_exclusions(c.EXCLUSIONS.read_text(encoding='utf-8'))
_, e, _ = c.judge(real, set(), rows)
check('every shipped exclusion names a real flag with a reason', not e)
check('a held --graph-roads names D067 (things-todo-wild 11-30: doubled roads)', all('D067' in r for f, r, _ in rows if f == '--graph-roads'))

# --weight-lists-exact (12-06, the whole map's run 1: 1005 maps at level 10 stopped it after 7.5 h)
check('level spec: later parts over earlier, ranges inclusive',
      c.level_nodes('0,0..2,1:9;1,0:10') == {(0, 0): 9, (1, 0): 10, (2, 0): 9, (0, 1): 9, (1, 1): 9, (2, 1): 9})
maps = {(0, 0): 15, (1, 0): 15, (2, 0): 4, (3, 0): 8}
ps1 = '$EXTRA = "--weight-lists-exact|--weight-level-nodes|0,0..1,0:10;2,0:9|--flora-fine-dry|0.3|"'
e = c.weight_list_errors(ps1, maps)
check('30 maps at level 10 fail, with the counts that fix them', len(e) == 1 and 'level 10 files 30 maps' in e[0] and '2 more or 14 fewer' in e[0])
ps1b = ps1.replace('2,0:9', '2,0:10').replace('0,0..1,0:10', '0,0..1,0:10;3,0:10')   # 15 + 15 + 4 + 8 = 42: still not
check('a level that adds nodes is summed again', 'files 42 maps' in ' '.join(c.weight_list_errors(ps1b, maps)))
maps2 = {**maps, (2, 0): 2}
ps1c = '--weight-lists-exact --weight-level-nodes 0,0..2,0:10'   # 15 + 15 + 2 = 32
check('a power of two passes (one list)', c.weight_list_errors(ps1c, maps2) == [])
check('without --weight-lists-exact nothing is judged', c.weight_list_errors(ps1.replace('--weight-lists-exact|', ''), maps) == [])
check('a commented --weight-lists-exact is not on', c.weight_list_errors('# --weight-lists-exact\n--weight-level-nodes 0,0..1,0:10', maps) == [])
check('levels under 10 are not judged (lists under 1024 px)', c.weight_list_errors('--weight-lists-exact --weight-level-nodes 0,0..3,0:9', maps) == [])
check('--weight-level 10 puts every unnamed node at 10', 'files 42 maps' in ' '.join(c.weight_list_errors('--weight-lists-exact --weight-level 10', maps)))
check('the last --weight-level-nodes wins (argparse)', c.weight_list_errors('--weight-lists-exact --weight-level-nodes 0,0:10 --weight-level-nodes 0,0..2,0:10', maps2) == [])
e = c.weight_list_errors('--weight-lists-exact --weight-level-nodes 0,0..1,0:10;9,9:10', {(0, 0): 16, (1, 0): 16})
check('a level-10 node missing from the record is named', len(e) == 1 and '9,9' in e[0])
check('the record reads x, y, maps under a # header', c.read_maps('# x\ty\tmaps\n3\t4\t15\n') == {(3, 4): 15})

print('ALL PASS' if not fails else f'{fails} FAILED')
sys.exit(1 if fails else 0)
