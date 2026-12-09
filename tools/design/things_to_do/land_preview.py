"""S5's trade preview (land_growth_trade.json) as a land_places table, for test runs only, until the run writes its own.

    python -I tools/design/things_to_do/land_preview.py <land_growth_trade.json> <out.tsv> [--built]

A run reads it with the mode word landtable:<out.tsv> (LandMeetings.Load); it is never put in a world's folder. The columns are S5's final ones that the
preview can fill: id kind x y z cause_code founded flow built households. What the preview doesn't say stays empty, which an event reads as unknown.
--built writes built=1 for the kinds that are buildings or stones: ONLY to try the talk, since nothing stands there yet (a run with it proves the
event, never the picture). The causes' codes are from the preview's sentences; an unknown sentence is an error, not a guess.
The run's last year is 300 (S5, 2026-11-22).
"""
import json
import sys

CAUSE = {'a cart went over on the hill': 'cart_over', 'died on the road': 'died_road', 'robbed and killed in the wood': 'robbed_wood',
         'drowned': 'drowned', 'drowned at the crossing': 'drowned'}
BUILDINGS = {'alehouse', 'inn', 'mill', 'windmill', 'smithy', 'cross'}
COLUMNS = ['id', 'kind', 'x', 'y', 'z', 'cause_code', 'founded', 'flow', 'built', 'households']


def rows(places, built):
    count = {}
    for p in places:
        kind = p['kind']
        n = count[kind] = count.get(kind, -1) + 1
        cause, founded, flow, homes = '', '', '', ''
        if kind == 'cross':
            if p['cause'] not in CAUSE:
                raise SystemExit(f"a cross whose cause has no code: {p['cause']!r}")
            cause, founded = CAUSE[p['cause']], str(p['year'])
        elif kind == 'lurk':
            cause, flow = 'lonely', f"{p['passers']:.1f}"
        elif kind in ('alehouse', 'inn'):
            cause, flow = 'custom', f"{p['drinkers']:.1f}"
        elif kind in ('mill', 'windmill', 'smithy'):
            homes = f"{p['homes']:.0f}"
        yield [f'lp_{kind}_{n}', kind, f"{p['x']:.2f}", f"{p['y']:.2f}", '0', cause, founded, flow, '1' if built and kind in BUILDINGS else '0', homes]


def main(argv):
    args = [a for a in argv if not a.startswith('--')]
    places = json.load(open(args[0], encoding='utf-8'))['places']
    out = list(rows(places, '--built' in argv))
    with open(args[1], 'w', encoding='utf-8', newline='\n') as f:
        f.write(f'# a TEST preview from {args[0].replace(chr(92), "/").split("/")[-1]}, not the run\'s own table; run_year=300\n')
        f.write('# ' + '\t'.join(COLUMNS) + '\n')
        for r in out:
            f.write('\t'.join(r) + '\n')
    print(f'{len(out)} places to {args[1]}')


if __name__ == '__main__':
    main(sys.argv[1:])
