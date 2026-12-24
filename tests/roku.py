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

with tempfile.TemporaryDirectory() as d:
    open(os.path.join(d, 't.brs'), 'w', encoding='utf-8').write(code)
    out = subprocess.run('npx --yes brs@0.45.0 t.brs', shell=True, cwd=d, capture_output=True, text=True, encoding='utf-8', timeout=300)
print(out.stdout, out.stderr[-2000:])
ok = len(re.findall('^ok ', out.stdout, re.M)); want = code.count(' : say(') + code.count('\n  say(')
print(f'{ok} of {want} Roku steps passed'); sys.exit(0 if ok == want and 'FAIL' not in out.stdout else 1)
