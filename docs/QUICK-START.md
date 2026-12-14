# CommsUnit quick start

From download to your first packets on the map in about 15 minutes. When you want the details, the **[user guide](USER-GUIDE.md)** covers everything.

*Imagined by WA7JH · Built by Claude*

## What you need

- A Windows 10 or 11 computer. Nothing else to install: CommsUnit uses the .NET Framework and Microsoft Edge that come with Windows.
- **Dire Wolf for Windows**, from the [Dire Wolf releases](https://github.com/wb2osz/direwolf/releases). CommsUnit runs it for you.
- **To work APRS by radio:** a radio and either
  - a radio with a USB sound card built in (IC-7300, IC-705, FT-991A and similar),
  - a sound card interface (Digirig, SignaLink, AIOC, a CM108 adapter), or
  - a hardware TNC (TinyTrak4, Mobilinkd, a radio's built-in TNC).
- **No radio yet?** CommsUnit still works as a map of APRS traffic from the internet, plus aircraft and ships if you have a feed. No license needed for that.

## 1. Install

1. Download and unzip **Dire Wolf** into a folder you can write to, such as `C:\Radio\direwolf`. Avoid `Program Files`: Windows blocks saving settings there.
2. Download the latest **CommsUnit** zip from [Releases](https://github.com/WA7JH/commsunit/releases).
3. Unzip it into the same folder, next to `direwolf.exe`.
4. Double-click **CommsUnit.exe**. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**. The program isn't code-signed.

## 2. Run first-time setup

The setup guide opens by itself the first time. It asks for:

1. **Your callsign**, with an SSID if you like (for example `WA7JH-10`).
2. **How your radio connects:** a USB cable straight to the radio, a sound card interface, or a hardware TNC. Then pick your radio or TNC from the list. CommsUnit fills in the sound card and push-to-talk settings.
3. **Your location:** type an address, a grid square or coordinates.
4. **A receive test:** listen on your local APRS frequency (144.390 MHz in North America). Packets should appear within a few minutes.
5. **A transmit test:** CommsUnit keys the radio briefly. Check that it transmits, and that it unkeys.

You can run setup again any time from **Configuration > Run first-time setup**.

## 3. Check that it works

- **Station page:** **TNC running** shows green at the top. The receive level meter moves when the radio hears something. Decoded packets scroll by under **Traffic**.
- **Map page:** stations you hear appear with their APRS symbols. Click one for details, its path and its track.
- **Nothing decodes?** Use **Find my sound card** in **Configuration** to make sure CommsUnit is listening to the radio's audio. Then set the radio's volume or the interface's level so the meter sits in the green.
- **Radio won't key?** Use **Test transmit** on the Station page. With a CAT-only cable, set push to talk to **Radio CAT command**.

## 4. Add the internet (optional)

In **Configuration > Connections > Add a connection**:

- **Internet, receive only:** shows APRS traffic around you on the map. No callsign or passcode needed.
- **Internet, send and receive:** also sends your position, objects and messages over the internet. Needs your callsign and its APRS-IS passcode. In the **Internet (APRS-IS)** section, **Generate from my callsign** works out the passcode for your own licensed callsign.

Without internet, CommsUnit keeps working on radio alone and uses the map pieces it has saved.

## 5. Things to try next

| To do this | Go to |
|---|---|
| Send an APRS message | **Messages** |
| Put an object on the map (a road closure, a shelter, an aid station) | **Map > Add object** |
| Draw an area or a line on the map | **Map > Draw** |
| Get an alert when someone enters or leaves a zone | **Map > Geofences** |
| Find an address, even offline | **Map > Address** (first download your county's addresses in **Configuration > Address search**, with a free OpenAddresses key) |
| See aircraft or ships | **Configuration > Add**: Aircraft (ADS-B) or Ships (AIS), from a feeder on your network or a USB SDR |
| Fill in ICS forms (all the FEMA forms, 201 to 225, plus 309) and send them to linked stations, or print an IAP | **Operate > ICS forms** |
| Connected-mode packet to a BBS or node | **Operate > Packet terminal** |
| Link with other CommsUnits, such as an EOC and field stations | **Configuration > Connections > Other CommsUnits** |
| Let other programs use the TNC (YAAC, APRSIS32, Winlink Express) | **Connect apps** |
| Show the map on phones, tablets or a TV on your network, or a Roku TV | **Configuration > Station > Share the map** |
| Run an unattended station that starts with Windows, with a tray icon | **Configuration > Windows service** |

## Linking two stations, in short

1. On both computers: **Configuration > Connections > Other CommsUnits**, tick **Let this station link with other CommsUnits**, give it a name, and **Save**. Allow CommsUnit through the Windows firewall if asked.
2. Stations on the same network show up by themselves. Click **Pair**. The other station shows a 6-digit code; type it on the station that asked.
3. Once paired, they reconnect by themselves whenever both are running. The top bar shows **Connected to:** and the services host, and a **Sign off** chip for when you leave the network.

## Where your settings are

- CommsUnit's settings and data: `%LOCALAPPDATA%\CommsUnit`. Updates don't touch them.
- Dire Wolf's settings: `direwolf.conf` in the Dire Wolf folder. CommsUnit edits it for you.
- **Configuration > Backup and restore** saves both. Backups are also made automatically every day.

## Updating

CommsUnit checks for updates about once a day. When one is ready, an amber **Update** chip appears at the top: click it, read what's new, and **Install now**. CommsUnit restarts in about 15 seconds and your settings carry over. Linked stations get the update from the services host, even without internet. (Before 3.14, download the new zip and unzip it over the old one.) The **What's new** sections in `README - CommsUnit.txt` and on each [release](https://github.com/WA7JH/commsunit/releases) list the changes.
