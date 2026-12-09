"""A test module's package battle_settings.txt holds test-only overrides, never a feature switch (relay 2026-11-30).

    python -I tools/check_test_module_settings.py [Module ...] [--game <Bannerlord dir>]

Why: CalradiaWorldEngineMiniHy and CalradiaWorldEngineHybrid kept the 11-05 "turn everything on" block (74 keys, among them
terrain_ring=0) while the shipping profile has had terrain_ring=1 since 11-15, so valley runs did not test what ships. The DLL's
embedded profile decides every feature (the user, 2026-11-14; CLAUDE.md section 2); a run changes one with set: words in its
run file, which the run's own log records. A test module's file may set only the keys in tools/test_module_keys.txt.

Modules: the arguments, else TEST_MODULES. Exit 1 when one sets any other key, 0 when clean or when a module has no file.
tools/run_autotest.ps1 runs it on its -Module before queueing (exit 7, no ticket).

Backups (coordinator-3 2026-12-01): lane run scripts made from cwe_fb2/rm89vc13/gen_run.py kept a copy of Hybrid's file from
before the strip (hybrid_battle_settings.backup.txt, 74 keys) and copied it back after a run, so Hybrid's stripped file came
back stale at 08:49 (run 20261201_084256) and every Hybrid run stopped at exit 7. Every *battle_settings*backup* file up to
three folders deep under the backup roots (~/cwe_fb2 and %TEMP%/cwe_runs, or --backup-root) is checked the same way; one
with a feature key fails. --file checks given files only (a restore step asks it before it copies a backup back).
"""
import argparse
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ALLOWED_FILE = ROOT / "tools" / "test_module_keys.txt"
GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
TEST_MODULES = ["CalradiaWorldEngineMiniHy", "CalradiaWorldEngineHybrid"]
BACKUP_ROOTS = [Path.home() / "cwe_fb2", Path(tempfile.gettempdir()) / "cwe_runs"]
BACKUP_GLOB = "*battle_settings*backup*"


def set_keys(text):
    """(key, value) for the lines of a settings file that are not comments and hold a name before '='."""
    out = []
    for line in text.splitlines():
        line = line.strip()
        if line and not line.startswith("#") and line.find("=") > 0:
            k, v = line.split("=", 1)
            out.append((k.strip(), v.strip()))
    return out


def allowed_keys(path=ALLOWED_FILE):
    keys = set()
    for line in Path(path).read_text(encoding="utf-8").splitlines():
        line = line.split("#", 1)[0].strip()
        if line:
            keys.add(line)
    return keys


def stale(text, allowed):
    """The keys a module's file sets that are not test-only."""
    return [(k, v) for k, v in set_keys(text) if k not in allowed]


def backups(roots):
    """Every *battle_settings*backup* file up to three folders deep under the roots (missing roots skipped)."""
    out = []
    for r in roots:
        r = Path(r)
        if not r.is_dir():
            continue
        for depth in range(4):
            out += [f for f in r.glob("/".join(["*"] * depth + [BACKUP_GLOB])) if f.is_file()]
    return sorted(set(out))


def report(label, s):
    print(f"{label} sets {len(s)} feature switch(es); a test module may hold test-only keys "
          f"(tools/test_module_keys.txt), the DLL's profile decides the rest; use set: words in the run file: "
          + ", ".join(f"{k}={v}" for k, v in s[:12]) + (" ..." if len(s) > 12 else ""))


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("modules", nargs="*")
    ap.add_argument("--game", default=GAME)
    ap.add_argument("--file", nargs="+", default=None, help="check these settings files only")
    ap.add_argument("--backup-root", action="append", default=None, help="scan here for backups (default ~/cwe_fb2, %%TEMP%%/cwe_runs)")
    a = ap.parse_args(argv)
    allowed = allowed_keys()
    bad = 0
    if a.file:
        for f in a.file:
            s = stale(Path(f).read_text(encoding="utf-8", errors="replace"), allowed)
            if s:
                bad += 1
                report(f, s)
        return 1 if bad else 0
    for m in a.modules or TEST_MODULES:
        p = Path(a.game) / "Modules" / m / "battle_settings.txt"
        if not p.is_file():
            continue
        s = stale(p.read_text(encoding="utf-8", errors="replace"), allowed)
        if s:
            bad += 1
            report(f"{m}/battle_settings.txt", s)
    for f in backups(a.backup_root or BACKUP_ROOTS):
        s = stale(f.read_text(encoding="utf-8", errors="replace"), allowed)
        if s:
            bad += 1
            report(f"backup {f} (a restore would put a stale file back: replace it with the module's stripped file or delete it)", s)
    return 1 if bad else 0

if __name__ == "__main__":
    sys.exit(main())
