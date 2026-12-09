"""check_test_module_settings: a stale feature switch in a test module's file fails; comments and test-only keys pass.
python -I tools/tests/test_test_module_settings.py"""
import os
import sys
import tempfile

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
import check_test_module_settings as c  # noqa: E402

fails = 0


def check(name, ok):
    global fails
    print(("PASS " if ok else "FAIL ") + name)
    fails += 0 if ok else 1


A = c.allowed_keys()
check("the allow list holds the test-only keys", {"castle_bribe_auto", "long_frame_ms"} <= A)
check("no feature switch is allowed", not ({"terrain_ring", "battle_size", "pop_view"} & A))
check("the 11-05 block fails on terrain_ring", ("terrain_ring", "0") in c.stale("# x\nbattle_size=2000\nterrain_ring=0\n", A))
check("comments, blanks and a test-only key pass", c.stale("# terrain_ring=0\n\n  # a\nlong_frame_ms=100\n", A) == [])
check("a line with no name before '=' is not a key", c.stale("=1\n", A) == [])
with tempfile.TemporaryDirectory() as d:
    for m, text in (("Clean", "# only comments\n"), ("Stale", "terrain_ring=0\n")):
        os.makedirs(os.path.join(d, "Modules", m))
        open(os.path.join(d, "Modules", m, "battle_settings.txt"), "w", encoding="utf-8").write(text)
    nb = os.path.join(d, "nobackups")
    os.makedirs(nb)
    check("a clean module exits 0", c.main(["Clean", "--game", d, "--backup-root", nb]) == 0)
    check("a stale module exits 1", c.main(["Stale", "--game", d, "--backup-root", nb]) == 1)
    check("a module with no file exits 0", c.main(["Missing", "--game", d, "--backup-root", nb]) == 0)
    # 12-01: a run script's stale backup (gen_run.py's hybrid_battle_settings.backup.txt) put Hybrid's 74 keys back
    br = os.path.join(d, "fb2")
    os.makedirs(os.path.join(br, "rm89", "deep"))
    open(os.path.join(br, "rm89", "hybrid_battle_settings.backup.txt"), "w", encoding="utf-8").write("# stripped\nlong_frame_ms=100\n")
    check("a stripped backup passes", c.main(["Clean", "--game", d, "--backup-root", br]) == 0)
    stale_bak = os.path.join(br, "rm89", "deep", "hybrid_battle_settings.backup.txt")
    open(stale_bak, "w", encoding="utf-8").write("terrain_ring=0\nbattle_size=2000\n")
    check("a backup with feature keys two folders down fails", c.main(["Clean", "--game", d, "--backup-root", br]) == 1)
    check("--file passes a clean file", c.main(["--file", os.path.join(br, "rm89", "hybrid_battle_settings.backup.txt")]) == 0)
    check("--file fails a stale backup", c.main(["--file", stale_bak]) == 1)
    check("a missing backup root is skipped", c.main(["Clean", "--game", d, "--backup-root", os.path.join(d, "none")]) == 0)
print("ALL PASS" if not fails else f"{fails} FAILED")
sys.exit(1 if fails else 0)
