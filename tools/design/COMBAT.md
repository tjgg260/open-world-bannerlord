# Combat: native mechanics mapped, new mechanics, new animations

User request (2026-10-18): new fighting mechanics and animations. Phase 1 is this research and design; then the top
three managed-code mechanics are built behind switches with a play test (section 5).

Sources: the v1.5.5 decompile (`decomp155`: TaleWorlds.MountAndBlade, SandBox, CampaignSystem) plus TaleWorlds.Core,
TaleWorlds.MountAndBlade.View, TaleWorlds.InputSystem and NavalDLC decompiled for this work, and the game's
`ModuleData` action files. **Sure?** marks: *known* (read in the source or data), *inferred*, *verify* (needs a game
test).

---

## 1. Native combat, mapped

### 1.1 What the engine does and what managed code sees
Most of combat runs in native code: the attack and defend state machine, the collision of weapons with bodies and
shields, stuns, knockdowns, ragdolls, dismounts, swimming. Managed code gets three kinds of access.

1. **Inputs it can set.**
   - `Agent.MovementFlags` (`MovementControlFlag`: AttackLeft/Right/Up/Down, DefendLeft/Right/Up/Down, DefendAuto,
     DefendBlock, Action) and `Agent.EventControlFlags` (`EventControlFlag`: Dismount, Mount, Rear, Jump, Wield0-3,
     Sheath0/1, ToggleAlternativeWeapon, Walk, Run, Crouch, Stand, Kick, DoubleTapToDirection*). *Known.*
   - There is no dodge flag and no feint flag. Double-tap directions exist (they drive the stealth and naval moves).
2. **Numbers it can change.**
   - The agent's driven properties (`AgentDrivenProperties`, 98 floats; section 1.3).
   - The game models: `AgentStatCalculateModel` (stats), `AgentApplyDamageModel` (damage, crush-through, knock back /
     down, dismount, stun multipliers), `BattleMoraleModel`, `AgentDecideKilledOrUnconsciousModel`.
3. **Callbacks it receives.**
   - `MissionBehavior.OnAgentHit(affected, affector, weapon, blow, collision)`, `OnMeleeHit` (also blocked and parried
     hits, with `CombatCollisionResult`), `OnMissileHit`, `OnScoreHit`, `OnRegisterBlow` (after the blow is applied: a
     copy), `OnAgentRemoved`, `OnAgentMount/Dismount`, `OnItemPickup`, `OnAgentInteraction`.
   - `AgentComponent.OnAIInputSet(ref EventControlFlag, ref MovementControlFlag, ref Vec2)`: an AI agent's inputs,
     changeable, once `agent.SetHasOnAiInputSetCallback(true)`. *Known.* This is the hook for feints, stamina-gated AI
     attacks and forced shoves on AI.

**No managed hook cancels a blow before it lands.** `OnRegisterBlow` runs after the victim has it. To change a blow:
the damage model (damage to 0, the Decide* flags), or a Harmony prefix on `Agent.RegisterBlow(Blow, in
AttackCollisionData)` (a plain managed method; *verify* as a patch target).

### 1.2 The melee pipeline (Mission.cs)
1. Native calls `Mission.MeleeHitCallback(ref AttackCollisionData, attacker, victim, ...)`.
2. `MissionCombatMechanicsHelper.GetAttackCollisionResults` and `AgentApplyDamageModel.CalculateDamage` (IsDamageIgnored
   → amplifications → scaling → reductions → general modifiers).
3. `CreateMeleeBlow`: CrushThrough / NonTipThrust, then ShrugOff, then CanDismount (mounted victim) or KnockBack /
   KnockDown (on foot) or MakesRear (a mount).
4. `RegisterBlow` → `Agent.RegisterBlow` → `HandleBlow`: health, `Mission.OnAgentHit`, `Die` under 1 hp, then native
   `HandleBlowAux` (the stun and knock animations).
5. `DecideWeaponCollisionReaction` (bounce, stick, pass through), then `OnMeleeHit`.

Defence: native calls `GetDefendCollisionResults` (attacker and defender stun from managed parameters, crush-through,
**chamber blocks**). `CombatCollisionResult`: None, StrikeAgent, HitWorld, Blocked, Parried, ChamberBlocked. *Known.*

Missiles (`MissileHitCallback`), horse charges (`ChargeDamageCallback`: KnockBack / KnockDown by a dot product and
`MountChargeDamage`) and falls (`FallDamageCallback`) follow the same blow path.

`Blow` carries InflictedDamage, BaseMagnitude, Direction, SwingDirection, StrikeType, DamageType, VictimBodyPart, the
stun periods and `BlowFlag` (KnockBack 0x10, KnockDown 0x20, NoSound, CrushThrough, ShrugOff, MakesRear,
NonTipThrust, CanDismount). Shield breaks are `AttackCollisionData.IsShieldBroken`. Kicks and shield bashes are
"alternative attacks" (`IsAlternativeAttack`, `CalculateAlternativeAttackDamage`).

**Sneak attacks** (1.5.5's stealth): `SandboxAgentApplyDamageModel.CanWeaponDealSneakAttack` (a melee weapon or throwing
knife, a human non-player victim who is unalarmed but can be alarmed, or an attacker behind him) times
`GetSneakAttackMultiplier` (Roguery, ×2 with a dagger). There is no takedown animation: it is a damage multiplier.

### 1.3 Stats: driven properties and when they are refreshed
- Combat-relevant: SwingSpeedMultiplier, ThrustOrRangedReadySpeedMultiplier, HandlingMultiplier (weapon turn rate),
  ReloadSpeed, MissileSpeedMultiplier, WeaponInaccuracy and the accuracy-penalty family, ShieldBashStunDurationMultiplier,
  KickStunDurationMultiplier, MaxSpeedMultiplier, CombatMaxSpeedMultiplier, CrouchedSpeedMultiplier,
  TopSpeedReachDuration, ArmorEncumbrance, AttributeShield, MountSpeed, MountManeuver, MountChargeDamage,
  BipedalRangedReady/ReloadSpeedMultiplier, OffhandWeaponDefendSpeedMultiplier, and ~55 AI tuning values. *Known.*
- **Native refreshes stats only on events**: spawn, mount and dismount, weapon wield / drop / usage change, ammo,
  formation arrangement, captain change. There is no periodic refresh. `Agent.UpdateAgentProperties()` re-runs the model;
  `UpdateCustomDrivenProperties()` pushes values set by hand (overwritten at the next native refresh). *Known.*
- So a mechanic that changes stats over time **postfixes the model's `UpdateAgentStats`** (the runtime type: War Sails'
  `NavalAgentStatCalculateModel` wraps native's) and calls `UpdateAgentProperties()` when its own state crosses a step.
  This is how section 5 does it.
- Resistances are model methods too: `GetKnockBackResistance`, `GetKnockDownResistance(agent, StrikeType)`,
  `GetDismountResistance` (Athletics and Riding), `GetBreatheHoldMaxDuration`, `GetEnvironmentSpeedFactor` (rain ×0.9).

### 1.4 Morale
- Per agent: `CommonAIComponent.Morale` 0-100. Initial ~35 plus level, clamped 15-100. It recovers towards half of the
  initial value at 0.4 a second; under 0.01 the man panics (`Panic`, `Retreat`) if `CanPanic`. Extensions:
  `GetMorale`, `SetMorale`, `ChangeMorale`. *Known.*
- Events: `AgentMoraleInteractionLogic` hits up to 10 agents within 4 m, and their formation, when a man falls or
  flees. `BattleMoraleModel` weighs kills by weapon and perks.
- **Nothing native for flanking, rear attacks or charges.** The only directional logic is the sneak attack and
  `KillInfo.Backstabbed`.

### 1.5 Formations, shield walls, bracing, couching
- `ArrangementOrder`: Circle, Column, Line, Loose, Scatter, ShieldWall, Skein, Square. ShieldWall and Square cap running
  at 0.3, Circle 0.5, Line 0.8. `OnApply` calls `agent.EnforceShieldUsage(direction)`: the front rank holds shields
  low, the edges to the side. *Known.*
- Spear bracing is native "passive usage": `Agent.CanPerformBrace()` (no mount, no shield, a polearm with the brace
  usage), `IsDoingPassiveAttack`; LineFormation puts bracers in the front rank. The couched lance is the same passive
  usage on horseback. Damage: `CalculatePassiveAttackDamage`. *Known.*

### 1.6 Mounts
`MountAgent`, `RiderAgent`, `Agent.Mount(Agent)`. Setting `EventControlFlags |= Dismount` (or `Rear` on a horse) works.
Being knocked off is `BlowFlags.CanDismount`, decided by `DecideAgentDismountedByBlow` (resistance from Riding) and
performed natively. `DecideMountRearedByBlow` needs a long wide-grip weapon thrust at a horse moving faster than 5 m/s.
*Known.*

### 1.7 Knockdown, ragdoll, get-up
Native responses to `BlowFlags.KnockDown` / KnockBack. Managed: `StartRagdollAsCorpse` / `EndRagdollAsCorpse`,
`ApplyForceOnRagdoll(bone, force)`, `SetVelocityLimitsOnRagdoll`. There is no managed "fallen" state: detect it from the
current action (`act_strike_fall_back_back_rise` and kin) or the action type (StrikeKnockBack = 51). A synthetic blow
with the KnockDown flag knocks a man down (the drown-blow pattern). *Known / detection: verify.*

**Corpse dragging** (`CorpseDraggingMissionLogic`) is physics, not a paired animation: a spring on the corpse's ragdoll
bone towards the dragger's hand, on the fixed tick, with the dragger slowed and crouched. The only native two-agent
animation sync is `AnimationPoint.PairTick` (each of the pair plays its own loop when both are in place). There is no
attach-agent-to-agent call; paired moves are built from `SetActionChannel` on both, `SetCurrentActionProgress` /
`SetCurrentActionSpeed` to line frames up, `TeleportToPosition`, `SetLookAgent` and `SetIsAIPaused`.

### 1.8 Input
- Game keys (CombatHotKeyCategory): Attack 9 (LMB / RT), Defend 10 (RMB / LT), Action 13 (F / Y), Jump 14 (Space / A),
  Crouch 15 (Z / d-pad down), **Kick 16 (E / X)**, ToggleWeaponMode 17, EquipWeapon1-4, **DropWeapon 22 (G)**,
  Sheath 23, Zoom 24, LockTarget 26, ToggleWalk 30, Cheer 31. *Known.*
- `MissionMainAgentController.ControlTick` (in `OnPreMissionTick`) zeroes the main agent's flags each tick, ORs in any
  `IPlayerInputEffector.OnCollectPlayerEventControlFlags()` (add-only), then sets attack, defend, kick, jump, crouch and
  weapon switches from the keys. Holding attack and defend together is resolved by the engine into a shield bash
  (*inferred*). Kick is its own key and needs `KickClear()`.
- **Tick order matters**: `OnPreMissionTick` runs over behaviours in reverse list order. A logic in the mission's
  starting list ticks after the controller and can overwrite the flags; one added in `OnMissionBehaviorInitialize`
  (ours) is appended after the views and ticks before it, so its flags get zeroed. To change the player's inputs: a
  Harmony postfix on `MissionMainAgentController.OnPreMissionTick` (the robust way), the input effector (add only), or
  `AddOverrideControlsForFrame` (Walk, Run, Crouch, Stand).
- **New keys are HotKeys, not GameKeys**: every GameKey slot (0-115) is taken. A `GameKeyContext` subclass registered
  with `HotKeyManager.RegisterContext` (never `RegisterInitialContexts`: it clears the categories), its category added
  to `MissionScreen.SceneLayer.Input`, read with `Mission.InputManager.IsHotKeyPressed(id)`. Our map keys
  (`CweMapKeys`) do this already.
- Drop and pick up are native: `Agent.HandleDropWeapon`, `Agent.DropItem(slot)`, `SpawnedItemEntity.OnUse` →
  `Agent.OnItemPickup`. Deferred-safe forms through `Mission.AddTickAction`.

### 1.9 AI
Attack and block decisions are native; managed code tunes them through the driven AI properties, set by
`AgentStatCalculateModel.SetAiRelatedProperties` from the melee skill and the difficulty
(`CalculateAILevel = clamp(skill/300 × {0.1, 0.32, 0.96}, 0, 1)`): AIBlockOnDecideAbility, AIParryOnDecideAbility,
**AiTryChamberAttackOnDecide** (native AI chamber-blocks), **AiKick** (native AI kicks), AiRandomizedDefendDirectionChance,
AIAttackOnDecideChance, AIAttackOnParryChance, AiShooterError, UseRealisticBlocking. Behaviour weights:
`agent.SetAIBehaviorValues(AISimpleBehaviorKind, ...)`; `EnforceShieldUsage`; `SetIsAIPaused`. *Known.*

### 1.10 Water and ships (War Sails)
- `Agent.MovementMode`: Land 1, WaterSurface 2, WaterDiving 3; `IsInWater()`, `IsOnLand()`. *Known.*
- `AgentNavalComponent`: **in water a man sheathes both hands and loses CanAttack and CanDefend**; back on land he gets
  them again. Drowning: breath `GetBreatheHoldMaxDuration × 0.5-1.5` (the player ×2), checked every 5 s, then
  `RegisterDrownBlow` (10 damage a check). AI drowns even at the surface; the player only when diving. Troops in water
  die, heroes are knocked out (`DefaultNavalMissionLogic` as `IAgentStateDecider`). *Known.*
- Boarding: grapples and plank bridges (`ShipAttachmentMachine` states), the plank's navmesh; the fight on deck is
  ordinary melee on the ship's navmesh. AI abandons a sinking ship and swims to shore or to a climb-back point
  (`StandingPointWithSwimmingLimit`). *Known.*

### 1.11 Action codes and animation data
**How the files fit** (`Modules/Native/ModuleData`; SandBox and NavalDLC add none):
- `action_types.xml` (5168 actions): names, with an optional type (the 54 `Agent.ActionCodeType` values), usage
  direction and action stage. No flags.
- `action_sets.xml`: action → clip per set. `as_human_warrior` (human_skeleton) holds 4700; every other human set
  inherits from it (`as_human_hideout_bandit` = warrior + 255 extra, overriding 9 sit actions).
- **Clip flags, priority, blend times and continue-to chains are in the binary packages** (`animations.tpac`,
  `animation_clips.tpac`, War Sails' `animations_naval.tpac`). They are readable at runtime:
  `MBActionSet.GetActionAnimationFlags`, `GetActionAnimationContinueToAction`, `GetActionAnimationDuration`,
  `CheckActionAnimationClipExists`.
- `movement_sets.xml` / `full_movement_sets.xml`: per weapon usage, six modes (walking, running, crouch walking, crouch
  running, swimming, diving) and a `drag` set. **No injured, limp or wounded set.**
- `monster_usage_sets.xml` ("human"): hit reactions by stance × direction × body part × impact (1-3: `act_strike*`,
  4: `act_strike_knock_back_*`, 5: `act_rider_only_fall_*`, no part: `act_strike_fall_*_back_rise`), deaths by type
  (arrow, collision, knock-back, ladder, swim), the ladder climb, the swim strike.
- `item_usage_sets.xml`: per weapon usage, the attack ready / release / quick release / blocked / stuck actions with
  combo variants, the defends and parries, the kicks and bashes (`kick_usages`), guards, the alternate grip.
- `taunt_usage_sets.xml`: `taunt_01`..`taunt_32` through `TauntUsageManager` (initialised in SandBox too).
- Priorities (the low byte of `AnimFlags`): continue 1, crouch / jump 2, attack 10, defend 14, parry / blocked 15, kick
  33, reload 60, mount 64, equip 70, rear 74, **struck 80**, fall from horse 81, **die 95**. `SetActionChannel` fails
  against a higher priority unless `ignorePriority`. Channel 0 is the whole / lower body (strikes, falls, staggers),
  channel 1 the upper body (attacks, defends, cheers).

**What exists on the warrior skeleton** (most are picked by the engine from the data, not named in code):
| Category | Actions | Reached by |
|---|---|---|
| attacks, blocks, parries | ~900 ready / release / blocked / stuck, 640 defends (336 parries), guards | the engine (item usage) |
| kicks | `act_kick_right_leg`, `_left_leg`, `_hit`, `_hit_agent`, `_continue_step_back` | item usage |
| bashes | `act_shield_bash`, `act_hand_shield_bash`, `act_1h_bash`, `act_2h_bash`, `act_staff_bash` | item usage |
| feints, chambers | **no clips** (a chamber is an engine rule on a normal attack) | engine |
| staggers | `act_stagger_{forward,backward,left,right}` (+ `_2`, `_3`, `_3_continue_stand`) | War Sails' ship collisions, by hand on channel 0 |
| knock-backs | `act_strike_knock_back_{head,chest,abdomen}_{dir}` (24) | monster usage |
| knock-down and get up | `act_strike_fall_{dir}[_heavy]_back_rise` (+ `_alt`, `_continue`) | monster usage; StoryMode's training field plays one by hand (it works) |
| falls, unhorsing | `act_fall_*` (91), `act_rider_only_fall_*` + get-ups | monster usage |
| deaths | 150 (arrow, fire, ladder, collision, swim, rider) | monster usage, ragdoll |
| ladders, nets | `act_climb_ladder`, `act_strike_ladder`, `act_climb_net*` | data / code |
| swim, dive | `act_swim_*`, `act_dive_*`, `act_strike_swim`, `act_death_swim_1/2` | movement sets |
| crouch, drag | 557 `act_crouch_*`, `act_crouch_walk_*_drag` | movement sets, `SetDraggingMode` |
| cheers, commands, taunts | `act_cheer_1..4`, `act_command*`, `act_taunt_01..32` | code, `TauntUsageManager` |
| **missing** | dodge, roll, dash, grapple, push, shove, grab, punch, choke, limp, injured walk, crawl | -- |

**Present but never used by the sandbox** (candidates):
- **Surrender:** `act_taunt_26` (surrender), `act_taunt_27` (surrender with a two-hander), `act_taunt_28` (surrender b);
  `act_taunt_21` (scared), `act_taunt_01` (afraid), `act_taunt_20` (respect), `act_taunt_02` (bow). In the warrior set.
- **Kneel and execution:** `act_main_story_conspirator_kneel_down_1..3` (+ `_continue` loops),
  `act_cutscene_execution_prisoner_idle`, `act_cutscene_executioner_idle`, `act_cutscene_executioner_action` (cutscene
  scenes only).
- **Defeated, captive, dying:** `act_cutscene_enemy_kingdom_destroyed_fallen`, `act_cutscene_ship_sister_save_chained_*`,
  `act_prisoner_conversation_idle_1/2`, `act_conversation_threat_body`, `act_cutscene_main_hero_battle_death_01..14`
  (dying-on-the-field poses).
- **Wounded:** `act_damage_bent_over` (clip `anim_damage_while_operating`).
- **Heavy staggers and falls:** the `_3_continue_stand` staggers, the knock-back set, every `act_strike_fall_*` but one.
- **Hideout and villager sets only** (give a soldier `as_human_hideout_bandit` with `Agent.SetActionSet`: it keeps every
  warrior action): `act_dungeon_prisoner_*` (sit, lie, exhausted, stand up), `act_scared_reaction_1/2`,
  `act_scared_idle_1..3`, `act_sit_beggar_beg`, `act_bully` / `act_bullied`, `act_stealth_mission_guard_look_around_*`.

Before building on a clip, dump its flags and continue chain at runtime (`MBActionSet.GetActionAnimationFlags`,
`GetActionAnimationContinueToAction`): root motion on the falls, whether a taunt loops.

---

## 2. Mechanics we can add in managed code, with the animations that exist

Controls: keyboard / controller. "Hooks" names the native entry points.

### 2.1 Stamina and fatigue (BUILT: `combat_stamina`)
- **Design.** Each man has wind (100 + Athletics / 4). A swing or thrust costs 4 + 1.6 × the weapon's weight, a kick
  9, a blow stopped on your guard 4 + the blow's force (less on a shield, less for a parry, half for an arrow), holding a
  guard up 1.2 a second, running in a fight 4.5 a second. It comes back at 3 a second between blows and behind a guard,
  and after 1.2 s of easing off at 14 a second standing, 9 walking; less in heavy armour and (hook) less when the march
  has worn the party out.
- **Feel.** Under half: a touch slower. Under a quarter: slower swings, thrusts and handling (×0.85), slower feet
  (×0.88). Spent (under 5 %): ×0.72, worse aim, and **your guard breaks**: a blow blocked while spent crushes through.
  Fights get a rhythm: press, back off, breathe.
- **Controls.** None new. A bar above the health bar (bottom left), shown while you are short of breath.
- **AI.** Same rules. A tired AI man attacks half as eagerly (AIAttackOnDecideChance ×0.5) and waits for an opening.
- **Hooks.** Action stage sampling (`GetCurrentActionStage(1)`: AttackRelease starts a swing; the action type Kick),
  `OnMeleeHit` (Blocked, Parried, ChamberBlocked), the stat model postfix, `DecideCrushedThrough` postfix.
- **Survival tie-in.** `CombatMechanics.RegenMultiplier` (a delegate): WISHLIST_WORLD 7's `MarchFatigue` sets it so a
  worn-out army gets its wind back slower.

### 2.2 Injuries and limping (BUILT: `combat_injuries`)
- **Design.** A hit doing at least 6 % of a man's health wounds the part it struck: legs (severity += 1.6 × the share
  of health), arms and shoulders (×1.4), head and neck (a daze of 2-5 s, from 12 %). Under 30 % health everyone limps
  (at least a quarter's leg wound).
- **Feel.** A leg wound slows a man to as little as 40 % speed: he can't run down a fleeing enemy or outrun a rider.
  An arm wound slows swings, thrusts, handling, reloads and spoils the aim (WeaponInaccuracy up to ×2.5). A daze slows
  the hands and throws the aim for a moment. Messages for the player's own wounds; the HUD names them.
- **Animation.** No limp walk exists (1.11); the limp is the speed. A badly wounded man standing still can play
  `act_damage_bent_over` (unused, in the warrior set) on channel 0; a real limp needs a movement set (section 3).
- **AI.** Same rules: wounded men slow down; a badly hurt line breaks up naturally.
- **Hooks.** `OnAgentHit` (`blow.VictimBodyPart`, `InflictedDamage`), the stat model postfix.
- **Later.** Carry heroes' injuries into the campaign (an injury list with days to heal, the surgeon's skill); the hero's
  health already carries over natively.

### 2.3 Morale shock from flanking, rear attacks, charges and ambush (BUILT: `combat_morale_shock`)
- **Design.** A blow from behind (the attacker within 60° of straight behind) costs the man 7 morale, from the side 3, a
  cavalry charge's impact (a horse charge, or a rider moving over 5 m/s) 9. The men within 5 m (8 m for a charge) lose a
  third of it. A formation hit from behind five times in 8 s is **flanked**: every man loses 6 more (once in 20 s), and
  the player is told. An ambushed team (`CombatMechanics.Ambush(team)`) loses 15 at once and takes double shocks for 30 s.
- **Feel.** Hammer-and-anvil works: hold them in front, hit them from behind, and they break sooner. Your own line breaks
  if you let it be turned.
- **AI.** Native morale does the rest: recovery, panic at 0, the flight.
- **Hooks.** `OnAgentHit` (positions, `blow.Direction` for missiles, `IsHorseCharge`), `ChangeMorale`,
  `Mission.GetNearbyAllyAgents`, `Formation.ApplyActionOnEachUnit`.
- **Ambush wiring (later).** No battle in the world is an ambush yet; the scouts' run-ins and a future surprise-attack
  mechanic call `Ambush`.

### 2.4 Disarms, weapon drops and picking up
- **Design.** A heavy blow parried or blocked by a weak grip (low One-Handed / Two-Handed, an arm wound, spent stamina)
  can knock the weapon away: `Agent.DropItem(wielded slot)` through `Mission.AddTickAction(DropItem)`. Chamber blocks
  (native) disarm more often. Thrown weapons and arrows stuck in shields stay native.
- **Feel.** A disarmed man switches to his sidearm (native wields the next weapon) or picks his weapon up: the use key on
  the dropped weapon (native `SpawnedItemEntity`). Kick key on a downed or disarmed man: a kick (native).
- **Controls.** Drop weapon is native (G). Pick up is native (F on the item; controller Y).
- **AI.** AI picks up weapons natively when it has none (`HumanAIComponent` item pick-up). *Verify*: whether it does for
  melee weapons in the open world.
- **Hooks.** `OnMeleeHit` (Blocked / Parried / ChamberBlocked, the attacker's and defender's weapons and skills),
  `DropItem`. **Game test needed** (the drop's physics on our streamed ground and decks).

### 2.5 Grapples and shoves
- **Design.** A shove: the kick key while blocking with a shield, or kick at very close range, pushes the target back
  (a synthetic blow with BlowFlags.KnockBack and no damage) and costs stamina. A grapple: with no weapon in hand, the
  kick key at arm's length starts a short pair: both agents paused, a strike action on the victim (`act_stagger_*`) and
  a push on the attacker, ending in a knock-back or knock-down blow.
- **Animation.** Native has staggers (`act_stagger_*`, played by hand by War Sails), knock-backs, kicks and bashes; no
  grab, push or throw (1.11). A shove is a kick or bash with a knock-back blow and the victim's stagger played by hand.
  A believable grapple throw needs new animations (section 3).
- **Controls.** Kick (E / X) in context; no new key.
- **AI.** AI already kicks (AiKick); add a shove when an enemy shield is up and close, from `OnAIInputSet`.
- **Hooks.** `OnAIInputSet`, the player controller postfix (to read kick in context), synthetic blows, `SetActionChannel`.

### 2.6 Feints and chambers
- **Chambers are native** (ChamberBlocked, `AiTryChamberAttackOnDecide`): nothing to add but tuning and feedback (a
  sound and a short stun on the attacker, a "chamber" message).
- **Feints.** Native: switching attack to block during the windup is native behaviour (*inferred*), but there is no
  feint into another attack. Managed version: during AttackReady, pressing the opposite direction (mouse or right stick
  flick) clears the attack flag for one tick and sets the new direction (player controller postfix). It costs stamina
  (2.1), so it isn't spammable. The AI reads a feint as an attack (its block decision is native), so feints work on AI.
- **AI feints.** From `OnAIInputSet`, at high melee skill, rarely.
- **Game test needed** (whether the engine accepts a direction change mid-windup without a full release).

### 2.7 Shield walls and pike / spear walls with real bracing
- **Design.** In ShieldWall arrangement, a man with his shield up and a neighbour within 1.2 m on each side is
  **braced**: blows on his shield cost him half the stamina, knock-backs are shrugged off (`DecideAgentKnockedBackByBlow`
  postfix), and charges into the wall knock the horse back (`DecideMountRearedByBlow` / horse-charge knock-back on the
  rider). A pike wall: front-rank bracers (native passive usage) with Line or ShieldWall get a bigger passive-attack
  damage (`CalculatePassiveAttackDamage` postfix) and make horses rear.
- **Feel.** Walls hold until they are flanked (2.3) or tired (2.1). Cavalry fears pikes.
- **AI.** Formation-driven; native already enforces shield use in the wall.
- **Hooks.** `Formation.ArrangementOrder`, `EnforceShieldUsage`, the damage model's Decide* and passive-damage methods.

### 2.8 Dismounting and unhorsing
- **Design.** Native knocks riders off with CanDismount. Add: a polearm hook or a two-handed blow to a rider's arm or
  shoulder unhorses more readily (lower `GetDismountResistance` for those blows), a rider whose horse falls is knocked
  down, a spent rider (2.1) is easier to unhorse. A player key to dismount mid-charge is native (crouch while mounted).
- **Hooks.** `DecideAgentDismountedByBlow` / `GetDismountResistance` postfixes.

### 2.9 Finishing a downed enemy, taking prisoners on the field
- **Design.** A man knocked down (native) or at under 10 % health and fleeing can be **finished** (the attack key on
  him: a killing blow) or **spared**: the use key on a downed enemy makes him yield (he's taken out as Unconscious, so
  he becomes a prisoner after the battle, native's path). `IAgentStateDecider` (a mission behaviour) is native's hook to
  decide killed or knocked out; a "spare" mark makes him Unconscious.
- **Animation.** It exists, unused (1.11): surrender `act_taunt_26` / `27` / `28`, kneeling
  `act_main_story_conspirator_kneel_down_1..3` with their loops, the executioner pair
  `act_cutscene_execution_prisoner_idle` / `act_cutscene_executioner_action`. A yielding man plays the surrender, then
  the kneel loop; a knocked-down man gets up (`act_strike_fall_*_back_rise`) into the kneel. Finishing: the attack, or
  the executioner pair for a set-piece.
- **Controls.** Use (F / Y) on a downed enemy: spare. Attack: finish.
- **Hooks.** `IsThereAgentAction` / `OnAgentInteraction`, `IAgentStateDecider`, `Agent.Die` with KillInfo.

### 2.10 Fighting in water and on ships
- **Design.** Native disarms swimmers (War Sails). Add: wading (water at the knees to the waist: `Scene.GetWaterLevelAt
  Position` against the feet) slows feet and swings (stamina drain ×2), a man knocked into the water from a deck loses
  his shield, deck footing in a storm (the ship's roll) costs stamina. Rivers: fords are where battles bog down.
- **Hooks.** `IsInWater`, the water level, `AgentNavalComponent` (don't fight it: read it), the stat model postfix.
- **Game test needed** (water heights at fords, decks).

### 2.11 Executions or mercy after duels
- **Design.** A duel (arena, the Spy Party, lord duels) ends when one yields (health under 20 % with the yield key, or
  knocked out). The winner chooses: spare (relation up with the loser's kin, honour), let go, or execute (a killing blow
  on a yielded man: relation and honour down, `KillCharacterAction` for a hero). Native duels end on any removal and have
  no yield.
- **Hooks.** `ArenaDuelMissionController`-like flow (our `PocketDuel` in VC4), a conversation for the choice, the
  campaign's relation and trait actions.

---

## 3. New animations

### 3.1 How they are made
- **Skeleton.** The native human skeleton (`human_skeleton`, the one every human action set binds). Export it from the
  game's assets into Blender through the Modding Kit editor (FBX export of a skeleton) or rebuild it from bone names; a
  new clip must keep the bone names, rest pose and scale. Root motion: the action's own flag decides whether the clip
  moves the agent.
- **Authoring.** Blender: keyframe on the imported rig, or retarget motion onto it. **No mocap or asset downloads without
  asking** (licensing): retargeting is only for motion we make or are cleared to use.
- **Import.** The Modding Kit editor's FBX importer (skeletal animations) writes a `.tpac` into the module's Assets
  folder. The world session's pipeline spike (NEW_ASSETS_PIPELINE.md on `claude/assets-pipeline`) found no headless
  route: the editor's Resource Browser import is a few clicks ("Discovered Files for Import" → Check all → Import), and
  writing `.tpac` ourselves is undocumented. Animations share that route with skinned meshes; the user does the import
  click, we do everything else.
- **Wiring.**
  1. `action_types.xml`: a new action code (`act_cwe_shield_punch_1`), its type and flags.
  2. `action_sets.xml`: in the human sets that need it (e.g. `as_human_warrior`, and the others the troops use), the
     action → clip, blend in / out, flags. Module XMLs merge into native's (a module's `ModuleData` with the same file
     names, listed in SubModule.xml's XMLs).
  3. Movement sets (`movement_sets.xml` / `full_movement_sets.xml`) for new locomotion (a limp walk, a swim stroke).
  4. Code: `ActionIndexCache.Create("act_cwe_shield_punch_1")` once, `agent.SetActionChannel(1, in action, ...)` to
     play it; the blow itself is ours (a synthetic blow at the clip's hit frame, `GetCurrentActionProgress`).

- **Built (prototype):** `tools/anim/` -- the skeleton read from `modding_resources/skeletons/human_skeleton.fbx`,
  three moves keyframed by script (a limp walk cycle, a sidestep dodge each way, a shield punch) with previews, the
  action XMLs (`CalradiaWorldEngine/AnimData/ModuleData`, installed after the editor import), `CombatAnims` (play by
  name, the limp set on hurt men behind `combat_anims`) and `play:anims`. See `tools/anim/README.md`.

### 3.2 Which new moves are worth it
| Move | Why | Effort | Notes |
|---|---|---|---|
| Stagger (heavy) | a guard break (2.1) and a heavy blow deserve a big reel | none at first | native `act_stagger_*_3` and `_3_continue_stand` exist, unused; a new one only if they read poorly |
| Kick variants (front push, side, to a downed man) | shoves (2.5), finishing (2.9) | medium | native kick is one clip per stance |
| Shield punch variants | shield walls (2.7), shoves | medium | native bash exists; a punch with the boss |
| Yield / kneel / surrender | mercy (2.9, 2.11), prisoners on the field | none at first | native taunts 26-28 and the conspirator kneels exist, unused; a combat-ready yield (dropping the weapon) later |
| Grappling throw (pair) | grapples (2.5) | high | two clips in sync, alignment code |
| Half-swording | armoured duels | high | a stance set, new attack clips per direction |
| Limp walk | injuries (2.2) | medium | a movement set (none native); speed alone is the fallback |
| Climbing (ladders native; walls, ropes) | stealth sieges, wall-scaling | high | ladders and nets exist; walls need clips + a climb machine |
| Swimming strokes | rivers, falling overboard | none | native `act_swim_*` / `act_dive_*` movement sets exist (War Sails uses them) |
| Dodge, roll, sidestep | agility duels | high | none native; double-tap directions exist as input |

---

## 4. Priority by fun per effort

| # | Mechanic | Fun | Effort | Game test |
|---|---|---|---|---|
| 1 | **Stamina and fatigue** (2.1) | high: every fight changes | low | yes (feel, balance) |
| 2 | **Morale shock from flanks and charges** (2.3) | high: tactics matter | low | yes (battles break sooner) |
| 3 | **Injuries and limping** (2.2) | high: wounds tell a story | low | yes |
| 4 | Finishing and sparing downed men, prisoners on the field (2.9) -- **built** (6) | high | medium | yes |
| 5 | Shield and pike walls with bracing (2.7) -- **built** (6) | high | medium | yes |
| 6 | Disarms and pick-ups (2.4) -- **built** (6) | medium | medium | yes (drop physics) |
| 7 | Shoves (2.5, the shove half) -- **built** (6) | medium | medium | yes |
| 8 | Duel mercy and executions (2.11) | medium-high | medium | yes |
| 9 | Unhorsing tweaks (2.8) -- **built** (6) | medium | low | yes |
| 10 | Feints (2.6) | medium (skilled players) | medium-high | yes (engine acceptance) |
| 11 | Water and decks (2.10) -- **built** (6: wading, shields lost; decks later) | medium | medium | yes |
| 12 | New animations (3.2): kick and shield punch variants and a limp walk, then grapples, half-swording, climbing, dodges (yields, kneels and heavy staggers exist natively) | high | high (editor import) | yes |

---

## 5. Built: the top three

Switches (battle_settings.txt; off by default until the play test passes):
- `combat_stamina=1`, `combat_injuries=1`, `combat_morale_shock=1`.

Code (`src/Gameplay/Combat/`):
- `CombatMechanics.cs`: the per-agent state, the round-robin sampling (each agent about every 0.1 s, the player every
  frame), the hit hooks, the two model postfixes (registered at the first mission start on the runtime model types), the
  refresh queue (at most 25 `UpdateAgentProperties` a frame), the messages, `Ambush(team)`, `RegenMultiplier`.
- `CombatHudView.cs` + `GUI/Prefabs/CweCombatHud.xml`, `GUI/Brushes/CweCombat.xml`: the player's bar and wounds.
- Registered for every mission in `SubModule.OnMissionBehaviorInitialize` when a switch is on (the world, and any
  native mission over it); the HUD in the world's views.

Test: `play:combat` (`Gameplay/Combat/AutoTestCombat.cs`; not in `play:all`), start `town_EN1`, with the three switches:
- the patches;
- a lab by the player (soldiers struck with synthetic blows, as native's drown blow is made): spent stamina slows the
  swing and the feet and comes back at rest; a spent guard crushes through; a leg wound slows, an arm wound slows the
  swing and spoils the aim, a head blow dazes and wears off; a blow from behind shakes the man and his neighbours more
  than one from the front, a charge more still;
- a real fight with 25 bandits: swings spend stamina, men tire, wounds land, flank and charge shocks counted, no errors.

Tuning to check in a playtest:
- the costs and the regen (fights should have pauses, not stalls);
- the limp floor (40 %) and the daze length;
- the shock sizes against native morale (does a turned line break within seconds or minutes?);
- the cost of the round-robin in a 2000-man battle (it samples at most 400 agents a frame).

---

## 6. Built: the second tier (behind switches, test `play:combat2`)

Code: `src/Gameplay/Combat/CombatTier2.cs` (a second part of `CombatMechanics`: it shares the stamina and wound state).

| Switch | What it does | Hooks |
|---|---|---|
| `combat_disarms=1` | A blow stopped on a weapon (not a shield) can knock it from the hand: 3 % plus the skill gap (up to 20 %), +20 % spent, +8 % tired, +25 % × the arm wound, +4 % against a two-hander, ×0.6 on a clean parry, at most 45 %. A chambered attacker loses his 12 % of the time. The weapon falls (native drop through `AddTickAction`); the player picks it up with the use key (native). AI: native AI picks up only shields, banners and missiles; ours hands the dropped weapon to native's own AI pick-up (`HumanAIComponent._itemToPickUp` + `MoveToUsableGameObject`; native's tick uses it once in reach). The world's fighters had no HumanAIComponent (native battles add it in AgentHumanAILogic, which the open world doesn't run): `OpenWorldBattles.Enlist` now gives it to every AI fighter as he joins a fight (`fighter_ai_component`, on). Its cost (`play:fighterai`, 2026-10-18, 300 lab fighters fighting by the player for 10 s each way): without it 28.3 ms mean / 34.6 ms p95 / 50.8 ms worst a frame, with it 27.0 / 31.4 / 39.3 (no fighters: 23.1 mean) -- within the noise; adding 300 took 3.2 ms (11 us each). In the run's real fight 30 fighters got it, and a disarmed looter walked to his weapon and picked it up. Calling `UseGameObject` on him ourselves took the game down (play:combat2 runs 2 and 4). | `OnScoreHit` (isBlocked), `Mission.OnItemDrop` |
| `combat_disarm_pickup=0` | The disarmed AI's pick-up. It crashed 2,000-man battles twice, each time the ground entity itself was moved onto him. First our direct `Agent.OnItemPickup` (probe run 20261025_133832: `EquipWeaponFromSpawnedItemEntity`, Native+0x4B2A5B). Then native's own use, `Agent.UseGameObject` with native's checks (run 20261025_140653: Native+0x6A5305 in the agent AI tick, 3 min after the last of 6 pick-ups). There the agent's per-weapon-slot AI block (Agent+0xAD8, five 0x2F8 records, allocated at build, freed by a reset) was null. Native's AI never picks up melee weapons (`DefaultItemPickupModel` scores only shields, banners and missiles). Now (`TakeUp`): we walk him there, check native's conditions (`CanTakeUp`: the entity live, valid, not deactivated, unused, not walked to, still his; he AI, free, not struck, in reach by `CanReachAndUseObject`), and he stoops (native's clip). After 0.6 s we check again on that frame, remove the ground entity (`GameEntity.Remove(80)`, the reason `Mission.HandleSpawnedItems` uses), equip the weapon in his old slot or a free one with a new entity (`EquipWeaponWithNewEntity`, native's mid-battle way of giving AI men stones, ladders and banners), and he draws it. Off until its own big battle. Also learned: past 500 live spawned items `Mission.HandleSpawnedItems` removes dropped weapons, so the entity can vanish under him (one read 21 km away). | `CombatTier2.TickPickUps`, `CanTakeUp`, `TakeUp` |
| `combat_shoves=1` | Native kicks and bashes knock men back. On a tired (under 25 %) or limping (leg ≥ 0.4) man they knock him down half the time; every kick or bash winds its target (10). Shield-bearing AI kicks more (`AiKick` +0.1). Polearms and two-handers drag riders from the saddle 5 % more often a blow (+8 % if the rider is tired, +15 % × his arm wound; 15 % a blow unhorsed 68 riders in one test fight). | `DecideAgentKnockedDownByBlow`, `DecideAgentDismountedByBlow` postfixes, the stat postfix |
| `combat_walls=1` | Braced: a man in a ShieldWall with his shield up, or in a Line or ShieldWall able to brace a polearm (native `CanPerformBrace`), standing (under 1.5 m/s), with two men of his formation within 1.6 m. A braced man isn't knocked back or down, blocks cost him half the wind, flank and rear shocks hit him half as hard. A braced polearm's passive hit (the native brace) does 1.5× and makes a charging horse (over 3 m/s) rear. | `DecideAgentKnockedBackByBlow`, `DecideAgentKnockedDownByBlow`, `DecideMountRearedByBlow`, `CalculatePassiveAttackDamage` postfixes |
| `combat_mercy=1` | An AI man on foot under 18 % health may yield when hit (35 %, less if his morale is high), and a routed one caught within 3 m (40 %). He drops his weapons, goes to a neutral team (nobody attacks him), loses CanAttack / CanDefend, plays the surrender (`act_taunt_26`, or `_27` with a two-hander) and kneels (`act_main_story_conspirator_kneel_down_1`). The player spares him with the use key ("Spare"): he leaves the field knocked out, so he is a prisoner after the battle (native takes the wounded). A kick on a kneeling man in front finishes him (killed). Unclaimed for 20 s, he is taken. The arena's fighters never yield. | `IAgentStateDecider` (asked through `ArenaPocket`, the world's decider), `InteractionHub.RegisterFirst` (a "mercy" handler), `Agent.Die` |
| `combat_water=1` | Wading (water 0.25-1.3 m above the feet, on land): feet up to ×0.55, hands ×0.88, wind spent up to twice as fast and back half as fast. Falling into deep water costs a man his shield (War Sails sheathes the rest). | `Scene.GetWaterLevelAtPosition`, `Agent.IsInWater`, the stat postfix |

Test `play:combat2` (start `town_EN1`, with all eight switches):
- the five damage-model patches;
- a lab: a man disarmed (his one weapon falls) walks to it and picks it up; a kick never knocks a fresh man down and knocks a spent one down about half the time; a polearm unhorses about 15 % more; three men shoulder to shoulder in a shield wall are braced and not knocked back, alone they aren't; a man who yields drops his weapons, leaves the fight, surrenders, kneels, is spared by the use key (knocked out), a second one is finished (killed); wading waist deep slows him, out of it his pace is back;
- a real fight with 30 bandits and every switch on: no errors, the counts recorded.

Still to check in a playtest: disarm rates in real duels, whether yields feel too common, the brace distance against how
native packs a shield wall, water depths at real fords and ship sides.

---

## 7. Lasting wounds (permanent injuries: switch `combat_lasting_wounds`, test `play:lastingwounds`)

User request (2026-10-18): permanent injuries, e.g. a character losing a hand. Built on the injuries system (2.2).

### 7.1 What a hero can carry
| Wound | From | Effect |
|---|---|---|
| Lost left / right hand | a cut of at least a quarter of his health to that arm or shoulder: 3 % (× the blow's size over a quarter) | no two-handed weapon, bow or crossbow; one thing in the other hand -- a one-handed weapon, or a shield only with an iron hook; swings, thrusts and handling ×0.8, back to ×1.0 as he adapts |
| Lost left / right eye | a cut or a thrust to the head or neck: 2.5 % | ranged aim ×1.7 worse, readying a bow ×0.9; the player's view darkened on that side; the face's blind-eye tattoo |
| Crippled leg | a blow to the legs: 4 % blunt, 2.5 % otherwise | feet ×0.8 (×0.9 with a wooden leg) |
| Broken nose | a blunt blow to the head: 6 % | lords with Valor warm to him 15 % faster, others 10 % slower |
| Scars | any deep cut: 8 % (15 % to the head) | a native scar tattoo on the face, +2 renown each (the first three); two or more scars count as the nose does |

- **Knocked out** in a battle: the last blow's wound rolls at twice the odds (`OnAgentRemoved`, Unconscious).
- **Off-screen battles**: native's `HeroWounded`, 3 % of one wound of any kind.
- **The surgeon** (the hero's party's `EffectiveSurgeon`) saves a hand, an eye or a leg with chance Medicine / 400 (at most
  60 %) within the hour; scars and noses are not saved. Messages for the player's clan (and kingdom: news).
- **Who:** every hero -- the player, companions, lords. Saved per hero (`Dictionary<Hero, int>` flags, adaptation,
  scar counts: native saveable types, no definer).
- **Adaptation:** a one-handed hero trains the other hand each day (1 % a day, faster with One Handed): after about 100
  days his swings are back.
- **The encyclopedia:** a "Wounds" line on the hero's page (`EncyclopediaHeroPageVM.Refresh` postfix).

### 7.2 Visuals without new skinned assets (what's possible)
- **Scars and a blind eye: yes, native.** `skins.xml` ships scar tattoos (adult men `scar_male_a`..`r`, women
  `scar_female_*`), tagged `scar`, some `blindrighteye` / `blindlefteye`. `MBBodyProperties.GetTattooIndicesByTag`
  finds them; `Hero.ModifyHair(-1, -1, tattoo)` sets it for good (saved in StaticBodyProperties). One tattoo slot: a new
  scar replaces a face tattoo the hero had. *Verify*: whether the blind tag whitens the eye.
- **A lost hand: the bone scaled away** (`MBAgentVisuals.ApplySkeletonScale` on HandL / HandR, about 1 s after the
  agent spawns: the mission screen's own skeleton-scale update runs at spawn). A glove goes with it (skinned to the
  hand). Switch `combat_wound_hand_visual` (on). *Verify in game*: that it holds and looks right.
- **Hiding a mesh part: no.** The body's hands are one mesh (`hands_male_a`) for both hands.
- **An eyepatch, a hook, a peg leg: no native mesh.** `AddPrefabToAgentVisualBoneByBoneType` can attach a prefab to a
  bone, so a new rigid mesh (a hook on the hand, a patch on the head) needs no skinning: a Blender model through the
  runtime-mesh route of NEW_ASSETS_PIPELINE, or an editor import. The prosthetics borrow native meshes for now (the hook
  is an arm wrap, the wooden leg wrapped shoes).

### 7.3 Prosthetics and treatment
- Items in `ModuleData/cwe_items.xml` (the module's first item XML; `SubModule.xml` Xmls → Items):
  - `cwe_hook_hand` (Iron Hook, hand armour): a one-handed hero can strap a shield on;
  - `cwe_wooden_leg` (Wooden Leg, leg armour): a crippled leg ×0.9 instead of ×0.8.
- A town's weaponsmith makes them ("Can you make me an iron hook for my lost hand?" 300, "...a wooden leg?" 200), into
  the player's bags; worn from the inventory. Smithing can't make armour (its templates are weapons only).
- Later: a surgeon's treatment for a crippled leg (a long rest in a town with a physician), a glass eye (looks only).

### 7.4 Hooks
- Mission: `CombatMechanics.OnAgentHit` → `LastingWounds.RollFromBlow`; `OnAgentRemoved` (Unconscious); the stat
  postfix (`LastingStats`); `StepWounded` (one thing in one hand, every 0.5 s: sheathes a two-hander or a shield
  without the hook, draws the best one-handed weapon); `HideHand`.
- Campaign: `LastingWounds` (a CampaignBehavior): HourlyTick (the surgeon), DailyTick (adaptation), HeroWounded,
  OnSessionLaunched (the smith's lines), `SyncData`.
- Patches: `Helpers.CharacterHelper.CanUseItem` (the inventory refuses), `DefaultDiplomacyModel.
  GetEffectiveRelationChange` (the nose and scars), `EncyclopediaHeroPageVM.Refresh` (the line).

Test `play:lastingwounds` (start `town_EN1`, with `combat_lasting_wounds=1`), on the player's own hero, everything put
back afterwards: the items and patches; a heavy cut to the left arm becomes a lost hand with no surgeon, and a sure
surgeon saves a second; one hand refuses a two-hander and a shield but keeps a one-handed weapon, and the hook lets the
shield back; slower swings, faster again after 60 days of adapting; the hand's bone hidden; a lost eye spoils the aim and
darkens the view on that side, a crippled leg slows him; a scar changes the face; a broken nose warms a courageous lord
faster; the encyclopedia line.

### 7.5 The injury list (draft: what each does, how it shows)
"Built" rows are in `combat_lasting_wounds` now; the rest are designed for the next pass. Visual routes, cheapest
first: **tattoo** (a native face tattoo, saved on the hero), **bone scale** (`MBAgentVisuals.ApplySkeletonScale` on
that agent), **prefab** (a rigid mesh on a bone, `AddPrefabToAgentVisualBoneByBoneType`: no skinning, needs a new
mesh), **item** (an equipment piece, native or ours), **slot** (an equipment slot kept empty or forced), **anim** (an
action or a movement set: a new clip through the editor import, section 3).

| Injury | Gameplay | How it shows | Status |
|---|---|---|---|
| Lost left hand | no two-handers, bows, crossbows; a weapon in the right hand, a shield only with a hook; swings ×0.8 until adapted (~100 days) | bone scale (HandL to 2 %, the glove with it); the gloves slot shows the hook item when worn; prefab hook later | built |
| Lost right hand | as the left; the weapon goes to the left hand (native draws it in the main hand: the off-hand animations are a later anim) | bone scale (HandR); hook | built (effect), anim later |
| Lost arm (from the elbow) | as a lost hand, plus no shield even with a hook, and no ranged weapons at all; Athletics ×0.9 (balance) | bone scale on ForearmL/R + HandL/R; a pinned sleeve: an item variant of the body armour (later) | designed |
| Lost fingers | One Handed and Two Handed handling ×0.9, bows' reload ×0.85; no visual change at a distance | none (a glove covers it); a hand-armour item "fingerless glove" | designed |
| Lost left / right eye | ranged aim ×1.7 worse, bow draw ×0.9; the player's view darkened on that side (always, in missions) | tattoo (`blindlefteye` / `blindrighteye` scars); an eyepatch prefab on the head bone later | built |
| Blind (both eyes) | not a gameplay state for a commander: retire from the field (the hero no longer joins battles) | tattoo + a blindfold prefab | designed (rare: two eye wounds) |
| Crippled leg | feet ×0.8 (×0.9 with a wooden leg); no sprint at full speed | a limp movement set (anim: none native; until then the speed); a wooden leg item | built (speed), anim later |
| Lost leg (below the knee) | feet ×0.6 even with the wooden leg; riding ×0.9 (mounting is slow); on foot he can't run | bone scale on CalfL/R + FootL/R; the wooden-leg item as a prefab peg on the knee; the limp set | designed |
| Bad knee | riding speed and manoeuvre ×0.9; kneeling/crouching slower | none | designed |
| Broken nose | lords with Valor warm faster (+15 %), others slower (-10 %) | tattoo: a nose-bridge scar where native has one; else none | built |
| Scars (face and body) | +2 renown each (the first three); two or more: as the nose; persuasion by intimidation easier (later) | tattoo (`scar_*`); body scars on bare-chested models only | built |
| Burn scars (fire: sieges, ships) | as scars; a burned hand: handling ×0.9 | tattoo (where a burn-like tattoo exists); otherwise none | designed |
| Deafness (one ear: a blow to the head) | commands carry less: his formation's reaction to orders slower (×1.2 delay), voice barks quieter for the player | none | designed |
| Lasting concussion | learning ×0.9 (skill XP), a small chance of a daze in a hard fight | none | designed |
| Lung wound (a pierce to the chest) | stamina max ×0.85, regen ×0.85 (ties to 2.1) | none | designed |
| Bad back (a blow to the back, or a fall) | stamina regen ×0.85, carrying (encumbrance) heavier ×1.1 | none; posture anim later | designed |
| Shoulder wound | couching a lance and throwing ×0.9; shield-bash stun shorter | none | designed |
| Broken ribs (not lasting: weeks) | stamina max ×0.8 until healed (30 days, faster with Medicine) | none | designed (temporary injuries are a separate list) |

Rules for all of them:
- **Where and how:** each comes from the part struck and the damage type (cut, crush, pierce), scaled by the blow's
  share of his health, doubled when the blow knocks him out.
- **Mitigation:** the surgeon's Medicine saves limbs, eyes, lungs and knees (not scars or noses); a physician in a town
  (a later service) can treat a bad knee or a bad back over a long rest.
- **Who:** every hero, saved per hero; lords' injuries change their battle stats too (their agents read the same
  postfix), and a maimed lord's AI could prefer the rear (later).
- **Messages:** the moment it happens (the player's clan, and news of kingdom lords), and a "Wounds" line on the hero's
  encyclopedia page.
- **Visual budget without new skinned assets:** tattoos (face), bone scales (missing parts), items in slots, and rigid
  prefabs (hook, patch, peg) once their meshes exist. A real limp, one-armed fighting and a blind man's gait need new
  clips (section 3's editor import).

## 8. Built: the third tier (switches `combat_feints`, `combat_ambush`; test `play:combat3`)

- **Feints (2.x's feint, design 1.11):** native already lets the player feint (start an attack, then block: the windup
  is cancelled). The AI never does. A small `AgentComponent` is added to each AI fighter the first time he is in
  combat; on native's AI input hook (`OnAIInputSet`, enabled by `SetHasOnAiInputSetCallback(true)`) it lets the windup
  run to 30 %, then once per windup, at a chance of One Handed / 300 × 15 %, swaps the attack direction (left ↔ right,
  overhead/thrust to a side) and holds it until the swing ends. The defender's block was chosen for the first
  direction, so it often goes wrong. Any feint (an AI swap, or anyone's windup cancelled into a block) costs 3 wind
  (2.1's stamina). Counters: `Feints`, `PlayerFeints`, `FeintComponents`; tests raise the chance with
  `FeintChanceScale`.
- **Ambush (2.3):** `OpenWorldBattles.PlayerFightStarted` (raised once the player's fight has its teams) checks the
  campaign side: a party that was **standing still at night** (camped, halted) is caught unready. Its team is marked
  for 30 s: each of its men loses 15 morale as he comes into the fight (they spawn over a few seconds, so this is per
  man, not one hit), and 2.3's morale shocks against that team are doubled. The player's own party, halted at night,
  can be caught the same way when the enemy attacks.
- **Test `play:combat3`:** the rule (still + night: caught; day or moving: not, on live parties); an ambush sprung on a
  lab team of three (each man's morale 80 → ≤ 66); a lab duel with the feint chance raised (components attached, feints
  counted, wind spent); a real bandit fight with no errors in the combat logic.
- **Later in this tier:** a chamber block (block a stab with a stab, needs a new clip), the AI reading the player's
  feints (a skill-based chance to re-block late), and ambushes from cover (forest / reeds: the attacker unseen until
  close, 2.3's terrain).

## 9. 360-degree strikes (switches `combat_directions`, `combat_directions_exact`, `combat_directions_native`, `combat_directions_block`; test `play:directions`)

The user's rule: a swing goes **at any angle the right stick points** (the mouse's movement does the same), not
native's four and not eight snapped directions. If the engine doesn't allow it, the engine is edited. The angles below
are in the attacker's own view: 0 = a cut from his right, 90 = overhead, 180 = a cut from his left, 270 = a thrust;
between them diagonals (45, 135) and rising cuts (225, 315).

### 9.1 What the engine does (static RE of TaleWorlds.Native.dll 1.5.5, image 0x6AC88EB2 / 0xED1000)

- **Four directions, everywhere.** A swing's direction is 0-3 (`Agent.UsageDirection`) in all engine state. The four
  AttackMask bits are decoded at four identical sites (priority Down > Up > Left > Right), all through one function
  (0x671730) into the usage lookup (0x61a400). Several 4-wide arrays and checks hold them (the AI's weighted pick, the
  "opposite direction" feint pairing, the block arcs). New indices 4+ would be a rewrite.
- **Player input has no angle.** Native keeps four mouse/stick accumulators and takes the largest. Managed code rebuilds
  the player's movement flags every frame from `Agent.GetAttackDirection()`, so the input side is entirely ours.
- **Clips are data.** `item_usage_sets.xml` gives each weapon usage a record per `style` (attack_up/down/left/right)
  with its ready / release / quick-release / blocked / quick-blocked / ready-from-* actions. `action_types.xml` gives
  each action its `usage_direction`, which is what the AI's block and the player's auto-block read.
- **The hit sweep comes from the animation** (the skeleton between the previous and current progress). A new clip is
  a new arc, with no engine change. Damage reads the usage's `strike_type`; managed code only special-cases the
  overhead (its speed curve, x1.25 momentum).
- **Two clips can blend.** Each animation can name one partner ("blends with"), and each action channel has a blend
  weight that the animation tick mixes by (0x656750). Vanilla uses this for looking up and down. The weight can be set
  from script every tick (`SetActionChannel`'s blendWithNextActionFactor, on the action already playing). The hit
  window is interpolated by the same weight, and the sweep comes from the blended skeleton. The partner is set in the
  animation asset (the editor), not in XML.
- **Blocks are a positional arc test keyed on the four** (0x5b7b60). The weapon sweep is first tested against the
  defender's body and shield. Then the result (blocked / parried / chamber) comes from the 0-3 attack direction against
  the defender's guard direction (mirrored: attack-left meets defend-right), where the attacker stands against arcs from
  `native_parameters.xml`, and timing (a parry: a block started within 0.2 s). There is no weapon-against-guard geometry.
- **The AI** picks an attack by a weighted random choice over the four, penalising the side the enemy guards (0x6aaef0).
  It picks a block from the attacker's action `usage_direction`, correct with probability by its block skill (0x69bc30).
- **A post-animation bone hook exists:** `Skeleton.EnableScriptDrivenPostIntegrateCallback` and
  `SkeletonPostIntegrateCallback` with `SetOutQuat`. It is the fallback for rolling a swing to an exact angle. Not yet
  verified on agent skeletons.

### 9.2 Input

- **Right stick:** its angle as it is, every frame, once it is past 0.3. No sectors, no snapping.
- **Mouse:** its movement decayed over 0.1 s gives the same continuous angle; screen-right is a cut from the right, as
  native's "mouse movement" control.
- **Latch and redirect:** the angle is latched as the attack starts. With the two-clip blend (9.4), moving the stick
  during the windup can turn the swing within its 45-degree sector live; across a native direction it is native's
  feint/redirect.
- **The guard is an angle too:** holding block, the stick aims the guard (the player's auto-block keeps working, from
  the attacker's declared direction).
- **The engine is told** the nearest of its four (`CardinalOf`): the player's through a postfix on
  `Agent.GetAttackDirection`, which the main agent controller turns into the attack flags.

### 9.3 Blocks

A guard at angle g (the defender's view) stops a swing at angle s (the attacker's view) when |mirror(s) - g| is within
the tolerance, where mirror(s) = 180 - s (a cut from the attacker's left comes at the defender's right):
- **Normal: 50 degrees.** Native's four guards still cover every swing, and a diagonal is stopped by either
  neighbouring guard: a 135 swing by the overhead guard or the side guard.
- **Hard (`combat_directions_exact`): 30 degrees.** The guard must be aimed: against a diagonal, only a guard aimed
  between the two native ones holds.
- **Parry and chamber** keep native's timing; the chamber needs the defender's own swing within the tolerance of the
  mirror, instead of native's exact mirror.
- **Shields:** native's shield arcs stay. A shield is a wide guard (90-degree tolerance), so only a well-placed low or
  overhead swing gets round it, and only on hard.

The rule is `CombatMechanics.Blocks`. Until the engine hook is in (9.5, P2), native decides blocks from the declared
four and `play:directions` logs how often native and the rule agree.

### 9.4 Clips: anchors every 45 degrees, blended by the angle

- **Anchors:** native's own clips are the anchors at 0 / 90 / 180 / 270. New anchors at **45, 135, 225, 315** (the
  descending diagonals and the rising cuts). A swing at angle a in the sector [k*45, k*45+45] plays that sector's clip
  blended with the next anchor by the fraction of the way across.
- **Pairs:** a clip can blend with only one partner, so each sector has its own clip pair: the new anchor's clip in two
  copies, one partnered with the native anchor below it and one with the one above. The copies share the same
  animation data and differ only in their "blends with" entry; the editor import sets that.
  - 45a with 0, 45b with 90
  - 135a with 90, 135b with 180
  - 225a with 180, 225b with 270
  - 315a with 270, 315b with 0

  That is 8 sector clips per stage. With P1 (9.5) they are 8 usage records per weapon usage set: each native
  direction's two sectors are its usage and its variant, e.g. the overhead's 45-90 and 90-135.
- **Stages per anchor:** ready, release, quick_release, blocked, quick_blocked; the ready_from_* chains reuse native's
  until a later pass.
- **Weapon classes:** one-handed, two-handed, polearm swing (staff); horseback one-handed and two-handed.
  - New clips: 4 anchors x 5 stages x 5 classes = **100 animations** (200 clip entries with the pair copies).
  - A first playable set is one-handed on foot: 20 animations.
- **Names:** `act_{stage}_swing_{anchor:000}{a|b}_{class}[_horseback]`. Their action_types entries get
  `usage_direction` = the native direction the sector is declared as, so the AI's block and the auto-block read it.
- **How they are made:** `tools/anim/make_swings.py` (built), on the movement clips' keyframer
  (`tools/anim/make_clips.py` on claude/combat-anims: Blender headless, the game's own skeleton, no downloads):

  ```
  blender -b --factory-startup -P make_swings.py -- <make_clips.py> <human_skeleton.fbx> <out_dir> [clip ...] [--no-render]
  ```

  - **The swing:** the hand travels a half circle in the plane through the swing's start direction (cos a, sin a) on
    the frontal plane and forward. It is cocked a little behind (-25 degrees), meets the target in front (90, frame 5
    of 10), and follows through to the far side (205).
  - **The body:** the trunk turns towards the side the cut comes from, then through. The legs stay planted in native's
    one-handed stance. The arm is a two-bone IK with the elbow out and down; where the drawn arc passes beyond the arm,
    far across the body, the hand stops at the arm's length.
  - **Animations:** ready (0.40 s, guard to cocked), release (0.33 s) and blocked (0.50 s, stopped at the contact point,
    back to guard), for each of 45 / 135 / 225 / 315: 12 animations make the one-handed set's 20 actions.
    `swing_actions.xml` holds their action_types entries (`usage_direction` = the declared native direction) and the
    action-set lines.
  - **Checks** (`tools/anim/swing_previews/swings.txt`): every hand is exactly on its target. The four releases agree:
    tip path 5.09-5.15 m, peak tip speed 22.6-22.8 m/s, contact at frame 5. Damage reads swing speed, so the anchors hit
    alike.
  - **Previews:** `tools/anim/swing_previews/*.gif` / `.mp4`. The FBX are in `AssetSources/cwe_anims_swings`.
  - **Not calibrated: the wrist.** The weapon hangs from the hand bone, and the blade's axis in the hand's frame is the
    sword item's, which can only be read in the editor. So the wrist is kept neutral (the hand follows the forearm),
    and it is set at the import.
- **Which clip plays** (`SectorClip`): the sector's new anchor, in the copy that blends with the sector's native anchor,
  by the native anchor's share. For example, 10 degrees plays 45a blended 0.78 with native's cut from the right, and 80
  plays 45b blended 0.78 with the overhead. The share is passed as `SetActionChannel`'s blend factor when the clip goes
  on. The angle is latched for the swing, so it is set once.
- **Low cuts:** the rising anchors (225 / 315) are low cuts already. Crouching while cutting at 180 / 0 lowers the arc
  to the legs, with its own anchors, `_low` (a second pass).
- **Until the clips exist** (now): the nearest anchor plays. Native's four play as themselves; the swing is declared,
  counted and judged by its angle, and nothing is swapped. The prototype swaps clips onto the action channel per stage
  (`SetActionChannel`); with P1 the engine picks them itself for every stage, which avoids a frame of native's clip at
  each stage change.

### 9.5 Engine changes (NativePatcher, one exact DLL build, image stamp and original bytes checked, all switchable)

- **P1, the variant bit (`combat_directions_native`, built).** Native keys a weapon usage on a "low look" bit (the
  look direction's z below 0.2) that it computes from the look pitch at seven places:
  - the usage lookup's choke point (0x671730, all four flag-decode sites);
  - the player's direction;
  - the defend lookup;
  - the strike-type check;
  - the attack state machine;
  - the AI's direction chooser.

  At each, two in-place edits make the bit movement flag **0x20000** instead (native never uses it): `comiss xmm,
  [agent+0x47c]` becomes `test byte [agent+0x4a2], 2`, and `seta` becomes `setne`. That is 14 edits, same lengths, with
  only moves between each pair. All seven then agree.

  A swing can pick a second usage record per native direction: usages with `require_low_look_direction="True"`, which
  no shipped module uses. Every normal usage answers both keys, so nothing changes before the clips exist.
  - The first draft patched the choke point alone (32 bytes). It left the other six on the look pitch, which would have
    picked the variant for nearly everyone once variants exist.
  - The table, with every original byte, is `NativePatcher.StrikeVariantSites`.

  Managed code sets the flag for a variant sector: the player's through a postfix on
  `AttackDirectionToMovementFlag`, the AI's on its AI input hook. `play:directions` checks that the AI's flag reaches
  the agent's own flags.
- **P2, the angle block (`combat_directions_block`, built).**
  - **The hook:** 12 bytes at the block decision's dispatch (0x5b7d55), a jmp to a 420-byte cave in the unused tail of
    .text (0xa25a40, past the section's declared size on its mapped, executable last page; checked with VirtualQuery).
  - **The tables:** float `swing[N]` and `guard[N]` by agent index (native's `[agent+0x10]`, which is managed
    `Agent.Index`), in degrees in each man's own view. Their addresses, N (32768) and the tolerance (50, or 30 on hard)
    are written into the cave before it is copied.
  - **What the cave does:** for a weapon guard (not a fist or a shield) when both angles are set, it tests
    |wrap(180 - swing - guard)| against the tolerance. If it passes, the defender's guard is set to native's matching
    one, and native's arcs, parry timing and the rest decide as ever. If it fails, the block fails. A chamber is tested
    the same way, with the defender's own swing. A NaN angle or an index out of range runs native's own checks.
  - **What managed code writes:**
    - the swing angle when a swing is declared, cleared when it is over;
    - the guard angle every frame for every man within 2.5 m of a swing of ours: the player's aim, or an AI's native
      guard as its angle (so with the 50-degree tolerance a neighbouring guard stops a diagonal);
    - both cleared when an agent is removed (native reuses indices).
  - **The patcher:** checks the image stamp, the hook's 12 original bytes and the cave's zeros. It writes the cave
    first, then the hook. The cave was assembled with keystone and re-disassembled with capstone (`p2_build.py`).
  - **The test:** `play:directions` checks that P2 is in. One duellist holds an up guard while the other swings 44
    degrees off his native side cut, towards that guard. A block there is one native would not have matched, so it
    can only come from P2.
- **Blending: no patch.** The weight is set from script each tick (`SetActionChannel` on the action already
  playing). The engine resets it at each of its own attack starts, so it is re-applied on the next tick: one unblended
  frame.
- **Not needed:** new direction indices, the AI attack chooser (our AI component spreads the angle, 9.6), and the
  hand/arm rotation fields of item_usage_sets. Those are parsed but nothing at runtime reads them, so they cannot drive
  a swing.

### 9.6 The AI

- **Attacks:** native picks a direction as before. Our component on native's AI input hook then spreads the swing
  around it, by 20 degrees (untrained) to 45 (a master, One Handed 300), pushed away from where the target guards. It
  stays within native's own direction, so native's choice and the declared direction agree. A thrust stays a thrust.
- **Blocks (with P2):** the guard angle is the mirror of the swing angle, plus an error that shrinks with the AI's
  block skill (native's block-skill chance becomes a spread). On hard, an unskilled man often guards just outside the
  30 degrees.

### 9.7 Status

- **Built and passing in game (claude/combat-directions, `play:directions` run 4, ALL PASS):**
  - the continuous angle (stick and mouse): no snapping;
  - each swing declared to the engine as the nearest of its four; the player's swing at any angle;
  - the anchors and their weights; the block rule (normal and hard); the variants;
  - the AI spread: 6 of 8 duel swings off native's four, 302 of 663 in a real fight with no errors;
  - per-stage clip swaps, checked with native's overswing standing in for the new anchors. The engine runs a swing
    swapped mid-attack to contact, and the hit keeps the **declared** direction: a 219-degree swing playing native's
    overhead release hit as AttackLeft. So swapped clips change the arc without confusing the block, damage or AI code;
  - P1, all 14 edits, applied in game with no crash. The AI's variant flag reaches the agent's own movement flags,
    which the static RE could not show. The crash in run 1 was the start-up render-pool freeze fixed on main (11cc161),
    not P1.
- **P2 passes in game** (`play:directions` with `combat_directions_block=1`, ALL PASS). The hook and cave went in.
  A diagonal was stopped by a guard native would not have matched, which only P2 can do. Native's block results and
  the angle rule agreed on every logged blow (2 of 2). A real fight ran 1295 swings (599 off native's four) with no
  errors and no crash.
- **Built, waiting for clips:** the sector clips with their blend factor.
- **Next:**
  - the editor import of the 12 one-handed animations (the user: the wrist, and each copy's blend partner);
  - the other weapon classes from the same generator.

### 9.8 Why the swings look unnatural, and how to make them read like native (parked 2026-10-25)

The user tried the one-handed set on foot (37 clip swaps logged, 14:57). The verdict: "Swings look really weird and
unnatural". Parked, with nothing changed; the horseback set waits too. When this comes back, the look is the problem to
solve, not the number of directions.

**Why they look wrong** (from `make_swings.py` and the swap code, worst first):
1. **No kinetic chain.** Native's clips are mocap: the hips lead, then the shoulders, the elbow, and the wrist snaps
   last; the blade accelerates into contact and decelerates through the follow-through. Ours move everything at once.
   The trunk turn is linear in the swing's progress, and the hand goes round a perfect half circle of fixed radius at
   constant angular speed (`seg` is piecewise linear: -25 to 90 degrees in 5 frames, 90 to 205 in 5). The result looks
   mechanical, like a puppet.
2. **The wrist is neutral.** The blade's axis in the hand was never calibrated (9.4), so the hand just follows the
   forearm. The edge doesn't lead the cut and the blade doesn't lag and then whip through: it reads as a stick being
   waved.
3. **Dead legs.** The feet stay planted and the pelvis only drops 6 cm. Native shifts the weight, pivots the back foot
   and drops the hip into the cut.
4. **A fixed elbow pole** ("out and down") for every angle is wrong for the overhead and backhand arcs. Where the arc
   passes beyond the arm (up to 15 cm on foot, 27 on a horse), the hand is clamped at full stretch, so the arm locks
   straight.
5. **Timing that doesn't match native.**
   - Our release is 0.33 s. Native's is a 1.1 s take with contact at about 0.8 of it and a long recovery, so ours ends
     abruptly and snaps back over the 0.15 s blend-out.
   - Our ready is one-shot and freezes at the cocked pose. Native's ready clips loop a living "ready continue" take.
6. **Blending motions that aren't aligned.** Mid-sector, `SetActionChannel` mixes our clip with native's anchor per
   bone by the partner factor. The two have different lengths and contact times, so the blend averages poses taken
   from different moments of two swings: a mushy, doubled arc, worst near a factor of 0.5 (around 22 degrees from
   either anchor). Only pure anchors (45 / 135 / 225 / 315) show our clip unmixed.
7. **The hand-offs.**
   - Each stage is swapped after native's clip has started, so one frame of native's pose shows at each stage change.
   - Our ready's end pose isn't native's, but native's quick and chained releases start from native's pose.
   - The 0.05 s blend-in makes each switch a pop.
8. **Hand poses** are copied 3 / 3 from native and are fine. With the neutral wrist they still look wrong.

**Options, ranked by how native the result looks, against effort and risk:**
1. **Rotate native's own clips at runtime (the post-integrate bone hook, 9.1).**
   - How: play native's nearest cardinal swing, then roll the swinging chain (spine2, the right clavicle, upper arm,
     forearm and hand) about the swing's own axis by the angle's offset from that cardinal, ramped in over the ready
     and out over the recovery. A 45-degree swing is native's cut from the right tilted 45 degrees.
   - Why: it keeps everything mocap gives (the kinetic chain, the wrist, the legs, the timing, the sounds, the
     hand-offs). It needs no clips and no import, and it works for every weapon class and on horseback at once.
   - Unknowns: `EnableScriptDrivenPostIntegrateCallback` is unverified on agent skeletons; whether the hit sweep, which
     comes from the skeleton, sees the rolled bones; and the cost per swinging agent each frame.
   - First step: a one-agent spike that rolls the player's arm 30 degrees and logs where the weapon tip is at
     contact.
2. **Rotate native's clips offline.**
   - How: capture native's bone tracks in the game by sampling the skeleton every frame while each anchor clip plays
     (a test run), then rotate them about the swing axis in Blender. The feet are re-planted with the existing leg IK,
     and the result is exported as our anchors.
   - Why: a native look and native timing with no runtime hook. It still needs an editor import per class, and the
     hand-offs (7) remain.
3. **Quick fixes to the current clips**, to learn how much the blend alone costs:
   - snap the partner factor to 0 or 1, so a swing plays a pure anchor or a pure native clip (eight directions, no
     mush);
   - re-time ours to native's length and contact frame so blends line up;
   - make the ready a held loop.

   This is cheap and reversible, but it fixes symptoms 5 and 6, not 1 to 4.
4. **Hand-keyframe better:** a kinetic chain, a wrist whip, a back-foot pivot, a per-angle elbow pole, eased
   timing. This is the most work for the least native result: procedural motion stays recognisably procedural.

The recommendation: spike option 1 first (a day, nothing shipped). If the hook can't move a swing, or the sweep ignores
it, go to option 2. Option 3 is worth a quick look only to confirm how much of the problem is the blend.

## 10. Built 2026-10-25 (no game runs yet: the user's single playtest)

All on in `battle_settings.shipping.txt` and the accessor defaults, as are every earlier tier's switches.
- **Tier 4** (`Gameplay/Combat/CombatTier4.cs`):
  - `combat_feint_reads`: after the player's feint, a facing fighter within 4 m rolls once per swing (melee skill / 300 x 60 %, 5-60 %) to guard the new direction at once, set through the AI feint component's input hook.
  - `combat_chamber_feedback`: a chambered attacker staggers (act_stagger_left/right) and loses 6 wind.
  - `combat_ambush_cover`: a party attacking out of forest catches a marching party unready.
- **Duel mercy** (`DuelMercy.cs`, `combat_duel_mercy`; section 2.11): after the player wins a parley bout against a lord, he can spare him (native OnLordFreed honour, +8 relation, 5 renown), let him go, or execute him. Execution is offered only after a binding bout, and uses native's `KillCharacterAction.ApplyByExecution`.
- **Lasting wounds 7.5** (`combat_lasting_wounds_more`): the designed rows except blindness, deafness and burns. Lost arms and legs are shown by bone scales; broken ribs heal in about 30 days.
- **P2** now puts its cave in memory we allocate near the image (VISION), with its exits re-encoded.
- **Big battles** (`BattleLod.cs`, `battle_lod`): above 1200 agents, soldiers beyond 160 m from the camera get their coarsest LOD (back to full detail within 90 m), and our combat sampling visits them one round in three. Native AI, physics and animation run for every soldier.
- **Rank rotation** (`CombatRotation.cs`, `combat_rank_rotation`): in a line or shield wall of 12 or more foot, a winded front-rank man swaps places with the freshest man behind him in his file (native `Formation.SwitchUnitLocations`).
- **The physician** (`combat_physician`, 7.3): ask a tavern keeper. 800 denars and two weeks' rest in that town mend a crippled leg, a bad knee or a bad back. Leaving for more than a day loses the cure.
- **360 swings, the player** (playtest 2026-10-25: "only 4 directions"): native picks the player's attack direction in the engine, from the mouse or stick, and our `GetAttackDirection` postfix changes only what managed code reads. When our aim's quarter differed from native's, `Swap` took it for a feint and native's clip played (about half the diagonal flicks). Now the swing is re-anchored into native's quarter, on his aim's side (±44 degrees). `combat_directions_debug` shows a line per player swing: our clip and blend, or native's and why. A `combat: swings --` log line comes every 30 s. Mounted swings stay native's: there are no `_horseback` clips.
- **Built 2026-10-26 (offline round, no game runs):**
  - **Cheaper distant soldiers by gameplay means** (`battle_ai_far`, `CombatFarAI.cs`). In a mission of 800+ agents, an
    AI man more than 120 m from the camera (back to native inside 90 m) re-plans half as often: native's four AI check
    intervals (`AiCheckApplyMovementInterval`, `...CalculateMovement...`, `...DecideSimpleBehavior...`,
    `...DoSimpleBehavior...`) x2, through the stats postfix, with one refresh per crossing. He keeps full skill, swing
    speed and accuracy, and everyone still fights.
  - **The corpse budget is not built:** no managed lever exists. Native's agent-to-corpse removal (`0x5BC020`, dead
    more than 30 s) runs inside the serial agent pass, and only a cave can pace it (mega_battles.md, lever C).
    `BannerlordConfig.NumberOfCorpses` only caps how many static corpses stay, not when the removal happens. Fading
    bodies out early would empty the field the war marks want kept.
  - **`combat_wound_hand_visual` stays 0.** The bisect's blame was wrong (the disarm pick-up was the crash), but nothing
    has shown `MBAgentVisuals.ApplySkeletonScale` safe on human agents. Native calls it only for a horse's mount sit
    bone. It needs one measuring battle with a maimed lord on the field before it ships.
  - **Lasting wounds' rare rows** (`combat_lasting_wounds_rare`):
    - **Deafness:** from a heavy blunt blow to the head. A formation led by a deaf captain hears its orders late (its
      men's `AiMovementDelayFactor` x1.2; captains are checked every 5 s).
    - **Burns:** from fire (a blow with `WeaponFlags.Burning`). A burned hand handles x0.9; no native burn tattoo exists.
    - **Blindness:** both eyes lost. An AI lord fights blind: blocks and parries x0.35, aim x2 worse, slower feet. The
      player is never blinded: his second eye wound scars the brow instead. "Retire from the field" is left to the
      party code.
  - **Rigid stand-ins** (`combat_wound_props`, `CombatWoundProps.cs`): native prefabs on a bone through
    `AddPrefabToAgentVisualBoneByBoneType`, scaled from the prefab mesh's bounding box to a size in metres.
    - an eye patch and a blindfold (`hawk_strap` on the head);
    - a hook (`kitchen_hook` on the hand) and a peg (`bd_wood_stick_a` on the calf), only where
      `combat_wound_hand_visual` hides the part.

    The lines are in `cwe_combat_clips.txt` (`prop.*`) so they can be tuned without a build, and they want an eye
    check.
  - **Deck footing** (`combat_deck_footing`, `CombatDeck.cs`). On a War Sails deck (`AgentNavalComponent.SteppedShip`),
    a footing load (the deck's tilt from 4 degrees, full at 16; the hull's angular speed from 0.05 rad/s, full at 0.3)
    works like wading: feet to x0.85, swings x0.95, wind spent x1.6 and regained x0.65. A calm deck is like land.
- **Clip names** come from `ModuleData/cwe_combat_clips.txt` (the sector clips' pattern and names, CombatAnims' clips), so the import's clips drop in by name.
- **Still waiting**: the 360-degree anchor clips (the editor import); a chamber block clip; prosthetic meshes; blindness, deafness and burn scars from 7.5.
