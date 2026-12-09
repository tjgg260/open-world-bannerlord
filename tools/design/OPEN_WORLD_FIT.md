# Open-world fit: every mod in the load order (generated)

Made by `tools/compat/open_world_fit.py` from the mods' code (ModScan: members, base types, Harmony targets), the
master manifest and MOD_MENUS.md. Step 1 of `roadmap/MODS_IN_OPEN_WORLD_PLAN_1206.md`. Scores: 0 broken, 1 runs but
invisible or a menu, 2 works in the world (covered by a built piece, not yet seen), 3 belongs (seen in a run).
Scores from code are a start; only a watching run (a run id or a picture) moves a mod to 3 or down.

**295 mods: score 0: 5, 1: 15, 2: 275, 3: 0.**

| Assumption | Mods |
|---|---|
| A1 parties move on the map | 61 |
| A2 settlement and encounter menus | 83 |
| A3 popups over the map | 107 |
| A4 fast-forward time | 90 |
| A5 missions in their own scenes | 88 |
| A6 map UI | 37 |
| A7 things placed on the map | 79 |
| A8 systems that are only numbers | 99 |
| A9 content only | 46 |

| What holds score-1 mods back | Mods |
|---|---|
| A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) | 8 |
| module id not read: unscanned | 5 |
| A5: our tournament fight never calls PrepareForMatch, so the blunt weapons are not given | 1 |
| A5: its duel opens its own scene | 1 |
| to PocketDuel) | 1 |
| A5: our practice fight misses its XP patch | 1 |

## QoL & UI (21)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Achievement Un(bloc)ker | 2 |  | code touches none of A1-A8 |
| Better Save and Load | 2 | A6,A7 | covered by built pieces (unproven) |
| Butter Equipped | 2 |  | code touches none of A1-A8 |
| Character Reload | 2 | A1,A2,A3,A4,A6,A8 | covered by built pieces (unproven) |
| Encyclopedia Extender Reforged | 2 |  | code touches none of A1-A8 |
| Equipment UI Helper | 2 |  | code touches none of A1-A8 |
| Find Hero | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| GameMaster (BLGM) | 2 | A1,A4,A6,A7,A8 | covered by built pieces (unproven) |
| Hotkeys | 2 | A2,A6 | covered by built pieces (unproven) |
| I Dont Care - Campaign Log Filter | 2 | A8 | covered by built pieces (unproven) |
| InventoryFilter | 2 |  | code touches none of A1-A8 |
| NPC Fixes Collection | 2 | A8 | covered by built pieces (unproven) |
| Performance Optimizer | 2 | A9 | content or data only (A9) |
| Performance Tweaks | 2 |  | code touches none of A1-A8 |
| Send Companion To Another Clan | 2 | A1,A3,A7 | covered by built pieces (unproven) |
| Show Companion Requirements for Issues | 2 |  | code touches none of A1-A8 |
| Small Talk | 2 | A2,A3,A4,A5,A8 | covered by built pieces (unproven) |
| Smart Item Culture Assigner | 2 | A9 | content or data only (A9) |
| Troop Sorting | 2 |  | code touches none of A1-A8 |
| Troops Drop All Weapons | 2 |  | code touches none of A1-A8 |
| Xorberax's Legacy Revived | 2 | A2,A3,A4,A5,A8 | covered by built pieces (unproven) |

## Armour & weapons content (18)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| OSA Integration for De Re Militari | 1 |  | module id not read: unscanned |
| Windwhistle's Collection | 1 |  | module id not read: unscanned |
| Ben's Ultimate Armory | 2 | A9 | content or data only (A9) |
| Better Native Armors | 2 |  | code touches none of A1-A8 |
| Champion's Relics | 2 | A1,A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| De Re Militari | 2 | A9 | content or data only (A9) |
| Expanded Bannerlord Armoury | 2 | A9 | content or data only (A9) |
| Hyarti weapon pack | 2 | A9 | content or data only (A9) |
| Jarl's Grafted Armory | 2 | A9 | content or data only (A9) |
| Malfoy Collection | 2 | A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| Norman Armory - Reworked | 2 | A9 | content or data only (A9) |
| Open Source Armory (OSA/OSW/OSS) | 2 |  | code touches none of A1-A8 |
| Open Source Armory (OSA/OSW/OSS) | 2 |  | code touches none of A1-A8 |
| Open Source Armory (OSA/OSW/OSS) | 2 |  | code touches none of A1-A8 |
| Open Source Armory (OSA/OSW/OSS) | 2 | A9 | content or data only (A9) |
| Overhead Shieldwall (Testudo) | 2 | A9 | content or data only (A9) |
| Royal Crown | 2 | A9 | content or data only (A9) |
| Warlord Pack | 2 | A5,A6,A7 | covered by built pieces (unproven) |

## Character development (18)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Jack of All Trades | 0 | A1,A2,A3,A4,A5,A6,A7,A8 | needs a 1.5.7 port |
| Better Attributes | 2 | A8 | covered by built pieces (unproven) |
| Better Skills | 2 |  | code touches none of A1-A8 |
| Character Development Editor | 2 | A3,A6 | covered by built pieces (unproven) |
| Cultured Start Reloaded | 2 | A9 | content or data only (A9) |
| Detailed Character Creation | 2 | A9 | content or data only (A9) |
| Education | 2 | A1,A2,A3,A4,A6,A8 | covered by built pieces (unproven) |
| Healing On Kill Based On Medicine | 2 | A3,A4,A5 | covered by built pieces (unproven) |
| Heroes Evolve | 2 | A3,A4,A7,A8 | covered by built pieces (unproven) |
| Leveling Rebalance | 2 | A9 | content or data only (A9) |
| Limitless | 2 | A3,A5 | covered by built pieces (unproven) |
| Proven Steel | 2 | A1,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| Show Skill Limit | 2 |  | code touches none of A1-A8 |
| Take Both Perks (RELOADED) | 2 | A4 | covered by built pieces (unproven) |
| The Original Player Switcher | 2 | A2 | covered by built pieces (unproven) |
| Traits and Wanderer Cultures Have Effects | 2 | A1,A7 | covered by built pieces (unproven) |
| Traits of Calradia | 2 | A1,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| True Limits | 2 |  | code touches none of A1-A8 |

## Combat model (15)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Blunt Arena Weapons (RBM sub-mod) | 1 | A5 | A5: our tournament fight never calls PrepareForMatch, so the blunt weapons are not given |
| AI Kick N Bash | 2 | A5 | covered by built pieces (unproven) |
| Better Bows | 2 | A9 | content or data only (A9) |
| Better Pikes (RBM sub-mod) | 2 | A5 | covered by built pieces (unproven) |
| No More Stuck Projectiles Redux | 2 |  | code touches none of A1-A8 |
| Realistic Battle Mod (RBM) | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Realistic Battle Mod (RBM) | 2 | A9 | content or data only (A9) |
| Realistic Combat Adjustments | 2 |  | code touches none of A1-A8 |
| Shields - They Block Things | 2 |  | code touches none of A1-A8 |
| Smart RBM Patch | 2 | A9 | content or data only (A9) |
| Spear Rework Reforged | 2 | A9 | content or data only (A9) |
| Troops Prefer Spears | 2 | A5,A7 | covered by built pieces (unproven) |
| Unblockable Thrust | 2 |  | code touches none of A1-A8 |
| Useful Alternative Attacks | 2 |  | code touches none of A1-A8 |
| Vanilla AI Sieges for RBM | 2 |  | code touches none of A1-A8 |

## Clans & lords (14)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Clan Control | 2 | A1,A2,A3,A4,A6,A8 | covered by built pieces (unproven) |
| Clan Manager | 2 | A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Extra Clans | 2 | A9 | content or data only (A9) |
| FeastMod (feasts) | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Fighting Together Relationship | 2 | A7 | covered by built pieces (unproven) |
| Houses of Calradia - Updated | 2 | A9 | content or data only (A9) |
| Interesting Clans | 2 | A9 | content or data only (A9) |
| Keep Own Fief | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| Mercenary With Fief | 2 | A3,A8 | covered by built pieces (unproven) |
| More clans and mercs (Warsails) | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Nemesis | 2 | A3,A5 | covered by built pieces (unproven) |
| True Relations | 2 | A7,A8 | covered by built pieces (unproven) |
| Vassal Barons | 2 | A3,A5,A8 | covered by built pieces (unproven) |
| Words Have Consequences | 2 | A2,A4,A5,A7,A8 | covered by built pieces (unproven) |

## Diplomacy & kingdoms (13)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Fourberie 1.4.5.1 (core) | 0 | A1,A2,A3,A4,A5,A6,A7,A8 | needs a 1.5.7 port |
| Allegiance Overhaul | 2 | A3,A4,A7,A8 | covered by built pieces (unproven) |
| Bellum Civile 1.5.5 (core; the user installed it 12-06) | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Cultural Kingdoms | 2 | A9 | content or data only (A9) |
| Destroy Kingdom (Annexation) | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| Diplomacy | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Diplomacy War Sails patch (installed) | 2 |  | code touches none of A1-A8 |
| Dynasty and Intrigue | 2 | A2,A3,A4,A8 | covered by built pieces (unproven) |
| Hold Court | 2 |  | code touches none of A1-A8 |
| Kingdom Destruction | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| Kingdom Politics Expanded | 2 | A3,A7,A8 | covered by built pieces (unproven) |
| Machination | 2 | A9 | content or data only (A9) |
| Titles | 2 | A4,A6,A8 | covered by built pieces (unproven) |

## Family & children (13)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Arrange Marriage Rework | 2 | A2,A3,A8 | covered by built pieces (unproven) |
| BE - Children Expanded | 2 | A2 | covered by built pieces (unproven) |
| Better Marriage | 2 |  | code touches none of A1-A8 |
| Children Grow Faster Redux | 2 | A4 | covered by built pieces (unproven) |
| Custom Family | 2 | A1,A3,A4,A6,A7 | covered by built pieces (unproven) |
| Family Control (Pregnancy) | 2 | A1,A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| Family Tree Reforged | 2 |  | code touches none of A1-A8 |
| Healthy Relationships | 2 | A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Illegitimate Children AI Aware | 2 | A9 | content or data only (A9) |
| Romance | 2 |  | code touches none of A1-A8 |
| They Married (Your Companions) | 2 | A1,A3,A4,A7,A8 | covered by built pieces (unproven) |
| TrueBloodlines | 2 |  | code touches none of A1-A8 |
| Women in Calradia | 2 | A2,A3,A4,A7 | covered by built pieces (unproven) |

## Economy (12)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Workshops Advanced | 0 | A2,A3,A8 | needs a 1.5.7 port |
| Agriculture Estate Updated | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Alert on High Selling Price | 2 |  | code touches none of A1-A8 |
| Bannerlord AutoTrader | 2 | A2 | covered by built pieces (unproven) |
| BannerLord Banks | 2 | A2,A3,A8 | covered by built pieces (unproven) |
| Bannerlord Living Economy | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Guilds of Calradia | 2 | A9 | content or data only (A9) |
| Improved Economy For AI Lords | 2 | A4,A5 | covered by built pieces (unproven) |
| Simple Bank | 2 | A1,A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| True Army Costs | 2 |  | code touches none of A1-A8 |
| True Caravan Masters | 2 | A1,A3,A4,A8 | covered by built pieces (unproven) |
| Workshop Giveaway | 2 |  | code touches none of A1-A8 |

## Battle AI (11)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Art of War | 2 |  | code touches none of A1-A8 |
| Auto Battle Formation | 2 | A5 | covered by built pieces (unproven) |
| Battle Order Tweaks | 2 |  | code touches none of A1-A8 |
| Brutal War AI Military Overhaul | 2 | A1,A4,A7,A8 | covered by built pieces (unproven) |
| Cavalry Charge AI | 2 | A5 | covered by built pieces (unproven) |
| Formation Filter | 2 | A5 | covered by built pieces (unproven) |
| Knocked Down Heroes Influences Troops | 2 | A3,A5 | covered by built pieces (unproven) |
| Realistic Morale System | 2 | A3,A5 | covered by built pieces (unproven) |
| Save Battle Formation | 2 |  | code touches none of A1-A8 |
| Smarter AI Horse Archers | 2 | A5 | covered by built pieces (unproven) |
| Unit Spawn Prioritization For AI | 2 |  | code touches none of A1-A8 |

## Companions (11)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Auto Equip Companions | 2 |  | code touches none of A1-A8 |
| BE - Companion Expanded | 2 | A3,A4,A7 | covered by built pieces (unproven) |
| Bodyguards - Companion Escort Overhaul | 2 | A4,A5,A8 | covered by built pieces (unproven) |
| Companion Recruiter | 2 | A1,A2,A3,A4 | covered by built pieces (unproven) |
| Culture Locked Wanderers | 2 | A9 | content or data only (A9) |
| Dress The Wanderer | 2 |  | code touches none of A1-A8 |
| Equip Best Item | 2 | A3 | covered by built pieces (unproven) |
| Nobles and Wanderers In AI Parties | 2 | A2,A3,A4,A7 | covered by built pieces (unproven) |
| Transfer Companions | 2 |  | code touches none of A1-A8 |
| Universal Auto Equipment | 2 | A4 | covered by built pieces (unproven) |
| Useful Companions | 2 | A1,A2,A4,A5,A7,A8 | covered by built pieces (unproven) |

## Core libraries (10)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Better Core | 2 |  | code touches none of A1-A8 |
| Better Exception Window | 2 | A1,A3,A4,A5,A7 | covered by built pieces (unproven) |
| ButterLib | 2 |  | code touches none of A1-A8 |
| Harmony | 2 |  | code touches none of A1-A8 |
| Mercenary Warfare base (installed; Mercenary Warfare WS needs it) | 2 | A9 | content or data only (A9) |
| Mod Configuration Menu (MCM) | 2 | A3,A5 | covered by built pieces (unproven) |
| True Controller (installed; the True* mods need it) | 2 |  | code touches none of A1-A8 |
| UIExtenderEx | 2 |  | code touches none of A1-A8 |
| Universal Patch | 2 | A9 | content or data only (A9) |
| Unlimited MC (installed; Mercenary Warfare WS needs it) | 2 |  | code touches none of A1-A8 |

## Player career (10)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Improved Hire Mercenaries | 1 | A1,A2,A7 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| Retinues | 1 | A1,A2,A3,A4,A5,A7 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| Free Company - Mercenary Overhaul | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Happy's Improved Mercenaries | 2 | A1,A2,A3,A4,A8 | covered by built pieces (unproven) |
| Immersive Recruit Commoners | 2 | A2,A3,A4,A5,A8 | covered by built pieces (unproven) |
| Mercenary Warfare (Warsails) | 2 | A9 | content or data only (A9) |
| Promoted | 2 | A3,A5,A7,A8 | covered by built pieces (unproven) |
| Re-Distinguished Service | 2 | A3,A5,A7,A8 | covered by built pieces (unproven) |
| Realistic Military - Coin and Contract | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Serve as Soldier 1.5.7.6 | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |

## Bandits & minor factions (10)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| TakeHideouts | 0 | A1,A2,A3,A4,A5,A6,A7,A8 | needs a 1.5.7 port |
| Better Bandits Plus | 1 | A1,A2,A3,A4,A5,A6,A7,A8 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| PeasantRevenge | 1 | A1,A2,A3,A4,A7,A8 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| Calradia at War (core) | 2 | A9 | content or data only (A9) |
| Custom Spawns (core) | 2 | A1,A2,A3,A4,A6,A7,A8 | covered by built pieces (unproven) |
| Deserters | 2 | A1,A3,A4,A7 | covered by built pieces (unproven) |
| Hideout Plus | 2 | A1,A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| ISKL Bandits Expanded | 2 | A9 | content or data only (A9) |
| Kill Bandits Raise Relations | 2 | A2,A7,A8 | covered by built pieces (unproven) |
| Vanilla Minor Factions | 2 | A9 | content or data only (A9) |

## Banners & heraldry (9)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Banner Color Persistence + BannerPaste | 2 | A9 | content or data only (A9) |
| Banner Fix | 2 | A5 | covered by built pieces (unproven) |
| BannerCraft (Updated) | 2 | A3,A8 | covered by built pieces (unproven) |
| Carrier - Banners and Torches | 2 | A2,A3,A5,A7,A8 | covered by built pieces (unproven) |
| Heraldry Studio | 2 | A3 | covered by built pieces (unproven) |
| Historical Banner Icons | 2 | A9 | content or data only (A9) |
| Raise your Banner | 2 | A5 | covered by built pieces (unproven) |
| Raise your Torch | 2 | A5 | covered by built pieces (unproven) |
| WarsailsBannerSails | 2 |  | code touches none of A1-A8 |

## Troop trees (9)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Enhanced Troops Reforged | 1 |  | module id not read: unscanned |
| Troop Training Expanded | 1 | A2,A3,A5 | A5: our practice fight misses its XP patch |
| TroopTree Forge | 1 |  | module id not read: unscanned |
| Adonnay's Troop Changer (ATC) | 2 | A4,A8 | covered by built pieces (unproven) |
| Bandit Variety | 2 | A9 | content or data only (A9) |
| Convert Your Troops | 2 | A2,A3 | covered by built pieces (unproven) |
| Dynamic Troop Equipment System | 2 | A1,A2,A3,A4,A5,A7 | covered by built pieces (unproven) |
| Recruitable Minor Faction Troops | 2 | A8 | covered by built pieces (unproven) |
| Special Troops Plus | 2 | A9 | content or data only (A9) |

## Prisoners & executions (9)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Just Give Up Man (Surrender) | 1 | A1,A2,A3,A4,A5,A7,A8 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| AI Executioner | 2 | A3,A8 | covered by built pieces (unproven) |
| Horses Die | 2 |  | code touches none of A1-A8 |
| Imprison Everyone | 2 | A8 | covered by built pieces (unproven) |
| More Prisoner Interactions - Reloaded | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Perfect Executioner | 2 | A1,A2,A3,A4,A7,A8 | covered by built pieces (unproven) |
| Player Execution | 2 |  | code touches none of A1-A8 |
| Realistic Prisoner | 2 |  | code touches none of A1-A8 |
| Surrender Tweaks | 2 | A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |

## Party & army AI (8)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Dynamic Party Size | 2 | A1,A4,A7,A8 | covered by built pieces (unproven) |
| Living Armies | 2 | A2,A3,A7,A8 | covered by built pieces (unproven) |
| Living Wanderers - AI Overhaul | 2 | A1,A2,A3,A4,A6,A7,A8 | covered by built pieces (unproven) |
| More Raiding | 2 | A2,A3,A5 | covered by built pieces (unproven) |
| Party AI Controls Reforged | 2 | A1,A3,A4,A6,A7,A8 | covered by built pieces (unproven) |
| Party Size Reunited | 2 | A1,A8 | covered by built pieces (unproven) |
| Supply Lines | 2 |  | code touches none of A1-A8 |
| True Armies of Calradia | 2 | A9 | content or data only (A9) |

## Naval (War Sails) (8)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Flibusterie | 0 | A1,A2,A3,A4,A5,A6,A7,A8 | needs a 1.5.7 port |
| Capture Enemy Ships on Victory | 2 | A2 | covered by built pieces (unproven) |
| Naval DLC Balance Fix | 2 |  | code touches none of A1-A8 |
| Overfleet | 2 |  | code touches none of A1-A8 |
| Ship Cargo | 2 | A2 | covered by built pieces (unproven) |
| Shipmaster Skill Reworked | 2 | A7 | covered by built pieces (unproven) |
| Simple Naval Improvements | 2 | A1,A3,A4,A8 | covered by built pieces (unproven) |
| Unlock Ship Upgrade | 2 |  | code touches none of A1-A8 |

## Tournaments & arena (8)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Molochs Duels Updated | 1 | A2,A3,A4,A5,A6,A7 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md); A5: its duel opens its own scene (MissionState.OpenNew; to PocketDuel) |
| Balanced Tournament Armor | 2 | A5,A8 | covered by built pieces (unproven) |
| Better Tournament Rewards | 2 | A5,A8 | covered by built pieces (unproven) |
| Enhanced Tournaments | 2 | A2,A5,A7,A8 | covered by built pieces (unproven) |
| Lord Of Duels | 2 | A4,A5,A7 | covered by built pieces (unproven) |
| More Arena Events | 2 | A2,A3,A5 | covered by built pieces (unproven) |
| Tournament of Champions | 2 | A5 | covered by built pieces (unproven) |
| Tournaments XPanded | 2 | A2,A3,A5,A8 | covered by built pieces (unproven) |

## Character looks (7)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Beards Fix | 2 | A9 | content or data only (A9) |
| DLX Hair Layers | 2 | A9 | content or data only (A9) |
| Extra Complexion | 2 |  | code touches none of A1-A8 |
| Female Head Overhaul | 2 | A9 | content or data only (A9) |
| Hairstyles DLX Extra | 2 | A9 | content or data only (A9) |
| Helmet Hair Cover Tweaks Expanded | 2 | A9 | content or data only (A9) |
| Random Bodies | 2 | A5 | covered by built pieces (unproven) |

## Siege AI (7)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Epic Sieges | 2 |  | code touches none of A1-A8 |
| Shut the front door | 2 | A8 | covered by built pieces (unproven) |
| Siege AI Fix | 2 | A2,A5,A7 | covered by built pieces (unproven) |
| Siege Engines Extended | 2 | A9 | content or data only (A9) |
| Siege Loadout | 2 | A7 | covered by built pieces (unproven) |
| Siege Range Finder | 2 | A5 | covered by built pieces (unproven) |
| Smarter Siege AI Mod | 2 | A5 | covered by built pieces (unproven) |

## Battle QoL (7)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| All Heroes Are Visible In Battle | 2 | A5 | covered by built pieces (unproven) |
| Auto Resolve Rebalanced | 2 | A1,A7 | covered by built pieces (unproven) |
| BattleMiniMap | 2 | A3,A5 | covered by built pieces (unproven) |
| Enhanced Battle Test | 2 | A1,A2,A3,A5,A6,A7 | covered by built pieces (unproven) |
| Perfect Fire Arrows | 2 | A5 | covered by built pieces (unproven) |
| The Easy Horse Counter | 2 |  | code touches none of A1-A8 |
| War Cry, War Horn and Order Horn | 2 | A1,A2,A3,A4,A5,A8 | covered by built pieces (unproven) |

## Smithing (7)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Better Smithing Continued | 2 | A3 | covered by built pieces (unproven) |
| Crafting Piece Sorter | 2 |  | code touches none of A1-A8 |
| ForgeMaster - Smithing Expanded | 2 | A4 | covered by built pieces (unproven) |
| Master Smith | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| Smithing Essentials | 2 | A1,A2,A3,A4,A8 | covered by built pieces (unproven) |
| Visible Smithing Stamina | 2 | A2,A3,A4,A6 | covered by built pieces (unproven) |
| Working In The Armoury | 2 | A2,A4,A8 | covered by built pieces (unproven) |

## Quests & events (5)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Complete Quests To Gain Skills | 2 |  | code touches none of A1-A8 |
| Meaningful Quests | 2 | A8 | covered by built pieces (unproven) |
| Random Events | 2 | A3,A4,A8 | covered by built pieces (unproven) |
| Weekly Quests | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| World Events Announcer | 2 | A3,A4,A6 | covered by built pieces (unproven) |

## Settlement life (5)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| BE - Settlement Interactions | 2 | A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
| Garrison Do Something | 2 |  | code touches none of A1-A8 |
| Governors Handle Issues (Reloaded) | 2 | A9 | content or data only (A9) |
| Improved Garrisons | 2 | A1,A2,A3,A4,A6,A7,A8 | covered by built pieces (unproven) |
| Raise Relation With Town And Village | 2 | A2,A3,A8 | covered by built pieces (unproven) |

## AI behaviour (5)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| AI Influence 7.1.3 (core) | 2 |  | code touches none of A1-A8 |
| AI Personalities | 2 |  | code touches none of A1-A8 |
| AI Values Life | 2 | A2 | covered by built pieces (unproven) |
| Battle Shout (core) | 2 | A3,A5 | covered by built pieces (unproven) |
| Dynamic Party Leaders (core) | 2 | A2 | covered by built pieces (unproven) |

## Combat sounds/voices (4)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Bandit Voice Fix | 2 |  | code touches none of A1-A8 |
| Mordhau Voices in battle | 2 | A9 | content or data only (A9) |
| Realistic Battle Sounds | 2 | A5 | covered by built pieces (unproven) |
| Realistic Combat Sounds | 2 | A5 | covered by built pieces (unproven) |

## Settlement culture (4)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Settlements Change Culture | 1 | A2,A4,A8 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| Culture Diversity Mod | 2 | A2 | covered by built pieces (unproven) |
| DynaCulture | 2 |  | code touches none of A1-A8 |
| Settlement Culture Drift | 2 | A8 | covered by built pieces (unproven) |

## Combat gore/physics (3)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| BloodMod | 2 | A9 | content or data only (A9) |
| Delirium Body Physics | 2 | A5 | covered by built pieces (unproven) |
| DismembermentPlus | 2 | A5 | covered by built pieces (unproven) |

## Music (2)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Epic MusicLord | 1 |  | module id not read: unscanned |
| IWantMoreMusic + Medieval Music Pack | 2 |  | code touches none of A1-A8 |

## Battle reinforcements/size (2)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Dynamic Reinforcements | 2 | A1,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |
| Reinforcement System | 2 | A1,A2,A3,A5,A6,A7 | covered by built pieces (unproven) |

## Horses (2)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Better Horses | 2 | A5 | covered by built pieces (unproven) |
| Horses | 2 | A5 | covered by built pieces (unproven) |

## Map / world presentation (2)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Cutscenes Extended | 2 | A3 | covered by built pieces (unproven) |
| Scatter Around Expanded | 2 |  | code touches none of A1-A8 |

## Misc gameplay (2)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Bannerlord Plus | 1 | A1,A2,A3,A4,A5,A6,A7,A8 | A2: own menus not yet talk (MOD_MENUS_AS_TALK.md) |
| Magnum Opus | 2 | A1,A2,A3,A4,A6,A7,A8 | covered by built pieces (unproven) |

## Holsters/gear visuals (1)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Realistic Practical Holsters | 2 | A5 | covered by built pieces (unproven) |

## Animations (1)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Artems Lively Animations | 2 | A5 | covered by built pieces (unproven) |

## Religion (1)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Faiths of Calradia | 2 | A1,A2,A3,A4,A5,A7,A8 | covered by built pieces (unproven) |

## (no system) (1)

| Mod | Score | Assumptions | Why |
|---|---|---|---|
| Bellum to AII bridge 2.0.0 (core) | 2 | A1,A2,A3,A4,A5,A6,A7,A8 | covered by built pieces (unproven) |
