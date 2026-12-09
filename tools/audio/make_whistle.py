"""R-153 horse_call: the rider's whistle, synthesized (no outside asset).

A two-note call as a rider whistles for a horse: a rising "wheet", a breath, a falling "whioo", with a little vibrato and breath noise.
Writes CalradiaWorldEngine/ModuleData/Sounds/cwe_horse_whistle.ogg (mono 44.1 kHz Vorbis, via ffmpeg on PATH).
Run: python -I tools/audio/make_whistle.py   (deterministic: the same file each time)
"""
import os
import subprocess
import sys
import tempfile
import wave

import numpy as np

RATE = 44100
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, '..', '..', 'CalradiaWorldEngine', 'ModuleData', 'Sounds', 'cwe_horse_whistle.ogg'))


def glide(f0, f1, seconds, rng, vib_hz=6.0, vib_cents=25.0):
    n = int(seconds * RATE)
    t = np.arange(n) / RATE
    # an eased glide (a whistler's pitch moves fast, then settles)
    k = 0.5 - 0.5 * np.cos(np.pi * np.clip(t / seconds, 0, 1))
    f = f0 + (f1 - f0) * k
    f = f * (2.0 ** (vib_cents / 1200.0 * np.sin(2 * np.pi * vib_hz * t)))
    phase = 2 * np.pi * np.cumsum(f) / RATE
    tone = np.sin(phase) + 0.08 * np.sin(2 * phase)          # (a pure-ish whistle, a trace of the octave)
    noise = rng.standard_normal(n)
    noise = np.convolve(noise, np.ones(24) / 24, mode='same')  # (breath: soft, low)
    env = np.ones(n)
    a, r = int(0.025 * RATE), int(0.07 * RATE)
    env[:a] = np.linspace(0, 1, a)
    env[-r:] = np.linspace(1, 0, r)
    return (tone * 0.85 + noise * 0.25) * env


def main():
    rng = np.random.default_rng(153)
    parts = [
        np.zeros(int(0.03 * RATE)),
        glide(1350, 2250, 0.26, rng),
        np.zeros(int(0.06 * RATE)),
        glide(2350, 1450, 0.42, rng, vib_hz=5.0),
        np.zeros(int(0.08 * RATE)),
    ]
    x = np.concatenate(parts)
    x = x / np.max(np.abs(x)) * 0.7
    pcm = (x * 32767).astype('<i2')
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        wav = os.path.join(tmp, 'whistle.wav')
        with wave.open(wav, 'wb') as w:
            w.setnchannels(1)
            w.setsampwidth(2)
            w.setframerate(RATE)
            w.writeframes(pcm.tobytes())
        r = subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', wav, '-c:a', 'libvorbis', '-q:a', '5', '-fflags', '+bitexact',
                            '-flags:a', '+bitexact', OUT], capture_output=True, text=True)
        if r.returncode != 0:
            print(r.stderr)
            return 1
    print(f'{OUT}: {os.path.getsize(OUT)} bytes, {len(x) / RATE:.2f} s')
    return 0


if __name__ == '__main__':
    sys.exit(main())
