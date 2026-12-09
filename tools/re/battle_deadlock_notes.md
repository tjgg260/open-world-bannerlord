# Battle deadlock at ~8,400 fighting agents (static RE, TaleWorlds.Native.dll stamp 0x6ac88eb2)

Hang log analysed: `runs/1013_102756/cwe_log.txt` (session scratchpad), samples 10:19:24 to 10:20:15. All RVAs are
`TaleWorlds.Native.dll` RVAs.

## Conclusion (short)

This is **not** a lost job or a full job queue. It is the **third per-frame paged allocator in the same family** as the
matrix scratch allocator at `engine+0xC28`. This one is the **bone-mapping (palette index) allocator at `engine+0x9D0`**:
32 pages x 2048 uint32 = **65,536 entries per frame**, with no bounds check. Above that, the page index reaches 32 and
`pages[32]` / `notReady[32]` alias the `notReady[]` bytes and the following fields. The next allocation that lands on
a page whose `notReady` byte was overwritten with pointer bytes spins forever.

All ~30 workers are **busy-spinning** in that loop (`0x6A264..0x6A269`), not idle. The main thread is in the
scheduler's "help or wait 1 us" loop and waits for the scene-render task that contains `Agent_renderer`'s parallel jobs.

Fix: raise the allocator's page shift from 11 to 14 (11 sites, listed below). That gives 524,288 entries, the same as
the patched matrix allocator.

Separate finding: the existing `scratch` site **`0x1C3A41` is wrong**. Its `0xD` is a render-thread **message id**, not a
shift. See the section on it below.

## 1. What the main thread waits on

Main thread stack, resolved (outermost first):

| Frame | Function | What it is |
|---|---|---|
| `0x229437` | `0x229xxx` | job-system thread loop (main thread runs frame tasks) |
| `0x2675C` | `0x26730` | `rglFrame_move_task` vtable slot `+0x68` (execute); RTTI `.?AVrglFrame_move_task@@`, vtable `0xA73158` |
| `0x3489C` | `0x344A0` | engine frame: submits/waits frame jobs, then calls `0x7DD60` |
| `0x7E14E` | `0x7DD60` | renders all views (strings `"Overlay"`, `"temp_output_buffer"`), calls `0x269370` per view |
| `0x269386` | `0x269370` | thunk: `call [view->vtbl+0xE0]` |
| `0x34956E` | `0x3493E0` | `rglScene_view` vtable slot `+0xE0` (vtable `0xB05060`), the per-view render |
| `0x34A21F` | `0x349B40` | scene-view render body (`"screen_shot_rt"`). It first calls `0x1A4380` (launches the scene's async render-prep tasks), then `0x1A9700` |
| `0x1A9B10` | `0x1A9700` | scene render-list stage, calls `0x1B8750` |
| `0x1B9077` | `0x1B8750` | `wait(scene+0x995E0)`, then `wait(scene+0x995E8)` (`0x1B9051..0x1B90A8`) |
| `0x44E64` | `0x44DD0` | `TaskScheduler::wait(job)` |
| `0x2C987` / `0x2C8EB` | `0x2C920` / `0x2C840` | `job->event.wait()` → `_Cnd_timedwait` |

**Wait primitive (`0x44DD0`)**: `while (!job->vtbl[0x70](job)) { if (!scheduler(0x44FC0)->vtbl[0x20](try_run_one)) job->vtbl[0x88](wait); }`.
- The done flag is `byte [job+0x18]` (default `IsDone` is `0x29530`).
- The event is `{mutex at job+0x28+0x48, condvar at job+0x28, signalled byte at job+0x28+0x98}`. `0x2C920` takes the
  mutex and calls `0x2C840`, a `_Cnd_timedwait` with a **1 µs timeout** (`_Xtime_get_ticks + 10`).
- So the main thread polls: run any queued job, otherwise sleep ~0. It never blocks permanently on the condvar. Every
  sample lands in the kernel wait only because that is where it spends its time.
- The job is completed by the job runner (`xchg byte [job+0x18],1`, then `0x29410` signals the event; compare the
  synchronous path at `0x1A5944`).

**The awaited task**: `scene+0x995E0` is created in `0x1A4380` at `0x1A574E..0x1A5831`. It is a std::function job
(`0x54F90`) with invoke `0x1CCFF0` and manager `0x1CD080`, submitted with `0x447F0` to the scheduler at `[0xD9A130]`.
- Its body loops over the scene's render-listener vector `[scene+0x348..+0x350]` and calls each listener's `vtbl+0x20(scene, view)`.
- One listener is **`Agent_renderer`** (RTTI `.?AVAgent_renderer@@`, vtable `0xB1AEC0`). Its slot `+0x20` is **`0x5A2CD0`**.
- `0x5A2CD0` launches 4 sub-jobs (`0x54F90`/`0x447F0` x4), then waits for them with `0x44DD0` (return `0x5A2FD2`).
- One sub-job is `0x5A6CC0` → parallel-for `0x1D6570` over the agents. Its chunk runner is `0xDF570`/`0xDF870` and its
  per-chunk body is `0x5A0290` → `0x59E7E5` (per-agent mesh loop), which calls `0x61860` for each skinned mesh.
- The worker stack with `0x1CD047 ← 0x229241` is that task's invoke, running on a worker. Inside it, `Agent_renderer`
  is waiting at `0x44E45` while helping run its own parallel chunks. **The task was dequeued and is running**, so
  nothing was dropped.

`scene+0x995E8` (invoke `0x1CCFA0` → `0x1C7AB0`) is the second task; the main thread never gets that far.

## 2. What the workers are doing (not idle)

Merged worker stacks (x3, x6, x4, x14, x1, x1, x1, x1; that is all of them):

```
0x6A264/0x6A267/0x6A269  spin loop   movzx eax,[rbx]; test al,al; jne 0x6A264
0x61F5D   0x61EC9 (chunk of 0x61E80)  calls 0x63850 → tail-jumps to 0x69F60 (bone palette build)
0x619DE   0x61860   per-mesh render prep (skinning)
0x59FBBB  0x59E7E5  Agent_renderer per-agent mesh loop (four call sites of 0x61860)
0x5A033A  0x5A0290  parallel-for chunk body
0xDF8A8   0xDF870   parallel-for chunk runner (lock xadd range counter, call body, lock dec pending)
0x2294D6 / 0x229241  worker job loop (job->vtbl[0x68] = execute)
```

The "idle at `0x59FBBB`" reading in the brief was the first TaleWorlds frame **below** three deeper frames; the real
RIP is `0x6A264..0x6A269`. These threads use 100% CPU. That is also why frames were already 100-140 ms before the hang.

Other threads are normal idle waits and play no part in the hang:
- `0x2C8EB ← 0x46F80` / `0x17CA52`: service threads in the same timed condvar wait
- `0x55BF0` / `0x5005E ← 0x4714B`: service threads
- `0x471D5`: spare workers in `WaitForSingleObject` on the job semaphore
- `0x83Exxx` / `0x9Bxxxx`: render/driver threads

## 3. The capacity limit: bone-mapping allocator at `engine+0x9D0`

`0x69F60` (per skinned-mesh "skin palette" object `rdi`, 0x58 bytes, hung off `mesh+0x258`):
- Skips the object if it already ran this frame (`[rdi+0x28]` vs frame counter `[[0xD9A138]+0x28C]`).
- Allocates `[rdi+0x18]+[rdi+0x1C]` matrices in the **matrix allocator** `engine+0xC28` (`0x6B3F0`); the base goes to `[rdi+0x30]`.
- If the mesh has a bone remap table (`[rdi+0x10] != 0`), it builds a slot→matrix-index table of `r12 = (int8)[rdi+0x44]`
  entries. It allocates `r12` uint32 entries in the **bone-mapping allocator** (`0x6A1A1..0x6A27F`) and stores the base
  in `[rdi+0x2C]`. A mesh without a remap table just gets `[rdi+0x2C] = [rdi+0x30]` (`0x6A318`).
- The base reaches the render item at `0x62110` (`item+0x10`, a full dword; `item+0x4C` = "has remap").
- The GPU reads the flat buffer `"global_bone_mapping_buffer"`.

Allocator layout (constructor `0x1C84F0`, destructor `0x1C7FB0`, built at `0xC81A7` as `engine+0xB8+0x918`):

```
struct PagedScratch32 {            // stride 0x128, two of them (double buffer)
  int   cursor;                    // +0x000   (lock xadd)
  void* pages[32];                 // +0x008
  byte  notReady[32];              // +0x108   ctor sets 1; set 0 after the page is allocated; never reset
};
engine+0x9D0  buffer 0
engine+0xAF8  buffer 1
engine+0xC20  int current         (flipped and the new cursor zeroed in reset 0xD43C9..0xD43FA, via r9 = engine+0xB8: +0x918/+0xB68)
engine+0xC28  matrix allocator (same struct; its index is at engine+0xE78)
```

Page = `0x2000` bytes = 2048 uint32 (shift **11**), so **65,536 entries/frame**. There is no check that
`cursor >> 11 < 32`.

**How the overflow becomes a permanent spin** (`0x6A1DC..0x6A279`):
1. With `cursor >= 65,536`, page `32` is read from `pages[32]`, which is `notReady[0..7]` read as one qword. Pages 0..7
   are allocated and ready by then, so the qword is 0. The thread allocates a new 8 KB page and `lock cmpxchg`es its
   **pointer into `notReady[0..7]`**.
2. It then clears `notReady[32]`. In buffer 0 that is the low byte of buffer 1's cursor. In buffer 1 it is the low byte
   of `engine+0xC20`, the current-buffer index, which flips the double buffer mid-frame. Higher overflow pages walk on
   into the matrix allocator at `+0xC28`.
3. From then on, any allocation that lands in pages 0..5 of that buffer finds `pages[i] != 0` and `notReady[i]` =
   non-zero pointer bytes. It spins at `0x6A264` forever. The pages are never freed and the flags are never reset, so
   the next frame that uses this buffer (cursor reset to 0) deadlocks every worker. The main thread then waits forever
   for `scene+0x995E0`.

The 2x matrix patch caused this. Vanilla needs 262,144 matrices before 65,536 mapping entries, so the matrix allocator
was the first wall (~9,500 idle agents). With the matrix capacity doubled, the mapping allocator is now the first wall.
- Overflow at ≤ ~9,700 agents + mounts + corpses means at least ~6-7 mapping entries per animated skeleton per frame.
- That is plausible: only meshes with a remap table use it, at up to 127 entries each.
- Fighting agents are animated and at higher LOD than the idle crowd in `agenttest`, so they use more than idle ones.

### Job system checked, no limit found
- `0x447F0` submit: if on a worker, push to its local queue (`0x45820`, std::deque with 32-entry blocks, grows through
  `0x45B20`); otherwise push to the global queue (`0x45360`/`0x45A00`). Then `ReleaseSemaphore` in a retry loop.
- Both queues are growable, with no fixed capacity, and the hang shows the task running. The hypothesis of a dropped
  job or a counter that never reaches zero is refuted.

## 4. Proposed patch

### 4a. Bone-mapping allocator: shift 11 → 14 (8x, 524,288 entries, matching the patched matrix allocator)

Every site that encodes this allocator's page geometry. Format as in `native_agentpool.txt`:
`site rva field_offset size old a d b bytes ; tag ; disasm`, with new = b because a = 0.

```
site 6a1e8 2 1 b 0 1 14 c1e80b ; bonemap ; shr eax, 0xb          (first page = cursor >> 11)
site 6a1f1 3 1 b 0 1 14 49c1ef0b ; bonemap ; shr r15, 0xb         (last page)
site 6a22a 1 4 2000 0 1 65536 ba00200000 ; bonemap ; mov edx, 0x2000   (page bytes 8 KB -> 64 KB)
site 6a298 2 1 b 0 1 14 c1e90b ; bonemap ; shr ecx, 0xb          (copy: first page)
site 6a29b 2 1 b 0 1 14 c1e80b ; bonemap ; shr eax, 0xb          (copy: end page)
site 6a2b2 2 1 b 0 1 14 c1e00b ; bonemap ; shl eax, 0xb          (copy: offset in page)
site 6a2fb 2 1 b 0 1 14 c1e90b ; bonemap ; shr ecx, 0xb          (copy across pages: page)
site 6a302 2 1 b 0 1 14 c1e00b ; bonemap ; shl eax, 0xb          (copy across pages: offset)
site 1c3ff1 2 1 b 0 1 14 c1eb0b ; bonemap ; shr ebx, 0xb         (GPU buffer size, rounded up to whole pages)
site 1c3ff6 2 1 b 0 1 14 c1e30b ; bonemap ; shl ebx, 0xb
site 1c4144 7 4 2000 0 1 65536 48c7856002000000200000 ; bonemap ; mov qword ptr [rbp + 0x260], 0x2000  (page bytes for the upload)
```

Do **not** touch `0x1C412C` (`mov dword [rbp+0x248], 0xC`): that is the render-thread message id "upload paged
buffer". Handler `0x1594E0` copies `min(pageBytes, remaining)` from each page, so it needs only `+0xB0` (page bytes)
and `+0xB8` (total bytes = cursor*4, `0x1C415D`).

These are all the code paths that touch the structure:
- writer: `0x69F60` (the only `add rcx, 0x9D0`)
- constructor `0x1C84F0` / destructor `0x1C7FB0`: page *count* 32, not affected
- reset `0xD43F0`: zeroes the cursor only
- upload `0x1C3880` (from `0xC2878`)

No CPU code reads the mapping back.

Cost: pages are allocated on demand, at most 2 x 32 x 64 KB = 4 MB, and the GPU structured buffer is at most 2 MB.
Shift 12 (2x, 131,072) or 13 (4x) also work with the same sites; 14 keeps the mapping capacity at least equal to the
matrix capacity, so the mapping can no longer be the first wall.

Risks:
- The index base goes to the GPU as a full dword (`0x62113`). I found no 16-bit packing, but I did not trace the
  shader-side instance layout. If a base above 65,535 renders wrong bones, the ceiling is in the instance-data packing.
  That would show as visual corruption, not a hang.
- Shift 16 broke the matrix allocator in the renderer (NATIVE_FINDINGS). Shift 14 here stays well below sizes this
  code already handles (matrix pages are 1 MB).

### 4b. Existing `scratch` site `0x1C3A41` is probably wrong; recommend removing it

`0x1C3880` builds a render-thread message for each buffer. The dword at struct `+0x98` (`[rbp+0x88]` there) is the
**message id** dispatched by `0x158C30` (`movsxd rdx,[rcx+0x98]; cmp edx,0x2E; jmp table 0x159E78`):
- `0xC` → `0x1594E0`: generic paged upload
- `0xD` → `0x1591B6`: bone-matrix upload, which transposes 64-byte matrices to 48 bytes. It uses only
  `+0xB0 >> 6` (matrices per page) and `+0xB8 >> 6` (total) and has no shift of its own.
- `0xE` → `0x159DF5`: `"Unknown render thread message: %d"`

The current table writes 14 at `0x1C3A41`. That turns the `global_bone_buffer` upload into an unknown message, so the
bone matrices are probably **never uploaded**. The page-bytes site `0x1C3A59` (0x80000 → 0x100000) already makes
`0x1591B6` correct for 1 MB pages. **Keep `0xD` at `0x1C3A41`**: drop that line from the generator
(`gen_agentpool.py`, scratch site list) and from `native_agentpool.txt`.

The 2026-10-12 15:42 screenshot shows the player skinned correctly. So either that run used `agent_scratch=0`, or most
skinned draws do not depend on this buffer (for example, only some LOD or GPU-skinning paths read it). Either way the
id must stay 13.
- Quick check: a close-up battle screenshot with the current table, compared with the line removed.
- This may also be what caused the shift-16 renderer crash noted in NATIVE_FINDINGS (the stale `[r15+0xE88]` matrix
  buffer).

## 5. If you want runtime proof (or an early warning)

At hang time, or every frame from managed code, read `E = *(void**)(N+0xD9E160)`:
- `int cur = *(int*)(E+0xC20)`. Bone-mapping cursors are `*(int*)(E+0x9D0)` and `*(int*)(E+0xAF8)`; the non-current
  one holds last frame's final count until the next reset. Cap = 65,536 (unpatched).
- `notReady` bytes are at `E+0x9D0+0x108` and `E+0xAF8+0x108`, 32 each. Healthy values are 0 or 1 only. Pointer bytes
  here (for example `notReady[0..7]` forming a heap address) confirm the overflow.
- Matrix allocator for comparison: cursors at `E+0xC28` / `E+0xD50`, index at `E+0xE78`. Cap = 524,288 with the scratch
  patch.

Logging the peak of both cursors in the stats line, as a percentage of capacity, would warn before the next wall.

## 6. Other members of the same unchecked family (next walls)

All share the same pattern: `lock xadd` cursor, page pointer array, `notReady` bytes, spin `movzx eax,[notReady]; test; jne`.

| Spin / clear site | Pages x per page | What | Agent-proportional? |
|---|---|---|---|
| `0x6A264` / `0x6A25B` | 32 x 2048 x 4 B | **bone mapping `engine+0x9D0`** (this hang) | yes |
| `0x6B4B0` / `0x6B4A2` | 32 x 8192 x 64 B | matrix scratch `engine+0xC28` (already 2x) | yes, ~27 per agent |
| `0x6C1F0`/`0x6C1B0` / `0x6C1E3` | 128 x 2048 x 16 B | per-view render-item list at `view+0x7BA0` (`0x6C140`, used by `"GPU Skinning Pass(%d)"` `0xD7840`) | yes (one per skinned mesh per view) |
| `0x6B5E7` | 128 x 2048 x 8 B | `engine+0xB8` buffer (uploaded as a second `"global_bone_buffer"`, `0x1C3B08`) | probably |
| `0x434140` / `0x434162` | 32 x 4096 x 48 B | allocator in `0x433F00` (131,072 entries) | unknown |
| `0xC9C38`, `0xD77E3`, `0xDA4C3`, `0x2230F7`, `0x270011`, `0x2723EB`, `0x30E96B`, `0x34FEE1`, `0x449911` | 128 pages | other render lists | unchecked |

If a future hang shows workers spinning on a `movzx eax, byte ptr [...]` loop next to one of these clear sites, it is
the same overflow.

## Confidence

- Diagnosis: **high**. The exact spin RIPs, the allocator layout and the overflow mechanics are all read from the code,
  and the main-thread wait chain is resolved to the `Agent_renderer` task.
- Patch sites: **high** for completeness of the CPU side. **Medium** for rendering correctness above 65,536, because
  the shader-side index width is unverified.
- `0x1C3A41` message-id finding: **high** for what the code does. Its visible effect needs the screenshot check.

# Frame cost at 10k

Inputs: `profile_10k.txt` (40 s, 205k samples, 10k fighting agents, frames 120-170 ms) and the rgl log of that run,
`C:\ProgramData\Mount and Blade II Bannerlord\logs\rgl_log_26900.txt` (**1.36 GB**). Static analysis only.

**Profiler caveat.** `SamplingProfiler` "stacks" mode scans the raw top 4 KB of stack for anything that looks like a
return address, so only the **first** caller in a chain is reliable. Later entries are often stale stack contents. For
example, `0x712B97` is a string-append fragment, and `0x209860`/`0x12C25A` are a morph-buffer function and an imgui
`"Debug##Default"` window. A real unwinder (`RtlVirtualUnwind`, as in `HangSampler`) would give exact chains.

## 1. Main thread, `0x1D6570` (16.9% self time)

`0x1D6570` is the engine's `parallel_for(begin, end, minGrain, fn)`:
- It runs inline if `n < minGrain`, or always if the debug flag `[[0xDA2298]+0x310] != 0`.
- Otherwise it splits into `min(workers, n/grain+1)` equal chunks.
- It allocates and submits one job per worker in one batch (`0x44950`: local queue push plus one `ReleaseSemaphore`),
  then runs chunks itself (`0xDF570`).
- It then **busy-spins** until every chunk is done: `0x1D6AD1: mov eax,[rbp+0x50]; test eax,eax; jne 0x1D6AD1`.

So the 16.9% is the main thread spinning at the barrier while other threads finish their last chunks. The reliable
first caller is **`0x5AF560`**, which is native `Mission::TickAgentsAndTeamsAsync`:
- MB scripting interface id 571 `tick_agents_and_teams_async`, registered through the thunk `0x6F4770`, called from
  managed `Mission.OnTick` → `TickAgentsAndTeamsAsync`.
- It runs about **17 `parallel_for` stages per tick** (calls at `0x5AFD86`, `0x5AFFAD`, `0x5B009E`, `0x5B0390`, …, `0x5B1127`;
  grains 16/64/16/16/16/16/1/1/1/1/1/2/16/1).
- It also has **serial per-agent loops on the main thread**: `0x5AFE11..0x5AFEAC` call `0x5DFC10` for every agent in
  the Mission small-vectors P2 (`+0x103B920`) and P3 (`+0x103F908`). `0x5DFC10` → `0x5E0730` (`"Yell"`), `0x5F0FE0`,
  `0x5BC020`; these are the 3.0% / 1.5% / 1.1% main-thread items.
- The stage that matters most is `0x5B0390` (body `0x5CC1D0`): per-agent physics contact gathering (`0x6626A0`) — see §2.

## 2. `ntdll <- 0x228F90 <- 0x712B97 <- 0x48CA0` (~24% of every thread): a log flood, not frame pacing

- `0x228F90` is `rglThread::push_task` (vtable slot 0 of `rglPersistent_background_thread` / `rglWorker_thread` /
  `rglMessage_pump_thread`): lock the thread's mutex at `+0xF0`, push to the deque, `ReleaseSemaphore`, signal.
- `0x48CA0` is the rgl logger front end. It has a 64 KB stack buffer: vsnprintf, timestamp, heap-allocated
  `rglLogger_task` (vtable `0xAE6460`, execute `0x49D10`), then `push_task` to the single logger background thread.
- Every thread that logs queues up on that one mutex. That is the ntdll time.

What is being logged: **`"Possible spawn or teleport problem in scene %s. Too many physics contacts between agents
At intersection point (...)"`**, about **20,000 lines per second** during the 10k battle (18-25k per second in
11:19:46-59; 1.39M lines in the earlier 8.4k run).

Source:
- The agent-contact list sits in the contact-solver object at `mission+0x1044EC8`: count at `+0xB88`, pages at
  `+0xB90`. Absolute addresses are `mission+0x1045A50` and `+0x1045A58`, both covered by the existing `tail` sites.
- It holds 255 page slots of 64 entries x 0x64 bytes, with a hard cap at `0x3F80` = 16,256 contacts per frame.
  Producers are `0x6626A0` (two paths, `0x6637BF` and `0x6639D5`) and `0x66B4E0`.
- Once the cap is reached, **every further contact is dropped and `0x67B6C0` is called**.
- `0x67B6C0` builds a string with heap allocations and logs twice: `0x711B10` with `"%s At intersection point …"`,
  then `0x711750` with `"%s Check the log for details."`.
- With 10k agents in melee the cap is exceeded by thousands of contacts every frame, so thousands of log tasks per
  frame go through one mutex and one writer thread.

The same flood explains other chains:
- `ntdll <- 0x5CC1DD` (13.6% overall, about 18% per worker): the contact stage body logging. The logger frames are
  bigger than the 4 KB scan window, so the first return address found is the stage lambda.
- Much of the main thread's 16.9% barrier spin: the main thread waits on workers that are logging inside that stage.

Real idle shows as `ntdll <- 0x229190 <- 0x229150` (~20-26% per worker; `rglWorker_thread` waiting on its semaphore).
`ntdll <- 0x52290 <- 0x471A0` (7.6%) is the background/IO threads. The render thread (4072) is ~74% idle as well, so
this is not a GPU or present wait.

## 3. Why the workers look idle, and the engine knobs

- The work is parallel: Mission tick, `Agent_renderer`, scene render-prep and PhysX all use `parallel_for` or jobs.
  The workers lose their time to the log mutex and to the per-stage barriers (17+ per mission tick).
- The serial remainder on the main thread:
  - the per-agent `0x5DFC10` pass over P2/P3, about 6-8% of main-thread samples
  - PhysX simulate/fetch (5.9%)
  - managed code (jit + mscorlib, about 3%)
- **Thread count**: `0x441F0` creates `max(3, min(logicalCPUs-1, maxThreadCount))` `"Worker N"` threads plus
  `clamp(CPUs/4, 2, 4)` `"BackWorker"` threads. `maxThreadCount` comes from the **engine command line `/maxThreadCount N`**
  (parsed at `0x27E25`, stored at `scheduler+0xA4C`, default 0x1000). This needs no patch.
- **Debug switches**, default 0, leave as is: `[[0xDA2298]+0x310]` forces every `parallel_for` to run inline;
  `[[0xDA2298]+0x380]` runs the scene render-prep tasks synchronously.
- **Animation/visual LOD knobs** (managed-callable):
  - `MBAgentRendererSceneController.SetDoTimerBasedForcedSkeletonUpdates` (native `0x6E7810` writes
    `Agent_renderer+0x2B61`; I found no direct reader, so its effect is unconfirmed).
  - `MBAgentVisuals.SetAgentLodZeroOrMax` (`0x6E8B70`, forces LOD 0 or max per agent through `+0x92C`).
  - `IMBMission.set_pause_ai_tick` (pauses all AI, not a LOD).
- No native distance-based AI tick-rate threshold surfaced in the strings. The only `*_tick_rate` key is
  `"physics_tick_rate"` (engine config float, default 1.0, set at `0x10CE08`), semantics unverified.

## 4. Levers, ranked by expected gain at 10k

1. **Silence the contact-overflow warning.** Patch `0x67B6C0` (`48 8B C4 55` → `C3 8B C4 55`, a `ret` at entry).
   - Safe: all three callers ignore the result (`0x6638D1` → `add r14,0x40`; `0x663AE6` → `nop`; tail-jump `0x66B5FF`
     from `0x66B4E0`, whose callers `0x662A63`/`0x66329C` ignore `rax`). The contact is already dropped before the
     call, so behaviour is unchanged apart from the log.
   - Expected: removes the ~24% logger share on the main thread and most of the ~18-25% per worker. It should also
     shorten the `0x1D6570` barrier spin. Estimate: 120-170 ms → roughly 70-100 ms.
   - Confidence: **high** that this is the biggest single item; **medium** on the exact number.
   - It also stops the 1+ GB rgl log.
2. **`/maxThreadCount N` experiment** (no patch). With ~31 workers, every `parallel_for` fans out 30 jobs, each worker
   wakes through a kernel semaphore, and the barrier waits for the slowest of 31 equal chunks. Try N = 8, 12, 16, 24
   after lever 1. Expected 0-15%; low risk; confidence low to medium.
3. **Raise the contact cap** (correctness more than speed). Dropped contacts let agents overlap and can create more
   contacts next frame. 128 entries per page doubles the cap to 32,512 without moving the 255-slot page array.
   Change shift 6→7, page bytes `0x1900`→`0x3200`, cap `0x3F80`→`0x7F00` at:
   - producer `0x6626A0` path 1: `0x6637BF` (cap), `0x663818` (shr), `0x66382E` (page bytes), `0x663867` (shl)
   - producer `0x6626A0` path 2: `0x6639D5`, `0x663A36`, `0x663A4B`, `0x663A79`
   - producer `0x66B4E0`: `0x66B4F4`, `0x66B542`, `0x66B55E`, `0x66B59F`
   - readers: `0x679422`/`0x679427`, `0x679673`/`0x679678`, `0x67BFE2`/`0x67BFEF`

   The solver `0x679230` sizes its work arrays from the count (`0x6BF50`) and resets with `xchg [rdi+0xB88]`; clear is
   `0x5BB1F0` (255 slots). Risk is medium, since more contacts means more solver work, possibly some on the main
   thread (`0x67A010`/`0x67A445`, 3.2% + 1.7%). Measure before keeping it.
4. **Finer `parallel_for` chunks**, only if `0x1D6570` spin is still above ~10% after lever 1. Chunk size is
   `n / min(workers, n/grain+1)` (`0x1D65F9..0x1D660A`), so each thread gets one big chunk and the barrier waits for the
   slowest. Dividing by 4x workers would balance better, but the 7 bytes at `0x1D6605` can't hold it; it needs a code
   cave. Medium risk; gain unknown.
5. **Serial per-agent pass `0x5DFC10`** (P2/P3 lists) and PhysX on the main thread (~12-14% together). No safe static
   lever found; these are the next targets once the log flood and the barriers are gone. Re-profile with a real
   unwinder first.

Re-profile after lever 1 before going further. The current profile is dominated by the log flood, which hides the
real distribution.

# Late-battle stall (kills stop, 55 → 86 ms)

Input: `profile_late.txt` (main thread 32816 and two others look alike). Static analysis only.

## What the hot functions are

| RVA | Self | Subsystem | Notes |
|---|---|---|---|
| `0x404FB0` | 8.3% | **navmesh search-slot acquire (spin lock)** | The navmesh object allows only **8 concurrent searches**: `lock bts [nav+0x618+i*4]` for i < 8. A thread that finds all 8 taken loops; if `[nav+0x568]` is set it runs another job in between (`0x44FC0` → `vtbl+0x20`), otherwise it pure-spins. Each face stores 8 visited stamps (`face+0x40+slot*4`) and 8 parent pointers (`face+slot*8`), so the slot count is baked into the face layout and cannot be raised cheaply. **This self time is threads waiting for a slot**, i.e. more than 8 navmesh queries in flight at once. `0x6AF0D0` has the same loop inlined at `0x6AF6F0`. |
| `0x4DCF50` | 7.3% | **navmesh A\* path search** (face graph) | Early outs: start or target face missing → fail (`0x4DCFDB`); **different island id `face+0x128` → fail immediately (`0x4DD018`)**; direct navmesh raycast `0x4F93A0` succeeds → one-segment path. Otherwise it takes a slot and runs A\*. Neighbours are filtered by the face capability mask `face+0x134` and by an **excluded face-group list** (`0x4DD4B9..0x4DD503`; this is where disabled faces such as closed gates or barriers are skipped). **No expansion or node cap anywhere**: a search that cannot reach its target explores every face reachable from the start. |
| `0x6AF0D0` | 3.7% | path-following / path-recalculation helper | Called from `0x6B213D` inside the planner `0x6B18B0` → `0x6B18C8` → `0x6B1AF1` (debug string `"Recalculating the path: %d, current position: (%f %f %f), ignored: %s"`). It does several navmesh raycasts (`0x4F8F50`, `0x543540`), each taking a search slot (inlined acquire at `0x6AF6F0`). |
| `0x4DE00C` (← `0x4DD8D0`) | in the `0x404FB0` chain | another navmesh flood/search (nearest reachable point or area query) | Called from `0x4CB0D6`, `0x4F1636`, `0x6C06CF`; takes slots twice. |
| `0x5E0730` | 6.5% | **per-AI-agent decision tick**, serial on the main thread | Strings `"Yell"`, `"Debacle"`. Called from `0x5DFC10`, the serial per-agent loop in `Mission::TickAgentsAndTeamsAsync` (`0x5AFE11` / `0x5AFE80`). Gate at `0x5DFCE0`: agent `+0x560 == 1` (active) **and** `+0x568 == 1` (Controller == AI). It applies queued AI commands (dirty flags in the AI component `agent+0x888`: `+0x2258` scripted target → `0x6A5D20`, `+0x2280`, `+0x2288`) and runs the AI decision logic. **It runs for every AI agent, reserves included.** |
| `0x59CDF8`, `0x5A15AA` | 1.4-1.5% | `Agent_renderer` per-agent visual update (parallel-for chunks) | `0x59CDC0` is a `parallel_for` body reached through `0x5A738B`; `0x5A15AA` is in `0x5A1530`, next to `0x5A0847` (which calls `0x61860`). Rendering, not AI. |

## Who triggers it per agent

- The per-agent AI movement update is **`0x6A4900`** (AI component).
- It is called from the Mission-tick `parallel_for` body `0x5CC0E0` for each agent that passes all of: `+0x558 == -1`, `+0x568 == 1` (Controller AI), `+0x560 == 1` (active), `+0x8F0 == 0`, and `!0x5FACA0(agent)`. A second, serial call comes from `0x5B9C50`.
- `0x6A4900` → `0x6B18B0` (path planner; `0x6A5522`). The planner takes the target from the scripted position (flag `+0x2110` bit 0), the AI-state/use-object state (`+0x14D4`, `+0x14F8`), or the combat target (`0x6883F0`).
- It recalculates (`0x6B1AF1`) and calls A\* `0x4DCF50` through `0x6AE83F` → `0x6C05A0`.
- Because these are chunks of a `parallel_for`, the main thread runs some of them too, and its share of the slot spin shows up as `0x404FB0` self time.

## Does it scale with navmesh size?

- **Yes for searches that fail inside one island.** There is no node cap, so an unreachable target on the same island costs a flood of everything reachable from the start: up to the whole connected part of the 3.5M-face mesh.
  - "Same island but unreachable" includes targets behind excluded face groups (closed gates, disabled faces) or faces the agent's capability mask forbids. The island-id precheck ignores both, because the island id comes from the static bake.
  - This matches the earlier note that the settlement centre is a walled interior, so trust only the planned path distance.
- **No for targets on a different island**: the `face+0x128` compare at `0x4DD018` fails instantly, before a slot is taken.
- Far but reachable targets cost roughly in proportion to the corridor explored. That is cheap in open terrain and expensive in town mazes.

## Is it driven by unreachable or far targets?

The pattern fits: kills stop, path-search and slot spin climb, frames rise.

- Once the front line thins, the remaining AI agents choose targets among enemy **reserves**. Reserves are still valid targets for others even with their own auto-targeting off, and they stand far behind, possibly across walls or gates.
- Every agent whose target is same-island but blocked re-floods the mesh on each recalculation. More than 8 of them at once leaves the other workers and the main thread spinning in `0x404FB0`.
- To confirm at runtime: for agents that are not attacking, log target distance, and compare `Mission.Scene.GetPathDistanceBetweenPositions` against straight-line distance (unreachable shows as a failure or a huge value). Run it once, not per frame, because it also does A\*.
- A cheaper proxy: count how many AI agents' current target is a reserve.

## What the reserve-hold setup still costs per agent per frame (native)

- `SetScriptedPosition` (`0x6E2B40`) compares the new position with the stored one (`0x6E2BBE`); only a change sets the dirty state. **Calling it every tick with the agent's live position counts as a change** whenever the agent has been nudged, which triggers a re-plan. Call it once, with a fixed position.
- With scripted movement active, the planner's target is the scripted point. When the agent stands on it, start face == target face (or the direct raycast `0x4F93A0` succeeds), so it is cheap but **still takes a search slot for the raycast**.
- `SetAutomaticTargetSelection(false)` (`0x6E0130`) only clears or sets AI flag bits: `+0x2114` bit 11, or `+0x138 |= 0x90`. Target scoring is skipped, but the agent stays **AI-controlled**.
- So every reserve still pays:
  - `0x5E0730` (serial, main thread)
  - `0x6A4900` (parallel; planner, raycast, steering)
  - the contact gather (`0x6626A0`)
  - `Agent_renderer` (skeleton and visuals)
  - managed `AgentTickMT` / `Agent.Tick`
- `WatchState.Patrolling` sets the alarm bits (`+0x14D4 & 3`). Unless Paused is set, `0x6A66A4..0x6A66BB` keeps checking whether a Patrolling agent should become Alarmed (`0x6898E0`), a perception check every frame.

## Cheaper "do nothing" states (ranked by saving, then safety)

1. **`Controller = None` for reserves; set it back to `AI` to wake them.** Both per-agent AI costs are gated on `agent+0x568 == 1`: `0x5E0730` (`0x5DFCED`) and the movement/path update `0x6A4900` (`0x5CC13B`). With Controller None the agent stays rendered, animated and physical but runs **no** native AI, path planning or slot-taking raycasts. That saves the largest share. Risks:
   - a reserve won't react if attacked, so wake reserves near enemies
   - the managed `HumanAIComponent` and formation code may assume AI agents
   - re-test the formation/order AI after waking (the vanilla game does this when the player gives up an agent)
2. **`AIStateFlag.Paused` (value 8 in `AIStateFlags`).** In `0x6A4900` it skips the whole path-planning block (`0x6A540D` → `0x6A5AEA`). `0x69A1DA` treats it like a held position, and `0x6A6695` skips the Patrolling → Alarmed perception check. `0x5E0730` still runs.
   - Combat stopping when you set it was probably the flag write: `AIStateFlags` also carries the alarm state (`AlarmStateMask = 3`). Assigning `AIStateFlags = Paused` instead of `flags | Paused` resets Alarmed (3) to None (0) on whichever agents you write, so they stop fighting.
   - Also check it was not applied to front-line agents. Wake with `flags & ~Paused`, then set the alarm state to Alarmed.
   - The native setter `0x6E1BD0` also calls `Agent_ai::reset_simple_behavior_selection` on every write, so write only on transitions.
3. **Keep the current setup, but call `SetScriptedPosition` once.** Don't re-issue it with live positions, and drop `WatchState.Patrolling` for `None` so there is no per-frame alarm check. Saves the re-plans and the perception checks; the AI tick remains.
4. Not useful here: `IMBMission.set_pause_ai_tick` pauses every agent's AI.

## Fixing the stall itself

- Stop enemies from choosing unreachable reserves. Feed reserves forward to the front before it empties, keep reserves on the same reachable region, or give them `Controller = None` (option 1). An agent without an AI controller may still be a valid target for enemies; check that.
- Long term: cap A\* expansions. There is no constant to patch; it would need a counter in the `0x4DCF50` loop (code cave).
- `/maxThreadCount 8` would also cap concurrent searches at about the slot count, turning the spin into idle time. It does not reduce the flood cost itself.

Confidence:
- **High**: the subsystem identities, the 8-slot lock, and the island-id early-out with no node cap.
- **Medium**: the unreachable-reserve explanation (it fits the symptoms; confirm with the runtime check above).
- **Medium**: the Controller = None gating (read from the code); what the managed side does after waking is untested.

# Per-agent cost

Input: `profile_front400.txt` (~9.4k agents, front400, 60-68 ms frames; main thread 20744). Static analysis only.

**Profiler caveat** (it matters for this profile): the stack scan picks up stale return addresses, so chains beyond the
first entry are unreliable.
- `ntdll <- 0x58D4D <- 0x229190` (8.1% on workers) is almost certainly idle time. `0x229190` is the worker's
  `WaitForSingleObject` loop; `0x58D4D` is a polymorphic-delete helper whose return address sits stale in the wait frame.
- The same goes for `ntdll <- 0x5CC1DD`.
- So the workers are about **47% idle**, and **the frame is bound by the main thread**. Anything that removes serial
  main-thread work, or main-thread waits at barriers, is what pays.

## 1. `0x5DFC10`, the serial per-agent pass

Where it runs: `Mission::TickAgentsAndTeamsAsync` (`0x5AF560`) calls it at `0x5AFE30` and `0x5AFE9F`, once per agent
in the Mission lists P2 (`+0x103B920`) and P3 (`+0x103F908`), on the main thread.

Per agent it does:
- Mount/rider sync, when `+0x558 >= 0`.
- **AI tick `0x5E0730`**, only when `+0x560 == 1 && +0x568 == 1` (active, Controller == AI). It is 0x10CD bytes of
  straight-line code with no loops. It applies queued AI commands (dirty flags in the AI component at `agent+0x888`),
  runs combat decisions and yells/morale (`"Yell"`, `"Debacle"`). About 400 ns per agent, mostly cache misses in the
  huge agent and AI structs.
- When `+0x91C` is set: a callback through the table at `[0xDA9DB8]+0x60`.
- When `+0xB64` is set: burning effects (`0x5F5CF0`), `0x5FAD60`, then `0x5FACA0` (a skip check). If not skipped:
  **`0x5F0FE0`, the movement/action-to-animation update** (0xDC8 bytes; `0x5EE490` set action, `0x669D10`, `0x600C00`),
  then action-set selection (`0x65E0F0` / `0x65DFF0` / `0x61A400`) for agents with flag bit 14.

Options:
- **Controller = None** already skips `0x5E0730` (the gate at `0x5DFCED`) and the AI movement and path update
  `0x6A4900` (the gate at `0x5CC13B`). In this profile `0x5E0730` is 6.0% of the main thread (about 3.8 ms at 64 ms), so
  None on every reserve should be measurable. Your 60-73 vs 60-68 ms comparison is within noise. Re-test it **together
  with lever A** below.
- **Skipping idle agents completely** needs a code cave, because the call sites are 5-byte `call 0x5DFC10`s with no room:
  - Redirect `0x5AFE30` and `0x5AFE9F` to a stub. The stub returns early when `[agent+0x568] == 0` (no controller) and
    the agent's B record `+0x1C9 == 0` (physics closed, see lever A), and a frame-parity check if you also want
    half-rate updates. Otherwise it jumps to `0x5DFC10`.
  - The stub needs the Mission pointer for the B record (`r13` at those sites). A simpler key is an agent-side byte the
    mod owns, for example `+0xC51` (force-closed physics).
  - Expected saving: `0x5F0FE0` plus the rest for idle agents, about 1.5-3% of the main thread (1-2 ms).
  - Risk: medium. Animation and action state stop updating for skipped agents, so they freeze in pose; that is fine for
    standing reserves.
- **Making it parallel is not safe** without more work: it calls the managed callback table, sound, effects and action
  changes.

## 2. Physics: what each agent costs, and the switch that turns it off

There are two per-agent physics stages in `0x5AF560`, both `parallel_for`:
- `0x5B009E`: body `0x5CC2E0` → **`0x65EC00`**, movement integration and ground step for each agent record C (stride
  0x2C8).
- `0x5B0390`: body `0x5CC1D0` → **`0x6626A0`**: a PhysX scene query per agent
  (`[[[mission+0x18]+0x2BE0]+0x598]->vtbl[0x190]`, a capsule overlap), followed by pushing the contacts into the
  contact list.

Both bodies skip an agent whose **B-record byte `+0x1C9` is 0** (`0x5CC233`, `0x5CC338`; B = `mission+0xC58750+idx*0x230`).
That byte is recomputed by `0x681640`:
`B+0x1C9 = (agent+0x560 == 1 || !agent+0xC50) && !agent+0xC51`.
`agent+0xC51` is set by the managed **`Agent.SetIsPhysicsForceClosed(bool)`** (`IMBAgent` id 202 → `0x6DFF20`, which
writes `+0xC51` and calls `0x681640`).

- **Lever A: `agent.SetIsPhysicsForceClosed(true)` on standing reserves; `false` on wake.**
  - Effect: the agent drops out of both physics stages (its own movement step and its own PhysX overlap query plus
    contact generation).
  - Its capsule stays in the PhysX scene, so front-line agents still collide with it, but it is not pushed and does not
    re-ground. That is fine while it stands still.
  - Expected: most of the per-agent PhysX query cost scales with how many agents query. With about 90% of agents in
    reserve, that is most of the 7.7% PhysX on the main thread plus the workers' share. Estimate **3-6 ms**.
  - Risk: low to medium (a reserve won't react to being bumped; wake before contact).
  - Confidence: high on the gating, medium on the size of the saving.
- I found no per-agent PhysX actor removal on this path, and no "sleep" API. Force-closed is the native switch the game
  uses itself.

## 3. Skeleton, animation and render

- `Agent_renderer` (`0x5A2CD0` parallel jobs; `0x59E7E5`, `0x59990D`, `0x59CDF8`, `0x5A15AA` chunks) only builds bone
  palettes and render items for meshes visible in each view.
  - It does view culling: the visibility bitmask per view at `0x59FB72`, and a distance/radius test against the camera
    at `0x59FB07..0x59FB66`.
  - Bone matrices are computed per visible skinned mesh (`0x69F60`).
  - So agents off-screen already skip most render work. On-screen far agents do not.
- `MBAgentVisuals.SetAgentLodZeroOrMax(makeZero)` → `0x6E8B70` writes `agent+0x92C`: `0` with makeZero, otherwise
  **`8` (coarsest LOD)**; the default is −1 (auto). `0x59AFFE` copies it into the render record.
  - **Lever B:** `SetAgentLodZeroOrMax(false)` on reserves far from the camera forces their coarsest mesh LOD. That cuts
    vertex, skinning and draw cost on the render thread, which is the cause of the 4.6% wait in §4.
  - Untested whether the coarse LOD also means fewer bones. Risk: low (visual only). Expected: 1-3 ms off the
    render-thread bound.
- `SetDoTimerBasedForcedSkeletonUpdates` (`0x6E7810`) writes `Agent_renderer+0x2B61`, but I found no reader, so its
  effect is unknown.
- `BatchLastLodMeshes` (id 264 → `0x28B70`) is an empty stub in this build.
- I found **no distance-based animation-rate threshold** to patch. The action/animation update is the serial
  `0x5F0FE0` in §1; skipping it for reserves via the §1 cave is the "freeze far agents" lever.

## 4. `ntdll <- 0x29410 <- 0x28E70 <- 0x229800` (4.6% of the main thread): waiting for the render thread

- At the top of the engine frame (`0x344A0`), when `[0xD9A112]` is set, the main thread pushes a sync task (vtable
  `0xAF1A80`, type 4) to the thread at `[r14+0x140]` and blocks until it runs: `0x229800` → `0x28E70`, an untimed
  `_Cnd_wait` on the task's event.
- That is a pipelined render thread. The main thread waits whenever the previous frame's render submission is still
  running.
- The render thread (1920) is about 66% busy:
  - `0x498090` 3.6%
  - `d3d11` 4.5%
  - memcpy 7.2% from `0xD44E0` / `0x2C8C40`, render-data copies
  - the render-thread message dispatcher `0x158C30`
- This scales with visible skinned meshes and draws. Lever B and fewer visible agents reduce it.
- A second sync (`0xDAC300` broadcast, then `0x28E70` on `0xDAC260`) runs when `[0xDA22E0]` is set.

## 5. Other things that scale with agent count

- **`0x5BE860`** (main thread, about 1.3%): a serial walk over **every agent slot** (pool A1, stride 0xC60). It
  computes each agent's distance to a listener or camera (`[r15+0x1B8]`) and picks the two agents most overdue by
  age × distance for an expensive update (`0x5BEB80`). That makes it O(N) per frame for 2 updates.
  - Patchable later: a stride or early-out in the loop at `0x5BE960..0x5BEAC8`.
  - About 0.8 ms; low priority.
- **`parallel_for` barriers** (`0x1D6570` 6.6% on the main thread) and **navmesh slot spin** (`0x404FB0` 2.7%; only 8
  concurrent searches): both get worse with ~31 workers. `/maxThreadCount 12` is the cheap test.
- **Managed per-agent tick.** Native calls back into managed `Mission.TickAgentsAndTeams` →
  `TickAgentsAndTeamsImp`: a parallel `AgentTickMT` (`Agent.TickParallel`), then a **serial `foreach Agent.Tick`**
  (component `OnTick` for every agent, `TickAsAI` for AI agents), then `Team.Tick` (formations, team AI). jit+mscorlib
  is about 3.5% of the main thread. A Harmony-free reduction: remove managed components from reserves, or clear
  `IsAIControlled` (Controller = None).
- **Patrolling alarm checks**: `0x6A66A4` → `0x6898E0` every frame for Patrolling AI agents, unless Paused or
  Controller is None.
- Contact gather and solver: already covered (lever A removes reserves from it).

## Ranked levers (expected saving at 9-10k agents with ~800 fighting)

| # | Change | How | Expected | Risk | Confidence |
|---|---|---|---|---|---|
| A | Reserves out of agent physics | `agent.SetIsPhysicsForceClosed(true)` when parked, `false` on wake | 3-6 ms (most of PhysX on main plus workers) | low-med: reserves immovable while parked | high (gate), med (size) |
| B | Reserves with Controller = None, together with A | `agent.Controller = AgentControllerType.None` / `AI` on wake | 3-4 ms (`0x5E0730` 6% plus `0x6A4900` share plus managed `TickAsAI`) | med: wake path in managed formation AI | high (gate), med (size) |
| C | Coarsest LOD for far reserves | `agent.AgentVisuals.SetAgentLodZeroOrMax(false)`. There is no API back to auto (−1, set at init by `0x608C50`): on wake either accept forced LOD or poke `agent+0x92C = -1` | 1-3 ms (render-thread wait) | low (visual) | med |
| D | Fewer workers | `/maxThreadCount 12` (or 8 or 16) on the engine command line | 1-4 ms (barrier and slot spin) | low | low-med |
| E | Skip `0x5DFC10` for parked agents | code cave at call sites `0x5AFE30` / `0x5AFE9F` (5-byte `E8` calls → stub that tests `[rcx+0xC51]` (force-closed) and `[rcx+0x568]==0`, `ret` early, else `jmp 0x5DFC10`) | 1-2 ms beyond A+B | med (frozen pose) | med |
| F | Throttle `0x5BE860` | stride or early-out patch in `0x5BE960..0x5BEAC8` | ~0.8 ms | low-med | med |

A+B+C together target roughly 8-12 ms of the 60-68 ms at front400. Reaching 33 ms also needs the 28 ms empty-world
baseline at the town gate to come down; that is scene and terrain cost, not agents. Re-profile after A+B. A real
unwinder in `SamplingProfiler` (like `HangSampler`) would make the next round much more precise.

# Streaming stall

Input: `profile_stream.txt` (150-180 ms frames while a town streams in late in a trip). Static analysis only.

## Verdict: not PhysX

**PhysX_64 is 0.1% of all samples** (0.5% of the main thread), and PhysXCommon is 0.0%. No thread is doing pruning-tree
work. The real stall is the **navmesh "nearest face" fallback, a linear scan over every navmesh face**, which runs per
agent per frame inside the mission-tick agent `parallel_for`. One chunk takes tens of ms, so the main thread spins at
the barrier (`0x1D6570`, 52.5%).

## 2. What the hot spots are

- **`0x3FC911` / `0x3FCDAA` / `0x3FC880` ← `0x4041C0` ← `0x605D70` ← `0x5F4F1B`** (main thread 3.9%; about 1.1% of
  all samples, which spread over threads not printed comes to roughly a third of one core):
  - `0x4041C0` is **NavMesh::get_nearest_face(position)**.
  - It first tries the spatial grid (`0x403690`). When that returns nothing ("position far away from nav mesh faces",
    the warning at `0x4042E7`, logged once per scene through `scene+0x2BA2`), it falls through to **`0x40440A..0x404504`:
    a loop over the whole face array `nav+0x478..0x480`**. For each face it checks flags, does a point-in-face test
    (`0x3FC880` / `0x3FC911`, the per-face distance math) and a distance test (`0x3FC730`). That is **O(all faces)**, and
    on the whole-map navmesh (3.5M faces) a single call costs tens of ms.
  - `0x605D70` (wrapper; navmesh `= mission_scene+0x2DA0`) is called from `0x5F50D1`, in the **per-agent "update
    current navmesh face" routine** (`0x5F4C81..0x5F50E2`, current face at `agent+0xBB8`):
    - if the agent still has a face, it checks it and its neighbours locally (`0x5F4E27..`, `0x403F40` with a search
      slot);
    - **if the agent has no current face (`r12 == 0` → `0x5F50CB`), it calls the full nearest-face lookup, every frame
      for as long as the agent stays off the navmesh.**
  - So every agent standing more than the grid radius from any face (townsfolk or mirrored parties placed on a piece
    with no navmesh under it, in water, on roofs, or out of bounds) costs one full face scan per frame.
  - That scales with total face count, and with how many such agents exist, which grows late in a trip.
  - Other callers of `0x4041C0`: `0x4C7790`, `0x5441A2`, `0x62BA12`, `0x69803B`.
- **`0x1D6570` (52.5% of the main thread)**: the `parallel_for` barrier spin in `Mission::TickAgentsAndTeamsAsync`. The
  main thread is waiting for the chunk that holds the off-mesh agent(s).
- **`ntdll <- 0x2C840 <- 0xC24D0 <- 0x45270` (20.9% of the main thread)**:
  - `0xC24D0` is the render end-of-frame, called from `0x7DD60`.
  - It starts with a poll loop: 1 µs `_Cnd_timedwait` (`0x2C840`) on `0xDAC1C0` / flag `0xDAC258`, and on each pass sets
    `[[0xD9A138]+8]+0x140]+0x208 = 1` to kick the render thread.
  - So the main thread is waiting for the render thread and GPU to finish the previous frame. During streaming that is
    GPU resource creation and uploads: the NVIDIA driver thread `nvwgf2umx` is 20% busy, and the render worker shows
    d3d11 and memcpy.
  - `0x45270` is a stale entry.
- **`ntdll <- 0x58D4D <- 0x229190`**:
  - `0x58D40` is a polymorphic-delete helper (`__RTCastToVoid`, virtual dtor `vtbl[0](this,0)`, engine free). Its
    callers include the render-message dispatcher `0x158C30`.
  - In these profiles it is a stale return address inside idle worker waits (`0x229190` is the worker's
    `WaitForSingleObject` loop), plus the render worker's message cleanup. **Not a PhysX lock.**
  - Big-frame callers such as `0x6626A0` (about 20 KB of locals) also push their real return addresses outside the
    sampler's 4 KB scan window.
- Threads 17092 and 31760 (`0x83xxxx`, `0x8DC3B0`, `0x943460`/`0x99B8E0`) are **FMOD** (`mb3_fmod_source_2`; `DSPI::RunJob`)
  and mostly idle.

## 1. PhysX scene setup (for completeness)

- PhysX 4.1.2. `PxSceneDesc` constructor (inlined copy) at **`0x374D90`**:
  - `staticStructure` (+0xB0) = **1, eDYNAMIC_AABB_TREE**
  - `dynamicStructure` (+0xB4) = **1, eDYNAMIC_AABB_TREE**
  - **+0xB8 written as one qword: `dynamicTreeRebuildRateHint = 100`, `sceneQueryUpdateMode = 0`
    (eBUILD_ENABLED_COMMIT_ENABLED)** (`0x374E5C: 48 C7 81 B8 00 00 00 64 00 00 00`)
  - flags = 0x40 (PCM); `+0x50 = 2` (broadphase type; both scenes set 2 = eABP explicitly)
- Scene 1: `0x365550` (created through `PxPhysics::vtbl+0x88` = `createScene`). It changes gravity to −9.806, filter shader
  `0x364FF0`, simulation-event callback, **flags |= 0x4442** and broadphase ABP (2).
  - If the PhysX 4.1 `PxSceneFlag` bit numbering I am assuming is right, 0x4442 = CCD, PCM, stabilization, enhanced
    determinism. I did not verify that numbering against the headers.
  - It **keeps the dynamic-tree statics, rebuild hint 100 and commit-enabled**.
- Scene 2: `0x649190`. Defaults plus gravity, filter shader `0x7C8AC0`, ABP. Same pruning settings.
- I found no `PxPruningStructure` use. Statics are already incremental (dynamic AABB tree, with a bucket pruner for new
  objects while the tree rebuilds over about 100 frames).
- The settings could be changed through the `0x374E5C` qword (for example rebuild hint 20-50 to finish rebuilds sooner,
  or `sceneQueryUpdateMode = 1` for COMMIT_DISABLED, which leaves the commit to the first query). **The profile shows
  no PhysX cost, so this would not fix this stall.** Keep it in reserve in case a PhysX hotspot appears after the fix
  below.

## 3. Does `CopyFrom(createPhysics)` / `CreateVariableRatePhysics` force a full rebuild?

Not visible in this profile; there is no PhysX time. In PhysX 4.1 with eDYNAMIC_AABB_TREE, adding a body puts it in the
incremental bucket pruner and starts an amortized rebuild. That cost scales with total bodies, but it is spread over
the rebuild-rate frames and would show up as PhysX CPU, which is absent here.

## 4. Patch options (ranked)

1. **Remove the O(faces) fallback** in `0x4041C0`: when the grid lookup misses, return "no face" instead of scanning
   every face.
   - `0x404260: 0F 85 AC 02 00 00` (`jne 0x404512`) → **`E9 AD 02 00 00 90`** (`jmp 0x404512`). `rax` is already 0 there,
     so the function returns null.
   - Effect: off-navmesh agents (and any caller asking about a far position) get no face, cheaply, every frame.
   - Risk: low to medium. All callers already handle null, since a missing face is a normal result (for example an empty
     navmesh, or `0x40421B`).
   - What is lost: snapping a position that is far from every face onto the navmesh. Spawn code that relied on that
     will get null; spawns already use reachable navmesh.
   - Confidence: high on the mechanism; medium that it is all of the stall. Verify by counting agents with
     `agent+0xBB8 == 0`, or by calling `GetWorldPosition().GetNavMesh()` from managed code during a slow stretch.
2. **Narrower: only the per-agent update stops calling the full lookup.**
   - `0x5F50D1: E8 9A 0C 01 00` (`call 0x605D70`) → **`31 C0 0F 1F 00`** (`xor eax,eax` plus a 3-byte nop).
   - An agent without a face then stays faceless until it walks back onto the mesh. The local neighbour search only runs
     when a face exists, so it re-acquires one only if something else sets it (spawn or teleport set it).
   - Risk: medium. An agent spawned faceless never gets a face. Option 1 covers this case anyway and stays general.
3. **Managed side, no patch:** don't leave agents off the navmesh.
   - Townsfolk and mirrored parties: spawn or teleport only onto valid faces; after a piece streams in, re-place agents
     that are off-mesh.
   - For idle off-mesh agents, `SetIsPhysicsForceClosed(true)` plus Controller None does **not** skip `0x5F4C81`
     (it is part of the agent's movement tick). Check whether `0x5F4C81` is still reached for them before relying on it.
4. **The render-side wait** (21%) is separate: GPU uploads of streamed pieces. Spread texture and mesh creation across
   more frames (fewer pieces per frame, or prefetch resources earlier), or accept it.
5. PhysX tuning at `0x374E5C` is only relevant if PhysX shows up after 1 or 2.

# All-fighting 10k plan

Input: `profile_10k_b.txt` (10k fighting, about 100 ms, main thread about 95% busy, workers about 37% idle). Static
analysis only. Estimates assume a 100 ms frame.

## Correction to earlier sections

`parallel_for` (`0x1D6570`) does **not** use one big chunk per worker:
- `0x1D661C: cmp esi, ecx; cmovg esi, ecx` caps the chunk at the stage's grain (`ecx = r9d` when `[[0xDA2298]+0x310] == 0`).
- So chunk = `min(n / workers, grain)`, for example 16 agents. Chunks are claimed dynamically.
- "Finer chunks" (lever 4 in *Frame cost at 10k*, and the per-agent notes) is therefore not a lever. Barrier spin comes
  from **single long chunks** (above all one giant contact island, below) and from per-barrier wake latency.

## What the main-thread items are

| RVA | Main thread | What it does |
|---|---|---|
| PhysX_64 + Common | 11.1% | **Physics substeps.** `0x365DE0..0x365F2C` loops `fetchResults(false)` (vtbl `+0x1B0`), helps run jobs (`0x44FC0` → `+0x20`) while PhysX tasks run, then `simulate(dt, …, scratch 0x80000)` (vtbl `+0x188`) for each owed substep. `0x370730` computes the substeps owed: fixed step 1/30 s (`physics_tick_rate` cfg `+0x2680`; 1.0 → 30 Hz; 0 → 20 Hz), **up to 4 per frame** (`0x3707A1: cmp eax, 4`). At 100 ms frames that is 3 substeps run back to back and blocking; the main thread mostly executes PhysX tasks itself. The PhysX scene holds world statics, ragdolls (corpses), dynamic props and missiles. Agents themselves are engine-simulated (`0x65EC00`), not PhysX actors. |
| `0x1D6570` | 7.5% | barrier spin (see the correction above) |
| `0x67A010`, `0x67A445` | 6.7% | **Agent-agent contact solver, one pair.** `0x679230` builds islands (connected clusters of touching agents, `0x67BC60`/`0x67BA50`, stride 0x228) and solves islands in parallel (`parallel_for` at `0x679A64`, body `0x67BE40` → `0x679110`/`0x678F80`). Within an island it is **serial Gauss-Seidel**: `0x678F80` runs `iterations(n)` passes over every pair (`0x67A010`) until nothing changes. `iterations(n)` is a table built in `0x67C4B0`, indexed by `min(island size-1, 31)`: 5, 5, 5, 6, 6, 6, 6, 7, 7, 7, 8…, 9…, 10 (size ≥ 27). **A 10k melee forms a few giant islands (hundreds to thousands of agents), each solved by one thread**, often the main thread, and the barrier waits on it. |
| `0x5E0730` | 4.2% | AI decision tick, serial in `0x5DFC10` (gate: active and Controller AI) |
| `0x5BC020` + unresolved leaf code | 2.2% + about 3% | Called from `0x5FAD60` (in `0x5DFC10`) through `jmp 0x5BC020` at `0x5FAEC4` when agent `+0x8F0 == 3` and more than 30 s have passed (`0xB2E198 = 30.0`): **removing a dead agent** (corpse cleanup, includes integer-compression encode for network state). Cost per removal, not per frame; it scales with the death rate. |
| `0x6BCF4F` | 1.4% | AI behaviour function (calls `0x5F4A40`, `0x6BF620`…). Not decoded further. |
| jit + mscorlib + clr | about 6% | managed `Agent.Tick` / `TickAsAI` / `Team.Tick` (serial `foreach` in `TickAgentsAndTeamsImp`) |

## Ranked engine work

**Code-cave mechanism**, for items 3 and 4: `NativePatcher` should `VirtualAlloc` an RWX page within ±2 GB of the
module (search downward from `ImageBase − 0x10000` in 64 KB steps), write the stub there, and patch the call site to
`E8 rel32` / `E9 rel32`.

1. **Cap contact-solver iterations for big islands** (`0x67C4B0` table)
   - What: large islands do 9-10 Gauss-Seidel passes over thousands of pairs on one thread.
   - Patch: change the immediate 9/10 entries to 3:
     - rsp-based entries (`C7 44 24 xx 09 00 00 00`, imm at +4): `0x67C6A6`, `0x67C6AE`
     - rbp-based entries (`C7 45 xx 09/0A 00 00 00`, imm at +3): `0x67C6B6`, `0x67C6BD`, `0x67C6C4`, `0x67C6CB`,
       `0x67C6D2`, `0x67C6D9`, `0x67C6E0`, `0x67C6E7`, `0x67C6EE`, `0x67C6F5`, `0x67C745`, `0x67C74C`, `0x67C753`,
       `0x67C75A`, `0x67C761`, `0x67C768`
     - optionally the 7s and 8s (`0x67C66E..0x67C69E`, rsp-based, imm at +4) → 3 or 4
   - Expected: about 60-70% of 6.7% plus the giant-island tail of the barrier. **4-7 ms.**
   - Risk: low to medium. Crowds settle over more frames, with slightly more interpenetration.
   - Next step if more is needed: partition a giant island spatially (a code change in `0x67BC60`), not a byte patch.
2. **Cap physics substeps per frame**
   - Patch: `0x3707A1: 83 F8 04` (`cmp eax, 4`) → `83 F8 01` (or `02`).
   - Effect: at most 1 (or 2) blocking PhysX steps per frame. Below 30 fps physics runs in slow motion: ragdolls, props,
     missiles if PhysX-driven. Agents are unaffected.
   - Expected: about 2/3 of the PhysX main-thread share at 10 fps, **5-7 ms**. Less as fps rises; at 30 fps it is 1 step
     anyway.
   - Risk: low to medium (visual). Confidence: medium on the size; the PhysX share may partly be overlap queries
     inside chunks.
   - Alternative: lower the tick rate (`physics_tick_rate` engine config, or point the load at `0x365E2C`/`0x365B68` to
     the 20.0 constant at `0xB2E14C`).
3. **AI tick at half rate** (stagger by agent index)
   - Site: `0x5DFCFD: E8 2E 0A 00 00` (`call 0x5E0730`) → `call cave`.
   - Cave:

     ```
     mov rax, [rip+→0xD9A138]   ; 48 8B 05 rel32  (frame globals)
     mov eax, [rax+0x28C]       ; 8B 80 8C 02 00 00  (frame counter)
     add eax, [rcx+0x10]        ; 03 41 10  (agent index)
     test al, 1                 ; A8 01
     jz  go                     ; 74 01
     ret                        ; C3
     go: jmp 0x5E0730           ; E9 rel32
     ```

   - `0x5E0730` applies queued commands through dirty flags, so a skipped frame only delays them by one frame.
   - **Keep `0x5F0FE0` (movement-to-animation, action selection) every frame**: it drives animation continuity, attack
     and parry timing, and mounting. Stride by 4 for agents not in melee would need a melee test; `agent+0x888` AI
     component state is not decoded yet.
   - Expected **about 2 ms** (half of 4.2%). Risk: medium (AI reacts at 15 Hz at 30 fps; fine for line infantry).
4. **Remove an O(N²) path in `0x5F0FE0`: free-mount search**
   - At `0x5F1B40..0x5F1B64`, for an agent near a riderless horse, it walks **every agent slot** (A1 links) to check
     nobody else claimed that horse (`+0x32AC == mount`). Late in a battle with many riderless horses this is O(N) per
     agent per frame.
   - Patch to disable AI auto-mounting: `0x5F1A9B: 0F 88 CD 02 00 00` (`js 0x5F1D6E`) → `E9 CE 02 00 00 90`
     (`jmp 0x5F1D6E`).
   - Expected 0-5 ms, depending on loose horses. Risk: low (AI won't remount loose horses).
5. **Barrier latency**: try `/maxThreadCount 12/16/24`. Fewer threads to wake per barrier, and fewer than 8 concurrent
   navmesh searches contend for the 8 slots. **1-3 ms**, low risk. Merging the ~17 stages would need real code changes
   (the stages depend on each other).
6. **Agent contact cap 16,256** (`mission+0x1044EC8+0xB88`): raising it is correctness, and it **costs** solver time,
   since contacts grow linearly and island sizes grow.
   - Do it only together with item 1.
   - The 15 sites from *Frame cost at 10k* lever 3: shift 6→7, `0x1900`→`0x3200`, `0x3F80`→`0x7F00`.
     - `0x6626A0` path 1: `0x6637BF`, `0x663818`, `0x66382E`, `0x663867`
     - `0x6626A0` path 2: `0x6639D5`, `0x663A36`, `0x663A4B`, `0x663A79`
     - `0x66B4E0` producer: `0x66B4F4`, `0x66B542`, `0x66B55E`, `0x66B59F`
     - readers: `0x679422`/`0x679427`, `0x679673`/`0x679678`, `0x67BFE2`/`0x67BFEF`
   - Expected cost: +2-4 ms of solver without item 1; roughly neutral with it.
7. **Other O(n) scans found**
   - `0x5BE860`: serial walk over all agent slots per frame to pick 2 agents (about 1%).
   - `0x5BC020`: corpse removal at 30 s (about 5%). Spreading removals (at most k per frame) needs a cave at
     `0x5FAEC4`.
   - The mission has an **agent spatial grid** at `mission+0x1184370` (cell dims `+0x1184378`/`+0x118437C`, 9-byte
     cells with linked lists, see `0x5BB63C`). The other A1-link references in AI code (`0x5E03A6`, `0x6A4A92`,
     `0x68BDF7`, `0x6910D4`, `0x5DD821`) are single-index validity checks, not scans.
   - I did not find an O(N²) target selection.

## Realistic total

Items 1-5 come to roughly **15-25 ms off 100 ms (about 1.2-1.35x)**. A real 3x needs structural engine changes beyond
byte patches:
- **(a)** parallelize the serial per-agent pass `0x5DFC10` (AI tick, action update and removals touch shared state:
  sound, managed callbacks, agent lists; it would have to be split into a parallel compute phase and a serial commit
  phase);
- **(b)** spatial partitioning of giant contact islands, or a Jacobi solver run in parallel;
- **(c)** overlapping PhysX `simulate` with the agent tick (start the step at the end of a frame, fetch at the start of
  the next; `0x365CD0` already has a non-blocking poll path);
- **(d)** cutting managed per-agent work (`Agent.Tick` components, `TickAsAI`) through the mod.

Re-profile after 1 + 2 + 4 with a real unwinder before starting those.

# Flora cost

Static analysis only. The user's config was not touched.

## Verdict on the "open world draws grass farther" hypothesis

Probably **not** the cause. Flora distance is limited per flora kind (`view_distance` in `flora_kinds.xml`; grass kinds
use **150 m**) and by a per-terrain density-LOD table that ends at **320 m** (`foliage_quality 4`) or 208 m (≤3). Both
are fixed distances around the camera that do not depend on scene size: a native 1 km scene viewed from its middle
draws to the same radius.

The 59 → 14 ms difference comes from `foliage_quality` raising **both** distance bands **and** density at every
distance (see the table below), on a very dense coastal grass layer at 2560x1600. GPU-bound fill rate and vertex load,
not CPU culling.

## 1. How `foliage_quality` is read and used

- Config object = `*(0xD9E1F0)`; **`foliage_quality` = int at `cfg+0xE0`** (registered at `0x10A339`, default 2).
- `environment_detail` = `cfg+0xE00` (default 4).

Consumers:

| Site | Per-frame? | Effect |
|---|---|---|
| `0x3E3EB0` (called by `0x3E3380`, which is called on scene/terrain init and quality change) | no | Builds the terrain's **distance → density-LOD byte table** (5 m steps, up to ~650 m, 8 levels). `q = fq / 4` (integer, so **only `fq == 4` gives q = 1**). Level boundaries are `q*a + b`: L1 3.25 m → 5 m; L2 9.75 → 15; L3 13 → 20; L4 22.75 → 35; L5 65 → 100; L6 104 → 160; L7 (sparsest or none) beyond 208 → **320 m**. The constants are pairs `(a, b)` in .rdata; the L7 pair is loaded at `0x3E3F69` (`mulss xmm4,[rip+]` → `0xB2E248` = 112.0) and `0x3E3F79` (`addss xmm4,[rip+]` → `0xB2E280` = 208.0); the L6 pair at `0x3E3F71`/`0x3E3F81` (56.0, 104.0); the L5 pair at `0x3E3EBA`/`0x3E3EC6` (35.0, 65.0). |
| `0x3E53C0` → `0x3E5523` (per frame, per view, per terrain cell; runs on workers via `0x3F0E00`) | yes | Cell near-mode fade threshold² = `(0.125*fq + 0.5) * G[+0x40C]`, where G = `*(0xD9A138)`. `G+0x40C` is the squared last LOD distance, written by `0x30100` from `environment_detail`: `(26.4 + 17.87*clamp(env-1, 0, 3))²` = 80² at env 4. **So fq 4: about 80 m; fq 1: about 63 m.** Cells beyond it fade from state 1 to 2 (the per-cell state machine `cell+0xF4`, fade timestamp `+0x128`). With fq < 1, cells past 120 m are skipped (`0x3E5E49`). The threshold becomes FLT_MAX when `[scene+0x43DA]` is set and `[[0xDA2298]+0x7E0] == 0` (editor or debug path, `0x3E54DC`). |
| `0xC9CB7` (render setup) | yes | Shader constant `fq*K + K2` → render struct `+0xEA58` (grass density/fade in the shader). |
| `0x1B9770` (from `0x1B71F0`) | on change | When `cfg+0xE0` ≠ the scene's cached `scene+0x718` (set at creation, `0x19F9DB`), it re-initialises the terrain flora (`0x3E49A0`, then `0x3E3380`) |
| `0x1096F0` | settings | Maps fq to a 0..5 level for another subsystem |

- Shadows and sway are separate: per-kind `no_shadows` flag, and the `enable_flora_sway` config (`0x10ADE4`, `cfg+0x690`).

## 2. The flora system

- Kinds are read from every module's `ModuleData/flora_kinds.xml` (Native and NavalDLC both ship one), parsed in
  `0x2F0040`. **`view_distance` → `kind+0x64`**: the constructor default is 5000.0; the parser falls back to 50.0 when
  the attribute is missing. Per variation: `density_multiplier` and `bb_radius`. Flags: `is_grass`, `no_shadows`,
  `fading_out`, `align_with_*`. Meshes `.lod2` / `.lod4`.
- Placed flora (`flora.bin` per scene; "Placed flora count …" in the log) is binned per **terrain cell**. Each cell has
  a flora instance list at `cell+0xF8..0x100`, walked in `0x3E5523`.

## 4. CPU cost per frame

- The cull is per cell, not per instance. `0x3E5523` loops over the views (`[obj+0x8580]+0x130`) × grid cells
  (`r15+0x60` per row, 0x130 bytes each). For each cell it does a distance test, a frustum test (`0x1C7600`/`0x728C10`)
  and the fade state, and only then walks the cell's flora list to emit instance batches.
- Tens of millions of placed instances therefore cost CPU only in proportion to visible cells, plus what is emitted for
  near cells. It showed up at about 0.1-0.3% on workers in earlier profiles.
- **The cost is GPU-side**: instance count in the near and middle bands, overdraw of tall grass, and resolution.

## 3. Ways to cap flora for our scene (ranked)

1. **Mod-side `flora_kinds.xml` with lower `view_distance` for the grass kinds** (for example 150 → 80-100 m, the
   biggest grass kinds first). No binary patch, and it only applies when the mod is loaded.
   - Expected: the 80-150 m ring is about 70% of the area inside 150 m, so a large cut in instances where that ring is
     dense.
   - Risk: **whether a later module's kind with the same name replaces the Native one is unverified** (the engine loads
     the file from every module). Test with one kind and check the effect or the log. If duplicates are rejected, give
     the open-world terrain layers renamed kinds instead (`flora_layer_sets.xml`).
2. **Cap the far density-LOD bands at runtime** (open world only), keeping the near bands (L1-L4, 5-35 m) exactly as
   in native.
   - Redirect the rip-relative displacements of the L5-L7 loads in `0x3E3EB0` to a 6-float block the patcher allocates
     within ±2 GB of the module:
     - `0x3E3F69: F3 0F 59 25 <disp>` (L7 slope)
     - `0x3E3F79: F3 0F 58 25 <disp>` (L7 offset)
     - `0x3E3F71: F3 0F 59 1D <disp>` (L6 slope)
     - `0x3E3F81: F3 0F 58 1D <disp>` (L6 offset)
     - `0x3E3EBA: F3 0F 10 2D <disp>` (L5 slope → xmm5)
     - `0x3E3EC6: F3 0F 10 35 <disp>` (L5 offset → xmm6)
     - each disp = `block + k*4 − (site + 8)`
   - The block starts as the original values (35, 65, 56, 104, 112, 208), so nothing changes until the mod writes new
     ones before the open-world scene's terrain flora is built.
   - The table is built at scene or terrain init (`0x3E3380`) and rebuilt on a quality change, so write the values
     before `Scene.Read` of the world scene, or force a rebuild. Writing a different `foliage_quality` value makes
     `0x1B9770` rebuild; the patcher can poke the scene's cached `scene+0x718` to force that without editing config.
   - Example: L7 at 150 m and L6 at 110 m → q=1 values (0, 150) and (0, 110).
   - Expected: removes most instances beyond about 110-150 m.
   - Risk: low. The far grass fades out sooner; the near field is identical.
3. **Change the per-frame near-mode threshold** (`(0.125*fq + 0.5) * lod²` at `0x3E54AE`/`0x3E54B6`, which
   reference `0xB2D8EC` = 0.125 and `0xB2DAF4` = 0.5). The same displacement-redirect trick lets the mod write a scale
   at runtime, read every frame. It only moves the ~80 m near-mode/fade boundary, not the outer distance; useful as a
   per-frame "detail radius" knob.
4. **Not recommended**: forcing `q = 0` (`foliage_quality` 3-like) also shrinks the near bands (L1 5 → 3.25 m), which
   changes the native-quality near field.

Confidence:
- **High**: the config offsets, the formulas and where they are used.
- **Medium**: L7 meaning "no flora" rather than "sparsest"; whether the 59 ms comes mostly from the 100-320 m bands or
  from the dense near field (test option 2 with L7 at 150).
- **Low**: the module-merge behaviour of `flora_kinds.xml`.

# CopyFrom hitch

Static analysis only.

## Native path of `GameEntity.CopyFrom(scene, src, createPhysics, scripts)`

- Managed `CopyFrom` → `IGameEntity.CreateEmpty(scene, false, src, createPhysics, callScriptCallbacks)`, engine id 216.
  It is registered through the `[rbx+0x70]` registrar in `0x377xxx` (ids < 817; ids ≥ 817 use `0x37DD10`).
- **`0x4AAB30`** → **`0x1BCCC0`** (scene "create entity from source"):
  1. `0x1BCD6E..0x1BCE0B`: walks a global list (`*(0xD9E1B8)`; each node has an entity-pointer vector at `+0x28..+0x30`)
     **searching every vector for the source entity** (prefab or template registry check). O(registered entries) per
     call.
  2. `0x32F4B0`: deep copy of the entity (meshes, components, children).
  3. `0x32CDF0`, then **`0x1A1E10` (add to scene)**:
     - `walk_area_vertex` tags;
     - for a new root, a **linear duplicate check over all root entities of the destination scene**
       (`scene+0x99140..0x99148`, `0x1A1F83..0x1A1FAC`), O(mission-scene roots) per copied root;
     - then **`0x32D7C0`** (`game_entity`/`children`/`batched_physics_entity`, recursive over children).
  4. In `0x32D7C0`, **createPhysics** (`[rsp+0x51]`) → `0x330170` → **`0x3378A0`** (body creation):
     - physics world `vtbl+0x120` = **`0x361340`** (body from the entity's physics desc/shape; batched-physics-entity
       handling; mass check);
     - creates the rigid static/kinematic/dynamic via world `vtbl+0xF0/+0xF8/+0x100` (`0x366810`/`0x366C50`/`0x366E70`)
       and adds it to the PxScene (`PxScene vtbl+0x50`) under the scene lock `scene+0x99628`.
  5. Scripts: components are initialised after the add (managed `OnInit` callbacks when `callScriptCallbacks`).

## Physics shapes: cooked per copy?

- I found **no PhysX cooking on the CopyFrom body-creation path** (`0x3378A0` → `0x361340` → `0x366810`/…).
- Runtime cooking (PxCooking at `*(0xDA2260)+0x30`, through the insertion callback `PxPhysics vtbl+0x120`) exists only
  in:
  - heightfield creation (`0x366000`, `0x368600`; world `vtbl+0x60`/`+0x68`);
  - a small-mesh helper at world `vtbl+0xE8` (`0x36B150`);
  - resource-side cook functions at `0x152850`/`0x1531C0`.
- So the copy reuses the shape resource's PhysX meshes. I did not trace whether scaled instances get a new
  `PxMeshScale` geometry (cheap) or anything heavier. No per-scale cache was found.

## Found: the gate cost is navmesh, not physics

**Gate pieces**: the `CastleGate` script's init and state calls (`decomp CastleGate.cs` 352-355, 562-566, 623-629) call
`Scene.SetAbilityOfFacesWithId(groupId, enabled)`. Engine id 1032 → **`0x4C6560`** → **`0x402040`**:
- a **linear scan of every navmesh face** (`nav+0x478..0x480`, 3.5M faces) comparing the face group id `face+0x130`;
- for each face whose state actually changes, it flips `face+0x139` bit 0, invalidates the island id (`face+0x128 = −1`)
  and then **re-floods islands** (`0x3FE6A0`, called at `0x402633`/`0x4026BA`/`0x40270A`). On the single huge whole-map
  island that can be millions of faces.
- A gate calls it for `NavigationMeshId`, `ManagedNavigationFaceId` and `NavigationMeshIdToDisableOnOpen`. That is up to
  3 full face scans plus island re-floods per gate init.
- **Erratic**: when the faces are already in the requested state, there is no re-flood, only the scan. That matches
  1,054 ms in one run and fast in the next.
- The same applies to `BatteringRam`, and any script that toggles face groups.

**Rock/cliff pieces** (200-350 ms): not explained statically. The physics path shows no cooking, so measure it (below).

## Options (ranked)

1. **Split the copy and measure.** `CopyFrom(scene, src, createPhysics: false, scripts)` now; create the physics on a
   later frame with **`copy.SetPhysicsState(true, true)`**.
   - Engine `set_physics_state` → `0x4AE4F0` → `0x329DB0`: recursive over children. **If the entity has no body yet
     (`+0x278 == 0`), it jumps to `0x3378A0`**, the same creation routine CopyFrom uses. Verified.
   - `CreateVariableRatePhysics(true)` → `0x329F30` does the same for the variable-rate body (`+0x288`).
   - This tells you directly whether rocks and cliffs pay in physics or in the copy, and lets you budget body creation
     per frame.
   - Risk: low. Check that `SetPhysicsState(true)` gives the same body flags as `createPhysics` (both use `0x3378A0`
     with the scene's `+0x588` world).
2. **Gates: avoid the face-group re-flood.**
   - (a) Copy gate pieces with `scripts: false` and initialise the gate scripts only when the player gets close.
   - (b) Bake the gate face groups in the state the script will set, so `SetAbilityOfFacesWithId` finds no change: only
     the 3.5M-face scan, about 5-15 ms each.
   - (c) Engine fix (larger): the scan in `0x402040` could use a per-group face index, and the island re-flood could be
     limited to the gate's local area. That is a code-cave job.
   - Expected: removes the 200-1000 ms gate spikes. Risk: low for (a) and (b).
3. **Smaller per-copy O(N) costs** (likely ms-level): the registry search (`0x1BCD6E..0x1BCE0B`) and the destination
   root-duplicate check (`0x1A1F83..0x1A1FAC`). If timing shows ms per copy, the duplicate check can be skipped:
   `0x1A1E94: 0F 84 E9 00 00 00` (`je 0x1A1F83`, taken for parentless roots) → `0F 84 1D 00 00 00` (`je 0x1A1EB7`, the
   point the scan falls through to when no duplicate is found). That is safe for fresh copies, which are never already
   attached. The "already attached" warning is lost for every caller. Measure first.
4. Reading pieces straight into the mission scene (`Scene.Read` on the mission scene) avoids the deep copy, but not
   scripts (gates) or body creation, so it does not fix the spikes.

Confidence:
- **High**: the CopyFrom chain, the `SetPhysicsState` creation path, and the gate → `SetAbilityOfFacesWithId` → O(faces)
  plus island re-flood.
- **Medium**: no cooking on the copy path.
- **Low**: the cause of the rock/cliff 200-350 ms. Use option 1 to separate copy from physics.

# Physics overlap

Input: `profile_4000.txt` (4000 fighting, 34-53 ms). Static analysis only.

## 1. The main physics step is already asynchronous and overlaps the agent tick

- The physics world (`rglPhysX_physics_engine_world`, vtable `0xB06778`, pointer at `scene+0x588`; a second world
  for variable-rate bodies at `scene+0x590`) has:
  - **`vtbl+0xD0` = `0x367B80` "kick"**: allocates a physics tick task (vtable `0xB062A8`; args world, scene,
    `scene+0x2D9A`, dt, `scene+0x40B08`), stores it in `world+0x3C8`, and pushes it to the physics background thread
    (`**(0xDA2260)`, `push_task`). The task runs the substep logic (`0x365B00`/`0x365DE0`, substeps from `0x370730`) on
    that thread. PhysX itself spreads its tasks over the engine workers.
  - **`vtbl+0xD8` = `0x367C90` "wait"**: an untimed `_Cnd_wait` on `world+0x318` (`0x28E70`), then releases the task.
- **Mission tick** (`0x5AF560`):
  - kick at **`0x5AFB8E`** (`FF 90 D0 00 00 00`) near the start of the tick;
  - all agent stages, the contact solver and missiles run;
  - wait at **`0x5B1036`** (`FF 90 D8 00 00 00`);
  - then `scene tick` `0x1A2AC0`.
  - Both are gated on `mission+0x10447E1`, which the Mission constructor sets to 1 (`0x5BA871`), so this is always on.
- **Scene tick** (`0x1A2AC0`) has its own kick-then-wait at `0x1A2D2D`/`0x1A2D3D`, taken only when
  `scene+0xCA`, `scene+0xCB` and `scene+0x2D9A` are all set.
  - **Check at runtime that the open-world scene does not take both paths.** If it does, physics steps twice per frame,
    and the second step is fully synchronous.
- So the main-thread "PhysX" samples are not a synchronous step. They come from two things:
  - (a) the main thread executing PhysX tasks it picks up while it waits in the job scheduler (useful work);
  - (b) the **agent capsule world** below.
  - Part of the 8.2% ntdll is the `0x5B1036` wait, when physics takes longer than the agent tick.
- **Overlapping further**, moving the wait after the scene tick or kicking at the end of the previous frame:
  - the physics task writes ragdoll and prop transforms back into engine entities; the scene tick, render preparation,
    agent ground probes and missile raycasts read them;
  - kicking earlier makes the agent tick read last-frame physics (one frame of lag for corpses, props and missiles: fine
    visually);
  - **moving the wait past the scene tick risks data races**, because write-back would overlap with scene and visual
    updates.
  - Expected gain: only the measured `0x5B1036` wait (≤ 3 ms at 4000).
  - Measure it first: time the call at `0x5B1036`. If it is small, there is nothing to gain here.

## 2. "PhysX <- 0x5AF560": the agent capsule world, serial on the main thread

`mission+0x1184388` is a **`rglAgent_capsule_world_physx`** (vtable `0xB252A0`; created at `0x5ADF30`; its PxScene is
built in `0x649190`, the second `PxSceneDesc` user). It is a query-only PhysX scene of agent capsules.
- Serial loop over agents at **`0x5B00E0..0x5B019C`** in the mission tick:
  - capsule active → `vtbl+0x10` = **`0x649620`** (`0x5B015E`, `FF 50 10`): hash lookup of the agent's actor, then
    resize the shape if radius or height changed (`shape vtbl+0x40`), then pose update (`actor vtbl+0x90`/`+0x98`)
    when it moved beyond a threshold;
  - otherwise `vtbl+0x18` = `0x649BB0` (disable).
- After the loop: **`0x5B01B2` (`FF 50 20`)** → `0x649D50` → `jmp [PxScene vtbl+0x260]`. That is the scene-query flush
  (NpScene → SQ manager at `scene+0x21D0`), which updates the pruner for every moved capsule. Because it is a tail
  jump, the profiler shows PhysX frames directly under `0x5AF560`.
- Cost scales with agents that move each frame (all of them in a melee).
- **Not safe to move into a `parallel_for`**: PhysX scene writes must not run concurrently (the scene has no
  `eREQUIRE_RW_LOCK`; even with it, writes are serialised).
- Options:
  - **(a)** update capsules every other frame for agents far from any missile or ragdoll. Cave at `0x5B015E`: skip
    `vtbl+0x10` when `(agentIndex + frame) & 1` and the agent is not the player or near the camera. Missile hits on
    those agents use a capsule up to one frame stale, about 10 cm at running speed.
  - **(b)** raise the move threshold in `0x649620` (the `comiss` against `[rbx+0x10]`/`+0x14` and
    `[rbx+0x18..0x20]` at `0x6498CB..0x6499CC`).
  - Expected: 2-4 ms (most of the "PhysX <- 0x5AF560" share). Risk: medium (missile hit accuracy).
  - Unknown: which systems query this world (missiles? the contact gather?). Check before striding.

## 3. Barrier spin (11.2%)

- `0x73B0C0` (engine free) in the chain is a stale entry. The real barrier owners are `0x5AF560` stages,
  **`0x5B9C50`** and `0x1B8750` (render prep).
- `0x5B9C50` runs `parallel_for` with **grain 1** (`0x5B9E1C`, `0x5B9E74`) over agents, bodies `0x5CC0E0`
  (AI movement / path planner `0x6A4900`) and `0x5CBFF0`. The chunks are already single agents.
- The spin is therefore the **single slowest agent update**: a long A\* in `0x4DCF50` on the whole-map navmesh (no
  node cap), or a slot wait in `0x404FB0`, or the giant contact island in the solver stage.
- More agents means more long searches per frame, so the tail grows.
- Fix: **cap A\* expansions**. Code cave in the `0x4DCF50` expansion loop: count popped nodes, and above N (for example
  20,000) end the search as failed or partial. Or budget path recalculations per frame (a per-frame counter checked in
  `0x6B1AF1`; agents over budget keep their old path one more frame).
- Expected 2-4 ms off the barrier at 4000. Risk: medium (long-distance paths fail more; acceptable if retried next
  frame). Confidence: medium.

## Ranked

1. Cap A\* expansions or budget path recalculations (barrier tail): **2-4 ms**; medium risk; medium confidence.
2. Capsule-world stride or threshold (`0x5B015E` cave or `0x649620` thresholds): **2-4 ms**; medium risk (missile
   accuracy); medium-high confidence on the mechanism.
3. Verify the scene tick does not step physics a second time (`0x1A2D2D` path); if it does, gate it. Up to a full
   physics step saved; low risk.
4. Later kick or later wait for the main physics step: **≤ 3 ms**, high race risk. Only if the `0x5B1036` wait proves
   large.

# Day/night

Static analysis only. Builds on the 2026-10-11 atmosphere notes (live block at `scene+0x33F0`, version at `+0x3740`).

## What the ~270 ms is

- Every atmosphere setter (`Scene.TimeOfDay` = `0x4C4F70`: `inc [scene+0x3740]`, write `+0x341C`; the same for
  sun, fog and the rest) **only bumps the version**.
- The expensive part is what the version bump triggers in render preparation: `0x1A4380` → `0x37E290` (environment
  probes and maps, `"envmap_probe_pos_radius"`).
  - At `0x37F195` it compares the stored version `[envmap+0x130]` with `scene+0x3740`. On a mismatch it resets the
    envmap state machine `[envmap+0x4C]` and runs **`0x382540`**: the full environment re-render.
  - **`0x37FDA0` "scatter environment reflection X+/X−…"**: the sky-scattering cubemap.
  - **`0x380560` "environment reflection X+/X−…"**: renders the **scene** into a cubemap, six faces of the whole open
    world.
  - Then prefiltering into `envmap_16f_1`/`_2` and `scattermap_container`.
  - In the open world the six scene renders are the bulk of it (two frames: render plus prefilter).
- **The sky, sun, fog and colours do not need the version bump.** Render setup `0x1B9E60` copies the live block into
  the render copy every frame:
  - at `0x1BA2BB` it compares `scene+0x3AA0` with the version, but `+0x3AA0` is only ever set to −1 (`0x19F726`,
    `0x1AF7BA`), so the copy `0x196190(scene+0x3750 ← scene+0x33F0)` always runs;
  - so any value written into the live block shows on the next frame. Only the environment reflection/ambient cubemaps
    wait for a version change.

## Cheap per-frame path (no patch)

1. Once, after the mission scene exists: **`MBMapScene.LoadAtmosphereData(missionScene)`** (`0x62B830`).
   - Creates an `rglInterpolated_atmosphere` at `scene+0x3748` from the keyframed `Atmospheres/Interpolated/*.xml`.
   - The name is hard-coded **"campaign_map"** (string `0xB24790`, loaded at `0x62B8D1`). To use the record's
     `InterpolatedAtmosphereName` (for example `semicloudy_field_battle`), patch that `lea` to point to your own string
     (7 bytes, `lea rdx,[rip+X]` → new disp), or call the constructor `0x41FB40` and loader `0x424680` yourself.
2. Every frame (or every few frames): **`MBMapScene.SetFrameForAtmosphere(missionScene, hour*10, cameraZ, false)`**
   (`0x62C510`). This is what the map does each frame (`MapScene` view: `SetFrameForAtmosphere(Scene, TimeOfDay*10,
   LastFinalRenderCameraFrame.origin.z, forceLoadTextures)`). It:
   - evaluates every curve into the live block (`0x421330`);
   - blends the precomputed scattermaps (`0x423F00`, `"blended_scattermap_16f_2"`), which is cheap GPU work;
   - sets the `"Daytime"` sound parameter.
3. **Immediately restore the version counter**:
   `int v = *(int*)(scene + 0x3740)` before the call, write it back after.
   - `0x62C510` increments it at `0x62C5A3` / `0x62C94B` / `0x62C965`, and the renderer only reads it later in the
     frame.
   - Result: the sun direction, sky colour, fog, ambient and the blended sky scattering animate smoothly, and the
     environment re-render is not triggered.
   - The same restore trick works for the plain setters (`SetSunAngleAltitude`, `SetFog`, …) if you drive the values
     from C# instead of curves.
4. **Refresh reflections and IBL occasionally**: skip step 3 once (let the bump through) every N game minutes or at
   dawn and dusk, accepting one hitch. Otherwise reflections and ambient from the cubemaps stay at the last refresh's
   time of day; that is noticeable at night if never refreshed.
   - Hide the hitch behind natural pauses (menus, conversations) where possible.

## Optional patch: cheaper refreshes

Skip the scene-geometry cubemap and redo only the sky-scatter part by NOP-ing the call to `0x380560` in `0x382540`
(`0x382E4E`). Reflections then lose local geometry (sky only), which in an open world mostly looks fine. Untested;
check the `envmap_render_container` consumers first.

## Risks

- `SetFrameForAtmosphere` dereferences `scene+0x3748` without a null check: call `LoadAtmosphereData` first.
- The "campaign_map" curves are tuned for the map camera (`cameraElevation` feeds fog/scatter): pass a fixed eye
  height or tune it.
- Season and weather objects are unchanged by this; see the 2026-10-11 notes.

# A* cap

Design for `0x4DCF50` (navmesh A\*): cap the number of closed nodes per search and return "no path" above it.

- **Where nodes are counted**: the per-pop back edge at `0x4DD7D5..0x4DD7E6`:
  - `3B C2` `cmp eax, edx` (target face stamp vs search id)
  - `49 BA AB AA AA AA AA AA AA 2A` `movabs r10, 0x2AAAAAAAAAAAAAAB`
  - `0F 8E 59 FA FF FF` `jle 0x4DD240` (not reached: pop the next node)
  - the fall-through at `0x4DD7E7` is the success path.
- **Give-up target**: `0x4DD8B4`: `xor bl,bl; mov rcx,[rbp+0x170]; call 0x405060` (clear the output path);
  `jmp 0x4DD831` (release the search slot `[rdi + r9*4 + 0x618]`, free the open list, return false). This is the same
  exit as "open list exhausted", so callers see a normal unreachable result. At the hook `rdi` = navmesh (`0x4DD7AA`)
  and `r9` = slot (used at `0x4DD7B1`), as the exit needs.
- **Counter**: one dword per search slot (8 slots, exclusive per search through the `lock bts` at `+0x618`). The array
  lives in the cave page: `counters[8]`.
- **Hook 1 (reset)** at slot acquisition, `0x4DD14E`: `4C 63 F0 44 89 B5 80 01 00 00` (`movsxd r14,eax; mov
  [rbp+0x180],r14d`) → `E9 <cave1>` + 5×`90`.

  ```
  cave1:  4C 63 F0                    movsxd r14, eax
          44 89 B5 80 01 00 00        mov [rbp+0x180], r14d
          4C 8D 1D <rel32 counters>   lea r11, [rip+counters]
          43 C7 04 B3 00 00 00 00     mov dword [r11+r14*4], 0
          E9 <rel32 → 0x4DD158>       jmp back          (r11 is free here; rewritten at 0x4DD292)
  ```

- **Hook 2 (count)** at `0x4DD7D7` (16 bytes: the `movabs` plus `jle`) → `E9 <cave2>` + 11×`90`. The flags from
  `cmp eax,edx` at `0x4DD7D5` survive the jump.

  ```
  cave2:  49 BA AB AA AA AA AA AA AA 2A movabs r10, 0x2AAAAAAAAAAAAAAB   ; original
          0F 8F <rel32 → 0x4DD7E7>    jg   found              ; original fall-through
          4C 8D 1D <rel32 counters>   lea  r11, [rip+counters]
          43 FF 04 8B                 inc  dword [r11+r9*4]
          43 81 3C 8B <CAP>           cmp  dword [r11+r9*4], CAP
          0F 83 <rel32 → 0x4DD8B4>    jae  give_up
          E9 <rel32 → 0x4DD240>       jmp  next_node
  ```

  - The cave must be within ±2 GB: `VirtualAlloc` near the module, as for the other caves.
  - `rax` and `r11` are dead at both points (`0x4DD240` reloads `r8`/`rcx`; `r11` is rewritten at `0x4DD292`).
- **CAP**: 16,384 (`00 40 00 00`).
  - Battle-scale paths close a few hundred to a few thousand faces.
  - A failing search on the whole-map island would otherwise close millions.
  - Make it a value the patcher writes, so it can be tuned (8k-32k).
- **What callers see**: `false` and an empty path, exactly like a cross-island or blocked target.
  - The agent path planner (`0x6B1AF1` → `0x6AE83F` → `0x6C05A0` → `0x4DCF50`) treats it as "no path" and retries at
    its next recalculation. It stops instead of freezing in a search.
  - The direct-line shortcut before A\* (`0x4F93A0` raycast) still gives straight paths when the line is clear.
  - Long but valid paths over CAP will now fail. For the open world that is the intent: very long routes should go
    through your own waypoints, not one A\*.
- **Interaction with ReachabilityGuard-style checks**:
  - the managed scene path queries (for example `GetPathDistanceBetweenPositions`, through `0x4CAFB0` → `0x4DCF50`)
    are capped too, so they also return "unreachable" for very long routes;
  - the guard should treat "unreachable" as "unknown or too far": fall back to the straight-line distance, a waypoint,
    or a retry later, rather than teleporting or despawning on that alone.
  - If you need uncapped queries from managed code, toggle a global "cap enabled" dword (checked in cave2 before the
    `cmp`) around those calls, on the main thread only, when no agent `parallel_for` is running.
- Risk: medium. Confidence: high on the hook points and exits (read from the code); medium on how the agent planner
  behaves after more failures (watch for agents standing still near unreachable targets).
