"""The shipping settings profile against the code: every key BattleSettings reads is in
CalradiaWorldEngine/battle_settings.shipping.txt, and the profile's value equals the accessor's own default.

    python tools/check_settings_profile.py

Exit code 1 on a missing key, an extra key or a value that differs. Test-only keys are listed in SKIP.
Also exit code 1 when a package settings file (any battle_settings.txt under tools/package/) sets a key: the profile
decides every shipped default; a package file may hold comments only (the user, 2026-11-14; CLAUDE.md section 2).
"""
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CODE = ROOT / "CalradiaWorldEngine" / "src" / "BattleSettings.cs"
PROFILE = ROOT / "CalradiaWorldEngine" / "battle_settings.shipping.txt"
PACKAGE = ROOT / "tools" / "package"
DAILY = ROOT / "tools" / "daily_profile.txt"   # claude/daily-sargot only: values the daily build turns on, against the code default
SKIP = {
    "castle_bribe_auto",    # tests only: a castle's gate bribe paid without asking
    "long_frame_ms",        # the route tests set 100 only when no value is in force (AutoTestLiving: Raw(...) == null); a profile value would count as one
    "sky_own_pack_ps",      # the game build's skybox pixel shader(s): the DLL decides; in the profile a player's battle_settings.txt would pin an old build's value
    "sky_own_pack_ps_sig",  # (the same)
    "water_river_shader_pack",  # the game build's local-water pixel shader(s) for our river shader (R-133): the DLL decides, as sky_own_pack_ps
    "sky_own_moon_gain",    # its default follows sky_own_points_after_fog (10 with it, 40 without): a listed value would pin one of them
}
DIRECT = {"pole_star_material": '""', "quest_style": '"scroll"'}   # read straight from the dictionary


def norm(v):
    v = v.strip().rstrip("f").strip('"')
    if v == "DefaultBattleSize":
        m = re.search(r"DefaultBattleSize\s*=\s*(\d+)", CODE.read_text(encoding="utf-8", errors="replace"))
        v = m.group(1)
    if v.lower().startswith("0x"):
        return repr(float(int(v, 16)))
    try:
        return repr(float(v))
    except ValueError:
        return v


def set_keys(text):
    """The keys a settings file sets: its lines that are not comments and hold a name before '='."""
    keys = []
    for line in text.splitlines():
        line = line.strip()
        if line and not line.startswith("#") and line.find("=") > 0:
            keys.append(line.split("=", 1)[0].strip())
    return keys


def branch_is_main():
    try:
        r = subprocess.run(["git", "-C", str(ROOT), "rev-parse", "--abbrev-ref", "HEAD"], capture_output=True, text=True, timeout=20)
        return r.stdout.strip() == "main"
    except (OSError, subprocess.SubprocessError):
        return False


def main():
    src = CODE.read_text(encoding="utf-8", errors="replace")
    code = dict(DIRECT)
    for kind, key, default in re.findall(r'\b(Int|Float|Str|Text)\("([a-z0-9_]+)", ([^)]*)\)', src):
        code[key] = default
    prof = {}
    bad = 0
    daily = {}
    if DAILY.is_file():
        text = DAILY.read_text(encoding="utf-8")
        daily = dict(l.split("=", 1) for l in map(str.strip, text.splitlines()) if l and not l.startswith("#"))
        if "DAILY_BRANCH_ONLY" not in text or branch_is_main():
            print("tools/daily_profile.txt is on main: it belongs to claude/daily-sargot only")
            bad += 1
    for line in PROFILE.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if line.startswith("#") or "=" not in line:
            continue
        k, v = line.split("=", 1)
        if k in prof:
            print(f"duplicate in the profile: {k}")
            bad += 1
        prof[k] = v
    for k, v in sorted(code.items()):
        if k in SKIP:
            continue
        if k not in prof:
            print(f"missing from the profile: {k} (code default {v})")
            bad += 1
        elif k in daily:
            if norm(daily[k]) != norm(prof[k]):
                print(f"daily_profile.txt says {k}={daily[k]}, the profile {prof[k]}")
                bad += 1
        elif norm(v) != norm(prof[k]):
            print(f"differs: {k} profile {prof[k]}, code default {v}")
            bad += 1
    for k in prof:
        if k not in code:
            print(f"in the profile but never read: {k}")
            bad += 1
    for p in sorted(PACKAGE.rglob("battle_settings.txt")) if PACKAGE.is_dir() else []:
        keys = set_keys(p.read_text(encoding="utf-8", errors="replace"))
        if keys:
            print(f"package settings file sets {len(keys)} switch(es), it may hold comments only: "
                  f"{p.relative_to(ROOT).as_posix()}: {', '.join(keys[:8])}")
            bad += 1
    print(f"{len(prof)} profile keys, {len(code) - len(SKIP)} read by the code, {bad} problems")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
