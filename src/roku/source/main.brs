' CommsUnit Map for Roku: a live, view-only picture of the CommsUnit map.
sub Main()
    screen = CreateObject("roSGScreen")
    port = CreateObject("roMessagePort")
    screen.SetMessagePort(port)
    scene = screen.CreateScene("MapScene")
    screen.Show()
    ' Keep the TV awake: the Roku starts its screensaver when no remote button is pressed for a while, so
    ' every 30 seconds tell it the channel is still in use (unless turned off in the * menu).
    apps = CreateObject("roAppManager")
    while true
        msg = Wait(30000, port)
        if msg = invalid then
            if scene.awake = true then apps.UpdateLastKeyPressTime()
        else if type(msg) = "roSGScreenEvent" and msg.IsScreenClosed() then
            return
        end if
    end while
end sub
