"""Offline tests for check_load_time_words.py (S5 12-01). python -I tools/check_load_time_words_test.py -> PASS lines, ALL PASS / exit 1."""
import os
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_load_time_words as c  # noqa: E402

FAILS = []


def check(name, ok):
    print(('PASS ' if ok else 'FAIL ') + name)
    if not ok:
        FAILS.append(name)


T = {'terrain_lod_fine_scale': 'Fixed', 'water_field_query': 'OnLate', 'pb_gun_company': 'OffPerCall'}


def R(mode, texts=(), profile=None):
    return c.refusals(mode, texts, table=T, profile=profile)


check('the 15a escape: set: on a Fixed key is refused', len(R('livingnew town_V1 set:terrain_ring=1 set:terrain_lod_fine_scale=1 pair:x')) == 1)
check('the refusal names the key and the remedy', 'battle_settings.txt' in R('set:terrain_lod_fine_scale=1')[0])
check('a Fixed key set to what the run file loads anyway is allowed',
      R('set:terrain_lod_fine_scale=1', ['battle_settings.txt=a=0;terrain_lod_fine_scale=1;b=2']) == [])
check('... but not to another value', len(R('set:terrain_lod_fine_scale=0', ['battle_settings.txt=terrain_lod_fine_scale=1'])) == 1)
check('OnLate: set: on allowed, off refused', R('set:water_field_query=1') == [] and len(R('set:water_field_query=0')) == 1)
check('OffPerCall: set: off allowed, on refused', R('set:pb_gun_company=0') == [] and len(R('set:pb_gun_company=1')) == 1)
check('keys not listed and other run files are ignored',
      R('set:terrain_ring=1 set:water_dry_draw=1', ['world_scene.txt=cwe_naval_rm89vc13', 'pairs.tsv=a\tb']) == [])
check('a run file line form (key=value per line) counts as loaded', R('set:terrain_lod_fine_scale=1', ['x=1\nterrain_lod_fine_scale=1\n']) == [])
with tempfile.TemporaryDirectory() as d:
    prof = os.path.join(d, 'battle_settings.shipping.txt')
    Path(prof).write_text('# profile\nterrain_lod_fine_scale=0\n', encoding='utf-8')
    check('the shipping profile is what loads when nothing else says: its value allowed, another refused',
          R('set:terrain_lod_fine_scale=0', profile=prof) == [] and len(R('set:terrain_lod_fine_scale=1', profile=prof)) == 1)
    check('a run file over the profile wins', R('set:terrain_lod_fine_scale=1', ['battle_settings.txt=terrain_lod_fine_scale=1'], profile=prof) == [])
check('the list equals SettingsLoadTime.cs (--verify)', c.main(['--verify']) == 0)
print('ALL PASS' if not FAILS else f'{len(FAILS)} FAILED')
sys.exit(1 if FAILS else 0)
