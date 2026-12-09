# R-153 Call your horse (`horse_call`, 0)

Owner: medieval-research lane. Asked 2026-12-01 ~22:5x by the user in playtest: "You should be able to call your horse with a button
and it return to you like KCD2". Status: built at 0, offline tests only.

## 1. The player moment

"I step out of the inn and whistle. Somewhere past the well my horse whinnies back, and a moment later it trots round the corner,
slows to a walk and stops beside me."

Pillar: **the body as the interface** (and systems shown in the world). No menu, no marker: a key, a whistle you hear, an answer
you hear, and the horse you see coming.

## 2. What it does

- **The key**: `horse_call_key` (Q by default; pad: hold LB and LT, D-pad up; in Options > Keys with the mod's other keys, rebindable). On foot, outdoors (not in an
  interior pocket), not in a conversation or a fight menu. A press while mounted, or with no horse in the equipment, does nothing.
- **The whistle**: our own two-note whistle (`ModuleData/Sounds/cwe_horse_whistle.ogg`, made by `tools/audio/make_whistle.py`: synthesized,
  no outside asset) at the player. The horse answers with a native neigh (`event:/voice/combat/horse/0N/neigh`) where it is, 0.6 to 1.2 s
  later, if it heard (within `horse_call_range`, 300 m).
- **Which horse**: the one the player last rode in this mission (tracked each tick). If it is gone (faded, killed, left behind by a load),
  the player's equipped horse and harness come in from out of sight (below).
- **The way back** (rules: `Party/HorseCallRules`, xUnit `HorseCallRulesTests`):
  - Heard and the navmesh has a path (`Scene.GetPathDistanceBetweenPositions`) no longer than 2.5 x the straight line + 40 m: it comes on
    its own feet, `SetScriptedPosition` to a spot 2.5 m to the player's right (re-aimed when the player moves more than 3 m).
  - Its pace by the distance left: canter (7 m/s) beyond 60 m, trot (3.5 m/s) beyond 15 m, then a walk (1.6 m/s), so it slows and stops.
  - Arrived within 2.5 m: scripted movement off, it stands; a soft neigh.
  - Out of range, no path, or stuck (less than 1 m closer in 6 s): it comes **from out of sight**. The first spot behind or beside the
    player, 40 to 120 m out, on the navmesh and hidden from the player (`PartyPresence.Hidden`), takes it (a move for an existing horse,
    a spawn for a missing one), and it trots in from there. Never a jump in view: with no hidden spot it tries again each second, and after
    60 s gives up ("Your horse does not come.").
- **Protection**: the called horse is the player's horse for `Scouts` (never routed or faded as a loose mount).
- One whistle at a time; a second press within 3 s is ignored; a press while it comes re-aims it.

## 3. Cost

Nothing per frame while idle (one key read). While a horse comes: a distance check each frame and a re-aim at most every 0.5 s. One path
query per whistle. Memory: one small sound file (~20 KB).

## 4. Proof plan
- xUnit: pace by distance, the walk-or-out-of-sight choice, the stuck rule, hidden-spot candidates (behind first, in the range), arrival,
  the cooldown.
- Run word `play:horse_call`: dismount, walk 80 m away round a building, press the key (the word presses it as a player would: the key
  event, not a call to the code); the log shows the whistle, the answer, the pace changes and "arrived" with the distance; a shot of the
  horse standing beside the player. Second leg: the horse removed, the key again: it comes from out of sight (the log names the hidden
  spot and that the player could not see it).

## 5. Risks
- **Riderless pathing speed**: a riderless mount's scripted speed may ignore `SetMaximumSpeedLimit`; the run reads the real speed.
- **The key, 12-03**: N went to R-148 greet on vc17 (player_greet_key=N), so the default is Q: no native mission key (CombatHotKeyCategory, GenericGameKeyContext, decompiled 1.5.6) and ours only in free-camera orders. To be confirmed in game by the key audit (`play:things_keys`, which lists Q). The pad: native binds all four D-pad directions in missions (down crouch, left character view, up cheer, right push-to-talk) and our map already uses up/left/right alone, with LB and with LT; down in any layer would also crouch. So a fourth layer, LB and LT held together, with D-pad up (cheer: nothing in the world).
- **Pad**: every D-pad combination the mod uses is taken; a pad binding needs a decision (hold D-pad left, the scout's key, is the
  candidate). Keyboard only for now.
- **Roads first**: the engine's path is the navmesh's shortest; it does not prefer roads.

## 6. Not checked
Everything in game.
