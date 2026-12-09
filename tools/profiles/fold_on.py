# fold_on.py (coordinator-3, 2026-12-03; 0.2 audit B2): turn proven Play keys on in the shipping profile AND the code default,
# so check_settings_profile still agrees. Input: a TSV with key, value, proof (a "Fold ON" table's rows). For each key it rewrites
# "key=<old>" in battle_settings.shipping.txt to the new value, prefixes a comment line with the proof, and rewrites the default
# in BattleSettings.cs's Int("key", d) / Float("key", d) call. Refuses a key it can't find in both. Prints what it changed.
# Usage: python -I tools/profiles/fold_on.py <fold_on.tsv>
import re
import sys
from pathlib import Path

root = Path(__file__).resolve().parent.parent.parent
prof = root / "CalradiaWorldEngine" / "battle_settings.shipping.txt"
code = root / "CalradiaWorldEngine" / "src" / "BattleSettings.cs"
rows = [l.split("\t") for l in Path(sys.argv[1]).read_text(encoding="utf-8").splitlines() if l.strip() and not l.startswith("key\t")]
pt = prof.read_text(encoding="utf-8")
ct = code.read_text(encoding="utf-8")
done, bad = [], []
for k, v, proof in ((r[0], r[1], r[2]) for r in rows):
    pm = re.search(rf"(?m)^{re.escape(k)}=(.*)$", pt)
    cm = re.search(rf'(Int|Float)\("{re.escape(k)}",\s*([-0-9.]+)f?\)', ct)
    if not pm or not cm:
        bad.append(k); continue
    old = pm.group(1).strip()
    pt = pt[:pm.start()] + f"# 0.2 fold (coordinator-3 12-03): ON from Play, proof {proof}\n{k}={v}" + pt[pm.end():]
    num = v if cm.group(1) == "Int" else (v if "." in v else v + "")
    newcall = f'{cm.group(1)}("{k}", {num}{"f" if cm.group(1) == "Float" else ""})'
    ct = ct[:cm.start()] + newcall + ct[cm.end():]
    done.append(f"{k}: {old} -> {v}")
if bad:
    print("NOT FOUND (left alone):", " ".join(bad))
prof.write_text(pt, encoding="utf-8", newline="\n")
code.write_text(ct, encoding="utf-8", newline="\n")
print(f"{len(done)} keys folded")
for d in done:
    print(" ", d)
