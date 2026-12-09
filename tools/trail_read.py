"""Print the crash trail (crash_trail=1: CalradiaWorldEngine/src/CrashTrail.cs) in order, oldest first.

    python -I tools/trail_read.py <folder with cwe_trail_0.bin and cwe_trail_1.bin> [--last N] [--no-ticks]

Two files take turns. Header (32 bytes): next write offset (int64), turn number (int64), wall clock at the trail's
opening as .NET DateTime ticks (int64), 8 spare. Entry: milliseconds since the opening (int32), managed thread id
(uint16), text length (uint16), UTF-8 text. The file with the higher turn number is the current one; the other holds
the entries before it.

--last N    only the last N entries (default 400; 0 = all)
--no-ticks  leave out the per-frame "tick X" entries, keeping the last one before each other entry
"""
import datetime
import os
import struct
import sys

HEADER = 32


def read(path):
    with open(path, "rb") as f:
        data = f.read()
    if len(data) < HEADER:
        return 0, None, []
    head, turn, start_ticks, _ = struct.unpack_from("<qqqq", data, 0)
    out = []
    pos = HEADER
    head = min(head, len(data))
    while pos + 8 <= head:
        ms, thread, n = struct.unpack_from("<iHH", data, pos)
        if pos + 8 + n > head:
            break
        out.append((ms, thread, data[pos + 8:pos + 8 + n].decode("utf-8", "replace")))
        pos += 8 + n
    start = None
    if start_ticks > 0:
        start = datetime.datetime(1, 1, 1) + datetime.timedelta(microseconds=start_ticks // 10)
    return turn, start, out


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 2
    folder = args[0]
    last = 400
    if "--last" in args:
        last = int(args[args.index("--last") + 1])
    no_ticks = "--no-ticks" in args
    files = []
    for i in (0, 1):
        p = os.path.join(folder, f"cwe_trail_{i}.bin")
        if os.path.exists(p):
            files.append(read(p))
    files = [f for f in files if f[0] > 0]
    if not files:
        print("no trail files with entries in", folder)
        return 1
    files.sort(key=lambda f: f[0])
    start = files[-1][1]
    entries = [e for f in files for e in f[2]]
    print(f"trail opened {start}; {len(entries)} entries in {len(files)} file(s), turns {[f[0] for f in files]}")
    if no_ticks:
        kept = []
        pending = None
        for e in entries:
            if e[2].startswith("tick "):
                pending = e
                continue
            if pending is not None:
                kept.append(pending)
                pending = None
            kept.append(e)
        if pending is not None:
            kept.append(pending)
        entries = kept
    if last > 0:
        entries = entries[-last:]
    for ms, thread, text in entries:
        when = (start + datetime.timedelta(milliseconds=ms)).strftime("%H:%M:%S.%f")[:-3] if start else f"+{ms} ms"
        print(f"{when} t{thread} {text}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
