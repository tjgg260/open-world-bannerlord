# The goal, and how we know it's met

User, 2026-11-01: "keep going until we have a fully open world (interiors of inns, lord halls and jails don't need to be
included) with visuals on par with vanilla but also lots to do in the world like KCD2 and realistic world behaviour from
the AI".

Each line below is either proven by a retained run or shot, or it's open. "Built" doesn't count. The user's playtest is
the final judge of looks and fun. Status lives here; details live in the lanes' own documents.

## Order of work (user, 2026-11-01)

"Maybe we should focus just on getting the world looking and working right, then move through our wishlist methodically."

**Stage 1, the world looks and works right. All effort goes here until the user has played it and agrees.**
- Looks: ground (grid decision, then per-place textures), lighting, seasons, far terrain, tree and rock collision, rivers
  (with the valleys sailing needs), roads and countryside, in one whole-map build, compared side by side with native.
- Works, after the looks (user, 2026-11-02: "I've seen a lot of them walking into stuff in the markets - solve this after
  you've done getting the world looking amazing"): townsfolk walk without bumping into stalls, walls and each other.
  Also: no crash or stall over 2 s on a whole-map ride, save and load, settlements reachable, a field fight played to the
  end, the campaign healthy to day 30, phase 1's open items.

**Stage 2, the wishlist, one item at a time, in the order below.** An item starts only after the last is proven in a run,
deployed and seen by the user. Its code stays off until then. What's already merged and off stays parked:
1. AI behaviour and armies on the march 2. Field battles 3. Things to do and tales 4. Vanilla parity: proof sweep, sieges,
realm 5. Emergent story 6. Sailing 7. Voices

Sections 1-6 still say what done means. This section says what comes first.

## 1. Fully open world

Every town, castle, village, port, road, forest and sea is reached on foot, on horse or by ship in one scene, with no
loading screen and no map screen to live in.

**Out of scope, by the user's decision:** walk-in interiors of inns, lord halls and jails. Those places still have to
work (hiring, talking to lords, prisons) through whatever is simplest: the existing pockets, or menus and conversations.
No further interior work unless it's what's blocking one of those.

- [ ] Ride the whole map in one session with no crash, stall over 2 s or walled-off settlement
- [ ] Every settlement's gate and streets are reachable by AI and player (navmesh gates pass today; needs a run)
- [ ] Sailing open: set sail, cross, land (off today; phase 6 of the parity audit)
- [ ] Rivers: user, 2026-11-01: "if on the campaign map a bit of river is sailable it should be sailable on ours". Every
      naval-valid river face joined to the sea is sailable, bridges included. The valleys go in the second whole-map build,
      but "I don't think big seaborne ships should be able to go deep inland": big hulls stop at the lower river, and
      shallow boats go on. Native has no such limit, so it's our own rule
- [ ] River battles: user, 2026-11-01: "if you can fight a river battle on campaign you should be able to fight a battle in
      the same place on ours". Rivers need the room
- [ ] Bridges: user, 2026-11-01: "lowered masts should be the approach - you don't want giant arches. I want the most
      realistic". Low medieval bridges; ships lower their masts to pass
- [ ] Campaign reaches day 30 with daily ticks healthy
- [ ] Save and load from anywhere (phase 1)

## 2. Visuals on par with vanilla

Judged side by side with native scenes, at the worst spot as well as the best.

- [ ] Ground: per-place textures across the map (S1, `tools/re/TERRAIN_PER_PLACE.md`)
- [ ] Lighting everywhere, re-baked when things are built (S2, `tools/design/LIGHTING_OWN_BAKER.md`). User, 2026-11-02, on
      sheet 3: "Yes to new lighting as base - it looks pretty good. Maybe we park lighting until playtesting"
- [ ] Seasons: all four, live, with trees and grass (S5, `tools/design/FLORA_ENTITY_STREAMING.md`)
- [ ] Far terrain: the ring back on without crashing the driver
- [ ] Trees and rocks collide within sight (`flora_bodies`)
- [ ] Holds at least 30 fps at the worst market, on the user's RTX 4070 Laptop

## 3. Lots to do, like KCD2

Large walkable forests, rivers with banks, fords, mills and bridges, quarries and work camps with people working, a clear
road and path hierarchy with signposts, scenery worth stopping for; and things to do along the way.

- [ ] The countryside features exist where the map says they should (S5)
- [ ] Each activity has been completed from start to finish in a run: hunting, fishing, herbs, odd jobs, notice boards,
      contests, bandit camps, travellers
- [ ] A player riding between two towns meets something to do at least every few minutes
- [ ] Every vanilla issue type completes

### The user's wishlist by place (2026-11-02, for Stage 2 item 3)

User's words, condensed. [B] = some code exists, off or never proven in a run (`THINGS_TO_DO_STATUS.md`); [N] = new.
- **Villages** ("I feel like villages aren't really alive enough"): buy land and buildings [N]; farm [N]; local tasks [B: odd
  jobs, work sites (scenery only)]; work the land for landowners [N]; hire people to work your land [N]; buy livestock [N];
  as lord, rent to tenants [N] and judge their quarrels [N]; an inn [B: 59 wilderness inns, none in villages] and maybe a
  church [N]; villages that grow and shrink [N].
- **Towns:** the user isn't sure yet; a pick-list is offered in chat.
- **Castles** ("should be more realistic... more things in them like in real life"): a training arena, a blacksmith, a
  chapel, a horse trader [N].
- **Roads:** camps beside them [B: camping is the player's own], crossroads and road signs [N], roadside shrines [B: 221
  places, found only within 15-40 m], carts [N], more trade along them [N], NPC parties using them more [B: march on roads,
  `AI_BEHAVIOUR_STATUS.md` row 1].
- **Forests:** where bandits live and hideouts are [B: 99 hideout spots], full of wildlife [B: `wildlife`], lords hunting
  [B: AI hunters], poaching [B: `wildlife_poaching`] and gamekeepers [N].

Interiors stay out of scope (section 1): a village inn or church is a building outside plus menus and conversations.

## 4. Realistic world behaviour from the AI

- [ ] Parties are physically in the world, walk real roads at real speeds, and catch you only if they really could
- [ ] Enemies fight in formations with a general and tactics, in field fights up to 1,000 a side
- [ ] Caravans reach markets, lords gather armies, bandits ambush, patrols patrol: seen happening, not only in the numbers
- [ ] People keep daily routines: fields by day, home at night, the market by day
- [ ] Sieges by AI are visible and joinable
- [ ] Morale, routing and retreat work on both sides
- [ ] Armies and parties move as medieval ones did (user, 2026-11-01): march by the day along roads and fords, with
      baggage, foragers and scouts, a real pace for the slowest man, camps at night, musters at assembly points, supply
      that limits how long they can stay out. Design in `tools/design/ARMY_MOVEMENT.md`. User, 2026-11-02: option B,
      "strictly realistic": halt at night, today's walking speeds
- [ ] People die of hunger and thirst (user, 2026-11-02): parties, garrisons, villages and towns, the player too if the
      campaign's death option allows. Reading in `WISHLIST_WORLD.md` section 7, D7

## 5. Full parity with every vanilla system

User, 2026-11-01: "Oh and full parity with all vanilla systems". The list is `tools/design/VANILLA_PARITY_AUDIT.md` and
its `parity_audit/` files: 367 rows, 378 menu options and 43 issue types. War Sails is included. The vanilla storyline,
tutorial and War Sails storyline stay out, as decided earlier (sandbox only); section 6 is our own instead.

- [ ] Every row PROVEN or NATIVE-RUNS, by a retained run. Today: 99 proven (mostly on old evidence), 44 native-runs, 86
      built but unproven, 45 partial, 41 off, 32 missing, 12 UI-only, 6 broken
- [ ] Phase 1 in the game (save, XP, status strip, quests, controller). Deployed 2026-11-01. Proven by runs: Esc save,
      F5, save and load, status strip, J, N and other keys by real press. Open: combat XP, party burden, map rings, quest
      giver tag, settlement menu key
- [ ] Phase 2 proof sweep: field battle to the end, economy, realm loop, sieges, hideouts, one of each quest
- [ ] Phases 3-6: field battles, sieges, realm and people, War Sails
- [ ] A system reached through an inn, hall or jail interior counts when it works by menu or conversation

## 6. An emergent story: you're a small part of the world

User, 2026-11-01: "We can create our own storyline and quests", then "I want the storyline to be dynamic and emergent
based on what happens in the world. New kingdoms, pretenders, claimants, rivals to the throne. Basically you're just a
small part in the world and what happens around you leads to quests". Design in `tools/design/WORLD_STORY.md`. This
replaces the fixed plots in `STORYLINE_DESIGN.md`; their ideas can return as things that happen when the world calls for
them.

- [ ] Over a long campaign with the player idle, new kingdoms rise, pretenders and claimants press claims, and rulers
      fall, with no script: a retained run shows it
- [ ] What happens reaches the player physically: news, people on the road, armies gathering, changed towns
- [ ] Quests arise from those events, and the player's part can change them without being the centre of them
- [ ] Two campaigns tell different stories, and each still makes sense when read back

## Rules

The standing constraints still hold: every feature behind a switch, engine patches stamp- and byte-checked, nothing on
the live module while the user plays, short focused test runs, one game at a time through the perf lane. Stop at 98 % of
weekly usage.
