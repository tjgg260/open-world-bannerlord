"""ground_plates.bake_all with the settlements baked side by side in worker processes (build 43, 2026-10-25: one
process drew ~2.2 s a 1024 px plate, ~4 h for every settlement while it held the build lock).

The same build-cache stage, keys and hard-linked image folders as ground_plates.bake_all, and ground_plates.py itself is
not touched: entries an earlier serial run cached stay valid and are only re-linked. Misses go to a pool of WORKERS
processes (fewer when RAM is short: each holds one settlement's scene ground and textures, ~0.6 GB); each worker
draws and encodes its settlement's plates (ground_plates.bake, its BC3 encoding on DDS_THREADS threads) and returns the
manifest rows and its log; the main process links the images into the cache, puts the entry and writes the manifest in
the settlements' own order, so the output is the serial run's.
"""
import os
import shutil
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
WORKERS = min(6, max(1, (os.cpu_count() or 4) // 2))   # at most
WORKER_GB = 1.9      # RAM a worker may take (build 48, 568 settlements on 6 workers: 11 GB of workers at the peak, one
                     # worker to 2.1 GB; the 0.6 GB town of 2026-10-25 was the light end)
KEEP_FREE_GB = 5.0   # left for the builder's own growth and the rest of the machine (the wrapper stops at 2.5; build 48
                     # on 6 workers bottomed out at 3.5 GB available)
DDS_THREADS = 2      # per worker (ground_plates.DDS_THREADS is 6 for one process)
# Settlements whose plates cover their WHOLE own ground -- out to its outer edge, easing out over ground_plates.EDGE (the
# ring alone) -- instead of fading out FADE m past the radius (Sargot polish, 2026-10-26: town_V1's own ground runs to
# 268 m, its plates stopped at 232 m, and the 36 m between showed our role palette, 100 % substituted). A town plate is 16
# px/m, as sharp as the inner ones; the cost is the extra plates (town_V1: ~20, ~30 MB). Kept out of ground_plates.py:
# its code is in the stage's key, so editing it would bake every settlement's plates again.
FULL_OWN = frozenset({'town_V1'})
FULL_FADE = 1000.0   # m: the inner fade made negligible (under 1 % at the outer edge), so the ring alone shapes the plates


# Settlements whose grass FLORA layers are the town_blades mask (the battle-stamp pilots' settlements, native_ground's
# blades): the blades stand on the plate's own soil as native's do, so the plate does not ease out under them
# (ground_plates.GRASS_CUT stays for grass TEXTURES, which still convert to the green flora roles). Sargot, 2026-10-27:
# gate_out showed our grass_flat where native has a dirt road (flora_grass 0.48 over native's dirt: the plate at ~45 %).
FLORA_SOIL = frozenset({'town_V1'})


def fade_of(t, default):
    return FULL_FADE if t.id in FULL_OWN else default


def _flora_soil_grass(self, SX, SY):
    """ground_plates.Ground.grass without the flora layers (FLORA_SOIL settlements): the textured layers composited only."""
    import numpy as np
    import ground_plates as gp
    fx, fy = SX / self.sp, SY / self.sp
    g = np.zeros(SX.shape, np.float32)
    for k in self.used:
        w = gp._bilinear(self.W[k], fx, fy)
        g = g * (1 - w) + w * float(self.grassy[k])
    return g


def _available_gb():
    try:
        import ctypes

        class MS(ctypes.Structure):
            _fields_ = [('dwLength', ctypes.c_ulong), ('dwMemoryLoad', ctypes.c_ulong), ('ullTotalPhys', ctypes.c_ulonglong),
                        ('ullAvailPhys', ctypes.c_ulonglong), ('ullTotalPageFile', ctypes.c_ulonglong),
                        ('ullAvailPageFile', ctypes.c_ulonglong), ('ullTotalVirtual', ctypes.c_ulonglong),
                        ('ullAvailVirtual', ctypes.c_ulonglong), ('ullAvailExtendedVirtual', ctypes.c_ulonglong)]
        m = MS()
        m.dwLength = ctypes.sizeof(MS)
        ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(m))
        return m.ullAvailPhys / 1e9
    except Exception:  # noqa: BLE001
        return 8.0


def _init():
    sys.path.insert(0, HERE)
    sys.path.insert(0, os.path.join(HERE, '..', 'navmesh'))


def _shippable(t):
    """A shallow copy of the placed settlement without the attributes that cannot be pickled (a local predicate,
    _siege) -- the plates read none of them."""
    import copy
    import pickle
    c = copy.copy(t)
    for k, v in list(vars(c).items()):
        try:
            pickle.dumps(v, protocol=pickle.HIGHEST_PROTOCOL)
        except Exception:  # noqa: BLE001
            delattr(c, k)
    return c


def _work(job):
    t, M, scene, scene_obj_dirs, tex_roots, px_per_m, use_fine = job[:7]
    import fine_heights
    import ground_plates as gp
    gp.DDS_THREADS = DDS_THREADS
    logs = []
    t0 = time.time()
    fade0, grass0 = gp.FADE, gp.Ground.grass
    gp.FADE = job[7] if len(job) > 7 else fade0      # (FULL_OWN: this job's settlement only; a worker runs one job at a time)
    if t.id in FLORA_SOIL:
        gp.Ground.grass = _flora_soil_grass
    try:
        rows = gp.bake(t, M, scene, scene_obj_dirs, tex_roots, fine=fine_heights.FineGrid(M, scene) if use_fine else None, px_per_m=px_per_m, log=logs.append)
    finally:
        gp.FADE, gp.Ground.grass = fade0, grass0
    return t.id, rows, logs, time.time() - t0, _peak_gb()


def _peak_gb():
    """This process's peak working set (GB), for the pool's per-worker RAM figure (bigmap/profile_build.py's counters)."""
    try:
        import ctypes
        sys.path.insert(0, os.path.join(HERE, 'bigmap'))
        import profile_build as pb
        h = pb.k32.OpenProcess(pb.PROCESS_QUERY_LIMITED_INFORMATION | pb.PROCESS_VM_READ, False, os.getpid())
        c = pb.PROCESS_MEMORY_COUNTERS_EX()
        c.cb = ctypes.sizeof(c)
        ok = pb.psapi.GetProcessMemoryInfo(h, ctypes.byref(c), c.cb)
        pb.k32.CloseHandle(h)
        return c.PeakWorkingSetSize / 1e9 if ok else 0.0
    except Exception:  # noqa: BLE001
        return 0.0


def bake_all(towns, M, scene, scene_obj_dirs, tex_roots, fine=None, px_per_m=None, log=print, workers=None):
    """ground_plates.bake_all, the misses baked in worker processes. fine: the main process's FineGrid (for the cache
    keys; each worker opens its own)."""
    import build_cache
    import ground_plates as gp
    from concurrent.futures import ProcessPoolExecutor, as_completed
    stage = build_cache.Stage('ground_plates', code=build_cache.code_of('ground_plates.py', 'tpac.py', 'ground_layers.py',
                                                                       'map_prototype/bake.py'))
    root = os.path.join(M, f'ground_plates_{scene}')
    if os.path.isdir(root):
        shutil.rmtree(root)
    tex_stamp = [(os.path.basename(f), s, m) for f, s, m in gp.tpac.stamp(tex_roots)]
    t0 = time.time()
    order, got_rows, todo, skipped, failed = [], {}, [], [], []
    for t in towns:
        if not (px_per_m or gp.KIND_PX.get(t.kind)):
            continue
        od = getattr(t, 'outer_dir', None)
        reach = (float(gp.np.max(od)) if od is not None else float(getattr(t, 'outer', t.radius))) + gp.EDGE
        r = reach * 1.5                                          # covers the rotated plate grid's corners
        box = (float(t.world[0]) - r, float(t.world[1]) - r, float(t.world[0]) + r, float(t.world[1]) + r)
        key = stage.key(t.id, t.scene, t.scene_stamp, t.center, float(getattr(t, 'theta', 0.0)), t.world,
                        float(getattr(t, 'outer', t.radius)), float(t.radius), od, float(getattr(t, 'dz', 0.0)),
                        px_per_m or gp.KIND_PX.get(t.kind), gp.PLATE, gp.EDGE, fade_of(t, gp.FADE), tex_stamp, fine.window(box) if fine is not None else None,
                        *(('flora_soil',) if t.id in FLORA_SOIL else ()))   # (only those settlements' keys change)
        order.append(t.id)
        got = stage.get(key)
        out = os.path.join(root, t.id)
        keep = stage._path(key)[:-4] + '.d'
        if got is not None:
            try:
                os.makedirs(out, exist_ok=True)
                for f in got['files']:
                    os.link(os.path.join(keep, f), os.path.join(out, f))
                got_rows[t.id] = got['rows']
                continue
            except OSError:
                shutil.rmtree(out, ignore_errors=True)       # the entry's images are gone: baked again
        todo.append((t, key, keep, out))
    reused = len(order) - len(todo)
    n = workers or max(1, min(WORKERS, int((_available_gb() - KEEP_FREE_GB) / WORKER_GB)))
    log(f'ground plates: {reused} settlements from the cache, {len(todo)} to bake on {n} worker processes')
    baked, secs, peak = 0, 0.0, 0.0
    if todo:
        with ProcessPoolExecutor(n, initializer=_init) as ex:
            futs = {}
            for t, key, keep, out in todo:
                # Each job's own texel density: a kind added to KIND_PX by the caller (build_native_scene.py: hideouts) is not in
                # the workers' freshly imported module.
                futs[ex.submit(_work, (_shippable(t), M, scene, scene_obj_dirs, tex_roots, px_per_m or gp.KIND_PX.get(t.kind), fine is not None, fade_of(t, gp.FADE)))] = (t, key, keep, out)
            for fu in as_completed(futs):
                t, key, keep, out = futs[fu]
                if shutil.disk_usage(M).free / 1e9 < gp.MIN_FREE_GB:
                    skipped.append(t.id)                     # (baked, but not kept: the disk floor)
                    shutil.rmtree(out, ignore_errors=True)
                    continue
                try:
                    tid, rows, logs, dt, pk = fu.result()
                except Exception as e:  # noqa: BLE001
                    # One settlement's error leaves it without plates (logged), not the stage: a raise here waited for
                    # every queued settlement in the pool's exit and threw their plates away (build 44: 2.7 h).
                    failed.append(f'{t.id} ({type(e).__name__}: {e})')
                    shutil.rmtree(out, ignore_errors=True)
                    continue
                peak = max(peak, pk)
                for line in logs:
                    log(line)
                files = sorted(os.listdir(out)) if os.path.isdir(out) else []
                shutil.rmtree(keep, ignore_errors=True)
                os.makedirs(keep, exist_ok=True)
                for f in files:
                    os.link(os.path.join(out, f), os.path.join(keep, f))
                stage.put(key, dict(rows=rows, files=files), label=tid)
                got_rows[tid] = rows
                baked += 1
                secs += dt
    stage.report(log)
    rows = [r for tid in order if tid in got_rows for r in got_rows[tid]]
    gp.write_manifest(M, scene, rows)
    log(f'ground plates: {len(rows)} plates, {baked} settlements baked ({secs:.0f} s of worker time, worker peak {peak:.1f} GB) and {reused} reused '
        f'in {time.time() - t0:.0f} s' + (f'; DISK UNDER {gp.MIN_FREE_GB:g} GB: no plates for {len(skipped)} settlements '
                                          f'({", ".join(skipped[:8])})' if skipped else '') +
        (f'; FAILED, no plates for {len(failed)}: {"; ".join(failed[:6])}' if failed else ''))
    return rows
