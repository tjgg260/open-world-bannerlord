r"""The land run's travel kernel (gridcost/gridcost.cs) from Python: multi() = distance and nearest label from labelled cells, ways() = the cheapest
way of every source to each destination. Built once with the .NET Framework's csc.exe (always on Windows) into the folder given by GRIDCOST_DIR
or the temp folder; build only in a no-game slot. No exe: ImportError, callers keep their own Python.

    python -I gridcost.py build <dir>      |      python -I gridcost.py test"""
import os
import subprocess
import sys
import tempfile

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
CSC = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
IDLE = 0x40


def exe():
    p = os.path.join(os.environ.get('GRIDCOST_DIR') or os.path.join(tempfile.gettempdir(), 'gridcost'), 'gridcost.exe')
    return p if os.path.exists(p) else None


def build(d):
    os.makedirs(d, exist_ok=True)
    p = os.path.join(d, 'gridcost.exe')
    r = subprocess.run([CSC, '-nologo', '-optimize+', '-platform:x64', '-out:' + p, os.path.join(HERE, 'gridcost', 'gridcost.cs')], capture_output=True, text=True)
    if r.returncode or not os.path.exists(p):
        raise SystemExit('gridcost: not built: ' + (r.stdout + r.stderr)[-800:])
    return p


def _run(args):
    p = exe()
    if not p:
        raise ImportError('gridcost.exe is not built')
    r = subprocess.run([p] + [str(x) for x in args], capture_output=True, text=True, creationflags=IDLE)
    if r.returncode:
        raise RuntimeError('gridcost: ' + (r.stdout + r.stderr)[-800:])


def multi(cost, label, max_cost=None):
    """(distance, label) as land_growth.relax(cost, None, label=label)."""
    n0, n1 = cost.shape
    with tempfile.TemporaryDirectory() as td:
        c, l, d, o = (os.path.join(td, n) for n in 'cldo')
        np.asarray(cost, np.float32).tofile(c)
        np.asarray(label, np.int32).tofile(l)
        _run(['multi', c, n0, n1, l, d, o] + ([max_cost] if max_cost else []))
        return np.fromfile(d, np.float32).reshape(n0, n1), np.fromfile(o, np.int32).reshape(n0, n1)


def ways(cost, jobs, margin=80, threads=4):
    """jobs: [(destination cell, [source cells])], flat indices -> [[(cost, cells from source to destination as int32)]]."""
    n0, n1 = cost.shape
    with tempfile.TemporaryDirectory() as td:
        c, j, o = (os.path.join(td, n) for n in 'cjo')
        np.asarray(cost, np.float32).tofile(c)
        flat = [len(jobs)]
        for d, s in jobs:
            flat += [int(d), len(s)] + [int(v) for v in s]
        np.array(flat, np.int32).tofile(j)
        _run(['ways', c, n0, n1, j, o, margin, threads])
        b = open(o, 'rb').read()
    at, out = 0, []
    for d, s in jobs:
        r = []
        for _ in s:
            v = float(np.frombuffer(b, np.float32, 1, at)[0])
            n = int(np.frombuffer(b, np.int32, 1, at + 4)[0])
            r.append((v, np.frombuffer(b, np.int32, n, at + 8).copy()))
            at += 8 + 4 * n
        out.append(r)
    return out


def test():
    sys.path.insert(0, HERE)
    import land_growth as lg
    rng = np.random.default_rng(3)
    c = rng.random((160, 200)) * 3 + 0.5
    c[40:120, 90] = np.inf
    c[70, 90] = 1.0
    lab = np.full(c.shape, -1, np.int32)
    lab[10, 10], lab[150, 190], lab[80, 30] = 0, 1, 2
    big = np.where(np.isfinite(c), c, 1e12)
    D0, L0 = lg.relax(big, None, label=lab)
    D, L = multi(c, lab)
    ok = np.isfinite(c)
    assert np.abs(D[ok] - D0[ok]).max() < 0.02, np.abs(D[ok] - D0[ok]).max()
    assert (L[ok] == L0[ok]).mean() > 0.999, (L[ok] == L0[ok]).mean()
    w = ways(c, [(10 * 200 + 10, [150 * 200 + 150, 80 * 200 + 30]), (80 * 200 + 30, [5])], margin=200, threads=2)
    s = np.full(c.shape, -1, np.int32)
    s[10, 10] = 0
    D1, _ = multi(c, s)
    assert abs(w[0][0][0] - D1[150, 150]) < 0.02
    for d, p in w[0]:
        q = np.diff(np.stack([p // 200, p % 200]))
        assert np.abs(q).max() <= 1 and p[-1] == 10 * 200 + 10
    print('gridcost: ALL PASS')


if __name__ == '__main__':
    if sys.argv[1] == 'build':
        print(build(sys.argv[2]))
    else:
        test()
