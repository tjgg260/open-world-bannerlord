r"""The fast preview (the coordinator 2026-11-05, with the oddity gate): the builder run to --stop-after-water (~16 of ~50 min) with
every write under the game's Modules folder sent to a scratch folder instead, then the oddity gate's checks that the log by then
can answer. Nothing of any module is written: the world the game reads stays the last full build (build 70's crash had left
CWEShadow mixed).

  python -I -u preview_build.py <out dir> <build_native_scene args...>        (cwd tools/world; the wrapper's builder args)

How the writes are kept out of Modules\:
- open() / io.open() (Python and numpy.save, PIL, pickle through it): a write mode on a path under Modules\ opens
  <out>\<the path below Modules\> instead; later reads of that path (and os.path.exists / isfile / getsize / getmtime) follow
  it there, so the builder reads back what it wrote this run. os.makedirs / os.mkdir under Modules\ make the folder under <out>.
- An audit hook (sys.addaudithook: can't be removed, sees C-level opens such as ndarray.tofile too) raises PermissionError on any
  write-mode open, rename / replace, remove, rmdir, mkdir, copy, move, truncate, chmod, utime or link that still names Modules\,
  and on any subprocess or spawn (a worker would write outside this process). So a write the redirection misses stops the
  preview loudly; it never lands. The run ends with the list of redirected files.
Checks: oddity_gate.py <out> <scene> --logs <out> --preview.

The plan (R-132 M5, inspect before the build; the builder's --stop-after-plan):

  python -I -u preview_build.py <out dir> --plan [--stream "--shell-keeps|--shell-mesh-cap=60"] [--field "--dry-grow 48|..."]
         <build_native_scene args...> --stop-after-plan

- The builder stops after the fine heights, the water tables and the settlements' and battle tiles' props bake.
- Then, in this process (a worker would write outside the redirection), the stream packs are cut from the plan's scene
  (stream_settlements.stream_out with the wrapper's --pack --road-stream --tile-stream --water-stream and the --stream flags,
  the module's old pieces left alone), and the water field is made (water_field.py <module> <world> --build-log <the plan's log>
  --out <out dir> and the --field flags) when --field is given.
- <out dir> is then the world as proposed: wi.py's --overlay. plan_manifest.tsv lists every file written (its stage and sha1),
  deleted, and every input read outside Modules and <out> (size and mtime: wi.py pass hashes them); plan_build.log is this run's log."""
import builtins, io, os, sys, time

MODULES = os.path.normcase(os.path.abspath(r'C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord\Modules'))
OUT = os.path.abspath(sys.argv[1])
_rest = sys.argv[2:]
PLAN, STREAM_FLAGS, FIELD_FLAGS = False, [], None
while _rest and _rest[0] in ('--plan', '--stream', '--field'):
    o = _rest.pop(0)
    if o == '--plan':
        PLAN = True
    elif o == '--stream':
        STREAM_FLAGS = [x for x in _rest.pop(0).split('|') if x]
    else:
        FIELD_FLAGS = [x for x in _rest.pop(0).split('|') if x]
STAGE = ['builder']
_reads = {}          # input path (outside Modules and OUT) -> the stage that first read it
_written = {}        # out path -> the stage that wrote it last
_mreads = {}         # module path read before (or without) this run writing it -> (stage, path): the last build's files the plan used
# Disk (the coordinator 2026-11-05, C: at 0 MB): no preview under 15 GB free on the drive its scratch is on.
import shutil as _shutil
_free = _shutil.disk_usage(os.path.splitdrive(OUT)[0] + os.sep).free / 2 ** 20
_min_free = float(os.environ.get('CWE_PREVIEW_MIN_FREE_MB', 15000))   # (test_preview_plan.py's stand-ins write a few KB: it sets 100)
if _free < _min_free:
    print(f'preview: only {_free:.0f} MB free on {os.path.splitdrive(OUT)[0]} (under {_min_free / 1000:.0f} GB): not starting', flush=True)
    sys.exit(2)
os.makedirs(OUT, exist_ok=True)
sys.argv = ['build_native_scene.py'] + _rest
# The world as proposed: the redirected writes sit under <out>/<the module's folder name> (wi.py --overlay).
OVERLAY = os.path.join(OUT, os.path.relpath(os.path.abspath(sys.argv[1]), MODULES).split(os.sep)[0]) if len(sys.argv) > 1 else OUT
if PLAN and '--stop-after-plan' not in sys.argv:
    print('preview: --plan needs the builder\'s --stop-after-plan', flush=True)
    sys.exit(2)
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
_moved = {}          # normcased Modules path -> the out path it was written to
_opened = []
_real_open, _real_io_open = builtins.open, io.open
_real_exists, _real_isfile, _real_getsize, _real_getmtime = os.path.exists, os.path.isfile, os.path.getsize, os.path.getmtime
_real_makedirs, _real_mkdir = os.makedirs, os.mkdir
_real_remove, _real_unlink, _real_replace, _real_rename = os.remove, os.unlink, os.replace, os.rename
_deleted = set()     # normcased Modules paths the builder deleted this run (virtually: the module's file stays)
WRITE_FLAGS = os.O_WRONLY | os.O_RDWR | os.O_APPEND | os.O_CREAT | os.O_TRUNC


def _under(p):
    try:
        return os.path.normcase(os.path.abspath(os.fsdecode(p))).startswith(MODULES + os.sep)
    except (TypeError, ValueError):
        return False


def _target(p):
    # (The redirected copy keeps the builder's own case: a normcased one turned the plan's packs into town_v7_port.pack, which the
    # resolver then names as another settlement than native_props' town_V7_port -- vc11 dry run 7. relpath compares case-blind.)
    return os.path.join(OUT, os.path.relpath(os.path.abspath(os.fsdecode(p)), MODULES))


def _key(p):
    return os.path.normcase(os.path.abspath(os.fsdecode(p)))


def _open(file, mode='r', *a, **k):
    if isinstance(file, (str, bytes, os.PathLike)) and _under(file):
        key = _key(file)
        if key in _deleted and not any(c in mode for c in 'wax+'):
            raise FileNotFoundError(2, 'No such file or directory (deleted earlier in this preview)', os.fsdecode(file))
        if any(c in mode for c in 'wax+'):
            was_deleted = key in _deleted      # (read before the discard: an append to a file deleted this run starts empty --
            _deleted.discard(key)              # the plan's packs began from the module's own and held every piece twice, dry run 8)
            t = _target(file)
            _real_makedirs(os.path.dirname(t), exist_ok=True)
            if key not in _moved and not was_deleted and ('a' in mode or ('+' in mode and 'w' not in mode)):
                # append / read-write: start from the module's own copy
                if _real_exists(key) and not _real_exists(t):
                    with _real_open(key, 'rb') as s, _real_open(t, 'wb') as d:
                        d.write(s.read())
            _moved[key] = t
            _opened.append(t)
            # (the manifest's path keeps the builder's own case: the redirected copy's path is normcased, and claims.tsv's are not)
            _written[t] = (STAGE[0], os.path.relpath(os.path.abspath(os.fsdecode(file)), os.path.abspath(sys.argv[1])))
            file = t
        elif key in _moved:
            file = _moved[key]
        elif PLAN and key not in _mreads:
            _mreads[key] = (STAGE[0], os.path.abspath(os.fsdecode(file)))   # a module file this run did not write: the last build's
    elif PLAN and isinstance(file, (str, bytes, os.PathLike)):
        p = os.path.normcase(os.path.abspath(os.fsdecode(file)))
        if any(c in mode for c in 'wax+'):
            if p.startswith(os.path.normcase(OVERLAY) + os.sep):      # a stage writing into the overlay itself (the water field's --out)
                _written[p] = (STAGE[0], os.path.relpath(os.path.abspath(os.fsdecode(file)), OVERLAY))
        elif not p.startswith(os.path.normcase(OUT) + os.sep) and p not in _reads:
            _reads[p] = STAGE[0]
    return _real_open(file, mode, *a, **k)


def _follow(real, gone=None):
    def f(p, *a, **k):
        if isinstance(p, (str, bytes, os.PathLike)) and _under(p):
            key = _key(p)
            if key in _deleted:
                if gone is not None:
                    return gone
                raise FileNotFoundError(2, 'No such file or directory (deleted earlier in this preview)', os.fsdecode(p))
            if key in _moved:
                p = _moved[key]
        return real(p, *a, **k)
    return f


def _remove(p, *a, **k):
    # A delete under Modules: the redirected copy goes; the module's own file stays and reads as gone for the rest of the run.
    if isinstance(p, (str, bytes, os.PathLike)) and _under(p):
        key = _key(p)
        if key in _deleted or (key not in _moved and not _real_exists(key)):
            raise FileNotFoundError(2, 'No such file or directory', os.fsdecode(p))
        if key in _moved:
            _real_remove(_moved.pop(key))
        _deleted.add(key)
        _removed.append(key)
        return None
    return _real_remove(p, *a, **k)


def _rename(real):
    # A rename / replace with either end under Modules: the content lands at the destination's redirected path, the source reads
    # as gone; nothing under Modules is touched.
    def f(src, dst, *a, **k):
        if not ((isinstance(src, (str, bytes, os.PathLike)) and _under(src)) or (isinstance(dst, (str, bytes, os.PathLike)) and _under(dst))):
            return real(src, dst, *a, **k)
        with _open(src, 'rb') as fs, _open(dst, 'wb') as fd:
            fd.write(fs.read())
        if _under(src):
            _remove(src)
        else:
            _real_remove(src)
        return None
    return f


_removed = []


def _makedirs(p, *a, **k):
    # (Under Modules: always the redirected folder, never an error for the module's own: a folder rmtree'd earlier in this
    # preview still stands in the module, and the builder makes it again with no exist_ok -- fine_heights.write, M5's plan.)
    if _under(p):
        return _real_makedirs(_target(p), exist_ok=True)
    return _real_makedirs(p, *a, **k)


_real_rmtree = _shutil.rmtree


def _rmtree(p, *a, **k):
    """shutil.rmtree under Modules, kept virtual: the redirected copies inside go, and every module file inside reads as gone for the
    rest of the run (as _remove does for one file); nothing of the module is touched (fine_heights.write clears its folder first)."""
    if not (isinstance(p, (str, bytes, os.PathLike)) and _under(p)):
        return _real_rmtree(p, *a, **k)
    real, t = _key(p), _target(p)
    for d in (real, t):
        for root, _dirs, files in os.walk(d):
            for f in files:
                q = os.path.join(root, f)
                key = _key(os.path.join(real, os.path.relpath(q, d)))
                if key in _moved:
                    m = _moved.pop(key)
                    if _real_exists(m):
                        _real_remove(m)
                    _written.pop(m, None)
                if key not in _deleted and _real_exists(key):
                    _deleted.add(key)
                    _removed.append(key)
    for root, _dirs, files in os.walk(t):
        for f in files:
            _written.pop(os.path.join(root, f), None)
            _real_remove(os.path.join(root, f))
    return None


def _mkdir(p, *a, **k):
    if _under(p):
        return _real_makedirs(_target(p), exist_ok=True)
    return _real_mkdir(p, *a, **k)


builtins.open = io.open = _open
os.path.exists, os.path.isfile, os.path.getsize, os.path.getmtime = (_follow(_real_exists, False), _follow(_real_isfile, False),
                                                                      _follow(_real_getsize), _follow(_real_getmtime))
os.remove = os.unlink = _remove
os.replace, os.rename = _rename(_real_replace), _rename(_real_rename)
os.makedirs, os.mkdir = _makedirs, _mkdir
_shutil.rmtree = _rmtree

PATH_EVENTS = {'os.rename', 'os.replace', 'os.remove', 'os.rmdir', 'os.mkdir', 'os.truncate', 'os.chmod', 'os.utime', 'os.link',
               'os.symlink', 'shutil.copyfile', 'shutil.copymode', 'shutil.copystat', 'shutil.copytree', 'shutil.move', 'shutil.rmtree'}
SPAWN_EVENTS = {'subprocess.Popen', 'os.system', 'os.startfile', 'os.spawn', 'os.posix_spawn', 'os.exec', '_winapi.CreateProcess'}


def _audit(event, args):
    if event == 'open':
        path, mode, flags = (list(args) + [None, None, None])[:3]
        if path is None or isinstance(path, int):
            return
        w = (isinstance(mode, str) and any(c in mode for c in 'wax+')) or (isinstance(flags, int) and flags & WRITE_FLAGS)
        if w and _under(path):
            raise PermissionError(f'preview: a write under Modules was not redirected: {path} ({mode or flags})')
    elif event in PATH_EVENTS:
        for p in args:
            if isinstance(p, (str, bytes, os.PathLike)) and _under(p):
                raise PermissionError(f'preview: {event} under Modules: {p}')
    elif event in SPAWN_EVENTS:
        raise PermissionError(f'preview: {event} refused (a worker process would write outside the redirection)')


class _Tee:
    """The plan's log: everything printed also goes to <out>\\plan_build.log (the water field reads the builder's log)."""

    def __init__(self, a, path):
        self.a, self.f = a, _real_open(path, 'w', encoding='utf-8')

    def write(self, s):
        self.a.write(s)
        self.f.write(s)
        return len(s)

    def flush(self):
        self.a.flush()
        self.f.flush()


def _stage(name, fn):
    STAGE[0] = name
    t = time.time()
    print(f'plan: {name} ...', flush=True)
    fn()
    print(f'plan: {name} done in {time.time() - t:.0f} s', flush=True)


def _stream():
    import stream_settlements as ss
    ss.PLAN[0] = True
    mod, scene = sys.argv[1], sys.argv[2]
    path = os.path.join(mod, 'SceneObj', scene, 'scene.xscene')
    text = open(path + '.baked', encoding='utf-8').read()      # the plan's own (plan_stop wrote both)
    flags = set(STREAM_FLAGS)
    out = ss.stream_out(text, scene, mod, 12, pack=True, roads=True, tiles=True, water=True, shell_keeps='--shell-keeps' in flags,
                        shell_mesh_cap=next((int(x.split('=', 1)[1]) for x in STREAM_FLAGS if x.startswith('--shell-mesh-cap=')), 0))
    with open(path, 'w', encoding='utf-8', newline='') as fh:
        fh.write(out)


def _field():
    import water_field
    mod, scene = sys.argv[1], sys.argv[2]
    keep = sys.argv
    sys.argv = ['water_field.py', mod, scene, '--build-log', os.path.join(OUT, 'plan_build.log'), '--out', OVERLAY] + FIELD_FLAGS
    try:
        water_field.main()
    except SystemExit as e:
        if e.code not in (0, None):
            print(f'plan: water_field exited {e.code} (its gates: see above)', flush=True)
    finally:
        sys.argv = keep


_copied = []


def _complete():
    """The overlay made a whole world: every file of the module's world (inspector/contract.world_files) the plan neither wrote nor
    deleted is copied in, as the last build left it, so every reader can take the overlay as the world (vc11's dry run 6: wi kit read
    native_scene_map from the overlay). Plain reads of the module and writes to the overlay: nothing under Modules is touched."""
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), 'inspector'))
    import contract
    mod, scene = sys.argv[1], sys.argv[2]
    have = {os.path.normcase(rel) for _st, rel in _written.values()}
    n = 0
    if not os.path.isdir(mod):
        print('plan: no module folder to complete the overlay from (a new world): the overlay holds only the plan', flush=True)
        return
    for rel in contract.world_files(mod, scene):
        src = os.path.join(mod, rel)
        key = _key(src)
        # A deleted file stays gone, but for the stream packs: the stream cut clears them all and remakes only the groups the plan's
        # scene holds, so the others (battle tiles, roads, countryside) are the last build's, as the rest the plan does not make.
        packs_ = rel.replace(os.sep, '/').startswith(f'StreamPacks/{scene}/')
        if os.path.normcase(os.path.normpath(rel)) in have or (key in _deleted and not packs_) or key in _moved or not _real_isfile(src):
            continue
        dst = os.path.join(OVERLAY, rel)
        _real_makedirs(os.path.dirname(dst), exist_ok=True)
        with _real_open(src, 'rb') as s, _real_open(dst, 'wb') as d:
            for b in iter(lambda: s.read(1 << 22), b''):
                d.write(b)
        _copied.append(rel)
        n += os.path.getsize(dst)
    print(f'plan: the overlay completed with {len(_copied)} files of the last build ({n / 2 ** 20:.0f} MB) the plan did not make', flush=True)


def _manifest():
    """plan_manifest.tsv: what the plan wrote (stage, path under <out>, bytes, sha1), what it deleted, what it read outside Modules
    and <out> (stage, path, bytes, mtime): wi.py plan / ab / pass read it."""
    import hashlib
    rows = []
    for t, (st, rel) in sorted(_written.items()):
        if not _real_exists(t) or os.path.isdir(t):
            continue
        h = hashlib.sha1()
        with _real_open(t, 'rb') as f:
            for b in iter(lambda: f.read(1 << 22), b''):
                h.update(b)
        rows.append(f'write\t{st}\t{rel}\t{os.path.getsize(t)}\t{h.hexdigest()}')
    for k in sorted(set(_removed)):
        if k in _moved:
            continue                    # deleted, then written again: a write
        rows.append(f'delete\t-\t{os.path.relpath(k, MODULES).split(os.sep, 1)[-1]}\t0\t-')
    for k, (st, p) in sorted(_mreads.items()):
        if _real_exists(k) and not os.path.isdir(k):
            rel = os.path.relpath(p, os.path.abspath(sys.argv[1]))
            rows.append(f'mread\t{st}\t{rel}\t{_real_getsize(k)}\t{int(_real_getmtime(k))}')   # (the module's own file, not a later copy)
    for rel in sorted(_copied):
        rows.append(f'copy\t-\t{rel}\t0\t-')         # the last build's, copied in to complete the overlay: not the plan's
    for p, st in sorted(_reads.items()):
        if _real_exists(p) and not os.path.isdir(p):
            rows.append(f'read\t{st}\t{p}\t{os.path.getsize(p)}\t{int(os.path.getmtime(p))}')
    with _real_open(os.path.join(OUT, 'plan_manifest.tsv'), 'w', encoding='utf-8', newline='') as f:
        f.write('# what\tstage\tpath\tbytes\tsha1 or mtime (R-132 M5, preview_build.py --plan; write paths are under the module)\n')
        f.write('# module\t' + os.path.abspath(sys.argv[1]) + '\n# overlay\t' + OVERLAY + '\n# world\t' + sys.argv[2] + '\n# args\t' + ' '.join(_rest) + '\n')
        f.write(''.join(r + '\n' for r in rows))
    print(f'plan: manifest {sum(1 for r in rows if r.startswith("write"))} written, {len(_reads)} inputs read', flush=True)


if PLAN:
    sys.stdout = _Tee(sys.stdout, os.path.join(OUT, 'plan_build.log'))
sys.addaudithook(_audit)
t0 = time.time()
print(f'preview: writes under {MODULES} go to {OUT}', flush=True)
import build_native_scene  # noqa: E402
try:
    build_native_scene.main()
    if PLAN:
        _stage('stream', _stream)
        if FIELD_FLAGS is not None:
            _stage('field', _field)
        _stage('complete', _complete)
finally:
    if PLAN:
        _manifest()
    print(f'preview: {len(set(_opened))} files written to {OUT} instead of Modules ({time.time() - t0:.0f} s): '
          + ', '.join(sorted({os.path.relpath(p, OUT) for p in _opened})[:40]), flush=True)
    if _removed:
        print(f'preview: {len(_removed)} deletes under Modules kept virtual (the files stay): '
              + ', '.join(sorted({os.path.relpath(p, MODULES) for p in _removed})[:20]), flush=True)
