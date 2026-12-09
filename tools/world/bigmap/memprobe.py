"""In-process RAM profile of a world build by stage: build_native_scene.py --mem-profile (BIGGER_MAP_PLAN step 1).

start(path) wraps print and starts a sampler thread. Each printed line begins a stage. Every 0.5 s the sampler reads
the private bytes and working set of this process and of its children (the ground-painting workers), and keeps each
stage's peak. On exit it writes <path>.csv (every sample) and <path>.summary.txt (the overall peak, then each stage's
peak and duration, largest first), and logs the summary. Windows only, no third-party modules (profile_build.py's
ctypes calls). Costs nothing measurable: one Toolhelp snapshot and a few process queries every half second.
"""
import atexit, builtins, os, sys, threading, time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from profile_build import tree, memory  # noqa: E402

_state = {'stage': '(start)', 'rows': [], 'peaks': {}, 'order': [], 'path': None, 'running': False}
_print = builtins.print


def _stage_print(*args, **kwargs):
    _print(*args, **kwargs)
    if kwargs.get('file') not in (None, sys.stdout):
        return
    text = ' '.join(str(a) for a in args).strip()
    if text:
        _sample()                       # the previous stage's last reading
        _state['stage'] = text.splitlines()[0][:160]


def _sample():
    pid = os.getpid()
    pids = tree(pid)
    priv = ws = own = 0
    for p in pids:
        a, b = memory(p)
        priv += a
        ws += b
        if p == pid:
            own = a
    st = _state['stage']
    now = time.time()
    r = (round(now - _state['t0'], 1), len(pids), own >> 20, priv >> 20, ws >> 20, st)
    _state['rows'].append(r)
    live = _state.get('live')
    if live is not None:                # every sample at once: a build stopped by the RAM guard leaves its profile
        live.write('%s,%d,%d,%d,%d,"%s"\n' % (r[0], r[1], r[2], r[3], r[4], r[5].replace('"', "'")))
        live.flush()
    pk = _state['peaks'].get(st)
    if pk is None:
        _state['peaks'][st] = pk = [0, 0, round(now - _state['t0'], 1), now]
        _state['order'].append(st)
    pk[0] = max(pk[0], priv >> 20)
    pk[1] = max(pk[1], own >> 20)
    pk[3] = now


def _loop():
    while _state['running']:
        try:
            _sample()
        except Exception:
            pass
        time.sleep(0.5)


def _finish():
    _state['running'] = False
    try:
        _sample()
    except Exception:
        pass
    rows, path = _state['rows'], _state['path']
    if not rows:
        return
    with open(path + '.csv', 'w', encoding='utf-8', newline='') as fh:
        fh.write('seconds,processes,builder_private_mb,tree_private_mb,tree_working_set_mb,stage\n')
        for r in rows:
            fh.write('%s,%d,%d,%d,%d,"%s"\n' % (r[0], r[1], r[2], r[3], r[4], r[5].replace('"', "'")))
    top = max(rows, key=lambda r: r[3])
    lines = [f'mem profile: {len(rows)} samples over {rows[-1][0]:.0f} s; peak {top[3]} MB private for the builder and its workers '
             f'({top[2]} MB the builder itself) at {top[0]:.0f} s, during: {top[5]}',
             '  stage peaks (tree private / builder private, duration, start), largest first:']
    for st in sorted(_state['order'], key=lambda s: -_state['peaks'][s][0])[:30]:
        tp, bp, start, last = _state['peaks'][st]
        lines.append(f'    {tp:>7} MB {bp:>7} MB {last - _state["t0"] - start:>6.0f} s  from {start:>6.0f} s  {st}')
    text = '\n'.join(lines)
    with open(path + '.summary.txt', 'w', encoding='utf-8') as fh:
        fh.write(text + '\n')
    _print(text)


def start(path):
    """Begin profiling; the results go to <path>.csv and <path>.summary.txt when the build exits."""
    if _state['running']:
        return
    _state.update(path=path, t0=time.time(), running=True, live=open(path + '.live.csv', 'w', encoding='utf-8', newline=''))
    _state['live'].write('seconds,processes,builder_private_mb,tree_private_mb,tree_working_set_mb,stage\n')
    builtins.print = _stage_print
    threading.Thread(target=_loop, daemon=True, name='mem profile').start()
    atexit.register(_finish)
    _print(f'mem profile: on -> {path}.csv / .summary.txt')
