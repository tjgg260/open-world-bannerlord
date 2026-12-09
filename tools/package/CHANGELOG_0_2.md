# Open World Bannerlord 0.2 "Sargot valley": what's new

Works with Mount & Blade II: Bannerlord v1.5.6 and the War Sails DLC (Harmony needed). **0.1.x saves won't load in 0.2:
delete the old module folder and start a new campaign.** Every new feature has a one-line off switch in the README.

## A new world: the Sargot valley
- The valley is walkable at real scale, with roads you can read and river water in a new river look.
- Valley mist, birds in the sky, hearth smoke from chimneys, and a thicker flora around you with more far-off flora.
- Lasting marks on the land: burned ground, fields, kilns and mines.
- You can fell trees (saplings follow), and there are wild animals in the woods: packs come near at dusk.
- Farm animals and flocks in the fields, with their sounds.

## Living people and towns
- People have a day: contests at feasts and markets, field work and vine rows, evenings in town, inn and tavern life,
  castle watches, and a real town gate that opens and closes.
- Companions ask things of you; notice boards carry valley jobs; quests turn up in the world; tavern rumours point at
  places.
- People greet you and react as you pass. Fist fights do damage and break up.
- Hunters stalk their game instead of chasing it.

## Sieges, camps and marches
- A siege raises an alarm: hands run to arms and the walls are manned. You can open a siege through dialogue.
- Siege works, barricades and engines are seen (and heard) in the world; safer siege assaults.
- Camps have fires, evenings and incidents. Marching hosts keep real paces, take rest days and use crossings.
- Raider ships come from a pool instead of a spawn stall; a berth table for ports. Gentler ship and battle edge cases:
  after a fight the field is cleared, with loot sacks and livestock.

## Talk and voices
- People talk among themselves out loud as you pass, with subtitles. **All voices are synthetic** (text-to-speech, no
  actor recorded). Their lips stay still for talk you overhear.
- Beacon fires pass warnings along.
- Optional: AI Influence support (not bundled; this mod makes no LLM calls).

## Quality of life
- No stamina for sword swings.
- Smoother screens and loading, calm-moment autosaves, and a guard so a new game never starts beyond the valley.
- A compass item, battle music that ends by result, and action and place sounds.

## Known issues
- A siege assault may crash the game (seen once in testing). Save before you storm a town.
- The party screen right after winning a very large battle may crash the game (seen once in testing). Save before a big battle.
- At Sargot, the end house on the far east of the hill hangs partly over the hill edge with air under it (to be fixed in 0.2.x).
- Calling your horse is not in 0.2: its test did not pass in time (planned for 0.2.x).
- Hailing a party without a menu, and joining a hunt by talk, are not in 0.2: their tests did not pass (0.2.x).
- Trees stand in shallow river water in a few wild places (about 640 trees on the 0.2 map).
- Some river stretches are drawn flat instead of following the slope of the land, so the water surface can look stepped.
- At the fishing village raised in 0.2 (village V6_3), a few buildings stand partly in the air: one fishing hut has up to 34 m of unsupported footing.
- One building interior has a door that leads nowhere.
- Some walled farmsteads have no door in their wall (the fix exists but was not ready for 0.2).
- Six watch towers and beacons (at castles B1, B2, EW1, EW4 and village V6_3) cannot see their neighbour, so a lit beacon there does not pass the warning on (to be fixed in an update).
- Water runs too fast below a few waterfalls, and the foot of some falls shows white foam patches (to be fixed in an update).
- Off in 0.2 because they failed their tests twice: town idles, woodchop and carried loads, AI fist fights.
- Lips do not move on ambient talk.
- Living letters are not in 0.2 (its test did not run in time).
- Persistent Bannerlord pieces are not in 0.2.
- Crash on quitting after a hunt (D092) can still happen. Save before big fights.
- Artem's animals need the separate companion pack (the main download carries no .tpac).
- Frame rate was not measured for 0.2; the README's figures are 0.1.2's.

## Credits
Artem (animal assets), Bloc (ideas from ProceduralScenes), FrannCC (Nuntius: Living Letters concept), and the
Persistent Bannerlord team (siege-works layouts), all used with permission or as ideas only. See CREDITS.txt.
