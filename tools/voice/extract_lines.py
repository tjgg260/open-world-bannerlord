#!/usr/bin/env python3
"""Every line of dialogue the mod adds, for voicing: tools/voice/lines.tsv (tools/design/VOICE_LIPSYNC.md).

    py -3 tools/voice/extract_lines.py [--residual] [--native-xml <file>...]

A small C# reader, no compiler. It tokenises CalradiaWorldEngine/src (tests excluded) and:

  1. finds the dialogue calls (AddDialogLine, AddPlayerLine, AddRepeatablePlayerLine, AddDialogLineMultiAgent, NpcLine,
     PlayerLine, PlayerOption) and reads their text argument;
  2. follows what a "{=!}{CWE_X}" shell says: every SetTextVariable("CWE_X", expr), and through expr the helpers, locals,
     fields, arrays, ternaries, switches and interpolated strings it comes from (most of our spoken text is bare C#
     strings reached this way, so counting "{=id}" strings alone misses it);
  3. lists every other "{=id}" string (quest logs, menus, messages) as speaker "none", and the data file lines.

--residual prints prose literals nothing above reached, for checking by eye that no speech was missed.

Static reading: a line's text is what the source could say, not what a run has said. A hole is written {$expr}.
"""
import argparse
import collections
import glob
import hashlib
import os
import re
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SRC = os.path.join(ROOT, "CalradiaWorldEngine", "src")
MODULE_DATA = os.path.join(ROOT, "CalradiaWorldEngine", "ModuleData")
OUT = os.path.join(ROOT, "tools", "voice", "lines.tsv")
GAME = r"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord"
NATIVE_VOICE_XML = [os.path.join(GAME, "Modules", m, "ModuleData", "Languages", "VoicedLines", f) for m, f in
                    (("SandBox", "sandbox_voiced_lines_en.xml"), ("StoryMode", "story_mode_voiced_lines_en.xml"),
                     ("NavalDLC", "naval_voiced_lines_en.xml"))]

DIALOG_CALLS = {  # name -> (argument index of the text, speaker)
    "AddDialogLine": (3, "npc"), "AddPlayerLine": (3, "player"), "AddRepeatablePlayerLine": (3, "player"),
    "AddDialogLineMultiAgent": (3, "npc"), "NpcLine": (0, "npc"), "PlayerLine": (0, "player"), "PlayerOption": (0, "player"),
    "NpcLineWithVariation": (0, "npc"), "Variation": (0, "npc"),
}
LINEDEF_FIELDS = {"Brief": "npc", "Solution": "npc", "Accepted": "npc", "Discuss": "npc", "Reply": "npc", "Title": "none", "StartLog": "none", "Done": "none"}
ISSUE_PROPERTIES = {"IssueBriefByIssueGiver": "npc", "IssueQuestSolutionExplanationByIssueGiver": "npc", "IssueAlternativeSolutionExplanationByIssueGiver": "npc",
                    "IssueAsRumorInSettlement": "npc", "IssueLordSolutionExplanationByIssueGiver": "npc", "IssueAcceptByPlayer": "player", "IssueQuestSolutionAcceptByPlayer": "player",
                    "IssueAlternativeSolutionAcceptByPlayer": "player", "IssueDiscussAlternativeSolution": "npc", "IssueAlternativeSolutionResponseByIssueGiver": "npc"}
BARK_FILES = re.compile(r"Companions/BanterLines(More)?\.cs$")
# Speech the resolver cannot walk to (built up over several steps, or said outside a conversation). By file and enclosing
# method ("(field)" for a table); a fifth item limits it to literals passed to that call. Found with --residual.
EXTRA_SPEECH = [
    ("Knowledge/AskDialogue.cs", "Way", "conversation"), ("Knowledge/AskDialogue.cs", "Weather_", "conversation"),
    ("Knowledge/AskDialogue.cs", "Report", "conversation"), ("Knowledge/AskDialogue.cs", "(field)", "conversation"),
    ("Companions/Campfire.cs", "static", "conversation"), ("Alive/Guide.cs", "Start", "conversation"),
    ("Wildlife/Hunters.cs", "AskToJoin", "conversation"), ("Properties/Household.cs", "Report", "conversation"), ("Arena/ArenaTalk.cs", "Board", "conversation"),
    ("WorldMap/WhereAreWe.cs", "Ask", "bark"), ("WorldMap/WhereAreWe.cs", "Words", "bark"),
    ("Alive/Executions.cs", "(field)", "bark"), ("Alive/Executions.cs", "Stage", "bark"), ("Alive/Crier.cs", "Begin", "bark"),
    ("Alive/TownLife.cs", "(field)", "bark"), ("Alive/TavernExtras.cs", "(field)", "bark"), ("Alive/MarketLook.cs", "Bark", "bark"),
    ("Party/SingleOrders.cs", "*", "bark", "Say"),
]
TEST_FILE = re.compile(r"(^|[\\/])(AutoTest[^\\/]*\.cs|Tests[\\/].*)$")
MULTI = ["=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "+=", "-=", "++", "--", "::"]
UNSPOKEN_VARS = {"GOLD_ICON", "INFLUENCE_ICON", "NEWLINE"}
NOT_SPEECH_CALLS = {"Info", "Print", "FailedAssert", "Check", "Fail", "Add", "Pass", "WriteLine", "InformationMessage", "DisplayMessage", "Finish", "Line", "Exception", "AddQuickInformation", "Error", "AddLog", "Log", "TurnGuards", "StandDown"}


class Tok:
    __slots__ = ("kind", "val", "line", "parts", "idx")

    def __init__(self, kind, val, line, parts=None):
        self.kind, self.val, self.line, self.parts, self.idx = kind, val, line, parts, -1


def tokenize(src):
    toks, i, n, line = [], 0, len(src), 1
    while i < n:
        c = src[i]
        if c == "\n":
            line += 1
            i += 1
        elif c.isspace():
            i += 1
        elif src.startswith("//", i):
            while i < n and src[i] != "\n":
                i += 1
        elif src.startswith("/*", i):
            j = src.find("*/", i + 2)
            j = n if j < 0 else j + 2
            line += src.count("\n", i, j)
            i = j
        elif c == "#" and (not toks or src[:i].rstrip(" \t").endswith("\n") or i == 0):  # preprocessor line
            while i < n and src[i] != "\n":
                i += 1
        elif c == '"' or (c == "@" and src[i + 1:i + 2] == '"') or (c == "$" and src[i + 1:i + 2] in ('"', "@")) or (c == "@" and src[i + 1:i + 2] == "$"):
            i, tok, line = read_string(src, i, line)
            toks.append(tok)
        elif c == "'":
            j = i + 1
            while j < n and src[j] != "'":
                j += 2 if src[j] == "\\" else 1
            i = j + 1
        elif c.isalpha() or c == "_" or c == "@":
            j = i + 1
            while j < n and (src[j].isalnum() or src[j] == "_"):
                j += 1
            toks.append(Tok("id", src[i:j].lstrip("@"), line))
            i = j
        elif c.isdigit():
            j = i + 1
            while j < n and (src[j].isalnum() or src[j] == "." and src[j + 1:j + 2].isdigit() or src[j] == "_"):
                j += 1
            toks.append(Tok("num", src[i:j], line))
            i = j
        else:
            m = next((x for x in MULTI if src.startswith(x, i)), None)
            toks.append(Tok("p", m or c, line))
            i += len(m) if m else 1
    for k, t in enumerate(toks):
        t.idx = k
    return toks


def read_string(src, i, line):
    interp = verbatim = False
    start = line
    while src[i] in "$@":
        interp |= src[i] == "$"
        verbatim |= src[i] == "@"
        i += 1
    i += 1  # the opening quote
    parts, buf = [], []
    n = len(src)
    while i < n:
        c = src[i]
        if c == "\n":
            line += 1
        if verbatim and c == '"' and src[i + 1:i + 2] == '"':
            buf.append('"')
            i += 2
        elif c == '"':
            i += 1
            break
        elif not verbatim and c == "\\":
            e = src[i + 1]
            buf.append({"n": "\n", "t": "\t", '"': '"', "\\": "\\", "'": "'", "r": "\r", "0": ""}.get(e, "\\" + e))
            i += 2
        elif interp and c == "{" and src[i + 1:i + 2] == "{":
            buf.append("{")
            i += 2
        elif interp and c == "}" and src[i + 1:i + 2] == "}":
            buf.append("}")
            i += 2
        elif interp and c == "{":
            j, depth = i + 1, 1
            while depth:  # a hole; strings inside it may hold braces
                if src[j] == '"':
                    j += 1
                    while src[j] != '"':
                        j += 2 if src[j] == "\\" else 1
                elif src[j] == "{":
                    depth += 1
                elif src[j] == "}":
                    depth -= 1
                j += 1
            parts.append(("text", "".join(buf)))
            buf = []
            parts.append(("hole", src[i + 1:j - 1]))
            i = j
        else:
            buf.append(c)
            i += 1
    parts.append(("text", "".join(buf)))
    if interp and any(k == "hole" for k, _ in parts):
        return i, Tok("istr", "".join(v if k == "text" else "{$" + v + "}" for k, v in parts), start, parts), line
    return i, Tok("str", "".join(v for k, v in parts), start), line


class Method:
    def __init__(self, cls, fi, name, params, start, end, expr_bodied):
        self.cls, self.fi, self.name, self.params, self.start, self.end, self.expr_bodied = cls, fi, name, params, start, end, expr_bodied


class Cls:
    def __init__(self, name):
        self.name, self.methods, self.fields, self.ranges, self.bases = name, collections.defaultdict(list), {}, [], []


class Source:
    def __init__(self, path):
        self.path = path
        self.rel = os.path.relpath(path, ROOT).replace("\\", "/")
        with open(path, encoding="utf-8-sig", errors="replace") as f:
            self.toks = tokenize(f.read())
        self.method_at = {}


CLASSES, FILES, CALLS = {}, [], collections.defaultdict(list)
CONSUMED = set()


def match(toks, i):
    """The index of the bracket closing the one at i."""
    pairs = {"(": ")", "[": "]", "{": "}"}
    open_, close = toks[i].val, pairs[toks[i].val]
    depth = 0
    for j in range(i, len(toks)):
        if toks[j].kind == "p":
            if toks[j].val == open_:
                depth += 1
            elif toks[j].val == close:
                depth -= 1
                if depth == 0:
                    return j
    return len(toks) - 1


def split_args(toks, a, b, sep=","):
    out, depth, start, angle = [], 0, a, 0
    for j in range(a, b):
        t = toks[j]
        if t.kind == "p":
            if t.val in "([{":
                depth += 1
            elif t.val in ")]}":
                depth -= 1
            elif t.val == sep and depth == 0:
                out.append((start, j))
                start = j + 1
    if start < b:
        out.append((start, b))
    return out


def index_file(fi, src):
    toks = src.toks
    i, n = 0, len(toks)

    def body_of(i, stack):
        pass

    stack = []  # type names or None for a plain block

    def scan_members(i, end, cls):
        while i < end:
            t = toks[i]
            if t.kind == "p" and t.val == "[":
                i = match(toks, i) + 1
                continue
            if t.kind == "p" and t.val in ";}":
                i += 1
                continue
            # A nested type?
            j, kind = i, None
            while j < end and not (toks[j].kind == "p" and toks[j].val in "(={;"):
                if toks[j].kind == "id" and toks[j].val in ("class", "struct", "interface", "enum", "record"):
                    kind = toks[j].val
                    break
                j += 1
            if kind:
                j2 = j
                while toks[j2].val != "{" and toks[j2].val != ";":
                    j2 += 1
                if toks[j2].val == ";":
                    i = j2 + 1
                    continue
                close = match(toks, j2)
                name = toks[j + 1].val
                c = CLASSES.setdefault(name, Cls(name))
                c.ranges.append((fi, j2, close))
                colon = next((k for k in range(j, j2) if toks[k].val == ":"), None)
                if colon:
                    c.bases += [toks[k].val for k in range(colon + 1, j2) if toks[k].kind == "id" and toks[k].val != "where"]
                if kind != "enum":
                    scan_members(j2 + 1, close, c)
                i = close + 1
                continue
            # A member: the first of ( = => { ; at depth 0 decides.
            j, name_at = i, None
            while j < end:
                v = toks[j]
                if v.kind == "p" and v.val in ("(", "=", "=>", "{", ";"):
                    break
                if v.kind == "p" and v.val == "<":  # generics; < in a member head is always a generic
                    d = 1
                    j += 1
                    while j < end and d:
                        d += 1 if toks[j].val == "<" else -1 if toks[j].val == ">" else 0
                        j += 1
                    continue
                if v.kind == "id":
                    name_at = j
                j += 1
            if j >= end:
                return
            v = toks[j]
            name = toks[name_at].val if name_at is not None else ""
            if v.val == "(":
                close = match(toks, j)
                params = []
                for a, b in split_args(toks, j + 1, close):
                    # the parameter's name is the last identifier before a default value
                    eq = next((k for k in range(a, b) if toks[k].val == "="), b)
                    ids = [k for k in range(a, eq) if toks[k].kind == "id"]
                    if ids:
                        params.append((toks[ids[-1]].val, any(toks[k].val == "params" for k in range(a, eq))))
                k = close + 1
                while k < end and toks[k].val not in ("{", "=>", ";"):
                    k += 1
                if k >= end:
                    return
                if toks[k].val == "{":
                    e = match(toks, k)
                    cls.methods[name].append(Method(cls, fi, name, params, k + 1, e, False))
                    i = e + 1
                elif toks[k].val == "=>":
                    e = k
                    while toks[e].val != ";":
                        e = match(toks, e) if toks[e].val in ("(", "[", "{") else e
                        e += 1
                    cls.methods[name].append(Method(cls, fi, name, params, k + 1, e, True))
                    i = e + 1
                else:
                    i = k + 1
            elif v.val == "=>":
                e = j
                while toks[e].val != ";":
                    e = match(toks, e) if toks[e].val in ("(", "[", "{") else e
                    e += 1
                cls.methods[name].append(Method(cls, fi, name, [], j + 1, e, True))
                i = e + 1
            elif v.val == "=":
                e = j
                while toks[e].val != ";":
                    e = match(toks, e) if toks[e].val in ("(", "[", "{") else e
                    e += 1
                cls.fields[name] = (fi, j + 1, e)
                i = e + 1
            elif v.val == "{":  # a property or an event
                e = match(toks, j)
                cls.methods[name].append(Method(cls, fi, name, [], j + 1, e, False))
                i = e + 1
                if i < end and toks[i].val == "=":
                    e2 = i
                    while toks[e2].val != ";":
                        e2 = match(toks, e2) if toks[e2].val in ("(", "[", "{") else e2
                        e2 += 1
                    cls.fields[name] = (fi, i + 1, e2)
                    i = e2 + 1
            else:
                i = j + 1

    # The namespace block, or file scope.
    while i < n:
        t = toks[i]
        if t.kind == "id" and t.val == "namespace":
            while toks[i].val not in ("{", ";"):
                i += 1
            if toks[i].val == "{":
                scan_members(i + 1, match(toks, i), Cls("(ns)"))
                return
            scan_members(i + 1, n, Cls("(ns)"))
            return
        i += 1
    scan_members(0, n, Cls("(ns)"))


def index_calls():
    for fi, src in enumerate(FILES):
        toks = src.toks
        for i, t in enumerate(toks[:-1]):
            if t.kind == "id" and toks[i + 1].val == "(":
                close = match(toks, i + 1)
                CALLS[t.val].append((fi, i, split_args(toks, i + 2, close), close))


def method_at(fi, i):
    """The innermost method holding token i of file fi."""
    best = None
    for c in CLASSES.values():
        for ms in c.methods.values():
            for m in ms:
                if m.fi == fi and m.start <= i <= m.end and (best is None or m.end - m.start < best.end - best.start):
                    best = m
    return best


METHOD_CACHE = {}


def method_at_cached(fi, i):
    k = (fi, i)
    if k not in METHOD_CACHE:
        METHOD_CACHE[k] = method_at(fi, i)
    return METHOD_CACHE[k]


def class_at(fi, i):
    best, size = None, 1 << 60
    for c in CLASSES.values():
        for f, a, b in c.ranges:
            if f == fi and a <= i <= b and b - a < size:
                best, size = c, b - a
    return best


def find_method(cls, name):
    seen = set()
    while cls and cls.name not in seen:
        seen.add(cls.name)
        if name in cls.methods:
            return cls.methods[name]
        base = next((CLASSES[b] for b in cls.bases if b in CLASSES), None)
        cls = base
    return None


class Alt:
    """One thing an expression can say."""
    __slots__ = ("text", "fi", "line", "fragment", "toks")

    def __init__(self, text, fi, line, fragment=False, toks=()):
        self.text, self.fi, self.line, self.fragment, self.toks = text, fi, line, fragment, tuple(toks)


def is_prose(s):
    t = re.sub(r"\{=[^}]*\}", "", s)
    t = re.sub(r"\{[^}]*\}", " ", t).strip()
    return bool(re.search(r"[A-Za-z]{2}", t)) and (" " in t or t[-1:] in ".!?") and not re.match(r"^[a-z_]+[.:]", t)


def consume(fi, idx):
    CONSUMED.add((fi, idx))


class Resolver:
    MAX_DEPTH = 14

    def __init__(self):
        self.stack = set()

    def ident(self, name, fi, at, binds, depth):
        m = method_at_cached(fi, at)
        if binds and name in binds:
            out = []
            for bfi, ranges, bbinds in binds[name]:
                for a, b in ranges:
                    out += self.expr(FILES[bfi].toks, a, b, bfi, bbinds, depth + 1)
            return out
        toks = FILES[fi].toks
        out = []
        found = False
        if m is not None:
            # Locals: assignments, Add calls and foreach in this method.
            for j in range(m.start, m.end):
                t = toks[j]
                if t.kind == "id" and t.val == name and toks[j - 1].val != ".":
                    nx = toks[j + 1].val
                    if nx in ("=", "+="):
                        e = self.expr_end(toks, j + 2, m.end)
                        found = True
                        key = (fi, j)
                        if key not in self.stack:
                            self.stack.add(key)
                            out += self.expr(toks, j + 2, e, fi, binds, depth + 1)
                            self.stack.discard(key)
                    elif nx == "." and toks[j + 2].val in ("Add", "AddRange", "Insert") and toks[j + 3].val == "(":
                        close = match(toks, j + 3)
                        found = True
                        for a, b in split_args(toks, j + 4, close)[-1:]:
                            out += self.expr(toks, a, b, fi, binds, depth + 1)
                    elif nx in (",", ")") and self.deconstructed(toks, j, m.end) is not None:
                        d = self.deconstructed(toks, j, m.end)
                        found = True
                        out += self.expr(toks, d, self.expr_end(toks, d, m.end), fi, binds, depth + 1)
                    elif nx == "in" and toks[j - 2].val == "(" or (nx == "in" and toks[j - 1].kind == "id"):
                        close = next(k for k in range(j, m.end) if toks[k].val == ")" )
                        found = True
                        out += self.expr(toks, j + 2, close, fi, binds, depth + 1)
            if found:
                return out
            # A parameter: every call site.
            for pos, (p, is_params) in enumerate(m.params):
                if p == name:
                    return self.call_sites(m, pos, is_params, depth)
        # A field: its initialiser, and assignments anywhere in the class.
        c = m.cls if m is not None else class_at(fi, at)
        seen = set()
        while c and c.name not in seen:
            seen.add(c.name)
            if name in c.fields:
                ffi, a, b = c.fields[name]
                key = ("f", c.name, name)
                if key not in self.stack:
                    self.stack.add(key)
                    out += self.expr(FILES[ffi].toks, a, b, ffi, None, depth + 1)
                    self.stack.discard(key)
                found = True
            for ffi, a, b in c.ranges:
                t2 = FILES[ffi].toks
                for j in range(a, b):
                    t = t2[j]
                    if t.kind == "id" and t.val == name and t2[j - 1].val != "." and t2[j + 1].val in ("=", "+="):
                        # a field assigned in a method; not a local of the same name there
                        key = (ffi, j)
                        if key not in self.stack:
                            self.stack.add(key)
                            out += self.expr(t2, j + 2, self.expr_end(t2, j + 2, b), ffi, None, depth + 1)
                            self.stack.discard(key)
                        found = True
            if found:
                return out
            c = next((CLASSES[b] for b in c.bases if b in CLASSES), None)
        return out

    @staticmethod
    def deconstructed(toks, j, limit):
        """(string one, string two) = expr: where expr starts, if name j is one of those."""
        k = j
        while k < limit and toks[k].val != ")":
            if toks[k].val in ("(", ";", "{", "}"):
                return None
            k += 1
        if k + 1 < limit and toks[k + 1].val == "=":
            return k + 2
        return None

    def expr_end(self, toks, a, limit):
        j = a
        while j < limit and toks[j].val not in (";", ","):
            if toks[j].kind == "p" and toks[j].val in "([{":
                j = match(toks, j)
            elif toks[j].kind == "p" and toks[j].val in ")]}":
                break
            j += 1
        return j

    def call_sites(self, m, pos, is_params, depth):
        out = []
        key = ("sites", m.cls.name, m.name, pos)
        if key in self.stack:
            return out
        self.stack.add(key)
        for fi, i, args, close in CALLS.get(m.name, ()):
            caller = class_at(fi, i)
            toks = FILES[fi].toks
            if i <= m.start <= close and fi == m.fi:
                continue
            if toks[i - 1].val == "." and toks[i - 2].kind == "id" and toks[i - 2].val != "this" and toks[i - 2].val != "base" and toks[i - 2].val != m.cls.name:
                continue  # someone else's method of that name
            if toks[i - 1].val != "." and caller is not None:
                target = find_method(caller, m.name)
                if not target or m not in target:
                    continue
            elif toks[i - 1].val == "." and toks[i - 2].val == m.cls.name:
                pass
            if len(m.params) != len(args) and not any(x[1] for x in m.params) and not (len(args) < len(m.params)):
                continue
            use = args[pos:] if is_params else args[pos:pos + 1]
            for a, b in use:
                # a named argument
                if toks[a].kind == "id" and toks[a + 1].val == ":":
                    a += 2
                out += self.expr(toks, a, b, fi, None, depth + 1)
        self.stack.discard(key)
        return out

    def expr(self, toks, a, b, fi, binds, depth):
        if depth > self.MAX_DEPTH or a >= b:
            return []
        while toks[a].val == "(" and match(toks, a) == b - 1 and toks[a].kind == "p":  # (...)
            a, b = a + 1, b - 1
            if a >= b:
                return []
        # a tuple: ("text", null, 0)
        if len(split_args(toks, a, b)) > 1:
            out = []
            for x, y in split_args(toks, a, b):
                out += self.expr(toks, x, y, fi, binds, depth + 1)
            return [al for al in out if is_prose(al.text)]
        # cast: (string)x, (TextObject)x
        if toks[a].val == "(" and toks[a].kind == "p":
            c = match(toks, a)
            if c == a + 2 and toks[a + 1].kind == "id" and toks[a + 1].val in ("string", "TextObject", "object"):
                return self.expr(toks, a + 3, b, fi, binds, depth)
        # lambda: the body
        d = 0
        for j in range(a, b):
            t = toks[j]
            if t.kind == "p":
                if t.val in "([{":
                    d += 1
                elif t.val in ")]}":
                    d -= 1
                elif d == 0 and t.val == "=>":
                    return self.expr(toks, j + 1, b, fi, binds, depth + 1)
        # ?: and ??
        d, q = 0, None
        for j in range(a, b):
            t = toks[j]
            if t.kind != "p":
                continue
            if t.val in "([{":
                d += 1
            elif t.val in ")]}":
                d -= 1
            elif d == 0 and t.val == "??":
                return self.expr(toks, a, j, fi, binds, depth + 1) + self.expr(toks, j + 1, b, fi, binds, depth + 1)
            elif d == 0 and t.val == "?" and q is None:
                q = j
                nest = 0
                for k in range(j + 1, b):
                    v = toks[k]
                    if v.kind != "p":
                        continue
                    if v.val in "([{":
                        nest += 1
                    elif v.val in ")]}":
                        nest -= 1
                    elif nest == 0 and v.val == "?":
                        nest += 100
                    elif nest >= 100 and v.val == ":":
                        nest -= 100
                    elif nest == 0 and v.val == ":":
                        return self.expr(toks, j + 1, k, fi, binds, depth + 1) + self.expr(toks, k + 1, b, fi, binds, depth + 1)
                break
        # switch expression
        for j in range(a, b - 1):
            if toks[j].kind == "id" and toks[j].val == "switch" and toks[j + 1].val == "{":
                c = match(toks, j + 1)
                out = []
                for x, y in split_args(toks, j + 2, c):
                    arrow = next((k for k in range(x, y) if toks[k].val == "=>"), None)
                    if arrow:
                        out += self.expr(toks, arrow + 1, y, fi, binds, depth + 1)
                return out
        # +
        parts = split_args(toks, a, b, "+")
        if len(parts) > 1:
            text, extras, first, used = [], [], None, []
            for x, y in parts:
                alts = self.expr(toks, x, y, fi, binds, depth + 1)
                whole = [al for al in alts if not al.fragment]
                if len(whole) == 1 and y - x == 1:
                    text.append(whole[0].text)
                    used += list(whole[0].toks)
                    first = first or whole[0]
                else:
                    text.append("{$" + src_of(toks, x, y) + "}")
                    extras += [Alt(al.text, al.fi, al.line, True, al.toks) for al in alts]
            if not any(not t.startswith("{$") for t in text):
                return extras
            line = first.line if first else toks[a].line
            return [Alt("".join(text), first.fi if first else fi, line, False, used)] + extras
        # Atoms.
        t = toks[a]
        if t.kind == "str" and b - a == 1:
            return [Alt(t.val, fi, t.line, False, [(fi, t.idx)])]
        if t.kind == "istr" and b - a == 1:
            extras = []
            for kind, v in t.parts:
                if kind == "hole":
                    sub = tokenize(v.split(":")[0] if not re.search(r'["?]', v) else v)
                    for k, s in enumerate(sub):
                        s.idx = k
                    extras += self.hole(sub, v, fi)
            return [Alt(t.val, fi, t.line, False, [(fi, t.idx)])] + extras
        # new X(...) { ... } or new[] { ... } or { ... }
        if t.kind == "id" and t.val == "new" or t.val == "{":
            j = a
            while j < b and toks[j].val not in ("(", "{"):
                j += 1
            out = []
            if j < b and toks[j].val == "(":
                c = match(toks, j)
                if toks[a + 1].val == "TextObject":
                    args = split_args(toks, j + 1, c)
                    return self.expr(toks, args[0][0], args[0][1], fi, binds, depth + 1) if args else []
                for x, y in split_args(toks, j + 1, c):
                    out += self.expr(toks, x, y, fi, binds, depth + 1)
                j = c + 1
                while j < b and toks[j].val != "{":
                    j += 1
            if j < b and toks[j].val == "{":
                c = match(toks, j)
                for x, y in split_args(toks, j + 1, c):
                    out += self.expr(toks, x, y, fi, binds, depth + 1)
            return out
        # a.b.c(...).ToString(), x[i], x
        return self.chain(toks, a, b, fi, binds, depth)

    def hole(self, sub, raw, fi):
        """What a hole of an interpolated string could say, only if it holds its own strings."""
        if not any(s.kind in ("str", "istr") for s in sub):
            return []
        saved = FILES[fi].toks
        out = []
        for s in sub:
            if s.kind == "str" and is_prose(s.val):
                out.append(Alt(s.val, fi, s.line, True))
        return out

    def chain(self, toks, a, b, fi, binds, depth):
        # The first link that means something; trailing .ToString(), .SetTextVariable(...), indexers are ignored.
        j = a
        name, at = None, None
        qual = None
        while j < b:
            t = toks[j]
            if t.kind == "id":
                nx = toks[j + 1] if j + 1 < b else None
                if nx is not None and nx.val == ".":
                    qual = t.val
                    j += 2
                    continue
                if nx is not None and nx.val == "?.":
                    qual = t.val
                    j += 2
                    continue
                name, at = t.val, j
                break
            if t.kind in ("str", "istr"):
                return [Alt(t.val, fi, t.line, False, [(fi, t.idx)])]
            if t.kind == "p" and t.val == "(":
                # (expr).Foo()
                c = match(toks, j)
                return self.expr(toks, j + 1, c, fi, binds, depth + 1)
            return []
        if name is None:
            return []
        nx = toks[at + 1] if at + 1 < b else None
        if nx is not None and nx.val == "(":
            return self.call(toks, at, b, qual, fi, binds, depth)
        if nx is not None and nx.val == "<":   # Foo<T>(...)
            return []
        if qual is None or qual == "this":
            return self.ident(name, fi, at, binds, depth + 1)
        # x.Text, x.Item1: whatever x holds
        if toks[a].kind == "id" and toks[a].val not in CLASSES and toks[a].val not in ("Hero", "Campaign", "Mission", "Settlement", "MobileParty"):
            return self.ident(toks[a].val, fi, a, binds, depth + 1)
        if qual in CLASSES:   # Other.Field
            c = CLASSES[qual]
            if name in c.fields:
                ffi, x, y = c.fields[name]
                return self.expr(FILES[ffi].toks, x, y, ffi, None, depth + 1)
        return []

    def call(self, toks, at, b, qual, fi, binds, depth):
        name = toks[at].val
        close = match(toks, at + 1)
        args = split_args(toks, at + 2, close)
        if qual in ("string", "String") and name in ("Format", "Concat"):
            return self.expr(toks, args[0][0], args[0][1], fi, binds, depth + 1) if args else []
        if name in ("FindText", "ToString", "GetName", "Join"):
            return []
        cls = None
        if qual in (None, "this", "base"):
            cls = method_at_cached(fi, at).cls if method_at_cached(fi, at) else class_at(fi, at)
        elif qual in CLASSES:
            cls = CLASSES[qual]
        ms = find_method(cls, name) if cls else None
        out = []
        if ms:
            for m in ms[:4]:
                key = ("m", m.cls.name, m.name, m.start, id(binds) if binds else 0)
                if key in self.stack:
                    continue
                self.stack.add(key)
                # bind the parameters to these arguments
                nb = {}
                for pos, (p, is_params) in enumerate(m.params):
                    use = args[pos:] if is_params else args[pos:pos + 1]
                    if use:
                        nb[p] = [(fi, use, binds)]
                mt = FILES[m.fi].toks
                if m.expr_bodied:
                    out += self.expr(mt, m.start, m.end, m.fi, nb, depth + 1)
                else:
                    for j in range(m.start, m.end):
                        if mt[j].kind == "id" and mt[j].val == "return":
                            e = self.expr_end(mt, j + 1, m.end)
                            # expr_end stops at commas only at depth 0 of the expression
                            while mt[e].val == ",":
                                e = self.expr_end(mt, e + 1, m.end)
                            out += self.expr(mt, j + 1, e, m.fi, nb, depth + 1)
                self.stack.discard(key)
            return out
        # x.Where(...).ToList(): whatever x holds
        if qual and toks[at - 2].val == qual and qual not in CLASSES and name in ("Where", "OrderBy", "ToList", "ToArray", "Select", "FirstOrDefault", "First", "Concat", "GetRandomElement", "Replace", "Trim"):
            first = at - 2
            while toks[first - 1].val in (".", "?.") and toks[first - 2].kind == "id":
                first -= 2
            return self.ident(toks[first].val, fi, first, binds, depth + 1)
        # An outside method (string.Join, Pick in another class...): the prose among its arguments.
        for x, y in args:
            for al in self.expr(toks, x, y, fi, binds, depth + 1):
                if is_prose(al.text):
                    out.append(al)
        return out


def src_of(toks, a, b):
    return "".join(t.val if t.kind not in ("str", "istr") else '"' + t.val[:12] + '"' for t in toks[a:b])


ID_RE = re.compile(r"^\{=([^}]*)\}")
TAG_RE = re.compile(r"\[(?:if|ib|rf|rb):[^\]]*\]")
GENDER_RE = re.compile(r"\{\?[^}]*GENDER[^}]*\}(.*?)\{\?\}(.*?)\{\\\?\}", re.S)
COND_RE = re.compile(r"\{\?([^}]+)\}(.*?)(?:\{\?\}(.*?))?\{\\\?\}", re.S)
VAR_RE = re.compile(r"\{(\$?[^{}=?\\][^{}]*)\}")


def clean(text):
    t = ID_RE.sub("", text)
    t = TAG_RE.sub("", t)
    return " ".join(t.split())


def hole_kind(name):
    n = name.lstrip("$")
    if re.search(r"IsFemale|GENDER|\bmy lady\b", n):
        return "gender"
    if re.search(r":[A-Z]\d|\b(n|i|count|men|cost|price|days|hours|gold|sum|odds|rent|stake|pot|fee|num|left|wage|pay|amount|total|score|cut|got|won|lost|prize|heads|payment|bet|take|value|money|tax|debt|gain|size)\b|[Cc]ount|Cost|Gold|Price|Pay|Days|Hours", n):
        return "number"
    if re.match(r"^[A-Z0-9_:]+$", n) and re.search(r"COST|PRICE|PAY|RENT|BUYOUT|COIN|GOLD_|ROUND|AMOUNT|DENARS|NUM|STAKE", n):
        return "number"
    return "name"


def classify(text, var_lines):
    """voice_class, the variables that matter."""
    t = clean(text)
    gender = bool(GENDER_RE.search(t))
    conds = [m.group(1) for m in COND_RE.finditer(t) if "GENDER" not in m.group(1)]
    t2 = COND_RE.sub(lambda m: m.group(2), t)
    t2 = re.sub(r"\([^()]*\{(?:GOLD_ICON|INFLUENCE_ICON|CWE_PAY|\$[^}]*|[A-Z_]*COST[A-Z_]*|[A-Z_]*PRICE[A-Z_]*)\}[^()]*\)", "", t2).strip()  # (20{GOLD_ICON}): the button's price, not speech
    names = [v for v in VAR_RE.findall(t2) if v not in UNSPOKEN_VARS]
    kinds = collections.Counter(hole_kind(v) for v in names)
    if kinds.get("gender"):
        gender = True
        names = [v for v in names if hole_kind(v) != "gender"]
    return gender, names, conds, t2


def words(text):
    t = COND_RE.sub(lambda m: m.group(2), clean(text))
    t = re.sub(r"\{\$?[^{}]*\}", "X", t)
    return len(re.findall(r"[A-Za-z0-9'’-]+", t))


def suggested_id(text):
    """Stable while the words stay the same; the same words in two places share a clip."""
    return "cwe_v_" + hashlib.sha1(clean(text).lower().encode("utf-8")).hexdigest()[:8]


def native_ids(paths):
    ids = {}
    for p in paths:
        if not os.path.exists(p):
            continue
        for v in ET.parse(p).getroot().iter("VoiceOver"):
            ids[v.get("id")] = len(list(v.iter("Voice")))
    return ids


def enclosing_call(toks, i):
    """The name of the call a literal is an argument of, and the one outside it."""
    depth = 0
    names = []
    for j in range(i - 1, max(i - 60, -1), -1):
        t = toks[j]
        if t.kind != "p":
            continue
        if t.val in ")]}":
            depth += 1
        elif t.val in "([{":
            if depth == 0:
                if t.val == "(" and toks[j - 1].kind == "id":
                    names.append(toks[j - 1].val)
                    if len(names) == 2:
                        break
            else:
                depth -= 1
        elif t.val == ";" and depth == 0:
            break
    return names


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--residual", action="store_true")
    ap.add_argument("--native-xml", nargs="*", default=NATIVE_VOICE_XML)
    args = ap.parse_args()

    for p in sorted(glob.glob(os.path.join(SRC, "**", "*.cs"), recursive=True)):
        if TEST_FILE.search(os.path.relpath(p, SRC)):
            continue
        FILES.append(Source(p))
    for fi, s in enumerate(FILES):
        index_file(fi, s)
    index_calls()

    native = native_ids(args.native_xml)
    rows = []
    var_use = collections.defaultdict(lambda: {"speakers": set(), "whole": False, "embedded": False, "calls": []})
    resolver = Resolver()
    shells = 0

    # 1. The dialogue calls.
    for name, (argi, speaker) in DIALOG_CALLS.items():
        for fi, i, cargs, close in CALLS.get(name, ()):
            toks = FILES[fi].toks
            if name == "Variation" and toks[i - 1].val != ".":
                continue
            indices = [argi] + ([4] if name == "AddRepeatablePlayerLine" else [])
            dialog_id = ""
            if argi == 3 and cargs and toks[cargs[0][0]].kind == "str":
                dialog_id = toks[cargs[0][0]].val
            for k in indices:
                if k >= len(cargs):
                    continue
                a, b = cargs[k]
                alts = resolver.expr(toks, a, b, fi, None, 0)
                if not alts:
                    rows.append(dict(kind=name, speaker=speaker, dialog_id=dialog_id, text="{$" + src_of(toks, a, b) + "}", fi=fi, line=toks[a].line, fragment=False, unresolved=True))
                    continue
                for al in alts:
                    for tk in al.toks:
                        CONSUMED.add(tk)
                    body = ID_RE.sub("", al.text).strip()
                    body_clean = TAG_RE.sub("", body)
                    whole = re.fullmatch(r"\{([A-Z0-9_]+)\}", body_clean)
                    for v in set(re.findall(r"\{([A-Z0-9_]+)\}", body_clean)):
                        u = var_use[v]
                        u["speakers"].add(speaker)
                        u["calls"].append(dialog_id)
                        u["whole" if whole else "embedded"] = True
                    if whole:
                        shells += 1
                        continue
                    rows.append(dict(kind=name, speaker=speaker, dialog_id=dialog_id, text=al.text, fi=al.fi, line=al.line, fragment=al.fragment, unresolved=False))

    # 2. What the shells say: every SetTextVariable of a variable a dialogue line uses (a variable can feed another).
    done = set()
    for _ in range(4):
        for fi, i, cargs, close in CALLS.get("SetTextVariable", ()):
            toks = FILES[fi].toks
            if len(cargs) < 2 or toks[cargs[0][0]].kind != "str":
                continue
            var = toks[cargs[0][0]].val
            if var not in var_use or (fi, i) in done:
                continue
            done.add((fi, i))
            u = var_use[var]
            a, b = cargs[1]
            alts = resolver.expr(toks, a, b, fi, None, 0)
            speaker = "npc" if "npc" in u["speakers"] else "player"
            if not alts and u["whole"]:
                rows.append(dict(kind="SetTextVariable", speaker=speaker, dialog_id=var, text="{$" + src_of(toks, a, b) + "}", fi=fi, line=toks[a].line, fragment=False, unresolved=True))
            for al in alts:
                for tk in al.toks:
                    CONSUMED.add(tk)
                if not is_prose(al.text) and not al.text.strip("{}").isupper():
                    if not u["whole"]:
                        continue  # a name or a number dropped into a line
                body = TAG_RE.sub("", ID_RE.sub("", al.text)).strip()
                for v in set(re.findall(r"\{([A-Z0-9_]+)\}", body)):
                    uv = var_use[v]
                    uv["speakers"].add(speaker)
                    uv["embedded"] = True
                if re.fullmatch(r"\{[A-Z0-9_]+\}", body):
                    continue
                rows.append(dict(kind="SetTextVariable", speaker=speaker, dialog_id=var, text=al.text, fi=al.fi, line=al.line, fragment=al.fragment or not u["whole"], unresolved=False))

    # 2b. Quest texts: a table, not calls.
    for fi, s in enumerate(FILES):
        toks = s.toks
        for i, t in enumerate(toks[:-2]):
            if t.kind == "id" and t.val == "new" and toks[i + 1].val == "LineDef" and toks[i + 2].val == "{":
                close = match(toks, i + 2)
                did = ""
                for a, b in split_args(toks, i + 3, close):
                    if toks[a + 1].val != "=" or toks[a + 2].kind not in ("str", "istr"):
                        continue
                    field, lit = toks[a].val, toks[a + 2]
                    if field == "Id":
                        did = lit.val
                    if field not in LINEDEF_FIELDS:
                        continue
                    CONSUMED.add((fi, lit.idx))
                    rows.append(dict(kind="LineDef." + field, speaker=LINEDEF_FIELDS[field], dialog_id=did, text=lit.val, fi=fi, line=lit.line, fragment=False, unresolved=False))

    # 2c. What issues say: native reads these properties in its own issue dialogue.
    for fi, s in enumerate(FILES):
        toks = s.toks
        for i, t in enumerate(toks[:-2]):
            if t.kind == "id" and t.val in ISSUE_PROPERTIES and toks[i + 1].val == "=>":
                e = i + 2
                while toks[e].val != ";":
                    e = match(toks, e) if toks[e].val in ("(", "[", "{") else e
                    e += 1
                for al in resolver.expr(toks, i + 2, e, fi, None, 0):
                    for tk in al.toks:
                        CONSUMED.add(tk)
                    rows.append(dict(kind=t.val, speaker=ISSUE_PROPERTIES[t.val], dialog_id="", text=al.text, fi=al.fi, line=al.line, fragment=al.fragment, unresolved=False))

    # 2d. Companion banter: shown as a quick message with the speaker's portrait, no conversation.
    for fi, s in enumerate(FILES):
        if not BARK_FILES.search(s.rel):
            continue
        for t in s.toks:
            if t.kind == "str" and is_prose(t.val):
                CONSUMED.add((fi, t.idx))
                rows.append(dict(kind="bark", speaker="npc", dialog_id="", text=t.val, fi=fi, line=t.line, fragment=False, unresolved=False))

    # 2e. The hand-listed rest.
    for entry in EXTRA_SPEECH:
        suffix, method, delivery = entry[:3]
        only_call = entry[3] if len(entry) > 3 else None
        for fi, s in enumerate(FILES):
            if not s.rel.endswith("/" + suffix):
                continue
            for t in s.toks:
                if t.kind not in ("str", "istr") or (fi, t.idx) in CONSUMED or t.val.startswith("{="):
                    continue
                if not (is_prose(t.val) and re.match(r"[A-Z.{$]", t.val.lstrip())):
                    continue
                m = method_at_cached(fi, t.idx)
                name = m.name if m else "(field)"
                if method != "*" and name != method:
                    continue
                ctx = enclosing_call(s.toks, t.idx)
                if only_call and only_call not in ctx:
                    continue
                if ctx and ctx[0] in NOT_SPEECH_CALLS:
                    continue
                CONSUMED.add((fi, t.idx))
                rows.append(dict(kind="bark" if delivery == "bark" else "listed", speaker="npc", dialog_id="", text=t.val, fi=fi, line=t.line, fragment=False, unresolved=False))

    # 3. Everything else with an id: quest logs, menus, messages. Not speech unless a dialogue path reached it.
    other = []
    for fi, s in enumerate(FILES):
        for t in s.toks:
            if t.kind in ("str", "istr") and t.val.startswith("{=") and (fi, t.idx) not in CONSUMED:
                ctx = enclosing_call(s.toks, t.idx)
                outer = next((c for c in ctx if c not in ("TextObject",)), "?")
                other.append(dict(kind=outer, speaker="none", dialog_id="", text=t.val, fi=fi, line=t.line, fragment=False, unresolved=False))

    # 4. The data files: read as a message when a place is found.
    data = []
    lore = os.path.join(MODULE_DATA, "cwe_lore_strings.xml")
    if os.path.exists(lore):
        for e in ET.parse(lore).getroot().iter("entry"):
            data.append(dict(kind="data:cwe_lore_strings", speaker="narration", dialog_id=e.get("template", ""), text=(e.text or "").strip(), rel="CalradiaWorldEngine/ModuleData/cwe_lore_strings.xml", line=0, fragment=False, unresolved=False))

    # Merge to one row per distinct line + speaker + id.
    merged = collections.OrderedDict()
    for r in rows + other + data:
        rel = r.get("rel") or FILES[r["fi"]].rel
        key = (r["speaker"], r["text"])
        if key in merged:
            merged[key]["where"].add(f"{rel}:{r['line']}")
            merged[key]["kinds"].add(r["kind"])
            merged[key]["dialog_ids"].add(r["dialog_id"])
            merged[key]["fragment"] = merged[key]["fragment"] and r["fragment"]
            continue
        merged[key] = dict(speaker=r["speaker"], text=r["text"], where={f"{rel}:{r['line']}"}, kinds={r["kind"]}, dialog_ids={r["dialog_id"]}, fragment=r["fragment"], unresolved=r["unresolved"])

    out_rows = []
    by_id = collections.defaultdict(list)
    for m in merged.values():
        mid = ID_RE.match(m["text"])
        tid = mid.group(1) if mid else ""
        by_id[tid].append(m)
    for m in merged.values():
        text = m["text"]
        mid = ID_RE.match(text)
        tid = mid.group(1) if mid else ""
        gender, names, conds, spoken = classify(text, var_use)
        status = "none" if not mid else "bang" if tid == "!" else "stable"
        wc = words(text)
        if m["unresolved"]:
            vclass = "dynamic"
        elif names and re.fullmatch(r"\{\$?[^{}]*\}", clean(text)):
            vclass = "dynamic"
        elif names or conds:
            vclass = "variable"
        elif gender:
            vclass = "gender"
        else:
            vclass = "fixed"
        kinds_of = collections.Counter(hole_kind(v) for v in names)
        var_kind = ",".join(sorted(kinds_of)) if names else ""
        sp = m["speaker"]
        if sp == "player":
            action = "not voiced (player line)"
        elif sp == "none":
            action = "not speech"
        elif sp == "narration":
            action = "not speech (message); optional narrator"
        elif m["fragment"]:
            action = "part of a line: voice with its line"
        elif vclass == "dynamic":
            action = "silent fallback, or a stock line"
        elif vclass == "variable":
            action = "reword without " + (var_kind or "the condition") + ", else silent"
        elif vclass == "gender":
            action = "two takes, or reword neutral" + ("" if status == "stable" else "; add ids")
        elif status != "stable":
            action = "add id " + suggested_id(text)
        else:
            action = "ready: id " + tid
        in_native = "yes" if tid in native else ""
        out_rows.append(dict(
            speaker=sp, voice_class=vclass, id_status=status, text_id=tid, words=wc, variables=";".join(names), var_kinds=var_kind,
            gender="yes" if gender else "", native_voice_id=in_native, fragment="yes" if m["fragment"] else "", action=action,
            delivery="bark" if m["kinds"] == {"bark"} else "conversation" if sp == "npc" or sp == "player" else "",
            kinds=",".join(sorted(m["kinds"])), dialog_ids=",".join(sorted(x for x in m["dialog_ids"] if x)),
            source=" ".join(sorted(m["where"])), text=" ".join(text.split())))

    order = {"npc": 0, "player": 1, "narration": 2, "none": 3}
    out_rows.sort(key=lambda r: (order[r["speaker"]], r["source"]))
    cols = ["speaker", "delivery", "voice_class", "id_status", "text_id", "words", "variables", "var_kinds", "gender", "native_voice_id", "fragment", "action", "kinds", "dialog_ids", "source", "text"]
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\t".join(cols) + "\n")
        for r in out_rows:
            f.write("\t".join(str(r[c]).replace("\t", " ").replace("\n", " ") for c in cols) + "\n")

    summary(out_rows, by_id, native, shells)
    if args.residual:
        residual()


def summary(rows, by_id, native, shells):
    def part(rs):
        return f"{len(rs):5d} lines {sum(r['words'] for r in rs):6d} words"

    print(f"wrote {os.path.relpath(OUT, ROOT)}: {len(rows)} rows from {len(FILES)} source files; {shells} shells ({{=!}}{{VAR}}) followed to their variables")
    for sp in ("npc", "player", "narration", "none"):
        print(f"  speaker {sp:10s} {part([r for r in rows if r['speaker'] == sp])}")
    npc = [r for r in rows if r["speaker"] == "npc"]
    whole = [r for r in npc if not r["fragment"]]
    print(f"\nNPC speech, whole lines: {part(whole)}  (fragments inside lines: {part([r for r in npc if r['fragment']])})")
    for d in ("conversation", "bark"):
        print(f"  delivery {d:12s} {part([r for r in whole if r['delivery'] == d])}")
        ds = [r for r in whole if r["delivery"] == d]
        print("      " + ", ".join(f"{c} {sum(1 for r in ds if r['voice_class'] == c)}/{sum(r['words'] for r in ds if r['voice_class'] == c)}w" for c in ("fixed", "gender", "variable", "dynamic")))
    for c in ("fixed", "gender", "variable", "dynamic"):
        print(f"  class {c:9s} {part([r for r in whole if r['voice_class'] == c])}")
    for s in ("stable", "bang", "none"):
        print(f"  id    {s:9s} {part([r for r in whole if r['id_status'] == s])}")
    k = collections.Counter()
    for r in whole:
        for v in r["var_kinds"].split(","):
            if v:
                k[v] += 1
    print("  variable kinds:", dict(k))
    by_file = collections.Counter()
    for r in whole:
        src = r["source"].split(" ")[0].split(":")[0].replace("CalradiaWorldEngine/src/", "").replace("Gameplay/", "")
        by_file[src] += r["words"]
    print("  words by first source file:", ", ".join(f"{k} {v}" for k, v in by_file.most_common(24)))
    fixed = [r for r in whole if r["voice_class"] == "fixed"]
    print(f"  fixed now with an id:   {part([r for r in fixed if r['id_status'] == 'stable'])}")
    print(f"  fixed, need an id only: {part([r for r in fixed if r['id_status'] != 'stable'])}")
    # Unique clips: the same words said in two places.
    print(f"  distinct spoken texts among whole lines: {len(set(r['text'].split('}', 1)[-1].lower() for r in whole))}")

    ids = {r["text_id"] for r in rows if r["id_status"] == "stable"}
    print(f"\ndistinct stable ids over all rows: {len(ids)}  ({sum(1 for i in ids if i.startswith('cwe_'))} cwe_*)")
    both = sorted(i for i in ids if {"npc", "player"} <= {m["speaker"] for m in by_id[i]})
    print(f"ids said by both an NPC and the player (a clip would voice the player too): {len(both)} {both[:12]}")
    diff = sorted(i for i in ids if len({clean(m["text"]) for m in by_id[i]}) > 1)
    print(f"ids with two different texts: {len(diff)} {diff[:20]}")
    hit = sorted(i for i in ids if i in native)
    print(f"our ids that native already voices: {len(hit)}")
    for i in hit[:30]:
        print(f"    {i}  {by_id[i][0]['speaker']:7s} {clean(by_id[i][0]['text'])[:80]}")


def residual():
    speechy = collections.defaultdict(list)
    for fi, s in enumerate(FILES):
        for t in s.toks:
            if t.kind in ("str", "istr") and (fi, t.idx) not in CONSUMED and not t.val.startswith("{=") and is_prose(t.val):
                ctx = enclosing_call(s.toks, t.idx)
                if ctx and ctx[0] in NOT_SPEECH_CALLS or (len(ctx) > 1 and ctx[1] in NOT_SPEECH_CALLS):
                    continue
                m = method_at_cached(fi, t.idx)
                speechy[s.rel].append((t.line, (m.name if m else "(field)") + ":" + ",".join(ctx), t.val))
    print("\n--- residual: prose literals not reached by any dialogue path ---")
    for rel, items in sorted(speechy.items(), key=lambda kv: -len(kv[1])):
        print(f"{rel}: {len(items)}")
        for line, ctx, v in items:
            print(f"   {line:5d} [{ctx}] {v[:110]}")


if __name__ == "__main__":
    sys.exit(main())
