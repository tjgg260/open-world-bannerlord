# battle_lod: why forcing an agent's LOD crashed Agent_renderer, and the fix (vc14, 2026-11-30 / 12-01)

Switches `battle_lod` and `battle_lod_world_min_agents`, both at 0 since 10-25. The crash: `Native+0x59F640` in
Agent_renderer, run 20261025_105655 (the open-world variant, a 132-man party spawning 283 m away). Read from the installed
`TaleWorlds.Native.dll` (2026-11-14), with `tools/re`'s `regmap.py`, `disfn.py` and `callers.py`, and RTTI.

## The crash address in today's DLL
The DLL changed on 11-14, but the Agent_renderer code only moved: the 10-25 notes' landmarks shift by exactly **+0xEE0**:
- the culling distance test, old `0x59FB07..66`, is now `0x5A09E7..A46` (camera distance² minus radius² against the view);
- the visibility bitmask, old `0x59FB72`, is now `0x5A0A52`;
- the record's LOD copy, old `0x59AFFE`, is now `0x59BEDE`.

So the crash is today's **`0x5A0520`**, which lands exactly on an instruction start. It is in the per-view worker job
(`0x59F6C5..0x5A1164`, a parallel chunk):

    0x5A0507  mov r15, [r8+r9+8]            ; begin of the agent record's vector of mesh items (0x68 bytes each)
    0x5A0520  movsxd rcx, [r14+r15+0x60]    ; item's handle  <- the fault: r15 points at a freed or moved buffer

The vector lives at `+8` of the agent's record slot (pool `renderer+0x2C68`, stride 0x68). A worker walking it faults when
the buffer is freed or reallocated under it.

## Who frees it: our LOD call
`MBAgentVisuals.SetAgentLodZeroOrMax` (MBAPI id 302) is `0x6EA470`:
1. `[[[vis+0x8B8]+0x298]+0x250]->vt[0x168](makeZero)`: the entity's skeleton (`+0x298`) and a sub-object (`+0x250`),
   **with no null check**. Native's own `set_skeleton` (`0x6E9680`) checks both.
2. `vis+0x92C = makeZero ? 0 : 8`.
3. A tail call to `0x59B330`, which puts the agent in the re-register set (`renderer+0x2B88`, under the mutex at `+0x2BE8`).

Agent_renderer (RTTI `.?AVAgent_renderer@@`, a Game_scene_controller, vtable `0xB1CE88`) drains that set at the start of
each of its render-prep entries: vtable slots `0x5A3620`, `0x5A15A0`, `0x5A16D0`, and `0x59D760` → `0x59D770`. The drain is
`0x59D2D0`, **without the mutex**. For each agent, `0x59B3D0` frees the old record's mesh-item vector (`0x5666C0`, the slot
set to −1) and builds a new one.

A rebuild therefore frees an **existing, visible** agent's vector. Another view's worker job (the main view, shadows,
reflections), still walking the vector, then reads freed memory, which is exactly the fault above.

## Why native survives it and we didn't
About 40 native engine sites rebuild live agents through `0x59B330`: wield, sheath, mount, `add_mesh`, `add_child_entity`,
`set_skeleton` and so on. Each one is a single agent, now and then. Spawning queues many, but a new agent has no record
yet, so nothing is freed. The old BattleLod forced up to **800 live agents per 0.25 s update**: whole crowds turning coarse
in one frame. That made hundreds of live-record frees in one render prep, against the other views' jobs. The 10-25 case
did this to a party one frame after its records existed. The managed side can't serialize native's views, so the fix is
to stay at native's own rate and shape.

## The fix (branch `claude/vc14-battle-lod-1201`; both switches still 0)
`Gameplay/Logic/BattleLodRules.cs`, tested by `BattleLodRulesTests`:
- **At most 2 LOD changes per frame** (about 120 a second). A 2000-man field still turns coarse in under 17 s. Every frame
  visits 200 agents with cheap distance checks.
- **Never on an agent without a skeleton**, because step 1 above reads it unchecked. Also never on an unsettled agent
  (`AgentLodGuard`: 5 s after a build, mount or rebuild, and not mid-mount) or one fading out.
- The hysteresis is unchanged (coarse past 160 m, full within 90 m), and only agents made coarse here are set back.

## Not established offline
- **Whether the views' render-prep tasks really overlap.** A native debug switch, `[[0xDA2298]+0x380]`, runs them
  synchronously, which implies they are normally async. The fault site supports this, but no trace shows two views at once.
- **What `vt[0x168]` does with LOD 8.** Native itself only ever passes 0.
- **The +0x250 sub-object**, which can't be checked from managed code. The skeleton check covers the case native guards.

## The proof (one on/off pair, in the next batch after the user's vc14 session)
- **Battle arm:** a battle over 1200 agents, with reinforcements arriving beyond 160 m, and `set:battle_lod=1`.
- **Open-world arm:** `set:battle_lod_world_min_agents=1`, with a party spawning beyond 160 m.
- **Read:** the counters, no `cwe_crash.txt`, no rgl fatal, and frames per 360 m window.
- **If it still crashes:** the cause is the views' overlap itself. Drop the feature: its gain is 1-3 ms of render-thread
  wait, and the alternative is an engine patch to `0x59B3D0`'s free.
