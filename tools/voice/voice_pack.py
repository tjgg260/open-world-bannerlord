"""A voice pack for the game, from a cast and a line list (tools/design/VOICE_LIPSYNC.md section 7).

  gen     (the cwe_voice venv, GPU; only inside a queue slot): VoxCPM2 clips as WAV. Each voice's seed clip is designed from
          its written description; every other line of that voice is generated with the seed as its reference (VoxCPM2's
          reference_wav_path, plus prompt_wav_path/prompt_text: the "ref_continuation" mode), so one person keeps one voice.
          Resumable: a clip is made again only when its text, its spoken words, its voice's description or seed change.
  finish  (any Python 3, ffmpeg and Rhubarb on PATH or given): silence trimmed to a short pad, loudness to native's
          -14 LUFS / true peak -1 dBTP (two-pass loudnorm), Vorbis 48 kHz mono .ogg, Rhubarb lip sync (-f xml, -d the
          spoken words) rewritten to native's form (no XML header, empty <soundFile />, CRLF, two-decimal times), and the
          pack's language_data.xml + VoicedLines/cwe_voiced_lines_en.xml in native's naming scheme.

  python -I voice_pack.py gen    --cast sargot_cast.json --lines sargot_lines.tsv --work <dir> --model <voxcpm2 dir>
  python -I voice_pack.py finish --cast sargot_cast.json --lines sargot_lines.tsv --work <dir> --out <pack root> [--rhubarb exe]
  python -I voice_pack.py keys   --lines sargot_lines.tsv        (the clip key of each line, as the game computes it)

The key: "cwe_v_" + the first 8 hex digits of SHA-1 over the line as the game renders it, without a {=id} prefix or <tags>,
whitespace collapsed, lower case (UTF-8). Gameplay/Conversation/VoiceLines.cs computes the same; tools/voice/extract_lines.py
proposes the same ids for fixed lines. The pack root is the folder that holds ModuleData/Languages (the game reads
<module>/ModuleData/Voice). Clip files: VoicedLines/EN/PC/<accent>_<gender>_<persona>_<voice>_<key>.ogg and .xml.
"""
import argparse
import concurrent.futures
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import time


def voice_key(text):
    t = re.sub(r"^\{=[^}]*\}", "", text)
    t = re.sub(r"<[^>]*>", "", t)
    t = " ".join(t.split()).lower()
    return "cwe_v_" + hashlib.sha1(t.encode("utf-8")).hexdigest()[:8]


# The moment's delivery (R-94 casting, tools/design/VOICE_VARIETY.md; the user, 12-01: "every line should sound like the character
# they're supposed to be"): a line's mood comes from where it is said (its ambient set and its "when"), and the voice says it that way.
# The instruction rides in VoxCPM2's parentheses with the voice's own seed as the reference, so the person stays the same person.
MOODS = {
    "warm": "warmly, friendly and welcoming",
    "grave": "gravely and quietly, with sorrow",
    "stern": "sternly, curt and firm",
    "calling": "calling out loudly to passers-by, cheerful",
    "merry": "merrily, a little drunk",
    "aggrieved": "with irritation, complaining",
    "weary": "wearily, tired at the end of the day",
    # the captain's report after a fight (tools/design/CAPTAIN_REPORT_VOICE.md): its opener by how the fight went
    "relieved": "measured and tired after a fight, quietly relieved",
    "grim": "measured and tired after a fight, grim and heavy",
    "shaken": "tired after a hard fight, a little shaken, still catching breath",
}
_MOOD_SETS = [
    (re.compile(r"^(open|close|tavern_keeper|bark_fame|bark_noble|frame_(lord_)?(our|other)?marriage|frame_peace)"), "warm"),
    (re.compile(r"^frame_(lord_(our|other)death|death|raid|famine|siege|battle|war_ours|taken)"), "grave"),
    (re.compile(r"^(guard_|bark_crime|bark_armed)"), "stern"),
    (re.compile(r"^hawk_"), "calling"),
    (re.compile(r"^tavern_drunk"), "merry"),
    (re.compile(r"(_rights|_toll|^small_bread|_complain|_quarrel)"), "aggrieved"),
]


def mood_of(who):
    """The mood of a line from its 'who and where' ("ambient <set>/<part> <when>..."): by its set first, else weary when it is only said
    at dusk or night; '' (plain) for anything else, and for every conversation line. A 'mood:<name>' word in it names the mood outright
    (the captain's openers)."""
    t = re.search(r"\bmood:(\w+)", who or "")
    if t and t.group(1) in MOODS:
        return t.group(1)
    m = re.match(r"ambient (\S+?)/\S*\s*(.*)$", who or "")
    if not m:
        return ""
    s = re.sub(r"\d+$", "", m.group(1))
    for rx, mood in _MOOD_SETS:
        if rx.search(s):
            return mood
    if re.search(r"(?<![!\w])(night|dusk|evening)\b", m.group(2)):   # "!night" (never at night) is not a night line
        return "weary"
    return ""


def load(cast_path, lines_path):
    with open(cast_path, encoding="utf-8") as f:
        cast = json.load(f)
    voices = {v["name"]: v for v in cast["voices"]}
    for v in voices.values():
        if "_" in v["name"]:
            raise SystemExit("voice names hold no underscore: " + v["name"])
    lines = []
    with open(lines_path, encoding="utf-8") as f:
        head = f.readline().rstrip("\n").split("\t")
        for raw in f:
            raw = raw.rstrip("\r\n")
            if not raw.strip():
                continue
            row = dict(zip(head, raw.split("\t")))
            text = row["text"].strip()
            spoken = (row.get("spoken") or "").strip() or text
            who = row.get("who and where", "")
            lines.append({"group": row["group"], "text": text, "spoken": spoken, "key": voice_key(text), "who": who, "mood": mood_of(who)})
    keys = {}
    for ln in lines:
        if ln["key"] in keys and keys[ln["key"]] != ln["text"]:
            raise SystemExit("two texts share a key: %r / %r" % (keys[ln["key"]], ln["text"]))
        keys[ln["key"]] = ln["text"]
    jobs = []   # (voice, line)
    seen = set()
    for ln in lines:
        for name in cast["groups"][ln["group"]]:
            if (name, ln["key"]) in seen:
                continue
            seen.add((name, ln["key"]))
            jobs.append((voices[name], ln))
    return cast, voices, lines, jobs


def clip_name(cast, voice, key):
    return "%s_%s_%s_%s_%s" % (cast["accent"], voice["gender"], voice["persona"], voice["name"], key)


def sig(*parts):
    return hashlib.sha1("\x1f".join(parts).encode("utf-8")).hexdigest()[:16]


# ------------------------------------------------------------------------------------------------------------------ gen

def gen(a):
    cast, voices, lines, jobs = load(a.cast, a.lines)
    import numpy as np
    import soundfile as sf
    import torch
    from voxcpm import VoxCPM

    if not torch.cuda.is_available():
        print("no CUDA: stopping")
        return 11
    os.makedirs(os.path.join(a.work, "seeds"), exist_ok=True)
    os.makedirs(os.path.join(a.work, "wav"), exist_ok=True)
    man_path = os.path.join(a.work, "manifest.json")
    man = json.load(open(man_path, encoding="utf-8")) if os.path.exists(man_path) else {}
    t0 = time.time()
    model = VoxCPM.from_pretrained(a.model, load_denoiser=False)
    sr = model.tts_model.sample_rate
    print("model loaded in %.0f s, sample rate %d, gpu %s" % (time.time() - t0, sr, torch.cuda.get_device_name(0)), flush=True)

    def make(text, path, seed, **kw):
        best = None
        words = len(re.findall(r"[A-Za-z0-9']+", re.sub(r"^\(.*?\)", "", text)))
        for attempt in range(3):
            torch.manual_seed(seed + attempt * 7919)
            np.random.seed((seed + attempt * 7919) % (2 ** 32))
            wav = model.generate(text=text, **kw)
            dur = len(wav) / sr
            wps = words / max(dur, 0.01)
            # A natural pace: re-rolled above 3.6 words a second (was 4.2: the Sargot pack's young man ran at ~5 on his worst lines).
            ok = 0.9 <= wps <= 3.6 and float(np.max(np.abs(wav))) < 0.999
            if best is None or ok:
                best = (wav, dur, wps, ok, attempt)
            if ok:
                break
            print("    re-roll %s: %.1f s for %d words (%.2f w/s), peak %.3f" % (os.path.basename(path), dur, words, wps, float(np.max(np.abs(wav)))), flush=True)
        wav, dur, wps, ok, attempt = best
        sf.write(path, wav, sr, subtype="PCM_24")
        return dur, wps, ok, attempt

    n = made = 0
    flagged = []
    # Every voice's seed first, so the ear can judge the new voices after one slot, before their lines are made (R-94 casting).
    for name, v in voices.items():
        vsig = sig(v["describe"], v["seed"])
        seed_path = os.path.join(a.work, "seeds", name + ".wav")
        entry = man.get("seed:" + name)
        if not (entry and entry.get("sig") == vsig and os.path.exists(seed_path)):
            t = time.time()
            dur, wps, ok, att = make("(%s)%s" % (v["describe"], v["seed"]), seed_path, int(vsig[:8], 16))
            man["seed:" + name] = {"sig": vsig, "file": seed_path, "dur": dur}
            print("seed %-9s %.1f s in %.1f s  (designed from its description)" % (name, dur, time.time() - t), flush=True)
            json.dump(man, open(man_path, "w", encoding="utf-8"), indent=1)
    for name, v in voices.items():
        vsig = sig(v["describe"], v["seed"])
        seed_path = os.path.join(a.work, "seeds", name + ".wav")
        for vv, ln in jobs:
            if vv["name"] != name:
                continue
            n += 1
            cname = clip_name(cast, vv, ln["key"])
            path = os.path.join(a.work, "wav", cname + ".wav")
            mood = ln.get("mood", "")
            # A plain line keeps its old signature (no re-render); a line with a mood is made again, once.
            csig = sig(vsig, ln["spoken"], ln["text"], mood) if mood else sig(vsig, ln["spoken"], ln["text"])
            e = man.get(cname)
            if e and e.get("sig") == csig and os.path.exists(path):
                continue
            t = time.time()
            if mood:
                # The seed as the reference only (a continuation would copy the seed's plain delivery), the moment in parentheses.
                dur, wps, ok, att = make("(%s)%s" % (MOODS[mood], ln["spoken"]), path, int(csig[:8], 16), reference_wav_path=seed_path)
            else:
                dur, wps, ok, att = make(ln["spoken"], path, int(csig[:8], 16), prompt_wav_path=seed_path, prompt_text=v["seed"], reference_wav_path=seed_path)
            made += 1
            man[cname] = {"sig": csig, "voice": name, "key": ln["key"], "text": ln["text"], "spoken": ln["spoken"], "file": path,
                          "dur": round(dur, 2), "wps": round(wps, 2), "ok": ok, "attempt": att}
            if not ok:
                flagged.append(cname)
            print("%-60s %.1f s in %.1f s%s" % (cname, dur, time.time() - t, "" if ok else "  FLAGGED (for the ear)"), flush=True)
            json.dump(man, open(man_path, "w", encoding="utf-8"), indent=1)
    print("gen done: %d clips listed, %d made now, %d flagged, peak vram %d MiB, %.0f s" %
          (n, made, len(flagged), torch.cuda.max_memory_allocated() // 2 ** 20, time.time() - t0), flush=True)
    for f in flagged:
        print("  flagged:", f)
    return 0


# --------------------------------------------------------------------------------------------------------------- finish

LN = "loudnorm=I=-14:TP=-1:LRA=7"
# D162 (a native crash, run 20261202_113053): native's lip sync looks its sound up by id every update, and a sound that ended inside a
# long frame was gone before the game let the lips go (Native+0x6CF67E, "Null sound event for lip sync"). So every clip runs on TAIL
# seconds of silence after its words, and the table gives the words' length (talk="..."): the game ends the line and lets the lips go
# at the words' end (AmbientTalk, lip_sync_guard), while the sound is still alive, then stops it.
TAIL = 3.0
TRIM = ("silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.06:detection=peak,areverse,"
        "silenceremove=start_periods=1:start_threshold=-45dB:start_silence=0.06:detection=peak,areverse")


def run(cmd):
    if os.path.basename(cmd[0]).lower().startswith("ffmpeg"):
        cmd = [cmd[0], "-nostdin"] + cmd[1:]
    return subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", stdin=subprocess.DEVNULL)


def ogg_seconds(path):
    """An .ogg's length from its last page's granule position and the Vorbis header's rate (no decoding)."""
    with open(path, "rb") as f:
        data = f.read()
    rate = 48000
    i = data.find(b"\x01vorbis")
    if i >= 0:
        rate = struct.unpack("<I", data[i + 12:i + 16])[0]
    j = data.rfind(b"OggS")
    return struct.unpack("<q", data[j + 6:j + 14])[0] / float(rate) if j >= 0 else 0.0


def pace_factor(words, speech_seconds, max_wps, floor=0.85):
    """The atempo factor (<= 1) that brings a rushed line down to max_wps words a second, never slower than `floor` (a voice
    slowed more than ~15 % starts to sound stretched). 1.0: leave it. R-94 voice variety (tools/design/VOICE_VARIETY.md): the
    Sargot pack's young townsman ran at a median 3.4 words a second, 103 of 342 lines over 3.6."""
    if not max_wps or words < 3 or speech_seconds <= 0.3:
        return 1.0
    wps = words / speech_seconds
    if wps <= max_wps:
        return 1.0
    return max(floor, max_wps / wps)


def encode(ffmpeg, src, dst, words=0, max_wps=0.0):
    """To -14 LUFS with true peaks under -1 dBTP, trimmed, 0.1 s pad each end; Vorbis 48 kHz mono. Two passes: loudnorm
    measures; then one plain gain and a peak limiter. (loudnorm's own second pass leaves its linear mode for a short clip,
    whose measured range is wide, and its dynamic mode left a 2 s line at -21 LUFS.) With max_wps, a line spoken faster
    than that is slowed (atempo, pitch kept) and encoded again."""
    p1 = run([ffmpeg, "-hide_banner", "-nostats", "-i", src, "-af", "highpass=f=70," + TRIM + "," + LN + ":print_format=json", "-f", "null", "-"])
    m = re.search(r"\{[^{}]*\"input_i\"[^{}]*\}", p1.stderr, re.S)
    if not m:
        raise RuntimeError("loudnorm pass 1 gave no measurement for " + src + ": " + p1.stderr[-400:])
    j = json.loads(m.group(0))
    gain = -14.0 - float(j["input_i"])

    def second(tempo):
        pace = ",atempo=%.3f" % tempo if tempo < 0.999 else ""
        af = ("highpass=f=70," + TRIM + pace + ",volume=%.2fdB,aresample=192000,alimiter=limit=0.83:attack=1:release=50:level=false,aresample=48000,"
              "adelay=delays=100:all=1,apad=pad_dur=%.2f") % (gain, 0.1 + TAIL)
        p2 = run([ffmpeg, "-hide_banner", "-nostats", "-y", "-i", src, "-af", af, "-ar", "48000", "-ac", "1", "-c:a", "libvorbis", "-q:a", "6", dst])
        if p2.returncode != 0 or not os.path.exists(dst):
            raise RuntimeError("encode failed for " + src + ": " + p2.stderr[-400:])

    second(1.0)
    if max_wps:
        tempo = pace_factor(words, ogg_seconds(dst) - 0.2 - TAIL, max_wps)
        if tempo < 0.999:
            second(tempo)
    p3 = run([ffmpeg, "-hide_banner", "-nostats", "-i", dst, "-af", "ebur128=peak=true", "-f", "null", "-"])
    tail = p3.stderr[p3.stderr.rfind("Summary:"):]
    i = re.search(r"I:\s+(-?[\d.]+) LUFS", tail)
    tp = re.search(r"Peak:\s+(-?[\d.]+) dBFS", tail)
    return (float(i.group(1)) if i else None), (float(tp.group(1)) if tp else None)


def native_xml(rhubarb_xml):
    """Rhubarb's -f xml in native's form: no header, an empty <soundFile />, CRLF, two-decimal times, no trailing newline."""
    s = open(rhubarb_xml, encoding="utf-8").read()
    dur = re.search(r"<duration>([\d.]+)</duration>", s).group(1)
    cues = re.findall(r'<mouthCue start="([\d.]+)" end="([\d.]+)">([A-HX])</mouthCue>', s)
    if not cues:
        raise RuntimeError("no mouth cues in " + rhubarb_xml)
    out = ["<rhubarbResult>", "  <metadata>", "    <soundFile />", "    <duration>%.2f</duration>" % float(dur), "  </metadata>", "  <mouthCues>"]
    out += ['    <mouthCue start="%.2f" end="%.2f">%s</mouthCue>' % (float(a), float(b), c) for a, b, c in cues]
    out += ["  </mouthCues>", "</rhubarbResult>"]
    return "\r\n".join(out), len(cues), set(c for _, _, c in cues)


def finish(a):
    cast, voices, lines, jobs = load(a.cast, a.lines)
    ffmpeg = shutil.which("ffmpeg") or "ffmpeg"
    rhubarb = a.rhubarb or shutil.which("rhubarb")
    if not rhubarb or not os.path.exists(rhubarb):
        print("no rhubarb executable (--rhubarb)")
        return 2
    man = json.load(open(os.path.join(a.work, "manifest.json"), encoding="utf-8"))
    lang = os.path.join(a.out, "ModuleData", "Languages")
    clips = os.path.join(lang, "VoicedLines", "EN", "PC")
    tmp = os.path.join(a.work, "finish_tmp")
    os.makedirs(clips, exist_ok=True)
    os.makedirs(tmp, exist_ok=True)
    t0 = time.time()
    todo = []
    missing = []
    for v, ln in jobs:
        cname = clip_name(cast, v, ln["key"])
        e = man.get(cname)
        if not e or not os.path.exists(e["file"]):
            missing.append(cname)
            continue
        todo.append((cname, e, ln))

    def one(item):
        cname, e, ln = item
        ogg = os.path.join(clips, cname + ".ogg")
        lufs, tp = encode(ffmpeg, e["file"], ogg, len(re.findall(r"[A-Za-z']+", ln["spoken"])), a.max_wps)
        txt = os.path.join(tmp, cname + ".txt")
        with open(txt, "w", encoding="utf-8", newline="\n") as f:
            f.write(ln["spoken"] + "\n")
        raw = os.path.join(tmp, cname + ".rhubarb.xml")
        r = run([rhubarb, "-q", "-f", "xml", "-d", txt, "--threads", "2", "-o", raw, ogg])
        if r.returncode != 0 or not os.path.exists(raw):
            raise RuntimeError("rhubarb failed for " + cname + ": " + (r.stderr or r.stdout)[-400:])
        body, ncues, shapes = native_xml(raw)
        with open(os.path.join(clips, cname + ".xml"), "w", encoding="utf-8", newline="") as f:
            f.write(body)
        talk_of[cname] = round(ogg_seconds(ogg) - TAIL, 2)   # the words and their 0.1 s lead and trail (D162)
        return cname, lufs, tp, os.path.getsize(ogg), ncues, "".join(sorted(shapes))

    report = []
    talk_of = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=a.jobs) as ex:
        for cname, lufs, tp, size, ncues, shapes in ex.map(one, todo):
            report.append((cname, lufs, tp, size, ncues, shapes))
            print("%-60s %6.1f LUFS  TP %5.1f  %6d B  %3d cues %s" % (cname, lufs if lufs is not None else 0, tp if tp is not None else 0, size, ncues, shapes), flush=True)

    # The pack's voice table, native's form (sandbox_voiced_lines_en.xml): one VoiceOver per line, one Voice per voice.
    by_key = {}
    for v, ln in jobs:
        cname = clip_name(cast, v, ln["key"])
        if os.path.exists(os.path.join(clips, cname + ".ogg")):
            by_key.setdefault(ln["key"], (ln, []))[1].append(cname)
    x = ['<?xml version="1.0" encoding="utf-8"?>',
         '<!-- Generated by tools/voice/voice_pack.py from %s and %s: synthetic voices (VoxCPM2, each designed from a written description; no real person imitated),' % (os.path.basename(a.cast), os.path.basename(a.lines)),
         '     lip sync by Rhubarb Lip Sync. Read only when battle_settings voice_lines=1 (Gameplay/Conversation/VoiceLines.cs). Ids: cwe_v_ + SHA-1 of the rendered line. -->',
         '<Base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="string">',
         '  <VoiceOvers>']
    for key, (ln, names) in by_key.items():
        x.append('    <!-- %s -->' % ln["text"].replace("--", "- -"))
        x.append('    <VoiceOver id="%s">' % key)
        x += ['      <Voice path="VoicedLines/EN/$PLATFORM/%s"%s />' % (n, ' talk="%.2f"' % talk_of[n] if n in talk_of else "") for n in names]
        x.append('    </VoiceOver>')
    x += ['  </VoiceOvers>', '</Base>', '']
    with open(os.path.join(lang, "VoicedLines", "cwe_voiced_lines_en.xml"), "w", encoding="utf-8", newline="\r\n") as f:
        f.write("\n".join(x))
    # The cast table the game casts from (Conversation/VoiceCasting.cs, voice_casting): each voice's sex, age band and classes.
    with open(os.path.join(lang, "VoicedLines", "cwe_cast.tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("accent\tname\tgender\tage\tclasses\n")
        for v in cast["voices"]:
            f.write("%s\t%s\t%s\t%s\t%s\n" % (cast["accent"], v["name"], v["gender"], v.get("age", ""), v.get("classes", "")))
    with open(os.path.join(lang, "language_data.xml"), "w", encoding="utf-8", newline="\r\n") as f:
        f.write('<?xml version="1.0" encoding="utf-8"?>\n'
                '<!-- The voice pack (tools/voice/voice_pack.py). Under ModuleData/Voice, so native\'s start-up scan of ModuleData/Languages never reads it:\n'
                '     Gameplay/Conversation/VoiceLines.cs registers it at run time when battle_settings voice_lines=1. -->\n'
                '<LanguageData id="English">\n  <VoiceFile xml_path="VoicedLines/cwe_voiced_lines_en.xml" />\n</LanguageData>\n')
    good = [r for r in report if r[1] is not None]
    if good:
        li = sorted(r[1] for r in good)
        tps = sorted(r[2] for r in good if r[2] is not None)
        print("finish done: %d clips, %d lines, %d missing; loudness median %.1f LUFS (%.1f to %.1f), true peak max %.1f dBFS; %.1f MB; %.0f s" %
              (len(report), len(by_key), len(missing), li[len(li) // 2], li[0], li[-1], tps[-1] if tps else 0,
               sum(r[3] for r in report) / 1e6, time.time() - t0))
    for m in missing:
        print("  missing (no WAV):", m)
    return 0 if report and not missing else 3


def keys(a):
    cast, voices, lines, jobs = load(a.cast, a.lines)
    for ln in lines:
        print("%s\t%s\t%s" % (ln["key"], ln["group"], ln["text"]))
    print("%d lines, %d clips" % (len(lines), len(jobs)))
    return 0


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["gen", "finish", "keys"])
    ap.add_argument("--cast", required=True)
    ap.add_argument("--lines", required=True)
    ap.add_argument("--work")
    ap.add_argument("--model")
    ap.add_argument("--out")
    ap.add_argument("--rhubarb")
    ap.add_argument("--jobs", type=int, default=4)
    ap.add_argument("--max-wps", type=float, default=3.2,
                    help="finish: slow a line spoken faster than this many words a second (atempo, never below 0.85); 0 = off")
    a = ap.parse_args()
    sys.exit({"gen": gen, "finish": finish, "keys": keys}[a.mode](a))
