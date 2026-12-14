' Reads the map items from CommsUnit (a Task, because network calls can't run on the render thread).
sub init()
    m.top.functionName = "go"
end sub

sub go()
    xfer = CreateObject("roUrlTransfer")
    xfer.SetUrl(m.top.url)
    xfer.SetMessagePort(CreateObject("roMessagePort"))
    xfer.EnableEncodings(true)
    text = xfer.GetToString()
    if text = invalid or text = "" then
        m.top.error = "CommsUnit didn't answer"
        return
    end if
    data = ParseJson(text)
    if data = invalid then
        m.top.error = "CommsUnit's answer couldn't be read (check the PIN)"
        return
    end if
    m.top.result = data
end sub
