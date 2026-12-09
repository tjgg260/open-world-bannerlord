"""Offline check of a finished voice pack (R-94; D162). Reads only.

    python -I tools/voice/check_voice_pack.py <pack>/ModuleData/Languages

Fails (exit 1) when:
  - a <Voice path> in VoicedLines/cwe_voiced_lines_en.xml has no .ogg or no .xml (Rhubarb lip sync) on disk;
  - a clip's lip sync has no mouth cues, or runs past its clip;
  - a VoiceOver has no Voice at all;
  - a clip's voice is not in the cast table (when there is one): it would be cast by its name alone;
  - a talk="..." length (D162) is not under its clip's length (the clip must run on in silence after its words).
Warns (no failure) for a cast-table voice with no clip: the game casts only voices that have clips (VoiceLines), so it is unused.
Prints a count of clips with and without talk lengths (a pack made before D162 has none).
"""
import os
import re
import struct
import sys


def ogg_seconds(path):
    with open(path, "rb") as f:
        data = f.read()
    rate = 48000
    i = data.find(b"\x01vorbis")
    if i >= 0:
        rate = struct.unpack("<I", data[i + 12:i + 16])[0]
    j = data.rfind(b"OggS")
    return struct.unpack("<q", data[j + 6:j + 14])[0] / float(rate) if j >= 0 else 0.0


def main():
    root = sys.argv[1]
    table = os.path.join(root, "VoicedLines", "cwe_voiced_lines_en.xml")
    clips = os.path.join(root, "VoicedLines", "EN", "PC")
    xml = open(table, encoding="utf-8").read()
    problems = []
    voices_in_pack = set()
    n_lines = n_takes = with_talk = 0
    for m in re.finditer(r'<VoiceOver id="([^"]+)">(.*?)</VoiceOver>', xml, re.S):
        vid, body = m.group(1), m.group(2)
        n_lines += 1
        takes = re.findall(r'<Voice path="([^"]+)"(?:\s+talk="([\d.]+)")?\s*/>', body)
        if not takes:
            problems.append("%s: no Voice" % vid)
        for path, talk in takes:
            n_takes += 1
            stem = os.path.basename(path)
            parts = stem.split("_")
            if len(parts) >= 4:
                voices_in_pack.add((parts[0], parts[3]))
            ogg, lip = os.path.join(clips, stem + ".ogg"), os.path.join(clips, stem + ".xml")
            if not os.path.exists(ogg):
                problems.append("%s: %s.ogg missing" % (vid, stem))
                continue
            if not os.path.exists(lip):
                problems.append("%s: %s.xml (lip sync) missing" % (vid, stem))
                continue
            secs = ogg_seconds(ogg)
            cues = re.findall(r'<mouthCue start="([\d.]+)" end="([\d.]+)">', open(lip, encoding="utf-8").read())
            if not cues:
                problems.append("%s: no mouth cues" % stem)
            elif float(cues[-1][1]) > secs + 0.05:
                problems.append("%s: lip sync runs to %.2f s, past its %.2f s clip" % (stem, float(cues[-1][1]), secs))
            if talk:
                with_talk += 1
                if float(talk) >= secs - 0.5:
                    problems.append("%s: talk %.2f s leaves no silent tail in its %.2f s clip" % (stem, float(talk), secs))
    cast = os.path.join(root, "VoicedLines", "cwe_cast.tsv")
    if os.path.exists(cast):
        rows = [l.split("\t") for l in open(cast, encoding="utf-8").read().split("\n")[1:] if l.strip()]
        cast_voices = set((r[0], r[1]) for r in rows if len(r) >= 2)
        for accent, name in sorted(cast_voices - voices_in_pack):
            print("  warning: cast table: %s/%s has no clip in the pack (not cast)" % (accent, name))
        for accent, name in sorted(voices_in_pack - cast_voices):
            problems.append("pack: %s/%s is not in the cast table" % (accent, name))
    for p in problems[:60]:
        print("  " + p)
    print("%d lines, %d takes (%d with a talk length, %d without), %d problems" % (n_lines, n_takes, with_talk, n_takes - with_talk, len(problems)))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
