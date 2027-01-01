"""Stand-ins for what CommsUnit listens to: aircraft (SBS), ships and buoys (AIS), map tiles, radar, NOAA's
precipitation type and snow depth. Nothing here touches the internet or a radio."""
import datetime, gzip, http.server, io, json, re, socket, struct, threading, time, zlib

import numpy as np
from PIL import Image

RAMP = """CFD2B4 C0C4B4 B3B9B4 A4ABB4 97A0B4 9098B4 7C89AF 6C7DAA 5B70A6 4761A0 4568A6 4F84B6 5BA6CB 65C2DC 68D6D7 43D67E 11D117
0FBC15 0EAB13 0C9911 0B840E 09730C 08620A 5B8807 ADB205 FFE200 FFC900 FFB600 FFA200 FF8A00""".split()


def png(im):
    b = io.BytesIO(); im.save(b, 'PNG'); return b.getvalue()


# ---- aircraft and ships

def bits(fields):
    return ''.join(format(v & ((1 << n) - 1), f'0{n}b') for v, n in fields)


def text(s, n):
    return [(ord(c) - 64 if ord(c) >= 64 else ord(c), 6) for c in s.ljust(n, '@')]


def nmea(b):
    pad = (6 - len(b) % 6) % 6; b += '0' * pad
    p = ''.join(chr(v + 48 if v < 40 else v + 56) for v in (int(b[i:i + 6], 2) for i in range(0, len(b), 6)))
    parts = [p[i:i + 56] for i in range(0, len(p), 56)]; out = []
    for k, c in enumerate(parts):
        s = f"AIVDM,{len(parts)},{k + 1},{7 if len(parts) > 1 else ''},A,{c},{pad if k == len(parts) - 1 else 0}"; x = 0
        for ch in s: x ^= ord(ch)
        out.append(f"!{s}*{x:02X}")
    return out


SHIP = '366123456'


def ship_position(kn=12.0):
    return nmea(bits([(1, 6), (0, 2), (int(SHIP), 30), (0, 4), (0, 8), (int(kn * 10), 10), (0, 1), (int(-122.45 * 600000), 28), (int(47.6 * 600000), 27), (900, 12), (90, 9), (10, 6), (0, 25)]))


def ship_static(name, kind):
    return nmea(bits([(5, 6), (0, 2), (int(SHIP), 30), (0, 2), (0, 30)] + text('WDX1', 7) + text(name, 20) + [(kind, 8), (20, 9), (10, 9), (4, 6), (4, 6), (1, 4), (0, 20), (30, 8)] + text('SEATTLE', 20) + [(0, 2)]))


def buoy():
    return nmea(bits([(21, 6), (0, 2), (993692000, 30), (14, 5)] + text('TEST BUOY', 20) + [(0, 1), (int(-122.4 * 600000), 28), (int(47.55 * 600000), 27), (0, 30), (1, 4), (60, 6), (0, 13)]))


class Icom:
    """An Icom radio that answers CI-V on a TCP port: frequency, mode, tuner, power and meters. swr(mhz, tuned) gives the SWR on the air."""
    def __init__(self, swr=None):
        self.mhz, self.mode, self.tuner, self.power, self.ptt = 14.074, [1, 1, 1], 1, 128, False; self.swr = swr or (lambda f, t: 1.2); self.memo = {}; self.log = []; self.air = []; self.tune_s = .3; self.reads = True; self.ranges = [(.1, 74.8)]; self.busy = 0
        self.ls = socket.socket(); self.ls.bind(('127.0.0.1', 0)); self.ls.listen(4); self.port = self.ls.getsockname()[1]; threading.Thread(target=self._run, daemon=True).start()

    def close(self): self.ls.close()
    def tunes(self): return self.log.count('tune')

    def _run(self):
        while True:
            try: s, _ = self.ls.accept()
            except OSError: return
            threading.Thread(target=self._serve, args=(s,), daemon=True).start()

    def _serve(self, s):
        b = b''
        while True:
            try: d = s.recv(4096)
            except OSError: d = b''
            if not d: return
            b += d
            while b'\xfd' in b:
                c, b = b.split(b'\xfd', 1); r = self._do(list(c[4:]))
                try: s.sendall(b'\xfe\xfe\xe0\x94' + bytes(r) + b'\xfd')
                except OSError: return

    @staticmethod
    def _bcd(mhz): h = f'{round(mhz * 1e6):010d}'; return [int(h[i:i + 2], 16) for i in (8, 6, 4, 2, 0)]

    def _do(self, c):
        ok, no = [0xFB], [0xFA]; lvl = lambda v: [int(f'{v:04d}'[:2], 16), int(f'{v:04d}'[2:], 16)]
        if self.tuner == 2 and time.time() > self.busy: self.tuner = 1; self.memo[round(self.mhz, 2)] = True
        if c[0] == 0x03: return [3] + self._bcd(self.mhz)
        if c[0] == 0x05: self.mhz = int(''.join(f'{x:02x}' for x in reversed(c[1:6]))) / 1e6; self.log.append('freq'); return ok
        if c[0] == 0x0F: return [0x0F, 0x10]
        if c[0] == 0x26:
            if len(c) > 2: self.mode = c[2:5]; return ok
            return c[:2] + self.mode
        if c[:2] == [0x1C, 0]:
            on = len(c) > 2 and c[2] == 1
            if on and not self.ptt: self.air.append((round(self.mhz, 4), self.power))
            self.ptt = on; return ok
        if c[:2] == [0x1C, 1]:
            if len(c) == 2: return c + [self.tuner]
            if c[2] == 2: self.log.append('tune'); self.busy = time.time() + self.tune_s
            else: self.log.append(f'tuner {c[2]}')
            self.tuner = c[2]; return ok
        if c[:2] == [0x14, 0x0A]:
            if len(c) > 2: self.power = int(f'{c[2]:02x}{c[3]:02x}'); return ok
            return c + lvl(self.power)
        if c[0] == 0x15:
            if not self.reads: return no
            if c[1] == 0x11: return c + lvl(max(1, self.power * 213 // 255) if self.ptt else 0)
            if c[1] == 0x12:
                v = self.swr(self.mhz, self.memo.get(round(self.mhz, 2), False)); return c + lvl(round(48 * (v - 1) / .5 if v <= 1.5 else 48 + 64 * (v - 1.5) if v <= 2 else 80 + 40 * (v - 2)) if self.ptt else 0)
            return c + lvl(0)
        if c[:2] == [0x1E, 0]: return c + [int(str(len(self.ranges)), 16)]
        if c[:2] == [0x1E, 1]: a, z = self.ranges[int(f'{c[2]:02x}') - 1]; return c + self._bcd(a) + [0x2D] + self._bcd(z)
        return no


class ArdopModem:
    """An ARDOP modem on two TCP ports (commands ending in CR; data as a length, ARQ, and bytes), with one gateway in range."""
    def __init__(self, port, burst=False, gateway='W7GW-10'):
        self.burst, self.gateway, self.log, self.sent = burst, gateway, [], b''; self.cmd = self.dat = None; self.up = False; self.ls = []; self.set = {}; self.quiet = 30
        for p, f in ((port, self._cmds), (port + 1, self._data)):
            s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); s.bind(('127.0.0.1', p)); s.listen(1); self.ls.append(s); threading.Thread(target=f, args=(s,), daemon=True).start()

    def close(self):
        for s in self.ls + [self.cmd, self.dat]:
            for f in (lambda: s.shutdown(socket.SHUT_RDWR), lambda: s.close()):
                try: f()
                except Exception: pass

    def say(self, t):
        try: self.cmd.sendall((t + '\r').encode())
        except Exception: pass

    def tell(self, b):
        try: self.dat.sendall(struct.pack('>H', len(b) + 3) + b'ARQ' + b)
        except Exception: pass

    def _cmds(self, ls):
        while True:
            try: self.cmd, _ = ls.accept()
            except OSError: return
            b = b''
            while True:
                try: d = self.cmd.recv(4096)
                except OSError: d = b''
                if not d: break
                b += d
                while b'\r' in b: l, b = b.split(b'\r', 1); self._do(l.decode().strip())

    def _do(self, l):
        self.log.append(l); w, _, a = l.upper().partition(' ')
        if w == 'VERSION': self.say('VERSION ' + ('ARDOP_WIN_1.9.5.614 ARQCALLMAX=30 BURSTCALL=1 DIGI=1' if self.burst else 'ARDOP_Win_1.0.2.9'))
        elif w == 'CODEC': self.say('CODEC NOW TRUE' if a else 'CODEC TRUE')
        elif w == 'STATE': self.say('STATE DISC')
        elif w == 'ARQCALL': self.say(l); threading.Thread(target=self._dial, args=(a.split()[0],), daemon=True).start()
        elif w in ('DISCONNECT', 'ABORT'): self.say('ABORT' if w == 'ABORT' else 'DISCONNECT NOW TRUE'); self.up = False; self.say('NEWSTATE DISC'); self.say('DISCONNECTED')
        elif a: self.set[w] = a; self.say(w + ' NOW ' + a)
        else: self.say(' '.join([w, self.set[w]]) if w in self.set else w)

    def _dial(self, to):
        self.say('NEWSTATE ISS'); self.say('PTT TRUE'); time.sleep(.6); self.say('PTT FALSE')
        if to != self.gateway: time.sleep(self.quiet); self.say('NEWSTATE DISC'); return
        self.up = True; self.say('CONNECTED ' + to + ' 500')
        if self.burst: self.say('STATUS BURST-STREAM CONNECTED'); self.say('SPEED TX BURST 16QAM 2400')
        self.tell(b'HELLO')

    def _data(self, ls):
        while True:
            try: self.dat, _ = ls.accept()
            except OSError: return
            b = b''
            while True:
                try: d = self.dat.recv(65536)
                except OSError: d = b''
                if not d: break
                b += d
                while len(b) >= 2 and len(b) >= 2 + struct.unpack('>H', b[:2])[0]:
                    n = struct.unpack('>H', b[:2])[0]; self.sent += b[2:2 + n]; b = b[2 + n:]
                    self.say(f'BUFFER {n}'); self.say('PTT TRUE'); time.sleep(.2); self.say('PTT FALSE'); self.say('BUFFER 0'); self.tell(b'OK %d' % n)


class Fakes:
    def __init__(self):
        self.kn = 12.0          # the ship's speed
        self.static = None      # (name, type) the ship sends, once a test sets it
        self.stale = 0          # minutes to backdate NOAA's precipitation type
        self.asked = []
        self.ltg = False     # lightning on NOAA's map, everywhere
        self.planes, self.frozen = [], None     # aircraft.json: its aircraft, and once a test sets it, the time its list stopped at
        self.grib = self._grib()
        self.sbs, self.ais = self._lines(self._sbs), self._lines(self._ais)
        srv = http.server.ThreadingHTTPServer(('127.0.0.1', 0), self._handler()); self.web = srv.server_address[1]
        threading.Thread(target=srv.serve_forever, daemon=True).start()

    def settings(self):
        w = f'http://127.0.0.1:{self.web}/'
        return {'wxRadarBase': w + 'radar/', 'wxTypeBase': w + 'type/', 'wxSnowBase': w + 'snow', 'wxRadarMeta': w + 'meta', 'tileBase': w + 'tile/', 'wxNwsBase': w + 'nws', 'wxLtgBase': w + 'ltg', 'updBase': w + 'none', 'updCheck': 'false', 'updAuto': 'false'}

    def _lines(self, gen):
        s = socket.socket(); s.bind(('127.0.0.1', 0)); s.listen(5)

        def run(c):
            try:
                for l in gen(): c.sendall((l + '\r\n').encode())
            except OSError: pass

        def loop():
            while True: threading.Thread(target=run, args=(s.accept()[0],), daemon=True).start()
        threading.Thread(target=loop, daemon=True).start(); return s.getsockname()[1]

    def _sbs(self):
        i = 0
        while True:
            i += 1
            yield f"MSG,3,1,1,A11111,1,,,,,TEST1,{5000 + i * 25},,,{47.6 + i * .001:.5f},-122.6,,,0,0,0,0"
            yield "MSG,4,1,1,A11111,1,,,,,,,150,10,,,0,,0,0,0,0"
            time.sleep(1)

    def _ais(self):
        while True:
            yield from ship_position(self.kn); yield from buoy()
            if self.static: yield from ship_static(*self.static)
            time.sleep(1)

    # NOAA MRMS PrecipFlag: a GRIB2 message with one 7000 x 3500 gray PNG. Snow (6) east of 122 W, rain (4) west of it.
    def _grib(self):
        w, h = 7000, 3500; v = np.full((h, w), 4, np.uint8); v[:, 800:] = 6
        pic = png(Image.fromarray(v)); sec = lambda n, d: struct.pack('>IB', len(d) + 5, n) + d
        t = datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(minutes=self.stale + 2)
        s1 = sec(1, struct.pack('>HHBBBHBBBBBBB', 161, 0, 255, 1, 0, t.year, t.month, t.day, t.hour, t.minute, 0, 0, 1))
        g = struct.pack('>BIBBH', 0, w * h, 0, 0, 0) + struct.pack('>BBIBIBI', 1, 1, 6367470, 1, 6378160, 1, 6356775) + struct.pack('>IIII', w, h, 0, 0xffffffff) + struct.pack('>IIBIIIIB', 54995000, 230005000, 48, 20005001, 299994998, 10000, 10000, 0)
        m = s1 + sec(3, g) + sec(4, struct.pack('>HHBB', 0, 0, 6, 0) + bytes(23)) + sec(5, struct.pack('>IHfHHBB', w * h, 41, -3.0, 0, 0, 8, 0)) + sec(6, b'\xff') + sec(7, pic)
        return gzip.compress(b'GRIB\0\0' + bytes([209, 2]) + struct.pack('>Q', 16 + len(m) + 4) + m + b'7777', 1)

    def _handler(self):
        me = self

        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass

            def out(self, code, body, kind='image/png'):
                self.send_response(code); self.send_header('Content-Type', kind); self.send_header('Content-Length', str(len(body))); self.end_headers(); self.wfile.write(body)

            def do_GET(self):
                p = self.path; me.asked.append(p)
                if p.startswith('/radar/'):     # one strength everywhere: 30 dBZ, green
                    c = RAMP[20]; return self.out(200, png(Image.new('RGBA', (256, 256), tuple(int(c[i:i + 2], 16) for i in (0, 2, 4)) + (255,))))
                if p.startswith('/tile/'):
                    im = Image.new('RGB', (256, 256), (242, 239, 233)); im.paste((40, 40, 40), (100, 100, 140, 103)); return self.out(200, png(im))
                if p.startswith('/ltg'): return self.out(200, png(Image.new('RGBA', (512, 512), (255, 220, 0, 255) if me.ltg else (0, 0, 0, 0))), 'image/png') if 'GetMap' in self.path else self.out(200, b'<Name>ldn_lightning_strike_density</Name>', 'application/xml')
                if p.startswith('/aircraft.json'): return self.out(200, json.dumps({'now': me.frozen or time.time(), 'aircraft': me.planes}).encode(), 'application/json')
                if p.startswith('/type/'): return self.out(200, me._grib() if me.stale else me.grib, 'application/x-gzip')
                if p.startswith('/snow'): return self.out(200, png(Image.new('RGBA', (256, 256), (99, 169, 205, 255))))
                if p.startswith('/nws'):        # one notice over the station, longer than CommsUnit used to show
                    e = (datetime.datetime.now(datetime.timezone.utc) + datetime.timedelta(hours=9)).strftime('%Y-%m-%dT%H:%M:%S+00:00')
                    f = {'id': 'test-1', 'type': 'Feature', 'geometry': {'type': 'Polygon', 'coordinates': [[[-123, 47], [-122, 47], [-122, 48], [-123, 48], [-123, 47]]]}, 'properties': {'event': 'Coastal Flood Watch', 'headline': 'Coastal Flood Watch', 'severity': 'Severe', 'status': 'Actual', 'messageType': 'Alert',
                         'areaDesc': 'Eastern Kitsap County; ' * 40 + 'THE END', 'description': 'Flooding is possible. ' * 90 + 'THE END', 'instruction': 'Do not drive through water. ' * 40 + 'THE END', 'expires': e, 'ends': e}}
                    return self.out(200, json.dumps({'type': 'FeatureCollection', 'features': [f]}).encode(), 'application/geo+json')
                if p.startswith('/meta'):
                    t = datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(minutes=4); return self.out(200, json.dumps({'meta': {'valid': t.strftime('%Y-%m-%dT%H:%M:00Z')}}).encode(), 'application/json')
                self.out(404, b'', 'text/plain')
        return H
