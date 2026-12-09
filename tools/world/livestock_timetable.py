"""R-145: the farms' beasts' day and season, ported from CalradiaWorldEngine/src/Gameplay/Wildlife/LivestockRules.cs for R-140's
timetable (inspector timetable_<w>@<clock>.tsv). Both read tools/tests/CalradiaWorldEngine.Tests/Fixtures/livestock_timetable.tsv in
their tests and must agree; change one, change the other.

Seasons as CampaignTime.Seasons: 0 spring, 1 summer, 2 autumn, 3 winter. States: In (housed: coop, byre, sty, fold; not shown),
Going (walking out), Out (at the day spot), Coming (walking home). Kinds: hens, geese, cows, pigs (farm rows) and sheep (the
village flock with pasture_flocks_seasons)."""
SPRING, SUMMER, AUTUMN, WINTER = 0, 1, 2, 3
WALK = 1.0          # hours one walk takes
KINDS = ('hens', 'geese', 'cows', 'pigs', 'sheep')
ITEM = {'hens': 'chicken', 'geese': 'goose', 'cows': 'cow', 'pigs': 'hog', 'sheep': 'sheep'}


def day(kind, season):
    """(leave, home) hours, or None when the kind stays in all day this season."""
    winter = season == WINTER
    if kind == 'hens':
        return (7.5, 16.5) if winter else (5.5, 19.5)
    if kind == 'geese':
        return (8.0, 15.5) if winter else (6.5, 18.0)
    if kind == 'cows':
        return None if winter else (6.0, 18.0)
    if kind == 'pigs':
        if winter:
            return None
        return (7.0, 17.0) if season == AUTUMN else (8.0, 16.0)
    if kind == 'sheep':
        if season == SUMMER:
            return (5.0, 18.5)
        if winter:
            return (8.5, 15.0)
        return (5.5, 17.5)
    return None


def _wrap(h):
    if h != h:
        return 0.0
    h = h % 24.0
    return h + 24.0 if h < 0 else h


def at(kind, hour, season):
    d = day(kind, season)
    if d is None:
        return 'In'
    leave, home = d
    h = _wrap(float(hour))
    if h < leave or h >= home + WALK:
        return 'In'
    if h < leave + WALK:
        return 'Going'
    if h < home:
        return 'Out'
    return 'Coming'


def along(kind, hour, season):
    d = day(kind, season)
    if d is None:
        return 0.0
    leave, home = d
    h = _wrap(float(hour))
    s = at(kind, h, season)
    if s == 'Going':
        return min(max((h - leave) / WALK, 0.0), 1.0)
    if s == 'Out':
        return 1.0
    if s == 'Coming':
        return 1.0 - min(max((h - home) / WALK, 0.0), 1.0)
    return 0.0


def predict(row, hour, season):
    """Where a native_livestock row's beasts are at a clock: (state, x, y, z) along the straight drove from night to day spot, or
    (In, None, None, None) when housed (not shown). For R-140's timetable: kind, count and the spot it holds."""
    s = at(row['kind'], hour, season)
    if s == 'In':
        return s, None, None, None
    a = along(row['kind'], hour, season)
    n, d = row['night'], row['day']
    return s, n[0] + (d[0] - n[0]) * a, n[1] + (d[1] - n[1]) * a, n[2] + (d[2] - n[2]) * a
