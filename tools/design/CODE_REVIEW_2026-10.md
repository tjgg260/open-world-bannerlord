# Static code review, 2026-10-15 (before the playtest)

Scope: all of `CalradiaWorldEngine/src` on `main` @ `0a0ab03`, about 36k lines. That covers Gameplay, the native patchers, streaming
and AutoTest. This was a read-only review: no compiler and no game. Every finding below was re-read in the code before it was
listed. Findings that depend on engine behaviour I could not see say so.

Line numbers are for `main` @ `0a0ab03`. The fixes are on branch `claude/cloud-code-review`, one commit each, every one titled
**UNCOMPILED**. Compile them, and run at least `play:fixes`, `play:parties`, a siege play test and a naval run before merging.

## Before the playtest (no code needed)

1. **Make sure `Modules/CalradiaWorldEngine/autotest.txt` does not exist** before a normal launch. A file left over from a killed
   test run or a crash during load hijacks the launch: a new campaign starts, character creation is skipped, and pop-ups are
   auto-answered (`AutoTest.cs:221-226` only deletes it after a successful open).
2. **Make sure `disable_behaviors.txt` does not exist.** It is read in normal play too, not only in tests:
   - `SubModule.cs:116`: roads, flora, townsfolk;
   - `LivingWorld.cs:245`: `campaigntick` freezes campaign time;
   - `LivingWorld.cs:253`: advanced water;
   - `Interiors.cs:78`: people.
3. If you play through `tools/explore.ps1 -New` / `-Living`, you need fix F2 below. Without it the engine test takes over the
   session and quits the game.

## Fixed on the branch (23 commits, uncompiled)

| # | Sev | Where (main) | Bug | Commit |
|---|-----|--------------|-----|--------|
| F1 | High | `NativeSettlementLoader.cs:850-851, 888` | A streamed settlement's removal stopped half way if the player turned back inside 3200 m, and the leftover pieces stayed. The next load put every piece in again on top of them: doubled meshes and physics bodies, and gates nobody drives. A `Removing` flag lets a started removal finish, and the settlement is not reloaded until it has. | `0e74305` |
| F2 | High\* | `SubModule.cs:163-166`, `AutoTest.cs:221-226` | Free play (`playnew` / `livingplay`) had no case in the test dispatch, so it got `AutoTestMission`. About 6 s in, that teleports the player 150 m up, walks them over test cells and calls `QuitGame`. \*This assumes `MissionState.OpenNew` runs `OnMissionBehaviorInitialize` before it returns, as the repo's naval notes say; `autotest.txt` is deleted only afterwards. The fix is harmless either way. | `17d9645` |
| F3 | High | `CaptivityPresence.cs:119-136` | A captor leaving the town where the player sat in the dungeon teleported the player out without `Interiors.Exit`. The loader stayed "inside": interior lighting on (the world stays dark), that town's interiors never unloaded, saves were made at the dungeon door, and release teleported the player and the main party back to that door. | `9407ecb` |
| F4 | High | `CampaignAssault.cs:533`, `LordsHallFight.cs:295` | The player's fall was tested as `affected == Mission.MainAgent`, which is already null when the agent is removed (the same bug was fixed in `OpenWorldBattles` in e889ef3). So: no `SetWounded`, no `HitPoints = 1`, and no "struck down" ending; the walls fight carried on with no player agent. | `7d18716` |
| F5 | High | `SimulationView.cs:77-81` | Regression from 304e264: `if (!active) …; else if (!active && Scoreboard != null) Close();` can never close. After Done, the scoreboard layer stayed up with focus, unless its Tick happened to throw. The next simulation then never opened one, and the headless finish was skipped. | `2fad1f7` |
| F6 | High | `Scouts.cs:169, 264-278` | `Update` returned early when no scouts were left, and the chase-ending loop lived inside `Skirmish`. When the last scout fell, his chasers stayed on the enemy team with auto-targeting for the rest of the mission and attacked the player's column (PartyPresence skips chasers). The last scout's loose horse also never came home. | `a79bd20` |
| F7 | Med-High | `PartyPresence.cs:182-238` | Groups were only dismissed from inside `foreach (MobileParty.All)`. A destroyed or disbanded party leaves that list, so its men stayed as a phantom column (and counted against the walker cap). They now walk off and leave unseen (see Permanence). | `ef0073e`, `976fb90` |
| F8 | Medium | `Scouts.cs:330-334` | Any removal of a chaser that wasn't a kill (faded with his column, fled) added a *wounded* man to his party. Chasers handed to a battle (`TakeMen`) are now dropped from `Chasing`. Before, the chase-end pass would `SetTeam(null)` them mid-battle; that pass now also runs during fights because of F6. | `a79bd20` |
| F9 | Medium | `ShipNavmeshPool.cs:23, 66-82` | Pre-imported deck navmesh blocks were never cleared. In the next mission a ship took an id start from the old one (dynamic ids restart), giving a deck with no faces, or someone else's faces. | `493d698` |
| F10 | Medium | `NavmeshImportPatch.cs:72, 306, 330-341` | `_nav` and `Blocks` pointed into the previous mission's freed navmesh until the next incremental import. `FirstFaceOf`, called from NavmeshScanPatch on every attach, dereferenced it: an access violation, e.g. after loading a save from inside the world. Now reset at every mission start, including hook D's table count. | `6821b7a` |
| F11 | Medium | `NativeSettlementLoader.cs:850, 894-897` | A settlement unpacked ahead but never loaded (the player passed through the 2500-3100 m band) kept its piece folders and prepared rows for the whole session. They are now released beyond 3200 m. | `f161a38` |
| F12 | Medium | `NativeSettlementLoader.cs:321-323, 676` | `Assembled` was always true for streamed settlements (`Next = RowCount` from the start). Townsfolk populated towns before any piece was in, and CampaignSiegeSync could declare a siege on an empty site. | `0c8d361` |
| F13 | Medium | `ReachabilityGuard.cs:30-31` | `_firstSeen` / `_desired` kept every AI human ever seen, alive for the whole mission. They are now removed in `OnAgentRemoved`. | `5ac0567` |
| F14 | Medium | `CellStreamer.cs:308-315`, `SiegeTransition.cs:113` | F10 / F11 engine-test keys were live in the campaign world. F10 started the test cell streamer over the real world (boundaries cleared, test terrain, navmesh written to disk) as well as toggling a fake siege. F11 imported a 1024-face test tile at each press. Now: CellStreamer keys only outside `cwe_*` scenes, and the siege toggle only without a campaign. | `83b4c8e` |
| F15 | Medium | `CampaignAssault.cs:273`, `SiegeAssault.cs:307-314` | The assault was decided as lost as soon as the player's troops were gone, even with the player still fighting: the player is never enlisted. The player now counts as one man in reserve while standing. | `9f25e5c` |
| F16 | Medium | `OpenWorldBattles.cs:300-309` | Nearby AI battles at sea (War Sails) were shown on foot. Every spawn failed and burned the 4 ms spawn budget every frame. They are now skipped for shown battles. | `9f92924` |
| F17 | Low-Med | `SaveService.cs:81-86` | Autosave state (`Due`, `_sinceLast`, `_timer`) survived a return to the main menu. An autosave due in the old campaign was made in the next one (rotating the real autosave slots). It is now reset on game start and end. | `b6b7ab5` |
| F18 | Low-Med | `CampRest.cs:40-41` | Static `Until` / `NextThreatCheck` leaked across loads. A reloaded rest autosave's camp did not wake on threats until the old timeline's time. They are now reset in `RegisterEvents`. | `5410dcc` |
| F19 | Low-Med | `OpenWorldConversations.cs:155, 201-219, 263-266` | `_modeBefore` was only set for map talks, but the barter fix-up after world talks restored it too. A stale `Battle` value would leave the world in Battle mode (no talks, no doors). | `830f29d` |
| F20 | Low-Med | `PortalDoors.cs:686-692` | A deferred portal lighting switch fired after a Leave or Ctrl+E within 3 s, lighting the open world as an interior (the sky director stays frozen), or the reverse. It is now applied only if the player is still on that side. | `6e8c7d2` |
| F21 | Low-Med | `WorldPlaces.cs:37` | The places cache was keyed by scene only and held the first campaign's `Settlement` objects. After a load or new game the map's owners, sieges, names and hideouts were stale, and the old campaign stayed alive. It is now also keyed on the campaign (weak reference). | `b5f2d98` |
| F22 | Low (phase4 only) | `KingdomLayer.cs:134-191` | Queued kingdom pop-ups (closures over the old campaign) carried into the next campaign. Accepting one joined a stale `Kingdom`. They are cleared when the campaign changes. | `458cff5` |
| F23 | Low | `Perf.cs:40-48` | `Worst[name]` was not set when every sample in a window was 0 ticks, so `Report` threw `KeyNotFoundException` out of LivingWorld's mission tick. | `bac0e96` |
| F24 | Low | `StoryPopups.cs:41-46` | If the `ShowInquiry` overload is ever missing, `as MethodInfo == null` matched every constructor call: invalid IL and a crash at sandbox start. It now leaves the method alone. | `ec546b1` |

## Open findings (not fixed; ranked)

### High

**O1. Joining a nearby AI battle overwrites the shown battle and leaves its soldiers behind.** `OpenWorldBattles.cs:350, 496`
- **What happens:** the player walks into an AI battle shown near them, and the campaign makes it the player's MapEvent (the same event). `StartPlayerFight` → `NewBattle` does `_battles[ev] = b`, dropping the shown `Battle`.
- **Result:** its fighters stay in `_byAgent` pointing at the dropped battle, on `_neutralA` / `_neutralB`, still fighting each other. `UpdateShownBattle` never sees them again, so nothing fades them. The native supplier then spawns the same parties again, so they appear twice.
- **Fix (simple):** at the top of `StartPlayerFight`, if `_battles.TryGetValue(ev, out var shown) && !shown.PlayerFight`, take its fighters out of `_byAgent`, fade them, and `_battles.Remove(ev)`.
- **Fix (better):** move them onto the player-fight teams as already-spawned men and take them out of the reserve. This is a design choice, so I left it.
- **Under permanence (see the section below), only the second fix is acceptable:** the soldiers already fighting are the battle's men. Move them onto the player-fight teams and take them out of the reserve; never fade them.

### Medium

**O2. Siege props get orphaned when a streamed settlement unloads.** `NativeSettlementLoader.cs:858` vs `286-314`, `352-380`
- **What happens:** `SetSiege` spawns siege-only rows as standalone roots (`GameEntity.Instantiate`). On stream-out, `s.Live.Clear()` drops their references without removing them. Only `s.Groups` (the piece roots) are removed.
- **Result:**
  - Barricades stay in the world, with collision, after the player rides away.
  - If the siege is lifted while the player is away, they are never removed.
  - After a siege-then-peace cycle, the re-spawned market props are orphaned too and appear twice on the next load.
  - A reload while still besieged brings back peacetime props and no siege props: `s.Next` is not reset, and `SetSiege` returns early.
- **Fix:** on stream-out, remove `s.Live` entries with no parent and set `s.Next = s.RowCount`. When a reload completes with `s.Siege` set, re-apply the state: remove adopted rows that are not in that state and set `Next = 0`.

**O3. PortalDoors leaks its doorway quads and door leaf on every interior reload.** `PortalDoors.cs:284-291, 604-609`
- **What happens:** `PairOf` rebuilds a `Pair` when the pocket object changed (a reload after riding more than 600 m away), and never removes the old pair's `QuadE` / `QuadI` / `Leaf` entities.
- **Result:** entities pile up, hidden, with every revisit over a long session. The old pairs also keep dead pockets alive.
- **Fix:** before overwriting, `Activate(null)` if the old pair is active, then `Mission.Scene.RemoveEntity(e, 0)` for each valid entity. Check in game that removing the `hut_door_a` instance is fine.

**O4. A player's battle can never end while enemies can't spawn.** `OpenWorldBattles.cs:931`
- **What happens:** `DefaultIfEmpty(0f)` makes `contact` true when no enemy agent is on the field. If the reserve never empties because every spawn fails (another navmesh island, or the agent cap), escape is impossible and the fight never ends.
- F16 covers shown battles at sea. Player fights at sea, after boarding, are still exposed.
- **Fix:** if no enemy has been on the field for N seconds while spawns keep failing, end the fight, or count it as escape. Note this changes behaviour while spawns are only throttled.

**O5. Parties that join the player's MapEvent mid-fight never spawn.** `OpenWorldBattles.cs:319-329`
- **What happens:** the reserve is built once from a supplier that isn't kept, and campaign time runs during the fight.
- **Result:** an enemy reinforcement loses without fighting, and allied reinforcements never appear.
- **Fix:** keep the supplier on the `Battle` and top up `Reserve` while `AnyTroopRemainsToBeSupplied`, or when the side's party list changes.

**O6. `SiegeAssault.Begin` has no rollback.** `SiegeAssault.cs:72-96`
- **What happens:** if `AddTeamAI` (whose own comments say it can throw) or later setup throws, `_assault` stays null and `Finish` skips `End`.
- **Result:** the siege TeamAI, `MissionTeamAIType = Siege` and the added behaviours stay on the world's teams for the session.
- **Fix:** `try { … } catch { a.End(mission); throw; }`. `End` already copes with missing entries.

**O7. A chaser killed within 0.5 s of being handed to a battle is counted twice.** `Scouts.cs:323-334` + `OpenWorldBattles` origins
- F8 shrinks this to the window before the next `EndChases`.
- **Fix:** in `Scouts.OnAgentRemoved`, return without touching the roster if `PartyPresence.Instance?.PartyOf(affected) == null`, or have `TakeMen` call a `Scouts.Release(agent)`.

**O8. Character spots in a settlement are never freed during a visit.** `SettlementPeople.cs:292-297, 304, 319`
- **Result:** people who leave and come back, and interiors that go out and come back in, find the tagged spots (`sp_throne` and others) taken. They fall back to common spots, or get "no spot" when `ForceSpawnInSpecialTargetTag` is set and are never retried.
- **Fix:** store the spot's position on `Person`, and drop it from `_used[p.Location]` when the person is removed.

**O9. Sampling profilers can deadlock with the GC (opt-in: `profile.txt`, and the `navalspawn` test).** `SamplingProfiler.cs:152-177`, `HangSampler.cs:178-216`
- **What happens:** the samplers make P/Invoke calls (`GetThreadContext`, `ReadProcessMemory`, `RtlVirtualUnwind`) while the target thread is suspended. A GC started while that thread sat in managed code waits for it, and the sampler waits for the GC, so the game hangs.
- **Fix:** do suspend, capture and resume inside one native stub. Not small.

### Low

- **Missing pack retried every frame.** `NativeSettlementLoader.cs:894-896`: a missing or corrupt `.pack` restarts the unpack and logs every frame or two while in range. Add a per-settlement failure count.
- **Scratch scene kept after the mission.** `NativeSettlementLoader.cs`: no `OnEndMission`. If the mission ends mid-load, the piece scratch scene (`_pieceScratch`) lives until the GC runs. Add `protected override void OnEndMission() { DropScratch(); base.OnEndMission(); }`.
- **FloraStream patches outlive the world.** `FloraStream.cs:186-193, 298-306`, `LivingWorld.cs:96`: `PrepareFor` patches native code before the scene loads, and only `FloraStream.OnEndMission` restores it. With "flora" in `disable_behaviors.txt`, or if `OpenNew` throws, the patches and KeepAll stay on for every later scene (all terrain weight images kept). Add a static `Restore()`, or skip `PrepareFor` when flora is disabled.
- **PartyMirror never hides deleted parties.** `LivingWorld.cs:460-487`: same problem as F7, but only with `party_presence=0` (the default is 1).
- **Recruitment pop-up outlives the mission.** `Recruitment.cs:26, 76`: `Recruitment.Current` is static and only cleared by `Close()`. If the mission ends with the pop-up open, recruiting never opens again in the session. Add `SettlementPeople.OnRemoveBehavior` → `Recruitment.Current?.Close()`.
- **WhereAreWe remembers across campaigns.** `WhereAreWe.cs:44`: static `Remembered` holds Heroes from the previous campaign. After loading an earlier save, "As I said…" answers come from the discarded timeline, and no scouting XP is given until the clock passes the old hour. Clear it when the campaign changes.
- **A failed AtmosphereDirector still owns the sky.** `AtmosphereDirector.cs:63, 78-82, 127-131`: on failure it keeps `Current` set. `DirectorOwnsSky` stays true, so LivingWorld's fallback day/night stays off and `NightLight` answers stealth checks from a frozen sky. Expose `Failed` and check it.
- **Night fog snaps at dusk.** `AtmosphereDirector.cs:231-232`: the night fog ambient is applied at full strength as soon as Darkness > 0, a visible step at dusk. Blend it by `n`.
- **Banner cache across games.** `PartyPresence.cs:522-536`: static `CultureBanners` keeps `ItemObject`s from the previous game.
- **Hostile-party warnings never pruned.** `WorldMapView.cs:60, 278`: `_warned` never forgets parties, destroyed ones included, until the mission ends.
- **Pole star statics.** `SkyMarkers.cs:19-28` (only with `pole_star=1`): the statics keep the last world scene alive after the mission.
- **F9 export live on the campaign map.** `SubModule.cs:55-65`: F9 on the campaign map runs `TerrainExporter.ExportCampaignMap` in normal play (a freeze plus file writes). Gate it on `AutoTest.Enabled` if that's not wanted.
- **Native patch config can break module load.** `NativePatcher.ApplyConfigured` (`NativePatcher.cs:43-77`) has no try/catch. A malformed `native_agentpool.txt` throws out of `OnSubModuleLoad`, and Gameplay, WorldAtmosphere and SiegeModule are never set up. The shipped table parses fine (1,725 sites checked). Wrap the call.
- **NavmeshScanPatch start index can stick.** `NavmeshScanPatch.cs:80-103`: `_slot` stays set if the original method throws, because Harmony skips postfixes then. Register `AttachPostfix` as a `finalizer:`.
- **Jump-target memory can be out of range.** `NodeCapPatch.cs:262`, `NavmeshScanPatch.cs:115`: memory is searched up to `0x7FF00000` below the DLL, and rel32 is computed with unchecked `(int)`. Memory found in the last few MB is more than 2 GB from the furthest site, and the jump goes somewhere wrong. Use `OcclusionLeakPatch.AllocNear`, or `checked(...)`.
- **Stale unwind data.** `NodeCapPatch.cs:215-239`: the enlarged stack frame (`0xd48` → stub) has stale `.pdata` unwind info. An exception or stack walk through `0x426e20` computes the wrong caller frame. Document it, or `RtlAddFunctionTable`.
- **Test-only items:**
  - `HangSampler.Watch` doesn't take `lock (Frames)` (`HangSampler.cs:96-125`).
  - `NavPool` unmapped quads switch face 0 (`NavPool.cs:85, 129`).
  - The AllocTrace texture-array trace has no null-stub, stamp or flush checks (`AllocTrace.cs:123-163`).
  - `TerrainLod.Pending` keeps native pointers across missions (`TerrainLod.cs:251-274`).
  - CellStreamer leaks navmesh in non-pool world mode and on a restart after `Stop()` (`CellStreamer.cs:429-440, 820-824`).
  - `AutoTestPlay`'s quit-watch thread has no try/catch (`AutoTestPlay.cs:180-189`).
  - `AutoTestLiving` re-reads `autotest.txt` every frame (`AutoTestLiving.cs:34`).

### Per-frame allocations (hot paths)
- `TerrainLod.ScenePointer` (`TerrainLod.cs:53-62`) uses reflection plus a boxed `UIntPtr`, every frame from `FloraStream.Tick`. Use `scene.Pointer` directly, as the other files do.
- `Interiors.Current` (`Interiors.cs:93`) rebuilds an `InteriorInfo` with two LINQ lists on each call, about 3 times a frame from `WorldMapView.Tick` while the player is in an interior. Add a `CurrentSettlementId` shortcut.
- `WorldMapView.cs:171/251`: `CanOpen` builds a string every frame in battle or conversation mode. Check the hotkey first.
- `PartyPresence.cs:421`: `_groups.Values.OrderBy(...).ToList()` every frame. `PartyPresence.cs:661`: `new[] {0,3,6,12}` per call, up to about 250 times per update. `PartyPresence.cs:589`: `PartyOrders.Instance` looked up per man.
- `SiegeAssault.Standing` (`SiegeAssault.cs:307`) uses LINQ over an unpruned `_men`, several times a frame. Prune dead men, or keep counters.
- `NativeSettlementLoader.cs:207`: `Invoke(g, new object[] { true })` per gate every 0.5 s. `LivingWorld.cs:280`: `new object[]` per frame.
- `InteriorLoader.cs:750`: `DoorNear` uses LINQ, and `PortalDoors.PairOf` (`PortalDoors.cs:286`) concatenates its key every frame near doors.

## Permanence (user, 2026-10-15): troops never disappear; they only die or get injured

How I read it, so the code can be held to it:
- **The roster is the troop.** A man leaves his party's roster only by being killed or wounded, or through the campaign's own
  outcomes (taken prisoner, released).
- **A man's figure leaves the world only where nobody sees it.** Out of sight (`PartyPresence.Hidden`: beyond 200 m from the
  camera, or outside its view cone), it may go, and the roster carries him from there. In view, he walks away instead.
- **He never just vanishes.** The mirror rule follows: nobody appears out of nowhere in view either.

Out-of-sight culling has to stay. A 50 km world can't keep every party's men as agents: the walker cap is 1,500 and the agent
cap is patched, but finite.

### Already holds
- **Roster changes are kills and wounds only.**
  - `OpenWorldBattles.OnAgentRemoved` returns early on anything else ("fled the field: still in his party, unhurt"), and
    routed men go through `SetRouted`, which keeps them in their party, as native does.
  - Scouts and chasers do the same since F8. Before F8, a chaser who faded was booked as *wounded*: a roster change with no
    blow struck.
- **PartyPresence walkers already follow the rule.**
  - `Reconcile` fades a man only when `Hidden`.
  - Spawns wait for the camera.
  - Catch-up teleports happen only unseen.
  - `play:parties` checks that no man "appeared or vanished in view" (`AutoTestPlay.cs:1610`).
- **The player's men walk on after a field fight** (`ReturnPlayerMen`: "none fade, none are spawned in their place").

### Fixed now (commit `976fb90`, uncompiled)
- **`PartyPresence.Dismiss` used to fade every man of a party no longer shown here, in view or not.** That covered a party
  walking into a town, its battle being elsewhere, the player going away, and (since F7) a party gone from the campaign.
- **Now:**
  - Men nobody sees go at once.
  - Men in view walk on in 60 m steps towards where their party went: the gate, the battle, or away from the player for a
    party gone. They leave only once unseen.
  - When the player goes away (into an interior, captured), their men stand where they are until unseen.
  - A man still in view after 180 s goes anyway, and is counted as an in-view event so `play:parties` reports it.
  - A party shown again takes its walking men back instead of spawning doubles.
  - A chaser among them stands down (team and targeting reset) before his chase is dropped.

### Prisoners walk in chains (user, 2026-10-15; commit `4caa402`, uncompiled)
A party's prisoners now walk single file behind its column, chained neck to neck (`Gameplay/Party/PartyPresence.Prisoners.cs`).
- **Order:** captured heroes first, then troops. Each prisoner keeps a 1.8 m link behind the one ahead, at the party's pace.
- **Numbers:** up to `prisoner_walkers` (40) in the full tier, 3 in the thin tier, counted against `world_walkers` after the
  party's own men.
- **Look:** what they were captured in, minus weapons, helmet and horse. No team, so nobody fights them and they fight nobody.
- **The chain:** two sagging dark-iron links between collars. It's a mesh built in code (the game has no chain item to give
  them), drawn within 70 m of the camera.
- **Permanence:**
  - Prisoners appear and leave only unseen.
  - Ransomed, recruited or freed prisoners stay until unseen.
  - When a party stops being shown, its file walks on, still chained, until unseen. If the party comes back into view, it
    takes the file back in the same order.
  - A prisoner killed or knocked down comes off the prison roster as killed or wounded.
- **Switch:** `battle_settings.txt` `prisoner_column` (default 1; 0 turns it off).

To check in game:
1. Win a fight that takes prisoners. Your prisoners should walk behind your column, chained.
2. Pass a lord's party with prisoners: same.
3. Walk into a town: the column waits outside and the prisoners wait behind it.
4. Turn the camera away and back: nobody pops in or out.
5. The log should show `leads N prisoners in chains`, and `PrisonersShown` / `ChainsShown` should be non-zero.

The only engine API new to this repo is `Agent.GetEyeGlobalPosition`, used for the collar point.

Not yet:
- **The player as a prisoner.** `CaptivityPresence` leads the player 6 m behind the captor's head; they should walk in the
  file, chained.
- **A bound-hands pose.** It needs an action name from the game's action sets.

### Still breaking it (not fixed: each needs a game run)
Ranked by how often the player will see it.

1. **The end of the player's field fight.** `OpenWorldBattles.cs:1108-1113`
   - **Now:** every fighter not of the player's party fades out where they stand: the enemy's survivors (beaten and
     standing there, or victorious), allied parties' men, men about to be prisoners.
   - **Should:**
     - Each surviving party's men go back to PartyPresence as that party's walkers. Generalise `ReturnPlayerMen` into
       `ReturnMen(party, men)`: walking team and origin, formation off, LastTarget reset.
     - A party that no longer exists (destroyed, dispersed) walks off through the new leave-unseen path.
     - Prisoners taken walk with the player's column, or are led off.
2. **A shown AI battle that ends near the player.** `OpenWorldBattles.cs:1175-1186`
   - **Now:** when its MapEvent is decided, all fighters fade, winners included.
   - **Should:** winners go back to their party's walkers, and the beaten survivors leave unseen. The "out of sight" branch
     (more than 600 m away) is fine: everyone there is hidden.
3. **Routed men leaving the field.** `OpenWorldBattles.cs:436-441` (LeaveField, 80 m clear of the enemy) and `:996-1003`
   (the last stragglers after 20 s)
   - **Now:** they fade, usually in view. The roster side is right (`SetRouted`).
   - **Should:** walk off away from the enemy in short steps (so no whole-map path search; that was why LeaveField was
     written) and fade unseen.
4. **Siege assaults.**
   - **At the start** (`CampaignAssault.cs:297-302`, `LordsHallFight.cs:154-158`): the player's walking column fades, and the
     supplier spawns the same troops at spawn points. That's a visible swap. **Should:** enlist the walkers against the
     supplier's origins (match by troop, as `OpenWorldBattles.Adopt` does) and spawn only the rest.
   - **Routs** (`SiegeAssault.cs:336-341`, 12 s of running or 100 m beyond the walls): **should** use the leave-unseen path.
   - **At the end** (`CampaignAssault.cs:590`, `LordsHallFight.cs:335`): "the field clears", meaning every survivor fades.
     **Should:** the player's men use `ReturnPlayerMen`; the garrison and the attackers stay on as walkers, or leave unseen.
5. **Joining a nearby AI battle** (O1 above): reuse the soldiers already fighting; don't fade them and spawn again.
6. **The mirror rule: reinforcements appear from nowhere.**
   - `OpenWorldBattles.Reinforce` and the siege spawners place men at spawn slots with no view check. PartyPresence defers
     its spawns until the camera can't see them.
   - **Should:** battle spawn points behind the lines, out of the camera's view, or men marching in from the party's
     direction.
7. **Legacy and low-traffic paths.**
   - The PartyMirror path (`party_presence=0` only) fades whole parties in view (`LivingWorld.cs:482`).
   - So does `Adopt`'s no-slot case (`OpenWorldBattles.cs:189`, instant `FadeOut(true, …)`).

Implementation note: the leave-unseen step (`PartyPresence.Leave` / `UpdateLeaving`) is private to PartyPresence. Items 1-4
want one shared entry point: `PartyPresence.Retire(agent, party, towards)`. It would put the agent on walking terms (no team,
no targets, out of its formation) and hand it to the leaving list, or to its party's group if that party is shown.

**Open question for the user: campaign-side losses with no blow struck.** Vanilla desertion (low morale or unpaid wages),
troops dropped over the party size limit, and disbanding all remove men from rosters with no death or wound. They are vanilla
campaign mechanics that this mod leaves alone. Should permanence cover them too, or does it only apply to what the world shows?

## Checked and fine

- **Save behaviour:** `OpenWorldSaveBehavior` reads back every key it writes and has defaults for old saves. `TravelFamiliarityBehavior.SyncData` is complete. EndMission gating, `CampaignTicker` error handling and the settlement visit takeover (304e264) hold up.
- **Harmony:** every patch is applied once, from `OnSubModuleLoad` or behind `_applied` flags. The prefixes reviewed set `__result` where they skip the original.
- **Native byte patches** (XmlPool, AStarCap, FloraPatch, NavWalkDepth, Envmap, OcclusionLeak, NodeCap, NavmeshImport caves A-E, the NativePatcher table): every one is behind a build-stamp check plus a check of the original (or already-patched) bytes, so none can double-apply. The rel32 math and encodings were decoded by hand.
- **Threading:** `Log` is thread-safe (a concurrent queue plus a writer). Unpack tasks hand over `Prepared` only after `IsCompleted`.
- **Tests:** all test behaviour is gated on `AutoTest.Enabled` plus its argument. Test autosaves go to `cwe_test_*`.

## Could not verify without the game binaries or disassembly
- **Registers and flags clobbered by stubs.** These are correct only if the value is dead at the site:
  - `OcclusionLeakPatch.cs:83-84` clobbers `rdx` before the tail jump to `0x54caf0`. Cheap hardening: push/pop `rdx`.
  - The NodeCapPatch ZGR detour clobbers `rax`.
  - NavmeshImportPatch cave C overwrites `rax` after `0x3FD850`, and cave B's managed call clobbers all volatile registers.
  - Cave D and the NavWalkDepth stubs change flags.
- **NodeCapPatch's shared ZGR heap buffer** assumes the ZGR loaders never run concurrently.
- **Harmony prefix parameter names** (`VisualPrefix`, `BoxCastPrefix`, …) against the 1.5.5 method signatures.
- **Raw `Marshal` writes into the atmosphere block** (e.g. `InteriorLighting.Restore`'s 0x350-byte copy) while render threads may read it.
