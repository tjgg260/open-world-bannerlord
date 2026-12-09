"""Merges action XML into CalradiaWorldEngine/ModuleData/action_types.xml and action_sets.xml, in those files' own
format; an action type or set entry already there is left as it is.

    python -I merge_action_xml.py <file or dir> [...] [--into <ModuleData dir>]

Inputs: make_swings.py's swing_actions*.xml (types, then set entries for as_human_warrior) and make_action_xml.py's
AnimData/ModuleData action_types.xml / action_sets.xml (whole sets, the derived ones with their base_set). A directory
stands for the swing_actions*.xml, action_types.xml and action_sets.xml in it. A set already in the target gets the
entries it lacks; a new set is added whole.
"""
import os
import re
import sys

args = sys.argv[1:]
md = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'CalradiaWorldEngine', 'ModuleData')
if '--into' in args:
    i = args.index('--into')
    md = args[i + 1]
    del args[i:i + 2]
files = []
for a in args:
    if os.path.isdir(a):
        files += [os.path.join(a, f) for f in sorted(os.listdir(a)) if re.match(r'(swing_actions(_\w+)?|action_types|action_sets)\.xml$', f)]
    else:
        files.append(a)

ATTR = re.compile(r'([\w:]+)="([^"]*)"')
SET = re.compile(r'<action_set\s([^>]*?)>(.*?)</action_set>', re.S)
TYPE_ENTRY = re.compile(r'<action\s+name="[^"]*"[^>]*?/>', re.S)
SET_ENTRY = re.compile(r'<action\s+type="[^"]*"[^>]*?/>', re.S)


def attrs(s):
    return ATTR.findall(s)


def strip_comments(x):
    return re.sub(r'<!--.*?-->', '', x, flags=re.S)


types_path, sets_path = os.path.join(md, 'action_types.xml'), os.path.join(md, 'action_sets.xml')
types_xml, sets_xml = open(types_path, encoding='utf-8').read(), open(sets_path, encoding='utf-8').read()
have_types = set(re.findall(r'<action\s+name="([^"]+)"', types_xml))
new_types = []
src_sets = {}   # id -> (attrs, [entry attrs])
order = []
for f in files:
    x = strip_comments(open(f, encoding='utf-8').read())
    for m in TYPE_ENTRY.finditer(x):
        a = attrs(m.group(0))
        if a[0][1] in have_types:
            continue
        have_types.add(a[0][1])
        new_types.append('  <action\n' + '\n'.join(f'    {k}="{v}"' for k, v in a) + ' />')
    blocks = list(SET.finditer(x))
    if blocks:
        for b in blocks:
            sa = attrs(b.group(1))
            sid = dict(sa)['id']
            if sid not in src_sets:
                src_sets[sid] = (sa, [])
                order.append(sid)
            src_sets[sid][1].extend(attrs(e.group(0)) for e in SET_ENTRY.finditer(b.group(2)))
    else:
        loose = [attrs(e.group(0)) for e in SET_ENTRY.finditer(x)]
        if loose:
            if 'as_human_warrior' not in src_sets:
                src_sets['as_human_warrior'] = ([('id', 'as_human_warrior')], [])
                order.append('as_human_warrior')
            src_sets['as_human_warrior'][1].extend(loose)


def entry(a):
    return '    <action\n' + '\n'.join(f'      {k}="{v}"' for k, v in a) + ' />'


added_entries, added_sets = 0, 0
for sid in order:
    sa, entries = src_sets[sid]
    m = re.search(r'<action_set\s+id="' + re.escape(sid) + r'"[^>]*>(.*?)\n  </action_set>', sets_xml, re.S)
    if m:
        have = set(re.findall(r'<action\s+type="([^"]+)"', m.group(1)))
        add = []
        for e in entries:
            if e[0][1] not in have:
                have.add(e[0][1])
                add.append(entry(e))
        if add:
            sets_xml = sets_xml[:m.end(1)] + '\n' + '\n'.join(add) + sets_xml[m.end(1):]
            added_entries += len(add)
    else:
        seen, body = set(), []
        for e in entries:
            if e[0][1] not in seen:
                seen.add(e[0][1])
                body.append(entry(e))
        block = '  <action_set ' + ' '.join(f'{k}="{v}"' for k, v in sa) + '>\n' + '\n'.join(body) + '\n  </action_set>\n'
        sets_xml = sets_xml.replace('</action_sets>', block + '</action_sets>')
        added_sets += 1
        added_entries += len(body)
if new_types:
    types_xml = types_xml.replace('</action_types>', '\n'.join(new_types) + '\n</action_types>')
    open(types_path, 'w', encoding='utf-8', newline='\n').write(types_xml)
if added_entries:
    open(sets_path, 'w', encoding='utf-8', newline='\n').write(sets_xml)
print(f'merged {len(new_types)} action types, {added_entries} set entries ({added_sets} new sets) into {os.path.normpath(md)}')
