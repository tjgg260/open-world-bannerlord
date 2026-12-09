"""R-141: Persistent Bannerlord's tunes in the game's own music (offline; the switch is pb_music, default 0).

The player moment: "Riding out of Sargot at dusk, the road music turns to a lone fiddle playing Kalenda Maya; in the
tavern that night two musicians play a saltarello on hurdy-gurdy and drum while a girl dances." Pillars: light and air,
people with routines.

Fourteen of PB's 54 MIDI tunes, chosen by period and culture (the 1100-1300 tunes first, then folk tunes that sound
of the land; no famous concert pieces, nothing flagged RIGHTS RISK in the catalogue), each arranged for PB's own
soundfonts and rendered once to audio (midi_render.py). They join native music two ways, never replacing it:

- Travel: each tune is a group in a native campaign theme (the culture's "Campaign A", or Campaign Standard), merged at
  load by the mod (Gameplay/Pb/PbMusic.cs): native PSAI then picks among native's tracks and ours by its own weights.
  Battles and sieges keep native's orchestra only: a soft folk tune in a battle reads as a mistake (the cut is in the
  report, R-141).
- Taverns and halls: each tune is a native SettlementMusicData track (location tavern or lords_hall, culture, the
  instruments the musicians hold, tempo for their hands), at most two per culture and place, so native's two stay at
  least half. The mod loads this file only when pb_music is 1.

Writes (all generated; re-run after any change here):
  companion/CalradiaWorldEnginePB/Music/soundtrack.xml               (PSAI themes: ours, to merge into native's)
  companion/CalradiaWorldEnginePB/ModuleData/pb_r141_music_tracks.xml (MusicTracks, loaded by code)
  companion/CalradiaWorldEnginePB/ModuleData/pb_r141_music_sounds.xml (module_sound names the tracks play)
  companion/CalradiaWorldEnginePB/pb_music.tsv                        (the rendered audio: seconds, bytes, SHA-256)
  <durable>/PC/pb_<id>.ogg                                            (the audio; staged by stage_pb.ps1 -Music)

    python -I tools/assets/pb/pb_music.py [--durable C:\\Users\\tjgg2\\cwe_fb2\\ext_persistent\\pb_r141_music] [--xml-only]
"""
import argparse
import hashlib
import os
import shutil
import subprocess
import sys
import tempfile
import wave
from xml.sax.saxutils import escape

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import midi_render as R  # noqa: E402

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..', '..'))
MOD = os.path.join(REPO, 'companion', 'CalradiaWorldEnginePB')
PB_MUSIC = r'C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_1.8.0\ModuleData\Music'
DURABLE = r'C:\Users\tjgg2\cwe_fb2\ext_persistent\pb_r141_music'

# Ids: our themes are THEME_BASE + the native theme they join (PbMusicRules.cs reads the same numbers).
THEME_BASE = 91400000
SEGMENT_BASE = 91500000
GROUP_BASE = 91600000

A = 'Ancient Instruments Of The World.sf2'
T = 'ArabTurk.sf2'

# Native themes (TaleWorlds.MountAndBlade.MusicTheme) a tune may join: travel only.
NATIVE_THEMES = {1: 'Campaign Standard', 24: 'Vlandia Campaign Dramatic', 28: 'Aserai Campaign A', 29: 'Batannia Campaign A',
                 30: 'Empire Campaign A', 31: 'Empire Campaign B', 33: 'Sturgia Campaign A', 34: 'Vlandia Campaign A',
                 10247: 'NordCampaign'}

# Corrections (cents) measured by check_pb_music.py, 2026-11-29: the crwth sample sounds 45 cents sharp, the bone flute's is
# tagged with the wrong root (plays an A an octave up after -360), the lyre 17 cents flat.
# id, PB file, title, culture, {channel: (font, bank, preset, gain, drum[, cents])}, travel themes, (place, instruments), tempo
TUNES = [
    ('kalenda_maya', 'Kalenda Maya', 'vlandia', {1: (A, 0, 16, 1.0, False)}, [34, 1], ('tavern', ['vielle']), 110),
    ('a_lentrada', "A l'entrada del temps clar", 'vlandia', {1: (A, 0, 21, 1.0, False, -360)}, [34], None, 100),
    ('saltarello', 'Saltarello', 'vlandia', {1: (A, 0, 16, 0.8, False), 2: (A, 0, 29, 0.9, False), 3: (A, 0, 6, 0.8, False),
                                             10: (A, 0, 1, 0.8, True)}, [1], ('tavern', ['hurdy_gurdy', 'bodhran', 'dancing']), 130),
    ('palastinalied', 'Palastinalied', 'vlandia', {1: (A, 0, 2, 1.0, False, -45), 3: (A, 0, 2, 0.6, False, -45)}, [1], ('lords_hall', ['vielle']), 90),
    ('greensleeves', 'Greensleeves', 'vlandia', {1: (A, 0, 12, 1.0, False, 17)}, [34], ('lords_hall', ['harp']), 80),
    ('quarte_estampie', 'La Quarte Estampie Royal', 'empire', {1: (A, 0, 29, 0.9, False), 2: (A, 0, 6, 0.8, False)}, [30],
     ('lords_hall', ['hurdy_gurdy', 'harp']), 120),
    ('stella_splendens', 'Stella splendens', 'empire', {1: (A, 0, 29, 0.8, False), 2: (A, 0, 6, 0.8, False)}, [31], ('lords_hall', ['harp']), 80),
    ('herr_mannelig', 'Herr Mannelig', 'sturgia', {1: (A, 0, 2, 0.8, False, -45), 2: (A, 0, 16, 1.0, False), 3: (A, 0, 6, 0.7, False),
                                                   4: (A, 0, 0, 0.8, True), 10: (A, 0, 1, 0.8, True)}, [33, 10247],
     ('tavern', ['vielle', 'bodhran']), 120),
    ('varvindar_friska', 'Varvindar friska', 'sturgia', {2: (A, 0, 16, 1.0, False), 3: (A, 0, 6, 0.8, False), 4: (A, 0, 1, 0.5, True),
                                                         6: (A, 0, 1, 0.5, True)}, [33], ('lords_hall', ['harp', 'vielle']), 100),
    ('john_barleycorn', 'John Barleycorn', 'battania', {1: (A, 0, 28, 0.9, False), 2: (A, 0, 6, 0.8, False), 3: (A, 0, 2, 0.6, False, -45)}, [29],
     ('tavern', ['flute', 'harp']), 110),
    ('soldiers_joy', "Soldier's Joy", 'battania', {1: (A, 0, 16, 1.0, False), 2: (A, 0, 6, 0.8, False)}, [29],
     ('tavern', ['vielle', 'bodhran', 'dancing']), 125),
    ('nihavent_longa', 'Nihavent Longa', 'aserai', {1: (T, 20, 25, 1.0, False)}, [28], ('tavern', ['oud', 'dancing']), 120),
    ('sehnaz_longa', 'Sehnaz Longa', 'aserai', {1: (T, 20, 44, 1.0, False)}, [28], ('lords_hall', ['oud']), 115),
    ('katibim', 'Katibim', 'aserai', {1: (T, 20, 73, 1.0, False)}, [28], ('tavern', ['nay']), 95),
]

NATIVE_PER_PLACE = 2   # native's settlement_tracks.xml: two per culture and place (2026-11-29, 1.5.7)
PREBEAT, POSTBEAT_S, ROOM = 1000, 1.0, 0.18


def checks():
    """The rules, before anything is written: travel targets known, at most native's count per culture and place."""
    bad = []
    seen = {}
    ids = set()
    for t in TUNES:
        tid, _, cult, arr, travel, place, tempo = t
        if tid in ids:
            bad.append('tune %s twice' % tid)
        ids.add(tid)
        for th in travel:
            if th not in NATIVE_THEMES:
                bad.append('%s joins theme %d, not a native travel theme' % (tid, th))
        if place:
            k = (cult, place[0])
            seen[k] = seen.get(k, 0) + 1
        if not arr:
            bad.append('%s has no parts' % tid)
    for k, n in seen.items():
        if n > NATIVE_PER_PLACE:
            bad.append('%s %s: %d PB tracks, more than native\'s %d' % (k[0], k[1], n, NATIVE_PER_PLACE))
    return bad


def render_all(durable, fonts):
    os.makedirs(os.path.join(durable, 'PC'), exist_ok=True)
    ffmpeg = shutil.which('ffmpeg')
    if not ffmpeg:
        raise SystemExit('ffmpeg not found')
    rows = []
    for tid, title, cult, arr, travel, place, tempo in TUNES:
        parts = dict((c, (fonts[x[0]],) + tuple(x[1:])) for c, x in arr.items())
        mix, length, voices = R.render(os.path.join(PB_MUSIC, 'Songs', tid + '.mid'), parts, ROOM)
        mix = R.normalise(mix)
        with tempfile.TemporaryDirectory() as td:
            wav = os.path.join(td, tid + '.wav')
            R.write_wav(wav, mix)
            out = os.path.join(durable, 'PC', 'pb_%s.ogg' % tid)
            subprocess.run([ffmpeg, '-loglevel', 'error', '-y', '-i', wav, '-c:a', 'libvorbis', '-q:a', '5', out], check=True)
        samples = len(mix)
        data = open(out, 'rb').read()
        rows.append((tid, 'PC/pb_%s.ogg' % tid, samples, len(data), hashlib.sha256(data).hexdigest(), voices))
        print('%-18s %6.1f s  %5d voices  %7d bytes' % (tid, samples / R.RATE, voices, len(data)))
    with open(os.path.join(MOD, 'pb_music.tsv'), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write('id\tfile\tsamples\tbytes\tsha256\tvoices\n')
        for r in rows:
            fh.write('\t'.join(str(x) for x in r) + '\n')
    return dict((r[0], r[2]) for r in rows)


def read_samples():
    out = {}
    with open(os.path.join(MOD, 'pb_music.tsv'), encoding='utf-8') as fh:
        next(fh)
        for line in fh:
            f = line.rstrip('\n').split('\t')
            out[f[0]] = int(f[2])
    return out


def soundtrack_xml(samples):
    by_theme = {}
    for i, t in enumerate(TUNES):
        for th in t[4]:
            by_theme.setdefault(th, []).append((i, t))
    L = ['<?xml version="1.0" encoding="utf-8"?>',
         '<!-- Generated by tools/assets/pb/pb_music.py (R-141). Persistent Bannerlord tunes (the PB team\'s), rendered with their',
         '     soundfonts. Each theme here is THEME_BASE + the native theme it joins; the mod moves its groups into that native theme',
         '     at load when pb_music is 1 and drops them when it is 0 (Gameplay/Pb/PbMusic.cs). Never triggered as themes of their own. -->',
         '<PsaiProject xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">',
         '  <SerializedByProtocolVersion>1.0</SerializedByProtocolVersion>',
         '  <Properties>', '    <ModuleIdPrefix></ModuleIdPrefix>', '    <WarningThresholdPreBeatMillis>1500</WarningThresholdPreBeatMillis>',
         '    <DefaultCalculatePostAndPrebeatLengthBasedOnBeats>false</DefaultCalculatePostAndPrebeatLengthBasedOnBeats>',
         '    <DefaultSegmentSuitabilites>3</DefaultSegmentSuitabilites>', '    <ForceFullRebuild>true</ForceFullRebuild>',
         '    <VolumeBoost>0</VolumeBoost>', '    <ExportSoundQualityInPercent>90</ExportSoundQualityInPercent>',
         '    <DefaultPrebeats>1</DefaultPrebeats>', '    <DefaultPostbeats>4</DefaultPostbeats>', '    <DefaultBpm>100</DefaultBpm>',
         '    <DefaultPrebeatLengthInSamples>1000</DefaultPrebeatLengthInSamples>',
         '    <DefaultPostbeatLengthInSamples>3000</DefaultPostbeatLengthInSamples>', '  </Properties>', '  <Themes>']
    post = int(POSTBEAT_S * R.RATE)
    for th in sorted(by_theme):
        tid_theme = THEME_BASE + th
        L += ['    <Theme>', '      <Name>PB into %s</Name>' % escape(NATIVE_THEMES[th]), '      <Id>%d</Id>' % tid_theme,
              '      <ThemeTypeInt>1</ThemeTypeInt>', '      <Serialization_ManuallyBlockedThemeIds />',
              '      <IntensityAfterRest>0.01</IntensityAfterRest>', '      <MusicPhaseSecondsAfterRest>15</MusicPhaseSecondsAfterRest>',
              '      <MusicPhaseSecondsGeneral>15</MusicPhaseSecondsGeneral>', '      <RestSecondsMin>30</RestSecondsMin>',
              '      <RestSecondsMax>90</RestSecondsMax>', '      <FadeoutMs>20</FadeoutMs>', '      <Priority>1</Priority>',
              '      <WeightingSwitchGroups>0</WeightingSwitchGroups>', '      <WeightingIntensityVsVariance>1</WeightingIntensityVsVariance>',
              '      <WeightingLowPlaycountVsRandom>0.3</WeightingLowPlaycountVsRandom>', '      <Groups>']
        for i, t in by_theme[th]:
            seg = SEGMENT_BASE + 100 * (i + 1) + t[4].index(th)
            grp = GROUP_BASE + 100 * (i + 1) + t[4].index(th)
            n = samples[t[0]]
            L += ['        <Group>', '          <Name>PB %s</Name>' % escape(t[1]), '          <Segments>', '            <Segment>',
                  '              <Name>pb_%s</Name>' % t[0], '              <Id>%d</Id>' % seg,
                  '              <IsAutomaticBridgeSegment>false</IsAutomaticBridgeSegment>', '              <Intensity>0.4</Intensity>',
                  '              <IsUsableAtStart>true</IsUsableAtStart>', '              <IsUsableInMiddle>true</IsUsableInMiddle>',
                  '              <IsUsableAtEnd>true</IsUsableAtEnd>', '              <AudioData>',
                  '                <_prebeatLengthInSamplesEnteredManually>%d</_prebeatLengthInSamplesEnteredManually>' % PREBEAT,
                  '                <_postbeatLengthInSamplesEnteredManually>%d</_postbeatLengthInSamplesEnteredManually>' % post,
                  '                <Path>pb_%s.wav</Path>' % t[0], '                <Bpm>%d</Bpm>' % t[6],
                  '                <PreBeats>1</PreBeats>', '                <PostBeats>4</PostBeats>',
                  '                <CalculatePostAndPrebeatLengthBasedOnBeats>false</CalculatePostAndPrebeatLengthBasedOnBeats>',
                  '                <PreBeatLengthInSamples>%d</PreBeatLengthInSamples>' % PREBEAT,
                  '                <PostBeatLengthInSamples>%d</PostBeatLengthInSamples>' % post,
                  '                <TotalLengthInSamples>%d</TotalLengthInSamples>' % n, '                <SampleRate>44100</SampleRate>',
                  '              </AudioData>',
                  '              <CalculatePostAndPrebeatLengthBasedOnBeats>false</CalculatePostAndPrebeatLengthBasedOnBeats>',
                  '              <PreBeatLengthInSamples>%d</PreBeatLengthInSamples>' % PREBEAT,
                  '              <PostBeatLengthInSamples>%d</PostBeatLengthInSamples>' % post, '              <PreBeats>1</PreBeats>',
                  '              <PostBeats>4</PostBeats>', '              <Bpm>%d</Bpm>' % t[6], '              <SampleRate>44100</SampleRate>',
                  '              <BitsPerSample>16</BitsPerSample>', '              <ThemeId>%d</ThemeId>' % tid_theme,
                  '              <Serialization_ManuallyBlockedSegmentIds />', '              <Serialization_ManuallyLinkedSegmentIds />',
                  '              <DefaultCompatibiltyAsFollower>allowed_implicitly</DefaultCompatibiltyAsFollower>',
                  '            </Segment>', '          </Segments>', '          <Description />',
                  '          <Serialization_Id>%d</Serialization_Id>' % grp,
                  '          <Serialization_ManuallyBlockedGroupIds>', '            <int>%d</int>' % grp,
                  '          </Serialization_ManuallyBlockedGroupIds>', '          <Serialization_ManuallyLinkedGroupIds />',
                  '          <Serialization_ManualBridgeSegmentIds />', '        </Group>']
        L += ['      </Groups>', '    </Theme>']
    L += ['  </Themes>', '</PsaiProject>', '']
    return '\n'.join(L)


def tracks_xml():
    L = ['<?xml version="1.0" encoding="utf-8"?>',
         '<!-- Generated by tools/assets/pb/pb_music.py (R-141). Persistent Bannerlord tunes for native tavern and hall musicians.',
         '     Loaded by the mod only when pb_music is 1 (Gameplay/Pb/PbMusic.cs), never through SubModule.xml. -->',
         '<MusicTracks>']
    for tid, title, cult, arr, travel, place, tempo in TUNES:
        if not place:
            continue
        L += ['\t<MusicTrack id="pb_%s" event_id="pb_music_%s" culture="Culture.%s" location="%s" tempo="%d">' % (tid, tid, cult, place[0], tempo),
              '\t\t<Instruments>'] + ['\t\t\t<Instrument id="%s" />' % i for i in place[1]] + ['\t\t</Instruments>', '\t</MusicTrack>']
    L += ['</MusicTracks>', '']
    return '\n'.join(L)


def sounds_xml():
    L = ['<?xml version="1.0" encoding="utf-8"?>',
         '<!-- Generated by tools/assets/pb/pb_music.py (R-141). The tavern and hall tunes as 3D sounds at the musicians. Names',
         '     only: nothing plays them unless pb_music loads pb_r141_music_tracks.xml. Paths: stage_pb.ps1 -Music. -->',
         '<base xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" type="module_sound">',
         '\t<module_sounds>']
    for tid, title, cult, arr, travel, place, tempo in TUNES:
        if place:
            L.append('\t\t<module_sound name="pb_music_%s" is_2d="false" sound_category="mission_ambient_3d_medium" path="pb_music/pb_%s.ogg" />' % (tid, tid))
    L += ['\t</module_sounds>', '</base>', '']
    return '\n'.join(L)


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(text)


def main(argv):
    ap = argparse.ArgumentParser()
    ap.add_argument('--durable', default=DURABLE)
    ap.add_argument('--xml-only', action='store_true')
    a = ap.parse_args(argv)
    bad = checks()
    for b in bad:
        print('FAIL', b)
    if bad:
        return 1
    if a.xml_only:
        samples = read_samples()
    else:
        fonts = {A: R.SoundFont(os.path.join(PB_MUSIC, A)), T: R.SoundFont(os.path.join(PB_MUSIC, T))}
        samples = render_all(a.durable, fonts)
    write(os.path.join(MOD, 'Music', 'soundtrack.xml'), soundtrack_xml(samples))
    write(os.path.join(MOD, 'ModuleData', 'pb_r141_music_tracks.xml'), tracks_xml())
    write(os.path.join(MOD, 'ModuleData', 'pb_r141_music_sounds.xml'), sounds_xml())
    print('%d tunes, %d travel groups, %d tavern/hall tracks' % (len(TUNES), sum(len(t[4]) for t in TUNES), sum(1 for t in TUNES if t[5])))
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
