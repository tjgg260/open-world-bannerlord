# What a working open world needs from the engine (KCD2 as the yardstick)

The user, 2026-11-03: "I'm not asking you to copy kcd2. I just want you to see how we build a working open world and what
changes we need to make to the engine." No code or data of KCD2 or CryEngine is used. Only the publicly described approaches
are compared with ours.

## KCD2, from public sources
- Warhorse's own modified CryEngine. Two large maps, each one seamless level streamed around the player. Interiors are
  rooms in the same world.
- Stock CryEngine "wasn't suitable" for the scale (Viktor Bocan, via Edge): about 3,000 NPCs, half of them in Kuttenberg.
- About 2,400 persistent NPCs follow daily schedules at all times (GDS Prague 2024, "NPC Daycycles in KCD2"). AI level of
  detail: full behaviour near the player, cheap far away (GDC 2026, Petr Smrček, "Supporting Thousands of NPCs in KCD &
  KCD2"). KCD1 ran about 600 active at once (Smrček 2018).
- Dissolve (screen-space dithered) transitions for LOD to LOD, LOD to sprite and object fades (Crytek, SIGGRAPH 2007).
  Vegetation goes through a dedicated system.
- Real-time indirect light (SVOGI, voxel GI), so any place at any hour is lit correctly with nothing baked.

## Ours against it, and the engine change each gap needs

| Area | Ours today (2026-11-03, build 65) | Engine change needed | State |
|---|---|---|---|
| One streamed world | cwe_naval_g2, 52 km, settlements/tiles/flora cells streamed as pieces (NativeSettlementLoader) | Load hitches (a 349 ms piece once tonight); private memory 22 GB in play on a 32 GB laptop | Reads stay main-thread (engine's thread-local allocator); budgeting open |
| Tree LOD | Flora cells hold native flora.bin as plain meta-mesh components: hard LOD switch, so trees blink past a radius (playtest 65) | EntityFlags.SmoothLodTransitions / ComputePerComponentLod on cell entities (switch flora_cells_entity_flags), then trees through the flora renderer (dithered fade, instanced) | blink65 A/B/E/F running (S1) |
| Buildings appearing | Flicker on approach (playtest 65, also 10-21) | Same smooth-transition flag on pieces; StreamFade (FlickerAb keys T/P/F name it) | User's key test pending |
| Light | Per-scene baked PRT in native; the world has no grid; shadows 2.6x native | Own PRT baker with a player-following grid, re-baked live (the user's option 3, 2026-10-27) | Research done; build not started |
| Sky and time | Missions have no moving day; the director writes the atmosphere block | Cloud scroll held steady (cloud_scroll_fixed, wind_fixed_direction), sun hour carried per frame (sun_smooth_hour) | perf A/B next |
| People | Campaign ticks in the mission (1,400 parties); real-size parties near; routines; agent cap 10k | Engine calls off the main thread (worker tripwires) marshalled; a cheap far tier for persistent people (Stage 2) | Tripwire report only |
| Interiors | Sky pockets with portal doors | Pocket cast can't fall or crash (pocket_point_guard, a700ecc0) | Merged, not live |
| Engine size limits | Node cap 32, render pools, frame allocator, positions to 200 km: patched | Patch as found | Ongoing |
| River water | Canal water on our planes | Native water pass on our planes (R5a, river_water_native) | Real-river load queued (S5) |

## Order
1. Smooth tree transitions, then trees through the flora renderer (blink; likely frames too: one entity per 1,000 plain
   components is not instanced, an inference until measured).
2. Smooth building transitions.
3. Steady sky.
4. Main-thread safety, and the pocket crash class.
5. Hitches and memory.
6. The light grid.
7. Native river water.

The difference that stays: KCD2's world is hand-built by a large team. Ours is generated from Bannerlord's campaign map
and native scenes, so every engine limit shows everywhere at once.

Sources: windowscentral.com (Edge interview), gdcvault.com/play/1035718, 2024.gdsession.com/index.php?action=kcd,
advances.realtimerendering.com/s2007 (Mittring), karlin.mff.cuni.cz/mffseminar/prezentace_smrcek.pdf, stopgame.ru (Digital
Foundry on SVOGI).
