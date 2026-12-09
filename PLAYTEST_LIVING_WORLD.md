# Playtest: the whole wishlist (built 2026-10-24/25, almost nothing run in game)

**State (2026-11-01):** world build 57 (whole-map flora, summer only). Game code: main 2bc6c7c3, deployed 2026-11-01 10:44, with phase 1 (Esc save and load, F5, status strip, quest tracker, controller keys). Later merges on main aren't deployed. Off in this game: far terrain (`terrain_ring`), the new lighting (`baked_gi`, `light_*`), seasons, tree and rock collision, and sailing (`naval_world.txt` absent; section 6 doesn't apply yet). **Don't use Set sail or Take a ferry until the next deploy.** The order of work is in `tools/design/GOAL_OPEN_WORLD.md`. Game code is v1.5.5 with v1.5.6 art; Steam's "Verify integrity" undoes that. Launch: 'Play Calradia Open World.bat' in the Bannerlord folder. Most of what's below was built without being run in game: only runs named in that goal file have proven anything. Every feature has its own switch in
Modules\CalradiaWorldEngine\battle_settings.txt: if something misbehaves, tell me which and I turn that one off.

**Launch:** `tools\explore.ps1 -New -Naval -Start town_EN1`. Say "screenshot" at anything wrong.

**If something breaks:**
- A red "[CWE] X stopped after an error" line: that system switched itself off and the game carries on. Send the line.
- A crash: send Modules\CalradiaWorldEngine\cwe_crash.txt (the crash probe writes it before the engine's dialog).
- After the session the log names every system's frame cost, so we know what to cut.

**Keys that are new or moved:** O ambush cover · T camp, rest, break camp · Page Up free camera, Page Down slow motion,
Home torch · "." camera keyframe, "/" play the path, "," clear · R first person (native) · Y send scouts · 9 single-soldier
orders · F board, salvage, nets, signal, land a raiding party · ' raid wait · ; army panel cursor · H ask where you are · Ctrl+K / Ctrl+Shift+K
breach ladder / tower spot (own siege camp) · Ctrl+B launch or land the fleet · Ctrl+Shift+G ground plates on/off ·
Delete the news page · J quest scroll.

---

## 1. The first fifteen minutes, in and around Epicrotea (start here)
1. **The ground:** the market floor and the bridge should be solid (the see-through floor is fixed).
2. **Light and flicker:** the town at noon and dusk should feel like the native town. Ride out and back in: buildings
   come in once, about 900 m out, and do not flicker. Rain arrives and leaves over half a minute; torches light at dusk.
3. **People:** the market is full; people sit, lean, browse, stroll; the smith hammers; stall keepers call out when
   goods are dear or cheap. Children play in the square by day, a bread queue at dawn, wash day at the well, a
   lamplighter at dusk, the night watch with torches, drunks out of the tavern at 1 am, bells at noon and dusk, the
   evening service at 18 h, stalls packed away 17:30-19:00, hand-carts on market-day mornings.
4. **Talk:** a beggar for a coin ("What have you heard?"); the crier at 8, 12 or 17 h; ask anyone about directions,
   lords, rumours, prices, bandits, the weather; bribe, threaten or shame a better answer; a famous player is greeted by
   name.
5. **The notice board at the gate:** courier, gate duty, escort, bounties, hideout jobs, proclamations, wanted notices;
   a merchant, artisan or gang leader: "I heard you may need some help" (seven written quest lines per culture, some in
   three stages). Open the quest scroll (J): each quest is a written note, a lord's with a red seal.
6. **Tavern at night:** musicians, Tablut at the host's table (you can talk to him), dice, a round for the house, a bard
   to sing your deeds, a fist fight; in port towns sailors and caravan guards among the patrons.
7. **Law and guards:** door guards at the hall and prison below clan tier 3 (talk, bribe); punch a townsman beside a
   guard; disguise at an enemy gate; a suspicion meter when wanted or disguised (told at 35 and 70 %).
8. **The workshop quarter:** the stalls show the town's own workshops' goods and signs.

## 2. Riding out (roads and countryside; Battania is the showcase)
- **Traffic and happenings:** caravans with mules or camels, villagers with donkeys, lords' armies on the roads;
  pilgrims, refugees, a broken cart, deserters, a lost child, a duel, a funeral cart; the next town has heard what you did.
- **Ambushes:** O on a road to take cover and spring on a column; bandits wait at bends (crows, tracks or silence warn).
- **The land:** fields, haystacks, orchards, beehives and a wayside marker round every village; work sites with workers
  (quarries, mines, mills, lumber and charcoal camps); millers carry sacks; wells and troughs water the horses; the
  country's own sounds. Ride Seonon west to Mag Arba and Andurn and back past the hillfort to the fords.
- **Animals and hunting:** deer, boar and wolves (our own meshes now), birds and herds; they flee and herd; kill, walk to
  the body and butcher; poaching is a crime; wolves circle camps at night. Fishing at a water's edge; foraging at a
  village edge. (Hares are off: the game's own hare is broken.)
- **Places:** ruins, shrines, lookouts, caches, old battlefields, inns, relay posts, tolls; found places go on your map.
- **Frontier forts (new):** each of the 22 road and frontier forts has a real garrison of 12 from its castle and a
  5-man patrol on the road nearby; beat the garrison and the fort stands burnt for a week. Caravans pay a small toll at
  tolls and road forts (the owner town's tariff rises). When an enemy army nears a frontier, beacons light tower by
  tower toward the castle (fires seen within 5 km) and a message says the warning arrived (frontier_forts,
  frontier_patrols, caravan_tolls, beacon_chain).
- **Valley fog (new):** on a spring or autumn dawn ride down into a river valley: the mist lies low in the hollows
  (valley_fog).
- **Weather and seasons:** mud after rain, fog, snowy passes slow everyone; floods at fords in the spring thaw or heavy
  rain; rest (T) after the season turns and the world changes season (bare trees, snow); sea fog at dawn on the coast;
  snow outside winter in Sturgia; the pole star due north on a clear night.
- **Camp:** T pitches tents and fires; lords near you camp at nightfall too; baggage animals and wagons follow you.
- **Letters and news:** news comes by rider or in the next town; write a letter from your house, hall or a wayside inn;
  waylay an enemy rider to read his orders; Delete opens the news page.

## 3. Battles
- **Heavier combat:** stamina, wounds slow men, flanked lines break, shoves, mercy; feints a good fighter can read; a
  chambered thrust staggers. Blocked blows sometimes knock a weapon from a man's hand: he fights on with a sidearm
  (walking back to pick it up comes after its own test).
- **360-degree swings:** off (you judged them weird and unnatural, 2026-10-25); swings are native's until we come back to
  them (combat_directions=1 brings them back).
- **Orders:** look at an archer, 9, aim, hold 9: he shoots from where he stands. Shield walls rotate tired front men.
  Every formation keeps a banner. Scouts (Y) may meet an ambush.
- **After battle:** search the bodies, lead captured horses, crows and graves stay; parley and duels (spare, release or
  execute); lasting wounds (encyclopedia "Wounds"; the physician in a tavern mends some for 800).
- **Command from above (new):** in your own fight press Page Up for the free camera, then Enter: a cursor appears; pick
  your formations, right-click ground to move them or an enemy to attack (your man fights on under the formation AI).
  The free camera now carries the streaming, so it may fly up to 6 km from you (free_camera_orders,
  free_camera_in_fights, free_camera_streaming; if the world thins or stutters while flying far, say where).
- **War leaves marks (new):** six days after a battle its graves are grassed-over mounds that stay ninety days; a
  besieged town or castle has scaffolds and timber on its damaged walls with workers by day until repaired; a sacked
  Battanian village shows native's burned houses (war_mounds, war_wall_scaffolds, war_repair_crews, war_burned_swaps).
- **Rare lasting wounds (new):** a heavy blunt blow to the head can leave a lord deaf (his formation answers orders a
  little late); fire can burn a hand; a lord blinded in both eyes fights badly (you are never blinded: a second eye wound
  scars your brow). An eye patch or a blindfold shows on the wounded (combat_lasting_wounds_rare, combat_wound_props).
- **Fighting on a deck (new):** on a heaving ship your feet and swings are a little slower and you tire faster; a calm
  deck is like land (combat_deck_footing).
- **Purses and your own fallen (new):** after a won field battle the gold you plundered lies in purses on some enemy
  bodies (search them, or your men bring them in; the total is native's), and about a third of your own dead carry a
  piece of their kit to gather ("Gather the kit of your fallen man"). loot_purses=0 / loot_own_fallen=0 go back.
- **Big battles:** set battle_size=4000 and fight one. New: in battles of 800+ men, soldiers more than 120 m from the
  camera re-plan half as often (battle_ai_far): you should see no difference except a smoother frame. (The distant-
  soldier LOD saving stays off: it crashed on freshly spawned men in a measuring run.)

## 4. Home, clan and realm
- **Your house and hall:** your spouse and children (6+) are there; the servant has the town's talk and writes letters;
  the hall scribe reads the realm's news, opens the kingdom screen and offers "Proclaim a triumph"; the steward opens the
  clan's books.
- **Rent a house (new):** at a town house's door choose "Rent it" (30 days, 6 % of the price, paid up front); the servant
  inside tells you how long is paid, takes another month (90 days ahead at most) or sells you the house less the rent
  still paid. A warning comes three days before it runs out (house_rent).
- **The household's day (new):** stay in your hall through a morning and an evening: steward and scribe at the desks by
  day, the captain walking the guard posts, the chaplain kneeling at dawn and dusk, the servant at work (household_round).
- **Your children talk (new):** a child of yours in the hall or house greets you by age and hour; ask about lessons, the
  day, the wars (8+), give 5 denars, or teach a lesson of yours (7+, once a day) (children_lines).
- **Army overlay (new):** in an army, the army's panel sits lower right (cohesion, food, men); press ; to give it the
  cursor and click manage (army_overlay; its member menu's donate and converse may misbehave off the map: tell me).
- **Prisons:** leave prisoners in a realm dungeon, manage your own.
- **Realm (never in a full playtest):** the clan and kingdom screens' actions, council and army talk, governors, clan
  parties, the gates and the keep door. Switches phase4_fixes, phase4_build, vc6_realm.
- **The triumph:** win a big battle as the Northern Empire (or take a town) and enter its capital with the army: next
  morning the procession walks to the keep between cheering crowds. Until Diathma's avenue is built it is held at
  Epicrotea when you are there. Watch the mounted ruler and the carts.

## 5. Hideouts and sieges (the riskiest systems)
- **Hideouts:** sneak in crouched; silence the sentry before the horn (5 s) or the camp slips away (15 s); clear it
  unseen for the ghost reward, or "[F] Loose the signal"; nearby bandit parties ride back to defend it.
- **Village raids (new aftermath):** raid a village: your men (and AI raiders) bend to the loot at the doorsteps; when it
  ends, its people run for their doors instead of vanishing. "Force notables to give you recruits", take them: up to 12
  villagers walk out and fall in behind you (raid_loot_pose, raid_cast_runs, raid_volunteers).
- **Sally out and defence:** from inside a besieged town choose sally out (the fight starts outside the gate, no loading
  screen); in a friendly town that is stormed, "To the walls".
- **Assault:** lead one on Epicrotea: your men hack down the inner gate; take the hall and the town's fate menu comes up.
  Ctrl+K twice at a wall in your camp marks a ladder spot (Ctrl+Shift+K a tower); bombard and walls break into ramps.
- **Camp and terms:** besiegers' camps stand out of bowshot with trenches, an engine yard and men at work; offer a
  starving garrison terms; after 5 days (3 blockaded) it may offer the keys.
- **Stealth by night:** climb a rope at the wall foot; sentries can't see through houses; unbar the gate, burn an
  engine, spoil the grain, seize the governor at the hall door, free your realm's prisoners at the prison door.

## 6. At sea and on the coast
**Not available yet: sailing is closed in the current build. This section describes what was written, and none of it has passed a run.**
- **Fights:** sail at a sea raider or enemy fleet: the fight happens in place; "[F] Board the X" alongside. Watch whether
  you end up in the water between hulls and whether crews really cross and fight.
- **Ports:** the harbourmaster ("The port of X"): fleet, shipyard, repair, trade, call the fleet, set sail; sailors on
  the quay, dockers with torches at night; sea contracts from a port merchant; smuggling from a gang leader.
- **Travel:** ferries at river landings and War Sails' ferry villages; sail up rivers, launch from any shore (Ctrl+B),
  haul light ships overland; storms raise the swell and wind.
- **The coast:** wrecks to salvage, flotsam after a sea fight, fishing boats off the villages ("[F] Cast the nets" from
  your ship), coastal raids ("[F] Land a raiding party"), blockades of port towns.
- **Raiders from the sea (new):** an AI lord raiding a coastal village from the sea has his ship anchored off the beach;
  when the raid ends his men walk down to it and it sails off. An occupied sea-raider camp has its ships moored
  offshore; they leave with the raiders (naval_sea_raids, naval_raider_camps).
- **AI fleets fighting (new):** sail within about 1.4 km of two AI fleets in battle: their ships close, grapple and the
  crews fight on deck (naval_ai_battles; the campaign still decides who wins).
- **Hauling ships (new):** hauling overland shows "Hauling ships" in the party speed tooltip; launching at a shore takes
  about an hour; losing a land fight while hauling damages the ships; "Drag marks" on the map show where a party hauled;
  light-ship AI parties far from their fleet haul overland to the water (naval_portage_*, naval_ai_portage).

## 7. Optional, at the end
- **Finer town ground:** set terrain_ring_town_level=12 and walk Epicrotea's market and gate bridge. If you see water
  through the ground, set it back to 0.
- **The 2x map (a separate world, built 2026-10-25):** put a file world_scene.txt containing cwe_naval_x2 in
  Modules\CalradiaWorldEngine and start a new game (delete the file to go back to the normal map). Calradia at twice
  the size, 104 km across: ride Seonon to Marunath (about twice the time), check the roads (1,633 km; 5 of 469 settlements have no road yet), rivers and
  bridges, flooded river meadows, farmland round villages, and that every town, castle and port you ride to lets you
  in. A campaign day is about 95 minutes. It has the countryside of the build before the next one (no undergrowth,
  Mediterranean woods or scanned rocks yet). The 1.5x map (cwe_naval_x15) is still there too.
- **Long sessions:** after an hour's ride new ground stays coarse (a known cap); tell me if anything else degrades.

## New in world build 43 (look for these)
- **Ground plates:** every town, castle, port and village has the native scene's own paving and dirt lying on the
  terrain near its centre. If the ground looks wrong anywhere, press Ctrl+Shift+G (plates off/on) and tell me where.
- **Far skylines:** from a hill 3-8 km off a town or castle, its own walls and towers instead of the blocky map model.
- **Farmland:** round every village its crop strips, orchard, beehives, a hunting hide at the forest edge and a wayside
  marker where its track meets the road.

- **Our own buildings (editor import 2026-10-25, deployed 18:15 after a measuring run placed them cleanly):** ride to a church, a
  monastery, the mill or a relay post: the editor-made version should be the same shape and crisper at a distance; walk
  into a wall and it stops you. Lead domes, Nord roofs, moss and ropes use the original game's nearest materials
  (assets_editor_meshes=0 shows the earlier versions).

## New in world build 44 (built 2026-10-26 09:03; look for these)
- **Undergrowth:** Battania's forest loop gets ferns, leaf litter and fallen branches between the trunks (the fallen
  logs are native's, already there, solid); bracken and tall weeds at field edges; birch and pine among the spruce.
- **Mediterranean woods:** round Diathma and on the Southern Empire's and Aserai coasts, olive and umbrella pine over dry
  scrub instead of spruce and beech. The pebbles ground is folded into plain soil (beaches, hollows, ford beds show
  soil; the ford stepping stones stay).
- **Nord ground:** the 31 Nord settlements' paving now has its own Nord mud, stone floors and forest ground.
- **Lakes and walls:** island towns' walkable strips no longer run over the lake; castles and ports whose outline
  doesn't sweep round their centre now join the land properly (walk out of every gate you visit).

## New in world build 44b (deployed 2026-10-26 10:47)
- **Ground balance:** the plain soil is back where native has it (build 44 had lost it in many regions).
- **Rivers that flow:** stand on a bank above a weir: the water runs downstream and foams white at the drop and in fast
  water (7,901 river surfaces flow, 5,320 with foam; river_flow; if it runs upstream, river_flow_flip_v=1 turns it
  round).
- **Crops through the year:** a village's wheat strips green in spring, gold in summer, stubble in autumn and winter
  (crop_calendar); umbrella pines line the southern Empire highways.
- **Breached walls in their own style:** a wall stretch broken by mangonels or the camp's bombardment falls into its
  own native broken twin (or its culture's), with a ramp men cross into the town (1,878 wall pieces have one;
  siege_wall_baked_breaches=0 goes back to the old probe).
- **Hideouts on native ground:** the 99 hideouts lie on their native scenes' own paving.

## New in world build 45 (deployed 2026-10-26 12:16)
- **Rivers and lakes back:** builds 44b and 44c had lost 7,901 of the 8,702 river and lake water surfaces (rivers
  showed dry beds); all 8,702 are back, now flowing (see 44b's rivers above).
- **Undergrowth density:** the Nord forests and biome_085's south get their native undergrowth back.

## Coming in build 46 (after the playtest unless it lands before 13:00)
- **Scanned rocks pilot:** photo-scanned rocks round Seonon's forest loop (451 in 113 clusters) and Epicrotea's dry
  hills (1,484 in 377); rock_pilot=0 hides them to compare with the original rocks.
- **No grass under water:** grass and trees no longer grow up through shallow town and lake water (seen at
  Epicrotea's water at dusk as "see-through ground").

## New with the 2026-10-26 code (deployed 10:22-11:58; loaded clean in test runs; the sky levers measured at under 1 ms)
- **Sky:** cloud shadows drifting over fields on a scattered or broken sky;
  wind that rises with storms; in a Battanian forest on a summer morning (07:00-08:00) facing the sun, strong light
  shafts between the trunks (cloud_shadows, weather_wind, sun_shafts_forest).

## Not built yet (coming after the playtest or in progress)
- Bigger cities (CITIES_1200.md): Epicrotea's lower town and suburbs (built after the town holds 60 fps), Diathma and
  its avenue, the other cultures (on the 2x map once you've tried it).
- The second editor import: two-handed and polearm swings, combat moves, churches, mosques and stave churches.
- Static terrain shadows following the sun (switched back to native after a crash; an engine job for later).
