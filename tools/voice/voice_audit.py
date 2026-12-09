"""Offline audit of a voice pack (R-94 voice variety, tools/design/VOICE_VARIETY.md): clips per voice, pace (words a second), outliers.
Reads only.  python -I tools/voice/voice_audit.py <pack>/ModuleData/Languages <out.tsv>"""
import os, re, struct, sys, statistics, collections

root = sys.argv[1]  # ...\ModuleData\Voice\ModuleData\Languages
out = sys.argv[2]
xml = open(os.path.join(root, "VoicedLines", "cwe_voiced_lines_en.xml"), encoding="utf-8").read()
text_of = {}
talk_of = {}
for m in re.finditer(r"<!--\s*(.*?)\s*-->\s*<VoiceOver id=\"([^\"]+)\">(.*?)</VoiceOver>", xml, re.S):
    text, vid, body = m.group(1), m.group(2), m.group(3)
    for p in re.findall(r'path="([^"]+)"', body):
        text_of[os.path.basename(p)] = text
    for p, s in re.findall(r'path="([^"]+)" talk="([\d.]+)"', body):
        talk_of[os.path.basename(p)] = float(s)   # D162: a clip with a silent tail; its words' length

def ogg_seconds(path):
    with open(path, "rb") as f:
        data = f.read()
    rate = 48000
    i = data.find(b"\x01vorbis")
    if i >= 0:
        rate = struct.unpack("<I", data[i + 12:i + 16])[0]
    j = data.rfind(b"OggS")
    gran = struct.unpack("<q", data[j + 6:j + 14])[0]
    return gran / float(rate)

clipdir = os.path.join(root, "VoicedLines", "EN", "PC")
rows = []
for fn in os.listdir(clipdir):
    if not fn.endswith(".ogg"):
        continue
    stem = fn[:-4]
    parts = stem.split("_")
    accent, gender, persona, voice = parts[0], parts[1], parts[2], parts[3]
    text = text_of.get(stem, "")
    words = len(re.findall(r"[A-Za-z']+", text))
    secs = talk_of.get(stem) or ogg_seconds(os.path.join(clipdir, fn))
    rows.append((accent + "/" + voice, gender, secs, words, text, fn))

by = collections.defaultdict(list)
for r in rows:
    by[r[0]].append(r)
lines = ["voice\tgender\tclips\tmedian_wps\tp10\tp90\tslow(<1.7)\tfast(>3.6)\tlong(>9s)"]
odd = []
for v, rs in sorted(by.items()):
    wps = [r[3] / r[2] for r in rs if r[2] > 0.3 and r[3] >= 3]
    if not wps:
        continue
    wps.sort()
    slow = [r for r in rs if r[2] > 0.3 and r[3] >= 3 and r[3] / r[2] < 1.7]
    fast = [r for r in rs if r[2] > 0.3 and r[3] >= 3 and r[3] / r[2] > 3.6]
    long_ = [r for r in rs if r[2] > 9]
    lines.append("%s\t%s\t%d\t%.2f\t%.2f\t%.2f\t%d\t%d\t%d" % (v, rs[0][1], len(rs), statistics.median(wps), wps[len(wps) // 10], wps[len(wps) * 9 // 10], len(slow), len(fast), len(long_)))
    for r in slow + fast + long_:
        odd.append("%s\t%.1fs\t%dw\t%.2f wps\t%s" % (r[0], r[2], r[3], r[3] / max(r[2], 0.01), r[4][:90]))
with open(out, "w", encoding="utf-8", newline="\n") as f:
    f.write("\n".join(lines) + "\n\n# odd clips\n" + "\n".join(sorted(set(odd))) + "\n")
print("%d clips, %d voices, %d odd; texts matched %d" % (len(rows), len(by), len(set(odd)), sum(1 for r in rows if r[4])))
