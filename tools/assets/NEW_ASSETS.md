# New-art items wanted by the alive systems (from S6 / G1, 2026-10-24)

For G3 (new art). Each row: what the feature draws today, the native piece it stands in with (names as the code uses them),
and what the new asset must do. Sizes follow `tools/design/NEW_ASSETS.md` (metres, ground at z = 0, 1.8 m human).
Everything here already works with its stand-in; the new art only improves the look.

| # | Item | Used by (file) | Stand-in today | New asset must be |
|---|---|---|---|---|
| 1 | **Coffin / bier** | Funeral procession, `Gameplay/Alive/Happenings.cs` (`Cart`, the bier's cart) | a native cart (`bd_cart_a`..`c` through `CartRig`) with a body posed `act_wreckage_death_01`; native has no coffin or bier | a plain lidded coffin 0.6 x 2.0 x 0.5 m (1-2k tris) that sits on the cart bed, plus an open bier (two poles, a shroud) for the villages; native cloth and wood materials |
| 2 | **Wayside chapel, more variants and an interior** | `Alive/Places.cs` shrines, quest lines `pray` stages (`old_shrine`, `wayside_cross`), pilgrims | `cwe_chapel_empire`, `cwe_chapel_sturgia`, `cwe_chapel_vlandia` (324-triangle first versions), `cwe_wayside_cross_vlandia`; Aserai hermitages use `cwe_qubba_aserai`, Sturgia skete uses `cwe_chapel_sturgia` | Battania (a small stone-and-turf chapel) and Khuzait (a shrine tent or stone altar) variants; higher detail on the three existing ones (the 5k / 2k / 500 / 100 budget in `tools/design/NEW_ASSETS.md` 1.1); one small interior pocket (altar, benches, candles) that the shrines can open onto |
| 3 | **Forage plants** (berry bush, mushroom patch, herb clump, wild greens) | `Gameplay/Survival/Gathering.cs` (Describe, the four forage kinds) | greens: `foods_basket_cabbage` / `plant_cabbage`; berries: `foods_basket_apple` / `shrub_b`; mushrooms: `mushroom_a1` / `mushroom_b2`; herbs: `flora_plant_d` / `flora_plant_a` | four small props, 500-1,500 tris, each readable from 6 m as "something to pick" (berries red or blue on a low bush, caps in a ring, grey-green herb clump with a flower spike, leafy greens), seasonal variants if cheap (winter bare); they are placed a few dozen at a time near the player |
| 4 | **Notice board** | `Alive/NoticeBoards.cs` (`Place`), the board by each town's gate | `shop_sign_base_a1` + `shop_sign__a` on a post, a native wait-at-the-wall point beside it | a post-and-roof board 1.6 x 0.3 x 2.2 m with pinned sheets on the face, one per culture style (timber for Vlandia, Sturgia, Nord, Battania; tile for Empire; carved wood for Aserai and Khuzait); 1-2k tris |
| 5 | **Hand cart / pilgrim's staff and badge** (optional) | Pilgrim and refugee happenings, `Alive/Happenings.More.cs` | native `bd_cart_*` for carts; staffs and `torch` for walkers | a small two-wheeled hand cart (1-2k tris); a pilgrim's hat badge as a reskinned native hood is enough |

Order I would build them in: 3 (most seen), 2 (the variants), 1, 4, 5.

Native pieces to check first, by name (found in the code, not confirmed against the asset browser): `bd_cart_a`, `bd_cartbroken_a`,
`bd_cartbroken_b`, `bd_sack_a`, `bd_barrel_b`, `merchandise_fish_barrel_a`, `empire_garden_flowerpot_a`, `empire_garden_flowerpot_d`,
`flora_fern_a`, `flora_fern_b`, `shop_sign_base_a1`, `shop_sign__a`.
