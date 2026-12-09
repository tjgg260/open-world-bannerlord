"""The wayside tales' data, and the land's events (R-125), against the engine (src/Gameplay/Alive/Tales.cs), without a game run.

    python tools/check_tales.py

Every tale: its find kind exists; it has a start stage; each stage is reachable, of a known kind with what that kind needs; each
choice goes somewhere that exists, or ends; effects and conditions are known and well formed; people exist; every way through can
end. Its shape: at least two different outcomes or ways, and a result that shows. Its lines: what someone says holds no names or
tokens and is short enough to voice; forms have a hook and a text. Items and prefabs are checked against the game's own files when
the game is installed. The book as a whole: how many of each sort it has. Exit code 1 on a problem.

cwe_land_events.xml (tools/design/LIVING_LAND.md section 11) has more: what a place's row must say (as Logic/PlaceCondition reads it), the hours, leads
on the land, and no god's, realm's or people's name in any line, since one event serves every land.
"""
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
FILE = ROOT / 'CalradiaWorldEngine' / 'ModuleData' / 'cwe_wayside_tales.xml'
LAND = ROOT / 'CalradiaWorldEngine' / 'ModuleData' / 'cwe_land_events.xml'
TABLE_CS = ROOT / 'CalradiaWorldEngine' / 'src' / 'Gameplay' / 'Logic' / 'LandPlaceTable.cs'
GAME = Path(r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules')
FINDS = {'cart', 'camp', 'trough', 'berries', 'shrine'}
KINDS = {
    'talk': ('person', ), 'object': (), 'hero': ('who', 'line'), 'reach': ('to', 'then'), 'follow': ('person', 'to', 'then', 'fail'),
    'shrines': ('count', 'then'), 'hideout': ('then', ), 'wait': ('days', 'then'), 'meet': ('person', 'days'),
}
CHOOSING = {'talk', 'object', 'hero', 'meet'}
SPOKEN_KINDS = {'talk', 'hero', 'meet'}
PLACES = {'town', 'village', 'town2', 'village2'}
WHO = {'town_merchant', 'town_gang', 'village_headman', 'town2_merchant', 'town2_gang', 'village2_headman'}
ON_VILLAGE = {'village', 'village2'}
ON_TOWN = {'town', 'town2'}
EFFECTS = {'gold', 'item', 'morale', 'renown', 'relation', 'crime', 'trait', 'xp', 'flag', 'fact', 'reveal', 'troop',
           'hearth', 'prosperity', 'security', 'loyalty'}
PLAIN = {'id', 'text', 'say', 'if', 'go', 'end', 'log'}
TRAITS = {'Mercy', 'Honor', 'Generosity', 'Valor', 'Calculating'}
SKILLS = {'Engineering', 'Roguery', 'Charm', 'Scouting', 'Medicine', 'Trade', 'Leadership', 'Steward', 'Tactics', 'Athletics', 'Riding'}
TOKENS = {'TOWN', 'VILLAGE', 'TOWN2', 'VILLAGE2', 'PERSON', 'HERO', 'RUMOUR'}
READ_TOKENS = {'TOWN', 'VILLAGE', 'TOWN2', 'VILLAGE2'}   # player's lines, narration, titles
SPOKEN_TOKENS = {'RUMOUR'}   # (a fixed line of its own)
SHOWS = {'relation', 'renown', 'fact', 'reveal', 'crime', 'hearth', 'prosperity', 'security', 'loyalty', 'troop'}
CHANGES_PLACE = {'hearth', 'prosperity', 'security', 'loyalty', 'troop'}
SEASONS = {'spring', 'summer', 'autumn', 'winter'}
CULTURES = {'empire', 'sturgia', 'aserai', 'vlandia', 'khuzait', 'battania', 'nord'}
# ---- the land's events only
LAND_FINDS = {'lurk', 'cross', 'alehouse', 'inn', 'mill', 'windmill', 'smithy', 'robbery', 'farmstead', 'cottage', 'deserted', 'hamlet', 'deserted_hamlet'}
BUILT_FINDS = LAND_FINDS - {'lurk', 'robbery'}   # (a lonely stretch is natural ground, a robbery a real battle's place; the rest are buildings or stones)
LAND_KINDS = {'seek': ('to', 'then')}
LEADS = {'house', 'mill', 'lurk', 'cross', 'smithy', 'robbery', 'wood', 'water', 'ruin'}
LAND_CONDITIONS = {'near': 3, 'robbed': 3, 'norobbed': 3, 'camp': 2}
LAND_TOKENS = {'STRETCH', 'HOUSE', 'CROSS', 'MILL', 'ROBBED_WHO', 'ROBBED_WHEN', 'ROBBED_WHERE', 'PASSERS', 'YEARS'}
NO_NAMES = re.compile(r'\b(gods?|goddess|heavens?|saints?|church|priests?|monks?|imam|calradia\w*|vlandia\w*|battania\w*|sturgia\w*|aserai|khuzait\w*|nords?|nordic|empire|imperial)\b', re.I)
SPOKEN_MAX, PLAYER_MAX, READ_MAX, HOOK_MAX = 160, 90, 320, 125
problems = []


def bad(tale, what):
    problems.append(f'{tale}: {what}')


def number(s):
    return re.fullmatch(r'-?\d+', s or '') is not None


def condition_names():
    """The names a place's condition may ask for, read out of the C# so the two can't drift."""
    src = TABLE_CS.read_text(encoding='utf-8')
    out = []
    for name in ('Numbers', 'Words'):
        m = re.search(r'HashSet<string> ' + name + r' = new HashSet<string> \{([^}]*)\}', src)
        out.append(set(re.findall(r'"(\w+)"', m.group(1))))
    return out


def place_condition(tid, text, finds):
    """As PlaceCondition.Parse: an unknown name or a wrong value is an error, not a condition that is never true."""
    numbers, words = condition_names()
    asked = set()
    for part in filter(None, (x.strip() for x in (text or '').split(';'))):
        m = re.fullmatch(r'(\w+?)\s*(!=|<=|>=|=|<|>|~)\s*(.+)', part)
        if not m:
            bad(tid, f'place: {part} has no operator or value')
            continue
        name, op, value = m.groups()
        asked.add(name)
        if name in numbers:
            if op == '~' or not re.fullmatch(r'-?\d+(\.\d+)?', value):
                bad(tid, f'place: {part} needs a number')
        elif name in words:
            if op not in ('=', '!=', '~'):
                bad(tid, f'place: {part}: {name} is a word, use = != or ~')
        else:
            bad(tid, f'place: {name} is not a column an event may ask for')
    if not asked:
        bad(tid, 'place: no condition: an event hangs on a state')
    if finds & BUILT_FINDS and 'built' not in asked:
        bad(tid, 'place: no built>=1: someone would stand at a building that is not there')


def said(t):
    """Every line of an event that a player reads or hears."""
    for e in t.iter():
        for a in ('title', 'hook', 'text', 'say', 'line', 'log', 'fact'):
            if e.get(a):
                yield e.get(a)


def tokens(s):
    return set(re.findall(r'\{(\w+)\}', s or ''))


def base(key):
    return key[:-1] if key.endswith('2') else key


def line(tid, where, s, allowed, limit):
    for tok in tokens(s):
        if tok not in TOKENS:
            bad(tid, f'{where}: token {tok}')
        elif tok not in allowed:
            bad(tid, f'{where}: {{{tok}}} in a line that may be voiced or read out: "{s}"')
    if s and len(s) > limit:
        bad(tid, f'{where}: {len(s)} letters, the limit here is {limit}: "{s}"')


def game_names():
    """Item ids and prefab names from the game's own files; None if it isn't installed."""
    if not GAME.exists():
        return None, None
    items, prefabs = {'grain', 'meat', 'hides'}, set()   # (those are registered in code: DefaultItems)
    for mod in ('Native', 'SandBoxCore', 'SandBox', 'NavalDLC'):
        for f in (GAME / mod / 'ModuleData').rglob('*.xml'):
            try:
                items.update(re.findall(r'<(?:Item|CraftedItem)\b[^>]*\bid="([^"]+)"', f.read_text(encoding='utf-8', errors='ignore')))
            except OSError:
                pass
        for f in (GAME / mod / 'Prefabs').rglob('*.xml'):
            try:
                prefabs.update(re.findall(r'\bname="([^"]+)"', f.read_text(encoding='utf-8', errors='ignore')))
            except OSError:
                pass
    return items, prefabs


items, prefabs = game_names()
ids = set()
PLAIN_FINDS, PLAIN_KINDS, PLAIN_TOKENS = FINDS, dict(KINDS), set(READ_TOKENS)
tales = [(FILE, t) for t in ET.parse(FILE).getroot().findall('tale')] + [(LAND, t) for t in ET.parse(LAND).getroot().findall('tale')]
sorts = {'quiet': [], 'culture': [], 'season': [], 'war or raid': [], 'over days': [], 'met elsewhere': [], 'changes a place': [], 'two forms': []}
for book, t in tales:
    tid = t.get('id')
    land = book == LAND
    FINDS = LAND_FINDS if land else PLAIN_FINDS
    KINDS = {**PLAIN_KINDS, **LAND_KINDS} if land else PLAIN_KINDS
    READ_TOKENS = PLAIN_TOKENS | (LAND_TOKENS if land else set())
    TOKENS |= LAND_TOKENS
    if tid in ids:
        bad(tid, 'id used twice')
    ids.add(tid)
    for k in (t.get('find') or '').split(','):
        if k not in FINDS:
            bad(tid, f"find {k} isn't a kind of find")
    for a in ('title', 'hook'):
        if not t.get(a):
            bad(tid, f'no {a}')
    line(tid, 'title', t.get('title'), READ_TOKENS, READ_MAX)
    line(tid, 'hook', t.get('hook'), set(), HOOK_MAX)
    for c in filter(None, (t.get('culture') or '').split(',')):
        if c not in CULTURES:
            bad(tid, f'culture {c}')
    for c in filter(None, (t.get('season') or '').split(',')):
        if c not in SEASONS:
            bad(tid, f'season {c}')
    for attr in ('war', 'raided'):
        if t.get(attr) not in (None, '1'):
            bad(tid, f'{attr}={t.get(attr)}')
    if land:
        finds = set((t.get('find') or '').split(','))
        place_condition(tid, t.get('place'), finds)
        if t.get('hours') is not None and not re.fullmatch(r'\d+(\.\d+)?-\d+(\.\d+)?', t.get('hours')):
            bad(tid, f"hours={t.get('hours')}")
        for a in ('share', 'share_robbed'):
            if t.get(a) is not None and not (re.fullmatch(r'[01](\.\d+)?', t.get(a)) and 0.0 < float(t.get(a)) <= 1.0):
                bad(tid, f'{a}={t.get(a)}: a share of the time, above 0 and at most 1')
        if t.get('share') is None:
            bad(tid, 'no share: somebody would stand there day and night')
        if t.findall('leave'):
            bad(tid, 'a place of the land keeps its own look: no leave')
        for s in said(t):
            m = NO_NAMES.search(s)
            if m:
                bad(tid, f'{m.group(0)!r} in a line that serves every land: "{s}"')
    elif t.get('place') or t.get('hours') or t.get('share') or t.get('share_robbed'):
        bad(tid, 'place, hours and share are for the land\'s events')
    known = set(t.attrib) - {'place', 'hours', 'share', 'share_robbed'} - {'id', 'find', 'title', 'hook', 'props', 'days', 'needs', 'culture', 'season', 'war', 'raided'}
    if known:
        bad(tid, f'unknown attributes {sorted(known)}')
    people = {p.get('id') for p in t.findall('person')}
    stages = {s.get('id'): s for s in t.findall('stage')}
    if 'start' not in stages:
        bad(tid, 'no start stage')
        continue
    start_kind = stages['start'].get('kind')
    if start_kind not in ('talk', 'object'):
        bad(tid, 'the start stage must be talk or object')
    forms = t.findall('form')
    for i, form in enumerate(forms):
        if not form.get('hook') or not form.get('text'):
            bad(tid, f'form {i}: needs hook and text')
        line(tid, f'form {i} hook', form.get('hook'), set(), HOOK_MAX)
        if start_kind == 'object':
            line(tid, f'form {i} text', form.get('text'), READ_TOKENS, READ_MAX)
        else:
            line(tid, f'form {i} text', form.get('text'), SPOKEN_TOKENS, SPOKEN_MAX)
        if form.get('male') not in (None, '0', '1'):
            bad(tid, f"form {i}: male={form.get('male')}")
        if form.get('male') is not None and start_kind == 'object':
            bad(tid, f'form {i}: nobody to change: the start stage has no person')
    if not forms:
        bad(tid, 'no second form: it would come round the same')
    outcomes = set()
    edges = {}
    straight = set()   # (stages whose way on is an end)
    shows = False
    ways = 0
    quiet = not t.get('needs')
    changes = False
    over_days = False
    elsewhere = False
    for sid, s in stages.items():
        kind = s.get('kind', 'talk')
        if kind not in KINDS:
            bad(tid, f'{sid}: unknown kind {kind}')
            continue
        for need in KINDS[kind]:
            if not s.get(need):
                bad(tid, f'{sid}: a {kind} stage needs {need}')
        if s.get('person') and s.get('person') not in people:
            bad(tid, f"{sid}: no person {s.get('person')}")
        if s.get('who') and s.get('who') not in WHO:
            bad(tid, f"{sid}: who {s.get('who')}")
        to_ok = LEADS if kind == 'seek' else PLACES | {'far'} if land and kind == 'follow' else PLACES
        if s.get('to') and s.get('to') not in to_ok:
            bad(tid, f"{sid}: to {s.get('to')}")
        if s.get('where') and (s.get('where') not in PLACES or kind != 'meet'):
            bad(tid, f"{sid}: where {s.get('where')}")
        if kind == 'hideout':
            quiet = False
        if kind == 'meet' and float(s.get('days') or 0) > 0:
            over_days = True
        if s.get('where') or (s.get('who') or '').startswith(('town2', 'village2')):
            elsewhere = True
        nxt = edges.setdefault(sid, set())
        for a in ('then', 'fail'):
            if (s.get(a) or '').startswith('end:'):
                outcomes.add(s.get(a)[4:])
                straight.add(sid)
            elif s.get(a):
                nxt.add(s.get(a))
        choices = s.findall('choice')
        if kind in CHOOSING and not choices:
            bad(tid, f'{sid}: a {kind} stage needs choices')
        if kind not in CHOOSING and choices:
            bad(tid, f'{sid}: a {kind} stage takes no choices')
        if kind in CHOOSING and not s.get('text'):
            bad(tid, f'{sid}: no text')
        if len(choices) > 6:
            bad(tid, f'{sid}: {len(choices)} choices, the talk has room for 6')
        if kind in ('hero', 'meet') and choices and all(c.get('if') for c in choices):
            bad(tid, f'{sid}: every choice has a condition: the player could be stuck')
        spoken = kind in SPOKEN_KINDS
        if spoken:
            line(tid, f'{sid} text', s.get('text'), SPOKEN_TOKENS, SPOKEN_MAX)
        else:
            line(tid, f'{sid} text', s.get('text'), READ_TOKENS, READ_MAX)
        line(tid, f'{sid} line', s.get('line'), READ_TOKENS, PLAYER_MAX)
        line(tid, f'{sid} log', s.get('log'), READ_TOKENS | {'PERSON', 'HERO'}, READ_MAX)
        forward = [c for c in choices if c.get('go') or c.get('end')]
        if sid == 'start':
            ways = len(forward)
        for c in choices:
            cid = f"{sid}/{c.get('id')}"
            if not c.get('text') or not c.get('say'):
                bad(tid, f'{cid}: needs text and say')
            line(tid, f'{cid} text', c.get('text'), READ_TOKENS, PLAYER_MAX)
            line(tid, f'{cid} say', c.get('say'), SPOKEN_TOKENS if spoken else READ_TOKENS, SPOKEN_MAX)
            line(tid, f'{cid} log', c.get('log'), READ_TOKENS | {'PERSON', 'HERO'}, READ_MAX)
            line(tid, f'{cid} fact', c.get('fact'), READ_TOKENS, READ_MAX)
            if c.get('go') and c.get('end'):
                bad(tid, f'{cid}: both go and end')
            if c.get('go'):
                nxt.add(c.get('go'))
            if c.get('end'):
                outcomes.add(c.get('end'))
            if not c.get('go') and not c.get('end') and sid != 'start':
                bad(tid, f'{cid}: says no anywhere but the start: the run would stick')
            for k, v in c.attrib.items():
                if k in PLAIN:
                    continue
                key = base(k)
                if land and key == 'pencil':
                    shows = True
                    if v not in LEADS:
                        bad(tid, f'{cid}: pencil {v}')
                    elif v != 'robbery' and not any(x.startswith(f'near:{v}:') for x in (c.get('if') or '').split(',')):
                        bad(tid, f'{cid}: pencils a {v} without near:{v}:metres: there may be none')
                    continue
                if key not in EFFECTS:
                    bad(tid, f'{cid}: unknown effect {k}')
                    continue
                if key in SHOWS:
                    shows = True
                if key in CHANGES_PLACE:
                    changes = True
                if key == 'gold':
                    quiet = False
                f = v.split(':')
                if key in ('gold', 'morale', 'renown', 'crime', 'reveal', 'troop') and not number(v):
                    bad(tid, f'{cid}: {k}={v}')
                if key in ('item', 'xp', 'trait', 'relation', 'hearth', 'prosperity', 'security', 'loyalty') and (len(f) != 2 or not number(f[1])):
                    bad(tid, f'{cid}: {k}={v}')
                if key == 'item' and items is not None and f[0] not in items:
                    bad(tid, f'{cid}: no item {f[0]} in the game')
                if key == 'trait' and f[0] not in TRAITS:
                    bad(tid, f'{cid}: trait {f[0]}')
                if key == 'xp' and f[0] not in SKILLS:
                    bad(tid, f'{cid}: skill {f[0]}')
                if key == 'relation' and f[0] not in PLACES | {'hero'}:
                    bad(tid, f'{cid}: relation {f[0]}')
                if key == 'relation' and f[0] == 'hero' and kind != 'hero':
                    bad(tid, f'{cid}: relation hero outside a hero stage')
                if key == 'hearth' and f[0] not in ON_VILLAGE:
                    bad(tid, f'{cid}: hearth on {f[0]}')
                if key in ('prosperity', 'security', 'loyalty') and f[0] not in ON_TOWN:
                    bad(tid, f'{cid}: {key} on {f[0]}')
            for cond in filter(None, (c.get('if') or '').split(',')):
                f = cond.split(':')
                if land and f[0] in LAND_CONDITIONS:
                    if len(f) != LAND_CONDITIONS[f[0]] or not all(number(x) for x in (f[2:] if f[0] == 'near' else f[1:])) or (f[0] == 'near' and f[1] not in LEADS - {'robbery'}):
                        bad(tid, f'{cid}: condition {cond}')
                    continue
                if f[0] not in ('skill', 'gold', 'item', 'flag'):
                    bad(tid, f'{cid}: condition {cond}')
                if f[0] == 'gold':
                    quiet = False
                if f[0] == 'skill' and (len(f) != 3 or f[1] not in SKILLS or not number(f[2])):
                    bad(tid, f'{cid}: condition {cond}')
                if f[0] == 'item' and items is not None and f[1] not in items:
                    bad(tid, f'{cid}: no item {f[1]} in the game')
    for sid, nxt in edges.items():
        for n in nxt:
            if n not in stages:
                bad(tid, f'{sid}: leads to {n}, which is no stage')
    reach, todo = set(), ['start']
    while todo:
        u = todo.pop()
        if u in reach:
            continue
        reach.add(u)
        todo += [n for n in edges.get(u, ()) if n in stages]
    for sid in stages:
        if sid not in reach:
            bad(tid, f'{sid}: no way to reach it')
    ends = straight | {sid for sid, s in stages.items() if any(c.get('end') for c in s.findall('choice'))}
    for sid, s in stages.items():   # (a lead that may not exist is never the only way on)
        for c in s.findall('choice'):
            to = stages.get(c.get('go') or '')
            if to is not None and to.get('kind') == 'seek' and not any(x.startswith((f"near:{to.get('to')}:", 'robbed:')) for x in (c.get('if') or '').split(',')):
                bad(tid, f"{sid}/{c.get('id')}: leads to seek a {to.get('to')} that may not be there")
    changed = True
    while changed:
        changed = False
        for sid, nxt in edges.items():
            if sid not in ends and nxt & ends and all(n in stages for n in nxt):
                ends.add(sid)
                changed = True
    for sid in reach:
        if sid not in ends:
            bad(tid, f'{sid}: no way on from here to an end')
    if ways < 2:
        bad(tid, f'only {ways} way through from the start')
    if len(outcomes) < 2:
        bad(tid, f'only {len(outcomes)} outcome')
    if not shows:
        bad(tid, 'no result that shows (relation, renown, fact, reveal, crime, a place changed)')
    for lv in t.findall('leave'):
        if lv.get('outcome') not in outcomes:
            bad(tid, f"leave: no outcome {lv.get('outcome')}")
    if prefabs is not None:
        names = [n for lv in t.findall('leave') for n in (lv.get('props') or '').split(',')] + (t.get('props') or '').split(',')
        for n in filter(None, names):
            if n not in prefabs:
                bad(tid, f'no prefab {n} in the game')
    for name, on in (('quiet', quiet), ('culture', t.get('culture')), ('season', t.get('season')), ('war or raid', t.get('war') or t.get('raided')),
                     ('over days', over_days), ('met elsewhere', elsewhere), ('changes a place', changes), ('two forms', forms)):
        if on:
            sorts[name].append(tid)
    print(f"{tid}: find {t.get('find')}, {len(stages)} stages, {ways} ways from the start, {len(forms) + 1} forms, outcomes: {', '.join(sorted(outcomes))}")
for name, tales in sorts.items():
    print(f'{name}: {len(tales)}: {", ".join(tales)}')
for p in problems:
    print('PROBLEM', p)
print(f'{len(ids)} tales, {len(problems)} problems')
sys.exit(1 if problems else 0)
