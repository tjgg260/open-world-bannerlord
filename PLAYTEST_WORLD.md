# World playtest, round 1

The aim is feedback on the **world**: the land, roads, towns, villages, the sky, parties and travel. Sieges are
paused until after this round.

## Launch

```
powershell -ExecutionPolicy Bypass -File C:\Users\tjgg2\Openworldbannerlord\tools\explore.ps1 -New -Naval -Start town_EN1
```

- This is a new sandbox campaign that starts at town_EN1's gate. Free play doesn't save.
- Horses run at their native speed (the user plays at realistic speeds). `-FastHorse` (4x) exists for quick checks only. Swap `town_EN1` for any settlement id to start elsewhere.
- Character creation is the real native one now: pick your culture and background.

## Keys

| Key | What it does |
|---|---|
| M | The traveller's map. It has no "you are here" marker; orient by roads, towns and the sun. L toggles the legend. |
| H | "Where are we?": a companion guesses where you are. Press it twice quickly to ask the men. |
| Y | Send out scouts, or recall them. |
| T | Make camp and rest (time fast-forwards; a hostile party nearby stops it). |
| End (or Insert) | Playtest snapshot: saves a screenshot plus a location note ("Snapshot N saved" on screen). Press it whenever you see something. |

## What to try

1. **Ride the roads.** Follow a road out of town to the next village or castle. Do the roads look like roads, go to
   sensible places, and cross rivers at bridges?
2. **Ride cross-country:** hills, forest, coast, desert (Aserai, south), steppe (Khuzait, east), snow (Sturgia, north).
3. **Towns and villages:** ride up to the gates, walk in, then walk into a tavern, the lord's hall and the dungeon.
   Talk to people, trade and recruit.
4. **The sky:** watch a full day. The sun should rise in the east, stand due south at noon and set in the west.
   Real-time pacing makes a day about 47 minutes now.
5. **Parties:** look for caravans, villagers, lords and bandits on the move. Fight some bandits.
6. **Hideouts:** find a bandit camp. Abandoned camps are physical places now; fighting in them comes later.
7. **Ports and ships:** go to a port town and look at the moored ships.
8. **Tournaments:** if a town has one on, find the arena master.
9. **The map (M):** can you work out where you are without a marker?

## What to watch for

When you report something, note roughly where it was: the nearest town, or the "where are we" answer.

- **Floating things:** grass, trees, rocks, props or buildings above or below the ground.
- **Water:** patches in odd places, water hovering or cutting into the land, rivers that look wrong.
- **Holes and walls:** places you fall through, get stuck on, or can't walk where you should.
- **Popping:** things or people appearing or vanishing in front of you.
- **Stutters and freezes:** note how long, and what you were doing (entering a town, riding fast, near a battle).
- **Emptiness:** stretches that feel bare. Grass and trees are deliberately thin for now.
- **Wrong-looking places:** a town or castle that doesn't match the land around it, or bad seams at a settlement's
  edge.
- **The sky:** sudden jumps in light or colour, or a sun in the wrong place.
- **Sound:** silence where there should be ambience.
- **Crashes:** don't send TaleWorlds a report. Tell me roughly what you were doing.

## Known rough edges (already logged)

- Floating grass, some floating props, and possible odd water patches. The fixes are in the current rebuild; tell me
  if they're still there.
- Parties are sparse: about 1,490 parties over the whole map, so you may ride a while without meeting one.
- The world has no rivers carved in yet: the riverbeds are dry land, apart from water inside some river towns.
- The map's pencil and ink can be faint; recognition lines need some hours in a region before they show.
- Sieges are paused: don't judge them this round.
