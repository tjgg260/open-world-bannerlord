"""Merges finished voice packs (voice_pack.py finish outputs, one per culture's cast) into the one pack the game reads (R-94).

    python -I tools/voice/merge_packs.py --out <pack root> <pack root> [<pack root> ...]

Each pack root holds ModuleData/Languages/language_data.xml, VoicedLines/cwe_voiced_lines_en.xml and VoicedLines/EN/PC/<clips>.
VoiceLines reads one table, so the VoiceOver entries are joined by id (a line said in several cultures' voices keeps every
take: clip names start with their accent, so nothing collides) and the clips copied. The first pack's language_data.xml is kept.
CPU only; writes only under --out (cleared first).
"""
import argparse
import os
import shutil
import sys
import xml.etree.ElementTree as ET

REL = os.path.join("ModuleData", "Languages")
TABLE = os.path.join(REL, "VoicedLines", "cwe_voiced_lines_en.xml")
CLIPS = os.path.join(REL, "VoicedLines", "EN", "PC")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("packs", nargs="+")
    a = ap.parse_args()
    order, paths, texts, talk = [], {}, {}, {}
    for pk in a.packs:
        root = ET.parse(os.path.join(pk, TABLE)).getroot()
        for vo in root.iter("VoiceOver"):
            vid = vo.get("id")
            if vid not in paths:
                order.append(vid)
                paths[vid] = []
            for v in vo.iter("Voice"):
                if v.get("path") not in paths[vid]:
                    paths[vid].append(v.get("path"))
                if v.get("talk"):   # D162: the take's spoken length (the clip runs on in silence; VoiceLines ends the line here)
                    talk[v.get("path")] = v.get("talk")
    # the line's words, for the comment above each entry (as voice_pack.py writes it)
    for pk in a.packs:
        raw = open(os.path.join(pk, TABLE), encoding="utf-8").read().split("\n")
        for i, line in enumerate(raw):
            line = line.strip()
            if line.startswith("<VoiceOver id=") and i > 0 and raw[i - 1].strip().startswith("<!--"):
                vid = line.split('"')[1]
                texts.setdefault(vid, raw[i - 1].strip())
    if os.path.exists(a.out):
        shutil.rmtree(a.out)
    os.makedirs(os.path.join(a.out, CLIPS))
    shutil.copy(os.path.join(a.packs[0], REL, "language_data.xml"), os.path.join(a.out, REL, "language_data.xml"))
    # The cast tables (voice_pack.py finish, R-94 casting): every pack's rows, one header; a pack without one is cast by its voices' names.
    rows = []
    for pk in a.packs:
        ct = os.path.join(pk, REL, "VoicedLines", "cwe_cast.tsv")
        if os.path.exists(ct):
            rows += [l for l in open(ct, encoding="utf-8").read().split("\n")[1:] if l.strip() and l not in rows]
    if rows:
        with open(os.path.join(a.out, REL, "VoicedLines", "cwe_cast.tsv"), "w", encoding="utf-8", newline="\n") as f:
            f.write("accent\tname\tgender\tage\tclasses\n" + "\n".join(rows) + "\n")
    n = 0
    for pk in a.packs:
        src = os.path.join(pk, CLIPS)
        for f in os.listdir(src):
            d = os.path.join(a.out, CLIPS, f)
            if not os.path.exists(d):
                shutil.copy2(os.path.join(src, f), d)
                n += 1
    out = ['<?xml version="1.0" encoding="utf-8"?>',
           "<!-- Merged by tools/voice/merge_packs.py (R-94) from %d voice_pack.py packs: synthetic voices (VoxCPM2, each designed from a "
           "written description; no real person imitated), lip sync by Rhubarb Lip Sync. Read only when battle_settings voice_lines=1. -->" % len(a.packs),
           '<Base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="string">',
           "  <VoiceOvers>"]
    for vid in order:
        if vid in texts:
            out.append("    " + texts[vid])
        out.append('    <VoiceOver id="%s">' % vid)
        for p in paths[vid]:
            out.append('      <Voice path="%s"%s />' % (p, ' talk="%s"' % talk[p] if p in talk else ""))
        out.append("    </VoiceOver>")
    out += ["  </VoiceOvers>", "</Base>", ""]
    with open(os.path.join(a.out, TABLE), "w", encoding="utf-8", newline="\r\n") as f:
        f.write("\n".join(out))
    takes = sum(len(v) for v in paths.values())
    print("merged %d packs: %d lines, %d takes, %d clip files into %s" % (len(a.packs), len(order), takes, n, a.out))
    return 0


if __name__ == "__main__":
    sys.exit(main())
