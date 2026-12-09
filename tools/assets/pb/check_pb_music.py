"""R-141 offline check of the rendered PB tunes (no game). Fails (exit 1) when:

- the synthesiser is out of tune: a held A4 (key 69) on each preset the tunes use, with its correction, must sound an A within 20
  cents (harmonic sum, any octave: a_in_tune); a drum part is exempt (it plays at its root);
- a rendered .ogg differs from pb_music.tsv (bytes, SHA-256), decodes to a length 0.1 s away from its manifest, is
  quieter than -26 dB RMS or louder than -14, clips (peak over -0.5 dBFS), or holds a silence over 4 s inside it
  (a dropped part);
- soundtrack.xml names a segment whose TotalLengthInSamples is not the manifest's, or a theme id outside the merge range.

    python -I tools/assets/pb/check_pb_music.py [--durable <folder>]
"""
import argparse
import hashlib
import os
import re
import shutil
import subprocess
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import midi_render as R  # noqa: E402
import pb_music as M  # noqa: E402


def harmonic_scores(x, rate=R.RATE):
    """Harmonic-sum scores: for each candidate f0 (60-1500 Hz, 2-cent steps) the spectrum summed at its first six
    harmonics, 1/k weighted. Paired or slightly detuned strings (an oud's courses) land between their peaks."""
    x = (x - x.mean()) * np.hanning(len(x))
    n = 1 << 17
    sp = np.abs(np.fft.rfft(x, n))
    df = rate / n
    f0s = 60.0 * 2 ** (np.arange(0, int(1200 * np.log2(1500 / 60) / 2)) * 2 / 1200.0)
    score = np.zeros_like(f0s)
    for k in range(1, 7):
        idx = np.minimum((f0s * k / df).astype(int), len(sp) - 1)
        score += sp[idx] / k
    return f0s, score


def a_in_tune(x):
    """(passes, best Hz near an A, the best candidate overall): the strongest candidate within 20 cents of any A must
    score at least 80 % of the best candidate anywhere. A drone a fifth away (hurdy-gurdy, jouhikko) may score as high as
    its melody string; a sample that is a quarter-tone or more off has no A candidate near the top."""
    f0s, score = harmonic_scores(x)
    near = np.abs(folded_cents(f0s)) <= 20
    i = int(np.argmax(np.where(near, score, -1)))
    j = int(np.argmax(score))
    return score[i] >= 0.8 * score[j], float(f0s[i]), float(f0s[j])


def folded_cents(hz, ref=440.0):
    c = 1200 * np.log2(hz / ref)
    return ((c + 600) % 1200) - 600


def main(argv):
    ap = argparse.ArgumentParser()
    ap.add_argument('--durable', default=M.DURABLE)
    a = ap.parse_args(argv)
    bad = []
    fonts = {M.A: R.SoundFont(os.path.join(M.PB_MUSIC, M.A)), M.T: R.SoundFont(os.path.join(M.PB_MUSIC, M.T))}
    presets = sorted(set((x[0], x[1], x[2], x[5] if len(x) > 5 else 0) for t in M.TUNES for x in t[3].values() if not x[4]))
    for f, b, p, fix in presets:
        sf = fonts[f]
        vs = sf.voices(b, p, 69, 100)
        if not vs:
            bad.append('%s %d:%d sounds nothing at key 69' % (f, b, p))
            continue
        g, s = vs[0]
        w = R.render_voice(sf, g, s, 69, 100, 0.6, cents=fix)
        seg = w[int(0.15 * R.RATE):int(0.55 * R.RATE)] if w is not None and len(w) > int(0.55 * R.RATE) else w
        ok, hz, top = a_in_tune(seg.astype(np.float64))
        print('%-36s %3d:%-3d A4 (fix %+5.0f) -> A at %7.1f Hz, strongest %7.1f Hz (%+5.1f cents from an A): %s'
              % (f[:36], b, p, fix, hz, top, float(folded_cents(top)), 'ok' if ok else 'OUT OF TUNE'))
        if not ok:
            bad.append('%s %d:%d out of tune: strongest pitch %.1f Hz for A4' % (f, b, p, top))
    ffmpeg = shutil.which('ffmpeg')
    man = {}
    with open(os.path.join(M.MOD, 'pb_music.tsv'), encoding='utf-8') as fh:
        next(fh)
        for line in fh:
            tid, rel, samples, size, sha, voices = line.rstrip('\n').split('\t')
            man[tid] = int(samples)
            p = os.path.join(a.durable, rel.replace('/', os.sep))
            data = open(p, 'rb').read()
            if len(data) != int(size) or hashlib.sha256(data).hexdigest() != sha:
                bad.append('%s differs from pb_music.tsv' % rel)
                continue
            raw = subprocess.run([ffmpeg, '-loglevel', 'error', '-i', p, '-f', 'f32le', '-ac', '2', '-ar', str(R.RATE), '-'],
                                 check=True, capture_output=True).stdout
            x = np.frombuffer(raw, dtype='<f4').reshape(-1, 2)
            rms = 20 * np.log10(np.sqrt(np.mean(x ** 2)) + 1e-12)
            peak = 20 * np.log10(np.abs(x).max() + 1e-12)
            env = np.abs(x).max(axis=1)
            hop = R.RATE // 10
            loud = np.array([env[i:i + hop].max() for i in range(0, len(env) - hop, hop)]) > 10 ** (-50 / 20)
            gap, run = 0, 0
            for v in loud[: max(0, len(loud) - 10)]:
                run = 0 if v else run + 1
                gap = max(gap, run)
            print('%-18s %6.1f s  rms %5.1f dB  peak %5.1f dB  longest quiet %.1f s' % (tid, len(x) / R.RATE, rms, peak, gap / 10))
            if abs(len(x) - int(samples)) > R.RATE // 10:
                bad.append('%s decodes to %d samples, manifest %s' % (tid, len(x), samples))
            if not -26 <= rms <= -14:
                bad.append('%s loudness %.1f dB RMS' % (tid, rms))
            if peak > -0.5:
                bad.append('%s clips (peak %.1f dBFS)' % (tid, peak))
            if gap > 40:
                bad.append('%s has %.1f s of silence inside' % (tid, gap / 10))
    st = open(os.path.join(M.MOD, 'Music', 'soundtrack.xml'), encoding='utf-8').read()
    for th in re.findall(r'<Theme>\s*<Name>[^<]*</Name>\s*<Id>(\d+)</Id>', st):
        if not M.THEME_BASE < int(th) - 0 < M.THEME_BASE + 1000000 or (int(th) - M.THEME_BASE) not in M.NATIVE_THEMES:
            bad.append('soundtrack theme %s outside the merge range' % th)
    for name, n in re.findall(r'<Name>pb_(\w+)</Name>.*?<TotalLengthInSamples>(\d+)</TotalLengthInSamples>', st, flags=re.S):
        if man.get(name) != int(n):
            bad.append('soundtrack segment pb_%s: %s samples, manifest %s' % (name, n, man.get(name)))
    for b in bad:
        print('FAIL', b)
    print('%d presets, %d tunes, %d problems' % (len(presets), len(man), len(bad)))
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
