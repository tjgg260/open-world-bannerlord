# Every road out of Sargot, measured (R-125, 2026-11-23, S5's run 7 as refreshed 01:21)

Made by `road_table.py` (tools/design/things_to_do) from S5's run 7 refreshed at 01:21 (land_places_window.tsv, land_trips_window.tsv, land_work_window.tsv) and rm89e1's roads. Offline; nothing has run in game.
The bar is judged on every road a player would take, R1 included (the relay, 23-11). A thin road is a question for the model (S5) or the traffic (army-movement-build), never a reason to change road.

**EW1_1 is outside the 6 December valley** (the valley is x 1046-5283, y 2115-7467 in window metres, run7/valley_map.png). It stays the ride that proves the events; it is not the ride the bar is judged on.

- Pace 8 m/s (a canter, the R1 bar's). Bar: one thing every 60-90 s, no gap over 150 s. At a gallop (12 m/s) every minute below is two thirds.
- *places*: what a rider sees within 60 m of the road. A lonely stretch is natural ground and boundary stones and gallows are cut from the valley, so they are not counted.
- *people*: those of my events who stand there on an average ride, if every building stood. A robbed man needs a real robbery and is not counted.
- *parties*: campaign parties met, from the run's own trips (src=campaign), if parties keep to the roads (army-movement-build's rule). Not in any gap (they move).
- *every s*: seconds a place, person or party, on average. *gap*: the longest stretch with no place within 60 m and nobody standing by the road.
- *passed*: settlements the road passes within 60 m of their edge (the one set out from is left out). *gap+sett*: the gap when one that is passed or plainly in view counts (village 250 m, castle or town 600 m of its edge; a straight line, no terrain check).
- *work gangs*: gangs of S5's within 150 m of the road at 08:00, 12:00 and 17:00 of Summer 2 and 4 (days 22 and 24; a new campaign opens on Summer 1), on average. *gap+work*: the gap when they count too.
- *w/o sett*: the same longest gap with places and work only, as S5 counts it (S5 gives a range over the hours; mine is the average): see the last part for R1, the one that does not agree.
- Every pass counts: a place or a gang a road goes by twice is met twice, at each of its passes (R1 is a loop and passes several twice).

| road from Sargot to | km | min | places | of them houses | farms | crosses | stretches | people | parties | every s | gap min | passed | gap+sett min | work gangs | gap+work min | w/o sett | thin: whose question |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| castle_village_V7_2 | 1.1 | 2.3 | 4 | 0 | 3 | 0 | 0 | 0.1 | 0.3 | 31 | 1.0 | 1 | 0.4 | 0.0 | 0.4 | 1.0 | - |
| village_V1_1 | 1.3 | 2.6 | 7 | 1 | 4 | 0 | 0 | 0.8 | 0.6 | 18 | 1.1 | 1 | 1.1 | 1.5 | 0.6 | 0.8 | - |
| castle_V1 | 1.7 | 3.6 | 6 | 1 | 4 | 0 | 0 | 0.8 | 0.8 | 28 | 2.0 | 1 | 1.1 | 2.5 | 0.6 | 1.1 | - |
| village_V1_2 | 1.7 | 3.6 | 6 | 1 | 4 | 0 | 0 | 0.8 | 0.7 | 29 | 2.0 | 1 | 1.1 | 3.0 | 0.6 | 1.1 | - |
| castle_V7 | 1.9 | 4.1 | 3 | 0 | 3 | 0 | 1 | 0.2 | 0.5 | 64 | 2.5 | 1 | 0.4 | 0.0 | 0.4 | 2.7 | - |
| castle_B1 | 2.5 | 5.2 | 2 | 0 | 0 | 2 | 1 | 0.3 | 0.5 | 110 | 2.8 | 2 | 2.4 | 3.5 | 1.8 | 2.1 | S5: too few places and people |
| castle_village_V7_1 | 2.9 | 6.0 | 17 | 0 | 15 | 0 | 2 | 1.6 | 0.7 | 19 | 3.5 | 2 | 0.4 | 1.5 | 0.4 | 3.6 | - |
| castle_village_V1_1 | 3.3 | 6.9 | 15 | 2 | 11 | 0 | 0 | 1.8 | 1.2 | 23 | 3.4 | 2 | 1.1 | 5.5 | 0.6 | 1.2 | - |
| village_V6_4 | 3.3 | 6.9 | 7 | 2 | 4 | 0 | 0 | 1.4 | 1.2 | 43 | 2.7 | 2 | 1.1 | 4.5 | 0.6 | 1.4 | - |
| village_B5_3 | 3.6 | 7.5 | 4 | 1 | 0 | 3 | 1 | 0.8 | 0.8 | 80 | 2.8 | 3 | 2.4 | 4.0 | 1.8 | 2.2 | - |
| castle_village_B1_2 | 3.7 | 7.8 | 2 | 0 | 0 | 2 | 1 | 0.3 | 0.8 | 150 | 2.8 | 3 | 2.4 | 4.5 | 1.8 | 2.2 | S5: too few places and people |
| town_V7 | 3.9 | 8.2 | 16 | 3 | 11 | 0 | 0 | 2.4 | 1.8 | 24 | 3.4 | 2 | 1.1 | 4.5 | 0.6 | 1.3 | - |
| town_V6 (OUTSIDE the 6 December valley) | 4.1 | 8.5 | 22 | 4 | 15 | 0 | 2 | 2.3 | 2.0 | 19 | 2.6 | 2 | 1.1 | 4.5 | 0.7 | 1.4 | - |
| village_V6_1 | 4.1 | 8.6 | 10 | 3 | 5 | 0 | 0 | 2.0 | 1.4 | 39 | 2.6 | 2 | 1.1 | 5.5 | 0.7 | 1.4 | - |
| village_V7_2 | 4.5 | 9.4 | 24 | 2 | 19 | 0 | 1 | 2.4 | 1.3 | 20 | 3.4 | 3 | 1.1 | 7.0 | 0.7 | 1.6 | - |
| village_V7_1 | 4.6 | 9.7 | 23 | 3 | 17 | 0 | 0 | 3.3 | 1.8 | 21 | 3.4 | 3 | 1.1 | 4.5 | 0.6 | 2.2 | - |
| castle_village_V8_1 | 4.7 | 9.8 | 25 | 1 | 22 | 0 | 5 | 2.6 | 1.0 | 20 | 3.5 | 2 | 1.4 | 2.5 | 1.4 | 3.6 | - |
| village_V6_2 | 4.8 | 10.0 | 26 | 3 | 19 | 0 | 0 | 3.5 | 1.5 | 19 | 2.6 | 2 | 1.1 | 6.0 | 0.8 | 1.3 | - |
| town_B5 (OUTSIDE the 6 December valley) | 6.1 | 12.7 | 27 | 5 | 16 | 3 | 4 | 3.8 | 2.8 | 23 | 2.8 | 4 | 2.4 | 4.0 | 1.8 | 2.2 | - |
| castle_B2 (OUTSIDE the 6 December valley) | 6.6 | 13.8 | 14 | 5 | 7 | 0 | 9 | 4.6 | 2.2 | 40 | 3.2 | 3 | 3.2 | 4.0 | 2.8 | 3.5 | S5: 2.8 min with nothing in view but land |
| town_EW1 (OUTSIDE the 6 December valley) | 7.3 | 15.2 | 13 | 7 | 5 | 0 | 11 | 5.7 | 2.9 | 42 | 3.2 | 2 | 3.2 | 5.0 | 2.8 | 3.5 | S5: 2.8 min with nothing in view but land |
| castle_village_V2_1 | 8.0 | 16.7 | 57 | 6 | 45 | 0 | 8 | 4.7 | 3.4 | 15 | 4.7 | 3 | 1.1 | 4.5 | 0.7 | 5.0 | - |
| village_EW1_1 (OUTSIDE the 6 December valley) | 9.1 | 18.9 | 17 | 9 | 7 | 0 | 12 | 6.6 | 4.1 | 41 | 3.3 | 3 | 3.2 | 6.5 | 2.8 | 3.5 | S5: 2.8 min with nothing in view but land |
| R1 (village_V6_2, village_V1_1, town_V1) (the frame line) | 10.1 | 21.0 | 27 | 3 | 19 | 0 | 0 | 5.0 | 3.1 | 36 | 2.6 | 3 | 1.1 | 6.0 | 0.8 | 1.9 | - |

## What it says

- **Inside the 6 December valley two roads are thin**: castle_B1 and castle_village_B1_2 have too few places and people (one thing every 110 and 150 s; their longest gaps with settlements and work are 1.8 minutes). Three roads that leave the valley (castle_B2, town_EW1, village_EW1_1) have 2.8 minutes of only land at the rim. Five of 24 in all, S5's question.
- **R1: 27 places, 5.0 people, 3.1 parties, one thing every 36 s.** Its longest gap is 2.6 minutes on places and people; 1.1 with settlements in view; 0.8 with work too. Places and work alone: 1.9 minutes.
- With places and people alone 19 of 24 roads are over 150 s (the count S5's run moves least); with settlements and work 3 are. Settlements and work do most of the work of a road; the run's own places alone do not.
- **Traffic:** 0.3 to 4.1 parties met on a ride (R1 3.1), if they keep to the roads: not what carries a road.

Not checked: whether parties keep to the roads; terrain between the road and a settlement; whether S5's kits and gangs stand by 6 December; a gang 150 m off is drawn, not met.

### Against S5's own count

R1, longest gap with places within 60 m of the line at any pass (and gangs within 150 m of their middle): S5 154 s with places only and 112 s with gangs too (summer day 2, at 08, 12 and 17 h; 12 passes of six gangs), mine 154 s and 113 s. The earlier difference (mine 305 and 119, theirs 238 to 305) was S5's single pass of each place and mine the same; both now count every pass.
