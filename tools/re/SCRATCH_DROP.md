# The settlement loader's scratch drop: what Scene.ClearAll waits on (perf lane, 2026-11-03)

TaleWorlds.Native.dll as shipped on 2026-10-27 (14,212,960 bytes; the build our patches are stamped for). Static RE, tools/re/disfn.py / disann.py and a REX.W [rip+disp32] reference scan.

## The evidence
The hang capture (`hangms:300 hangduring:piece_read`, Mini, build 62, 2026-11-03 05:12-05:23) caught five piece "reads" over 300 ms (414-457 ms). All were the read right after the scratch scene was dropped ("1 in scratch"). All five main-thread stacks were the same:

```
ntdll / KERNELBASE wait <- MSVCP140+0x176EA <- Native+0x28ECE <- +0x2298F3 <- +0x44D7C <- +0x1AEFA0 <- +0x1AF3E2
managed: Scene.ClearAll <- NativeSettlementLoader.DropScratch <- ReadAndCopy <- LoadPiece <- StreamStep
```

ReadAndCopy drops a full scratch scene (ScratchBatch = 20 pieces) before its Read, so the drop was logged as read time.

Scratch drops over the same ride: median 4 ms, worst 449 ms (226 drops). On the clean 12:40 ride (build 60): median 5 ms, worst 92 ms (225 drops).

## The chain
- **0x1AF3B0 (Scene.ClearAll's native body)** calls 0x1AEF60 (rcx = scene, dl = r8b = 1) first.
- **0x1AEF60** begins: `rcx = [0xD9A130]; if (rcx) call 0x44D60`. Only then does it walk the scene's tables (+0x99140.., +0x99680..).
  - **0xD9A130** is the engine's job system: a 0xA50-byte object made by 0x43B40 in start-up 0x27A80 (next to "/maxThreadCount").
  - Layout of that object: four vectors at +0x08/+0x28/+0x48/+0x68 (begin, end, cap, 3), three semaphores at +0x90/+0x98/+0xA0 (CreateSemaphore, max 0x7fffffff), and the thread count at +0xA4C.
- **0x44D60(job system)** calls `0x229800(rcx = [[js+8]+8])`, i.e. element 1 of the vector at +0x08 (a specific job queue or thread). After the wait it locks and unlocks the mutex at `[0xD9E140]+0x20`.
- **0x229800(queue)** posts a synchronous task and waits for it:
  - It builds an event on its own stack: a condition variable at rsp+0x40, a mutex at rsp+0x88, the flag at +0x98.
  - It allocates a 0xD0-byte task (vtable 0xAF9CD0, ref-counted: +0x28 is `lock inc [rcx+8]`) whose +0xC8 points at that event. It pushes the task with the queue's first virtual (`[[queue]]`), then calls 0x28E70.
- **0x28E70** is an auto-reset event wait: it locks the event's mutex, loops cnd_wait while byte +0x98 == 0, then clears it.

So the drop's first act is a **FIFO fence on one of the engine's job queues**. It returns once that queue has run every job queued before the fence task. The wait depends on that queue's backlog, not on our scene. A machine stall that holds up the job threads holds up every drop: 92 ms worst on a clean machine, 449 ms tonight.

## What can and cannot be done
- **Skipping or shortcutting the fence: no.** It's the engine making sure no queued job still touches the scene's entities before they're cleared (inferred from where it sits; that's what a fence before a clear is for). Removing it would route around a safety check.
- **Reusing one scratch scene without ClearAll: no.** Entities removed from an unticked scene keep stale slots, and the next Read's script pass walks them (0x1AA010 / 0x3BE6E9 crashes, recorded in ReadAndCopyPiece). The drop exists because of that.
- **Polling the queue's backlog without blocking:** possible in principle (queue object = `[[0xD9A130]+8]+8`), but its layout isn't RE'd. Not attempted.
- **Done, behind `scratch_drop_own_frame` (default 0):** the drop no longer happens inside a piece read.
  - A full scratch scene (or the one left when a settlement finishes) is dropped at the start of the next StreamStep. That frame reads no piece.
  - Each drop is logged `scratch drop N ms (k pieces read into it; drops so far, worst)`.
  - The read loop stops when the scratch scene is full, so the inline drop in ReadAndCopy isn't reached by settlement pieces. Far-shell chunks and interiors keep it.
  - What it buys: a drop's wait no longer stacks on a piece read in the same frame, and logs and frame records show which is which. It doesn't make the fence shorter.

## Open
- S1's 4,145 ms read of town_EN1 0113 (build 62 look, 17 pieces in scratch, so not a drop) has no stack. The next ride with `hangms:300 hangduring:piece_read` should catch any read over 1 s outside a drop.
- Which queue element 1 of the +0x08 vector is (a worker, or the render or loader thread), and what typically sits in it during a ride.

## Fewer and hidden drops (coordinator, 2026-11-03)
- `scratch_batch` (20): pieces per scratch scene. The wait is the queue's backlog, not the scene's size, so 40 or 80 should mean half or a quarter as many waits. The cost to watch is each Read walking every entity already in the scratch scene, plus the memory it holds. The drop line logs the private MB before and after.
- `scratch_drop_when_still` (0; needs `scratch_drop_own_frame`): a drop waits for a still camera.
  - "Still" means the render camera moved under 2 cm and turned under ~0.2 deg since the last check, or a conversation is on.
  - While the camera moves, a full scratch scene keeps taking pieces up to `scratch_batch_cap` (0 = 2 x scratch_batch) and is dropped there regardless.
  - A still camera drops a scratch scene early once it holds half a batch.
  - A finished settlement's scratch scene waits at most 5 s.
  - Feasible as built. A menu that pauses the mission never ticks the loader, so only conversations and standing still count, not menus.
- The proof ride logs each drop's reason (full / settlement done / at the cap / settlement done 5 s ago / camera still).
