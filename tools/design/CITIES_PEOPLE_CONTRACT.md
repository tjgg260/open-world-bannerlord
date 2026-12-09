# Cities of 1200: the people side's files (Towns/people lane)

What the world builder (S5) writes so the people, the houses and the triumph work in a city. All are tab-separated text files beside
the other `native_*_<world>.tsv` tables (Modules\CalradiaWorldEngine). A line starting with `#` is skipped. No file, or no rows for
a settlement: that settlement behaves exactly as today. Switches: `district_crowd`, `lower_town_houses`, `triumph` (all ON in the profile).

## 1. `native_districts_<world>.tsv`: the districts of a city (read by People/Districts)

```
settlement  district  kind  cx  cy  radius  [density  open_h  close_h]
```
- `kind`: lower_town, posad, medina, harbour, suburb, gardens, forum, camp or core (only informational).
- `cx cy radius`: the district as a disc, world coordinates in metres (the scene's x, y). Cover the district with a few discs if it is long.
- `density`: its weight in the crowd (default 1; a forum 2; gardens 0.3). `open_h`, `close_h`: the hours it is lively (default 7 and 19; a harbour
  5 to 21; a tavern street 11 to 3: wraps past midnight). Out of hours it keeps 15 % of its weight.
- What the rows do: (a) the discs join the settlement's **visit area** (SettlementPresence.Within), so walking into a district is being in the
  town; (b) **DistrictCrowd** keeps the tier's busy-hour budget (capital 250/200/150 by culture, regional 200, market 150; Khuzait and Battania
  less: People/Districts.Budget) in view within 150 m of the player, less the native cast already there, as strollers spawned out of sight in the
  districts (weighted by density and hours) and sent home beyond 200 m.

## 2. The block spots: `native_spots_<world>.tsv`, an optional tenth column

The spots table keeps its nine columns (settlement, x, y, z, facing x, facing y, ?, set, name). A block's cut spots (sp_npc_*, stalls, work
points, WorkPoints) go in as ordinary rows with the **district id** (as in the districts file) as a tenth column. The crowd, the avenue of
a triumph and the lamplighter all walk these spots, so every street needs some: one every 8-15 m along it, on the navmesh.

## 3. `native_house_doors_<world>.tsv`: houses in the lower town

```
settlement  location  x  y  z  fx  fy  fz
```
`location` is `house_2` or `house_3` (the native core's houses nobody enters; `house_1` stays in the core). The row moves that location's
door -- the passage point where the player enters, `x y z` its origin, `fx fy fz` the forward axis (the street side is the -forward
side), as the interiors table's `L` rows give them -- to the door of a house of the new blocks. The interior (the scene of the house) stays the
location's own. Epicrotea first: two houses of its lower town, one on the main street and one on a lane off it.

## 4. `native_triumph_<world>.tsv`: the avenue of a capital's triumph (optional)

```
settlement  index  x  y  z  kind  [half_width]
```
`kind`: gate (the first row: the Golden Gate the column enters by), way, forum, stand (a place with stands: spectators crowd), keep (the last row:
the keep's door). `half_width`: the avenue's half width in metres (Mese 12.5; main street 5), once. Without rows for a town the triumph takes
**any street of its spots**: the shortest way along the spots from the gate farthest from the keep's door to the door, so a town with a street of
spots has an avenue at once. The Empire's triumph is staged at Epicrotea (`town_EN1`) while Diathma (`town_EN2`) has no rows here
(`triumph_standin=1`); once Diathma's Mese rows exist, it is held there.

## 5. What the triumph does (Alive/Triumph.cs)
After a won field battle (80+ men against 50+ of another realm) or a taken town, the winning kingdom's capital holds one when the general (or
the army, or the player in it) enters it: next morning at 9:30, if the player is in the venue, heralds cry it from 6:00. Order of the column:
a cart with the standard and holy image, the clergy, the campaign's real prisoners (up to 8 kinds, 4 of each) under guard, 2-3 carts of spoils,
the notables, the ruler on horseback between bannermen, the general and his retinue, the troops in ranks of four. Pace 1 m/s. Spectators in
two rows along the avenue in a window 200 m ahead of the head, 35 m behind, cheering as it passes; decked with the town's banners. Bells at the
gate, every minute, and at the keep, where the thanksgiving is sung. Never more than `triumph_crowd_max` (400) live agents in all, marchers
about 40 %. The player watches, or (ruler, general, one of the army) takes his place and the army waits for him. The scribe of the player's hall
offers "Proclaim a triumph for our victory" while one is noted and not yet set.
