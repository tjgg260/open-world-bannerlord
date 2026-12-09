# Evening life (D161, switch `evening_life`, 0; animation lane)

**The player moment:** at seven on a summer evening in Sargot, people walk home up the lanes and go in at their doors. Two
neighbours stop to talk before they part. By dark the square holds only the evening's few and the tavern's noise.
Pillar: people with routines.

**Why:** run 20261202_101623 (vc15, the 19 h ride) had 87% of the people seen standing idle, against 3% at 06 h.
- The visited settlement's native cast (SettlementPeople) was swapped for native's night list only at RoutineDirector's
  dusk refresh (DayPhase.Night: the sun below civil twilight, ~21 h in summer).
- So from the end of work until dark, the whole day cast stood at its spots.

**What it does** (`Alive/EveningLife.cs`; rules in `Alive/EveningRules.cs`, pure, xUnit `EveningRulesTests`):
- **Who goes home.** From 17 h, a share of the cast's common townsfolk and villagers goes home. It rises linearly to 75%
  by 20 h (`GoneShare`).
  - Out of the player's sight they go at once, up to 3 a second, as if they had gone earlier.
  - In sight, one every 4 s walks to the nearest house door and goes in (SettlementPeople.SendOff, the cast's own leaver walk).
- **Talks on the way.** One visible leaver in three first walks to a neighbour 3-25 m away, and the two talk for 20-40 s,
  taking turns every 7 s. They use native's act_talk_to_1-5, act_listen_1 and act_gossip_2. Then both go home. At most 3
  talks at once.
- **Workers off the fields.** The share is 0 by day and after dark: dark is native's night list, as before. When
  WorkLife.KnockedOff (R-140's hook) fires in the evening, one worker in three is taken and walks to his home spot, rather
  than fading in the field.
- **Who stays.** Guards, merchants, notables, tavern folk, beggars, and anyone a quest or scene holds: only the generic
  strollers (Occupation Townsfolk/Villager, not Claimed) go.
- **The SettlementPeople hooks:** CountCommonOutdoors, PickCommon, TakeForEvening, SendOff and EveningAway. A refresh clears
  the evening's away list.

**The idle count is kept honest** with `Alive/AliveBusy.cs`, which R-157's BoredomCount skips (faster-builds-2):
- Someone is busy only while a registered activity clip is actually playing on them, on channel 0 or 1, within its time.
- Poses (stand, idle, walk, sit-down, our act_cwe_idle) are refused (`EveningRules.PoseName`).

**Proof:**
- `play:evening` and `play:evening_off`: Sargot at 18-19 h, 3 minutes standing in the middle. They count those sent home
  (8 or more, 1 or more in sight), talks (1 or more), the idle share within 100 m (under 20%), and those left (1 or more),
  and take the shot `evening_square.png`.
- Then the 19 h R1 ride as a pair, idle under 20% with it on.

**Cost:**
- A 1 s tick; the cast walk is a dictionary pass, with no LINQ in the tick.
- Steady state allocates nothing; a talk's end makes one 2-element array.
- Memory: none to speak of.

**Cut, for later:** gathering at the well (needs the well's spot), doorstep suppers, children called in by a mother,
merchants carrying goods home, shutters (no native animated shutter).

Design notes and hooks: shared roadmap/EVENING_LIFE_DESIGN.md.
