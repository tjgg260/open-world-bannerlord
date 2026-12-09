# Vision: Calradia is lived in (the Sargot slice)

Agreed by the user on 2026-11-21 ("yeah i agree your vision"). Request R-121.

## North star
Every stretch of road answers, without a menu: **whose land is this, what season is it, what happened here.**
Our unique offer: **KCD2's intimacy at Bannerlord's scale.** A muddy lane past a ploughman, and over the hill 2,000 men
besieging a castle you can ride up and watch. War moves through farmland you have walked; the village you passed on
Tuesday is a burnt shell on Friday.

## Why the world feels empty and strange today
1. The land between places has no authorship: generic battle-scene ground, the same everywhere.
2. Weirdness breaks the spell: jagged water, the sideways inventory hero, empty castles, cliffs at seams, flat light.
3. We built systems faster than places: ~120 requests, no finished square kilometre.

## Five pillars
1. **Land with a story: rules, then hand.** Rule layer everywhere (field belts, pasture, managed woods, roads by rank,
   hedges, mills, crops by climate and ground: R-24, R-103, R-104). Hand layer: a hero spot every 300-500 m of road
   (wayside shrine, crossroads gallows, broken cart, charcoal burner, boundary stone, ford), native assets, placed by eye.
   Settlements keep their native look (mem:settlements-keep-native-look); we dress the half-kilometre round them.
2. **Light and air: the biggest lever.** Our own light baker (mem:lighting-own-baker), valley mist, road dust, chimney
   smoke, golden hour, truly dark nights.
3. **People with routines.** Fields at dawn, home at dusk, market-day carts, pilgrims, patrols, shepherds, messengers;
   density by distance to towns; populated castles (R-119); people remember you.
4. **Systems that make stories, shown in the world.** Hardship, feuds, faith and dissent, crime, enlisting, hunger and
   wounds (R-91, R-62, R-112, R-29, R-109). A system that only changes numbers in a screen does not ship.
5. **Your body as the interface.** First person, hands, no menu where a body could act (R-117/R-118); hunger, fatigue,
   dirt and clothing change how the world treats you (R-114).

## Production rules
1. **One vertical slice: Sargot and 3 km around it**, to KCD2 quality on every pillar. Nothing else is polished first.
2. **Art bible:** the user's KCD2 references (shared notes `kcd2_refs`), real 1100-1300 landscapes, and a "never" list:
   no grid edges, no floating props, no empty fields, no silence.
3. **Fun is measured:** time between interesting things on the R1 ride; target one every 60-90 s, read like frames.
4. **Zero-tolerance weirdness:** weirdness audit, the offline 3D preview (`tools/world/preview`) and the jaggedness gate
   on every build. Anything strange is a defect, not polish.
5. **Feature freeze outside the slice** (the user agreed): finish what is designed; new ideas go on the wishlist until
   the slice is done. Crash fixes and proven work continue.
6. **Then scale by region:** the rules plus a quick hand pass per region.

## Six-week plan
| Weeks | Goal | Delivers |
|---|---|---|
| 1-2 | Great water and light in the slice | smooth banks, rivers under banks, light baker on Sargot, mist and smoke |
| 3-4 | Land with a story | field belts, roads by kind, hedges and orchards, 10 hand hero spots on Sargot's roads |
| 5 | People | daily routines and traffic round Sargot, full castles |
| 6 | Sound and polish | soundscape, weirdness at zero, KCD2 side-by-side, the user's playtest, release |

## Superseded in pillar 1: the hand layer, not by hand (2026-11-22)
The user: "i dont want to have to hand design the world, i want you to organically design how the world would evolve and look based on a simulation". Pillar 1's "hand layer: a hero spot every 300-500 m, placed by eye" no longer applies. The simulation (R-122) makes the places, and R-125 gives them things to do. The other pillars stand.

## Superseded: the slice first, then regions (2026-11-22)
The user: "can you build everything according to the simulation - like build the whole world and then I will test it - i want the whole world fully built out". The whole world is built from the simulation (R-122) and the user tests it. The Sargot window is where each step is proven before the whole-map build. The quality bar and pillars stand; "feature freeze outside the slice" now means outside this work.
