"""List every installed mod's own assemblies (read-only). python -I list_mod_dlls.py <Modules> <out.tsv>
Columns: module folder, module id, version, dll path. Game modules and ours are left out; library DLLs are left out unless
the SubModule.xml names them."""
import os, re, sys
import xml.etree.ElementTree as ET
M, OUT = sys.argv[1], sys.argv[2]
SKIP = re.compile(r'^(Native|SandBox|SandBoxCore|StoryMode|CustomBattle|BirthAndDeath|NavalDLC|Multiplayer|CalradiaWorldEngine.*|CWE.*|scratch.*|_.*)$', re.I)
LIB = re.compile(r'^(0Harmony|Newtonsoft\.|System\.|Microsoft\.|Mono\.|MonoMod|netstandard|Bannerlord\.(ButterLib|UIExtenderEx|Harmony|ModuleManager|BUTR)|MCMv5|MCM\.|SharpZipLib|ICSharpCode|NLog|Polly|Serilog|JetBrains|YamlDotNet|protobuf|Google\.|BouncyCastle|Ionic|DotNetZip|NAudio|Lib\.Harmony)', re.I)
rows = []
for d in sorted(os.listdir(M)):
    smp = os.path.join(M, d, 'SubModule.xml')
    if SKIP.match(d) or not os.path.isfile(smp): continue
    try:
        t = re.sub(r'^\s*<\?xml[^>]*\?>', '', open(smp, 'rb').read().decode('utf-8-sig', errors='replace'))
        r = ET.fromstring(t)
    except Exception:
        rows.append((d, '?', '?', 'UNREADABLE SubModule.xml')); continue
    mid = (r.find('Id').get('value') if r.find('Id') is not None else d)
    ver = (r.find('Version').get('value') if r.find('Version') is not None else '')
    named = set((x.get('value') or '').lower() for x in r.iter('DLLName'))
    b = os.path.join(M, d, 'bin', 'Win64_Shipping_Client')
    if not os.path.isdir(b): continue
    for f in sorted(os.listdir(b)):
        if not f.lower().endswith('.dll'): continue
        if f.lower() in named or not LIB.match(f):
            rows.append((d, mid, ver, os.path.join(b, f).replace('\\', '/')))
with open(OUT, 'w', encoding='utf-8', newline='\n') as o:
    for r in rows: o.write('\t'.join(r) + '\n')
print(len(rows), 'dlls in', len(set(r[0] for r in rows)), 'modules')
