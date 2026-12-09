"""Does the voice table the module ships list clips for the talk lines? (R-94, 11-27: the shipped table listed 33 lines, so no overheard line ever had a clip.)

    python -I tools/voice/check_voice_table.py [<cwe_voiced_lines_en.xml>] [--min-vlandia N] [--clips <EN/PC dir>]
    python -I tools/voice/check_voice_table.py --selftest

Reads the table (default: the repo's CalradiaWorldEngine/ModuleData/Voice/.../cwe_voiced_lines_en.xml) and each culture's talk table
(CalradiaWorldEngine/ModuleData/AmbientTalk/<culture>.tsv), and prints, per culture, how many talk lines (without a {fact} frame) have a take in a voice
of that accent. With --clips, also counts takes whose .ogg or .xml lip sync is missing from that folder (the game skips those). Exit 0 on PASS, 1 on FAIL.
PASS needs at least --min-vlandia (default 200) Vlandian lines with a take, and with --clips no take missing on disk.
"""
import hashlib
import os
import re
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
TABLE = os.path.join(REPO, "CalradiaWorldEngine", "ModuleData", "Voice", "ModuleData", "Languages", "VoicedLines", "cwe_voiced_lines_en.xml")
TALK = os.path.join(REPO, "CalradiaWorldEngine", "ModuleData", "AmbientTalk")
ACCENT = {"vlandia": "vlandian", "battania": "battanian", "empire": "imperial", "sturgia": "sturgian", "khuzait": "khuzait", "aserai": "aserai", "nord": "nord"}


def key(text):
    t = re.sub(r"^\{=[^}]*\}", "", text)
    t = re.sub(r"<[^>]*>", "", t)
    t = " ".join(t.split()).lower()
    return "cwe_v_" + hashlib.sha1(t.encode("utf-8")).hexdigest()[:8]


def read_table(path):
    """{key: [(accent, clip file stem)]}"""
    out = {}
    for vo in ET.parse(path).getroot().iter("VoiceOver"):
        for v in vo.iter("Voice"):
            stem = v.get("path").split("/")[-1]
            accent = stem.split("_cwe_v_")[0].rsplit("_", 3)[0]
            out.setdefault(vo.get("id"), []).append((accent, stem))
    return out


def talk_keys(path):
    keys = []
    with open(path, encoding="utf-8") as f:
        for raw in f:
            if raw.startswith("#") or not raw.strip():
                continue
            c = raw.rstrip("\r\n").split("\t")
            if len(c) >= 7 and c[0] != "set" and "{" not in c[6]:
                keys.append(key(c[6]))
    return keys


def check(table_path, talk_dir, min_vlandia, clips):
    table = read_table(table_path)
    out, ok = ["table %s: %d lines" % (table_path, len(table))], True
    for culture, accent in ACCENT.items():
        p = os.path.join(talk_dir, culture + ".tsv")
        if not os.path.exists(p):
            continue
        keys = talk_keys(p)
        have = sum(1 for k in keys if any(a == accent for a, _ in table.get(k, [])))
        out.append("  %-9s %3d talk lines, %3d with a take in a %s voice" % (culture, len(keys), have, accent))
        if culture == "vlandia" and have < min_vlandia:
            ok = False
            out.append("FAIL: only %d Vlandian lines have a take (need %d): no overheard line could play" % (have, min_vlandia))
    if clips:
        missing = [s for takes in table.values() for _, s in takes if not (os.path.exists(os.path.join(clips, s + ".ogg")) and os.path.exists(os.path.join(clips, s + ".xml")))]
        out.append("  takes missing from %s: %d" % (clips, len(missing)))
        if missing:
            ok = False
            out.append("FAIL: %d listed takes have no .ogg + lip sync file there (e.g. %s)" % (len(missing), missing[0]))
    out.append("PASS" if ok else "FAIL")
    return ok, out


def main(argv):
    if "--selftest" in argv:
        assert key("Morning to you.") == key("  morning   to you. "), "key folds case and spaces"
        assert re.fullmatch(r"cwe_v_[0-9a-f]{8}", key("x"))
        print("selftest ok")
        return 0
    paths = [a for a in argv[1:] if not a.startswith("--") and not (argv[argv.index(a) - 1] in ("--min-vlandia", "--clips"))]
    mn = int(argv[argv.index("--min-vlandia") + 1]) if "--min-vlandia" in argv else 200
    clips = argv[argv.index("--clips") + 1] if "--clips" in argv else None
    ok, out = check(paths[0] if paths else TABLE, TALK, mn, clips)
    print("\n".join(out))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
