# Dire Wolf Studio

A Windows interface for the [Dire Wolf](https://github.com/wb2osz/direwolf) software TNC by John Langner, WB2OSZ.

*Imagined by WA7JH · Built by Claude*

![Dire Wolf Studio's map over Puget Sound: APRS stations and objects, aircraft from ADS-B including a Coast Guard helicopter, and ships from AIS](docs/map.png)

Dire Wolf Studio runs Dire Wolf for you and adds a full station console around it:

- **Station and TNC:** start/stop, live packet monitor, audio level meter with automatic recording level, CAT/PTT, auto-restart after audio dropouts.
- **Map:** APRS stations with the full aprs.fi symbol set, objects and items, tracks, follow, focus, clustering, dark map, pop-out and full screen, offline tile cache.
- **Objects:** create and beacon your own APRS objects over RF, APRS-IS or both.
- **Messaging:** APRS messages with acknowledgements over RF or APRS-IS.
- **APRS-IS:** receive by radius, cached between sessions, and verified transmit with your passcode.
- **Aircraft (ADS-B):** from a local feeder (SBS 30003 or raw 30002) or a USB SDR, with airline colors, FAA registry lookup and law/fire/medical/military highlighting.
- **Ships (AIS):** from AIS-catcher or any NMEA feed, or a USB SDR.

## User guide

The **[Dire Wolf Studio user guide](docs/USER-GUIDE.md)** covers setup, the map, aircraft, ships, weather and lightning, messaging, APRS-IS, offline use and troubleshooting.

## Download

Get the latest zip from **[Releases](../../releases)**. Unzip it into your Dire Wolf folder (next to `direwolf.exe`) and run `DireWolfStudio.exe`. Dire Wolf itself is not included; get it from the [Dire Wolf project](https://github.com/wb2osz/direwolf/releases).

Requires Windows 10 or 11 (.NET Framework 4.x and Microsoft Edge are built in).

## Building

- **Windows:** `powershell -ExecutionPolicy Bypass -File build.ps1` (needs Visual Studio or the free Build Tools).
- **Linux/Mono:** `./build.sh` (needs `mono-devel`).

Every push builds automatically on GitHub Actions. When a push to `main` carries a new version number, the build publishes it as a release (tag `v<version>`).

The program is a single C# file (`src/Host.cs`) that serves a local web page (`src/ui.html`) shown in an Edge app window.

## License

Dire Wolf Studio is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License version 3** (see `LICENSE`).

Copyright © 2026 Jamie Hughes, WA7JH.

Bundled third-party components keep their own licenses:

- Leaflet: BSD 2-Clause (`src/vendor/LEAFLET-LICENSE.txt`)
- Leaflet.markercluster: MIT (`src/vendor/MARKERCLUSTER-LICENSE.txt`)
- APRS symbols: aprs.fi symbol set by Heikki Hannikainen, OH7LZB (`src/vendor/APRS-SYMBOLS-COPYRIGHT.md`)
- Map data © OpenStreetMap contributors
