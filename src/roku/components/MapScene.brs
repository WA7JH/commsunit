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
    m.opts = { dark: true, labels: true, s: true, o: true, a: true, v: true, n: true, shapes: true, anim: true, awake: true, inet: true, sound: false, burn: true, wx: true, dim: 0, dimLast: 0, wxRadar: false, wxRadarOp: 75, wxFlake: false, wxSnow: false, wxSnowOp: 75 }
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
            if saved.dimLast = invalid and saved.dim <> invalid then m.opts.dimLast = saved.dim   ' from before 3.59.0
        end if
    end if
    ' 3.59.0: the picture always starts at full brightness; the first OK on Dim goes straight back to the last level
    m.opts.dim = 0
    m.dimFirst = true
    ' the menu's second page, opened by Weather map
    m.wxItems = [["wxRadar", "Radar"], ["wxRadarOp", "Radar strength"], ["wxFlake", "Snow in its own colors"], ["wxSnow", "Snow on the ground"], ["wxSnowOp", "Snow strength"]]
    m.page = "main"
    m.menuItems = [["dark", "Dark map"], ["dim", "Dim"], ["labels", "Labels"], ["s", "APRS stations"], ["o", "APRS objects"], ["inet", "From APRS-IS"], ["a", "Aircraft"], ["v", "Ships"], ["n", "Buoys and lights"], ["shapes", "Drawings"], ["anim", "Animations"], ["awake", "Keep the TV awake"], ["burn", "Burn-in protection"], ["wx", "Weather"], ["wxmap", "Weather map"], ["sound", "Ambient sound"]]
    m.menuAt = 0
    m.items = []
    m.gotHome = false
    m.tiles = m.top.findNode("tiles")
    m.shapes = m.top.findNode("shapes")
    m.wxSnowLy = m.top.findNode("wxSnowLy") : m.wxRadarLy = m.top.findNode("wxRadarLy")
    m.wxStamp = 0
    m.view = invalid : m.keep = invalid : m.nextView = invalid : m.fresh = invalid
    m.wxRadarLy.opacity = m.opts.wxRadarOp / 100 : m.wxSnowLy.opacity = m.opts.wxSnowOp / 100
    m.swapTimer = m.top.findNode("swapTick")
    m.swapTimer.observeField("fire", "swapTick")
    m.marks = m.top.findNode("marks")
    m.top.findNode("title").font = "font:MediumBoldSystemFont"
    m.top.findNode("counts").font = "font:SmallestSystemFont"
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
    m.bartext = { title: [32, 12], counts: [1338, 4], help: [32, 8], status: [1300, 8] }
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
    m.clockUtc = true   ' 3.49.0: UTC with the local time
    if m.cfg.utc <> invalid then m.clockUtc = m.cfg.utc
    m.wxShort = ""
    if m.cfg.clock <> invalid then m.clockFmt = m.cfg.clock
    m.clockGrp = m.top.findNode("clock")
    m.meas = m.top.findNode("meas") : m.meas.font = "font:SmallestSystemFont"
    m.wxLines = [] : m.clkKey = "none" : m.clkSec = 0 : m.clkCells = [] : m.clkPos = [60, 60] : m.clkSize = [0, 0]
    m.clockTimer = m.top.findNode("clockTick")
    m.clockTimer.observeField("fire", "clockTick")
    m.clockTimer.control = "start"
    m.wxTimer = m.top.findNode("wxTick")
    m.wxTimer.observeField("fire", "wxTick")
    m.wxTimer.control = "start"
    drawClock()
    m.where = m.cfg.host + ":" + m.cfg.port.ToStr()
    m.fails = 0
    m.timer = m.top.findNode("refresh")
    m.timer.observeField("fire", "load")
    m.timer.control = "start"
    m.counts = { s: 0, o: 0, a: 0, v: 0, n: 0 }
    m.sndTimer = m.top.findNode("sndTick")
    m.sndTimer.observeField("fire", "soundTick")
    m.sndMode = "off"
    applySound()
    m.top.setFocus(true)
    drawTiles()
    drawKey()
    load()
end sub

' ---- ambient sound, for rest and sleep: surf, with a ship's horn or an airliner far off in it now and then. Made by CommsUnit, not
' recordings. 3.71.0: all of it comes from CommsUnit as one stream without an end (src/host/Ambient.cs), so there's no pause each
' minute when the surf repeats, and nothing has to play beside it. If the stream stops or stands still it's started again; when it
' can't be had, the channel's own minute of surf plays until it can. The map keeps the remote's focus, and the sound starts off each
' time the channel opens, so a TV that stops passing keys while audio plays can't leave you unable to turn it off.
sub applySound()
    if m.opts.sound = true then
        if m.surf = invalid then
            m.surf = CreateObject("roSGNode", "Audio")
            m.surf.observeField("state", "soundState")
            m.top.appendChild(m.surf)
        end if
        m.sndFails = 0
        playSound(true)
        m.sndTimer.control = "start"
    else
        m.sndTimer.control = "stop"
        m.sndMode = "off"
        if m.surf <> invalid then m.surf.control = "stop"
    end if
    m.top.setFocus(true)
end sub
' the stream, or the channel's own surf
sub playSound(stream as boolean)
    c = CreateObject("roSGNode", "ContentNode")
    c.streamFormat = "mp3"
    if stream then
        m.sndMode = "stream"
        c.url = m.base + "/ambient.mp3?" + m.pin : c.live = true
    else
        m.sndMode = "own"
        c.url = "pkg:/sounds/surf.mp3"
    end if
    m.sndPos = -1 : m.sndStill = 0 : m.sndGood = 0 : m.sndAge = 0 : m.sndBroke = false
    m.surf.control = "stop"
    m.surf.content = c
    m.surf.loop = not stream
    m.surf.control = "play"
end sub
' "stopped" isn't one of these: playSound stops the old one itself
sub soundState()
    if m.sndMode = "stream" then
        if m.surf.state = "error" or m.surf.state = "finished" then m.sndBroke = true
    end if
end sub
' every 5 seconds: is it still playing?
sub soundTick()
    if m.opts.sound <> true or m.surf = invalid then return
    if m.sndMode = "own" then
        m.sndAge = m.sndAge + 1
        if m.sndAge >= 60 and m.fails = 0 then   ' five minutes on, and CommsUnit answers: try the stream again
            m.sndFails = 2
            playSound(true)
        end if
        return
    end if
    p = m.surf.position
    if p = m.sndPos then
        m.sndStill = m.sndStill + 1 : m.sndGood = 0
    else
        m.sndStill = 0 : m.sndGood = m.sndGood + 1
        if m.sndGood >= 6 then m.sndFails = 0
    end if
    m.sndPos = p
    if m.sndBroke or m.sndStill >= 3 then
        m.sndFails = m.sndFails + 1
        playSound(m.sndFails < 3)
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

' ---- the map picture and the weather over it. 3.60.2: each is a set of tiles that loads out of sight and is shown only once
' it has arrived, so a new radar picture or the burn-in zoom never leaves a gap. A "view" is the map, the snow on the ground
' and the radar for one place and zoom.
' For a move or a change made with the remote: everything for the new place, at once.
sub drawTiles()
    dropNext() : dropFresh()
    dropView(m.keep) : m.keep = invalid
    dropView(m.view)
    m.view = makeView(m.z, true)
    m.wxStamp = m.view.radarStamp
end sub

function epochNow() as integer
    dt = CreateObject("roDateTime")
    return dt.AsSeconds()
end function

function makeView(z as integer, show as boolean) as object
    v = { z: z, radarStamp: Int(epochNow() / 300) }
    v.tiles = tileSet(m.tiles, "/tile/", m.darkq, z, show)
    addWx(v, show)
    return v
end function
' Radar is new every 5 minutes, snow depth four times a day (asked for every half hour).
sub addWx(v as object, show as boolean)
    v.radarStamp = Int(epochNow() / 300) : v.snowStamp = Int(v.radarStamp / 6)
    v.snow = invalid : v.radar = invalid
    if m.opts.wxSnow = true then v.snow = tileSet(m.wxSnowLy, "/wxg/", "&v=" + v.snowStamp.ToStr(), v.z, show)
    if m.opts.wxRadar = true then v.radar = radarSet(v.radarStamp, v.z, show)
end sub
function radarSet(stamp as integer, z as integer, show as boolean) as object
    path = "/wxr/0/"
    if m.opts.wxFlake = true then path = "/wxr/1/"
    return tileSet(m.wxRadarLy, path, "&v=" + stamp.ToStr(), z, show)
end function

' One set of tiles in its own group. Out of sight means nearly clear, not hidden: a hidden picture may never load.
function tileSet(parent as object, path as string, query as string, z as integer, show as boolean) as object
    g = CreateObject("roSGNode", "Group")
    if not show then g.opacity = 0.01
    left = worldX(m.center[1], z) - m.W / 2 : top = worldY(m.center[0], z) - m.H / 2
    n = Int(2 ^ z)
    for ty = Int((top - 64) / 256) to Int((top + m.H + 64) / 256)
        if ty >= 0 and ty < n then
            for tx = Int((left - 64) / 256) to Int((left + m.W + 64) / 256)
                x = tx mod n
                if x < 0 then x = x + n
                p = CreateObject("roSGNode", "Poster")
                p.width = 256 : p.height = 256
                p.translation = [tx * 256 - left, ty * 256 - top]
                p.loadDisplayMode = "noScale"
                p.observeField("loadStatus", "tileStatus")
                p.uri = m.base + path + z.ToStr() + "/" + x.ToStr() + "/" + ty.ToStr() + ".png?" + m.pin + query
                g.appendChild(p)
            end for
        end if
    end for
    parent.appendChild(g)
    return g
end function
sub dropSet(g as object)
    if g = invalid then return
    p = g.getParent()
    if p <> invalid then p.removeChild(g)
end sub
sub dropView(v as object)
    if v = invalid then return
    dropSet(v.tiles) : dropSet(v.snow) : dropSet(v.radar)
end sub
' Shown, or put away (kept, but free for the Roku to unload if it needs the memory).
sub showView(v as object, on as boolean)
    for each g in [v.tiles, v.snow, v.radar]
        if g <> invalid then
            g.visible = on
            if on then g.opacity = 1
        end if
    end for
end sub
' How far along a set is: { wait: still loading, bad: failed for good, n: all }
function setState(g as object) as object
    r = { wait: 0, bad: 0, n: 0 }
    if g = invalid then return r
    for i = 0 to g.getChildCount() - 1
        p = g.getChild(i) : r.n = r.n + 1
        if p.loadStatus = "failed" and p.uri.Instr("&r=2") > 0 then
            r.bad = r.bad + 1
        else if p.loadStatus <> "ready" then
            r.wait = r.wait + 1
        end if
    end for
    return r
end function
' 1: ready to show, 0: still loading, -1: give up (most of it never came)
function arrived(sets as object, secs as integer) as integer
    waiting = 0 : missing = 0 : all = 0
    for each g in sets
        s = setState(g)
        waiting = waiting + s.wait : missing = missing + s.wait + s.bad : all = all + s.n
    end for
    if waiting > 0 and secs < 20 then return 0
    if missing * 2 > all then return -1
    return 1
end function

' A weather switch on the menu: this view's weather, made new.
sub drawWx()
    m.wxRadarLy.opacity = m.opts.wxRadarOp / 100 : m.wxSnowLy.opacity = m.opts.wxSnowOp / 100
    if m.view = invalid then return
    dropFresh()
    dropSet(m.view.snow) : dropSet(m.view.radar)
    addWx(m.view, true)
    m.wxStamp = m.view.radarStamp
end sub

' A new radar picture (and new snow, only when that's due) loads out of sight; swapTick shows it.
sub refreshWx()
    if m.view = invalid or m.fresh <> invalid or m.nextView <> invalid then return
    stamp = Int(epochNow() / 300)
    if stamp = m.wxStamp then return
    m.wxStamp = stamp
    f = { radar: invalid, snow: invalid, radarStamp: stamp, snowStamp: Int(stamp / 6), since: CreateObject("roTimespan") }
    if m.opts.wxRadar = true and stamp <> m.view.radarStamp then f.radar = radarSet(stamp, m.view.z, false)
    if m.opts.wxSnow = true and f.snowStamp <> m.view.snowStamp then f.snow = tileSet(m.wxSnowLy, "/wxg/", "&v=" + f.snowStamp.ToStr(), m.view.z, false)
    if f.radar = invalid and f.snow = invalid then return
    m.fresh = f
    m.swapTimer.control = "start"
end sub
sub dropFresh()
    if m.fresh = invalid then return
    dropSet(m.fresh.radar) : dropSet(m.fresh.snow)
    m.fresh = invalid
end sub
sub dropNext()
    if m.nextView = invalid then return
    dropView(m.nextView)
    m.nextView = invalid
end sub

sub swapTick()
    if m.fresh = invalid and m.nextView = invalid then
        m.swapTimer.control = "stop"
        return
    end if
    if m.fresh <> invalid then
        f = m.fresh
        a = arrived([f.radar, f.snow], Int(f.since.TotalSeconds()))
        ' never came: the last picture stays, up to 20 minutes old; after that, an empty sky is more honest
        if a = -1 and f.radarStamp - m.view.radarStamp > 4 then a = 1
        if a = -1 then dropFresh()
        if a = 1 then
            if f.radar <> invalid then
                f.radar.opacity = 1 : dropSet(m.view.radar)
                m.view.radar = f.radar : m.view.radarStamp = f.radarStamp
            end if
            if f.snow <> invalid then
                f.snow.opacity = 1 : dropSet(m.view.snow)
                m.view.snow = f.snow : m.view.snowStamp = f.snowStamp
            end if
            m.fresh = invalid
        end if
    end if
    if m.nextView <> invalid then
        v = m.nextView
        a = arrived([v.tiles, v.snow, v.radar], Int(m.nextSince.TotalSeconds()))
        if a = -1 then dropNext()
        if a = 1 then
            m.nextView = invalid
            m.keep = m.view : m.view = v
            m.z = v.z : m.zoomed = true
            showView(v, true) : showView(m.keep, false)
            drawItems()
        end if
    end if
end sub
' The colors, at the lower left; it fades with the bars.
sub drawKey()
    k = m.top.findNode("wxkey")
    k.removeChildrenIndex(k.getChildCount(), 0)
    list = []
    if m.opts.wxRadar = true then
        list.Push(["Rain: light, moderate, heavy", ["5BA6CB", "43D67E", "0FBC15", "0B840E", "FFE200", "FFB600", "F80000", "B80000"]])
        if m.opts.wxFlake = true then list.Push(["Snow: light, moderate, heavy", ["E4F1FF", "CFE6FF", "9FC8FF", "6E9CFF", "8A6CF0", "C058E8"]])
    end if
    if m.opts.wxSnow = true then list.Push(["On the ground: 0.4 inch to 5 feet", ["A9BFBF", "65C1C5", "63A9CD", "5079CA", "3C3CC3", "5A1EC3", "7D00B9"]])
    k.visible = list.Count() > 0
    if list.Count() = 0 then return
    k.width = 430 : k.height = list.Count() * 62 + 14
    k.translation = [32, 1020 - k.height]
    for i = 0 to list.Count() - 1
        l = CreateObject("roSGNode", "Label")
        l.translation = [16, 8 + i * 62] : l.width = 400 : l.height = 30
        l.font = "font:SmallestSystemFont" : l.color = "0xFFFFFFFF" : l.text = list[i][0]
        k.appendChild(l)
        cols = list[i][1]
        w = Int(398 / cols.Count())
        for j = 0 to cols.Count() - 1
            r = CreateObject("roSGNode", "Rectangle")
            r.translation = [16 + j * w, 42 + i * 62] : r.width = w : r.height = 16
            r.color = "0x" + cols[j] + "FF"
            k.appendChild(r)
        end for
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
        drawClock()
    end if
    if d.utc <> invalid and d.utc <> m.clockUtc then
        m.clockUtc = d.utc
        drawClock()
    end if
    m.wx = d.wx
    showWx()
    m.items = d.items
    if d.name <> invalid and d.name <> "" and d.name <> m.titleName then
        m.titleName = d.name   ' 3.70.0: it has to end before the clock's panel
        m.meas.font = "font:MediumBoldSystemFont"
        fitText(m.top.findNode("title"), d.name + "  ·  CommsUnit map", 33, 21, 536)
    end if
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
                p.uri = m.base + "/icon/" + it.icon + ".png?i=2&" + m.pin   ' i: raised with new pictures, so the Roku doesn't show the ones it kept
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
    showCounts(counts)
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

' ---- weather: the Tempest's readings from CommsUnit, when it has one and Weather is on. 3.70.0: in lines, under the clock
sub showWx()
    m.wxShort = "" : m.wxLines = []
    if m.wx <> invalid and m.opts.wx = true then
        if m.wx.lines <> invalid then
            m.wxLines = m.wx.lines
        else if m.wx.text <> invalid then
            m.wxLines = [m.wx.text]
        end if
        if m.wx.short <> invalid then m.wxShort = m.wx.short
        if m.wxShort <> "" and m.wx.rain <> invalid and m.wx.rain <> "" then m.wxShort = m.wxShort + " · " + m.wx.rain   ' 3.58.0
    end if
    drawClock()
end sub

sub wxTick()
    if m.opts.wxRadar = true or m.opts.wxSnow = true then refreshWx()
end sub

' ---- clock (3.48.0; 3.70.0: green, with seconds, UTC in white under it, and the weather below)
' Four times a second, so no second is skipped; there's only something to do when the second has changed.
sub clockTick()
    s = CreateObject("roDateTime").AsSeconds()
    if s <> m.clkSec then drawClock()
end sub

function two(n as integer) as string
    if n < 10 then return "0" + n.ToStr()
    return n.ToStr()
end function

' how wide a text is on this Roku; an estimate, on the wide side, if it won't say
function textW(t as string, size as integer) as float
    m.meas.font.size = size : m.meas.text = t
    w = m.meas.boundingRect().width
    if w <= 0 then w = Len(t) * size * 0.6
    return w
end function

' a label's text, in the largest size (down to small) that fits
sub fitText(l as object, t as string, size as integer, small as integer, room as float)
    while size > small and textW(t, size) > room
        size = size - 2
    end while
    l.font.size = size
    l.text = t
end sub

sub drawClock()
    dt = CreateObject("roDateTime") : m.clkSec = dt.AsSeconds()
    rows = []
    if m.clockFmt <> "off" then
        uh = dt.GetHours() : uday = dt.GetDayOfMonth() : uname = Left(dt.GetWeekday(), 3)
        dt.ToLocalTime()
        h = dt.GetHours() : ms = ":" + two(dt.GetMinutes()) + ":" + two(dt.GetSeconds())
        if m.clockFmt = "12" then
            ap = "AM"
            if h >= 12 then ap = "PM"
            h = h mod 12
            if h = 0 then h = 12
            rows.Push({ t: h.ToStr() + ms, x: ap, green: true })
        else
            rows.Push({ t: two(h) + ms, x: "", green: true })
        end if
        if m.clockUtc then
            x = "UTC"
            if uday <> dt.GetDayOfMonth() then x = "UTC " + uname   ' already tomorrow there
            rows.Push({ t: two(uh) + ms, x: x, green: false })
        end if
    end if
    wx = m.wxLines
    if m.barsHidden then
        wx = []
        if m.wxShort <> "" then wx.Push(m.wxShort)
    end if
    ' the labels are made anew only when something besides the digits changed
    k = ""
    if m.barsHidden then k = "small"
    for each r in rows : k = k + "|" + Len(r.t).ToStr() + r.x : end for
    for each t in wx : k = k + "|" + t : end for
    if k <> m.clkKey then layClock(rows, wx) : m.clkKey = k
    for i = 0 to rows.Count() - 1
        for j = 0 to Len(rows[i].t) - 1
            c = Mid(rows[i].t, j + 1, 1)
            if m.clkCells[i][j].text <> c then m.clkCells[i][j].text = c
        end for
    end for
end sub

function clockLabel(t as string, size as integer, bold as boolean, color as string, x as float, y as float, w as float, h as integer) as object
    l = CreateObject("roSGNode", "Label")
    if bold then l.font = "font:LargeBoldSystemFont" else l.font = "font:SmallestSystemFont"
    l.font.size = size : l.color = color
    l.translation = [x, y] : l.width = w : l.height = h
    l.horizAlign = "center" : l.vertAlign = "center"
    l.text = t
    m.clockGrp.appendChild(l)
    return l
end function

' Each digit has a place of its own, as wide as the widest one, so the time doesn't jitter as it counts.
sub layClock(rows as object, wx as object)
    m.clockGrp.removeChildrenIndex(m.clockGrp.getChildCount(), 0)
    m.clkCells = []
    small = m.barsHidden
    s1 = 72 : s2 = 34 : s3 = 26 : w = 740 : y = 6
    if small then s1 = 60 : s2 = 29 : s3 = 27 : w = 0 : y = 0
    ' how wide each row is
    m.meas.font = "font:LargeBoldSystemFont"
    for i = 0 to rows.Count() - 1
        r = rows[i]
        r.size = s2
        if r.green then r.size = s1
        r.dw = 0
        for d = 0 to 9
            n = textW(d.ToStr(), r.size)
            if n > r.dw then r.dw = n
        end for
        r.cw = textW(":", r.size) * 1.25
        r.xs = r.size
        if r.green then r.xs = Int(r.size / 2)
        r.xw = 0
        if r.x <> "" then r.xw = textW(r.x, r.xs) + 4
        r.gap = 0
        if r.x <> "" then r.gap = Int(r.size * 0.25)
        r.w = r.gap + r.xw
        for j = 1 to Len(r.t)
            if Mid(r.t, j, 1) = ":" then r.w = r.w + r.cw else r.w = r.w + r.dw
        end for
        if small and r.w > w then w = r.w
    end for
    m.meas.font = "font:SmallestSystemFont"
    if small then
        for each t in wx
            n = textW(t, s3) + 8
            if n > w then w = n
        end for
    end if
    for each r in rows
        h = Int(r.size * 1.16) : x = (w - r.w) / 2 : color = "0xFFFFFFFF"
        if r.green then color = "0x69BE28FF"
        cells = []
        for j = 1 to Len(r.t)
            c = Mid(r.t, j, 1) : cw = r.dw
            if c = ":" then cw = r.cw
            cells.Push(clockLabel(c, r.size, true, color, x, y, cw, h)) : x = x + cw
        end for
        if r.x <> "" then
            dy = 0
            if r.green then dy = Int(r.size * 0.16)   ' AM and PM stand on the digits' line
            clockLabel(r.x, r.xs, true, color, x + r.gap, y + dy, r.xw, h)
        end if
        m.clkCells.Push(cells)
        y = y + h
    end for
    lineY = y + 10
    if wx.Count() > 0 and not small then
        if rows.Count() > 0 then y = y + 22 else y = y + 8
    else if wx.Count() > 0 and rows.Count() > 0 then
        y = y + 6
    end if
    for each t in wx
        l = clockLabel("", s3, false, "0xFFFFFFFF", 0, y, w, 36)
        if small then l.text = t else l.translation = [20, y] : l.width = 700 : fitText(l, t, s3, 18, 700)
        y = y + 36
    end for
    m.clkSize = [w, y]
    ' the panel behind it
    bg = m.top.findNode("clockbg")
    bg.visible = (rows.Count() + wx.Count()) > 0
    if not small then
        y = y + 16
        m.top.findNode("cbMain").height = y - 18
        m.top.findNode("cbFoot").translation = [18, y - 18]
        m.top.findNode("cbL").translation = [0, y - 18]
        m.top.findNode("cbR").translation = [722, y - 18]
        ln = m.top.findNode("cbLine")
        ln.visible = rows.Count() > 0 and wx.Count() > 0
        ln.translation = [20, lineY]
    end if
    placeClock()
end sub

' At the top in the middle; with the bars gone, where moveClock put it, but never off the screen, however long the weather gets.
sub placeClock()
    if not m.barsHidden then
        d = m.shiftSteps[m.shiftAt]
        m.clockGrp.translation = [590 + d[0], d[1]]
        return
    end if
    x = m.clkPos[0] : y = m.clkPos[1]
    if x + m.clkSize[0] > 1860 then x = 1860 - m.clkSize[0]
    if y + m.clkSize[1] > 1020 then y = 1020 - m.clkSize[1]
    m.clockGrp.translation = [x, y]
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
    if idle >= 60 and cyc = 0 and not m.zoomed and m.z < 18 and m.nextView = invalid and m.view <> invalid then
        ' the closer view loads out of sight; swapTick changes over when it's ready, and keeps this one for the way back
        dropFresh()
        m.nextSince = CreateObject("roTimespan")
        m.nextView = makeView(m.z + 1, false)
        m.swapTimer.control = "start"
    else if cyc = 3 and m.zoomed then
        unzoom()
    end if
end sub

sub unzoom()
    dropNext()
    if not m.zoomed then return
    m.zoomed = false
    if m.z > 3 then m.z = m.z - 1
    if m.keep <> invalid and m.keep.z = m.z then
        dropFresh()
        old = m.view : m.view = m.keep : m.keep = invalid
        showView(m.view, true) : dropView(old)
        m.wxStamp = m.view.radarStamp   ' if a newer radar picture came out meanwhile, the next weather tick gets it
    else
        drawTiles()
    end if
    drawItems()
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
    drawClock()
end sub

' with the bars gone, the clock is small, dim, and somewhere new every minute
sub moveClock()
    if not m.barsHidden then return
    m.clkPos = [60 + Rnd(1720), 60 + Rnd(900)]
    m.clockGrp.opacity = 0.55
    if m.clkKey.Left(5) = "small" then placeClock()   ' otherwise it's placed once it's drawn small
end sub

sub showBars()
    m.barsHidden = false
    m.barsOut.control = "stop"
    m.clockGrp.opacity = 1
    m.top.findNode("clockbg").opacity = 1
    m.top.findNode("wxkey").opacity = 1
    drawClock()
    m.top.findNode("topbar").opacity = 1
    m.top.findNode("bottombar").opacity = 1
end sub

' 3.50.0: Dim, off or 50, 70, 85 or 95%, for a dark room. It stays until it's changed or the channel closes: a key or an aircraft emergency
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
    if m.dimFirst and n = 0 and m.opts.dimLast > 0 then return m.opts.dimLast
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
    if not m.barsHidden then placeClock()
end sub

' 3.70.0: beside the clock's panel, on two lines when there's a lot to count
sub showCounts(c as object)
    a = c.s.ToStr() + " stations"
    if c.o > 0 then a = a + " · " + c.o.ToStr() + " objects"
    b = ""
    if c.a > 0 then b = b + " · " + c.a.ToStr() + " aircraft"
    if c.v > 0 then b = b + " · " + c.v.ToStr() + " ships"
    if c.n > 0 then b = b + " · " + c.n.ToStr() + " buoys and lights"
    if a + b = m.countsTxt then return
    m.countsTxt = a + b
    l = m.top.findNode("counts")
    m.meas.font = "font:SmallestSystemFont"
    if b = "" or textW(a + b, 26) <= 536 then
        l.font.size = 26 : l.text = a + b
    else
        b = b.Mid(3)
        l.font.size = 22 : l.text = a + Chr(10) + b
    end if
end sub

sub showMenu(open as boolean)
    m.top.findNode("menu").visible = open
    if open then openPage("main")
end sub

' "main", or "wx": the Weather map page
sub openPage(page as string)
    if page = "wx" then
        m.mainAt = m.menuAt : m.menuAt = 0
        m.top.findNode("menuTitle").text = "Weather map"
        m.top.findNode("menuHelp").text = "OK changes it. Back: the menu."
    else
        if m.page = "wx" and m.mainAt <> invalid then m.menuAt = m.mainAt
        m.top.findNode("menuTitle").text = "Show on the map"
        m.top.findNode("menuHelp").text = "OK changes it. Back or Play/Pause closes."
    end if
    m.page = page
    drawMenu()
end sub
function pageItems() as object
    if m.page = "wx" then return m.wxItems
    return m.menuItems
end function

sub drawMenu()
    rows = m.top.findNode("menuRows")
    rows.removeChildrenIndex(rows.getChildCount(), 0)
    items = pageItems()
    for i = 0 to items.Count() - 1
        item = items[i]
        r = CreateObject("roSGNode", "Rectangle")
        r.translation = [16, i * 46]
        r.width = 468 : r.height = 43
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
        else if item[0] = "wxmap" then
            isOn = (m.opts.wxRadar = true or m.opts.wxSnow = true)
            if isOn then v.text = "On  >" else v.text = "Off  >"
        else if item[0] = "wxRadarOp" or item[0] = "wxSnowOp" then
            isOn = (item[0] = "wxRadarOp" and m.opts.wxRadar = true) or (item[0] = "wxSnowOp" and m.opts.wxSnow = true)
            v.text = m.opts[item[0]].ToStr() + "%"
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
        if m.menuAt < pageItems().Count() - 1 then m.menuAt = m.menuAt + 1
        drawMenu()
    else if key = "OK" then
        k = pageItems()[m.menuAt][0]
        if k = "wxmap" then
            openPage("wx")
            return true
        end if
        if k = "dim" then
            m.opts.dim = dimNext()
            m.dimFirst = false
            if m.opts.dim > 0 then m.opts.dimLast = m.opts.dim
            applyDim()
        else if k = "wxRadarOp" or k = "wxSnowOp" then
            m.opts[k] = m.opts[k] + 25
            if m.opts[k] > 100 then m.opts[k] = 25
            m.wxRadarLy.opacity = m.opts.wxRadarOp / 100 : m.wxSnowLy.opacity = m.opts.wxSnowOp / 100
        else
            m.opts[k] = not m.opts[k]
        end if
        m.reg.Write("opts", FormatJson(m.opts))
        m.reg.Flush()
        if k = "awake" then applyAwake()
        if k = "burn" then applyBurn()
        if k = "wx" then showWx()
        if k = "wxRadar" or k = "wxFlake" or k = "wxSnow" then
            drawWx() : drawKey()
        end if
        if k = "anim" then applyAnim()
        if k = "sound" then applySound()
        if k = "dark" then
            applyDark()
            drawTiles()
        end if
        drawItems()
        drawMenu()
    else if key = "back" and m.page = "wx" then
        openPage("main")
    else if key = "back" or key = "options" or key = "play" then
        showMenu(false)
    end if
    return true
end function
