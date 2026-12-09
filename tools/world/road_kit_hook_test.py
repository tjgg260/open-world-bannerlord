"""The road-kit hook (and the tree-line, outskirts and readable switches' blocks) in build_native_scene.main() reads only names bound before it on its own path (p17c 12-02: `sea` read at the
--road-kit-place step was bound only later on the full build's path, and on another branch earlier: UnboundLocalError after 2.8 min).

Static, no build: for every name read inside the hook's blocks (`if a.road_kit_place:` and the countryside cells' `if
locals().get('rk_place_'):`), main must bind it earlier on a path that encloses the block: a binding whose enclosing branches
(if / else, loop bodies, try, with) are all branches the block itself sits in. A name bound only in another branch, only inside a
loop or try the block is not in, or only later, fails. Builtins, module names and names bound inside the block are not judged.
    python road_kit_hook_test.py
"""
import ast
import builtins
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
FAIL = []


def check(ok, what):
    print(('PASS ' if ok else 'FAIL ') + what)
    if not ok:
        FAIL.append(what)


def chains(fn):
    """{node: tuple of (branch node, field) from the function down to it} for every node in fn."""
    out = {}

    def walk(node, chain):
        out[node] = chain
        for field, value in ast.iter_fields(node):
            kids = value if isinstance(value, list) else [value]
            for k in kids:
                if not isinstance(k, ast.AST):
                    continue
                c = chain
                if isinstance(node, (ast.If, ast.For, ast.While, ast.Try, ast.With, ast.IfExp, ast.comprehension)) and field in (
                        'body', 'orelse', 'handlers', 'finalbody', 'ifs'):
                    c = chain + ((node, field),)
                walk(k, c)
    walk(fn, ())
    return out


def binds(fn):
    """[(name, line, chain)] of every binding in fn (assignment targets, for / with targets, imports, defs, except names)."""
    ch = chains(fn)
    out = []
    for n in ast.walk(fn):
        if isinstance(n, ast.Name) and isinstance(n.ctx, (ast.Store, ast.Del)):
            out.append((n.id, n.lineno, ch[n]))
        elif isinstance(n, (ast.Import, ast.ImportFrom)):
            for a in n.names:
                out.append(((a.asname or a.name).split('.')[0], n.lineno, ch[n]))
        elif isinstance(n, (ast.FunctionDef, ast.ClassDef)) and n is not fn:
            out.append((n.name, n.lineno, ch[n]))
        elif isinstance(n, ast.ExceptHandler) and n.name:
            out.append((n.name, n.lineno, ch[n]))
        elif isinstance(n, ast.arg):
            out.append((n.arg, n.lineno, ch.get(n, ())))
    return out, ch


def unbound(fn, block, module_names):
    """Names read in block with no binding before it on an enclosing path."""
    bs, ch = binds(fn)
    inside = {id(n) for n in ast.walk(block)}
    local_here = {nm for nm, ln, c in bs if ln >= block.lineno and ln <= block.end_lineno}
    bchain = ch[block]
    # a nested function's own arguments and locals are its own scope
    nested = [n for n in ast.walk(block) if isinstance(n, (ast.FunctionDef, ast.Lambda))]
    nested_ids = {id(x) for f in nested for x in ast.walk(f)}
    bad = set()
    for n in ast.walk(block):
        if not (isinstance(n, ast.Name) and isinstance(n.ctx, ast.Load)) or id(n) not in inside:
            continue
        nm = n.id
        if nm in local_here or hasattr(builtins, nm) or (nm in module_names and nm not in {b[0] for b in bs}):
            continue
        if id(n) in nested_ids and nm in {a.arg for f in nested for a in ast.walk(f) if isinstance(a, ast.arg)}:
            continue
        ok = any(b_nm == nm and ln < block.lineno and c == bchain[:len(c)] for b_nm, ln, c in bs)
        if not ok:
            bad.add(nm)
    return sorted(bad)


def blocks(fn):
    out = []
    for n in ast.walk(fn):
        if isinstance(n, ast.If):
            t = ast.unparse(n.test)
            if t in ('a.road_kit_place', "locals().get('rk_place_')", 'a.road_tree_line', 'a.road_over_outskirts', 'a.road_readable', 'a.never_bare_outskirts', 'a.bank_edge', 'a.road_edges'):
                out.append((t, n))
    return out


src = open(os.path.join(HERE, 'build_native_scene.py'), encoding='utf-8').read()
tree = ast.parse(src)
module_names = set()
for n in tree.body:
    if isinstance(n, (ast.Import, ast.ImportFrom)):
        module_names |= {(a.asname or a.name).split('.')[0] for a in n.names}
    elif isinstance(n, (ast.FunctionDef, ast.ClassDef)):
        module_names.add(n.name)
    elif isinstance(n, ast.Assign):
        module_names |= {t.id for t in n.targets if isinstance(t, ast.Name)}
main = next(n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == 'main')
bl = blocks(main)
check(len(bl) >= 7, f'the road-kit, tree-line, outskirts and readable blocks found in main ({len(bl)})')
for t, b in bl:
    u = unbound(main, b, module_names)
    check(not u, f'`if {t}:` (line {b.lineno}) reads only names bound before it on its path' + (f'; not: {", ".join(u)}' if u else ''))

# the checker itself: it must catch the p17c bug and a name bound only in another branch
demo = ast.parse('''
def main(a):
    if a.x:
        sea = 1
    if a.road_kit_place:
        y = sea + 1
    sea = 2
''').body[0]
check(unbound(demo, blocks(demo)[0][1], set()) == ['sea'], 'the checker catches a name bound only in another branch or later (p17c)')
demo2 = ast.parse('''
def main(a):
    sea = 0
    if a.road_kit_place:
        y = sea + 1
''').body[0]
check(unbound(demo2, blocks(demo2)[0][1], set()) == [], 'and passes a name bound before on the same path')
print('road_kit_hook_test:', 'FAIL ' + str(len(FAIL)) if FAIL else 'all pass')
sys.exit(1 if FAIL else 0)
