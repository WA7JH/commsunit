<img src="docs/images/logo.png" alt="CommsUnit logo" width="96">

# CommsUnit

**Your whole EmComm station on one screen, even when the internet goes down.** CommsUnit puts APRS, Winlink, ICS forms, aircraft, ships, weather and your whole team's stations into one Windows program, built on the [Dire Wolf](https://github.com/wb2osz/direwolf) software TNC by John Langner, WB2OSZ. Free and open source.

Formerly **Dire Wolf Studio**. Version 2.0.0 brought the new name.

*Imagined by WA7JH · Built by Claude*

![CommsUnit's map over Puget Sound: APRS stations and objects, aircraft from ADS-B including a Coast Guard helicopter, and ships from AIS](docs/map.png)

CommsUnit runs Dire Wolf for you and adds a full station console around it:

- **Station and TNC:** start/stop, live packet monitor, audio level meter with automatic recording level, CAT/PTT, auto-restart after audio dropouts.
- **Map:** APRS stations with the full aprs.fi symbol set, objects and items, tracks, follow, focus, clustering, dark map, pop-out and full screen, offline tile cache, and map packs for a whole area without internet.
- **Objects:** create and beacon your own APRS objects over RF, APRS-IS or both.
- **Messaging:** APRS messages with acknowledgements over RF or APRS-IS, and every APRS service (WLNK-1, SMS, WXBOT, ANSRVR and more) on one-tap buttons.
- **Winlink:** a Winlink mailbox run through Pat, over the internet or by radio (packet, VARA FM, VARA HF, ARDOP) with a gateway list, automatic routing that tries the next way when one fails, CAT tuning (including the AnyTone AT-D578), sharing the APRS radio for Winlink (packet or VARA FM), named connections (sound card or hardware TNC), Winlink packet over KISS and Bluetooth TNCs, radio-only Hybrid delivery to Message Pickup Stations, peer-to-peer, and ICS forms sent by Winlink. With a Control Station, every linked station shares one mailbox: chips show who is reading and who owns the reply, so nobody answers twice, and EOC staff without a license send through the Control Station for review.
- **APRS-IS:** receive by radius, cached between sessions, and verified transmit with your passcode.
- **Aircraft (ADS-B):** from a local feeder (SBS 30003 or raw 30002) or a USB SDR, with airline colors, FAA registry lookup and law/fire/medical/military highlighting.
- **Drones (Remote ID):** from an ESP32-S3 USB receiver or another receiver's list on your network, with a line to the pilot or takeoff point. Receive only.
- **Ships (AIS):** from AIS-catcher or any NMEA feed, or a USB SDR.
- **Linked stations:** CommsUnits share what they hear over AREDN, a VPN or the internet, with the Control Station, a services host for stations without internet, shared highlights, tags and files, and sign off/rejoin.
- **Drawing and addresses:** draw areas and lines on the map, and find addresses offline from OpenAddresses or your county's own file.
- **ICS forms and packet:** ICS forms from the 201 to the 221 (plus 309), sent to linked stations with receipts; a connected-mode packet terminal; the NIFOG and other field guides saved for offline use.
- **Share the map:** a view-only map for the EOC wall, tablets, a Roku TV or your locked computer's screen saver.
- **Unattended stations:** runs as a Windows service that starts with the computer, with an unattended setting so nothing waits for a click.

## Quick start and user guide

New to CommsUnit? The **[quick start guides](docs/QUICK-START.md)** take you from download to your first packets on the map, then through linking stations, running the Control Station, Winlink, and a one-page guide for EOC staff.

![The shared Winlink mailbox at the Control Station](docs/images/winlink-inbox.jpg)

To print or share: **[quick start guides (PDF)](docs/CommsUnit-Quick-Start-Guides.pdf)** and **[user guide (PDF)](docs/CommsUnit-User-Guide.pdf)**.

The **[CommsUnit user guide](docs/USER-GUIDE.md)** covers setup, the map, aircraft, ships, weather and lightning, messaging, APRS-IS, offline use and troubleshooting.

## Download

Get the latest zip from **[Releases](../../releases)**. Unzip it into your Dire Wolf folder (next to `direwolf.exe`) and run `CommsUnit.exe` (`DireWolfStudio.exe` in releases before 2.0.0). Dire Wolf itself is not included; get it from the [Dire Wolf project](https://github.com/wb2osz/direwolf/releases).

Requires Windows 10 or 11 (.NET Framework 4.x and Microsoft Edge are built in).

## Problems and ideas

Use **Feedback** in CommsUnit's side bar, or open an [issue](../../issues/new/choose) here. Issues are public, so leave out anything private.

## Building

- **Windows:** `powershell -ExecutionPolicy Bypass -File build.ps1` (needs Visual Studio or the free Build Tools).
- **Linux/Mono:** `./build.sh` (needs `mono-devel`).

Every push builds automatically on GitHub Actions. When a push to `main` carries a new version number, the build publishes it as a release (tag `v<version>`).

The program is C# (`src/host`, one file a subject) that serves a local web page (`src/ui.html`, joined from the pieces in `src/ui` by `tools/build_ui.py`) shown in an Edge app window.

## License

CommsUnit is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License version 3** (see `LICENSE`).

Copyright © 2026 Jamie Hughes, WA7JH.

Bundled third-party components keep their own licenses:

- Leaflet: BSD 2-Clause (`src/vendor/LEAFLET-LICENSE.txt`)
- Leaflet.markercluster: MIT (`src/vendor/MARKERCLUSTER-LICENSE.txt`)
- Coastlines in the GPS sky view: Natural Earth, public domain
- APRS symbols: aprs.fi symbol set by Heikki Hannikainen, OH7LZB (`src/vendor/APRS-SYMBOLS-COPYRIGHT.md`)
- Map data © OpenStreetMap contributors
