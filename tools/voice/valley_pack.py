"""The valley voice pack is generated, not committed (CLAUDE.md section 5): this holds its manifest, its deploy and its check (R-94, relay 11-27).

    python -I tools/voice/valley_pack.py manifest [--pack <dir>]          # (re)write tools/voice/valley_pack_manifest.tsv from the pack
    python -I tools/voice/valley_pack.py deploy --module <Name> [--pack <dir>] [--game <dir>]
                                                                           # copy the pack into Modules/<Name>/ModuleData/Voice, then verify it
    python -I tools/voice/valley_pack.py verify <module or staged folder>   # table lists no missing clip; every manifest file present, hash equal
    python -I tools/voice/valley_pack.py --selftest

The pack is C:\\Users\\tjgg2\\cwe_voice\\pack_valley\\Voice (tools/voice/ambient_pack.py + voice_pack.py made it). The manifest names every file in it (size and
SHA-256; .xml files are hashed with CRLF folded to LF, so a repo checkout's table matches). Nothing is deleted from a module; files that differ are replaced.
Never run beside a game that has the module loaded. Exit 0 on PASS, 1 on FAIL.
"""
import hashlib
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
MANIFEST = os.path.join(HERE, "valley_pack_manifest.tsv")
REPO_VOICE = os.path.join(os.path.dirname(os.path.dirname(HERE)), "CalradiaWorldEngine", "ModuleData", "Voice")
PACK_DEFAULT = r"C:\Users\tjgg2\cwe_voice\pack_valley\Voice"
GAME_DEFAULT = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
VOICE = "ModuleData/Voice"
TABLE = "ModuleData/Languages/VoicedLines/cwe_voiced_lines_en.xml"
NAME = "valley"
GENERATOR = "b95424c6"
MADE = "2026-11-24 20:27"


def digest(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        data = f.read()
    if path.lower().endswith(".xml"):
        data = data.replace(b"\r\n", b"\n")
    h.update(data)
    return len(data), h.hexdigest()


def walk(root):
    out = []
    for d, _, files in os.walk(root):
        for f in files:
            out.append(os.path.relpath(os.path.join(d, f), root).replace("\\", "/"))
    return sorted(out)


def write_manifest(pack):
    files = walk(pack)
    clips = sum(1 for f in files if f.endswith(".ogg"))
    lines = ["# R-94 valley voice pack manifest (tools/voice/valley_pack.py): generated, never committed; deploy copies it, verify checks it.",
             "# pack: %s | generator commit: %s | made: %s | clips: %d | files: %d" % (NAME, GENERATOR, MADE, clips, len(files)),
             "# path (under ModuleData/Voice)\tsize\tsha256 (.xml with CRLF folded to LF)"]
    for rel in files:
        size, h = digest(os.path.join(pack, rel))
        lines.append("%s\t%d\t%s" % (rel, size, h))
    with open(MANIFEST, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print("wrote %s: %d files, %d clips" % (MANIFEST, len(files), clips))


def read_manifest(path=MANIFEST):
    head, rows = "", []
    with open(path, encoding="utf-8") as f:
        for raw in f:
            raw = raw.rstrip("\n")
            if raw.startswith("# pack:"):
                head = raw
            if raw.startswith("#") or not raw:
                continue
            p, size, h = raw.split("\t")
            rows.append((p, int(size), h))
    return head, rows


def table_faults(voice_dir):
    """Clips the table lists that are not on disk with their lip sync."""
    table = os.path.join(voice_dir, TABLE)
    if not os.path.isfile(table):
        return ["no table at " + table]
    pc = os.path.join(voice_dir, "ModuleData/Languages/VoicedLines/EN/PC")
    bad = []
    for v in ET.parse(table).getroot().iter("Voice"):
        stem = v.get("path").split("/")[-1]
        for ext in (".ogg", ".xml"):
            if not os.path.isfile(os.path.join(pc, stem + ext)):
                bad.append("missing " + stem + ext)
    return bad


def verify(voice_dir, quiet=False):
    """The faults of a module's Voice folder against the table and the manifest (empty when it passes)."""
    faults = table_faults(voice_dir)
    head, rows = read_manifest()
    for rel, size, h in rows:
        p = os.path.join(voice_dir, rel)
        if not os.path.isfile(p):
            faults.append("not deployed: " + rel)
            continue
        s, hh = digest(p)
        if s != size or hh != h:
            # the 156 Sargot-slice clips are also in git; a build copies that older take over the pack's (same lines, same keys): accepted
            r = os.path.join(REPO_VOICE, rel)
            if os.path.isfile(r) and digest(r) == (s, hh):
                continue
            faults.append("hash differs: " + rel)
    if not quiet:
        print("%s; %d manifest files; %d faults%s" % (head[2:], len(rows), len(faults), "".join("\n  " + x for x in faults[:20])))
    return faults


def deploy(pack, module_dir):
    voice = os.path.join(module_dir, VOICE.replace("/", os.sep))
    _, rows = read_manifest()
    copied = same = 0
    for rel, size, h in rows:
        src, dst = os.path.join(pack, rel), os.path.join(voice, rel)
        if os.path.isfile(dst) and digest(dst) == (size, h):
            same += 1
            continue
        if digest(src) != (size, h):
            sys.exit("the pack's %s does not match the manifest (re-run `manifest` only if the pack was remade on purpose)" % rel)
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        shutil.copyfile(src, dst)
        copied += 1
    print("deployed into %s: %d copied, %d already there" % (voice, copied, same))
    return voice


def game_running():
    try:
        return "Bannerlord.exe" in subprocess.run(["tasklist", "/FI", "IMAGENAME eq Bannerlord.exe", "/NH"], capture_output=True, text=True).stdout
    except OSError:
        return False


def arg(argv, name, default=None):
    return argv[argv.index(name) + 1] if name in argv else default


def main(argv):
    if "--selftest" in argv:
        import tempfile
        with tempfile.TemporaryDirectory() as d:
            a, b = os.path.join(d, "a.xml"), os.path.join(d, "b.xml")
            open(a, "wb").write(b"<x>\r\n</x>\r\n")
            open(b, "wb").write(b"<x>\n</x>\n")
            assert digest(a) == digest(b), "CRLF folded"
        print("selftest ok")
        return 0
    cmd = argv[1] if len(argv) > 1 else ""
    pack = arg(argv, "--pack", PACK_DEFAULT)
    if cmd == "manifest":
        write_manifest(pack)
        return 0
    if cmd == "deploy":
        module = arg(argv, "--module")
        if not module:
            print(__doc__)
            return 2
        if game_running():
            print("refusing: a game is running")
            return 1
        mdir = os.path.join(arg(argv, "--game", GAME_DEFAULT), "Modules", module)
        if not os.path.isdir(mdir):
            print("no module folder " + mdir)
            return 1
        voice = deploy(pack, mdir)
        ok = not verify(voice)
        # the talk-line coverage of the deployed table, clips on disk
        r = subprocess.run([sys.executable, "-I", os.path.join(HERE, "check_voice_table.py"), os.path.join(voice, TABLE),
                            "--clips", os.path.join(voice, "ModuleData/Languages/VoicedLines/EN/PC")])
        return 0 if ok and r.returncode == 0 else 1
    if cmd == "verify" and len(argv) > 2:
        root = argv[2]
        voice = root if os.path.isfile(os.path.join(root, TABLE)) else os.path.join(root, VOICE.replace("/", os.sep))
        return 1 if verify(voice) else 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
