"""RAM profile of a world build, by stage (tools/design/BIGGER_MAP_PLAN.md step 1: which stage needs the RAM).

Usage: python -I profile_build.py [--out prof.csv] [--every 1] -- <command ...>
  e.g. python -I profile_build.py --out naval_full.csv -- python -I ../build_native_scene.py <module> cwe_naval_full --naval ...

Runs the command, passes its output through, and every --every seconds records the private bytes (commit) and working
set of the whole process tree (the builder and its ground-painting workers), with the last line the build printed
(its stages print as they go). At the end it prints, and writes next to the CSV, the peak of the tree and the peak while
each printed line was the latest -- the stages to make streaming first. Windows only (Toolhelp + psapi via ctypes);
no third-party modules.
"""
import argparse, csv, ctypes, os, subprocess, sys, threading, time
from ctypes import wintypes

TH32CS_SNAPPROCESS = 0x2
PROCESS_QUERY_LIMITED_INFORMATION, PROCESS_VM_READ = 0x1000, 0x10


class PROCESSENTRY32(ctypes.Structure):
    _fields_ = [('dwSize', wintypes.DWORD), ('cntUsage', wintypes.DWORD), ('th32ProcessID', wintypes.DWORD),
                ('th32DefaultHeapID', ctypes.c_void_p), ('th32ModuleID', wintypes.DWORD), ('cntThreads', wintypes.DWORD),
                ('th32ParentProcessID', wintypes.DWORD), ('pcPriClassBase', ctypes.c_long), ('dwFlags', wintypes.DWORD),
                ('szExeFile', ctypes.c_char * 260)]


class PROCESS_MEMORY_COUNTERS_EX(ctypes.Structure):
    _fields_ = [('cb', wintypes.DWORD), ('PageFaultCount', wintypes.DWORD), ('PeakWorkingSetSize', ctypes.c_size_t),
                ('WorkingSetSize', ctypes.c_size_t), ('QuotaPeakPagedPoolUsage', ctypes.c_size_t),
                ('QuotaPagedPoolUsage', ctypes.c_size_t), ('QuotaPeakNonPagedPoolUsage', ctypes.c_size_t),
                ('QuotaNonPagedPoolUsage', ctypes.c_size_t), ('PagefileUsage', ctypes.c_size_t),
                ('PeakPagefileUsage', ctypes.c_size_t), ('PrivateUsage', ctypes.c_size_t)]


k32 = ctypes.WinDLL('kernel32', use_last_error=True)
psapi = ctypes.WinDLL('psapi', use_last_error=True)
k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
k32.OpenProcess.restype = wintypes.HANDLE


def tree(root):
    """The pids of root and all its descendants."""
    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    parent = {}
    e = PROCESSENTRY32()
    e.dwSize = ctypes.sizeof(e)
    ok = k32.Process32First(snap, ctypes.byref(e))
    while ok:
        parent[e.th32ProcessID] = e.th32ParentProcessID
        ok = k32.Process32Next(snap, ctypes.byref(e))
    k32.CloseHandle(snap)
    out, frontier = {root}, [root]
    while frontier:
        p = frontier.pop()
        for c, pp in parent.items():
            if pp == p and c not in out:
                out.add(c)
                frontier.append(c)
    return out


def memory(pid):
    h = k32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, False, pid)
    if not h:
        return 0, 0
    c = PROCESS_MEMORY_COUNTERS_EX()
    c.cb = ctypes.sizeof(c)
    ok = psapi.GetProcessMemoryInfo(h, ctypes.byref(c), c.cb)
    k32.CloseHandle(h)
    return (c.PrivateUsage, c.WorkingSetSize) if ok else (0, 0)


def main():
    if '--' not in sys.argv:
        print(__doc__)
        return 2
    i = sys.argv.index('--')
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', default='build_profile.csv')
    ap.add_argument('--every', type=float, default=1.0)
    a = ap.parse_args(sys.argv[1:i])
    cmd = sys.argv[i + 1:]
    env = dict(os.environ, PYTHONUNBUFFERED='1')   # a piped Python child would hold its stage lines until the end
    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1, errors='replace', env=env)
    last = ['(start)']

    def pump():
        for line in proc.stdout:
            sys.stdout.write(line)
            if line.strip():
                last[0] = line.strip()[:160]
    t = threading.Thread(target=pump, daemon=True)
    t.start()
    rows, t0 = [], time.time()
    while proc.poll() is None:
        pids = tree(proc.pid)
        priv = ws = 0
        for p in pids:
            a_, b_ = memory(p)
            priv += a_
            ws += b_
        rows.append((round(time.time() - t0, 1), len(pids), priv >> 20, ws >> 20, last[0]))
        time.sleep(a.every)
    t.join(timeout=5)
    with open(a.out, 'w', newline='', encoding='utf-8') as fh:
        w = csv.writer(fh)
        w.writerow(['seconds', 'processes', 'private_mb', 'working_set_mb', 'stage'])
        w.writerows(rows)
    if not rows:
        print('profile: no samples')
        return proc.returncode
    peak = max(rows, key=lambda r: r[2])
    lines = [f'profile: {len(rows)} samples over {rows[-1][0]:.0f} s, exit {proc.returncode}',
             f'  peak private {peak[2]} MB ({peak[1]} processes) at {peak[0]:.0f} s, during: {peak[4]}',
             '  peak private by stage (the line the build printed last), largest first:']
    by = {}
    for r in rows:
        s = by.setdefault(r[4], [0, r[0], 0])
        s[0] = max(s[0], r[2])
        s[2] += a.every
    for stage, (mb, start, secs) in sorted(by.items(), key=lambda kv: -kv[1][0])[:25]:
        lines.append(f'    {mb:>7} MB  {secs:>6.0f} s from {start:>6.0f} s  {stage}')
    text = '\n'.join(lines)
    print(text)
    with open(os.path.splitext(a.out)[0] + '.summary.txt', 'w', encoding='utf-8') as fh:
        fh.write(text + '\n')
    return proc.returncode


if __name__ == '__main__':
    sys.exit(main())
