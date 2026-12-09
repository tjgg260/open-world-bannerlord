# Open World Bannerlord: the vision

Agreed by the user on 2026-10-22. This is the one page every session reads first. The plan that serves it is
tools/design/PLAN_LOOKS_FIDELITY_KCD2.md; the history is GAMEPLAY_PLAN.md.

## The game

**One sentence.** Bannerlord with War Sails, played entirely inside one seamless, living, three-dimensional Calradia:
no loading screens, no map screen to live in, every town, castle, village, port, road, forest and sea reached by
walking, riding or sailing, with the whole campaign running underneath you.

**You live in it as a person, not as a cursor.** You do things by going there: walk to the merchant, the notable, the
lord; through a real door into the tavern; up to the gate where a guard bars the way until you talk or pay. A menu
appears only for things that have no physical form. The model is Henry in Kingdom Come: travelling, working, fighting
and rising, rather than a general moving pieces.

**Travel is real.** No fast travel. Realistic horse speeds. Days, nights and seasons pass as you ride, and the sun
moves properly so you can navigate by it. The map is a crude traveller's sheet with no marker for you; you find your
way by roads, signposts, landmarks and asking people. Making camp at night, fatigue, foraging and getting caught in
the dark are part of it.

**It looks like Bannerlord's own hand-made scenes, everywhere.** Standing in a town or on a battlefield, it must be
identical to native or better: the same ground, props, light, atmosphere and detail, with the skyline kept. "True
fidelity" is the bar; "feels kinda crap" is the failure state. Nothing pops, flickers, floats or sinks.

**The countryside is Kingdom Come 2.** Large walkable forests, beautiful rivers with banks, fords, mills and bridges,
quarries, mines and work camps with people working, a clear road and path hierarchy with signposts, scenery worth
stopping for, and lots to do along the way: hunting deer, boar and wolves, fishing, herbs, odd jobs and notice boards,
travellers and roadside events, bandit camps as real places, tavern games, festivals. The world is alive: markets by
morning, taverns at night, gates shut after dark, villagers in the fields, war leaving its marks, weather and seasons
that matter. Cultures draw on Europe and the Near East.

**Battles happen where you stand.** Parties walk the land at their real size; a fight starts where you meet. About
two thousand men on the field seamlessly on the user's laptop, scaling to ten thousand on stronger machines. Physical
loot and captured horses, ambushes both ways, parley before battle, 360-degree strikes on the right stick, lasting
injuries, executions shown.

**Sieges at the real walls.** Camp, ram, ladders and towers at the town you rode up to, commanding your men, through
to the lord's hall and the town changing hands. Later: defending from inside, sallies, stealth, breach points you
choose, walls that break anywhere.

**The sea is real.** Ships afloat at every port, sailing, boarding and crews that fight, embarking from any shore,
river ships, portage, ferries, blockades.

**Kingdom and clan, all of it.** Every native campaign action reachable without leaving the world. News and
messengers that travel physically, heraldry instead of floating names, companions who talk, a far larger dialogue
tree.

## The standards

- **Steady 60 fps at the highest graphics settings** on the user's 32 GB Alienware laptop, riding, in towns and in
  normal battles. Native's own fps in the same town scene at those settings is measured once and is the honest
  ceiling.
- **Vanilla plus War Sails is the base.** Sandbox only, no story mode. Other mods' compatibility comes later.
- **Native assets first, our own where native has none:** animals, buildings and objects, made to look like they
  belong (user, 2026-10-22).
- **"If the engine doesn't allow it, edit the engine."** Harmony is fine for managed code. Engine patches are checked
  against the original bytes, switchable, and listed at start-up. In place where possible. A code cave (new machine
  code the engine jumps into) is allowed only when it lives in memory we allocate ourselves, never inside the
  engine's own code section, is stamp- and byte-checked, has a switch, is logged at start-up and is undone when the
  open world closes (user, 2026-10-22; this replaces the earlier "no caves or detours"). A missing load-bearing patch
  refuses to open the world, on screen, rather than crashing later.
- **A feature counts when the user has met it in play without a report**, not when a test passes. Every visual
  change is judged side by side with native's own scene at the same spot, camera and hour.

## How we work

- The user playtests in short sessions and reports; sessions fix in parallel; automated runs only for what eyes
  cannot judge (crash bisects, frame numbers, memory over a ride, the builder's gates).
- Depth before breadth: the first ten minutes right (looks, fidelity, the countryside), then the set pieces (sieges,
  the sea), then the wishlist. No new features and no wishlist merges while the first ten minutes are wrong.
- The user drives from the phone much of the time: progress lives on GitHub (push main after every merge), and the
  game must stay playable without Claude (main's build deployed in Modules\CalradiaWorldEngine).
- Work runs at full speed and stops at the weekly usage limit the user sets.
- Built for the user and their laptop first; a public release is a later question.

## Read next
1. tools/design/PLAN_LOOKS_FIDELITY_KCD2.md: the gap analysis, the fidelity strategy, the roadmap, the session split
   and the engine review.
2. tools/handoff/*.md: each lane's state. 3. The memory notes. 4. GAMEPLAY_PLAN.md for history and known issues.
