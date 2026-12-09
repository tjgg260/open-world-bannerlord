"""One bridge at a place (R-121, 2026-11-22): hw4 has 37 bridges over navigable water at only 20 places (BRIDGES.md), up to four
through each other. Two bridges share a place when their middles are nearer than half their two spans + PAD m, the census's rule.
Kept out of bridges.py, whose bytes key the builder's road cache."""
import math

PAD = 5.0


def places(bridges):
    """bridges: dicts with 'a', 'b' (end points). -> groups of indices, largest first, one per place."""
    mid = [((b['a'][0] + b['b'][0]) / 2, (b['a'][1] + b['b'][1]) / 2) for b in bridges]
    span = [math.hypot(b['b'][0] - b['a'][0], b['b'][1] - b['a'][1]) for b in bridges]
    par = list(range(len(bridges)))

    def top(i):
        while par[i] != i:
            i = par[i]
        return i
    for i in range(len(bridges)):
        for j in range(i):
            if math.hypot(mid[i][0] - mid[j][0], mid[i][1] - mid[j][1]) < (span[i] + span[j]) / 2 + PAD:
                par[top(i)] = top(j)
    groups = {}
    for i in range(len(bridges)):
        groups.setdefault(top(i), []).append(i)
    return sorted(groups.values(), key=lambda g: (-len(g), g[0]))


def check(bridges, origin=(0.0, 0.0)):
    """-> (ok, one log line): ok when every place has one bridge."""
    g = places(bridges)
    many = [m for m in g if len(m) > 1]
    at = '; '.join(f'({(bridges[m[0]]["a"][0] + bridges[m[0]]["b"][0]) / 2 + origin[0]:.0f},{(bridges[m[0]]["a"][1] + bridges[m[0]]["b"][1]) / 2 + origin[1]:.0f}) {len(m)}'
                   for m in many[:8])
    return not many, (f'bridge places: {len(bridges)} bridges at {len(g)} places, {len(many)} places with more than one'
                      + (f' -- {at}' if at else ''))
