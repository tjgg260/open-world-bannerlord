"""Offline test of build_cache.prune (R-faster-builds): the newest full build's entries outlive the window builds after it.
    python -I tools/world/tests/test_build_cache_prune.py"""
import os
import shutil
import sys
import tempfile

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import build_cache  # noqa: E402

TMP = tempfile.mkdtemp(prefix='bc_prune_')
build_cache.ROOT = TMP


def build(stamp, keys):
    """One build's use of stage 's': stores its new keys, writes its used list, prunes (Stage.report's order)."""
    st = build_cache.Stage('s', code='c')
    for k in keys:
        key = st.key(k)
        if st.get(key) is None:
            st.put(key, k)
    build_cache._STAMP = stamp
    st.report(log=lambda *_: None)
    return st


def present(keys):
    st = build_cache.Stage('s', code='c')
    return [k for k in keys if os.path.exists(st._path(st.key(k)))]


def main():
    full = [f'node{i}' for i in range(100)]
    build('20261101000000_1', full)                               # a whole-map build
    for n in range(5):                                            # then five window builds of 10 nodes each
        build(f'2026110{2 + n}000000_1', [f'win{n}_{i}' for i in range(10)])
    assert present(full) == full, 'the full build was pruned by the window builds'
    assert present([f'win0_{i}' for i in range(10)]) == [], 'a window build older than the last 3 was kept'
    assert present([f'win4_{i}' for i in range(10)]) == [f'win4_{i}' for i in range(10)]
    lists = sorted(f for f in os.listdir(os.path.join(TMP, 's')) if f.startswith('used_'))
    assert len(lists) == 4 and lists[0] == 'used_20261101000000_1.txt', lists     # the full one and the last 3
    # A second full build (most of the map again, a few nodes changed) takes over; the first full build's own entries go
    # once three newer builds are kept.
    full2 = full[:90] + [f'new{i}' for i in range(10)]
    st = build('20261110000000_1', full2)
    assert st.hits == 90, st.hits
    for n in range(3):
        build(f'2026111{1 + n}000000_1', [f'w2_{n}_{i}' for i in range(10)])
    assert present(full2) == full2
    assert present(full[90:]) == [], 'the older full build\'s own entries were kept'
    print('test_build_cache_prune: PASS')


if __name__ == '__main__':
    try:
        main()
    finally:
        shutil.rmtree(TMP, ignore_errors=True)
