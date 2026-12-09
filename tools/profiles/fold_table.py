# fold_table.py (coordinator-3, 2026-12-03; 0.2 audit B2/B3): which Play-overlay keys can fold into the shipping profile.
# For every key of a Play overlay whose value differs from shipping, it collects the switch's own comment, finds run ids
# (2026MMDD_HHMMSS) and words of proof in it, and sorts the key into PROVEN (a run id and a pass word), CLAIMED (a run id, no
# pass word) or UNPROVEN. Writes a TSV for the review; it changes nothing.
# Usage: python -I tools/profiles/fold_table.py <overlay.txt> <out.tsv> [<shipping.txt>]
import re
import sys
from pathlib import Path

ov, out = Path(sys.argv[1]), Path(sys.argv[2])
here = Path(__file__).resolve().parent
ship = Path(sys.argv[3]) if len(sys.argv) > 3 else here.parent.parent / "CalradiaWorldEngine" / "battle_settings.shipping.txt"
KEY = re.compile(r"^([A-Za-z_]\w*)=(.*)$")
RUN = re.compile(r"\b20\d{6}_\d{6}\b")
PASS = re.compile(r"\b(PASS|PASSED|proven|proved|passes|clean)\b", re.I)
FAIL = re.compile(r"\b(FAIL|FAILED|VOID|crash|not proven|unproven|no run)\b", re.I)

def read(p):
    vals, notes, block = {}, {}, []
    for ln in p.read_text(encoding="utf-8-sig").split("\n"):
        s = ln.strip()
        if s.startswith("#"):
            block.append(s.lstrip("#").strip()); continue
        m = KEY.match(s)
        if m:
            vals[m.group(1)] = m.group(2).strip(); notes[m.group(1)] = " ".join(block); block = []; continue
        if not s:
            block = []
    return vals, notes

sv, sn = read(ship)
pv, _ = read(ov)
rows = []
for k in sorted(pv):
    if sv.get(k) == pv[k]:
        continue
    note = sn.get(k, "")
    runs = RUN.findall(note)
    status = "PROVEN" if runs and PASS.search(note) and not FAIL.search(note) else ("CLAIMED" if runs else "UNPROVEN")
    rows.append((k, sv.get(k, "(absent)"), pv[k], status, " ".join(dict.fromkeys(runs)), note[:300].replace("\t", " ")))
with out.open("w", encoding="utf-8", newline="\n") as f:
    f.write("key\tshipping\tplay\tstatus\truns\tcomment\n")
    for r in rows:
        f.write("\t".join(r) + "\n")
from collections import Counter
c = Counter(r[3] for r in rows)
print(f"{len(rows)} keys differ: " + ", ".join(f"{k} {v}" for k, v in sorted(c.items())))
