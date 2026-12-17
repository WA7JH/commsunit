# Ambient sounds for the CommsUnit Map Roku channel, made from scratch (no recordings): surf, a ship's horn, an airliner passing over.
import numpy as np, scipy.signal as sg, scipy.io.wavfile as wf, subprocess, sys
R = 44100; rng = np.random.default_rng(7)
def bp(x, lo, hi, o=4): return sg.sosfilt(sg.butter(o, [lo, hi], 'band', fs=R, output='sos'), x)
def lp(x, f, o=4): return sg.sosfilt(sg.butter(o, f, 'low', fs=R, output='sos'), x)
def hp(x, f, o=4): return sg.sosfilt(sg.butter(o, f, 'high', fs=R, output='sos'), x)
def brown(n): x = np.cumsum(rng.standard_normal(n)); x = hp(x, 20, 2); return x / np.abs(x).max()
def norm(x, db): return x / np.abs(x).max() * 10 ** (db / 20)
out = sys.argv[1]
# ---- surf: a minute that loops seamlessly
L, X = 60, 6
n = (L + X) * R; t = np.arange(n) / R
body = lp(brown(n), 900); foam = bp(rng.standard_normal(n), 1800, 7000, 2); bed = lp(brown(n), 250)
env = np.zeros(n); fenv = np.zeros(n); at = 0.5
while at < L + X:
    rise, wash = rng.uniform(2.5, 4.0), rng.uniform(4.5, 7.0); amp = rng.uniform(.55, 1.0)
    seg = np.arange(int((rise + wash) * R)) / R
    e = np.where(seg < rise, (seg / rise) ** 2.2, np.exp(-(seg - rise) / (wash / 3.2)))
    f = np.where(seg < rise, (seg / rise) ** 6, np.exp(-(seg - rise) / (wash / 4.5)))
    a = int(at * R); m = min(len(seg), n - a)
    env[a:a + m] += amp * e[:m]; fenv[a:a + m] += amp * f[:m]
    at += rng.uniform(6.5, 10.5)
env = sg.savgol_filter(env, 2001, 2); fenv = sg.savgol_filter(fenv, 2001, 2)
surf = .6 * body * (.08 + 1.2 * env) + .3 * foam * fenv + .18 * bed
head, tail = surf[:X * R], surf[L * R:(L + X) * R]
w = np.linspace(0, 1, X * R); loop = surf[:L * R].copy(); loop[:X * R] = head * w + tail * (1 - w)
loop = norm(loop, -9)
wf.write('/tmp/surf.wav', R, (loop * 32767).astype(np.int16))
subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', '/tmp/surf.wav', '-ac', '1', '-b:a', '56k', out + '/surf.mp3'], check=True)
# ---- a ship's prolonged blast, heard across the water
d = 4.6; n = int(d * R); t = np.arange(n) / R; f0 = 98 * (1 + .012 * (1 - np.exp(-t / .25))) * (1 + .002 * np.sin(2 * np.pi * 4.5 * t))
ph = 2 * np.pi * np.cumsum(f0) / R
tone = sum(np.sin(k * ph) / k ** 1.25 for k in range(1, 14))
on = 2.6; env = np.clip(t / .18, 0, 1) * np.where(t < on, 1, np.exp(-(t - on) / .12))
horn = lp(tone * env * (1 + .04 * rng.standard_normal(n)), 1300)
wet = horn.copy()
for dly, g in [(.31, .35), (.74, .22), (1.3, .12)]:
    k = int(dly * R); wet[k:] += g * lp(horn[:-k], 700)
wet = norm(wet * np.clip((d - t) / .4, 0, 1), -6)
wf.write(out + '/horn.wav', R, np.repeat((wet * 32767).astype(np.int16)[:, None], 2, axis=1))   # stereo: what Roku's SoundEffect is known to play
# ---- an airliner high overhead, rising and fading with a little Doppler
d = 8.0; n = int(d * R); t = np.arange(n) / R; c = .45 * d
pink = sg.lfilter([0.049922035, -0.095993537, 0.050612699, -0.004408786], [1, -2.494956002, 2.017265875, -0.522189400], rng.standard_normal(n))
dop = 1 + .07 * np.tanh(-(t - c) / 1.6)
lo = lp(pink, 1800) ; roar = np.zeros(n)
for i in range(0, n, 4096):   # sweep the band with the Doppler shift, block by block
    seg = slice(i, min(n, i + 4096)); fc = 650 * dop[i]
    roar[seg] = bp(lo, fc * .45, fc * 2.2, 2)[seg]
rumble = lp(brown(n), 160)
ph = 2 * np.pi * np.cumsum(2100 * dop) / R; whine = .018 * np.sin(ph)
env = np.exp(-((t - c) / 2.3) ** 2) * np.clip(t / 1.5, 0, 1) * np.clip((d - t) / 1.5, 0, 1)
plane = norm((roar + .6 * rumble + whine) * env, -8)
wf.write(out + '/plane.wav', R, np.repeat((plane * 32767).astype(np.int16)[:, None], 2, axis=1))
