#!/usr/bin/env python3
"""Runs CommsUnit with stand-in aircraft, ships and weather, opens it in Chrome, and checks what matters most.
The release build runs this on Windows before anything is published.

Usage:  python tests/run.py build/CommsUnit.exe                  every check (on Linux it's started with mono)
        python tests/run.py build/CommsUnit.exe "radar" "GPS:"   only the checks with these words in their names, and what those need
        python tests/run.py build/CommsUnit.exe --jobs 3         every check, in 3 parts at the same time (Linux: each has a network of its own)
        python tests/run.py build/CommsUnit.exe --part 2/4       the second of 4 parts: the release build gives each part its own computer
Checks run in the order they're written. One that only works after an earlier one says so: @check('name', needs='the earlier name').
tests/times.json has how long each takes, to make the parts even. A new one isn't in it at first, and counts as 20 seconds.
Needs:  pip install playwright numpy pillow pyyaml, and Google Chrome
"""
import ast, io, json, os, re, shutil, socket, subprocess, sys, tempfile, threading, time, traceback, urllib.error, urllib.request, zipfile

from PIL import Image
from playwright.sync_api import sync_playwright

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fakes import ArdopModem, Fakes, Icom, SHIP, bits, buoy, nmea, ship_static

EXE = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else 'build/CommsUnit.exe')
HERE = os.path.dirname(os.path.abspath(__file__))


def option(name):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else ''


def every_check():
    """The checks in this file, in order, with the ones each needs first."""
    out = []
    for n in sorted((n for n in ast.walk(ast.parse(open(__file__, encoding='utf-8').read())) if isinstance(n, ast.FunctionDef)), key=lambda n: n.lineno):
        for d in n.decorator_list:
            if isinstance(d, ast.Call) and getattr(d.func, 'id', '') == 'check': out.append((ast.literal_eval(d.args[0]), [x for k in d.keywords if k.arg == 'needs' for v in [ast.literal_eval(k.value)] for x in ([v] if isinstance(v, str) else v)]))
    names = [n for n, _ in out]; assert len(set(names)) == len(names), 'two checks have the same name'; assert all(x in names for _, q in out for x in q), 'a check needs one that is not there'
    return out


def parts(names, n):
    """Splits them, in their order, into n parts that take about as long."""
    times = json.load(open(os.path.join(HERE, 'times.json'), encoding='utf-8')); mine = 'windows' if os.name == 'nt' else 'linux'
    cost = [times[x].get(mine, 0) if x in times else 20 for x in names]
    def fit(most):
        out, left = [[]], most
        for x, c in zip(names, cost):
            if c > left and out[-1]: out.append([]); left = most
            out[-1].append(x); left -= c
        return out
    most = max(cost + [1])
    while len(fit(most)) > n: most += 1
    out = fit(most); return out + [[] for _ in range(n - len(out))]


ALL = every_check(); NAMES = [n for n, _ in ALL]; NEEDS = dict(ALL)
ONLY = [a for i, a in enumerate(sys.argv[2:], 2) if not a.startswith('--') and sys.argv[i - 1] not in ('--part', '--jobs')]
MINE = [n for n in NAMES if not ONLY or any(o in n for o in ONLY)]
if option('--part'): _i, _n = map(int, option('--part').split('/')); MINE = parts(MINE, _n)[_i - 1]
WANT = set(MINE)
while True:   # and what those need
    more = {x for n in WANT for x in NEEDS[n]} - WANT
    if not more: break
    WANT |= more


def together(n):
    """Runs every part at the same time, and shows each one's results as they come."""
    lost, lock = [], threading.Lock(); total = [0, 0]; began = time.time()
    def one(i):
        q = subprocess.Popen([sys.executable, '-u', os.path.abspath(__file__), EXE, *ONLY, '--part', f'{i}/{n}', '--own-network'], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding='utf-8', errors='replace'); said = []
        for line in q.stdout:
            said.append(line); m = re.match(r'(\d+) of (\d+) checks passed', line)
            with lock:
                if m: total[0] += int(m[1]); total[1] += int(m[2])
                elif line.startswith(('  ok  ', '  FAIL')): print(line.rstrip(), flush=True)
        if q.wait(): lost.append(i); open(f'check-part-{i}.log', 'w', encoding='utf-8').writelines(said); print(f'Part {i} did not pass: see check-part-{i}.log', flush=True)
    ts = [threading.Thread(target=one, args=(i,)) for i in range(1, n + 1)]; [x.start() for x in ts]; [x.join() for x in ts]
    print(f'{total[0]} of {total[1]} checks passed in {(time.time() - began) / 60:.0f} minutes'); sys.exit(1 if lost else 0)


def own_network():
    """Linux: a network that only this part can see, so parts running at the same time never want the same port."""
    import ctypes, fcntl, struct
    if ctypes.CDLL(None, use_errno=True).unshare(0x40000000): raise SystemExit('No network of its own: run as root, or without --jobs')
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); fcntl.ioctl(s, 0x8914, struct.pack('16sh', b'lo', 0x1 | 0x40)); s.close()   # turn on 127.0.0.1


if option('--jobs'): together(int(option('--jobs')))
if '--own-network' in sys.argv and os.name != 'nt': own_network()
work = tempfile.mkdtemp(prefix='commsunit-test-')
fakes = Fakes()
TOKEN = 'testtoken'
# What Pat does with an ARDOP modem, in short: set it up, call, talk, hang up
PAT_ARDOP = '''import json, socket, struct, sys
a = sys.argv; cfg = json.load(open(a[a.index('--config') + 1]))
if 'connect' not in a: sys.exit(0)
h, p = cfg['ardop']['addr'].split(':'); c = socket.create_connection((h, int(p))); d = socket.create_connection((h, int(p) + 1)); f = c.makefile('r', newline='\\r')
def ask(l, end=None):
    c.sendall((l + '\\r').encode())
    while True:
        r = f.readline().strip()
        if not r: sys.exit(1)
        if r.startswith('FAULT') or (end == 'CONNECTED' and r == 'NEWSTATE DISC'): print(r); sys.exit(1)
        if r.split(' ')[0] == (end or l.split(' ')[0]): return r
def data():
    n = struct.unpack('>H', d.recv(2, socket.MSG_WAITALL))[0]; return d.recv(n, socket.MSG_WAITALL)
for l in ('INITIALIZE', 'STATE', 'PROTOCOLMODE ARQ', 'ARQTIMEOUT 90', 'LISTEN false', 'MYCALL ' + cfg['mycall'], 'CWID true', 'VERSION'): ask(l)
ask('ARQCALL ' + a[-1].split('///')[1].split('?')[0] + ' 10', 'CONNECTED'); print('Connected to gateway', flush=True)
assert data() == b'ARQHELLO'; m = bytes(range(256)) * 12; d.sendall(struct.pack('>H', len(m)) + m); assert data() == b'ARQOK 3072'; ask('DISCONNECT', 'DISCONNECTED')
import glob, os
box = os.path.join(a[a.index('--mbox') + 1], a[a.index('--mycall') + 1])   # the Outbox was taken
for x in glob.glob(os.path.join(box, 'out', '*.b2f')): os.replace(x, x.replace(os.sep + 'out' + os.sep, os.sep + 'sent' + os.sep))
print('done')
'''


def free():
    s = socket.socket(); s.bind(('127.0.0.1', 0)); p = s.getsockname()[1]; s.close(); return p


class Copy:
    """One running CommsUnit with its own data folder."""
    def __init__(self, name, call, extra=None, conf=''):
        self.name, self.port, self.dir = name, free(), os.path.join(work, name)
        tools = os.path.join(self.dir, 'tools'); os.makedirs(tools)
        with open(os.path.join(tools, 'direwolf.conf'), 'w') as f: f.write(f'MYCALL {call}\n{conf}\n')
        for f in ('direwolf', 'direwolf.exe'): open(os.path.join(tools, f), 'w').close()     # never started: autoStart is off
        with open(os.path.join(self.dir, 'settings.json'), 'w') as f: json.dump({**fakes.settings(), 'autoStart': 'false', 'signAsk': 'false', **(extra or {})}, f)
        self.log = open(os.path.join(self.dir, 'out.txt'), 'wb')
        self.cmd = cmd = ([] if os.name == 'nt' else ['mono']) + [EXE, '--no-browser', '--port', str(self.port), '--token', TOKEN, '--fake-devices', '--service', '--tools', tools, '--data', self.dir]
        self.start()

    def stop(self): self.proc.terminate(); self.proc.wait()

    def start(self):
        name = self.name; self.proc = subprocess.Popen(self.cmd, stdout=self.log, stderr=self.log)
        for _ in range(120):
            if self.proc.poll() is not None: raise SystemExit(f'{name} stopped with {self.proc.returncode}:\n' + self.tail())
            try: self.api('/api/ping'); return
            except OSError: time.sleep(.5)
        raise SystemExit(f'{name} never answered:\n' + self.tail())

    def tail(self):
        out = ''
        for f in ('out.txt', 'studio.log'):
            try: out += open(os.path.join(self.dir, f), encoding='utf-8', errors='replace').read()[-3000:]
            except OSError: pass
        return out

    def raw(self, path):
        return urllib.request.urlopen(f'http://127.0.0.1:{self.port}{path}{"&" if "?" in path else "?"}t={TOKEN}', timeout=30).read()

    def api(self, path, body=None):
        q = urllib.request.Request(f'http://127.0.0.1:{self.port}{path}', json.dumps(body).encode() if body is not None else None, {'X-Token': TOKEN, 'Content-Type': 'application/json'})
        return json.load(urllib.request.urlopen(q, timeout=30))

    def page(self, browser, width=1366, height=768):
        c = browser.new_context(viewport={'width': width, 'height': height}); p = c.new_page(); p.set_default_timeout(15000)
        p.on('pageerror', lambda e: page_errors.append(f'{self.name}: {e.stack or e}')); p.asked = []
        p.on('request', lambda r: p.asked.append(r.url.split('?')[0].split(str(self.port))[-1]))
        p.goto(f'http://127.0.0.1:{self.port}/?t={TOKEN}'); p.wait_for_function("()=>typeof go==='function'&&!!document.querySelector('section[data-page].on')"); p.wait_for_timeout(2500)
        return p


page_errors, results, met = [], [], []


def roll(p, part):
    """Opens Events (ev), Actions (act) or Details (det) on the card that's showing."""
    d = p.locator(f'.leaflet-popup [data-ppr$=":{part}"]'); d.wait_for()
    if d.get_attribute('open') is None: d.locator('summary').click(); p.wait_for_timeout(200)


def check(name, needs=None):
    def deco(f):
        met.append(name)
        if name not in WANT: return f
        t = time.time()
        try: f(); results.append((name, None)); print(f'  ok    {name}  ({time.time() - t:.1f} s)', flush=True)
        except Exception as e:
            results.append((name, str(e) or type(e).__name__)); print(f'  FAIL  {name}: {e or type(e).__name__}', flush=True); traceback.print_exc(limit=-1) if not str(e) or not isinstance(e, AssertionError) else None
        return f
    return deco


def write(c, line):
    f = os.path.join(c.dir, 'line.txt')
    with open(f, 'w') as h: h.write(line + '\n')
    return f


def wait(f, what, secs=20):
    end = time.time() + secs; last = None
    while time.time() < end:
        last = f()
        if last: return last
        time.sleep(.3)
    raise AssertionError(f'{what() if callable(what) else what} (last: {last!r})')


SECRETS = {'isPass': '24681', 'sharePin': '773311', 'oaToken': 'tok-aaaa-bbbb', 'isAlsoPass': '13579'}


def wheel_check(p, m):
    """One notch is one level, however far the mouse says it scrolled or however many pieces it comes in."""
    z = lambda: p.evaluate(f'()=>{m}.getZoom()')
    p.evaluate(f'()=>{m}.setView([47.6,-122.6],10,{{animate:false}})'); p.wait_for_timeout(500)
    q = p.evaluate("()=>{const r=document.querySelector('#mapBox').getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]}"); p.mouse.move(*q)
    def notch(px, n, want, what):
        p.evaluate("([x,y,px,n])=>new Promise(ok=>{let i=0;const t=()=>{document.querySelector('#mapBox').dispatchEvent(new WheelEvent('wheel',{deltaY:px,clientX:x,clientY:y,bubbles:true,cancelable:true}));++i<n?setTimeout(t,15):ok()};t()})", [*q, px, n])
        p.wait_for_timeout(700); assert z() == want, f'{what}: zoom {z()}, not {want}'
    p.mouse.wheel(0, -100); p.wait_for_timeout(700); assert z() == 11, f'a real notch: zoom {z()}, not 11'
    notch(-1000, 1, 12, 'a big notch'); notch(-60, 10, 13, 'a notch in pieces'); notch(-4, 1, 14, 'a tiny notch')
    notch(1000, 1, 13, 'a big notch out'); notch(60, 10, 12, 'a notch out in pieces')
    p.evaluate("([x,y])=>new Promise(ok=>{let i=0;const t=()=>{document.querySelector('#mapBox').dispatchEvent(new WheelEvent('wheel',{deltaY:100,clientX:x,clientY:y,bubbles:true,cancelable:true}));++i<10?setTimeout(t,100):ok()};t()})", q)
    p.wait_for_timeout(700); assert 8 <= z() <= 10, f'a wheel that keeps turning: zoom {z()}, not 8 to 10'


def main(browser, a, b):
    pa = a.page(browser)
    ev = lambda s, arg=None, p=None: (p or pa).evaluate(s, arg)

    @check('the window opens with few requests')
    def _():
        n = [r for r in pa.asked if r.startswith('/api/')]; assert len(n) <= 25, f'{len(n)} requests: {sorted(n)}'

    @check('every page opens')
    def _():
        for k in ev("()=>$$('.nav[data-go]').map(n=>n.dataset.go)"):
            ev('k=>go(k)', k); pa.wait_for_timeout(150); assert ev("()=>$('section[data-page].on').dataset.page") == k, k
        assert not page_errors, page_errors

    @check('the TNC shows once, at the top')
    def _(): assert ev("()=>$$('[data-go=station] .dot').length") == 0 and pa.is_visible('#statBtn') and not pa.is_visible('#chipTnc')

    @check('every field and button has a name')
    def _():
        bad = ev("""()=>[...document.querySelectorAll('input:not([type=hidden]),select,textarea')].filter(e=>!e.labels?.length&&!e.getAttribute('aria-label')&&!e.title&&!e.getAttribute('aria-labelledby')).map(e=>e.id||e.outerHTML.slice(0,80))""")
        assert not bad, bad

    @check('side menu: your pages, More, and stars')
    def _():
        ev("()=>go('station')"); assert pa.is_visible('[data-go=map]') and not pa.is_visible('[data-go=tt]')
        pa.click('#navMoreBtn'); assert pa.is_visible('[data-go=tt]')
        assert pa.is_visible('[data-navpin=tt]') and pa.is_visible('[data-navpin=map]'), 'no stars with More open'
        pa.click('[data-navpin=tt]'); pa.wait_for_timeout(100)
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + '3.png', clip={'x': 0, 'y': 0, 'width': 420, 'height': 768})
        pa.click('#navMoreBtn'); assert not pa.is_visible('[data-navpin=map]'), 'stars with More closed'; assert pa.is_visible('[data-go=tt]') and not pa.is_visible('[data-go=cmd]')
        ev("()=>go('cmd')"); assert pa.is_visible('[data-go=cmd]'), "the page you're on isn't in the menu"
        ev("()=>go('station')"); assert not pa.is_visible('[data-go=cmd]')

    @check('side menu: pages can be put in your own order')
    def _():
        top = lambda: ev("()=>$$('#navMain .nav').filter(x=>x.offsetParent).map(x=>x.dataset.go)"); first = top(); assert first[0] == 'map', first
        ev("()=>{NAVM.seq=['station','map'];NAVM.place()}"); first2 = top(); pa.locator('[data-go=map]').drag_to(pa.locator('[data-go=station]'), target_position={'x': 30, 'y': 3}); assert top() == ['map'] + [x for x in first2 if x != 'map'], top()
        assert ev("()=>$('section[data-page].on').dataset.page") == 'station', 'dragging opened a page'
        pa.focus('[data-go=map]'); pa.keyboard.press('Alt+ArrowDown'); assert top()[:2] == ['station', 'map'], top(); assert ev("()=>document.activeElement.dataset.go") == 'map', 'the keyboard lost its place'
        pa.click('#navMoreBtn'); pa.locator('[data-go=ref]').drag_to(pa.locator('[data-go=station]'), target_position={'x': 30, 'y': 3}); mine = top(); assert mine[0] == 'ref' and ev("()=>NAVM.now().includes('ref')"), mine
        pa.reload(); pa.wait_for_function("()=>typeof go==='function'&&!!document.querySelector('section[data-page].on')"); pa.wait_for_timeout(2500); assert top() == mine, ('after a reload', top())
        assert ev("()=>{const s=NAVM.seq;NAVM.seq=['map','station'];const l=NAVM.list();NAVM.seq=s;return l.length===NAVM.base.length&&new Set(l).size===l.length&&l[0]==='map'}"), 'a page went missing'
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + '4.png')
        pa.click('[data-navpin=ref]'); pa.click('#navReset'); pa.click('#navMoreBtn'); assert top() == first, top()

    a.api('/api/ais', {'aisSource': 'remote', 'aisShow': 'true', 'aisHost': '127.0.0.1', 'aisPort': fakes.ais, 'aisProto': 'tcp'})

    @check('the map gets the window, and Layers opens over it')
    def _():
        ev("()=>go('map')"); wait(lambda: ev('()=>!!MAP.map'), 'no map'); pa.wait_for_timeout(800)
        h = ev("()=>[$('#mapBox').getBoundingClientRect().height,innerHeight]"); assert h[0] / h[1] > .78, h
        assert not pa.is_visible('#layers'); pa.click('#mapCtlToggle'); assert pa.is_visible('#layers')
        r = ev("()=>{const p=$('#layers').getBoundingClientRect(),b=$('#mapBox').getBoundingClientRect();return p.top>=b.top&&p.bottom<=b.bottom&&p.right<=b.right}"); assert r, 'the panel sticks out of the map'
        for t in ('Aircraft', 'Marine', 'Weather', 'Map', 'APRS'):
            pa.click(f'[data-lytab={t}]'); pa.wait_for_timeout(60)
            assert ev("()=>{const b=$('#layers').getBoundingClientRect(),m=$('#mapBox').getBoundingClientRect();return b.bottom<=m.bottom+1}"), t
        pa.click('[data-lytab=Weather]'); pa.click('[data-star=mapSnow]'); assert pa.is_visible('[data-fav=mapSnow]')
        pa.click('#lyClose'); assert not pa.is_visible('#layers')
        was = ev("()=>$('#mapShips').checked"); pa.click('[data-fav=mapShips]'); assert ev("()=>$('#mapShips').checked") != was; pa.click('[data-fav=mapShips]')

    @check('names: a switch for each source, and All names', needs='the map gets the window, and Layers opens over it')
    def _():
        shown = lambda: ev("""()=>{const o={},t={ap:'',ac:'ac',dr:'drone',sh:'ship',bu:'aton'};for(const k in t){const d=document.createElement('div');d.className='leaflet-marker-icon aprs '+t[k];d.innerHTML='<span class="lab"><span class="nm">x</span></span>';$('#mapBox').append(d);o[k]=getComputedStyle(d.firstChild).display!=='none';d.remove()}return o}""")
        on = dict(ap=True, ac=True, dr=True, sh=True, bu=True); ids = ev('()=>NAMES.of'); pa.click('#mapCtlToggle'); assert shown() == on, shown()
        for tab, k in (('APRS', 'ap'), ('Aircraft', 'ac'), ('Aircraft', 'dr'), ('Marine', 'sh'), ('Marine', 'bu')):
            pa.click(f'[data-lytab={tab}]'); pa.check('#' + ev("i=>document.getElementById(i).dataset.of", ids[k])); pa.uncheck('#' + ids[k]); assert shown() == {**on, k: False}, (k, shown()); assert ev("()=>$('#mapNames').indeterminate"), 'no dash'; pa.check('#' + ids[k])
        pa.uncheck('#mapAton'); assert pa.is_disabled('#mapAtonNames'); pa.check('#mapAton')
        # tags and emergencies stay with names off; the APRS tag stays without the name
        t = ev("""()=>{NAMES.set(false);$('#mapShipNames').click();$('#mapAcNames').click();$('#mapAcNames').click();const r=['ac keeplab','ac hasband'].map(c=>{const d=document.createElement('div');d.className='aprs '+c;d.innerHTML='<span class="lab"><span class="nm">x</span><span class="band">APRS</span></span>';$('#mapBox').append(d);const s=q=>getComputedStyle(d.querySelector(q)).display!=='none',v=[s('.lab'),s('.nm')];d.remove();return v});NAMES.set(true);return r}""")
        assert t == [[True, True], [True, False]], t
        pa.click('[data-lytab=Map]'); pa.click('#mapNames'); assert not any(shown().values()) and not ev("()=>$('#mapMyLabel').checked"), 'All names left some on'
        pa.click('#mapNames'); assert shown() == on and ev("()=>$('#mapMyLabel').checked")
        m = ev("()=>{const w=NAMES.get();NAMES.load({names:false,mylabel:true});const r=[Object.values(NAMES.get()).some(x=>x),$('#mapMyLabel').checked];NAMES.set(true);return r}"); assert m == [False, False], 'an older choice did not carry over'
        ev("()=>go('map')"); wait(lambda: ev("()=>document.querySelectorAll('#mapBox .aprs .lab').length>1"), 'nothing with a name on the map', 30)
        mv = ev("""()=>{const p=()=>[...document.querySelectorAll('#mapBox .aprs')].map(e=>e.querySelector('svg,img,.sym,.medot')).filter(Boolean).map(s=>{const r=s.getBoundingClientRect();return [r.x,r.y]}),a=p();$('#mapBox').classList.add('nolabels');const b=p();$('#mapBox').classList.remove('nolabels');return Math.max(...a.map((q,i)=>Math.abs(q[0]-b[i][0])+Math.abs(q[1]-b[i][1])))}""")
        assert mv == 0, f'symbols moved {mv} px'; g = ev("()=>[getComputedStyle($('.lystar[aria-pressed=true]')).color,getComputedStyle($('#chipClock .ck')).color]"); assert g == ['rgb(105, 190, 40)'] * 2, g
        pa.click('#lyClose')

    @check('the clocks at the top')
    def _():
        z = lambda: ev("()=>JSON.parse(APPSET.clocks||'[]').map(c=>c.n)"); cen = ev("()=>[...$('#chipClock .ck').children].map(e=>{const r=e.getBoundingClientRect();return r.x+r.width/2})"); assert len(cen) == 2 and abs(cen[0] - cen[1]) < 1, f'UTC is not centered: {cen}'
        pa.click('#chipClock'); pa.select_option('#ckAdd', 'America/New_York'); pa.select_option('#ckAdd', 'Asia/Tokyo'); pa.select_option('#ckAdd', 'America/Phoenix'); assert pa.is_disabled('#ckAdd'), 'a fourth clock'
        pa.fill('[data-ckn="0"]', 'FEMA <b>'); pa.press('[data-ckn="0"]', 'Tab'); wait(lambda: z() == ['FEMA <b>', 'Tokyo', 'Arizona'], 'not saved'); pa.click('[data-ckup="1"]'); pa.click('[data-ckx="2"]'); wait(lambda: z() == ['Tokyo', 'FEMA <b>'], 'move and remove')
        t = ev("()=>{const d=new Date('2026-07-04T04:30:15Z');return [CLOCK.text(d,false,'America/New_York'),CLOCK.text(new Date('2026-12-04T05:00:00Z'),false,'America/New_York'),CLOCK.off(d,'UTC')!=='']}"); assert t == ['00:30', '00:00', True], t   # summer and winter time, and midnight isn't 24:00
        pa.select_option('#ckFmt', '12'); wait(lambda: a.api('/api/settings')['clock'] == '12', 'format'); pa.select_option('#ckFmt', '24'); pa.uncheck('#ckUtc'); wait(lambda: a.api('/api/settings')['clockUtc'] is False, 'UTC off'); assert not ev("()=>!!$('#chipClock .utc')"); pa.check('#ckUtc')
        pa.keyboard.press('Escape'); assert not pa.is_visible('#clockMenu')
        for w in (1000, 390):
            pa.set_viewport_size({'width': w, 'height': 768}); pa.wait_for_timeout(200); r = ev("()=>{const r=$('#chipClock').getBoundingClientRect(),m=$('main').getBoundingClientRect();return [r.left-m.left,m.right-r.right]}"); assert min(r) >= 0, f'{w} px: the clocks stick out, {r}'
        pa.set_viewport_size({'width': 1366, 'height': 768})

    @check('the map works from the keyboard', needs='the map gets the window, and Layers opens over it')
    def _():
        pa.focus('#mapBox'); pa.keyboard.press('l'); assert pa.is_visible('#layers'); pa.keyboard.press('Escape'); assert not pa.is_visible('#layers')
        pa.focus('#mapBox'); pa.keyboard.press('o'); pa.keyboard.press('Enter'); assert pa.is_visible('#objDlg'), 'Enter did not place an object'; ev('()=>OBJ.close()')

    @check('the mouse wheel zooms one level at a time', needs='the map gets the window, and Layers opens over it')
    def _():
        wheel_check(pa, 'MAP.map')

    @check('ships and buoys show, with when they were heard')
    def _():
        wait(lambda: ev(f"()=>!!MAP.ents['sh:{SHIP}']"), 'no ship'); wait(lambda: ev("()=>!!MAP.ents['at:993692000']||Object.keys(MAP.ents).some(k=>/993692000/.test(k))"), 'no buoy')
        assert 'Last heard' in ev(f"()=>LH.html(MAP.ents['sh:{SHIP}'])")

    ship = lambda p: ev(f"()=>{{const e=MAP.ents['sh:{SHIP}'];return e&&[e.label,shipTypeName(e),shipKind(e)]}}", p=p)

    @check('a ship: AIS first, or always yours')
    def _():
        mine = lambda **k: a.api('/api/ais', dict(mineMmsi=SHIP, name='PACIFIC HERON', kind='tug', **k))
        mine(); wait(lambda: ship(pa) == ['PACIFIC HERON', 'Tug', 'tug'], 'your name and type'); fakes.static = ('REAL NAME', 70)
        wait(lambda: ship(pa) == ['REAL NAME', 'Cargo', 'cargo'], 'AIS did not take over', 30)
        mine(nameAlways=True, kindAlways=True); wait(lambda: ship(pa) == ['PACIFIC HERON', 'Tug', 'tug'], 'yours did not win')
        a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': ''}); wait(lambda: ship(pa) == ['REAL NAME', 'Cargo', 'cargo'], 'back to AIS')

    @check('a ship that is no longer heard: your type still changes its icon, and one the program dropped goes from the map', needs='a ship: AIS first, or always yours')
    def _():
        k = 'sh:366978710'; old = lambda: ev("k=>{const e=MAP.ents[k];return e&&[e.label,shipTypeName(e),shipKind(e),(MAP.marks[k]?MAP.marks[k].options.icon.options.html:'').length>0]}", k)
        put = lambda ago: ev("([m,ago])=>{const t=Date.now();SHIPS.onEvent({ts:t,ships:[{mmsi:m,name:'GYRFALCON',aisName:'GYRFALCON',aisType:20,type:20,mk:null,lat:47.62,lon:-122.5,sog:8.2,cog:328,last:t-5920e3}],gone:[]});MAP.ents['sh:'+m].at=t-ago}", ['366978710', ago])
        ev("()=>go('map')"); wait(lambda: ev('()=>!!MAP.map'), 'no map'); put(0); assert old()[1:3] == ['Wing in ground', 'wig'], old()
        try:
            a.api('/api/ais', {'mineMmsi': '366978710', 'name': 'GYRFALCON', 'kind': 'tug', 'kindAlways': True}); wait(lambda: old()[1:3] == ['Tug', 'tug'], lambda: f'still {old()}')
            a.api('/api/ais', {'mineMmsi': '366978710', 'name': '', 'kind': ''}); wait(lambda: old()[:3] == ['GYRFALCON', 'Wing in ground', 'wig'], lambda: f'not back: {old()}')
        finally: a.api('/api/ais', {'mineMmsi': '366978710', 'name': '', 'kind': ''})
        put(60000); ev('()=>SHIPS.check()'); wait(lambda: old() is None, 'it stays on the map'); assert ship(pa), 'a ship that is heard went too'

    @check('Coast Guard ships are known by name, also when they send "other" as their type')
    def _():
        cg = lambda n, t: ev("([n,t])=>{const e={ship:true,mmsi:'303902000',name:n,type:t};return [isCg(e),shipKind(e)]}", [n, t])
        for n, t, want in (('CG HEALY', 90, [True, 'cgIce']), ('CG HEALY', 60, [True, 'cgIce']), ('USCGC FIR', 90, [True, 'cgBuoy']), ('CGC ACTIVE', 99, [True, 'cg']), ('CG ACTIVE', 35, [True, 'cg']), ('CG LOGGER', 70, [False, 'cargo']), ('HEALY', 90, [False, 'other']), ('CGM MARSEILLE', 90, [False, 'other'])): assert cg(n, t) == want, (n, t, cg(n, t))

    @check('a wing in ground craft has its own icon, and your own type wins')
    def _():
        kind = lambda: (ship(pa) or [])[1:]; ic = lambda: ev("()=>{const e=MAP.ents['sh:" + SHIP + "'];return e&&e.sog}")
        try:
            fakes.static = ('EKRANO', 22); wait(lambda: kind() == ['Wing in ground', 'wig'] and ic() == 12, f'slow: {ship(pa)}', 30)
            fakes.kn = 62.0; wait(lambda: ic() == 62, f'fast: {ic()}', 30); assert kind() == ['Wing in ground', 'wig']
            a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': 'tug', 'kindAlways': True}); wait(lambda: kind() == ['Tug', 'tug'], 'your own type did not win'); a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': ''})
            assert ev("()=>{const v=SHIP_ICONS.wig,f=s=>shipLights({sog:s,status:0},s<.5,v);return [/class=\"hb\"/.test(f(62)),/class=\"hb\"/.test(f(12)),/class=\"wake\"/.test(f(12)),/class=\"wake\"/.test(f(0))]}") == [True, False, True, False]
            fakes.static = ('REAL NAME', 70); wait(lambda: kind() == ['Cargo', 'cargo'], 'an ordinary ship', 30)
            a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': 'wig', 'kindAlways': True}); wait(lambda: kind() == ['Wing in ground craft', 'wig'], 'picked by hand')
        finally: fakes.kn = 12.0; fakes.static = ('REAL NAME', 70); a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': ''})
        wait(lambda: kind() == ['Cargo', 'cargo'], 'back to AIS', 30)

    @check('fireboats: your own type or a tag, and the light bars flash one side then the other')
    def _():
        kind = lambda: (ship(pa) or [])[1:]; role = lambda: ev("()=>shipColor(MAP.ents['sh:" + SHIP + "']).role")
        was = wait(kind, 'no ship'); svg = lambda k: ev("k=>MAP.icon({ship:true,key:'sh:x',mmsi:'1',label:'x',mk:k,type:70,sog:0,status:5}).options.html", k)
        try:
            a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': 'fire', 'kindAlways': True}); wait(lambda: kind() == ['Fireboat', 'fire'] and role() == 'fire', f'picked by hand: {ship(pa)}')
            assert ev("()=>MLIST.shTag({role:'fire'}).text") == 'Fire'
            ev("()=>go('map')"); wait(lambda: ev('()=>!!window.L'), 'the map did not load')
            for k in ('fire', 'law'): assert svg(k).count('class="sbar') == 2, k
            assert 'sbar' not in svg('tug')
            pa.emulate_media(reduced_motion='no-preference')
            names = ev('''()=>{const d=document.createElement('div');d.className='aprs';d.innerHTML=MAP.icon({ship:true,key:'sh:x',mmsi:'1',label:'x',mk:'fire',type:70,sog:0}).options.html;document.body.append(d);const n=q=>getComputedStyle(d.querySelector(q)).animationName,r=[n('.hull'),n('.sbar.a'),n('.sbar.b')];d.remove();return r}''')
            assert names == ['ac-fire', 'sh-bar-a', 'sh-bar-b'], names
            a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': ''}); wait(lambda: kind() == was, 'back to AIS')
            assert ev("()=>{SHTAGS.set('" + SHIP + " fireboat');const e=MAP.ents['sh:" + SHIP + "'];const r=[shipColor(e).role,shipKind(e,SHTAGS.of(e))];SHTAGS.set('');return r}") == ['fire', 'fire']
        finally: a.api('/api/ais', {'mineMmsi': SHIP, 'name': '', 'kind': ''})

    px = lambda d: Image.open(io.BytesIO(d)).convert('RGBA').getpixel((128, 128))

    @check('radar: rain keeps its colors, snow gets its own')
    def _():
        west, east = '/8/39/89.png', '/8/42/89.png'     # rain at the coast, snow inland
        assert px(a.raw('/wx/nexrad-n0q-900913' + east))[:3] == (0x0B, 0x84, 0x0E)
        assert px(a.raw('/wxs/nexrad-n0q-900913' + west))[:3] == (0x0B, 0x84, 0x0E), 'rain was recolored'
        r, g, bl, al = px(a.raw('/wxs/nexrad-n0q-900913' + east)); assert bl > 200 and bl > g, f'snow is {r, g, bl}'
        assert px(a.raw('/wxg/8/42/89.png'))[:3] == (99, 169, 205), 'snow depth'
        n = Image.open(io.BytesIO(a.raw('/names/8/42/89.png?dark=1'))).convert('RGBA'); assert n.getpixel((120, 101))[3] > 200 and n.getpixel((20, 20))[3] == 0, 'names on top'

    @check('questions use our own window')
    def _():
        ev("()=>{window.__a=null;ASK.yes('Delete this test? It is only a test.').then(v=>__a=v)}"); assert pa.inner_text('#askYes') == 'Delete'; pa.keyboard.press('Escape'); wait(lambda: ev('()=>__a===false'), 'Escape is not No')
        ev("()=>{window.__a=null;ASK.text('Name for it','x').then(v=>__a=v)}"); pa.fill('#askIn', 'NET'); pa.keyboard.press('Enter'); wait(lambda: ev("()=>__a==='NET'"), 'text')
        src = a.raw('/').decode('utf-8'); assert not re.search(r"(?<![\w.])(?:confirm|prompt)\(", src), 'a plain browser box is back'

    @check('a deleted conversation can be put back')
    def _():
        ev("()=>{go('messages');MSG.convs['W1TST']={call:'W1TST',items:[{text:'hi',dir:'in',ts:1}],unread:0};MSG.cur='W1TST';MSG.render();$('#thrDelete').onclick()}"); assert not ev("()=>MSG.convs['W1TST']"); pa.click('#toast button'); assert ev("()=>!!MSG.convs['W1TST']")

    @check('the problem report has no secrets')
    def _():
        t = a.api('/api/report')['text']; assert 'End of the log' in t and 'CommsUnit ' in t
        for k, v in SECRETS.items(): assert v not in t, k
        assert TOKEN not in t, 'the window key'
        ev("()=>go('station')"); ev('()=>REPORT.open()'); wait(lambda: 'Noticed in this window' in ev("()=>$('#repText').value"), 'report window'); ev("()=>$('#repDlg').close()")

    @check('feedback opens the right GitHub form, with nothing private')
    def _():
        import yaml
        from urllib.parse import parse_qs, urlparse
        ev("()=>{window.__u=[];window.__c='';window.__o=openThing;openThing=u=>__u.push(u);ISSUE.copy=async()=>{__c=ISSUE.clip;return true}}")
        forms = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), '.github', 'ISSUE_TEMPLATE')
        ids = lambda f: {x.get('id') for x in yaml.safe_load(open(os.path.join(forms, f), encoding='utf-8'))['body']}
        m = ev("()=>ISSUE.mask('at 192.168.1.20:8095 and 127.0.0.1, fe80::1c2:33ff, 00:1a:2b:3c:4d:5e, me@example.com, mypi.local, 06:12:33, Windows 10.0.26100.0, 3.61.0')")
        assert m == 'at [address]:8095 and 127.0.0.1, [address], [address], [email], [computer], 06:12:33, Windows 10.0.26100.0, 3.61.0', m
        pa.click('#fbBtn'); wait(lambda: 'End of the log' in ev("()=>$('#issRepText').value"), 'no report'); pa.fill('#issTitle', 'Map & radar: 50% blank?'); pa.fill('#issWhat', 'It went blank.\nTwice.'); pa.fill('#issMore', 'A map'); pa.click('#issForm button[type=submit]')
        u = wait(lambda: ev('()=>__u[0]'), 'nothing opened'); q = parse_qs(urlparse(u).query); assert u.startswith('https://github.com/WA7JH/commsunit/issues/new?') and q['title'] == ['Map & radar: 50% blank?'] and q['what'] == ['It went blank.\nTwice.'] and q['expected'] == ['A map'], q
        assert set(q) - {'template', 'title'} <= ids(q['template'][0]) and 'report' in ids(q['template'][0]), 'the form has other fields'
        c = ev('()=>__c'); assert 'End of the log' in c and not any(v in c for v in SECRETS.values()) and pa.is_visible('#issDone'), 'the copied report'; pa.click('#issOk')
        ev("()=>ISSUE.open('idea')"); pa.fill('#issTitle', 'Idea'); pa.fill('#issWhat', 'ü' * 3000); assert not pa.is_visible('#issRepBox'); pa.click('#issForm button[type=submit]')
        u = wait(lambda: ev('()=>__u[1]'), 'nothing opened'); q = parse_qs(urlparse(u).query); assert len(u) <= 1900 and q['template'] == ['idea.yml'] and 'ü' * 3000 in ev('()=>__c'), 'a long one is not on the clipboard'
        assert set(q) - {'template', 'title'} <= ids('idea.yml'); pa.click('#issOk'); ev('()=>{openThing=__o}')

    @check('setup asks only what is needed')
    def _():
        ev('()=>WIZ.open()'); wait(lambda: pa.is_visible('#wPurpose'), 'no first question'); pa.check('#wPurpose [value=map]'); assert ev('()=>WIZ.order.join()') == '5,2,6'
        pa.check('#wPurpose [value=aprs]'); assert ev('()=>WIZ.order.join()') == '5,0,1,2,3,6'; pa.uncheck('#wPurpose [value=aprs]')
        pa.click('#wNext'); wait(lambda: pa.is_visible('#wLat'), 'location'); ev('()=>WIZ.close()')
        ev("()=>go('setup')"); pa.wait_for_timeout(600)   # what the station is for no longer hides settings (3.91.0)
        vis = lambda: ev("()=>$$('#cfgNav .cfgitem').filter(b=>b.offsetParent).map(b=>b.dataset.cfg)"); assert vis() == ['basics', 'radio', 'aprs', 'tags', 'pc', 'adv'], vis()
        a.api('/api/settings', {'purpose': ''})

    @check('choices are kept after a reload', needs=('the map gets the window, and Layers opens over it', 'the clocks at the top', 'side menu: your pages, More, and stars'))
    def _():
        ev("()=>go('map')"); ev("()=>{for(const i of ['#mapSnow','#mapDark'])if(!$(i).checked)$(i).click()}"); pa.wait_for_timeout(300); pa.reload(); pa.wait_for_timeout(3500)
        got = ev("()=>[$('#mapSnow').checked,$('#mapDark').checked,LAYERS.fav.includes('mapSnow'),NAVM.now().includes('tt'),$('section[data-page].on').dataset.page,CLOCK.list.map(c=>c.n).join()]"); assert got == [True, True, True, True, 'map', 'Tokyo,FEMA <b>'], got

    @check('an aircraft says why it is marked, and your own tag comes off from the card')
    def _():
        a.api('/api/adsb', {'on': True, 'source': 'remote', 'host': '127.0.0.1', 'port': fakes.sbs, 'mode': 'sbs'}); a.api('/api/acreg', {'roles': 'A11111 law'}); ev("()=>go('map')"); wait(lambda: ev("()=>{const e=MAP.ents['ac:A11111'];return e&&e.why}") == 'mine', 'no reason'); h = ev("()=>MAP.popup(MAP.ents['ac:A11111'])"); assert 'Marked by' in h and 'Your tag' in h, h
        ev("h=>{const d=document.createElement('div');d.innerHTML=h;document.body.appendChild(d);d.querySelector('[data-acuntag]').click();d.remove()}", h); wait(lambda: 'A11111' not in (a.api('/api/acreg').get('roles') or ''), 'the tag stayed'); wait(lambda: not ev("()=>(MAP.ents['ac:A11111']||{}).role"), 'still marked')

    @check('an aircraft sent to APRS says who owns it, but never a private person')
    def _():
        import http.server
        own = [('A20001', 'WASHINGTON STATE PATROL', '5', 'CESSNA 206H'), ('A20002', 'AIRLIFT NORTHWEST', '3', 'EC135'), ('A20003', 'SMITH JOHN A', '1', 'CESSNA 172'), ('A20004', 'BANK OF UTAH TRUSTEE', '3', 'BOEING 737'), ('A20005', 'WASHINGTON STATE DEPARTMENT OF NATURAL RESOURCES', '5', 'BELL UH-1H'), ('A20006', 'LIFE FLIGHT NETWORK LLC', '7', 'PC-12/47E'), ('A20007', 'DOE JANE HEALTH', '4', 'PIPER')]
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *x): pass
            def do_GET(self):
                b = json.dumps({'now': time.time(), 'aircraft': [{'hex': o[0].lower(), 'flight': f'TST{i}X', 'lat': 47.6 + i * .01, 'lon': -122.6, 'alt_baro': 4500, 'gs': 120, 'track': 123, 'seen': .1, 'seen_pos': .1} for i, o in enumerate(own)]}).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start()
        c = Copy('own', 'W7TST-8'); copies.append(c); c.stop()
        with open(os.path.join(c.dir, 'faa-registry.tsv'), 'w') as f: f.writelines(f'{h}\tN{i}TS\t{o}\t{m}\t{t}\tsmall\n' for i, (h, o, t, m) in enumerate(own))
        c.start(); c.api('/api/adsb', {'on': True, 'source': 'off', 'feeds': [{'id': 'j1', 'type': 'json', 'url': f'http://127.0.0.1:{web.server_port}/aircraft.json', 'on': True}]})
        def go():
            try: return [c.api('/api/acsend', {'action': 'start', 'hex': o[0], 'via': 'rf', 'every': 5, 'from': 'W7TST-8', 'path': ''}) for o in own]
            except Exception: return False
        wait(go, 'the aircraft never came'); want = {'A20001': '123/120/A=004500 Washington State Patrol', 'A20002': '123/120/A=004500 Airlift Northwest, EC135', 'A20003': '123/120/A=004500 CESSNA 172 via ADS-B', 'A20004': '123/120/A=004500 BOEING 737 via ADS-B', 'A20006': '123/120/A=004500 Life Flight Network', 'A20007': '123/120/A=004500 PIPER via ADS-B'}
        wait(lambda: c.api('/api/acsend')['says'].get('A20001') == want['A20001'], f"it says {c.api('/api/acsend')['says']}"); s = c.api('/api/acsend')['says']; assert {k: s[k] for k in want} == want, s
        assert s['A20005'] == '123/120/A=004500 WA State Dept of Nat Res' and all(len(x) <= 43 for x in s.values()), s
        c.stop(); copies.remove(c); c.log.close(); web.shutdown()

    @check('aircraft.json: a clock set back, and a decoder that stops')
    def _():
        plane = lambda lat, seen: {'hex': 'a22222', 'flight': 'TEST2', 'lat': lat, 'lon': -122.5, 'alt_baro': 9000, 'gs': 200, 'track': 90, 'seen': seen, 'seen_pos': seen}
        on = lambda: ev("()=>{const e=MAP.ents['ac:A22222'];return e?e.lat:null}"); st = lambda: a.api('/api/adsb')['feeds'][0]
        ev("()=>go('map')"); fakes.planes = [plane(47.71, -3600)]     # stamped an hour ahead, as after the clock is set back
        src = {'on': True, 'source': 'remote', 'host': '127.0.0.1', 'port': fakes.sbs, 'mode': 'sbs'}
        a.api('/api/adsb', {**src, 'feeds': [{'id': 'j1', 'type': 'json', 'url': f'http://127.0.0.1:{fakes.web}/aircraft.json', 'on': True}]})
        wait(lambda: on() == 47.71, 'no aircraft from aircraft.json'); fakes.planes = [plane(47.75, .2)]; wait(lambda: on() == 47.75, 'it stood still after the clock was set back')
        ev("()=>{const n=Date.now();MAP.upd('TESTCB',{label:'TESTCB',lat:47.1,lon:-122.1,ts:n+3600e3},'rf');MAP.upd('TESTCB',{label:'TESTCB',lat:47.2,lon:-122.1,ts:n},'rf')}"); assert ev("()=>MAP.ents.TESTCB.lat") == 47.2, 'an APRS station stood still'
        ev("()=>ADSB.drop('TESTCB')"); assert st()['state'] == 'connected', st()
        fakes.frozen = time.time(); t = time.time(); wait(lambda: st()['state'] == 'stale', 'a stopped list was not noticed', 45); assert time.time() - t > 25, 'too soon'
        wait(lambda: on() is None, 'old aircraft stayed on the map', 50); assert ev("()=>!!MAP.ents['ac:A11111']"), 'the aircraft from the other source went too'
        fakes.frozen = None; wait(lambda: st()['state'] == 'connected' and on() == 47.75, 'it did not come back'); a.api('/api/adsb', {**src, 'on': False, 'feeds': []})

    @check('aircraft emergencies: over when the code stops, and kept in a list')
    def _():
        plane = lambda **k: {'hex': 'a33333', 'flight': 'TEST3', 'lat': 47.7, 'lon': -122.5, 'alt_baro': 9000, 'gs': 200, 'track': 90, 'seen': .2, 'seen_pos': .2, **k}
        src = {'on': True, 'source': 'remote', 'host': '127.0.0.1', 'port': fakes.sbs, 'mode': 'sbs'}; ev("()=>{go('map');$('#mapAc').checked=true}")
        bar = lambda: ev("()=>EMG.active.map(e=>e.label+' '+(acEmerg(e)||{}).text).join()"); log = lambda: a.api('/api/acemg')['list']
        try:
            fakes.planes = [plane(squawk='7700', emergency='general')]; a.api('/api/adsb', {**src, 'feeds': [{'id': 'j1', 'type': 'json', 'url': f'http://127.0.0.1:{fakes.web}/aircraft.json', 'on': True}]})
            wait(lambda: bar() == 'TEST3 Emergency', 'no banner'); assert log()[0]['on'] and log()[0]['sq'] == '7700' and log()[0]['call'] == 'TEST3', log()
            fakes.planes = [plane(squawk='1200')]; wait(lambda: bar() == '', 'a normal code did not end it', 10); wait(lambda: not log()[0]['on'], 'still listed as going on')      # the list leaves "emergency" out, as some feeders do
            fakes.planes = [plane(squawk='7700')]; wait(lambda: bar() == 'TEST3 Emergency', 'no banner the second time'); assert len(log()) == 1, 'the same emergency twice'
            fakes.planes = [plane()]; t = time.time(); wait(lambda: bar() == '', 'it stayed after the code stopped', 80); assert time.time() - t > 45, 'too soon'
            r = wait(lambda: [x for x in log() if not x['on']], 'still going on')[0]; assert r['lat'] == 47.7 and r['alt'] == 9000 and not r['gone'], r
            wait(lambda: ev("()=>/TEST3/.test($('#emgPast').textContent)&&!$('#emgPastLink').hidden"), 'not on the page'); assert os.path.exists(os.path.join(a.dir, 'aircraft-emergencies.json'))
        finally: fakes.planes = []; a.api('/api/adsb', {**src, 'on': False, 'feeds': []})

    @check('lightning from the Tempest is checked against NOAA')
    def _():
        a.api('/api/weather', {'wxOn': 'true', 'wxPort': str(free()), 'wxAtStation': 'false', 'wxLat': '47.6', 'wxLon': '-122.6'}); ev("()=>go('weather')")
        st = lambda: a.api('/api/weather').get('strikes') or []; fakes.ltg = True
        a.api('/api/weather', {'test': json.dumps({'type': 'evt_strike', 'evt': [int(time.time()), 9, 3848]})}); wait(lambda: st() and st()[-1][2] == 1, 'NOAA has lightning here, and it was not counted'); a.api('/api/weather', {'test': json.dumps({'type': 'obs_st', 'serial_number': 'ST-1', 'obs': [[int(time.time()), 0, 1, 2, 180, 3, 1010, 12, 70, 100, 1, 10, 0, 0, 9, 1, 2.6, 1]]})}); ev("()=>WXS.load(false)")
        wait(lambda: ev("()=>/1 strike in 3 hours/.test($('#wxsCards').textContent)"), 'not on the page'); a.api('/api/weather', {'wxOn': 'false', 'wxAtStation': 'true', 'wxLat': '', 'wxLon': ''}); fakes.ltg = False

    @check('Forms: groups roll up and stay so, search still finds, and Cancel asks only when something was typed')
    def _():
        ev("()=>{go('forms');FORMS.blank()}"); sel = '#wfList details[data-cat="ICS forms"]'; assert ev('s=>document.querySelector(s).open', sel)
        pa.click(sel + ' summary'); wait(lambda: ev("()=>localStorage.getItem('dws.fmShut')") == '["ICS forms"]', 'not remembered'); ev('()=>FMPICK.render()'); assert not ev('s=>document.querySelector(s).open', sel)
        # all of Winlink's forms roll up together, and stay rolled up; a search opens them
        ev("()=>{window.__wf=WLF.st;WLF.st={list:[{id:'t1',name:'Quick Test',cat:'Red Cross Forms'},{id:'t2',name:'Other Test',cat:'Weather'}],version:'1',source:'a test'};FMPICK.render()}"); wl = '#wfList details[data-cat="Winlink\'s forms"]'
        assert ev('s=>{const d=document.querySelector(s);return [d.open,d.querySelector("summary i").textContent,d.querySelectorAll("details").length]}', wl) == [True, '2', 2]; pa.click(wl + ' > summary'); wait(lambda: "Winlink's forms" in ev("()=>localStorage.getItem('dws.fmShut')"), 'not remembered'); ev('()=>FMPICK.render()'); assert not ev('s=>document.querySelector(s).open', wl)
        pa.fill('#wfFind', 'quick test'); assert ev('s=>document.querySelector(s).open', wl), 'a search does not open them'; pa.fill('#wfFind', ''); ev("()=>{WLF.st=window.__wf;localStorage.setItem('dws.fmShut','[\"ICS forms\"]');FMPICK.render()}")
        pa.fill('#wfFind', '213 general'); assert pa.locator('#wfList [data-start="i:213"]').is_visible(); pa.fill('#wfFind', ''); assert not ev('s=>document.querySelector(s).open', sel); pa.click(sel + ' summary')
        ev("()=>FORMS.newForm('213')"); pa.click('#fmCancel'); wait(lambda: ev('()=>!FORMS.cur&&FMPICK.on'), 'an untouched form did not close')
        ev("()=>{FORMS.newForm('213');window.__yes=ASK.yes;window.__n=0;ASK.yes=async()=>{window.__n++;return window.__n>1}}"); pa.fill('#ff_7', 'typed'); pa.click('#fmCancel'); pa.wait_for_timeout(200); assert ev('()=>!!FORMS.cur&&window.__n===1'), 'what was typed is gone'
        pa.click('#fmCancel'); wait(lambda: ev('()=>!FORMS.cur'), 'did not close'); ev('()=>{ASK.yes=window.__yes}')

    @check('our guides open without internet, and a map pack is for the area last seen')
    def _():
        for n in ('user', 'quick'): assert a.raw('/api/guide?n=' + n)[:5] == b'%PDF-', n
        ev("()=>go('map')"); pa.wait_for_function('()=>!!MAP.map'); ev("()=>MAP.map.setView([47.6,-122.6],10,{animate:false})"); pa.wait_for_timeout(500); ev("()=>go('setup')"); pa.wait_for_timeout(300)
        w, s_, e, n = [float(x) for x in ev("()=>MYM.areaOf('seen').bbox").split(',')]; assert w < -122.7 < -122.5 < e and s_ < 47.55 < 47.65 < n, (w, s_, e, n)

    @check('after an update by itself, an open window loads the new version, but not while somebody is typing')
    def _():
        c = Copy('verw', 'W7TST-1')
        try:
            p = c.page(browser); real = ev('()=>INFO.studioVersion', None, p); wait(lambda: ev('()=>!!(UPD.st&&UPD.st.current)', None, p), 'no version'); assert ev('()=>UPD.st.current', None, p) == real and not p.is_visible('#verNote'), 'a note with nothing wrong'
            # it reconnects to a newer one with nobody using it: the page is loaded again
            ev("()=>{window.__old=1;INFO.studioVersion='0.0.1';UPD.used=-1e9;connectEvents.lost=true;connectEvents()}", None, p); wait(lambda: ev('()=>!window.__old&&typeof INFO!=="undefined"&&INFO.studioVersion', None, p) == real, 'the window was not loaded again', 30); assert not p.is_visible('#verNote')
            # CommsUnit started again under an open window: what's new still comes through
            ev("()=>{window.__got=0;const f=MYM.onEvent.bind(MYM);MYM.onEvent=e=>{window.__got++;f(e)};lastSeq=9e15;connectEvents.boot='before';connectEvents.lost=true;connectEvents()}", None, p); time.sleep(1.5); c.api('/api/mymaps', {'action': 'notNow', 'id': 'x'}); wait(lambda: ev('()=>window.__got', None, p) >= 1, 'the window gets nothing new after a restart', 20)
            # somebody is typing: it asks, and keeps what was typed
            ev("()=>{sessionStorage.clear();go('chat')}", None, p); box = p.locator('section[data-page=chat] textarea:visible, section[data-page=chat] input:visible').last; box.click(); p.keyboard.type('half a message'); ev("()=>{window.__old=1;INFO.studioVersion='0.0.1';UPD.load()}", None, p); wait(lambda: p.is_visible('#verReload'), 'it does not say so'); assert ev('()=>window.__old', None, p) == 1 and box.input_value() == 'half a message'; assert 'This window still shows 0.0.1' in p.inner_text('#verNote')
            p.click('#verReload'); wait(lambda: ev('()=>!window.__old&&typeof INFO!=="undefined"&&INFO.studioVersion', None, p) == real, 'Reload does nothing', 30); p.close()
        finally: c.stop(); c.log.close()

    @check('weather stations: Davis is asked, Ecowitt and Ambient send, and each shows as the Tempest does')
    def _():
        import http.server; c = Copy('wxst', 'W7TST-1', {}, 'PBEACON delay=1 every=30 symbol="/-" lat=47.6 long=-122.6'); up = free(); dv = {'rain': 10, 'temp': 50.0}; w = lambda **b: c.api('/api/weather', b or None)
        class D(http.server.BaseHTTPRequestHandler):
            def log_message(self, *_): pass
            def do_GET(self):
                o = {'data': {'did': '001D0A700002', 'ts': 1, 'conditions': [{'lsid': 1, 'data_structure_type': 4, 'temp_in': 70}, {'lsid': 2, 'data_structure_type': 1, 'temp': dv['temp'], 'hum': 81.0, 'wind_speed_last': 9.0, 'wind_dir_last': 190, 'wind_speed_avg_last_1_min': 10.0, 'wind_dir_scalar_avg_last_1_min': 180, 'wind_speed_hi_last_2_min': 20.0, 'rain_size': 1, 'rainfall_daily': dv['rain'], 'solar_rad': 100, 'uv_index': 1.5}, {'lsid': 3, 'data_structure_type': 3, 'bar_absolute': 29.9}]}, 'error': None}
                b = json.dumps(o).encode(); self.send_response(200 if self.path == '/v1/current_conditions' else 404); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        hs = http.server.ThreadingHTTPServer(('127.0.0.1', 0), D); threading.Thread(target=hs.serve_forever, daemon=True).start()
        try:
            w(wxOn='true', wxKind='davis', wxAddr=f'127.0.0.1:{hs.server_address[1]}'); ob = lambda: w().get('obs') or {}; wait(lambda: ob(), lambda: str(w())); o = ob(); near = lambda a_, b_, t_=.05: abs(a_ - b_) < t_
            assert near(o['tempC'], 10) and o['rh'] == 81 and near(o['wind'], 4.47) and near(o['gust'], 8.94) and o['dir'] == 180 and near(o['stationMb'], 1012.5, .2) and near(o['solar'], 100) and w()['brand'] == 'Davis station' and 'Receiving from the Davis station' in w()['detail'], (o, w()['detail'])
            r0 = ob()['rainToday']; dv['rain'] = 15; wait(lambda: near(ob()['rainToday'] - r0, 1.27, .03), lambda: f"rain: {r0} {ob()['rainToday']}"); assert 't050' in (w().get('preview') or '') and w()['preview'].endswith('Davis'), w().get('preview')
            # Ecowitt posts a form
            send = lambda path, body=None: urllib.request.urlopen(urllib.request.Request(f'http://127.0.0.1:{up}{path}', body.encode() if body else None), timeout=10).read(); w(wxOn='true', wxKind='ecowitt', wxUpPort=str(up)); assert not ob(), 'the old station is still shown'
            E = lambda rain, n, t_='41.0': f'PASSKEY=ABC&stationtype=GW2000A_V3&dateutc=2027-01-01+18:00:00&tempinf=70&baromrelin=30.1&baromabsin=29.5&tempf={t_}&humidity=77&winddir=270&windspeedmph=4.47&windgustmph=11.2&solarradiation=0&uv=0&dailyrainin={rain}&lightning_num={n}&lightning=12&wh65batt=0'
            assert send('/data/report/', E(0.1, 3)) == b'OK'; wait(lambda: ob(), 'nothing from Ecowitt'); o = ob(); assert near(o['tempC'], 5) and near(o['wind'], 2) and near(o['stationMb'], 999, .3) and o['dir'] == 270, o; r0 = o['rainToday']; time.sleep(.6); send('/data/report/', E(0.2, 4)); wait(lambda: near(ob()['rainToday'] - r0, 2.54, .03), lambda: f"rain: {r0} {ob()}"); assert len(w().get('strikes') or []) == 1 and w()['strikes'][0][1] == 12, w().get('strikes')
            time.sleep(.6); send('/data/report/', E(0.0, 0)); time.sleep(.5); assert near(ob()['rainToday'] - r0, 2.54, .03), 'a new day took rain away'
            for bad in ('/data/report/?x=1', '/'):
                try: send(bad); raise AssertionError('taken: ' + bad)
                except urllib.error.HTTPError as e: assert e.code == 400
            # Ambient sends it in the address, with or without the ?
            w(wxOn='true', wxKind='ambient', wxUpPort=str(up)); send('/data/report/&stationtype=AMBWeatherV4&PASSKEY=00:11&dateutc=2027-01-01+18:00:00&tempf=59.0&humidity=60&windspeedmph=0.0&windgustmph=2.2&winddir=10&uv=2&solarradiation=250.5&dailyrainin=0.00&baromabsin=29.92'); wait(lambda: ob() and near(ob()['tempC'], 15), lambda: str(w()))
            p = c.page(browser); ev("()=>go('weather')", None, p); wait(lambda: 'Receiving from the Ambient station' in p.inner_text('#wxsState'), p.inner_text('#wxsState')); wait(lambda: p.input_value('#wxsKind') == 'ambient', 'the kind is not shown'); assert '59' in p.inner_text('#wxsCards') and '/data/report/?' in p.inner_text('#wxsHow') and str(up) in p.inner_text('#wxsHow'), (p.inner_text('#wxsHow'), p.inner_text('#wxsCards')[:80]); p.select_option('#wxsKind', 'davis'); assert p.is_visible('#wxsAddr') and not p.is_visible('#wxsPort'), 'davis fields'; p.select_option('#wxsKind', 'ecowitt'); assert p.is_visible('#wxsUp'), 'ecowitt fields'
            if os.environ.get('SHOT'): p.locator('#wxsSetPanel').scroll_into_view_if_needed(); p.screenshot(path=os.environ['SHOT'] + 'wxset.png')
            p.close()
        finally: hs.shutdown(); c.stop(); c.log.close()

    @check('My maps: one button gets a map, it stays up to date, and linked CommsUnits share it a piece at a time')
    def _():
        import base64, datetime, http.server; src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'tools', 'check_map_packs.py')).read().rsplit('main()', 1)[0]; day = lambda n: (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(days=n)).strftime('%Y%m%d'); have = {day(3)}; asked = []
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *_): pass
            def do_HEAD(self): asked.append(self.path); self.send_response(200 if self.path[1:9] in have else 404); self.send_header('Content-Length', '0'); self.end_headers()
            def do_GET(self):
                o = {'properties': {'county': 'x/zones/county/WAC035'}} if '/points/' in self.path else {'properties': {'name': 'Kitsap', 'state': 'WA'}, 'geometry': {'type': 'MultiPolygon', 'coordinates': [[[[-123.0, 47.4], [-122.45, 47.4], [-122.45, 47.94], [-123.0, 47.4]]]]}}
                b = json.dumps(o).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        hs = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=hs.serve_forever, daemon=True).start(); web = f'http://127.0.0.1:{hs.server_address[1]}'; port = {n: free() for n in 'mn'}; lid = {'m': '1' * 16, 'n': '2' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        folder = tempfile.mkdtemp(dir=work); py = os.path.join(folder, 'pmtiles.py'); tool = os.path.join(folder, 'pmtiles.bat' if os.name == 'nt' else 'pmtiles'); ran = os.path.join(folder, 'ran.txt')
        # stands in for the real pmtiles: says what it says, and makes a small map of the world that's different each day
        open(py, 'w').write(src + f"""
import time
a = sys.argv; open({ran!r}, 'a').write(' '.join(a[1:]) + '\\n')
if '--dry-run' not in a:
    for n in (5, 40, 80): print(f'\\rfetching chunks  {{n}}% |####      | (1/3 MB, 2 MB/s)', end='', file=sys.stderr, flush=True); time.sleep(.5)
    vector_pack(a[3]); open(a[3], 'ab').write(a[2][-16:].encode() * 150000)
print('Extract transferred 3.1 MB (overfetch 0.05) for an archive size of 3.0 MB')
"""); open(tool, 'w').write(f'@"{sys.executable}" "{py}" %*\n' if os.name == 'nt' else f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(tool, 0o755); runs = lambda: [l for l in open(ran).read().splitlines() if '--dry-run' not in l] if os.path.exists(ran) else []
        cfg = lambda x, y, **o: {'linkOn': 'true', 'linkId': lid[x], 'linkName': 'Unit ' + x, 'linkPort': str(port[x]), 'linkPeers': json.dumps([{'Id': lid[y], 'Call': 'W7TST-1', 'Name': 'Unit ' + y, 'Addr': '127.0.0.1', 'Port': port[y], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}]), 'testPmtiles': tool, 'testMapSource': web + '/', 'testNws': web, **o}
        bc = 'PBEACON delay=1 every=30 symbol="/-" lat=47.6 long=-122.6'; x, y = Copy('mpx', 'W7TST-1', cfg('m', 'n'), bc), Copy('mpy', 'W7TST-2', cfg('n', 'm', testMapNap='250'), bc); mm = lambda c, **b: c.api('/api/mymaps', b or None); conf = lambda c, **k: c.api('/api/mymaps', {'action': 'test', 'set': k})
        try:
            p = x.page(browser); ev("()=>MYM.open()", None, p); wait(lambda: p.is_visible('#mymGet'), 'no Get a map'); wait(lambda: 'Kitsap County' in p.inner_text('#mymAreas') and p.input_value('#mymName') == 'Kitsap County', p.inner_text('#mymAreas'), 20); wait(lambda: 'About 3 MB' in p.inner_text('#mymSize'), 'no size: ' + p.inner_text('#mymSize'), 20); wait(lambda: p.locator('#mymMap path.leaflet-interactive, #mymMap svg path').count() > 0, 'the area is not drawn')
            if os.environ.get('SHOT'): p.wait_for_timeout(800); p.locator('#packPanel').scroll_into_view_if_needed(); p.screenshot(path=os.environ['SHOT'] + 'getmap.png')
            p.click('#mymGet'); wait(lambda: '40%' in p.inner_text('#mymNow') or '80%' in p.inner_text('#mymNow'), 'no progress', 15); wait(lambda: mm(x)['mine'] and not mm(x)['now'], lambda: str(mm(x)), 30); m = mm(x)['mine'][0]; assert m['name'] == 'Kitsap County' and m['age'] == 3 and m['there'] and m['auto'] and m['offer'], m
            assert x.raw('/tile/0/0/0.png')[:4] == b'\x89PNG', 'the map is not used'; wait(lambda: 'New one in 27 days' in p.inner_text('#mymList'), p.inner_text('#mymList')); assert '-123.0100,47.3900,-122.4400,47.9500' in runs()[0]
            # the linked one is offered it, once, on the Map page
            py_ = y.page(browser); ev("()=>go('map')", None, py_); wait(lambda: "Unit m has a map you don't: Kitsap County" in py_.inner_text('#mymAsk'), 'no offer: ' + str(mm(y)), 60)
            if os.environ.get('SHOT'): py_.screenshot(path=os.environ['SHOT'] + 'offer.png')
            py_.click('[data-mym=notNow]'); wait(lambda: not py_.is_visible('#mymAsk'), 'still asking'); py_.reload(); ev("()=>{go('map')}", None, py_); py_.wait_for_timeout(3500); assert not py_.is_visible('#mymAsk'), 'asked twice'; ev("()=>MYM.open('mine')", None, py_); wait(lambda: 'Kitsap County' in py_.inner_text('#mymFar') and 'Unit m has it' in py_.inner_text('#mymFar'), 'it can\'t be found again')
            # stopped halfway, it goes on from there; the copy is the same map and nothing was downloaded for it
            n = len(runs()); py_.click('[data-mym=copy]'); wait(lambda: (mm(y)['now'] or {}).get('pct', 0) > 20, 'the copy does not start', 30); py_.click('#mymNow [data-mym=stop]'); wait(lambda: not mm(y)['now'], 'it did not stop'); assert not mm(y)['mine'] and mm(y)['far'][0]['part']; part = [f for f in os.listdir(os.path.join(y.dir, 'maps')) if f.startswith('copy-')]; size = os.path.getsize(os.path.join(y.dir, 'maps', part[0])); assert size > 100000
            wait(lambda: 'Go on with the copy' in py_.inner_text('#mymFar'), 'no way to go on', 30); py_.click('[data-mym=copy]'); wait(lambda: mm(y)['mine'] and not mm(y)['now'], lambda: str(mm(y)), 60); f = lambda c: [os.path.join(c.dir, 'maps', z) for z in os.listdir(os.path.join(c.dir, 'maps')) if z.endswith('.pmtiles')]; assert len(f(y)) == 1 and open(f(y)[0], 'rb').read() == open(f(x)[0], 'rb').read(); assert len(runs()) == n and mm(y)['mine'][0]['from'] == 'Unit m'
            if os.environ.get('SHOT'): py_.wait_for_timeout(500); py_.locator('#packPanel').scroll_into_view_if_needed(); py_.screenshot(path=os.environ['SHOT'] + 'mymaps.png')
            # a month on: nothing while the connection is metered; then one downloads the new one, and the other copies it
            have.add(day(0)); conf(x, testMetered='true', testMapDays='2'); conf(y, testMetered='true', testMapDays='2'); time.sleep(5); assert len(runs()) == n and mm(x)['mine'][0]['wait'] == 'metered'; ev('()=>MYM.load()', None, p); wait(lambda: 'Update waiting' in p.inner_text('#mymList'), 'it does not say why')
            conf(x, testMetered='false'); conf(y, testMetered='false'); wait(lambda: mm(x)['mine'][0]['age'] == 0 and mm(y)['mine'][0]['age'] == 0, lambda: str((mm(x), mm(y))), 90); assert len(runs()) == n + 1, runs(); assert len(f(x)) == len(f(y)) == 1, 'the old one is still there'
            # offers turned off: nothing is given; removed: the file is gone
            mm(y, action='remove', id=m['id']); assert not f(y); mm(x, action='options', offer=False); wait(lambda: not mm(y)['far'], 'still offered', 40)
            try: mm(y, action='copy', id=m['id']); time.sleep(1)
            except urllib.error.HTTPError: pass
            assert not mm(y)['mine']; p.close(); py_.close()
        finally:
            hs.shutdown()
            for c in (x, y): c.stop(); c.log.close()

    @check('Winlink page: Send as, how often and how mail goes out, and tactical addresses follow Winlink\'s rule')
    def _():
        a.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'tactical': ''}); opts = lambda: ev("()=>[...$('#wlAs').options].map(o=>o.text)"); redraw = lambda: ev("()=>{go('winlink');void WLM.status().then(()=>{WLM.st.pat=WLM.st.hasPassword=true;WLM.renderStat()})}"); redraw()
        wait(lambda: opts() == ['W7TST (your callsign)', 'No tactical addresses set up'], 'not explained'); a.api('/api/winlink', {'action': 'settings', 'tactical': 'KARS-EOC'}); redraw(); wait(lambda: opts() == ['W7TST (your callsign)', 'KARS-EOC (tactical address)'], f'{opts()}')
        ev("()=>{const e=$('#wlAs');e.value='KARS-EOC';e.dispatchEvent(new Event('change',{bubbles:true}))}"); wait(lambda: a.api('/api/winlink')['sendAs'] == 'KARS-EOC', 'Send as was not kept')
        # one list for the way out: asking before a radio is in it, and a gateway saved by an older version stays until another way is picked
        way = lambda: (lambda s: (s['via'], s['route']))(a.api('/api/winlink')); pick = lambda v: ev("v=>{const e=$('#wlVia');e.value=v;e.dispatchEvent(new Event('change',{bubbles:true}))}", v); ways = lambda: ev("()=>[...$('#wlVia').options].map(o=>o.value).slice(0,3)")
        assert ways()[:2] == ['auto', 'ask'] and 'fixed' not in ways(), ways(); pick('ask'); wait(lambda: way() == ('default', 'ask'), f'ask: {way()}'); wait(lambda: ev("()=>$('#wlVia').value") == 'ask', 'ask is not shown')
        a.api('/api/winlink', {'action': 'settings', 'route': 'fixed', 'fixedPath': 'telnet', 'fixedGw': 'K7KCR-10', 'fixedDial': ''}); redraw(); wait(lambda: ev("()=>[$('#wlVia').value,$('#wlVia').selectedOptions[0].text]") == ['fixed', 'Always K7KCR-10'], 'a saved gateway is gone')
        pick('auto'); wait(lambda: way() == ('auto', 'auto'), f'auto: {way()}'); wait(lambda: 'fixed' not in ways(), 'still in the list')
        ev("()=>WLM.goSettings()"); pa.wait_for_selector('#wsTac'); assert not ev("()=>!!($('#wsSendAs')||$('#wsAuto')||$('#wsRoute')||$('#wsFixedBox'))"), 'still in Configuration too'
        a.api('/api/winlink', {'action': 'settings', 'tactical': 'KITSAPCOUNTY-SHELTER2'})
        for bad in ('KAR5-EOC', 'AB', 'A' * 25):
            try: a.api('/api/winlink', {'action': 'settings', 'tactical': bad}); raise AssertionError(bad + ' was taken')
            except urllib.error.HTTPError: pass
        pa.fill('#wsTac', ''); pa.click('#wsSave'); pa.wait_for_timeout(600)     # nothing left unsaved for the next check
        a.api('/api/winlink', {'action': 'settings', 'call': '', 'tactical': ''})

    gwf = lambda d: (os.makedirs(os.path.join(d, 'winlink'), exist_ok=True), open(os.path.join(d, 'winlink', 'gateways.json'), 'w').write(json.dumps({'ts': int(time.time() * 1000), 'list': [{'call': c, 'grid': 'CN87', 'km': km, 'az': '10', 'modes': 'Packet 1200', 'dial': dial, 'freq': dial, 'qual': '80', 'url': 'ax25:///' + c, 'kind': 'packet'} for c, km, dial in (('W7NEAR-10', 5, '145.050 MHz'), ('W7FAR-10', 40, '145.630 MHz'), ('W7FAR-10', 40, '145.690 MHz'))]})))

    @check('Winlink gateways: a star puts one first in the list, on that frequency only')
    def _():
        gwf(a.dir)
        lst = lambda: [(x['call'], x['dial'], x['star']) for x in a.api('/api/winlink', {'action': 'mail', 'op': 'gateways', 'args': {}})['result']['list']]; assert lst() and not any(x[2] for x in lst()), lst()
        show = lambda: ev("()=>{go('winlink');WLM.st={...WLM.st,remote:false,via:'packet:t',paths:[{id:'packet:t',kind:'packet',name:'Test radio',ready:true}]};WLM.mode='gw';void WLM.gateways(false,true)}"); show(); rows = lambda: ev("()=>[...document.querySelectorAll('.wlgw tbody tr')].map(r=>[r.querySelector('.fs').textContent,r.children[1].querySelector('b').textContent,r.children[3].textContent.trim()])")
        wait(lambda: len(rows()) == 3, f'the list: {rows()}'); assert rows()[0][:2] == ['☆', 'W7NEAR-10'], rows()
        a.api('/api/winlink', {'action': 'settings', 'star': 'W7FAR-10', 'starKind': 'packet', 'starDial': '145.630 MHz', 'starOn': 'true'}); assert [x for x in lst() if x[2]] == [('W7FAR-10', '145.630 MHz', True)], lst()
        pa.wait_for_timeout(700); show(); wait(lambda: rows()[0][:2] == ['★', 'W7FAR-10'] and '145.63' in rows()[0][2] and [r[0] for r in rows()[1:]] == ['☆', '☆'], f'not first: {rows()}')
        a.api('/api/winlink', {'action': 'settings', 'star': 'W7FAR-10', 'starKind': 'packet', 'starDial': '145.630 MHz', 'starOn': 'false'}); assert not any(x[2] for x in lst()); ev("()=>{WLM.mode='';void WLM.status()}")
        ev("()=>WLM.goSettings()"); pa.wait_for_selector('#wsTac'); assert not ev("()=>!!$('#wsApproved')"), 'still typed in'
        a.api('/api/winlink', {'action': 'settings', 'approved': '145.050'}); ev("()=>WLM.settings()"); wait(lambda: pa.query_selector('#wsApprClr'), 'the older list is not mentioned'); ev("()=>$('#wsApprClr').click()"); wait(lambda: a.api('/api/winlink')['approved'] == '', 'not removed')
        os.remove(os.path.join(a.dir, 'winlink', 'gateways.json'))

    @check('the shared map: PIN, items and weather')
    def _():
        sh = a.api('/api/share', {'action': 'set', 'on': True, 'port': free()}); base = f"http://127.0.0.1:{sh['port']}"
        try: urllib.request.urlopen(base + '/items.json'); raise AssertionError('let in without the PIN')
        except urllib.error.HTTPError as e: assert e.code == 403
        for w, h in ((1200, 800), (390, 780)):
            s = browser.new_context(viewport={'width': w, 'height': h}).new_page(); s.on('pageerror', lambda e: page_errors.append(f'shared map: {e}')); s.goto(f"{base}/?pin={sh['pin']}"); s.wait_for_timeout(3000); assert 'UTC' in s.inner_text('#clock'), 'no clock on the shared map'
            s.click('#showBtn'); s.check('[data-opt=wxRadar]'); s.check('[data-opt=wxFlake]'); s.click('#showBtn'); s.wait_for_timeout(500); assert s.evaluate("()=>!!WXMAP.l.radar&&!!WXMAP.l.names&&!document.getElementById('wxKey').hidden")
            s.click('#showBtn'); s.uncheck('[data-opt=wxNames]'); assert s.evaluate('()=>!WXMAP.l.names&&!!WXMAP.l.radar'), 'town names stayed on'
            s.reload(); s.wait_for_timeout(2500); assert s.evaluate('()=>!WXMAP.l.names&&!!WXMAP.l.radar'), 'town names came back after a reload'
            assert s.evaluate(f"()=>!!ents['ship:{SHIP}']"), 'no ship on the shared map'; wheel_check(s, 'map')
            z = s.evaluate("()=>[...document.querySelectorAll('.leaflet-control-zoom a')].map(e=>getComputedStyle(e).backgroundColor)"); assert z == ['rgb(14, 26, 43)'] * 2, f'zoom buttons: {z}'
            if os.environ.get('SHOT'): s.mouse.move(5, h - 5); s.screenshot(path=f"{os.environ['SHOT']}share{w}.png")
            s.context.close()
        d = urllib.request.urlopen(f"{base}/wxr/1/14/2690/5720.png?pin={sh['pin']}").read(); assert px(d)[2] > 200, 'the Roku picture'

    @check('the Roku: the weather in lines under its clock, and every file of the channel')
    def _():
        import io, socket, zipfile
        u = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); u.bind(('127.0.0.1', 0)); port = u.getsockname()[1]; u.close()   # free for UDP, which is what the hub uses
        c = Copy('k', 'W7TST-6', {'wxOn': 'true', 'wxPort': str(port), 'units': 'mi'}); copies.append(c)
        sh = c.api('/api/share', {'action': 'set', 'on': True, 'port': free()}); wx = lambda: json.load(urllib.request.urlopen(f"http://127.0.0.1:{sh['port']}/items.json?pin={sh['pin']}"))['wx']
        assert wx()['lines'] == ['Weather: waiting for the Tempest'], wx()
        def send(**o): s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); s.sendto(json.dumps(o).encode(), ('127.0.0.1', port)); s.close()
        ob = lambda rain, wind, gust: send(serial_number='ST-1', type='obs_st', hub_sn='HB-1', obs=[[int(time.time()), 0, wind, gust, 225, 3, 1010.0, 7.8, 87, 0, 0, 0, rain, 0, 0, 0, 2.6, 1]])
        wait(lambda: ob(0, 3.6, 6.3) or len(wx()['lines']) == 2, 'no readings')   # a hub repeats itself: one UDP packet can be lost
        l = wx()['lines']; assert l[0] == '46°F · 87% humidity · Wind SW 8 mph, gusts 14' and l[1].startswith('Rain today 0.00 in · ') and 'inHg' in l[1], l
        send(type='evt_strike', hub_sn='HB-1', evt=[int(time.time()), 20, 3000]); ob(.2, 13, 20); wait(lambda: 'Lightning' in ' '.join(wx()['lines']), 'no lightning'); w = wx(); l = w['lines']
        assert all(len(x) <= 48 for x in l) and len(l) <= 4 and 'now' in ' '.join(l) and 'inHg' in ' '.join(l) and w['text'], l   # everything's there, nothing cut off
        z = zipfile.ZipFile(io.BytesIO(c.raw('/roku-channel.zip'))); names = z.namelist(); used = set(re.findall(r'pkg:/((?:images|sounds)/[\w.]+)', ''.join(z.read(n).decode() for n in names if n.endswith(('.xml', '.brs', 'manifest'))))); assert len(used) >= 6 and used <= set(names), used - set(names)
        c.proc.terminate(); c.proc.wait()

    @check('the Roku: its APRS icons are the ones the page draws')
    def _():
        import hashlib, zipfile
        root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src'); z = zipfile.ZipFile(os.path.join(root, 'icons.zip')); t = json.loads(z.read('ships.json'))
        with open(os.path.join(root, 'ui', '26b-aprs-icons.js'), 'rb') as f: assert t['drawn'] == hashlib.sha256(f.read().replace(b'\r\n', b'\n')).hexdigest(), 'run tools/make_icons.py: the APRS icons changed'
        sh = a.api('/api/share', {'action': 'set', 'on': True, 'port': free()}); assert urllib.request.urlopen(f"http://127.0.0.1:{sh['port']}/icon/sym-2f-3b.png?i=2&pin={sh['pin']}").read() == z.read('sym-2f-3b.png') and '/C' in t['aprsTurn']

    @check('the Roku: its ambient sound is one stream that goes on, with a horn and an airliner in it')
    def _():
        import struct
        sh = a.api('/api/share', {'action': 'set', 'on': True, 'port': free()}); url = f"http://127.0.0.1:{sh['port']}/ambient.mp3"
        try: urllib.request.urlopen(url); raise AssertionError('let in without the PIN')
        except urllib.error.HTTPError as e: assert e.code == 403
        def frames(d):
            n = i = 0
            while i + 4 <= len(d): assert d[i] == 0xFF and d[i + 1] == 0xFB and d[i + 2] >> 4 == 6, f'not an MP3 frame at {i}'; i += 144 * 80000 // 44100 + (d[i + 2] >> 1 & 1); n += 1
            return n
        t = time.time(); r = [urllib.request.urlopen(f"{url}?pin={sh['pin']}", timeout=20) for _ in range(2)]; assert r[0].headers['Content-Type'] == 'audio/mpeg' and not r[0].headers['Content-Length']
        assert frames(r[1].read(190000)) > 700 and time.time() - t < 10, 'slow to start'     # about 20 seconds of sound, at once
        r[1].close(); d = r[0].read(300000); assert frames(d) > 1100 and time.time() - t > 6, 'sent faster than it plays'; r[0].close()
        assert urllib.request.urlopen(f"http://127.0.0.1:{sh['port']}/items.json?pin={sh['pin']}").status == 200
        b = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'ambient.bin'), 'rb').read(); p = 8; kinds = []
        for _ in range(struct.unpack_from('<i', b, 4)[0]): k, at, n = struct.unpack_from('<iii', b, p); size = sum(struct.unpack_from(f'<{n}H', b, p + 12)); p += 12 + 2 * n; assert frames(b[p:p + size]) == n and 0 <= at < 2297; p += size; kinds.append(k)
        assert p == len(b) and kinds[0] == 0 and kinds.count(1) > 2 and kinds.count(2) > 2, kinds

    @check('a new callsign and place under Station reach the internet beacon and the weather station')
    def _():
        srv = socket.socket(); srv.bind(('127.0.0.1', 0)); srv.listen(5); got = []
        def serve():
            while True:
                try: s = srv.accept()[0]
                except OSError: return
                try:
                    f = s.makefile('rwb')
                    for l in f:
                        l = l.decode('utf-8', 'replace').strip(); got.append(l)
                        if l.startswith('user '): f.write(f'# logresp {l.split()[1]} verified, server TEST\r\n'.encode()); f.flush()
                except OSError: pass
        threading.Thread(target=serve, daemon=True).start()
        old = {'every': 30, 'mode': '30', 'call': 'VE7TST-2', 'lat': 47.5, 'lon': -122.7, 'sym': '/z', 'comment': 'OLD'}     # saved before the station changed
        c = Copy('c', 'VE7TST-4', {'isBeacon': json.dumps(old), 'isTx': 'true', 'isPass': '12345', 'aprsis': 'true', 'aprsisServer': f'127.0.0.1:{srv.getsockname()[1]}', 'aprsisFilter': 'VE7TST-4|47.626|-122.62|50', 'wxOn': 'true'},
                 'PBEACON delay=1 every=20 symbol="/O" lat=47.62597 long=-122.61966 comment="NEW" via=WIDE1-1')
        copies.append(c); c.got = got; near = lambda p: abs(float(p['lat']) - 47.62597) < 1e-4 and abs(float(p['lon']) + 122.61966) < 1e-4
        assert near(c.api('/api/stationpos')), c.api('/api/stationpos')
        w = c.api('/api/weather'); assert near(w['pos']), w['pos']
        wait(lambda: c.api('/api/istx')['verified'], 'the pretend APRS-IS did not log in', 30); c.api('/api/istx', {'beaconNow': True})
        line = wait(lambda: [l for l in got if '>APDW18' in l], 'no beacon')[0]
        assert line.startswith('VE7TST-4>') and '4737.56N/12237.18WO' in line and line.endswith('NEW'), line

    @check('the clock set back an hour: a transmit tone still stops, and an object still goes out', needs='a new callsign and place under Station reach the internet beacon and the weather station')
    def _():
        c = copies[-1]; skew = lambda ms: c.api('/api/gpsfeed', {'action': 'fakeSkew', 'ms': ms}); n = lambda: len([l for l in c.got if ';CLKTST   *' in l])
        try:
            c.api('/api/objects', {'name': 'CLKTST', 'oldName': '', 'lat': 47.6, 'lon': -122.6, 'sym': '/h', 'comment': 'x', 'every': 1, 'path': '', 'via': 'is', 'from': 'VE7TST-4'})
            wait(lambda: n() == 1, 'the object did not go out at all', 45); assert c.api('/api/tone', {'action': 'start', 'id': '', 'adevOut': 'x', 'ptt': 'vox'})['on']; time.sleep(3)
            skew(-3600000); t = c.api('/api/tone', {'action': 'state'}); assert t['on'] and t['left'] <= 10, t
            time.sleep(10); t = c.api('/api/tone', {'action': 'state'}); assert not t['on'], f'the tone is still on: {t}'
            time.sleep(23); assert n() == 1, 'it went out early'; skew(-3600000 + 110000)     # its timer has looked once by now; two minutes after the first time, it's due again
            wait(lambda: n() >= 2, 'the object stopped going out', 45)
        finally: c.api('/api/objects', {'delete': 'CLKTST'}); skew(0)

    @check('APRS symbols: our drawings, with the standard one on the card and in setup')
    def _():
        ev("()=>go('map')"); pa.wait_for_timeout(300)
        std = ev("()=>['/',BSL].flatMap(t=>Object.keys(SYMNAMES[t]).filter(c=>!/<svg/.test(symArt(t,c,24))).map(c=>t+c))")
        assert sorted(std) == sorted(['/+', '/,', '/M', '/Z', '/x', '\\,', '\\K', '\\l']), std
        card = "(s,x)=>{const d=document.createElement('div');d.innerHTML=MAP.popup({key:'t',label:'T',obj:true,by:'W7TST-1',lat:47.6,lon:-122.6,symT:s[0],symC:s[1],last:Date.now(),track:[],rf:true});return [!!d.querySelector('.pp-i svg'),d.querySelector('.pp-sym .sym').style.background.includes('sym'+(s[0]==='/'?0:1)+'.png'),d.querySelector('.pp-sym').textContent.trim()]}"
        for s, t in (('/z', 'Shelter (/z)'), ('/#', 'Digipeater (/#)'), ('/_', 'Weather station (/_)'), ('/o', 'Emergency operations center (/o)'), ('E0', 'Circle (\\0, overlay E)'), ('/P', 'Police (/P)')):
            assert ev(card, s) == [True, True, 'APRS symbol: ' + t], (s, ev(card, s))
        pic = "e=>customSym(Object.assign({key:'t',label:'T',lat:47.6,lon:-122.6},e),24)"
        assert 'rotate(90 ' in ev(pic, {'symT': '/', 'symC': 'V', 'speed': 20, 'course': 90}), 'an ATV does not turn to its course'
        assert 'rotate(' not in ev(pic, {'symT': '/', 'symC': 'z', 'speed': 20, 'course': 90}), 'a shelter turns'
        assert '>7</text>' in ev(pic, {'symT': '7', 'symC': 's'}), 'a boat lost its overlay'
        assert '><<' not in ev(pic, {'symT': '<', 'symC': '0'}), 'the overlay character is not escaped'
        lit = ev("()=>{const f=window.isNight,o=[];for(const n of [true,false]){window.isNight=()=>n;o.push(customSym({key:'t',label:'T',lat:47.6,lon:-122.6,symT:'/',symC:'h'},24).includes('apnight'))}window.isNight=f;return o}")
        assert lit == [True, False], lit
        for find, grid, name in (("()=>{SD.open('/z')}", '#sdGrid', '#sdName'), ("()=>{OBJ.open(null,47.6,-122.6);OBJ.setSym('/z')}", '#oSymGrid', '#oSymName')):
            ev(find); pa.wait_for_timeout(300); prev = grid.replace('Grid', 'Prev')
            assert ev("s=>[...document.querySelectorAll(s+'>div')].map(d=>d.textContent)", prev) == ['On your CommsUnit map', 'Standard APRS symbol']
            assert ev("s=>[...document.querySelectorAll(s+' button')].every(b=>b.children.length===2)", grid), 'a box without both pictures'
            pa.click(grid + ' button[title^="Hospital"]'); assert 'Hospital' in pa.inner_text(name)
            ev("()=>{SD.close(null);OBJ.close()}")

    @check('map buttons: one look, and Tools holds the rest')
    def _():
        ev("()=>go('map')"); pa.wait_for_selector('#mapAddrCtl', state='attached'); pa.wait_for_timeout(500)
        assert not pa.is_visible('#mapGeoCtl'), 'Tools starts open'
        look = "s=>{const e=document.querySelector(s),c=getComputedStyle(e);return [c.backgroundColor,c.color,c.borderTopColor,c.fontFamily,c.fontSize,c.fontWeight,c.borderRadius,Math.round(e.getBoundingClientRect().height)].join('|')}"
        want = ev(look, '#mapDrawBtn'); assert ev(look, '#mapToolsBtn') == want, (ev(look, '#mapToolsBtn'), want)
        pa.click('#mapToolsBtn'); assert ev("()=>[...document.querySelectorAll('#mapTools button')].map(b=>b.textContent)") == ['Geofences', 'List', 'Weather', 'Address', 'Emergencies', 'Events', 'Earthquakes']
        assert ev(look, '#mapAddrCtl') == want
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + '5.png')
        for b in ('#mapListCtl', '#mapAddrCtl'):
            if not pa.is_visible(b): pa.click('#mapToolsBtn')
            pa.click(b); assert not pa.is_visible(b), 'Tools stayed open'
        pa.click('#mapToolsBtn'); pa.click('#mapGeoCtl'); assert pa.is_visible('#geoDlg'); pa.keyboard.press('Escape'); ev("()=>document.querySelector('#geoDlg').classList.remove('show')")
        pa.click('#mapToolsBtn'); ev("()=>MAP.map.fire('click',{latlng:MAP.map.getCenter()})"); assert not pa.is_visible('#mapGeoCtl'), 'a click on the map left Tools open'
        ev("()=>{ADDR.show(false);MLIST.show(false)}")
        if os.environ.get('SHOT'): pa.wait_for_timeout(300); pa.screenshot(path=os.environ['SHOT'] + '4.png')

    @check('the clock on the full map, and the row along the bottom')
    def _():
        ev("()=>{go('map');WXS.d={on:true,obs:{at:Date.now(),tempC:5,wind:1,dir:200,rainToday:0,rainMin:0},pos:null};WXS.badge()}"); pa.wait_for_timeout(1300)
        assert pa.is_visible('#chipClock') and not pa.is_visible('#mapClock'), 'two clocks'
        rain = "([d,m])=>{WXS.d={on:true,obs:{at:Date.now(),tempC:5,wind:1,dir:200,rainToday:0,rainMin:0},pos:null};WXS.d.obs.rainToday=d;WXS.d.obs.rainMin=m;WXS.badge();return !!$('.wxbadge .wxr')}"
        assert [ev(rain, x) for x in ([0, 0], [8.4, 0], [0, .02])] == [False, True, True], 'rain on a dry day, or none on a wet one'
        apart = "()=>{const r=['.wxbadge','#mapFav','.wxkey'].map(s=>document.querySelector('#mapBox '+s)).filter(e=>e&&e.offsetHeight).map(e=>e.getBoundingClientRect()),b=$('#mapBox').getBoundingClientRect();return r.every((x,i)=>x.bottom<=Math.min(b.bottom,innerHeight)+1&&r.every((y,j)=>i===j||x.right<=y.left||y.right<=x.left||x.bottom<=y.top||y.bottom<=x.top))}"
        for w in (1366, 1000, 640, 390):
            pa.set_viewport_size({'width': w, 'height': 768}); pa.wait_for_timeout(1300); assert ev(apart), f'{w} px: the bottom row overlaps or is off the screen'
        pa.set_viewport_size({'width': 1366, 'height': 768})
        ev("()=>FULLWIN.set(true)"); pa.wait_for_timeout(300); assert pa.is_visible('#mapClock'), 'no clock on the full map'
        assert ev("()=>getComputedStyle($('#mapClock .utc')).color") == 'rgb(255, 255, 255)', 'UTC is not white'
        pa.click('#mapClock'); assert pa.is_visible('#clockMenu'); pa.keyboard.press('Escape'); assert not pa.is_visible('#clockMenu') and ev('()=>FULLWIN.on'), 'Esc closed more than the menu'
        ev("()=>FULLWIN.set(false)"); ev("()=>$('#mapBox').requestFullscreen()"); pa.wait_for_timeout(700); pa.click('#mapClock'); assert pa.is_visible('#clockMenu') and ev("()=>$('#mapBox').contains($('#clockMenu'))"), 'the menu is behind the full screen'
        ev('()=>document.exitFullscreen()'); pa.wait_for_timeout(700); assert not pa.is_visible('#clockMenu') and not pa.is_visible('#mapClock')

    @check('the color key is a switch like the others')
    def _():
        ev("()=>{go('map');MESH.onLine('W7WX>APRS:_12241200c180s005g010t045r000p000P000h80b10150',Date.now(),'','rf','');const i=$('#mapWx');if(!i.checked)i.click();const d=$('#mapDark');window.__dark=d.checked;if(d.checked)d.click();localStorage.setItem('dws.key','0');WXKEY.update()}"); pa.wait_for_timeout(600)
        look = lambda s: ev("s=>{const e=$(s),c=getComputedStyle(e),d=getComputedStyle(e,'::before'),r=e.getBoundingClientRect();return [c.color,c.borderColor,c.backgroundColor,c.font,c.padding,c.borderRadius,d.backgroundColor,d.borderColor,d.width,Math.round(r.height),Math.round(r.bottom)]}", s)
        fav = lambda on: look(f'#mapFav [aria-pressed={on}]')
        where = "()=>{const r=$('.wxkey .kh').getBoundingClientRect();return [Math.round(r.right),Math.round(r.bottom)]}"; at = ev(where)
        assert not pa.is_visible('.wxkey .kbox') and look('.wxkey .kh') == fav('false'), (look('.wxkey .kh'), fav('false'))
        pa.click('.wxkey .kh'); pa.wait_for_timeout(300); assert pa.is_visible('.wxkey .kbox') and look('.wxkey .kh') == fav('true') and ev(where) == at, (look('.wxkey .kh'), fav('true'))
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'key2.png')
        pa.click('.wxkey .kh'); assert not pa.is_visible('.wxkey .kbox')
        ev("()=>{if(window.__dark)$('#mapDark').click()}")
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'key1.png')

    @check('My station off hides your own beacon too')
    def _():
        ev("()=>{go('map');MESH.onLine('W7TST-1>APDW18:!4736.00N/12236.00W-Test',Date.now(),'','rf','');MESH.onLine('W7TST-9>APDW18:!4737.00N/12236.00W-Other',Date.now(),'','rf','')}"); pa.wait_for_timeout(500)
        on = lambda c: ev("c=>!!MAP.ents[c]&&MAP.visible(MAP.ents[c])", c)
        assert on('W7TST-1') and on('W7TST-9'), 'not heard'
        flip = "v=>{const i=$('#mapMe');i.checked=v;i.dispatchEvent(new Event('change'))}"
        ev(flip, False); pa.wait_for_timeout(300); assert not on('W7TST-1') and on('W7TST-9') and not ev("()=>!!MAP.me"), 'still there'
        ev(flip, True); assert on('W7TST-1') and ev("()=>!!MAP.me||MY.lat==null")

    @check('Save turns purple while there are changes')
    def _():
        c = lambda s: ev("s=>getComputedStyle($(s)).backgroundColor", s)
        ev(f"()=>SHNAME.open('{SHIP}')"); pa.wait_for_selector('#shnDlg[open]'); pa.wait_for_timeout(400); assert c('#shnSave') != 'rgb(176, 38, 255)'
        pa.click('#shnName'); pa.keyboard.type('Z'); pa.wait_for_timeout(300); assert c('#shnSave') == 'rgb(176, 38, 255)', c('#shnSave'); pa.click('#shnNo')
        ev(f"()=>SHNAME.open('{SHIP}')"); pa.wait_for_timeout(500); assert c('#shnSave') != 'rgb(176, 38, 255)', 'still purple after Cancel'; pa.click('#shnNo')
        ev("()=>go('setup')"); wait(lambda: ev('()=>CF.loaded'), 'no configuration'); ev("()=>{CF.text+='\\n# test';cfDirty()}"); pa.wait_for_timeout(300); assert c('#cfSave') == 'rgb(176, 38, 255)', c('#cfSave')
        ev("()=>{CF.text=CF.saved;cfDirty()}"); pa.wait_for_timeout(300); assert c('#cfSave') != 'rgb(176, 38, 255)'

    @check('Winlink: Delete on a message, Undo, and delete for good')
    def _():
        box = lambda b: os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', b)
        def put(b, mid):
            os.makedirs(box(b), exist_ok=True)
            with open(os.path.join(box(b), mid + '.b2f'), 'wb') as f: f.write(f'Mid: {mid}\r\nBody: 5\r\nDate: 2026/12/24 18:00\r\nFrom: K7ABC\r\nTo: W7TST\r\nSubject: Test {mid}\r\n\r\nHello\r\n'.encode())
        at = lambda b, mid: os.path.exists(os.path.join(box(b), mid + '.b2f'))
        put('in', 'TESTMSG00001'); put('sent', 'TESTMSG00002')
        def show(b, mid):
            ev("b=>{go('winlink');return WLM.showList(b)}", b); pa.click(f'[data-wlmid={mid}]'); pa.wait_for_selector('#wlActs button')
        show('in', 'TESTMSG00001')
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'wl1.png')
        pa.click('#wlActs [data-wla=trash]'); pa.wait_for_selector('[data-wlundo]')
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'wl2.png')
        assert at('archive', 'TESTMSG00001') and not at('in', 'TESTMSG00001'), 'not in the Archive'
        pa.click('[data-wlundo]'); wait(lambda: at('in', 'TESTMSG00001') and not at('archive', 'TESTMSG00001'), 'Undo did not put it back')
        show('sent', 'TESTMSG00002'); pa.click('#wlActs [data-wla=trash]'); wait(lambda: at('archive', 'TESTMSG00002') and not at('sent', 'TESTMSG00002'), 'a sent message stayed')
        show('archive', 'TESTMSG00002'); assert not pa.query_selector('#wlActs [data-wla=trash]')
        ev("()=>{window.__yes=ASK.yes;ASK.yes=async()=>true}"); pa.click('#wlActs [data-wla=delete]'); wait(lambda: not at('archive', 'TESTMSG00002'), 'not deleted for good'); ev("()=>{ASK.yes=window.__yes}")

    @check('new forms: net log, EMD-078, hazmat and Coast Guard forms save, print and send')
    def _():
        ev("()=>{const p=FORMS.printWin;FORMS.printWin=(t,g)=>{window.__print=g.join('')};go('forms')}")
        opts = ev("()=>[...document.querySelectorAll('#wfList [data-start^=\"i:\"]')].map(o=>o.textContent)"); assert opts[0].startswith('ICS 201') and any(o.startswith('ICS 208 HM') for o in opts) and any(o.startswith('EMD-078') for o in opts), opts
        assert ev("()=>FORMORDER().every(o=>o.length<=6)"), 'the host takes 6 letters'
        for t in ('208HM', '230CG', '233CG', 'NETLOG', 'EMD078'):
            ev('t=>FORMS.newForm(t)', t); pa.fill('#fmPane [data-k="1"]', 'KARS Net'); ev('()=>FORMS.save(false)'); wait(lambda: ev('t=>FORMS.list.some(f=>f.type===t&&f.dir==="draft")', t), t + ' was not saved')
            ev('()=>FORMS.print()'); h = ev('()=>window.__print'); assert 'KARS Net' in h and 'undefined' not in h, t
            txt = ev('t=>FORMS.text(t,FORMS.collect())', t); assert 'KARS Net' in txt and 'undefined' not in txt, txt
        assert 'Unified Command Objectives Meeting' in ev("()=>FORMS.text('230CG',FORMS.list.find(f=>f.type==='230CG').data)")
        ev("()=>FORMS.newForm('NETLOG')"); pa.fill('#fmPane [data-tk="5"][data-r="0"][data-c="0"]', 'W7ABC'); pa.click('#fmPane [data-tk="5"][data-r="0"][data-c="2"]')
        assert re.match(r'\d\d:\d\d$', pa.input_value('#fmPane [data-tk="5"][data-r="0"][data-c="2"]')), 'a click did not fill in the time'
        pa.click('#fmPane [data-addnow="5"]'); r = ev('()=>FORMS.collect()["5"][1]'); assert r[0] == '' and re.match(r'\d\d:\d\d$', r[2]), r

    @check('ICS forms: every time is 24-hour')
    def _():
        ev("()=>{const p=FORMS.printWin;FORMS.printWin=(t,g)=>{window.__print=g.join('')};go('forms');FORMS.newForm('NETLOG')}"); assert not pa.query_selector('#fmPane input[type=time]'), 'a time box follows Windows'
        def typed(q, v): pa.fill(q, v); pa.press(q, 'Tab'); return pa.input_value(q)
        for v, want in (('1930', '19:30'), ('930', '09:30'), ('7:30 pm', '19:30'), ('12:05 AM', '00:05'), ('12 pm', '12:00'), ('7p', '19:00'), ('0000', '00:00'), ('23:59', '23:59'), ('2560', '2560')): assert typed('#fmPane [data-k="2tt"]', v) == want, (v, pa.input_value('#fmPane [data-k="2tt"]'))
        assert typed('#fmPane [data-tk="5"][data-r="0"][data-c="2"]', '745 pm') == '19:45' and typed('#fmPane [data-tk="5"][data-r="0"][data-c="4"]', '1930 units') == '1930 units'; typed('#fmPane [data-k="2tt"]', '9:15 pm')
        ev('()=>FORMS.print()'); h = ev('()=>window.__print'); assert '21:15' in h and '19:45' in h and not re.search(r'\d [AP]M\b', h), 'a 12-hour time in print'
        ev("()=>FORMS.newForm('213')"); assert re.match(r'\d\d:\d\d$', pa.input_value('#fmPane [data-k="6"]'))
        ev("()=>FORMS.newForm('214')"); assert typed('#fmPane [data-k="8dt"]', '2026-12-26 1:05 PM') == '2026-12-26 13:05' and typed('#fmPane [data-k="8dt"]', '2026-12-26 1305') == '2026-12-26 13:05' and typed('#fmPane [data-k="8dt"]', '20261226133150') == '2026-12-26 13:31'
        assert ev("()=>FORMS.when(new Date(2026,0,2,0,7).getTime())").endswith('00:07') and ev("()=>FORMS.when(new Date(2026,0,2,15,7).getTime())").endswith('15:07'); ev("()=>{FORMS.cur=null;FORMS.pane()}")

    @check('forms are grouped by incident, and a mission number follows the name')
    def _():
        ev("()=>{go('forms');INC.cur=INC.learn('Windstorm').name;FORMS.newForm('213')}"); assert pa.input_value('#fmPane [data-k="1"]') == 'Windstorm'
        pa.fill('#fmPane [data-k="7"]', 'Trees down'); ev('()=>FORMS.save(false)'); wait(lambda: ev("()=>FORMS.list.some(f=>f.type==='213'&&INC.of(f)==='Windstorm')"), 'not saved'); early = ev("()=>FORMS.cur.id")
        ev("()=>{window.__txt=ASK.text;ASK.text=async()=>'26-1234'}"); pa.click('#fmMsn'); wait(lambda: pa.input_value('#fmPane [data-k="1"]') == 'Windstorm, Mission 26-1234', 'the open draft did not get the number')
        ev("()=>{ASK.text=window.__txt;return FORMS.save(false)}"); wait(lambda: ev("i=>FORMS.list.find(f=>f.id===i).data['1']", early) == 'Windstorm, Mission 26-1234', 'not saved with the number')
        ev("()=>FORMS.newForm('EMD078')"); assert (pa.input_value('#fmPane [data-k="1"]'), pa.input_value('#fmPane [data-k="msn"]')) == ('Windstorm', '26-1234'); ev('()=>FORMS.save(false)'); wait(lambda: ev("()=>FORMS.list.filter(f=>INC.of(f)==='Windstorm').length") == 2, 'EMD-078 not in the incident')
        for n, want in (('26-1299', '26-1299'), ('', '')):     # corrected, then taken off: old forms don't bring it back
            ev("()=>FORMS.open(FORMS.list.find(f=>f.type==='EMD078'&&INC.of(f)==='Windstorm').id)"); ev("n=>{window.__txt=ASK.text;ASK.text=async()=>n}", n); pa.click('#fmMsn'); wait(lambda: pa.input_value('#fmPane [data-k="msn"]') == want, 'EMD-078 kept the old number'); ev("()=>{ASK.text=window.__txt;return FORMS.load()}")
            assert ev("()=>INC.full('Windstorm, Mission 26-1234')") == 'Windstorm' + (', Mission ' + want if want else ''), n
        ev("()=>{INC.get('Windstorm').mission='26-1234';INC.keep();FORMS.render()}")
        ev("()=>FORMS.newForm('225')"); assert pa.input_value('#fmPane [data-k="1"]') == '' and pa.input_value('#fmPane [data-k="2"]').startswith('Windstorm'), 'the incident went in as a person'
        pa.click('[data-fbox=all]'); g = ev("()=>[...document.querySelectorAll('#fmList summary')].map(x=>x.textContent)"); assert g[0] == 'Windstorm, Mission 26-1234 2' and len(g) >= 1, g
        assert ev("()=>['Flood, Mission 25-T-0042','Flood Mission # 25-t-0042','Flood','Mission Bay fire','Exercise 2026'].map(x=>{const p=INC.parse(x);return p.name+'|'+p.mission}).join()") == 'Flood|25-T-0042,Flood|25-T-0042,Flood|,Mission Bay fire|,Exercise 2026|'
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'inc.png')

    @check('forms: sent by Winlink once, with its state on the form, and back to a draft when taken back')
    def _():
        ev("()=>{go('forms');INC.cur='';FORMS.newForm('205')}"); n = ev('()=>FORMS.list.length'); pa.fill('#fmPane [data-k="1"]', 'Winlink Test'); pa.fill('#fmPane [data-tk="4"][data-r="0"][data-c="3"]', 'Repeater 1'); ev('()=>FORMS.save(false)'); wait(lambda: ev('()=>FORMS.list.length') == n + 1, 'not saved')
        fid = ev('()=>FORMS.cur.id'); assert pa.query_selector(f'[data-fdel="{fid}"]'), 'no Delete on the draft'
        pa.click('#fmPane [data-now]'); pa.select_option('#fmTo', 'wl:'); pa.fill('#fmWlTo', 'K7ABC'); assert 'opens this one as a form' in pa.inner_text('#fmWlNote'); pa.click('#fmSend'); pa.wait_for_selector('#fmPane .fwl')
        g = ev('i=>FORMS.list.find(f=>f.id===i)', fid); assert (g['dir'], g['wlBox'], g['toName']) == ('out', 'out', 'K7ABC') and ev('()=>FORMS.list.length') == n + 1, 'a second copy was made'
        p = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'out', g['wlMid'] + '.b2f'); m = open(p, 'rb').read().decode('latin1'); assert re.search(r'Subject: ICS 205: Winlink Test, \d{4}-\d\d-\d\d \d\d:\d\d\r', m) and 'RMS_Express_Form_' in m and '.json' not in m and 'Repeater 1' in m, m[:900]
        ev("()=>{window.__si=WLM.sessInfo;WLM.sessInfo=()=>({err:'Winlink said the password is wrong.'});WLM.st.busy=false;WLM.st.remote=false;WLM.st.lastRun=Date.now()+1000;FORMS.wlRedraw()}"); assert pa.query_selector('[data-wlpw]') and pa.inner_text('[data-wlnow]') == 'Try again', pa.inner_text('#fmPane .fwl')
        if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + 'wlsent.png')
        ev('()=>{WLM.sessInfo=window.__si}'); pa.click('[data-wlback2]'); wait(lambda: ev('i=>FORMS.list.find(f=>f.id===i).dir', fid) == 'draft', 'not a draft again'); assert not os.path.exists(p)
        wait(lambda: pa.query_selector('#fmSend'), 'the draft did not open'); pa.select_option('#fmTo', 'wl:'); pa.fill('#fmWlTo', 'K7ABC'); pa.click('#fmSend'); wait(lambda: ev('i=>FORMS.list.find(f=>f.id===i).wlBox', fid) == 'out', 'not sent again'); g = ev('i=>FORMS.list.find(f=>f.id===i)', fid)
        p = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'out', g['wlMid'] + '.b2f'); sent = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'sent'); os.makedirs(sent, exist_ok=True); sent = os.path.join(sent, os.path.basename(p)); os.replace(p, sent); ev('()=>FORMS.wlCheck()'); wait(lambda: ev('i=>FORMS.list.find(f=>f.id===i).wlBox', fid) == 'sent', 'still says Outbox'); assert 'Sent by Winlink' in pa.inner_text('#fmPane .fwl')
        # what K7ABC would get, read on our own page; the same mail twice makes one form
        raw = open(sent, 'rb').read().replace(g['wlMid'].encode(), b'FORMINTEST01').replace(b'From: W7TST', b'From: K7ABC'); box = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'in'); os.makedirs(box, exist_ok=True)
        with open(os.path.join(box, 'FORMINTEST01.b2f'), 'wb') as f: f.write(raw)
        for _ in range(2):
            ev("()=>{go('winlink');return WLM.showList('in')}"); pa.click('[data-wlmid=FORMINTEST01]'); pa.click('[data-wlview]'); wait(lambda: ev("()=>!!FORMS.cur&&FORMS.cur.dir==='in'&&FORMS.cur.type==='205'"), 'not opened on our form')
        r = ev("()=>FORMS.list.filter(f=>f.wlMid==='FORMINTEST01')"); assert len(r) == 1 and r[0]['data']['4'][0][3] == 'Repeater 1' and r[0]['fromName'] == 'K7ABC', r
        # an ICS 213 from Winlink Express's own attachment, answered by Winlink, and the answer read at the other end
        x = ev("()=>FORMS.wlMessage('213',{'1':'Winlink Test','2':'EOC','3':'Shelter','4':'Cots','5':'2026-12-26','6':'14:00','7':'Send 20 cots'})")['files'][0]; import base64; b = base64.b64decode(x['b64'])
        def mail(mid, name, b):
            with open(os.path.join(box, mid + '.b2f'), 'wb') as f: f.write(f"Mid: {mid}\r\nBody: 5\r\nDate: 2026/12/26 18:00\r\nFrom: K7ABC\r\nTo: W7TST\r\nSubject: Cots\r\nFile: {len(b)} {name}\r\n\r\nHello\r\n".encode() + b + b'\r\n')
            ev("()=>{go('winlink');return WLM.showList('in')}"); pa.click(f'[data-wlmid={mid}]'); pa.click('[data-wlview]'); wait(lambda: ev("m=>!!FORMS.cur&&FORMS.cur.wlMid===m", mid), 'not opened')
        mail('FORMINTEST02', x['name'], b); assert ev("()=>FORMS.cur.data['7']") == 'Send 20 cots'; pa.fill('#fmPane [id^=rp_][data-k="9"]', 'On the way'); ev('()=>FORMS.reply()'); out = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'out')
        wait(lambda: any(b'On the way' in open(os.path.join(out, n), 'rb').read() for n in os.listdir(out)), 'no reply in the Outbox'); o = next(d for d in (open(os.path.join(out, n), 'rb').read() for n in os.listdir(out)) if b'On the way' in d); assert b'Subject: Re: ICS 213' in o and b'RMS_Express_Form_ICS213_SendReply_Viewer.xml' in o, o[:600]
        y = o[o.index(b'<?xml'):o.rindex(b'>') + 1]; mail('FORMINTEST03', 'RMS_Express_Form_ICS213_SendReply_Viewer.xml', y); r = ev('()=>FORMS.cur'); assert r['type'] == '213' and 'On the way' in json.dumps(r['reply']) and 'On the way' in pa.inner_text('#fmPane') + ev("()=>[...document.querySelectorAll('#fmPane input,#fmPane textarea')].map(x=>x.value).join()"), r
        ev("()=>{go('forms');FORMS.newForm('218')}"); assert ev("()=>!WLX.has('218')"); d = ev("()=>FORMS.wlMessage('218',{'1':'x'})"); assert [x['name'] for x in d['files']] == ['CommsUnit-ICS218.json']; ev('()=>FORMS.blank()')

    @check('forms: one operational period for the incident, on new forms and drafts, never on sent ones or a net log')
    def _():
        ev("()=>{go('forms');INC.cur=INC.learn('Period Test').name;FORMS.newForm('202')}"); ev('()=>FORMS.save(false)'); wait(lambda: ev("()=>INC.forms('Period Test').length") == 1, 'not saved'); fid = ev('()=>FORMS.cur.id')
        pa.click('#fmPer'); pa.fill('#fpDf', '2026-12-26'); pa.fill('#fpTf', '0600'); pa.fill('#fpDt', '2026-12-26'); pa.fill('#fpTt', '1800'); pa.click('#fpSave'); assert pa.input_value('#fmPane [data-k="2tf"]') == '06:00' and pa.input_value('#fmPane [data-k="2tt"]') == '18:00'
        for t, k, v in (('205', '3tt', '18:00'), ('309', '2t', '2026-12-26 18:00'), ('208HM', '3', '2026-12-26 06:00 to 2026-12-26 18:00'), ('215', '4f', '2026-12-26 06:00')): ev('t=>FORMS.newForm(t)', t); assert ev('()=>FORMS.collect()')[k] == v, (t, ev('()=>FORMS.collect()')[k])
        ev("()=>FORMS.newForm('NETLOG')"); assert ev('()=>FORMS.collect()').get('2tt', '') != '18:00', 'the net log took the period'
        wait(lambda: any(f['id'] == fid and f['data'].get('2tt') == '18:00' for f in a.api('/api/forms')['list']), 'the saved draft did not get the period'); pa.click('#fmPer'); pa.click('#fpNext'); assert ev("()=>INC.perText(INC.get('Period Test').per)") == '2026-12-26 18:00 to 2026-12-27 06:00'; ev('i=>FORMS.open(i)', fid); assert pa.input_value('#fmPane [data-k="2tf"]') == '06:00', 'the last period\'s form changed'
        ev("()=>FORMS.newForm('204')"); assert pa.input_value('#fmPane [data-k="2tf"]') == '18:00'
        ev("()=>{window.__yes=ASK.yes;ASK.yes=async()=>false}"); pa.fill('#fmPane [data-k="2tt"]', '07:00'); pa.press('#fmPane [data-k="2tt"]', 'Tab'); ev('()=>FORMS.save(false)'); wait(lambda: ev("()=>INC.forms('Period Test').length") == 2, 'not saved'); assert ev("()=>INC.get('Period Test').per.tt") == '06:00' and pa.input_value('#fmPane [data-k="2tt"]') == '07:00', 'one form\'s own time was lost'
        ev("()=>{ASK.yes=window.__yes}"); wait(lambda: 'Period Test' in (a.api('/api/settings').get('formInc') or ''), 'not kept with the settings')

    @check('forms: package an incident, open it on another CommsUnit, delete a draft with Undo, delete the incident', needs='forms: one operational period for the incident, on new forms and drafts, never on sent ones or a net log')
    def _():
        ev("()=>{go('forms');INC.cur='Period Test';FORMS.render();window.__ask=FMPICK.ask;FMPICK.ask=async()=>'print';window.__pw=FORMS.printWin;FORMS.printWin=(t,g)=>{window.__print=g}}"); wait(lambda: ev("()=>INC.forms('Period Test').length") == 2, 'its forms are not listed')
        # the draft saved just before can still be drawing the page again, which puts the picked incident back: pick it again
        g = wait(lambda: ev("async()=>{INC.cur='Period Test';await FORMS.pack();return window.__print||null}"), 'nothing to print'); assert len(g) == 3 and '2 of them drafts' in g[0] and 'DRAFT' in g[1] and 'undefined' not in ''.join(g), g[0]
        ev("()=>{FMPICK.ask=async()=>'zip';FORMS.printWin=window.__pw}")
        with pa.expect_download() as dl: ev('()=>FORMS.pack()')
        z = os.path.join(work, 'pack.zip'); dl.value.save_as(z); import zipfile; names = zipfile.ZipFile(z).namelist(); assert 'CommsUnit-forms.json' in names and any(x.endswith('.html') for x in names), names; ev('()=>{FMPICK.ask=window.__ask}')
        pb = b.page(browser); pb.evaluate("()=>go('forms')"); pb.set_input_files('#fmPkgFile', z); wait(lambda: pb.evaluate("()=>INC.forms('Period Test').length") == 2, 'the package did not open'); assert pb.evaluate("()=>INC.get('Period Test').per.tt") == '06:00'
        pb.set_input_files('#fmPkgFile', z); pb.wait_for_timeout(500); assert pb.evaluate("()=>INC.forms('Period Test').length") == 2, 'opened twice made copies'
        open(z, 'w').write('not a zip'); pb.set_input_files('#fmPkgFile', z); pb.wait_for_timeout(300); assert pb.evaluate("()=>INC.forms('Period Test').length") == 2; pb.close()
        pa.click('[data-fbox=draft]'); pa.locator('#fmList [data-fdel]').first.click(); wait(lambda: ev("()=>FORMS.list.filter(f=>f.dir==='draft').length") >= 0 and pa.query_selector('#toast button'), 'no Undo'); k = ev("()=>FORMS.list.length"); pa.click('#toast button'); wait(lambda: ev("()=>FORMS.list.length") == k + 1, 'Undo did not bring it back')
        said = "()=>{window.__yes=ASK.yes;ASK.yes=async m=>{window.__m=m;return true}}"; ev(said); ev("()=>{INC.cur='Period Test';FORMS.render()}"); others = ev("()=>FORMS.list.filter(f=>INC.of(f)!=='Period Test').length"); pa.click('#fmIncDel'); wait(lambda: not ev("()=>INC.get('Period Test')"), 'still there'); assert 'its 2 forms' in ev('()=>window.__m'); ev("()=>{ASK.yes=window.__yes;return FORMS.load()}"); assert ev("()=>[INC.forms('Period Test').length,!!INC.get('Period Test'),FORMS.list.length]") == [0, False, others]

    @check('forms: favorites are kept with the settings, and the old Winlink forms page opens Forms')
    def _():
        ev("()=>{go('wlforms');FORMS.blank()}"); assert pa.query_selector('section[data-page=forms].on, section[data-page=forms].active, section[data-page=forms]:not([hidden])') and not pa.query_selector('.nav[data-go=wlforms]')
        pa.locator('[data-fav="i:213"]').last.click(); pa.locator('[data-fav="i:205"]').last.click(); wait(lambda: '"i:213","i:205"' in (a.api('/api/settings').get('formFavs') or ''), 'not saved'); assert ev("()=>[...document.querySelectorAll('#wfList [data-fk]')].map(x=>x.dataset.fk).join()") == 'i:213,i:205'
        pa.fill('#wfFind', '213 general'); assert ev("()=>[...document.querySelectorAll('#wfList [data-start]')].map(x=>x.dataset.start).join()") == 'i:213'; pa.fill('#wfFind', ''); pa.locator('#wfList [data-fk="i:205"] [data-fav]').click(); wait(lambda: ev('()=>FMPICK.favs.join()') == 'i:213', 'still a favorite')

    @check('Demo Mode is in the menu only when it is turned on, and Test Winlink says what each step found')
    def _():
        q = "()=>document.querySelector('.nav[data-go=demo]').closest('.navrow').hidden"; assert ev(q), 'shown before it was turned on'; ev("()=>{const c=$('#setDemo');c.checked=true;c.onchange()}"); wait(lambda: a.api('/api/settings').get('showDemo') in (True, 'true'), 'not saved'); assert not ev(q); ev("()=>{const c=$('#setDemo');c.checked=false;c.onchange()}"); wait(lambda: a.api('/api/settings').get('showDemo') in (False, 'false'), 'not saved'); assert ev(q)
        ev("()=>{window.__yes=ASK.yes;ASK.yes=async()=>true;window.__call=WLM.call;WLM.call=async function(o,x){return o==='test'?{ok:x.step!=='password',say:x.step+' result'}:window.__call.call(this,o,x)};WLM.goSettings()}"); pa.wait_for_selector('#wsTest'); pa.click('#wsTest')
        ev("()=>WLM.load&&WLM.load()")
        wait(lambda: pa.query_selector('#wsTestOut .small'), 'never finished')
        assert pa.query_selector('[data-ts=password].bad') and pa.query_selector('[data-ts=call].ok') and pa.query_selector('[data-ts=login].skip'), pa.inner_text('#wsTestOut')
        if os.environ.get('SHOT'): pa.locator('#wsTest').scroll_into_view_if_needed(); pa.screenshot(path=os.environ['SHOT'] + 'wltest.png')
        ev("()=>{ASK.yes=window.__yes;WLM.call=window.__call}")

    @check('reference documents: the ICS booklet and the EMD-078 are offered, with who they come from')
    def _():
        d = {x['id']: x for x in a.api('/api/ref')['docs']}; assert d['icsforms']['from'] == 'FEMA' and 'Washington' in d['emd078']['from'], d.keys(); ev("()=>go('ref')"); assert 'from FEMA' in pa.inner_text('#refList')

    @check('Winlink forms: copied from Winlink Express, filled in, read and replied to, and kept in their box')
    def _():
        ex = os.path.join(work, 'RMS Express'); st = os.path.join(ex, 'Standard Templates', 'Test Forms'); mine = os.path.join(ex, 'Global Folders', 'Templates')
        def put(p, n, t):
            os.makedirs(p, exist_ok=True)
            with open(os.path.join(p, n), 'w', encoding='utf-8') as f: f.write(t)
        put(os.path.dirname(st), 'Standard_Forms_Version.dat', '9.9.1'); put(os.path.dirname(st), 'Changelog.txt', 'Notes: nothing')
        put(st, 'Test Report.txt', 'Form: Test_Initial.html,Test_Viewer.html\nReplyTemplate: Test_Reply.0\nTo: <var Who>\nSubject: Report <var Title>\nSeqInc:\nReadonly: True\nMsg:\nFrom <MsgSender>\n<var Note>\n<var Missing>end\n')
        put(st, 'Test_Initial.html', '<html><head><script>localStorage.getItem("x");var where="{Latitude}";if(1){var a=2;}</script></head><body><p id="call">{MsgSender}</p>'
            '<form method="post" enctype="multipart/form-data" action="http://{FormServer}:{FormPort}" onsubmit="return confirm(\'To complete your form submission, click OK\')"><input name="Who"><input name="Incident_Name"><input name="Title"><textarea name="Note"></textarea><input type="submit" name="Submit" value="Submit"></form></body></html>')
        put(st, 'Test_Viewer.html', '<html><head></head><body><h1>{var Title}</h1><pre id="n">{var Note}</pre></body></html>')
        put(st, 'Test_Reply.0', 'Form: Test_Reply.html,Test_Viewer.html\nMsg:\n<var Note>\nReply: <var Answer>\n')
        put(st, 'Test_Reply.html', '<html><head></head><body><form method="post" enctype="multipart/form-data" action="http://{FormServer}:{FormPort}"><input name="Note" value="{var Note}"><input name="Answer"><input type="submit" value="Submit"></form></body></html>')
        put(mine, 'My Own.txt', 'Form: own.html\nMsg: hi\n'); put(mine, 'own.html', '<html><head></head><body>own</body></html>')
        l = a.api('/api/wlforms', {'action': 'import', 'folder': ex}); assert sorted(x['name'] for x in l['list']) == ['My Own', 'Test Report'] and l['version'] == '9.9.1', l
        ev("()=>{go('wlforms');FORMS.blank();return WLF.load()}"); wait(lambda: pa.query_selector('#wfList summary'), 'no forms in the list'); pa.fill('#wfFind', 'test rep'); pa.click('#wfList [data-start$="Test Report.txt"]'); pa.wait_for_selector('#fmPane iframe'); fr = lambda: next(f for f in reversed(pa.frames) if '/wlf/' in f.url)
        def has(q):   # the frame may be on its way in or out
            pa.wait_for_timeout(50)
            pa.wait_for_timeout(50)
            try: return bool(fr().query_selector(q))
            except Exception: return False
        wait(lambda: has('#call'), 'the form did not open'); assert fr().inner_text('#call') == 'W7TST'
        wait(lambda: fr().input_value('[name=Incident_Name]').startswith(ev('()=>INC.cur')), 'no incident name')
        assert fr().evaluate("()=>{try{return !parent.document}catch(e){return true}}"), 'the form can reach CommsUnit'; assert TOKEN not in fr().url and TOKEN not in fr().content()
        nasty = 'Trees <b id="bad">down</b> & "wires"'
        fr().fill('[name=Who]', 'K7ABC'); fr().fill('[name=Title]', 'One'); fr().fill('[name=Note]', nasty); fr().click('[name=Submit]'); wait(lambda: ev('()=>!!WLM.compose'), 'no message was made')
        m = ev('()=>WLM.compose'); assert (m['to'], m['subject'], m['ro']) == ('K7ABC', 'Report One', True) and m['body'] == 'From W7TST\n' + nasty + '\nend', m
        assert m['files'][0]['name'] == 'RMS_Express_Form_Test_Viewer.xml'; import base64; x = base64.b64decode(m['files'][0]['b64']).decode(); assert '<display_form>Test_Viewer.html</display_form>' in x and '<reply_template>Test_Reply.0</reply_template>' in x and '<title>One</title>' in x, x
        ev("()=>WLM.compose.sent({mid:'NOSUCHMID001'},'K7ABC')"); wait(lambda: ev("()=>FORMS.list.some(f=>f.type==='WINLNK'&&f.wlMid==='NOSUCHMID001')"), 'not in Sent'); ev("()=>{go('forms');return FORMS.open(FORMS.list.find(f=>f.wlMid==='NOSUCHMID001').id)}"); wait(lambda: has('#n'), 'the sent form did not open'); assert fr().inner_text('#n') == nasty; ev("()=>{WLF.drop();FORMS.blank();go('winlink')}")
        ev('()=>{WLM.compose=null;WLM.mode="list"}'); box = os.path.join(a.dir, 'winlink', 'mailbox', 'W7TST', 'in'); os.makedirs(box, exist_ok=True); b = x.encode()
        with open(os.path.join(box, 'TESTFORM0001.b2f'), 'wb') as f: f.write(f"Mid: TESTFORM0001\r\nBody: 5\r\nDate: 2026/12/24 18:00\r\nFrom: K7ABC\r\nTo: W7TST\r\nSubject: Report One\r\nFile: {len(b)} RMS_Express_Form_Test_Viewer.xml\r\n\r\nHello\r\n".encode() + b + b'\r\n')
        ev("()=>{go('winlink');return WLM.showList('in')}"); pa.click('[data-wlmid=TESTFORM0001]'); pa.click('[data-wlview]'); pa.wait_for_selector('[data-wfreply]'); wait(lambda: has('#n'), 'the form was not shown')
        assert fr().inner_text('#n') == nasty and not fr().query_selector('#bad'), 'what someone typed became part of the page'
        pa.click('[data-wfreply]'); wait(lambda: has('[name=Answer]'), 'no reply form'); assert fr().input_value('[name=Note]') == nasty; fr().fill('[name=Answer]', 'Copy'); fr().click('[type=submit]')
        wait(lambda: ev('()=>!!WLM.compose'), 'no reply was made'); m = ev('()=>WLM.compose'); assert m['to'] == 'K7ABC' and m['replyTo'] == 'TESTFORM0001' and 'Reply: Copy' in m['body'], m; ev('()=>WLM.leaveCompose&&(WLM.compose=null,WLM.mode="list",WLM.call("release",{mid:"TESTFORM0001"}))')
        for bad in ('/wlf/' + '0' * 32 + '/form', '/wlf/x/../../api/settings'):
            try: urllib.request.urlopen(f'http://127.0.0.1:{a.port}{bad}', timeout=10); raise AssertionError(bad + ' answered')
            except urllib.error.HTTPError as e: assert e.code in (403, 404), e.code

    @check('weather notices come in full')
    def _():
        r = wait(lambda: (lambda x: x if x['atStation'] else None)(a.api('/api/wx/alerts?s=47&w=-123&n=48&e=-122&lat=47.6&lon=-122.6')), 'no notice', 30)['atStation'][0]
        assert r['desc'].endswith('THE END') and r['instr'].endswith('THE END') and r['area'].endswith('THE END'), {k: len(r[k]) for k in ('desc', 'instr', 'area')}

    @check('weather notices: all of them can be read')
    def _():
        ev("""()=>{go('map');MY.lat=47.6;MY.lon=-122.6;const n=(event,k)=>({event,headline:event+' issued by NWS Seattle WA',desc:('* WHAT...Flooding of low-lying areas is expected.\\n').repeat(18),instr:'Do not drive through water. '.repeat(8),area:'Eastern Kitsap County',expires:Date.now()+k*36e5});
          window.__api=api;api=(u,...r)=>u.startsWith('/api/wx/alerts')?Promise.resolve({alerts:[],atStation:[n('Coastal Flood Advisory',9),n('Coastal Flood Watch',30),n('Wind Advisory',5)]}):__api(u,...r);$('#mapWxWarn').checked=true;return WX.alerts()}"""); pa.wait_for_timeout(500)
        def look(what):
            pa.wait_for_timeout(900)
            r = ev("""()=>{const c=$('#mapBox .leaflet-popup-content'),m=$('#mapBox').getBoundingClientRect(),h=[...c.querySelectorAll('.pp-t')].map(e=>e.textContent);c.scrollTop=1e6;const b=c.getBoundingClientRect(),l=[...c.querySelectorAll('.pp-m')].pop().getBoundingClientRect(),x=$('#mapBox .leaflet-popup-close-button').getBoundingClientRect();
              return {h,top:b.top-m.top,bottom:$('#mapFav').getBoundingClientRect().top-b.bottom,last:b.bottom-l.bottom,x:x.top-m.top}}""")
            assert r['h'] == ['Coastal Flood Watch', 'Coastal Flood Advisory', 'Wind Advisory'], r
            assert min(r['top'], r['bottom'], r['last'], r['x']) >= -1, f'{what}: {r}'
        assert 'Coastal Flood Watch' in pa.inner_text('#mapWxAlert') and '+2 more' in pa.inner_text('#mapWxAlert')
        pa.click('#mapWxAlert'); look('opened')
        if os.environ.get('SHOT'):
            pa.screenshot(path=os.environ['SHOT'] + '2.png'); ev("()=>{$('#mapBox .leaflet-popup-content').scrollTop=0}"); pa.screenshot(path=os.environ['SHOT'] + '1.png')
        pa.set_viewport_size({'width': 1366, 'height': 560}); look('smaller window'); pa.set_viewport_size({'width': 1366, 'height': 768})
        ev("()=>{api=window.__api;MAP.map.closePopup()}")

    @check('two linked copies: share a ship name, and move an object')
    def _():
        pb = b.page(browser); la, lb = free(), free()
        ev("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}")
        a.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Field 1', 'port': la}); b.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Base', 'port': lb}); time.sleep(1.5)
        tok = b.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': la})['token']; code = wait(lambda: ev('()=>window.__code'), 'no pairing code'); b.api('/api/links', {'action': 'code', 'token': tok, 'code': code})
        wait(lambda: b.api('/api/links').get('linkedCount') == 1, 'not linked')
        b.api('/api/ais', {'aisSource': 'remote', 'aisShow': 'true', 'aisHost': '127.0.0.1', 'aisPort': fakes.ais, 'aisProto': 'tcp'}); a.api('/api/ais', {'mineMmsi': SHIP, 'name': 'SHARED NAME', 'nameAlways': True})
        ev("()=>go('map')", p=pb); wait(lambda: (ship(pb) or [''])[0] == 'SHARED NAME', 'the name did not cross', 40)
        a.api('/api/objects', {'name': 'SHELTER 1', 'oldName': '', 'lat': 47.6, 'lon': -122.6, 'sym': '/h', 'comment': 'Open', 'every': 10, 'path': 'WIDE2-1', 'via': 'rf', 'from': 'W7TST-1'})
        wait(lambda: any(x['call'] == 'W7TST-1' for x in b.api('/api/objects?linked=1')['linked']), 'the call did not cross')
        ev("async()=>{document.querySelectorAll('dialog[open]').forEach(d=>d.close());await LNKOBJ.load();MAP.map.setView([47.6,-122.6],11);MESH.onLine('W7TST-1>APDW18:;SHELTER 1*232126z4736.00N/12236.00WhOpen',Date.now(),'','rf','')}", p=pb); pb.wait_for_timeout(800)
        assert ev("()=>LNKOBJ.can(MAP.ents['obj:SHELTER 1'])", p=pb), "can't be dragged"
        q = ev("()=>{const r=MAP.marks['obj:SHELTER 1'].getElement().getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]}", p=pb)
        pb.mouse.move(*q); pb.mouse.down(); pb.mouse.move(q[0] + 40, q[1] + 30, steps=5); pb.mouse.move(q[0] + 90, q[1] + 60, steps=5); pb.mouse.up()
        pb.wait_for_selector('.leaflet-popup [data-y]'); assert 'Move SHELTER 1 for Field 1?' in pb.inner_text('.leaflet-popup-content'); pb.click('.leaflet-popup [data-y]')
        wait(lambda: abs(a.api('/api/objects')['objects'][0]['lat'] - 47.6) > .001, 'the owner did not move it')

    @check('a link form keeps what is typed, a name stays, and either station can call')
    def _():
        c, d = Copy('la', 'W7TST-7'), Copy('lb', 'W7TST-8'); copies.extend([c, d]); lc, ld = free(), free(); state = lambda x: x.api('/api/links')['peers'][0]
        # the names sort the calling order: c calls first
        for x, i, p in ((c, '0' * 16, lc), (d, 'f' * 16, ld)): x.api('/api/links', {'action': 'on', 'on': 'true', 'name': x.name, 'port': p})
        ids = sorted([(x.api('/api/links')['id'], x) for x in (c, d)], key=lambda t: t[0]); first, second = ids[0][1], ids[1][1]; port = {c: lc, d: ld}
        pf = first.page(browser); ef = lambda s, arg=None: ev(s, arg, pf); ef("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}")
        tok = second.api('/api/links', {'action': 'pair', 'addr': 'localhost', 'port': port[first], 'network': 'internet'})['token']; code = wait(lambda: ef('()=>window.__code'), 'no pairing code')
        second.api('/api/links', {'action': 'code', 'token': tok, 'code': code}); p = state(first); assert p['network'] == 'internet' and p['encrypt'], ('the asked station kept it as a local link', p)
        # the station that calls first can't reach the other: a closed port. The other one gets through by itself.
        first.api('/api/links', {'action': 'update', 'id': p['id'], 'addr': 'nowhere.invalid', 'port': free(), 'network': 'internet', 'encrypt': 'true'})
        wait(lambda: state(first)['state'] == 'connected' and state(second)['state'] == 'connected', 'only one end could call', 90)
        assert state(first)['addr'] == 'nowhere.invalid' and state(second)['addr'] == 'localhost', 'the name was replaced'
        first.api('/api/links', {'action': 'update', 'id': p['id'], 'network': 'lan'}); time.sleep(12); assert state(first)['addr'] == 'nowhere.invalid', 'the name was replaced on the same network'
        # both ends calling at once settle on one link that stays up
        for x, y in ((first, second), (second, first)): x.api('/api/links', {'action': 'update', 'id': state(x)['id'], 'addr': 'localhost', 'port': port[y]})
        second.api('/api/links', {'action': 'on', 'on': 'false', 'name': second.name, 'port': port[second]}); wait(lambda: state(first)['state'] != 'connected', 'still up'); second.api('/api/links', {'action': 'on', 'on': 'true', 'name': second.name, 'port': port[second]})
        th = [threading.Thread(target=lambda x=x: x.api('/api/links', {'action': 'update', 'id': state(x)['id'], 'network': 'vpn'})) for x in (first, second)]; [t.start() for t in th]; [t.join() for t in th]
        wait(lambda: state(first)['state'] == 'connected' and state(second)['state'] == 'connected', 'did not come back', 60); time.sleep(20); assert state(first)['state'] == state(second)['state'] == 'connected', 'the two calls knocked each other out'
        # typing survives the list being read again, with the status still following
        ef("()=>go('setup')"); pf.wait_for_timeout(1200); ef("()=>{CFM.show('link');CFM.openSection('Other CommsUnits')}"); pf.click('[data-lkedit]'); pf.fill('#lkeAddr', 'my-stat'); pf.focus('#lkeAddr'); pf.keyboard.press('End'); pf.fill('#lkAddr', 'other.example'); pf.focus('#lkeAddr')
        second.api('/api/links', {'action': 'on', 'on': 'false', 'name': second.name, 'port': port[second]}); wait(lambda: 'Connected over' not in pf.inner_text('[data-lkform] .cc-st'), 'the status line stood still')
        ef("()=>LINK.load()"); pf.wait_for_timeout(600); pf.keyboard.type('ion.example'); assert pf.input_value('#lkeAddr') == 'my-station.example' and pf.input_value('#lkAddr') == 'other.example', (pf.input_value('#lkeAddr'), pf.input_value('#lkAddr'))
        pf.click('[data-lksave]'); wait(lambda: state(first)['addr'] == 'my-station.example', 'not saved'); pf.wait_for_selector('[data-lkedit]')

    @check('the APRS radio can be removed, and APRS-IS and Winlink over the internet stay')
    def _():
        for name, extra, conf in (('rk', {'tncType': 'kiss', 'kissCom': 'COM3', 'kissBaud': '9600', 'kissCatPort': 'COM8', 'wlAprsShare': '1', 'wlAprsHeld': 'not back', 'aprsRadio': 'thd75', 'aprsName': 'APRS-D75-2'}, 'PBEACON delay=1 every=30 lat=47.565 long=-122.624'),
                                  ('rs', {}, '# CommsUnit radio setup: radio=ic7300 connection=scu17\nADEVICE "USB One" "USB One"\nCHANNEL 0\nMODEM 1200\nPTT COM5 RTS\nPBEACON delay=1 every=30 lat=47.565 long=-122.624')):
            c = Copy(name, 'W7TST-3', {**extra, 'aprsis': 'true', 'aprsisServer': '127.0.0.1:9', 'aprsisFilter': 'W7TST-3|47.626|-122.62|50', 'wlCall': 'W7TST'}, conf); copies.append(c)
            pc = c.page(browser); ec = lambda s, arg=None: ev(s, arg, pc); ec("()=>{go('setup');CFM.show('radio');CONN.load()}"); wait(lambda: ec("()=>!!$('#connList [data-aprsrm]')"), 'no Remove on the APRS radio')
            ec("()=>{ASK.yes=async t=>{window.__asked=t;return true};$('#connList [data-aprsrm]').click()}"); wait(lambda: ec("()=>!$('#connList [data-conn=aprs]')"), 'still in the list')
            assert 'APRS-IS, Winlink over the internet' in ec('()=>window.__asked'); pc.wait_for_timeout(500)
            text = open(os.path.join(c.dir, 'tools', 'direwolf.conf'), encoding='utf-8').read(); act = [l for l in text.splitlines() if l.strip() and not l.startswith('#')]
            assert not any(l.startswith(('ADEVICE', 'PTT')) for l in act) and any(l.startswith('PBEACON') for l in act) and any(l.startswith('MYCALL W7TST-3') for l in act), text
            assert c.api('/api/kisstnc')['type'] == 'direwolf' and not any(c.api('/api/winlink')['aprsShare'].get(k) for k in ('on', 'held', 'quiet')), 'still set up'
            assert ec("()=>!!$('#feedList [data-conn=\"feed:is\"]')"), 'APRS-IS went too'; w = c.api('/api/winlink'); assert w['call'] == 'W7TST' and any(p['id'] == 'telnet' for p in w['paths']), ('Winlink over the internet went too', w.get('paths'))
            pc.reload(); pc.wait_for_timeout(3000); ec("()=>{go('setup');CFM.show('radio');CONN.load()}"); pc.wait_for_timeout(1000); assert ec("()=>!$('#connList [data-conn=aprs]')&&!!$('#connAdd option[value=aprs]:not([hidden])')"), ('came back, or cannot be added again', ec("()=>({run:TNC.running,job:TNC.job,cards:$$('#connList .conn-card').length,tnc:$('#chipTnc').textContent,opt:$('#connAdd option[value=aprs]').hidden})"), c.tail()[-1800:])

    @check('aircraft and ship feeds: Off stays off, and Remove removes')
    def _():
        c = Copy('of', 'W7TST-9', {'adsb': 'true', 'adsbSource': 'remote', 'adsbHost': '127.0.0.1', 'adsbPort': str(free()), 'aisSource': 'remote', 'aisHost': '127.0.0.1', 'aisPort': str(free()), 'aisShow': 'true'}); copies.append(c)
        pc = c.page(browser); ec = lambda s, arg=None: ev(s, arg, pc); src = lambda: (c.api('/api/adsb')['source'], c.api('/api/ais')['source']); shown = lambda: tuple(ec("()=>['acSrc','shSrc'].map(n=>(document.querySelector('[name='+n+']:checked')||{}).value)"))
        wait(lambda: ec("()=>!$('#chipLocal').hidden&&/down/.test($('#chipLocal').textContent)"), 'no warning to begin with', 40)
        ec("()=>{go('setup');CFM.show('radio');CFM.openSection('Aircraft (ADS-B)');CFM.openSection('Ships (AIS)')}"); pc.wait_for_timeout(1500)
        pc.click('[name=acSrc][value=off]'); pc.click('[name=shSrc][value=off]'); wait(lambda: src() == ('off', 'off'), 'Off was not kept'); wait(lambda: pc.inner_text('#acState') == 'Off.' and pc.inner_text('#shState') == 'Off.', 'the lines do not say Off')
        assert pc.is_disabled('#cfSave'), 'Off is waiting for the Save at the top'
        ec("()=>PEND.saveAll()"); pc.wait_for_timeout(1500); assert src() == ('off', 'off') == shown(), ('turned back on by Save', src(), shown())
        wait(lambda: ec("()=>$('#chipLocal').hidden"), 'the warning stayed', 40)
        # an address typed first, then Off: Save doesn't press Connect
        pc.click('[name=acSrc][value=remote]'); wait(lambda: src()[0] == 'remote', 'not on'); pc.fill('#acHost', '127.0.0.2'); pc.click('[name=acSrc][value=off]'); wait(lambda: src()[0] == 'off', 'not off'); ec("()=>PEND.saveAll()"); pc.wait_for_timeout(1000); assert src()[0] == 'off', 'Connect was pressed'
        # Connect shows what it did, and Remove takes both away, extra sources too
        pc.click('[name=acSrc][value=remote]'); pc.click('[name=shSrc][value=remote]'); wait(lambda: src() == ('remote', 'remote') == shown(), 'not on again')
        c.api('/api/adsb', {'on': True, 'source': 'remote', 'host': '127.0.0.1', 'feeds': [{'id': 'j1', 'type': 'json', 'url': 'http://127.0.0.1:9/aircraft.json', 'on': True}]}); ec("()=>ADSB.load()"); pc.wait_for_timeout(500)
        assert ec("()=>$$('#feedList [data-feedrm]').length") == 2, 'no Remove on the cards'
        ec("()=>{ASK.yes=async t=>{(window.__asked=window.__asked||[]).push(t);return true};$('#feedList [data-feedrm=ac]').click()}"); wait(lambda: src()[0] == 'off' and not c.api('/api/adsb')['feeds'], 'aircraft not removed'); assert 'extra source' in ec("()=>window.__asked[0]")
        ec("()=>$('[data-cfgcancel=\"Ships (AIS)\"]').click()"); wait(lambda: src() == ('off', 'off'), 'ships not removed')
        wait(lambda: ec("()=>!$('#feedList [data-feedrm]')&&$('#acPanel').style.display==='none'&&$('#shState').closest('.panel').style.display==='none'"), 'still shown')
        ec("()=>PEND.saveAll()"); pc.reload(); pc.wait_for_timeout(3000); assert src() == ('off', 'off') == shown(), 'came back'

    @check('GPS: sky, place, clock, track, and sharing with a linked copy', needs='two linked copies: share a ship name, and move an object')
    def _():
        nmea = os.path.join(work, 'gps.txt')
        def put(lat, lon, spd=0.0, crs=0.0, fix=True):
            d = lambda v, w: f'{int(abs(v)):0{w}d}{(abs(v) % 1) * 60:07.4f}'
            with open(nmea + '.new', 'w') as f: f.write('\n'.join([f"$GNRMC,{{T}},{'A' if fix else 'V'},{d(lat, 2)},N,{d(lon, 3)},W,{spd},{crs},{{D}},,,A*00", f"$GNGGA,{{T}},{d(lat, 2)},N,{d(lon, 3)},W,{1 if fix else 0},07,0.9,64.5,M,-18.0,M,,*00",
                '$GNGSA,A,3,05,12,18,25,,,,,,,,,1.5,0.9,1.2,1*00', '$GNGSA,A,3,66,76,82,,,,,,,,,,1.5,0.9,1.2,2*00', '$GPGSV,2,1,05,05,71,040,46,12,55,128,44,18,34,300,39,25,62,235,45,1*00', '$GPGSV,2,2,05,31,14,190,,1*00', '$GLGSV,1,1,03,66,48,330,40,76,27,150,34,82,11,265,19,1*00', '']))
            os.replace(nmea + '.new', nmea)
        put(47.6512, -122.6987); g = lambda c=a: c.api('/api/gpsfeed'); home = a.api('/api/stationpos')
        a.api('/api/gpsfeed', {'com': 'file:' + nmea, 'baud': '0', 'track': True}); wait(lambda: g()['fix'], 'no fix'); x = g()
        assert abs(x['lat'] - 47.6512) < 1e-4 and abs(x['lon'] + 122.6987) < 1e-4 and x['mode'] == 3 and x['inUse'] == 7, x
        assert {(s['s'], s['n']) for s in x['sats'] if s['use']} == {('G', 5), ('G', 12), ('G', 18), ('G', 25), ('R', 66), ('R', 76), ('R', 82)} and len(x['sats']) == 8, x['sats']
        p = a.api('/api/stationpos'); assert abs(p['lat'] - 47.6512) < 1e-4, ('the station did not move', p); wait(lambda: abs((ev('()=>MY.lat') or 0) - 47.6512) < 1e-4, 'the window did not follow')
        ev("()=>{go('setup');CFM.show('radio');CONN.load();CFM.openSection('GPS')}"); wait(lambda: ev("()=>$$('#skyBars [data-sat]').length") == 8, 'no satellites listed'); wait(lambda: ev("()=>SKY.drawn>2&&SKY.hits().length") == 8, 'no satellites drawn'); assert ev("()=>$('#gpsPanel').scrollWidth<=$('#gpsPanel').clientWidth+1"), 'too wide'
        # the small sky view in the top bar: the same satellites, and the bar is as tall as without it, on every page and width
        sky = lambda: ev("()=>{const b=$('#chipSky');return b.hidden?null:[b.innerHTML.replace(/<svg.*<\\/svg>/,'').replace(/<br>/g,' ').replace(/<[^>]*>/g,'').replace(/\\s+/g,' ').trim(),b.className.trim(),b.querySelectorAll('.sat').length]}"); wait(lambda: sky() == ['3D fix 7 of 8', 'skyb', 8], f'the top bar: {sky()}')
        for w in (1920, 1366, 1100, 1000, 700, 390):
            pa.set_viewport_size({'width': w, 'height': 768})
            for g_ in ('station', 'map', 'setup', 'winlink'):
                ev('p=>go(p)', g_); pa.wait_for_timeout(250); r = ev("()=>{const t=$('.top'),b=$('#chipSky'),x=b.getBoundingClientRect(),c=$('#chipClock').getBoundingClientRect(),m=t.getBoundingClientRect(),h=t.offsetHeight,k=t.className;b.hidden=true;t.className='top';const o=t.offsetHeight;b.hidden=false;t.className=k;return [h,o,x.width>0&&x.left>=m.left&&x.right<=m.right+1&&(x.right<=c.left+1||x.bottom<=c.top+7)]}"); assert r[0] <= r[1] and r[2], (w, g_, r)
                if os.environ.get('SHOT'): pa.screenshot(path=os.environ['SHOT'] + f'top-{w}-{g_}.png', clip={'x': 0, 'y': 0, 'width': w, 'height': 180})
        pa.set_viewport_size({'width': 1366, 'height': 768}); ev("()=>go('station')"); pa.click('#chipSky'); wait(lambda: pa.is_visible('#skyCv'), 'a click did not open the GPS window')
        pa.wait_for_selector('[data-sat=G12]'); ev("()=>$('[data-sat=G12]').click()"); say = lambda: (pa.inner_text('#skyWho').strip(), ev("()=>[...document.querySelectorAll('#skyKv dd')].map(x=>x.textContent)")); assert say()[0] == 'GPS 12' and say()[1][:4] == ['In use', '44 dB', '55°', 'SE 128°'], say()
        # 3D: a click on one in the picture, all three views, the replay, the paths and blocked sky from what the host kept
        ev("()=>{$('#skySpin').getAttribute('aria-pressed')==='true'&&$('#skySpin').click();SKY.view('flat')}"); pa.wait_for_timeout(1500); ev("()=>$('#skyCv').scrollIntoView({block:'center'})"); at = ev("()=>{const h=SKY.hits().find(x=>x[2]==='R82'),r=$('#skyCv').getBoundingClientRect();return [r.left+h[0],r.top+h[1]]}"); pa.mouse.click(*at); assert say()[0] == 'GLONASS 82', (at, say())
        for v in ('space', 'dome'): ev('v=>SKY.view(v)', v); n = ev('()=>SKY.drawn'); wait(lambda: ev('()=>SKY.drawn') > n + 3, v + ' is not drawn'); assert len(ev('()=>SKY.hits()')) == 8
        a.api('/api/gpsfeed', {'action': 'fakeSky', 's': 0}); wait(lambda: len(a.api('/api/gpssky')['shots']) > 12, 'nothing kept', 40); k = a.api('/api/gpssky'); assert [s[0] for s in k['shots'][-1]['s']][:2] == ['G5', 'G12'] and k['mins'] > 10
        wait(lambda: a.api('/api/gpssky')['blocked'] == [[180, 10], [255, 10]] or a.api('/api/gpssky')['blocked'], 'a satellite with no signal is not noticed', 20); assert [180, 10] in a.api('/api/gpssky')['blocked'] and [120, 50] not in a.api('/api/gpssky')['blocked'], a.api('/api/gpssky')['blocked']
        a.api('/api/gpsfeed', {'action': 'fakeSky', 's': 3600}); ev("()=>{void SKY.more();$('#skyBlock').click()}"); wait(lambda: 'Red: satellites' in pa.inner_text('#skyNote'), 'blocked sky does not say what it is'); ev("()=>$('#skyBlock').click()")
        wait(lambda: '7 satellites in use' in (ev("()=>($(`[data-conn='feed:GPS']`)||{}).textContent") or ''), 'no card')
        if os.environ.get('SHOT'): pa.set_viewport_size({'width': 1366, 'height': 1700}); pa.wait_for_timeout(500); pa.locator('#gpsPanel').screenshot(path=os.environ['SHOT'] + 'gps.png'); pa.set_viewport_size({'width': 1366, 'height': 768})
        # the small one is drawn like the view picked, and the bar stays as tall with each
        for v in ('space', 'flat', 'dome'): ev('v=>SKY.view(v)', v); assert ev("()=>[$('#chipSky svg').dataset.view,$$('#chipSky .sat').length]") == [v, 8], v
        # parked, the place holds still; on the move it follows, and the track grows
        put(47.65121, -122.69871); time.sleep(2.5); assert g()['lat'] == x['lat'], 'it wanders while parked'
        for i in range(1, 4): put(47.6512 + i * .001, -122.6987, 25.0, 1.0); time.sleep(1.3)
        t = g(); assert abs(t['lat'] - 47.6542) < 1e-4 and t['track']['pts'] >= 3 and .2 < t['track']['km'] < .5, t['track']; gpx = a.api('/api/gpsfeed', {'action': 'gpx'})['text']; assert gpx.count('<trkpt') == g()['track']['pts'] and '<ele>64.5</ele>' in gpx
        # the linked copy sees it live, and gets the time from it
        gb = lambda: next((q['gps'] for q in g(b)['peers'] if q['name'] == 'Field 1'), None) or {}
        wait(lambda: gb().get('fix') and abs(gb()['lat'] - 47.6542) < 1e-3, 'the linked copy does not see it', 40)
        pm = b.page(browser); ev("()=>go('map')", p=pm); wait(lambda: ev("()=>{if(!MAP.map)return false;MAP.map.setView([47.6542,-122.6987],13);return [...document.querySelectorAll('#mapBox .commsunit')].some(e=>/Field 1/.test(e.textContent))}", p=pm), 'the moving copy is not on the map', 40)
        if os.environ.get('SHOT'): pm.wait_for_timeout(800); pm.screenshot(path=os.environ['SHOT'] + 'gpsmap.png')
        pm.context.close(); wait(lambda: g(b)['clock']['off'] is not None and g(b)['clock']['src'], 'no shared time', 40); assert abs(g(b)['clock']['off']) < 400, g(b)['clock']
        a.api('/api/gpsfeed', {'action': 'fakeSlow', 'ms': 2400}); wait(lambda: 2000 < (g()['clock']['off'] or 0) < 2500, 'a slow clock was not noticed', 30); wait(lambda: 2000 < (g(b)['clock']['off'] or 0) < 2600, 'the shared time did not carry it', 90)
        a.api('/api/gpsfeed', {'clock': 'set'}); wait(lambda: g()['clock']['set'] and g()['clock']['off'] is not None and abs(g()['clock']['off']) < 400, 'the clock was not set', 60)
        # the linked copy, with no GPS, sees the same sky: in its top bar with this station's name, and in full with the last hours, asked for only while it's looked at
        pm = b.page(browser); em = lambda s, arg=None: ev(s, arg, pm); chip = lambda: em("()=>{const b=$('#chipSky');return b.hidden?null:[b.querySelector('b').textContent,b.querySelector('small').textContent,b.querySelectorAll('.sat').length,b.className.trim()]}")
        wait(lambda: chip() == ['3D fix', 'Field 1', 8, 'skyb'], f'not in the linked top bar: {chip()}', 40); assert em("()=>$('#chipSky').title").startswith('GPS at Field 1: 3D fix, 7 of 8'), em("()=>$('#chipSky').title")
        for w in (1920, 1366, 1000, 390):
            pm.set_viewport_size({'width': w, 'height': 768})
            for g_ in ('map', 'setup'): em('p=>go(p)', g_); pm.wait_for_timeout(250); r = em("()=>{const t=$('.top'),b=$('#chipSky'),x=b.getBoundingClientRect(),m=t.getBoundingClientRect(),h=t.offsetHeight,k=t.className;b.hidden=true;t.className='top';const o=t.offsetHeight;b.hidden=false;t.className=k;return [h,o,x.width>0&&x.left>=m.left&&x.right<=m.right+1]}"); assert r[0] <= r[1] and r[2], ('linked', w, g_, r)
        pm.set_viewport_size({'width': 1366, 'height': 768}); pm.click('#chipSky'); wait(lambda: pm.is_visible('#skyCv'), 'the linked sky does not open'); wait(lambda: em("()=>$$('#skyBars [data-sat]').length") == 8, 'no linked satellites listed')
        assert pm.inner_text('#skyFrom') == 'From Field 1' and 'the sky over Field 1' in pm.inner_text('#gpsSrc') and not pm.is_visible('#gpsPick') and not pm.is_visible('#gpsLive'), pm.inner_text('#gpsSrc')
        sent = a.api('/api/gpssky')['shots']; wait(lambda: em("()=>SKY.hist.shots.length") >= len(sent) > 12, 'the last hours did not come', 45); assert em("()=>SKY.hist.shots.at(-1).s.find(s=>s[0]==='G12')") == ['G12', 55, 128, 44, 1] and [180, 10] in em('()=>SKY.hist.blocked')
        assert em("()=>Math.abs(Date.now()-SKY.hist.shots.at(-1).t)<900000"), 'its times are off'; em("()=>SKY.view('space')"); wait(lambda: em("()=>$('#chipSky svg').dataset.view") == 'space', 'the small sky does not follow the view'); em("()=>SKY.view('dome')")
        assert g(b)['cfg']['posFrom'] == '' and abs((em('()=>MY.lat') or 0) - 47.6542) > 1e-3, 'looking moved the station'
        if os.environ.get('SHOT'): pm.set_viewport_size({'width': 1366, 'height': 1000}); pm.locator('#gpsPanel').screenshot(path=os.environ['SHOT'] + 'gpslinked.png')
        pm.click('[data-skyadd]'); wait(lambda: pm.is_visible('#gpsPick'), 'no way to add a GPS here')
        # a station with its own GPS sees its own first, and can look at the other; the top bar keeps to its own
        own = os.path.join(work, 'gps2.txt'); shutil.copy(nmea, own); text = open(own).read().replace('1,1,03,66,48,330,40,76,27,150,34,82,11,265,19,', '1,1,02,66,48,330,40,76,27,150,34,').replace(',66,76,82,', ',66,76,,'); assert '1,1,02' in text; open(own, 'w').write(text); b.api('/api/gpsfeed', {'com': 'file:' + own, 'baud': '0', 'follow': False}); wait(lambda: g(b)['fix'], 'no fix on the second', 20)
        em('()=>GPSF.load()'); wait(lambda: em("()=>$$('#gpsFrom3 button').map(b=>b.querySelector('b').textContent)") == ['This computer', 'Field 1'], 'not both to pick from'); wait(lambda: pm.inner_text('#skyFrom') == 'From this computer' and em("()=>SKY.list.length") == 7, 'its own is not first')
        pm.click('#gpsFrom3 button:nth-child(2)'); wait(lambda: pm.inner_text('#skyFrom') == 'From Field 1' and em("()=>SKY.list.length") == 8, 'the other one does not show'); wait(lambda: chip()[:2] == ['3D fix', '6 of 7'], f'the top bar left its own GPS: {chip()}')
        b.api('/api/gpsfeed', {'com': '', 'follow': True})
        # no fix: no time goes out, and the last good place stays
        put(47.1, -122.1, fix=False); wait(lambda: not g()['fix'], 'still a fix', 20); assert abs(a.api('/api/stationpos')['lat'] - 47.6542) < 1e-3; wait(lambda: not gb().get('time'), 'time still offered', 40); wait(lambda: (chip() or [])[:2] == ['⚠ No fix', 'Field 1'] and chip()[3] == 'skyb warn', f'the linked top bar does not say there is no fix: {chip()}', 40)
        # not shared: the linked copy has only the fixed place
        a.api('/api/gpsfeed', {'share': False}); wait(lambda: not gb().get('has') and 'lat' not in gb() and 'sky' not in gb(), 'still shared', 40); wait(lambda: chip() is None and not pm.is_visible('#sky3'), 'still showing after sharing stopped', 40); pm.context.close()
        wait(lambda: sky()[:2] == ['⚠ No fix 8 in view', 'skyb warn'], f'no fix: {sky()}'); os.remove(nmea); wait(lambda: g()['state'] == 'lost', 'unplugged was not noticed', 20); wait(lambda: sky()[1:] == ['skyb bad', 0] and 'Unplugged' in sky()[0], f'unplugged: {sky()}')
        a.api('/api/gpsfeed', {'com': '', 'share': True, 'clock': 'warn'}); assert a.api('/api/stationpos') == home, 'the station did not go back'; wait(lambda: sky() is None, 'still in the top bar')

    @check('GPS on a Pi SkyHarbor Feeder: found, its sky shown with where it is from, and its place used only when chosen')
    def _():
        import http.server
        sky = [['G', 8, 10, 319, 0, False], ['G', 10, 50, 236, 27, True], ['G', 16, 24, 265, 25, True], ['G', 18, 60, 88, 21, True], ['G', 23, 87, 262, 24, True], ['G', 24, -1, -1, 0, False], ['R', 70, 41, 302, 19, True]]
        pi = {'state': 'ok', 'fix': True, 'lat': 47.7012, 'lon': -122.5011, 'on': True, 'skew': 3600, 'slow': 0}; asked = []   # its clock is an hour ahead, and so is its GPS time
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass
            def date_time_string(self, timestamp=None): return super().date_time_string(time.time() + pi['skew'])
            def do_POST(self): asked.append(('POST', time.time())); self.send_error(405)
            def do_GET(self):
                p = self.path; asked.append((p, time.time())); now = time.time() + pi['skew']; ok = pi['state'] == 'ok'; fix = ok and pi['fix']
                if p == '/map.json': d = {'aircraft': [], 'ts': int(now * 1000)}
                elif p == '/gps.json' and pi['on']: d = {'at': now, 'state': pi['state'], 'detail': '', 'name': 'u-blox 7 <b>GPS</b>', 'fix': fix, 'mode': 3 if fix else 0, 'inUse': 5 if fix else 0, 'lat': pi['lat'], 'lon': pi['lon'], 'alt': 101.1 if fix else None, 'hdop': 2.36 if fix else None, 'spd': 0, 'crs': 0.0, 'utc': now if ok else None,
                    'sats': [dict(zip(('s', 'n', 'el', 'az', 'db', 'use'), x)) for x in sky] + [{'s': '"><img src=x onerror=alert(1)>', 'n': 1, 'el': 1, 'az': 1, 'db': 1, 'use': True}] if ok else []}
                elif p == '/gps-sky.json' and pi['on']: n = int(now * 1000); d = {'now': n - 40000, 'mins': 400, 'known': 30, 'blocked': [[180, 10], [255, 10], ['x', 2]], 'shots': [{'t': n - 40000 - i * 60000, 'm': 3, 's': [[x[0] + str(x[1]), x[2], x[3], x[4], int(x[5])] for x in sky] + [['<i>', 1, 1, 1, 1]]} for i in range(20, -1, -1)]}
                else: self.send_error(404); return
                b = json.dumps(d).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start()
        c = Copy('pg', 'W7TST-5', {'skyharborPort': str(web.server_port)}); copies.append(c); pc = c.page(browser); pe = lambda s, arg=None: ev(s, arg, pc); g = lambda: c.api('/api/gpsfeed'); home = c.api('/api/stationpos')
        chip = lambda: pe("()=>{const b=$('#chipSky');return b.hidden?null:[b.querySelector('b').textContent,b.querySelector('small').textContent,b.querySelectorAll('.sat').length,b.className.trim()]}")
        assert g()['pi'] is None; pe("()=>{go('setup');CFM.show('radio')}"); pc.select_option('#connAdd', 'gpspi'); wait(lambda: pc.is_visible('#gpsPi'), 'no place to add it')
        # a Feeder with no GPS set up, then one with
        pi['on'] = False; pc.fill('#gpsPi', '127.0.0.1'); pc.click('#gpsPiFind'); wait(lambda: 'no GPS set up' in pc.inner_text('#gpsPiNote'), 'a Pi without a GPS is not told apart')
        pi['on'] = True; pc.click('#gpsPiFind'); wait(lambda: 'Found a GPS at 127.0.0.1' in pc.inner_text('#gpsPiNote'), 'not found'); assert g()['pi'] is None, 'finding it already used it'
        pc.click('#gpsPiSave'); wait(lambda: (g()['pi'] or {}).get('fix'), 'not read'); q = g()['pi']; assert len(q['sats']) == 7 and q['mode'] == 3 and q['inUse'] == 5 and abs(q['lat'] - 47.7012) < 1e-5 and q['sats'][5]['el'] == -1, q
        wait(lambda: pc.is_visible('#skyCv') and pe("()=>$$('#skyBars [data-sat]').length") == 7, 'its satellites are not listed'); wait(lambda: pc.inner_text('#skyFrom') == 'From Sky Harbor', 'not marked with where it is from'); assert 'over the Pi at 127.0.0.1' in pc.inner_text('#gpsSrc') and not pc.is_visible('#gpsLive') and not pc.is_visible('#gpsClockBox')
        wait(lambda: chip() == ['3D fix', 'Sky Harbor', 6, 'skyb'], f'not in the top bar: {chip()}'); wait(lambda: '5 satellites in use' in (pe("()=>($(`[data-conn='feed:GPS on Sky Harbor']`)||{}).textContent") or ''), 'no card')
        # its last hours, in this computer's time, and its blocked sky
        wait(lambda: pe('()=>SKY.hist.shots.length') == 21, 'its last hours are not there', 40); assert pe("()=>{const a=Date.now()-SKY.hist.shots.at(-1).t;return a>30000&&a<150000}"), pe("()=>Date.now()-SKY.hist.shots.at(-1).t"); assert pe('()=>SKY.hist.blocked') == [[180, 10], [255, 10]] and pe('()=>SKY.hist.shots[0].s.length') == 7
        # how often: once a second with the window open, seldom with it closed, the sky once a minute; nothing but reading
        n = lambda p, t0: len([1 for x, t in asked if x == p and t > t0]); t0 = time.time(); pc.wait_for_timeout(8000); k = n('/gps.json', t0); assert 5 <= k <= 9, f'{k} times in 8 s, window open'
        pe("()=>go('station')"); pc.wait_for_timeout(8000); t0 = time.time(); pc.wait_for_timeout(12000); k = n('/gps.json', t0); assert k <= 2, f'{k} times in 12 s, window closed'; assert n('/gps-sky.json', 0) <= 2
        # its place is the Pi's: the station stays where it is until that's chosen, and its time never counts
        assert c.api('/api/stationpos') == home and g()['cfg']['posFrom'] == '' and abs((pe('()=>MY.lat') or 0) - 47.7012) > 1e-3, 'the station moved by itself'; x = g()['clock']; assert x['off'] is None and x['src'] == '', x
        pc.click('#chipSky'); wait(lambda: pc.is_visible('#gpsPiPos'), 'no choice'); assert not pc.is_checked('#gpsPiPos'); pc.check('#gpsPiPos'); wait(lambda: abs(c.api('/api/stationpos')['lat'] - 47.7012) < 1e-4, 'its place was not used'); wait(lambda: abs((pe('()=>MY.lat') or 0) - 47.7012) < 1e-4, 'the window did not follow')
        pi['lat'] += .00003; pc.wait_for_timeout(2500); assert abs(g()['pi']['pos']['lat'] - 47.7012) < 1e-6, 'it wanders while parked'
        # no fix: lat and lon aren't taken as news; unplugged, and gone, are said
        pi['fix'] = False; wait(lambda: not g()['pi']['fix'], 'still a fix'); pi['lat'] = 46.0; pc.wait_for_timeout(2500); assert abs(c.api('/api/stationpos')['lat'] - 47.7012) < 1e-4, 'a place without a fix was used'; wait(lambda: (chip() or [])[0] == '⚠ No fix', f'the top bar: {chip()}')
        pi['state'] = 'lost'; wait(lambda: 'unplugged' in pc.inner_text('#gpsNote') and 'unplugged' in pc.inner_text('#gpsPiState'), 'unplugged is not said'); wait(lambda: chip()[0] == '⚠ Unplugged' and chip()[3] == 'skyb bad', f'the top bar: {chip()}')
        pi['on'] = False; wait(lambda: 'no GPS set up' in pc.inner_text('#gpsPiState'), 'a 404 is not explained'); wait(lambda: chip() is None and not pc.is_visible('#sky3'), 'still showing')
        pi.update(on=True, state='ok', fix=True, lat=47.7012); wait(lambda: g()['pi']['fix'], 'it did not come back', 20)
        pc.uncheck('#gpsPiPos'); wait(lambda: c.api('/api/stationpos') == home, 'the station did not go back')
        # a GPS on this computer comes first, and both can be looked at
        nm = os.path.join(c.dir, 'own.txt')
        with open(nm, 'w') as f: f.write('$GNRMC,{T},A,4739.0720,N,12241.9220,W,0.0,0.0,{D},,,A*00\n$GNGGA,{T},4739.0720,N,12241.9220,W,1,07,0.9,64.5,M,-18.0,M,,*00\n$GPGSV,1,1,02,05,71,040,46,12,55,128,44,1*00\n')
        c.api('/api/gpsfeed', {'com': 'file:' + nm, 'baud': '0', 'posFrom': 'pi'}); wait(lambda: g()['fix'], 'no fix here'); wait(lambda: pe("()=>$$('#gpsFrom3 button').map(b=>b.querySelector('b').textContent)") == ['This computer', 'Sky Harbor'], 'not both to pick from'); wait(lambda: pc.inner_text('#skyFrom') == 'From this computer' and pe('()=>SKY.list.length') == 2, 'its own is not first')
        assert abs(c.api('/api/stationpos')['lat'] - 47.6512) < 1e-4 and pc.is_disabled('#gpsPiPos'), 'the Pi came before the GPS here'; pc.click('#gpsFrom3 button:nth-child(2)'); wait(lambda: pc.inner_text('#skyFrom') == 'From Sky Harbor' and pe('()=>SKY.list.length') == 7, 'the Pi does not show')
        # the fix never covers the view buttons: beside them when there's room, below them when there isn't
        seen = set()
        for w in (1920, 1366, 1100, 1000, 900, 800, 760, 700, 620, 500, 390):
            pc.set_viewport_size({'width': w, 'height': 800}); pc.wait_for_timeout(250); r = pe("()=>{const a=$('#skyViews').getBoundingClientRect(),c=$('.sk3c').getBoundingClientRect();return [...$$('.sk3f>*')].map(e=>{const s=document.createRange();s.selectNodeContents(e);const b=s.getBoundingClientRect();return [b.left<a.right&&b.right>a.left&&b.top<a.bottom&&b.bottom>a.top,b.left>=c.left&&b.right<=c.right,b.top>=a.bottom]})}"); assert r and not any(x[0] for x in r) and all(x[1] for x in r), (w, r); seen.add(r[0][2])
            assert pe("()=>$('#gpsPanel').scrollWidth<=$('#gpsPanel').clientWidth+1"), (w, 'too wide')
            if os.environ.get('SHOT'): pe("()=>$('#sky3').scrollIntoView()"); pc.screenshot(path=os.environ['SHOT'] + f'pi-{w}.png')
        assert seen == {True, False}, seen
        if os.environ.get('SHOT'): pc.set_viewport_size({'width': 1366, 'height': 2000}); pc.wait_for_timeout(500); pc.locator('#gpsPanel').screenshot(path=os.environ['SHOT'] + 'pi.png')
        # Remove: gone here, and the choice of its place with it
        pc.click('#gpsPiRemove'); wait(lambda: g()['pi'] is None and g()['cfg']['posFrom'] == '', 'not removed'); assert not [x for x, t in asked if x == 'POST'], 'something was sent to the Pi'; web.shutdown(); pc.context.close(); c.proc.terminate(); c.proc.wait()

    @check('plugged in: the GPS is followed to another port, a cable is only suggested, and new devices show at once')
    def _():
        c = Copy('g', 'W7TST-1'); copies.append(c); pc = c.page(browser); pe = lambda s, arg=None: ev(s, arg, pc); nmea = os.path.join(c.dir, 'nmea.txt'); un = os.path.join(c.dir, 'fake-unplugged.txt')
        with open(nmea, 'w') as f: f.write('$GNRMC,{T},A,4739.0720,N,12241.9220,W,0.0,0.0,{D},,,A*00\n$GNGGA,{T},4739.0720,N,12241.9220,W,1,07,0.9,64.5,M,-18.0,M,,*00\n')
        def plug(*l):
            with open(os.path.join(c.dir, 'x'), 'w') as f: f.write('\n'.join(l) + '\n')
            os.replace(os.path.join(c.dir, 'x'), os.path.join(c.dir, 'fake-plugged.txt'))
        ublox = lambda n: f'COM{n}|USB Serial Device (COM{n})|USB\\VID_1546&PID_01A8\\5&1&0&{n}|{nmea}'; cable = lambda n, f='': f'COM{n}|Prolific USB-to-Serial Comm Port (COM{n})|USB\\VID_067B&PID_2303\\5&1&0&{n}|{f}'
        g = lambda: c.api('/api/gpsfeed'); sets = lambda: json.load(open(os.path.join(c.dir, 'settings.json'))); box = lambda: pc.inner_text('#connFresh'); opts = lambda s: pe("s=>[...$(s).options].map(o=>o.value)", s)
        card = lambda: pe("()=>($(`[data-conn='feed:GPS']`)||{}).textContent") or ''
        pe("()=>{go('setup');CFM.show('radio')}"); pc.wait_for_timeout(2500); assert 'COM20' not in opts('#gpsCom') and box() == ''
        # a GPS plugged in: offered on the Connections screen, and in every list, without reopening anything
        plug(ublox(20)); wait(lambda: 'It looks like a GPS' in box(), 'the new GPS does not show', 30); assert 'COM20' in opts('#drCom') and 'COM20' in opts('#gGpsPort')
        if os.environ.get('SHOT'): pe("()=>$('#connPanel').scrollIntoView()"); pc.screenshot(path=os.environ['SHOT'] + 'fresh.png')
        pc.click('#connFresh [data-fresh=gps]'); wait(lambda: pc.is_visible('#gpsCom') and pc.input_value('#gpsCom') == 'COM20', 'Set up the GPS did not pick it'); pc.click('#gpsSave')
        wait(lambda: g()['fix'], 'no fix'); wait(lambda: box() == '', 'still offered'); wait(lambda: sets().get('gpsUsb') == '1546:01A8', 'its USB ID was not kept')
        # another socket, another number: it's followed, and the card says so by itself
        plug(); wait(lambda: 'Unplugged (COM20)' in card(), 'the card still says it works', 20); plug(ublox(23)); wait(lambda: g()['cfg']['com'] == 'COM23' and g()['fix'], 'it was not followed', 30)
        wait(lambda: 'Receiver on COM23' in card() and 'satellites in use' in card(), 'the card did not follow'); pc.wait_for_timeout(3000); assert box() == '', box()
        # out and back in the same socket
        plug(); wait(lambda: g()['state'] == 'lost', 'not noticed'); plug(ublox(23)); wait(lambda: g()['fix'], 'it did not come back', 20)
        # two of them: CommsUnit doesn't guess
        plug(); wait(lambda: g()['state'] == 'lost', 'not noticed'); plug(ublox(24), ublox(25)); pc.wait_for_timeout(9000); assert g()['cfg']['com'] == 'COM23' and g()['hint'] == '', g()
        # a GPS on a chip that radio cables use too: only suggested
        plug(cable(30, nmea)); c.api('/api/gpsfeed', {'com': 'COM30', 'baud': '0'}); wait(lambda: g()['fix'], 'no fix'); wait(lambda: sets().get('gpsUsb') == '067B:2303', 'its USB ID was not kept')
        plug(); wait(lambda: g()['state'] == 'lost', 'not noticed'); plug(cable(31, nmea)); wait(lambda: g()['hint'] == 'COM31', 'not suggested', 30); pc.wait_for_timeout(6000); assert g()['cfg']['com'] == 'COM30' and g()['state'] == 'lost', 'it opened a port that could key a radio'
        pe("()=>$('#connPanel').scrollIntoView()"); wait(lambda: pc.is_visible('[data-gpsuse=COM31]'), 'no Use button')
        if os.environ.get('SHOT'): pc.screenshot(path=os.environ['SHOT'] + 'hint.png')
        pc.click('[data-gpsuse=COM31]'); wait(lambda: g()['cfg']['com'] == 'COM31' and g()['fix'], 'Use COM31 did nothing')
        # a cable, and a radio sound card with no port: offered, a choice being made stays, and Dismiss is kept
        pe("()=>{$('#drCom').value='COM4'}"); plug(cable(31, nmea), cable(40), 'sound|Microphone (USB Audio Radio)'); wait(lambda: 'COM40' in box() and 'USB Audio Radio' in box(), 'not offered', 30); assert pc.input_value('#drCom') == 'COM4' and 'COM40' in opts('#drCom')
        pc.click('[data-fresh=no][data-key=COM40]'); wait(lambda: 'COM40' not in box(), 'still there'); pe("()=>CONN.load()"); pc.wait_for_timeout(500); assert 'COM40' not in box() and 'USB Audio Radio' in box()
        # elsewhere: a short notice; and once it's unplugged it's not offered
        pe("()=>go('station')"); plug(cable(31, nmea), cable(41)); wait(lambda: 'COM41' in pc.inner_text('#toast'), 'no notice on another page', 30)
        plug(cable(31, nmea)); wait(lambda: not {x['key'] for x in c.api('/api/connections')['fresh']} - {'COM31'}, 'an unplugged device is still offered', 30)
        # setting up a radio: its list keeps up too
        pe("()=>{go('setup');CFM.show('radio');CONN.open();CONN.wiz.step=4;Object.assign(CONN.wiz.c,{functions:['packet'],radio:'other',ifc:'tnc-other',iface:'tnc',tncCom:'COM4'});CONN.wizRender()}")
        if pe("()=>!!$('#cwTncCom')"): plug(cable(31, nmea), cable(42)); wait(lambda: 'COM42' in opts('#cwTncCom'), 'the setup list did not keep up', 30); assert pc.input_value('#cwTncCom') == 'COM4'
        else: raise AssertionError('no TNC port list to check')
        pc.context.close(); c.proc.terminate(); c.proc.wait()

    @check('a second APRS radio: its own map, kept off APRS-IS, replies and objects on that radio, shared with a linked copy', needs='two linked copies: share a ship name, and move an object')
    def _():
        srv = socket.socket(); srv.bind(('127.0.0.1', 0)); srv.listen(5); tnc, got = [], bytearray()
        def serve():
            while True:
                try: s = srv.accept()[0]
                except OSError: return
                tnc.append(s); threading.Thread(target=lambda s=s: [got.extend(x) for x in iter(lambda: s.recv(4096), b'')], daemon=True).start()
        threading.Thread(target=serve, daemon=True).start()
        def ax(line):
            head, info = line.split(':', 1); src, rest = head.split('>'); via = rest.split(','); calls = [via[0], src] + via[1:]; o = b''
            for i, k in enumerate(calls):
                used = k.endswith('*'); base, _, ss = k.rstrip('*').partition('-'); o += bytes(ord(x) << 1 for x in base.ljust(6)) + bytes([0x60 | int(ss or 0) << 1 | (i == len(calls) - 1) | (0x80 if used or i == 0 else 0)])
            return o + b'\x03\xf0' + info.encode()
        def heard(line): tnc[-1].sendall(b'\xc0\x00' + ax(line) + b'\xc0')
        def sent():     # every frame that went to the TNC, as text
            out = []
            for f in bytes(got).split(b'\xc0'):
                if len(f) < 17 or f[0] & 15: continue
                f = f[1:]; k = 0; calls = []
                while True:
                    c = ''.join(chr(x >> 1) for x in f[k:k + 6]).strip(); ss = f[k + 6] >> 1 & 15; calls.append(c + (f'-{ss}' if ss else '') + ('*' if k > 7 and f[k + 6] & 0x80 else '')); k += 7
                    if f[k - 1] & 1: break
                out.append(calls[1] + '>' + ','.join([calls[0]] + calls[2:]) + ':' + f[k + 2:].decode('latin1'))
            return out
        conn = {'id': 'sar', 'name': 'SAR tracking', 'radio': 'd878', 'iface': 'tnc', 'ifc': 'mobilinkd-usb', 'tncCom': f'tcp:127.0.0.1:{srv.getsockname()[1]}', 'tncBaud': '9600', 'functions': ['aprs'], 'aprsFreq': '144.99', 'aprsSsid': '7', 'aprsBeacon': True, 'aprsDigi': 'fill'}
        def refused(**k):
            try: a.api('/api/connections', {'list': [{**conn, **k}]})
            except urllib.error.HTTPError as e: return e.read().decode()
            raise AssertionError(f'{k} was saved')
        assert 'its own frequency' in refused(functions=['aprs', 'packet']) and '144.990' in refused(aprsFreq='')
        cf = os.path.join(a.dir, 'tools', 'direwolf.conf'); conf0 = open(cf).read()
        with open(cf, 'a') as f: f.write('PBEACON delay=0:01 every=30 symbol=/- lat=47.6500 long=-122.7000 comment="Test station" via=WIDE1-1\n')
        a.api('/api/digi', {'igOn': 'true'}); a.api('/api/connections', {'list': [conn]}); wait(lambda: tnc, 'the TNC was not opened')
        r = wait(lambda: (lambda x: x if x['radios'] and x['radios'][0]['ready'] else None)(a.api('/api/aprsradios')), 'the radio is not ready'); assert r['std'] == '144.390' and r['layers'] == [{'id': '144.990', 'name': 'SAR tracking', 'conn': 'sar'}] and r['radios'][0]['call'] == 'W7TST-7', r
        ev("()=>{ARAD.load();go('map')}"); wait(lambda: ev("()=>$$('#mapTabs button').length") == 2, 'no map tabs'); t = ev("()=>$$('#mapTabs button').map(b=>b.textContent).join('|')"); assert t == 'Main · 144.390|SAR tracking · 144.990', t
        # what it hears is on its own map only, with a ring; the same call on the main map is another station
        heard('W7SAR-1>APRS,WIDE1-1:!4740.00N/12240.00W[Team 1'); heard('W7SAR-1>APRS:;CMDPOST  *251200z4741.00N/12241.00WoCommand post')
        seen = lambda k, p=None: ev("k=>!!(MAP.marks[k]&&MAP.visible(MAP.ents[k]))", k, p)
        wait(lambda: ev("()=>!!MAP.ents['W7SAR-1@144.990']&&!!MAP.ents['obj:CMDPOST@144.990']"), 'not on the map'); assert not seen('W7SAR-1@144.990') and not ev("()=>!!MAP.ents['W7SAR-1']"), 'on the main map'
        pa.click('#mapTabs [data-lay="144.990"]'); wait(lambda: seen('W7SAR-1@144.990') and seen('obj:CMDPOST@144.990'), 'not on its own map')
        assert ev("()=>Object.values(MAP.ents).filter(e=>!e.layer&&!e.ac&&!e.ship&&!e.aton&&!e.drone&&MAP.marks[e.key]).length") == 0, 'main stations on the SAR map'; assert ev("()=>$$('#mapBox .layring').length") >= 1
        pop = ev("()=>MAP.popup(MAP.ents['W7SAR-1@144.990'])"); assert 'SAR tracking' in pop and 'Message' in pop and 'data-hist' not in pop
        if os.environ.get('SHOT'): pa.wait_for_timeout(1500); pa.screenshot(path=os.environ['SHOT'] + 'sar.png')
        ev("()=>ARAD.set('')"); assert not seen('W7SAR-1@144.990'); ev("()=>{setCtlHidden(false);LAYERS.show('APRS')}"); pa.check('#mapLays input'); assert seen('W7SAR-1@144.990'), 'not laid over the main map'
        if os.environ.get('SHOT'): pa.wait_for_timeout(700); ev("()=>{setCtlHidden(true);MAP.map.setView([47.673,-122.675],13,{animate:false})}"); pa.wait_for_timeout(900); pa.screenshot(path=os.environ['SHOT'] + 'sarover.png')
        ev("()=>setCtlHidden(true)")
        # digipeated on its own radio, once, and nothing went to the internet
        wait(lambda: any(x.startswith('W7SAR-1>APRS,W7TST-7*,WIDE1*:') or x.startswith('W7SAR-1>APRS,W7TST-7,WIDE1*:') for x in sent()), f'not digipeated: {sent()}'); assert not a.api('/api/digi')['igDetail'], 'it went to the IGate'
        # a message is acknowledged, and answered, on the radio it came in on, with that radio's callsign
        heard('W7SAR-1>APRS::W7TST-7  :At the trailhead{12'); wait(lambda: 'W7TST-7>APDW18,WIDE1-1,WIDE2-1::W7SAR-1  :ack12' in sent(), f'no ack: {sent()}')
        ev("()=>MSG.send('W7SAR-1','Copy')"); wait(lambda: any(re.match(r'W7TST-7>APDW18,WIDE1-1,WIDE2-1::W7SAR-1  :Copy\{', x) for x in sent()), 'the reply is not on that radio'); assert ev("()=>MSG.via('W7SAR-1')") == 'c:sar'
        heard('W7SAR-1>APRS::W7TST-7  :?VER{13'); wait(lambda: any('::W7SAR-1  :CommsUnit' in x for x in sent()), 'a query got no answer')
        wait(lambda: any(x.startswith('W7TST-7>APDW18,WIDE1-1:!4739.00N/12242.00W-') for x in sent()), 'the position beacon did not go out there', 45)
        # an object placed on that map goes out there, and so does its removal
        ev("()=>{ARAD.set('144.990');OBJ.open(null,47.68,-122.70)}"); assert pa.input_value('#oVia') == 'c:sar'; pa.fill('#oName', 'LZ1'); pa.click('#objSave')
        wait(lambda: any(';LZ1      *' in x for x in sent()), 'the object did not go out'); ev("()=>ARAD.set('')"); wait(lambda: ev("()=>!!MAP.objMarks.LZ1"), 'not over the main map'); ev("()=>{ARAD.over.clear();MAP.redrawAll()}"); assert not ev("()=>!!MAP.objMarks.LZ1"), 'on the main map'
        a.api('/api/objects', {'delete': 'LZ1'}); wait(lambda: any(';LZ1      _' in x for x in sent()), 'the kill did not go out')
        # the linked copy gets the same map, without a radio of its own on that frequency
        pm = b.page(browser); ev("()=>go('map')", p=pm); wait(lambda: ev("()=>$$('#mapTabs button').length", p=pm) == 2, 'the linked copy has no tab', 40); ev("()=>ARAD.set('144.990')", p=pm); wait(lambda: seen('W7SAR-1@144.990', pm), 'the linked copy does not show it')
        pop = ev("()=>MAP.popup(MAP.ents['W7SAR-1@144.990'])", p=pm); assert 'data-msgto' not in pop and 'Field 1' in pop, pop; assert not ev("()=>!!MAP.ents['W7SAR-1']", p=pm); assert 'At the trailhead' not in json.dumps(b.api('/api/aprsradios')); pm.context.close()
        # setting it up: another frequency needs a choice
        ev("()=>{go('setup');CFM.show('radio');CONN.load()}"); wait(lambda: ev("()=>CONN.list.some(c=>c.id==='sar')"), 'not in the list')
        if os.environ.get('SHOT'): pa.wait_for_timeout(500); pa.locator("[data-conn='sar']").screenshot(path=os.environ['SHOT'] + 'sarcard.png')
        ev("()=>CONN.open(CONN.list.find(c=>c.id==='sar'))"); ev("()=>{CONN.wiz.step=6;CONN.wizRender()}"); assert 'isn\'t the standard APRS frequency here (144.390)' in pa.inner_text('#cwAprsWarn') and 'pick my own' in ev('()=>CONN.check()')
        if os.environ.get('SHOT'): pa.locator('#connWiz').screenshot(path=os.environ['SHOT'] + 'saredit.png')
        pa.click('[data-cwown]'); assert ev('()=>CONN.check()') is None; pa.fill('#cwAprsFreq', '144.96'); assert ev('()=>(CONN.collect(),CONN.check())'); pa.click('[data-cwstd]'); assert pa.input_value('#cwAprsFreq') == '144.390' and ev('()=>CONN.check()') is None; ev('()=>CONN.close()')
        # on the standard frequency its stations belong on the main map
        a.api('/api/connections', {'list': [{**conn, 'aprsFreq': '144.390'}]}); ev('()=>ARAD.load()'); wait(lambda: ev("()=>$('#mapTabs').hidden&&!Object.values(MAP.ents).some(e=>e.layer)"), 'the old map is still there')
        wait(lambda: a.api('/api/aprsradios')['radios'][0]['ready'], 'not ready'); heard('W7SAR-2>APRS:!4740.00N/12240.00W[Team 2'); wait(lambda: ev("()=>!!MAP.ents['W7SAR-2']"), 'not on the main map'); wait(lambda: a.api('/api/digi')['igDetail'], 'on the standard frequency the IGate gets it')
        a.api('/api/digi', {'igOn': 'false'}); a.api('/api/connections', {'list': []}); srv.close(); ev("()=>go('station')")

    @check('setting up a connection: each step starts at its top')
    def _():
        ev("()=>go('setup')"); pa.wait_for_timeout(600); ev("()=>{CFM.show('radio');CONN.open()}"); pa.wait_for_timeout(300)
        seen = "()=>{const s=$('#scroller').getBoundingClientRect(),r=$('.conn-steps').getBoundingClientRect();return r.top>=s.top-1&&r.bottom<=s.bottom+1}"
        ev("()=>{$('[name=cwFn][value=packet]').click();$('[data-cwnext]').click()}"); pa.wait_for_timeout(400); assert ev('()=>CONN.wiz.step') == 2
        for pick in ("()=>$$('[data-cwradio]').pop().click()", "()=>$('[data-cwnext]').click()"):     # a radio picked, then Next
            ev("()=>{CONN.wiz.step=2;CONN.wiz.c.radio='other';CONN.wizRender();$('[data-cwnext]').scrollIntoView({block:'end'})}"); pa.wait_for_timeout(200); assert not ev(seen), 'the list of radios is too short to test with'
            ev(pick); pa.wait_for_timeout(500); assert ev('()=>CONN.wiz.step') == 3 and ev(seen), 'step 3 is out of sight'
        ev("()=>CONN.close()"); ev("()=>go('station')")

    @check('each radio: RX and TX chips, its own traffic, unplugged and back')
    def _():
        call = lambda c, last=False: bytes(ord(x) << 1 for x in c.split('-')[0].ljust(6)) + bytes([0x60 | int((c + '-0').split('-')[1]) << 1 | last])
        srv = socket.socket(); srv.bind(('127.0.0.1', 0)); srv.listen(5); tnc, got = [], []
        def serve():
            while True:
                try: s = srv.accept()[0]
                except OSError: return
                tnc.append(s); threading.Thread(target=lambda s=s: [got.append(x) for x in iter(lambda: s.recv(4096), b'')], daemon=True).start()
        threading.Thread(target=serve, daemon=True).start()
        base = {'radio': 'd878', 'baud': '1200', 'functions': ['packet'], 'modes': ['packet']}
        c = Copy('r', 'W7TST-1'); copies.append(c)
        c.api('/api/connections', {'list': [{**base, 'id': 'tn', 'name': 'TNC4', 'iface': 'tnc', 'ifc': 'mobilinkd-usb', 'tncCom': f'tcp:127.0.0.1:{srv.getsockname()[1]}', 'tncBaud': '9600'},
            {**base, 'id': 'dg', 'name': '878', 'iface': 'sound', 'ifc': 'digirig', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'Microphone (2- USB PnP Sound De', 'adevOut': 'Speakers (2- USB PnP Sound Devi', 'functions': ['winlink'], 'wlModes': ['varafm'], 'modes': ['varafm']}]})
        c.api('/api/ais', {'aisSource': 'remote', 'aisShow': 'true', 'aisHost': '127.0.0.1', 'aisPort': fakes.ais, 'aisProto': 'tcp'})
        pc = c.page(browser); pe = lambda s, arg=None: ev(s, arg, pc); wait(lambda: tnc, 'the TNC was not opened')
        pe("()=>{go('setup');CFM.show('radio')}"); chips = lambda i: pe("i=>{const x=$(`.conn-card[data-conn='${i}']`);return x&&[...x.querySelectorAll('.rxtx span')].map(e=>e.textContent+(e.classList.contains('key')?'!':'')).join()}", i)
        wait(lambda: chips('tn') == 'RX,TX', 'the TNC has no RX and TX'); assert chips('dg') == 'RX,TX', chips('dg'); assert chips('feed:Ships') == 'RX', chips('feed:Ships')
        # feeds roll up like the radios
        sh = lambda: pe("()=>$(`.conn-card[data-conn='feed:Ships']`).classList.contains('rolled')"); assert sh(); pc.click("[data-conn='feed:Ships'] .cc-roll"); assert not sh(); pc.click("[data-conn='feed:Ships'] .cc-roll"); assert sh()
        if os.environ.get('SHOT'): pe("()=>$('#connPanel').scrollIntoView()"); pc.screenshot(path=os.environ['SHOT'] + 'conn.png')
        # no valid callsign: RX only, and the card says why
        pe("()=>{window.__c=MY.call;MY.call='';CONN.render()}"); assert chips('tn') == 'RX' and 'no valid callsign' in pe("()=>$(`[data-conn='tn'] .cc-why`).textContent"); pe('()=>{MY.call=__c;CONN.render()}')
        # what the TNC hears shows in Traffic under its own name, and not as a station heard by APRS
        tnc[-1].sendall(b'\xc0\x00' + call('W7TST-9')[:6] + bytes([0xE0 | 9 << 1]) + call('W7ABC-1', True) + b'\x3f\xc0')
        c.api('/api/agw', {'action': 'open'}); pe("()=>go('packet')"); wait(lambda: pc.is_enabled('#ptGo') and 'TNC4' in pc.inner_text('#ptGo'), 'the TNC is not offered', 30); pc.fill('#ptCall', 'W7TST-8'); pc.click('#ptGo')
        pe("()=>{go('setup');CFM.show('radio')}"); wait(lambda: 'TX!' in (chips('tn') or ''), 'TX did not light while sending', 15); pe("()=>go('station')")
        rows = lambda: pe("()=>$$('#trList .pkt').map(e=>[e.querySelector('.tag.rad').textContent,e.classList.contains('tx'),e.querySelector('.raw').textContent])")
        wait(lambda: ['TNC4', False, 'W7ABC-1>W7TST-9:(SABM cmd, p=1)'] in rows() and ['TNC4', True, 'W7TST-1>W7TST-8:(SABM cmd, p=1)'] in rows(), 'not in Traffic'); assert not pe("()=>!!TNC.heard['W7ABC-1']")
        wait(lambda: pe("()=>$$('#trRadios button').length") == 4, 'no radio buttons'); pc.click('[data-rsel=aprs]'); assert not rows(); pc.click('[data-rsel=tn]'); assert len(rows()) >= 2
        # unplugged, and back
        un = os.path.join(c.dir, 'fake-unplugged.txt')
        with open(un, 'w') as f: f.write('COM3\n')
        pe("()=>{go('setup');CFM.show('radio')}"); wait(lambda: 'dg' in c.api('/api/connections')['lost'], 'the unplugged cable was not noticed', 30); wait(lambda: chips('dg') == '', 'still RX and TX with its cable out', 30); assert 'Unplugged' in pc.inner_text("[data-conn='dg']") and chips('tn').startswith('RX,TX')
        if os.environ.get('SHOT'): pc.screenshot(path=os.environ['SHOT'] + 'lost.png')
        os.remove(un); wait(lambda: chips('dg') == 'RX,TX', 'it did not come back by itself', 30)
        # the level by hand turns the automatic adjusting off
        pe("()=>go('station')"); rad = lambda: {x['id']: x for x in c.api('/api/radios')['radios']}; was = rad()['dg']; assert was['auto'] and 'tn' not in rad()
        pc.click('#rh_dg'); pc.click('#rd_dg'); wait(lambda: rad()['dg']['rec'] < was['rec'] and not rad()['dg']['auto'], 'the level did not move'); wait(lambda: not pc.is_checked('#ra_dg'), 'the box stayed ticked'); pc.check('#ra_dg'); wait(lambda: rad()['dg']['auto'], 'not automatic again')
        srv.close(); pc.context.close(); c.proc.terminate(); c.proc.wait()     # its packet port is the next copy's too

    @check('the 878 has its own setup steps')
    def _():
        t = ev("()=>CONN.stepsFor(PROFILE('d878'),'mobilinkd-usb').concat(CONN.stepsFor(PROFILE('d878'),'digirig')).join(' ')"); assert t.count('only 1 bar') == 2 and t.count('squelch off') == 2, t
        r = ev("()=>{const d=DEV;DEV={inputs:[],outputs:[],ports:[{port:'COM9',desc:'USB Serial Device (COM9)',usb:'0483:5740'}]};const r=CONN.find({id:'',iface:'tnc'},PROFILE('d878'),IFX['mobilinkd-usb']);DEV=d;return r.tncCom}"); assert r == 'COM9', r

    if os.name != 'nt':
        @check('receive levels: each radio adjusts itself, and does not chase one loud station')
        def _():
            c = Copy('l', 'W7TST-1', conf='ADEVICE "USB One"\nCHANNEL 0\nMODEM 1200')
            try:
                dw, feed = os.path.join(c.dir, 'tools', 'direwolf'), os.path.join(c.dir, 'feed'); os.remove(dw); open(feed, 'w').close()
                with open(dw, 'w') as f: f.write(f'#!/bin/sh\nP=$(sed -n "s/^AGWPORT //p" "$(echo "$@" | sed "s/.*-c //;s/ .*//")")\necho "Ready to accept AGW client application 0 on port ${{P:-8000}}"\nexec tail -f {feed}\n')
                os.chmod(dw, 0o755)
                c.api('/api/connections', {'list': [{'id': 'ht1', 'name': 'Handheld', 'radio': 'd878', 'iface': 'sound', 'ptt': 'vox', 'adevIn': 'USB Two', 'adevOut': 'x', 'baud': '1200', 'functions': ['packet'], 'modes': ['packet']}]})
                rad = lambda: next(x for x in c.api('/api/radios')['radios'] if x['id'] == 'ht1'); time.sleep(2)
                def hear(*lv):
                    with open(feed, 'a') as f: f.write(''.join(f'{s} audio level = {n}(20/20)   |||\n[0] {s}>APRS:>hi\n' for s, n in lv))
                rec = rad()['rec']; mix = [('W7AA', 48), ('W7BB', 55), ('W7CC', 150), ('W7CC', 150), ('W7CC', 150), ('W7DD', 52), ('W7CC', 150), ('W7EE', 45), ('W7CC', 150), ('W7AA', 50)]
                hear(*mix[:4], mix[5], *mix[6:]); wait(lambda: rad()['level'] == 50, 'no level'); time.sleep(1); assert rad()['rec'] == rec, 'one loud station moved it'
                with open(feed, 'a') as f: f.write('Digipeater WIDE2 (probably BALDI) audio level = 61(14/14)    [NONE]   __|||____\n')     # the last hop was only a WIDEn: as the real Dire Wolf writes it
                wait(lambda: rad()['level'] == 61, 'a packet by way of WIDE2 did not move the meter')
                hear(('W7AA', 160), ('W7BB', 155), ('W7CC', 170)); wait(lambda: rad()['rec'] < rec, 'far too loud, and nothing happened'); assert 'went down' in rad()['note'], rad()
                pc = c.page(browser); wait(lambda: ev("()=>$$('#trList .tag.rad').length>5", None, pc), 'its packets are not in Traffic'); assert ev("()=>$$('#rxRows .rrow').length", None, pc) == 2
                hear(*[(s, 95) for s in ('W7AA', 'W7BB', 'W7CC', 'W7DD')]); wait(lambda: ev("()=>/only 1 bar/.test($('#rxRows').textContent)", None, pc), 'no word about the volume')
                if os.environ.get('SHOT'): pc.click('#rh_ht1'); pc.screenshot(path=os.environ['SHOT'] + 'station.png')
            finally: c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

        @check('Winlink: peer-to-peer listens on the radio that was picked, and only a starred gateway is called by itself')
        def _():
            c = Copy('w', 'W7TST-1', conf='ADEVICE "USB One"\nCHANNEL 0\nMODEM 1200')
            try:
                dw, pat = os.path.join(c.dir, 'tools', 'direwolf'), os.path.join(c.dir, 'pat'); os.remove(dw)
                with open(dw, 'w') as f: f.write('#!/bin/sh\nP=$(sed -n "s/^AGWPORT //p" "$(echo "$@" | sed "s/.*-c //;s/ .*//")")\necho "Ready to accept AGW client application 0 on port ${P:-8000}"\nexec sleep 600\n')
                with open(pat, 'w') as f: f.write(f'#!/bin/sh\ncase "$*" in *--listen*) cp "$2" {c.dir}/seen.json; echo "$@" > {c.dir}/args; exec sleep 600;; esac\necho 0\n')
                os.chmod(dw, 0o755); os.chmod(pat, 0o755)
                c.api('/api/connections', {'list': [{'id': 'pk1', 'name': 'Packet radio', 'radio': 'd878', 'iface': 'sound', 'ptt': 'vox', 'adevIn': 'USB Two', 'adevOut': 'x', 'baud': '1200', 'functions': ['winlink'], 'modes': ['packet'], 'wlModes': ['packet']}]})
                c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'patPath': pat, 'auto': '0'}); path = lambda: next((x for x in c.api('/api/winlink')['paths'] if x['id'] == 'packet:pk1' and x['ready']), None); p1 = wait(path, 'the packet radio never got ready', 30)
                c.api('/api/winlink', {'action': 'mail', 'op': 'listen', 'args': {'on': True, 'path': 'packet:pk1', 'mhz': 145.05, 'hours': 4}}); seen = os.path.join(c.dir, 'seen.json'); wait(lambda: os.path.exists(seen) and os.path.getsize(seen) > 0, 'it never listened')     # the APRS TNC isn't running, and doesn't have to be
                assert json.load(open(seen))['agwpe']['addr'] == f"127.0.0.1:{p1['agw']}", (json.load(open(seen))['agwpe'], p1['agw']); assert '--listen ax25' in open(os.path.join(c.dir, 'args')).read()
                # by itself it calls only a starred gateway, on the frequency that was starred
                c.api('/api/net', {'offline': True}); gwf(c.dir); star = lambda dial, on: c.api('/api/winlink', {'action': 'settings', 'star': 'W7FAR-10', 'starKind': 'packet', 'starDial': dial, 'starOn': on})['willGo']
                assert c.api('/api/winlink')['willGo'] == '', c.api('/api/winlink')['willGo']; assert star('145.630 MHz', 'true') == 'Packet on Packet radio, W7FAR-10 (145.630 MHz)', c.api('/api/winlink')['willGo']; assert star('145.630 MHz', 'false') == ''
            finally: c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('ARDOP is a connection: its own copy of Winlink\'s modem, with the sound card and ports filled in')
    def _():
        d = os.path.join(work, 'Other RMS Express'); os.makedirs(d); exe = os.path.join(d, 'ARDOP_Win.exe')
        for f in ('ARDOP_Win.exe', 'Microsoft.DirectX.DirectSound.dll', 'RMS Express.exe', 'ARDOP_Win TNC.ini'): open(os.path.join(d, f), 'w').write(f)
        old = a.api('/api/connections')['list']; hf = {'id': 'hf9', 'name': 'HF radio', 'radio': 'other', 'iface': 'sound', 'ptt': 'vox', 'adevIn': 'Microphone (2- USB PnP Sound De', 'adevOut': 'Speakers (2- USB PnP Sound Devi', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}
        try:
            a.api('/api/connections', {'list': old + [{**hf, 'ardopExe': exe, 'ardopDrive': '70'}]}); s = lambda: a.api('/api/connections')['status']['hf9:ardop']; wait(lambda: s()['state'] == 'idle', f'{s()}')
            c = os.path.join(a.dir, 'ardop', 'hf9'); assert sorted(os.listdir(c)) == ['ARDOP_Win TNC.ini', 'ARDOP_Win.exe', 'Microsoft.DirectX.DirectSound.dll'], os.listdir(c)
            ini = open(os.path.join(c, 'ARDOP_Win TNC.ini'), encoding='utf-8-sig').read(); assert open(os.path.join(d, 'ARDOP_Win TNC.ini')).read() == 'ARDOP_Win TNC.ini', 'Winlink Express\'s own settings were changed'
            for l in ('[ARDOP_Win TNC]', f"TCPIP Port={s()['port']}", 'CaptureDevice=Microphone (2- USB PnP Sound Device)', 'PlaybackDevice=Speakers (2- USB PnP Sound Device)', 'DriveLevel=70', 'Enable Radio Control=False'): assert l in ini, (l, ini)
            p = next(x for x in a.api('/api/winlink')['paths'] if x['id'] == 'ardop:hf9'); assert p['ready'] and p['name'] == 'ARDOP on HF radio', p
            ev("()=>{go('setup');CFM.show('radio');void CONN.load()}"); wait(lambda: 'ARDOP: opens when needed' in (ev("()=>($(`[data-conn='hf9']`)||{}).textContent") or ''), 'not on its card')
            ev("()=>{CONN.open(CONN.list.find(c=>c.id==='hf9'));CONN.wiz.step=6;CONN.wizRender()}"); assert 'from Winlink Express' in pa.inner_text('#connPanel') and ev("()=>$('#cwArDrive').value") == '70', 'not in its setup'
            if os.environ.get('SHOT'): ev("()=>$('#cwArBw').scrollIntoView({block:'center'})"); pa.wait_for_timeout(300); pa.screenshot(path=os.environ['SHOT'] + 'ardop.png')
            pa.select_option('#cwArBw', '500'); ev("()=>{$('#cwArExe').value='';CONN.collect()}"); assert ev("()=>[CONN.wiz.c.ardopBw,CONN.wiz.c.ardopExe||'',CONN.wiz.c.wlModes.join()]") == ['500', '', 'ardop']; ev("()=>CONN.close()")
            a.api('/api/connections', {'list': old + [hf]}); wait(lambda: a.api('/api/connections')['status'].get('hf9:ardop'), 'gone')
        finally: a.api('/api/connections', {'list': old})

    if os.name != 'nt':   # its pretend Pat is a shell script
        @check('ARDOP: a Winlink session through the modem, keyed by CommsUnit, and Stop')
        def _():
            c = Copy('ar', 'W7TST-1'); mo = []
            try:
                pat = os.path.join(c.dir, 'pat'); py = os.path.join(c.dir, 'pat.py')
                with open(py, 'w') as f: f.write(PAT_ARDOP)
                with open(pat, 'w') as f: f.write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n')
                os.chmod(pat, 0o755)
                conn = {'id': 'hf1', 'name': 'HF radio', 'radio': 'other', 'iface': 'sound', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop'], 'ardopBw': '500', 'ardopDrive': '60'}
                c.api('/api/connections', {'list': [conn]}); c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'patPath': pat, 'auto': '0'}); c.api('/api/winlink', {'action': 'setPassword', 'password': 'SECRET12'})
                st = lambda: c.api('/api/connections')['status']['hf1:ardop']; wl = lambda: c.api('/api/winlink'); port = st()['port']; mo.append(ArdopModem(port)); m = mo[-1]
                call = lambda gw: c.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': 'ardop:hf1', 'url': 'ardop:///' + gw + '?freq=3590', 'gw': gw}})
                call('W7GW-10'); wait(lambda: not wl()['busy'] and wl()['lastResult'], 'the session never ended', 60); assert 'via W7GW-10' in wl()['lastResult'], (wl()['lastResult'], wl().get('sessLog'))
                assert m.sent == bytes(range(256)) * 12, len(m.sent); wait(lambda: 'CLOSE' in m.log and st()['state'] == 'idle', f'left open: {st()} {m.log[-4:]}', 30)
                for l in ('RADIOCTRL FALSE', 'MYCALL W7TST-1', 'ARQBW 500MAX', 'DRIVELEVEL 60', 'LISTEN FALSE', 'ARQCALL W7GW-10 10'): assert l in m.log, (l, m.log)
                x = ' | '.join(l['x'] for l in wl()['sessLog']); assert 'Opening ARDOP' in x and 'ARDOP: transmitted 2 times' in x and 'VARA' not in x, x
                m.close(); time.sleep(.5); mo.append(ArdopModem(port, burst=True)); m = mo[-1]; conn.pop('ardopBw'); c.api('/api/connections', {'list': [conn]})
                call('W7GW-10'); wait(lambda: m.sent and not wl()['busy'], 'no second session', 60); assert 'ARQBW 2400MAX' in m.log and 'Both ends have ARDOP Burst' in ' | '.join(l['x'] for l in wl()['sessLog']), m.log
                wait(lambda: st()['state'] == 'idle', 'left open', 30); m.close(); time.sleep(.5); mo.append(ArdopModem(port)); m = mo[-1]
                call('W7NONE-1'); wait(lambda: any(l.startswith('ARQCALL') for l in m.log), 'never called', 40); c.api('/api/winlink', {'action': 'mail', 'op': 'stop', 'args': {}}); wait(lambda: 'ABORT' in m.log and not wl()['busy'], f'Stop did not stop it: {m.log[-5:]}', 40)
                wait(lambda: st()['state'] == 'idle', f'left open after Stop: {st()}', 30); assert not st()['keyed']
                # 3.78.0: outside the license class, the log says who, what it needed, how it ended, and why, once
                op = lambda **b: c.api('/api/operator', b or None); op(action='in', kind='radio', call='W7TEC', cls='Technician', name='Robin Sample', pos='RADO'); n = len([l for l in m.log if l.startswith('ARQCALL')]); call('W7GW-10'); time.sleep(3); assert len([l for l in m.log if l.startswith('ARQCALL')]) == n, 'transmitted without asking'
                pc = c.page(browser); c.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': 'ardop:hf1', 'url': 'ardop:///W7GW-10?freq=3590', 'gw': 'W7GW-10', 'any': True}}); e = wait(lambda: next((x for x in op()['log'] if x['k'] == 'over' and x.get('res')), None), f"no result in the log: {op()['log'][:3]}", 60)
                assert 'TX ANYWAY, OUTSIDE LICENSE CLASS: needs General' in e['what'] and e['at'].startswith('3.59') and e['role'] == 'Radio Operator (RADO), Technician' and e['stn'] == 'W7TST-1' and e['ctl'] == 'Robin Sample (W7TEC)' and 'via W7GW-10' in e['res']['text'], e
                wait(lambda: pc.is_visible('#whyBar'), 'the reason was not asked for'); op(action='reason', id=e['id'], text='Ambulance needed, no other way out'); wait(lambda: not pc.is_visible('#whyBar'), 'still asking'); w = next(x for x in op()['log'] if x.get('id') == e['id']); assert w['why']['text'].startswith('Ambulance') and w['what'] == e['what'], w
                try: op(action='reason', id=e['id'], text='Changed my mind'); raise AssertionError('the reason was changed')
                except urllib.error.HTTPError as er: assert 'already' in json.load(er)['error']
                pc.close(); op(action='in', kind='radio', call='W7GEN', cls='General', name='Lee', pos='RADO'); wait(lambda: not wl()['busy'] and st()['state'] == 'idle', 'busy'); call('W7GW-10'); wait(lambda: next((x for x in op()['log'] if x['k'] == 'tx' and x.get('res')), None), f"an ordinary session isn't logged: {op()['log'][:2]}", 60)
                # 3.90.0: both calls, only when the control operator's class is higher than the licensee's, and never inside a message
                with open(py, 'w') as f: f.write(PAT_ARDOP.replace("m = bytes(range(256)) * 12; d.sendall(struct.pack('>H', len(m)) + m); assert data() == b'ARQOK 3072'", "put = lambda b: (d.sendall(struct.pack('>H', len(b)) + b), data())\nput(b';FW: W7TST\\r[Pat-1.0-B2FHM$]\\r; W7GW-10 DE W7'); put(b'TST (CN87)\\r'); put(b'FC EM X 1 1 0\\rF> 00\\r'); put(bytes(range(256)) * 12); put(b'FF\\r'); put(b'FQ\\r')"))
                body = b';FW: W7TST\r[Pat-1.0-B2FHM$]\r%s; W7GW-10 DE W7TST (CN87)\rFC EM X 1 1 0\rF> 00\r' + bytes(range(256)).replace(b'%', b'%%') * 12 + b'FF\r%sFQ\r'; two = b'; W7TST/W7EXT control operator\r'
                def run(): wait(lambda: not wl()['busy'] and st()['state'] == 'idle', 'busy', 60); m.sent = b''; call('W7GW-10'); time.sleep(1); wait(lambda: not wl()['busy'], 'the session never ended', 60); return m.sent
                op(action='station', club=True, trustee='Technician'); i = op()['ident']; assert i['second'] == 'W7GEN', i; op(action='ctl', call='W7EXT', name='Alex Sample', here=True, cls='Extra'); s = run(); assert s == body % (two, two), (s[:200], s[-90:], wl()['lastResult'])
                assert 'gives W7TST/W7EXT' in ' | '.join(l['x'] for l in wl()['sessLog']); op(action='station', club=True, trustee='Extra'); s = run(); assert s == body % (b'', b''), (s[:200], s[-90:])
            finally:
                for m in mo: m.close()
                c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    # Needs the real Dire Wolf (apt install direwolf), so the release build on Windows leaves it out
    if os.name != 'nt' and shutil.which('direwolf'):
        @check('packet terminal: a call lasts, on the radio that was picked')
        def _():
            c = Copy('p', 'W7TST-1', conf='ADEVICE UDP:7355 null\nCHANNEL 0\nMODEM 1200')
            try:
                dw = os.path.join(c.dir, 'tools', 'direwolf'); os.remove(dw)
                with open(dw, 'w') as f: f.write(f'#!/bin/sh\nexec stdbuf -oL {shutil.which("direwolf")} "$@"\n')
                os.chmod(dw, 0o755)
                pc = c.page(browser); pe = lambda s, arg=None: ev(s, arg, pc)
                c.api('/api/connections', {'list': [{'id': 'ht1', 'name': 'Handheld', 'radio': 'other', 'iface': 'sound', 'ptt': 'vox', 'adevIn': 'x', 'adevOut': 'x', 'baud': '1200', 'functions': ['packet'], 'modes': ['packet']}]})
                pe("()=>go('packet')"); wait(lambda: 'Handheld' in pc.inner_text('#ptGo'), 'the button does not name the radio')
                wait(lambda: pc.is_enabled('#ptGo'), 'the packet radio never got ready', 30)
                for j in c.api('/api/jobs'): c.api('/api/stop', {'job': j['job']})
                wait(lambda: 'APRS radio (APRS) (not ready)' in pc.inner_text('#ptPort'), 'a radio that is not ready is not listed'); assert pc.is_visible('#ptPort')
                c.api('/api/run', {'tool': 'direwolf', 'args': ['-t', '0', '-c', os.path.join(c.dir, 'tools', 'direwolf.conf')]})
                wait(lambda: '(not ready)' not in pc.inner_text('#ptPort'), 'the APRS radio never got ready', 30); assert 'Handheld' in pc.inner_text('#ptGo'), 'it moved to the APRS radio'
                state = lambda: {x['remote']: x for x in c.api('/api/agw')['sessions']}
                for accept in (False, True):
                    c.api('/api/agw', {'action': 'accept', 'on': str(accept)}); call = f'W7TST-{8 + accept}'
                    wait(lambda: pc.inner_text('#ptGo').startswith('Connect'), 'the button is still Stop'); pc.fill('#ptCall', call); pc.click('#ptGo'); pc.wait_for_timeout(5000); x = state()[call]
                    assert x['state'] == 'connecting' and x['port'] >= 10, f'accept {accept}: {x["state"]} on port {x["port"]}: {[l["text"] for l in x["lines"]]}'
                    assert pc.inner_text('#ptGo') == 'Stop'; pc.click('#ptGo'); wait(lambda: state()[call]['state'] == 'closed', 'Stop did nothing', 60)
                wait(lambda: pc.inner_text('#ptGo').startswith('Connect'), 'the button is still Stop')
                pc.fill('#ptCall', 'W7TST-7'); pc.click('#ptGo'); wait(lambda: state().get('W7TST-7', {}).get('state') == 'connecting', 'no call')
                c.api('/api/stop', {'job': c.api('/api/jobs')[0]['job']}); pc.wait_for_timeout(2500); assert state()['W7TST-7']['state'] == 'connecting', 'stopping the APRS radio ended a call on the other one'
            finally: c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    if os.name != 'nt' and shutil.which('direwolf'):
        @check('a second APRS radio on a sound card sends through its own Dire Wolf')
        def _():
            c = Copy('q', 'W7TST-1')
            try:
                dw = os.path.join(c.dir, 'tools', 'direwolf'); os.remove(dw)
                with open(dw, 'w') as f: f.write(f'#!/bin/sh\nexec stdbuf -oL {shutil.which("direwolf")} "$@"\n')
                os.chmod(dw, 0o755); pc = c.page(browser)
                c.api('/api/connections', {'list': [{'id': 'sar', 'name': 'SAR', 'radio': 'other', 'iface': 'sound', 'ptt': 'vox', 'adevIn': 'x', 'adevOut': 'x', 'baud': '1200', 'functions': ['aprs'], 'aprsFreq': '144.990', 'aprsSsid': '5'}]})
                wait(lambda: c.api('/api/aprsradios')['radios'][0]['ready'], 'never ready', 40)
                c.api('/api/aprsradios', {'conn': 'sar', 'info': '>Testing'}); wait(lambda: ev("()=>TNC.packets.some(p=>p.rad==='sar'&&p.dir==='tx'&&p.raw==='W7TST-5>APDW18,WIDE1-1,WIDE2-1:>Testing')", None, pc), 'it was not transmitted', 30)
            finally: c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('sign-in: the FCC list on this computer, classes, Support and the message check')
    def _():
        z = os.path.join(work, 'l_amat.zip'); L = [('1', 'W7TST', 'E', 'PAT', 'SAMPLE', '01/02/2035', 'A'), ('2', 'KJ7TST', 'T', 'ROBIN', 'SAMPLE', '03/04/2034', 'A'), ('3', 'W7GEN', 'G', 'LEE', 'SAMPLE', '03/04/2034', 'A'), ('4', 'W7OLD', 'G', 'OLD', 'SAMPLE', '03/04/2014', 'E')] + [(str(100 + i), f'K{i % 10}{chr(65 + i // 676 % 26)}{chr(65 + i // 26 % 26)}{chr(65 + i % 26)}', 'T', 'A', f'PERSON{i}', '05/06/2033', 'A') for i in range(3000)]
        with zipfile.ZipFile(z, 'w') as f:
            f.writestr('HD.dat', ''.join('|'.join(['HD', i, '', '', c, st, 'HA', '01/02/2025', x, '', '', '']) + '\r\n' for i, c, k, n, m, x, st in L)); f.writestr('EN.dat', ''.join('|'.join(['EN', i, '', '', c, 'L', 'L1', f'{m}, {n}', n, '', m, '', '']) + '\r\n' for i, c, k, n, m, x, st in L)); f.writestr('AM.dat', ''.join('|'.join(['AM', i, '', '', c, k, 'D', '7', '', '']) + '\r\n' for i, c, k, n, m, x, st in L))
        c = Copy('op', 'W7TST-1', {'fccListUrl': 'file:' + z, 'offlineMode': 'true'}); op = lambda **b: c.api('/api/operator', b or None)
        try:
            op(action='list'); wait(lambda: op()['fcc']['state'] == 'ready', f"{op()['fcc']}")
            for call, cls in (('W7TST', 'Extra'), ('kj7tst-9', 'Technician'), ('W7GEN', 'General'), ('K0AAA', 'Technician'), ('K9ELJ', 'Technician')):
                r = op(action='lookup', call=call); assert r['found'] and r['cls'] == cls, r
            assert op(action='lookup', call='KJ7TST')['name'] == 'Robin Sample'; assert not op(action='lookup', call='W7OLD')['found'] and not op(action='lookup', call='W7ZZZ')['found']
            pc = c.page(browser); pe = lambda s, arg=None: ev(s, arg, pc); pc.click('#chipOp'); pc.fill('#opCall', 'KJ7TST'); wait(lambda: 'Technician class' in pc.inner_text('#opForm'), 'no class shown'); assert pc.input_value('#opName') == 'Robin Sample' and pc.is_disabled('#opGo')
            pc.fill('#opPos', 'Shelter Manager'); pc.click('#opGo'); wait(lambda: 'Robin Sample' in pc.inner_text('#chipOp'), 'not signed in')
            g = lambda f, m='VARA HF': (op(action='gate', mhz=str(f), mode=m)['gate'] or {}).get('why')
            assert [g(x) for x in (7.103, 28.12, 145.05, 6.9, 3.59, 28.4, 446.0)] == ['class', None, None, 'band', 'class', 'class', None], [g(x) for x in (7.103, 28.12, 145.05, 6.9, 3.59, 28.4, 446.0)]
            v = pe("()=>{window.__v=0;OPR.warn({why:'class',at:'7.103 MHz, VARA HF',cls:'Technician',need:'General'}).then(x=>window.__v=x)}"); wait(lambda: pc.is_visible('#txDlg'), 'no warning'); assert 'Technician' in pc.inner_text('#txL') and pc.is_visible('[data-tx=any]') and pe("()=>document.activeElement.dataset.tx") == 'hold'
            if os.environ.get('SHOT'): pc.screenshot(path=os.environ['SHOT'] + 'stop.png')
            pc.keyboard.press('Escape'); wait(lambda: pe('()=>window.__v') == 'dont', 'Escape did not mean Don\'t TX')
            pe("()=>{OPR.warn({why:'band',at:'6.9 MHz'})}"); assert not pc.is_visible('[data-tx=any]'), 'TX anyway outside the ham bands'; pc.click('[data-tx=dont]')
            op(action='in', kind='radio', call='W7GEN', name='Lee', pos='RADO'); assert g(7.103) is None and g(7.01) == 'class' and g(14.2) == 'class'
            try: op(action='in', kind='radio', call='W7ZZZ', name='Z', pos='RADO'); raise AssertionError('no class was asked for')
            except urllib.error.HTTPError as e: assert 'class' in json.load(e)['error']
            op(action='in', kind='radio', call='W7ZZZ', cls='General', name='Z', pos='RADO'); assert 'not checked' in op()['log'][0]['what']
            c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'auto': '0'}); mail = lambda o, **a: c.api('/api/winlink', {'action': 'mail', 'op': o, 'args': a})['result']
            op(action='in', kind='support', name='Sam Sample', pos='Shelter Manager'); r = mail('compose', to='W7AAA', subject='Cots', body='Need 20 cots.', who='Sam Sample, Shelter Manager', reason='The nurse asked'); assert r['review'], r
            for path, b in (('/api/agw', {'action': 'connect', 'call': 'W7AAA'}), ('/api/istx', {'send': '>x'}), ('/api/tone', {'conn': 'x'}), ('/api/groups', {'action': 'post', 'name': 'x', 'text': 'y'})):
                try: c.api(path, b); raise AssertionError(path + ' let Support transmit')
                except urllib.error.HTTPError as e: assert 'Support' in json.load(e)['error'], path
            try: mail('approve', mid=r['mid']); raise AssertionError('Support approved a message')
            except urllib.error.HTTPError as e: assert 'radio operator' in json.load(e)['error'].lower()
            f = lambda t: [x['t'] for x in op(action='check', text=t)['finds']]
            assert f('We have a patient, John Sample, born 4/12/1972, with chest pain.') == ['A birth date', 'A name with a medical condition'], f('We have a patient, John Sample, born 4/12/1972, with chest pain.')
            assert not f('Shelter 2 is at 43 people. We need 20 more cots by 22:00. Oxygen is low. Male, 54, chest pain.') and f('SSN 123-45-6789') and f('They give us a discount.')
            op(action='in', kind='radio', call='W7GEN', name='Lee', pos='RADO'); pe("()=>{go('winlink');WLM.showList('review')}"); pc.click(f"[data-wlmid='{r['mid']}']"); wait(lambda: pc.is_visible('.mcbox'), 'no review'); t = pc.inner_text('.mcbox'); assert 'Sam Sample' in t and 'The nurse asked' in t and 'Nothing found' in t, t
            pc.click('[data-wla=approve]'); wait(lambda: mail('where', mids=[r['mid']])[r['mid']]['box'] == 'out', 'not approved'); assert 'Approved' in op()['log'][0]['what']; pc.close()
        finally: c.proc.terminate(); c.proc.wait(); c.log.close()

    @check('Home and Incident, changing operators, a club call and a control operator')
    def _():
        import datetime as dt
        z = os.path.join(work, 'club.zip'); L = [('1', 'W7TST', 'G', 'DANA', 'SAMPLE'), ('2', 'KJ7TST', 'T', 'ROBIN', 'SAMPLE'), ('3', 'W7EXT', 'E', 'ALEX', 'SAMPLE'), ('4', 'W7CLB', '', '', 'SAMPLE RADIO CLUB')]
        with zipfile.ZipFile(z, 'w') as g_:
            g_.writestr('HD.dat', ''.join('|'.join(['HD', i, '', '', c, 'A', 'HA', '01/02/2025', '01/02/2035', '', '', '']) + '\r\n' for i, c, k, n, m in L)); g_.writestr('EN.dat', ''.join('|'.join(['EN', i, '', '', c, 'L', 'L1', f'{m}, {n}' if n else m, n, '', m if n else '', '', '']) + '\r\n' for i, c, k, n, m in L)); g_.writestr('AM.dat', ''.join('|'.join(['AM', i, '', '', c, k, 'D', '7', '', '']) + '\r\n' for i, c, k, n, m in L))
        lp = free(); x = Copy('inca', 'W7CLB', {'fccListUrl': 'file:' + z, 'offlineMode': 'true'}); y = Copy('incb', 'W7EXT-3', {'fccListUrl': 'file:' + z, 'offlineMode': 'true'}); y.api('/api/operator', {'action': 'list'}); op = lambda **b: x.api('/api/operator', b or None); shot = lambda p, n: p.screenshot(path=os.environ['SHOT'] + n + '.png') if os.environ.get('SHOT') else None
        def no(want, **b):
            try: op(**b); raise AssertionError(f'{b} went through')
            except urllib.error.HTTPError as e: t = json.load(e)['error']; assert want in t, t
        try:
            op(action='list'); wait(lambda: op()['fcc']['state'] == 'ready', 'no FCC list'); px = x.page(browser); e = lambda q, arg=None: ev(q, arg, px); px.wait_for_timeout(2500)
            top = lambda: e("()=>$$('#navMain .nav').filter(x=>x.offsetParent).map(x=>x.dataset.go)"); assert not px.is_visible('#opDlg') and not px.is_visible('#incBar') and not px.is_visible('[data-incb=change]'), 'Home asked who is there'; assert 'weather' in top() and 'forms' not in top(), top()
            # an incident: its name and period on every form, who's there, its own pages
            e("()=>{INC.cur=INC.learn('Old Storm').name}"); assert px.inner_text('#modeBtn') == 'Personal use'; px.click('#modeBtn'); wait(lambda: px.is_visible('#opCall'), 'did not go straight to who is there'); assert not px.is_visible('#incDlg'); px.click('[data-op=close]'); t = px.inner_text('#incBar'); assert 'No incident named yet' in t and 'Nobody is signed in' in t, t; shot(px, 'inc1b'); px.click('[data-incb=signin]'); assert 'winlink' in top() and 'forms' in top() and 'weather' not in top(), top()
            px.fill('#opCall', 'W7CLB'); wait(lambda: 'club call' in px.inner_text('#opForm'), 'a club call was taken'); assert px.is_disabled('#opGo'); no('club call', action='in', kind='radio', call='W7CLB', name='A', pos='B', cls='General')
            px.fill('#opCall', 'W7TST'); wait(lambda: 'General class' in px.inner_text('#opForm'), 'no class'); px.fill('#opPos', 'Communications Unit Leader'); px.click('#opGo'); wait(lambda: 'Dana Sample' in px.inner_text('#incBar'), 'not on the bar'); d = e("()=>{go('forms');FORMS.newForm('213');return FORMS.cur.data}"); assert not d.get('1'), 'a new form took the last incident'; e("async()=>{$('#fmPane [data-k=\"7\"]').value='Early message';await FORMS.save(false)}"); px.click('[data-incb=start]'); px.fill('#incName', 'Cedar Flood'); shot(px, 'inc1c'); px.click('#incForm [type=submit]'); wait(lambda: 'Cedar Flood' in px.inner_text('#incBar'), 'no name on the bar'); wait(lambda: e("()=>FORMS.list.some(f=>(f.data||{})['7']==='Early message'&&INC.of(f)==='Cedar Flood')"), 'the early draft did not get the name'); t = px.inner_text('#incBar'); assert 'Cedar Flood' in t and 'Period 1' in t and 'W7CLB' in t, t
            assert op()['log'][0]['what'].startswith('Signed in as Radio Operator (RADO), General'), op()['log'][0]; shot(px, 'inc2')
            d = e("()=>{go('forms');FORMS.newForm('214');return FORMS.cur.data}"); assert d['1'] == 'Cedar Flood' and d['3'] == 'Dana Sample' and d['8n'] == 'Dana Sample' and d['8p'] == 'Communications Unit Leader', d; assert e("()=>{FORMS.newForm('205');return [FORMS.cur.data['5n'],FORMS.cur.data['6n']]}").count('Dana Sample') == 1; assert not e("()=>{FORMS.newForm('206');return Object.values(FORMS.cur.data).includes('Dana Sample')}"), 'signed a form meant for another position'
            # end of the shift: what's open is saved and listed, and the next person sees the note
            e("()=>{FORMS.newForm('213');$('[data-k=\"7\"]').value='Send 40 cots'}"); px.click('[data-incb=change]'); wait(lambda: px.is_visible('#hvNote'), 'no handover'); assert 'Not finished and not saved' in px.inner_text('#opForm'); shot(px, 'inc3'); px.fill('#hvNote', 'Shelter 2 is waiting on cots.'); px.click('[data-op=next]')
            wait(lambda: px.is_visible('#opCall'), 'no sign-in'); assert op()['op']['name'] == 'Dana Sample', 'signed out before the next person was in'; px.fill('#opCall', 'KJ7TST'); wait(lambda: 'Technician class' in px.inner_text('#opForm'), 'no class'); px.fill('#opPos', 'Radio Operator'); px.click('#opGo')
            wait(lambda: 'on duty, Robin' in px.inner_text('#opForm'), 'the next person was not told'); t = px.inner_text('#opForm'); assert 'waiting on cots' in t and '2 forms not sent yet' in t, t; shot(px, 'inc4'); px.click('[data-op=got]'); wait(lambda: op()['hand'] is None, 'the note stayed'); assert 'Took over from Dana Sample (W7TST)' in op()['log'][0]['what'], op()['log'][0]
            # the control operator's class counts, only while they're here
            g = lambda f: (op(action='gate', mhz=str(f), mode='VARA HF')['gate'] or {}).get('why'); assert g(7.103) == 'class'; no('has to be here', action='ctl', call='W7EXT', name='Alex Sample'); no('club call', action='ctl', call='W7CLB', name='X', here=True, cls='Extra')
            px.click('[data-incb=duty]'); px.click('[data-duty=add]'); px.fill('#dtCall', 'W7EXT'); wait(lambda: 'Extra class' in px.inner_text('#dutyForm'), 'no class'); assert px.input_value('#dtName') == 'Alex Sample' and px.is_disabled('#dtOn'); px.check('#dtHere'); px.click('#dtOn'); wait(lambda: op()['ctl'], 'not on duty'); assert g(7.103) is None and g(14.01) is None and g(6.9) == 'band'
            # a club has no class: the trustee's says whether a second call is added
            assert op()['ident']['club'] and op()['ident']['need'] == 'trustee', op()['ident']; px.select_option('#dtTrustee', 'General'); wait(lambda: op()['ident']['say'] == 'W7CLB/W7EXT', op()['ident']); wait(lambda: 'W7CLB/W7EXT' in px.inner_text('#dutyForm'), 'not shown'); assert 'Alex Sample, W7EXT' in px.inner_text('#incBar'); shot(px, 'inc5'); op(action='station', trustee='Extra'); assert op()['ident']['say'] == 'W7CLB'; px.click('[data-duty=close]')
            # Support writes, and the control operator approves it at the same computer
            x.api('/api/winlink', {'action': 'settings', 'call': 'W7CLB', 'auto': '0'}); mail = lambda o, **a: x.api('/api/winlink', {'action': 'mail', 'op': o, 'args': a})['result']
            op(action='in', kind='support', name='Sam Sample', pos='Shelter Manager'); assert op()['ctl'], 'the control operator went with the operator'; r = mail('compose', to='W7AAA', subject='Cots', body='Need 20.'); assert r['review']; mail('approve', mid=r['mid']); lg = op()['log'][0]; assert 'Approved' in lg['what'] and lg['ctl'] == 'Alex Sample (W7EXT)' and lg['role'] == 'Support', lg
            op(action='ctlOff'); r = mail('compose', to='W7AAA', subject='Water', body='Need 20.')
            try: mail('approve', mid=r['mid']); raise AssertionError('Support approved it alone')
            except urllib.error.HTTPError as er: assert 'radio operator' in json.load(er)['error'].lower()
            # left without a relief: the note waits, and a full sign-in shows it
            op(action='leave', note='Back at 20:00'); assert op()['op'] is None and op()['wait'] and op()['hand'] is None; op(action='in', kind='radio', call='W7TST', name='Dana', pos='RADO'); assert op()['hand']['text'] == 'Back at 20:00'; op(action='handDone')
            # linked: asked to join, follows the period, takes the Control Station
            py_ = y.page(browser); y2 = lambda q, arg=None: ev(q, arg, py_); e("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=c=>{window.__code=c.code;f(c)}}"); x.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'EOC', 'port': lp}); y.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Shelter 2', 'port': free()}); time.sleep(1.5)
            tok = y.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': lp})['token']; code = wait(lambda: e('()=>window.__code'), 'no pairing code'); y.api('/api/links', {'action': 'code', 'token': tok, 'code': code}); wait(lambda: y.api('/api/links').get('linkedCount') == 1, 'not linked')
            wait(lambda: py_.is_visible('#incAsk'), 'the linked station was not asked', 60); assert 'Cedar Flood' in py_.inner_text('#incAsk'); shot(py_, 'inc6'); py_.click('[data-inca=join]'); wait(lambda: y.api('/api/incident')['mode'] == 'incident', 'did not join'); wait(lambda: py_.is_visible('#hvPos'), 'did not ask if it is them'); t = py_.inner_text('#opForm'); assert 'Is this you?' in t and 'Alex Sample' in t and 'W7EXT' in t, t; shot(py_, 'inc8'); py_.fill('#hvPos', 'Communications Technician'); py_.click('[data-op=me]'); wait(lambda: (y.api('/api/operator')['op'] or {}).get('call') == 'W7EXT', 'one click did not sign in'); assert y.api('/api/operator')['op']['pos'] == 'Communications Technician'; assert y.api('/api/incident')['inc']['name'] == 'Cedar Flood'
            now = dt.datetime.now(); D = lambda h: (now + dt.timedelta(hours=h)); per = {'df': D(-3).strftime('%Y-%m-%d'), 'tf': D(-3).strftime('%H:%M'), 'dt': D(5).strftime('%Y-%m-%d'), 'tt': D(5).strftime('%H:%M')}; x.api('/api/incident', {'action': 'period', 'per': per}); wait(lambda: y.api('/api/incident')['inc']['n'] == 2 and y.api('/api/incident')['inc']['per'] == per, 'did not follow the period', 60)
            x.api('/api/links', {'action': 'nc', 'op': 'become', 'on': 'true'}); wait(lambda: (x.api('/api/links')['nc'] or {}).get('me'), 'not the Control Station'); yid = y.api('/api/links')['id']; x.api('/api/links', {'action': 'nc', 'op': 'give', 'on': yid}); wait(lambda: (y.api('/api/links')['nc'] or {}).get('me'), 'not handed over', 60)
            # a period that ended asks whether it's still the same person, once
            per.update(dt=D(-1).strftime('%Y-%m-%d'), tt=D(-1).strftime('%H:%M')); x.api('/api/incident', {'action': 'period', 'per': per}); e("()=>{OPR.st.op.since=Date.now()-7*36e5}"); wait(lambda: px.is_visible('#opDlg') and 'Still you, Dana' in px.inner_text('#opForm'), 'nobody asked', 30); shot(px, 'inc7'); px.click('[data-op=mine]'); assert px.is_visible('[data-incb=next]'); px.wait_for_timeout(6000); assert not px.is_visible('#opDlg'), 'asked twice'
            px.click('#modeBtn'); wait(lambda: px.is_visible('#incDlg'), 'no question'); px.uncheck('#incPack'); px.click('#incForm [type=submit]'); wait(lambda: x.api('/api/incident')['mode'] == 'home' and op()['op'] is None, 'not Home'); assert y.api('/api/incident')['mode'] == 'incident', 'the linked station was pulled along'; wait(lambda: not px.is_visible('#incBar'), 'the bar stayed')
            op(action='in', kind='radio', call='W7TST', name='Dana Sample', pos='Radio Operator'); px.wait_for_timeout(500); n = len(op()['log']); px.click('#modeBtn'); wait(lambda: px.is_visible('#hvPos'), 'did not confirm'); assert 'Dana Sample' in px.inner_text('#opForm'); px.click('[data-op=me]'); wait(lambda: not px.is_visible('#opDlg'), 'still asking'); assert len(op()['log']) == n, 'signed in twice'
            px.click('#modeBtn'); px.click('#incForm [type=submit]'); wait(lambda: x.api('/api/incident')['mode'] == 'home', 'not back'); op(action='in', kind='radio', call='W7TST', name='Dana Sample', pos='Radio Operator'); px.wait_for_timeout(500); px.click('#modeBtn'); wait(lambda: px.is_visible('[data-op=other]'), 'no choice'); px.click('[data-op=other]'); wait(lambda: px.is_visible('#opCall') and op()['op'] is None, 'someone else could not sign in')
        finally:
            for c in (x, y): c.proc.terminate(); c.proc.wait(); c.log.close()

    if os.name != 'nt':   # its pretend Pat is a shell script
        @check('SHARES: a form from a linked station, reviewed or always allowed, sent on its channels')
        def _():
            CALL, GW, FQ = 'NCS999', 'NCS111', '5.7771'; lp = free(); x = Copy('sha', 'W7SHA-1', {'sharesNoCat': 'true'}); y = Copy('shb', 'W7SHB-1'); mo = []
            try:
                pat = os.path.join(x.dir, 'pat'); py = os.path.join(x.dir, 'pat.py'); open(py, 'w').write(PAT_ARDOP); open(pat, 'w').write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(pat, 0o755)
                x.api('/api/connections', {'list': [{'id': 'hf1', 'name': 'HF radio', 'radio': 'other', 'iface': 'sound', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}]}); x.api('/api/winlink', {'action': 'settings', 'patPath': pat, 'auto': '0'})
                port = x.api('/api/connections')['status']['hf1:ardop']['port']; m = ArdopModem(port, gateway=GW); m.quiet = 2; mo.append(m); sh = lambda **b: x.api('/api/shares', b or None)
                sh(action='setup', call=CALL, conn='hf1', org='Test', ok=True); row = {'when': 'Day', 'mhz': FQ, 'sb': 'USB', 'mode': 'ardop', 'gw': 'NCS222'}
                sh(action='plan', plan=[{**row, 'name': 'State EOC'}, {**row, 'name': 'State EOC', 'when': 'Night', 'gw': GW}, {**row, 'name': 'Logistics', 'gw': GW}])
                px, py_ = x.page(browser), y.page(browser); ex = lambda s, arg=None: ev(s, arg, px); ey = lambda s, arg=None: ev(s, arg, py_)
                ex("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}"); x.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Radio Room', 'port': lp}); y.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Shelter 2', 'port': free()}); time.sleep(1.5)
                tok = y.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': lp})['token']; code = wait(lambda: ex('()=>window.__code'), 'no pairing code'); y.api('/api/links', {'action': 'code', 'token': tok, 'code': code})
                far = wait(lambda: y.api('/api/shares')['far'], 'the other station never heard about the channels', 40)[0]; assert far['open'] and far['chans'] == ['State EOC', 'Logistics'], far; sid = y.api('/api/links')['id']
                y.api('/api/operator', {'action': 'in', 'kind': 'support', 'name': 'Robin Sample', 'pos': 'Shelter Manager'})
                def hand(ch, subj):
                    ey("()=>SHR.load()"); py_.wait_for_timeout(400); ey("s=>{go('forms');FORMS.newForm('213');}", subj); wait(lambda: py_.is_visible('#fmTo'), 'no form'); ey("([c,s])=>{$('#fmPane [data-k=\"4\"]').value=s;$('#fmPane [data-k=\"7\"]').value='Request 200 gallons.';$('#fmTo').value='sh:'+c;$('#fmTo').onchange()}", [ch, subj]); assert py_.inner_text('#fmSend') == 'Hand it to the SHARES Control Station'; py_.click('#fmSend')
                    i = wait(lambda: next((z['id'] for z in y.api('/api/forms')['list'] if z.get('via') == 'sh' and subj in z['subject']), None), 'not kept as sent'); wait(lambda: any(z['id'] == i for z in sh()['queue']), 'it never got there'); return i
                q = lambda i: next(z for z in sh()['queue'] if z['id'] == i); f = lambda i: next(z for z in y.api('/api/forms')['list'] if z['id'] == i)
                i = hand('Logistics', 'Fuel'); assert q(i)['state'] == 'review' and 'Robin Sample' in q(i)['by']; wait(lambda: 'review it first' in py_.inner_text('#fmPane .fwl'), 'the writer is not told')
                try: sh(action='send', id=i, chan=sh()['plan'][2]['id']); raise AssertionError('sent before it was approved')
                except urllib.error.HTTPError as e: assert 'Approve' in json.load(e)['error']
                sh(action='back', id=i, note='Add a phone number'); wait(lambda: f(i)['dir'] == 'draft' and f(i)['shNote'] == 'Add a phone number', 'not a draft again')
                i = hand('Logistics', 'Cots'); sh(action='move', id=i, ch='State EOC', station=''); wait(lambda: f(i)['sh_ch'] == 'State EOC', 'the writer was not told of the move'); sh(action='approve', id=i); p = sh()['plan']
                sh(action='send', id=i, chan=p[0]['id']); wait(lambda: q(i)['state'] == 'ready' and q(i)['tries'], 'no result', 60); assert q(i)['tries'][0]['why'] == 'No answer.', q(i)['tries']
                sh(action='send', id=i, chan=p[1]['id']); wait(lambda: q(i)['state'] == 'sent', f"not sent: {q(i)['tries']}", 60); wait(lambda: f(i)['shState'] == 'sent', 'the writer was not told')
                sh(action='options', station=sid, rv='always'); i = hand('State EOC', 'Water'); wait(lambda: q(i)['state'] == 'sent', f"did not go by itself: {q(i)}", 90); assert [t['ok'] for t in q(i)['tries']] == [False, True] and 'always allowed' in ' '.join(l['what'] for l in x.api('/api/operator')['log'])
                if os.environ.get('SHOT'): ex("()=>go('shares')"); px.wait_for_timeout(1200); px.screenshot(path=os.environ['SHOT'] + 'shares.png', full_page=True); py_.screenshot(path=os.environ['SHOT'] + 'shform.png')
                x.api('/api/operator', {'action': 'in', 'kind': 'radio', 'name': 'Pat', 'pos': 'RADO'}); s = sh(); assert not s['open'] and 'mhz' not in json.dumps(s['plan']) and not s['inbox'], 'signing in as someone else left SHARES open'
                i = hand('Logistics', 'Later'); time.sleep(2); assert q(i)['state'] == 'ready' and 'subject' not in q(i), q(i)
                try: sh(action='unlock', call='NCS000'); raise AssertionError('a wrong call sign opened it')
                except urllib.error.HTTPError as e: assert 'call sign' in json.load(e)['error']
                sh(action='unlock', call=CALL.lower()); wait(lambda: q(i)['state'] == 'sent', 'it did not go once SHARES was opened', 60)
                # 3.78.1: leaving in a hurry. Go Mobile takes SHARES only when it's open and asked for; a backup never does
                import base64; w = Copy('shc', 'W7SHC-1'); bk = lambda c, **b: c.api('/api/backup', b); PW = 'a long password 12'
                try:
                    sh(action='options', station=sid, rv='each'); i = hand('Logistics', 'Leaving'); bk(w, action='openFile', data=bk(x, action='sealed', password=PW)['data'], password=PW, apply=True); assert not w.api('/api/shares')['set'] and not os.path.exists(os.path.join(w.dir, 'data', 'shares', 'plan.dat')) and not os.path.exists(os.path.join(w.dir, 'shares', 'plan.dat')), 'a backup carried SHARES'
                    ex("()=>{go('setup');void SECB.mobile()}"); wait(lambda: px.is_visible('#pwDlgS'), 'not offered'); assert px.is_checked('#gmShares'); px.fill('#pwDlg1', 'short pass'); px.fill('#pwDlg2', 'short pass'); px.click('#pwDlgYes'); assert '12 characters' in px.inner_text('#pwDlgE')
                    if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'shgo.png')
                    px.click('#pwDlgNo')
                    for bad in ({'password': 'short pass'},):
                        try: bk(x, action='mobile', shares=True, **bad); raise AssertionError('a short password was taken')
                        except urllib.error.HTTPError as e: assert '12 characters' in json.load(e)['error']
                    r = bk(x, action='mobile', password=PW, shares=True); raw = open(r['path'], 'rb').read(); os.remove(r['path']); assert CALL.encode() not in raw
                    n = bk(w, action='openFile', data=base64.b64encode(raw).decode(), password=PW, apply=True)['notes']; assert any('SHARES' in t and '1 form' in t for t in n) and CALL not in str(n), n
                    s = w.api('/api/shares'); assert s['set'] and not s['open'] and FQ not in json.dumps(s) and s['queue'][0]['state'] == 'review', s; w.api('/api/shares', {'action': 'unlock', 'call': CALL}); s = w.api('/api/shares'); assert s['open'] and [str(c['mhz']) for c in s['plan']] == [FQ] * 3 and 'Leaving' in s['queue'][0]['subject'], s['plan']
                    sh(action='lock')
                    try: bk(x, action='mobile', password=PW, shares=True); raise AssertionError('taken while SHARES was closed')
                    except urllib.error.HTTPError as e: assert 'closed' in json.load(e)['error']
                    sh(action='unlock', call=CALL)
                finally: w.proc.terminate(); w.proc.wait(); w.log.close()
                # nothing from the plan leaves this computer or shows in the log
                hide = [CALL, GW, 'NCS222', FQ, '5777.1']; seen = {'the log': open(os.path.join(x.dir, 'studio.log'), encoding='utf-8', errors='replace').read(), 'the report': x.api('/api/report')['text'], 'the operators log': json.dumps(x.api('/api/operator')), 'the session details': json.dumps(x.api('/api/winlink')), 'the other station': y.tail() + json.dumps(y.api('/api/links')) + json.dumps(y.api('/api/forms')) + json.dumps(y.api('/api/shares')), 'a backup': json.dumps(json.load(open(os.path.join(x.dir, 'settings.json'))))}
                for where, t in seen.items():
                    for h in hide: assert h not in t, f'{h} is in {where}: ...{t[max(0, t.find(h) - 120):t.find(h) + 40]}'
                for d, _, fs in os.walk(os.path.join(y.dir)):
                    for n in fs:
                        t = open(os.path.join(d, n), 'rb').read(); assert not any(h.encode() in t for h in hide), n
                px.close(); py_.close()
            finally:
                for m in mo: m.close()
                for c in (x, y): c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('license warning: Hold for higher class goes to a Control Station with that class')
    def _():
        lp = free(); x = Copy('ha', 'W7GEN-1', {'fccListUrl': 'x'}); y = Copy('hb', 'W7TEC-1', {'offlineMode': 'true'})
        try:
            for c, call in ((x, 'W7GEN'), (y, 'W7TEC')): c.api('/api/winlink', {'action': 'settings', 'call': call, 'auto': '0'})
            px, py_ = x.page(browser), y.page(browser); ev("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}", None, px); x.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'EOC', 'port': lp}); y.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Shelter 2', 'port': free()}); time.sleep(1.5)
            tok = y.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': lp})['token']; code = wait(lambda: ev('()=>window.__code', None, px), 'no pairing code'); y.api('/api/links', {'action': 'code', 'token': tok, 'code': code}); wait(lambda: y.api('/api/links').get('linkedCount') == 1, 'not linked'); ev("()=>document.querySelectorAll('dialog[open]').forEach(d=>d.close())", None, px)
            y.api('/api/operator', {'action': 'in', 'kind': 'radio', 'call': 'W7TEC', 'cls': 'Technician', 'name': 'Robin', 'pos': 'RADO'}); x.api('/api/operator', {'action': 'in', 'kind': 'radio', 'call': 'W7GEN', 'cls': 'General', 'name': 'Pat', 'pos': 'COML'})
            mail = lambda c, o, **a: c.api('/api/winlink', {'action': 'mail', 'op': o, 'args': a})['result']; mid = mail(y, 'compose', to='W7AAA', subject='Cots', body='Need 20 cots.', who='Robin, RADO')['mid']
            y.api('/api/connections', {'list': [{'id': 'hf1', 'name': 'HF radio', 'radio': 'other', 'iface': 'sound', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}]})
            ev("()=>{go('winlink');void WLM.status().then(()=>WLM.connect('ardop:///W7GW-10?freq=7103','W7GW-10','ardop:hf1'))}", None, py_); wait(lambda: py_.is_visible('#txDlg'), 'no warning before a session'); assert '7.103 MHz' in py_.inner_text('#txL') and 'General' in py_.inner_text('#txL'); py_.click('[data-tx=hold]')
            wait(lambda: mail(y, 'where', mids=[mid])[mid]['box'] == 'review', 'not held'); assert not y.api('/api/winlink')['busy']; wait(lambda: px.is_visible('#heldBar') and '1 message needs your license class' in px.inner_text('#heldBar'), 'the General was not told', 40)
            if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'held.png')
            px.click('[data-opnc]'); got = lambda: next((z for z in mail(x, 'list', box='review')['list'] if z['subject'] == 'Cots'), None); r = wait(got, 'it was not handed over', 90); assert r['mid'] == mid and r['held']['need'] == 'General' and 'Robin' in r['who'], r
            mail(x, 'approve', mid=mid); assert mail(y, 'where', mids=[mid])[mid]['box'] == 'out', 'the writer lost track of it'; px.close(); py_.close()
        finally:
            for c in (x, y): c.proc.terminate(); c.proc.wait(); c.log.close()

    @check('one sender: linked stations send each aircraft once, unless they are out of each other\'s range')
    def _():   # the rule itself, on pretend neighbors: who sends, by which way
        T = lambda **k: a.api('/api/lend', {'action': 'testOne', **k})['how']; me = a.api('/api/links')['id']; a.api('/api/lend', {'action': 'testOne', 'heard': 'W7EOC>APRS:>x', 'st': {'id': 'x', 'one': {}}, 'hex': 'z', 'via': 'rf'})   # this station hears W7EOC
        near = {'id': '0000', 'name': 'EOC', 'call': 'W7EOC', 'one': {'tx': 5, 'rx': True, 'hears': [], 'acs': {'A1': 'rf'}}}
        assert T(st=near, hex='A1', via='rf') == '', 'both sent, though this station hears it'; assert T(st=near, hex='A2', via='rf') == 'rf', 'one the other does not have was left out'
        assert T(st={**near, 'call': 'W7FAR'}, hex='A1', via='rf') == 'rf', 'out of range, but it was not sent here'; assert T(st={**near, 'one': {**near['one'], 'acs': {'A1': 'is'}}}, hex='A1', via='both') == 'rf', 'two copies to APRS-IS'

    @check('an aircraft leaves the map even when the window missed that it was gone')
    def _():
        ev("()=>{const now=Date.now();ADSB.onEvent({planes:[{hex:'A0359B',call:'N112WF',lat:47.6,lon:-123.1,last:now}],gone:[],ts:now});ADSB.onEvent({planes:[{hex:'A0359C',call:'N1NEW',lat:47.6,lon:-123.2,last:now}],gone:[],ts:now});SHIPS.onEvent({ships:[{mmsi:'366000111',lat:47.6,lon:-122.4}],gone:[],ts:now});MAP.ents['ac:A0359B'].at-=32017e3}")
        ev("()=>LEFTOVER.sweep()"); assert ev("()=>['ac:A0359B','ac:A0359C','sh:366000111'].map(k=>!!MAP.ents[k])") == [False, True, True], ev("()=>Object.keys(MAP.ents)")
        ev("()=>LEFTOVER.sweep(Date.now()+26*60e3)"); assert not ev("()=>Object.values(MAP.ents).some(e=>e.ac||e.ship)")

    @check('APRS radios are shared, for any number of stations: each one sends, or hears one that does')
    def _():
        import random
        n = lambda id, hears=(), tx=5, rx=True: {'id': id, 'name': id, 'call': 'W' + id, 'one': {'tx': tx, 'rx': rx, 'hears': ['W' + h for h in hears], 'acs': {}}}
        T = lambda *l: a.api('/api/lend', {'action': 'testNet', 'l': list(l)}); who = lambda *l: T(*l)['who']
        assert who() == [] and who(n('A')) == ['A'], 'one radio: everybody uses it'; assert who(n('A', 'B'), n('B', 'A')) == ['A'], 'both sent, though they hear each other'; assert who(n('A'), n('B')) == ['A', 'B'], 'out of range, but only one sent'
        assert who(n('A', 'B'), n('B', 'AC'), n('C', 'BD'), n('D', 'C')) == ['B', 'D'], 'a chain: the far end was missed'; assert who(n('A', 'B'), n('B')) == ['B'], 'only one way: the one that is heard sends'
        t = T(*[n(f'S{i}') for i in range(12)]); assert len(t['who']) == 12 and set(t['turns']) == {0}, 'a dozen low stations in separate valleys all send, at once'; t = T(*[n(f'S{i}', tx=0) for i in range(4)]); assert t['turns'] == [0, 1, 2, 3], 'not known yet: they take turns'
        assert T(n('A'), n('B', 'AC'), n('C'))['turns'] != [0, 0] and len(who(n('A'), n('X', 'AC'), n('C'))) == 2, 'two that one in between hears sent at once'
        r = random.Random(7)
        for size in (5, 40, 120):   # stations scattered over 100 by 100 miles, each heard as far as its height allows
            P = {f'N{i}': (r.random() * 100, r.random() * 100, r.choice([8, 8, 8, 15, 45])) for i in range(size)}; hears = lambda x, y: x != y and ((P[x][0] - P[y][0]) ** 2 + (P[x][1] - P[y][1]) ** 2) ** .5 <= P[y][2]
            t0 = time.time(); go = who(*[n(x, [y for y in P if hears(x, y)]) for x in P]); took = time.time() - t0
            assert all(x in go or any(hears(x, y) for y in go) for x in P), f'{size}: somebody was missed'; assert len(go) < size or size == 5; assert not any(hears(go[k], go[m]) for k in range(len(go)) for m in range(k)), f'{size}: one sent although it hears an earlier sender'; assert took < 2, f'{size} stations took {took:.1f} s'

    if os.name != 'nt' and shutil.which('direwolf'):
        @check('a station with no radio sends APRS through a linked one, under its own callsign')
        def _():
            lp, up = free(), free(); x = Copy('na', 'W7RAD-1', conf=f'ADEVICE UDP:{up} null\nCHANNEL 0\nMODEM 1200\nAGWPORT {free()}\nKISSPORT {free()}'); y = Copy('nb', 'W7TST-3')
            try:
                dw = os.path.join(x.dir, 'tools', 'direwolf'); os.remove(dw); open(dw, 'w').write(f'#!/bin/sh\nexec stdbuf -oL {shutil.which("direwolf")} "$@"\n'); os.chmod(dw, 0o755); px, py_ = x.page(browser), y.page(browser)
                ev("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}", None, px); x.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'EOC', 'port': lp}); y.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Shelter 2', 'port': free()}); time.sleep(1.5)
                tok = y.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': lp})['token']; code = wait(lambda: ev('()=>window.__code', None, px), 'no pairing code'); y.api('/api/links', {'action': 'code', 'token': tok, 'code': code}); wait(lambda: y.api('/api/links').get('linkedCount') == 1, 'not linked')
                [x.api('/api/stop', {'job': j['job']}) for j in x.api('/api/jobs')]; time.sleep(1); wait(lambda: not ev('()=>RFON()', None, py_), 'the radio that started by itself is still there', 40)
                rf = lambda: [p for p in ev("()=>TNC.packets.filter(p=>p.dir==='tx').map(p=>p.raw)", None, px)]; ev("()=>{go('messages');MSG.conv('W7AAA').via='rf';MSG.cur='W7AAA';MSG.send('W7AAA','Hello')}", None, py_); py_.wait_for_timeout(800); assert not ev("()=>MSG.convs['W7AAA'].items.length", None, py_), f"sent with no radio anywhere: {ev('()=>[MSG.via(MSG.cur),JSON.stringify(MSG.convs[MSG.cur].items)]', None, py_)}"
                x.api('/api/aprsnet', {'share': False}); wait(lambda: not y.api('/api/aprsnet')['any'], 'still shared', 40)
                y.api('/api/operator', {'action': 'in', 'kind': 'support', 'name': 'Sam Sample', 'pos': 'EOC'}); r = y.api('/api/objects', {'name': 'EARLY', 'lat': 47.62, 'lon': -122.6, 'sym': '/!', 'comment': 'Slide', 'every': 30, 'path': 'WIDE2-1', 'via': 'rf'}); assert r['published'] and r['onAir'] is False, r; y.api('/api/operator', {'action': 'out'}); time.sleep(3); x.api('/api/aprsnet', {'share': True})
                x.api('/api/run', {'tool': 'direwolf', 'args': ['-t', '0', '-c', os.path.join(x.dir, 'tools', 'direwolf.conf')]}); wait(lambda: ev('()=>RFON()', None, py_), 'the linked radio never showed', 60); wait(lambda: y.api('/api/aprsnet')['any'], 'the program does not see it')
                ev("()=>{MSG.send('W7AAA','Need cots')}", None, py_); wait(lambda: any(l.startswith('W7TST-3>APDW18,W7RAD-1*,WIDE1-1,WIDE2-1::W7AAA    :Need cots{') for l in rf()), f'not transmitted: {rf()}', 30); assert 'through EOC' in ev("()=>MSG.convs['W7AAA'].items[0].note", None, py_)
                y.api('/api/objects', {'name': 'SHELTER2', 'lat': 47.5, 'lon': -122.6, 'sym': '/h', 'comment': 'Open', 'every': 30, 'via': 'rf', 'path': 'WIDE2-1', 'from': 'W7TST-3'}); wait(lambda: any('W7RAD-1*' in l and ';SHELTER2 *' in l for l in rf()), f'the object was not transmitted: {rf()}', 40); assert sum(';SHELTER2 *' in l for l in rf()) == 1, rf()
                
                wait(lambda: any(l.startswith('W7RAD-1>') and ';EARLY    *' in l for l in rf()), f'an object added before there was a radio never went out: {rf()}', 120)
                y.api('/api/operator', {'action': 'in', 'kind': 'support', 'name': 'Sam Sample', 'pos': 'EOC'}); wait(lambda: y.api('/api/links')['nc'] is None, 'there is a Control Station')
                ev("()=>{go('map');OBJ.open(null,47.61,-122.65);$('#oName').value='ROAD1';$('#oComment').value='Closed, tree down'}", None, py_); assert 'under its callsign' in py_.inner_text('#objWhere'); ev("()=>OBJ.save({name:'ROAD1',lat:47.61,lon:-122.65,sym:'/!',comment:'Closed, tree down',every:30,via:'rf',path:'WIDE2-1'})", None, py_)
                on = lambda g, nm='ROAD1': ev("n=>Object.values(MAP.ents).some(e=>e.obj&&e.label===n&&!e.dead)", nm, g); wait(lambda: on(px) and on(py_), 'not on both maps', 20); wait(lambda: any(l.startswith('W7RAD-1>') and ';ROAD1    *' in l for l in rf()), f'not on the air under the radio station\'s callsign: {rf()}', 40)
                y.api('/api/objects', {'delete': 'ROAD1'}); wait(lambda: any(';ROAD1    _' in l for l in rf()), 'its removal did not go out', 40); wait(lambda: not on(px), 'still on the map')
                y.api('/api/objects', {'import': [{'name': f'TREE{i}', 'lat': 47.6 + i / 100, 'lon': -122.6, 'sym': '/!', 'comment': 'Down', 'every': 0, 'path': '', 'via': 'rf'} for i in range(3)]}); wait(lambda: all(on(px, f'TREE{i}') for i in range(3)), 'a list from Support is not on the maps', 20)
                P = lambda info, **k: x.api('/api/lend', {'action': 'testPass', 'src': 'W7FAR', 'path': 'WIDE2-1', 'info': info, **k}); P(':W7AAA    :first', turn=2); P(':W7AAA    :second', turn=2); x.api('/api/lend', {'action': 'testOne', 'heard': 'W7FAR>APRS,W7UP-1*::W7AAA    :first', 'st': {'id': 'x', 'one': {}}, 'hex': 'z', 'via': 'rf'})
                wait(lambda: any(l.endswith(' :second') for l in rf()), 'the waiting packet was not sent', 40); assert not any(l.endswith(' :first') for l in rf()), 'sent again, though the radio heard it from another station'
                [P(f':W7AAA    :pile {i}') for i in range(12)]; wait(lambda: sum(' :pile' in l for l in rf()) == 12, f'some of a pile were dropped: {rf()[-12:]}', 90)
                try: y.api('/api/aprsnet', {'info': ':W7AAA    :Hi{9'}); raise AssertionError('Support sent an APRS message')
                except urllib.error.HTTPError as e: assert 'Support' in json.load(e)['error']
                y.api('/api/operator', {'action': 'out'}); n = len(rf()); x.api('/api/aprsnet', {'share': False}); wait(lambda: not y.api('/api/aprsnet')['any'], 'still shared', 40)
                try: y.api('/api/aprsnet', {'info': ':W7AAA    :Again{9'}); raise AssertionError('sent through a radio that is not shared')
                except urllib.error.HTTPError as e: assert 'No APRS radio' in json.load(e)['error']
                assert len(rf()) == n; px.close(); py_.close()
            finally:
                for c in (x, y): c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    if os.name != 'nt':   # its pretend Pat is a shell script
        @check('shared radio: a linked station connects through it, with permission, and Stop')
        def _():
            lp = free(); x = Copy('ra', 'W7RAD-1', {'lendNoCat': 'true'}); y = Copy('rb', 'W7TST-1'); mo = []
            try:
                pat = os.path.join(y.dir, 'pat'); py = os.path.join(y.dir, 'pat.py'); open(py, 'w').write(PAT_ARDOP); open(pat, 'w').write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(pat, 0o755)
                x.api('/api/connections', {'list': [{'id': 'hf1', 'name': 'HF radio', 'radio': 'other', 'iface': 'sound', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}]}); y.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'patPath': pat, 'auto': '0'}); y.api('/api/winlink', {'action': 'setPassword', 'password': 'SECRET12'})
                m = ArdopModem(x.api('/api/connections')['status']['hf1:ardop']['port']); m.quiet = 20; mo.append(m); px = x.page(browser)
                ev("()=>{const f=LINK.showCode.bind(LINK);LINK.showCode=e=>{window.__code=e.code;f(e)}}", None, px); x.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'Shelter 2', 'port': lp}); y.api('/api/links', {'action': 'on', 'on': 'true', 'name': 'EOC', 'port': free()}); time.sleep(1.5)
                tok = y.api('/api/links', {'action': 'pair', 'addr': '127.0.0.1', 'port': lp})['token']; code = wait(lambda: ev('()=>window.__code', None, px), 'no pairing code'); y.api('/api/links', {'action': 'code', 'token': tok, 'code': code})
                wl = lambda: y.api('/api/winlink'); far = lambda: next((p for p in wl()['paths'] if p.get('far')), None); time.sleep(3); assert not far(), 'shared before anyone said so'
                x.api('/api/lend', {'action': 'share', 'conn': 'hf1', 'share': 'ask'}); p = wait(far, 'the shared radio never showed', 40); assert p['name'] == 'ARDOP on HF radio at Shelter 2' and 'asked' in p['note'], p
                # its sharing line on the radio's card: one, however often it's refreshed, and none while the card is rolled up
                ev("()=>go('setup')", None, px); wait(lambda: ev('()=>CF.loaded', None, px), 'Configuration does not load'); px.click('[data-cfg=radio]'); sel = '#connList .conn-card[data-conn=hf1]'; wait(lambda: px.locator(sel + ' [data-lshare]').count() > 0, 'no sharing line'); ev("()=>{for(let i=0;i<4;i++)LENDR.cards()}", None, px); assert px.locator(sel + ' [data-lshare]').count() == 1, 'the sharing line is there more than once'; assert px.input_value(sel + ' [data-lshare]') == 'ask'
                ev("s=>document.querySelector(s).classList.add('rolled')", sel, px); assert not px.is_visible(sel + ' [data-lshare]'), 'it shows on a rolled-up card'
                call = lambda gw: y.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': p['id'], 'url': 'ardop:///' + gw + '?freq=3590', 'gw': gw}}); loan = lambda: x.api('/api/lend')['loan']; ev("()=>document.querySelectorAll('dialog[open]').forEach(d=>d.close())", None, px)
                call('W7GW-10'); wait(lambda: loan(), 'never asked', 30); wait(lambda: px.is_visible('[data-lend=allow]'), 'no question on screen'); assert 'EOC wants to use your HF radio' in px.inner_text('#lendBar') and not m.log, m.log
                if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'lend.png')
                px.click('[data-lend=allow]'); wait(lambda: m.sent and not wl()['busy'], f"no session: {wl()['lastResult']}", 90); assert m.sent == bytes(range(256)) * 12, len(m.sent); assert 'MYCALL W7TST' in m.log and 'via W7GW-10' in wl()['lastResult'], wl()['lastResult']
                wait(lambda: loan() is None and not x.api('/api/winlink')['busy'], 'the radio was not given back', 30); assert 'started using' in json.dumps(x.api('/api/operator')['log'])
                call('W7GW-10'); wait(lambda: loan(), 'never asked again', 30); x.api('/api/lend', {'action': 'deny'}); wait(lambda: 'not now' in wl()['lastResult'], f"{wl()['lastResult']}", 30)
                x.api('/api/lend', {'action': 'share', 'conn': 'hf1', 'share': 'on'}); wait(lambda: far() and far()['ready'] and 'asked' not in far()['note'], 'still asks', 30); n = len(m.log); call('W7NONE-1'); wait(lambda: any('ARQCALL' in l for l in m.log[n:]), f'never called: {wl()["lastResult"]}', 60)
                x.api('/api/lend', {'action': 'stop'}); wait(lambda: 'ABORT' in m.log[n:] or 'DISCONNECT' in m.log[n:], 'the modem was not stopped', 20); wait(lambda: not wl()['busy'], 'the other station still waits', 40); assert 'stopped it' in wl()['lastResult'], wl()['lastResult']; px.close()
            finally:
                for m in mo: m.close()
                for c in (x, y): c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('linked copies: the whole map comes over at once, newest wins, and hidden stays hidden')
    def _():
        # three copies already paired with each other, in a ring
        import base64; names = ('ma', 'mb', 'mc'); port = {n: free() for n in names}; lid = {n: str(i) * 16 for i, n in enumerate(names, 1)}; call = {'ma': 'W7TST-10', 'mb': 'W7TST-11', 'mc': 'W7TST-12'}
        key = lambda a, b: base64.b64encode((''.join(sorted((a, b))) * 16).encode()[:32]).decode()
        def cfg(n, **o): return {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': call[m], 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key(n, m), 'Encrypt': m == 'mc', 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}} for m in names if m != n]), **o}
        # each of 300 ships speaks once, and then never again; one is named
        def ship(mmsi, lat, lon, status=5): return nmea(bits([(1, 6), (0, 2), (mmsi, 30), (status, 4), (0, 8), (0, 10), (0, 1), (int(lon * 600000), 28), (int(lat * 600000), 27), (900, 12), (90, 9), (10, 6), (0, 25)]))
        said = threading.Event(); srv = socket.socket(); srv.bind(('127.0.0.1', 0)); srv.listen(5)
        def serve():
            while True:
                try: c = srv.accept()[0]
                except OSError: return
                if said.is_set(): continue
                for i in range(300):
                    for l in ship(367000000 + i, 47.3 + i * .001, -122.5): c.sendall((l + '\r\n').encode())
                for l in list(ship_static('MOORED ONE', 70)) + list(ship(int(SHIP), 47.6, -122.45)) + list(buoy()): c.sendall((l + '\r\n').encode())
                said.set(); held.append(c)
        held = []; threading.Thread(target=serve, daemon=True).start()
        # aircraft from an aircraft.json, which was never shared, and a drone with its pilot
        import http.server
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass
            def do_GET(self):
                t = int(time.time() * 1000); d = {'now': t / 1000, 'ts': t, 'aircraft': [{'hex': 'ab%04x' % i, 'flight': f'JSN{i}', 'lat': 47.7 + i * .01, 'lon': -122.8, 'alt_baro': 4000, 'gs': 120, 'track': 90, 'seen': .2, 'seen_pos': .3} for i in range(20)]} if 'aircraft' in self.path else {'ts': t, 'drones': [{'id': 'DRONE12345', 'idt': 'serial', 'lat': 47.61, 'lon': -122.61, 'alt': 300, 'spd': 5, 'ts': t, 'pilot': {'lat': 47.612, 'lon': -122.612, 'kind': 'live'}}]}
                b = json.dumps(d).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start(); w = f'http://127.0.0.1:{web.server_port}/'
        ma = Copy('ma', call['ma'], cfg('ma', aisSource='remote', aisHost='127.0.0.1', aisPort=str(srv.getsockname()[1]), aisProto='tcp', aisShow='true', droneSource='list', droneUrl=w + 'drones.json')); mine = [ma]; copies.append(ma)
        ma.api('/api/adsb', {'on': True, 'source': 'off', 'feeds': [{'id': 'j1', 'type': 'json', 'url': w + 'aircraft.json', 'on': True}]})
        assert said.wait(20), 'the ships were never asked for'; t0 = time.time()
        rf = lambda c, l: c.api('/api/links', {'action': 'testRf', 'line': '[0.1] ' + l})
        rf(ma, 'W7ST-9>APDW18:!4736.00N/12236.00W>Truck'); rf(ma, 'W7ST-9>APDW18:>On the way'); rf(ma, 'W7ST-9>APDW18:T#005,199,000,255,073,123,01101001')
        for i in range(3): rf(ma, f'W7ST-9>APDW18:;HEARD {i}  *232126z4735.0{i}N/12235.00WhOpen')
        obj = lambda c, n, lat, **o: c.api('/api/objects', {'name': n, 'oldName': '', 'lat': lat, 'lon': -122.7, 'sym': '/h', 'comment': 'Open', 'every': 10, 'path': 'WIDE2-1', 'via': 'rf', 'from': 'W7TST-10', **o})
        obj(ma, 'OWN ONE', 47.5); obj(ma, 'OWN TWO', 47.51); time.sleep(12)   # long enough that arriving isn't the same as being heard
        mb = Copy('mb', call['mb'], cfg('mb')); mine.append(mb); copies.append(mb); mb.api('/api/gpsfeed', {'action': 'fakeSkew', 'ms': -600000})   # its clock is 10 minutes slow
        up = lambda c, m: any(p['id'] == lid[m] and p['state'] == 'connected' for p in c.api('/api/links')['peers'])
        wait(lambda: up(mb, 'ma'), 'not linked', 60); t1 = time.time(); pb = mb.page(browser); eb = lambda s, arg=None: ev(s, arg, pb)
        n = lambda e: e("()=>{const l=Object.values(MAP.ents);return {sh:l.filter(x=>x.ship).length,ac:l.filter(x=>x.ac).length,dr:l.filter(x=>x.drone).length,at:l.filter(x=>x.aton).length,ob:l.filter(x=>x.obj&&!x.dead).length,st:!!MAP.ents['W7ST-9']}}"); full = {'sh': 301, 'ac': 20, 'dr': 1, 'at': 1, 'ob': 5, 'st': True}
        wait(lambda: n(eb) == full, 'the map did not come over', 15) if n(eb) != full else None; took = time.time() - t1; assert took < 15, f'took {took:.0f} s'
        # what was heard a while ago says so, and the one that came with a name has it
        r = eb("()=>{const s=MAP.ents['sh:%s'],d=MAP.ents['dr:DRONE12345'];return {age:(Date.now()-s.last)/1000,name:s.name,pilot:d.pilot,from:d.from,by:MAP.ents['obj:OWN ONE'].by,ac:MAP.ents['ac:AB0003'].label}}" % SHIP); real = time.time() - t0
        assert abs(r['age'] - real) < 6 and r['name'] == 'MOORED ONE' and r['ac'] == 'JSN3' and r['by'] == 'W7TST-10', (r, real); assert abs(r['pilot']['lat'] - 47.612) < 1e-6 and r['from'] == ['Unit ma'], r
        # an APRS station keeps its real age even with this clock 10 minutes off (the page's own clock is right)
        it = [x for x in mb.api('/api/links?recent=1')['items'] if x['line'].startswith('W7ST-9>APDW18:!')]; assert len(it) == 1 and abs((time.time() * 1000 - 600000 - it[0]['ts']) / 1000 - real) < 8, (it, real)
        # the card says which unit sends it
        eb("()=>go('map')"); wait(lambda: eb('()=>!!MAP.map'), 'no map'); eb("()=>{$('#mapFollow').checked=false}"); pb.wait_for_timeout(1500); eb("()=>{$('#mapAprs').checked=true;MAP.redrawAll();MAP.map.setView([47.5,-122.7],17,{animate:false})}"); pb.wait_for_timeout(500); eb("()=>MAP.marks['obj:OWN ONE'].openPopup()"); roll(pb, 'det'); txt = lambda: eb("()=>($('.leaflet-popup-content .pp-g')||{}).innerText||''")
        wait(lambda: 'To APRS' in txt() and 'Unit ma' in txt() and 'W7TST-10' in txt() and 'every 10 min' in txt(), 'no To APRS line: ' + txt()); eb("()=>MAP.map.closePopup()")
        # the shared map and the Roku have it all too, the pilot included
        sh = mb.api('/api/share', {'action': 'set', 'on': True, 'port': free()}); its = json.loads(urllib.request.urlopen(f"http://127.0.0.1:{sh['port']}/items.json?pin={sh['pin']}", timeout=20).read())['items']; ids = {x['id'] for x in its}; pl = [x for x in its if x['id'] == 'pilot:DRONE12345']
        assert {'W7ST-9', 'obj:HEARD 0', 'obj:OWN ONE', 'ship:' + SHIP, 'ac:AB0003'} <= ids and len(ids) == len(its) and pl and pl[0]['name'].startswith('Pilot'), sorted(ids)[:12]
        # hidden here stays hidden, after a restart too, and everything is there the moment it's shown; nothing changes at the other unit
        eb("()=>{$('#mapShips').checked=false;$('#mapShips').onchange&&$('#mapShips').onchange();saveMapPrefs();MAP.redrawAll()}"); srv.close(); [c.close() for c in held]
        ctx = pb.context; pb.close(); mb.stop(); mb.start(); wait(lambda: up(mb, 'ma'), 'not linked again', 60); pb = ctx.new_page(); pb.goto(f'http://127.0.0.1:{mb.port}/?t={TOKEN}'); pb.wait_for_timeout(5000)
        wait(lambda: n(eb) == full, 'not all there after a restart', 15) if n(eb) != full else None;
        assert not eb("()=>$('#mapShips').checked") and eb("()=>Object.values(MAP.ents).filter(e=>e.ship&&MAP.visible(e)).length") == 0, 'the ships came back by themselves'
        eb("()=>{$('#mapShips').checked=true;MAP.redrawAll()}"); assert eb("()=>Object.values(MAP.ents).filter(e=>e.ship&&MAP.visible(e)).length") == 301, 'not all shown at once'
        # newest wins: mb hears a newer place, then the older whole map arrives again from a third unit
        for l in ship(367000005, 47.9, -122.9, 0): mb.api('/api/ais', {'testFile': write(mb, l)})
        rf(mb, 'W7ST-9>APDW18:!4740.00N/12240.00W>Truck moved'); mc = Copy('mc', call['mc'], cfg('mc')); mine.append(mc); copies.append(mc); wait(lambda: up(mc, 'ma') and up(mc, 'mb'), 'the ring did not close', 90); pc = mc.page(browser); ec = lambda s, arg=None: ev(s, arg, pc)
        at = lambda e: e("()=>[MAP.ents['sh:367000005'].lat,MAP.ents['W7ST-9'].lat].map(x=>+x.toFixed(2))"); wait(lambda: n(ec) == full, 'the third unit did not get it all', 20) if n(ec) != full else None
        wait(lambda: at(ec) == [47.9, 47.67], f'an older report won at the third unit: {at(ec)}'); assert at(eb)[0] == 47.9, f'an older report won: {at(eb)}'   # (testRf doesn't show at the unit that hears it)
        # an object removed while a unit was off is gone there too, and one that stays is still there
        pc.context.close(); mc.stop(); ma.api('/api/objects', {'delete': 'OWN TWO'}); wait(lambda: eb("()=>{const e=MAP.ents['obj:OWN TWO'];return !e||e.dead}"), 'still on the map', 25); mc.start(); wait(lambda: up(mc, 'ma'), 'not linked again', 60); pc = mc.page(browser); pc.wait_for_timeout(3000)
        assert ec("()=>{const e=MAP.ents['obj:OWN TWO'];return !e||e.dead}") and ec("()=>!!MAP.ents['obj:OWN ONE']"), 'the removed object came back'
        for c in mine: c.stop(); copies.remove(c); c.log.close()
        web.shutdown()

    @check("linked copies: another one's object can be removed, also when it goes out under your own callsign")
    def _():
        import base64; port = {'p': free(), 'q': free()}; lid = {'p': 'a1' * 8, 'q': 'b2' * 8}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('obp', 'W7TST-2', cfg('p', 'q')), Copy('obq', 'W7TST-4', cfg('q', 'p')); names = lambda: [o['name'] for o in x.api('/api/objects')['objects']]
        try:
            # one station sends them under the other one's callsign
            for n, la in (('Fire Test', 47.6), ('Fire Two', 47.62)): x.api('/api/objects', {'name': n, 'oldName': '', 'lat': la, 'lon': -122.6, 'sym': '/:', 'comment': 'Test', 'every': 10, 'path': 'WIDE2-1', 'via': 'rf', 'from': 'W7TST-4'})
            q = y.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); wait(lambda: len([o for o in y.api('/api/links?aprs=1')['items'] if not o.get('me')]) == 2, 'the other one does not know who sends them', 60)
            e_("()=>go('map')"); wait(lambda: e_("()=>!!(MAP.map&&MAP.ents['obj:Fire Test']&&MAP.ents['obj:Fire Two'])"), 'not on the map', 40); e_("()=>{$('#mapAprs').checked=true;MAP.redrawAll();MAP.map.setView([47.6,-122.6],15,{animate:false})}"); q.wait_for_timeout(500)
            e_("()=>MAP.marks['obj:Fire Test'].openPopup()"); wait(lambda: q.locator('.leaflet-popup [data-fremove]').count() == 1, 'no Remove everywhere'); assert q.locator('.leaflet-popup [data-objkill]').count() == 0, 'Kill too, which the next beacon would undo'
            roll(q, 'act'); q.click('.leaflet-popup [data-fremove]'); q.keyboard.press('Enter'); wait(lambda: names() == ['Fire Two'], lambda: f'still sent: {names()}', 30); wait(lambda: e_("()=>{const o=MAP.ents['obj:Fire Test'];return !o||!!o.dead}"), 'still on the map', 30)
            # a window that still offers Kill gets the same
            r = y.api('/api/objects', {'killName': 'Fire Two', 'lat': 47.62, 'lon': -122.6, 'sym': '/:', 'from': 'W7TST-4', 'via': 'rf'}); assert r.get('routed') == 'Unit p', r; wait(lambda: names() == [], lambda: f'still sent: {names()}', 30); q.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check("linked copies: another one's drawings can be removed, shape and all")
    def _():
        import base64; port = {'p': free(), 'q': free()}; lid = {'p': 'c3' * 8, 'q': 'd4' * 8}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('drp', 'W7TST-2', cfg('p', 'q')), Copy('drq', 'W7TST-4', cfg('q', 'p')); names = lambda: [o['name'] for o in x.api('/api/objects')['objects']]
        try:
            q = y.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); e_("()=>go('map')"); wait(lambda: e_("()=>!!MAP.map"), 'no map')
            multi = e_("()=>DRAW.multiCode('a','0',[[47.62,-122.6],[47.63,-122.6],[47.63,-122.59]],'ABCDE')")
            mk = lambda n, la, sym, co, fr: x.api('/api/objects', {'name': n, 'oldName': '', 'lat': la, 'lon': -122.6, 'sym': sym, 'comment': co, 'every': 10, 'path': 'WIDE2-1', 'via': 'rf', 'from': fr})
            mk('FIRE BOX', 47.6, chr(92) + 'l', '930/430Fire', 'W7TST-2'); mk('EVAC', 47.62, '/r', 'Leave' + multi, 'W7TST-4')
            wait(lambda: len([o for o in y.api('/api/links?aprs=1')['items'] if not o.get('me')]) == 2, 'the other one does not know who sends them', 60); e_("()=>{$('#mapAprs').checked=true;MAP.redrawAll();MAP.map.setView([47.61,-122.6],14,{animate:false})}")
            for n in ('FIRE BOX', 'EVAC'):
                k = 'obj:' + n; wait(lambda: e_("k=>!!DRAW.shapes[k]", k), 'no shape for ' + n, 40); e_("k=>{MAP.map.setView(MAP.marks[k].getLatLng(),17,{animate:false});MAP.marks[k].openPopup()}", k)
                wait(lambda: q.locator('.leaflet-popup [data-fremove]').count() == 1, 'no Remove everywhere for ' + n); roll(q, 'act'); q.click('.leaflet-popup [data-fremove]'); q.keyboard.press('Enter')
                wait(lambda: n not in names(), lambda: f'still sent: {names()}', 30); wait(lambda: not e_("k=>!!DRAW.shapes[k]", k), 'the shape of ' + n + ' is still on the map', 30)
            q.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check('geofences: only the controls for the picked zone show, an area drawn is used, and a followed drawing has its outline')
    def _():
        c = Copy('gf', 'W7TST-9', {}); copies.append(c); q = c.page(browser); e_ = lambda s, arg=None: ev(s, arg, q)
        c.api('/api/objects', {'name': 'Test Box', 'oldName': '', 'lat': 47.6, 'lon': -122.6, 'sym': chr(92) + 'l', 'comment': '930/430', 'every': 10, 'path': 'WIDE2-1', 'via': 'rf', 'from': 'W7TST-9'})
        e_("()=>{go('map');OBJ.load()}"); wait(lambda: e_("()=>!!MAP.map&&MAP.objs.length===1"), 'no map or no box'); e_("()=>{GEO.open()}"); vis = lambda: e_("()=>['gCircle','gPoly','gDraw','geoFootList','geoFootEdit','geoDel'].filter(i=>$('#'+i).getClientRects().length)")
        assert vis() == ['geoFootList'], vis(); q.click('#geoNew'); assert vis() == ['gCircle', 'geoFootEdit'], vis(); q.click('[name=gKind][value=poly]'); assert vis() == ['gPoly', 'geoFootEdit'], vis(); q.click('[name=gKind][value=drawing]'); assert vis() == ['gDraw', 'geoFootEdit'], vis()
        lines = lambda: e_("()=>{let n=0;if(!GEO.layer)return [0,0];GEO.layer.eachLayer(l=>{if(l instanceof L.Polygon)n++});return [n,GEO.layer.getLayers().length]}")
        # it follows a drawing: outline and name; gone with the drawing, and the list says so
        q.fill('#geoNameIn', 'Boxed'); q.click('#geoSave'); wait(lambda: lines() == [1, 2], lambda: f'no outline: {lines()}'); e_("()=>{MAP.map.setView([40,-100],5,{animate:false})}"); q.click('[data-geoshow]'); wait(lambda: e_("()=>MAP.map.getBounds().contains([47.6,-122.6])"), 'Show did not go there')
        c.api('/api/objects', {'delete': 'Test Box'}); e_("()=>{OBJ.load();GEO.open()}"); wait(lambda: lines() == [0, 0] and 'not on the map now' in q.inner_text('#geoList'), 'still drawn, or nothing said')
        # corners drawn make it a drawn area, whatever was picked before
        q.click('[data-geoedit]'); e_("()=>GEO.startPick('poly')"); e_("()=>{for(const p of [[47.5,-122.7],[47.7,-122.7],[47.7,-122.5]])MAP.map.fire('click',{latlng:L.latLng(p)})}"); q.click('#geoPickDone')
        assert vis() == ['gPoly', 'geoFootEdit', 'geoDel'] and '3 points' in q.inner_text('#gPoly'), vis(); q.click('#geoSave'); wait(lambda: lines() == [1, 2], lambda: f'the drawn area is not shown: {lines()}'); q.close()

    @check('linked copies: a shared geofence shows on the other map, follows its changes, and alerts there only when that is chosen')
    def _():
        import base64; port = {'p': free(), 'q': free()}; lid = {'p': 'e5' * 8, 'q': 'f6' * 8}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('gsp', 'W7TST-2', cfg('p', 'q')), Copy('gsq', 'W7TST-4', cfg('q', 'p')); far = lambda: {f['name']: f for f in y.api('/api/geofences')['linked']}
        try:
            px, q = x.page(browser), y.page(browser); ex = lambda s, arg=None: ev(s, arg, px); e_ = lambda s, arg=None: ev(s, arg, q); wait(lambda: ex("()=>!!MAP.map||(go('map'),false)") and e_("()=>!!MAP.map||(go('map'),false)"), 'no map')
            wait(lambda: any(p['state'] == 'connected' for p in y.api('/api/links')['peers']), 'not linked', 60); ex("()=>GEO.load()"); px.wait_for_timeout(500)
            # made in the window: sharing is on at first at a linked station; one that isn't shared stays here
            circ = lambda n, **o: x.api('/api/geofences', {'action': 'save', 'fence': {'id': '', 'name': n, 'kind': 'circle', 'lat': 47.6, 'lon': -122.6, 'r': 2000, 'kinds': 'so', 'onEnter': True, 'onLeave': True, 'dwell': 0, 'sound': True, 'linked': False, 'aprs': 'W7TST-9', 'who': '', **o}})
            ex("()=>{GEO.open();$('#geoNew').click()}"); assert px.is_checked('#gShared') and px.is_visible('#gShared'), 'sharing is not offered'; ex("()=>{GEO.cur.lat=47.6;GEO.cur.lon=-122.6;$('#gR').value='1.5';$('#gkO').checked=true}"); px.fill('#geoNameIn', 'Shelter'); px.click('#geoSave'); wait(lambda: 'shared with linked' in px.inner_text('#geoList'), 'not saved as shared')
            circ('Mine only'); wait(lambda: 'Shelter' in far(), lambda: f'did not come: {far()}', 30); time.sleep(2); assert list(far()) == ['Shelter'] and not far()['Shelter']['alert'] and 'aprs' not in far()['Shelter'] and not y.api('/api/geofences')['fences'], far()
            names = lambda: e_("()=>{const r=[];GEO.layer&&GEO.layer.eachLayer(l=>{if(l.options.icon)r.push(l.options.icon.options.html.replace(/<[^>]+>/g,''))});return r}"); wait(lambda: names() == ['Shelter (Unit p)'], lambda: f'not on its map: {names()}', 20)
            e_("()=>GEO.open()"); assert 'From Unit p' in q.inner_text('#geoList') and q.locator('[data-geoedit]').count() == 0, q.inner_text('#geoList'); e_("()=>{MAP.map.setView([40,-100],5,{animate:false})}"); q.click('[data-geoshow]'); wait(lambda: e_("()=>MAP.map.getBounds().contains([47.6,-122.6])"), 'Show did not go there')
            # no alert until it's turned on; then only here, and nothing goes out from here
            rf = lambda la: y.api('/api/links', {'action': 'testRf', 'line': f'[0.1] W7ST-9>APDW18:;RUNNER   *232126z{la}N/12236.00WhGo'}); log = lambda: [a['text'] for a in y.api('/api/geofences')['log']]
            rf('4800.00'); time.sleep(11); rf('4736.00'); time.sleep(12); assert not log(), log()
            rf('4800.00'); time.sleep(11); e_("()=>GEO.open()"); q.check('[data-geoalert]'); wait(lambda: far()['Shelter']['alert'], 'not turned on'); time.sleep(11); rf('4736.00'); wait(lambda: log() == ['RUNNER entered Shelter'], lambda: f'no alert: {log()}', 30)
            # a change follows and keeps the choice; taking it back takes it off; a page can't change another station's
            f = [f for f in x.api('/api/geofences')['fences'] if f['name'] == 'Shelter'][0]; x.api('/api/geofences', {'action': 'save', 'fence': {**f, 'name': 'Shelter B', 'r': 3000}}); wait(lambda: 'Shelter B' in far() and far()['Shelter B']['r'] == 3000 and far()['Shelter B']['alert'] and len(far()) == 1, lambda: f'the change did not come: {far()}', 30)
            x.api('/api/geofences', {'action': 'save', 'fence': {**f, 'shared': False}}); wait(lambda: not far(), 'still shared', 30); x.api('/api/geofences', {'action': 'save', 'fence': f}); wait(lambda: 'Shelter' in far(), 'did not come back', 30); x.api('/api/geofences', {'action': 'delete', 'id': f['id']}); wait(lambda: not far() and names() == [], 'not removed', 30); q.close(); px.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check("GPS: Basics lists every GPS known, a Pi's goes on to linked copies, and what was read is not left standing")
    def _():
        import http.server
        pi = {'fix': True}
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass
            def do_GET(self):
                now = time.time(); n = int(now * 1000)
                d = {'state': 'ok', 'detail': '', 'name': 'u-blox', 'fix': pi['fix'], 'mode': 3, 'inUse': 2, 'lat': 47.7012, 'lon': -122.5011, 'alt': 100.0, 'hdop': 1.0, 'spd': 0, 'crs': 0.0, 'utc': now, 'sats': [{'s': 'G', 'n': i, 'el': 40, 'az': 90 * i, 'db': 30, 'use': True} for i in (1, 2, 3)]} if self.path == '/gps.json' else {'now': n, 'mins': 400, 'known': 30, 'blocked': [[180, 10]], 'shots': [{'t': n - i * 60000, 'm': 3, 's': [['G1', 40, 90, 30, 1]]} for i in range(5, -1, -1)]} if self.path == '/gps-sky.json' else None
                if d is None: self.send_error(404); return
                b = json.dumps(d).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start()
        import base64; port = {'p': free(), 'q': free()}; lid = {'p': '1a' * 8, 'q': '2b' * 8}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('ppp', 'W7TST-2', {**cfg('p', 'q'), 'skyharborPort': str(web.server_port), 'gpsPi': '127.0.0.1'}), Copy('ppq', 'W7TST-4', cfg('q', 'p')); peer = lambda: (y.api('/api/gpsfeed')['peers'] or [{}])[0].get('gps') or {}
        try:
            wait(lambda: x.api('/api/gpsfeed')['pi']['fix'], 'the Pi is not read'); wait(lambda: peer().get('pi') and peer().get('fix'), lambda: f'not passed on: {peer()}', 90); g = peer(); assert abs(g['lat'] - 47.7012) < 1e-6 and g['sats'] == 2 and not g['here'] and not g['time'], g
            px, q = x.page(browser), y.page(browser); ex = lambda s, arg=None: ev(s, arg, px); e_ = lambda s, arg=None: ev(s, arg, q); opts = lambda e: e("()=>[...document.querySelectorAll('#bGps .gSrc option')].map(o=>o.textContent)")
            # its sky at the linked one, marked as the Pi's, and not as where that station is
            e_("()=>GPSF.load()"); wait(lambda: e_("()=>$('#chipSky').innerText").replace('\n', ' ') == '3D fix Sky Harbor at Unit p', lambda: e_("()=>$('#chipSky').innerText")); e_("()=>{go('setup');CFM.show('radio');CFM.openSection('GPS')}"); wait(lambda: e_("()=>SKY.hist&&SKY.hist.shots.length") == 6, 'its last hours did not come', 40); assert not q.is_visible('#gpsClockBox'); e_("()=>go('map')"); wait(lambda: e_("()=>!!MAP.map"), 'no map'); q.wait_for_timeout(700); assert e_("()=>Object.keys(GPSF.marks).length") == 0, 'the Pi shows as where the station is'
            # Basics: what's known comes first, and reading it fills in the boxes
            for e, pg, name in ((ex, px, 'Sky Harbor'), (e_, q, 'Sky Harbor at Unit p')):
                e("()=>{GPSF.load();go('setup');CFM.show('basics')}"); wait(lambda: opts(e)[:1] == [name] and 'Windows location' in ' '.join(opts(e)), lambda: f'not listed: {opts(e)}'); assert not pg.is_visible('#bGps .gBaud')
                pg.click('#bGps button'); wait(lambda: pg.input_value('#bLat') == '47.70120' and pg.input_value('#bLon') == '-122.50110', lambda: 'not filled in: ' + pg.input_value('#bLat')); said = pg.inner_text('#bGps .state'); assert 'Got it. ' + name in said and 'only if this computer is there too' in said, said
                e("()=>{$('#bFind').value='47.5,-122.4';$('#bFindGo').click()}"); wait(lambda: pg.input_value('#bLat') == '47.50000', 'not looked up'); assert pg.inner_text('#bGps .state') == '', 'what was read before is still said'
            pi['fix'] = False; wait(lambda: not x.api('/api/gpsfeed')['pi']['fix'], 'still a fix', 30); px.click('#bGps button'); wait(lambda: 'no fix right now' in px.inner_text('#bGps .state'), 'a place without a fix'); assert px.input_value('#bLat') == '47.50000'
            # not shared any more
            x.api('/api/gpsfeed', {'share': False}); wait(lambda: not peer().get('has'), 'still passed on', 90); px.close(); q.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()
            web.shutdown()

    @check('ships sent to APRS: medical and fireboats too, ferries not, at a smart rate, and one at its berth is kept through a gap')
    def _():
        import re as rx
        srv = socket.socket(); srv.bind(('127.0.0.1', 0)); srv.listen(5); got = []; net = socket.socket(); net.bind(('127.0.0.1', 0)); net.listen(5); on = {'v': True}
        ship = lambda m, la, sog, cog=900: nmea(bits([(1, 6), (0, 2), (m, 30), (0, 4), (0, 8), (sog, 10), (0, 1), (int(-122.6 * 600000), 28), (int(la * 600000), 27), (cog, 12), (90, 9), (10, 6), (0, 25)]))
        def feed():
            while True:
                try: s = net.accept()[0]
                except OSError: return
                try:
                    while True:
                        if on['v']:
                            for m, la, sog in ((367816000, 47.60, 0), (338000020, 47.61, 200), (366709770, 47.62, 150), (367000001, 47.63, 100), (367000002, 47.64, 0)):
                                for l in ship(m, la, sog): s.sendall((l + '\r\n').encode())
                        time.sleep(1)
                except OSError: pass
        def serve():
            while True:
                try: s = srv.accept()[0]
                except OSError: return
                try:
                    f = s.makefile('rwb')
                    for l in f:
                        l = l.decode('utf-8', 'replace').strip(); got.append(l)
                        if l.startswith('user '): f.write(f'# logresp {l.split()[1]} verified, server TEST\r\n'.encode()); f.flush()
                except OSError: pass
        for x in (feed, serve): threading.Thread(target=x, daemon=True).start()
        old = {'on': True, 'via': 'is', 'every': 2, 'from': 'VE7TST-9', 'path': '', 'ships': True, 'wsf': True}      # as 3.96.0 saved it, at the rate it came with, ferries ticked
        c = Copy('sb', 'VE7TST-9', {'aisSource': 'remote', 'aisHost': '127.0.0.1', 'aisPort': str(net.getsockname()[1]), 'aisProto': 'tcp', 'aisShow': 'true', 'shSendAuto': json.dumps(old), 'shRoles': '338000020 fire', 'shInfo': '338000020,MARINE 20,always,,fill\n367000002,CLINIC BOAT,always,hosp,always',
                                   'quietFast': 'true', 'isTx': 'true', 'isPass': '12345', 'aprsis': 'true', 'aprsisServer': f'127.0.0.1:{srv.getsockname()[1]}', 'aprsisFilter': 'VE7TST-9|47.6|-122.6|50'}); copies.append(c)
        lst = lambda: {x['hex']: x for x in c.api('/api/acsend')['list']}; kills = lambda: [l for l in got if rx.search(r';\S[^*_]{8}_', l)]
        wait(lambda: len(lst()) == 3 and all(x.get('sent') for x in lst().values()), lambda: f'not sent: {lst()}', 60); l = lst(); assert set(l) == {'S:367816000', 'S:338000020', 'S:367000002'} and all(x['smart'] for x in l.values()), l
        r = c.api('/api/acsend'); assert r['shipAuto']['smart'] and 'wsf' not in r['shipAuto'] and r['shipAuto']['on'] and 'Medical' in r['says']['S:367816000'] and 'Fireboat' in r['says']['S:338000020'], r
        wait(lambda: lst()['S:338000020']['every'] == 4 and lst()['S:367816000']['every'] == 4, lambda: f'the rates: {lst()}', 30)      # 20 knots: every 3.9 minutes; at its berth: sent once, now 4, then 8, 16 and 30
        # nothing heard: the moving one goes after 10 minutes (10 seconds here), the ones lying still stay for an hour, and aren't sent meanwhile
        n = len([x for x in got if ';3678' in x or 'MERCY' in x]); on['v'] = False; wait(lambda: 'S:338000020' not in lst(), 'the moving one stayed', 40); time.sleep(12); assert set(lst()) == {'S:367816000', 'S:367000002'} and len(kills()) == 1, (lst(), kills())
        on['v'] = True; time.sleep(12); assert lst()['S:367816000']['still'] >= 1, 'it began again'; on['v'] = False; wait(lambda: 'S:367816000' not in lst(), 'never removed', 100)
        # the page: one switch and the smart rate; a rate that's chosen stays
        q = c.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); e_("()=>ACS.load()"); q.wait_for_timeout(500); assert e_("()=>[$('#shsEvery').value,$('#shsAuto').checked,!!$('#shsWsf'),$('#acsAutoEvery').value]") == ['0', True, False, '0']
        c.api('/api/acsend', {'action': 'autoShips', 'on': True, 'via': 'is', 'every': 5, 'from': 'VE7TST-9', 'path': ''}); x = c.api('/api/acsend')['shipAuto']; assert x['every'] == 5 and not x['smart'], x; q.close(); srv.close(); net.close()

    @check('cards: three buttons, and Events, Actions and Details rolled up the way they were left')
    def _():
        c = Copy('cd', 'W7TST-9', {}); copies.append(c); q = c.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); c.api('/api/mapevents', {'action': 'event', 'name': 'Ridge Fire', 'color': '#FF7A59'})
        e_("()=>{go('map')}"); wait(lambda: e_("()=>!!MAP.map&&EVT.evs.length===1"), 'no map or no event')
        put = "()=>{const n=Date.now();MY.lat=47.58;MY.lon=-122.62;OREQ.onPub({name:'FIRE ONE',lat:47.6,lon:-122.6,sym:'/:',comment:'Test <b>fire</b>',pts:n,src:'K7ABC-4',open:true,by:'W7TST-2'});OREQ.onPub({name:'FIRE TWO',lat:47.61,lon:-122.6,sym:'/:',comment:'Two',pts:n,src:'K7ABC-4',open:true,by:'W7TST-2'});SHIPS.onEvent({ts:n,ships:[{mmsi:'367816000',name:'MERCY',type:35,lat:47.601,lon:-122.61,sog:0,cog:0,status:5,last:n}]});$('#mapFollow').checked=$('#mapCluster').checked=false;$('#mapAprs').checked=$('#mapShips').checked=true;MAP.redrawAll()}"
        e_(put); q.wait_for_timeout(1000); show = lambda k: (e_("k=>{MAP.map.closePopup();MAP.map.setView([MAP.ents[k].lat+.004,MAP.ents[k].lon],14,{animate:false});MAP.marks[k].openPopup()}", k), q.wait_for_timeout(1200)); txt = lambda s: [x.strip() for x in q.locator('.leaflet-popup ' + s).all_inner_texts()]; openp = lambda: e_("()=>[...document.querySelectorAll('.leaflet-popup .pp-r[open]')].map(x=>x.dataset.ppr)")
        show('obj:FIRE ONE'); assert txt('.pp-a.main .pp-b') == ['Follow', 'Edit', 'History'] and txt('.pp-r summary b') == ['Events', 'Actions', 'Details'] and openp() == [], (txt('.pp-a.main .pp-b'), openp()); assert 'Test <b>fire</b>' in txt('.pp-c')[0] and 'sent by K7ABC-4' in txt('.pp-s')[0] and not q.is_visible('.leaflet-popup [data-fremove]')
        h = lambda: e_("()=>document.querySelector('.leaflet-popup').getBoundingClientRect().height"); h0 = h(); assert h0 < 330, h0
        # opened by hand: the window grows and stays on the map, and the next object opens the same way; a ship has its own
        roll(q, 'act'); wait(lambda: h() > h0 + 100, 'the window did not grow'); assert txt('.pp-a.more .pp-b')[-1] == 'Remove everywhere'; wait(lambda: e_("()=>{const p=document.querySelector('.leaflet-popup').getBoundingClientRect(),m=$('#mapBox').getBoundingClientRect();return p.top>=m.top-1}"), 'the window went off the map'); roll(q, 'ev'); q.check('.leaflet-popup [data-evt]'); wait(lambda: 'Ridge Fire' in txt('.pp-r summary span')[0], 'the event is not in the heading'); assert openp() == ['obj:ev', 'obj:act'], openp()
        show('obj:FIRE TWO'); assert openp() == ['obj:ev', 'obj:act'], openp(); show('sh:367816000'); assert openp() == [] and txt('.pp-a.main .pp-b')[1] == 'Send to APRS' and txt('.pp-say') == ['Moored'] and txt('.pp-badge') == ['Medical'], (openp(), txt('.pp-say'), txt('.pp-badge'))
        q.reload(); q.wait_for_timeout(2500); e_("()=>go('map')"); wait(lambda: e_("()=>!!MAP.map"), 'no map'); q.wait_for_timeout(1500); e_(put); q.wait_for_timeout(1000); show('obj:FIRE ONE'); assert openp() == ['obj:ev', 'obj:act'], (openp(), e_("()=>localStorage['dws.cards']"), q.locator('.leaflet-popup').count()); q.locator('.leaflet-popup [data-ppr="obj:ev"] summary').focus(); q.keyboard.press('Enter'); q.wait_for_timeout(200); assert openp() == ['obj:act'], 'not with the keyboard'; q.close()

    @check("one list of ships and one of aircraft: yours and a linked copy's together, each once, and the old name list moved in")
    def _():
        import base64; port = {'p': free(), 'q': free()}; lid = {'p': '3c' * 8, 'q': '4d' * 8}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x = Copy('olp', 'W7TST-2', {**cfg('p', 'q'), 'acRoles': 'N123AB law', 'shRoles': '338205553 fire\n338561673 fire\n367454840 law', 'shNames': '369970415 USNS ALAN SHEPARD\n368612000, RICH PASSAGE 1\n338561673 OLD NAME\n', 'shInfo': '338561673,BFD MARINE 20,always,,fill'})
        y = Copy('olq', 'W7TST-4', {**cfg('q', 'p'), 'acRoles': 'N123AB fire\nADFDF8 cg private', 'shRoles': '338561673 fire', 'shNames': '369970415 SHEPARD MINE\n369234000 OCEAN GUARDIAN'}); own = lambda c: c.api('/api/ais')
        try:
            # the old list: each name is in the one list, Until the ship sends one; the newer name wins; what it said is kept
            i = own(x); assert sorted(i['info'].split('\n')) == ['338561673,BFD MARINE 20,always,,fill', '368612000,RICH PASSAGE 1,fill,,fill', '369970415,USNS ALAN SHEPARD,fill,,fill'] and i['names'].strip() == '', i
            q = y.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); rows = lambda w: e_("w=>[...document.querySelectorAll(w+' tbody tr')].map(r=>[...r.cells].slice(0,-1).map(x=>x.innerText.replace(/\\s+/g,' ').trim()).join('|'))", w)
            btn = lambda w, k: e_("([w,k])=>[...[...document.querySelectorAll(w+' tbody tr')].find(r=>r.textContent.includes(k)).querySelectorAll('button')].map(b=>b.textContent)", [w, k]); press = lambda w, k, b: e_("([w,k,b])=>[...[...document.querySelectorAll(w+' tbody tr')].find(r=>r.textContent.includes(k)).querySelectorAll('button')].find(x=>x.textContent===b).click()", [w, k, b])
            wait(lambda: len([z for z in y.api('/api/tags')['shared'] if z['ownerName'] == 'Unit p']) >= 4, lambda: f"the tags did not come: {y.api('/api/tags')['shared']}", 90); e_("()=>{go('setup');CFM.show('tags');TAGS.load()}")
            # his picture: ships tagged at both, or only at the other one, each on one row, with the name from there
            want = {'369234000|OCEAN GUARDIAN Until the ship sends one|||You', '368612000|RICH PASSAGE 1 Until the ship sends one|||Unit p', '338205553|||Fireboat|Unit p', '367454840|||Law enforcement|Unit p'}
            wait(lambda: want <= set(rows('#shTagList')), lambda: f'the list: {rows("#shTagList")}', 30); r = rows('#shTagList'); assert len(r) == 6 and [z for z in r if z.startswith('338561673|BFD MARINE 20||Fireboat|You')] and len([z for z in r if '369970415' in z]) == 1, r
            assert not q.query_selector('#shNames') and not q.query_selector('#shared_sh') and not q.query_selector('#shared_ac') and 'Copy to mine' in btn('#shTagList', '338205553'); a = rows('#acTagList'); assert len(a) == 2 and a[0] == 'ADFDF8|Coast Guard|You Kept on this station' and a[1].startswith('N123AB|Firefighting|You'), a
            # one that's only theirs: copied, then it's both's; the name and the type are changed in the same place
            press('#shTagList', '338205553', 'Copy to mine'); wait(lambda: '338205553|||Fireboat|You and Unit p' in rows('#shTagList'), lambda: str(rows('#shTagList'))); assert 'Copy to mine' not in btn('#shTagList', '338205553')
            press('#shTagList', '369234000', 'Change'); assert q.input_value('#shTagName') == 'OCEAN GUARDIAN' and q.input_value('#shTagWhen') == 'fill'; q.select_option('#shTagKind', 'cargo'); q.select_option('#shTagWord', 'highlight'); q.click('#shTagAdd'); wait(lambda: '369234000|OCEAN GUARDIAN Until the ship sends one|Cargo Until the ship sends one|Highlight|You' in rows('#shTagList'), lambda: q.inner_text('#shTagE') + str(rows('#shTagList')))
            # removed from yours: Undo brings back the name, the type and the tag; a copy taken off leaves theirs
            press('#shTagList', '369234000', 'Remove'); wait(lambda: '369234000' not in own(y)['info'] + own(y)['roles'], 'not removed'); q.click('#toast button'); wait(lambda: '369234000,OCEAN GUARDIAN,fill,cargo,fill' in own(y)['info'] and '369234000 highlight' in own(y)['roles'], 'Undo did nothing')
            press('#shTagList', '338205553', 'Remove'); wait(lambda: '338205553|||Fireboat|Unit p' in rows('#shTagList'), lambda: str(rows('#shTagList'))); time.sleep(3); assert '338205553 fire' in own(x)['roles'], 'taken from them too'
            # aircraft: added, changed, removed
            roles = lambda: y.api('/api/acreg')['roles'].split('\n'); q.fill('#acTagKey', 'n77aa'); q.select_option('#acTagWord', 'med'); q.click('#acTagAdd'); wait(lambda: 'N77AA|Medical|You' in rows('#acTagList'), lambda: str(rows('#acTagList'))); press('#acTagList', 'N77AA', 'Change'); q.select_option('#acTagWord', 'none'); q.click('#acTagAdd'); wait(lambda: 'N77AA none' in roles() and 'N77AA med' not in roles(), 'not changed')
            press('#acTagList', 'N77AA', 'Remove'); wait(lambda: 'N77AA none' not in roles() and 'ADFDF8 cg private' in roles(), 'not removed'); q.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check('ship tags: added by MMSI, name or both, changed and removed in a list, and a line with all three is understood')
    def _():
        c = Copy('st', 'W7TST-9', {'shRoles': '# mine\n366772990 highlight\n338561673 BFD Marine 20 fire\nwhat is this\nOTHER ONE sar private'}); copies.append(c); q = c.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); ais = lambda: c.api('/api/ais'); rows = lambda: e_("()=>[...document.querySelectorAll('#shTagList tbody tr')].map(r=>[...r.cells].slice(0,-1).map(x=>x.innerText.replace(/\\s+/g,' ').trim()).join('|'))")
        assert ais()['roles'].split('\n') == ['# mine', '366772990 highlight', '338561673 fire', 'what is this', 'OTHER ONE sar private'] and '338561673,BFD MARINE 20,always' in ais()['info'], (ais()['roles'], ais()['info'])
        e_("()=>{go('setup');CFM.show('tags')}"); wait(lambda: len(rows()) == 4, lambda: f'the list: {rows()}'); r = rows(); assert "isn't used" in r[0] and r[1] == '338561673|BFD MARINE 20||Fireboat|You' and r[2] == '|OTHER ONE||Search and rescue|You Kept on this station' and r[3] == '366772990|||Highlight|You', r
        add = lambda m, n, w: (q.fill('#shTagMmsi', m), q.fill('#shTagName', n), q.select_option('#shTagWord', w), q.click('#shTagAdd')); err = lambda: q.inner_text('#shTagE')
        add('', '', 'law'); wait(lambda: 'its name, or both' in err(), 'nothing said'); add('12345', '', 'law'); wait(lambda: '9 digits' in err(), 'a short MMSI'); add('338000001', '', ''); wait(lambda: 'a name, a type or a tag' in err(), 'no tag')
        add('338000001', 'Harbor, Patrol', 'law'); wait(lambda: '338000001|HARBOR PATROL||Law enforcement|You' in rows(), lambda: str(rows())); add('', 'Kitsap Sheriff', 'law'); wait(lambda: '|KITSAP SHERIFF||Law enforcement|You' in rows(), lambda: str(rows())); add('338000002', '', 'icebreaker'); wait(lambda: '338000002|||Coast Guard icebreaker|You' in rows(), lambda: str(rows())); assert q.input_value('#shTagMmsi') == '' and not q.is_visible('#shRoles')
        # change one: its line is replaced, not doubled; remove one, and take that back
        e_("()=>[...document.querySelectorAll('#shTagList tr')].find(r=>/KITSAP/.test(r.textContent)).querySelector('[data-shtag]').click()"); assert q.input_value('#shTagName') == 'KITSAP SHERIFF' and q.inner_text('#shTagAdd') == 'Save'; q.select_option('#shTagWord', 'sar'); q.click('#shTagAdd'); wait(lambda: 'KITSAP SHERIFF sar' in ais()['roles'] and 'SHERIFF law' not in ais()['roles'], ais()['roles'])
        n = len(rows()); e_("()=>[...document.querySelectorAll('#shTagList tr')].find(r=>/366772990/.test(r.textContent)).querySelector('[data-shuntag]').click()"); wait(lambda: '366772990' not in ais()['roles'] and len(rows()) == n - 1, 'not removed'); q.click('#toast button'); wait(lambda: '366772990 highlight' in ais()['roles'], 'Undo did nothing'); assert ais()['roles'].startswith('# mine'), 'the note line is gone'
        # the text still works, and what it says is drawn
        e_("()=>{$('#shTagText').open=true}"); q.fill('#shRoles', '338561673 fire\n338000009, Tug Nine, law'); q.click('#shRolesSave'); wait(lambda: [x for x in rows() if 'HARBOR' not in x] == ['338561673|BFD MARINE 20||Fireboat|You', '338000009|TUG NINE||Law enforcement|You'], lambda: str(rows())); assert e_("()=>[SHTAGS.of({mmsi:'338561673'}),SHTAGS.of({mmsi:'338000009'})]") == ['fire', 'law']; q.close()

    @check('Find Rokus: listed by name, and one with a new address is found again; and a KISS TNC does not gray out the gateway')
    def _():
        import http.server, socket
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass
            def do_GET(self): b = b'<?xml version="1.0"?><device-info><user-device-name>Shack &amp; TV &lt;b&gt;</user-device-name><model-name>Roku Ultra</model-name><developer-enabled>false</developer-enabled></device-info>'; self.send_response(200 if self.path == '/query/device-info' else 404); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start(); u = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); u.bind(('127.0.0.1', 0)); got = []; on = {'v': False}
        def ssdp():
            while True:
                try: d, a = u.recvfrom(2000)
                except OSError: return
                got.append(d.decode())
                if on['v']: u.sendto(f'HTTP/1.1 200 OK\r\nCache-Control: max-age=3600\r\nST: roku:ecp\r\nUSN: uuid:roku:ecp:TEST1\r\nLocation: http://10.9.9.9:{web.server_port}/\r\n\r\n'.encode(), a)
        threading.Thread(target=ssdp, daemon=True).start()
        c = Copy('rk', 'W7TST-9', {'rokuSearchPort': str(u.getsockname()[1]), 'tncType': 'kiss'}); copies.append(c); q = c.page(browser); e_ = lambda s, arg=None: ev(s, arg, q); e_("()=>{go('setup');CFM.show('computer');CFM.openSection('Share the map')}"); wait(lambda: e_("()=>!!$('#rkFind').offsetParent||(document.querySelectorAll('[data-cfg]').forEach(b=>/computer/i.test(b.textContent)&&b.click()),$('#sharePanel').classList.remove('cfg-rolled'),false)"), 'the section is not open')
        q.click('#rkFind'); wait(lambda: 'No Roku answered' in q.inner_text('#rkFound'), 'nothing said when none is found', 20); assert 'ST: roku:ecp' in got[0] and 'M-SEARCH' in got[0]
        on['v'] = True; q.click('#rkFind'); wait(lambda: 'Shack & TV <b>' in q.inner_text('#rkFound'), lambda: q.inner_text('#rkFound'), 20); t = q.inner_text('#rkFound'); assert 'Roku Ultra' in t and '127.0.0.1' in t and 'developer mode is off' in t and '10.9.9.9' not in t, t
        q.click('#rkFound [data-rk]'); wait(lambda: q.input_value('#rkIp') == '127.0.0.1' and c.api('/api/share')['roku'] == '127.0.0.1', 'not picked')
        q.fill('#rkIp', '10.1.1.1'); q.click('#rkFind'); wait(lambda: q.input_value('#rkIp') == '127.0.0.1', 'its new address was not taken', 20)
        e_("()=>{document.querySelector('[name=tncType][value=kiss]').checked=true;KTNC.vis()}"); assert e_("()=>['igPanel','digiPanel'].map(i=>$('#'+i).classList.contains('dimmed'))") == [False, False] and e_("()=>$$('#cfForm .panel.dimmed').length") > 0; q.close(); u.close(); web.shutdown()

    @check('linked copies: tags and names show who set them, and can be copied to your own list')
    def _():
        # ta hears everything and has tags; tb has no aircraft or ships of its own, as at a laptop that only links
        import base64; names = ('ta', 'tb'); port = {n: free() for n in names}; lid = {n: str(i) * 16 for i, n in enumerate(names, 5)}; key = base64.b64encode(b'q' * 32).decode()
        def cfg(n, **o):
            m = names[1 - names.index(n)]; return {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}]), **o}
        ta = Copy('ta', 'W7TST-10', cfg('ta', acRoles='A11111 law\nN999ZZ med', shRoles=f'{SHIP} highlight\nOTHER ONE sar', shInfo='338224000,DOC MAYNARD,fill,passenger,fill\n' + SHIP + ',MY NAME,always,,fill', aisSource='remote', aisHost='127.0.0.1', aisPort=str(fakes.ais), aisProto='tcp', aisShow='true')); tb = Copy('tb', 'W7TST-11', cfg('tb', acRoles='N999ZZ fire private')); both = [ta, tb]; copies.extend(both)
        ta.api('/api/adsb', {'on': True, 'source': 'remote', 'host': '127.0.0.1', 'port': fakes.sbs, 'mode': 'sbs'}); shared = lambda c: {(x['kind'], x['key']): (x['value'], x['ownerName'], x['byName']) for x in c.api('/api/tags')['shared']}; own = lambda c: [c.api('/api/acreg')['roles'] or '', c.api('/api/ais')['roles'] or '', c.api('/api/ais')['info'] or '']
        wait(lambda: len(shared(tb)) >= 6, 'the tags did not come', 90); pb = tb.page(browser); e = lambda s, arg=None: ev(s, arg, pb); wait(lambda: e("m=>!!MAP.ents['ac:A11111']&&!!MAP.ents['sh:'+m]&&TAGS.list.length>=6", SHIP), 'not on the map', 40)
        vis = lambda q: e("q=>{const x=document.querySelector(q);return !!x&&x.offsetParent!==null}", q)
        # Configuration: always there, with whose each one is, though this station has no ship section
        e("()=>{go('setup')}"); pb.wait_for_timeout(1500); e("()=>CFM.show('radio')"); pb.wait_for_timeout(300); assert not vis('#shPanel'), 'this copy has ships of its own'; e("()=>CFM.show('tags')"); pb.wait_for_timeout(1200); txt = e("()=>$('#tagPanel').innerText")
        assert vis('#tagPanel') and vis('#acTagForm') and vis('#shTagForm') and 'DOC MAYNARD' in txt and txt.count('Unit ta') >= 5 and 'Copy all to mine' in txt, txt
        # the cards
        ship = lambda: e("m=>{const d=document.createElement('div');d.innerHTML=MAP.popup(MAP.ents['sh:'+m]);return [...d.querySelectorAll('dt')].map(x=>x.textContent+': '+x.nextSibling.textContent)}", SHIP); ac = lambda: e("()=>{const d=document.createElement('div');d.innerHTML=MAP.popup(MAP.ents['ac:A11111']);return [...d.querySelectorAll('dt')].map(x=>x.textContent+': '+x.nextSibling.textContent)}")
        assert {'Marked by: Unit ta Copy to mine', 'Named by: Unit ta Copy to mine'} <= set(ship()), ship(); assert 'Marked by: Unit ta Copy to mine' in ac(), ac()
        assert e("m=>{const d=document.createElement('div');d.innerHTML=MAP.popup(MAP.ents['sh:'+m]);return d.querySelector('.pp-badge').textContent}", SHIP) == 'Highlighted', 'the badge is wrong'
        # one from its card, then all: the one that says something else is only replaced after a yes
        e("()=>{const d=document.createElement('div');d.id='tcx';d.innerHTML=MAP.popup(MAP.ents['ac:A11111']);document.body.appendChild(d);d.querySelector('[data-tagcopy]').click();d.remove()}"); wait(lambda: 'A11111 law' in own(tb)[0], 'not copied'); wait(lambda: any(x.startswith('Marked by: Your tag') for x in ac()), 'still not mine')
        e("()=>{$('[data-tagcopyall=ac]').click()}"); pb.wait_for_timeout(700); assert 'N999ZZ fire' in own(tb)[0], 'replaced without asking'; pb.get_by_role('button', name='Replace mine').click(); wait(lambda: 'N999ZZ med' in own(tb)[0] and 'fire' not in own(tb)[0], 'not replaced')
        e("()=>{$('[data-tagcopyall=\"sh shi\"]').click()}"); wait(lambda: SHIP + ' highlight' in own(tb)[1] and 'OTHER ONE sar' in own(tb)[1], 'ship tags not copied'); wait(lambda: '338224000,DOC MAYNARD,fill,passenger,fill' in own(tb)[2], 'names not copied'); wait(lambda: 'Named by: You, on this station' in ship(), 'still named by them')
        # a copy is nobody else's business: not sent back, not theirs to take, and taking it off takes nothing from them
        time.sleep(18); assert shared(ta)[('ac', 'A11111')] == ('law', 'Unit ta', 'Unit ta') and shared(ta)[('shi', '338224000')][2] == 'Unit ta', shared(ta)
        ta.api('/api/acreg', {'roles': 'N999ZZ med'}); wait(lambda: ('ac', 'A11111') not in shared(tb), 'the removal did not come', 40); time.sleep(17); assert 'A11111 law' in own(tb)[0] and ('ac', 'A11111') not in shared(ta), 'the copy went, or came back to them'
        tb.api('/api/acreg', {'roles': ''}); tb.api('/api/ais', {'mineMmsi': '338224000', 'name': '', 'kind': ''}); time.sleep(18); assert ('ac', 'N999ZZ') in shared(ta) and ('shi', '338224000') in shared(ta) and 'DOC MAYNARD' in own(ta)[2], 'taking off a copy removed theirs'
        # the List opens clear of the zoom and Tools buttons, and Emergencies opens from Tools
        e("()=>{go('map')}"); wait(lambda: e("()=>!!MLIST.el"), 'no list'); pb.wait_for_timeout(900); e("()=>{MLIST.show(true);MLIST.place(0,0);MLIST.show(false);MLIST.show(true)}"); assert e("()=>{const a=MLIST.el.getBoundingClientRect(),b=document.querySelector('#mapBox .leaflet-top.leaflet-left').getBoundingClientRect();return a.left>=b.right||a.top>=b.bottom}"), 'the buttons cover the list'
        pb.click('#mapToolsBtn'); pb.click('#mapEmgCtl'); wait(lambda: pb.is_visible('#emgDlg'), 'no emergencies window'); assert 'None heard' in pb.inner_text('#emgDlg'); pb.click('#emgDlgX'); assert not pb.is_visible('#emgDlg')
        for c in both: c.stop(); copies.remove(c); c.log.close()

    @check('save buttons: orange with the reason when a save is stopped, purple once it can be saved')
    def _():
        st = lambda s: ev("s=>{const b=document.querySelector(s),u=b.nextElementSibling;return [b.textContent.trim(),b.classList.contains('dirty'),b.classList.contains('blocked'),u&&u.classList.contains('unsaved')?u.textContent:'',getComputedStyle(b).backgroundColor]}", s)
        ORANGE, PURPLE = 'rgb(255, 138, 31)', 'rgb(176, 38, 255)'
        ev("()=>{go('map');OBJ.open(null,47.61,-122.65)}"); pa.wait_for_timeout(300); assert st('#objSave')[:4] == ['Save and send', False, False, ''], st('#objSave')
        for _i in (1, 2):   # twice: the second try used to say Saved
            pa.click('#objSave'); pa.wait_for_timeout(400); s = st('#objSave'); assert s[0] == 'Not saved' and s[2] and s[3] == 'Give the object a name.' and s[4] == ORANGE, s
            pa.wait_for_timeout(1700); assert st('#objSave')[0] != 'Saved ✓', 'said Saved with no name'
        pa.wait_for_timeout(1500); s = st('#objSave'); assert s[0] == 'Save and send' and s[2] and s[4] == ORANGE, ('went back by itself', s); assert pa.evaluate("()=>{const r=document.querySelector('#objSave').getBoundingClientRect();return r.bottom<=innerHeight&&r.top>=0}"), 'the reason scrolled out of view'
        pa.fill('#oComment', 'x'); assert st('#objSave')[2], 'purple with no name'
        pa.fill('#oName', 'SAVE1'); pa.wait_for_timeout(300); s = st('#objSave'); assert not s[2] and s[3] == 'Unsaved changes' and s[4] == PURPLE, s
        pa.fill('#oLat', '95'); pa.wait_for_timeout(300); s = st('#objSave'); assert s[2] and 'latitude' in s[3], s
        pa.fill('#oLat', '47.61'); pa.click('#objSave'); wait(lambda: not ev("()=>$('#objDlg').classList.contains('show')"), 'the object never saved')
        ev("()=>OBJ.open(MAP.objs.find(o=>o.name==='SAVE1'))"); pa.wait_for_timeout(300); assert st('#objSave')[:4] == ['Save and send', False, False, ''], ('left over', st('#objSave')); pa.click('#objClose')
        # what the host refuses turns it orange too, and it stays until something changes
        r = ev('''async()=>{const b=$('#objSave');OBJ.open(null,47.6,-122.6);SAVE.click(b);try{await api('/api/objects',{name:'',lat:1,lon:1,sym:'/o'})}catch(e){}const o=[b.classList.contains('blocked'),b.nextElementSibling.textContent];OBJ.close();return o}''')
        assert r[0] and r[1] not in ('', 'Unsaved changes'), r
        # a question answered No: nothing was saved, so it says nothing
        r = ev('''async()=>{const b=$('#objSave');OBJ.open(null,47.6,-122.6);SAVE.click(b);const q=ASK.yes('Really?');await new Promise(r=>setTimeout(r,2000));document.querySelector('dialog[open]').close();await q;await new Promise(r=>setTimeout(r,2500));const t=b.textContent;OBJ.close();return t}'''); assert r == 'Save and send', r
        r = ev('''()=>{GEO.open();GEO.edit({id:'',name:'',kind:'circle',lat:47.6,lon:-122.6,r:500,kinds:'s'});SAVE.check($('#geoSave'));const a=$('#geoSave').nextElementSibling.textContent;$('#geoNameIn').value='Home';SAVE.check($('#geoSave'));const b=$('#geoSave').classList.contains('blocked');SAVE.dirty($('#geoSave'),false);$('#geoDlg').classList.remove('show');GEO.cur=null;return [a,b]}'''); assert r == ['Give the geofence a name.', False], r
        ev("()=>api('/api/objects',{delete:'SAVE1',lat:47.61,lon:-122.65}).then(r=>{MAP.objs=r.objects;OBJ.render();MAP.drawObjs()})")

    @check('chat: kept 7 days, and a message can be deleted for everyone')
    def _():
        import base64; port = {n: free() for n in 'pq'}; lid = {'p': '7' * 16, 'q': '8' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode(); now = int(time.time() * 1000)
        def cfg(n, m): return {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1' + m, 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('chp', 'W7TST-1', cfg('p', 'q')), Copy('chq', 'W7TST-2', cfg('q', 'p')); texts = lambda c: [e['text'] for e in c.api('/api/chat')['list']]
        try:
            x.stop(); old = lambda i, days, text: {'id': lid['q'] + f':{i}', 'ts': now - days * 86400000, 'from': lid['q'], 'fromName': 'Unit q', 'fromCall': '', 'to': '*', 'toName': 'Everyone', 'text': text, 'dir': 'in'}
            with open(os.path.join(x.dir, 'chat-log.json'), 'w') as f: json.dump([old(1, 9, 'Nine days old'), old(2, 2, 'Two days old')], f)
            x.start(); assert texts(x) == ['Two days old'], texts(x); assert 'Nine' not in open(os.path.join(x.dir, 'chat-log.json')).read(), 'still on the disk'
            wait(lambda: x.api('/api/links').get('linkedCount') == 1, 'not linked', 60); px = x.page(browser); ev("()=>{go('chat')}", None, px)
            x.api('/api/chat', {'to': '*', 'text': 'Sent by mistake'}); x.api('/api/chat', {'to': '*', 'text': 'Keep this'}); y.api('/api/chat', {'to': '*', 'text': 'From the other one'}); wait(lambda: {'Sent by mistake', 'Keep this'} <= set(texts(y)) and 'From the other one' in texts(x), 'chat did not arrive')
            b = px.locator('#chatBubbles .bub', has_text='Sent by mistake'); wait(lambda: b.count() == 1, 'not on the page'); b.locator('.bdel').click(); assert 'for everyone' in px.inner_text('#askDlg'); px.click('#askYes'); wait(lambda: 'Sent by mistake' not in texts(x) + texts(y), f'not deleted everywhere: {texts(y)}'); wait(lambda: b.count() == 0, 'still on the page')
            if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'chat.png')
            b = px.locator('#chatBubbles .bub', has_text='From the other one'); b.locator('.bdel').click(); assert 'this CommsUnit only' in px.inner_text('#askDlg'); px.click('#askYes'); wait(lambda: 'From the other one' not in texts(x), 'not deleted here'); assert 'From the other one' in texts(y), 'deleted at the station that wrote it'
            time.sleep(3); x.stop(); x.start(); wait(lambda: x.api('/api/links').get('linkedCount') == 1, 'not linked again', 60); time.sleep(4); assert sorted(texts(x)) == ['Keep this', 'Two days old'], f'the catch-up brought it back: {texts(x)}'
            for c in (x, y): assert 'Sent by mistake' not in ''.join(open(os.path.join(c.dir, f)).read() for f in ('chat-log.json', 'mesh-store.json') if os.path.exists(os.path.join(c.dir, f))), 'the text is still on the disk'
            px.reload(); px.wait_for_timeout(3000); ev("()=>{go('chat')}", None, px); px.click('#chatClear'); px.click('#askYes'); wait(lambda: texts(x) == [], 'the conversation is still there'); assert 'Keep this' in texts(y); px.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check('SSIDs: none above 15 by radio, and the packet terminal has its own')
    def _():
        o = {'name': 'SSID20', 'oldName': '', 'lat': 47.6, 'lon': -122.6, 'sym': '/h', 'comment': 'x', 'every': 0, 'path': '', 'from': 'W7TST-20'}
        for bad in ({'via': 'rf'}, {'via': 'both'}, {'via': 'rf', 'from': 'W7TST-1', 'path': 'W7UP-16'}):
            try: a.api('/api/objects', {**o, **bad}); raise AssertionError(f'{bad} was accepted')
            except urllib.error.HTTPError as e: assert '0 to 15' in json.load(e)['error']
        a.api('/api/objects', {**o, 'via': 'is'}); assert any(x['name'] == 'SSID20' for x in a.api('/api/objects')['objects']), 'one for APRS-IS alone was refused'; a.api('/api/objects', {'delete': 'SSID20'})
        t = lambda v: a.api('/api/agw', {'action': 'ssid', 'ssid': v}); st = a.api('/api/agw'); assert st['call'] == 'W7TST-1' and st['ssid'] == '', st
        assert t('7')['state']['call'] == 'W7TST-7'; ev("()=>{go('packet')}"); wait(lambda: pa.inner_text('#ptMe') == 'W7TST-7' and pa.input_value('#ptSsid') == '7', 'the page does not show it')
        try: r = t('16')
        except urllib.error.HTTPError as e: r = json.load(e)
        assert '0 to 15' in r['error'], r
        pa.select_option('#ptSsid', ''); wait(lambda: a.api('/api/agw')['call'] == 'W7TST-1', 'not back to the same as APRS')

    @check('SHARES: a channel the radio says it can\'t transmit on is marked, without transmitting')
    def _():
        c = Copy('rng', 'W7TST-1', {'testTxRanges': '1.8-1.999999,5.1-5.9,7.0-7.3'}); cat = os.path.join(c.dir, 'cat.bin')
        try:
            c.api('/api/connections', {'list': [{'id': 'hf1', 'name': 'HF radio', 'radio': 'ic7300', 'iface': 'sound', 'ptt': 'cat', 'catProto': 'icom', 'civ': '94', 'pttPort': 'file:' + cat, 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}]})
            sh = lambda **b: c.api('/api/shares', b or None); sh(action='setup', call='NCS999', org='Test', conn='hf1', pw='', ok=True); ch = lambda n, f, sb='USB': {'name': n, 'when': '', 'mhz': str(f), 'sb': sb, 'mode': 'ardop', 'gw': 'NCS111', 'to': ''}
            plan = [ch('Inside', 5.2), ch('Outside', 6.7771), ch('Top edge', 5.899), ch('Top edge, lower', 5.899, 'LSB')]; s = sh(action='plan', plan=plan); assert [x['tx'] for x in s['plan']] == ['yes', 'no', 'no', 'yes'], s['plan']; assert '2 channels' in s['range'], s['range']
            p = c.page(browser); ev("()=>{go('shares')}", None, p); wait(lambda: p.locator('text=The radio says it can\'t transmit there').count() == 2, 'not marked on the page')
            if os.environ.get('SHOT'): p.screenshot(path=os.environ['SHOT'] + 'range.png', full_page=True)
            open(os.path.join(c.dir, 'port-busy.txt'), 'w').write('WSJT-X'); s = sh(action='range'); assert 'WSJT-X is using the radio' in s['range'] and not any(x['tx'] for x in s['plan']), s['range']; os.remove(os.path.join(c.dir, 'port-busy.txt'))
            log = open(os.path.join(c.dir, "studio.log"), encoding="utf-8", errors="replace").read(); bad = [l for l in log.splitlines() if "6.777" in l or "5.899" in l]; assert not bad, f"a frequency is in the log: {bad}"
            assert b'\x1c\x00\x01' not in open(cat, 'rb').read(), 'the radio was keyed'; p.close()
        finally: c.stop(); c.log.close()

    if os.name != 'nt':   # its pretend Pat is a shell script
        @check('the radio is let go between calls, and a call waits for WSJT-X or closes it')
        def _():
            c = Copy('sh3', 'W7TST-1'); mo = []; busy = os.path.join(c.dir, 'port-busy.txt'); cat = os.path.join(c.dir, 'cat.bin')
            try:
                pat = os.path.join(c.dir, 'pat'); py = os.path.join(c.dir, 'pat.py'); open(py, 'w').write(PAT_ARDOP); open(pat, 'w').write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(pat, 0o755)
                c.api('/api/connections', {'list': [{'id': 'hf1', 'name': 'IC-7300', 'radio': 'ic7300', 'iface': 'sound', 'ptt': 'cat', 'catProto': 'icom', 'civ': '94', 'pttPort': 'file:' + cat, 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}]})
                c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'patPath': pat, 'auto': '0'}); c.api('/api/winlink', {'action': 'setPassword', 'password': 'SECRET12'}); m = ArdopModem(c.api('/api/connections')['status']['hf1:ardop']['port']); mo.append(m)
                wl = lambda: c.api('/api/winlink'); mail = lambda o, **a: c.api('/api/winlink', {'action': 'mail', 'op': o, 'args': a}); call = lambda: mail('connect', path='ardop:hf1', url='ardop:///W7GW-10?freq=3590', gw='W7GW-10'); calls = lambda: len([l for l in m.log if l.startswith('ARQCALL')])
                time.sleep(1); assert not os.path.exists(cat), 'the port was opened with no call to make'; p = c.page(browser); ev("()=>{go('winlink')}", None, p)
                open(busy, 'w').write('WSJT-X'); call(); w = wait(lambda: wl()['portWait'], f"it did not wait: {wl()['lastResult']}"); assert w['prog'] == 'WSJT-X' and w['text'] == 'WSJT-X is using IC-7300', w; wait(lambda: p.is_visible('[data-wlclose]'), 'no button to close it')
                if os.environ.get('SHOT'): p.screenshot(path=os.environ['SHOT'] + 'wait.png')
                time.sleep(2); assert calls() == 0 and not os.path.exists(cat); p.click('[data-wlclose]'); p.click('#askYes'); wait(lambda: not wl()['busy'] and 'via W7GW-10' in (wl()['lastResult'] or ''), f"no call after it closed: {wl()['lastResult']}", 60); assert not os.path.exists(busy) and calls() == 1 and not p.is_visible('[data-wlclose]')
                open(busy, 'w').write('Something'); call(); w = wait(lambda: wl()['portWait'], 'the radio was kept after the call'); assert w['text'] == 'Another program is using IC-7300' and not w['prog'], w; mail('stop'); wait(lambda: not wl()['busy'], 'Stop did not end the wait'); assert calls() == 1 and not wl()['portWait']
                call(); wait(lambda: wl()['portWait'], 'no wait'); os.remove(busy); wait(lambda: not wl()['busy'] and calls() == 2, 'it did not call when the radio was free', 60); p.close()
            finally:
                for m in mo: m.close()
                c.proc.terminate(); c.proc.wait(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('a weather station at home is drawn beside the station, not on top of it')
    def _():
        ev("()=>go('map')"); wait(lambda: ev('()=>!!MAP.map'), 'no map'); r = ev("""()=>{const la=MY.lat,lo=MY.lon;MY.lat=47.6;MY.lon=-122.6;const c=$('#mapMe'),was=c.checked;c.checked=true;const at=(k,la,lo)=>{MAP.upd(k,{label:k,lat:la,lon:lo,symT:'/',symC:'_',ts:Date.now(),wx:{tf:50,spd:3,dir:10}},'rf');const o=MAP.icon(MAP.ents[k]).options;delete MAP.ents[k];return [o.iconAnchor[1],o.iconSize[1],o.popupAnchor[1]]};
          const home=at('W7WXA-13',47.6,-122.6),far=at('W7WXB-13',47.7,-122.6);c.checked=false;const alone=at('W7WXC-13',47.6,-122.6);c.checked=was;MY.lat=la;MY.lon=lo;return {home,far,alone}}""")
        z = r['far'][1]; assert r['far'][0] == z / 2 and r['alone'][0] == z / 2, r; assert r['home'][0] <= -z / 2 - 4 and r['home'][2] > r['far'][2] + z, f'still on top: {r}'

    @check('Winlink: a forecast for each HF gateway, and the test leaves mail at Winlink')
    def _():
        gw = lambda call, qual: {'call': call, 'grid': 'CN87', 'km': 50, 'az': '10', 'modes': 'VARA', 'dial': '7103.0', 'freq': '7104.5', 'qual': qual, 'url': f'varahf:///{call}?freq=7103', 'kind': 'varahf'}
        show = lambda voa, *l: ev("async([l,v])=>{const k=WLM.call,p=WLM.viaPath;WLM.viaPath=()=>({id:'varahf:x',kind:'varahf',name:'VARA HF on HF radio',cat:true});WLM.call=async()=>({list:l,ts:Date.now(),voacap:v});go('winlink');await WLM.gateways();const t=$('#wlPane').innerText;WLM.call=k;WLM.viaPath=p;return t}", [list(l), voa])
        t = show(True, gw('W7GUD', '82%'), gw('W7FAR', '41%'), gw('W7BAD', '3%'), gw('W7NON', 'N/A')); assert all(x in t for x in ('Forecast', 'Good', 'Fair', 'Poor')) and 'install VOACAP' not in t, t
        if os.environ.get('SHOT'): show(True, gw('W7GUD', '82%'), gw('W7FAR', '41%'), gw('W7BAD', '3%'), gw('W7NON', 'N/A')); pa.screenshot(path=os.environ['SHOT'] + 'forecast.png')
        t = show(False, gw('W7GUD', 'N/A')); assert 'install VOACAP' in t and 'Good' not in t, t; ev("()=>{WLM.mode='list';go('station')}")
        src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'host', 'Winlink.cs'), encoding='utf-8-sig').read(); i = src.index('if (step == "login")'); assert 'leaveMail: true' in src[i:i + 900], 'the login test would take the mail'

    @check('chat groups: only the members see one, through a station that is not in it, with catch-up, changes and leaving')
    def _():
        import base64; names = ('gp', 'gq', 'gr'); port = {n: free() for n in names}; lid = {n: str(i) * 16 for i, n in enumerate(names, 4)}; key = lambda a, b: base64.b64encode((''.join(sorted((lid[a], lid[b]))) * 16).encode()[:32]).decode()
        links = {'gp': ('gq',), 'gq': ('gp', 'gr'), 'gr': ('gq',)}   # p and r reach each other only through q
        cfg = lambda n: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key(n, m), 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}} for m in links[n]])}
        x, q, r = cs = [Copy(n, f'W7TST-{i}', cfg(n)) for i, n in enumerate(names, 1)]; chat = lambda c: c.api('/api/chat'); texts = lambda c: [e['text'] for e in chat(c)['list']]
        try:
            wait(lambda: all(c.api('/api/links').get('linkedCount') == 2 for c in cs), 'not all linked', 90); px = x.page(browser); ev("()=>go('chat')", None, px); wait(lambda: len(ev('()=>CHAT.stations()', None, px)) == 2, 'stations missing')
            px.click('[data-chatnew]'); assert px.is_disabled('#cgSave'); px.fill('#cgName', 'Logistics'); assert 'Tick' in px.inner_text('#cgWhy'); px.check(f'[data-cgm][value="{lid["gr"]}"]')
            if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'group1.png')
            px.click('#cgSave'); wait(lambda: [g['name'] for g in chat(r)['groups']] == ['Logistics'], 'the group did not reach its member'); gid = chat(x)['groups'][0]['id']; assert not chat(q)['groups'], 'a station outside it has the group'
            px.fill('#chatText', 'Two trucks at 20:00'); px.click('#chatSend'); wait(lambda: 'Two trucks at 20:00' in texts(r), 'no message in the group'); r.api('/api/chat', {'to': gid, 'text': 'Copy'}); wait(lambda: 'Copy' in texts(x), 'no answer'); assert texts(q) == [], f'a station outside the group shows it: {texts(q)}'
            e = next(z for z in chat(r)['list'] if 'trucks' in z['text']); assert e['to'] == gid and e['toName'] == 'Logistics', e; wait(lambda: 'Delivered to Unit gr' in px.inner_text('#chatBubbles'), 'not shown as delivered'); assert px.inner_text('#chatInfo') == 'You, Unit gr'
            if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'group2.png')
            try: q.api('/api/chat', {'to': gid, 'text': 'Hello?'}); raise AssertionError('a station outside the group wrote in it')
            except urllib.error.HTTPError as er: assert 'not in that group' in json.load(er)['error']
            # a member that's off: a second group, and a message in each, reach it when it's back
            r.stop(); g2 = x.api('/api/chat', {'action': 'group', 'id': '', 'name': 'Radio repair', 'members': [lid['gr'], lid['gq']]})['id']; x.api('/api/chat', {'to': g2, 'text': 'While you were off'}); x.api('/api/chat', {'to': gid, 'text': 'Trucks left'}); wait(lambda: 'While you were off' in texts(q), 'the second group did not work')
            r.start(); wait(lambda: {'While you were off', 'Trucks left'} <= set(texts(r)), f'nothing was caught up: {texts(r)}', 60); assert sorted(g['name'] for g in chat(r)['groups']) == ['Logistics', 'Radio repair']
            r.api('/api/chat', {'action': 'group', 'id': gid, 'name': 'Supply', 'members': [lid['gp'], lid['gq']]}); wait(lambda: 'Supply' in [g['name'] for g in chat(q)['groups']] and 'Supply' in px.inner_text('#chatConvs'), 'a change did not reach everyone'); assert 'Trucks left' not in texts(q), 'someone added later sees what was written before'
            try: x.api('/api/chat', {'action': 'group', 'id': '', 'name': 'supply', 'members': [lid['gq']]}); raise AssertionError('two groups with one name')
            except urllib.error.HTTPError as er: assert 'already have' in json.load(er)['error']
            q.api('/api/chat', {'action': 'leave', 'id': gid}); wait(lambda: [m['id'] for g in chat(x)['groups'] if g['id'] == gid for m in g['members']] == [lid['gr']], 'leaving did not reach the others'); x.api('/api/chat', {'to': gid, 'text': 'Only us now'}); wait(lambda: 'Only us now' in texts(r), 'the group stopped working'); time.sleep(1); assert 'Only us now' not in texts(q), 'it still gets messages after leaving'
            m = next(z for z in chat(x)['list'] if z['text'] == 'Only us now'); x.api('/api/chat', {'action': 'delete', 'id': m['id']}); wait(lambda: 'Only us now' not in texts(r), 'a deleted group message is still there'); x.api('/api/chat', {'action': 'delete', 'thread': gid}); assert not [z for z in chat(x)['list'] if z['to'] == gid] and 'While you were off' in texts(x), 'deleting a group conversation took the wrong messages'; px.close()
        finally:
            for c in cs: c.stop(); c.log.close()

    @check('events: tick something on the map, a color for each event, show only one, shared with linked copies')
    def _():
        import base64; port = {n: free() for n in 'uv'}; lid = {'u': 'a' * 16, 'v': 'b' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('evu', 'W7TST-1', cfg('u', 'v')), Copy('evv', 'W7TST-2', cfg('v', 'u')); E = lambda c, **b: c.api('/api/mapevents', b or None)
        put = "()=>{go('map');MAP.map.setView([47.6,-122.6],11,{animate:false});[['W7AAA-9',47.6,-122.6],['W7BBB-9',47.62,-122.55],['W7CCC-9',47.58,-122.65]].forEach(([k,la,lo])=>MAP.upd(k,{label:k,lat:la,lon:lo,symT:'/',symC:'>',ts:Date.now()},'rf'));$('#mapAprs').checked=true;MAP.redrawAll()}"
        try:
            run = E(x, action='event', id='', name='Harbor Run')['id']; sar = E(x, action='event', id='', name='Ridge search')['id']; assert len({e['color'] for e in E(x)['events']}) == 2, 'two events with one color'
            wait(lambda: len(E(y)['events']) == 2, 'events did not reach the linked copy', 60); px, pv = x.page(browser), y.page(browser)
            for p in (px, pv): wait(lambda: ev('()=>typeof MAP!=="undefined"', None, p), 'no page'); ev("()=>go('map')", None, p); wait(lambda: ev('()=>!!MAP.map', None, p), 'no map'); ev(put, None, p)
            ev("()=>MAP.marks['W7AAA-9'].openPopup()", None, px); roll(px, 'ev'); px.check('.leaflet-popup .pp-ev label:has-text("Harbor Run") input'); wait(lambda: E(y)['things'], 'a tick did not reach the linked copy'); wait(lambda: ev("()=>EVT.of('W7AAA-9').length", None, px) == 1, 'not ticked here'); px.check('.leaflet-popup .pp-ev label:has-text("Ridge search") input'); wait(lambda: ev("()=>EVT.of('W7AAA-9').length", None, pv) == 2, 'the second event is missing at the linked copy')
            E(x, action='thing', key='W7BBB-9', event=sar, on=True, label='W7BBB-9'); ring = lambda p, k: ev("k=>{const r=EVT.rings[k];return r&&MAP.map.hasLayer(r)?r.getElement().firstChild.getAttribute('style'):''}", k, p)
            wait(lambda: ring(pv, 'W7BBB-9'), 'no circle at the linked copy'); cols = {e['id']: e['color'].lower() for e in E(x)['events']}; st = ring(px, 'W7AAA-9').lower(); assert 'conic' in st and ring(px, 'W7CCC-9') == '' and 'conic' not in ring(px, 'W7BBB-9'), st
            if os.environ.get('SHOT'): px.wait_for_timeout(500); px.screenshot(path=os.environ['SHOT'] + 'ev1.png')
            vis = lambda p: ev("()=>['W7AAA-9','W7BBB-9','W7CCC-9'].filter(k=>MAP.marks[k]&&MAP.visible(MAP.ents[k]))", None, p); assert len(vis(px)) == 3
            px.click('#mapToolsBtn'); px.click('#mapEvtCtl'); px.click(f'[data-evpick="{run}"]'); assert vis(px) == ['W7AAA-9'] and 'Showing only Harbor Run' in px.inner_text('#evNote') and not px.query_selector('[data-evgo="W7BBB-9"]'), vis(px); assert len(vis(pv)) == 3, 'it changed what the other station shows'
            if os.environ.get('SHOT'): px.wait_for_timeout(300); px.screenshot(path=os.environ['SHOT'] + 'ev2.png')
            for i in range(20):
                ev("r=>{EVT.cur=r;EVT.all()}", run, px); px.click('[data-evall]'); assert not ev("()=>EVT.cur", None, px), f'press {i} did nothing'
            ev("r=>{EVT.cur=r;EVT.all()}", run, px)
            px.click('[data-evall]'); wait(lambda: len(vis(px)) == 3, lambda: f'not everything is back: {vis(px)} ' + str(ev("()=>[EVT.cur,Object.keys(MAP.marks).join(),MAP.map.getZoom(),$('#evNote').hidden,['W7AAA-9','W7BBB-9','W7CCC-9'].map(k=>MAP.ents[k]&&[MAP.ents[k].ts-Date.now(),MAP.visible(MAP.ents[k])])]", None, px))); assert not px.is_visible('#evNote')
            # made on the page from a card, and one of this station's own objects
            x.api('/api/objects', {'name': 'AID1', 'oldName': '', 'lat': 47.61, 'lon': -122.6, 'sym': '/+', 'comment': '', 'every': 0, 'path': '', 'via': 'is', 'from': 'W7TST-1'}); px.reload(); px.wait_for_timeout(3000); ev("()=>go('map')", None, px); wait(lambda: ev("()=>!!(MAP.map&&MAP.objMarks.AID1)", None, px), 'no object'); ev("()=>OBJ.open(OBJ.byName('AID1'))", None, px); px.check('#objEvents label:has-text("Harbor Run") input'); wait(lambda: ring(px, 'obj:AID1'), 'no circle around your own object'); ev("()=>OBJ.close()", None, px)
            y.stop(); E(x, action='finish', id=sar); E(x, action='event', id=run, name='Harbor Run 2027', color='#FFFFFF'); y.start(); wait(lambda: [e['name'] for e in E(y)['events']] == ['Harbor Run 2027'], f'a station that was off did not catch up: {E(y)["events"]}', 60); wait(lambda: not ring(px, 'W7BBB-9'), 'a finished event still has a circle')
            for bad, why in (({'action': 'event', 'id': '', 'name': 'harbor run 2027'}, 'already'), ({'action': 'thing', 'key': 'W7AAA-9', 'event': sar, 'on': True}, 'finished')):
                try: E(x, **bad); raise AssertionError(f'{bad} was accepted')
                except urllib.error.HTTPError as er: assert why in json.load(er)['error']
            px.close(); pv.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check('earthquakes: on the map, alert, one sent to APRS with an end, automatic sending by one station, three at most')
    def _():
        import base64; import pathlib; d = os.path.join(work, 'usgs'); os.makedirs(d); now = lambda: int(time.time() * 1000); qs = []
        def q(i, mag, ago=5, lat=47.6, lon=-122.7, typ='earthquake', km=22.5): return {'type': 'Feature', 'id': i, 'properties': {'mag': mag, 'place': '5 mi N of ' + i, 'time': now() - int(ago * 60000), 'type': typ, 'status': 'automatic'}, 'geometry': {'type': 'Point', 'coordinates': [lon, lat, km]}}
        def put(*l): qs[:] = l; [open(os.path.join(d, n), 'w').write(json.dumps({'type': 'FeatureCollection', 'features': qs})) for n in ('2.5_week.geojson', '2.5_hour.geojson', '1.0_week.geojson', '1.0_hour.geojson')]
        put(q('big', 4.2), q('old', 5.1, 3000), q('far', 6.0, 30, 36, -120), q('blast', 3.0, typ='quarry blast'), q('tiny', 1.4))
        port = {n: free() for n in 'uv'}; lid = {'u': 'a' * 16, 'v': 'b' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode(); here = json.dumps({'lat': 47.56, 'lon': -122.63, 'call': 'W7TST-1', 'sym': '/-'})
        cfg = lambda n, m: {'eqBase': pathlib.Path(d).as_uri() + '/', 'isBeacon': here, 'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('equ', 'W7TST-1', cfg('u', 'v')), Copy('eqv', 'W7TST-2', cfg('v', 'u')); E = lambda c, **b: c.api('/api/quakes', b or None); S = lambda c, k, v: E(c, action='set', key=k, value=v); objs = lambda c: {o['name']: o for o in c.api('/api/objects')['objects']}
        try:
            assert E(x)['on'] is False and not E(x)['auto'] and not E(x)['list']; time.sleep(1); S(x, 'on', 'true'); r = wait(lambda: (lambda g: g if g['list'] and g['alerts'] else None)(E(x)), 'no earthquakes'); assert r['pos'], r
            assert [z['id'] for z in r['list']] == ['big', 'old'] and [z['id'] for z in r['alerts']] == ['big'], r; z = r['list'][0]; hh = time.strftime('%H%M', time.localtime(z['at'] / 1000)); assert z['name'] == 'EQ-' + hh and z['text'] == f'M4.2 14 mi deep {hh} local, USGS' and z['mi'] < 6, z; assert not objs(x), 'sent without being asked'
            S(x, 'far', '9999'); S(x, 'min', '1'); wait(lambda: len(E(x)['list']) == 4, 'smaller and farther ones are missing'); S(x, 'min', '2.5'); S(x, 'far', '300')
            p = x.page(browser); p.wait_for_selector('#eqAlert', timeout=15000); assert 'magnitude 4.2' in p.inner_text('#eqAlert'); p.click('#eqAlert .btn.primary'); p.wait_for_selector('.eqwin .eqcard', timeout=15000); wait(lambda: not p.query_selector('#eqAlert'), 'the alert stays'); wait(lambda: len(p.query_selector_all('.eqpin')) == 2, 'not on the map')
            if os.environ.get('SHOT'): p.wait_for_timeout(600); p.screenshot(path=os.environ['SHOT'] + 'eq1.png')
            p.click('[data-eqsend]'); o = wait(lambda: objs(x).get('EQ-' + hh), 'not sent'); assert o['sym'] == '\\Q' and o['every'] == 30 and o['via'] == 'rf' and 115 < (o['until'] - now()) / 60000 <= 120, o; wait(lambda: p.query_selector('[data-eqstop]'), 'no Stop sending')
            if os.environ.get('SHOT'): p.wait_for_timeout(600); p.screenshot(path=os.environ['SHOT'] + 'eq2.png')
            S(y, 'on', 'true'); wait(lambda: any(z['id'] == 'big' and z['by'] == 'Unit u' for z in E(y)['list']), 'the other station does not know who sends it', 60)
            try: E(y, action='send', id='big'); raise AssertionError('sent twice')
            except urllib.error.HTTPError as er: assert 'already' in json.load(er)['error']
            p.click('[data-eqstop]'); wait(lambda: not objs(x), 'not stopped')
            # automatic at both: each new one goes out from one of them, and older ones don't
            S(x, 'auto', '3'); S(y, 'auto', '3'); time.sleep(1.5); put(*qs, q('a1', 3.1, 0), q('a2', 3.3, 0), q('a3', 3.6, 0), q('a4', 2.9, 0), q('a5', 5.0, 0, 46.0))
            def both(): return [(c, z['id']) for c in (x, y) for z in E(c)['list'] if z['state'] == 'sent']
            wait(lambda: len(both()) == 3, f'not sent automatically: {both()} {E(x)["note"]} {E(x)["err"]}', 150); time.sleep(25); b = both(); assert sorted(i for _, i in b) == ['a1', 'a2', 'a3'] and len(objs(x)) + len(objs(y)) >= 3, b
            # a stronger one takes the weakest one's place; one USGS withdraws goes away
            put(*qs, q('a6', 4.8, 0)); wait(lambda: sorted(i for _, i in both()) == ['a2', 'a3', 'a6'], f'a stronger one did not go out: {both()}', 150)
            put(*[z for z in qs if z['id'] != 'a6']); S(x, 'min', '1'); S(y, 'min', '1'); wait(lambda: 'a6' not in [i for _, i in both()], 'a withdrawn one is still sent', 60)
            # its time is up: it goes by itself, also when the computer was off
            x.stop(); f = os.path.join(x.dir, 'settings.json'); s = json.load(open(f)); l = json.loads(s.get('objects') or '[]'); l.append({'name': 'EQ-0001', 'lat': 47.6, 'lon': -122.6, 'sym': '\\Q', 'comment': 'x', 'every': 30, 'path': '', 'via': 'rf', 'from': 'W7TST-1', 'last': now(), 'step': 2, 'until': now() - 1000}); s['objects'] = json.dumps(l); json.dump(s, open(f, 'w')); x.start(); wait(lambda: 'EQ-0001' not in objs(x), 'an object past its end is still sent', 60); p.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    @check('incident page: forms and documents by period at every linked copy, versions, a document read and replaced')
    def _():
        import base64, zlib, struct; port = {n: free() for n in 'uv'}; lid = {'u': 'a' * 16, 'v': 'b' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}])}
        x, y = Copy('icu', 'W7TST-1', cfg('u', 'v')), Copy('icv', 'W7TST-2', cfg('v', 'u')); docs = lambda c: c.api('/api/incdocs')['docs']; forms = lambda c: c.api('/api/forms')['list']
        day = lambda n: time.strftime('%Y-%m-%d', time.localtime(time.time() + n * 86400)); D0, D1, D2 = day(0), day(1), day(2); F = lambda c, a, **b: c.api('/api/forms', {'action': a, **b})
        def pdf(text):   # a small one, compressed, as a printer makes them
            s = zlib.compress(b'BT /F1 12 Tf 50 700 Td (' + text.encode() + b') Tj ET'); objs = [b'<</Type/Catalog/Pages 2 0 R>>', b'<</Type/Pages/Kids[3 0 R]/Count 1>>', b'<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>', b'<</Length %d/Filter/FlateDecode>>stream\n' % len(s) + s + b'\nendstream', b'<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>']; out, at = b'%PDF-1.4\n', []
            for i, o in enumerate(objs, 1): at.append(len(out)); out += b'%d 0 obj\n' % i + o + b'\nendobj\n'
            n = len(out); return out + b'xref\n0 6\n0000000000 65535 f \n' + b''.join(b'%010d 00000 n \n' % a for a in at) + b'trailer<</Size 6/Root 1 0 R>>\nstartxref\n%d\n%%%%EOF' % n
        png = lambda w: b'\x89PNG\r\n\x1a\n' + b''.join(struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d)) for t, d in ((b'IHDR', struct.pack('>IIBBBBB', w, 40, 8, 2, 0, 0, 0)), (b'IDAT', zlib.compress((b'\0' + os.urandom(w * 3)) * 40)), (b'IEND', b'')))
        try:
            wait(lambda: any(s.get('reach') is not None for s in x.api('/api/links')['stations']), 'not linked', 60); p, q = x.page(browser), y.page(browser)
            per = {k + b: v for k in '23' for b, v in (('df', D0), ('tf', '00:00'), ('dt', D1), ('tt', '00:00'))}; plan = F(x, 'send', type='205', subject='Radio plan A', to='*', inc='Windstorm', data={'1': 'Windstorm', **per}); F(x, 'send', type='213', subject='Cots needed', to='zz' * 8, inc='Windstorm', data={'1': 'Windstorm', '4': 'Cots', '7': '20 cots'}); F(x, 'send', type='213', subject='Not for an incident', to='zz' * 8, inc='', data={'7': 'private'}); F(x, 'save', type='205A', subject='Mine only', to='', inc='Windstorm', data={'1': 'Windstorm', **per})
            wait(lambda: any(f['subject'] == 'Cots needed' for f in forms(y)), 'a form for another station is not on the calendar'); l = {f['subject']: f['dir'] for f in forms(y)}; assert l == {'Radio plan A': 'in', 'Cots needed': 'cal'}, l
            for pg in (p, q): pg.reload(); pg.wait_for_timeout(2500); ev("()=>{INC.cur='Windstorm';go('incident')}", None, pg); wait(lambda: ev("()=>!!document.querySelector('.icgrid')", None, pg), 'no calendar'); 
            cell = lambda pg, r: ev("r=>{const m=ICAL.m.rows.find(x=>x.k===r);return m?m.cells.filter(c=>c.l.length).map(c=>[c.s,c.e,c.l.length,ICAL.look(c.l[0]).t]):null}", r, pg); assert cell(q, '205') == [[0, 1, 1, 'Received']] or cell(q, '205') == [[0, 1, 1, 'Sent']], cell(q, '205'); assert cell(q, '205A') == [] and cell(p, '205A')[0][3] == 'Draft', 'a draft left its station'; assert ev("()=>ICAL.m.cols.length", None, p) == 2, 'no next period'
            ev("()=>go('forms')", None, q); ev("()=>{FORMS.box='all';FORMS.render()}", None, q); assert 'Cots' not in q.inner_text('#fmList'), 'somebody else\'s form is among the received ones'; ev("()=>go('incident')", None, q)
            # a PDF: its form and period are read from it; then a picture takes its place in the second period
            p.click('#icAdd'); p.set_input_files('#icFile', {'name': 'Org chart.pdf', 'mimeType': 'application/pdf', 'buffer': pdf(f'ICS 207  Operational Period: Date From: {D0} Date To: {D2} Time From: 00:00 Time To: 00:00')}); p.wait_for_selector('#icRow'); assert p.input_value('#icRow') == '207' and 'Read from the PDF' in p.inner_text('#icForm') and p.input_value('#icDt') == D2, p.inner_text('#icForm')
            if os.environ.get('SHOT'): p.screenshot(path=os.environ['SHOT'] + 'ic1.png')
            p.fill('#icWho', 'Planning Section'); p.click('[data-icd=next]'); p.click('[data-icd=next]'); wait(lambda: docs(y) and docs(y)[0]['have'], 'the document did not come over', 60); assert docs(y)[0]['who'] == 'Planning Section' and y.raw('/api/incdocs?open=' + docs(y)[0]['id']) == x.raw('/api/incdocs?open=' + docs(x)[0]['id'])
            wait(lambda: cell(q, '207') == [[0, 2, 1, 'PDF']], f"not on the other calendar: {cell(q, '207')}"); q.click('[data-ic^="e:207"], [data-ic^="d:"]'); q.click('[data-ica^="newer:"]'); big = png(1400); q.set_input_files('#icFile', {'name': 'IMG_1.png', 'mimeType': 'image/png', 'buffer': big}); q.wait_for_selector('#icRow'); q.click('[data-icp="1"]') if q.get_attribute('[data-icp="1"]', 'aria-pressed') != 'true' or q.get_attribute('[data-icp="0"]', 'aria-pressed') == 'true' else None
            if q.get_attribute('[data-icp="0"]', 'aria-pressed') == 'true': q.click('[data-icp="1"]')
            assert "takes its place" in q.inner_text('#icForm'), q.inner_text('#icForm'); q.click('[data-icd=next]'); q.click('[data-icd=next]'); wait(lambda: len(docs(x)) == 2 and all(d['have'] for d in docs(x)), 'the picture did not come over', 60); wait(lambda: [c[:3] for c in cell(p, '207')] == [[0, 1, 1], [1, 2, 1]], f"the newer one did not take its place: {cell(p, '207')}")
            # changed at the other station: version 2, and the first is kept
            q.click('[data-ic="f:' + plan['id'] + '"]'); q.click('[data-ica^="edit:"]'); q.wait_for_selector('#fmSend'); assert q.input_value('#fmTo') == '*'; wait(lambda: any(s.get('changing') for s in x.api('/api/links')['stations']), 'nobody sees that it is being changed', 40); q.click('#fmSend'); wait(lambda: any(f.get('ver') == 2 and f['dir'] == 'in' for f in forms(x)), 'version 2 did not arrive'); wait(lambda: cell(p, '205') and ev("()=>{const g=ICAL.items.find(i=>i.row==='205').g;return [ICAL.ver(g.f),g.old.length]}", None, p) == [2, 1], 'the calendar shows the old version')
            # two made at once: somebody picks, and both agree
            for c in (x, y): F(c, 'send', type='205', subject='Radio plan ' + c.name, to='*', inc='Windstorm', root=plan['id'], ver=3, data={'1': 'Windstorm', **per})
            wait(lambda: cell(p, '205') and cell(p, '205')[0][3] == 'Two versions', 'two versions at once are not shown'); p.click('[data-ic="f:' + plan['id'] + '"]'); p.click('[data-ica^="use:"]'); wait(lambda: cell(q, '205')[0][3] != 'Two versions', 'the choice did not reach the other station')
            if os.environ.get('SHOT'): p.wait_for_timeout(500); p.screenshot(path=os.environ['SHOT'] + 'ic2.png')
            p.fill('#icFind', 'cots'); assert ev("()=>document.querySelectorAll('.icrow').length", None, p) == 1; p.fill('#icFind', ''); p.click('[data-icview=list]'); assert ev("()=>document.querySelectorAll('.icline').length", None, p) >= 5; p.click('[data-icview=cal]')
            for bad, why in ((b'MZ not a picture at all', 'PDF or a picture'),):
                try: x.api('/api/incdocs', {'action': 'add', 'b64': base64.b64encode(bad).decode(), 'fname': 'a.pdf', 'row': '207', 'inc': 'Windstorm', 'per': {'df': D0, 'dt': D1}}); raise AssertionError('a program was taken as a document')
                except urllib.error.HTTPError as er: assert why in json.load(er)['error']
            i = docs(x)[0]['id']; x.api('/api/incdocs', {'action': 'remove', 'id': i}); wait(lambda: all(d['id'] != i for d in docs(y)), 'a removed document stays at the other station'); p.close(); q.close()
        finally:
            for c in (x, y): c.stop(); c.log.close()

    if os.name != 'nt':   # its pretend Pat is a shell script
        @check('antenna tuning: only when something changed, NO MATCH stops the call, and the radio goes back at the end')
        def _():
            good = lambda f, tuned: 1.3 if tuned else 6.0; r = Icom(good); c = Copy('ant', 'W7TST-1', {'privPortBase': '30100'}); pat = os.path.join(c.dir, 'pat'); py = os.path.join(c.dir, 'pat.py'); open(py, 'w').write(PAT_ARDOP); open(pat, 'w').write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(pat, 0o755); m = None
            conn = {'id': 'hf1', 'name': 'IC-7300', 'radio': 'ic7300', 'iface': 'sound', 'ptt': 'cat', 'catProto': 'icom', 'civ': '94', 'pttPort': f'tcp:{r.port}', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}
            last = lambda: c.api('/api/winlink')['lastResult'] or ''; ant = lambda **b: c.api('/api/anttune', b or None)['tune']; calls_ = lambda: len([l for l in m.log if l.startswith('ARQCALL')])
            def call(khz, want, n=1):
                k = len(r.air); wait(lambda: not c.api('/api/winlink')['busy'], 'still busy'); c.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': 'ardop:hf1', 'url': f'ardop:///W7GW-10?freq={khz}', 'gw': 'W7GW-10'}}); time.sleep(.3)
                wait(lambda: not c.api('/api/winlink')['busy'] and want in last(), lambda: f'{khz}: not {want}, but {last()} {r.log} {r.air} {ant()}', 40); return r.air[k:]
            try:
                c.api('/api/connections', {'list': [conn]}); m = ArdopModem(c.api('/api/connections')['status']['hf1:ardop']['port']); c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'patPath': pat, 'auto': '0'}); c.api('/api/winlink', {'action': 'setPassword', 'password': 'SECRET12'})
                # not set up: nothing new, and the radio goes back after the call
                air = call(7101, 'via W7GW-10'); assert r.tunes() == 0 and all(p == 128 for _, p in air) and r.mhz == 14.074, (r.log, air, r.mhz)
                # set up: tuned, checked at low power, called at full power, and left there
                conn['tuner'] = 'in'; c.api('/api/connections', {'list': [conn]}); r.mode = [1, 0, 2]; air = call(7101, 'via W7GW-10'); assert r.tunes() == 1 and air[0] == (7.101, 26) and air[1] == (7.101, 128) and r.power == 128, air; assert r.mhz == 7.101 and r.mode[:2] == [1, 1], 'it did not stay'
                air = call(7101, 'via W7GW-10'); assert r.tunes() == 1 and all(p == 128 for _, p in air), 'tuned again with nothing changed'
                r.mhz = 7.2; call(7101, 'via W7GW-10'); assert r.tunes() == 2, 'somebody moved the dial, and it was not tuned'
                r.tuner = 0; call(7101, 'via W7GW-10'); assert r.tunes() == 3, 'the tuner was off, and it was not tuned'
                # nothing changed that CommsUnit can see, but the antenna is bad: stopped as the call starts
                r.swr = lambda f, t: 5.0; k = calls_(); px = c.page(browser); air = call(7101, 'NO MATCH! CHECK ANTENNA'); assert r.tunes() == 3 and not r.ptt and len(air) == 1, (air, r.ptt); assert ant()['state'] == 'nomatch'; wait(lambda: 'NO MATCH! CHECK ANTENNA' in px.inner_text('#antNote'), 'not on the page')
                if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'nomatch.png')
                # tuned and still bad, or it can't be read: no call, at low power only
                k = calls_(); air = call(7101, 'NO MATCH! CHECK ANTENNA'); assert r.tunes() == 4 and calls_() == k and all(p == 26 for _, p in air) and r.power == 128, air; r.reads = False; air = call(7103, 'say what the SWR is'); assert calls_() == k and all(p == 26 for _, p in air); r.reads = True; r.swr = good
                px.click('[data-ant=again]'); wait(lambda: 'via W7GW-10' in last() and not c.api('/api/winlink')['busy'], f'Try again: {last()}', 40); assert calls_() == k + 1 and not px.is_visible('#antNote')
                # Stop while it tunes: the tuner is stopped and nothing is sent
                r.tune_s = 60; k = len(r.air); c.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': 'ardop:hf1', 'url': 'ardop:///W7GW-10?freq=3590', 'gw': 'W7GW-10'}}); wait(lambda: (ant() or {}).get('state') == 'tuning', 'not tuning', 30); wait(lambda: px.is_visible('[data-ant=stop]'), 'no Stop'); px.click('[data-ant=stop]'); wait(lambda: not c.api('/api/winlink')['busy'], 'it did not stop'); assert r.tuner == 0 and len(r.air) == k and ant() is None; r.tune_s = .3
                # by hand: waits, a tone on request, and then the call
                conn['tuner'] = 'hand'; c.api('/api/connections', {'list': [conn]}); k = calls_(); c.api('/api/winlink', {'action': 'mail', 'op': 'connect', 'args': {'path': 'ardop:hf1', 'url': 'ardop:///W7GW-10?freq=3591', 'gw': 'W7GW-10'}}); wait(lambda: px.is_visible('[data-ant=tx]'), 'not asked', 30); assert not r.ptt; px.click('[data-ant=tx]'); wait(lambda: 'SWR over 5 to 1' in px.inner_text('#antNote') and r.ptt and r.power == 26, 'no tone')
                if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'byhand.png')
                r.swr = lambda f, t: 1.4; wait(lambda: 'SWR 1.4 to 1' in px.inner_text('#antNote'), 'the SWR does not move'); px.click('[data-ant=done]'); wait(lambda: calls_() == k + 1 and not c.api('/api/winlink')['busy'], f'no call: {last()}', 40)
                # where it can transmit, read without transmitting, and a call outside it
                r.ranges = [(1.8, 1.999999), (7.0, 7.3)]; k = len(r.air); px.click('#antNote', trial=True) if px.is_visible('#antNote') else None; ev("()=>go('setup')", None, px); wait(lambda: ev('()=>CF.loaded', None, px), 'Configuration does not load'); px.click('[data-cfg=radio]'); wait(lambda: px.locator('[data-cedit=hf1]').count() > 0, 'no card'); ev("()=>CONN.open(CONN.list.find(c=>c.id==='hf1'))", None, px); ev("()=>{CONN.wiz.step=6;CONN.wizRender()}", None, px); px.wait_for_selector('#cwTuner'); assert px.input_value('#cwTuner') == 'hand'; px.click('[data-cwrange]'); wait(lambda: '7.0 to 7.3 MHz' in px.inner_text('#cwRanges'), px.inner_text('#cwRanges'), 20); px.select_option('#cwTuner', 'in')
                if os.environ.get('SHOT'): px.locator('#cwAnt').scroll_into_view_if_needed(); px.screenshot(path=os.environ['SHOT'] + 'antenna.png')
                px.click('[data-cwsave]'); wait(lambda: c.api('/api/connections')['list'][0].get('txRanges') == '1.8-1.999999,7-7.3' and c.api('/api/connections')['list'][0]['tuner'] == 'in', c.api('/api/connections')['list'][0]); assert len(r.air) == k; call(3590, 'can\'t transmit there'); assert len(r.air) == k
                # the connection is removed: the radio is how it was before the first of these calls. Used by something else since: left alone.
                call(7101, 'via W7GW-10'); c.api('/api/connections', {'list': []}); assert r.mhz == 14.074 and r.mode[:2] == [1, 0] and r.power == 128, (r.mhz, r.mode)
                conn['tuner'] = 'in'; c.api('/api/connections', {'list': [conn]}); r.mhz = 10.136; call(7101, 'via W7GW-10'); r.mhz = 21.3; c.api('/api/connections', {'list': []}); assert r.mhz == 21.3, 'it was moved from where somebody put it'
                log = open(os.path.join(c.dir, 'studio.log'), encoding='utf-8', errors='replace').read(); assert 'Antenna tuning on IC-7300: no match' in log
                px.close()
            finally:
                if m: m.close()
                c.stop(); c.log.close(); r.close()

        @check('Winlink direct: call a station, let stations call me, and mail to a linked CommsUnit over the link')
        def _():
            import base64, struct; port = {n: free() for n in 'uv'}; lid = {'u': '7' * 16, 'v': '8' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode(); mo = []
            cfg = lambda n, m, **o: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}]), **o}
            x, y = Copy('wdu', 'W7TST-1', cfg('u', 'v')), Copy('wdv', 'W7TST-2', cfg('v', 'u')); pat = os.path.join(x.dir, 'pat'); py = os.path.join(x.dir, 'pat.py'); script = os.path.join(x.dir, 'calls.txt')
            # a Pat that calls as in the ARDOP check, and that listens: it opens the modem, and each line in calls.txt is a station connecting
            listen = """import json, os, socket, sys, time, glob
a = sys.argv; cfg = json.load(open(a[a.index('--config') + 1])); me = a[a.index('--mycall') + 1]; box = os.path.join(a[a.index('--mbox') + 1], me)
if '--listen' in a:
    h, p = cfg['ardop']['addr'].split(':'); c = socket.create_connection((h, int(p))); c.sendall(b'INITIALIZE\\rMYCALL ' + me.encode() + b'\\rLISTEN TRUE\\r'); f = %r
    print('Listening for incoming traffic on ' + a[a.index('--listen') + 1] + '...', flush=True)
    while True:
        time.sleep(.2)
        if not os.path.exists(f): continue
        who, n = open(f).read().split(); os.remove(f); print('2027/01/01 10:00:00 Got connect (ardop:' + who + ')', flush=True); time.sleep(.5)
        for i in range(int(n)): os.makedirs(os.path.join(box, 'in'), exist_ok=True); open(os.path.join(box, 'in', 'LISTENED%%04d.b2f' %% i), 'wb').write(('Mid: LISTENED%%04d\\r\\nBody: 5\\r\\nDate: 2026/12/24 18:00\\r\\nFrom: ' %% i + who + '\\r\\nTo: W7TST\\r\\nSubject: Left\\r\\n\\r\\nHello\\r\\n').encode())
        for o in glob.glob(os.path.join(box, 'out', '*.b2f')):
            if ('To: ' + who + '\\r\\n').encode() in open(o, 'rb').read(): os.makedirs(os.path.join(box, 'sent'), exist_ok=True); os.replace(o, o.replace(os.sep + 'out' + os.sep, os.sep + 'sent' + os.sep))
        print('2027/01/01 10:00:05 Disconnected.', flush=True)
""" % script
            open(py, 'w').write(listen + PAT_ARDOP); open(pat, 'w').write(f'#!/bin/sh\nexec {sys.executable} {py} "$@"\n'); os.chmod(pat, 0o755)
            wl = lambda op, c=x, **a: c.api('/api/winlink', {'action': 'mail', 'op': op, 'args': a})['result']; put = lambda to, subj, c=x, **k: wl('compose', c, to=to, subject=subj, body='Hello', **k); names = lambda box, c=x: sorted(m['subject'] for m in wl('list', c, box=box)['list'])
            try:
                for c, call_ in ((x, 'W7TST'), (y, 'W7UNV')):
                    c.api('/api/winlink', {'action': 'settings', 'call': call_, 'patPath': pat, 'auto': '0', 'tactical': 'SHELTER-' + c.name[-1].upper()}); c.api('/api/winlink', {'action': 'setPassword', 'password': 'SECRET12'})
                conn = {'id': 'hf1', 'name': 'IC-7300', 'radio': 'other', 'iface': 'sound', 'ptt': 'rts', 'pttPort': 'COM3', 'adevIn': 'x', 'adevOut': 'x', 'functions': ['winlink'], 'wlModes': ['ardop'], 'modes': ['ardop']}; x.api('/api/connections', {'list': [conn]}); st = lambda: x.api('/api/connections')['status']['hf1:ardop']; mo.append(ArdopModem(st()['port'], gateway='W7ABC'))
                # only for one callsign, and it never counts as waiting for a gateway
                for bad in ('W7ABC W7DEF', 'joe@example.com'):
                    try: put(bad, 'No', direct=True); raise AssertionError('taken: ' + bad)
                    except urllib.error.HTTPError as er: assert 'directly' in json.load(er)['error']
                put('W7ABC', 'Net schedule', direct=True); put('W7ABC W7DEF', 'For two'); s = x.api('/api/winlink'); assert s['counts']['out'] == 2 and s['outGw'] == 1, s['counts']; f = [open(os.path.join(x.dir, 'winlink', 'mailbox', 'W7TST', 'out', n), 'rb').read() for n in os.listdir(os.path.join(x.dir, 'winlink', 'mailbox', 'W7TST', 'out'))]; assert sum(b'X-P2POnly: true\r\n' in z for z in f) == 1
                p = x.page(browser); ev("()=>go('winlink')", None, p); p.click('[data-wltab=call]'); p.wait_for_selector('#wldGo'); wait(lambda: p.is_visible('[data-wlwho^="l:"]'), 'the linked one is not offered', 60); p.click('[data-wlwho=new]'); assert p.is_disabled('#wldGo') and 'Type a callsign' in p.inner_text('#wldWhy'); p.fill('#wldCs', 'w7abc'); p.fill('#wldFq', '7.101')
                wait(lambda: 'Net schedule' in p.inner_text('#wldMail') and 'For two' not in p.inner_text('#wldMail'), 'its mail is not shown'); p.click('#wldGo'); wait(lambda: 'via W7ABC' in (x.api('/api/winlink')['lastResult'] or ''), f"no session: {x.api('/api/winlink')['lastResult']}", 60); wait(lambda: 'Connected' in p.inner_text('#wldLog') and 'Listening first' in p.inner_text('#wldLog'), 'nothing said on the page')
                d = wl('direct'); assert d['list'][0]['call'] == 'W7ABC' and d['list'][0]['ok'] and abs(d['list'][0]['mhz'] - 7.101) < 1e-6, d['list']; assert not x.api('/api/winlink')['lastGws'], 'kept as a gateway'
                # over the link: only what's for that station, into its Inbox once, with no radio
                put('W7UNV', 'Shift change'); put('SHELTER-V', 'Cots'); calls_ = lambda: len([l for l in mo[0].log if l.startswith('ARQCALL')]); n = calls_(); ev("()=>WLD.load()", None, p); p.click('[data-wlwho^="l:"]'); wait(lambda: 'Shift change' in p.inner_text('#wldMail') and 'Cots' in p.inner_text('#wldMail'), 'not listed'); assert 'over the link' in p.inner_text('#wldGo') and not p.is_visible('#wldFq')
                if os.environ.get('SHOT'): p.screenshot(path=os.environ['SHOT'] + 'direct1.png')
                p.click('#wldGo'); wait(lambda: names('in', y) == ['Cots', 'Shift change'], f"not delivered: {names('in', y)} {p.inner_text('#wldLog')}", 40); assert 'Shift change' in names('sent') and calls_() == n, 'it used the radio'; m = [z for z in wl('list', box='sent')['list'] if z['subject'] == 'Cots'][0]; assert m['link'] == 'Delivered over the link to Unit v'
                # listening: the modem opens, a station leaves mail and takes some, and it's off after its time or a sign-out
                put('W7DEF', 'For the caller'); p.click('[data-wltab=listen]'); p.wait_for_selector('#wllOn'); p.fill('#wllFq', '6.9'); p.click('#wllOn'); wait(lambda: 'amateur' in p.inner_text('#toast'), 'let on outside the bands'); p.fill('#wllFq', '7.103'); p.click('#wllOn'); wait(lambda: wl('direct')['listen']['up'], f"not listening: {wl('direct')['listen']}", 40)
                wait(lambda: 'Listening on 7.103 MHz as W7TST' in p.inner_text('#wllSay'), p.inner_text('#wllSay')); assert 'LISTEN TRUE' in mo[0].log; open(script, 'w').write('W7DEF 2'); wait(lambda: wl('direct')['listen']['calls'], 'nobody connected', 20); cl = wl('direct')['listen']['calls'][0]; assert cl['who'] == 'W7DEF' and cl['text'] == 'Left 2 messages, picked up 1', cl; assert names('in').count('Left') == 2 and 'For the caller' in names('sent')
                wait(lambda: 'Left 2 messages' in p.inner_text('#wllCalls'), 'not on the page')
                if os.environ.get('SHOT'): p.screenshot(path=os.environ['SHOT'] + 'direct2.png')
                # its own session pauses it, and it comes back
                put('W7ABC', 'Again', direct=True); wl('connect', path='ardop:hf1', url='ardop:///W7ABC?freq=7101', gw='W7ABC', direct=True); wait(lambda: 'Again' in names('sent'), f"no session while listening: {x.api('/api/winlink')['lastResult']}", 60); wait(lambda: wl('direct')['listen']['up'], 'it did not listen again', 40)
                try: y.api('/api/links', {}); 
                except urllib.error.HTTPError: pass
                p.click('#wllOn'); wait(lambda: not wl('direct')['listen']['on'] and not wl('direct')['listen']['up'], 'still listening'); wait(lambda: st()['state'] == 'idle', f'the modem stays open: {st()}', 30); p.close()
                # the setup: three steps, and which way
                q = x.page(browser); ev("()=>WLM.goSettings()", None, q); q.wait_for_selector('[data-wlroute=radio]'); assert q.input_value('#wsCall') == 'W7TST' and not q.is_visible('#wsTac'); q.click('[data-wlroute=radio]'); wait(lambda: x.api('/api/winlink')['route'] == 'radio', 'not saved'); assert all(c['kind'] not in ('telnet', 'po') for c in wl('plan')['plan'])
                q.click('[data-wlway="ardop:hf1"]'); wait(lambda: q.inner_text('[data-wlwayst="ardop:hf1"]') not in ('Checking…', ''), 'no answer'); q.click('#wsMore summary'); q.fill('#wsTac', 'KARS-EOC'); q.click('#wsSave'); wait(lambda: x.api('/api/winlink')['tacticals'] == ['KARS-EOC'], 'tactical not saved'); q.close()
            finally:
                for m in mo: m.close()
                for c in (x, y): c.stop(); c.log.close(); subprocess.run(['pkill', '-f', c.dir])

    @check('top bar: one status button, with each problem and its fix')
    def _():
        c = Copy('sb', 'W7TST-10', {}, 'ADEVICE plughw:1,0\nPTT COM3 RTS'); copies.append(c); p = c.page(browser); e = lambda s, arg=None: ev(s, arg, p)
        wait(lambda: p.inner_text('#statTxt') in ('2 problems', 'APRS is stopped'), f"status: {p.inner_text('#statTxt')}"); p.click('#statBtn'); rows = lambda: e("()=>$$('#statMenu .strow').map(r=>[r.querySelector('b').textContent,r.classList.contains('bad'),(r.querySelector('button')||{}).textContent||''])"); wait(lambda: rows(), 'no list')
        r = {x[0].replace('⚠ ', ''): x[1:] for x in rows()}; assert r['APRS radio'] == [True, 'Start APRS'] and r['Internet'][1] in ('Work offline', 'Try again') and rows()[0][1], rows(); assert 'CommsUnit 3.' in p.inner_text('.stfoot')
        p.keyboard.press('Escape'); assert not p.is_visible('#statMenu')
        # a radio that isn't set up isn't a problem, a wrong clock is, and fixing it takes it off
        e("()=>{STAT.aprsSet=()=>false;ADSB.cfg.on=false}"); c.api('/api/adsb', {'on': False, 'source': 'off', 'feeds': []}); wait(lambda: p.inner_text('#statTxt') in ('All OK', 'No internet'), f"not OK: {p.inner_text('#statTxt')}", 40); base = p.inner_text('#statTxt')
        c.api('/api/gpsfeed', {'action': 'fakeSlow', 'ms': 0}); e("()=>{GPSF.d.clock={off:600000,src:'internet time'};GPSF.load=async()=>{};STAT.render()}"); assert p.inner_text('#statTxt') == ('The clock is wrong' if base == 'All OK' else '2 problems'), p.inner_text('#statTxt')
        # seconds can be left out, and it stays that way
        p.click('#chipClock'); p.uncheck('#ckSecs'); wait(lambda: re.fullmatch(r'\d\d:\d\d', e("()=>$('#chipClock .ck b').textContent")), 'seconds still show'); wait(lambda: c.api('/api/settings')['clockSecs'] is False, 'not saved'); p.check('#ckSecs')

    @check('Configuration: Basics, rows that open, find any setting, and the callsign in two boxes')
    def _():
        c = Copy('cf', 'W7TST-10', {}, 'ADEVICE plughw:1,0\nPTT COM3 RTS\nPBEACON delay=1 every=30 symbol="/-" lat=47.56 long=-122.62 comment="x"'); copies.append(c); p = c.page(browser); e = lambda s, arg=None: ev(s, arg, p)
        e("()=>go('setup')"); wait(lambda: p.input_value('#bzCall') == 'W7TST', 'no callsign'); assert p.input_value('#bzSsid') == '10' and p.inner_text('#cfgTitle') == 'The basics' and p.inner_text('#bzAir') == 'W7TST-10'
        p.fill('#bzCall', ''); assert 'Enter a callsign' in p.inner_text('#cfBar'), p.inner_text('#cfBar'); p.fill('#bzCall', 'K7ABC-9'); assert p.input_value('#bzCall') == 'K7ABC' and p.input_value('#bzSsid') == '9'; p.select_option('#bzSsid', '7'); p.click('#cfSave')
        wait(lambda: 'MYCALL K7ABC-7' in open(os.path.join(c.dir, 'tools', 'direwolf.conf')).read(), 'not saved'); p.select_option('#bzSsid', ''); p.click('#cfSave'); wait(lambda: re.search(r'^MYCALL K7ABC$', open(os.path.join(c.dir, 'tools', 'direwolf.conf')).read(), re.M), 'not saved without an SSID')
        # a section opens and closes from its button; the rest waits behind Show more
        p.click('[data-cfg=aprs]'); k = lambda: e("()=>$$('#cfForm .panel').filter(x=>x.offsetParent).map(x=>CFM.key(x))"); assert k() == ['Beacon', 'Winlink', 'Answering queries'], k(); assert not p.is_visible('#bEvery'); p.click('#bcnPanel .cfg-open'); assert p.is_visible('#bEvery') and p.input_value('#bEvery') == '30'; p.click('#bcnPanel .cfg-open'); assert not p.is_visible('#bEvery')
        p.click('#cfgMore'); assert k()[2] == 'Digipeater' and len(k()) == 6, k(); p.click('#cfgMore')
        # found in any section, opened where it is
        p.fill('#cfgFind', 'kiss tcp'); wait(lambda: p.is_visible('#cfgHits'), 'no results'); assert 'Client ports' in p.inner_text('#cfgHits'); p.click('#cfgHits .panel:has(h2:text-is("Client ports")) button'); wait(lambda: p.is_visible('#cKISSPORT') and p.inner_text('#cfgTitle') == 'Advanced', 'did not go there'); p.fill('#cfgFind', 'answering'); p.keyboard.press('Enter'); wait(lambda: p.is_visible('#aaOn') and p.inner_text('#cfgTitle') == 'APRS and Winlink', 'Enter did not open the first'); e("()=>CFM.show('adv')"); p.fill('#cfgFind', 'zzqq'); assert 'No setting matches' in p.inner_text('#cfgAbout'); p.fill('#cfgFind', ''); assert p.inner_text('#cfgTitle') == 'Advanced'
        # the APRS radio's card has what it sends by itself; Other CommsUnits comes with the first link
        p.click('[data-cfg=radio]'); wait(lambda: p.is_visible('[data-conn=aprs]'), 'no card'); e("()=>{CONN.cardOpen.aprs=true;CONN.render()}"); assert 'Every 30 min' in p.inner_text('.cc-aprs'), p.inner_text('.cc-aprs'); p.click('[data-cfgo=Beacon]'); wait(lambda: p.is_visible('#bEvery') and p.inner_text('#cfgTitle') == 'APRS and Winlink', 'the beacon did not open')
        assert not p.is_visible('[data-cfg=link]'); e("()=>CFM.show('link')"); assert p.is_visible('[data-cfg=link]')
        # the file itself
        p.click('[data-cfg=adv]'); e("()=>CFM.openSection('direwolf.conf')"); p.click('#cfEdit'); assert p.is_visible('#cfText') and p.is_visible('#cfTabs') and not p.is_visible('#cfForm'); p.click('[data-cftab=form]'); assert p.is_visible('#cfForm') and not p.is_visible('#cfTabs')

    @check('every page fits every window size')
    def _():
        js = r"""()=>{const out=[],W=innerWidth,sec=document.querySelector('section[data-page].on')||document.body,m=document.querySelector('main').getBoundingClientRect();
const scrolls=e=>{for(let p=e.parentElement;p&&p!==document.body;p=p.parentElement){const s=getComputedStyle(p);if(/auto|scroll|hidden|clip/.test(s.overflowX)&&p.id!=='scroller'&&!p.matches('main,body,html'))return true;}return false};
const nm=e=>(e.id?'#'+e.id:e.tagName.toLowerCase()+'.'+String(e.className.baseVal??e.className).split(' ').slice(0,2).join('.'))+' "'+(e.textContent||'').trim().slice(0,30)+'"';
const sc=document.querySelector('#scroller');if(sc.scrollWidth>sc.clientWidth+1)out.push('page scrolls sideways by '+(sc.scrollWidth-sc.clientWidth));
for(const e of [...sec.querySelectorAll('*'),...document.querySelectorAll('.top *')]){if(!e.offsetParent||e.closest('details:not([open])>:not(summary)')||e.closest('svg,.leaflet-container,canvas'))continue;const r=e.getBoundingClientRect();if(r.width<2||r.height<2)continue;
 if((r.right>Math.min(W,m.right)+1||r.left<m.left-1)&&!scrolls(e)){if(!out.some(o=>o.el&&o.el.contains(e)))out.push({el:e,t:'off the edge '+nm(e)+' '+Math.round(r.left)+'-'+Math.round(r.right)});}
 if(e.matches('button,.btn,label,h1,h2,h3,.chip,select')&&!e.matches('select')&&e.scrollWidth>e.clientWidth+2&&getComputedStyle(e).overflowX!=='visible'&&getComputedStyle(e).textOverflow!=='ellipsis'&&e.clientWidth)out.push('cut off '+nm(e));}
const b=[...sec.querySelectorAll('button,input,select,a.btn')].filter(e=>e.offsetParent&&!e.closest('details:not([open])>:not(summary)')&&!e.closest('.leaflet-container,svg')&&getComputedStyle(e).position!=='absolute'&&getComputedStyle(e).opacity!=='0');
for(let i=0;i<b.length&&i<260;i++){const r=b[i].getBoundingClientRect();if(r.width<4)continue;for(let j=i+1;j<Math.min(b.length,i+12);j++){if(b[i].contains(b[j])||b[j].contains(b[i]))continue;const q=b[j].getBoundingClientRect();if(q.width<4)continue;const x=Math.min(r.right,q.right)-Math.max(r.left,q.left),y=Math.min(r.bottom,q.bottom)-Math.max(r.top,q.top);if(x>4&&y>4&&!scrolls(b[i]))out.push('overlap '+nm(b[i])+' / '+nm(b[j]));}}
return [...new Set(out.map(o=>o.t||o))].slice(0,8)}"""
        c = Copy('ws', 'W7TST-10', {'wlCall': 'W7TST'}, 'ADEVICE plughw:1,0\nPTT COM3 RTS\nPBEACON delay=1 every=30 symbol="/-" lat=47.56 long=-122.62 comment="x"'); copies.append(c); p = c.page(browser); e = lambda s, arg=None: ev(s, arg, p); bad = {}
        pages = e("()=>[...new Set($$('[data-go]').map(x=>x.dataset.go))].filter(g=>document.querySelector(`section[data-page=\"${g}\"]`))"); assert len(pages) > 20, pages
        for w, h in ((1920, 1080), (1366, 768), (1100, 700), (900, 700), (700, 800), (390, 800)):
            p.set_viewport_size({'width': w, 'height': h})
            for g in pages + ['setup:' + x for x in ('basics', 'radio', 'link', 'aprs', 'tags', 'pc', 'adv')]:
                a_, _, s = g.partition(':'); e('p=>go(p)', a_)
                if s: e("b=>{CFM.show(b,true);CFM.more.add(b);(CFM.panels[b]||[]).forEach(q=>CFM.opened.add(CFM.key(q)));CFM.roll()}", s)
                p.wait_for_timeout(220); r = e(js)
                if s: e("()=>{(CFM.panels[CFM.cur]||[]).forEach(q=>CFM.opened.delete(CFM.key(q)));CFM.roll()}"); p.wait_for_timeout(60); r += e(js)
                if r: bad[f'{g} at {w}'] = r[:3]
        assert not bad, bad

    @check('a wrong clock: links keep working, it is noticed by internet time, and one button fixes it')
    def _():
        import base64, struct; port = {n: free() for n in 'uv'}; lid = {'u': 'e' * 16, 'v': 'f' * 16}; key = base64.b64encode((''.join(sorted(lid.values())) * 16).encode()[:32]).decode()
        cfg = lambda n, m, **o: {'linkOn': 'true', 'linkId': lid[n], 'linkName': 'Unit ' + n, 'linkPort': str(port[n]), 'linkPeers': json.dumps([{'Id': lid[m], 'Call': 'W7TST-1', 'Name': 'Unit ' + m, 'Addr': '127.0.0.1', 'Port': port[m], 'Network': 'lan', 'Key': key, 'Encrypt': False, 'Share': {k: 'both' for k in ('map', 'msgs', 'chat', 'forms', 'wx')}}]), **o}
        ntp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); ntp.bind(('127.0.0.1', 0)); said = {'li': 0, 'stratum': 2, 'n': 0}
        def serve():
            while True:
                try: d, who = ntp.recvfrom(100)
                except OSError: return
                said['n'] += 1; s = lambda: (lambda x: struct.pack('>II', int(x), int(x % 1 * 2 ** 32)))(time.time() + 2208988800); g = s(); ntp.sendto(bytes([said['li'] << 6 | 0x24, said['stratum'], 0, 0]) + b'\0' * 20 + d[40:48] + g + s(), who)
        threading.Thread(target=serve, daemon=True).start()
        x, y = Copy('cku', 'W7TST-1', cfg('u', 'v')), Copy('ckv', 'W7TST-2', cfg('v', 'u')); g = lambda c: c.api('/api/gpsfeed')['clock']; L = lambda c: c.api('/api/links'); skew = lambda c: L(c)['peers'][0]['skew']
        try:
            y.api('/api/gpsfeed', {'action': 'fakeSkew', 'ms': -600000}); wait(lambda: abs(skew(x) + 600000) < 4000 and abs(skew(y) - 600000) < 4000, f'not noticed: {skew(x)} {skew(y)}', 90)
            # neither knows the time: both are told the clocks differ, and nobody is called wrong
            p, q = x.page(browser), y.page(browser); wait(lambda: q.is_visible('#clkNote') and "can't tell which is right" in q.inner_text('#clkNote') and '10 min apart' in q.inner_text('#clkNote') and not q.is_visible('[data-clkfix]'), 'nothing said about clocks that differ', 50)
            # the link works all the same: in reach, chat both ways, and a services host can be that station
            assert all(s.get('reach') is not None for s in L(x)['stations'] if s['id'] == lid['v']); y.api('/api/chat', {'text': 'From the slow one', 'to': '*'}); wait(lambda: any(e['text'] == 'From the slow one' for e in x.api('/api/chat')['list']), 'chat did not come over')
            # a server that says it isn't set itself is not believed; a good one is, and the linked one gets the time from it
            said.update(li=3, stratum=0); x.api('/api/gpsfeed', {'action': 'fakeNtp', 'at': f'127.0.0.1:{ntp.getsockname()[1]}'}); wait(lambda: said['n'] > 1, 'the time was never asked for', 30); assert g(x)['off'] is None, g(x)
            said.update(li=0, stratum=2); wait(lambda: g(x)['off'] is not None and abs(g(x)['off']) < 300 and g(x)['src'] == 'internet time', f'no time: {g(x)}', 30); wait(lambda: abs((g(y)['off'] or 0) - 600000) < 1500 and g(y)['src'] == 'Unit u', f'the linked one has no time: {g(y)}', 90)
            wait(lambda: q.is_visible('[data-clkfix]') and '10 min slow' in q.inner_text('#clkNote') and 'the time at Unit u' in q.inner_text('#clkNote'), 'no offer to fix it', 40); wait(lambda: not p.is_visible('#clkNote'), 'the right one is told off too', 40)
            ev("()=>{go('setup');CFM.show('link')}", None, p); wait(lambda: 'Its clock is 10 min slow' in p.inner_text('#lkCards'), 'not on its card', 40)
            if os.environ.get('SHOT'): q.screenshot(path=os.environ['SHOT'] + 'clock1.png'); p.screenshot(path=os.environ['SHOT'] + 'clock2.png')
            q.click('[data-clkfix]'); wait(lambda: not q.is_visible('#clkNote'), 'still there after the fix'); wait(lambda: abs(skew(x)) < 2500 and abs(skew(y)) < 2500, f'still apart: {skew(x)} {skew(y)}', 60); p.close(); q.close()
        finally:
            ntp.close()
            for c in (x, y): c.stop(); c.log.close()

    @check("ship positions from AIS-catcher's list, by their own age")
    def _():
        import http.server
        state = {'new': False, 'asked': []}; S_ = lambda m, sig, la, **o: {'mmsi': m, 'lat': la, 'lon': -122.5, 'last_signal': sig, 'approx': False, 'mmsi_type': 1, 'speed': 0.1, 'cog': 90.0, 'heading': None, 'status': 5, 'shipname': f'SHIP {m % 10}', 'callsign': 'WDT1', 'shiptype': 70, 'to_bow': 100, 'to_stern': 20, 'destination': 'SEATTLE', **o}
        base = [S_(367000001, 10, 47.61), S_(367000002, 30, 47.62), S_(367000003, 5, 47.63), S_(367000004, 60, 47.64, approx=True), S_(993672001, 60, 47.65, mmsi_type=6), S_(367000006, 4000, 47.66), S_(367000007, 40, None)]; pos = {1: 10, 2: 300, 3: 9000}   # the third: a name just now, its position 2 and a half hours ago
        class H(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass
            def do_GET(self):
                u = self.path.split('?')[0]; state['asked'].append(u); t = int(time.time()) + 5000   # the receiver's own clock is wrong
                if u == '/api/ships.json': d = {'count': 7, 'ships': [dict(r, last_position=pos.get(r['mmsi'] % 10)) if state['new'] else r for r in base]}
                elif u == '/api/allpath.json': d = {str(367000000 + k): [[base[k - 1]['lat'], -122.5, t - v - 50, t - v], [40.0, -120.0, t - v - 900, t - v - 800]] for k, v in pos.items()}
                else: self.send_response(404); self.end_headers(); return
                b = json.dumps(d).encode(); self.send_response(200); self.send_header('Content-Length', str(len(b))); self.end_headers(); self.wfile.write(b)
        web = http.server.ThreadingHTTPServer(('127.0.0.1', 0), H); threading.Thread(target=web.serve_forever, daemon=True).start(); nm = socket.socket(); nm.bind(('127.0.0.1', 0)); nm.listen(1)
        try:
            for new in (False, True):
                state.update(new=new, asked=[]); c = Copy('ais' + str(new), 'W7TST-1', {'aisSource': 'remote', 'aisHost': '127.0.0.1', 'aisPort': str(nm.getsockname()[1]), 'aisProto': 'tcp', 'aisShow': 'true', 'aisWeb': f'http://127.0.0.1:{web.server_port}'})
                try:
                    px = c.page(browser); l = lambda: ev("()=>Object.values(MAP.ents).filter(x=>x.ship).map(x=>[x.name,x.lat,(Date.now()-x.last)/1000])", None, px); wait(lambda: len(l()) >= 2, f'no ships: {l()}', 30); time.sleep(4); r = sorted(l())
                    assert [x[0] for x in r] == ['SHIP 1', 'SHIP 2'] and abs(r[0][1] - 47.61) < 1e-4 and r[1][2] < 90, r; assert ('/api/allpath.json' in state['asked']) == (not new), state['asked']
                    s = {x['mmsi']: x for x in json.load(open(os.path.join(c.dir, 'ships-now.json')))['ships']} if c.stop() is None and os.path.exists(os.path.join(c.dir, 'ships-now.json')) else {}
                    if s: assert 295 < s['367000002']['seen_pos'] < 360, s['367000002']
                finally: c.proc.kill(); c.log.close()
        finally: web.shutdown(); nm.close()

    @check('Empty Archive deletes what is shown there, and nothing else')
    def _():
        c = Copy('ea', 'W7TST-1', {'wlCall': 'W7TST'}); root = os.path.join(c.dir, 'winlink', 'mailbox', 'W7TST')
        def put(box, mid): os.makedirs(os.path.join(root, box), exist_ok=True); open(os.path.join(root, box, mid + '.b2f'), 'wb').write(f'Mid: {mid}\r\nBody: 5\r\nDate: 2026/12/24 18:00\r\nFrom: K7ABC\r\nTo: W7TST\r\nSubject: Test {mid}\r\n\r\nHello\r\n'.encode())
        has = lambda box: sorted(f[:-4] for f in os.listdir(os.path.join(root, box)))
        try:
            c.api('/api/winlink', {'action': 'settings', 'call': 'W7TST', 'auto': '0'}); [put('archive', 'ARCHIVE0000' + str(i)) for i in range(3)]; put('in', 'INBOX0000001'); put('sent', 'SENT00000001')
            px = c.page(browser); ev("()=>go('winlink')", None, px); px.click('[data-wlbox=in]'); wait(lambda: 'INBOX' in px.inner_text('#wlPane'), 'no mail'); assert not px.is_visible('#wlEmpty'); px.click('[data-wlbox=archive]'); wait(lambda: px.is_visible('#wlEmpty'), 'no button')
            put('archive', 'ARCHIVE00009'); px.click('#wlEmpty'); wait(lambda: 'all 3 messages' in px.inner_text('body'), 'it does not ask'); assert len(has('archive')) == 4, 'deleted before the answer'
            if os.environ.get('SHOT'): px.screenshot(path=os.environ['SHOT'] + 'archive.png')
            ev("()=>{const b=[...document.querySelectorAll('button')].filter(x=>x.offsetParent&&/^(Yes|OK|Delete)/.test(x.textContent.trim()));b[b.length-1].click()}", None, px); wait(lambda: has('archive') == ['ARCHIVE00009'], f"left: {has('archive')}"); assert has('in') == ['INBOX0000001'] and has('sent') == ['SENT00000001']
        finally: c.stop(); c.log.close()

    @check('no errors in any window')
    def _(): assert not page_errors, page_errors


copies = []
try:
    print('CommsUnit checks:', EXE, flush=True)
    copies = [Copy('a', 'W7TST-1', SECRETS), Copy('b', 'W7TST-2')]
    with sync_playwright() as p:
        br = p.chromium.launch(channel='chrome', args=['--no-sandbox']); main(br, *copies); br.close()
finally:
    for c in copies:
        c.proc.kill(); c.proc.wait(); c.log.close()
if [n for n in met if n not in NAMES] or met != [n for n in NAMES if n in met]: results.append(('the list of checks', 'it does not match the checks that ran')); print('  FAIL  the list of checks')
bad = [r for r in results if r[1]]
if bad:
    for c in copies: print(f'---- {c.name}\n{c.tail()}')
shutil.rmtree(work, ignore_errors=True)
print(f'{len(results) - len(bad)} of {len(results)} checks passed')
sys.exit(1 if bad or (WANT and not met) or (ONLY and not results and not option('--part')) else 0)
