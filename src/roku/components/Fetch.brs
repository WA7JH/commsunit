' Reads the map items from CommsUnit (a Task, because network calls can't run on the render thread).
' On failure it says why: no answer, refused (firewall or sharing off), or a wrong PIN.
sub init()
    m.top.functionName = "go"
end sub

sub go()
    port = CreateObject("roMessagePort")
    xfer = CreateObject("roUrlTransfer")
    xfer.SetUrl(m.top.url)
    xfer.SetMessagePort(port)
    xfer.EnableEncodings(true)
    if not xfer.AsyncGetToString() then
        m.top.error = "couldn't start the request"
        return
    end if
    ev = Wait(10000, port)
    if type(ev) <> "roUrlEvent" then
        xfer.AsyncCancel()
        m.top.error = "no answer in 10 seconds (is that computer on, and on this network?)"
        return
    end if
    code = ev.GetResponseCode()
    if code = 200 then
        data = ParseJson(ev.GetString())
        if data = invalid then
            m.top.error = "its answer couldn't be read"
        else
            m.top.result = data
        end if
    else if code = 403 then
        m.top.error = "the PIN doesn't match (install the channel again from CommsUnit)"
    else if code < 0 then
        m.top.error = "can't connect: " + ev.GetFailureReason() + " (check Share the map is on, and Windows Firewall)"
    else
        m.top.error = "it answered " + code.ToStr() + " " + ev.GetFailureReason()
    end if
end sub
