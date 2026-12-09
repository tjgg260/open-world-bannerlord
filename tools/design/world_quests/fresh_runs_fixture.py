"""R-126: the causes six fresh campaigns really had in their first days, as a fixture for the offline replay (WorldQuestsReplayTests).

    python -I fresh_runs_fixture.py <settlements.xml> <out.tsv> <run_dir> [<run_dir> ...]

Read from each run's cwe_log.txt:
- "world story: a job arises: <template>: <giver> at <town>: <text>": an opening the director offered (muster, letter, grain, witness, birth).
  Its day is the last chronicle day logged before it. Its distance is the giver's town from Sargot: a stand-in, because the log
  doesn't say where the opening itself was (a host's or a claimant's position).
- "land meetings: <who> robbed by <band> at (x,y), <d> m from the player": a real robbery (bandits beat villagers or a caravan), kept when
  within 8 km of the player. Day as above.
Rows: run, day, cause, id, distance in map units (50 m each), facts (comma list, the QuestParts fact names).
"""
import math
import os
import re
import sys
import xml.etree.ElementTree as ET

UNIT_M = 50.0
KM = 8.0
DAY = re.compile(r'chronicle: \w+ \d+, day (\d+):')
JOB = re.compile(r'world story: a job arises: (\w+): (.+?) at (.+?): (.*)$')
ROB = re.compile(r'land meetings: (.+?) robbed by (.+?) at \((-?\d+),(-?\d+)\), (\d+) m from the player')
HOST = re.compile(r'host of ([^,.]+?)(?: is|,|\.| and)')
CLAIM = re.compile(r'because (.+?) has a claim on ([^,]+)')


def towns(xml_path):
    """name -> (x, y), and Sargot's position."""
    pos = {}
    for s in ET.parse(xml_path).getroot().iter('Settlement'):
        name, x, y = s.get('name') or '', s.get('posX'), s.get('posY')
        if x and y:
            pos[re.sub(r'^\{=[^}]*\}', '', name)] = (float(x), float(y))
    return pos


def rows_of(run_dir, pos):
    run = os.path.basename(run_dir.rstrip('/\\'))[:15]
    sx, sy = pos['Sargot']
    day, out, n = 1, [], 0
    for line in open(os.path.join(run_dir, 'cwe_log.txt'), encoding='utf-8', errors='replace'):
        m = DAY.search(line)
        if m:
            day = int(m.group(1))
            continue
        m = JOB.search(line)
        if m:
            tmpl, giver, town, text = m.groups()
            tx, ty = pos.get(town, (sx, sy))
            dist = math.hypot(tx - sx, ty - sy)
            if tmpl == 'muster':
                h = HOST.search(text)
                out.append((run, day, 'muster', 'muster:' + (h.group(1) if h else town), dist, 'host,next,raider'))
            elif tmpl == 'letter':
                c = CLAIM.search(text)
                out.append((run, day, 'claim', 'claim:' + (c.group(1) if c else town), dist, 'realm,other'))
            elif tmpl == 'grain':
                out.append((run, day, 'starving', 'starving:' + town, dist, 'town'))
            elif tmpl == 'witness':
                out.append((run, day, 'death', 'death:' + town, dist, 'spot'))
            elif tmpl == 'birth':
                out.append((run, day, 'birth', 'birth:' + town, dist, 'story,other'))
            continue
        m = ROB.search(line)
        if m:
            who, band, x, y, d = m.groups()
            if float(d) > KM * 1000:
                continue
            n += 1
            facts = 'goods,band' if who.startswith('Villagers') or who.startswith('Fishers') else 'band'
            out.append((run, day, 'robbed', f'robbed:{who}:{n}', float(d) / UNIT_M, facts))
    # an opening offered again on a later day is the same opening: keep its first day
    seen, kept = set(), []
    for r in out:
        if r[3] in seen:
            continue
        seen.add(r[3])
        kept.append(r)
    return kept


def main():
    if len(sys.argv) < 4:
        print(__doc__)
        return 2
    pos = towns(sys.argv[1])
    rows = []
    for d in sys.argv[3:]:
        rows += rows_of(d, pos)
    with open(sys.argv[2], 'w', encoding='utf-8', newline='\n') as f:
        f.write('# R-126 replay fixture: run\tday\tcause\tid\tdistance_units\tfacts (tools/design/world_quests/fresh_runs_fixture.py)\n')
        for r in rows:
            f.write(f'{r[0]}\t{r[1]}\t{r[2]}\t{r[3]}\t{r[4]:.1f}\t{r[5]}\n')
    print(f'{len(rows)} rows from {len(sys.argv) - 3} runs -> {sys.argv[2]}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
