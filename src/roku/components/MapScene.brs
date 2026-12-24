' The map: OpenStreetMap tiles from CommsUnit's tile cache, with CommsUnit's stations, objects, drawings,
' aircraft and ships drawn on top. Refreshed every 5 seconds.
sub init()
    m.W = 1920 : m.H = 1080
    m.cfg = ParseJson(ReadAsciiFile("pkg:/config.json"))
    if m.cfg = invalid then m.cfg = {}
    m.base = "http://" + m.cfg.host + ":" + m.cfg.port.ToStr()
    m.pin = "pin=" + m.cfg.pin
    m.home = [47.6, -122.6]
    if m.cfg.lat <> invalid then m.home = [m.cfg.lat, m.cfg.lon]
    m.center = [m.home[0], m.home[1]]
    m.z = 11
    ' what to show: CommsUnit's defaults, then the choices made on this TV (kept in the Roku's registry)
    m.opts = { dark: true, labels: true, s: true, o: true, a: true, v: true, n: true, shapes: true, anim: true, awake: true, inet: true, sound: false, burn: true, wx: true, dim: 0 }
    if m.cfg.defaults <> invalid then
        for each k in m.opts
            if m.cfg.defaults[k] <> invalid then m.opts[k] = m.cfg.defaults[k]
        end for
    end if
    m.reg = CreateObject("roRegistrySection", "CommsUnitMap")
    if m.reg.Exists("opts") then
        saved = ParseJson(m.reg.Read("opts"))
        if saved <> invalid then
            for each k in m.opts
                if saved[k] <> invalid and k <> "sound" then m.opts[k] = saved[k]
            end for
        end if
    end if
    m.menuItems = [["dark", "Dark map"], ["dim", "Dim"], ["labels", "Labels"], ["s", "APRS stations"], ["o", "APRS objects"], ["inet", "From APRS-IS"], ["a", "Aircraft"], ["v", "Ships"], ["n", "Buoys and lights"], ["shapes", "Drawings"], ["anim", "Animations"], ["awake", "Keep the TV awake"], ["burn", "Burn-in protection"], ["wx", "Weather"], ["sound", "Ambient sound"]]
    m.menuAt = 0
    m.items = []
    m.gotHome = false
    m.tiles = m.top.findNode("tiles")
    m.shapes = m.top.findNode("shapes")
    m.marks = m.top.findNode("marks")
    m.top.findNode("title").font = "font:MediumBoldSystemFont"
    m.top.findNode("counts").font = "font:SmallSystemFont"
    m.top.findNode("help").font = "font:SmallestSystemFont"
    m.top.findNode("status").font = "font:SmallestSystemFont"
    m.top.findNode("msg").font = "font:MediumSystemFont"
    m.top.findNode("menuTitle").font = "font:MediumBoldSystemFont"
    m.top.findNode("menuHelp").font = "font:SmallestSystemFont"
    applyDark()
    applyAwake()
    ' flashing lights: the layers, their animations, and the buoy lamps (each in its own pattern)
    m.ly = { st: m.top.findNode("lySt"), bc: m.top.findNode("lyBc"), wa: m.top.findNode("lyWa"), wb: m.top.findNode("lyWb") }
    m.lampLy = m.top.findNode("lyLamp")
    m.lamps = []
    m.lampPhase = {}
    m.clock = CreateObject("roTimespan")
    m.lampTimer = m.top.findNode("lampTick")
    m.lampTimer.observeField("fire", "lampTick")
    applyAnim()
    ' against burn-in: every 3 minutes the text in the top and bottom bars moves a few pixels
    m.shiftAt = 0
    m.shiftSteps = [[0, 0], [4, 2], [8, 0], [4, -2], [0, 2], [-4, 0], [0, -2]]
    m.bartext = { title: [32, 12], counts: [1100, 14], help: [32, 8], status: [1300, 8] }
    m.shiftTimer = m.top.findNode("shift")
    m.shiftTimer.observeField("fire", "shiftText")
    m.shiftTimer.control = "start"
    ' 3.48.0, more against burn-in (Burn-in protection on the menu, on at first): every minute the map drifts a step along a
    ' path about 60 px each way; a minute after the last key the top and bottom bars fade out (any key, or losing CommsUnit,
    ' brings them back); after 10 minutes without the remote the picture dims (an aircraft emergency brings it back); every
    ' 15 minutes the map zooms in one level for 3 minutes. Greatly reduces burn-in; nothing in software rules it out.
    m.world = m.top.findNode("world")
    m.dim = m.top.findNode("dim")
    m.barsOut = m.top.findNode("barsOut")
    m.drift = [[0, 0], [24, 12], [48, 0], [60, -24], [36, -48], [0, -60], [-36, -48], [-60, -24], [-48, 0], [-24, 12], [0, 36], [24, 60], [0, 48], [-24, 24]]
    m.driftAt = 0
    m.burnMin = 0
    m.zoomed = false
    m.barsHidden = false
    m.emerg = false
    applyDim()
    m.idle = CreateObject("roTimespan")
    m.burnTimer = m.top.findNode("burnTick")
    m.burnTimer.observeField("fire", "burnTick")
    m.burnTimer.control = "start"
    ' 3.48.0: the clock, local time, 24-hour, 12-hour or off (App behavior in CommsUnit; each update from CommsUnit carries it)
    m.clockFmt = "24"
    m.clockUtc = true   ' 3.49.0: UTC next to the local time
    if m.cfg.utc <> invalid then m.clockUtc = m.cfg.utc
    m.wxShort = ""
    if m.cfg.clock <> invalid then m.clockFmt = m.cfg.clock
    m.clockLbl = m.top.findNode("clock")
    m.clockTimer = m.top.findNode("clockTick")
    m.clockTimer.observeField("fire", "clockTick")
    m.clockTimer.control = "start"
    clockTick()
    m.where = m.cfg.host + ":" + m.cfg.port.ToStr()
    m.fails = 0
    m.timer = m.top.findNode("refresh")
    m.timer.observeField("fire", "load")
    m.timer.control = "start"
    m.counts = { s: 0, o: 0, a: 0, v: 0, n: 0 }
    m.sndTimer = m.top.findNode("sndTick")
    m.sndTimer.observeField("fire", "soundTick")
    m.lastSfx = -1000
    applySound()
    m.top.setFocus(true)
    drawTiles()
    load()
end sub

' ---- ambient sound: surf all the time; now and then a ship's horn when ships are on the map, or an airliner passing
' over when aircraft are. Made by CommsUnit, not recordings. 3.41.3: the clips are stereo, each plays only once it has
' loaded, the horn sounds once when the sound is turned on (so you know it works), and the map keeps the remote's focus
' while the surf plays. The sound starts off each time the channel opens, so a TV that stops passing keys while audio
' plays can't leave you unable to turn it off.
sub applySound()
    if m.opts.sound = true then
        if m.surf = invalid then
            m.surf = CreateObject("roSGNode", "Audio")
            c = CreateObject("roSGNode", "ContentNode")
            c.url = "pkg:/sounds/surf.mp3" : c.streamFormat = "mp3"
            m.surf.content = c : m.surf.loop = true
            m.top.appendChild(m.surf)
            m.horn = CreateObject("roSGNode", "SoundEffect") : m.horn.volume = 35
            m.plane = CreateObject("roSGNode", "SoundEffect") : m.plane.volume = 50
            m.horn.observeField("loadStatus", "sfxLoaded")
            m.top.appendChild(m.horn) : m.top.appendChild(m.plane)
            m.horn.uri = "pkg:/sounds/horn.wav" : m.plane.uri = "pkg:/sounds/plane.wav"
        end if
        m.surf.control = "play"
        m.sndTimer.control = "start"
        m.hornHello = true : sfxLoaded()
        m.top.setFocus(true)
    else
        if m.surf <> invalid then m.surf.control = "stop"
        if m.horn <> invalid then m.horn.control = "stop" : m.plane.control = "stop"
        m.sndTimer.control = "stop"
        m.hornHello = false
        m.top.setFocus(true)
    end if
end sub
sub sfxLoaded()
    if m.hornHello = true and m.horn <> invalid and m.horn.loadStatus = "ready" then
        m.hornHello = false
        m.horn.control = "play" : m.lastSfx = m.clock.TotalMilliseconds() / 1000
    end if
end sub
function sfxPlay(n as object) as boolean
    if n = invalid or n.loadStatus <> "ready" then return false
    n.control = "play"
    return true
end function
sub soundTick()
    if m.opts.sound <> true or m.horn = invalid then return
    now = m.clock.TotalMilliseconds() / 1000
    if now - m.lastSfx < 90 then return
    if m.opts.v = true and m.counts.v > 0 and Rnd(0) < 0.08 then
        if sfxPlay(m.horn) then m.lastSfx = now
    else if m.opts.a = true and m.counts.a > 0 and Rnd(0) < 0.1 then
        if sfxPlay(m.plane) then m.lastSfx = now
    end if
end sub

' ---- Web Mercator: degrees to world pixels at zoom z
function worldX(lon as float, z as integer) as float
    return (lon + 180.0) / 360.0 * 256.0 * (2 ^ z)
end function
function worldY(lat as float, z as integer) as float
    r = lat * 3.14159265 / 180.0
    return (1.0 - Log(Tan(r) + 1.0 / Cos(r)) / 3.14159265) / 2.0 * 256.0 * (2 ^ z)
end function
function lonOf(x as float, z as integer) as float
    return x / (256.0 * (2 ^ z)) * 360.0 - 180.0
end function
function latOf(y as float, z as integer) as float
    n = 3.14159265 - 2.0 * 3.14159265 * y / (256.0 * (2 ^ z))
    e = Exp(n)
    return 180.0 / 3.14159265 * Atn(0.5 * (e - 1.0 / e))
end function
function screenXY(lat as float, lon as float) as object
    return [worldX(lon, m.z) - worldX(m.center[1], m.z) + m.W / 2, worldY(lat, m.z) - worldY(m.center[0], m.z) + m.H / 2]
end function

sub drawTiles()
    m.tiles.removeChildrenIndex(m.tiles.getChildCount(), 0)
    cx = worldX(m.center[1], m.z) : cy = worldY(m.center[0], m.z)
    left = cx - m.W / 2 : top = cy - m.H / 2
    n = Int(2 ^ m.z)
    tx0 = Int((left - 64) / 256) : ty0 = Int((top - 64) / 256)
    tx1 = Int((left + m.W + 64) / 256) : ty1 = Int((top + m.H + 64) / 256)
    for ty = ty0 to ty1
        if ty >= 0 and ty < n then
            for tx = tx0 to tx1
                x = tx mod n
                if x < 0 then x = x + n
                p = CreateObject("roSGNode", "Poster")
                p.width = 256 : p.height = 256
                p.translation = [tx * 256 - left, ty * 256 - top]
                p.loadDisplayMode = "noScale"
                p.uri = m.base + "/tile/" + m.z.ToStr() + "/" + x.ToStr() + "/" + ty.ToStr() + ".png?" + m.pin + m.darkq
                p.observeField("loadStatus", "tileStatus")
                m.tiles.appendChild(p)
            end for
        end if
    end for
end sub

' 3.41.4: a tile that failed to load is asked for again, twice, a few seconds apart
sub tileStatus(ev as object)
    p = ev.getRoSGNode()
    if p.loadStatus <> "failed" then return
    if m.retryTiles = invalid then m.retryTiles = []
    m.retryTiles.Push(p)
    if m.retryTimer = invalid then
        m.retryTimer = CreateObject("roSGNode", "Timer") : m.retryTimer.duration = 3 : m.retryTimer.repeat = false
        m.retryTimer.observeField("fire", "tileRetry")
    end if
    m.retryTimer.control = "start"
end sub
sub tileRetry()
    list = m.retryTiles : m.retryTiles = []
    if list = invalid then return
    for each p in list
        n = 0 : u = p.uri
        r = u.Instr("&r=")
        if r > 0 then n = Val(u.Mid(r + 3)) : u = u.Left(r)
        if n < 2 and p.getParent() <> invalid then p.uri = u + "&r=" + (n + 1).ToStr()
    end for
end sub

sub load()
    t = CreateObject("roSGNode", "Fetch")
    t.url = m.base + "/items.json?" + m.pin
    t.observeField("result", "loaded")
    t.observeField("error", "failed")
    t.control = "run"
    m.task = t
end sub

sub failed(ev as object)
    t = ev.getRoSGNode()
    m.fails = m.fails + 1
    m.top.findNode("status").text = "Can't reach CommsUnit; retrying"
    m.top.findNode("msg").text = "Can't reach CommsUnit at " + m.where + ": " + t.error + ". Retrying every 5 seconds."
    if m.fails >= 2 then m.top.findNode("msgbox").visible = true
    showBars()
end sub

sub loaded(ev as object)
    d = ev.getRoSGNode().result
    if d = invalid then return
    m.fails = 0
    m.top.findNode("msgbox").visible = false
    if d.clock <> invalid and d.clock <> m.clockFmt then
        m.clockFmt = d.clock
        clockTick()
    end if
    if d.utc <> invalid and d.utc <> m.clockUtc then
        m.clockUtc = d.utc
        clockTick()
    end if
    m.wx = d.wx
    showWx()
    m.items = d.items
    if d.name <> invalid and d.name <> "" then m.top.findNode("title").text = d.name + "  ·  CommsUnit map (view-only)"
    if not m.gotHome and d.home <> invalid then
        m.home = [d.home.lat, d.home.lon]
        m.center = [d.home.lat, d.home.lon]
        m.gotHome = true
        drawTiles()
    end if
    drawItems()
    dt = CreateObject("roDateTime") : dt.ToLocalTime()
    hh = dt.GetHours() : mm = dt.GetMinutes() : ss = dt.GetSeconds()
    m.top.findNode("status").text = "Updated " + Right("0" + hh.ToStr(), 2) + ":" + Right("0" + mm.ToStr(), 2) + ":" + Right("0" + ss.ToStr(), 2)
end sub

function hex2(c as string) as string
    v = Asc(c)
    h = "0123456789abcdef"
    return Mid(h, Int(v / 16) + 1, 1) + Mid(h, (v mod 16) + 1, 1)
end function

' a line from a to b, as a thin rotated rectangle
sub segment(a as object, b as object, color as string)
    dx = b[0] - a[0] : dy = b[1] - a[1]
    length = Sqr(dx * dx + dy * dy)
    if length < 1 then return
    r = CreateObject("roSGNode", "Rectangle")
    r.width = length : r.height = 4
    r.color = "0x" + Mid(color, 2) + "F0"
    r.translation = [a[0], a[1] - 2]
    r.scaleRotateCenter = [0, 2]
    if dx = 0 then
        ang = 3.14159265 / 2
        if dy < 0 then ang = -ang
    else
        ang = Atn(dy / dx)
        if dx < 0 then ang = ang + 3.14159265
    end if
    r.rotation = -ang
    m.shapes.appendChild(r)
end sub

sub drawItems()
    m.marks.removeChildrenIndex(m.marks.getChildCount(), 0)
    m.shapes.removeChildrenIndex(m.shapes.getChildCount(), 0)
    for each k in m.ly
        m.ly[k].removeChildrenIndex(m.ly[k].getChildCount(), 0)
    end for
    m.lampLy.removeChildrenIndex(m.lampLy.getChildCount(), 0)
    m.lamps = []
    counts = { s: 0, o: 0, a: 0, v: 0, n: 0 }
    emerg = false
    shown = 0
    for each it in m.items
        counts[it.k] = counts[it.k] + 1
        if it.shapes <> invalid and m.opts.shapes then
            for each sh in it.shapes
                pts = []
                for each p in sh.pts
                    pts.Push(screenXY(p[0], p[1]))
                end for
                for i = 1 to pts.Count() - 1
                    segment(pts[i - 1], pts[i], sh.color)
                end for
                if sh.closed and pts.Count() > 2 then segment(pts[pts.Count() - 1], pts[0], sh.color)
            end for
        end if
        xy = screenXY(it.lat, it.lon)
        if m.opts[it.k] = true and (it.src <> "is" or m.opts.inet = true) and xy[0] > -40 and xy[0] < m.W + 40 and xy[1] > 40 and xy[1] < m.H - 20 and shown < 500 then
            shown = shown + 1
            g = CreateObject("roSGNode", "Group")
            g.translation = [xy[0], xy[1]]
            p = CreateObject("roSGNode", "Poster")
            if it.icon <> invalid then
                ' CommsUnit's own map icon (72 px with the icon in the middle), turned to its heading if it has one
                p.width = 72 : p.height = 72
                p.translation = [-36, -36]
                p.uri = m.base + "/icon/" + it.icon + ".png?" + m.pin
                if it.rot <> invalid then
                    p.scaleRotateCenter = [36, 36]
                    p.rotation = -(it.rot * 3.14159265 / 180.0)
                end if
            else
                p.width = 36 : p.height = 36
                p.translation = [-18, -18]
                p.uri = m.base + "/symbol/" + hex2(it.st) + "/" + hex2(it.sc) + ".png?" + m.pin
            end if
            g.appendChild(p)
            ' steady lights over the picture (landing lights, a ship's running or anchor lights), turned with it
            if it.ov <> invalid then
                for each nm in it.ov
                    g.appendChild(lightPoster(nm, it.rot, [-36, -36]))
                end for
            end if
            ' flashing lights go on their shared layers, at the same place and heading
            if it.fl <> invalid then
                for each k in it.fl
                    if m.ly[k] <> invalid then
                        lp = lightPoster(it.fl[k], it.rot, [xy[0] - 36, xy[1] - 36])
                        ' a tower's lights are drawn the size of its symbol (36), not an aircraft's (72)
                        if Left(it.fl[k], 4) = "twr-" then
                            lp.width = 36 : lp.height = 36 : lp.translation = [xy[0] - 18, xy[1] - 18]
                        end if
                        m.ly[k].appendChild(lp)
                    end if
                end for
            end if
            if it.lamp <> invalid then addLamp(it, xy)
            if it.emerg <> invalid and it.emerg = true then
                if it.k = "a" then emerg = true
                ring = CreateObject("roSGNode", "Rectangle")
                ring.width = 44 : ring.height = 44 : ring.translation = [-22, -22] : ring.color = "0xFF3B3B60"
                g.insertChild(ring, 0)
            end if
            if m.opts.labels then
                bgl = CreateObject("roSGNode", "Rectangle")
                l = CreateObject("roSGNode", "Label")
                l.font = "font:SmallestBoldSystemFont"
                l.text = it.name
                l.color = "0xFFFFFFFF"
                l.translation = [22, -14]
                bgl.translation = [20, -14]
                bgl.width = Len(it.name) * 13 + 8 : bgl.height = 28
                bgl.color = "0x141B21B0"
                g.appendChild(bgl)
                g.appendChild(l)
            end if
            m.marks.appendChild(g)
        end if
    end for
    txt = counts.s.ToStr() + " stations   " + counts.o.ToStr() + " objects"
    if counts.a > 0 then txt = txt + "   " + counts.a.ToStr() + " aircraft"
    if counts.v > 0 then txt = txt + "   " + counts.v.ToStr() + " ships"
    if counts.n > 0 then txt = txt + "   " + counts.n.ToStr() + " buoys and lights"
    m.top.findNode("counts").text = txt
    m.counts = counts
    m.emerg = emerg
    if emerg then m.dim.opacity = 0
end sub

sub moveBy(dx as float, dy as float)
    x = worldX(m.center[1], m.z) + dx
    y = worldY(m.center[0], m.z) + dy
    m.center = [latOf(y, m.z), lonOf(x, m.z)]
    drawTiles()
    drawItems()
end sub

function onKeyEvent(key as string, press as boolean) as boolean
    if not press then return false
    wake()
    if m.top.findNode("menu").visible then return menuKey(key)
    if key = "left" then
        moveBy(-m.W / 4, 0)
    else if key = "right" then
        moveBy(m.W / 4, 0)
    else if key = "up" then
        moveBy(0, -m.H / 4)
    else if key = "down" then
        moveBy(0, m.H / 4)
    else if key = "fastforward" then
        if m.z < 18 then m.z = m.z + 1
        drawTiles() : drawItems()
    else if key = "rewind" or key = "replay" then
        if m.z > 3 then m.z = m.z - 1
        drawTiles() : drawItems()
    else if key = "OK" then
        m.center = [m.home[0], m.home[1]] : m.z = 11
        drawTiles() : drawItems()
    else if key = "options" or key = "play" then   ' 3.41.2: Play/Pause too, since some Rokus keep * for their own sound menu
        showMenu(true)
    else
        return false
    end if
    return true
end function

' ---- dark map and the options menu
sub applyDark()
    if m.opts.dark then
        m.darkq = "&dark=1"
        m.top.findNode("bg").color = "0x1B232AFF"
    else
        m.darkq = ""
        m.top.findNode("bg").color = "0xE5E3DFFF"
    end if
end sub

' Keep the TV awake: main.brs tells the Roku every 30 seconds that the channel is in use, and the hidden
' video player asks for no screensaver as a backup. Off: the Roku's screensaver works as usual.
sub applyAwake()
    m.top.awake = (m.opts.awake = true)
    m.top.findNode("keepAwake").disableScreenSaver = (m.opts.awake = true)
end sub

' ---- lights
function lightPoster(name as string, rot as dynamic, at as object) as object
    p = CreateObject("roSGNode", "Poster")
    p.width = 72 : p.height = 72
    p.translation = at
    p.uri = m.base + "/icon/" + name + ".png?" + m.pin
    if rot <> invalid then
        p.scaleRotateCenter = [36, 36]
        p.rotation = -(rot * 3.14159265 / 180.0)
    end if
    return p
end function

' A buoy or light's lamp, above its picture, flashing in its published pattern. Real lights aren't in step, so each
' keeps its own place in its cycle.
sub addLamp(it as object, xy as object)
    l = CreateObject("roSGNode", "Poster")
    l.width = 30 : l.height = 30
    l.translation = [xy[0] - 15, xy[1] - 27]
    l.uri = m.base + "/icon/lamp.png?" + m.pin
    l.opacity = 0
    m.lampLy.appendChild(l)
    if m.lampPhase[it.id] = invalid then m.lampPhase[it.id] = Rnd(0)
    period = it.lamp.p
    if period = invalid or period < 1 then period = 4000
    m.lamps.Push({ node: l, seq: it.lamp.s, period: period, off: Int(m.lampPhase[it.id] * period), c: "" })
    if m.lampTimer.control <> "start" then m.lampTimer.control = "start"
    lampShow(m.lamps[m.lamps.Count() - 1], m.clock.TotalMilliseconds())
end sub

sub lampTick()
    if m.lamps.Count() = 0 then
        m.lampTimer.control = "stop"
        return
    end if
    now = m.clock.TotalMilliseconds()
    for each l in m.lamps
        lampShow(l, now)
    end for
end sub

sub lampShow(l as object, now as integer)
    c = ""
    if m.opts.anim then
        t = (now + l.off) mod l.period
        for each st in l.seq
            if t < st[0] then
                c = st[1]
                exit for
            end if
            t = t - st[0]
        end for
    else
        ' animations off: the lamp shines steadily in its color
        for each st in l.seq
            if st[1] <> "" then
                c = st[1]
                exit for
            end if
        end for
    end if
    if c = l.c then return
    l.c = c
    if c = "" then
        l.node.opacity = 0
    else
        l.node.blendColor = "0x" + Mid(c, 2) + "FF"
        l.node.opacity = 0.85
    end if
end sub

' Animations on: strobes, beacons and wig-wags flash. Off: they shine steadily.
sub applyAnim()
    for each id in ["anSt", "anBc", "anWw"]
        a = m.top.findNode(id)
        if m.opts.anim then a.control = "start" else a.control = "stop"
    end for
    if not m.opts.anim then
        for each k in m.ly
            m.ly[k].opacity = 1
        end for
    end if
    for each l in m.lamps
        l.c = "-"
        lampShow(l, m.clock.TotalMilliseconds())
    end for
end sub

' ---- weather (3.48.0): the Tempest's readings from CommsUnit, when it has one and Weather is on
sub showWx()
    bar = m.top.findNode("wxbar")
    m.wxShort = ""
    if m.wx = invalid or m.opts.wx <> true then
        bar.visible = false
    else
        m.top.findNode("wxtext").text = m.wx.text
        if m.wx.short <> invalid then m.wxShort = m.wx.short
        if m.wxShort <> "" and m.wx.rain <> invalid and m.wx.rain <> "" then m.wxShort = m.wxShort + " · " + m.wx.rain   ' 3.58.0
        bar.visible = true
    end if
    clockTick()
end sub

' ---- clock (3.48.0)
sub clockTick()
    if m.clockFmt = "off" then
        m.clockLbl.text = ""
        if m.barsHidden and m.wxShort <> invalid then m.clockLbl.text = m.wxShort
        return
    end if
    dt = CreateObject("roDateTime")
    dt.ToLocalTime()
    h = dt.GetHours() : mi = dt.GetMinutes()
    mm = Right("0" + mi.ToStr(), 2)
    if m.clockFmt = "12" then
        ap = "AM"
        if h >= 12 then ap = "PM"
        h12 = h mod 12
        if h12 = 0 then h12 = 12
        t = h12.ToStr() + ":" + mm + " " + ap
    else
        t = Right("0" + h.ToStr(), 2) + ":" + mm
    end if
    if m.clockUtc then
        u = CreateObject("roDateTime")
        t = t + "  ·  " + Right("0" + u.GetHours().ToStr(), 2) + ":" + Right("0" + u.GetMinutes().ToStr(), 2) + " UTC"
    end if
    if m.barsHidden and m.wxShort <> invalid and m.wxShort <> "" then t = t + "  ·  " + m.wxShort
    m.clockLbl.text = t
end sub

' ---- burn-in protection (3.48.0)
sub burnTick()
    if m.opts.burn <> true then return
    m.burnMin = m.burnMin + 1
    m.driftAt = (m.driftAt + 1) mod m.drift.Count()
    m.world.translation = m.drift[m.driftAt]
    idle = m.idle.TotalSeconds()
    moveClock()
    if idle >= 60 and m.fails = 0 and not m.top.findNode("menu").visible then hideBars()
    if idle >= 600 and not m.emerg and dimLevel() = 0 then m.dim.opacity = 0.3 else m.dim.opacity = 0
    cyc = m.burnMin mod 15
    if idle >= 60 and cyc = 0 and not m.zoomed and m.z < 18 then
        m.zoomed = true : m.z = m.z + 1
        drawTiles() : drawItems()
    else if cyc = 3 and m.zoomed then
        unzoom()
    end if
end sub

sub unzoom()
    if not m.zoomed then return
    m.zoomed = false
    if m.z > 3 then m.z = m.z - 1
    drawTiles() : drawItems()
end sub

' a key: the bars come back, the picture brightens, and a burn-in zoom is undone before the key does its own work
sub wake()
    m.idle.Mark()
    showBars()
    m.dim.opacity = 0
    unzoom()
end sub

sub hideBars()
    if m.barsHidden then return
    m.barsHidden = true
    m.barsOut.control = "start"
    moveClock()
    clockTick()
end sub

' with the bars gone, the clock is small, dim, and somewhere new every minute
sub moveClock()
    if not m.barsHidden then return
    m.clockLbl.width = 1080   ' room for the weather
    m.clockLbl.translation = [60 + Rnd(720), 60 + Rnd(900)]
    m.clockLbl.opacity = 0.45
end sub

sub showBars()
    m.barsHidden = false
    m.barsOut.control = "stop"
    m.clockLbl.width = 400
    m.clockLbl.translation = [760, 12]
    m.clockLbl.opacity = 1
    m.top.findNode("wxbar").opacity = 1
    clockTick()
    m.top.findNode("topbar").opacity = 1
    m.top.findNode("bottombar").opacity = 1
end sub

' 3.50.0: Dim, off or 50, 70, 85 or 95%, for a dark room. It stays until it's changed: a key or an aircraft emergency
' doesn't brighten it. The menu and messages stay a little brighter than the picture so they can be read.
function dimLevel() as integer
    n = m.opts.dim
    if n = 50 or n = 70 or n = 85 or n = 95 then return n
    return 0
end function

sub applyDim()
    n = dimLevel()
    m.top.findNode("night").opacity = n / 100
    if n > 70 then n = 70
    m.top.findNode("menu").opacity = 1 - n / 100
    m.top.findNode("msgbox").opacity = 1 - n / 100
    if n > 0 then m.dim.opacity = 0
end sub

function dimNext() as integer
    n = dimLevel()
    if n = 0 then return 50
    if n = 50 then return 70
    if n = 70 then return 85
    if n = 85 then return 95
    return 0
end function

sub applyBurn()
    if m.opts.burn = true then return
    m.world.translation = [0, 0]
    m.dim.opacity = 0
    showBars()
    unzoom()
end sub

sub shiftText()
    m.shiftAt = (m.shiftAt + 1) mod m.shiftSteps.Count()
    d = m.shiftSteps[m.shiftAt]
    for each id in m.bartext
        p = m.bartext[id]
        m.top.findNode(id).translation = [p[0] + d[0], p[1] + d[1]]
    end for
end sub

sub showMenu(open as boolean)
    m.top.findNode("menu").visible = open
    if open then drawMenu()
end sub

sub drawMenu()
    rows = m.top.findNode("menuRows")
    rows.removeChildrenIndex(rows.getChildCount(), 0)
    for i = 0 to m.menuItems.Count() - 1
        item = m.menuItems[i]
        r = CreateObject("roSGNode", "Rectangle")
        r.translation = [16, i * 48]
        r.width = 468 : r.height = 44
        if i = m.menuAt then r.color = "0xF0B03CFF" else r.color = "0x00000000"
        l = CreateObject("roSGNode", "Label")
        l.translation = [20, 6] : l.width = 300 : l.height = 32
        l.font = "font:SmallSystemFont"
        l.text = item[1]
        v = CreateObject("roSGNode", "Label")
        v.translation = [330, 6] : v.width = 120 : v.height = 32 : v.horizAlign = "right"
        v.font = "font:SmallBoldSystemFont"
        isOn = false
        if item[0] = "dim" then
            isOn = dimLevel() > 0
            if isOn then v.text = dimLevel().ToStr() + "%" else v.text = "Off"
        else
            isOn = (m.opts[item[0]] = true)
            if isOn then v.text = "On" else v.text = "Off"
        end if
        if i = m.menuAt then
            l.color = "0x111111FF" : v.color = "0x111111FF"
        else
            l.color = "0xFFFFFFFF"
            if isOn then v.color = "0x7EE08AFF" else v.color = "0x9FB0BAFF"
        end if
        r.appendChild(l) : r.appendChild(v)
        rows.appendChild(r)
    end for
end sub

function menuKey(key as string) as boolean
    if key = "up" then
        if m.menuAt > 0 then m.menuAt = m.menuAt - 1
        drawMenu()
    else if key = "down" then
        if m.menuAt < m.menuItems.Count() - 1 then m.menuAt = m.menuAt + 1
        drawMenu()
    else if key = "OK" then
        k = m.menuItems[m.menuAt][0]
        if k = "dim" then
            m.opts.dim = dimNext()
            applyDim()
        else
            m.opts[k] = not m.opts[k]
        end if
        m.reg.Write("opts", FormatJson(m.opts))
        m.reg.Flush()
        if k = "awake" then applyAwake()
        if k = "burn" then applyBurn()
        if k = "wx" then showWx()
        if k = "anim" then applyAnim()
        if k = "sound" then applySound()
        if k = "dark" then
            applyDark()
            drawTiles()
        end if
        drawItems()
        drawMenu()
    else if key = "back" or key = "options" or key = "play" then
        showMenu(false)
    end if
    return true
end function
