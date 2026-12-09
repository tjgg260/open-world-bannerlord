"""Offline test of tools/boredom_map.py (R-152): it reads the game's "boredom:" lines and draws the map.
  python -I tools/test_boredom_map.py
"""
import os
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import boredom_map  # noqa: E402

LINES = """12:00:01 play test
  boredom: place town_V1 100 200
  boredom: place village_V6_2 2100 900
  boredom: at 20 100 250 0
  boredom: ev 22 110 260 person Villager 31m
  boredom: ev 23 110 260 sight town_V1 60m
  boredom: at 30 220 260 120
  boredom: at 140 1500 600 1440
  boredom: ev 150 1600 650 animal deer 120m
  boredom: ev 160 1700 700 roadside Pilgrim 20m
  boredom: at 200 2000 850 2160
  boredom: 4 interesting things over 180 s (animal 1, person 1, roadside 1, sight 1); gaps: longest 127 s, p90 127 s, over 90 s: 1 (71% of the ride)
  boredom: gap 127 s from 23 at 110 260 36 after sight
""".splitlines()


def main():
    r = boredom_map.parse(LINES)
    assert len(r['places']) == 2, r['places']
    assert r['places'][1] == ('village_V6_2', 2100.0, 900.0)
    assert len(r['track']) == 4 and r['track'][0] == (20.0, 100.0, 250.0, 0.0), r['track']
    assert [e[3] for e in r['events']] == ['person', 'sight', 'animal', 'roadside'], r['events']
    assert r['events'][0][4] == 'Villager 31m'
    assert r['gaps'] == [(127.0, 23.0, 110.0, 260.0, 36.0, 'sight')], r['gaps']
    assert r['summary'].startswith('4 interesting things over 180 s'), r['summary']
    with tempfile.TemporaryDirectory() as tmp:
        res = os.path.join(tmp, 'autotest_result.txt')
        with open(res, 'w', encoding='utf-8') as f:
            f.write('\n'.join(LINES) + '\n')
        out = os.path.join(tmp, 'map.png')
        assert boredom_map.main([res, '--out', out, '--width', '800']) == 0
        from PIL import Image
        with Image.open(out) as im:
            assert im.size[0] == 800, im.size
            reds = sum(1 for p in im.convert('RGB').getdata() if p[0] > 180 and p[1] < 70 and p[2] < 70)
        assert reds > 50, reds   # the gap stretch and its start circle are drawn in red
        empty = os.path.join(tmp, 'empty.txt')
        with open(empty, 'w', encoding='utf-8') as f:
            f.write('no ride here\n')
        assert boredom_map.main([empty, '--out', os.path.join(tmp, 'x.png')]) == 2
    print('test_boredom_map: PASS')


if __name__ == '__main__':
    main()
