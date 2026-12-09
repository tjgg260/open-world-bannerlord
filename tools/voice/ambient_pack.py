"""Ambient talk's voice pack (R-94, tools/design/AMBIENT_TALK.md).

Joins a culture's conversation lines (the voice lane's sargot_lines.tsv) and the ambient line table
(CalradiaWorldEngine/ModuleData/ambient_talk.tsv) into one line table and one cast for voice_pack.py, so the pack's one
voice table holds both and the conversation clips already made are reused by hash, not made again. Each ambient line is
voiced by every voice of the cast whose role may say it (a body line by its speaker's roles): towns -> the town voices
(towns1, towns2, townsold1, townsold2), merchant, guard, keeper -> theirs, any -> all.

    python -I tools/voice/ambient_pack.py prepare --cast tools/voice/sargot_cast.json --lines tools/voice/sargot_lines.tsv
        --ambient CalradiaWorldEngine/ModuleData/ambient_talk.tsv --out <dir>      # writes <dir>/cast.json and <dir>/lines.tsv
    python -I tools/voice/ambient_pack.py count ...same...                          # clips and words, no files written
    --only tools/voice/ambient_slice_sargot.txt                                     # voice only an approved slice of the table

Then voice_pack.py gen/finish with --cast <dir>/cast.json --lines <dir>/lines.tsv (in a queue slot: the GPU).
No game, no GPU, no network here.
"""
import argparse
import json
import os
import re
import sys


def read_tsv(path):
    rows = []
    with open(path, encoding="utf-8") as f:
        head = None
        for raw in f:
            raw = raw.rstrip("\r\n")
            if not raw.strip() or raw.lstrip().startswith("#"):
                continue
            cells = raw.split("\t")
            if head is None:
                head = cells
                continue
            rows.append(dict(zip(head, cells)))
    return rows


def voices_for(cast, roles):
    out = []
    for v in cast["voices"]:
        if "any" in roles or v["role"] in roles:
            out.append(v["name"])
    return out


SLOT = re.compile(r"\{([a-z0-9]+)\}")


def frame_parts(text):
    """The words of a frame said as clips of their own, as AmbientTalkFrames.Split cuts them (the same strings, so the same keys)."""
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
        i = c + 1
        while i < len(text) and text[i] in ".,!?; ":
            i += 1
    return out


OUTSIDE = {"road", "village", "field", "vines", "pasture", "mill", "inn", "anywhere"}


def outside_town(r):
    """A row of an ambient table that can be said outside a town: an opener or closer, or one naming a place of the country (or `anywhere`)."""
    if r["part"] in ("open", "close"):
        return True
    toks = {x.lstrip("!") for t in r["when"].split() for x in t.split("|") if not x.startswith("!")}
    return bool(toks & OUTSIDE)


def names_around(names_path, centre_id, near, kinds=("town", "castle", "village")):
    """The settlements within `near` map units of a settlement (by id), nearest first, plus the kingdoms and the time words: a region's names."""
    rows = read_tsv(names_path)
    by = {r["id"]: r for r in rows}
    c = by[centre_id]
    cx, cy = float(c["x"]), float(c["y"])
    picked = []
    for r in rows:
        if r["kind"] in ("kingdom", "when"):
            picked.append((0.0, r))
        elif r["kind"] in kinds:
            d = ((float(r["x"]) - cx) ** 2 + (float(r["y"]) - cy) ** 2) ** 0.5
            if d <= near:
                picked.append((d, r))
    picked.sort(key=lambda t: t[0])
    return [r for _, r in picked]


def near_names(names_path, culture, near):
    """The names a culture's voices say: every town, castle and kingdom, the time words, and the villages within `near` map units
    of one of the culture's own settlements, nearest first (a pack can be cut short at any count and still hold the likeliest)."""
    rows = read_tsv(names_path)
    own = [(float(r["x"]), float(r["y"])) for r in rows if r["culture"] == culture and r["kind"] in ("town", "castle", "village")]
    picked = []
    for r in rows:
        if r["kind"] in ("kingdom", "when"):
            picked.append((0.0, r))
            continue
        x, y = float(r["x"]), float(r["y"])
        d = min(((x - ox) ** 2 + (y - oy) ** 2) ** 0.5 for ox, oy in own) if own else 1e9
        if r["kind"] == "lord":
            # a culture's own lords, and the lords whose clan's fief lies near its lands (the ones its towns could know)
            hx, hy = float(r["x"]), float(r["y"])
            dl = min(((hx - ox) ** 2 + (hy - oy) ** 2) ** 0.5 for ox, oy in own) if own and (hx or hy) else 1e9
            if r["culture"] == culture or dl <= near:
                picked.append((dl if r["culture"] != culture else 0.0, r))
            continue
        if r["kind"] in ("town", "castle") or d <= near:
            picked.append((d, r))
    picked.sort(key=lambda t: t[0])
    return [r for _, r in picked]


def build(a):
    with open(a.cast, encoding="utf-8") as f:
        cast = json.load(f)
    base = read_tsv(a.lines)
    if a.base_skip:
        # another culture's town: the conversation lines that name a place of their own (Sargot's lore) are left out
        base = [r for r in base if a.base_skip not in r["text"]]
    amb = read_tsv(a.ambient)
    if a.outside_town:
        # the first voicing of a valley: only what can be said outside a town (a bare road, a field, a mill, an inn's yard)
        amb = [r for r in amb if outside_town(r)]
    if a.only:
        # voice only these texts (one per line): a slice the user approved, out of a whole culture's table
        with open(a.only, encoding="utf-8") as f:
            keep = {l.strip() for l in f if l.strip()}
        if a.also:
            with open(a.also, encoding="utf-8") as f:
                keep |= {l.strip() for l in f if l.strip()}
        missing = keep - {r["text"] for r in amb}
        if missing:
            raise SystemExit("--only names lines the table does not hold: %r" % sorted(missing)[:5])
        amb = [r for r in amb if r["text"] in keep]
    groups = dict(cast["groups"])
    lines = [(r["group"], r["text"], r.get("spoken", ""), r.get("who and where", "")) for r in base]
    texts = {r["text"] for r in base}
    problems = []
    for r in amb:
        roles_col = r["roles"].strip().lower()
        if r["kind"] == "convo" and r["part"] == "body":
            ab = roles_col.split("/")
            roles_col = ab[0] if r["speaker"].strip().upper() == "A" else ab[1]
        roles = [x for x in re.split(r"[,\s]+", roles_col) if x]
        names = voices_for(cast, roles)
        if not names:
            if not a.skip_unvoiced:
                problems.append("no voice in the cast may say: %r (%s)" % (r["text"], roles_col))
            continue
        g = "amb_" + "_".join(sorted(set(names)))
        groups[g] = sorted(set(names), key=lambda n: [v["name"] for v in cast["voices"]].index(n))
        said = frame_parts(r["text"]) if SLOT.search(r["text"]) else [r["text"]]
        for words in said:
            if words in texts:
                # the same words already in the table: one key, one text
                if not SLOT.search(r["text"]):
                    problems.append("note: %r is in both tables (one key; voiced in the conversation table's voices only)" % words)
                continue
            texts.add(words)
            lines.append((g, words, "", "ambient %s/%s %s%s" % (r["set"], r["part"], r["when"], " (a frame's words)" if SLOT.search(r["text"]) else "")))
    if a.names:
        everyone = [v["name"] for v in cast["voices"]]
        groups["amb_names"] = everyone
        only_names = None
        if a.names_only:
            with open(a.names_only, encoding="utf-8") as f:
                only_names = {l.strip() for l in f if l.strip()}
        around = names_around(a.names, a.around, a.near) if a.around else near_names(a.names, a.culture, a.near)
        for r in around:
            if only_names is not None and r["id"] not in only_names:
                continue
            if r["spoken"] in texts:
                continue
            texts.add(r["spoken"])
            lines.append(("amb_names", r["spoken"], "", "ambient name %s %s" % (r["kind"], r["id"])))
    cast2 = dict(cast)
    cast2["groups"] = groups
    cast2["_about"] = cast.get("_about", "") + " | joined with ambient_talk.tsv by tools/voice/ambient_pack.py (R-94)."
    return cast2, lines, problems


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["prepare", "count"])
    ap.add_argument("--cast", required=True)
    ap.add_argument("--lines", required=True)
    ap.add_argument("--ambient", required=True)
    ap.add_argument("--out")
    ap.add_argument("--only", help="a text file of lines: voice only these (an approved slice)")
    ap.add_argument("--base-skip", help="leave out the conversation lines holding this text (another culture: Sargot's lore)")
    ap.add_argument("--skip-unvoiced", action="store_true", help="a partial cast (the imperial high register's merchant): lines no voice of it may say are skipped")
    ap.add_argument("--names", help="names.tsv: also voice the names this culture's frames may say")
    ap.add_argument("--culture", help="the culture id whose villages are near (with --names)")
    ap.add_argument("--also", help="with --only: more lines to voice (the joins' audition frames)")
    ap.add_argument("--names-only", help="a text file of name ids: voice only these names (an approved audition)")
    ap.add_argument("--outside-town", action="store_true", help="only the lines that can be said outside a town (a valley's first voicing)")
    ap.add_argument("--around", help="with --names: the names within --near map units of this settlement id (a region), not of a whole culture")
    ap.add_argument("--near", type=float, default=120.0, help="villages within this many map units of the culture's settlements")
    a = ap.parse_args()
    cast, lines, problems = build(a)
    for p in problems:
        print(p)
    if any(not p.startswith("note:") for p in problems):
        return 2
    clips = sum(len(cast["groups"][g]) for g, *_ in lines)
    amb = [(g, t) for g, t, _, w in lines if w.startswith("ambient ")]
    nm = [(g, t) for g, t, _, w in lines if w.startswith("ambient name ")]
    fr = [(g, t) for g, t, _, w in lines if w.endswith("(a frame's words)")]
    if nm or fr:
        print("frames: %d word parts (%d clips); names: %d (%d clips, about %.0f min of GPU at 2 s a short clip)"
              % (len(fr), sum(len(cast["groups"][g]) for g, _ in fr), len(nm), sum(len(cast["groups"][g]) for g, _ in nm),
                 sum(len(cast["groups"][g]) for g, _ in nm) * 2.0 / 60))
    amb_clips = sum(len(cast["groups"][g]) for g, _ in amb)
    words = sum(len(re.findall(r"[A-Za-z0-9']+", t)) * len(cast["groups"][g]) for g, t in amb)
    print("lines %d (ambient %d), clips %d (ambient %d, %d words voiced; at 4.4 s a clip about %.0f min of GPU for the ambient ones)"
          % (len(lines), len(amb), clips, amb_clips, words, amb_clips * 4.4 / 60))
    if a.mode == "count":
        return 0
    if not a.out:
        print("--out is needed to prepare")
        return 2
    os.makedirs(a.out, exist_ok=True)
    with open(os.path.join(a.out, "cast.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(cast, f, indent=1, ensure_ascii=False)
    with open(os.path.join(a.out, "lines.tsv"), "w", encoding="utf-8", newline="\n") as f:
        f.write("group\ttext\tspoken\twho and where\n")
        for g, t, s, w in lines:
            f.write("%s\t%s\t%s\t%s\n" % (g, t, s, w))
    print("wrote", os.path.join(a.out, "cast.json"), "and lines.tsv")
    return 0


if __name__ == "__main__":
    sys.exit(main())
