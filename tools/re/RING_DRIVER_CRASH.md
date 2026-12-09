# The terrain ring's driver crash (nvwgf2umx+0x17378F)

Read offline on 2026-11-01, from 5 saved crashes and Native v1.5.5 (0x6ac88eb2). The fix is compiled, not run.

## What was seen
- All 5 crashes are the same access violation: `mov r8, [r8]` at nvwgf2umx+0x17378F, with r8 holding a non-pointer such as `0x000100080004001E`.
- The crashing thread is never the main thread, and no return into Native turns up on its stack. The driver has its own worker threads (they show in the THREADS snapshots), so it's most likely one of those.
- All 5 stacks hold the same numbers: 0x401 x 0x401, row pitch 0x880, slice pitch 0x220880. That is a ring node's 1025 x 1025 height texture, so the driver was handling that upload.
- In 4 of 5, the crash comes 1-3 ms after the log line `uploaded ... committed again`. In the fifth (133253) no line was written, and node 6,6's 3 s re-commit fell due within about 30 ms of the crash.
- Uploads per crash, ring runs since 2026-10-26:

| Runs | Loads | Uploads | Driver crashes |
|---|---|---|---|
| realpace | 9 | 110 | 4 |
| no realpace | 47 | 603 | 1 |

So real-time pacing makes it about 20 times likelier per upload but isn't needed for it. Why pacing changes the odds is not known.

## The cause (likely; only a run can prove it)
The ring calls the engine's height commit (0x431240) on the main thread. That function Maps the texture at 0x43166F (context vtable +0x70, WRITE_DISCARD) and Unmaps it at 0x4319B0 (+0x78), on the context at `[[0xD9E140]+0x1CD8]+0x8420` (the global read at 0x43162C). A D3D11 context is not safe to use from two threads at once.

- The engine has a separate, pipelined render thread: its task loop is 0x229960, its message dispatcher 0x158C30.
- That thread makes the D3D calls: stacks show `d3d11 < ... < N+0x158903 < N+0x159963 < N+0x229B4B` and Present through `N+0x158B08`.
- It runs alongside the main thread's managed tick. In 10 saved snapshots across recent runs with both threads visible, 7 have main in managed code with the render thread working, 2 of those inside d3d11.
- The engine keeps to this rule itself: 0x2C53C0 compares the current thread with the render thread's id and sends the update there as a task if they differ. The height commit has no such check, most likely because the engine only uses it when it isn't rendering.

Why the crash lands on a driver thread: the main thread's Map and Unmap would corrupt the state the render thread's calls are using, and the driver's worker reads it later. That part is inference. The 3 s re-commit was only the suspect because it does most of the real uploads; turning it off would not have fixed this, as stage 1's commit takes the same path whenever it uploads.

## The fix
`terrain_ring_commit_on_render` (1 = on, TerrainLod.CommitHeights): every height commit runs on the render thread, with the main thread waiting.

- **The task:** a copy of the frame sync's task vtable (0xAF1A80) in our own page, with the run slot (+0x68) pointing at a small stub. The stub times 0x431240 and sets a done flag. One reference is held for good, so it is never freed.
- **The send:** the engine's own call (0x44A70, with the queue global at 0xD9A130), as 0x2C53C0 uses it. The queue is one thread's, in order.
- **The wait:** the main thread polls the flag, so nothing the commit reads changes under it. After 3 s it logs, and later commits return to the main thread.
- **Checks:** the Native stamp, plus 4 vtable slots against what was read. If they differ, or the caller is already on the render thread, the commit runs directly.
- **Cost:** main now waits for the render thread to reach the task, on top of the upload. The log's upload line gives the mean. Not measured yet.
- **Not routed:** the normal map commit (0x41A5A0) stays on the main thread, because the open world's nodes don't use it (Swap.Normals is off).
