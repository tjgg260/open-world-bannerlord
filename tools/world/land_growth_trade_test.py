"""Offline tests for the land run's trade and travel cause (land_growth_trade.py): the game's own trade rules as numbers, the cheapest way, and
houses that open only where they can live.
    python -I tools/world/land_growth_trade_test.py"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import land_growth_trade as tr  # noqa: E402
tr.DEBUG = "-v" in sys.argv

ok = True


def check(name, cond, detail=''):
    global ok
    ok &= bool(cond)
    print(f'{"PASS" if cond else "FAIL"}  {name}' + (f': {detail}' if detail else ''))


# ---- the game's rules ----
n, men, carts = tr.villager_party(dict(hearth=300.0, type='wheat_farm'))
# level 1: 51.4 goods a day; store ceil((51.4 + 2) * 5) = 267; a trip 267 * 0.5904 = 157.6 goods; 3.07 days + 6.7 h; 12 + 300 / 20
check('a wheat village of 300 hearths sends its party every 3.3 days', abs(1 / n - 3.345) < 0.03, f'{1 / n:.3f} days')
check('its party is 12 and one a 20 hearths', men == 12 + 15, str(men))
check('its goods fill six carts', abs(carts - 6.3) < 0.1, f'{carts:.2f}')
check('a small clay village sends fewer people', tr.villager_party(dict(hearth=120.0, type='clay_mine'))[1] == 12 + 3)
camp = {'T1': dict(kind='town', x=0, y=0, owner='a', bound=''), 'T2': dict(kind='town', x=3000, y=0, owner='b', bound=''),
        'C': dict(kind='castle', x=2500, y=0, owner='a', bound=''), 'v1': dict(kind='village', x=10, y=0, owner='', bound='T1'),
        'v2': dict(kind='village', x=2600, y=0, owner='', bound='C')}
b = tr.trade_bound(camp, {'a': 'K1', 'b': 'K2'})
check("a town's village sells in its town", b['v1'] == 'T1')
check("a castle's village sells in its own kingdom's nearest town, though another's is nearer", b['v2'] == 'T1', str(b))
check('and in the other when its own has none', tr.trade_bound(camp, {'a': 'K3', 'b': 'K2'})['v2'] in ('T1', 'T2'))

# ---- a long flat strip with one road ----
SP, N0, N1 = 12.5, 120, 1200
H = np.zeros((N0, N1))
trunk = np.zeros((N0, N1), np.int8)
trunk[60, :] = 3
cost = np.ones((N0, N1))
cost[trunk > 0] = 0.5
Z = np.zeros((N0, N1), bool)
st = dict(cost=cost, trunk=trunk, water=Z, wet=Z, sea_m=Z, slope=np.zeros((N0, N1)), lu=np.zeros((N0, N1), np.int8), seeds=[])
world = dict(H=H, sp=SP, lock=Z)
pw = dict(k=2, sp=SP * 2, wear=np.zeros((N0 // 2, N1 // 2)), rank=np.zeros((N0 // 2, N1 // 2), np.int8))
net = tr.Net(world, st, pw)
p = net.path('e', N1 * SP - 60, 60 * SP, 40, 60 * SP)
check('the cheapest way along the strip keeps to the road', (p // net.n1 == 30).mean() > 0.98, f'{(p // net.n1 == 30).mean():.3f}')
wn = tr.Net(world, st, pw, wheels=True)
check('open ground is three times dearer to wheels', abs(wn.cost[5, 5] / net.cost[5, 5] - 3.0) < 1e-9)


def houses(a_day):
    F = [dict(path=p, foot=a_day, cart=0.0, horse=0.0, why='villagers to market', at0=0.0, night=False)]
    T = tr.accumulate(F, net)
    h = tr.alehouses(world, st, net, F, T, [], dict(comp=3.0), tr.buildable(world, st, net), log=print if tr.DEBUG else lambda *_: None)
    return h


h0, h1, h2 = houses(5), houses(160), houses(320)
check('five passers a day keep nobody', len(h0) == 0, str(len(h0)))
check('a hundred and sixty a day over 15 km keep some', len(h1) > 0, str(len(h1)))
check('twice the passers keep more', len(h2) > len(h1), f'{len(h1)} -> {len(h2)}')
check('every house lives: its custom is at least its living', all(h['drinkers'] >= 0.9 * tr.LONE * tr.ALE_LIVING - 1e-6 for h in h1 + h2))
check('no two draw more than all who pass', sum(h['drinkers'] for h in h2) <= 320 * tr.VILLAGER_SPEND * (N1 * SP) / (tr.DAY_M / tr.DRAUGHTS) + 1e-6)
check('houses stand on ground beside the road, not on it', all(abs(divmod(h['site'], net.n1)[0] - 30) >= 1 for h in h1 + h2))
before = tr.ALE_LIVING
try:
    tr.run(None, None, None, '', rates={'ALE_LIVING': 2.0, 'NO_SUCH': 1.0})
except SystemExit as e:
    check('an unknown rate stops the run', 'NO_SUCH' in str(e))
check('the rates are put back after a sensitivity run', tr.ALE_LIVING == before, f'{tr.ALE_LIVING} {before}')
# a walk shorter than a rest wants no house on the way
F = [dict(path=net.path('s', 1000, 60 * SP, 40, 60 * SP), foot=2000.0, cart=0.0, horse=0.0, why='kin, church and hire', at0=0.0, night=False)]
check('two thousand who walk one kilometre a day keep nobody between', not tr.alehouses(world, st, net, F, tr.accumulate(F, net), [], dict(comp=3.0), tr.buildable(world, st, net), log=lambda *_: None))
print('ALL PASS' if ok else 'FAILED')
sys.exit(0 if ok else 1)
