# Ambient sounds for the CommsUnit Map Roku channel, made from scratch (no recordings), for rest and sleep: surf, and far off in it
# now and then a ship's horn or an airliner. 3.71.0: the horn and the airliner are mixed into the surf here, because a Roku didn't play
# them beside it, and CommsUnit sends it all as one stream without an end (src/host/Ambient.cs), because the surf stopped each time it repeated.
# Usage: python3 tools/make-roku-sounds.py src/roku/sounds src/ambient.bin   (needs numpy, scipy and ffmpeg)
#
# ambient.bin: "CUA1", the number of clips, then for each: kind (0 the surf's minute, 1 horn, 2 airliner), the frame of the minute it starts at,
# its number of frames, each frame's size (all 32 or 16 bits, little-endian), and the MP3 frames. A clip is the surf with the sound in it, so it
# takes the place of the same stretch of plain surf without a seam. No frame needs another's bits (reservoir off), so any can follow.
import numpy as np, scipy.signal as sg, scipy.io.wavfile as wf, struct, subprocess, sys
R = 44100; rng = np.random.default_rng(7)
def bp(x, lo, hi, o=4): return sg.sosfilt(sg.butter(o, [lo, hi], 'band', fs=R, output='sos'), x)
def lp(x, f, o=4): return sg.sosfilt(sg.butter(o, f, 'low', fs=R, output='sos'), x)
def hp(x, f, o=4): return sg.sosfilt(sg.butter(o, f, 'high', fs=R, output='sos'), x)
def brown(n): x = np.cumsum(rng.standard_normal(n)); x = hp(x, 20, 2); return x / np.abs(x).max()
def norm(x, db): return x / np.abs(x).max() * 10 ** (db / 20)
out, pack = sys.argv[1], sys.argv[2]
# ---- surf: a minute that loops seamlessly
L, X = 60, 6
n = (L + X) * R; t = np.arange(n) / R
body = lp(brown(n), 900); foam = bp(rng.standard_normal(n), 1800, 7000, 2); bed = lp(brown(n), 250)
env = np.zeros(n); fenv = np.zeros(n); at = 0.5
while at < L + X:
    rise, wash = rng.uniform(2.5, 4.0), rng.uniform(4.5, 7.0); amp = rng.uniform(.55, 1.0)
    seg = np.arange(int((rise + wash + 14) * R)) / R; end = np.clip((rise + wash + 14 - seg) / 6, 0, 1)   # 3.71.0: drains away slowly; it used to be cut off, a hard stop before the next wave
    e = np.where(seg < rise, (seg / rise) ** 2.2, (.92 * np.exp(-(seg - rise) / (wash / 3.2)) + .08 * np.exp(-(seg - rise) / 5)) * end)
    f = np.where(seg < rise, (seg / rise) ** 6, (.93 * np.exp(-(seg - rise) / (wash / 4.5)) + .07 * np.exp(-(seg - rise) / 4)) * end)
    a = int(at * R); m = min(len(seg), n - a)
    env[a:a + m] += amp * e[:m]; fenv[a:a + m] += amp * f[:m]
    at += rng.uniform(6.5, 10.5)
env = sg.savgol_filter(env, 2001, 2); fenv = sg.savgol_filter(fenv, 2001, 2)
surf = .6 * body * (.08 + 1.2 * env) + .3 * foam * (.026 + fenv) + .18 * bed
head, tail = surf[:X * R], surf[L * R:(L + X) * R]
w = np.linspace(0, 1, X * R); loop = surf[:L * R].copy(); loop[:X * R] = head * np.sqrt(w) + tail * np.sqrt(1 - w)
loop = norm(loop, -9)
wf.write('/tmp/surf.wav', R, (loop * 32767).astype(np.int16))
subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', '/tmp/surf.wav', '-ac', '1', '-b:a', '56k', out + '/surf.mp3'], check=True)
# ---- the same minute as MP3 frames: a whole number of them (0.005% longer), so its end meets its start
FR = 1152; N = 2297; T = N * FR
base = sg.resample(loop, T)
def frames(x):
    raw = subprocess.run(['ffmpeg', '-loglevel', 'error', '-f', 's16le', '-ar', str(R), '-ac', '1', '-i', '-', '-c:a', 'libmp3lame', '-b:a', '80k', '-reservoir', '0', '-write_xing', '0', '-id3v2_version', '0', '-f', 'mp3', '-'],
                         input=(np.clip(x, -1, 1) * 32767).astype('<i2').tobytes(), capture_output=True, check=True).stdout
    r, i = [], 0
    while i + 4 <= len(raw):
        assert raw[i] == 0xFF and raw[i + 1] == 0xFB and raw[i + 2] >> 4 == 6, 'not an 80 kbit/s MP3 frame'
        k = 144 * 80000 // R + (raw[i + 2] >> 1 & 1); r.append(raw[i:i + k]); i += k
    return r
def horn(f0, on, gap=0):   # one long blast, or two, heard over the water: it swells in, rings on and dies away; nothing starts suddenly
    # The ringing is in each tone's own loudness. A real echo laid over it met the tones out of step, and they wobbled and dropped out.
    n = int(((on + gap + 2) * (2 if gap else 1) + 9) * R); t = np.arange(n) / R; dry = np.zeros(n)
    for a in ([0, on + gap + 2] if gap else [0]):
        u = t - a; dry += np.sin(np.pi / 2 * np.clip(u / 1.4, 0, 1)) ** 2 * np.cos(np.pi / 2 * np.clip((u - on) / 1.2, 0, 1)) ** 2
    ring = sg.lfilter([1 / (1.3 * R)], [1, -np.exp(-1 / (1.3 * R))], dry); env = .6 * dry + .4 * ring
    y = np.zeros(n)
    for k, g in [(h, h ** -.7) for h in range(1, 7)] + [(1.25 * h, .6 * h ** -.8) for h in range(1, 4)]:   # a chord whose tones don't beat
        f = k * f0; y += g / (1 + (f / 480) ** 2) * np.sin(2 * np.pi * f * t + 2.4 * k)
    return y * env * np.clip((t[-1] - t) / 3, 0, 1)
def steady(x, on):   # no wobble: while it should be steady its loudness only drifts
    l = 10 * np.log10(sg.fftconvolve(x ** 2, np.hanning(R // 10) / np.hanning(R // 10).sum(), 'same')[int(1.5 * R):int(on * R)]); d = np.abs(l[R // 10:] - l[:-R // 10]).max()
    assert d < 1, f'the horn wobbles: {d:.1f} dB in 0.1 s'; return d
def airliner(d, fc, seed):   # a low rumble that takes a long time to come and go, rolling a little as it does at a distance
    g = np.random.default_rng(seed); n = int(d * R); t = np.arange(n) / R; c = .47 * d
    x = np.cumsum(g.standard_normal(n)); x = bp(x, 70, fc, 2); x /= x.std()
    roll = np.interp(t, np.arange(0, d + 2, 1.7), g.uniform(.72, 1.1, len(np.arange(0, d + 2, 1.7)))); roll = lp(np.pad(roll, (R, R), 'edge'), .6, 2)[R:-R]
    return x * np.exp(-((t - c) / (.2 * d)) ** 2) * roll * np.sin(np.pi * t / d) ** .5
rms = lambda x: np.sqrt((x ** 2).mean())
def loud(x):   # its loudest second
    p = sg.fftconvolve(x ** 2, np.ones(R) / R, 'valid'); return np.sqrt(p.max())
S = rms(base)
clips = [(1, at, horn(f, on, gap), db) for at, f, on, gap, db in [(4, 146, 3.4, 0, -7), (15, 131, 4.2, 0, -9), (23, 165, 3.0, 0, -10), (34, 123, 3.6, 2.4, -9), (44, 139, 4.6, 0, -11), (53, 156, 2.8, 2.0, -10)]]
clips += [(2, at, airliner(d, fc, sd), db) for at, d, fc, sd, db in [(8, 40, 420, 11, -3), (21, 48, 340, 12, -3), (36, 36, 480, 13, -5), (50, 44, 380, 14, -4)]]
def smooth(f):   # no hard stops: the hiss of the waves never drops more than a little in a tenth of a second
    x = np.frombuffer(subprocess.run(['ffmpeg', '-loglevel', 'error', '-f', 'mp3', '-i', '-', '-f', 's16le', '-ac', '1', '-'], input=b''.join(f), capture_output=True, check=True).stdout, '<i2') / 32768
    y = bp(x, 2000, 7000)[R // 2:-R // 2]; y = y[:len(y) // 4410 * 4410].reshape(-1, 4410); l = 10 * np.log10((y ** 2).mean(1) + 1e-12); d = np.diff(l).min()
    assert d > -4, f'a hard stop: {d:.1f} dB in 0.1 s'; return round(d, 1), round(l.min(), 1), round(l.max(), 1)
print('horns: most change in 0.1 s while steady (dB):', *(round(steady(horn(f, on, gap), on), 2) for f, on, gap in [(146, 3.4, 0), (131, 4.2, 0), (165, 3.0, 0), (123, 3.6, 2.4), (139, 4.6, 0), (156, 2.8, 2.0)]))
three = np.tile(base, 3); surf_f = frames(three); recs = [(0, 0, surf_f[N:2 * N])]
for i, (kind, at, x, db) in enumerate(clips):
    x = x / loud(x) * S * 10 ** (db / 20); y = three.copy(); p = T + int(at * R); y[p:p + len(x)] += x
    f = frames(y); a = p // FR - 2; b = min((p + len(x)) // FR + 6, len(f)); recs.append((kind, a - N, f[a:b]))
print('surf: biggest drop in 0.1 s, softest, loudest (dB):', *smooth(surf_f)); [smooth(f) for _, _, f in recs]
with open(pack, 'wb') as o:
    o.write(b'CUA1' + struct.pack('<i', len(recs)))
    for kind, at, f in recs: o.write(struct.pack('<iii', kind, at, len(f)) + struct.pack(f'<{len(f)}H', *map(len, f)) + b''.join(f))
print(len(recs) - 1, 'clips,', len(open(pack, 'rb').read()) // 1024, 'KB')
