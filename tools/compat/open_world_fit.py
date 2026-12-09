"""Open-world fit review, step 1 of roadmap/MODS_IN_OPEN_WORLD_PLAN_1206.md (relay, 2026-12-06).

For every mod in the load order it reads what the mod's code uses (ModScan's raw output: game members, base types,
Harmony targets) and marks which campaign-map assumptions (A1-A9 of the plan) it relies on, then gives a first score:
  0 broken (held / needs a port / no 1.5.7 load), 1 runs but invisible or a menu over the world,
  2 works in the world (its needs are covered by a built piece), 3 belongs (a submod of ours, proven in a run).
The score is a starting point from code; the watching runs (step 5) change it on evidence only.

python -I open_world_fit.py <scan_raw.tsv> <all_dlls.tsv> <compat_manifest.tsv> <out.tsv> [<out.md>]
Reads files only; runs nothing from the mods.
"""
import collections
import io
import os
import re
import sys

# Each assumption: patterns over "Type::member", base types and Harmony targets (regex, searched).
A = collections.OrderedDict([
    ('A1', ('parties move on the map', [
        r'MobileParty::(SetMove\w*|set_Position2D|set_Position|SetPartyUsedByQuest|InitializeMobileParty\w*)',
        r'MobileParty::CreateParty', r'\bCustomPartyComponent\b', r'\bBanditPartyComponent\b', r'MobilePartyAi::\w+',
        r'PartySpeedModel', r'PartySpeedCalculatingModel', r'TeleportHeroAction', r'MobilePartyHelper::\w+',
        r'H:TaleWorlds\.CampaignSystem\.Party\.MobilePartyAi\.', r'H:\S*PartySpeed'])),
    ('A2', ('settlement and encounter menus', [
        r'CampaignGameStarter::(AddGameMenu|AddGameMenuOption|AddWaitGameMenu)', r'GameMenu::(SwitchToMenu|ActivateGameMenu|ExitToLast)',
        r'\bGameMenuOption\b', r'PlayerEncounter::\w+', r'EncounterGameMenu', r'H:\S*GameMenu'])),
    ('A3', ('popups over the map', [
        r'InformationManager::(ShowInquiry|ShowTextInquiry)', r'MBInformationManager::(ShowMultiSelectionInquiry|ShowSceneNotification|AddQuickInformation)',
        r'\bInquiryData\b', r'MultiSelectionInquiryData', r'TextInquiryData', r'SceneNotificationData', r'\bMapNotification\w*',
        r'AddQuestMapNotification', r'MBInformationManager::AddNotice'])),
    ('A4', ('fast-forward time', [
        r'CampaignTime::(Days|Hours|Weeks|Years|Seasons|DaysFromNow|HoursFromNow|WeeksFromNow|YearsFromNow|get_ElapsedDaysUntilNow|get_ElapsedHoursUntilNow|get_ElapsedWeeksUntilNow|get_RemainingDaysFromNow|get_RemainingHoursFromNow)',
        r'Campaign::(set_TimeControlMode|SetTimeSpeed|set_SpeedUpMultiplier|get_SpeedUpMultiplier)', r'CampaignTimeControlMode',
        r'CampaignEvents::get_(HourlyTickEvent|HourlyTickPartyEvent|HourlyTickSettlementEvent|HourlyTickClanEvent|WeeklyTickEvent)',
        r'PregnancyModel', r'H:\S*Pregnancy', r'AddWaitGameMenu'])),
    ('A5', ('missions in their own scenes', [
        r'(CampaignMission|SandBoxMissions|MissionState)::Open\w*', r'Mission::Open\w*', r'TournamentGame\b', r'FightTournamentGame',
        r'TournamentManager::\w+', r'PlayerEncounter::(StartBattle|Start\w*)', r'H:SandBox\.Missions\.\S*', r'H:SandBox\.Tournaments\.\S*',
        r'B:TaleWorlds\.MountAndBlade\.Mission(Behavior|Logic)'])),
    ('A6', ('map UI', [
        r'\bMapScreen\b', r'\bMapView\b', r'MapNavigation\w*', r'\bMapVM\b', r'MapInfoVM', r'MapTracker\w*', r'VisualTrackerManager::\w+',
        r'ITrackableCampaignObject', r'MapEntityVisual', r'PartyVisual\w*', r'MapScene::\w+', r'H:SandBox\.View\.Map\.\S*',
        r'H:TaleWorlds\.CampaignSystem\.ViewModelCollection\.Map\.\S*', r'B:SandBox\.View\.Map\.\S*'])),
    ('A7', ('things placed on the map', [
        r'MobileParty::CreateParty', r'\bCustomPartyComponent\b', r'\bBanditPartyComponent\b', r'MapEvent::\w+', r'\bHideout\b',
        r'StartBattleAction::\w+', r'SiegeEvent\w*::\w+', r'Settlement::get_GatePosition', r'CampaignVec2', r'B:TaleWorlds\.CampaignSystem\.Issues\.IssueBase',
        r'B:TaleWorlds\.CampaignSystem\.Quests\.QuestBase'])),
    ('A8', ('systems that are only numbers', [
        r'ChangeRelationAction::\w+', r'GiveGoldAction::\w+', r'ChangeClanInfluenceAction::\w+', r'GainKingdomInfluenceAction::\w+',
        r'Town::set_(Prosperity|Loyalty|Security)', r'Village::set_Hearth', r'DeclareWarAction::\w+', r'MakePeaceAction::\w+',
        r'ChangeKingdomAction::\w+', r'KingdomDecision', r'MarriageAction::\w+', r'ChangeOwnerOfSettlementAction::\w+',
        r'B:TaleWorlds\.CampaignSystem\.GameComponents\.Default\w*Model', r'B:TaleWorlds\.CampaignSystem\.ComponentInterfaces\.\w*Model'])),
])
# A9 content: modules with no DLL of their own (data only) or a DLL that touches none of A1-A8.
SUB_PROVEN = set()   # submods proven in a run move here (score 3); none yet on 12-06
# Generic bridges reach every mod (MASTER_COMPAT.md): parties (PartyPresence shows every MobileParty), places (quests and issues),
# popups and notices. Menus: only visit options in the game's own settlement menus (MOD_MENUS.md 'Visit'); a mod's own wait,
# event, camp or other menus are a gap. Missions: battle behaviours pass the battle gate; a mod that opens its own scene is a gap
# unless its submod (tournaments) takes it.
GENERIC = {'A1', 'A3', 'A7'}
NEW_PIECE = {'A4': 'time adapter', 'A6': 'map-UI adapter', 'A8': 'shown-in-world pass'}
# R-163 pieces built 12-06 (claude/mods-open-world): pass_time + mod_time_speedup_cap (MOD_TIME.md), minimap + mod_map_ui
# (MOD_MAP_UI.md), shown_* (MOD_SHOWN_IN_WORLD.md), mod_own_menus_as_talk (MOD_MENUS_AS_TALK.md), mod_scenes_in_place
# (MOD_SCENES_IN_PLACE.md). What their owners left as gaps is named below; everything else they cover is score 2 (unproven).
BUILT = {'A4': True, 'A6': True, 'A8': True}
A2_GAPS = ['Molochs', 'Just Give Up', 'PeasantRevenge', 'Retinues', 'Improved Hire Mercenaries', 'Better Bandits Plus',
           'Bannerlord Plus', 'Settlements Change Culture']
A5_GAPS = {'Molochs': 'its duel opens its own scene (MissionState.OpenNew; to PocketDuel)',
           'Blunt Arena': 'our tournament fight never calls PrepareForMatch, so the blunt weapons are not given',
           'Troop Training Expanded': 'our practice fight misses its XP patch'}


def read_tsv(p):
    with io.open(p, encoding='utf-8-sig') as f:
        return [ln.rstrip('\n').split('\t') for ln in f if ln.strip() and not ln.startswith('#')]


def main():
    scan, dlls, man, out = sys.argv[1:5]
    md = sys.argv[5] if len(sys.argv) > 5 else None
    path2mod = {}
    for r in read_tsv(dlls):
        if len(r) >= 4:
            path2mod[r[3].replace('\\', '/').lower()] = (r[1], r[0])
    ev = collections.defaultdict(set)      # module id -> evidence strings
    hits = collections.defaultdict(lambda: collections.defaultdict(set))
    cur = None
    with io.open(scan, encoding='utf-8', errors='replace') as f:
        for ln in f:
            c = ln.rstrip('\n').split('\t')
            k = c[0]
            if k == 'DLL':
                cur = path2mod.get(c[1].replace('\\', '/').lower(), (None, None))[0]
                continue
            if not cur:
                continue
            if k == 'MEMBERS':
                ev[cur].update(c[1].split(' '))
            elif k == 'GAMETYPES':
                ev[cur].update(c[1].split(' '))
            elif k == 'BASE' and len(c) > 2:
                ev[cur].add('B:' + c[2])
            elif k == 'HPATCH':
                ev[cur].add('H:' + c[1])
    folder = {}
    for r in read_tsv(dlls):
        if len(r) >= 2:
            folder[r[1]] = r[0]
    # MOD_MENUS.md's per-mod table: folder -> (visit, wait, event, camp, other)
    menus = {}
    mpath = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'design', 'MOD_MENUS.md')
    with io.open(mpath, encoding='utf-8') as f:
        for ln in f:
            c = [x.strip() for x in ln.strip().strip('|').split('|')]
            if len(c) == 7 and all(x.isdigit() for x in c[1:]):
                menus[c[0]] = tuple(int(x) for x in c[1:6])
    pats = {a: [re.compile(p) for p in v[1]] for a, v in A.items()}
    for mid, items in ev.items():
        for it in items:
            for a, ps in pats.items():
                for p in ps:
                    if p.search(it):
                        hits[mid][a].add(it)
                        break
    hdr = None
    rows = []
    for r in read_tsv(man):
        if hdr is None and r[0] == 'id':
            hdr = r
            continue
        if len(r) < 10:
            continue
        mid, name, batch, order, verdict, system, bridges, submod, mn, note = r[:10]
        if verdict in ('game', 'ours', 'skip', 'alternative', 'turn-off'):
            continue
        has_dll = mid in ev
        h = hits.get(mid, {})
        need = [a for a in A if a in h]
        if verdict == 'needs-port':
            score, why = 0, 'needs a 1.5.7 port'
        elif not has_dll:
            score, why = (2, 'content or data only (A9)') if mid else (1, 'module id not read: unscanned')
            need = ['A9'] if mid else []
        elif not need:
            score, why = 2, 'code touches none of A1-A8'
        else:
            gaps = []
            mm = menus.get(mid) or menus.get(folder.get(mid, ''))
            if mm and mm[1] and 'A4' not in need:
                need.append('A4')
            for a in need:
                if a in NEW_PIECE:
                    if not BUILT.get(a):
                        gaps.append('%s: %s' % (a, NEW_PIECE[a]))
                elif a == 'A2':
                    if any(k.lower() in name.lower() for k in A2_GAPS):
                        gaps.append('A2: own menus not yet talk (MOD_MENUS_AS_TALK.md)')
                elif a == 'A5':
                    g = [v for k, v in A5_GAPS.items() if k.lower() in name.lower()]
                    if g:
                        gaps.append('A5: ' + g[0])
                elif a not in GENERIC:
                    gaps.append('%s: no bridge' % a)
            if submod and submod in SUB_PROVEN:
                score, why = 3, 'our submod, proven'
            elif gaps:
                score, why = 1, '; '.join(gaps)
            else:
                score, why = 2, 'covered by built pieces (unproven)'
        evid = []
        for a in need:
            if a in h:
                ex = sorted(h[a])[:3]
                evid.append('%s[%d]: %s' % (a, len(h[a]), ', '.join(ex)))
        rows.append([mid, name, batch, order, verdict, system, ','.join(need), bridges, submod, str(score), why, ' | '.join(evid)])
    rows.sort(key=lambda r: (int(r[3]) if r[3].isdigit() else 9999))
    with io.open(out, 'w', encoding='utf-8', newline='\n') as f:
        f.write('# open-world fit (tools/compat/open_world_fit.py): first scores from code; watching runs change them on evidence\n')
        f.write('\t'.join(['id', 'name', 'batch', 'order', 'verdict', 'system', 'assumptions', 'bridges', 'submod', 'score', 'why', 'evidence']) + '\n')
        for r in rows:
            f.write('\t'.join(r) + '\n')
    cnt = collections.Counter(r[9] for r in rows)
    acnt = collections.Counter(a for r in rows for a in r[6].split(',') if a)
    print('mods %d; score 0: %d, 1: %d, 2: %d, 3: %d' % (len(rows), cnt['0'], cnt['1'], cnt['2'], cnt['3']))
    print('assumptions: ' + ', '.join('%s %d' % (a, acnt[a]) for a in list(A) + ['A9']))
    gap = collections.Counter()
    for r in rows:
        for g in r[10].split('; '):
            if ':' in g and r[9] == '1':
                gap[g] += 1
    print('score-1 gaps: ' + ', '.join('%s %d' % kv for kv in gap.most_common()))
    if md:
        names = {a: A[a][0] for a in A}
        names['A9'] = 'content only'
        with io.open(md, 'w', encoding='utf-8', newline='\n') as f:
            f.write('# Open-world fit: every mod in the load order (generated)\n\n')
            f.write('Made by `tools/compat/open_world_fit.py` from the mods\' code (ModScan: members, base types, Harmony targets), the\n'
                    'master manifest and MOD_MENUS.md. Step 1 of `roadmap/MODS_IN_OPEN_WORLD_PLAN_1206.md`. Scores: 0 broken, 1 runs but\n'
                    'invisible or a menu, 2 works in the world (covered by a built piece, not yet seen), 3 belongs (seen in a run).\n'
                    'Scores from code are a start; only a watching run (a run id or a picture) moves a mod to 3 or down.\n\n')
            f.write('**%d mods: score 0: %d, 1: %d, 2: %d, 3: %d.**\n\n' % (len(rows), cnt['0'], cnt['1'], cnt['2'], cnt['3']))
            f.write('| Assumption | Mods |\n|---|---|\n')
            for a in list(A) + ['A9']:
                f.write('| %s %s | %d |\n' % (a, names[a], acnt[a]))
            f.write('\n| What holds score-1 mods back | Mods |\n|---|---|\n')
            agg = collections.Counter()
            for r in rows:
                if r[9] != '1':
                    continue
                for g in r[10].split('; '):
                    agg[re.sub(r'\d+ own menu options.*', 'own menus (wait, event, camp, other)', re.sub(r'opens its own scene.*', 'opens its own scene', g))] += 1
            for g, n in agg.most_common():
                f.write('| %s | %d |\n' % (g, n))
            bysys = collections.defaultdict(list)
            for r in rows:
                bysys[r[5] or '(no system)'].append(r)
            for s in sorted(bysys, key=lambda k: -len(bysys[k])):
                rs = bysys[s]
                f.write('\n## %s (%d)\n\n| Mod | Score | Assumptions | Why |\n|---|---|---|---|\n' % (s, len(rs)))
                for r in sorted(rs, key=lambda r: (r[9], r[1].lower())):
                    f.write('| %s | %s | %s | %s |\n' % (r[1].replace('|', '/'), r[9], r[6], r[10].replace('|', '/')))


if __name__ == '__main__':
    main()
