<img src="images/logo.png" alt="CommsUnit logo" width="96">

# CommsUnit user guide

*CommsUnit was called Dire Wolf Studio before version 2.0.0. If you are updating, it copies your settings from the old `%LOCALAPPDATA%\DireWolfStudio` folder the first time it starts.*

*Imagined by WA7JH · Built by Claude*

CommsUnit is a Windows program that runs the [Dire Wolf](https://github.com/wb2osz/direwolf) software TNC for you. Around it, it adds a station console: a live map with APRS stations, aircraft, ships, weather and lightning; APRS messaging and services; objects; APRS-IS; and the Dire Wolf tools. This guide covers version 3.46. New to CommsUnit? The **[quick start guides](QUICK-START.md)** get you on the air in a few minutes, and cover linking stations, the Control Station, Winlink and EOC staff.

![CommsUnit's map over Puget Sound](map.png)

## Contents

1. [Getting started](#1-getting-started)
2. [A quick tour of the window](#2-a-quick-tour-of-the-window)
3. [Configuration](#3-configuration)
4. [The Station page](#4-the-station-page)
5. [Messages](#5-messages)
6. [The map](#6-the-map)
7. [APRS stations and objects on the map](#7-aprs-stations-and-objects-on-the-map)
8. [Aircraft](#8-aircraft)
9. [Ships, ferries, buoys and lights](#9-ships-ferries-buoys-and-lights)
10. [Weather and lightning](#10-weather-and-lightning)
11. [SDR receivers on this computer](#11-sdr-receivers-on-this-computer)
12. [APRS-IS (internet)](#12-aprs-is-internet)
13. [The Network page and working offline](#13-the-network-page-and-working-offline)
14. [Demo Mode](#14-demo-mode)
15. [Packet terminal, forms and reference documents](#15-packet-terminal-forms-and-reference-documents)
16. [The other tools](#16-the-other-tools)
17. [Troubleshooting](#17-troubleshooting)
18. [Where CommsUnit keeps its files](#18-where-studio-keeps-its-files)
19. [Credits and licenses](#19-credits-and-licenses)

---

## Go-kit

A **go-kit** is one folder, on a USB drive or anywhere you choose, with CommsUnit and everything it needs (3.44). Under **Configuration › Station › Go-kit**, choose where it goes (**Browse**), then **Build the kit**. Later, **Update the kit** fetches only what's newer. The list shows each piece, its version and when it was fetched, and **Show** opens it in File Explorer.

- **CommsUnit** with **Dire Wolf**, in the kit's CommsUnit folder, marked portable: CommsUnit started from there keeps its settings, Winlink mail and map tiles in the kit (CommsUnit\data), not on the PC. Plug the drive into another Windows PC and run CommsUnit.exe: it's your station.
- **Your station:** the first build copies this PC's settings, connections, Winlink mail and Pat, and every map tile you've viewed. After that the kit keeps its own station; rebuilding never overwrites it, and this PC's station isn't changed.
- **Pat** (Winlink's engine). If Windows Security removes it (a false positive), the list says so.
- **VARA FM and VARA HF installers**, from Winlink's download site. Run them on each PC. The kit itself doesn't carry the registration; a Go Mobile file does, locked with your password.
- **Drivers:** the Silicon Labs CP210x driver (the Digirig, IC-7300, TS-590, FT-991A and most radio cables). The FTDI, Kenwood, Icom and Yaesu drivers have to come from their makers' sites: **Other drivers.txt** in the Drivers folder has each page.
- **The newest CommsUnit release**, in the Updates folder: unzip it into a Dire Wolf folder to install CommsUnit on a PC. A CommsUnit that can't reach the internet updates from the kit.

**Go Mobile (3.46):** **Go Mobile…** makes one password-protected file with this whole station: settings, Dire Wolf configuration, Winlink mail and folders, objects and drawings, the Winlink password and your VARA registration. It's saved in the kit's **Go Mobile** folder (or in Downloads if there's no kit). On the other PC, **Import a Go Mobile file…** (or **Restore from a file** under Backup and restore) asks for the password and puts it all back, the VARA registration included where VARA is installed. The password is the only way in: if it's forgotten, the file can't be opened.

A Go Mobile file has no installers in it, so **Go Mobile…** also offers to build or update the Go-kit in the same step (3.49). It's ticked when you've chosen where the kit goes; if you haven't, tick it and choose the folder there. CommsUnit updates the kit first, then saves the file in it. If something can't be downloaded, or the drive isn't plugged in, it says so and still makes the Go Mobile file.

The Go-kit section rolls up like the others; click its title to open it.

**Maps without internet:** the kit carries every part of the map that's been viewed, so view the area you'll need (zoomed in as far as you'll need it) before building the kit, or from the kit itself. OpenStreetMap doesn't allow downloading whole areas in advance, so CommsUnit doesn't. For a whole area in one go, use a [map pack](#map-packs-a-whole-area-without-internet); the kit takes a copy of it along (3.52). A pack over 4 GB needs a drive formatted as exFAT or NTFS.

## Night mode

For operating in the dark (a darkened EOC, a vehicle, a field station at night), **night mode** turns the whole window dim red on black (3.43): text, buttons, the map, its icons and pictures. Small text is brighter on a blacker background since 3.60, so it's easier to read. Dim red light barely disturbs eyes that have adjusted to the dark, the way ship bridges and astronomers use it. Click the **☾** button at the top of the window, or press **Ctrl+Shift+N**, to switch it on or off. Under **Station › App behavior**, **Night mode at sunset** turns it on at sunset and off at sunrise, at the station's position; switching it by hand turns that off. The choice is remembered on this computer. The shared map and the Roku stay in their normal colors.

## Saving changes

Every **Save** button works the same way (3.42). It stays muted until you change something near it, then turns bright purple (3.63), with **⚠ Unsaved changes** beside it. Click it, and the button reads **Saved ✓** for a moment, or **Not saved** if the change didn't go through. When something stops a save, such as an object with no name, the button turns **orange** with the reason beside it (3.82). Fix it, and it turns purple again. If you leave a page with unsaved changes, CommsUnit asks first. Switches that take effect at once, like the map's checkboxes, have no Save button. **Download** buttons save a copy to a file (a table as CSV, a terminal session as text).

## 1. Getting started

### What you need

- Windows 10 or 11. CommsUnit uses the .NET Framework and Microsoft Edge that come with Windows, so there's nothing else to install.
- Dire Wolf for Windows, from the [Dire Wolf releases](https://github.com/wb2osz/direwolf/releases). CommsUnit doesn't include it.
- For radio: a radio and an interface, such as a Digirig, a SignaLink, a radio with a built-in USB sound card, or a CM108 USB adapter.

### Installing

1. Download the latest zip from the project's **[Releases](https://github.com/WA7JH/commsunit/releases)** page.
2. Unzip it into your Dire Wolf folder, next to `direwolf.exe`. Use a folder you can write to, such as `Documents` or `C:\Radio`. Avoid `Program Files`, because Windows blocks saving the configuration there.
3. Double-click `CommsUnit.exe`.
4. The first time, Windows SmartScreen may say "Windows protected your PC", because the program isn't code-signed. Click **More info**, then **Run anyway**.

### First-time setup

If your configuration still has the placeholder callsign `N0CALL`, a short setup guide opens. It starts by asking **what the station is for** (3.60): **APRS by radio, Winlink email, Map display, Emergency net**, or any mix of them. Then it asks only what those need. A map display, for example, needs no radio and no callsign. The steps are:

- your callsign,
- how your radio connects: a USB cable straight to the radio (an IC-7300, IC-705, FT-991A and similar, which have their own sound card), a sound card interface (Digirig, SignaLink, AIOC), or a hardware TNC (TinyTrak4, Mobilinkd, a Kenwood's built-in TNC). Then only the matching radios, or the TNC's COM port and baud rate, are asked for,
- your location,
- a receive test and a transmit test,
- a list of what's left for the things you picked, with a button for each.

You can run it again any time from **Configuration**. Your choice also decides which sections Configuration shows; see [Configuration](#3-configuration).

### Updating

From 3.14, CommsUnit updates itself:

- **Checks automatically** every hour (3.29) against the project's GitHub releases. When a newer version is ready, an amber **Update** chip appears in the top bar (and a note on the tray icon when it's running as a service). Click it to read what's new and **Install now**.
- **Installing** puts the new version in place and restarts CommsUnit, which takes about 15 seconds. APRS stops while it does, and open windows reconnect by themselves. As a service, Windows starts the service again; nothing to do in Services.
- **Linked stations** get the update from the services host over the links, so a field station without internet can update too.
- **Configuration > This computer > Updates** has **Check now**, **Go back to the previous version** (the one before the last update is kept), **Make a desktop shortcut**, and two settings: check automatically (on), and install automatically (off, so an update never happens mid-net unless you choose that).
- Shortcuts to CommsUnit on the desktop, in the Start menu and on the taskbar keep working after an update: CommsUnit points any that Windows moved to the old program back at the new one.
- **Pin to the taskbar:** right-click CommsUnit's window on the taskbar and choose **Pin to taskbar**. The pin starts CommsUnit with its own icon, and the open window shares that button.

By hand, or for versions before 3.14: download the new zip and unzip it over the old one. If CommsUnit runs as a Windows service, stop the service in Windows **Services** first, then start it again afterward. Your settings live in `%LOCALAPPDATA%\CommsUnit`, so an update doesn't touch them. The **What's new** sections at the end of `README - CommsUnit.txt` list the changes in each version.

---

## 2. A quick tour of the window

The left side bar has your pages at the top and the rest under **More** (3.60). To choose yours, open **More** and click the star next to a page: a filled star keeps it at the top, an empty one leaves it under More. A page you open from More stays in view while you're on it, and a dot on More means something is waiting on a page inside it.

**Your own order (3.68):** drag a page up or down in the menu. Drag it out of More to keep it at the top, or into More to put it away. With the keyboard, move to the page with Tab and press **Alt** and the up or down arrow. **Put them back in order**, at the bottom of the menu while More is open, brings back the usual order. The order is kept for this window's computer.

| Page | What it's for |
|---|---|
| **Station** | Start and stop APRS, see traffic, the receive level meter and Dire Wolf's console. |
| **Messages** | APRS messages as conversations, APRS services and groups. |
| **Map** | Everything heard: APRS stations and objects, aircraft, ships, buoys, weather and lightning. |
| **Weather station** | Your weather station's readings and graphs, and APRS weather reports. |
| **Heard stations** | Every station decoded, with distance and direction from you. |
| **Send** | Send a message, status, position or raw packet. |
| **KISS terminal** | Talk to any KISS TNC over TCP or a COM port (kissutil), and a serial terminal for a TNC's own command mode. |
| **Connect apps** | The host and port settings for APRSIS32, YAAC, PinPoint, Winlink Express, Xastir, UI-View32, Outpost and others. |
| **Configuration** | Your station, radio, APRS, internet, and aircraft and ship settings. |
| **Tools** | Decode packets, Test signals, Touch tone, Coordinates, Track export, Command line, Demo Mode, Network and Documentation. |

Across the top of the window:

- **The page title,** and under the logo a **version line** showing CommsUnit's version and the Dire Wolf version in your folder. Click the version line for About.
- **The clock (3.62):** local time, with UTC under it. Click it for its menu: **Add a clock** puts up to three more time zones next to it, such as Eastern to work with the east coast. Give a clock your own name (such as FEMA), move it, or remove it. When it's already another day there, the day shows too. The menu also turns UTC and the seconds (3.91.0) on or off and picks 24- or 12-hour time. It sits in the middle of the top bar. In full screen, where that bar is hidden, the same clock shows at the top of the map, and it opens the same menu (3.63). The shared map shows it too, with your extra clocks.
- **A transmit indicator,** which lights while the radio is keyed.
- **Personal use** or **Incident:** how CommsUnit is set up now. Click it to change over. Beside it: who is signed in, and ☾ for night mode.
- **The status button (3.91.0):** **All OK** when every part of the station works. When something doesn't, it turns amber with the problem's name, such as **APRS is stopped**, or how many there are. Click it for the list, problems first, each with a button that fixes it: start APRS, try the internet again, reconnect a feed, fix a wrong clock. The list also has **Work offline**, and, while linked to other CommsUnits, the services host, **Sign off** and the Control Station. It replaces the Local, Online, Service, TNC and host chips.
  - A feed that's only quiet, such as aircraft in the middle of the night, isn't counted as a problem.
  - In an incident, and while this station is the Control Station, the Control Station button stays in the bar.
- **A red emergency banner,** shown whenever an aircraft is squawking an emergency (see [Emergencies](#emergencies)).

Clicking a callsign almost anywhere opens it on the map.

**Small deletions can be undone (3.60).** Deleting a conversation or a geofence happens at once, with an **Undo** button for 8 seconds. Bigger ones still ask first.

---

### Personal use and Incident (3.78)

The switch at the top right says what CommsUnit is being used for. It's the same program, with the same radios, links and messages.

- **Personal use** is your own station. It never asks who you are and works under the station's callsign. You can still sign in.
- **Incident** asks who's here, and that's all you need to start. If CommsUnit most likely knows you, because you're signed in or it's your station's callsign, it asks **Is this you?** and one click signs you in. Otherwise you sign in as usual. When you know the incident's name and operational period, click **Add its name and period** on the bar under the top, or join a linked CommsUnit that has them. They go on every new form, and on drafts you wrote before it had a name. The bar also shows who is on duty. Tick **Always start this computer in Incident** for a computer that lives at an EOC.
- **Pages:** each one keeps its own pages at the top of the side menu. The rest are under **More**, and the stars change them.
- **Linked CommsUnits** are asked if they want to join. Those that join follow the operational period when somebody starts the next one.
- **Going back to Personal use** offers to package the incident's forms and sign out. Nothing is deleted, and other stations stay in the incident until they switch.

### Changing operators (3.78)

When your shift is over, click **Change operator** on the incident bar, or click your name at the top right and pick it there.

1. **You hand over.** You see what isn't finished, and you can leave a note. A form you were filling in is saved as a draft.
2. **They sign in** with their own name and call. The work stays on the computer.
3. **They carry on.** They see your note, the open work, and anything they can't do, such as approving messages as Support.

If nobody is there yet, **Sign out and leave the note** keeps it for whoever signs in next. If someone leaves without doing this, CommsUnit asks **Still you?** once when the operational period ends. SHARES closes when the operator changes.

### A club call and the control operator (3.78)

Use the club's call as the station's callsign, and let everyone sign in with their own. **Who is on duty** shows three things:

- **Station call:** whose station it is. A club call has no license class.
- **At the keyboard:** who is typing.
- **Control operator:** who is responsible. Their class decides what may be sent (47 CFR 97.105). It's the person at the keyboard, unless someone with a higher class takes it: they have to be here, watching, and able to stop the transmitter. Take them off duty when they leave. After a restart they have to say so again.

With Support at the keyboard, a control operator can approve and send their messages at the same computer.

**What to say on the air:** when the control operator's class is higher than the station licensee's, their call is added after the station's, like W7CLB/WA7JH (47 CFR 97.119(e)). For a club, CommsUnit compares with the trustee's class, which you pick once. The rule doesn't mention clubs, so check with your trustee or ARRL. On APRS a status packet says it, every 10 minutes while the station is sending. Winlink by radio says it too (3.90.0): inside a VARA or ARDOP session near the start, about every 10 minutes between messages and at the end, and by packet in an ID packet before and after the call. Every other session goes out as before, with the station's call alone. A session through another station's shared radio doesn't carry it.

**The operators log** keeps the role, the station's call, the control operator, and how each radio session ended. After **TX anyway** you can add why it was needed. The first entry stays as it was written.

### Who's at the keyboard (3.77)

Click **Sign in** at the top. There's no password: people sign in on their honor, and the operators log keeps who was here. If nobody signs in, CommsUnit works under the station's own callsign, as before.

- **Radio operator (RADO):** type your amateur callsign. Your name and license class are filled in from the FCC list on this computer, or looked up online. If your callsign isn't found, pick your class; the log says you gave it, and CommsUnit checks it when the list is updated. Without a callsign, ham connections are off while you're signed in.
- **Support:** you write messages and forms, and a radio operator checks and sends them. You can also add objects to the map, and a licensed station sends them. You can't transmit. Beacons, digipeating and other things that run by themselves keep going under the station's license.
- **The FCC license list** lets this work without internet. Get it ahead of time from the sign-in window or the Network page. It's a large download.
- **Outside your license class**, a red window stops a Winlink radio session before it starts: **Don't TX** leaves the mail in the Outbox, **Hold for higher class** keeps it for someone whose license covers the frequency, and **TX anyway** sends it and logs it. A red line stays at the top while it transmits. Outside the amateur bands there's no TX anyway. CommsUnit goes by the class only (47 CFR 97.301, US callsigns). It doesn't check which modes a band allows.
- **Held messages:** when someone with that class signs in at a linked CommsUnit, they see how many are waiting and can become the Control Station. The messages go to them to check and send. If you change operators at the same computer, they're under **Winlink > Waiting for review**.

### The message check (3.77)

Before a message or form goes to Winlink or SHARES, CommsUnit looks for things that may not belong on the air: a name with a medical condition, a birth date, a Social Security or record number, business, profanity, and text that looks encoded. Change it, or say why it should go as it is. Whoever reviews it sees the same list, with your reason, and can approve it, send it back with a note, or use **Life safety: send now**. It works from word lists on this computer, so it can miss things and flag things that are fine. It never says a message is allowed: you decide.

## 3. Configuration

**Configuration** opens on **Basics**: your callsign, its APRS SSID and where you are. Everything else is optional. The menu on the left has the rest (3.91.0):

| Section | What's in it |
|---|---|
| **Basics** | Your callsign, the SSID this station uses on APRS, and your position. |
| **Radios and feeds** | Your radios, APRS-IS, aircraft, ships, drones, GPS, SDR receivers, and ports for other programs. |
| **Other CommsUnits** | Linked stations. It's in the menu once you've added one with **Add a connection**. |
| **APRS and Winlink** | The position beacon, digipeater, internet gateway, answering queries, tactical names, and your Winlink account. |
| **Tags and names** | Your own names and marks for what's on the map. |
| **This computer** | Updates, App behavior, Windows service, Share the map, backups, go-kit, map pack, address search and first-time setup. |
| **Advanced** | For people who know Dire Wolf: the TNC, sound card, push to talk, modem speed, the Dire Wolf folder and `direwolf.conf` itself. |

- **Each setting is in one place, in a row** with its name, how it's set now, and a button. **Change** opens it, **Close** puts it away. What you don't use waits under **Show more settings** at the bottom.
- **The callsign and its SSID are two boxes.** Type them together, as in `W7ABC-9`, and the number moves to its own box. The line below says what you are on APRS, and what that number is usually for.
- **The APRS radio's card** says what it sends by itself: the position beacon, digipeater and internet gateway, each with a button to its setting.
- **APRS radio, step by step:** for a new station, CommsUnit first asks how the APRS radio connects, by a **sound card interface** (Dire Wolf) or a **serial KISS TNC**, and then shows only the settings that choice needs.
- **Internet (APRS-IS)** is a connection: receive only or send and receive, added under Connections, with its own card there. See [APRS-IS](#12-aprs-is-internet). **Answering queries** is under APRS.
- **A new station starts empty:** with nothing set up, Connections shows only **Add a connection**. The APRS radio sections (TNC, radio, sound card, push to talk) appear once you add an APRS radio.
- **Where settings are kept (3.11):** radio settings are saved to Dire Wolf's `direwolf.conf`; everything else is CommsUnit's own. Each section says which, under its title. **Advanced > direwolf.conf > Edit the file itself** shows Dire Wolf's file, with CommsUnit's few label lines. See [Where CommsUnit keeps its files](#18-where-studio-keeps-its-files).
- **Find any setting:** type a word such as "beacon" or "passcode" to see every setting that matches, from every section. Enter opens the first one.
- If you leave a section with unsaved changes, CommsUnit asks first.

### Connections: your radios

**Configuration > Radios and feeds** lists every connection CommsUnit uses (3.32). A **connection** is a radio, how it connects to this computer, and what it's for:

- **How it connects (the interface):** a **Radio sound modem** (Digirig, SignaLink, DRA-50), **Direct to the radio** (the radio's own USB sound card and CAT, like an IC-7300), or a **TNC** (TinyTrak, Kantronics, Mobilinkd, a radio's KISS mode, over USB, serial or Bluetooth). Bluetooth LE-only devices don't get a COM port, so they can't be used.
- **What it's for (its functions):** a transmitting radio carries **APRS**, **Winlink** or **Packet** (the packet terminal, BBSes and nodes). An SDR on this computer is a receive-only radio for **ADS-B** and **AIS**.
- **The rule of thumb:** a radio attached to this computer is a *radio connection*. Data that arrives over a network (APRS-IS, aircraft and ship feeds, linked CommsUnits, the weather station) is a *feed or link*, listed separately under **Feeds and links**.

The page has two parts:

- **Radio connections:** one card each, with its name, its functions as chips, how it connects, the radio, sound card, push to talk and frequency, and what it's doing. Each card rolls up to one line with its name, radio, frequency, status and functions (3.46.2); click the line to open it, and again to roll it up. A connection with a problem opens by itself. With more than one function on the page, the chips above the cards (**All**, **APRS**, **Winlink**, **Packet**, **ADS-B**, **AIS**) show only the connections for one function.
- **Feeds and links:** APRS-IS, aircraft and ship feeds from the network, the weather station, and other CommsUnits. **Change** on each opens its settings.

Rules that keep things simple:

- **Every connection has a name you choose,** like "Shack 2m" or "EOC HF". CommsUnit shows it everywhere: on its card, in Winlink's **Send/receive by**, the packet terminal, the **APRS is paused** status, the log, and to linked stations. No two connections can have the same name.
- **One device, one connection.** A sound card or COM port belongs to one connection. CommsUnit says which connection already has it.
- **Sharing a radio:** a connection can have more than one function only when CommsUnit can tune the radio (CAT push to talk: Icom, Kenwood, Yaesu or AnyTone AT-D578). Its card then shows **Shared radio**. One function is the home function and the radio sits on the home frequency; when Winlink borrows the radio, CommsUnit tunes it to the gateway, then back to the home frequency. A radio CommsUnit can't tune, and any TNC connection, has one function.
- **Kept from before 3.32:** a connection that did Winlink and Packet on one frequency before 3.32 keeps both, and its card says so. If you change its functions, the rule applies.

**APRS** runs on one connection at a time; its card has the **APRS** chip and the same **Radio**, **Interface** and **Functions** lines as the others. **Remove** (3.76.0) stops APRS and takes the radio off the list; APRS-IS, Winlink over the internet and your callsign, beacon and digipeater settings stay. **Change** opens the same guided editor (3.40): radio, interface, Find it, Test, name and save. It starts from what's already set up, so nothing has to be done again, and saving writes the sound card and push to talk into direwolf.conf (keeping the previous version as .bak), or the KISS TNC settings, and restarts APRS if it's running. Moving between Dire Wolf and a KISS TNC is just picking another interface. **Calibrate transmit level** opens the steady tone for setting the radio's deviation. **Settings by hand** shows the detailed sections (TNC, radio and interface, USB sound adapters, sound card, push to talk) for anything the editor doesn't cover, such as a CM108 GPIO pin number or a typed PTT line; **Hide settings by hand** puts them away again. **Rename** gives it a name. Beacon, answering queries, tactical names, the digipeater and the IGate stay under **APRS**.

To move APRS to another sound card connection, click **Use for APRS** on that connection's card: it becomes the APRS connection, and the old APRS setup becomes a data connection (push to talk has to be RTS, DTR, CAT or none to move). If CommsUnit can tune the APRS radio, its card has a **Shared radio** box: **Winlink packet borrows it** and **Winlink VARA FM borrows it** (see Winlink on the APRS radio).

The APRS editor also offers interfaces only APRS can use, because Dire Wolf keys them itself: the **AIOC**, a **DRA** board, and other **USB sound adapters with a PTT pin**, plus the **Yaesu SCU-17**. Push to talk on those is tested after saving, with Calibrate transmit level or a beacon.

**Add a connection** lists radios on this computer (APRS; Winlink or Packet; SDR receiver) and feeds or links (APRS-IS, aircraft and ship feeds, another CommsUnit, the weather station). A Winlink or Packet connection is guided, in six steps (3.39):

1. **Function:** **Winlink** and/or **Packet**. Both only for a radio CommsUnit can tune.
2. **Radio:** pick yours from the list (search by name or model number). Each one shows whether it has a built-in TNC, a USB sound card and CAT, and whether CommsUnit can tune it. **Other radio**, **Other handheld** and **Other mobile** cover the rest.
3. **Interface:** only the ways that radio can connect, with the recommended one marked, and **Can tune** on the ones that let CommsUnit tune the radio. Picking one shows what to set on the radio and the interface, with menu numbers where they're known.
4. **Find it:** CommsUnit looks in Windows for the devices that go with that radio and interface, and fills them in. A Digirig's COM port is paired with its own sound card, and a radio's USB COM port with the radio's sound card, because they're in the same box, so two Digirigs or a Digirig and a radio don't get mixed up. Bluetooth radios and the Mobilinkd TNC4 are found by their names. Over USB, Windows may call the TNC4 only "USB Serial Device"; if there's one free port like that, CommsUnit picks it and asks you to check it (3.64). Devices another connection already has are left out. **Look again** after plugging something in or pairing it; **Change by hand** sets the push to talk method, CAT commands, CI-V address and CAT speed yourself.
5. **Test** (optional): **Receive audio** listens to the sound card for 3 seconds, and turns the Windows recording level down if it's too loud (3.64); **Read the frequency** asks the radio over CAT; **Push to talk** keys the radio for one second (tick the box first: it transmits), then asks whether it did; **Transmit tone** (3.46.3) plays a steady tone to set the transmit level (see below); **TNC port** opens the TNC's COM port and listens for packets for 10 seconds. When you change a connection, it pauses for each test and starts again after.
6. **Name and save:** a name is suggested (like *D578 Winlink*). Tick how Winlink goes out (packet, VARA FM, VARA HF: only the ones the radio's bands allow), the packet speed, the **TX delay** and **TX tail** for packet (3.46.3), and for a shared radio the home function and frequency. The one-time VARA setup is here too.

**RX and TX (3.64):** each connection shows a green **RX** when it can receive, and a red **TX** beside it when it can transmit too. A radio needs a valid callsign and push to talk; APRS-IS needs a valid callsign and its passcode. Aircraft, ships, drones and weather only receive. TX turns solid red while that connection is transmitting. If a chip is missing, open the connection: it says why. A connection that's stopped, unplugged or not working shows neither.

**Unplugged (3.64):** when a Digirig, radio or TNC is unplugged, its connection says so, and starts again by itself when it's plugged back in. If Windows gives it another COM port, press **Change** and pick the new one; CommsUnit won't switch by itself, since that port keys a transmitter.

**New devices (3.68.1):** plug something in while CommsUnit runs, and **Connections** shows it with a button to set it up. Lists of COM ports and sound cards that are already on screen are filled again, and keep what you picked. On other pages a short notice says what was plugged in. **Dismiss** puts it away until it's plugged in again. SDRs aren't included: use **SDR receivers**.

Click a connection to open or roll it up, feeds and links too. Connection cards show three labeled lines: **Radio**, **Interface** (with its sound card and ports) and **Functions**. The radios and interfaces CommsUnit knows, and which have been tried on real hardware, are listed in [Supported hardware](SUPPORTED-HARDWARE.md).

The packet terminal's **Connection** list shows each radio by its connection name, Packet connections first. With more than one, the button names the radio it will use, such as **Connect on UV-PRO-Packet** (3.46.2).

- **Packet** on a connection runs in that connection's own copy of Dire Wolf (3.33), which CommsUnit writes the settings for, starts, and starts again if it stops. Changing one connection restarts only its own Dire Wolf, and there's no longer a limit of two packet radios besides APRS. If its sound card isn't plugged in, only that connection waits; APRS isn't affected. (Before 3.33 data radios were channels in direwolf.conf; the first save on the Connections page takes that section out of the file.)
- **VARA** is EA5HVK's modem, installed separately. Since 3.33 CommsUnit makes each connection its own copy of VARA from the one you installed, in CommsUnit's own folder, with its own ports (28200 and up since 3.46.3, because VARA can't keep a port above 32767) and the connection's sound card. The copy's settings start from yours, so your registration and callsign carry over (on this computer; CommsUnit never reads them out or sends them anywhere), and VARA's own push to talk is turned off: CommsUnit keys the radio when VARA asks. VARA HF and VARA FM both default to the same ports, so every copy gets its own command, data, KISS and (VARA FM) scan ports. **Use a copy I made myself** in the editor still takes a copy you made by hand, with its port, set up in its own window as before. CommsUnit opens VARA, minimized, for a Winlink session or a call, and closes it after (3.47.1). For VARA FM, choose **FM System** (NARROW or WIDE) in **Name and save** too (3.56); a copy you made yourself keeps its own. To let other stations call you by VARA, open the connection with **Change**, go to **Name and save**, and tick **Keep VARA running so other stations can call me**.
- **Ports for other programs** (3.33): one connection at a time shares the standard ports (AGWPE 8000, KISS 8001), for programs like YAAC or Winlink Express (**How to use another program with CommsUnit's radio**, there, says what to choose in the other program): the APRS connection unless you pick another, or none. CommsUnit's own links use private ports, under **Advanced: CommsUnit's own ports** (3.46.3): Dire Wolf links from 47100 and VARA copies from 28200. Leave those alone unless another program uses one. The ports of the VARA you installed (8300, 8301) are never used by CommsUnit's copies.
- **Transmit tone** (3.46.3): on a connection's card, or on the editor's **Test** step. It keys the radio and plays a steady 1500 Hz tone for up to 10 seconds, so you can check power, SWR and ALC and set the level. Put the radio on a clear frequency, into an antenna or dummy load, and tick the box first. The **Transmit level** slider works while the tone plays; it's the sound card's level in Windows, which is what packet transmits through. VARA has its own **Drive Level** in its settings, on top of it. On Icom radios the power, SWR and ALC show in CommsUnit, and the tone stops by itself if SWR reaches 3. On other radios, watch the radio's own meter. Aim for little or no ALC.
- **The radio's data mode** (3.46.3): on Icom radios with CAT, CommsUnit notes the radio's mode, filter and frequency before a Winlink session or a transmit test, sets USB-D (VARA HF, ARDOP, 300 baud packet) or FM-D (VARA FM, 1200 and 9600 baud), and puts everything back after, also after **Stop** or a failure. If the radio doesn't go to the data mode, nothing is transmitted. On other radios, set the data mode yourself.
- **Antenna tuning** (3.93.0): for Icom radios with CAT that do Winlink. In the editor's last step, under **Antenna**, pick how the antenna is tuned: the radio's own tuner, an Icom tuner on its tuner socket, another automatic tuner, by hand, or no tuner (only the SWR is checked). It's **No tuning needed** until you change it, and then nothing below applies. Try it into a dummy load first.
  - **Before a call** by Winlink or SHARES, CommsUnit looks at the radio. If it's on the same frequency and mode, with the tuner on, as after the last good tune, the antenna isn't tuned again. Otherwise CommsUnit listens, tunes, and sends a low-power tone of a second or two to check the SWR. Under 3 to 1, the call goes out.
  - **NO MATCH! CHECK ANTENNA** means the SWR was 3 to 1 or more, or the radio didn't say. Nothing else is sent and the radio stays in receive. Check the antenna, then press **Try again**. Until somebody does, or makes a call, CommsUnit doesn't call by itself on that radio.
  - **The start of the call is watched too.** If the SWR goes to 3 to 1 or more, the call stops. This catches what CommsUnit can't see, such as a different antenna or an external tuner somebody turned.
  - **By hand:** CommsUnit puts the radio on the frequency and waits. **Transmit low power** keys it for up to 30 seconds while you tune, and shows the SWR. Then press **It's tuned**. Calls that start by themselves don't go out until somebody has tuned.
  - **Stop** works at every step.
  - **The radio stays** on the last frequency it was used on. It goes back to how it was when you quit CommsUnit, remove the connection or pick **No tuning needed**, unless something else has used it since. A radio that also does APRS or packet still goes back to its own frequency after each call.
  - Above 60 MHz nothing is tuned.
- **Where the radio can transmit** (3.93.0): under **Antenna**, **Check** asks an Icom radio, without transmitting. CommsUnit then refuses a Winlink or SHARES call outside that. **Read the frequency** in the quick tests asks it too.
- **TX delay and TX tail** (3.46.3): per radio, in the editor's last step. TX delay is the time the radio gets to start transmitting before the packet begins (300 ms unless you change it); TX tail is how long it keeps transmitting after. APRS and Winlink packet on one radio share one pair. VARA has its own.
- **Folders** (3.35): at the end of the folder list, **+ New folder** makes a folder, and **⋯** changes or deletes one (a folder has to be empty to delete it). Open a message and use **Move to folder ▾** to file it; the menu also makes a new folder, and lists **Inbox** to take a message out again. After a move, **Undo** puts it back. **Share with: Every linked CommsUnit** copies the folder's messages to linked stations over the link, never by radio, and a station that was off catches up when it reconnects. Everyone can add messages to a shared folder; only the station that filed a message can take it out, so two operators can't undo each other's work during an incident. Messages waiting to go out can't be filed. Messages over 512 KB stay on this station.
- **Sharing the radio with WSJT-X and others (3.84):** CommsUnit opens an Icom, Kenwood or Yaesu radio's COM port only for a call or a test, and lets go of it after. In between, open WSJT-X from its own icon, with its own settings; CommsUnit doesn't touch them. If another program has the radio when you call, CommsUnit says which one when it can tell, and the call starts by itself once the radio is free. **Close WSJT-X and call** closes it for you; if it's transmitting, let it finish first. If WSJT-X asks something or can't be closed from here, close it yourself. Scheduled calls wait too, and are tried again each minute. A radio used for APRS or packet, or one that keeps VARA running to answer calls, stays with CommsUnit.
- **Stop** (3.46.2): while a Winlink session runs, the green button turns into a red **Stop**. It ends the session at once: the link signs off, the radio goes back to its home frequency and APRS transmitting comes back on. Mail that didn't go out stays in the outbox, and CommsUnit doesn't retry by itself until its next regular check.
- **The session** (3.34, 3.46.3): click **This session** or **Last session** under the button on the Winlink page. At the top are the steps (tune the radio, connect, exchange mail, put the radio back) and how far it got; below is the log, starting with a 4-second channel check on that session's own radio. **Show every packet** adds what was sent and heard on the channel, and **Copy details** copies the whole log. If a session fails, this is the first place to look: with **Show every packet** on, no **Heard** lines from the gateway means it didn't answer, or its answers weren't decoded. For VARA (3.47.1) the log ends with how many times it transmitted, the longest transmission, the gateway's signal and the speed, and **Show every packet** lists each transmission.
- **A gateway that goes quiet** (3.46.3): if a packet gateway answers and then nothing is heard from it for 2 minutes, CommsUnit ends the call, puts the radio back and turns APRS on again. Unsent mail stays in the Outbox.
- **Repeater shift check** (3.34): on Icom radios, CommsUnit reads the shift after tuning for Winlink. If DUP+ or DUP- is on, it stops before transmitting, because the radio would transmit off the gateway's frequency. Other radios don't report it: keep the VFO on simplex.
- **Port lists** (3.34) show Bluetooth ports by the radio's name, and leave out incoming Bluetooth ports and ports from old pairings or unplugged adapters.
- **Problem report (3.60):** **Copy a problem report**, in the same place and on every problem card, puts together versions, what's connected, what went wrong (including small things CommsUnit worked around by itself) and the end of the log. Look it over, then copy or save it. Passwords, passcodes, keys and PINs are left out, and positions are rounded.
- **CommsUnit's log** (3.33.1): **Station › Show CommsUnit's log** shows the end of CommsUnit's own log, newest at the bottom, with a box to show only lines with a word (for example COM8, Winlink or CAT), and buttons to copy it or open the file.
- **Windows Security and Pat:** Windows Security sometimes quarantines pat.exe, a false positive. CommsUnit then says so plainly. Open **Windows Security › Virus & threat protection › Protection history**, find pat.exe and choose **Allow on device**. If it happens again, add an exclusion for the folder %LOCALAPPDATA%\CommsUnit\winlink\pat.
- **TNC connections for Winlink or Packet** (3.37): a KISS TNC (Mobilinkd, a TH-D75 or UV-PRO in KISS mode, a TNC-Pi…) can be its own connection, without APRS. **Add a connection › Winlink or Packet**, pick the radio, then its built-in TNC or the Mobilinkd as the interface: pick its COM port (for Bluetooth, the radio's or TNC's outgoing Bluetooth port) and serial speed. CommsUnit does the connected packet itself and offers it to Winlink and the packet terminal on a private port; several TNCs can run at once. A TNC connection carries one function, Winlink or Packet, by packet only (no VARA), except a TH-D74/D75 with a **tuning port** (3.39): the radio's other link, Bluetooth or USB, which CommsUnit uses to tune it, so it can share it between Winlink and Packet. The card shows whether the TNC is connected; if it's unplugged, CommsUnit keeps trying.
- **Kenwood TH-D74/D75 as a TNC** (3.33, tested on a TH-D75 in 3.33.1): KISS runs on one of the radio's connections and CommsUnit tunes it over the other. The radio takes tuning commands on the second connection while it stays in KISS mode. Set it up like this, for example with KISS over the USB cable and tuning over Bluetooth:
  1. **Menu 983** (KISS interface): **USB**. It has to match the KISS port you pick in CommsUnit; **Find it** shows which one to set (3.46.2).
  2. **Menu 930** (Bluetooth): **On**. Pair it with the computer: **Menu 934** (Pairing Mode) on the radio, and **Settings › Bluetooth & devices › Add device** in Windows. Windows shows it as "Paired" until a program opens its port; that's normal.
  3. Find the COM ports: the USB cable's in **Device Manager › Ports (COM & LPT)**, the Bluetooth one as the radio's **Outgoing** port in Windows' **More Bluetooth settings › COM Ports**.
  4. **Menu 505** (Data Speed): **1200** for packet gateways. **Menu 506** (Data Band): **A**. In KISS mode these are the only APRS menu settings that apply.
  5. Put **band A** in **VFO mode**, not a memory channel.
  6. Turn on KISS: press **[F] [5]** twice (the first press is APRS, the second KISS). The display shows **KISS12** (1200 baud); **KISS96** means Menu 505 is on 9600.
  7. In CommsUnit, **Configuration › Connections › TNC**: **Hardware TNC (KISS)**, the USB port as the **COM port**, the Bluetooth port as the **Tuning port (Kenwood TH-D74/D75)**, then **Save**. On the APRS card, tick **Winlink packet borrows it**.

  A Bluetooth link can miss the first command after a quiet spell, so CommsUnit wakes the radio first and tries each command up to three times (3.33.1).

  Either way round works: KISS over Bluetooth with tuning over USB needs 3.46.2 or later. Before that, tuning over USB failed with "The semaphore timeout period has expired".
- A data radio's card shows what it's doing: VARA opens when needed, listening, in a session (with whom, for how long, speed and signal-to-noise), or not answering because the other mode is busy. **Call a station** starts a VARA session from the card, to test a link.

### Linking with other CommsUnits

Two CommsUnits can share what they hear: an EOC can see everything a field station hears, and the reverse. On **Configuration > Other CommsUnits** (its own menu entry since 3.48; it was under Connections):

1. Tick **Let this station link with other CommsUnits** on both stations, give each a name, and **Save**. Windows may ask to let CommsUnit through the firewall (link port 7373, and UDP port 7374 for finding stations on the same network).
2. Stations on the same network show up on their own, with a **Pair** button. A station farther away is added by address and port, with the kind of network: an **amateur data network** (AREDN, HamWAN), a **VPN**, or the **internet**.
   - **The address can be a name**, such as a DDNS name, and it's kept as you typed it (3.76.0). It's looked up again for each connection, so the link follows a changing IP address. A station known by name that's on your own network right now is reached there directly.
   - **Over the internet, one end needs TCP port 7373 open** (forwarded on its router) and the other end needs its address. Either station can make the connection (3.76.0, on both). A VPN needs no open port and is safer.
3. **Pair** asks the other station, which shows a 6-digit code. Type it on the station that asked. Without the code, nothing is paired.
4. Both stations then show the same **security code** for the link. If they don't match, unpair and pair again.

Once paired, the two stations connect by themselves whenever both are running, and the card shows the link: connected over which network, the round-trip time, and traffic in and out.

- **What's shared** is chosen per link and per direction (both ways, send only, receive only, or off):
  - **Map picture:** APRS stations, objects and weather heard by radio here, plus aircraft, ships, buoys and drones from this station's receivers. They appear on the other station's map even if it has no receivers of its own.
  - **Messages and bulletins** heard here.
  - **My Tempest:** your weather station's readings, once a minute, as its own weather station.
  - **ICS forms** arrive with the forms themselves in a later version.
- **Signed:** every message on a link is signed and numbered, so the other station knows it came from you, unchanged, and not replayed. This is always on.
- **Encrypt this connection** is a switch per link. It's off by default on amateur data networks, because Part 97 doesn't allow encrypting traffic sent on amateur frequencies; turn it on when the link runs over Part 15 channels or a tunnel. It's on by default for VPN and internet links.
- **Unpair** ends a link for good; pairing again needs a new code.

**Linked CommsUnits form a mesh (3.0).** Each station only needs a link to one other; everything is passed along, so a field station linked to a relay station that's linked to the EOC still shares one picture with the EOC.

- **One picture, no duplicates.** Every item carries the station it came from and its own ID. A copy that arrives again by another path is dropped, so nothing loops or shows twice. A station heard by several CommsUnits is one item on the map; its window says **Heard by** and lists them (this station first).
- **Shown as radio traffic.** What linked stations hear by radio shows with **Heard on the radio (here and linked)** on the map, not as APRS-IS.
- **The whole map at once (3.80).** When a link comes up, each station sends everything on its map right away: aircraft, ships, buoys, drones with their pilots, and APRS stations and objects. Before, a ship showed only when it next spoke. Both stations need 3.80.0; an older one gets what it did before.
  - **No duplicates; the newest report wins.** An aircraft is known by its ICAO address, a ship or buoy by its MMSI, a drone by its Remote ID. An older copy only fills in what's missing, such as a name. **Last heard** is the real time, even when a computer's clock is wrong.
  - **Your map settings stay yours.** What you've hidden stays hidden, here and after a restart. It's still kept up to date, and shows as soon as you turn it on.
  - **Aircraft from every source** are shared, including aircraft.json lists, raw feeds and 978 MHz.
  - **After a restart**, CommsUnit also puts back the ships and buoys it had, leaving out ships not heard for 20 minutes and buoys not heard for an hour.
- **Catching up.** Each station keeps the last 2 hours of APRS stations it has heard (objects and status for 24 hours). When a link comes back after an outage, or a new station joins, it's sent everything recent and keeps what it hadn't got. This survives restarts.
- **Linked stations.** The table under Other CommsUnits lists every CommsUnit in the mesh, including ones reached through another: how it's reached (direct, or via which station and how many hops), when it was last heard from, its internet (and how quickly it reaches the internet), and what it's running. Stations share this every 30 seconds.
- **3.0 and newer only.** Linking changed in 3.0. A station on an older version is refused, and its card says both need 3.0 or newer.
- **Services host (3.1, 3.2).** Exactly one linked CommsUnit hosts what's shared between CommsUnits; today that's APRS-IS: it takes in APRS-IS and shares it with the rest, so it never arrives twice. It's chosen automatically: the station that reaches the internet fastest (within 20% counts as a tie), then the one with the fewest hops to every other station, then a fixed station ID. The chosen station shows a notice with **Decline**; another station with internet then takes over. If nobody else has internet, the station that declined is warned that the linked stations get no APRS-IS. A gateway stays until it goes away, declines, or another station has been clearly better for 5 minutes. The Linked stations table marks the gateway, and on the map APRS-IS shows as "From APRS-IS (through Field 1)". The gateway runs an APRS-IS feed even if its own Internet connection is off. No other station shares APRS-IS.
- **CommsUnit chat (3.1; called Station chat before 3.22).** Typed messages between the operators at linked CommsUnits, on its own page (it appears once linking is on). Send to **Everyone** or to one station, even one reached through another. Each message shows when it's delivered, and to whom. A station that was off or out of reach for up to 7 days gets what it missed when it links again. Messages are kept for 7 days, then deleted. **Delete (3.84):** the ✕ on a message deletes it. One you wrote is deleted at every linked CommsUnit too, if it has 3.84.0 or newer; one from somebody else is deleted only on your computer. **Delete conversation** clears the whole list, on your computer only.
- **Chat groups (3.86).** **New group** on the CommsUnit chat page: type a name and tick the stations in it. The group shows at those stations, under **Groups**, and only they see what's written there. Anyone in a group can **Change** its name or who is in it, or **Leave**. Somebody you add later sees new messages, not the earlier ones. A member that's off gets the group and up to 7 days of messages when it links again. Messages can pass through other linked stations on the way, which keep a copy for up to 7 days without showing it, so a group is for keeping chats apart, not for secrets. Each member needs 3.86.0 or newer. A message to one station shows only at the two ends, but the stations that pass it along keep a copy for up to 7 days.
  - **Choosing the host yourself (3.2).** A station can tick **Host services here**, or Control Station can assign one (the Control Station's choice wins). The chosen station checks itself every minute: internet works, an APRS-IS login works, it can reach every linked CommsUnit, and its location is set. While it passes, it hosts; if a check fails, the automatic choice takes over and the Linked stations table says the chosen host's checks are failing.
- **Control Station (3.2).** The button at the top of every page shows where the Control Station stands: **Become the Control Station** while nobody holds it, **Request Control Station** when another station does, and **★ Control Station** on the station that holds it. When someone asks, the Control Station's button turns into **Release Control Station** (with **Keep it** in a notice); releasing hands it over. A **Backup Control Station** is chosen automatically (the station that reaches the others in the fewest hops) and can decline. If the Control Station can't be reached for 2 minutes, the backup takes over, every station is told, and a new backup is chosen. A Control Station that comes back after a takeover doesn't take it back; it can request it. The Control Station is remembered across a restart.
- **Object callsign (3.2).** The Control Station can set the callsign every station's objects go out under, such as the club call KC7Z; each station's object list then says "Your objects are being sent as KC7Z". It carries over when the Control Station changes hands. With no Control Station, each station can choose its own (Linked stations, Control Station). Sending to APRS-IS still needs the station's own callsign and passcode, so objects sent there under another call are refused by APRS-IS.
- **Objects to APRS-IS through the services host (3.5).** A linked station that can't reach APRS-IS itself (no internet, or not logged in) hands its APRS-IS objects to the services host. If the host has a club or group call under **Also send as**, they go out under that call. Otherwise they go out under the station's own call, using the passcode saved in that station's Internet (APRS-IS) section; without one, the station gets a message asking for it. Radio isn't affected.
- **Objects through the Control Station (3.3).** While a station is the Control Station, an object made or changed at any other station goes to the Control Station as a request, and the object list says so. The Control Station chooses, per station (Linked stations, Control Station), whether that station's objects **publish automatically** or **need approval**. A request needing approval shows on the Control Station's map as a pulsing marker at the object's spot: open it to **Approve** or **Deny** (with a note saying what to change). A denied object comes back to the station that sent it with the note and a **Change and resend** button; a waiting one can be **cancelled**. Removing a published object is a request too. The Control Station also chooses how published objects go out (by radio, to APRS-IS through the services host, both, or only on the linked maps) and which station sends them on the air: the station nearest the object with its TNC running, the station that asked, or Control Station itself. Every linked map shows the published object as the Control Station's. Requests and published objects are kept for 7 days and catch up after an outage; if the Control Station changes, waiting requests go to the new one. With no Control Station, objects work as before.
- **APRS messages across linked stations (3.6).** A message addressed to a linked station reaches it wherever it was heard: by its own radio, by another linked station's radio, or from APRS-IS through the services host (which adds the linked stations' calls to its APRS-IS filter). The ack goes back the way the message came: by radio from the linked station that heard it (as third-party traffic from that station's own call, carrying yours inside), or to APRS-IS through the host (under your call with your passcode, or as third-party traffic). Replies in that conversation go back the same way; if that route goes away, they fall back to your own radio, then APRS-IS.
- **Services host (3.6).** The status button's list on every linked station shows the host: **Connected to: WA7JH** (green when reachable, amber when its last answer was a problem, red when it can't be reached or nobody can host), or **Hosting for 2 stations** on the host. An arrow flashes when data goes to (or arrives at) the host; hovering shows what was sent last, how much in the last 10 minutes, and the last answer. Clicking it opens the Services host section. Since 3.24 the host gets no notice that waits for a click: a message says it's now the host, and **Decline** is in the Services host section the chip opens.
- **Internet data through the services host (3.8).** A linked station without internet gets map tiles, weather radar, lightning and warnings through the services host, over the links. The status list says **Through HOSTNAME** beside Internet, and the Network page shows how much came through. Only those services are fetched for other stations, never other websites. Working offline (your choice) turns this off too.
- **FAA registry and Light List from the services host (3.9).** A linked station without them, or with an older copy, gets the host's copy over the links in the background, compressed and in pieces; if the copy is interrupted, it picks up where it stopped. Map, chat, forms and messages go first. The Network page shows the progress ("FAA registry from Kitsap EOC: 40%") and the date of the copy. The Light List comes over only when the host's covers this station's Coast Guard districts.
- **Shared tags and names (3.9).** Aircraft tags, ship tags, ship names and types, and tactical names are shared with linked CommsUnits. **Configuration > Tags and names** has one list of aircraft and one of ships (3.98), with yours and the linked stations' together, each aircraft or ship once. **Set by** says whose it is: you, a linked station, or both. If the two differ, it says what theirs is; yours shows on your map. **Copy to mine** keeps a linked station's in yours. **Change** opens it in the form. **Remove** takes one of yours off; for one that only a linked station has, it asks first, and takes it off everywhere. Tick **Keep on this station only** for one that shouldn't be shared. Tactical names are under **APRS**, with the shared ones listed below yours. A station that was offline gets the current lists when it reconnects.
  - **Who set it (3.82):** an aircraft's or ship's window says **Marked by** or **Named by**, with that station's name.
  - **Copy to mine (3.82)**, in those windows and beside each shared entry, puts it in your own list; **Copy all to mine** takes the whole list. It asks before replacing one of yours that says something else. A copy stays when the other station changes or removes its entry, or the link is gone. Copying, or taking a copy off again, changes nothing at the other stations. If you edit a copy, it's shared like any tag of yours.
- **Signing off (3.9).** **Sign off** in the status button's list (only while linked), or **Sign off…** under Linked stations, is for an operator leaving for somewhere off the network. If this station is the Control Station, the role goes to the backup (or is released when there's none); a backup declines, and a services host hands on. The other stations show **Signed off at 09:15 by WA7JH** instead of a "not reachable" warning, and leave it out of the elections. Pairings stay. **Rejoin** brings it back and catches it up on forms, chat, highlights, tags and object changes from up to 7 days; the map picture covers the usual 2 hours. A signed-off station stays signed off after a restart.
- **Forms (3.8).** See [Forms](#forms).

### Sharing a radio between CommsUnits (3.77)

A linked CommsUnit can run its Winlink session through your radio by VARA or ARDOP. On the radio's card under Connections, set **Share with linked CommsUnits**: **Off** (at first), **Ask me each time**, or **Allow**. CommsUnit has to be able to tune the radio (CAT), and both stations need 3.77.0.

- The other station picks it under **Send/receive by** ("VARA HF on IC-7300 at Shelter 2"), then a gateway from the list. Automatic never uses a shared radio.
- You see who is using it and on what frequency. **Stop it now** ends it at once. When they finish, or if the link drops, the radio goes back where it was.
- Their callsign, password and mail stay at their station. Both operators logs show each use.

**APRS radios are shared by everyone (3.77).** An APRS message, bulletin or object goes out like this, with nothing to pick:

- **One APRS radio among the linked CommsUnits:** everyone sends through it, also from a station with no radio.
- **More than one:** it goes out on every one that can't hear the others. Of those that can hear each other, even through a digipeater, one sends. This works for any number of stations: each one either sends, or its radio hears one that does. Several low stations that can't hear each other all send.
- Until one station has heard another, CommsUnit counts them as out of range, so a new station can cause an extra copy. They take turns, and a station whose radio hears the packet while it waits leaves it out.
- When a lot comes in at once, each station sends one at a time with a pause between. Nothing is dropped until 300 are waiting.
- The packet keeps the writer's callsign, and the sending station's callsign is in its path, the way a digipeater does it. Answers come back over the link.
- To keep a radio for its own station, untick **Linked CommsUnits can send APRS messages and objects through this radio** on the APRS card under Connections. Your station's own position beacon isn't sent through other radios.

**Anyone can add objects (3.77).** People without a license, signed in as Support or at a CommsUnit with no callsign, can put objects on the map: a closed road, a tree down, a shelter.

- **With a Control Station:** the object goes there as a request. It's published once approved, or at once for stations set to **Publishes automatically**.
- **Without one:** it shows on every linked map at once, and the nearest station with an APRS radio sends it under its own callsign. If that station goes away, another takes over.
- The licensed station that sends an object is responsible for it. To look at each one first, become the Control Station and leave stations on **Needs approval**.

**Aircraft and ships sent to APRS go out once (3.77).** When several linked stations send the same ones, one station sends for all, and another takes over if it stops. Two stations that can't hear each other, even through a digipeater, both send. Only one copy goes to APRS-IS.

### SHARES (3.77)

SHARES is for authorized users only! It isn't amateur radio. Your organization gives you the call sign, the frequencies and who to call. Pick **SHARES** under **Add a connection**.

1. Enter the station's SHARES call sign, your organization and the radio: one that's set up for Winlink and that CommsUnit can tune. The radio also has to be able to transmit on your SHARES frequencies.
2. Fill in the **channel plan**: a name for its purpose (State EOC), day or night, frequency, sideband, data mode and the station to call. Use the same name twice for a day and a night frequency.
3. Test each channel. The test connects and sends nothing.

When you save the plan, CommsUnit asks an Icom radio where it can transmit (3.84), without transmitting, and marks each channel outside that with **The radio says it can't transmit there**. It counts the whole signal, not only the dial frequency. **Check the radio** asks again. Other radios can't be asked, so test each channel.

- **The SHARES call sign is the key.** Whoever enters it at that station can use SHARES until they sign out. It goes out over the air, so it isn't a real password.
- **To send a form,** pick a SHARES channel under **Send to** on the Forms page. From a linked CommsUnit it goes to the SHARES Control Station, the one with the SHARES radio, and the form shows what became of it.
- **At the SHARES Control Station,** the SHARES page lists what's waiting. For each linked CommsUnit, choose **Review each one first** or **Always allow**. Always allowed forms go out by themselves: CommsUnit listens, then tries each frequency with that name once. If the antenna has no match on one, it stops there and asks (3.93.0). **Stop** is always there. You can move a form to another channel, or to another station that has SHARES open.
- **Leave it ready for others:** write what to do if nothing works, print the desk card, and close SHARES.
- **If you have to leave (3.78.1):** with SHARES open, **Go Mobile** can take it along: the call sign, the channels and the forms still waiting, under the file's password, which has to be 12 characters or more. On the other computer, import the file, then enter the SHARES call sign to open it. Waiting forms are reviewed again there, so two computers don't both send them. It's For Official Use Only: keep the file with someone authorized, and delete it when you no longer need it.
- **What stays private:** the plan is encrypted on that computer. Linked stations see channel names only. Frequencies and call signs stay out of the log, backups, the Go-kit and problem reports. A Go Mobile file has them only if you tick it (below). The log shows the stations, the time and SHARES. The message check and review still apply.

### Your radio and interface

Pick your radio and how it connects. The sound card and push to talk fill in for you, with a checklist and the radio settings to change.

**Finding the right sound card.** Under Connections, **Find my sound card** has two ways to tell which sound device is the radio:

- **Unplug and plug in:** unplug the interface and plug it back in, and CommsUnit picks the device that appears.
- **Listen:** CommsUnit shows live levels for every recording device. The one that jumps when the squelch opens is the radio.

Sound card lists put likely radio sound cards first, and picking the receive device also picks its matching transmit device. If you have USB sound adapters, the **USB sound adapters on this computer** section shows which ones have a PTT pin. It can use an adapter for both sound and PTT, or test its PTT pin.

### The TNC: Dire Wolf or a KISS TNC

**Configuration > Advanced > TNC** chooses what turns radio audio into packets:

- **Dire Wolf (sound card),** the usual choice, with a sound card interface.
- **KISS TNC on a COM port,** such as a TinyTrak4, TNC-Pi, Mobilinkd, NinoTNC, or a radio with a built-in TNC in KISS mode. Choose its COM port and baud rate (a TinyTrak4 uses 19200 and must be set to AMODE KISS).

With a KISS TNC, **Start APRS** on the Station page runs it in place of Dire Wolf:

- Everything it hears shows on the map, in Heard stations and in Messages.
- Your messages, objects and position beacon go out through it. CommsUnit sends the beacon itself, from your beacon settings under APRS.
- Other programs can use it on the **KISS TCP port** (8001). With **remote access** on, programs on other computers on your network can too.
- **Timing and start-up commands** set TX delay, persistence and slot time, and send text commands first for TNCs that need switching into KISS mode.
- The sound card, push to talk, digipeater and internet gateway settings don't apply; the TNC keys the radio.
- **It starts on its own:** saving the KISS TNC settings starts it right away, and it starts every time CommsUnit does. If the COM port won't open (unplugged, or another program has it), a card on the Station page says which.

**Open terminal** (next to Test) opens the **Serial terminal** on the KISS terminal page, for the TNC's own text command mode:

- Pick the COM port and baud rate, then **Connect**. What you type goes to the TNC with a carriage return, and what it prints shows live. **Download** keeps the session, handy for recording a TinyTrak4's settings.
- **TinyTrak4:** press **Esc ×3**, then power-cycle the TT4: Esc is sent for 10 seconds so its start-up prompt is caught. **DISP** shows its settings, and **Back to KISS** sends AMODE KISS and SOFTRST TRUE.
- **Other TNCs:** buttons for KISS ON and RESTART (TNC2-style and Kenwood) and INTFACE KISS and RESET (Kantronics).
- If the KISS TNC is running on that COM port, it's stopped while you're connected (only one program can use a port) and started again when you disconnect.

**Changes restart APRS.** When you save a change the running TNC uses (Dire Wolf's settings, or the KISS TNC's settings), CommsUnit restarts it about 3 seconds after the last save, never in the middle of sending a packet or during a calibration tone or test. A message says when it's back.

**Test** (next to Save) checks a serial KISS TNC in about 30 seconds:

1. **Port:** that the COM port opens, or why not (not on this computer, or in use by another program).
2. **KISS mode:** a TNC in its text command mode answers with text such as `cmd:`. If it does, **Switch to KISS** sends the commands for it (KISS ON and RESTART for most TNCs and Kenwood radios, INTFACE KISS and RESET for Kantronics, AMODE KISS for a TinyTrak4).
3. **Receive:** listens for 30 seconds and shows the packets it decoded. Most KISS TNCs don't answer KISS commands, so hearing traffic is the real proof. Nothing heard usually means a wrong baud rate, squelch, or a quiet channel.
4. **Transmit (optional):** **Send a test packet** keys the radio once with a short status packet from your callsign.

If the TNC is already running, the test listens through it.

### Push to talk

Most interfaces key the radio through a COM port (RTS) or a CM108 adapter's PTT pin.

The Windows build of Dire Wolf doesn't include hamlib, so `PTT RIG` lines won't work. For radios and cables that can only be keyed with CAT commands, CommsUnit sends the radio's own transmit and receive commands instead:

- **Supported radios:** the AnyTone AT-D578 hand-mic protocol, Icom CI-V (with the radio's address), Yaesu, and Kenwood/Elecraft.
- **To use it:** choose **Digirig with a CAT-control cable** under Radio and interface, or **Radio CAT command** as the push-to-talk method when adjusting by hand.
- **Keep CommsUnit running while you operate.** Minimized to the tray is fine. When Dire Wolf stops, CommsUnit always sends the receive command, so the radio isn't left transmitting.

### Test transmit

**Test transmit** keys the radio until you press the button again, with test tones or as silent push to talk only.

- It pauses the TNC while transmitting, and stops by itself after 5 minutes.
- Dire Wolf's tone mode runs about a minute at a time, so the radio may unkey for under a second once a minute.

### Backup and restore

**Configuration > This computer > Backup and restore:**

- **Download a full backup…** (3.46) saves everything needed to bring the station back quickly: CommsUnit's settings, your map choices, your Dire Wolf configuration, Winlink mail and folders, objects, drawings and logs, the Winlink password, and the VARA FM and VARA HF registration. You choose a password to lock it (at least 8 characters). The file ends in .cubackup.
- **Download settings only** saves the settings, map choices and Dire Wolf configuration, without passwords or keys, as before.
- **Restore from a file** puts a backup back: a settings-only backup, a full backup or a Go Mobile file. A full backup or Go Mobile file asks for its password and shows when and where it was made before anything changes. Your current settings are saved first, so you can go back.
- CommsUnit also keeps a copy **every day** (the last 14) and one **before every restore**, listed in the panel with a Restore button each.
- **Set a backup password…** makes the daily copies full backups. The password is saved on this PC (protected by Windows), so the copies run on their own and restore here without asking. To restore one on another PC, you type the password. **Change it…** sets a new one; **Stop full daily copies** removes it from this PC.
- **The password is the only way in.** It's never kept in the file. If it's forgotten, a full backup or Go Mobile file can't be opened, by CommsUnit or by anyone. Keep it somewhere safe.
- Restoring a full backup on a PC without VARA installed sets everything else and says so; install VARA, then restore the file again to add the registration.

### Your location

Your location is set under **Station**, with your callsign. It can come from:

- **A fixed location:** typed in, a grid square, an address, read once from a GPS, or **Pick on the map** (3.36): click the map or drag the pin, then **Use this spot**. It shows the latitude, longitude and grid square as you go, and works on saved map tiles without the internet.
- **For a mobile station,** live from a GPS receiver on a COM port. CommsUnit then sends tracker beacons (Dire Wolf did before 3.29), with SmartBeaconing or on a fixed schedule. The GPS is set up once, under Connections, and used here too (3.74). If you had set a COM port here before, it still works.

**Read position** works with every GPS CommsUnit already reads (3.96): one on this computer, one on a Pi SkyHarbor Feeder, and one a linked CommsUnit shares. Those come first in the list. It also works with Windows location, and with a GPS receiver on a COM port such as a USB GPS puck. A Pi's or a linked station's position is where that GPS is, so use it only when this computer is there too.

Windows location has to be allowed for desktop apps: **Windows Settings > Privacy & security > Location**, turn on **Location services** and **Let desktop apps access your location**. It can't feed Dire Wolf's live beacons; that needs a GPS on a COM port.

### APRS: beacon, digipeater and IGate

**CommsUnit sends the beacons (3.29).** The beacons in direwolf.conf (your position beacon, object beacons, custom beacons, and the tracker beacon with its GPS and SmartBeaconing) are sent by CommsUnit, not Dire Wolf. Dire Wolf runs from a copy of direwolf.conf without them, so changing a beacon saves without restarting APRS, and pausing APRS for Winlink is instant. A beacon line using something CommsUnit doesn't do (a named symbol like `symbol="digi"`, compressed positions, a command for the comment, a destination) stays with Dire Wolf as before. For a tracker beacon, CommsUnit reads the GPS on its COM port itself.

The APRS group sets your beacon (comment, path and schedule), digipeating and Dire Wolf's IGate. The beacon sends the position and symbol set under **Station**. **Send to** picks where it goes: **Radio**, **Internet** (APRS-IS, through the IGate) or **Both**. Both writes a second beacon line that goes straight to APRS-IS, so your position shows on the internet even when no IGate hears you; it needs the IGate set up with its login and passcode. Every symbol picker shows the full APRS symbol set, with search and overlay letters.

**Digipeater and IGate are run by CommsUnit** (since 2.5), so they work with Dire Wolf or a KISS TNC such as a TinyTrak4:

- **Digipeater:** **Fill-in** repeats WIDE1-1 only; **Wide area** repeats WIDE1 and WIDE2. Each repeat puts your callsign in the path (as Dire Wolf's TRACE does), and the same packet isn't repeated twice within 30 seconds. **Also answer to** adds aliases such as SAR; your own callsign always works.
- **IGate:** gates what your radio hears up to APRS-IS through CommsUnit's own APRS-IS connection, logged in with your callsign and passcode (**Generate** works it out). Packets marked NOGATE, RFONLY or TCPIP, third-party packets and general queries stay off the internet. **Send internet messages to stations heard here by radio** sends APRS messages from the internet to stations heard by your radio in the last 30 minutes, as third-party packets, at most one every 5 seconds.
- **Moving from Dire Wolf:** if direwolf.conf already has a digipeater or IGate, the panel says so and fills in its settings. **Save** turns Dire Wolf's own lines off, so nothing is repeated or gated twice.

### Tactical names

Show a station or object under a name such as **AID 3**, **NET CONTROL** or **SAG WAGON**, on the map, in its window and in the List window.

- Press **Tactical name** in its window on the map, or edit the list under **Configuration > APRS and Winlink > Tactical names**: one per line, callsign or object name, tactical name, and an optional APRS symbol (such as `/a` for an ambulance).
- **Import CSV** and **Export CSV** move the list to and from a spreadsheet.

### Answering queries

This is on by default. When another station sends `?APRSP`, `?APRST`/`?PING?`, `?APRS?` or `?VER` to your callsign, CommsUnit answers the same way the question came: by radio with APRS running, or by internet with Transmit to APRS-IS on.

- It answers each station and question at most once every 5 minutes.
- It works with the window closed.
- Turn it off under **Answering queries**.

### Aircraft, ships and SDR receivers

Under **Connections**, in **Feeds and links** (3.48; before, a menu entry of their own). These sections set where aircraft and ships come from, CommsUnit's own tags, ship names and automatic sending to APRS. See [Aircraft](#8-aircraft), [Ships](#9-ships-ferries-buoys-and-lights) and [SDR receivers](#11-sdr-receivers-on-this-computer).

### A second APRS radio (3.66)

For search and rescue, an exercise or an event on its own frequency. The main APRS radio keeps working as before.

1. **Configuration › Connections › Add a connection**, and tick **APRS on another frequency**.
2. Pick the radio and how it connects, as for any connection. A TNC or a sound card interface both work.
3. At the last step, type the **APRS frequency**, and set the radio itself to it. If it isn't the standard APRS frequency where you are (144.390 MHz in North America), CommsUnit says so: press **Use the standard** or **I want to pick my own**.

- **Its own map:** a tab at the top of the map, such as **SAR tracking · 144.990**. Aircraft, ships and weather show on every tab. To see its stations on the main map too, tick it in **Layers › APRS › Other APRS radios on the main map**. Its stations have a ring in that radio's color, the same color as in Traffic.
- **Never sent to APRS-IS.** Only a radio on the standard frequency is passed on, and its stations go on the main map.
- **Replies and objects** go out on the radio the station was heard on. While you're on that radio's map, **Add object** picks it for you; **Send by** in the object's window changes it.
- **Callsign on this radio:** the station's, or the same call with another SSID.
- **Send my position here too:** the station's own position beacon goes out on this radio as well. On at first.
- **Digipeat on this radio:** off at first. It repeats only what this radio hears, on its own frequency.
- **Linked CommsUnits** get the same map, even without a radio on that frequency. They can look, but not send there. Messages aren't shared. Every CommsUnit needs 3.66.
- **With Winlink:** if CommsUnit can tune the radio, Winlink can borrow it. APRS waits until the radio is back on its frequency. If the radio can't be tuned back, APRS on it stays paused, and the log says so.

Not included yet: these stations aren't in History playback, on the shared map or on the Roku. Groups you host don't answer on this radio.

### GPS (3.65)

A USB GPS receiver gives CommsUnit your position and the exact time, with no internet needed. **Add a connection › GPS receiver**, pick its COM port and press **Save**. CommsUnit finds the speed by itself. The first fix can take a few minutes, with a clear view of the sky.

- **In the top bar (3.69):** a small sky view, left of the clock, with the fix and the satellites in use out of those in view. Filled dots are in use. It has an amber ring when there's no fix and a red one when the GPS is unplugged or not working. Click it for the GPS window. In a narrow window it shows without the words. It's drawn like the view picked in the GPS window: **Sky dome**, **From space** or **Flat** (3.76.0). On a station without a GPS, it shows a linked CommsUnit's, with that station's name; it turns amber when that GPS has no fix or hasn't been heard from.
- **Unplugged (3.68.1):** plug the GPS back in and it starts by itself. In another USB socket Windows usually gives it another COM port; CommsUnit finds it there and moves to it. Some GPS receivers use a USB chip that radio cables use too. CommsUnit won't open such a port by itself, because that could key a radio: press **Use COM…** on the GPS card if it's the right one. With two of the same kind plugged in, pick it yourself.
- **Sky view (3D since 3.74):** every satellite the receiver sees. **Sky dome** shows them over the station, **From space** shows the Earth with each satellite around it, and **Flat** has straight up in the middle and the horizon at the edge. Filled ones are in use. Drag to turn it, or use the arrow keys; **+** and **−** zoom. Click a satellite, or its line under Signal strength, for its height, direction, signal and distance. The distance is worked out from the usual height of its orbit, so it's approximate.
- **Replay and Paths:** CommsUnit keeps the last 3 hours, one reading a minute, while it runs. **Replay** plays them back; **Paths** draws the last 2 hours behind each satellite. After a restart it starts over.
- **Blocked sky:** marks in red where satellites have had little or no signal most of the time, often a building, trees or a hill. It takes an hour or more at one place, gets better the longer it listens, and starts over when the station moves more than 100 meters.
- **Follow me on the map:** the station moves with the GPS, everywhere CommsUnit uses its position: the map, beacons, distances, and the grid square for Winlink and HF. Parked, it holds still instead of wandering. If the fix is lost, the last good place stays. While you drive, the map moves to keep you in view, unless you've just dragged it.
- **Smart beaconing:** your position beacon goes out by speed (every 1½ minutes at 60 mph, up to 10 minutes when slow), at each turn, and every 30 minutes when parked. It uses the position beacon under **APRS**, by radio or internet, so that has to be on. Off, the beacon keeps its usual schedule, still from where you are.
- **Record my track:** off at first. **Save my track** writes a GPX file, which nearly every mapping program can open. Tracks stay on this computer for 30 days.
- **A wrong clock (3.90.0):** with or without a GPS, CommsUnit checks this computer's clock against internet time (time.windows.com, then time.cloudflare.com), a GPS on a Pi SkyHarbor Feeder, a GPS here, or a linked CommsUnit that has one of those, in that order. When it's more than 10 seconds off, a notice says so, with **Fix the clock**. CommsUnit never fixes it by itself unless you chose **Set it from the GPS**. Linked CommsUnits keep working with a wrong clock, and the other station's card under **Linked stations** says whose is wrong. With nothing to go by, it only says the two clocks differ.
- **This PC's clock:** **Only warn me when it's off** (the default) tells you when it's more than a second off. **Set it from the GPS** corrects it when it's more than half a second off. Windows needs administrator rights for that: CommsUnit has them when it runs as a Windows service; otherwise press **Set the clock now** and Windows asks you. A USB GPS is usually good to a few tenths of a second.
- **A linked station's sky (3.76.0):** the GPS window shows the sky over any linked CommsUnit that shares its GPS, marked **From** and its name. Buttons above the picture list the stations with a GPS; a GPS on this computer comes first. Replay, Paths and Blocked sky work the same. It's only for looking: your station doesn't move. The small sky follows about every 30 seconds, and the full view about every 5 seconds, only while it's open. A station out of reach stays listed for 2 hours with what it sent last. **Add a GPS here** sets one up on this computer.
- **A GPS on a Pi SkyHarbor Feeder (3.83.0):** shows the sky from a GPS plugged into your Pi, with Feeder 2.16.0 or newer. **Add a connection › GPS on a Pi SkyHarbor Feeder**, type the Pi's address or press **Find Sky Harbor**, then **Use this Pi**. Its sky is marked **From Sky Harbor**, and Replay, Paths and Blocked sky work the same. A GPS on this computer comes first. CommsUnit only reads the Pi, and never sets this PC's clock from it. **Use the Pi's position for my station** is off at first, because it's where the Pi is, not where this computer is: turn it on only when both are at the same place. If the Pi's fix is lost, its last good place stays.
- **Share with my CommsUnits:** linked CommsUnits see where you are, live, on their map, and the satellites your GPS hears. With **Share the time too**, one without a GPS can set its clock from yours; the network's delay is measured and taken out. The time comes from a CommsUnit you're linked with directly. Nothing goes out without a good fix. Sharing is on at first, and only with CommsUnits you've linked.
- **A Pi's GPS for linked CommsUnits (3.96):** a CommsUnit without a GPS of its own passes on the one on its Pi SkyHarbor Feeder. Linked stations see it as **Sky Harbor at** and the station's name, with its satellites and position. It isn't shown as where that station is, unless the station uses the Pi's position. **Share this GPS with linked CommsUnits** turns it off.
- **On a CommsUnit without a GPS,** the same window shows the shared one: choose whether to set the clock from it, and whether to use its position too, when both are at the same place.

The older way for a mobile station, a GPS under **Beacon** in the APRS settings, still works. Use one or the other for the same receiver.

---

## 4. The Station page

- **Start** and **Stop** the TNC.
  - Stopping sends Dire Wolf a Ctrl+C, so it releases push to talk cleanly before it exits.
- **Traffic:** every packet heard and sent, with counts. APRS messages heard by a linked CommsUnit, or passed from APRS-IS by the services host, show here once too, marked with where they came from, whoever they're addressed to.
  - **By radio (3.64):** with a Packet connection set up, each packet is tagged with the radio that heard or sent it, in that radio's color. The buttons above the list show one radio, or what came over the internet and from linked stations. A Packet radio's packets show here only, not on the map or in Heard stations.
- **Receive audio level:** one meter for each radio whose sound goes through this computer (3.64). Aim for about 50. A radio on a TNC, such as a Mobilinkd or a radio's built-in one, has none: the TNC takes care of its own level. A radio used only with VARA shows none either; VARA has its own.
  - The verdict (Good, Too loud, Too quiet) goes by the typical level of the stations heard lately, so one loud digipeater doesn't decide it.
  - Click a radio for its settings. **Adjust the Windows recording level for me** is on unless you turn it off. CommsUnit moves the level only when it's well off, half of the way, at most every 10 minutes; if packets are far too loud, right away. It works with the window closed.
  - **−** and **+** set the level by hand, and turn the automatic adjusting off for that radio. Tick the box to turn it on again.
  - When Windows can't go any lower, the page says to turn the radio's volume down.
  - The **−** and **+** buttons change the level by 3 dB.
- **Console:** Dire Wolf's own output, live.
- **Problem cards:** problems Dire Wolf reports (sound card, COM port, ports in use, config lines, hamlib) appear as plain-English cards, each with a button to the fix.

### App behavior

These settings are under **Configuration > This computer** (3.91.0; they used to be on the Station page):

- **When the window closes:** stop APRS and quit, or keep running in the tray. Right-click the tray icon to open the window, start or stop APRS, view the log, or quit.
- **Start APRS when CommsUnit opens.**
- **Clock (3.48):** 24-hour, 12-hour or off. It shows at the top of every page, on the full screen map, the shared map, the screen saver and the Roku. **Show UTC with the local time** (3.49), on at first, adds UTC, always in 24-hour time. Point at the clock at the top for the dates, or click it to add clocks for other time zones (3.62). The Roku needs **Install on Roku** again to show UTC.
- **Start in the tray when you sign in to Windows,** with APRS running.
- **Restart APRS automatically.** Dire Wolf quits if the sound card goes silent for 2 seconds, for example when a USB interface drops out for a moment. CommsUnit restarts it after a few seconds and says so. If it keeps stopping right after each restart, CommsUnit stops trying and asks you to check the radio. See [Troubleshooting](#17-troubleshooting).

---

## 5. Messages

![A WLNK-1 conversation with its command buttons](images/wlnk1-messages.jpg)

Messages to and from your callsign show as conversations.

- **Acknowledgements:** incoming messages are acknowledged automatically. Sent messages are retried until they're acknowledged, while CommsUnit is running.
- **Send by:** each conversation has **radio**, **internet** or **both**. Messages that arrive over the internet are answered over the internet, unless you choose otherwise.

### APRS services

Each APRS service's commands are buttons above the message box in its conversation, so you don't need to remember command letters. A button either sends its command right away or opens a short form there; the form shows exactly what it sends, and the answer arrives in the same conversation. **Messages > APRS services** lists the services: choosing one opens its conversation with its buttons.

- **Any station:** Ask for its position, Ask its path, Who does it hear?, Ask its software. There's also an **Ask** button in a station's map window.
- **SMS (text a phone):** through the APRS SMS gateway (callsign SMS, run by NA7Q) in the US, Puerto Rico, Canada, Australia and the UK, with a phone book. The phone's owner signs up once at [aprs.wiki](https://aprs.wiki/) (the SMS Gateway page) before texts get through. Replies come from SMS, starting with the phone number. **Get texts I missed** asks the gateway to resend any you didn't get. (The old SMSGTE gateway has been offline since 2025.)
- **WLNK-1 (Winlink email through APRSLink):** List my mail, Quick email (one line), New email, My aliases, Nearest gateway, Help, Log off. The buttons follow the conversation: after a mail list, **Read 1**, **Read 2**…; after reading one, **Reply**, **Forward** and **Delete**; while writing an email, **Read it back**, **Send it** and **Start over**. Longer text goes in parts.
  - **Save my password** keeps your Winlink password encrypted on this computer (never shown again, never sent to linked stations, and only in full backups and Go Mobile files, which are locked with your password). When WLNK-1 answers with a login challenge, CommsUnit sends the answer and then your command again. The answer is the three characters Winlink asks for plus three random ones; it travels in the clear, so use a Winlink password you don't use anywhere else.
- **ANSRVR (groups):** Join, Send to a group, Leave, My groups, All groups, Describe a group. Groups you join are renewed every 11 hours so your membership doesn't lapse.
- **WHO-IS:** look up a callsign.
- **WXBOT (weather):** airport weather (pick from the airports near your station that report weather, or type a code), translated into plain English; forecast for your location (brief or full) or for a city or ZIP; weather at the nearest airport or the nearest weather station. Forecasts are for the US.
- **QRU (nearby places):** QRU answers by sending places as objects to the map, not with a message, so CommsUnit notes in the QRU conversation what arrived. **What's near me?** lists the kinds of places it knows within 50 km.
- WHERE and AVRS stopped answering, so they're no longer offered.

These services live on the internet side of APRS, so they default to sending by internet when Transmit to APRS-IS is on. By radio, they need an IGate that passes messages both ways.

### Bulletins

**Messages > Bulletins** shows bulletins heard by radio and internet in the last 48 hours: BLN0 to BLN9 bulletins, BLNA to BLNZ announcements, and group bulletins such as BLN1KARS. A count on the button shows new ones.

To send one, pick the line, an optional group, the text (up to 67 characters), how to send it, and how often and for how long to repeat it. It goes out right away, twice more 5 minutes apart, then on your schedule. Sending again on the same line replaces it; **Stop** ends it.

### Groups

**Messages > Groups** has three parts:

- **My groups:** the groups you've joined, with Open chat and Leave, and when each was last renewed.
- **Find a group:** check how many members a group has, see CQSRVR's event groups, and join well-known groups.
- **Groups you host:** see below.

Each group you join gets its own conversation. Typing there sends to everyone in the group.

### Hosting your own group

**Host groups** runs a group from your station. `KITSAPDEM` is set up as a starter.

- **What other stations send to the group name:**
  - **J** or **CI** to join, and **U** or **CO** to leave.
  - **L** or **?** for the member list.
  - Anything else goes to every member.
- **What CommsUnit sends:** messages go out from your callsign, labeled with the group name, with acknowledgements and retries.
- **Settings for each group:**
  - name (up to 9 letters and numbers) and welcome line,
  - open to anyone, or only your list of callsigns,
  - send by radio, internet or both,
  - how many hours before quiet members are dropped,
  - the most members allowed,
  - paused.
- **Limits:** up to 6 messages per member per 10 minutes.
- It works while CommsUnit runs, even with the window closed.

### Winlink email

![The shared Winlink mailbox at the Control Station, with Owner and Reading chips](images/winlink-inbox.jpg)

**Winlink**, in the side menu, is a Winlink mailbox. **Pat**, the free Winlink client by LA5NTA, does the Winlink sessions; CommsUnit downloads it, sets it up and runs it for you.

**Setting up (simpler in 3.92.0):** **Configuration > APRS and Winlink > Winlink** (**Winlink settings** on the Winlink page goes there), in three steps:

1. **Your Winlink account:** your callsign, with no SSID, and your Winlink password. The password is kept encrypted on this computer. It's never shown again and never sent to linked stations. It goes only into full backups and Go Mobile files, which are locked with your password. **Check sign-in** tries it, and leaves your mail where it is.
2. **Ways to send mail:** found from your connections, so there's nothing to set up twice. **Test** says whether the radio answers; it doesn't transmit.
3. **Which to use:** **Automatic** (internet first, then radio), **Ask before radio**, or **Radio only**, for exercises or to keep off the internet.

Under **More settings**, for the few who need them:

- **Tactical addresses:** for example `KARS-EOC`. Mail to them is fetched too, and you can send as them. Winlink's rule (3.74): 3 to 24 characters, at least 3 letters first, then, if you like, a dash and letters or numbers. Register each one with Winlink first.
- **Pat:** **Download Pat** gets the newest Windows build from its GitHub page. After that, **Update everything** on the Network page keeps it up to date, and the Go-kit carries it (3.74). **Use a pat.exe I already have** is for your own copy, which you update yourself.

**Folders:**

- **Inbox:** mail you received. Unread mail is gold.
- **Waiting for review:** messages from linked stations, waiting for the Control Station.
- **Outbox:** goes out with the next session. **Send/receive** runs one now.
- **Sent** and **Archive**.

**Deleting a message:** open it and press **Delete** (3.63.1). It goes to the Archive; from the Inbox or your own folders, **Undo** puts it back. To remove it for good, open it in the **Archive** and press **Delete** there. A message still in the Outbox has **Withdraw** instead: it isn't sent, and goes to the Archive. Deleting removes only this station's copy.

**Empty Archive (3.90.0)**, at the top of the Archive, deletes everything shown there for good, after asking. Mail that arrives in the Archive meanwhile stays, and so do the Inbox, Sent and your folders.

**Writing:** **New message**, or **Reply**, **Reply all** or **Forward** on a message. Addresses can be callsigns, tactical addresses or email addresses, separated by commas. Replies show under the message they answer.

**The page (3.46.3):** on the left, **New message**, then a box with **Send/receive by**, what's waiting to go, and one green button; below it the folders. The right side shows one thing at a time: a folder's messages, a message, a new message, the gateway list or the session.

**Send/receive by** decides for everything: the button, new mail and the timer.

- **Automatic** tries the ways out in order (below). **Automatic, ask before radio** does too, but asks you before a radio transmits.
- **Automatic**, **Internet** or **Post office** send by themselves that way. New mail goes out within a minute when the timer is on.
- **One of your radios:** nothing goes by the internet. Mail waits in the Outbox until you connect, or until the timer does (below).
- A way that can't be used right now is gray and says why.

**Send as,** in the same box, is the address a new message comes from: your callsign, or one of your tactical addresses. You can pick another one while writing. Use a tactical address when replies should go to a place, like an EOC, whoever is on duty there.

**Connect every (3.49),** under the button, is the timer. Pick how often to connect to get and send mail; the line below it shows when the next connection is. Changing the time, or the way under Send/receive by, starts the wait again. With **Only when I click**, new mail waits in the Outbox too.

With a radio picked, the timer calls the last gateway that worked on that radio, and only when all of this is true. Otherwise it doesn't transmit, and the line says why:

- The gateway is starred under **Choose gateway**.
- **Automatic, ask before radio** wasn't the last automatic way picked (an unattended station doesn't ask).
- CommsUnit can use the radio now, and it isn't a TNC radio you tune by hand.

It makes one call each time; if the call fails, it waits for the next time. A station using the Control Station's shared mailbox doesn't show the timer, because the Control Station runs the sessions.

With a radio picked, the button connects to the last gateway that worked on that radio and names it, such as **Connect to KD7WDG**. **Choose gateway** opens the list. Until a gateway has worked, the button opens the list too. With **Automatic** and no internet, the button offers the last gateway that worked on any of your radios.

**Over the internet,** **Send/receive** runs a session with the Winlink servers, and the timer runs them on the schedule you set.

**By radio (3.25):** radios for Winlink are data connections in **Configuration > Radios and feeds**: packet (through Dire Wolf, on that radio's own channel), VARA FM, VARA HF and ARDOP.

1. On the Winlink page, choose the radio under **Send/receive by**, then click **Choose gateway**.
2. CommsUnit shows the Winlink gateways for that mode, nearest first, with their dial frequency and how your last session with each went. The list comes from Winlink through Pat, is refreshed daily when you're online, and is kept for working offline. **Refresh list** gets a new one.
3. Tune the radio to the gateway's frequency, then click **Connect** (or type a gateway's callsign). If the radio's push-to-talk is CAT (Icom, Kenwood, Yaesu or AnyTone AT-D578), CommsUnit tunes it for you.
4. Pat sends your outbox and fetches your mail. The status line shows the session; radio sessions can take several minutes.

- **VARA:** CommsUnit opens the VARA modem for the session, keys the radio, and passes Pat through to it. Afterwards it closes VARA, or leaves it listening if the connection keeps VARA running (3.47.1). VARA's license key is entered in VARA's own settings; the Winlink page says when VARA reports it's running unlicensed (slower).
- **ARDOP (3.75)** is an HF modem like VARA HF, and free. On your HF radio's connection, press **Change** and tick **ARDOP** on the last step. CommsUnit opens it for each session, tunes and keys the radio, and closes it after.
  - **The modem:** CommsUnit uses the one that comes with **Winlink Express**, from a copy of its own in its data folder, so Winlink Express's settings aren't touched. When Winlink Express is updated, the copy is too. Without Winlink Express, **Download ardopcf** gets a free one.
  - **ARDOP Burst** is a newer, faster kind. It comes with Winlink Express from December 2026 (a beta), not with ardopcf. Nothing needs setting: it's used when both ends have it, and the session says so.
  - **Bandwidth:** the widest it can, or 2000, 1000, 500 or 200 Hz. Narrower is slower but gets through on a weak or crowded band. The radio's filter has to be at least as wide.
  - **Drive level:** set the sound level with **Transmit tone** first, then lower this if the ALC moves more than a little.
  - It's for HF. ARDOP on FM isn't in CommsUnit yet.
- **Packet** needs APRS running.
- Radio sessions you start with Connect run whatever the settings below say.

**How mail goes out (3.26).** Until 3.74 this was a setting in Configuration > APRS and Winlink. It's now part of **Send/receive by** on the Winlink page:

- **Automatic:** CommsUnit tries the ways out in order: the internet, a post office on your LAN or mesh, VHF/UHF gateways (packet, then VARA FM), then HF (VARA HF, ARDOP). Gateways are ranked by distance and by how your sessions with them went. If a way fails, the mail waits in the outbox and CommsUnit tries the next way a few minutes later (3 to 15 minutes, growing each time).
- **Automatic, ask before radio:** the internet and a post office are used by themselves; before a radio session the Winlink page asks you to tune the radio and choose a gateway.
- **Stars (3.74):** a radio session that nobody started by clicking Connect goes only to a gateway you've starred. On the Winlink page, pick a radio, click **Choose gateway**, and click the ☆ beside a gateway. Starred ones come first in the list. Star only gateways where you've checked that automatic control is allowed for your license and band; if CommsUnit can't tune the radio, leave it tuned to that gateway. With none starred, CommsUnit asks instead (an unattended station just waits). Before 3.74 you typed in approved frequencies: those still count, and Configuration > APRS and Winlink has a button to remove them.
- **Post office,** in Configuration > APRS and Winlink: the address of an RMS Relay set up as a local post office (host:port). Automatic tries it right after the internet.
- **Working offline** (the Network page) also stops Winlink's internet sessions.

If your group assigns one gateway, pick that radio under Send/receive by and connect to the gateway once: the button remembers it. A gateway saved before 3.74 under "Always use my post office or gateway" stays in the list until you pick another way.

The line above the button says how many messages are waiting and where they will go. When only a radio path is left and no gateway is starred, a question at the top of the page offers the gateways to use.

**When the internet is down: radio-only and Message Pickup Stations (3.27).** HF gateways on Winlink's Hybrid network pass mail between themselves by radio when the internet is gone, and hold yours at the gateways you pick as your **Message Pickup Stations** (MPS).

- In **Configuration > APRS and Winlink**, under **Message Pickup Stations**, add HF gateway callsigns (no SSID) and click **Add**. Changing them needs the internet, so set them up beforehand; choose them with your group. **Check with Winlink** shows what Winlink has on file.
- When you're offline, **Automatic** adds radio-only sessions to your Message Pickup Stations (then other Hybrid gateways) after the normal HF ones.
- To run one by hand, tick **Radio-only (Hybrid network)** in the gateway list before you click **Connect**. Radio-only works on VARA and ARDOP, not packet.

**Forecast (3.85).** For VARA HF and ARDOP, the gateway list can say how well the path to each gateway should work this hour: **Good** (60 or more of 100), **Fair** (30 or more) or **Poor**. Pat works it out with VOACAP, a free program from the US government. Install it in `C:\itshfbc`, the folder it suggests, and open the list again; there's nothing to set up in CommsUnit. Pat has to be 0.19 or newer. It's an estimate for an average station: it doesn't know about your antenna, local noise, or a gateway that's off.

**Straight between two stations (3.92.0).** No gateway and no internet. Two tabs at the top of the Winlink page:

- **Call a station.** Pick a station you've called before, a linked CommsUnit, or **Another…** to type a callsign. Choose the radio and type the frequency you agreed on. CommsUnit tunes the radio if it can, listens, and calls. The two stations swap the messages addressed to each other. The right side shows what will go.
  - They have to be listening, in CommsUnit, Winlink Express (Peer-to-Peer) or another Winlink program.
  - Only messages with that one station as the address go this way.
  - **Send directly only**, when you write a message, keeps it for a direct call. It never goes out by a gateway or the internet.
  - **A linked CommsUnit** gets its mail over the link, straight into its Winlink Inbox, and nothing is transmitted. **Send by radio anyway** calls it by radio instead, for an exercise. The other station needs 3.92.0 or newer, and a Winlink mailbox of its own.
- **Let stations call me.** Choose a radio and a frequency, and turn it on. Other stations can leave mail for you and pick up what you have for them. **Who connected** lists them.
  - It turns off by itself after 4 hours, unless you choose 12 hours or Never, and when the operator who turned it on signs out.
  - Your station transmits to answer a call, so you're the control operator while it's on. Only the operator at this computer can turn it on.
  - With VARA or ARDOP the modem stays open and keeps the radio, so WSJT-X and other programs can't use it until you turn this off. It pauses during your own Winlink sessions. The APRS radio can't be used for this: it has to stay on its own frequency.

**Forms by Winlink.** On any form, choose **Winlink** under **Send to**. The message has the form written out as text, for anyone, and the form itself attached (3.73.0: in Winlink's own format where Winlink has that form, so Winlink Express opens it too). When one arrives, **Open the form** next to the attachment puts it with your received forms.

**Check sign-in** (called Test Winlink before 3.92.0), in **Configuration > APRS and Winlink > Winlink**, checks your callsign, Pat, the password, the server and the login, and says what to do about a step that fails. It uses the internet and transmits nothing. Your Outbox stays where it is, and new mail stays at Winlink (3.85). With mail waiting, the login step takes a minute or so longer. An older Pat may take the mail in anyway. **Test by radio…** next to a radio takes you to the Winlink page to make a real connection.

**CAT tuning (3.27).** Before a radio session, CommsUnit tunes a Winlink data radio whose push-to-talk is set to CAT (Icom CI-V, Kenwood or Yaesu) to the gateway's dial frequency. Pat doesn't retune the radio itself. If a tune fails, the session stops before anything is sent. The APRS radio is retuned only if you turn on sharing it (below).

**AnyTone AT-D578.** With Digirig's "with CAT" (UART) cable, choose **CAT command** and **AnyTone AT-D578 (UART cable)** for the data radio. Keep side A in VFO mode, on analog FM and simplex, with **Hand Type** at **Uart-Det**. The front panel locks for a few seconds while CommsUnit tunes. CommsUnit reads the frequency back from the radio; if it isn't right, the session stops before anything is sent and says why. Power, bandwidth and tone stay as you set them on the radio. Protocol notes are in [ANYTONE-D578-CAT.md](ANYTONE-D578-CAT.md). Also set these on the radio, going by the names because menu numbers differ between firmware versions (3.46.3): **Menu › Settings › Radio Set › Speaker Mode › Mic Spk** (receive sound goes to the Digirig only in this mode), **Ana Sq Level › An SQ OFF** (keeps the squelch open so the start of a packet isn't cut off), and if there's no sound, check that **Mic Spk Set** is on channel A.

**Winlink on the APRS radio (3.28, 3.29).** For a station with one radio. In **Configuration > Radios and feeds**, on the **APRS** card, tick **Winlink packet too (shares the radio)**, **Winlink VARA FM too (hands over the sound card)**, or both, and check **APRS frequency to go back to** (144.390 to start with). The APRS radio needs CAT push to talk (Icom, Kenwood, Yaesu or AnyTone AT-D578). **Packet on the APRS radio** and **VARA FM on the APRS radio** then appear under **Send/receive by**. For each session:

1. CommsUnit pauses all APRS transmitting. The status button says **APRS is paused**, and its list says for how long.
2. It tunes the radio to the gateway over CAT. For packet the session runs through Dire Wolf. For VARA FM, Dire Wolf stops so VARA can have the sound card (APRS receive pauses too), and CommsUnit keeps the radio's COM port for tuning and push to talk.
3. It tunes the radio back to the APRS frequency, starts Dire Wolf again if it stopped, and turns APRS on again.

**Winlink packet on a KISS or Bluetooth TNC (3.31).** A KISS TNC only passes frames, so CommsUnit does the connected-packet part itself (AX.25: connecting, numbering and acknowledging frames, resending what wasn't heard) and offers it to Pat and the packet terminal the way Dire Wolf does, on AGWPE port 8010. Since 3.32 a TNC connection has one function: CommsUnit can't tune a radio on a TNC, so the 3.31 "you tune the radio by hand" option is gone, and updating to 3.32 turns it off (the Connections page says so once).

**VARA FM for the APRS radio** is a copy of VARA FM with its own settings, so a VARA FM you use with another radio is left alone. Since 3.47.1 ticking **Winlink VARA FM borrows it** is all it takes: CommsUnit makes the copy from the VARA FM you installed, sets its ports and the APRS radio's sound card, turns its own push to talk off, and updates it when you install a newer VARA FM. Pick **FM System** on the APRS card (3.56): **NARROW** for a mic jack or 1200 cable, **WIDE** only with a 9600 data port. **As set in VARA** leaves it as it is in VARA's own window and shows which that is. A change applies the next time CommsUnit opens VARA FM. **Open its settings** opens VARA FM itself, where you set the drive level under **Settings > SoundCard**. Close it when you're done.

**If something goes wrong:** before a session CommsUnit notes that it started. If CommsUnit or the PC stops mid-session, the next start keeps APRS off, closes the VARA copy and puts the radio back on the APRS frequency by itself. If the radio can't be put back, APRS transmitting stays off, even across restarts, the chip turns to **APRS off: radio not back**, and the Winlink page says why: put the radio back yourself or fix its CAT connection, then click **Try again**. Only gateways from the list are offered on the APRS radio (no typed callsigns or peer-to-peer). Automatic uses it only on your approved frequencies.

#### Sharing the mailbox through the Control Station

While a linked station is **Control Station**, its mailbox is every linked station's mailbox:

- **Everyone sees the same folders.** A green chip shows who else has a message open.
- **One reply at a time.** Clicking **Reply** claims the message: an **Owner** chip shows who is replying, and **Reply** is off at the other stations.
- **The claim ends** when the reply is sent, when it's cancelled, or after 10 minutes with no typing. The Control Station can also **Release claim** on a stuck one.
- **After a reply is sent,** every station sees it under the message, and anyone can reply again the same way.
- **Any linked station can send.** Its messages wait under **Waiting for review** until the Control Station clicks **Approve and send** or **Decline** (the note goes back with it). Approved messages go out under the Control Station's callsign or tactical address. This lets EOC staff without a license send through the Control Station.
- **The Control Station's computer holds the mailbox and runs the sessions.** If the Control Station moves to another station, that station's mailbox becomes the shared one.

---

## 6. The map

The map shows everything CommsUnit hears, on OpenStreetMap.

### On the map itself

- **+ / −:** zoom. The mouse wheel does too, one level at a time.
- **Full screen** (the small button under the zoom buttons): fills the screen with just the map. Press it again, or Esc, to exit.
- **Full window** (the button under full screen): fills the CommsUnit window with the map, leaving the rest of the screen and the taskbar alone. All the map's controls stay. Press it again, or Esc, to go back. CommsUnit remembers it, so the map opens full window next time.
- **List:** opens the [List window](#the-list-window).
- **Favorites (3.60)** (along the bottom since 3.63): one click turns a layer on or off. They start as APRS, Aircraft, Ships, Radar and Dark; choose your own with the stars in Layers.
- **Layers** (top right): everything about what the map shows. See [Layers](#layers).
- **Keyboard (3.60):** with the map selected, the arrows move it, **+** and **−** zoom, **L** opens Layers, **O** adds an object (then **Enter** puts it at the center), and **Tab** goes from symbol to symbol.
- **Add object** (top right): place a new APRS object. See [Your own objects](#your-own-objects).
- **Weather alert** (top center): appears when a warning, watch or advisory covers your station.

### Layers

The map fills the window (3.60). **Layers**, at its top right, opens a panel over it with five tabs: **APRS, Aircraft, Marine, Weather** and **Map**. The **star** beside a switch keeps that switch at the bottom of the map. **Close**, Esc or **L** puts the panel away. Every choice is remembered.

**Color key**, at the lower right, is a switch like the ones along the bottom: click it to show or hide what the colors mean (3.63.2).

**APRS**

| Control | What it does |
|---|---|
| Show | Heard on the radio, from APRS-IS (internet), or both. |
| APRS-IS area | How far around your station to show APRS-IS traffic: 15 to 1,000 miles, or a custom distance. |
| My station / My label | Show or hide your own dot, and your callsign next to it. |
| APRS (stations and objects) | Show or hide everything from APRS, by radio or internet: stations, gateways, digipeaters, weather stations, objects and their tracks. Aircraft, ships, buoys and the weather layers stay. Something you focus on still shows. |
| Names (3.62) | The names next to stations and objects, your own objects too. |
| Night lights | Vehicle headlights, porch lights and lit buildings at night (on by default). See [Night lights](#night-lights). |
| Light brightness | How bright the lights on APRS symbols are: aircraft strobes and beacons, repeater tower lights, emergency vehicle light bars and night lights. |
| Remove after | Stations and objects fade at half this time and disappear after it (default 2 hours, or Never). Your own objects always stay. |
| Clear all tracks | Turns off every track you've turned on. |

**The show/hide switches only change what's on the map.** Hidden APRS stations, aircraft and ships keep being collected, so turning a switch back on shows everything at once, and the List and alerts still see them. To stop collecting aircraft or ships, choose **Off** for them in Configuration, or press **Remove** on their card under **Configuration > Radios and feeds** (3.76.0). Both take effect right away; there's nothing to save.

**Windows animation effects.** When Settings > Accessibility > Visual effects > Animation effects is off in Windows, lights and flashing symbols stand still, and a note above the map says so. **Animate anyway** turns the motion back on in CommsUnit only.

**Aircraft:** Aircraft, Names (flight or tail number, and altitude), Aircraft lights, Light brightness, Navigation lights, Contrails. See [Aircraft](#8-aircraft).

**Drones:** Drones, Names, Drone pilots. See [Drones](#drones-remote-id).

**Marine:** Ships, Names, Running lights, Buoys and lights, Names, Light flashing, Light brightness. See [Ships](#9-ships-ferries-buoys-and-lights).

**Weather:** Weather radar, Snow in its own colors, Radar strength, Play, Snow on the ground, Snow strength, Town names, Lightning, Lightning strength, Lightning distance, Warnings, Weather labels. See [Weather and lightning](#10-weather-and-lightning).

**Map**

| Control | What it does |
|---|---|
| Show all | Zooms to fit everything. |
| Zoom to new stations | Moves the map to newly heard stations. |
| Group crowded symbols | Combines nearby stations and objects into numbered circles when zoomed out. Click one to zoom in. Aircraft, ships and your own objects aren't grouped. |
| All names (3.62) | Turns every Names switch, and My label, on or off at once. A dash means some are on. Hiding a source, such as ships, hides its names too. Emergencies, and most tagged or highlighted aircraft and ships, show their names either way. |
| Size / Zoom scaling | How big symbols are, and how much they shrink as you zoom out. |
| Map | Fades the map background so stations, aircraft and ships stand out. |
| Dark map | The same map in dark colors. |
| Pop out | Opens the map in its own window. |

### Finding things, and showing only what you searched for

**Tools**, on the left of the map, holds **Geofences**, **List**, **Weather** and **Address** (3.63). Click it to open them; picking one, or clicking the map, rolls them up again.

**Tools > List** opens a window listing stations, objects, aircraft and ships. Type in its box to find a callsign, object name, tail number, ship name or MMSI; click a result to go to it. Tick **Show only matches on the map** to hide everything that doesn't match the search, for example every unit except the ones you're tracking. Untick it, or clear the search, to show everything again.

### Highlighting, on every linked map

**Highlight** in any station's, object's, aircraft's or ship's window puts flashing yellow rings around it, with an optional note. On linked CommsUnits the highlight shows on every map, and the window says who did it and when, for example "Highlighted by Field 1 (WA7JH-2) 13:05". Highlighted items go to the top of the List.

- **Remove highlight** clears it on every map, from any station. Each station's log records who highlighted or cleared what.
- A station that was offline catches up when it reconnects, including highlights that were cleared while it was gone.
- An item that leaves the map takes its rings with it.
- Without links, highlights work the same way on your own map.

### Weather stations window

**Tools > Weather** opens a table of every weather station on the map: distance, temperature (its dot uses the same colors as the weather station icons), wind and direction, gust, humidity, pressure, rain in the last hour, 24 hours and since midnight, and when and how it was last heard (Radio, APRS-IS or the linked station that heard it).

- Click a column to sort; distance is the default. Type in the box to find a station or place.
- **Units** switches between °F, mph and inches and °C, km/h and mm.
- Stations not heard for 2 hours are dimmed. A dash means the station doesn't report that value.
- Click a row to go to the station. **Download CSV** saves the table.
- Drag the window by its title bar, and resize it from the corner.

### Drawing areas and routes

**Draw**, under **Add object** on the map, makes an APRS area or line object that other stations see as a shape, for example a fire perimeter, a closed road or an evacuation route.

1. Choose the shape and color:
   - **Box, circle, ellipse or triangle,** outlined or filled, in 16 colors. Click two points (corners, or center then edge).
   - **Line**, or **Corridor** (a line with a width in miles on each side). Click both ends.
   - **Area with up to 23 corners** or **Route with up to 23 points,** in red, yellow, blue or green, solid or dashed. Click each point, then **Finish**.
2. Name it and add a comment in the object window, then **Save**. It goes out like any other object, on the same schedule.

Boxes, circles, ellipses, triangles, lines and corridors are standard APRS area objects (symbol `\l`). Areas and routes with more points use the APRS multiline format, the one the National Weather Service uses for warning polygons. CommsUnit shows both kinds when it hears them. Xastir shows both; aprs.fi shows neither and plots the object as a point.

Editing a drawing keeps its shape; drag its marker to move it.

Drawing works on the full screen map too. While you draw, clicks on stations and objects add a point instead of opening them.

### Finding an address

**Tools > Address** on the map finds a street address and marks it, even with no internet.

- **Type** a number and street, in any order, with or without the city: `6962 Treemont Ln NE`, `treemont 6962`. "Avenue" finds AVE, "northeast" finds NE, and directions (N, NE, SW…) are ignored when the address file doesn't have them. Results come as you type.
- **Click a result** (or press Enter for the first one) to zoom there and mark it. The marker's window has **Place an object here**, which opens a new object at that spot with the address as its comment, and **Clear**.
- **Search online** (or Enter when nothing is saved for it) asks OpenStreetMap's Nominatim, one search at a time, never as you type, as its usage policy asks. A linked station without internet asks through the services host. Don't type anything confidential: online searches go to OpenStreetMap's server.

The addresses come from **Configuration, Address search**:

- **Download from OpenAddresses.** OpenAddresses gathers the address points that counties and cities publish. It needs your own free key: make an account at batch.openaddresses.io and copy a key from Profile, Tokens. Choose your state and **Show areas**: counties within about 40 km of your station are ticked. **Download the ticked areas.** Each area keeps the license its county or city publishes it under; the list shows it. Saved areas are checked for newer versions monthly.
- **More areas later:** once you have addresses saved, the download and file sections roll up. **+ Add an area** under your list opens them again, to add a neighboring county or another state. Areas you already have are marked **saved** in the list.
- **Add your own file:** a county's or agency's address points as GeoJSON or CSV (a .gz is fine), with latitude and longitude. Match the columns (full address, or number and street; unit, city, ZIP); if the file has a status column, untick historical or retired addresses. Kitsap County's Site Address Points, from its open data site, works this way.
- **Linked stations** get the services host's address files over the links in the background, like the FAA registry. **Remove** on one of those keeps it from coming back.
- **Coverage:** some counties don't publish address points, and OpenStreetMap's own addresses are thin in rural areas. Search for a few addresses you know before relying on it.

### Geofences

**Geofences** (on the map, under **Tools**) alert you when something you watch enters a zone, leaves it, or stays in it longer than a set time. CommsUnit checks aircraft, ships and drones every 2 seconds and stations and objects every 10, also with no window open and when it runs as a Windows service.

1. Click **Tools > Geofences**, then **New geofence**, and give it a name.
2. Choose the zone:
   - **A circle:** click **Pick the center on the map**, click the map, and set the radius.
   - **An area I draw:** click **Draw it on the map**, click the corners, then **Finish** (**Undo** takes back a corner).
   - **A drawing on the map:** one of the areas or lines drawn on the map, yours or heard from another station. If it moves or changes, the zone follows it. Its outline shows in amber. If the drawing isn't on the map, the list of geofences says so, and nothing is watched until it's back.
3. Choose what to watch: **Stations**, **Objects**, **Aircraft**, **Ships** and **Drones**, and optionally **only these** calls or names (tactical names work too; `*` matches any characters, for example `MEDIC*`).
   - **Aircraft and drones only below** so many feet (3.52) skips traffic passing high overhead. It's the altitude they send, not height above the ground, and one that sends none still counts.
4. Choose when to alert: **It enters**, **It leaves**, **It stays longer than** so many minutes.
   - **Share with linked CommsUnits (3.96)** puts it on their maps too, with your station's name. See below.
5. Choose how: **On screen, with a sound**, **Tell linked stations** (as CommsUnit chat), and an **APRS message to** a call.
   - The sound is a soft two-note chime, not the aircraft emergency alarm (3.48): rising when something enters, falling when it leaves, and the same note twice when it stays too long. **Test** plays all three. Its volume follows the emergency alarm's volume slider. Several alerts at once play one after another, up to three (3.53).

Zones show on the map as dashed amber outlines. What's already inside when you save doesn't alert; changes from then on do.

**Shared geofences (3.96).** With **Share with linked CommsUnits** ticked, which it is at first for a new one on a linked station, a geofence shows on every linked map, with who made it. Changes follow, and so does deleting it. Only the station that made it can change it. The others find it in the Geofences window under **From linked CommsUnits**, with **Alert here too**, off at first: it alerts there on screen, with a sound. An APRS message or a chat message only comes from the station that made it. Geofences go over the links, never to APRS. Geofences made before 3.96 aren't shared until you tick the box. Both CommsUnits need 3.96 or newer.

**What to expect (3.52)**

- **First heard inside:** an aircraft, ship or drone that's already in the zone when CommsUnit first hears it alerts as "first heard inside", if the geofence alerts on entering. For the first minute after CommsUnit starts (6 minutes for ships), what it hears first is only noted.
- **On the edge:** something has to be 50 meters outside, or 200 feet above the altitude limit, before it has left.
- **Lost signals:** something that goes quiet hasn't left. An aircraft or drone heard again within 10 minutes is still on the same visit.
- Alerts depend on reception, so don't rely on one as the only notice of an arrival.

 Each alert pops up at the bottom right with **Show**, and the **Recent alerts** list keeps the last ones. Untick a geofence in the list to turn it off for now.

### History playback

CommsUnit keeps every position it hears (from its radio, APRS-IS and linked stations), with each object's symbol and comment, for 7 days. Aircraft and ships are kept every 15 and 30 seconds.

1. Click a station, object, aircraft or ship and choose **History**. A time bar opens at the top of the map.
2. **Play** moves it along its track as it happened, at 1× to 300×. Its label shows its comment at that moment, and "removed" when it was killed. Drag the slider to jump to a time.
3. Add more with **History** in other windows to watch them together, for example a road-closure object and the unit responding to it. **×** takes one out.
4. Choose how far back (last hour to 7 days). **GPX** and **CSV** save what's shown.
5. **Close** returns to the live map. While something is being played back, its live marker is hidden so the two don't overlap.

### Info windows

Click anything on the map to open its window. Depending on what it is, you'll find:

- **Follow:** highlights its track in yellow. **Keep it centered** keeps the map on it; dragging the map turns that off.
- **Focus:** hides everything else. **Show everything** brings it back.
- **Show track / Hide track:** draws its recent path. CommsUnit keeps collecting positions either way, so the track appears at once.
- **Hide on map:** hides a station and every object it sends. Hidden stations are listed above the map, with a link to show them again.
- **Send message** and **Ask**, plus a link to aprs.fi.
- **Highlight:** yellow rings on an aircraft or ship.
- **Time rings:** see [Time rings](#time-rings).
- **Send to APRS:** see [Sending aircraft to APRS](#sending-aircraft-to-aprs) and [Sending ships to APRS](#sending-ships-to-aprs).
- **Kill:** removes an object your station sent (see [Your own objects](#your-own-objects)).
- **Edit** and **Remove everywhere** (objects from other stations): see [Changing other stations' objects](#changing-other-stations-objects).
- **History:** plays back where it went and what changed. See [History playback](#history-playback).
- **Flash lights:** turns a vehicle's light bar on or off by hand.
- **Name and type:** your own name and type for a ship. See [Ships](#9-ships-ferries-buoys-and-lights).

**What's on a card (3.97).** Click anything on the map for its card. On top: its name, what it is, what it says, its speed and heading, and when it was last heard. Below that are three buttons: **Follow**, the one used most for that kind of thing (**Edit**, **Send to APRS** or **Message**) and **History**. The rest is rolled up; click a heading to open it:

- **Events** shows the events it's in, and has the ticks to change them.
- **Actions** has the other buttons. **Remove everywhere** or **Kill** is the last one, in red.
- **Details** has the rest of the facts, the APRS and repeater lines, and the symbol.

A card opens the way you left the last one of its kind: objects, stations, ships and aircraft each have their own. Buoys and drones open with Details showing at first.

Station and object windows show CommsUnit's drawing and the standard APRS symbol with its name and code, for example "APRS symbol: Police (/P)".

### Time rings

**Time rings** in an aircraft's or ship's window draws rings showing how far it gets at its current speed.

- **Aircraft:** rings at 1, 2 and 5 minutes. **Ships:** rings at 5, 10 and 15 minutes.
- **Labels:** each ring is labeled with its time; the first is solid and the others dashed.
- **Moving:** the rings follow it as it moves and resize when its speed changes. They appear once it reports a speed of at least 1 knot.
- **Several at once:** turn them on for as many aircraft and ships as you like; each gets its own color.
- **Turning off:** **Hide time rings** in its window. They also go away when it drops off the map.

### The List window

The List window shows stations by callsign, aircraft by tail number, and ships by name, in groups you can open and close, with a search box.

- **Find something:** click a row to go to it on the map.
- **Tags:** tagged aircraft and ships (Coast Guard, law enforcement, firefighting, medical, search and rescue, ferry, highlighted) are listed first, with emergencies at the very top. Search finds tags too, for example "coast", "ferry" or "emergency". An aircraft's window says who marked it (3.73.0): your tag, with **Remove**, a linked station's tag, the owner's name, or its callsign or address.
- **Moving it:** drag it by its title bar and resize it from the corner. It remembers where you left it and follows the map's filters. It opens clear of the zoom and **Tools** buttons (3.82).

### Map packs: a whole area without internet

*New in 3.52.* A map pack is one file with the map of a whole area, for example a county. With one loaded, the map works without internet even where you've never looked. The shared map, the screen saver and the Roku use it too.

**Get a map (one button, 3.94.0):** under **Configuration > This computer > Map pack**, open **Get a map** and pick an area: your county (in the US), 50 miles around your station, what the Map page last showed, or a box you drag on the map. CommsUnit shows the size first. Press **Get this map**. The first time, it also gets Protomaps' free pmtiles program.

**My maps** lists the maps on this computer. All of them together make one map. For each one:

- **Keep it up to date:** about once a month, while there's internet, CommsUnit gets a new one by itself. The old one stays until the new one is checked. It never does this by itself on a connection Windows marks as metered, such as a phone's hotspot: the list says **Update waiting**, and **Update now** gets it anyway.
- **Offer it to linked CommsUnits:** they're asked if they want a copy.
- **Remove** deletes the file from this computer.

**Maps from linked CommsUnits (3.94.0):** when a directly linked CommsUnit has a map you don't, the Map page says so, with its size and about how long it takes. Press **Keep a copy** or **Not now**. You're asked once for each map. It stays listed under **My maps > At linked CommsUnits** while that CommsUnit is connected. Both ends need 3.94.0.

- Maps are copied one at a time across all linked CommsUnits, in small pieces with pauses between them, so messages and forms go first. On a busy network it slows down.
- If the link drops or you press **Stop**, the copy goes on later from where it was.
- When several linked CommsUnits have the same map, one downloads the new one and the others copy it.
- Under **Sharing maps** you can stop offering yours, and stop being asked.

**Use a map file you already have:** at the bottom of **My maps**, choose the file with **Browse** and press **Save**. The file stays where it is, so keep it on a drive that's always there. It isn't updated or offered to others.

Choose when the maps are used:

- **Without internet, for places with no saved map:** the usual map as always, and your maps where there would be a blank.
- **Always, wherever they have a map:** the same look everywhere, with or without internet.

**Files it reads**

- **.pmtiles** with Protomaps' vector map, which CommsUnit draws itself in OpenStreetMap's colors, sharp at every zoom. It marks hospitals, fire and police stations, ferry terminals and airports.
- **.pmtiles** or **.mbtiles** made of pictures (PNG, JPEG or WebP). These get blurry closer in than the file goes, and WebP stops there and stays light on a dark Roku or shared map. .mbtiles needs Windows 10 or later. A vector map in an .mbtiles file isn't supported.

The map data is from OpenStreetMap, prepared by [Protomaps](https://docs.protomaps.com/guide/getting-started), a free service.

### Map tiles are saved

Map pieces you look at are saved and reused for at least 7 days, then checked with OpenStreetMap for changes.

- **Offline,** saved pieces are shown however old they are.
- **Areas you haven't viewed** aren't downloaded ahead of time, because OpenStreetMap doesn't allow that. Use a [map pack](#map-packs-a-whole-area-without-internet) for those.
- **Cleanup:** pieces not used for 90 days are deleted.

### Sharing the map with other screens

**Configuration > This computer > Share the map** puts a live, **view-only** copy of the map on your local network (LAN, AREDN mesh or VPN), for phones, tablets, laptops or a wall TV.

1. Tick **Share a view-only map on this network**. CommsUnit shows the address to open (for example `http://192.168.1.20:8750/`) and a six-digit **PIN**.
2. On the other device, open that address in a browser and enter the PIN. The browser remembers it.
3. If the other device can't open it, click **Allow through Windows Firewall** (it allows the port on private networks only) and make sure the network is set to **Private** in Windows.

What viewers get: stations and objects heard by radio, by internet and from linked stations, your own objects, drawings, aircraft, ships, and buoys and lights, refreshed every 5 seconds. Everything is drawn as on CommsUnit's own map, lights included: aircraft strobes, beacons, nav and landing lights, light bars on emergency vehicles, ships' running lights, and buoys flashing in their own patterns. **Show** chooses the dark map, labels, APRS stations, APRS objects, **From APRS-IS** (3.40: untick it to show only what was heard by radio, here or by a linked station), aircraft, ships, buoys and lights, drawings and **Animations** (off: lights shine steadily; a device set to reduce motion gets them steady too); each browser remembers its own choices. **Home** goes back to your station. Tap anything for its details. What they don't get: settings, messages, forms, passcodes, or any way to change something or transmit; the shared map answers nothing but the map.

- **Show stations heard in the last** sets how long a station stays on the shared map (2 hours unless you change it).
- **Weather map (3.59.1):** under **Show**, each viewer can turn on **Radar**, **Snow in its own colors** and **Snow on the ground**, with a strength for the radar and the snow. All are off at first. **Town names** keeps the map's names readable over them, and a key at the lower left explains the colors.
- **New screens start with** sets what a browser or Roku shows the first time (dark map, labels, APRS stations, objects, From APRS-IS, aircraft, ships, buoys and lights, drawings, animations). Each screen then keeps its own choices.
- **New PIN** shuts out every screen using the old one. **Port** is 8750 unless you change it.
- Untick the box to stop sharing.

### The map as your screen saver

**Screen saver**, under Share the map, shows the live map full screen when the computer sits idle (after 1 minute to 1 hour, your choice), and keeps it updating. A key, a click or moving the mouse ends it, and Windows asks for your password, so the computer stays locked. Against burn-in (3.48), the screen saver always uses the dark map, has no fixed buttons or pills (just the clock, dimmed, local time and UTC, which fades to a new place every minute), drifts the map slowly about 60 pixels each way, dims after 10 minutes (an aircraft emergency brings it back), and every 15 minutes zooms in one level for 3 minutes. Share the map has to be on. CommsUnit sets it in Windows for you (it's listed in Windows' screen saver settings as **CommsUnit Map**), and turning it off puts back the screen saver you had before. If you lock the computer yourself (Windows key + L), Windows shows its lock screen; whether the screen saver then takes over after the idle time depends on Windows' settings. If your organization sets the screen saver, Windows may ignore this one. On a computer where CommsUnit runs as a Windows service, the tray icon sets it for whoever is signed in, so the tray icon has to be on.

### The map on a Roku TV

Rokus don't have a web browser, so CommsUnit has its own Roku channel, **CommsUnit Map**. It draws the same view-only map on the TV with nothing else plugged in. Share the map has to be on, because the channel reads from it.

1. **Turn on the Roku's developer mode** (one time). On the Roku remote press **Home** three times, **Up** twice, then **Right, Left, Right, Left, Right**. Choose **Enable installer and restart**, agree to the terms, and set a developer password. The Roku restarts.
2. In **Configuration > This computer > Share the map > Roku TV**, press **Find Rokus** (3.96) and pick yours. It shows each Roku's name, model and address, and whether its developer mode is on. If yours isn't found, type its IP address: on the Roku, **Settings > Network > About**. A Roku on a guest network can't be found.
3. Type the developer password, and click **Install on Roku**. CommsUnit Map opens on the TV and stays on the Roku's home screen.

On the TV: **arrows** move the map, **fast forward** zooms in, **rewind** zooms out, **OK** goes back home, **Play/Pause** (or **\***) opens **Show on the map**: the dark map, labels, APRS stations, APRS objects, From APRS-IS, aircraft, ships, buoys and lights, drawings, **Animations** and **Keep the TV awake** (up and down to choose, OK to turn on or off, Back or Play/Pause to close; the Roku remembers them). Some Rokus keep **\*** for their own sound menu, so Play/Pause is the sure way in. **Back** leaves the channel. Stations, aircraft, ships and buoys use the same icons as CommsUnit's own map, with their lights: aircraft strobes and red beacons flash, nav lights shine, landing lights come on as an aircraft comes in low (with wig-wag lights on final), ships show running lights under way and anchor lights when stopped, and buoys and lights flash in their own colors and patterns. Turn off **Animations** if an older Roku struggles; the lights then shine steadily.

- If the TV says it **can't reach CommsUnit**, it says why and which address it's using. Check that Share the map is on, click **Allow through Windows Firewall** on that computer, and if the computer has more than one network address (a VPN, for example), choose the right one under **The Roku reads the map from** and install again.

- The channel has this computer's address, the port and the PIN built in. After **New PIN**, a new port, or if this computer's address changes, click **Install on Roku** again.
- **Download the channel** saves the same zip, to install it yourself from the Roku's own developer page (open the Roku's IP address in a browser, sign in as `rokudev` with the developer password, and upload the zip).
- **Keep the TV awake** is on at first, so the Roku's screensaver doesn't cover the map. Turn it off to let the screensaver work as usual. To guard against burn-in on a TV left on all day, the text in the top and bottom bars moves a few pixels every few minutes.
- **Clock (3.70):** the same clock as on CommsUnit's map, at the top in the middle: green local time with seconds, and white UTC under it. It follows CommsUnit's 12- or 24-hour, UTC and Off settings. Clocks you added for other time zones don't show on the Roku. Install on Roku again to get it.
- **Weather (3.48; under the clock since 3.70):** with a Tempest set up in CommsUnit, its readings show below the clock: temperature, humidity, wind and gusts, rain today (with the rate while it's raining), lightning in the last 30 minutes, and pressure with its 3-hour trend. It takes more lines when there's more to show, and stays when the clock is off. Units follow **Show distances in** (miles: °F, mph, inches, inHg; kilometers: °C, km/h, mm, hPa). **Weather** on the menu turns it off. When the bars fade, the temperature, wind and rain ride along under the small moving clock.
- **Weather map (3.59)** on the menu opens a page of its own: **Radar**, **Radar strength**, **Snow in its own colors**, **Snow on the ground** and **Snow strength** (25, 50, 75 or 100%). **OK** changes a setting and **Back** returns to the menu. The TV remembers your choices. The colors are explained at the lower left, and fade with the bars. Aircraft, ships and stations draw on top. New radar loads out of sight every 5 minutes and replaces the old picture once it has arrived (3.60.2). Install on Roku again to get it.
- **Dim (3.50)** is on the same menu, for a bedroom or a dark room. **OK** steps through Off, 50, 70, 85 and 95%, and it starts right away. It dims the whole picture, the bars and the clock too, and stays until you change it: pressing a button doesn't brighten it, and neither does an aircraft emergency. The menu stays a little brighter so you can read it. The channel always opens at full brightness, and the first **OK** on Dim goes straight back to the level you used last (3.59). CommsUnit can't turn down the TV's backlight, so if the screen still glows, lower the backlight in the TV's own picture settings. Install on Roku again to get it.

- **Burn-in protection (3.48)** is on the same menu, on at first. The whole map drifts slowly, about 60 pixels each way, a small step every minute; a minute after the last button the top and bottom bars fade away (any button brings them back, and so does losing touch with CommsUnit); after 10 minutes without the remote the picture dims, unless **Dim** is on (an aircraft emergency brings it back to full); and every 15 minutes the map zooms in one level for 3 minutes, so coastlines, roads and labels don't stay on the same pixels. It greatly reduces burn-in; nothing in software can rule it out on an OLED or plasma TV left on all day. Install on Roku again to get it.
- A Roku holds one developer channel at a time; installing another one replaces CommsUnit Map.
- **Ambient sound**, the last item on **Show on the map** (Play/Pause), is for rest or sleep, and starts off each time the channel opens. The TV plays the sound of surf, and now and then, far off and soft behind it, a ship's horn or an airliner passing (since 3.71). They come at random, a few minutes apart, whether or not there are ships or aircraft on the map. The TV's own volume sets how loud. The sounds are made by CommsUnit, not recordings, and come from CommsUnit as one stream; if CommsUnit can't be reached, the Roku plays surf alone until it can. Install the channel again after updating to get it.

---

## 7. APRS stations and objects on the map

### Symbols and drawings

Stations and objects use the full APRS symbol set. Nearly all of it is drawn in CommsUnit's own style (3.67), to read well at map size on the dark and light maps. The standard picture (the aprs.fi set by OH7LZB) stays for logos and emblems, such as the Red Cross. The Roku shows the same icons since 3.71, standing still and without lit windows at night. What goes out on the air is the same symbol code as always, so other programs show their own picture for it.

- **Both pictures:** a station's or object's window shows CommsUnit's drawing, and under the name the standard symbol with its name and code. When you choose a symbol (the setup guide, Station, Beacon and Add object), each box shows CommsUnit's drawing on the left and the standard one on the right.
- **Buildings** (house, hospital, fire station, school and others): their windows light up at night. **Light brightness** under APRS sets the glow.
- **ATVs, snowmobiles, canoes and boats** turn to the direction they're going, like the vehicles.
- **Overlays:** a letter or number shows inside circles, squares, triangles and diamonds, and in the lower right corner of the others.
- **Wreck or obstruction (`\x`)** is drawn as a road closed sign.

These do more:

- **Vehicles,** drawn from above and turned to the direction they're going. Parked, they keep their last heading. This covers the car, police car, ambulance, fire truck, jeep, pickup, SUV, van, bus, RV, semi, work vehicle, tractor, motorcycle, bicycle and train.
- **Aircraft symbols** (helicopter, small and large aircraft, glider, balloon), drawn like the map's aircraft and turned to their course.
- **Repeater towers (`/r`):** a painted lattice tower lit to FAA rules.
  - By day, a white strobe on top.
  - At night, a red beacon and side markers.
  - Each tower flashes on its own timing.
  - Towers that would overlap when you zoom out are drawn as one tower. Click it to see them all and pick one.
- **Objects and items** appear under their own names, not as the station that sent them. Removed (killed) objects disappear.

### Who sends it to APRS

**Events (3.87).** An event is a name and a color for things on the map that belong together, such as a race or a search. It isn't an incident: it holds no forms.

- **Put something in an event:** click it on the map and tick the event, or **New event…** to make one. One thing can be in several. The circle around it has a color for each event it's in. For your own objects, the ticks are in the object's window.
- **Tools, Events** lists them. Pick one to see only what belongs to it, on your map only. **Showing only** at the top says so, with **Show everything** to go back. Anything else is hidden while you do, aircraft with an emergency included; their alerts still come.
- **Change** gives the picked event another name or color. **Finish this event** takes it away at every linked CommsUnit. What was in it stays on the map.
- **Linked CommsUnits** with 3.87.0 or newer get the same events and what's in them, and anyone can change them. A station that was off catches up. The later change wins.
- Nothing about events goes to APRS. They aren't on the shared map or the Roku.

**Earthquakes (3.88).** **Tools, Earthquakes** on the map, then **Show earthquakes**. They come from the US Geological Survey (USGS) over the internet, about once a minute, and through the services host when this computer has no internet of its own. They're off until you turn them on.

- **On the map:** the last 7 days. A bigger circle is a stronger earthquake. Red is the last hour, orange the last day, gray older. Click one for its card.
- **Smallest to show** and **How far away** change only your own map. Distances are from your station's location.
- **Alert me** shows a notice on any page, with a sound, for a 4.0 or stronger within 100 miles in the last hour. The sound follows the aircraft emergency sound setting.
- **Send to APRS** on the card sends it for 2 hours with the APRS Earthquake symbol, such as `EQ-1748`, `M4.2 14 mi deep 1748 local, USGS`. Then it's removed from everybody's map. **Stop sending** removes it sooner.
- **Send to APRS automatically** is **Never** until you choose a strength (3.0, 4.0, 5.0 or 6.0) and a distance (50, 100 or 300 miles). Only earthquakes after you turn it on go out, and only within an hour of happening. Each goes out from one station: linked CommsUnits first compare, which takes about half a minute. Three at a time at most, strongest first: a stronger new one takes the place of the weakest automatic one.
- **Send** is how they go out: by radio (the first choice), on the internet or both.
- **The rules for objects hold:** the Control Station approves them if you have one, one station sends in each area, they slow down to once every 30 minutes, they wait during Winlink, and nothing goes out in presentation mode. Somebody signed in as Support never sends automatically.
- When USGS changes the strength by 0.3 or more, the object is updated. When USGS withdraws the earthquake, the object is removed.
- Don't rely on this for safety: the first report takes a few minutes, and the alert needs the internet.

The **To APRS** line in the window of an object, aircraft or ship says when it's being sent to APRS (3.80): which CommsUnit sends it, under which callsign, by radio, to APRS-IS or both, how often, and when it last went out. It covers this station and the linked ones. For an object sent by radio it also says (3.84) **Sent from**, the stations whose radios sent it, and **Repeated by**, the digipeater heard repeating it and when, here or at a linked CommsUnit. **Not heard back yet** doesn't prove that nobody repeated it. An object that only goes to linked CommsUnits says **No, on the linked maps only**. A station or object from someone else has no such line.

### When an item was last heard

The window of every station, object, aircraft, ship, buoy and drone says when it was last heard (3.57): how long ago, down to the second, then the date and time. For example, **Last heard 12 min 5 s ago**, and under it **Dec 23, 2026, 18:31:40**. The count runs while the window is open and starts over each time the item is heard. The readings above it keep up too. The shared map shows the same.

### Weather station details

A weather station's window shows its readings in large, plain tiles: temperature (with humidity, and tinted like the station's icon), wind with an arrow pointing where it's blowing, speed and gusts, pressure, and rain today, in the last hour and over 24 hours. When the last report is more than 2 hours old, its **Last heard** line turns red.

### Stacked markers

When several stations or objects sit on top of each other, hover over the spot: a list shows every one of them, with its symbol and what it is. Pick one to open its window.

### Stations without a position

A station heard on the radio that hasn't sent a position, such as one sending only status or messages, is placed near the **first digipeater that heard it**, if that digipeater's position is known. It's drawn faded with a dashed ring, and its window says it's approximate. It moves to its real position as soon as it reports one. This also finds digipeaters that never send a beacon of their own.

### Night lights

With **Night lights** on, these show from 30 minutes before sunset until 30 minutes after sunrise, worked out at each station's own position:

- **Vehicles:** headlights, amber and red markers, and taillights. Parked vehicles show markers and taillights only.
- **Houses:** a porch light beside the front door.
- **Buildings:** EOCs, schools, hospitals, and fire and police stations get lit windows.

### Light bars

- **Emergency vehicles:**
  - Police cars flash red and blue, ambulances and fire trucks red and white, and work vehicles amber.
  - They flash when the station's comment says *responding*, *emergency*, *code 3* or *en route*, or when the station sends the APRS emergency code.
- **School buses:** flash amber while moving, and red with the stop arm out when stopped with a comment of *loading* or *unloading*.
- **By hand:** the **Flash lights** button in a vehicle's window turns the light bar on or off.

### Your own objects

Your object's editor, the list of your objects and the shared map say when it last went out (3.58): **Last sent 5 min 12 s ago**, then the date and time. If it couldn't go out, for example because the TNC is stopped, it keeps the time it really was sent and adds **Waiting to send**.

1. Press **Add object** at the top right of the map.
2. Choose a symbol (search the full set, with overlays), a name and a comment.
3. Click the map to place it.

What happens after that:

- **Sending:** objects go out with your callsign by **radio**, **internet** or **both**. They repeat on the schedule you pick, even with the window closed. Internet objects repeat even with the radio and TNC off.
- **Schedule:** after you create or change an object, it's sent right away, then after 2, 4, 8 and 16 minutes, then at the rate you chose.
- **Rolling it up:** click the **My objects** heading to roll the panel up or open it; it stays the way you left it.
- **Send now:** each object in My objects, and the object's own window, has **Send now** to send it right away instead of waiting for its schedule. **Send all now** sends every object, 3 seconds apart. Each object can be sent at most once every 30 seconds. With the Control Station, Send now asks the Control Station to send it.
- **Moving:** drag an object on the map to move it. An object sent by a linked CommsUnit can be dragged too (3.59): CommsUnit asks first, then the station that sends it makes the move. See [Changing other stations' objects](#changing-other-stations-objects).
- **Export CSV and Import CSV:** back up your objects or build a set for an event in a spreadsheet. The columns are Name, Latitude, Longitude, Symbol, Comment, Every (minutes), Path and Send by. Imported objects with the same name as one you have update it, and they go out one a minute rather than all at once.
- **Deleting or renaming:** CommsUnit sends the removal three times: right away, after about 1 minute and after about 5 minutes. If the TNC is stopped, radio removals wait and go out when it starts.
- **Kill:** this button appears in the window of any object your station sent. That includes objects your callsign sent from another program, which get a one-off removal with the same name.

---

### Changing other stations' objects

Any station can update or remove any object, for example to mark a blocked road as cleared.

- **Edit** in the object's window changes its comment, symbol, position or schedule. **Remove everywhere** takes it off every map, with an optional note for the log; one last update with "CLEARED" in front of the comment goes out first, for maps such as aprs.fi that keep showing a killed object for a while, then the kill.
- **A linked CommsUnit's object:** the change goes to that station over the links, and that station sends it. This is also how it works when the object goes out under your own callsign but another linked CommsUnit sends it. If it's offline, the change waits and is sent when it comes back; until then the object's window says the change is pending.
- **Anything else (heard on the air or from APRS-IS):** this station takes the object over and sends it under your callsign (or the object callsign the Control Station set), with the same name. APRS allows this: the last station to send an object owns it. Other programs vary in whether they stop sending their own version.
- **When someone takes over one of yours:** a CommsUnit that hears another station (not a linked one) send or kill one of its objects nearby stops sending it, so the two don't fight. The object shows "Taken over by …, not being sent" in My objects. A same-name object far away (frequency objects are reused) doesn't count.
- **The log:** **Changes and removed objects** in My objects lists who created, changed, removed or took over each object in the last 7 days, and what changed ("comment 'Road blocked' → 'Cleared 07:10'"). It's shared with linked stations.
- **Restore** puts an object back the way it was before a change, and sends it. The owner, the station that made the change and the Control Station can restore.

### Digipeaters, weather stations and EOCs

- **Digipeaters** show as a small mast. If the station sends an overlay (for example `1` for a fill-in digipeater), it appears at the corner.
- **Weather stations** are a small four-cup anemometer seen from the side. The cups circle faster as the wind picks up and stand still when calm, and their color follows the temperature, from blue below freezing to red in the heat (the **Temperature** key in the corner shows the scale). The post and arms are white on the dark map and black on the light map. A wind barb points to where the wind comes from; each half feather is 5 knots, each full feather 10 and each flag 50. A station that hasn't reported in 2 hours turns gray and stops.
- **EOCs** show their windows and door lit at night.

## 8. Aircraft

### Where aircraft come from

Set this under **Configuration > Radios and feeds** (3.48: the **Aircraft (ADS-B)**, **Ships (AIS)** and **SDR receivers** sections are under Connections now):

- **I already have a receiver or feeder.**
  - **Decoded positions (BaseStation, port 30003)** is the usual choice.
  - **Raw messages (port 30002)** has CommsUnit decode the ADS-B frames itself.
  - Use the address `127.0.0.1` if the receiver runs on this computer.
- **Use an SDR plugged into this computer:** see [SDR receivers](#11-sdr-receivers-on-this-computer).
- **More aircraft sources:** up to 8 more, used at the same time as the main one.
  - **Add a source** starts from your main receiver's address and looks for an aircraft list there: the usual `aircraft.json` places (skyaware978, dump978-fa, tar1090, readsb), then dump978-fa's JSON port 30979. What it finds is filled in; if nothing is found, the address is started for you to finish.
  - Add an `aircraft.json` address from dump1090-fa, dump978-fa/skyaware978, readsb or tar1090.
  - **If its decoder stops (3.66.1),** the last list often stays behind. CommsUnit notices after 30 seconds without a new one, says so beside the source, and takes its aircraft off the map within about a minute of when they were last heard.
  - **978 decoded JSON (dump978-fa, usually port 30979)** reads dump978-fa directly, so skyaware978 isn't needed.
  - If an address answers "404 Not Found" (often a typo in the path), CommsUnit looks on the same receiver and offers the right address with **Use this**.
  - Tick **978 MHz UAT** for a UAT receiver; those aircraft get a small UAT tag.
  - A plane heard by more than one source shows once.
  - Rebroadcasts (TIS-B and ADS-R) of a plane you already hear directly are ignored.

Tick **Aircraft** in the map's Aircraft panel to show them. Aircraft not heard for a minute drop off.

Tip: port 30003 doesn't carry the aircraft category. If your receiver also publishes `aircraft.json` for 1090 MHz, add it as a source to get better aircraft types.

### What you see

- **Shapes:** each aircraft is drawn as its real type.
  - **Airplanes:** airliner, wide-body, four-engine jet, regional jet, business jet, turboprop, C-130, light twin, high-wing and low-wing singles, and military jet.
  - **Helicopters,** with spinning rotors that have the real number of blades: 2 for a Robinson, 4 for a Black Hawk, 5 for an AW139. The Coast Guard's MH-65 Dolphin and MH-60 Jayhawk have their own shapes, and so do the Chinook (tandem rotors) and the Osprey (tiltrotor).
  - **Others:** drone, glider and balloon.
- **Where the type comes from:** your feeder's type code, then a Pi SkyHarbor Feeder (3.53, below), then a one-time online lookup per aircraft (hexdb.io, saved so it works offline afterwards), then the FAA registry and the ADS-B category. You can turn the online lookup off.
- **Types from Sky Harbor (3.53):** a Pi SkyHarbor Feeder, 2.6.0 or newer, has its own list of aircraft types. CommsUnit looks for one at the receivers it already uses and asks it whenever an aircraft's type isn't known, so this works without internet and needs no setup. Types CommsUnit doesn't list are then drawn by what they are, such as a single, a twin or a helicopter.
- **Colors:**
  - Airlines show in their own colors, military aircraft gray, and private aircraft white.
  - Law enforcement flashes red and blue, firefighting red and amber, medical blue and white, and Coast Guard orange and white.
  - See **Aircraft colors and filter** under the map.
- **Tail numbers and owners:** US tail numbers are worked out from the aircraft's address. Owners and models come from the FAA registry: **Configuration > Radios and feeds > Aircraft (ADS-B) > Download FAA registry** (about 60 MB, refreshed monthly).
- **Your own tags**, under **Configuration > Tags and names** (3.82): for example `N123AB law`, or `cg` and `highlight`.

### Filter

**Aircraft colors and filter**, under the map, lists the airlines and kinds of aircraft in view, with counts.

- Untick one to hide it.
- Choose **only** to show just that one, or **Show all** to bring everything back.
- Emergencies are never hidden.

### Lights

| Switch | What it shows |
|---|---|
| **Aircraft lights** | White wingtip strobes alternating with a red anti-collision beacon, plus landing lights. |
| **Light brightness** | How bright and large the strobes and red beacon are. Navigation and landing lights don't change. |
| **Navigation lights** | Steady red (left) and green (right) wingtip lights. |
| **Contrails** | Short contrails behind jets at 26,000 ft and up. |

**Landing lights** follow what the aircraft is doing:

| What the aircraft is doing | Landing lights |
|---|---|
| Above 10,000 ft | Off. |
| Below 10,000 ft | On. |
| On final approach (descending below 2,500 ft) | Brightest, with the wing lights flashing alternately (wig-wag). |
| Moving on the ground | A short taxi light. |
| Helicopter below 1,000 ft and slower than 60 knots | On. |

Landing lights look the same day and night: a bright beam from the nose with a glow, and bigger wing lights.

**Contrails** show only behind jets at 26,000 ft and up. A line starts behind each engine, and the lines draw together into one short trail. Propeller aircraft, helicopters and lower jets have none, and contrails are dimmer at night.

If Windows is set to reduce animations, lights show steadily instead of flashing.

### Emergencies

Aircraft squawking **7500** (hijack), **7600** (radio failure) or **7700** (emergency), or broadcasting an ADS-B emergency, are shown like this:

- **On the map:** they flash red above everything else, with the code next to their name. They show even while **Show only matches** is on. **Focus** still hides everything else.
- **With Aircraft unticked (3.54):** no aircraft show, not even one in an emergency, and there's no banner and no alarm. CommsUnit gives no warning of an aircraft emergency until you tick **Aircraft** again; one that's still going on then shows at once. The shared map has its own Aircraft switch, and turning that off hides them there too.
- **At the top of CommsUnit:** a red banner lists them with distance and bearing. Click a name to go to it.
- **Alarm:** a two-tone alarm repeats. **Silence alarm** stops it for those aircraft, and a new emergency sounds again.
- **Settings,** under **Configuration > Radios and feeds > Aircraft (ADS-B) > Emergency squawks:** sound on or off, volume, no sound for 7600, and **Test alarm**.

**When it ends (3.74):** as soon as the aircraft sends a normal code, or one minute after the last time its emergency was heard. **Tools > Emergencies** on the map (3.82; also in **Configuration > Radios and feeds > Aircraft (ADS-B)**) keeps the last 30 days: the aircraft, what it sent, from when to when, and where it was last. The list is still there after a restart.

### Sending aircraft to APRS

**Send to APRS** in an aircraft's window sends it as an APRS object, named by its callsign or tail number, with course, speed and altitude.

- **Owner (3.81):** the comment also says who owns it, such as "Washington State Patrol", then the model if there's room. It comes from the FAA registry, so download that first (**Configuration > Radios and feeds > Aircraft (ADS-B)**). Long names are shortened. Only agencies and companies are named, never a private person, and not a bank or trust that only holds the title. Without an owner to name, the comment has the model and "via ADS-B".
- **How:** by radio, internet or both, at the **Smart** rate (3.97) or every 1 to 10 minutes. Smart goes by speed: every minute and a half at 60 mph and faster, less often when slower, and every 10 minutes when slow. At any rate, it goes out early when the aircraft turns, climbs or changes speed a lot, but never more than once a minute, and a parked aircraft slows down step by step to every 30 minutes.
- **On your map:** aircraft being sent show a blue **APRS** tag. CommsUnit's own copy is hidden, so you don't see the aircraft twice.
- **Stopping:** **Stop sending to APRS** removes it from other stations' maps. It's also removed automatically when the aircraft has had no position for 3 minutes.
- **Automatic sending:** optionally, under **Configuration > Radios and feeds > Aircraft (ADS-B)**, for every law enforcement, firefighting, medical and Coast Guard aircraft.
- **Limits:** at most 10 aircraft at once.

### Drones (Remote ID)

*New in 3.51.* Most drones that must be registered with the FAA broadcast Remote ID: who they are, where they are, how high and fast, and where the pilot is or the drone took off. CommsUnit shows them on the map. It only receives.

**What it can't tell you**

- **It isn't verified.** Remote ID has no proof of who sent it, and a false one is easy to send.
- **No drone on the map doesn't mean there's no drone.** Some don't have to send Remote ID, some don't comply, and range is short. It depends heavily on the antenna, its height and a clear view.
- **The takeoff point isn't always the pilot.** Some drones send the pilot's live position; others send only where they took off. The label says which.

**Setting it up**, under **Configuration > Radios and feeds > Add a connection**: choose **Drone receiver (Remote ID, ESP32-S3)** or **Drones feed (Remote ID)**. Either opens the **Drones (Remote ID)** section, where you choose where drones come from (3.54):

- **Use a receiver plugged into this computer:** an ESP32-S3 board with CommsUnit's receiver program on it. To set one up, see **Loading a board** below. It hears Bluetooth, and Wi-Fi on channel 6. An RTL-SDR can't receive Remote ID.
- **I already have a receiver on my network:** with a Pi SkyHarbor Feeder that has drone tracking (2.4.1 or newer), press **Find Sky Harbor** (3.52). It looks at the address in the box and at the receivers CommsUnit already uses, and fills in the list's address; then press **Save**. For another receiver, type the full address of its list of drones, as JSON. CommsUnit reads it once a second.

- **Both:** a drone heard by both shows once, at its newest position.
- **Off:** stops listening. The port and address you filled in are kept for next time.

Each one has its own card under **Connections**, with its state and how many drones it hears now.

**Loading a board (3.55).** CommsUnit can put the receiver program on a new ESP32-S3 board. It needs no other software and no internet.

1. Plug the board in by the port marked **USB**, not UART or COM.
2. Press **Load the program onto a board**, check the COM port it names, and say yes. **It replaces whatever is on that board.** A Meshtastic radio or an APRS tracker can look the same to CommsUnit, so make sure it's the right one.
3. Keep it plugged in until the bar finishes. CommsUnit checks what it wrote, starts the board and begins listening.

- **No board found, or it doesn't answer:** hold **BOOT**, press and release **RESET**, let go of **BOOT**, and press the button again.
- **It was unplugged partway, or it stopped with an error:** load it again. A partly loaded board can always be loaded again.
- **It asks you to press RESET:** do that, or unplug the board and plug it back in. If its COM port changed, choose the new one.
- CommsUnit only offers boards that use Espressif's own USB port, so it never sends anything to a radio's port. It refuses other chips and locked boards without changing them.
- To load one without CommsUnit, follow [these steps](https://github.com/WA7JH/commsunit/tree/main/firmware/remoteid-esp32s3).

**On the map**

- Each drone is a purple four-rotor symbol, labeled with the end of its ID. A dashed line leads to its pilot or takeoff point.
- Its window shows status, height, GPS altitude, speed, the pilot's position, its full ID and what heard it.
- After 15 seconds of silence it fades and says **Signal lost**. After 2 minutes it's removed.
- **Drones** and **Drone pilots**, in **Layers**, on the Aircraft tab, show or hide them. They're still tracked while hidden.
- Drones are in the List window, tracks, history playback and geofences.

**Privacy**

- **The pilot's position is on every map (3.80):** linked CommsUnits, the shared map, the screen saver and the Roku show it too. It isn't saved in history or recordings. Live drones are hidden in Demo Mode.
- The shared map and the Roku do show the drones themselves, along with aircraft.
- Nothing about drones is sent to APRS, even when a geofence has an APRS message set. Linked CommsUnits see the drones on their maps (3.80).

---

## 9. Ships, ferries, buoys and lights

### Where ships come from

- **From AIS-catcher or any NMEA AIS feed,** over the network.
- **From an SDR plugged into this computer:** see [SDR receivers](#11-sdr-receivers-on-this-computer).

Tick **Ships** in the map's Marine panel to show them.

### What you see

- **Shapes:** ships are drawn from above by type: container and cargo, tanker, passenger, tug, fishing, sailing, pleasure craft, high-speed craft, pilot, search and rescue, law enforcement, fireboat, Coast Guard, military, dredger and other. Stopped ships keep their last heading.
- **Coast Guard ships (3.48):** shown in their real colors: cutters white with the red and blue stripe, icebreakers red, and buoy tenders black. AIS doesn't say which kind a ship is, so CommsUnit knows the icebreakers (Storis, Healy, Polar Star, Polar Sea, Mackinaw) and the 225 ft and 175 ft buoy tenders by name; any other Coast Guard ship is drawn as a cutter. A ship counts as Coast Guard when its name starts with USCG or contains COAST GUARD, is CG and a number, or is CG or CGC and a name on a military or law enforcement ship. Its window shows the kind after the AIS type, for example **Military · Icebreaker**.
- **Washington State Ferries:** recognized by MMSI. They're drawn double-ended with one stack or two, depending on their class, in green and white.
- **Kitsap Transit fast ferries:** drawn as catamarans in their livery, with their blue in labels and the List window, and named **Kitsap Transit fast ferry** in their windows.
- **Tags:**
  - Search and rescue vessels flash their hull orange and white, and law enforcement red and blue. Coast Guard ships don't flash, so their colors show.
  - **Fireboats (3.79)** flash their hull red and amber, like fire aircraft, and have two water jets. AIS has no fireboat type, so CommsUnit can't tell by itself: click the ship, then **Name and type**, and pick **Fireboat**, or tag it `fire`. Fireboats are part of automatic sending to APRS (3.97).
  - Law enforcement boats and fireboats have a light bar that flashes: red and blue for law, red and white for fire. The hulls and light bars stay still when your computer is set to reduce motion.
  - **Highlight** gives a ship yellow rings.
  - Name or tag ships under **Configuration > Tags and names > Ships**: type the ship's **MMSI**, its **Vessel name** or both, pick a **Type** and a **Tag** if you want them, and press **Add**. It works for a ship that isn't on the map too. **Name and type** decides whether yours is always used, or only until the ship sends its own. A ship without an MMSI goes by its name and can only have a tag.
  - **Edit tags as text** has the tags as lines, for many at once: an MMSI or a name, then `highlight`, `cg`, `icebreaker`, `tender`, `law`, `fire`, `medical`, `sar` or `ferry`. Tags shared with linked stations carry Coast Guard, not the kind.

### Running lights

With **Running lights** on, ships show their lights the way the real ones do:

- **Under way:** a white masthead light, red to port, green to starboard and a white sternlight. Under sail there's no masthead light; towing adds a second masthead light and a yellow towing light.
- **At anchor, or stopped:** a warm white anchor light. Ships 50 m or longer show two, one at each end. Moored ships show none.
- **Moored:** no lights.
- **Hospital ships** (USNS Mercy, USNS Comfort, and any ship reporting AIS type 58) have their own icon: a white hull with red crosses. Under way they flash a blue light about once a second, the Geneva Convention's signal for a medical ship. Moored, the light is dark.

Washington State Ferries show their sidelights on the bridge at the front and a white light on the bridge at the back.

### Labels on moored ships

**Names** under Ships decides whether moored ships show their names, even ships tagged `cg`, `law`, `sar` or `highlight`. A highlighted or followed ship always keeps its label.

### Ship names

**A ship shows its MMSI number until its name arrives, which can take up to about 6 minutes.** Ships broadcast their names separately from their positions.

- **From AIS-catcher's web view:** AIS-catcher's web view lists every ship it already knows. CommsUnit reads that list when it connects and every 3 minutes, so new ships are named right away instead of after up to 6 minutes. Names heard over the air are never replaced.
  - **Positions too (3.90.0):** ships AIS-catcher heard before CommsUnit started are on the map at once, moored ones included. **Last heard** and the position's age are the real ones: a position without a known age, older than 20 minutes, or only approximate isn't used.
  - Turn it on or off, and set the address, under **Configuration > Radios and feeds > Ships (AIS) > Get ship names from AIS-catcher's web view**.
  - The address is filled in for you. For your own receiver it's `http://<receiver address>:8100`, AIS-catcher's usual web port. For an SDR run by CommsUnit it's `http://127.0.0.1:8110`, and CommsUnit turns the web view on itself.
  - Type another address and press **Save address** if yours is different. **Use the default** puts it back.
  - On your own receiver, AIS-catcher's web view has to be turned on: `-N 8100` on its command line, or the web server section of its configuration.
- **Remembered names:** CommsUnit remembers every name it decodes, so ships heard before are named right away, even after a restart. Ships not heard for 90 days are forgotten.
- **Your own names and types (3.59):** click a ship, then **Name and type**. Give it a name, a type (tug, fishing, ferry, Coast Guard icebreaker and so on) or both. The type sets its picture and color.
- **Wing in ground craft (3.74)** fly just above the water. A ship that reports this type gets its own picture, with a flashing red light above 30 knots. Some ordinary ships send the type by mistake; pick the right one under **Name and type**.
  - For each one, choose **Fill in until AIS sends it** (what the ship sends takes over when it arrives) or **Always use mine**.
  - The ship's window keeps showing what AIS says. **Use what the ship sends** clears yours.
  - Linked CommsUnits get them too, unless you check **Keep on this station only**.
  - **Configuration > Tags and names** lists all of them, with who set each one.
- **The older names box,** **Your own ship names**, is gone (3.98). Its names are in the list of ships now, each used until the ship sends its own, as before.

### Sending ships to APRS

**Send to APRS** in a ship's window sends it as an APRS object (ship or sailboat symbol, course and speed), by radio, internet or both.

- **Smart rate (3.97):** every 4 minutes at 20 knots, every 10 when slow, and early after a turn or a change of speed, at most once a minute.
- **Slower updates when still:** a ship at anchor or tied up slows down to every 2, 4, 8, 16 and then 30 minutes.
- **Removal:** it's removed from other maps when the ship hasn't been heard for 10 minutes, or when you stop it. One that was lying still is kept for an hour (3.97), so a gap in reception doesn't start it over. Nothing is sent while it isn't heard.
- **Automatic sending:** under **Configuration > Radios and feeds > Ships (AIS)**, for Coast Guard, law enforcement, search and rescue and medical ships, and fireboats (3.97). Medical ships are those that report medical transport, the Navy's hospital ships Mercy and Comfort, and any you tag or set as medical. Ferries aren't sent automatically; use **Send to APRS** in a ferry's window. At most 10 aircraft and ships are sent at once.

### Buoys and lights

Aids to navigation sent by AIS appear with US buoy colors and shapes.

- **Kinds:** port hand green, starboard hand red ("red right returning"), preferred channel, cardinal, isolated danger, safe water, special (yellow) and lights.
- **Virtual aids:** drawn dashed.
- **Off position:** an aid reporting itself off position gets a red **!**.
- **Flash patterns:** lights flash their published pattern from the Coast Guard Light List, such as `Fl G 4s` or `Q R`, with the on and off times from the Coast Guard's LED buoy lantern specification (for example 0.4 seconds on and 3.6 off for `Fl 4s`). Each aid's window describes the light in plain words.
- **Light List download:** CommsUnit downloads the Light List district around your station and refreshes it weekly.
- **Switches:** **Buoys and lights**, **Light flashing** (off gives a steady glow) and **Light brightness**.

*Not for navigation. Always use official charts and the Light List.*

---

## 10. Weather and lightning

All weather controls are on the **Weather** tab of the map's **Layers** panel.

### Radar

- **Weather radar:** live NWS radar for the US, updating every 5 minutes. A key in the lower right of the map explains the colors.
- **Snow in its own colors (3.59):** where NOAA says what's falling is snow, the radar is drawn in light blue (light), blue and violet (moderate) and purple (heavy). The radar itself is the same; NOAA's MRMS says what kind of precipitation it is, new every 2 minutes, for the lower 48 states. When that isn't available, the key says so and everything is in the rain colors.
- **Radar strength** slider. It covers snow in its own colors too.
- **Play:** loops the last 50 minutes, then returns to live.
- **Offline:** the radar time is shown, and saved radar is labeled "saved, offline".

### Snow on the ground

**Snow on the ground (3.59)** colors the map by how deep the snow is, from NOAA's National Operational Hydrologic Remote Sensing Center. It covers the lower 48 states, with a square about every kilometer, and is new four times a day. It has its own **Snow strength** slider, and the key gives the depths in inches, or centimeters when distances are in kilometers.

It's an estimate from measurements and a model, so a single road or yard can differ. For driving over a pass, check the highway department.

**Town names** (on at first) draws the map's names over the radar and snow so you can read them. Off, only the fainter names in the map picture itself are left. The shared map has the same switch under **Show** (3.60.1).

### Warnings

- **Warnings:** active National Weather Service warnings, outlined on the map. Click one for details.
- **The alert at your station:** a warning, watch or advisory that covers your station also shows at the top center of the map. Its text, what to do and the areas are shown in full (3.63).
  - It shows the most serious first (warning, then watch, then advisory) and how many more there are.
  - Click it to read them all. With several, the window scrolls.
  - It's there in full screen and in the pop-out map.
  - A station's window opens on top of it.

### Lightning

**Lightning** shows where lightning struck in the last 15 minutes, from NOAA nowCOAST.

- **What you see:** colored squares about 5 miles across, updated every 5 minutes and drawn over the radar. Hotter colors mean more strikes. Coverage is North and South America and the Pacific.
- **Flashing bolts** mark the busiest lightning in view.
- **Lightning strength** sets how strong the squares are drawn.
- **Lightning distance** adds:
  - 10 and 30 mile rings around your station,
  - a dashed line to the nearest lightning,
  - a note at the top of the map, such as "Lightning 8 mi SW of you".

  The note turns **red** while lightning is within 10 miles, and stays red until **30 minutes** after the last strike there (the 30/30 rule).
- **Offline:** saved lightning shows only while it's less than 30 minutes old, so old strikes never look current.

A strike usually appears within about 5 minutes and stays about 15 to 20 minutes.

### Your weather station

*Tempest, and since 3.95.0 Davis, Ecowitt and Ambient Weather.* Whichever it is, its readings come over your own network, with no internet and no account, and everything below works the same.

- **Davis (3.95.0):** needs a **WeatherLink Live**. Pick **Davis, with a WeatherLink Live** on the Weather station page and type its address. CommsUnit asks it once a minute. Have your router always give it the same address. The older WeatherLink loggers don't work this way.
- **Ecowitt and Ambient Weather (3.95.0):** the station sends its readings to this computer. Pick yours on the Weather station page, press **Save**, and copy the settings shown there into the **Customized** page of Ecowitt's app or Ambient's awnet app. **Allow it in Windows Firewall** opens the port to your private network only. Their own services keep working as before.
- **One at a time:** CommsUnit uses one weather station. Its battery isn't shown for these three.


CommsUnit reads a **Tempest** weather station straight from its hub on your network (UDP port 50222), with no internet needed.

- **On the map (3.85),** a weather station at your own place is drawn just below your station. Its real position is the same.
- **The Weather station page** shows temperature (feels like, dew point, humidity), wind (speed, direction, gusts and lulls, updated every few seconds), rain (rate, last hour, today, 24 hours), pressure (corrected to sea level, with its 3-hour trend), UV, solar radiation and brightness, lightning strikes the Tempest detects, and the battery. Graphs show the last 48 hours.
- **On the map,** a small button at the bottom left shows the temperature, wind and rain since midnight, with the rate while it's raining (3.58). Click it to open the page. The rain total counts what CommsUnit received, so it misses rain that fell while CommsUnit was closed.
- **Setting up:** on the Weather station page, tick **Use my weather station**, pick **Tempest**, and enter the station's height above sea level. This computer must be on the same network as the hub; Windows may ask to allow CommsUnit through the firewall.
- **APRS weather reports:** choose **By radio**, **By internet** or **Both**, how often, the callsign (left blank, reports go out as your callsign with SSID 13, such as WA7JH-13, so the weather station is its own station and your main callsign stays your regular station), path and comment. **Send a report now** sends one immediately, and the page shows exactly what goes out.
- **Where it is** (3.38): **At the station** uses your station's position, so there's nothing to enter. Choose **Somewhere else** only if the Tempest is mounted away from the station, then **Look up** a grid square or address, **Pick on the map**, or type the latitude and longitude. Your weather station shows on the map and in APRS weather reports at that position.
- **Lightning:** strikes the Tempest detects also feed **Lightning distance** on the map. The Tempest gives distance only, not direction.
- **Checked against NOAA (3.74):** the Tempest's hub sends every strike its sensor thinks it heard, and motors, switches and dimmers can set it off. So CommsUnit counts a strike only when NOAA's lightning map has lightning within about 40 miles too. That takes 10 to 20 minutes and the internet. Until then, and without internet, it says **Not checked yet** or **unconfirmed**. When you're outdoors, treat an unconfirmed strike as real.

### Weather labels

**Weather labels** shows temperature and wind next to APRS weather stations, even with their names turned off. Values are rounded to whole numbers, for example "41°F · WSW 1 mph g5".

---

## 11. SDR receivers on this computer

CommsUnit can run an SDR dongle itself for aircraft (1090 MHz) and ships (162 MHz). Each SDR covers one band, so aircraft and ships need one SDR each, with suitable antennas.

**SDR receivers on this computer** (Configuration > Radios and feeds) lists RTL-SDR, Airspy, HackRF and SDRplay devices, and whether their driver is ready.

### Which SDR does what

Each RTL-SDR is remembered by its serial number (3.52), so it keeps its job in any USB port. If it's unplugged, CommsUnit waits for that one and doesn't take another in its place.

New dongles often all have the same serial, 00000001. CommsUnit then tells them apart by the order Windows lists them, so keep them in the same USB ports, or give each its own serial number: with `rtl_eeprom -s`, or on a Pi SkyHarbor Feeder's Radio setup page.

### Drivers

- **RTL-SDR and HackRF** need the WinUSB driver. **Install driver** opens Zadig, the standard driver tool, and walks you through it. Zadig carries the driver inside it, so installing works without the internet.
- **SDRplay** needs SDRplay's own driver installer.

### Decoders

The first time you start one, CommsUnit downloads its decoder from the official GitHub release:

- **dump1090** (gvanem/Dump1090) for aircraft.
- **AIS-catcher** (jvde-github/AIS-catcher) for ships, including its SDRplay version.

If a decoder stops, or its SDR is unplugged and plugged back in, CommsUnit starts it again by itself (3.52): after 5 seconds at first, then up to once a minute. **Stop decoder** stops it for good.

Other programs on your network can use the data on this computer's ports: **30003/30002** for aircraft and **10110** for ships.

### APRS from an SDR (receive only, 3.48)

For a station with an RTL-SDR and no radio that can transmit; no license needed. In **Configuration > Radios and feeds > Add a connection**, choose **APRS, receive only, from an SDR**:

1. Pick the SDR, and set the frequency: 144.390 MHz in North America (144.800 in Europe, 145.175 in Australia). Leave **Gain** empty for automatic; **Correction (ppm)** is for a dongle that's a little off frequency.
2. Tick **Receive APRS with an SDR**, click **Download rtl_fm** the first time (from rtlsdrblog/rtl-sdr-blog on GitHub; it also runs the RTL-SDR Blog V4), and **Save**.
3. Start APRS. Dire Wolf now listens through the SDR: stations, objects, messages and bulletins show as heard by radio. With an amateur callsign, the IGate can also pass what it hears to the internet.

How it works: CommsUnit runs rtl_fm and feeds its audio to Dire Wolf, from a copy of direwolf.conf with nothing that transmits (no sound card output, push to talk, beacons, digipeating or IGate to radio). **Beacon**, **Digipeater** and **Transmit level calibration** are hidden while it's on. RTL-SDRs only, and each SDR does one band, so the one for APRS can't also receive aircraft or ships. The SDR needs the WinUSB driver (**Install driver**, above). Untick it and **Save** to go back to a radio.

### Getting ready to go offline

Press **Download SDR tools for offline use** while you have the internet. It gets Zadig, both AIS-catcher versions and dump1090 ahead of time. Once it says **SDR tools ready for offline use**, driver installs and both decoders work anywhere without the internet.

---

## 12. APRS-IS (internet)

APRS-IS is a connection, set up in **Configuration > Radios and feeds > Add a connection**. There are two kinds:

- **Internet, receive only (no license needed).** Shows the APRS traffic around your station on the map. CommsUnit logs in as receive-only, so nothing is ever sent, and no callsign or passcode is needed. This makes CommsUnit a working situational-awareness map with no radio at all.
- **Internet, send and receive (amateur license).** Everything above, plus sending your position, objects and messages over the internet. Needs an amateur callsign and its passcode.

Both need your station location set (**Configuration > Basics**). The card shows what the connection is doing, and for receive only, the **Area** around you to show. **Remove** stops it. Without an internet connection, choosing **From APRS-IS** on the map tells you to add one.

- **Saved between sessions:** the latest position of each APRS-IS station and object is saved, and it comes back after a restart, even offline.

### Sending

Add **Internet, send and receive**, or press **Add sending** on a receive-only card. Then, in the **Internet (APRS-IS)** section:

1. Tick **Transmit to APRS-IS**.
2. Enter your APRS-IS passcode, or use **Generate from my callsign** (for your own licensed callsign only). Generate appears only once your Station callsign looks like an amateur callsign: a 1 or 2 character prefix, a digit, then a 1 to 4 letter suffix (WA7JH, VE7XYZ, 2E0ABC). The passcode is worked out on your computer, with no internet needed.
3. **Save.** The status shows when APRS-IS has verified it.

**License check.** Before CommsUnit logs in to send, it checks your callsign:

- **US callsigns** (K, N, W and AA to AL) are looked up in FCC license data through [callook.info](https://callook.info). The license must be active and not expired. The card shows the result, such as "Active US license, expires Jan 1, 2030".
- **Other countries** get the callsign format check only; there's no free shared license database for them.
- **If the check fails,** CommsUnit stays connected receive-only, and the card says why ("Sending blocked: ... isn't an active US amateur license"). Nothing is sent or gated until it passes.
- **If callook.info can't be reached,** a callsign that passed in the last 30 days keeps working, and the card says when it was last checked. A callsign that has never passed waits until the lookup works.

**Also send as** (a club or group callsign). APRS-IS takes packets only from the callsign that logged in, so objects sent under a club call such as KC7Z need that call's own login:

1. Enter the club or group callsign you're authorized to use.
2. Enter its passcode, or press **Generate passcode** (amateur callsigns only).
3. **Save.** The call gets the same license check as yours; an active US club license counts ("Active US club license").

CommsUnit then logs in to APRS-IS a second time as that call, only when an object under it goes out, and keeps that connection open. It's used for objects only: your position beacon always uses your own call. Without it, objects under the club call still go out by radio, and the object list says APRS-IS needs its passcode.

Once it's verified:

- **Position beacon over the internet:** off, the same schedule as your radio beacon, or every 10 to 60 minutes. It always uses the callsign and location set under **Station** (3.62.4). If your beacon under APRS already goes to the internet (**Send to:** Internet or Both), this one isn't sent as well. If Dire Wolf's IGate already sends a beacon to APRS-IS (a `sendto=IG` beacon, with Dire Wolf as the TNC and logged in to APRS-IS itself), CommsUnit won't send a second one. If the settings file has a `sendto=IG` beacon that can't get there (CommsUnit runs the IGate, or the TNC is a KISS TNC), **Use CommsUnit's internet beacon instead** moves it over: same schedule, and the old line is commented out.
- **Objects and messages** each have **radio**, **internet** or **both**.
- **Safeguards:**
  - Nothing is sent until Transmit is on, the license check has passed and the passcode is verified.
  - At most 20 packets a minute.
  - The same packet at most once every 20 seconds.
  - Every packet sent shows on the Station page as "Sent to APRS-IS".

---

## 13. The Network page and working offline

**Update everything (3.74)** on the Network page gets the newest of all the internet data you use with one click: weather, map, aircraft registry, Light List, Winlink gateways and Pat, the Winlink program. It also looks for a newer CommsUnit.

**Network**, under More in the side bar, shows each internet service, its status, when it last worked and what's saved. The services are APRS-IS, Dire Wolf's IGate, map tiles, radar, rain or snow type, snow on the ground, warnings, lightning, the FAA registry, aircraft types, the Light List and GitHub (for SDR tools).

- **Buttons:** **Reconnect**, **Refresh** or **Check now**, as fits each service.
- **Local sources:** your radio, aircraft feeds, 978 lists and ships are listed separately, with when data last arrived and a Reconnect button.

### Work offline

The **Work offline** switch on the Network page, or **Work offline** in the status button's list, stops every internet connection: APRS-IS, weather, lightning, new map areas, registry and Light List updates, and address lookups.

- **Dire Wolf's IGate:** if Dire Wolf runs an IGate, it restarts for a few seconds without it. Your `direwolf.conf` isn't changed.
- **What keeps working:** your radio, your local aircraft and ship feeds, and saved data.
- **Waiting traffic:** messages and objects set to go by internet wait until you're back online. If APRS is running, a message falls back to the radio instead (for up to 30 minutes).

CommsUnit remembers the setting after a restart.

---

## 14. Demo Mode

**Demo Mode** (called Presentation before 3.63) has two ways to show CommsUnit off without transmitting anything. Turn on **Show Demo Mode in the menu** in **Configuration > This computer > App behavior** first (3.73.0); it's then under **More** in the side bar.

### Record and replay

Record real traffic for 15 minutes to 2 hours: APRS from radio and internet, aircraft, ships and buoys, with weather radar if you like. Then replay it at 1×, 2× or 4×.

While a recording plays:

- **Nothing is transmitted.** APRS stops and APRS-IS pauses; both come back when you exit.
- **Private things are hidden:** passcodes, and Messages unless you choose to show them.
- **A banner** says it's a replay.

### Simulation

The simulation is a ten-minute show around your station, in five two-minute scenes:

1. Aircraft lights.
2. Ferries and ships.
3. Emergency vehicles.
4. The school bus.
5. Helicopters and night lights.

- **Captions:** at the top of the map, they say what each scene shows and what to watch. The **Captions** switch on the banner hides them.
- **Time of day:** pick **Real**, **Day** or **Night**. Night shows every light.
- **Placement:** ships and buoys go on water, and vehicles and buildings on land.
- **Running:** it loops, works offline and transmits nothing.

Press **Exit Demo Mode** on the banner to return to live traffic.

---

## 15. Packet terminal, forms and reference documents

### Packet terminal

**Packet terminal**, in the side menu under **More**, connects to BBSes, nodes and other stations in connected-mode packet (AX.25), through Dire Wolf's AGW port. Start APRS first.

- **Connect:** type the station (for example `W7XYZ-1`) and, if needed, the digipeaters or nodes to go **Via**, then **Connect**. **Connection** lists your radios, those for Packet first, and the button names the one it will use (3.63.2). One that isn't ready says why.
- **Stop:** while a call is going out, **Connect** turns into a red **Stop** (3.46.2), whichever connection is picked. It sends one short sign-off and stops calling. Once you're connected, use **Disconnect**.
- **Sessions:** each connection gets a tab: green while connected, amber while connecting. You can have several at once. Type and press Enter to send; the up and down arrows bring back what you typed. **Common commands** sends `?`, `L`, `N` or `B` with one click.
- **Let stations connect to me:** tick it to accept incoming connections to your callsign; each one opens its own tab. Unticked, incoming connections are turned away.
- **SSID here (3.84):** the terminal's own SSID. It's the same as APRS until you change it, and it can't change during a connection.
- **Download the session** saves it as text, with times.
- Recent stations are listed under the form; click one to fill it in.

### Forms

**The list (3.74):** click **ICS forms** to roll the group up or open it again; CommsUnit remembers which. Favorites stay at the top, and **Find a form** also finds forms in a rolled-up group. **Cancel** on an open form, or **Close** on one you're only reading, goes back to the list. It asks first if you've typed something.

**Forms**, in the side menu (**ICS forms** before 3.73.0), fills in forms and sends them to linked CommsUnits or by Winlink. It has every FEMA NIMS ICS form except the 219 T-cards, plus the ICS 217A and 309, a radio net log and Washington's EMD-078. For the forms Winlink Express uses, see [Winlink forms](#winlink-forms). **Send to** (3.34) lists linked CommsUnits and **Winlink: to callsigns or addresses**, which shows a To box and puts the form in the Winlink Outbox:

- **Incident Action Plan:** 201 Incident Briefing, 202 Incident Objectives, 203 Organization Assignment List, 204 Assignment List, 205 Incident Radio Communications Plan, 205A Communications List, 217A Communications Resource Availability Worksheet (3.32), 206 Medical Plan, 207 Incident Organization Chart, 208 Safety Message/Plan, 215 Operational Planning Worksheet and 215A Incident Action Plan Safety Analysis.
- **Status and resources:** 209 Incident Status Summary, 210 Resource Status Change, 211 Incident Check-In List, 213 General Message, 213 RR Resource Request Message, 214 Activity Log and 218 Support Vehicle/Equipment Inventory.
- **Air, demobilization and personnel:** 220 Air Operations Summary, 221 Demobilization Check-Out and 225 Incident Personnel Performance Rating.
- **Communications log:** ICS 309.
- **Hazmat and Coast Guard** (3.72.0): 208 HM Site Safety and Control Plan, 230-CG Daily Meeting Schedule (the usual meetings are filled in) and 233-CG Incident Open Action Tracker.
- **Radio Net Log** (3.72.0): check-ins for a net, with call sign, location or tactical call, times in and out, and comments. Your callsign, today's date and the start time are filled in. Click an empty time box to put in the time, or click **Add a line now** for the next station.
- **EMD-078** (3.72.0): Washington's Emergency Worker Daily Activity Report, for 24 workers. Print it for the emergency management director's or deputy's signature. It has the state form's entries in CommsUnit's own layout; the state's blank is under **Reference**.

- **Incident** (3.72.0): forms are grouped by incident name. Choose the incident at the top of the list, or **New incident…**, and new forms start with its name. The Winlink forms that have a box for it do too. **All** shows an incident's received, sent and draft forms together.
- **Mission number** (3.72.0): when the state gives one (in Washington, the Emergency Management Division), click **Mission…** (it shows for stations in Washington) and type it. It goes after the incident name, as in `Windstorm, Mission 26-1234`, on new forms and on drafts you started before the number came. The EMD-078 has a box of its own for it. A form that was already sent stays as it was, but is still grouped with the others. A number on a form from a linked station is picked up by itself.
- **Operational period** (3.73.0): click **Period…** and set it once for the incident. It goes on every new form and draft. A period you type on the incident's first form is used too; if one form says something else, CommsUnit asks whether to change it everywhere. **Next period** starts where this one ends, for the same length of time. Sent forms, net logs and the EMD-078 keep their own times.
- **Package…** (3.73.0) puts every form for the incident, drafts included and marked DRAFT, into one printout with a cover page, or into one .zip file. On another CommsUnit, **Open…** adds the forms from that file. Anyone can open the .html file inside it in a browser.
- **Delete…** (3.73.0) takes the incident off the list with all its forms on this station, after asking. Copies you sent stay where they are.
- **Times are 24-hour** (3.73.0) on these forms, on screen and in print, whatever clock you use elsewhere. Type `1930`, `930` or `7:30 pm`; it becomes `19:30`, `09:30` or `19:30`. **Now** fills in the date and time.
- **New form** shows the list of forms. Type in **Find a form**, or click one. The date, time and last incident name are filled in. Click ☆ to make a form a favorite: favorites are at the top, in the order you drag them to (3.73.0). Click a group's name to roll it up; **Winlink's forms** roll up all together (3.76.0). Tables grow with **Add 5 rows**; the activity and communications logs have **Add a line now**.
- **Send** to one linked station or to everyone. **Save draft** keeps it on this station only; ✕ in the list deletes a draft, with **Undo**.
- **Receipts:** a sent form shows **Delivered** (it reached the station) and **Read** (an operator opened it), with the stations' names. A station that's offline gets it when it reconnects; nothing is sent twice.
- **ICS 213 reply:** a received ICS 213 has the reply section (blocks 9 and 10). **Send reply** sends it back; the sender sees it under the message.
- **By Winlink** (3.73.0): the form moves to **Sent** and says where it is: in the Outbox, waiting for the Control Station's review, or sent and when. **Send now** connects right away, **Fix the password** shows when Winlink refused it, and **Take it back** makes it a draft again. Winlink Express opens the ICS 201 to 206, 208, 210, 213, 213RR, 214, 215A, 217A and 309, the net log and the EMD-078 as forms; the rest arrive as text, and as a form on another CommsUnit. The map or sketch on the 201 and the aviation assets on the 206 have no box on Winlink's form, so they're in the message text.
- **ICS 309:** **Add this station's traffic** fills the log with this station's APRS messages, CommsUnit chat and ICS forms in the operational period (the last 12 hours if it's blank).
- **Print** opens the form laid out like the paper form, to print or save as PDF. **Copy to a new form** starts a draft with the same entries (handy for the next operational period's 205).
- **Position lists come filled in:** the 201, 203, 207, 220 and others start with the form's positions (Safety Officer, Supply Unit and so on), so you only type the names.
- **ICS 207** draws the organization chart from its position list, on screen and on the printout. Positions you add (branches, divisions, groups) go under Operations.
- **Print IAP** (next to **New**) prints the Incident Action Plan for an incident: a cover page with the contents, then the newest ICS 202, 203, 204 (one per division or group), 205, 205A, 206, 207 and 208 with that incident name, sent, received or saved as drafts.
- The 215, 217A and 218 print in landscape.

### Incident page

*New in 3.89.* **Incident** in the menu is a calendar of everything sent or handed in for one incident: operational periods across the top, forms down the side, the current period marked **Now**. It's the same at every linked CommsUnit with 3.89.0 or newer.

- **Forms go on it when you send them**, whoever they're for, when the form has an incident name. So every linked CommsUnit can read a form sent to only one of them. Leave the incident name empty for one that shouldn't be there. Winlink forms go on when they've been sent or opened. Ordinary Winlink messages and SHARES forms don't go on the other stations' calendars.
- **Drafts** show only at the CommsUnit that wrote them.
- **The periods** come from the incident and from the forms and documents themselves, plus the next one, ready to prepare. A form without a period goes by the time it was sent.
- **Communications Unit** rows are yours to prepare. An ICS 205, 205A or 217A that isn't started for the next period says when it's needed. **Handed to you** rows just say **Not received**. **Forms to show…** picks the rows; the ICS 203 and 204 are hidden at first.
- **Click a box** to see who sent it, to whom and when, and what you can do. **List** shows the same things by time, and **Find** looks in the forms too.
- **Edit** works at any linked CommsUnit, for any form that was sent. It opens as the next version. Everyone keeps the one they have until you send yours, and sees that you're changing it. Earlier versions are kept. If two people each send a version at the same time, the calendar asks which one counts.
- **Copy to next period** starts a new form with the same entries and the next period.
- **Add document** takes a PDF, JPEG, PNG or GIF up to 20 MB: a printout someone scanned, a photo of a paper form, or a file you were sent. It's kept as it came; only large photos are made smaller. CommsUnit reads the form's number and period from most PDFs. Check them, or pick them yourself for a picture. A newer document takes an older one's place for the same form and period, and the older one is kept.
- **Share with linked CommsUnits** is on at first. A CommsUnit that was off gets the document when it's back, within 60 days. **Send by Winlink…** makes a picture much smaller first and says how big the file is.
- **Package…** saves the forms and documents in one file, or prints the forms.

### Winlink forms

**Forms** also has the standard forms that Winlink Express uses: Red Cross, hospital, weather, radiograms, and those of the states. They belong to Winlink, not to CommsUnit, so get them once, at the bottom of the list of forms:

- **Copy from Winlink Express** takes them from Winlink Express on this computer (`C:\RMS Express`, or the folder you choose). Your own templates come along, under **My templates**.
- **Download them** gets the newest set from the address that Pat, CommsUnit's Winlink program, uses.

After that they work without internet. The bottom of the list shows the version, and says when Winlink Express has a different one. Where CommsUnit has the same form, only ours is listed; tick **Also list Winlink's version** to see both (3.73.0).

- **Fill one in:** find it by name or open its group. Fill it in and use the form's own **Submit** button. It becomes a Winlink message, where you check who it's to and click **Send**. Nothing goes out before that. Your callsign, position and the time are filled in where the form asks for them.
- **Read one:** a message with a form has **Open the form** next to its attachment. The message text has the same answers, for anyone without the form.
- **Reply with the form** shows when the form has a reply page, like the ICS 213.
- Each form is a web page written by someone else, so it runs in a box of its own and can't reach CommsUnit's settings or your mail. The forms' buttons to save and load entries as a file still work; what you type isn't kept if you close the form.
- A form is several KB. By packet or HF that can take a while, and CommsUnit limits attachments to 120 KB.

**Winlink Express says a port is in use when you open a form?** Its forms need port 8001, and so does Dire Wolf's KISS port, which CommsUnit shares with other programs. In **Configuration > Radios and feeds > Ports for other programs**, pick **None** and save, then open the form again. Programs that use CommsUnit's KISS or AGW port, such as YAAC, stop working while it's on None.

### Reference documents

**Reference**, in the side menu under **More**, keeps field guides on this computer for use without internet.

- **NIFOG** and **AUXFOG:** **Download** saves them from CISA while you have internet; **Open** shows them afterward, offline. If CISA has a newer version than the one listed, download it from [cisa.gov/safecom/field-operations-guides](https://www.cisa.gov/safecom/field-operations-guides) and use **Use my copy**.
- **ICS Forms Booklet** (FEMA 502-2) and Washington's blank **EMD-078** (3.72.0) download the same way, from FEMA and the state. The booklet has block-by-block instructions for each ICS form.
- **Add a document** saves any PDF: a state or county FOG, the TICP, a net plan, a repeater list.

---

## 16. The other tools

| Tool | What it does |
|---|---|
| **Heard stations** | Every station decoded since the TNC started, with distance and direction. **Map it** and **Hide on map** next to each. |
| **Send** | Send a message, status, position or raw packet. |
| **KISS terminal** | kissutil: talk to any KISS TNC over TCP or a COM port. |
| **Connect apps** | The settings other APRS and Winlink programs need to use Dire Wolf through CommsUnit. |
| **Decode packets** | decode_aprs: explains what an APRS packet says. |
| **Test signals** | gen_packets and atest: make test audio, then check how well it decodes. |
| **Touch tone** | text2tt and tt2text: convert between text and APRStt touch-tone buttons. |
| **Coordinates** | ll2utm and utm2ll: convert between latitude/longitude, UTM, MGRS and USNG. Also takes grid squares (such as CN87tn), with **Show on map**. |
| **Track export** | log2gpx: turn Dire Wolf's daily logs into GPX for maps and GPS software. |
| **Command line** | Run any Dire Wolf program with your own options. |
| **Documentation** | This guide and the quick start guides, which open without internet (3.74), and the guides that came with Dire Wolf. |

### Running as a Windows service (unattended stations)

For a station nobody sits at, CommsUnit can run as a Windows service: it starts when the computer boots, before anyone signs in, and Windows restarts it if it stops.

1. In **Configuration**, find **Windows service** and click **Run as a Windows service…**. Windows asks once for administrator permission.
2. The running copy hands over to the service and closes. The service comes up with the same settings, station and connections, and the window you had open moves over to it by itself.
3. The CommsUnit shortcut still works: it opens a window onto the service.

Things to know:

- The service runs as the Windows system account but keeps using your files in `%LOCALAPPDATA%\CommsUnit`, so no password is needed.
- **Tray icon (3.14):** while you're signed in to Windows, a CommsUnit icon in the tray shows the service is running. Its tooltip shows the service's state and any waiting update. Right-click it to open CommsUnit, show the log, install an update, or **Restart the service**. **Hide this icon** only hides the icon; the station keeps running. **Show a tray icon when I sign in** (on once the service is installed) brings the icon back at each sign-in. With nobody signed in there's no tray, but the station still runs.
- Messages that would pop up go to the log and to the window instead.
- If Windows blocks the sound card for the service, the **Windows service** section says so and how to fix it. Usually it means turning on **Let desktop apps access your microphone** in Windows privacy settings.
- While a window is connected to the service, the status button's list says **Runs in the background: Yes**.
- **Open the window when I sign in, minimized** (shown once the service is installed) puts a shortcut in your Startup folder, so the window opens on the taskbar when you sign in to Windows. The station runs either way.
- With the service installed, starting CommsUnit from its shortcut, the tray icon or at sign-in never starts a second station: it waits for the service and opens its window or tray icon. Installing the service also turns off the older **Start in the tray when you sign in**.
- **Stop running as a service…** removes the service, and the station stops for a moment. With the tray icon running, CommsUnit then starts again as an ordinary program on the same address, and the window you had open reconnects to it. Otherwise start CommsUnit from its shortcut.
- **Unattended station (3.24):** for a server nobody watches. Nothing waits for a click: the station never becomes the Backup Control Station, hands the Control Station over when another station asks for it, and shows no notices that need an answer. Every choice it makes goes in the log.
- **Web pages and folders (3.24):** a service has no desktop of its own, so links such as MarineTraffic open in a new tab of the CommsUnit window, and **Show in folder** is opened on your desktop by the tray icon.
- **Screen saver (3.24):** set it as usual under Share the map; the tray icon sets it in the signed-in person's own Windows settings within a few seconds.

---

## 17. Troubleshooting

**Windows says "Windows protected your PC".**
Click **More info**, then **Run anyway**. The program isn't code-signed.

**Settings don't save.**
CommsUnit is probably in `Program Files`. Move the Dire Wolf folder to `Documents` or `C:\Radio`.

**Dire Wolf keeps stopping ("Terminating after audio device 0 input failure").**
The sound card went silent for 2 seconds, usually because a USB interface dropped out for a moment. CommsUnit restarts Dire Wolf automatically.

If it happens when you transmit, RF is getting into the USB or audio cable. To fix it:

- Put clip-on ferrites on the USB cable at both ends, and on the radio cable.
- Keep the antenna and coax away from the computer.
- Try lower power.
- Plug the interface directly into the computer.

Dire Wolf's output is saved in `direwolf.log`. Open it from **App behavior > Show Dire Wolf's log**, or from the tray menu.

**Nothing decodes.**
Check the receive level meter on the Station page. Use **Find my sound card** in Configuration to make sure CommsUnit is listening to the radio.

**The radio won't key.**
Use **Test transmit**. With a CAT-only cable, make sure push to talk is set to **Radio CAT command** and that CommsUnit stays running.

**A ship shows a number instead of a name.**
That's its MMSI. With AIS-catcher's web view turned on, names arrive within a few minutes; otherwise they arrive with the ship's own name message, within about 6 minutes. You can also name it yourself. If the status under **Get ship names and positions from AIS-catcher's web view** says it can't reach the web view, check the address and that the web view is turned on.

**The Weather station page says it's waiting for the Tempest.**
Make sure this computer is on the same network as the Tempest hub, and that Windows Firewall allows CommsUnit (UDP port 50222). Readings arrive once a minute.

**Lightning is blank.**
There may simply be no lightning nearby. Check the **Lightning** row on the Network page for NOAA's status.

**An aircraft has the wrong shape or no airline color.**
Port 30003 doesn't carry aircraft types. Add an `aircraft.json` source, download the FAA registry, or tag it yourself under **Configuration > Tags and names**.

**Lights don't flash.**
Windows may be set to reduce animations. Lights then show steadily.

---

### Reporting a problem or suggesting a feature

**Feedback**, at the bottom of the side bar, opens a short form (3.61). It's also on the Station page under **App behavior**, on problem cards, and on the **Documentation** page.

1. Choose **Report a problem** or **Suggest a feature**, and fill in the boxes.
2. For a problem, the [problem report](#app-behavior) goes along unless you uncheck it. **See what's in it** shows it, and you can edit it there.
3. Click **Continue on GitHub**. Your browser opens CommsUnit's page on GitHub with your answers filled in. Sign in if it asks.
4. For a problem, click in the box called **Problem report** and press **Ctrl+V**. CommsUnit has already copied the report for you.
5. Look it over and press the green button.

- **It's public.** Anyone can read it, with your GitHub name on it. Passwords, keys, PINs, network addresses, email addresses and your exact position are left out. Callsigns and station names aren't.
- **It needs a free GitHub account.** Without one, or without internet, use **Save as a file** and email the file to whoever looks after your CommsUnits.
- **Nothing is sent by CommsUnit itself,** and nothing goes out until you press the button on GitHub.

---

## 18. Where CommsUnit keeps its files

Everything is in `%LOCALAPPDATA%\CommsUnit`:

| File or folder | What it holds |
|---|---|
| `settings.json` | CommsUnit's settings. |
| `direwolf.log`, `studio.log` | Dire Wolf's output and CommsUnit's own log. |
| `tiles\` | Saved map pieces. |
| `mappack\` | In a go-kit: its copies of your maps. |
| `maps\` | The maps from **My maps**. |
| `pmtiles\` | Protomaps' program that gets them. |
| `weather\` | Saved radar, snow on the ground, warnings and lightning. |
| `aprsis-cache.txt` | APRS-IS stations and objects, kept between sessions. |
| `faa-registry.tsv` | The FAA aircraft registry, if downloaded. |
| `aircraft-types.tsv` | Aircraft types looked up online, saved for offline use. |
| `ships-known.tsv` | Every ship name, call sign, type and size decoded. |
| `sdr\` | Zadig, dump1090 and AIS-catcher. |
| `backups\` | Daily copies of your settings, and copies made before a restore. |
| `weather-history.json` | The last 48 hours of weather station readings. |
| `bulletins-heard.json` | Bulletins heard in the last 48 hours. |
| `forms.json` | Forms sent, received and drafted. |
| `highlights.json` | Highlights shared with linked CommsUnits. |
| `reference\` | The NIFOG, AUXFOG and documents you added. |
| `addresses\` | Saved address points for Find an address. |

Your radio settings are in Dire Wolf's own `direwolf.conf`, in the Dire Wolf folder. CommsUnit edits it for you, and the file holds only Dire Wolf's settings plus a few label lines. CommsUnit's own settings, such as CAT push to talk, which radio you picked and your station location, are kept in `settings.json`. Each section of Configuration says where its settings are kept, and backups hold both.

Versions before 3.11 kept those three settings as comment lines in `direwolf.conf`. The first time 3.11 starts, it moves them into its settings and keeps the old file as `direwolf.conf.before-3.11`. Restoring a backup from any older version does the same, so older settings always come in.

---

## 19. Credits and licenses

CommsUnit is free software under the **GNU General Public License version 3**. Copyright © 2026 Jamie Hughes, WA7JH.

CommsUnit builds on these:

- **Dire Wolf**, by John Langner, WB2OSZ.
- **Leaflet** (BSD 2-Clause) and **Leaflet.markercluster** (MIT).
- **APRS symbols:** the aprs.fi symbol set by Heikki Hannikainen, OH7LZB.

Data sources:

- **Map data:** © OpenStreetMap contributors.
- **Coastlines in the GPS sky view:** Natural Earth, public domain.
- **Radar:** National Weather Service, through the Iowa Environmental Mesonet.
- **Rain or snow:** NOAA Multi-Radar Multi-Sensor (MRMS) precipitation type.
- **Snow on the ground:** NOAA National Operational Hydrologic Remote Sensing Center (NOHRSC).
- **Warnings:** National Weather Service.
- **Lightning:** NOAA/NWS nowCOAST, derived from Vaisala NLDN/GLD360.
- **Aircraft:** the FAA aircraft registry, and aircraft types from hexdb.io.
- **Buoys and lights:** the US Coast Guard Light List.
- **SDR tools:** dump1090 (gvanem), AIS-catcher (jvde-github) and Zadig (pbatard), downloaded from their own GitHub releases.
