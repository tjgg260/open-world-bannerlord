"""R-122: land_growth_trade.Net for a grid too big to search in Python (the whole map). The same answers -- the cheapest way, its length -- worked out
by the compiled kernel in batches: a caller asks, gets None (or inf) the first time, and is run again once resolve() has the answers. A run over the
same questions is the same run, so the last pass is complete and nothing depends on the order of the batches."""
import math

import numpy as np

import gridcost
import land_growth as lg


class BigNet:
    def __init__(self, cost, k, sp, margin=120, threads=4):
        """cost: the coarse grid (Net's), cells that cannot be entered inf; margin: cells round a job's ends the way may go out to."""
        self.cost, self.k, self.sp = np.where(cost < 1e5, cost, np.inf).astype(np.float32), k, sp
        self.n0, self.n1 = cost.shape
        self.margin, self.threads = margin, threads
        self.ans = {}               # (destination cell, source cell) -> (cost or inf, cells or None)
        self.ask = {}               # destination cell -> {source cells}
        self.need_path = set()

    def ij(self, x, y):
        return min(self.n0 - 1, max(0, int(y / self.sp))), min(self.n1 - 1, max(0, int(x / self.sp)))

    def _land(self, i, j):
        """The nearest cell that has a way (a place standing on the sea: a port)."""
        if np.isfinite(self.cost[i, j]):
            return i, j
        r = 8
        a0, a1, b0, b1 = max(0, i - r), min(self.n0, i + r + 1), max(0, j - r), min(self.n1, j + r + 1)
        m = np.argwhere(np.isfinite(self.cost[a0:a1, b0:b1]))
        if not len(m):
            return i, j
        q = m[np.argmin((m[:, 0] + a0 - i) ** 2 + (m[:, 1] + b0 - j) ** 2)]
        return int(q[0] + a0), int(q[1] + b0)

    def _get(self, dc, sc, path):
        v = self.ans.get((dc, sc))
        if v is None or (path and v[1] is None and np.isfinite(v[0])):
            self.ask.setdefault(dc, set()).add(sc)
            if path:
                self.need_path.add((dc, sc))
            return None
        return v

    def path(self, key, x, y, fx, fy):
        """Cells from (fx, fy) to (x, y), flat; None where there is no way -- or until resolve() has run."""
        i, j = self._land(*self.ij(x, y))
        a, b = self._land(*self.ij(fx, fy))
        v = self._get(i * self.n1 + j, a * self.n1 + b, True)
        return v[1] if v and v[1] is not None and len(v[1]) else None

    def dist(self, key, x, y, cells, reach=None):
        """Cost in cells (as field()) from each of `cells` (flat) to (x, y); inf beyond `reach` metres straight off, or until resolve()."""
        i, j = self._land(*self.ij(x, y))
        dc = i * self.n1 + j
        out = np.full(len(cells), np.inf)
        for q, c in enumerate(np.asarray(cells, np.int64).tolist()):
            a, b = divmod(c, self.n1)
            if reach is not None and math.hypot(a - i, b - j) * self.sp > reach:
                continue
            v = self._get(dc, c, False)
            if v:
                out[q] = v[0]
        return out

    def resolve(self, log=None):
        """Work out what was asked; -> how many ways."""
        jobs = [(d, sorted(s)) for d, s in sorted(self.ask.items())]
        n = sum(len(s) for _, s in jobs)
        if not jobs:
            return 0
        for (d, src), res in zip(jobs, gridcost.ways(self.cost, jobs, self.margin, self.threads)):
            for c, (v, p) in zip(src, res):
                keep = (d, c) in self.need_path
                self.ans[(d, c)] = (v, p if keep else (None if np.isfinite(v) else p))
        self.ask, self.need_path = {}, set()
        if log:
            log(f'ways: {n} worked out for {len(jobs)} places')
        return n


def whole(cost_of, k, sp, **kw):
    """A BigNet from a full-resolution cost grid."""
    return BigNet(lg.coarse(cost_of, k, 'max'), k, sp * k, **kw)
