# Window effects: smoke, dust and mist on a window (R-121, light and air)

Status: **built and offline-green; not yet seen in a game run.** Branch `claude/light-2-window-fx` (on origin/main, with the
hero-spots branch merged in). Switches: three builder flags, **all off by default**. They are not `battle_settings` keys, so the
shipped profile does not change. Proof comes in batch 4 (faster-builds-2 puts the flags into the combined build; the tour and the
by-eye read are theirs to book).

## What it places

| Flag | Kind | Native prefab (library id) | Where it lives | Why this one |
|---|---|---|---|---|
| `--window-smoke` | smoke | `prt_outdoor_smoke_medium` (Prefabs/lighting.xml) | 60-300 m from a settlement centre, off the core | an `effect_ref` to `outdoor_smoke_medium`, the one library smoke with no level gate that a prefab can place |
| `--window-dust` | dust | `dust_spawner_a` (Prefabs/props_other.xml) | open dry ground, anywhere off the roads and cores | the library dust emitter; its emitters sit inline in the library prefab (not made at run time), so this is the one id whose draw is unproven |
| `--window-mist` | mist | `prt_wm_exponential_dust` (Prefabs/props_other.xml) | the hollows: ground 2 m or more under the mean of 8 samples 120 m round | **mist uses the fog / exponential-dust family.** Native has no effect named "mist"; `prt_wm_exponential_dust` is the weather-map dust-haze effect that reads as a low haze |

Each id was checked offline against Native's Prefabs (`window_fx.py --prefabs` and `test_window_fx.py`): it is a `game_entity` of
the game, it carries a particle component, and it has no `<level>` gate. The builder places the piece as a countryside entity
(tag `cwe_fx`) in its 512 m cell, on the final ground at its own height, the same way `--hero-spots` places its kits.

## Placement rules (procedural, no hand placing)

The user, 2026-11-22: "i dont want to have to hand design the world". So nothing here is a list of hand-picked points: a 50 m grid
over the window, a share of the cells picked by a stable hash (crc32 of kind, column and row, so the same window always gives the same
pieces), then greedy spacing per kind. In map metres, every placement must be:

- on **dry flat ground**: over the sea + 0.4 m (the builder's sea + 0.3 here, as the props use), under 6 degrees over 8 m;
- **30 m or more from a carriageway** of the native road graph (dust: 40 m);
- **outside every settlement's core** (40 m beyond its radius) and **40 m or more from its gate** (the doors);
- smoke: 60-300 m from a settlement centre; mist: in a hollow (2 m or more under the ring mean at 120 m); dust: anywhere else.

Spacing and share: smoke 180 m (share 0.5), dust 260 m (share 0.25), mist 200 m (share 0.08). The knobs are `KINDS` in `window_fx.py`.

## Offline proof (no game)

1. **Unit tests** (`python -I tools/world/test_window_fx.py`): 10 of 10 pass. They cover dry and flat placements, the road and door
   distances (the road distance is exact to the centre line below 40 m), the per-kind rules, spacing, determinism, the bake's drops
   (wet, unknown prefab, outside the window) and the cell grouping, the settlements file (scene to map metres), and the game's prefabs
   (particle component, no level gate; skipped when the game is not installed).
2. **Dry-run on a built window** (`python -I tools/world/window_fx.py <module> <scene> --prefabs`), the rm89 window as built in
   `CalradiaWorldEngineSim` (cwe_naval_rm89vc9, 11-27, read only), 71 settlements, box 10.8-21.6 km by 15.7-26.5 km (map metres):

   | Kind | Placements | Closest to a carriageway | Closest to a core edge | Closest to a gate |
   |---|---|---|---|---|
   | smoke | 281 | 30.1 m | 40.4 m | 65.4 m |
   | dust | 574 | 40.0 m | 40.4 m | 77.1 m |
   | mist | 213 | 30.3 m | 49.1 m | 77.1 m |

   No placement is on wet or unknown ground; all three prefab ids are in the game. The list is written as TSV with `--out`.
   Mist was first cut at share 0.5 (646 placements: a hollow is easy to find on a rolling window, too many for a valley). It is cut
   to share 0.08 (213, a third of 646) on the coordinator's word, for batch 4's R1 frame check and eye-height shots to judge; the
   knobs are one line each in `KINDS`.

## Not checked

- Nothing has been seen in a game: no run, no shot. Whether `dust_spawner_a` draws (its emitters are inline in the library prefab)
  and whether `prt_wm_exponential_dust` reads as mist at dawn are the batch-4 questions.
- The builder hook itself is not run (a full countryside build takes hours); it is compiled, and the batch-4 build is its first run.
  Its print line gives the counts per kind.
- No line-of-sight or view test: a placement may sit behind a hill from the ride.
- No wind, no season, no time of day: the emitters run all day. The R121_LIGHT plan (items 3-4) asked for mist at dawn only and for
  chimney smoke on the houses' chimney tops, found by a data step per house prefab. This first cut does neither: smoke is on the
  outskirts, mist is a prefab in the hollows. Both plan routes stay open; the first is a switch of its own if the by-eye read asks for it.
- Frame cost: not measured (per-tick cost is the engine's emitter cost, streamed with the countryside cells; batch 4's frame pair
  must cover it, per CLAUDE.md section 4).

## Commands

```bash
python -I tools/world/test_window_fx.py
python -I tools/world/window_fx.py "<Modules>/CalradiaWorldEngineSim" cwe_naval_rm89vc9 --prefabs --out <scratch>/fx_placements.tsv
```

The builder flags go with `--countryside` (for example `--countryside all --window-smoke --window-dust --window-mist`); each one
alone is a valid run.
