"""Incremental world builds (World Architecture v2 part 5): per-settlement (and per-node) products kept under a content
hash of everything they read, so a build redoes only what changed -- a small fix no longer rebuilds 568 settlements.

A Stage is one kind of product (a settlement's navmesh contribution, its baked props, its siege layer ...). Its key is
digest(the stage's code, the product's inputs); the value is any picklable object, one file per key under
.cache/incremental/<stage>/ (.cache is the builder's cache junction outside the worktrees). Inputs go through digest()
exactly (float repr, array bytes with dtype and shape): a key never matches inputs that differ.

  stage = build_cache.Stage('settlement_nav', code=build_cache.code_of('settlement_nav.py', fn=bake_one))
  key = stage.key(t.id, placement, window_heights, ...)
  got = stage.get(key)
  if got is None:
      got = compute(); stage.put(key, got)
  ...
  stage.report()      # "settlement_nav: 567 reused, 1 built" -- printed by the builder and checked by the tests

CWE_BUILD_CACHE=off in the environment (or set_enabled(False)) builds everything and stores nothing: the A/B for
byte-identical worlds. Each build lists the keys it used per stage (used_<stamp>.txt); prune() deletes entries no
build among the last KEEP_BUILDS used, nor the newest full build (a whole map's products outlive a few window builds).
"""
import hashlib
import inspect
import os
import pickle
import shutil
import time
import zlib

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
# CWE_BUILD_CACHE_ROOT (S5 11-26): a store of its own for test builds (the --paint-node-keys byte-compare), so they neither
# read nor prune the shared one's products (prune keeps the last KEEP_BUILDS builds)
ROOT = os.environ.get('CWE_BUILD_CACHE_ROOT') or os.path.join(HERE, '.cache', 'incremental')
KEEP_BUILDS = 3
_ENABLED = [os.environ.get('CWE_BUILD_CACHE', 'on').lower() not in ('off', '0', 'no')]
_STAMP = time.strftime('%Y%m%d%H%M%S') + f'_{os.getpid()}'


def set_enabled(on):
    _ENABLED[0] = bool(on)


def enabled():
    return _ENABLED[0]


def _feed(h, x):
    """Canonical bytes of x into hash h (type-tagged, so 1, 1.0, '1' and (1,) all differ)."""
    if x is None:
        h.update(b'N')
    elif isinstance(x, (bool, np.bool_)):
        h.update(b'B1' if x else b'B0')
    elif isinstance(x, (int, np.integer)):
        h.update(b'I' + str(int(x)).encode() + b';')
    elif isinstance(x, (float, np.floating)):
        h.update(b'F' + repr(float(x)).encode() + b';')
    elif isinstance(x, str):
        b = x.encode('utf-8')
        h.update(b'S' + str(len(b)).encode() + b':' + b)
    elif isinstance(x, (bytes, bytearray, memoryview)):
        b = bytes(x)
        h.update(b'Y' + str(len(b)).encode() + b':' + b)
    elif isinstance(x, np.ndarray):
        a = np.ascontiguousarray(x)
        h.update(b'A' + a.dtype.str.encode() + repr(a.shape).encode() + b':')
        h.update(a.view(np.uint8).reshape(-1) if a.size else b'')
    elif isinstance(x, (tuple, list)):
        h.update(b'T' + str(len(x)).encode() + b'(')
        for v in x:
            _feed(h, v)
        h.update(b')')
    elif isinstance(x, dict):
        items = sorted(x.items(), key=lambda kv: repr(kv[0]))
        h.update(b'D' + str(len(items)).encode() + b'{')
        for k, v in items:
            _feed(h, k)
            _feed(h, v)
        h.update(b'}')
    elif isinstance(x, (set, frozenset)):
        h.update(b'E' + str(len(x)).encode() + b'{')
        for v in sorted(x, key=repr):
            _feed(h, v)
        h.update(b'}')
    else:
        raise TypeError(f'build_cache: no canonical form for {type(x).__name__} (pass its inputs instead)')


def digest(*parts):
    h = hashlib.sha1()
    _feed(h, parts)
    return h.hexdigest()


_FILES = {}


def file_bytes_digest(path):
    """Content hash of a file (memoised per process by size and mtime)."""
    try:
        st = os.stat(path)
    except OSError:
        return None
    k = (path, st.st_size, st.st_mtime_ns)
    if k not in _FILES:
        h = hashlib.sha1()
        with open(path, 'rb') as fh:
            for blk in iter(lambda: fh.read(1 << 22), b''):
                h.update(blk)
        _FILES[k] = h.hexdigest()
    return _FILES[k]


def code_of(*files, fn=()):
    """The code a stage runs: whole source files (names relative to tools/world, or paths) and single functions
    (fn: functions or a tuple of them -- for a stage living in a big module, so unrelated edits there keep the cache)."""
    parts = []
    for f in files:
        p = f if os.path.isabs(f) else os.path.join(HERE, f)
        parts.append((os.path.basename(p), file_bytes_digest(p)))
    for g in (fn if isinstance(fn, (tuple, list)) else (fn,)):
        parts.append((g.__qualname__, inspect.getsource(g)))
    return digest(*parts)


def light_attrs(obj, skip=()):
    """An object's plain attributes (numbers, strings, arrays, containers of them) as a sorted dict, for a key: what
    a settlement carries after placement. Attributes of other types, and those named in skip, are left out."""
    out = {}
    for k, v in sorted(vars(obj).items()):
        if k in skip:
            continue
        try:
            digest(v)
        except TypeError:
            continue
        out[k] = v
    return out


class Stage:
    def __init__(self, name, code, compress=False):
        self.name, self.code, self.compress = name, code, compress
        self.dir = os.path.join(ROOT, name)
        self.hits = self.misses = 0
        self.used = []
        self.built = []   # what was rebuilt (labels given to put)

    def key(self, *parts):
        return digest(self.name, self.code, *parts)

    def _path(self, key):
        return os.path.join(self.dir, key[:2], key + '.pkl')

    def get(self, key):
        self.used.append(key)
        if not _ENABLED[0]:
            self.misses += 1
            return None
        p = self._path(key)
        try:
            with open(p, 'rb') as fh:
                raw = fh.read()
            v = pickle.loads(zlib.decompress(raw[1:]) if raw[:1] == b'Z' else raw[1:] if raw[:1] == b'P' else raw)
        except (OSError, EOFError, pickle.UnpicklingError, AttributeError, ImportError, zlib.error):
            self.misses += 1
            return None
        self.hits += 1
        return v

    def put(self, key, value, label=None):
        if label is not None:
            self.built.append(label)
        if not _ENABLED[0]:
            return
        p = self._path(key)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        tmp = p + f'.{os.getpid()}.tmp'
        raw = pickle.dumps(value, protocol=pickle.HIGHEST_PROTOCOL)
        with open(tmp, 'wb') as fh:
            fh.write(b'Z' + zlib.compress(raw, 1) if self.compress else b'P' + raw)
        os.replace(tmp, p)

    def report(self, log=print):
        b = ''
        if self.built and len(self.built) <= 12:
            b = ' (' + ', '.join(map(str, self.built)) + ')'
        log(f'build cache {self.name}: {self.hits} reused, {self.misses} built{b}' + ('' if _ENABLED[0] else ' [cache off]'))
        if _ENABLED[0] and self.used:
            os.makedirs(self.dir, exist_ok=True)
            with open(os.path.join(self.dir, f'used_{_STAMP}.txt'), 'w', encoding='utf-8') as fh:
                fh.write('\n'.join(self.used) + '\n')
            prune(self.name)


def _kept_lists(d, lists, keep):
    """The used lists whose entries stay: the last `keep` builds', and the newest FULL build's (a list with at least
    FULL_SHARE of the most keys any list holds). The cache is shared by every lane's builds: a whole-map build's products
    (~3.7 GB, ~70 min to remake) were pruned by the next three 36-node window builds, and the next full build ran cold."""
    sizes = {}
    for f in lists:
        with open(os.path.join(d, f), encoding='utf-8') as fh:
            sizes[f] = sum(1 for l in fh if l.strip())
    out = set(lists[-keep:])
    top = max(sizes.values(), default=0)
    full = [f for f in lists if top and sizes[f] >= FULL_SHARE * top]
    if full:
        out.add(full[-1])
    return out


FULL_SHARE = 0.5


def prune(name, keep=KEEP_BUILDS):
    """Deletes a stage's entries that none of its kept builds used (_kept_lists: the last `keep`, and the newest full one)."""
    d = os.path.join(ROOT, name)
    lists = sorted(f for f in os.listdir(d) if f.startswith('used_'))
    if len(lists) <= keep:
        return 0
    kept = _kept_lists(d, lists, keep)
    live = set()
    for f in kept:
        with open(os.path.join(d, f), encoding='utf-8') as fh:
            live.update(l.strip() for l in fh if l.strip())
    gone = 0
    for sub in os.listdir(d):
        sp = os.path.join(d, sub)
        if not os.path.isdir(sp):
            continue
        for f in os.listdir(sp):
            if f.endswith('.pkl') and f[:-4] not in live:
                os.remove(os.path.join(sp, f))
                gone += 1
            elif f.endswith('.d') and f[:-2] not in live:     # an entry's files kept beside it (ground_plates)
                shutil.rmtree(os.path.join(sp, f), ignore_errors=True)
    for f in lists:
        if f not in kept:
            os.remove(os.path.join(d, f))
    return gone


class Timer:
    """Wall time per builder stage: lap(name) prints '[time] name: N s'; summary() the table."""

    def __init__(self, log=print):
        self.t0 = self.t = time.time()
        self.laps = []
        self.log = log

    def lap(self, name):
        now = time.time()
        self.laps.append((name, now - self.t))
        self.log(f'[time] {name}: {now - self.t:.1f} s')
        self.t = now

    def summary(self):
        self.log(f'[time] total {time.time() - self.t0:.0f} s: ' + ', '.join(f'{n} {s:.0f}' for n, s in self.laps if s >= 1.0))
