# Region road kits (R-154; R-132 lane builds and gates, S5 places)

**The player's moment.** Riding out of an Imperial town on paving, past milestones (some fallen and mossy). In Vlandia,
hedged lanes, crosses at the forks and stiles at field edges. In Battania, standing stones at junctions and log causeways over
wet ground. In Sturgia, corduroy tracks through the forest and carved heads on waymark posts. The road tells you where you
are. Pillars: land with a story; systems shown in the world.

User, 12-02: "You can create new road assets as well as use existing ones from the game - just keep it region appropriate".
Native pieces come first. New pieces only where native has none (ship-own-assets-1128).

## Files
- `tools/world/road_kits.tsv`: one row per piece, S5's per-region list (BRIEF_R154 section 6d).
  - Columns: culture, rank, role, piece, src (native / own / new / kit), native_analogue, spacing, where.
  - Spacing forms: `<n> m`; `every junction`; `1 in <n> junctions`; `1 in <n> milestones`; `1 per region`; `continuous`;
    `spot` (only where the ground calls for it); `each <thing>`.
- `tools/world/road_kit_parts.tsv`: the five new pieces, composed of native parts (and one of ours). There is no new mesh
  and no pack, so they ship as text.
  - Each row: piece, variant, part, dx, dy, dz, yaw, pitch, roll, scale, in the piece's frame (x along the way, z up, metres,
    degrees).
  - `cwe_milestone_empire_worn`: our milestone fallen, tilted or half-sunk. Analogue cwe_milestone_empire.
  - `cwe_stile_vlandia`: stepped log stile, log_beech_d at 0.6, two steps each side of the fence line.
  - `cwe_causeway_battania`: a 4 m segment of eight log_beech_d across the way, and a planted bd_pole_3m marker at its end.
  - `cwe_corduroy_sturgia`: a 4 m segment of eight log_pine_a/b at 0.6 (3.6 m) across the way, flush in the mud.
  - `cwe_waymark_post_sturgia`: bd_pole_3m planted as authored, with bd_sturgia_statue at 1.6 (0.5 m) as its carved head.
- Placement (S5's builder): each piece is one entity group named `road_kit:<culture>:<role>:<n>`. A composed piece's parts
  are `.../<k>`. The road graph carries `rank=<main|lane|track|footpath>` in its flags (`--road-ranks`).

## Gates
- `python -I tools/world/road_kits.py check` (offline, seconds):
  - the table's rules;
  - every native piece and part is a prefab of the installed game;
  - every own piece has a RuntimeAssets file;
  - every part's scale is within 0.6-1.6.
  - 12-02: PASS, 43 rows, 5 new pieces of 26 parts.
- Inspector P8 (tools/design/RULES.md):
  - **Fail:**
    - a piece on another culture's road;
    - a role asked on its culture's roads that places nothing (spot and each rows excepted).
  - **Findings:**
    - a piece on a rank its rows don't list;
    - thin spacing (these two only with rank= flags);
    - a new mesh outside 0.6-1.6 times its analogue's size.
- The parts as placed: S1 floating, S2 buried, S4 clipping, S6 scale and S7 doubles, as for any piece.
- Tests: `python -I tools/world/inspector/test_roadkits.py` (20).

## Not yet proven
- No build has placed a kit.
- The composed pieces have not been seen from eye height.
- The fallen milestone's 84-degree pitch and the logs' -0.05 m set have not been checked against S1/S2 on real ground.
