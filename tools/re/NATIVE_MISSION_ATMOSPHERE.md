# What atmosphere a native mission really shows

Found 2026-10-26 (S2) from the Sargot v4 pairs' atmosphere dumps (`<stem>.atmo`, the live block scene+0x33F0..0x3740)
and static RE of TaleWorlds.Native.dll (stamp 0x6ac88eb2). It corrects earlier assumptions in CULTURE_ATMOSPHERES.md and
the pair harness.

## The rule

A mission's MissionInitializerRecord carries `AtmosphereOnCampaign`, which the engine reads in `InitializeMission`.

- **Out of campaign mode** (`PlayingInCampaignMode` false, as custom battles open):
  - the engine loads the record's `AtmosphereName` preset;
  - with no name (`AtmosphereInfo.IsValid` is simply a non-empty AtmosphereName), the scene's own editor atmosphere
    (`SceneObj/<scene>/atmosphere.xml`, e.g. battle_terrain_biome_034 at its 6:00, sun 13.826).
- **In campaign mode** (towns, villages, campaign battles), function `0x196D10`:
  - the integer time of day comes from the info (`[info+0xCC]`, truncated);
  - with the naval flag (`[info+0xB8] == 1`), a TOD_naval preset is chosen by `0x196A80`;
  - otherwise `0x1969A0(hour, storm)` chooses a **TOD_photo** preset, which `0x196190` loads into the block. The engine
    logs "Chosen photo atmosphere: %s" in rgl_log.
  - from the info it then copies only:
    - the season (`+0x3C`);
    - the time and season factors (`+0x30`, `+0x120`, `+0x124`);
    - the sun angle, SunInfo.Angle (`[info+0x48]` into `+0xA0`, when the preset's `+0xB4` passes a check);
    - the wind (`+0x320`, `+0x324`).
- **The preset choice** (`0x1969A0`):
  - t = hour if hour <= 12, else 24 - hour;
  - candidates: every loaded atmosphere whose name contains `TOD_photo`, with or without `rain_storm` by the storm
    flag (`0x197620`/`0x197672`);
  - the first candidate in load order with the least |time_of_day - t| wins.
  - So 9:00 gives TOD_photo_09_00_Cloudy, 18:00 gives TOD_photo_06_00_Cloudy, 8:00 (and 16:00) TOD_photo_07_00_Cloudy
    (its time_of_day is 8), and 22:00 TOD_photo_01_00_SemiCloudy (time_of_day 2).

## What this means

- **The culture files are not used in missions.** DefaultMapWeatherModel's `InterpolatedAtmosphereName`
  (semicloudy_<culture>, semicloudy_field_battle) and its computed sun altitude, ambient, sky, fog and exposure never
  reach a mission's block.
- **Sargot at 09:00** (v4 town half), block against the preset:
  - sun altitude 35, rotation 90, angle 12.05 (the campaign's);
  - sun intensity 600, sky brightness 200;
  - max exposure -5.5, target -7.4, middle grey 0.102;
  - cloud shadows 0.6 / 3 / 0.3 / 0.25, skybox distance 4500;
  - environment multiplier 1.
- **At 18:00** it is TOD_photo_06_00_Cloudy: sun altitude 12, still rotation 90 (the sun in the east), intensity 350,
  sky 45.
- **The open world** is opened in campaign mode too: the engine chose TOD_photo_07_00_Cloudy at load. The director then
  replaces it with the culture curves.
- **Our world against native** (market_9, diff_atmo):
  - sun intensity 3,227 against 600;
  - sky 535 against 200;
  - max exposure -2 against -5.5, target -9.9 against -7.4;
  - cloud shadow amount 0.34 against 0.6, contrast 0.8 against 3.0.
  - That is the "bright, hazy, near-white sky, lifted shadows, low contrast".

## The pair harness

- **Town half:** a real campaign mission, so it shows the photo preset for the launch hour. Valid since 075d02d9, which
  runs one launch per hour.
- **Battle half:** the custom battle must open in campaign mode (98739358, a MissionState.OpenNew prefix). The engine
  then applies the same chooser as for a campaign battle.

## Levers for the world (B4.2)

`atmo_photo_presets` (off until the v5 pairs; Gameplay/World/PhotoAtmosphere.cs). At mission start `photo_native.xml`
is written: semicloudy_field_battle as a template, with hours 5-19 replaced by the values of the preset native's chooser
picks for each hour.
- **Floats** ease between hours on flat tangents.
- **The skybox, grade and sun-texture tracks** and the sun and fog colours step at the hour.
- **The night** (before 5:00, after 19:00) stays the template's.
- **Where it goes:** the scene's own path (the loader's first try) and our module's folder.
- **How it applies:** CultureAtmospheres loads it as the dominant file, the director reads it at the clock hour, our
  clock's sun is written over it, and the weather files still take over in rain and snow.
- **If the engine doesn't find the file,** the log says so and the culture files stay.
- **Hours to presets** (as the engine's own log confirms for 8, 9 and 18):

| Hours | Preset |
|---|---|
| 5 / 19 | 05_00_sunset |
| 6 / 18 | 06_00_Cloudy |
| 7 / 17 | 06_30_cloudy_sunset2 |
| 8 / 16 | 07_00_Cloudy |
| 9 / 15 | 09_00_Cloudy |
| 10 / 14 | 10_00_Cloudy |
| 11, 12, 13 | 11_00_Cloudy |

**The sun.** Native's mission sun is the preset's own altitude (35 degrees at 9:00, 12 at 18:00) at its fixed rotation 90, with
the campaign's tilt. DefaultMapWeatherModel.GetSunPosition's arc never reaches the block. The `sun_model_native` switch that
mirrored that arc was retired (2026-10-26). The world keeps its solar sun.

**The countryside:** native's campaign battles take the same campaign-mode path. A field battle at an hour shows the same
TOD_photo preset as a town at that hour, the rain_storm variants in a storm, and TOD_naval presets at sea. So the battle
maps' look is these presets too, and the switch applies map-wide, as native does. Native's rule (B1: the culture's file
inside a settlement) has no effect while it is on.
