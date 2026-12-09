"""Listening files for ambient talk's joins (R-94, AMBIENT_TALK.md section 4b; the user via the relay, 11-14: "It must sound natural
when joined ... Test a few joins by ear in the slice").

    python -I tools/voice/join_audition.py --pack <pack root> --cast <cast.json> --out <folder> [--gap-ms 60]

For each audition frame (tools/voice/ambient_join_audition.txt) and two voices, from the finished pack's clips (loudness already
matched by voice_pack.py finish, -14 LUFS each), writes two MP3s:
  <n>_<voice>_a_backtoback.mp3  the parts one after another with --gap-ms of silence, as the game plays them today (one clip per part);
  <n>_<voice>_b_crossfade.mp3   the parts joined with a 15 ms crossfade and the lead-in's tail pad trimmed (what a live join would do).
CPU only (ffmpeg); nothing goes into the game.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys

FILLS = [  # the audition frames in order, with the names that fill them (names.tsv's spoken forms)
    ("Riders burned {village}, {when}.", {"village": "Echarfurd.", "when": "Yesterday."}),
    ("A carter swore the besiegers sit before {town}.", {"town": "Sargot."}),
    ("So it's war with {kingdom}, they say.", {"kingdom": "Sturgia."}),
    ("They fought near {place}, {when}. A carter saw the crows.", {"place": "Sargot.", "when": "Three days ago."}),
]
VOICES = ["towns1", "towns2"]


def voice_key(text):
    """voice_pack.voice_key / VoiceLines.Key: cwe_v_ + SHA-1 (8 hex) of the words, tags stripped, whitespace collapsed, lower case."""
    t = re.sub(r"^\{=[^}]*\}", "", text)
    t = re.sub(r"<[^>]*>", "", t)
    t = " ".join(t.split()).lower()
    return "cwe_v_" + hashlib.sha1(t.encode("utf-8")).hexdigest()[:8]


def parts(text, fill):
    """The frame's clips in order, as AmbientTalkFrames.Split cuts it: words, then the slot's name."""
    out = []
    i = 0
    while i < len(text):
        o = text.find("{", i)
        if o < 0:
            tail = text[i:].strip()
            if tail.strip(".,!?; "):
                out.append(tail)
            break
        c = text.find("}", o)
        before = text[i:o].strip()
        if before.strip(".,!?; "):
            out.append(before)
        out.append(fill[text[o + 1:c]])
        i = c + 1
        while i < len(text) and text[i] in ".,!?; ":
            i += 1
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--pack", required=True, help="the pack root holding ModuleData/Languages/VoicedLines/EN/PC")
    ap.add_argument("--cast", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--gap-ms", type=int, default=60, help="the silence between parts played back to back (the game's join, to measure)")
    a = ap.parse_args()
    ffmpeg = shutil.which("ffmpeg") or "ffmpeg"
    cast = json.load(open(a.cast, encoding="utf-8"))
    voices = {v["name"]: v for v in cast["voices"]}
    clips = os.path.join(a.pack, "ModuleData", "Languages", "VoicedLines", "EN", "PC")
    os.makedirs(a.out, exist_ok=True)
    made = missing = 0
    for n, (frame, fill) in enumerate(FILLS, 1):
        for vn in VOICES:
            v = voices[vn]
            files = []
            for words in parts(frame, fill):
                f = os.path.join(clips, "%s_%s_%s_%s_%s.ogg" % (cast["accent"], v["gender"], v["persona"], vn, voice_key(words)))
                if not os.path.exists(f):
                    print("missing:", words, "->", os.path.basename(f))
                    missing += 1
                files.append(f)
            if not all(os.path.exists(f) for f in files):
                continue
            ins = []
            for f in files:
                ins += ["-i", f]
            k = len(files)
            # (a) back to back with a gap: each part's own 0.1 s pads stay, plus the gap
            chain = "".join("[%d:a]" % i for i in range(k))
            gap = "".join("[%d:a]apad=pad_dur=%.3f[g%d];" % (i, a.gap_ms / 1000.0, i) for i in range(k - 1))
            seq = "".join("[g%d]" % i for i in range(k - 1)) + "[%d:a]" % (k - 1)
            fa = gap + seq + "concat=n=%d:v=0:a=1[o]" % k
            out_a = os.path.join(a.out, "%d_%s_a_backtoback.mp3" % (n, vn))
            subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-y"] + ins + ["-filter_complex", fa, "-map", "[o]", "-q:a", "2", out_a], check=True)
            # (b) crossfaded: trim the 0.1 s pads at the joins, then 15 ms crossfades
            trims = "".join("[%d:a]atrim=start=%.2f,asetpts=PTS-STARTPTS,areverse,atrim=start=%.2f,areverse[t%d];" % (i, 0.08 if i > 0 else 0.0, 0.08 if i < k - 1 else 0.0, i) for i in range(k))
            fb = trims
            last = "t0"
            for i in range(1, k):
                fb += "[%s][t%d]acrossfade=d=0.015:c1=tri:c2=tri[x%d];" % (last, i, i)
                last = "x%d" % i
            fb = fb.rstrip(";")
            out_b = os.path.join(a.out, "%d_%s_b_crossfade.mp3" % (n, vn))
            subprocess.run([ffmpeg, "-hide_banner", "-loglevel", "error", "-y"] + ins + ["-filter_complex", fb, "-map", "[%s]" % last, "-q:a", "2", out_b], check=True)
            made += 2
    with open(os.path.join(a.out, "README.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("Ambient talk joins (R-94): each frame in two voices, two ways.\n"
                "a_backtoback: the parts one after another, %d ms apart (as the game plays them now).\n"
                "b_crossfade: the parts joined with a 15 ms crossfade (a live join).\n"
                "Listen for: does the name sound like the same person saying the same sentence? Does the join or the pause give it away?\n" % a.gap_ms)
        for n, (frame, fill) in enumerate(FILLS, 1):
            f.write("%d. %s  (%s)\n" % (n, frame, ", ".join("%s=%s" % kv for kv in fill.items())))
    print("joins: %d files in %s, %d parts missing" % (made, a.out, missing))
    return 0 if made else 1


if __name__ == "__main__":
    sys.exit(main())
