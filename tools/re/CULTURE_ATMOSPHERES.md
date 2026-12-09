# Culture atmospheres, scene look and the WorldReady gate (static RE, 2026-10-24, session S2)

TaleWorlds.Native.dll stamp `0x6ac88eb2` (checked 2026-10-24: unchanged). Tools: tools/re/disfn.py, strxref.py, and a
rip-resolving variant kept in the session scratchpad. Code: Gameplay/World/CultureAtmospheres.cs, SceneLook.cs,
WorldReady.cs. Context: PLAN_LOOKS_FIDELITY_KCD2 section 2 (c), DAYNIGHT_SEASONS.md 1.4.

## 1. The engine question: can the interpolated-atmosphere loader be called for another name? Yes.

`MBMapScene.LoadAtmosphereData` (`0x62B830`, one argument: the scene):

| Address | What |
|---|---|
| `0x62B875..0x62B88D` | `0x715D90(heap, 0xEA0, 8, 3)` then ctor `0x41FB40`: a new `rglInterpolated_atmosphere` |
| `0x62B895..0x62B8E0` | a 32-byte small string on the stack (vtable, buffer pointer, length 12); `strcpy_s(buf, 0x20, "campaign_map")` through an import, the name from **`lea r8, [rip+0x4F8EB8]` at `0x62B8D1`** (`4C 8D 05 B8 8E 4F 00`, string at `0xB24790`) |
| `0x62B8E7..0x62B8F3` | `0x7122A0(&tmp, scene+0x2AB0)`: a copy of the scene's path string |
| `0x62B90C` | **loader `0x424680(obj, pathString, nameString)`** |
| `0x62B946..0x62B975` | the old object at `scene+0x3748` destroyed (`0x9DC530` import, vtable[0](obj, 0), `0x73B0C0`), the new one stored |
| `0x62B983` | `0x1D2690(scene+0x99580)`: a list scan unrelated to the atmosphere (indices into an entity list) |

**The length is an immediate too:** `mov dword ptr [rsp+0x60], 0xC` at `0x62B8C9` (`C7 44 24 60 0C 00 00 00`) sets the
stack string's length to 12 = strlen("campaign_map"). Left alone, every other name loads an object with no curves, and
the evaluator's first lookup faults (`Native+0x35B82F` under `0x358FB0`, first two runs 2026-10-24, cwe_crash.txt in
run 20261024_143932). The runtime writes that immediate per load and puts 12 back with the name.

The object's curve container is at `interp+0xE20` (the evaluator loads it before every curve, `0x42137B`; the sampler
`0x358FB0(container, &name, frame)` -> `0x35B820` reads `[container+8+0x10]`): null when nothing parsed, which is the
check the runtime makes after each load (an empty object is never evaluated and is destroyed at the end).

The loader `0x424680` builds `"Atmospheres/Interpolated/<name>.xml"` paths (string ops, `0x70EA70` file open,
`0x70F0A0`/`0x70F190` parse, `0x420890` curves into the object) and does **no per-scene work**. So the whole route is:
re-point the one `disp32` at `0x62B8D1+3` to a 32-byte buffer of ours (in-place, stamp and bytes checked, restorable),
write the wanted name into it (at most 31 characters: `semicloudy_field_battle` is 23), clear `+0x3748` so the current
object is not destroyed, call the managed `MBMapScene.LoadAtmosphereData(scene)`, take the new pointer, put the old one
back, and put `"campaign_map"` back into the buffer at once (the campaign map's own `MapScene.Load` calls the same
function). Objects are kept in a table; at mission end each is destroyed through the same engine call (loading
`campaign_map` over it), so the scene ends holding one engine-made object as before. Measured in code, not yet in
game: the `dn:cult` test (below) is the first run.

`MBMapScene.SetFrameForAtmosphere` (`0x62C510`) reads only `+0x3748` (`0x62C57F`, `0x62C5B0`, `0x62C5BF`, and the four
sound-parameter blocks): frame stored at `interp+0xE1C`, TOD `+0x341C` = frame x 0.1, evaluator
`0x421330(interp, scene+0x33F0)`, scattermap blend `0x423F00(interp, scene)` (reads the scene's own scattermap table at
`scene+0x99590/+0x995B0`, indexed by the frame; same for every file). Swapping the pointer before each call is enough.

## 2. What the evaluator writes (0x421330), so two files can be blended

Block-relative stores, in evaluation order (all `movss` floats unless noted; each `inc`s the version and clears the dirty
bits shown):

```
0x98 (bit0)  0x9c sun altitude (bits1,2)  0x1dc (bit2)  0xa0 sun angle (bits1,2)
0xac sun rotation -> also 0x314 (bits0-2)  0xb0 skybox rotation -> also 0x314 (bit2)  0xb4 (bits0,2)  0xbc (bits0,2)
0xc0  0xa4 (bits1,2)  0xa8 (bits1,2)  0x114 fog density (bit2)  0x118 (bit2)
0x2e4 0x2e8 0x2ec  = SetFogAdvanced's falloff offset / min fog / start distance (bit2)
0x2d4 0x2d0 0x2d8  0x1d4 0x1d0 0x1e0 0x1e4  0x2f0 0x2f4 0x2f8 0x2fc 0x300 0x304 (six, no bits: cloud shadow)
0x1d8 0x1ec 0x1f0 0x1f4 0x1e8 0x1f8 0x1fc 0x200 0x204 0x1b8 0x2e0 (bit2)
0xc4 movups float4 (bit2)
strings: block+0x68, +0x48, +0x130, +0x70, +0x90 (skybox texture, sun texture, ... through 0x712180/0x9DC0C1)
colour grade: 0x4235AB calls 0x424F10(block, texture) -- the same call SetColorGradeBlend (0x4C4FB0) makes for its
first texture; its callers are only these two.
```

The curve names live in global strings initialised at start-up (not resolvable statically), so the fields are known by
offset, not by name, except where a managed setter writes the same offset (sun, fog density, fog advanced, sky
rotation). Blending: evaluate the minor file, snapshot the block, evaluate the dominant file, move every float above
except the three rotations toward the snapshot by the minor weight. Strings, skybox and scattermaps are the dominant's.
The director's `WriteSun` overwrites the sun fields afterwards anyway.

## 3. Per-scene properties: where the xscene reader puts them (0x1BEB60)

| Property | Scene field | Consumer |
|---|---|---|
| `fog_start_distance` | `scene+0x770` (float) | read in several render functions (disp scan: `0x1D5AB0`, `0x19E210`...; not yet traced) |
| `scene_fog_falloff_offset` | `scene+0x2D9C` (float) | `0xC80F0`, `0x19E210`, `0x34A420`, `0x380560` (the envmap face render) |
| `enforced_color_grade` | rglString at `scene+0x750` (buffer `+0x758`, length `+0x760`) | **render setup `0x1BA35A`**: while the length is over 0 the texture is looked up by name (`0x9DFC0`) and swapped into `scene+0x3C88` every frame; else `+0x3C88` is cleared |
| `scene_scale_multiplier` | `scene+0x794` | render setup |
| `wind` | the wind object (`SetGlobalWindVelocity`) | |

Survey of the 440 settlement scenes with a centre location (tools/.. session scratch `scene_props.json`):
fog_start 50 (386), 30 (35), 35 (8), 20 (8), 25 (2), 45 (1); falloff offset 0 (434), 1 (4), 0.1, 0.2; enforced grade
empty (422), `cg_75c_5b` 4, `color_grade_sturgia_soft` 4, `color_grade_empire_soft` 3, `color_grade_battania_soft` 3,
`cg_75c` 2, `color_grade_aserai_soft`, `cg_50c_5b`; wind unset (385), `1,0` (44) and a dozen others; `north_angle`
all over the compass (174 at 0). **Our world** (`cwe_naval_full/scene.xscene`): fog_start 0, falloff 0,
**enforced grade `color_grade_empire_harsh`**, wind 1.505,1.317, north 0, prt 0.7. Epicrotea (`empire_town_g`): fog
start 30, falloff 0, no enforced grade, wind 1.4,1.2, north 341.9, prt 0.5. So two of the "one global haze" causes are
the world's own scene properties: fog from the camera (0 against native's 50/30) and one harsh grade over every culture's
curves.

What SceneLook does: at the director's start the world's enforced grade length is set to 0 (put back at mission end),
`+0x770` goes to `fog_start_base` (50) and `+0x2D9C` to 0; at 4 Hz the nearest settlement's values blend in over its
outer ring plus `scene_look_fade_m` (300 m); an enforced grade crossfades through `SetColorGradeBlend("", grade, t)` (an
empty first name leaves the curves' texture in place: `0x4C4FFC..0x4C5010` skips the first lookup when the string is
empty). Whether `+0x770` is read live or baked at load is the first thing `dn:cult` photographs (0 / 30 / 50 / 150 m).
Not blended: `north_angle` (one scene, one north; the director's sun), `prt_multiplier` (no GI data of ours), the
out-of-bounds vignette (alpha 0 in every scene; it is not a look).

## 4. The campaign's choice of file (DefaultMapWeatherModel, decompiled)

`GetSelectedAtmosphereId`: `semicloudy_field_battle`; at a fortification or village `semicloudy_<culture.StringId>`;
winter: `semi_snowy` (snow < 0.85) or `dense_snowy`; else `wet` when rain > 0.6, and when raining `semi_rainy`
(< 0.85) or `dense_rainy`. `GetSeasonRainAndSnowDataForOpeningMission` per `WeatherEvent`: Clear (rain 0; winter
re-read as autumn/spring), LightRain (rain 0.7, not "raining": so `wet`), HeavyRain (raining, rain 0.85-1.0:
`dense_rainy`), Snowy (season forced to winter, rain 0.55, snow 0.55-0.85: `semi_snowy`), Blizzard (winter, 0.85/0.85:
`dense_snowy`), Storm (raining, 0.85-1.0: `dense_rainy`). CultureAtmospheres maps the same way; a snowy event outside
the scene's native winter cannot switch the season live (DAYNIGHT_SEASONS 5), so it falls back to `wet` / `semi_rainy`
with no snowfall, logged.

## 5. WorldReady

Items, load-bearing unless marked: engine build stamp; XmlPoolPatch (position limit, pools); RenderAllocPatch (shift
wanted = `render_alloc_shift`); NavmeshImportPatch; NodeCapPatch (when `node_cap.txt` asks); OcclusionLeakPatch; the
campaign tick's three reflection targets; TerrainLod (load-bearing only with `terrain_ring` on; it also guards the
scratch-slot probe, which now returns 0 on another build instead of reading two raw scene offsets); optional:
CultureAtmospheres name patch, EnvmapPatch, AStarCapPatch, FloraPatch. A patch off by its own switch or by
`no_world_patches.txt` is "off", not missing. The block is logged after the patches apply, listed again at every world
open, and a missing load-bearing item refuses with an inquiry (`world_ready_gate=0`: log and open anyway). In a test
run the refusal writes `autotest_result.txt` so the runner ends instead of waiting.

## 6. Open

- `+0x770` live or baked (dn:cult shots).
- The curve names for the 40 float offsets (a runtime dump: evaluate campaign_map at two hours against the XML values
  would name most of them).
- The envmap (S2 of E1) and static shadows (S3) spikes still unrun; `dn:s2` and `dn:s3` exist.
