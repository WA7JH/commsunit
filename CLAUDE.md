# CommsUnit: rules for Claude

This repo is public. It owns the **map drawing**: aircraft, ship, buoy and APRS symbols, their colors, lights and information windows.

## Related repos

- `WA7JH/pi-skyharbor-feeder` (public) owns the Raspberry Pi feeder and radio decoding. CommsUnit can read its aircraft (SBS, port 30003) and ship (NMEA, port 10110) feeds.
- Other related repos may be named in the Claude Project's instructions. If one is private, don't name it or copy its code here without asking Jamie.

## Working across repos

- When working from the CommsUnit project, change only this repo. Treat related repos as read-only.
- When working from another project, treat this repo as read-only. Describe the change needed here instead of making it.
- Before building a feature, check whether a related repo already has it.
- Fix shared code in the repo that owns it, then sync it to the others. Don't keep a separately edited copy.
- When a feature could fit another project, ask Jamie whether to include it there.
- Tell Jamie when a change here means another project needs to sync or adapt.

## Map code is shared

- The source is `src/ui.html`. `src/mapdraw.js` and `src/mapdraw.css` are generated: don't edit them by hand. After changing the drawing code, run `node tools/make_mapdraw.mjs` (needs `acorn` and `acorn-walk`).
- Other projects copy top-level drawing functions and tables out of `src/ui.html` by name. If you rename, remove or split one, say so.

## Build and release

- `src/Host.cs` is the program; `src/ui.html` is its interface.
- Build with `build.ps1` on Windows or `./build.sh` on Linux (needs `mono-devel`).
- A push to `main` with a new version number publishes a release automatically.
- Release notes come from the "What's new in <version>" section of `README - CommsUnit.txt`.
- Use US spelling ("color", not "colour").
