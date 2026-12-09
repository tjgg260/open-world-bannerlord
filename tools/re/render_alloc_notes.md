# The per-frame render-object allocators (the first-frames freeze)

TaleWorlds.Native.dll v1.5.5, image stamp `0x6ac88eb2`, RVAs. Static RE, 2026-10-18, following the naval session's
hang analysis (GAMEPLAY_PLAN.md known issues, main 5c7f81f). Patch: `CalradiaWorldEngine/src/RenderAllocPatch.cs`.
Tools: `regmap.py`, `disfn.py`, `fieldref.py`, `callers.py`, and `pagescan.py` (new: lists the page arithmetic of a
paged allocator's users).

## The pools

The engine object is at the global `0xD9E160` (the upload loads it at `0xB3A1D`; it's the same object as the bone
allocator's in NATIVE_FINDINGS.md). Inline in it, double-buffered (stride `0x248`):

| Pool | Buffer k at | Buffer index at | Entry | Page (shift 12) |
|---|---|---|---|---|
| A | `engine + 0x23C8 + k*0x248` | `engine + 0x2858` | 160 B | `0xA0000` |
| B | `engine + 0x2860 + k*0x248` | `engine + 0x2CF0` | 304 B | `0x130000` |

Each buffer is `{ int cursor; void* pages[64] (+8); byte notReady[64] (+0x208) }`, 0x248 bytes. A third pool of the
same family sits at `engine + 0xF470` (128-byte entries, shift 12: its allocator is inlined at `0xD7180`, its upload
at `0xB4277`). It isn't part of this patch: the hang stacks showed only A and B.

## Who touches them

- **The allocators** `0xDA1C0` (A) and `0xDA0E0` (B): `lock xadd` on the cursor, then the first and last page of the
  reservation (`index >> 12`). Each missing page is allocated (`mov edx, 0xA0000` / `0x130000`), published with
  `lock cmpxchg`, and its notReady byte cleared; other threads spin on notReady (`0xDA264`). **No bounds check**:
  past 262,144 entries the page index walks into the notReady bytes, and every worker spins forever.
- **The fillers**, called by the render-list job `0xC3090`: `0xD6F90` (a whole list, ~25 call sites) and `0xD70D0`
  (one object, 4 call sites). Each object gets a slot in A and in B; their indices go to object +0x214 / +0x218, their
  addresses to +0x288 / +0x290 (page = `index >> 12`, offset = `index - (page << 12)`, times 160 or 304). These are
  the only callers of the allocators (`callers.py`).
- **The reset** `0xD4140`, called from `0xC24D0`: it swaps the buffer index and zeroes the cursor (`xchg`). Pages are
  kept.
- **The trim** `0xB34D0`, also from `0xC24D0`: it frees every page above the cursor's last (from
  `(cursor >> 12) + 1` to 63) and sets their notReady bytes. Memory therefore follows each frame's real object count.
- **The upload** `0xB39D0`, from `0xB4CF0`:
  - pages in use = `((cursor - 1) >> 12) + 1`;
  - the GPU buffer (engine +0x1590, structured, stride 0xA0 / 0x130) is recreated when it holds fewer than
    `pages << 12` elements;
  - it is mapped, and each page is copied: `min(page bytes, remaining)` bytes to destination `page * page bytes`
    (A: `lea rcx,[rax+rax*4]; shl rcx, 0x11`; B: `imul rcx, rax, 0x130000`).

  Pages are therefore contiguous in the GPU buffer, and an object's index is a plain linear index into it whatever
  the page size.
- **Memory stats** `0xB2E10` (`pages << 12` times the entry size) and `0xB3250` (cursor times entry size: no page
  arithmetic).

## The patch: 26 sites, the page shift 12 -> s (default 15)

| Function | Sites |
|---|---|
| `0xDA1C0` (A) | `0xDA1DE` shr, `0xDA1E6` shr, `0xDA227` page bytes `160 << s` |
| `0xDA0E0` (B) | `0xDA0FE` shr, `0xDA106` shr, `0xDA147` page bytes `304 << s` |
| `0xD6F90` | `0xD7009` shr, `0xD7049` shl (A); `0xD7071` shr, `0xD708B` shl (B) |
| `0xD70D0` | `0xD710D` shr, `0xD7119` shl (A); `0xD714C` shr, `0xD7151` shl (B) |
| `0xB2E10` (stats) | `0xB2ECE` shl (A), `0xB2F1E` shl (B) |
| `0xB34D0` (trim) | `0xB357B` shr (A), `0xB35E1` shr (B) |
| `0xB39D0` (upload) | A: `0xB3A69` shr, `0xB3A78` shl, `0xB3C60` copy size `160 << s`, `0xB3C77` destination shift `s + 5`; B: `0xB3E55` shr, `0xB3E64` shl, `0xB4090` copy size `304 << s`, `0xB40A3` destination stride `304 << s` |

Every shift is an imm8 and every size an imm32, so instruction lengths don't change and no code is added. Each
site's original bytes are checked; the patch is all or nothing, and it is skipped on another build. It goes in at
module load, and only while all 256 page pointers (2 pools x 2 buffers x 64) are still null. A page allocated at the
old size and indexed with the new shift would be overrun.

**Capacity** at s = 15: 64 x 32,768 = 2,097,152 objects a frame per pool (8x). Pages are 5 MB (A) and 9.5 MB (B),
allocated only when the frame reaches them and trimmed when it doesn't.

## Limits and risks

- **No bounds check fits in place.** The allocator has no spare bytes for a compare against 64. Past 2M objects a
  frame the hang comes back.
- **GPU buffer size.** The upload buffer is `pages in use << s` elements, so at s = 15 it grows in 5 / 9.5 MB steps.
  A frame of 440,000 objects makes pool B's buffer ~128 MB, D3D11's guaranteed minimum resource size. Larger
  resources depend on the card (a quarter of VRAM): fine on the user's machine, but it's why s stays at 15 and not
  more.
- **A precedent.** The bone allocator crashed at 8x (shift 16, NATIVE_FINDINGS.md), cause unknown. If this one
  misbehaves at 15, try `render_alloc_shift=14` (4x, 1M objects a frame) before anything else.
- The third pool (`engine+0xF470`) and the bone and matrix pools have the same design. If a hang ever shows workers
  spinning in `0xD7180`'s loop, that pool needs the same treatment: its sites are listed above.

## Verifying

- `RenderAllocPatch.Tick()` logs every 10 s: "render alloc: peak N / M render objects a frame (capacity C, vanilla
  262,144)". It reads the pools' cursors from the engine object; it reads only, never writes.
- Runs: a normal start-up (the run that froze), and the worst case (`road_patches=1`, `grass_far_distance=600`: all
  flora and road patches streamed at once).
