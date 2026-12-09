# The minimap and the map-UI adapter (R-162, R-163 B2)

Owner: the relay's map-UI agent (12-06). Branch `claude/r-163-map-ui` (on `claude/mods-open-world`). Switches, all ON:
`minimap`, `minimap_rotate`, `minimap_radius_m` (900), `minimap_key` (NumpadMultiply), `mod_map_ui`.
Proof so far: offline only (`MinimapRulesTests`, `TrackedWayRulesTests`, `KeyRulesTests`). Not compiled, not seen in a game.

## The player moment
"A mod marks a lord to find. I see his banner on my minimap, on the rim to the north-east, and the line under it says
*Lord Ismund, 6.2 km north-east*. In Sargot I ask the innkeeper, and he tells me Ismund rode off to the north-east this morning.
No mod tries to draw on a map that isn't there."

And, for R-162 alone (the user, 12-04: "a mini map that lives in the bottom left so people know where they are"):
"Riding out of Sargot at dawn, a small round parchment map in the corner shows the road, the river and the next village,
turned the way I'm looking, with my red arrow in the middle."

Pillars: land with a story (the land is read from the same sheet as the big map); systems shown in the world (a mod's tracked
target becomes a mark and a person's words, not a map icon nobody sees).

## 1. What the player gets

**The minimap (`minimap`)**, `WorldMap/MinimapView.cs`, `CweMinimapWidget.cs`, `GUI/Prefabs/CweMinimap.xml`:
- A round parchment disc, 200 UI px, in the bottom-left. It sits above native's health bar and our stamina bar (margin 30 left,
  200 bottom).
- It is drawn from the baked **precise** sheet and its atlas (`GUI/MapTextures`, `render_map.py --style precise --bake`). The
  traveller sheet is used if there is no precise bake. The textures are the world map's own cache (`WorldMapTextures`): one load
  each, about 11 MB for the precise sheet when the world map uses the traveller one.
- It shows 900 m of ground from the middle to the rim (`minimap_radius_m`). It is turned so the way the camera faces is up
  (`minimap_rotate=0`: north up). A north mark sits on the rim. The player's red arrow is in the middle, pointing where the player
  (or his horse) goes.
- It shows towns, castles and villages within the disc in their owner's colour, with a flame for a siege or a raid. It shows a
  bandit camp only once spotted and still held (the world map's rule).
- It is hidden where the compass strip is: a conversation, a menu (but the unseen visit), a fight, a pop-up, captivity, photo
  mode, or any screen over the world. It is also hidden while the world map (M) is open, and indoors (an interior is a pocket
  in the sky).
- The minimap key (the numpad's `*`, rebindable under Options > Keys > Open world) hides and shows it. It takes no mouse input.

**The adapter (`mod_map_ui`)**, `WorldMap/TrackedMarks.cs`. Whatever a quest or another author's mod asks the game to track
becomes a mark on the disc:
- a party is a banner, an army an army mark, anything else a wax pin (a mod_places quest giver in gold);
- a tracked thing beyond the disc sits on its rim, on its bearing, so the player sees which way to ride;
- the nearest is named under the disc: "Bandits of the hills, 2.4 km north-east", or "..., here" within 120 m.

It reads three game lists at most twice a second, with no patch and nothing per mod:
- `VisualTrackerManager._trackedObjects` (every tracked quest target, every `MapTrackerManager.CreateMapMarker` marker, every
  mod's `RegisterObject`). The world map's precise style already reads this list. A marker a quest keeps off the map
  (`IsVisibleOnMap` false) stays off.
- `MapTrackerManager._manualTrackers` (parties and armies a mod asked the map to follow: Improved Garrisons). The game's automatic
  ones are not read: the player's clan's caravans and lord parties, and the realm's armies.
- `ModPlacesBehavior.Markers` (mod_places: the places a mod's quest names, with the quest's title and the mod's name).
At most 10 marks, nearest first. One mark per object, and two of one kind within 30 m are one.

**People tell the way (`mod_map_ui`)**, `Knowledge/AskDialogue.Errand.cs`, `Logic/TrackedWayRules.cs`:
- In the ask dialogue ("I have some questions..."), "I'm looking for someone, or somewhere, on an errand..." lists up to five
  tracked things.
- A place is told by its direction and distance, worse when the speaker hardly knows the place, and turned right round by a liar.
- A man, a party or an army is told only by someone within word of it (20 km; an army 40 km): "Bandits of the hills? Rode off to
  the east a few hours ago."
- The coins line buys the true way, as for the other questions.

## 2. The 33 mods (open_world_fit.tsv rows with A6), triaged from their code
The evidence is ModScan's (`C:\Users\tjgg2\cwe_master_tools\ow\scan_raw.tsv`), all A6 members per mod. The MapView subclasses were
read in decompiles (scratch, not kept). One fact decides most rows: **in our world `MapScreen` exists under the mission but is
never ticked or shown** (KingdomLayer notes 5-6). So a mod's `MapView` never draws, and its `OnMapScreenUpdate` never runs.
`IMapScene` (`Campaign.MapSceneWrapper`) still works: our own code reads terrain and navmesh through it.

| Class | Mods | What happens in our world |
|---|---|---|
| **False positive** (a battle mod that only names a map type) | RBM (map escape-menu entry, map camera click, `IMapScene` terrain), Enhanced Battle Test (map escape-menu entry), Reinforcement System (`IMapScene` navmesh), Molochs Duels (`IMapScene` map patch for the duel scene) | Nothing lost. RBM and EBT reach their options from MCM and the main menu. |
| **Harmless: `IMapScene` reads** | Custom Spawns, BE Settlement Interactions, More Prisoner Interactions, Magnum Opus (also popup and notice view models: A3, popups_as_talk and the notice panel) | Work: the map scene is loaded. |
| **Harmless: `MapScreen.Instance` for the encyclopedia, camera or input** | Character Development Editor, Lipotty Troops (encyclopedia; its map-conversation tableau patch is unused), Character Reload (same), GameMaster, Custom Family (`ResetCamera`), Party AI Controls (`FastMoveCameraToPosition`), Better Save and Load (its key works over a mission with Ctrl held), Hotkeys (most of its keys are for native screens and conversations, which open in our world too) | Work. The camera calls move a camera nobody sees. |
| **Harmless: a map bar or map view part lost, the mod's systems still run** | Diplomacy (war-exhaustion indicator `MapView`), Bellum Civile (war-score `MapView`, heir and marriage popups), Clan Control (zone markers `MapView`: the hint of which towns gather members), Education (its book `MapView` opens from the map), Improved Garrisons (ribbon, tutorial and menu `MapView`s), Surrender Tweaks (a `MapView` tick that refreshes its menu's chance), Bannerlord Plus (clan-party command `MapView`, map time-control patch), Serve as Soldier (army overlay and map bar patches; our sas submod), Titles (names `MapInfoVM`) | The systems run; the map widgets are gone. Diplomacy's and Bellum's wars are told by the crier (living-letters' compat work); notices go to the notice panel. Each is a candidate for its own world version later (below). |
| **Tracking: routed to the minimap and the errand topic** | Better Bandits Plus (`RegisterObject`, `RemoveTrackedObject`), Healthy Relationships (same), Education (`RegisterObject`), Improved Garrisons (`RegisterObject` on settlements, `AddMapTracker` on parties), Bellum to AII bridge (`RegisterObject`), Living Wanderers (`CheckTracked`: reads only; works as is) | **Covered by `mod_map_ui`.** The relay's watching runs give the score. |
| **Alternative** (the whole point is the campaign map) | Leave on Click, BetterPartyTooltip, Accompany (Follow) Party, Notifications for Level Up | Off. One-line reasons in MOD_AUDIT.md section 1. |

The four alternatives:
- **Leave on Click** (`Bannerlord.LeaveOnClick`): a postfix on `MapScreen.HandleLeftMouseButtonClick` that leaves a settlement
  when you click the map. In our world you walk out of the gate.
- **BetterPartyTooltip**: patches `MapInfoVM.UpdatePlayerInfo` and the army overlay. These are the map bar's party tooltips, and
  our world has no map bar.
- **Accompany (Follow) Party**: acts only while `ScreenManager.TopScreen is MapScreen`. You hover a party's map icon, press its
  key and your party escorts it. In our world you ride yourself.
- **Notifications for Level Up**: its only code is a `MapView` whose `OnMapScreenUpdate` lights the map bar's party and character
  dots. That never runs here.

## 3. Cut list (considered, not built)
- **A map-view tick relay.** We could call mods' `MapView.OnMapScreenUpdate` from the world, which would revive Surrender Tweaks'
  and Notifications for Level Up's logic. It is cut: their layers sit on the hidden map screen, so it is all cost and no sight,
  and calling foreign views outside their screen is a crash risk.
- **Per-mod world versions of map widgets.** Examples: Diplomacy's war exhaustion told by the crier, or Clan Control's gathering
  towns said by the steward. This is the B3 "shown in the world" pass and living-letters' compat work, one mod at a time.
- **Hover and click on the disc** (a tooltip, opening the big map at a mark). It is cut because a HUD that takes the mouse fights
  the camera. The big map (M) has both.
- **The game's automatic trackers** (your clan's caravans and lord parties, the realm's armies). They cost a pass over every
  party, and native shows them only on the map. They would be a separate switch if wanted.
- **A traveller-style minimap** (no arrow, only your reckoning). The user asked for a minimap "so people know where they are",
  so it is precise. The big map keeps its traveller default.

## 4. Cost
Built in this session: rules and tests (0.5 day), adapter (0.3), minimap view, widget and prefab (0.5), errand topic (0.2), triage
and this doc (0.4). Memory: no new texture when the world map is precise; +11 MB GPU (the precise sheet) when it is traveller.
Per frame: one Atan2 and the widget's quads, about 40 at most. Twice a second: three short lists. Four times a second: a distance
check per settlement in WorldPlaces (about 1,200 on the whole map).

## 5. Risks, and the check that retires each
- **It has not been compiled.** The brief forbade a DLL build. Checks: a scratch compile in a queue slot
  (`queue_slot.ps1 -MaxMinutes 5`, `-p:ModuleName=scratch`) before merge. The code follows the world map's canvas
  (`CweMapCanvasWidget`) and the compass's view line for line where it can.
- **The circular mask.** `SimpleMaterial.CircularMasking*` is set by hand, as native's `Widget.Render` does for
  `CircularClipEnabled` (decompile, 1.5.7). If its centre space is wrong, the disc shows as a square or not at all. Check: the
  first run's shot of the bottom-left.
- **The turn's sign.** It follows `map_arrow_sign`, as the big map's arrow does. If the land turns the wrong way, set
  `map_arrow_sign=-1` for both. Check: a shot facing east, with the town to the east shown up.
- **Overlap with native's HUD at other UI scales and resolutions.** Check: shots at 1080p and 1440p.
- **A mod's own ITrackable with no position** (`GetPosition` throwing or returning NaN). It is caught per item and logged once.
  Check: the `mod map ui:` log line with Better Bandits Plus and Healthy Relationships loaded.

## 6. The user's checklist
1. A new game: the disc is in the bottom-left, turned with the camera, with your arrow in the middle. The log has `minimap: on`.
2. Ride towards a village: it comes onto the disc from the rim in its owner's colour.
3. Take a quest that marks a target (a notable's issue, or a Weekly Quests guild quest): a red pin is on
   the rim, its name and distance under the disc. The log has `mod map ui: N marks (...)`.
4. In a tavern: "I have some questions..." > "I'm looking for someone, or somewhere, on an errand..." > the target: the innkeeper
   gives a way. Pay and ask again: the way is true.
5. Talk to someone, open a menu, press M, go indoors: the disc goes. Press numpad `*`: it hides; again: it shows.
6. Off lines: `minimap=0` takes the disc away; `mod_map_ui=0` keeps the disc but drops the tracked marks and the errand question.

Not checked: everything in a game (compile, the mask, the turn's sign, HUD overlap, the tracker reads on 1.5.7 with the mods
loaded, the errand line's voice, since there is no clip for it).
