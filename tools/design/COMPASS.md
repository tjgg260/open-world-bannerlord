# A medieval-looking compass (R-95)

The user, 2026-11-14: "Can we also add a medieval looking compass". Design only, written 2026-11-14 by things-todo-wild.
**The compass strip is built (11-14 night, unrun; section 12 lists what was applied under the user's "don't wait for decisions").** One small piece of the traveller map (R-8), `map_signpost_fix`, is built offline: section 10. All switches default 0.

## 0. The short version

- **Form (recommended): a slim bearing strip at the top centre**, drawn as a deckled parchment ribbon with iron-gall
  ink ticks, a gold fleur-de-lis for north and a small cross for east, and an inked sun or moon where it stands. It
  shows the way the player's camera faces, and where north is, and nothing else in the first build.
- **Who has it (recommended): everyone**, as a reckoning from the sun by day and the pole star by night. In cloud,
  rain, fog or deep forest, and at a moonless night under cloud, the strip *wavers*; it never moves the player
  (WISHLIST_WORLD D12). A **needle in a bowl** (a rare item bought in ports, about 1190 in Europe) keeps it steady in
  bad weather. That is the one place the historical compass earns its keep.
- **Cost:** one small layer, no allocation and no string work per frame, shown only where the status strip is.
  A frame pair on the R1 ride is required before it ships on (CLAUDE.md section 4).
- **Art:** drawn by us (a Python script, no downloads). Nothing outside the project.

## 1. What exists today

| Thing | Where | Use here |
|---|---|---|
| No HUD compass | n/a | Nothing to replace. |
| "3d (map and compass)", HUD compass strip with the waypoint | `tools/world/MAP_UI_DESIGN.md` 3.4, 9.3, 9.6, 9.9 decision 8 | Planned, never built. Its traveller-style rule: "only with a compass item, and then only the cardinal points, never a bearing to a target." Decision 8 there ("none; rare, from port traders (proposed); or common") has no recorded answer. This doc folds it into decisions 2 and 5. |
| Night "getting lost", D12 | `tools/design/WISHLIST_WORLD.md` section 8 | "the HUD compass wavers"; "Roads are the guides"; "Nothing moves the player; you're only less sure where you are." Taken as written. |
| The sky | `Gameplay/World/WorldClock.cs` (`Sky`: `SunBearing`, `SunElevation`, `MoonElevation`, `MoonIllumination`, `Darkness`, `Dark`) | The sun and moon bearings, compass bearings clockwise from +Y (north). One call a second is plenty. |
| Fog and weather | `Gameplay/Weather/WeatherEffects.cs` (`FogAtPlayer`, `EventAt`) | "Is the sky hidden?" |
| Torches, light | `Gameplay/Night/Torches.cs`, `Ambush/Detection.cs` | A torch does not change the bearing; it is not used. |
| 8-point compass words | `Party/Scouts.cs`, `Roads/Signposts.cs`, `Realm/PartyTracks.cs`, `Playtest/PlaytestSnap.cs` | Four copies of the same eight names. The compass adds no fifth; if it needs the words, `Compass(Vec2)` moves to one shared helper. |
| A custom Gauntlet widget that draws quads from an atlas | `Gameplay/WorldMap/CweMapCanvasWidget.cs`, atlas in `WorldMapTextures.cs` (calls `SetTextureAsAlwaysValid`) | The precedent for the strip's widget and for loading its art. |
| A top-centre HUD layer, hidden in talks, menus, fights, screens | `Gameplay/StatusStrip/StatusStripView.cs`, `GUI/Prefabs/CweStatusStrip.xml`, `GUI/Brushes/CweStatus.xml` | Same pattern, same hide rule (`Clear()`). It also sits at the top centre: see 3.1. |
| The mod's own keys | `WorldMap/CweMapKeys.cs` (M map, H where are we, T rest, Y scouts, U notices, G army, O ambush, Delete settlement menu, Home torch) | Only needed for form (c). |
| Our own items | `ModuleData/cwe_items.xml` | Where the needle item would live. |
| The traveller map's baked rose | `tools/world/map_prototype/` (`render_map.py`), MAP_UI_DESIGN 2 | A 32-point rose, fleur-de-lis north, cross east, SEPTENTRIO / MERIDIES / OCCIDENS / ORIENS. The HUD compass uses the same conventions so the two read as one hand. |

## 2. The look

- **Hand-drawn, on parchment.** A ribbon about 380 x 30 px at 1080p (scaled with the UI scale), a warm parchment
  tone, a deckled top and bottom edge, a double ink rule under the lower edge, small rosettes at both ends. Not a
  glassy KCD2 bar; the ribbon should look like a strip cut from the traveller's map.
- **Ink, not light.** Ticks are iron-gall brown-black (the map UI's `#2A2017`), long at each of the eight winds and
  short every 5 degrees. A thin red-ink pointer (a small triangle) at the centre, the lubber mark.
- **Marks, in the map's conventions:** north is a gold-leaf fleur-de-lis over a small "N"; east a small cross over
  "E"; south and west are plain "S" and "W"; the four between are small petal ticks with no letters. No degree numbers:
  a medieval compass had none, and printing them costs a string per frame.
- **Sun and moon.** An inked sun (a disc with short rays) or a crescent rides the strip at its bearing while it is
  above the horizon and the sky is open. It is how the sky "says" where north is.
- **Ends fade.** The ribbon's two ends fade to transparent over the last 12 %, so the labels slide off like text
  under a thumb.
- **Fonts and colours.** The game's own UI fonts (the status strip uses `FiraSansExtraCondensed`); the heading font
  used on `CweQuestScroll` (`Galahad`) for the four letters if it reads well at 22 px. No font file from outside.
- **Match to Bannerlord's Gauntlet:** a `MissionView` with a `GauntletLayer`, a prefab in `GUI/Prefabs`, brushes in
  `GUI/Brushes`, no input; the same cream-on-dark-outline fallback as the status strip if the art fails to load.
- **Art pipeline.** One script, `tools/ui/make_compass_art.py` (PIL, which `tools/world` already uses), draws a single
  atlas (about 512 x 256, under 1 MB): the ribbon, ticks, fleur-de-lis, cross, sun, moon, rosettes, needle. Own work,
  no downloads. A CC0 or Blender batch, if the user wants a richer look later, comes with the user's OK first.
  The mod's `SetTextureAsAlwaysValid` rule applies (runtime textures stream out).

## 3. The form: three options

### 3.1 (a) A slim bearing strip at the top centre (recommended)

- A window of 120 degrees (60 each side of where the camera faces). The ribbon slides under the fixed pointer as
  the player turns, as KCD2's does.
- **Why:** it is read at a glance while the eyes are on the road; it is where a rider already looks for the status
  line; it costs the least screen; the traveller-map look carries over as a strip.
- **Cost of the choice:** the status strip already sits at the top centre (`MarginTop="6"`, one line plus up to three
  quest lines). The compass takes the very top (y 4 to 34) and the status strip moves down 34 px while
  `compass_hud` is on: a margin property in `CweStatusStrip.xml` and `StatusStripVM`. That is a file I do not own;
  the change is two lines and should go through the relay to its owner, not be made behind it.

### 3.2 (b) A compass rose in a corner

- A roundel about 110 px that turns so north stays north, with a fixed pointer for "the way you face".
- **For:** it looks the most like a medieval object (a wind rose), and it is small.
- **Against:** a turning rose is slower to read than a sliding strip, and each screen corner is already used
  (native health and stamina, the message log, the interaction prompt). Reading a heading off a rotating disc while
  riding is the thing KCD2 moved away from.
- Kept as a later style, `compass_style=1`, if the user prefers it. One session beyond (a), sharing the atlas.

### 3.3 (c) An item the player raises with a key

- A pocket compass drawn low centre while a key is held or toggled: a bowl, a floating needle, the needle settling in
  2 to 3 seconds when you stand still, wobbling at a canter.
- **For:** the most honest to the period; no always-on clutter; the item has weight (it can be bought, lost,
  taken in captivity).
- **Against:** a key and a hand in front of the view while riding; most players would use it twice and forget it;
  it has no use to the player who is not asked to find north.
- **Used here as the upgrade, not the display:** the needle bought in a port is a *grade* of the strip (section 6),
  not a separate screen.

**Recommendation: (a), with the item as a grade (section 5.3) and (b) as a possible later style.**

## 4. Historical fit

(From memory; the dates should be re-sourced before the README quotes any of them: see "Not checked".)

- The first European writing on a magnetised needle used at sea is Alexander Neckam's, about 1190. A pivoted needle
  over a card is described in Peter Peregrinus' letter of 1269. In China, Shen Kuo (1088) writes of the needle and
  Zhu Yu (1117) of it at sea. Arab writers have it in the 13th century.
- So where it exists it is **rare, mostly a sailor's tool, and a wonder on land**. That fits the proposal in
  MAP_UI_DESIGN 9.3: a lodestone and needle in a small water bowl, sold in ports, dear.
- Before it, travellers found north from **the sun** (it stands due south at noon at our latitude: WorldClock, 42 N),
  **the pole star** at night, the wind and its names, the road and its signs. All of that is already in the world:
  WorldClock gives the sun and moon bearings, and the map's baked rose names the four quarters.
- The wind-rose conventions (a fleur-de-lis for north, a cross for east, Latin quarter names) are from the 14th-century
  portolan charts; Calradia is not our history, but the look is.
- So: the **sky is the default compass** and the **needle is the item**. Under cloud the item is worth owning.
  This also gives D12 its mechanism without inventing a "lost" status.

## 5. What it shows, and R-92 line of sight

### 5.1 First build (recommended): bearing only

- The eight winds, the sun and moon glyph. Nothing about any person, party or place.
- It tells the player *which way their camera faces*, which the player's own eyes already know from the sky. So it
  leaks nothing that R-92 hides.
- In the traveller map style it matches the rule already written: "only the cardinal points, never a bearing to a
  target" (MAP_UI_DESIGN 9.6).

### 5.2 Second build (optional): marks, under the R-92 rule

Only what the player has seen or been told, from the same source as the map marks:

- **Scout pips.** A small pip on the strip at the bearing of a party a scout (or the player) sees, hostile in red,
  at most four, nearest first. Read from `WorldMapState.Marks` (the "seen" list the map draws). With
  `line_of_sight` on, the map's last-known marks become pale dashed pips and fade the same way; with it off the
  scouts' fixed 450 m radius is what they show. One source, so R-92 governs both with no extra code.
  A party that is only *heard* (R-92: "hoofbeats") gets no pip.
- **Signpost arms.** After the player reads a post (`Signposts.Read`), its arms' destinations are small named ticks
  for as long as the player is within 2 km of that post. A post never read adds nothing.
- **Never:** unseen parties; unseen or unvisited places; a quest arrow or a waypoint in the traveller style
  (a waypoint tick exists only for `map_style=1`, the precise map, as MAP_UI_DESIGN 3.4 had it).

### 5.3 The item: a needle in a bowl (phase C4)

- `ModuleData/cwe_items.xml`: a trade-good "compass", carried, not wielded. The strip checks the inventory every
  5 seconds, not every frame.
- Sold only in port towns of Nord, Aserai and Sturgia, one at a time, dear (about 900 denars, to tune). Lost with the
  party's goods in captivity, as the map items are (MAP_UI_DESIGN 9.2).
- Only the grade changes: the wander in section 6, and a small needle drawn at the pointer.

## 6. Night, fog and weather (D12)

The strip always shows *a* bearing. What changes is how far it can be wrong. The error `e(t)` is added to the true
bearing of north on the ribbon; **the player's movement and the world never change.**

### 6.1 The rule (starting values, to tune in play)

| What the player can steer by | Wander amplitude (degrees) | Look |
|---|---|---|
| Sun up (more than 5 degrees), open sky: `EventAt` Clear, fog under 0.3, not under forest | 2 | crisp ink, sun glyph shown |
| Low sun (0 to 5 degrees) | 4 | crisp |
| Night, clear, moon up (illumination 0.3 or more, over 10 degrees high) | 8 | crisp, moon glyph |
| Night, clear, no moon (the pole star) | 5 | slightly paler |
| Rain, snow, overcast or fog 0.3+ by day; under deep forest | 18 | pale ticks, no sun glyph |
| Storm or blizzard by day; night with cloud or fog | 30 | dotted ticks, N mark wobbles |
| Holding a needle (section 5.3) | 2 still, 6 walking, 10 cantering or galloping, in any weather and at night | needle mark at the pointer |
| After a fix (a settlement's streets, a read signpost or milestone) | capped at 3 for 30 game minutes | crisp |
| On a road | capped at 8 | as above |

- The smaller of the sky value, the item value and the caps applies.
- **Settling.** The needle (and the sky grade at half) settles after 3 seconds of standing still, wanders at full
  strength moving, as MAP_UI_DESIGN 9.3 says of the needle.
- **No random numbers per frame.** `e(t) = A * (0.6 sin(2 pi t / 11 + p1) + 0.4 sin(2 pi t / 4.7 + p2))` with `p1`,
  `p2` from the campaign day number: the same minute is the same error on every machine (a test can pin it), and the
  amplitude `A` eases toward the target over 3 seconds so a cloud does not snap it.
- **The first time, a line:** "The sky is hidden. Your sense of north wanders." and, when it clears, "The sun is out
  again." (once each, with a 5-minute cooldown), so the wobble reads as a feature and not a bug.
- **Fog** uses `WeatherEffects.FogAtPlayer`; dawn fog (spring and autumn, 40 % of mornings per 10 km region) will
  therefore set the compass wavering on those mornings. A real effect and a good one.
- The sky is the real sky: `WorldClock` is the same clock the sun in the render uses, so the sun glyph and the sun
  agree.
- Whether the rendered night sky shows stars (OWN_SKY.md) decides whether "the pole star" is something a player can
  see. If it is not drawn, the row for "no moon, clear" is moved to the cloud row.

## 7. Cost

CLAUDE.md section 4: per-frame code. Budget: **under 0.1 ms of main thread per frame**, measured, no memory beyond
the atlas (under 1 MB).

- **Read once a frame:** the camera's forward vector (`MissionScreen.CombatCamera.Frame`, as `WorldCameraView` reads
  it), one `Atan2`. Written into a static `CompassState` struct. The camera, not the body, so a free look reads right.
- **Once a second:** the sky (`WorldClock.Now()` builds a struct with trig), the weather and fog, the fix timers,
  the signpost range. Cached; not per frame.
- **Draw:** one custom widget, in the manner of `CweMapCanvasWidget`: about 24 tick quads and up to 8 glyph quads from
  the atlas, positions from `CompassState`. The widget reads the static struct in its own update, so nothing goes
  through ViewModel property changes (each one allocates event arguments and re-lays-out the tree) every frame.
- **No strings per frame.** No degree numbers; the four letters are fixed text. No LINQ. Arrays are reused.
- **Hidden costs nothing.** The status strip's `Clear()` rule (conversation, menu, battle, any screen over the world,
  photo mode, captivity, the open map) turns the layer off and the tick returns at the first line.
- **Save:** nothing. All state is transient (timers, the wander), so no save entry and no 16-bit archive-length risk
  (the toll ledger's trap).
- **Proof:** a frame pair on the R1 ride, per 360 m window and as p95/p99/worst, `compass_hud` 1 against 0, same DLL,
  same world, back to back (CLAUDE.md sections 3 and 4).

## 8. Switches, files, tests, effort

### Switches (BattleSettings.cs plus battle_settings.shipping.txt, all default 0)

| Switch | Does | Phase |
|---|---|---|
| `compass_hud` | The strip, accurate (no wander) | C1 |
| `compass_unsure` | Section 6: the wander by sky, night, fog, forest; fixes and roads | C2 |
| `compass_marks` | Scout pips and read-signpost ticks (5.2) | C3 |
| `compass_item` | The needle item, its sale and its grade (5.3) | C4 |

Lifecycle per CLAUDE.md section 2: built, an on/off pair, then 1 in the profile; the README names `compass_hud=0` as
the player's one-line off.

### Files

`Gameplay/Compass/CompassRules.cs` (pure rules: bearing to ribbon position, the error table, the wander, the caps; no
game types, so it compiles into the xUnit project), `CompassView.cs` (the `MissionView`, as `StatusStripView`),
`CweCompassWidget.cs` (the widget), `GUI/Prefabs/CweCompass.xml`, `GUI/Brushes/CweCompass.xml`,
`tools/ui/make_compass_art.py`, `Gameplay/Tests/AutoTestCompass.cs`. One shared `Compass(Vec2)` helper may replace
the four copies of the eight names (a small separate commit, behind no switch since it changes no output).

### Tests

- **Offline (xUnit, rung 2), written first:** the bearing to ribbon x (wraps at 360 to 0 both ways; 120 degree
  window); the error table row by row; the wander is bounded by `A` and the same at a given time; settling; the caps by
  fix and road; the smaller-of rule; the item grade.
- **One packed run, `play:compass` on MiniHy (-Naval), several questions:**
  1. the strip is shown on an ordinary ride (VM read) and its centre bearing equals the camera yaw within 1 degree
     at ten samples through a turn;
  2. the sun glyph's bearing equals `WorldClock.SunBearing` at three hours;
  3. the layer is off in a conversation, a menu and the open map, and back after;
  4. one picture at a named, built place on the road, checked for overlap with the status strip;
  5. the frame pair (a separate pair, not this word).
  The weather, hour and fog rows use the existing forced-sky test hooks (`WeatherEffects.ForcedEvent`, `ForcedFog`,
  `CampaignTicker.ForcedHour`): they are diagnostics for the rule, whose proof is the offline table.
- Test runs wait behind the 1.5.7 release and the water work (relay, 2026-11-14).

### Effort (each a small branch under R-95)

| Phase | Scope | Sessions |
|---|---|---|
| C1 | Art script, atlas, widget, view, `compass_hud`, StatusStrip margin, offline tests, one packed run, frame pair | 1.5 |
| C2 | `CompassRules` wander, fix and road caps, the two lines | 0.5 |
| C3 | Scout pips and signpost ticks, under R-92 | 0.5 |
| C4 | The item, its sale, the grade | 1 |

A cheap model is enough for all four (UI, rules and tests; no engine work).

## 9. Decisions for the user

1. **Form.** (a) a slim bearing strip at the top centre (recommended); (b) a compass rose in a corner; (c) a pocket
   compass raised with a key. (b) can come later as a style.
2. **Who has it.** (a) everyone, by the sun and stars, with a needle item that steadies it in bad weather
   (recommended); (b) only with the item, rare, from port traders (the map doc's proposal), so most players see no
   compass; (c) everyone, always exact, no D12.
3. **What it shows.** (a) the eight winds and the sun or moon only (recommended for the first build); (b) also scout
   pips and the arms of signposts you have read, under R-92 (second build); (c) also a waypoint or quest tick (only
   in the precise map style; it fights the traveller map's "never a bearing to a target").
4. **How far weather and night degrade it (D12).** (a) it wanders, never moves the player, and the needle or a road
   or a signpost steadies it (recommended); (b) it fails altogether when the sky is hidden; (c) not at all.
5. **The needle item,** if 2(a) or 2(b): sold in the ports of Nord, Aserai and Sturgia for about 900 denars (proposed),
   or found rarely as loot, or no item.
6. **Art.** Drawn by us with a script, no downloads (recommended); or a CC0 or Blender set, each batch with your OK.
7. **A shared screen position.** The status strip moves down 34 px while the compass is on. If its owner prefers, the
   compass goes under the status strip's first line instead (it would then jump when quest lines appear).
8. **The needle and the map as items (with R-8's T5).** (a) One purchase in a port, "a navigator's kit": a regional chart of
   the whole world on the traveller's sheet and the needle together, dear (about 1,400 denars, proposed) (recommended: one
   visit, one price, and both lose together in captivity); (b) the two bought separately, the chart first from the start
   (MAP_UI_DESIGN 9.9 decision 2 (b)) and the needle later; (c) no items: the map is the player's from the start and the needle
   is not sold (decision 2 (b) and 5 then have no item).

## 10. One piece with the traveller map (R-8)

The relay (2026-11-14): the crude traveller's map (R-8) and this compass are one UI piece. Read in the code the same day:

- **The map is built, not a design only.** `src/Gameplay/WorldMap/` (`WorldMapView`, `CweMapCanvasWidget`, `WorldMapState`, `TravelFamiliarityBehavior`,
  `WhereAreWe`, `Recognition`), `map_style=0` (the traveller sheet, no player marker) as the default: M opens a parchment sheet; ink ticks at visited
  places; the route pencilled leg by leg up to the last fix; "where are we" answers (H, or a companion's line) drawn as pencil circles; a quiet
  "ahead" line for known places. MAP_UI_DESIGN section 10 lists what the 10-17 build did. It was never proven on 1.5.7.
- **Its blocker is packaging (HOTFIX_0_1_1 row 26):** the 0.1 package has no baked sheet for `cwe_naval_hyw`, so M never opens in the shipped
  game. That is the town lane's packaging fix (their branch), and the coordinator's run F (`play:things_keys,map`) is its proof. Not this work.
- **What R-8 still lacks** (MAP_UI_DESIGN "Not done yet"): signposts and milestones as fixes; the sky and compass (T2); written-in names and typed
  pencil notes; maps as items (T5); the waypoint strip and auto-ride (the precise style only).
- **Built with this design, offline:** `map_signpost_fix` (default 0): `Signposts.Read` calls `TravelFamiliarityBehavior.Fix`, so a read signpost ends
  the pencilled leg at the post and starts dead reckoning again, as MAP_UI_DESIGN 9.5 says. `Fix`'s own comment already named signposts; nobody called
  it with one. One check in the roads word (`AutoTestRoads`, after the hub read): the last fix is a signpost at the post.
- **What the two share, so they are built once:**
  1. **The fix.** A fix (a settlement, a read signpost) is the one event that makes both the map's reckoning and the compass sure again
     (`TravelFamiliarityBehavior.D.FixHour`, read through `SinceFix`). The compass's "after a fix, capped at 3 degrees for 30 game minutes" (6.1) reads that,
     and keeps no timer of its own.
  2. **How hidden the sky is.** `WhereAreWe` scales its error by `fLight` (night 1.4 to 1.8, dawn and dusk 1.3) and `fWeather` (light rain 1.2 to blizzard 2.2) from
     the weather grid. The compass's wander table (6.1) is the same idea in degrees; one shared reading of "sky open, hazy, hidden, dark" should feed both, so the
     map's circle and the compass never disagree about a foggy dawn. Done when the compass is built: the table's rows become functions of that reading and
     `WhereAreWe` keeps its constants until the reading proves equal (no change to R-8's numbers without a test).
  3. **The night rule that already ships:** `bearings=1` makes a signpost unreadable in the dark without a torch (`Signposts.Read`). The compass wander is the
     next D12 piece, not a second one.
  4. **The look.** North up, a fleur-de-lis north, a cross east, ink on parchment: the sheet (`render_map.py`) and the strip use one atlas style.
  5. **The item.** MAP_UI_DESIGN 9.9 decision 2 (maps as items) and decision 8 (the compass) are one purchase in a port: see decision 8 below.
- **Order, after the user's decisions:** C1 the strip (needs the packaging fix only to be seen beside the map; it works without it), C2 the wander and the
  shared sky reading, C3 marks, C4 the item and the map as items together (T5), then the typed notes and written-in names (live text in a hand font) as
  their own steps. None of it needs a game to be written; each needs a run to be proven.

## 11. Not checked

- No code, art or run exists; every number (sizes, the wander table, 900 denars, 0.1 ms) is a proposal or a budget, not
  a measurement. The frame cost in particular is unmeasured.
- The Gauntlet custom widget has a precedent (`CweMapCanvasWidget`) but I have not prototyped one in a mission-layer
  prefab with this atlas. The camera read (`MissionScreen.CombatCamera?.Frame`) is the one `WorldCameraView.cs:191`
  already uses; its forward axis and the sign of the yaw are not yet checked against the map's north.
- The historical dates (Neckam about 1190, Peregrinus 1269, Shen Kuo 1088, Zhu Yu 1117, Arab sources in the 13th
  century) are from memory and not re-sourced this session; the README should not quote them before they are.
- Whether the rendered night sky has a visible pole star (OWN_SKY.md) was not read.
- Who owns `StatusStripView.cs` (its last commit is e1224d64, "Finding quests: a quest list, rings on the traveller
  map, a 'has a task' tag"); decision 7 needs that owner.
- Whether a key is free: form (c) needs one, and I only listed the keys `CweMapKeys.cs` registers, not the native ones.
- That MAP_UI_DESIGN's decision 8 (compass) has no recorded answer: I found none in the doc, the memory index
  (searched for "compass" and "traveller") or `coordinator_to_lanes.md`; other notes were not searched.
- R-92's `LINE_OF_SIGHT.md` was read on its branch (`origin/claude/r-92-line-of-sight`), not on main; the build of
  `WorldMapState.Marks` as the single "seen" source is assumed from the map canvas's description.
- Section 10 (R-8): `map_signpost_fix` and the roads word's check are written and not compiled or run (they wait for the shared
  no-game slot, then a roads run). That `Signposts.Read` is reached in an ordinary ride (the use key through the hub) is read, not
  seen. The map itself was never proven on 1.5.7 and does not open in the 0.1 package (row 26). The shared "how hidden is the sky"
  reading is a sketch: no file, no numbers beyond the compass's table.

## 12. Applied overnight under the user's 11-14 instruction

The user, 2026-11-14 ~23:30, via the relay: "I'm going to sleep, so I want you to keep building everything and don't wait for me to make decisions, just
do what you recommend / If things are weird when I play I'll say." So the doc's recommended options are **applied overnight under that instruction**,
and listed here for the morning (each can be reversed by the user's word):

| # | Decision | Applied |
|---|---|---|
| 1 | Form | (a) the slim parchment bearing strip at the top centre. (b) the corner rose and (c) the raised item are not built. |
| 2 | Who has it | Everyone, by the sun and stars; the needle steadies it (`compass_item`, built: `CompassKit`). |
| 3 | What it shows | The eight winds, the sun or moon. Scout pips and read-signpost ticks (C3, `compass_marks`) not built yet. |
| 4 | D12 | A wander, never a move of the player (`compass_unsure`, built): the table of 6.1 as `Logic/CompassRules`. |
| 5 | The needle | 900 denars at the trading posts of Nord, Aserai and Sturgia (`Gameplay/Compass/CompassKit`: one saved flag and a line in the trader's talk, no new item in the game data; the posts stand for the ports). Built, unrun. |
| 6 | Art | Our own script: `tools/ui/make_compass_art.py` writes `GUI/CompassTextures/cwe_compass_atlas_v1.png` (and a .dds). No downloads. |
| 7 | Screen position | The status strip moves down to 42 px while `compass_hud` is on (`StatusStripVM.TopMargin`; one bound margin in `CweStatusStrip.xml`). Not the 34 px of the first draft: the strip is 36 px high at y 4. |
| 8 | Needle and chart | The needle is sold alone for now; the chart as an item (R-8 T5) is not built, so there is no kit yet. |

**Built (compass_hud, compass_unsure, compass_item; all default 0, unrun):** `Gameplay/Compass/` (`CompassView`, `CweCompassWidget`, `CompassState`/`CompassArt`),
`Logic/CompassRules.cs` + xUnit `CompassRulesTests`, `GUI/Prefabs/CweCompass.xml`, the art, the status strip's margin, the word `play:compass` /
`compass_off` (launch with `set:compass_hud=1`). **Not built:** `compass_marks`, the chart as an item, the corner rose.

**What the first run must look at (not checkable offline):**
1. The colours of the parchment, ink and the red pointer: the atlas is loaded as a file through the map's `WorldMapTextures.Get` (PNG, else the .dds of
   the same pixels), the path the map sheet uses; a wrong tint would mean the loader's channel order.
2. That the strip sits at the top centre, 420 x 36 px, with the status line under it, and not over a quest line.
3. That the heading follows the camera's turn (`-CombatCamera.Frame.rotation.u`, as `WorldCameraView` reads the look): north on the strip on the side north lies.
4. The frame pair: `compass_hud=0` against `1`, same DLL, ride R1, per 360 m window (CLAUDE.md section 4). The widget draws about 30 quads a frame.

**The release gate (CLAUDE.md section 2: "everything we build ships ON by default"):** the profile flips to `compass_hud=1` and `compass_unsure=1` once the
combined run shows the strip with no error. The README's off lines for them: `compass_hud=0` (no strip) and `compass_unsure=0` (an exact compass).
