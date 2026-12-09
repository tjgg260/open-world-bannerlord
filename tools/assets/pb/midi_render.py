"""R-141: render Persistent Bannerlord's MIDI tunes to audio with their own soundfonts (offline, no game, numpy only).

PB plays its tunes live through a soundfont synthesiser in its own C# (multiplayer, not loaded). Native music (PSAI) and
native tavern musicians play recorded audio, so each tune we use is rendered here once, to .ogg (ffmpeg), and shipped as
audio. The synthesiser is a plain SoundFont 2 sample player: zones by key and velocity, the sample's loop, the volume
envelope (delay, attack, hold, decay, sustain, release), initial attenuation, tuning, pan; channel volume, expression,
pan and the sustain pedal. No filter or modulation envelopes, no chorus; a short room reverb is added after the mix.

    python -I tools/assets/pb/midi_render.py --list-presets <file.sf2>
    python -I tools/assets/pb/midi_render.py --list-programs <file.mid>
    python -I tools/assets/pb/midi_render.py <file.mid> <file.sf2> <out.wav> [--program-map 1=0:29,10=0:0] [--room 0.18]
"""
import argparse
import math
import os
import struct
import sys
import wave

import numpy as np

RATE = 44100


# ------------------------------------------------------------------ SoundFont 2

class Zone:
    __slots__ = ('gens', 'inst', 'sample')

    def __init__(self):
        self.gens = {}
        self.inst = None
        self.sample = None


def _chunks(data, off, end):
    while off + 8 <= end:
        cid, size = data[off:off + 4], struct.unpack_from('<I', data, off + 4)[0]
        yield cid, off + 8, size
        off += 8 + size + (size & 1)


class SoundFont:
    def __init__(self, path):
        data = open(path, 'rb').read()
        if data[:4] != b'RIFF' or data[8:12] != b'sfbk':
            raise ValueError('not a SoundFont 2 file: ' + path)
        self.samples16 = None
        pd = {}
        for cid, off, size in _chunks(data, 12, len(data)):
            if cid != b'LIST':
                continue
            kind = data[off:off + 4]
            for sid, soff, ssize in _chunks(data, off + 4, off + size):
                if kind == b'sdta' and sid == b'smpl':
                    self.samples16 = np.frombuffer(data, dtype='<i2', count=ssize // 2, offset=soff)
                elif kind == b'pdta':
                    pd[sid.decode('ascii')] = data[soff:soff + ssize]
        self.shdr = []
        for i in range(len(pd['shdr']) // 46 - 1):
            name, start, end, ls, le, rate, pitch, corr, link, typ = struct.unpack_from('<20sIIIIIBbHH', pd['shdr'], i * 46)
            self.shdr.append(dict(name=name.split(b'\0')[0].decode('latin-1'), start=start, end=end, ls=ls, le=le,
                                  rate=rate, pitch=pitch, corr=corr, type=typ))
        self.insts = self._zones(pd['inst'], 22, pd['ibag'], pd['igen'], 53, 'sample')
        presets = self._zones(pd['phdr'], 38, pd['pbag'], pd['pgen'], 41, 'inst', header='<20sHHH')
        self.presets = {}
        for name, prog, bank, zones in presets:
            self.presets.setdefault((bank, prog), (name, zones))

    @staticmethod
    def _zones(hdr, hsize, bag, gen, link_gen, link_attr, header='<20sH'):
        out = []
        n = len(hdr) // hsize - 1
        heads = [struct.unpack_from(header, hdr, i * hsize) for i in range(n + 1)]
        for i in range(n):
            h, h2 = heads[i], heads[i + 1]
            b0, b1 = h[-1], h2[-1]
            zones = []
            glob = None
            for b in range(b0, b1):
                g0 = struct.unpack_from('<H', bag, b * 4)[0]
                g1 = struct.unpack_from('<H', bag, (b + 1) * 4)[0]
                z = Zone()
                for g in range(g0, g1):
                    op = struct.unpack_from('<H', gen, g * 4)[0]
                    if op in (43, 44):
                        lo, hi = struct.unpack_from('<BB', gen, g * 4 + 2)
                        z.gens[op] = (lo, hi)
                    else:
                        z.gens[op] = struct.unpack_from('<h', gen, g * 4 + 2)[0]
                if link_gen in z.gens:
                    setattr(z, link_attr, z.gens.pop(link_gen))
                    zones.append(z)
                elif b == b0:
                    glob = z
            name = h[0].split(b'\0')[0].decode('latin-1')
            if glob is not None:
                for z in zones:
                    for k, v in glob.gens.items():
                        z.gens.setdefault(k, v)
            if header == '<20sH':
                out.append((name, zones))
            else:
                out.append((name, h[1], h[2], zones))
        return out

    def preset(self, bank, prog):
        for key in ((bank, prog), (0, prog), (128 if bank == 128 else 0, 0)):
            if key in self.presets:
                return self.presets[key][1]
        return next(iter(self.presets.values()))[1]

    def voices(self, bank, prog, key, vel):
        """(generators, sample) for every instrument zone this note sounds."""
        out = []
        for pz in self.preset(bank, prog):
            if not _in(pz.gens.get(43), key) or not _in(pz.gens.get(44), vel):
                continue
            for iz in self.insts[pz.inst][1]:
                if not _in(iz.gens.get(43), key) or not _in(iz.gens.get(44), vel):
                    continue
                g = dict(iz.gens)
                for k, v in pz.gens.items():
                    if k in (43, 44) or k in (0, 1, 2, 3, 4, 12, 45, 50, 54, 57, 58):
                        continue
                    g[k] = g.get(k, DEFAULTS.get(k, 0)) + v
                out.append((g, self.shdr[iz.sample]))
        return out


DEFAULTS = {8: 13500, 33: -12000, 34: -12000, 35: -12000, 36: -12000, 37: 0, 38: -12000, 56: 100, 58: -1}


def _in(rng, v):
    return rng is None or rng[0] <= v <= rng[1]


def _secs(tc):
    return 0.0 if tc <= -12000 else 2.0 ** (tc / 1200.0)


# ------------------------------------------------------------------ MIDI

def read_midi(path):
    """Notes [(start s, end s, channel, key, velocity, program, bank, volume, pan)] in time order, and the length in s."""
    data = open(path, 'rb').read()
    if data[:4] != b'MThd':
        raise ValueError('not a MIDI file: ' + path)
    fmt, ntrk, div = struct.unpack_from('>HHH', data, 8)
    off = 8 + struct.unpack_from('>I', data, 4)[0]
    events = []
    for t in range(ntrk):
        if data[off:off + 4] != b'MTrk':
            break
        size = struct.unpack_from('>I', data, off + 4)[0]
        p, end = off + 8, off + 8 + size
        tick, run, seq = 0, 0, 0
        while p < end:
            d = 0
            while True:
                b = data[p]; p += 1
                d = (d << 7) | (b & 0x7F)
                if b < 0x80:
                    break
            tick += d
            st = data[p]
            if st >= 0x80:
                p += 1
                if st < 0xF0:
                    run = st
            else:
                st = run
            if st == 0xFF:
                typ = data[p]; p += 1
                ln, p = _vlq(data, p)
                if typ == 0x51 and ln == 3:
                    events.append((tick, t, seq, 'tempo', (data[p] << 16) | (data[p + 1] << 8) | data[p + 2]))
                p += ln
            elif st in (0xF0, 0xF7):
                ln, p = _vlq(data, p)
                p += ln
            else:
                hi, ch = st & 0xF0, st & 0x0F
                n = 1 if hi in (0xC0, 0xD0) else 2
                a = data[p]; b = data[p + 1] if n == 2 else 0
                p += n
                events.append((tick, t, seq, 'ch', (hi, ch, a, b)))
            seq += 1
        off = end
    events.sort(key=lambda e: (e[0], e[3] != 'tempo', e[1], e[2]))
    tempo, last_tick, now = 500000, 0, 0.0
    prog = [0] * 16; bank = [0] * 16; bank[9] = 128
    vol = [100] * 16; expr = [127] * 16; pan = [64] * 16; pedal = [False] * 16
    on = {}
    held = {}
    notes = []

    def close(ch, key, t):
        s = on.pop((ch, key), None)
        if s is not None:
            notes.append((s[0], t, ch, key, s[1], s[2], s[3], s[4], s[5]))

    for tick, _, _, kind, val in events:
        now += (tick - last_tick) * tempo / 1e6 / div
        last_tick = tick
        if kind == 'tempo':
            tempo = val
            continue
        hi, ch, a, b = val
        if hi == 0x90 and b > 0:
            close(ch, a, now)
            held.pop((ch, a), None)
            on[(ch, a)] = (now, b, prog[ch], bank[ch], vol[ch] * expr[ch] / 127.0, pan[ch])
        elif hi == 0x80 or (hi == 0x90 and b == 0):
            if pedal[ch]:
                held[(ch, a)] = True
            else:
                close(ch, a, now)
        elif hi == 0xC0:
            prog[ch] = a
        elif hi == 0xB0:
            if a == 0 and ch != 9:
                bank[ch] = b
            elif a == 7:
                vol[ch] = b
            elif a == 11:
                expr[ch] = b
            elif a == 10:
                pan[ch] = b
            elif a == 64:
                pedal[ch] = b >= 64
                if not pedal[ch]:
                    for (c2, k2) in [k for k in held if k[0] == ch]:
                        held.pop((c2, k2))
                        close(c2, k2, now)
            elif a in (120, 123):
                for (c2, k2) in [k for k in on if k[0] == ch]:
                    close(c2, k2, now)
    for (ch, key) in list(on):
        close(ch, key, now)
    notes.sort()
    return notes, now


def _vlq(data, p):
    v = 0
    while True:
        b = data[p]; p += 1
        v = (v << 7) | (b & 0x7F)
        if b < 0x80:
            return v, p


# ------------------------------------------------------------------ render

def render_voice(sf, g, s, key, vel, dur, out_rate=RATE, fixed=False, cents=0.0):
    """One zone of one note as a mono float array (held dur s, then its release). fixed: a drum, played at its root."""
    start = s['start'] + g.get(0, 0) + 32768 * g.get(4, 0)
    end = s['end'] + g.get(1, 0) + 32768 * g.get(12, 0)
    ls = s['ls'] + g.get(2, 0) + 32768 * g.get(45, 0)
    le = s['le'] + g.get(3, 0) + 32768 * g.get(50, 0)
    if end <= start + 4:
        return None
    root = g.get(58, -1)
    if root < 0:
        root = s['pitch'] if s['pitch'] <= 127 else 60
    if g.get(46, -1) >= 0:
        key = g[46]
    if fixed:
        key = root
    semis = (key - root) * g.get(56, 100) / 100.0 + g.get(51, 0) + (g.get(52, 0) + s['corr'] + cents) / 100.0
    step = 2.0 ** (semis / 12.0) * s['rate'] / out_rate
    loop = g.get(54, 0) in (1, 3) and le > ls + 2
    rel = min(_secs(g.get(38, DEFAULTS[38])), 3.0)
    total = dur + rel
    n = int(total * out_rate)
    if n <= 0:
        return None
    pos = np.arange(n, dtype=np.float64) * step
    if loop:
        llen = le - ls
        first = ls - start
        idx = np.where(pos < first, pos, first + np.mod(pos - first, llen))
    else:
        idx = pos
        n = min(n, int((end - start - 1) / step))
        if n <= 0:
            return None
        idx = idx[:n]
    i0 = idx.astype(np.int64)
    fr = idx - i0
    base = sf.samples16
    a = base[start + i0].astype(np.float32)
    b = base[np.minimum(start + i0 + 1, len(base) - 1)].astype(np.float32)
    wav = (a + (b - a) * fr) / 32768.0
    # The volume envelope.
    t = np.arange(len(wav)) / out_rate
    d, at, h, dc = (_secs(g.get(k, DEFAULTS[k])) for k in (33, 34, 35, 36))
    sus = 10.0 ** (-max(0, min(1440, g.get(37, 0))) / 200.0)
    env = np.ones_like(t)
    env[t < d] = 0.0
    m = (t >= d) & (t < d + at)
    if at > 0:
        env[m] = (t[m] - d) / at
    t2 = t - (d + at + h)
    m = t2 > 0
    if dc > 0:
        env[m] = np.maximum(sus, 10.0 ** (np.log10(max(sus, 1e-5)) * np.minimum(1.0, t2[m] / dc)))
    else:
        env[m] = sus
    hold = int(dur * out_rate)
    if hold < len(env):
        lvl = env[hold - 1] if hold > 0 else 0.0
        tr = (np.arange(len(env) - hold) / out_rate)
        env[hold:] = lvl * (np.exp(-6.9 * tr / rel) if rel > 0 else 0.0)
    att = 10.0 ** (-(g.get(48, 0) * 0.4) / 200.0)
    velg = (vel / 127.0) ** 2
    return (wav * env * att * velg).astype(np.float32)


def room(mix, amount, secs=1.4, seed=141):
    """A short room: decaying noise as an impulse response, FFT convolution."""
    if amount <= 0:
        return mix
    rng = np.random.default_rng(seed)
    n = int(secs * RATE)
    t = np.arange(n) / RATE
    ir = rng.standard_normal((n, 2)).astype(np.float32) * np.exp(-t * 6.9 / secs)[:, None].astype(np.float32)
    ir[: int(0.012 * RATE)] = 0
    ir /= np.sqrt((ir ** 2).sum(axis=0))
    m = len(mix) + n
    # Overlap-add in blocks, so a long tune never needs one huge FFT (memory stays under ~100 MB).
    block = 1 << 17
    size = 1 << (block + n - 1).bit_length()
    irf = [np.fft.rfft(ir[:, c], size) for c in range(2)]
    out = np.zeros((m + size, 2), dtype=np.float32)
    for i in range(0, len(mix), block):
        seg = mix[i:i + block]
        for c in range(2):
            out[i:i + size, c] += np.fft.irfft(np.fft.rfft(seg[:, c], size) * irf[c], size).astype(np.float32) * amount
    out[: len(mix)] += mix
    return out[:m]


def render(mid, arrangement, room_amount=0.18, transpose=0):
    """arrangement: {MIDI channel (1-16): (SoundFont, bank, preset, gain, fixed pitch[, cents])}; channels not named are
    left out. cents corrects a soundfont sample that is out of tune (check_pb_music.py measures it)."""
    notes, length = read_midi(mid)
    tail = 3.0
    mix = np.zeros((int((length + tail) * RATE) + 1, 2), dtype=np.float32)
    count = 0
    for st, en, ch, key, vel, prog, bank, cvol, cpan in notes:
        part = arrangement.get(ch + 1)
        if part is None:
            continue
        sf, b, p, pgain, fixed = part[:5]
        cents = part[5] if len(part) > 5 else 0.0
        k = key + (0 if fixed else transpose)
        dur = max(0.02, en - st)
        for g, s in sf.voices(b, p, k, vel):
            w = render_voice(sf, g, s, k, vel, dur, fixed=fixed, cents=cents)
            if w is None:
                continue
            gain = (cvol / 127.0) ** 2 * pgain
            pan = max(-1.0, min(1.0, g.get(17, 0) / 500.0 + (cpan - 64) / 64.0))
            l, r = math.cos((pan + 1) * math.pi / 4), math.sin((pan + 1) * math.pi / 4)
            i = int(st * RATE)
            j = min(len(mix), i + len(w))
            mix[i:j, 0] += w[: j - i] * gain * l
            mix[i:j, 1] += w[: j - i] * gain * r
            count += 1
    mix = room(mix, room_amount)
    nz = np.nonzero(np.abs(mix).max(axis=1) > 1e-4)[0]
    if len(nz):
        mix = mix[: min(len(mix), nz[-1] + int(0.3 * RATE))]
    return mix, length, count


def normalise(mix, rms_db=-20.0, peak_db=-1.0):
    rms = float(np.sqrt(np.mean(mix ** 2))) if len(mix) else 0.0
    if rms <= 0:
        return mix
    g = 10 ** (rms_db / 20) / rms
    peak = float(np.abs(mix).max()) * g
    lim = 10 ** (peak_db / 20)
    if peak > lim:
        g *= lim / peak
    return mix * g


def write_wav(path, mix):
    pcm = (np.clip(mix, -1, 1) * 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(pcm.tobytes())


def main(argv):
    ap = argparse.ArgumentParser()
    ap.add_argument('args', nargs='*')
    ap.add_argument('--list-presets')
    ap.add_argument('--list-programs')
    ap.add_argument('--program-map', default='')
    ap.add_argument('--room', type=float, default=0.18)
    a = ap.parse_args(argv)
    if a.list_presets:
        sf = SoundFont(a.list_presets)
        for (bank, prog), (name, zones) in sorted(sf.presets.items()):
            print('%3d %3d %s (%d zones)' % (bank, prog, name, len(zones)))
        return 0
    if a.list_programs:
        notes, length = read_midi(a.list_programs)
        use = {}
        for n in notes:
            use.setdefault((n[2] + 1, n[5], n[6]), 0)
            use[(n[2] + 1, n[5], n[6])] += 1
        print('%.1f s, %d notes' % (length, len(notes)))
        for (ch, prog, bank), c in sorted(use.items()):
            print('channel %2d program %3d bank %3d: %d notes' % (ch, prog, bank, c))
        return 0
    mid, sf2, out = a.args
    sf = SoundFont(sf2)
    # --program-map CH=BANK:PRESET[,...]; channels not named play the font's first preset (channel 10 at fixed pitch).
    first = sorted(sf.presets)[0]
    arr = dict((c, (sf, first[0], first[1], 1.0, c == 10)) for c in range(1, 17))
    for x in a.program_map.split(','):
        if x:
            c, bp = x.split('=')
            b, pr = bp.split(':')
            arr[int(c)] = (sf, int(b), int(pr), 1.0, int(c) == 10)
    mix, length, count = render(mid, arr, a.room)
    write_wav(out, normalise(mix))
    print('%s: %.1f s of notes, %d voices, %.1f s written' % (os.path.basename(out), length, count, len(mix) / RATE))
    return 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
