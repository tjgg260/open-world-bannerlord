"""R-122, who keeps a house by the road (land_growth_trade's alehouses), kept up as houses open and shut so that the whole map can be done: each
flow's own share of custom is stored, and only the flows that pass a new or shut house are worked out again. The rules are land_growth_trade's:
a traveller wants a drink once in `rest` metres of road and a bed once in `stage`, anywhere along it, and takes the house nearest that point on
the way; every neighbour drinks at the nearest house; nobody builds where the road would not keep both him and whoever he takes it from."""
import math

import numpy as np


class Custom:
    def __init__(self, flows, ncell, n1, sp, rest, stage, step_len, beds_share):
        """flows: [(path cells, travellers a day, m walked before, m since a bed, on a long way?, m of the way outside this land)]; beds_share: lodgers
        per drinker. Who walks less than a rest wants nothing on the way, only at its end; of a longer way each rest but the last."""
        self.rest, self.stage, self.beds_share = rest, stage, beds_share
        self.flows = []
        for p, n, a0, ab, night, beyond in flows:
            L = step_len(p, n1, sp)
            whole = max(1.0, float(L[-1]) + beyond)
            self.flows.append((p, L, (n * max(0.0, 1.0 - rest / whole), n * beds_share * max(0.0, 1.0 - stage / whole)), a0, ab, night))
        self.c = [np.zeros(ncell), np.zeros(ncell)]             # drink, beds: what one more house in this cell would have
        self.mark = np.zeros(ncell, np.int32)                   # house number + 1
        self.houses = {}                                        # number -> dict(cells, beds, d, b)
        self.next = 1
        self.part = [None] * len(self.flows)
        at = {}
        for f, q in enumerate(self.flows):
            for v in np.unique(q[0]).tolist():
                at.setdefault(v, []).append(f)
        self.at = {v: np.array(f, np.int32) for v, f in at.items()}
        for f in range(len(self.flows)):
            self._work(f)

    def _work(self, f):
        """One flow's shares, taken out of the sums where they stood and put in anew."""
        p, L, n, a0, ab, night = self.flows[f]
        old = self.part[f]
        if old is not None:
            for w in (0, 1):
                if old[w] is not None:
                    np.subtract.at(self.c[w], p, old[w])
                    for k, v in old[2 + w]:
                        if k in self.houses:
                            self.houses[k]['db'[w]] -= v
        mk = self.mark[p]
        ent = np.nonzero((mk > 0) & (np.concatenate([[0], mk[:-1]]) != mk))[0]
        new = [None, None, [], []]
        for w, reach in ((0, self.rest), (1, self.stage)):
            if w and not night:
                continue
            e = ent
            if w and len(ent):
                e = ent[[self.houses[int(k)]['beds'] for k in mk[ent]]]
            lo, hi = -(min(ab if w else a0, reach) if night else 0.0), L[-1] + (reach / 2 if night else 0.0)
            x = L[e]
            xb = np.concatenate([[-np.inf], x, [np.inf]])
            k = np.searchsorted(x, L, side='right')
            a = np.maximum(np.maximum((xb[k] + L) / 2, L - reach / 2), lo)
            b = np.minimum(np.minimum((xb[k + 1] + L) / 2, L + reach / 2), hi)
            q = n[w] * np.maximum(0.0, b - a) / reach
            v = q * (mk == 0)
            np.add.at(self.c[w], p, v)
            new[w] = v
            if len(x):
                a = np.maximum(np.maximum((xb[:-2] + x) / 2, x - reach / 2), lo)
                b = np.minimum(np.minimum((xb[2:] + x) / 2, x + reach / 2), hi)
                sh = n[w] * np.maximum(0.0, b - a) / reach
                for h, u in zip(mk[e].tolist(), sh.tolist()):
                    new[2 + w].append((h, u))
                    self.houses[h]['db'[w]] += u
        self.part[f] = new

    def _near(self, cells):
        f = [self.at[v] for v in cells if v in self.at]
        return np.unique(np.concatenate(f)).tolist() if f else []

    def add(self, cells, beds):
        k = self.next
        self.next += 1
        old = {v: int(self.mark[v]) for v in cells}
        self.houses[k] = dict(cells=list(cells), beds=bool(beds), d=0.0, b=0.0, under=old)
        self.mark[cells] = k
        for f in self._near(cells):
            self._work(f)
        return k

    def remove(self, k):
        h = self.houses[k]
        for v in h['cells']:
            if self.mark[v] == k:
                u = h['under'][v]
                self.mark[v] = u if u in self.houses else 0
        near = self._near(h['cells'])
        for f in near:
            self._work(f)
        del self.houses[k]

    def set_beds(self, k, beds):
        h = self.houses[k]
        if h['beds'] != bool(beds):
            h['beds'] = bool(beds)
            for f in self._near(h['cells']):
                self._work(f)


def settle(custom, own, sites, people, n1, sp, rest, ale, lone, bed_worth, inn_lodgers, drink_share, cells_round, log=print, debug=False):
    """own: [dict(id, cells, beds, x, y)] the settlements' own houses; sites: {road cell: house cell}; people: [(x, y, households)].
    -> [dict(id, own, x, y, cell, site, drinkers, lodgers, local, beds)]"""
    P = np.array([(a, b) for a, b, _ in people], np.float64).reshape(-1, 2)
    N = np.array([n for _, _, n in people], np.float64) * drink_share
    H = {}

    def local():
        """Every neighbour's drinks to the nearest house, within half a rest of it."""
        ks = list(H)
        for k in ks:
            H[k]['local'] = 0.0
        if not ks or not len(P):
            return np.full(len(P), np.inf)
        X = np.array([(H[k]['x'], H[k]['y']) for k in ks])
        best, who = np.full(len(P), np.inf), np.full(len(P), -1)
        for q in range(0, len(X), 256):
            d = np.hypot(P[:, None, 0] - X[None, q:q + 256, 0], P[:, None, 1] - X[None, q:q + 256, 1])
            m = d.argmin(1)
            v = d[np.arange(len(P)), m]
            b = v < best
            best[b], who[b] = v[b], m[b] + q
        for q, (w, d) in enumerate(zip(who.tolist(), best.tolist())):
            if d < rest / 2:
                H[ks[w]]['local'] += N[q]
        return best

    def beds():
        """A wayside house keeps beds while enough would sleep there."""
        for k, h in H.items():
            if not h['own']:
                custom.set_beds(k, custom.houses[k]['b'] >= inn_lodgers)

    def worth(k):
        h, c = H[k], custom.houses[k]
        return c['d'] + h['local'] + bed_worth * (c['b'] if c['beds'] else 0.0)

    def poor(ks=None):
        return [k for k in (H if ks is None else ks) if worth(k) < ale * (1.0 if H[k]['own'] else lone)]
    for h in own:
        H[custom.add(h['cells'], h['beds'])] = dict(h, own=True)
    best = local()
    while True:
        bad = poor()
        if not bad:
            break
        k = min(bad, key=worth)
        custom.remove(k)
        del H[k]
        best = local()
    cells = np.array(sorted(sites), np.int64)
    ok = np.ones(len(cells), bool)
    xy = np.stack([(cells % n1 + 0.5) * sp, (cells // n1 + 0.5) * sp], 1)
    tried = 0
    while len(cells):
        rev = custom.c[0][cells] + bed_worth * np.where(custom.c[1][cells] >= inn_lodgers, custom.c[1][cells], 0.0)
        rev[~ok] = -1
        top = np.argsort(-rev, kind='stable')[:400]
        top = top[rev[top] >= 0]
        if not len(top):
            break
        d = np.hypot(P[:, None, 0] - xy[None, top, 0], P[:, None, 1] - xy[None, top, 1])
        loc = ((d < np.minimum(best, rest / 2)[:, None]) * N[:, None]).sum(0) if len(P) else np.zeros(len(top))
        v = rev[top] + loc
        q = int(np.argmax(v))
        if v[q] < ale * lone:
            break
        c = int(cells[top[q]])
        tried += 1
        saved = {k: (custom.houses[k]['beds']) for k in H}
        k = custom.add(cells_round(c, 1), custom.c[1][c] >= inn_lodgers)
        H[k] = dict(id=None, own=False, x=float(xy[top[q], 0]), y=float(xy[top[q], 1]), cell=c, site=sites[c], local=0.0)
        best = local()
        beds()
        if poor():
            del H[k]
            custom.remove(k)
            for o, b in saved.items():
                custom.set_beds(o, b)
            best = local()
            ok &= ~np.isin(cells, cells_round(c, 2))
            if debug:
                log(f'  no room at {xy[top[q]][0]:.0f},{xy[top[q]][1]:.0f} (worth {v[q]:.1f})')
        elif debug:
            log(f'  open {xy[top[q]][0]:.0f},{xy[top[q]][1]:.0f} worth {v[q]:.1f}')
    out = [dict(h, drinkers=custom.houses[k]['d'] + h['local'], lodgers=custom.houses[k]['b'], beds=custom.houses[k]['beds']) for k, h in H.items()]
    log(f'custom: {tried} places tried, {sum(not h["own"] for h in out)} kept')
    return out
