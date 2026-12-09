"""Offline tests for bake_entities' --boulder-rule (audit 11-27 (d)) and checks/boulders_check.py's kinds: no game, no world.
python -I boulder_rule_test.py -> PASS lines and ALL PASS, exit 1 on a failure."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), 'checks'))
import bake_entities as be  # noqa: E402
import boulders_check as bc  # noqa: E402

FAILS = []


def check(name, cond):
    print(('PASS ' if cond else 'FAIL ') + name)
    if not cond:
        FAILS.append(name)


class St:
    dz = 0.0

    @staticmethod
    def to_world(x, y):
        return x, y


flat = lambda x, y: 40.0                       # noqa: E731
slope = lambda x, y: 40.0 + 0.5 * x            # noqa: E731  (27 deg up to the east)
try:
    be.BOULDER_RULE[:] = [12.0]
    st = St()
    check('flat pasture all round: the cliff rock goes', be.boulder_fate(st, [100.0, 100.0, 40.0], flat, 0.0, 0.0) is None)
    f = be.boulder_fate(st, [100.0, 100.0, 92.0], slope, 0.0, 0.0)
    # origin at 92 m on ground 90 m; the lowest ground within 4 m is 88 m: sunk to 87.7 m, 3 m at most -> -3.0
    check('on a 27 deg slope it stays, sunk under the lowest ground round it (at most 3 m)', f is not None and abs(f + 3.0) < 1e-6)
    f2 = be.boulder_fate(st, [100.0, 100.0, 85.0], slope, 0.0, 0.0)
    check('already under its lowest ground: left as it is', f2 == 0.0)
    check('kinds: cliff and big rocks are big; a cliff bridge, floorstones and small rocks are not',
          all(be.BIG_ROCK.search(k) and not be.BIG_ROCK_NOT.search(k) for k in ('rock_cliff_b', 'terrain_green_rock_big_a', 'nord_mossy_forest_rock_big_e'))
          and not any(be.BIG_ROCK.search(k) and not be.BIG_ROCK_NOT.search(k) for k in ('rock_cliff_bridge_a', 'floorstone_b', 'rock_small_a')))
    check('the gate and the rule call the same kinds big',
          all(bool(bc.BIG.search(k) and not bc.NOT_BIG.search(k)) == bool(be.BIG_ROCK.search(k) and not be.BIG_ROCK_NOT.search(k))
              for k in ('rock_cliff_b', 'terrain_green_rock_big_a', 'nord_mossy_forest_rock_big_e', 'floorstone_b', 'rock_small_a', 'map_rock_big_b')))
    roots_ = ['<game_entity name="pict_houses_c" prefab="pict_houses_c"><transform position="103.0, 101.0, 44.0"/></game_entity>',
              '<game_entity name="g"><transform position="0.0, 0.0, 0.0"/><children>'
              '<game_entity name="european_castle_barn_b"><transform position="300.0, 300.0, 61.0"/></game_entity></children></game_entity>',
              '<game_entity name="rock_cliff_a" prefab="rock_cliff_a"><transform position="200.0, 200.0, 90.0"/></game_entity>']
    L = be.boulder_loads(roots_)
    check('boulder_loads: a house root and a plain group\'s barn; not the rocks', len(L) == 2)
    check('a rock with a house standing on it (vc12: B5\'s pict_houses) is a support', be.boulder_supports([100.0, 100.0, 40.0], L))
    check('a rock under a group\'s barn (vc12: castle_B1) is a support', be.boulder_supports([302.0, 298.0, 58.0], L))
    check('a rock with no building on it, or a house below it, is not', not be.boulder_supports([200.0, 200.0, 90.0], L)
          and not be.boulder_supports([103.0, 101.0, 60.0], L))
finally:
    be.BOULDER_RULE[:] = []

print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
