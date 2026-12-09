"""R-126 phase 2: the causes the two vc6 arms really met, on one clock, as a fixture for WorldQuestsVc6ReplayTests.

    python -I vc6_arms_fixture.py <out.tsv> L1=<cwe_log.txt(.gz)> L2=<cwe_log.txt(.gz)>

Runs: L1 20261125_005648 (the valley roads at real pace), L2 20261125_014037 (hunting words, then a camp rest that skips
three days). Both on tree 79422385, world cwe_naval_rm89vc6.

Read from each log:
- "pacing: on -- time scale ...": the clock's start (t = 0, campaign hour 0).
- "pacing: waiting -- time skips" ... "pacing: back to walking time": a rest. The campaign hours inside it run linearly from its start
  to its end, the skip being the days the season line moves on ("Summer 1" -> "Summer 4" is 72 h). Outside a rest, real pace:
  world_story_days_per_play_hour 1.3, so one campaign hour is 115.4 s of play.
- "parties: <name> shown with <n> men (...), <d> m from the player": a party within sight. Kept when it is a bandit band (looters,
  bandits, raiders, corsairs). A band's id is its name and size: the log gives no party id, so two bands of one kind and size count
  as one (fewer causes, never more).
- "land meetings: <who> robbed by <band> at (x,y), <d> m from the player": a real robbery.
- "world quest: <shell> (<plan>) from <cause> <id>, day <d>, <m> m from the player": a cause phase 1 offered. It existed at least
  from then; the log does not say when it began.
An arm ends where a things_camp word begins: that word moves the player to a hideout 6 km off and starts its raid, which is not
play (L1's last 3.5 minutes; its sea raiders are the camp's own men).
Rows: arm, t (s of play since the clock's start), hours (campaign hours since then), kind, id, metres, men, local (1: an hourly,
local cause; 0: a realm cause, the daily pass). Kinds: band, robbed, raided, warloss, muster, rest_start, rest_end, end.
"""
import gzip
import re
import sys

PLAY_HOUR_S = 3600.0 / (1.3 * 24.0)   # 115.4 s of play per campaign hour at real pace
TIME = re.compile(r'^(\d\d):(\d\d):(\d\d)\.(\d+) ')
PACING_ON = re.compile(r'pacing: on -- time scale')
REST_START = re.compile(r'pacing: waiting -- time skips \(.*?, (\w+) (\d+), (\d+)\)')
REST_END = re.compile(r'pacing: back to walking time \(.*?, (\w+) (\d+), (\d+)\)')
SHOWN = re.compile(r'parties: (.+?) shown with (\d+) men \(.*?\), (\d+) m from the player')
ROB = re.compile(r'land meetings: (.+?) robbed by (.+?) at \((-?\d+),(-?\d+)\), (\d+) m from the player')
QUEST = re.compile(r'world quest: (\w+) \((.+?)\) from (\w+) (\S+), day ([\d.]+), (\d+) m from the player')
STOP = re.compile(r'autotest: --- things_camp ')
BANDIT = re.compile(r'^(Looters|.*Bandits|.*Raiders|Corsairs|.*Pirates)$')
SEASONS = ['Spring', 'Summer', 'Autumn', 'Winter']
DAYS_A_SEASON = 21


def seconds(line):
    m = TIME.match(line)
    if not m:
        return None
    return int(m.group(1)) * 3600 + int(m.group(2)) * 60 + int(m.group(3)) + float('0.' + m.group(4))


def season_day(season, day):
    return SEASONS.index(season) * DAYS_A_SEASON + int(day)


def lines_of(path):
    opener = gzip.open if path.endswith('.gz') else open
    with opener(path, 'rt', encoding='utf-8', errors='replace') as f:
        for line in f:
            yield line.rstrip('\n')


def read(arm, path):
    """The arm's rows, on its own clock."""
    start = None
    rests = []          # (t0, t1, hours skipped)
    open_rest = None
    events = []         # (t, kind, id, metres, men, local)
    last_t = None
    day_offset = 0      # seconds wrap past midnight
    prev_raw = None
    for line in lines_of(path):
        raw = seconds(line)
        if raw is None:
            continue
        if prev_raw is not None and raw < prev_raw - 3600:
            day_offset += 86400
        prev_raw = raw
        t_abs = raw + day_offset
        if start is None:
            if PACING_ON.search(line):
                start = t_abs
            continue
        t = t_abs - start
        if STOP.search(line):
            break   # (a test word that moves the player to a camp 6 km off: not play, so the arm ends where it begins)
        last_t = t
        m = REST_START.search(line)
        if m:
            open_rest = (t, season_day(m.group(1), m.group(2)))
            continue
        m = REST_END.search(line)
        if m and open_rest is not None:
            skipped = (season_day(m.group(1), m.group(2)) - open_rest[1]) * 24.0
            rests.append((open_rest[0], t, skipped))
            open_rest = None
            continue
        m = SHOWN.search(line)
        if m and BANDIT.match(m.group(1)):
            name = m.group(1).replace(' ', '_')
            events.append((t, 'band', f'band:{name}_{m.group(2)}', int(m.group(3)), int(m.group(2)), 1))
            continue
        m = ROB.search(line)
        if m:
            who = m.group(1).replace(' ', '_')
            events.append((t, 'robbed', f'robbed:{who}:{m.group(3)},{m.group(4)}', int(m.group(5)), 0, 1))
            continue
        m = QUEST.search(line)
        if m:
            cause = m.group(3)
            events.append((t, cause, m.group(4), int(m.group(6)), 0, 0 if cause == 'muster' else 1))
    if start is None:
        raise SystemExit(f'{arm}: no "pacing: on" line in {path}')

    def hours(t):
        """Campaign hours since the clock's start at t seconds of play."""
        h, at = 0.0, 0.0
        for t0, t1, skipped in rests:
            if t <= t0:
                break
            h += (t0 - at) / PLAY_HOUR_S
            if t < t1:
                return h + skipped * (t - t0) / (t1 - t0)
            h += skipped
            at = t1
        return h + (t - at) / PLAY_HOUR_S

    rows = []
    for t0, t1, skipped in rests:
        rows.append((arm, t0, hours(t0), 'rest_start', '', 0, 0, 0))
        rows.append((arm, t1, hours(t1), 'rest_end', '', 0, 0, 0))
    for t, kind, cid, metres, men, local in events:
        rows.append((arm, t, hours(t), kind, cid, metres, men, local))
    rows.append((arm, last_t, hours(last_t), 'end', '', 0, 0, 0))
    rows.sort(key=lambda r: r[1])
    return rows


def main(argv):
    if len(argv) < 3:
        raise SystemExit(__doc__)
    out = argv[1]
    rows = []
    for spec in argv[2:]:
        arm, path = spec.split('=', 1)
        rows.extend(read(arm, path))
    with open(out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('arm\tt\thours\tkind\tid\tmetres\tmen\tlocal\n')
        for arm, t, h, kind, cid, metres, men, local in rows:
            f.write(f'{arm}\t{t:.1f}\t{h:.3f}\t{kind}\t{cid}\t{metres}\t{men}\t{local}\n')
    for arm in sorted({r[0] for r in rows}):
        mine = [r for r in rows if r[0] == arm]
        kinds = {}
        for r in mine:
            kinds[r[3]] = kinds.get(r[3], 0) + 1
        print(f'{arm}: {len(mine)} rows, {mine[-1][1] / 60:.1f} min of play, {mine[-1][2]:.1f} campaign hours; ' +
              ', '.join(f'{k} {n}' for k, n in sorted(kinds.items())))


if __name__ == '__main__':
    main(sys.argv)
