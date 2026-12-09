"""Reads a run's cwe_log.txt and says whether the valley's place sounds and gang talk were heard (R-94, VALLEY_SOUND_TALK.md section 5).

    python -I tools/voice/check_valley_log.py <cwe_log.txt> [--sounds] [--talk]     (both by default)
    python -I tools/voice/check_valley_log.py --selftest

The daily valley activity run is an R1 ride with `set:place_sounds=1 set:place_sounds_flocks=1` and, once the valley's voices are in the Sim module,
`set:ambient_talk=1 set:ambient_talk_3d=1 set:ambient_talk_subtitles=1` (the word is the ride; this is its reader). It reads the log lines the logic writes:
  place sounds: <N> places in <world>, <M> of them with a sound          (the places were read)
  place sounds: <kind>:<event> loop at <place> (x,y), D m; N alive         (a loop started)
  place sounds: <kind>:<event> at <place>, D m                             (an accent)
  place sounds: a flock of N bleats, D m
  place sounds: the engine has no <event>                                  (an event the engine refused: a fault)
  ambient talk: Convo valley_field (a+b, N lines) begins: ...              (a scene began)
  ambient talk: #12 5.2s convo valley_field <name> (agent 3, voice vlandian/towns1) at 11.2 m: "..." playing, lip sync; ...   (a line was played)
Exit 0 on PASS, 1 on FAIL, 2 on a bad call. What was NOT heard is not decided by a log: the user's ear is the proof (the checklist).
"""
import re
import sys

SOUND_LOOP = re.compile(r"place sounds: (\S+) loop at (\S+) \(")
SOUND_ACCENT = re.compile(r"place sounds: (?!a flock|the engine|\d+ places)(\S+) at (\S+), ")
SOUND_FLOCK = re.compile(r"place sounds: a flock of \d+ bleats")
SOUND_BAD = re.compile(r"place sounds: (the engine has no .+|.+ would not play|.+ failed: .+)")
SOUND_READ = re.compile(r"place sounds: (\d+) places in (\S+), (\d+) of them with a sound")
TALK_BEGIN = re.compile(r"ambient talk: (Convo|Bark|Hawk) (\S+) \(")
TALK_LINE = re.compile(r"ambient talk: #\d+ [\d.]+s (convo|bark|hawk) (\S+) .*?\(agent \d+, voice ([^)]*)\) at ([\d.]+) m: \"(.*)\" (NOT playing|playing)(.*)")
COST = re.compile(r"(place sounds|ambient talk) cost: ([\d.]+) ms per frame over (\d+) frames \(\d+ timed calls, mean [\d.]+ ms, worst ([\d.]+) ms\)")
COST_BAR_MS = 0.5   # relay 11-26: sound and talk together under 0.5 ms a frame
VALLEY_SETS = ("valley_",)


def read(lines):
    r = {"read": None, "loops": {}, "accents": {}, "flocks": 0, "bad": [], "begins": {}, "valley_begins": 0, "lines": 0, "valley_lines": 0,
         "silent": 0, "nolips": 0, "talk_errors": 0, "cost": {}}
    for ln in lines:
        m = SOUND_READ.search(ln)
        if m: r["read"] = (int(m.group(1)), m.group(2), int(m.group(3)))
        m = SOUND_LOOP.search(ln)
        if m: r["loops"][m.group(1)] = r["loops"].get(m.group(1), 0) + 1
        m = SOUND_ACCENT.search(ln)
        if m: r["accents"][m.group(1)] = r["accents"].get(m.group(1), 0) + 1
        if SOUND_FLOCK.search(ln): r["flocks"] += 1
        m = SOUND_BAD.search(ln)
        if m: r["bad"].append(m.group(1))
        m = TALK_BEGIN.search(ln)
        if m:
            r["begins"][m.group(2)] = r["begins"].get(m.group(2), 0) + 1
            if m.group(2).startswith(VALLEY_SETS): r["valley_begins"] += 1
        m = TALK_LINE.search(ln)
        if m:
            r["lines"] += 1
            if m.group(2).startswith(VALLEY_SETS): r["valley_lines"] += 1
            if m.group(6) == "NOT playing": r["silent"] += 1
            if "NO lip sync" in m.group(7): r["nolips"] += 1
        if re.search(r"ambient talk: (advancing|planning) threw", ln): r["talk_errors"] += 1
        m = COST.search(ln)
        if m: r["cost"][m.group(1)] = (float(m.group(2)), float(m.group(4)))   # the last report of the run (a running mean over the whole run)
    return r


def verdict(r, sounds, talk):
    out, ok = [], True
    if sounds:
        n_loops, n_acc = sum(r["loops"].values()), sum(r["accents"].values())
        out.append("place sounds: places read %s; %d loops %s; %d accents %s; %d flock bleats"
                   % (r["read"], n_loops, dict(sorted(r["loops"].items())), n_acc, dict(sorted(r["accents"].items())), r["flocks"]))
        if r["read"] is None or r["read"][2] == 0: ok = False; out.append("FAIL: no land places with a sound were read (the world has no land_places file?)")
        if n_loops + n_acc == 0: ok = False; out.append("FAIL: no place sound started in the whole ride")
        if r["bad"]: ok = False; out.append("FAIL: events the engine refused: " + "; ".join(sorted(set(r["bad"]))))
    if talk:
        out.append("ambient talk: %d scenes began (%d valley_), %d lines played (%d valley_), %d not playing, %d without lip sync"
                   % (sum(r["begins"].values()), r["valley_begins"], r["lines"], r["valley_lines"], r["silent"], r["nolips"]))
        if r["valley_begins"] == 0: ok = False; out.append("FAIL: no valley_ talk began (no gang, flock, mill or inn talk was planned: the pack lacks the lines, or no pair stood near)")
        if r["valley_lines"] == 0: ok = False; out.append("FAIL: no valley_ line was played")
        if r["silent"]: ok = False; out.append("FAIL: %d lines were planned but their sound did not play" % r["silent"])
        if r["nolips"]: ok = False; out.append("FAIL: %d lines had no Rhubarb lip sync file" % r["nolips"])
        if r["talk_errors"]: ok = False; out.append("FAIL: %d talk exceptions" % r["talk_errors"])
    if r["cost"]:
        total = sum(v[0] for v in r["cost"].values())
        out.append("cost: %s = %.3f ms per frame (bar %.1f)" % (", ".join("%s %.3f (worst call %.2f ms)" % (k, v[0], v[1]) for k, v in sorted(r["cost"].items())), total, COST_BAR_MS))
        if total > COST_BAR_MS: ok = False; out.append("FAIL: sound and talk cost %.3f ms a frame, over the %.1f ms bar" % (total, COST_BAR_MS))
    out.append("PASS" if ok else "FAIL")
    return ok, out


SELFTEST = """12:00:01.000 place sounds: 731 places in cwe_naval_rm89vc3, 608 of them with a sound
12:00:20.100 place sounds: windmill:windmill loop at lp_windmill_1 (3504,2804), 41 m; 1 alive
12:00:30.000 place sounds: farmstead:idle at lp_farmstead_4, 30 m
12:00:40.000 place sounds: a flock of 6 bleats, 22 m
12:01:00.000 ambient talk: Convo valley_field (101+102, 4 lines) begins: A (agent 101, vlandian/towns1) and B (agent 102, vlandian/towns2), 14.0 m from the player
12:00:59.000 place sounds cost: 0.004 ms per frame over 3600 frames (30 timed calls, mean 0.480 ms, worst 1.200 ms)
12:00:59.100 ambient talk cost: 0.040 ms per frame over 3600 frames (3600 timed calls, mean 0.040 ms, worst 2.000 ms)
12:01:02.000 ambient talk: #5 61.2s convo valley_field Anna (agent 101, voice vlandian/towns1) at 14.1 m: "Heavy or not." playing, lip sync; 3D, full to 8 m
"""


def main(argv):
    if "--selftest" in argv:
        r = read(SELFTEST.splitlines())
        ok, out = verdict(r, True, True)
        assert ok, out
        bad = SELFTEST.replace("loop at", "loop atX").replace("a flock of", "a flockX of")
        r2 = read((SELFTEST + "12:02 place sounds: the engine has no event:/x/y\n12:02 ambient talk: #6 1.0s convo valley_field A (agent 1, voice v/x) at 3.0 m: \"x\" NOT playing, NO lip sync file; z\n").splitlines())
        ok2, out2 = verdict(r2, True, True)
        assert not ok2 and any("refused" in x for x in out2) and any("did not play" in x for x in out2) and any("lip sync" in x for x in out2), out2
        r3 = read([l for l in SELFTEST.splitlines() if "valley_" not in l])
        ok3, out3 = verdict(r3, False, True)
        assert not ok3 and any("no valley_ talk began" in x for x in out3), out3
        r4 = read((SELFTEST + "12:09 place sounds cost: 0.700 ms per frame over 100 frames (5 timed calls, mean 14.000 ms, worst 20.000 ms)" + chr(10)).splitlines())
        ok4, out4 = verdict(r4, True, True)
        assert not ok4 and any("over the 0.5 ms bar" in x for x in out4), out4
        print("selftest ok")
        return 0
    paths = [a for a in argv[1:] if not a.startswith("--")]
    if len(paths) != 1:
        print(__doc__)
        return 2
    sounds, talk = "--sounds" in argv, "--talk" in argv
    if not sounds and not talk: sounds = talk = True
    with open(paths[0], encoding="utf-8", errors="replace") as f:
        r = read(f.read().splitlines())
    ok, out = verdict(r, sounds, talk)
    print("\n".join(out))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
