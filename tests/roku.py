#!/usr/bin/env python3
"""Runs the Roku map's loading of the map picture, radar and snow in a BrightScript simulator, with pretend pictures:
nothing may leave the screen before its replacement has arrived, and nothing may load that isn't needed.

Usage:  python tests/roku.py      (needs Node.js; fetches the "brs" simulator with npm the first time)
"""
import os, pathlib, re, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
s=(ROOT / 'src/roku/components/MapScene.brs').read_text(encoding='utf-8').replace('\r\n', '\n')

def sub(n):
    m = re.search(r'^(sub|function) %s\(.*?^end \1' % n, s, re.S | re.M); assert m, n; return m[0]


names='drawTiles makeView addWx radarSet tileSet dropSet dropView showView setState arrived drawWx refreshWx dropFresh dropNext swapTick burnTick unzoom worldX worldY'.split()
code='\n'.join(sub(n) for n in names).replace('CreateObject("roSGNode", ','mkNode(').replace('CreateObject("roTimespan")','mkSpan()')
code+='''
function mkSpan() as object
  return {at: m.now, m0: m, TotalSeconds: function() : return m.m0.now - m.at : end function}
end function
function mkNode(k as string) as object
  m.ids = m.ids + 1
  if k = "Poster" then m.loads = m.loads + 1
  return {id: m.ids, k: k, kids: [], par: invalid, opacity: 1, visible: true, loadStatus: "loading", uri: "",
   observeField: function(a, b) : end function,
   getParent: function() : return m.par : end function,
   appendChild: function(c) : m.kids.Push(c) : c.par = m : end function,
   removeChild: function(c)
      for i = 0 to m.kids.Count() - 1
        if m.kids[i].id = c.id then
          m.kids.Delete(i) : c.par = invalid : return invalid
        end if
      end for
   end function,
   getChildCount: function() : return m.kids.Count() : end function,
   getChild: function(i) : return m.kids[i] : end function}
end function
function epochNow() as integer
  return m.now
end function
sub drawItems() : m.items = m.items + 1 : end sub
sub moveClock() : end sub
sub hideBars() : end sub
function dimLevel() : return 0 : end function
sub setAll(st as string)
  for each ly in [m.tiles, m.wxSnowLy, m.wxRadarLy]
    for each g in ly.kids
      for each p in g.kids
        if p.loadStatus = "loading" then
          p.loadStatus = st : if st = "failed" then p.uri = p.uri + "&r=2"
        end if
      end for
    end for
  end for
end sub
' what's on screen: sets seen in map, snow, radar / all sets held
function seen() as string
  r = ""
  for each ly in [m.tiles, m.wxSnowLy, m.wxRadarLy]
    n = 0
    for each g in ly.kids
      if g.visible and g.opacity = 1 then n = n + 1
    end for
    r = r + n.ToStr() + "/" + ly.kids.Count().ToStr() + " "
  end for
  return r + "z" + m.z.ToStr()
end function
sub say(what as string, want as string)
  got = seen()
  if got = want then
    print "ok   "; what; "  "; got; "  loads"; m.loads
  else
    print "FAIL "; what; "  got "; got; "  want "; want
  end if
  m.loads = 0
end sub
sub main()
  m.ids = 0 : m.loads = 0 : m.items = 0 : m.now = 18000000 : m.W = 1920 : m.H = 1080 : m.z = 11 : m.center = [47.6, -122.6]
  m.base = "http://x" : m.pin = "pin=1" : m.darkq = "" : m.wxStamp = 0 : m.fails = 0 : m.emerg = false : m.zoomed = false
  m.opts = {wxSnow: true, wxRadar: true, wxFlake: true, wxRadarOp: 75, wxSnowOp: 50, burn: true}
  m.tiles = mkNode("Group") : m.wxSnowLy = mkNode("Group") : m.wxRadarLy = mkNode("Group") : m.world = mkNode("Group") : m.dim = mkNode("R")
  m.view = invalid : m.keep = invalid : m.nextView = invalid : m.fresh = invalid : m.swapTimer = {control: ""}
  m.burnMin = 0 : m.driftAt = 0 : m.drift = [[0, 0], [24, 12]] : m.top = {findNode: function(a) : return {visible: false} : end function}
  m.idle = {TotalSeconds: function() : return 100 : end function}
  drawTiles() : say("start", "1/1 1/1 1/1 z11")
  setAll("ready")
  burnTick() : say("one-minute shift loads nothing", "1/1 1/1 1/1 z11")
  refreshWx() : say("same 5 minutes loads nothing", "1/1 1/1 1/1 z11")
  m.now = m.now + 300 : refreshWx() : say("new radar loads behind the old", "1/1 1/1 1/2 z11")
  swapTick() : say("still loading: old stays", "1/1 1/1 1/2 z11")
  setAll("ready") : swapTick() : say("arrived: swapped", "1/1 1/1 1/1 z11")
  m.now = m.now + 300 : refreshWx() : setAll("failed") : swapTick() : say("radar failed: old stays", "1/1 1/1 1/1 z11")
  m.now = m.now + 1200 : refreshWx() : say("30 minutes: snow too", "1/1 1/2 1/2 z11")
  setAll("ready") : swapTick() : say("both swapped", "1/1 1/1 1/1 z11")
  m.burnMin = 14 : burnTick() : say("burn-in zoom loads behind", "1/2 1/2 1/2 z11")
  swapTick() : say("not ready: nothing moves", "1/2 1/2 1/2 z11")
  setAll("ready") : swapTick() : say("zoomed in, normal view kept", "1/2 1/2 1/2 z12")
  m.now = m.now + 300 : refreshWx() : setAll("ready") : swapTick() : say("radar renewed while zoomed", "1/2 1/2 1/2 z12")
  m.burnMin = 17 : burnTick() : say("back out: nothing loads", "1/1 1/1 1/1 z11")
  refreshWx() : say("then newer radar behind", "1/1 1/1 1/2 z11")
  setAll("ready") : swapTick() : say("swapped", "1/1 1/1 1/1 z11")
  m.burnMin = 29 : burnTick() : unzoom() : say("key while the zoom loads: dropped", "1/1 1/1 1/1 z11")
  m.burnMin = 29 : burnTick() : setAll("failed") : swapTick() : say("zoom never came: skipped", "1/1 1/1 1/1 z11")
  m.burnMin = 29 : burnTick() : setAll("ready") : swapTick() : unzoom() : drawTiles() : say("key while zoomed, then a move", "1/1 1/1 1/1 z11")
  m.opts.wxSnow = false : drawWx() : say("snow switched off", "1/1 0/0 1/1 z11")
  m.opts.wxRadar = false : drawWx() : m.now = m.now + 900 : refreshWx() : say("all weather off", "1/1 0/0 0/0 z11")
end sub
'''

# ---- 3.70.0: the clock with the weather under it. Labels are pretend; each text is as wide as a wide font would make it.
names2='showWx clockTick two textW fitText drawClock clockLabel layClock placeClock moveClock showBars hideBars showCounts'.split()
clock='\n'.join(sub(n) for n in names2).replace('CreateObject("roSGNode", ','mkNode(').replace('CreateObject("roDateTime")','mkDate()')
clock=re.sub(r'(\S+)\.font = "font:(\w+)"', r'\1.font = {face: "\2", size: 26}', clock)
clock+='''
function mkNode(k as string) as object
  return {k: k, kids: [], translation: [0, 0], width: 0, height: 0, opacity: 1, visible: true, text: "", color: "", control: "", font: {face: "", size: 26},
   appendChild: function(c) : m.kids.Push(c) : end function,
   getChildCount: function() : return m.kids.Count() : end function,
   removeChildrenIndex: function(n, i) : m.kids = [] : end function,
   boundingRect: function() : return {width: Len(m.text) * m.font.size * 0.58} : end function}
end function
' 2026-12-25, a Friday, 17:05:12 UTC unless set; local time is 8 hours behind
function mkDate() as object
  return {s: m.utcS, off: 0, ToLocalTime: function() : m.off = -28800 : end function, AsSeconds: function() : return m.s : end function,
   at: function() : return m.s + m.off : end function,
   GetHours: function() : return Int((m.s + m.off) / 3600) mod 24 : end function,
   GetMinutes: function() : return Int((m.s + m.off) / 60) mod 60 : end function,
   GetSeconds: function() : return (m.s + m.off) mod 60 : end function,
   GetDayOfMonth: function() : return 24 + Int((m.s + m.off) / 86400) : end function,
   GetWeekday: function() : return ["Thursday", "Friday", "Saturday"][Int((m.s + m.off) / 86400)] : end function}
end function
' every label joined; the clock's rows read as one line each
function reads() as string
  r = "" : y = -1
  for each l in m.clockGrp.kids
    if l.height <> 36 and l.text.Len() > 1 then r = r + " "
    if y >= 0 and l.width > 0 and (l.color <> c or l.height = 36) then r = r + " / "
    r = r + l.text : y = l.translation[1] : c = l.color
  end for
  return r
end function
function inside() as boolean
  o = m.clockGrp.translation
  for each l in m.clockGrp.kids
    if o[0] + l.translation[0] < 0 or o[1] + l.translation[1] < 0 or o[0] + l.translation[0] + l.width > 1920 or o[1] + l.translation[1] + l.height > 1080 then return false
    if not m.barsHidden and (l.translation[0] < 0 or l.translation[0] + l.width > 740) then return false
    if l.width > 0 and l.height = 36 and Len(l.text) * l.font.size * 0.58 > l.width + 1 then return false
  end for
  return true
end function
sub want(what as string, ok as boolean)
  if ok then print "ok   "; what else print "FAIL "; what; "  "; reads()
end sub
sub dump(name as string)
  o = m.clockGrp.translation
  print "SHOT "; name; " "; FormatJson({o: o, op: m.clockGrp.opacity, bg: m.nodes.clockbg.visible and not m.barsHidden, main: m.nodes.cbMain.height, foot: m.nodes.cbFoot.translation, line: m.nodes.cbLine.translation, lineOn: m.nodes.cbLine.visible, counts: m.nodes.counts.text.Replace(Chr(10), "|"), csize: m.nodes.counts.font.size})
  for each l in m.clockGrp.kids
    print "LBL "; FormatJson({t: l.text, x: l.translation[0], y: l.translation[1], w: l.width, h: l.height, s: l.font.size, c: l.color, b: l.font.face = "LargeBoldSystemFont"})
  end for
end sub
sub main()
  m.nodes = {} : for each n in ["clockbg", "cbMain", "cbFoot", "cbL", "cbR", "cbLine", "wxkey", "topbar", "bottombar", "counts"] : m.nodes[n] = mkNode(n) : end for
  g = m.nodes : m.top = {g: g, findNode: function(a) : return m.g[a] : end function}
  m.clockGrp = mkNode("Group") : m.meas = mkNode("Label") : m.barsOut = mkNode("A") : m.utcS = 86400 + 61512
  m.wxLines = [] : m.wxShort = "" : m.clkKey = "none" : m.clkSec = 0 : m.clkCells = [] : m.clkPos = [60, 60] : m.clkSize = [0, 0] : m.shiftSteps = [[0, 0], [4, 2]] : m.shiftAt = 0
  m.clockFmt = "24" : m.clockUtc = true : m.barsHidden = false : m.opts = {wx: true}
  m.wx = {text: "x", lines: ["46°F · 87% humidity · Wind SW 8 mph, gusts 14", "Rain today 0.12 in · 29.92 inHg, falling"], short: "46°F · SW 8 mph", rain: "Rain 0.12 in"}
  showCounts({s: 42, o: 0, a: 18, v: 7, n: 0})
  showWx() : want("clock, UTC and weather", reads() = "09:05:12 / 17:05:12 UTC / 46°F · 87% humidity · Wind SW 8 mph, gusts 14 / Rain today 0.12 in · 29.92 inHg, falling" and inside()) : dump("main")
  a = m.clockGrp.kids[7] : x = a.translation[0]
  m.utcS = m.utcS + 1 : clockTick() : want("a second later: the same labels, in the same places", a.text = "3" and m.clockGrp.kids[7].text = "3" and a.translation[0] = x)
  hideBars() : want("bars gone: small, dim, short weather", reads() = "09:05:13 / 17:05:13 UTC / 46°F · SW 8 mph · Rain 0.12 in" and m.clockGrp.opacity = 0.55 and inside()) : dump("idle")
  good = true
  for i = 1 to 300 : moveClock() : if not inside() then good = false
  end for
  want("300 places, all on the screen", good)
  showBars() : want("a key: back at the top", m.clockGrp.translation[0] = 590 and m.clockGrp.translation[1] = 0 and m.clockGrp.opacity = 1 and m.nodes.clockbg.opacity = 1 and inside())
  m.utcS = 86400 + 21000 : m.clockFmt = "12" : m.wx.lines = ["102°F · 100% RH · Wind SW 28 mph, gusts 44", "Rain today 1.12 in, now under 0.01 in/hr", "Lightning 12 mi away · 29.92 inHg, falling"]
  showCounts({s: 142, o: 13, a: 118, v: 47, n: 25})
  showWx() : want("12-hour, another day in UTC, three lines", reads() = "9:50:00 PM / 05:50:00 UTC Fri / 102°F · 100% RH · Wind SW 28 mph, gusts 44 / Rain today 1.12 in, now under 0.01 in/hr / Lightning 12 mi away · 29.92 inHg, falling" and inside()) : dump("three")
  want("a long count takes two lines", m.nodes.counts.text = "142 stations · 13 objects" + Chr(10) + "118 aircraft · 47 ships · 25 buoys and lights")
  m.clockUtc = false : m.opts.wx = false : showWx() : want("no UTC, Weather off", reads() = "9:50:00 PM" and m.nodes.clockbg.visible and not m.nodes.cbLine.visible) : dump("plain")
  m.clockFmt = "off" : showWx() : want("nothing to show: no panel", reads() = "" and not m.nodes.clockbg.visible)
  m.opts.wx = true : showWx() : want("clock off: the weather stays", m.clockGrp.kids.Count() = 3 and m.nodes.clockbg.visible and inside()) : dump("off")
  m.wx = {text: "Weather: from an older CommsUnit"} : showWx() : want("an older CommsUnit's one line", reads() = "Weather: from an older CommsUnit")
end sub
'''
# ---- 3.71.0: the ambient sound is started again when it stops or stands still, and falls back to the channel's own surf
sound='\n'.join(sub(n) for n in 'applySound playSound soundState soundTick'.split()).replace('CreateObject("roSGNode", ','mkNode(')
sound+='''
function mkNode(k as string) as object
  return {k: k, state: "", position: 0, control: "", url: "", observeField: function(a, b) : end function}
end function
sub want(what as string, ok as boolean)
  if ok then print "ok   "; what else print "FAIL "; what; "  "; m.sndMode; m.sndFails
end sub
sub ticks(n as integer, moves as boolean)
  for i = 1 to n
    if moves then m.surf.position = m.surf.position + 5
    soundTick()
  end for
end sub
sub main()
  m.base = "http://x" : m.pin = "pin=1" : m.fails = 0 : m.opts = {sound: false} : m.surf = invalid : m.sndTimer = {control: ""} : m.sndMode = "off"
  m.top = {setFocus: function(a) : end function, appendChild: function(a) : end function}
  applySound() : want("off at the start", m.surf = invalid and m.sndMode = "off")
  m.opts.sound = true : applySound() : want("on: the stream", m.sndMode = "stream" and m.surf.content.url = "http://x/ambient.mp3?pin=1" and not m.surf.loop and m.surf.control = "play")
  m.surf.content.url = "same" : ticks(500, true) : want("while it plays it's left alone", m.surf.content.url = "same" and m.sndFails = 0)
  ticks(2, false) : want("a short pause is left alone", m.surf.content.url = "same")
  ticks(1, false) : want("15 seconds still: started again", m.surf.content.url <> "same" and m.sndMode = "stream" and m.sndFails = 1)
  ticks(8, true) : want("playing again: forgiven", m.sndFails = 0)
  for i = 1 to 3 : m.surf.state = "error" : soundState() : ticks(1, true) : end for
  want("three errors: its own surf, over and over", m.sndMode = "own" and m.surf.loop and m.surf.content.url = "pkg:/sounds/surf.mp3")
  m.fails = 3 : ticks(80, true) : want("CommsUnit away: stays with it", m.sndMode = "own")
  m.fails = 0 : ticks(1, true) : want("CommsUnit back: the stream again", m.sndMode = "stream" and not m.surf.loop)
  m.opts.sound = false : applySound() : m.surf.state = "finished" : soundState() : ticks(5, false) : want("off: stays off", m.surf.control = "stop" and m.sndMode = "off")
end sub
'''
with tempfile.TemporaryDirectory() as d:
    text = ''
    for part in (code, clock, sound):
        open(os.path.join(d, 't.brs'), 'w', encoding='utf-8').write(part)
        out = subprocess.run('npx --yes brs@0.45.0 t.brs', shell=True, cwd=d, capture_output=True, text=True, encoding='utf-8', timeout=300)
        text += out.stdout; print(re.sub('^(SHOT|LBL) .*\n', '', out.stdout, flags=re.M), out.stderr[-2000:])
# 3.70.0: the whole channel through a BrightScript compiler: a real Roku refuses things the simulator lets through
with tempfile.TemporaryDirectory() as d:
    import json, shutil
    shutil.copytree(ROOT / 'src/roku', os.path.join(d, 'ch'))
    with open(os.path.join(d, 'bsconfig.json'), 'w') as f: json.dump({'rootDir': 'ch', 'files': ['manifest', 'source/**/*', 'components/**/*', 'images/**/*'], 'noEmit': True, 'copyToStaging': False, 'createPackage': False}, f)
    out = subprocess.run('npx --yes --package brighterscript@0.73.10 bsc', shell=True, cwd=d, capture_output=True, text=True, encoding='utf-8', timeout=300)
    said = re.sub('\x1b\\[[0-9;]*m', '', out.stdout + out.stderr); good = out.returncode == 0 and ' error ' not in said and 'Validating project finished' in said
    print('ok    the channel compiles' if good else 'FAIL  the channel does not compile\n' + said[-4000:]); text += '\nok ' if good else 'FAIL'
if os.environ.get('SHOT'): open(os.environ['SHOT'], 'w', encoding='utf-8').write(text)
ok = len(re.findall('^ok ', text, re.M)); want = code.count(' : say(') + code.count('\n  say(') + clock.count(' want("') + sound.count(' want("') + 1
print(f'{ok} of {want} Roku steps passed'); sys.exit(0 if ok == want and 'FAIL' not in text else 1)
