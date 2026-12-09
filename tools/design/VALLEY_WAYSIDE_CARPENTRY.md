# Wayside carpentry (R-127 asset 8): a cross, a fingerpost, a notice board

Models: `tools/assets/models/carpentry.py` (no Blender; writes `CalradiaWorldEngine/RuntimeAssets/cwe_*.json`, route C).
Picture scene: `tools/assets/models/carpentry_scene.py`. Tests: `tools/assets/models/test_carpentry.py`,
`tools/world/tests/test_wayside_carpentry.py`. Sheet: shared notes `roadmap/assets/wayside_carpentry_sheet.jpg`.
Status: built and proven offline (2026-11-28); all three switches off; not compiled, not in any world build or game run.

## The player moment

"At the fork below Sargot an oak cross stands under its two weatherboards, grey and split by the weather, a little box
with a carved cross nailed to the post at breast height. The fingerpost beside the road has a board for each way, cut to
a point. By the gate, under a small lapped roof, the town's notices curl on their nails." Pillars: land with a story
(somebody raised these), systems shown in the world (the board is where the jobs are; the post is how the way is found).

## What was wrong

| Piece | Today | Why it fails the bar |
|---|---|---|
| Wayside cross `cwe_wayside_cross_vlandia` | two square beams on a 1.2 m stone box, a slanted plank on top (48 triangles) | a placeholder: no joint, no chamfer, box UVs with the grain across the post, a mini wall for a base |
| Signpost (run time, `Signposts.cs`) | native `bd_pole_3m` with up to three `shop_sign__a` shop signs | shop signs with a shop's emblem on them, wider than the pole is tall above them, standing through one another |
| Notice board (`NoticeBoards.cs`) | `shop_sign_base_a1` + `shop_sign__a` at ground level | both are wall pieces: on open ground the sign lies half in the grass |

## The pieces

All in oak on native materials. Front is -y. Posts are earth-fast (0.9 m in the ground), so a slope needs no base. Each
cross and the fingerpost has a **footing**: three native stones (`rock_new_green_c`, `_b`, `_a` at a third of their size,
partly in the ground) packed round the post, as a post hole is wedged. They are anchors `fx_stone_a/b/c` with a `scale`,
which `CustomAssets` hangs as it hangs a chimney's smoke (`assets_effects`, shipped on); for a piece the game spawns
itself (`SpawnAt`) they are its children and go with it.

| Asset | What it is | Triangles (0 / 40 / 120 / 400 m) |
|---|---|---|
| `cwe_wayside_cross_oak` | 3.0 m; post 22 x 20 cm; the arm halved over the post's face and pegged; two let-in braces; two weatherboards mitred at a true ridge over the head, matching eaves, a ridge roll (the roofed cross of the western roads); a votive box with a small cross and a shelf | 716 / 504 / 56 / 32 |
| `cwe_wayside_cross_plain` | 2.6 m; an older cross at a parish bound: leaning, a worked head, no roof | 212 / 176 / 32 / 32 |
| `cwe_signpost_oak` | 3.0 m; a 17 cm post with a weathering cap; three boards tenoned through, wedged and pegged, each cut to a point; anchors `board_1-3` as `cwe_signpost` | 564 / 252 / 160 / 16 |
| `cwe_signpost_post`, `cwe_signpost_arm` | the same post and one board (pointing +y from the post's axis), so the game can turn a board along each road | 108, 152 |
| `cwe_notice_board_timber` | 2.5 m high, 2.1 m wide; two posts, rails through them with pegs, a face of five uneven boards, a lapped-board roof on bearers, seven sheets nailed up; anchors `read`, `board` | 1,168 / 988 / 128 / 80 |

What the kit does that the October models did not:
- every timber is chamfered, a little tapered and bowed, with its **grain along its length** and its own place on the
  texture (`plank_b2` runs along u, `interior_wood_a` along v; a box projection put the grain across posts);
- end grain on the ends (`plank_end`, inside one sawn round); sheets from `books_pens_a`'s loose pages;
- joints are drawn: the lap stands proud, tenons come through, pegs and forged nail heads stand out;
- detail levels are authored: pegs, nails and sheets go at 40 m, chamfers and small pieces at 120 m.

Materials: `plank_b2`, `plank_b`, `interior_wood_a`, `plank_end`, `crude_iron`, `books_pens_a` (all in
`tools/assets/native_materials.tsv`; tested).

## Where they go (all off)

| Switch | What it does |
|---|---|
| Builder `--wayside-carpentry` | `wild_build.carpentry`: each `cwe_wayside_cross_vlandia` row becomes the oak cross, about one in four (a hash of its place) the plain one; a baked `cwe_signpost` becomes `cwe_signpost_oak`. Places, turns and heights do not change. `Wayside.cs` still counts both crosses as shrines (they start `cwe_wayside_cross`; tested) |
| `signpost_carpentry` (battle_settings, 0) | `Signposts.Make`: `cwe_signpost_post` at the junction and one `cwe_signpost_arm` a road (up to three, 2.5 m up, 0.3 m apart), through `CustomAssets.SpawnAt`. If an asset does not load, the native pole and signs stand as before |
| `notice_board_timber` (battle_settings, 0) | `NoticeBoards.Place`: `cwe_notice_board_timber` in place of the shop sign; its face is toward the reading point |

Contract rows for the inspector: `tools/assets/asset_contract.tsv` (written by `carpentry.py --contract`; tested).

In the picture sheet, the pale emblems and the pieces at the frames' edges are the neighbours in the preview row (the
October signpost's boards draw native's `shop_sign` sheet); nothing is placed there.

## References

- KCD2 refs 01 (road riding) and 07 (wagon track) for how a roadside timber sits in grass. None of the eighteen refs
  shows a wayside cross or a board, so there is no side-by-side with KCD2 for these pieces.
- Real 1100-1300: timber wayside crosses did not survive; the form here is the roofed timber cross that stone and later
  timber ones record (a cross whose head and arms carry two weatherboards). Fingerposts are later than 1300 (the game
  already has signposts and the ride depends on them); the boards are made as a medieval carpenter would make them.

## Cut list

- A stone socket or stepped base (masonry on a tiling wall texture read as a mini wall; needs the asset pack). The packing
  stones stand in for it.
- A figure in the votive box, candles, a wreath (organic or wax: not from scratch, decision 4).
- Culture styles of the notice board (tile for Empire, carved for Aserai and Khuzait): timber only.
- Ambient occlusion in vertex colour: `CustomAssets.BuildPart` writes white; the native shaders' use of it is unread.
- An FBX for the editor route (`assetlib.write_editor_fbx`): the kit writes the run-time file only.
- The four forage plants: native flora compositions, a separate piece (decision 4).

## Not checked

- Any game run: the materials' look under the engine's shader and normal maps, the detail-level swaps, collision.
- **UV v direction** in `AddFaceCorner`: taken as the packs' (v down; `SkyMarkers.cs` draws its image so). If it is up,
  the sheets show other parts of `books_pens_a`; the end grain is placed to read the same either way.
- The C# is not compiled (three files, about 50 lines; `CustomAssets.cs` gains the anchor scale and the stones).
- The stones on a slope: each stands at its anchor in the asset's own frame, not on the ground under it, so on a steep
  bank the downhill stone may show a gap. They add three entities a piece (up to 120 for 40 live signposts).
- The names on the fingerpost's boards: `Signposts.cs` letters nothing on the board today (the post is read with the
  use key), and that does not change.
- The inspector: it models `Signposts`' native pole; with `signpost_carpentry` on its port needs the new names.
- Pop-in (R-129): signposts and the board appear within 250 m and 400 m as before; not gated here.
