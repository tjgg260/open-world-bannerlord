"""The sound events the game's own data and code name (R-94 / R-116), written to a fixture the xUnit tests check our event names against.

    python -I tools/audio/native_events.py [--game <Bannerlord folder>] [--out <file>]

Scans the Native, SandBox, SandBoxCore, NavalDLC and StoryMode modules and the game's bin folder (xml, dll, scene and text files) for
"event:/..." strings, 8-bit and UTF-16, and writes the sorted unique names, one a line. An event we name that is not in this list is
one the game never names itself: the engine would drop it ("the engine has no ..."), silent in a run. Run again after a game update
(1.5.8) and commit the changed file.
Reads the game only; writes only --out.
"""
import argparse
import os
import re
import sys

GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
PAT8 = re.compile(rb"event:/[A-Za-z0-9_/\-\.]{4,120}")
PAT16 = re.compile(rb"(?:e\x00v\x00e\x00n\x00t\x00:\x00/\x00)(?:[A-Za-z0-9_/\-\.]\x00){4,120}")
EXT = {"xml", "dll", "xscene", "xmf", "txt", "tpac", "prefab"}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--game", default=GAME)
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tests", "CalradiaWorldEngine.Tests",
                                                  "Fixtures", "native_sound_events.txt"))
    a = ap.parse_args()
    roots = [os.path.join(a.game, "Modules", m) for m in ("Native", "SandBox", "SandBoxCore", "NavalDLC", "StoryMode")]
    roots.append(os.path.join(a.game, "bin", "Win64_Shipping_Client"))
    names = set()
    for root in roots:
        for dp, _dn, fn in os.walk(root):
            for f in fn:
                if f.lower().rsplit(".", 1)[-1] not in EXT:
                    continue
                p = os.path.join(dp, f)
                try:
                    if os.path.getsize(p) > 80_000_000:
                        continue
                    b = open(p, "rb").read()
                except OSError:
                    continue
                for m in PAT8.finditer(b):
                    names.add(m.group().decode("ascii"))
                for m in PAT16.finditer(b):
                    names.add(m.group().decode("utf-16-le"))
    keep = sorted(n for n in names if n.startswith(("event:/mission/", "event:/map/")))
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    with open(a.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("# The sound events the game's own data and code name (tools/audio/native_events.py, game 1.5.7): mission/ and map/ ones.\n")
        for n in keep:
            f.write(n + "\n")
    print("%d names (of %d) written to %s" % (len(keep), len(names), os.path.normpath(a.out)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
