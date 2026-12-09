# Engine patch plan: foot speeds above native's ~1.0 MaxSpeedMultiplier

**Status (2026-10-19 10:22): NOT NEEDED.** Measured on an open, flat line, the engine has no speed limit. The
player ran 6.09 m/s at 1.0, 6.69 at 1.1, 7.13 at 1.2, 7.58 at 1.3 and 8.59 at 1.5, tracking its forward speed of
6.2 m/s times the multiplier. The "dead stop past ~1.1" in the tables below was the test pinning the player against
the town's walls (it ran to and fro on one line). Kept for the RE notes. Before that finding: a plan only; nothing
is patched. It is applied only if `play:movement`'s speed ladder shows the engine
holds speed back above ~1.0. RE of TaleWorlds.Native.dll, image stamp `0x6ac88eb2` (v1.5.5.124170, the build
NodeCapPatch checks), 2026-10-18. Tools: `tools/re/regmap.py`, `disfn.py`, `fieldref.py`, `callers.py`, and the
scratch scan `clampscan.py` (below).

## Why the question

The stat model (SandboxAgentStatCalculateModel) sets MaxSpeedMultiplier to 0.7 plus athletics, capped at the
athletics-300 value. For a man that is never much above 1.0. Our `move_speed` and the sprint multiply it, so a fast
hero sprinting asks for ~1.3-1.5. The first sprint runs crashed. That crash was the combat HUD (`CombatHudVM.BarWidth`,
fixed in claude/combat-anims 293c25a), not the engine, but whether the engine clamps or mishandles speed above 1.0 is
still open.

## The data path (read from the code)

1. **Managed:** `Agent.UpdateAgentProperties` -> `AgentDrivenProperties.UpdateDrivenProperties` (the stat model and
   our postfixes) -> `IMBAgent.UpdateDrivenProperties(agent, float[98])`.
2. **Native entry** (scripting id 250 `enm_IMono_MBAgent_update_driven_properties`; `regmap.py` -> stub
   `0x6e1740` -> `jmp 0x5da1c0`): `0x5da1c0` copies `values[i]` to `agent + 0x2e8 + 4*i` one by one, **without a
   clamp**. Then it re-reads a few fields and calls `0x5f4a80` and `0x681940` (refreshes). The speed fields:

   | Property | Index | Agent offset |
   |---|---|---|
   | TopSpeedReachDuration | 86 | `+0x440` |
   | MaxSpeedMultiplier | 87 | `+0x444` |
   | CombatMaxSpeedMultiplier | 88 | `+0x448` |

3. **Into the live multipliers:** `0x8523a0` (an agent virtual, reached through the pointer table at `0xcf8270`)
   copies `+0x444 -> +0x220` and `+0x448 -> +0x228` (`0x852425..0x852440`), then calls `0x854450`. So `+0x220` is
   the live walk/run multiplier and `+0x228` the combat one.
4. **A setter with a cap:** `0x852480` (pointer table `0xcf82b0`) sets index 0 (`+0x444`) to `min(value, +0x224)`,
   and index 1 (`+0x448`) uncapped: `comiss xmm2, [r8+0x224]; movss [r8+0x444], xmm2; jb; movss [r8+0x444], xmm0`.
   This is a second path, not the one `UpdateDrivenProperties` takes, but it shows that native keeps a ceiling at
   `+0x224`.
5. ~~The switch to combat speed at `0x84bec0`~~: **not movement** (read through its chunk 2026-10-19). It's an audio
   soft-clip over a sample buffer, `out = x*(k+1)/(k*|x|+1)` with `k` from a drive amount at its object's `+0x220`
   (the 1.0 compare guards `k = 2v/(1-v)`). The object only shares the offsets. No speed cap is known yet.
6. **Locomotion readers of `+0x444`:** `0x869ed0` (`mulss xmm6, [rcx+0x444]`), `0x86a018` (3 reads), `0x86b129`
   (5 `mulss`), `0x871b3c`; and `0x873170` writes it. `clampscan.py` found no `minss`, `maxss` or compare within 24
   instructions after any of these reads, so they scale speed without capping it.

## Measured (2026-10-19): the engine gives out at ~6.85 m/s

`play:movement`'s ladder, the player alone, straight runs:

| MaxSpeedMultiplier | Engine `GetMaximumForwardUnlimitedSpeed` | Ground speed |
|---|---|---|
| 1.00 | 6.20 | 5.65 m/s |
| 1.10 | 6.82 | 3.96 m/s (already falling off) |
| 1.12 | 6.94 | 0.18 m/s |
| 1.14-1.20 | 7.07-7.44 | 0.02-0.20 m/s |

The engine's own speed scales cleanly with the multiplier, at 6.2 m/s times it, with no clamp: the speed limit equals
the unlimited speed and the movement mode stays Land. But the man stops moving once the asked speed passes ~6.85 m/s.
So the limit is in the locomotion, not in the stats: the run clips can't be driven that fast. One guess that fits
6.85 is a ~6.25 m/s run clip with a 1.1 cap on its play rate, beyond which nothing is chosen and nothing moves.
Native heroes never reach it: the stat model caps them near 1.0.

**Now in managed code:** `MovementFeel.EngineSpeedCap = 1.08` (~6.7 m/s). Our speed-up and the sprint never take a
man's multiplier past it. With `move_speed` 1.15 the run is ~0.88, so the sprint's real gain is ~1.22x, not 1.29x.

**Step 2 now:** find the locomotion's speed or rate limit, not a stat clamp. Where to look:
- where the movement system turns the asked speed into a clip play rate, around `0x854450` (called after the
  multipliers are set in `0x8523a0`), and the readers of `+0x220` in `0x85xxxx-0x87xxxx`;
- `minss` / `comiss` against constants near 1.1 (`0x3F8CCCCD`) or a speed near 6.85 in those functions.

The patch would raise that limit in place (the constant or the compare), behind `speed_cap`, and the ladder should
then track the multiplier past 1.2.

## Step 1: measure (play:movement's speed ladder)

The ladder sets the player's MaxSpeedMultiplier to 0.95, 1.0, 1.05, 1.1, 1.2 and 1.3. Each step is logged before it
is applied. At each step he runs straight 4 s, and the test records his steady ground speed.

- **Speed keeps rising** with the multiplier (ratio to the 0.95 step within ~10 % of the multiplier's ratio up to
  1.3): no cap. **No patch.** The sprint and `move_speed` stand as they are.
- **Speed flattens** from some step on: a cap exists. Go to step 2.
- **The game dies** at a step: the log's last "speed ladder: ... next" names the step. Read the crash
  (`rgl_log_<pid>.txt`; a minidump if the watchdog kept one, with `minidump_stack.py`) before patching anything. A
  crash is not a clamp, and the fix may be in our code.

## Step 2 (only if it flattens): find the clamp

1. Disassemble `0x84bec0` through its chunk (follow the jumps past `0x84bef8`; `disfn.py` with an explicit length).
   Look at what the `comiss` with 1.0 guards: a `minss` with that constant, or a branch that stores 1.0 into `+0x220`.
2. If that isn't it, scan the readers of `+0x220` inside the agent's code (`0x84xxxx-0x87xxxx`; the hits outside are
   other structs that use the same offset) and of `+0x224` (where the ceiling is set) for a `minss` or stored
   constant.
3. Confirm by watching `+0x220` change after a stat refresh: a small Harmony probe reading the agent's memory via
   `Agent.GetPtr()` + offset, logging it, behind a test switch. That is read-only, no patch.

## Step 3 (only if a clamp is found): the patch, in NativePatcher's in-place pattern only

- **Where:** in `NativePatcher` (or a sibling `SpeedCapPatch` like `NodeCapPatch`), applied at module load.
- **Checks:** the image stamp must equal `0x6ac88eb2`, and the original bytes at every listed instruction must
  match, all or nothing. Otherwise it logs "speed cap patch: skipped (stamp/bytes differ)" and leaves the engine
  alone.
- **The change, same length, in place:**
  - a `minss xmm, [rip+disp32]` against 1.0: re-point the `disp32` at an existing `.rdata` float that is higher (2.0,
    or 10.0 for no practical cap; find it with a scan of `.rdata` and list its RVA in the patch table). One 4-byte
    write, and the instruction's length is unchanged;
  - or a stored immediate (`mov dword ptr [reg+0x220], 0x3f800000`): change the imm32 to the new ceiling's bits;
  - or a `jb` / `jae` that keeps the cap: invert or NOP it (same length: `0x72 xx` <-> `0x73 xx`, or
    `0x0F 0x82 rel32` -> `0x0F 0x83`).
  - No detours, no new code, no allocations.
- **Switch:** `native_patches.txt` `speed_cap=2.0` (off when absent). `BattleSettings` exposes it so play tests can
  turn it on; `MovementFeel` caps its own multipliers at the patched ceiling.
- **Test:** the same speed ladder, with the patch on (ground speed now tracks the multiplier past 1.0) and off
  (unchanged from step 1); play:movement's sprint check with `move_sprint_speed=1.5`; a big battle (2000) to make
  sure nothing else reads the cap.

## Open questions

- What `+0x224` holds for an agent (the setter's ceiling): written where, and from what? The `fieldref.py` hits for
  `+0x224` near the agent code are byte flags in other structs (`0x5d1150`, `0x679110`), so the agent's own writer
  is still to find.
- The animation side: native locomotion isn't a channel-0 action (play:movement reads `act_none` while running), so
  whether the run clip plays faster with speed can't be read from `GetCurrentActionProgress`. If the feet slide past
  ~1.2, the clip rate lives in the movement system (around `0x854450`, called after the multipliers are set), and
  that would be a separate plan.

## clampscan.py

`tools/re/clampscan.py`. For every float read of `[reg + disp]` it prints the
`minss`/`maxss`/`comiss`/`ucomiss` within 24 instructions after, with the values of RIP-relative float constants.
Usage: `clampscan.py <dll> 444 220`.
