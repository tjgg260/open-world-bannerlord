"""The end of a world build: every file the builder's log says it wrote ('-> <path>', 'wrote <path>') must still be there and not
empty. Build 61 (2026-11-02) printed its flora side masks as written and removed them a moment later; the game was the first to notice.

  python -I written_check.py <build log> <module dir>

A path is absolute, or a bare file name in the module folder. A folder counts when it holds a file. Exit 1 when anything is missing or
empty, 0 otherwise.

The --mem-profile summary at the log's end quotes stage lines cut to a fixed width ('  13530 MB  13529 MB  1054 s  from  1214 s  <stage>');
those rows are skipped (2026-11-15, cwe_naval_hw2: the props line quoted there ended '...\\native_props_cw' and failed a good build)."""
import os
import re
import sys

PATH = re.compile(r'(?:-> |^wrote |\s{2}wrote )([A-Za-z]:\\[^;\r\n]+?|[\w.-]+\.(?:tsv|txt|bin|png|json|xml|csv|npy|pkl))(?=;| / |: |, |$)')   # (paths hold spaces and '(x86)')
MEM_ROW = re.compile(r'^\s+\d+ MB\s+\d+ MB\s+\d+ s\s+from\s+\d+ s\s')   # a --mem-profile summary row: a truncated quote, not a write


def written(log):
    seen = []
    for line in open(log, encoding='utf-8', errors='replace'):
        if MEM_ROW.match(line):
            continue
        for m in PATH.finditer(line.rstrip('\r\n')):
            p = m.group(1).strip()
            if p not in seen:
                seen.append(p)
    return seen


def check(log, module_dir):
    bad = []
    paths = written(log)
    for p in paths:
        q = p if os.path.isabs(p) else os.path.join(module_dir, p)
        if os.path.isdir(q):
            if not any(os.scandir(q)):
                bad.append((p, 'empty folder'))
        elif not os.path.exists(q):
            bad.append((p, 'missing'))
        elif os.path.getsize(q) == 0:
            bad.append((p, 'empty'))
    return paths, bad


if __name__ == '__main__':
    paths, bad = check(sys.argv[1], sys.argv[2])
    print(f'written files: {len(paths)} named in {os.path.basename(sys.argv[1])}, {len(bad)} missing or empty')
    for p, why in bad:
        print(f'  WRITTEN FILE {why.upper()}: {p}')
    sys.exit(1 if bad else 0)
