"""Fail on control characters in source (CLAUDE.md section 1, rung 2: the cheapest check that would have caught it).

A shell or `python -c` edit that meant a backslash escape can write the raw control character instead: tools/world/bake_entities.py
line 250 carried a literal backspace (0x08) where the regex meant \\b, from hybrid commit 3c4e134e (2026-11), so FLOAT_KEEP's
`_set` branch never matched. Memory: python-c-escape-trap, bash-heredoc-backslashes.

Every git-tracked *.py, *.cs and *.ps1 file under tools/ and CalradiaWorldEngine/src/ is read as bytes; any byte under 0x20 other
than tab, LF and CR is reported as file:line with its code. Exit 1 if any, else 0.

    python -I tools/check_control_chars.py            # the repository this file sits in
    python -I tools/check_control_chars.py --self-test
"""
import os
import subprocess
import sys

EXTS = ('.py', '.cs', '.ps1')
ROOTS = ('tools/', 'CalradiaWorldEngine/src/')
ALLOWED = {9, 10, 13}


def bad_lines(data):
    """[(line number, sorted codes, the line's start)] for each line holding a disallowed control byte."""
    out = []
    for n, line in enumerate(data.split(b'\n'), 1):
        codes = sorted({c for c in line if c < 32 and c not in ALLOWED})
        if codes:
            out.append((n, codes, line[:90]))
    return out


def tracked(repo):
    r = subprocess.run(['git', '-C', repo, 'ls-files', '-z'], capture_output=True, check=True)
    return [p for p in r.stdout.decode('utf-8', 'replace').split('\0')
            if p.endswith(EXTS) and p.startswith(ROOTS)]


def main(repo):
    found = 0
    files = tracked(repo)
    for rel in files:
        try:
            data = open(os.path.join(repo, rel), 'rb').read()
        except OSError:
            continue   # listed but not checked out (sparse tree)
        for n, codes, head in bad_lines(data):
            found += 1
            print(f'{rel}:{n}: control character {", ".join(f"0x{c:02x}" for c in codes)} in {head!r}')
    print(f'check_control_chars: {len(files)} files, {found} line(s) with control characters'
          + (' -- FAIL (an escape written raw? see the docstring)' if found else ''))
    return 1 if found else 0


def self_test():
    bs = bytes([92])   # a backslash, written so no shell or editor can turn it into anything else
    assert bad_lines(b"x = re.compile(r'_set" + bs + b"b')\n") == []                    # the escape as text: fine
    assert bad_lines(b"x = 1\ty = 2\r\n") == []                                         # tab, CR, LF: fine
    assert bad_lines(b"ok\nx = re.compile(r'_set\x08')\n") == [(2, [8], b"x = re.compile(r'_set\x08')")]   # the backspace
    assert [b[1] for b in bad_lines(b'a\x00b\x1bc\x0cd\n')] == [[0, 12, 27]]           # NUL, form feed, ESC on one line
    print('check_control_chars self-test: PASS')
    return 0


if __name__ == '__main__':
    if '--self-test' in sys.argv[1:]:
        sys.exit(self_test())
    sys.exit(main(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
