# Combat: paused (wishlist)

Paused by the user's priority (GAMEPLAY_PLAN "Priority now", 2026-10-19): no anchor clips, no more tiers until the
wishlist resumes. Design and status are in `tools/design/COMBAT.md` (sections 1-9).

## Branches (all pushed)

| Branch | Tip | State |
|---|---|---|
| `claude/combat` | 17690bf | Tiers 1-3 + lasting wounds + main's freeze fix. In integration (via combat-directions). |
| `claude/combat-wounds` | 17690bf | Same tip as claude/combat (where lasting wounds were built). |
| `claude/combat-directions` | 623f51b | 360-degree strikes (P1 + P2), integration c3f3d14 merged in. In integration. |
| `claude/combat-p2` | 0cb2fb3 | P2 (angle block) + the swing-clip generator; merged into combat-directions. |
| `claude/vc4-quest-scenes` | 95be0e0 | VC4 quest scenes (play:questscenes ALL PASS), handed to the coordinator earlier. |

## Test state (main's runner, -Naval, a module copy)

- Passing in game: `play:combat2` (run 11), `play:combat3`, `play:lastingwounds` (run 4), `play:directions` (run 4, and
  with `combat_directions_block=1`: P2 ALL PASS).
- The combined run on 623f51b, `play:lastingwounds,combat2,combat3,directions`, was still queued at handoff
  (PID 36300); it dies with the session. On the tip before it, three of four passed and the fourth failure was a test
  flaw (the javelin was never equipped), fixed in bf025cd. Re-queue:

  ```
  powershell -NoProfile -ExecutionPolicy Bypass -File C:/Users/tjgg2/Openworldbannerlord/tools/run_autotest.ps1 -Mode "livingnew town_EN1 1 play:lastingwounds,combat2,combat3,directions shots" -Naval -Project <checkout>\CalradiaWorldEngine\CalradiaWorldEngine.csproj -Module <module copy> -TimeoutSeconds 4800
  ```

  The module copy's battle_settings.txt needs: combat_stamina, combat_injuries, combat_morale_shock, combat_disarms,
  combat_shoves, combat_walls, combat_mercy, combat_water, combat_lasting_wounds, combat_feints, combat_ambush,
  combat_directions, combat_directions_native, combat_directions_block = 1.

## Next steps when the wishlist resumes

1. Re-run the combined suite above on the then-current integration.
2. 360-degree strikes:
   - the user's editor import of the 12 one-handed anchor animations (`CalradiaWorldEngine/AssetSources/cwe_anims_swings`,
     previews and action XML in `tools/anim/swing_previews`): set the wrist (the sword's grip axis is the item's) and
     each a/b copy's blend partner (COMBAT.md 9.4);
   - then check `SectorClip`'s blend factor in game: the factor is assumed to be the partner's share;
   - then the other weapon classes from `tools/anim/make_swings.py`.
3. Combat wishlist items still designed only: COMBAT.md sections 4 and 7.5 (chamber block clip, lost arm/leg visuals,
   prosthetic meshes).

## Traps

- Engine patches (NativePatcher, image 0x6AC88EB2):
  - P1 = 14 edits (StrikeVariantSites);
  - P2 = a 12-byte hook at 0x5b7d55 plus a 420-byte cave at 0xa25a40; `tools/re/p2_build.py` rebuilds it;
  - both check every original byte, and both are switchable.
- Agent indices are reused: clear the P2 table entries on agent removal.
- Native's managed `Agent.OnItemPickup` is the safe pick-up path. `UseGameObject` crashed the game.
- Dropped items' entity positions can jump about 21 km once settled: use where the item landed.
- The campaign's diplomacy and stat models can be DLC types: patch the runtime type's method.
- `MBBodyProperties.GetTattooIndicesByTag` returns nothing in game: read native skins.xml for the tattoo indices.
