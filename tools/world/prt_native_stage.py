"""The builder's stage for native's probes (light_native_probes, ProbeTiles.NativeStore): keeps
<module>/prt_native_<world>.bin valid for the world just built, since the runtime refuses a store whose stamp isn't this build's
native_settlements_<world>.tsv. The store goes in the module beside that table (the runtime's first place to look), so the module
carries it; one left in the builder's cache (~/cwe_world_cache/prt_native, the runtime's second place) is moved in.

The store takes about 8 minutes. Its contents depend only on the settlements' frames, their wall levels, the window's lattice, the
world's fine heights (columns under them are dropped) and the tools, and a rebuild usually changes none of them, so those are hashed beside the store: if they match, only the stamp is
rewritten. By hand, after a build:

    python -I tools/world/prt_native_stage.py <module dir> <world>
"""
import hashlib
import os
import struct
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.dirname(HERE)
STORE_TOOL = os.path.join(HERE, 'prt_native_store.py')
FRAMES_TOOL = os.path.join(TOOLS, 'pairs', 'settlement_frames.py')


def _inputs_key(module, world, frames):
    """What the store's probes depend on. Of a frame, only the placement: the pair count and the errors aren't used."""
    h = hashlib.sha256()
    for line in open(frames, encoding='utf-8'):
        if not line.startswith('#'):
            h.update('\t'.join(line.split('\t')[:6]).encode() + b'\n')
    h.update(open(os.path.join(module, f'native_wall_levels_{world}.tsv'), 'rb').read())
    scene_dir = os.path.join(module, 'SceneObj', world)
    h.update(open(os.path.join(scene_dir, 'prt_window.bin'), 'rb').read(48))
    h.update(open(os.path.join(scene_dir, 'prt_pilot.txt'), 'rb').read())
    h.update(open(STORE_TOOL, 'rb').read())
    fine = os.path.join(module, f'terrain_fine_{world}')   # (prt_native_store.above_ground drops columns under it)
    for name in sorted(os.listdir(fine)) if os.path.isdir(fine) else []:
        h.update(name.encode() + hashlib.blake2b(open(os.path.join(fine, name), 'rb').read(), digest_size=16).digest())
    return h.hexdigest()


def _stamp_of(path):
    with open(path, 'rb') as fh:
        head = fh.read(12)
    return struct.unpack_from('<I', head, 8)[0] if len(head) == 12 and head[:4] == b'CWEN' else None


def build(module, world, cache=None):
    sys.path.insert(0, HERE)
    import prt_native_store
    cache = cache or os.path.join(os.path.expanduser('~'), 'cwe_world_cache', 'prt_native')
    os.makedirs(cache, exist_ok=True)
    store = os.path.join(module, f'prt_native_{world}.bin')
    keyfile = store + '.key'
    frames = os.path.join(cache, f'frames_{world}.tsv')
    cached = os.path.join(cache, f'prt_native_{world}.bin')
    if not os.path.exists(store) and os.path.exists(cached):
        os.replace(cached, store)   # (same drive: a rename)
        if os.path.exists(cached + '.key'):
            os.replace(cached + '.key', keyfile)
        print(f'prt native store: moved {cached} into the module')
    started = time.time()
    subprocess.run([sys.executable, '-I', FRAMES_TOOL, '--world', world, '--module', module, '--out', frames], check=True, stdout=subprocess.DEVNULL)
    key = _inputs_key(module, world, frames)
    stamp = prt_native_store.fnv(os.path.join(module, f'native_settlements_{world}.tsv'))
    old = open(keyfile, encoding='ascii').read().strip() if os.path.exists(keyfile) else ''
    if old == key and os.path.exists(store) and _stamp_of(store) is not None:
        if _stamp_of(store) != stamp:
            with open(store, 'r+b') as fh:
                fh.seek(8)
                fh.write(struct.pack('<I', stamp))
        print(f'prt native store: inputs unchanged, {store} stamped {stamp:08x} ({time.time() - started:.0f} s)')
        return store
    if os.path.exists(keyfile):
        os.remove(keyfile)   # (a failure below leaves no key, so the next build doesn't trust what's there)
    subprocess.run([sys.executable, '-I', STORE_TOOL, '--world', world, '--module', module, '--frames', frames, '--out', store], check=True)
    if _stamp_of(store) != stamp:
        raise RuntimeError(f'{store} has stamp {_stamp_of(store)}, the settlement table {stamp}')
    with open(keyfile, 'w', encoding='ascii') as fh:
        fh.write(key + '\n')
    print(f'prt native store: {store} built, stamp {stamp:08x} ({time.time() - started:.0f} s)')
    return store


if __name__ == '__main__':
    build(sys.argv[1], sys.argv[2])
