"""The inspector's name lists as data (R-132 M2; kinds.tsv beside this file). rx(kind) is one regex for the whole list (the rules'
old constants); label(kind, name) says which row matched (or None), so a rule counts its exemptions per row; rows(kind) lists
them for the report."""
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
TAB = chr(9)
PATH = os.path.join(HERE, 'kinds.tsv')
_ROWS = {}


def load(path=PATH):
    rows = {}
    for l in open(path, encoding='utf-8').read().splitlines():
        if not l.strip() or l.startswith('#'):
            continue
        f = (l.split(TAB) + [''] * 4)[:4]
        rows.setdefault(f[0], []).append(dict(label=f[1], rx=re.compile(f[2], re.I), src=f[2], why=f[3]))
    return rows


def rows(kind):
    if not _ROWS:
        _ROWS.update(load())
    if kind not in _ROWS:
        raise KeyError(f'kinds.tsv has no kind {kind!r}')
    return _ROWS[kind]


def rx(kind):
    """One regex for every row of kind, in order."""
    return re.compile('|'.join(f'(?:{r["src"]})' for r in rows(kind)), re.I)


def label(kind, name):
    """The label of the first row of kind that matches name, or None."""
    for r in rows(kind):
        if r['rx'].search(name):
            return r['label']
    return None


def why(kind, lab):
    return next((r['why'] for r in rows(kind) if r['label'] == lab), '')
