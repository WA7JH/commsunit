COMMSUNIT
Imagined by WA7JH · Built by Claude
An emergency communications station for amateur radio, built on the
Dire Wolf software TNC (direwolf 1.8.1). Formerly Dire Wolf Studio.
====================================================================

USER GUIDE
The full user guide is online:
https://github.com/WA7JH/commsunit/blob/main/docs/USER-GUIDE.md
Supported radios and interfaces:
https://github.com/WA7JH/commsunit/blob/main/docs/SUPPORTED-HARDWARE.md

GETTING STARTED
1. Unzip somewhere you can write to, such as Documents or C:\Radio.
   Avoid Program Files. Windows blocks saving the configuration there.
2. Put CommsUnit.exe in the same folder as direwolf.exe and double-click it.
3. The first time, Windows SmartScreen may say "Windows protected your PC"
   because the program isn't code-signed. Click "More info", then "Run anyway".
4. If the configuration still has the placeholder callsign N0CALL, a short
   setup guide opens: callsign, radio and connection, location, and a
   receive and transmit test. Run it again any time from Configuration.

Requirements: Windows 10 or 11. Uses the .NET Framework and Microsoft Edge
that come with Windows, so there's nothing to install.

WHAT EACH SECTION DOES
Station          Start and stop the TNC, traffic, receive level meter, counts,
                 console. Problems Dire Wolf reports (sound card, COM port,
                 ports in use, config lines, hamlib) appear as plain-English
                 cards with a button to the fix. App behavior settings live here.
Messages         APRS messages to and from your callsign as conversations.
                 Incoming messages are acknowledged automatically and sent
                 messages are retried until acknowledged, while the app is open.
Map              Heard stations and your own position on an OpenStreetMap map
                 (needs internet for the map itself).
Heard stations   Every station decoded, with distance and direction from you.
Send             Send a message, status, position or raw packet.
KISS terminal    kissutil: talk to any KISS TNC over TCP or a COM port.
Connect apps     The host and port settings for APRSIS32, YAAC, PinPoint,
                 Winlink Express, Xastir, UI-View32, Outpost and others.
Configuration    Pick your radio and how it connects; sound card and push to
                 talk fill in, with a checklist and the radio settings to
                 change. Test transmit sends one short packet with your
                 callsign. Your position can come from a fixed location
                 (typed, grid square, address, or read once from a GPS) or,
                 for mobile stations, live from a GPS receiver.
Decode packets, Test signals, Touch tone, Coordinates, Track export,
Command line, Documentation: the other Dire Wolf tools.

GPS AND LOCATION
- "Read position" works with Windows location (a built-in GPS, or Windows'
  Wi-Fi positioning) or a GPS receiver on a COM port, such as a USB GPS puck.
  It's offered in first-time setup, the beacon settings and Coordinates.
- Windows location must be allowed for desktop apps: Windows Settings >
  Privacy & security > Location, turn on Location services and "Let desktop
  apps access your location".
- For a mobile station, set "Your position comes from" to a GPS receiver.
  Dire Wolf then reads the GPS on its COM port (GPSNMEA) and sends tracker
  beacons (TBEACON), with SmartBeaconing or on a fixed schedule. Dire Wolf
  needs the COM port to itself while the TNC runs. Windows location can't
  feed Dire Wolf's live beacons; that needs a GPS on a COM port.

APP BEHAVIOR (Station page)
- When the window closes: stop the TNC and quit, or keep running in the tray.
- Start the TNC when CommsUnit opens.
- Start in the tray when you sign in to Windows, with the TNC running.
Right-click the tray icon to open the window, start or stop the TNC, view the
log, or quit. Automatic starts use the options you last started the TNC with.

GOOD TO KNOW
- Stopping the TNC sends Dire Wolf a Ctrl+C so it releases push to talk
  cleanly before it exits.
- The Windows build of Dire Wolf doesn't include hamlib, so PTT RIG lines
  won't work. Radios with a USB port are keyed through their COM port (RTS),
  or with CAT commands sent by CommsUnit (see below).

FINDING THE RIGHT SOUND CARD
- "Find my sound card" (Configuration) has two ways to tell which sound
  device is the radio: unplug it and plug it back in (the app picks the device
  that appears), or listen (live levels for every recording device; the one
  that jumps when the squelch opens is the radio).
- Sound card lists put likely radio sound cards first. Picking the receive
  device also picks its matching transmit device.
- "USB sound adapters on this computer" (under Adjust sound card and push to
  talk by hand) replaces the old USB audio & PTT page. It maps cm108's list to
  the names Windows shows, says which adapters have a PTT pin, and can use an
  adapter for sound and PTT or test its PTT pin. With more than one PTT-capable
  adapter, the exact adapter is written to the PTT line so Dire Wolf doesn't
  have to guess.

CAT PUSH TO TALK
- For radios and cables that can only be keyed with CAT commands, such as
  Digirig's AnyTone AT-D578 "with CAT" (UART) cable, CommsUnit sends
  the radio's own transmit and receive commands. Dire Wolf runs with "-d o"
  and reports each transmit; CommsUnit keys the radio on the COM port.
- Supported: AnyTone AT-D578 hand-mic protocol (115200 baud, with the
  once-a-second keepalive), Icom CI-V (with the radio's address), Yaesu
  (TX1;/TX0;) and Kenwood/Elecraft (TX;/RX;). Commands follow Hamlib.
- Choose "Digirig with a CAT-control cable" under Radio and interface, or
  "Radio CAT command" as the push-to-talk method when adjusting by hand.
- The setting is saved as a comment line in direwolf.conf
  (# CommsUnit CAT PTT: ...). CommsUnit must be running while
  you operate; the tray is fine. When Dire Wolf stops, CommsUnit always
  sends the receive command so the radio isn't left transmitting.

TEST TRANSMIT
- Keys the radio until you press the button again (with test tones, or
  silent push to talk only). Pauses the TNC while transmitting. Stops by
  itself after 5 minutes. Dire Wolf's tone mode runs about a minute at a
  time, so the radio may unkey for under a second once a minute.
- CommsUnit only listens on this computer (127.0.0.1), and every request
  needs a random key created at launch.
- Address lookup uses OpenStreetMap's Nominatim service and the map uses
  OpenStreetMap tiles; both need an internet connection.
- Settings and the log are in %LOCALAPPDATA%\CommsUnit.
- Includes Leaflet 1.9.4 (BSD 2-Clause license, see LEAFLET-LICENSE.txt).

IF DIRE WOLF STOPS BY ITSELF
- Dire Wolf quits ("Terminating after audio device 0 input failure") if
  the sound card goes silent for 2 seconds, which happens when a USB
  interface drops out for a moment. It doesn't try again on its own.
- CommsUnit restarts it after a few seconds and says so on the Station
  page. If it keeps stopping right after each restart, CommsUnit stops
  trying and asks you to check the radio or interface. Turn this off under
  App behavior ("Restart the TNC automatically...").
- If it happens when the radio transmits, RF is getting into the USB or
  audio cable. Put clip-on ferrites on the USB cable at both ends and on
  the radio cable, keep the antenna and coax away from the computer, try
  lower power, and plug the interface directly into the computer.
- Everything Dire Wolf prints is saved to direwolf.log in
  %LOCALAPPDATA%\CommsUnit (App behavior > Show Dire Wolf's log, or the
  tray menu).

LIVE OUTPUT FROM DIRE WOLF
- Dire Wolf doesn't flush its output, so when another program reads it
  through a pipe, Windows holds it back in 4 KB chunks. The level meter,
  received packets and CAT push to talk would all lag. CommsUnit runs Dire
  Wolf in a hidden pseudo console (Windows 10 version 1809 or later) so its
  output arrives immediately. On older Windows it falls back to a pipe.

MAP
- Stations and objects show with their APRS symbols (the aprs.fi symbol set
  by Heikki Hannikainen, OH7LZB; see APRS-SYMBOLS-COPYRIGHT.md).
- Objects and items appear under their own names, not as the station that
  sent them. Removed (killed) objects fade out.
- Show: Heard on the radio, From APRS-IS (internet), or Both. APRS-IS is a
  receive-only connection to rotate.aprs2.net for the area around your
  station's location, so it needs that location set under Beacon.
- Moving stations leave a trail. Click a station and choose Follow to
  highlight its track; "Keep it centered" keeps the map on it (dragging the
  map turns that off). The map's choices are remembered.

OBJECTS
- Add object, then click the map. Objects are sent with your callsign
  through the TNC, then repeated on the schedule you pick while the TNC runs,
  even with the window closed. Drag one to move it. Deleting sends it once
  more as removed so other maps drop it (do this with the TNC running).

RECEIVE LEVEL
- One meter for each radio (3.64). The verdict goes by the typical level of the
  stations heard lately. Click a radio for its settings.
- "Adjust the Windows recording level for me" moves the recording level of that
  radio's sound device toward 50 when it's well off, also with the window
  closed. The - and + buttons change it by 3 dB and turn the adjusting off.

AIRCRAFT (ADS-B)
- Tick Aircraft above the map. Set the receiver on the Configuration page: address
  (127.0.0.1 if it runs on this computer), port, and format. Decoded
  positions (BaseStation, usually port 30003) is the default; Raw messages
  (usually port 30002) has CommsUnit decode the ADS-B frames itself.
- Aircraft not heard for a minute drop off. Click one and choose Follow to
  draw its track.

MAP IT
- Stations and objects with a position have a Map it button on the Heard
  stations page, in the Station traffic list, and in My objects.
- On the Coordinates page, Show on map drops a pin on CommsUnit's map. The
  grid converter also takes Maidenhead grid squares, like CN87tn.

APRS-IS AREA
- Pick from 15 to 1,000 miles, or Custom distance to type your own.

MAP TILES ARE SAVED
- Map pieces you look at are saved in %LOCALAPPDATA%\CommsUnit\tiles and
  reused for at least 7 days, then checked with OpenStreetMap for changes. If
  the internet is down, saved pieces are shown however old. Areas you haven't
  viewed aren't downloaded ahead of time (OpenStreetMap doesn't allow that).
  Pieces not used for 90 days are deleted.

STATIONS AND MESSAGES
- Clicking a callsign anywhere opens it on the map. The map popup has Send
  message (opens Messages with that station) and a link to aprs.fi.

OBJECT SYMBOLS
- Add object shows every APRS symbol from both tables, with a search box. For
  alternate-table symbols you can add an overlay letter or number.

MAP VIEW
- Names shows or hides the labels on everything (aircraft altitude too).
- Dark map shows the same map pieces with dark colors.
- Size sets how big symbols are. Zoom scaling makes them shrink as you zoom
  out (all the way left keeps one size).
- Focus (in a station's, object's or aircraft's popup) hides everything else.
  Show everything brings it back.
- Pop out opens the map in its own window. Full screen fills the screen
  (Esc to exit).

AIRCRAFT COLORS AND TAIL NUMBERS
- Airlines show in their own colors, military aircraft grey, private aircraft
  white. Law enforcement flashes red and blue, firefighting red and amber,
  medical blue and white. See "Aircraft colors" under the map.
- US tail numbers are worked out from the aircraft's address. Owners and
  models come from the FAA registry: Configuration > Aircraft (ADS-B) >
  Download FAA registry (about 60 MB, refreshed monthly). Add your own tags
  there (for example "N123AB law") when an aircraft isn't recognized.
- The port follows the format (30003 decoded, 30002 raw). Choose "Use a
  different port" if your receiver uses another one.

SYMBOLS
- Every symbol picker (Station, Beacon, setup, Add object) shows the full
  APRS symbol set with search and overlays.

AIRCRAFT AND SHIPS: RECEIVER OR SDR
- Configuration > Aircraft (ADS-B) and Ships (AIS) each start with one
  choice: "I already have a receiver or feeder" (connect over the network, as
  before), "Use an SDR plugged into this computer", or Off. Existing feeder
  settings carry over unchanged.
- With an SDR, CommsUnit downloads the decoder from its official GitHub
  release the first time (dump1090 from gvanem/Dump1090 for aircraft,
  AIS-catcher from jvde-github/AIS-catcher for ships) into
  %LOCALAPPDATA%\CommsUnit\sdr, then runs it. Other programs on your
  network can use the data on this computer's ports 30003/30002 (aircraft)
  and 10110 (ships).
- Each SDR covers one band, so aircraft (1090 MHz) and ships (162 MHz) need
  one SDR each, with suitable antennas.
- SDR receivers on this computer lists RTL-SDR, Airspy, HackRF and SDRplay
  devices and whether their driver is ready. RTL-SDR and HackRF need the
  WinUSB driver: Install driver downloads Zadig (the standard tool) and walks
  you through it. SDRplay needs SDRplay's own driver installer.
- Ships show by type: Washington State Ferries green and white, law
  enforcement and Coast Guard flash red and blue, search and rescue orange
  and white, medical blue and white, military grey. See "Ship colors" under
  the map.

MAP CONTROLS
- Hide controls (on the map toolbar) gives the map more room. Show controls
  (top right of the map) brings them back.

INFO WINDOWS AND AIRCRAFT FILTER
- Clicking anything on the map opens an info window that follows the map's
  Dark map setting. Aircraft show their airline under the callsign.
- "Aircraft colors and filter" under the map lists the airlines and kinds of
  aircraft on the map with counts. Untick one to hide it, choose "only" to
  show just that one, or Show all. Your choice is remembered.

APRS-IS IN THE BACKGROUND AND SAVED
- While there's an internet connection and your station location is set,
  CommsUnit keeps collecting APRS-IS for the map even when it shows only
  the radio, so switching to APRS-IS or Both shows everything at once. Turn
  this off under App behavior if you're on a metered connection.
- The latest position of each APRS-IS station and object is saved in
  %LOCALAPPDATA%\CommsUnit\aprsis-cache.txt (every minute and at exit)
  and comes back after a restart, even offline.

CROWDED MAPS AND OLD STATIONS
- Group crowded symbols combines nearby stations and objects into numbered
  circles when zoomed out. Click one to zoom in. Aircraft, ships and your own
  objects aren't grouped.
- Remove after: stations and objects fade at half this time and disappear
  after it (default 2 hours, or Never). Your own objects always stay.

HIDING A STATION ON THE MAP
- Heard stations: every station has Hide on map next to its callsign. It
  hides the station and all the objects it sends. Station and object info
  windows on the map have the same button. A note above the map lists hidden
  stations with a show link; hidden stations stay hidden after a restart.

AIRCRAFT LIGHTS
- Aircraft lights (map controls) shows flashing white wingtip strobes
  alternating with a red anti-collision beacon, at 40 cycles per minute (the
  FAA minimum for anticollision lights). Navigation lights adds steady
  red (left) and green (right) wingtip lights. Both are remembered. If Windows
  is set to reduce animations, the lights show steadily instead of flashing.

LAW ENFORCEMENT, FIRE AND MEDICAL STAND OUT
- These aircraft (and law enforcement, search and rescue and medical ships)
  are drawn half again as large, on top of everything else, with pulsing
  rings in their colors and no wingtip strobes. They keep their labels even
  with Names turned off.

YOUR STATION ON THE MAP
- Your station's dot follows the Size and Zoom scaling sliders like every
  other symbol. My label shows or hides your callsign (MYCALL from
  Configuration) next to it; the dot stays either way.

SENDING TO APRS-IS (INTERNET)
- Configuration > Sending to APRS-IS: tick Transmit to APRS-IS, enter your
  APRS-IS passcode (or Generate from my callsign; for your own licensed
  callsign only) and Save. The status shows when APRS-IS has verified it.
- Position beacon over the internet: Off, same schedule as your radio beacon,
  or every 10 to 60 minutes. Send beacon now sends one right away. If Dire
  Wolf's IGate already sends a beacon to APRS-IS (sendto=IG), CommsUnit
  won't send a second one.
- Objects: each object has Send by Radio, Internet or Both. Internet objects
  repeat on schedule even with the radio and TNC off.
- Messages: each conversation has Send by radio, internet or both. Messages
  that arrive over the internet are acknowledged over the internet, and the
  reply goes back the same way unless you choose otherwise.
- Safeguards: nothing is sent until Transmit is on and the passcode is
  verified; at most 20 packets a minute; the same packet at most once every
  20 seconds; every packet sent shows on the Station page as "Sent to
  APRS-IS" and in studio.log.

SHIP LIGHTS
- With Navigation lights on (Map page), ships show steady running lights
  like the real thing: a white masthead light forward, red on the port side,
  green on the starboard side and a white sternlight. They turn with the
  ship's heading.
- Ships at anchor, or stopped (under half a knot), show a white all-round
  anchor light; ships 50 m or longer (when AIS reports their size) show two,
  fore and aft. Moored ships show none.
- A ship's length now appears in its map window when AIS reports it.

MORE THAN ONE AIRCRAFT SOURCE (978 MHz UAT)
- Configuration page, Aircraft, More aircraft sources: add up to 8 sources
  used at the same time as the main one. Types:
  - Decoded aircraft list (aircraft.json over HTTP): the standard file that
    dump1090-fa, dump978-fa/skyaware978, readsb and tar1090 publish, for
    example http://192.168.1.20/skyaware978/data/aircraft.json. Read about
    once a second.
  - Decoded positions (BaseStation, port 30003) or Raw messages (30002).
- Tick 978 MHz UAT for a UAT receiver (ticked for you when the address
  contains 978). Its aircraft get a small UAT tag on the map, and the
  aircraft window shows which band each plane was heard on.
- A plane heard by more than one source shows once (matched by its ICAO
  address). The freshest position wins; callsign and altitude come from one
  source at a time so they don't jump between feeds.
- Ground rebroadcasts (TIS-B and ADS-R) of a plane you already hear directly
  are ignored. Traffic known only from a rebroadcast shows with a grey
  TIS-B tag.
- Each source shows its own status (receiving, how many aircraft, or what is
  wrong). Press Save sources after changes.

SENDING AIRCRAFT TO APRS
- In an aircraft's window on the map, Send to APRS sends it as an APRS
  object (named by its callsign or tail number) with course, speed and
  altitude: by radio, internet or both, every 1 to 10 minutes. Helicopters
  use the helicopter symbol when the model is known. Aircraft being sent
  show a blue APRS tag on the map.
- Stop sending to APRS removes it from other stations' maps. It is also
  removed automatically when the aircraft has had no position for 3 minutes.
- Configuration, Aircraft: optionally send every law enforcement,
  firefighting, medical and Coast Guard aircraft automatically.
- At most 10 aircraft at once; every packet counts toward the usual
  transmit limits.

RELIABLE OBJECT REMOVAL
- Deleting or renaming an object (or stopping an aircraft) sends the removal
  ("killed" object) three times: right away, after about 1 minute and after
  about 5 minutes, by the same route the object used.
- If the TNC is stopped, radio removals wait and go out when it starts, even
  if CommsUnit was closed in between.

COAST GUARD AND HIGHLIGHT
- Coast Guard aircraft (flight IDs like C6051 or C2004) flash orange and
  white, and Coast Guard ships now use the same orange and white. Other law
  enforcement vessels stay red and blue.
- Highlight: the Highlight button in an aircraft's window (or "highlight" in
  Your own tags) makes it flash yellow while keeping its normal color.
- New tags for Your own tags: cg (Coast Guard) and highlight.

EMERGENCY SQUAWKS
- Aircraft squawking 7500 (hijack), 7600 (radio failure) or 7700
  (emergency), or broadcasting an ADS-B emergency status, flash red on the
  map above everything else, with the code next to their name. Emergencies
  are never hidden by the aircraft filter.
- A red banner at the top of CommsUnit lists them with distance and
  bearing (click the name to go to it) and sounds a repeating two-tone
  alarm. Silence alarm stops the sound for those aircraft; they keep
  flashing until their code changes. A new emergency sounds again.
- Configuration, Aircraft, Emergency squawks: sound on or off, volume, no
  sound for 7600, and Test alarm. The pop-out map window shows the banner
  but doesn't sound, so you don't hear it twice.
- Works with all aircraft sources: BaseStation (30003), raw messages (30002)
  and aircraft.json from 1090 and 978.

APRS SERVICES
- Messages, APRS services: simple forms for the common APRS message
  services. Each form shows exactly what it sends ("Sends to ...") and the
  answer arrives in that service's conversation.
  - Ask a station: position now (?APRSP), who it hears directly (?APRSD),
    its path (?APRST), resend its objects (?APRSO), what it answers
    (?APRS?), its software (?VER). Also from the Ask button in a station's
    map window or a conversation.
  - Text a phone (the APRS SMS gateway: US, Puerto Rico, Canada, Australia,
    UK; the phone signs up once at aprs.wiki), with a phone book.
  - Email through Winlink APRSLink (WLNK-1): list, read, reply, delete and
    send. Longer text goes in parts, each after the last is acknowledged.
  - ANSRVR groups: join, send, leave, list. Groups you join here are
    renewed every 11 hours so your membership doesn't lapse.
  - Who is a callsign (WHO-IS), Where is a station (WHERE, with distance
    alerts), Airport weather (WXBOT, translated into plain English),
    Nearest voice node (AVRS), Nearby places (QRU, shown on the map).
- These services live on the internet side of APRS: they default to
  sending by internet when Transmit to APRS-IS is on. By radio they need an
  IGate that passes messages both ways.

ANSWERING QUERIES
- On by default: when another station sends ?APRSP, ?APRST/?PING?, ?APRS?
  or ?VER to your callsign, CommsUnit answers the way it came (radio with
  the TNC running, internet with Transmit to APRS-IS on), at most once per
  station and question every 5 minutes. Turn it off under Configuration,
  Answering queries. Works with the window closed.

HOSTING GROUPS
- Run your own group from this station: Messages, APRS services, Host
  groups (or Group settings in a group's conversation). KITSAPDEM is set up
  as a starter: open to anyone, radio and internet.
- Stations send to the group name: J or CI to join, U or CO to leave, L or
  ? for the member list, anything else goes to every member. Messages go out
  from your callsign labeled [KITSAPDEM], with acknowledgements and retries.
  A member who simply replies to your callsign is treated as group traffic.
- Each group: name (up to 9 letters and numbers), welcome line, open or
  only your list of callsigns, radio/internet/both, hours before quiet
  members are dropped (12), most members (20), paused. Up to 6 messages per
  member per 10 minutes.
- The group shows as a conversation with its member list; type to message
  everyone, and remove a member with the x by their name.
- Works while CommsUnit runs, even with the window closed.

GROUPS PAGE
- Messages, Groups (or APRS services, Find and join groups):
  - My groups: the groups you've joined, with Open chat and Leave, and when
    each was last renewed (every 11 hours, automatically). Check with
    ANSRVR asks which groups it has you in.
  - Find a group: Check a group (asks ANSRVR how many members a group has),
    Event groups on CQSRVR (its list of active groups), and a list of
    well-known groups you can add to. Join buttons throughout. ANSRVR has
    turned off its full group list, so there's no complete directory.
  - Groups you host: KITSAPDEM and any others, with Open chat and Settings.
- Each group you join gets its own conversation: messages relayed from the
  group show there with the sender's callsign, and typing there sends to
  everyone in the group (CQ GROUP text through its server).

VERSION LINE
- Under the logo: CommsUnit's version and the Dire Wolf version in your
  folder (read from Dire Wolf itself, so it stays right after an upgrade).
  Click it for the About section.

CONFIGURATION MENU
- The Configuration page has a menu on the left: Station, Radio, APRS,
  Internet, and Aircraft and ships. Each shows a status line (your callsign,
  push to talk, beacon/digi/IGate, APRS-IS sending, aircraft sources).
- Find a setting: type a word such as "PTT" or "passcode" to jump to it.
- The page reopens on the group you used last. Leaving a group with unsaved
  changes in its own Save sections asks first. Links elsewhere that point to
  a setting open the right group.

MAP: BACKGROUND, MY STATION, WEATHER
- Map slider: fades the map background (20-100%) so stations, aircraft and
  ships stand out.
- My station: shows or hides your own dot (and its label).
- Weather radar: live NWS radar (US), updating itself every 5 minutes, with
  its own strength slider and the radar's time. Play loops the last 50
  minutes, then returns to live.
- Warnings: active National Weather Service warnings outlined on the map;
  click one for details. Warnings covering your own station (including
  county-wide ones) show as a red button above the map.
- Weather labels: temperature and wind next to APRS weather stations.

INTERNET STATUS AND OFFLINE USE
- A small globe at the top right stays gray while the internet works. When
  it's unreachable it turns amber and reads "Offline - using saved data".
  Click it (or Tools, Internet) for each service's status, when it last
  worked, and what's saved: map tiles, radar, warnings, APRS-IS stations and
  objects, the FAA registry. Local feeders are listed separately.
- Offline, everything on radio works as usual; the map, radar, warnings and
  APRS-IS stations show from what was saved. A message going by internet
  goes by radio instead if the TNC is running, otherwise it waits and goes
  out when the internet is back (up to 30 minutes).

SHIP NAMES
- Ships broadcast their names separately from their positions, about every
  6 minutes. Until a ship's name arrives, the map shows its MMSI number.
- CommsUnit remembers every ship name, call sign, type and size it decodes
  (ships-known.tsv in CommsUnit's data folder), so ships heard before are
  named right away, even after a restart. Ships not heard for 90 days are
  forgotten.

SENDING SHIPS TO APRS
- In a ship's window on the map, Send to APRS sends it as an APRS object
  (named by the ship's name, or its MMSI until the name is known; ship or
  sailboat symbol; course and speed), by radio, internet or both. It's
  removed from other maps when the ship hasn't been heard for 10 minutes or
  you stop it. Ships at anchor or tied up are updated every 10 minutes at
  most.
- Configuration, Aircraft and ships, Send aircraft and ships to APRS: choose
  what to send automatically: law, fire, medical and Coast Guard aircraft;
  Coast Guard, law enforcement and search-and-rescue vessels; Washington
  State Ferries. At most 10 aircraft and ships at once.

UAT AND TIS-B
- The 978 UAT and TIS-B markers moved off the map labels into the aircraft
  window, next to its title.

BUOYS AND LIGHTS
- Buoys and lights on the map: aids to navigation sent by AIS (AIS message
  21, as decoded by AIS-catcher) appear with US buoy colors and shapes: port
  hand green, starboard hand red ("red right returning"), preferred channel
  banded, cardinal, isolated danger, safe water, special (yellow), lights.
  Virtual aids (AIS only, no physical buoy) are drawn dashed and have no
  light. An aid reporting itself off position gets a red "!" and a warning in
  its window.
- Lights flash their published pattern from the Coast Guard Light List, for
  example Fl G 4s (green flash every 4 seconds), Q R (quick red), Iso W 6s,
  Mo (A) W 8s. Aids not in the Light List use the standard pattern for their
  type. Each aid's window describes the light in plain words, with its Light
  List number, range and height.
- Light List: CommsUnit downloads the district around your station
  (District 13 for Washington and Oregon) and refreshes it weekly when
  online; it's saved for offline use. Its status is on the Network page.
- Map switches: Buoys and lights, and Light flashing (off = steady glow).
- Not for navigation. Always use official charts and the Light List.

What's new in 1.27.0
--------------------
- Ships have their own "Send ships to APRS" settings in the Ships (AIS)
  section: automatic sending (Coast Guard/law/SAR vessels, Washington State
  Ferries), Send by, Update and Path. Your earlier choices are carried over.
- Smart updates: aircraft and ships sent to APRS go out early (never more
  than once a minute) when an aircraft turns more than 20 degrees, climbs or
  descends 1,000 ft, or changes speed a lot, and when a ship turns or changes
  speed. Course and speed are in every packet.
- Parked aircraft and ships at anchor or tied up slow down: 2, 4, 8, 16, then
  every 30 minutes (or your own rate if slower).
- Your own objects decay too: after you create or change one it's sent now,
  then after 2, 4, 8 and 16 minutes, settling at the rate you chose.
- No more doubles: when someone else's APRS object is an aircraft or ship
  you're receiving directly, only your own (fresher) one is shown. The
  window says "Also on APRS as ... from ...". If your own track drops, the
  APRS object comes back.
- Map: Light brightness slider for buoy and light glows.

What's new in 1.28.0
--------------------
- The Map page controls are in sections: APRS, Aircraft, Marine, Weather and
  Map (names, size, zoom scaling, background, dark map, pop out, full screen).
- Buoys and lights flash out of step with each other, like the real ones.
  Each keeps its published pattern, color and timing.
- The "All lights (Light List)" map layer is gone. CommsUnit still downloads
  the Coast Guard Light List and uses it to give AIS buoys their published
  flash patterns.
- Washington State Ferries that broadcast their name with "WSF" in front
  (for example "WSF KALEETAN") are now recognized: green and white on the
  map, and included in automatic ferry sending.

What's new in 1.29.0
--------------------
- Washington State Ferries are recognized by MMSI (the whole fleet, from
  WSDOT's VesselWatch), so they're green and white from their first
  position, whatever name they broadcast. Name matching stays as a backup.
- Aircraft are shown as what they are: helicopter (with a turning rotor),
  small airplane, airplane, glider or balloon. CommsUnit uses the aircraft's
  own ADS-B category first, then the FAA registry, then the model name.
  The aircraft window shows the type.
- Aircraft sent to APRS use the matching symbol: helicopter, small
  aircraft, large aircraft, glider or balloon.
- The FAA registry now keeps each aircraft's type. A registry saved by an
  earlier version is downloaded again once to get it.
- Tip: SBS (port 30003) doesn't carry the aircraft category. If your
  receiver publishes aircraft.json for 1090 MHz too (dump1090-fa:
  http://<pi>/skyaware/data/aircraft.json), use that as a source to get it.

What's new in 1.30.0
--------------------
- Weather color key: with Weather radar on, a key in the lower right of the
  map shows what the radar colors mean, from very light (blue) through
  light, moderate and heavy to hail (magenta), with dBZ values. With
  Warnings on, it also lists the warning types in view and their outline
  colors (dashed = watch). It hides with the map controls.
- List window on the map: stations by callsign (objects left out), aircraft
  by tail number, and ships by name (or MMSI until the name arrives), in
  groups you can open and close, with a search box. Click a row to find it
  on the map. Drag it by its title bar, resize it from the corner, and show
  or hide it with the List button (with the map controls, or on the map
  itself). It remembers where you left it, and it follows the map's
  filters.

What's new in 1.31.0
--------------------
- Track lines only when you ask: the map no longer draws a line behind
  every moving station. Open a station's (or aircraft's or ship's) window
  and press Show track; press Hide track to turn it off. CommsUnit keeps
  collecting positions either way, so a track shows the recent path as soon
  as you turn it on. Tracked stations are remembered after a restart.
- The station you Follow still shows its track, in yellow.
- Clear all tracks (APRS section of the map controls) turns them all off.
- Removed objects disappear from your own map: when CommsUnit stops sending an
  object (an aircraft or ship that went out of range, or one you deleted),
  it now removes it from its own map as soon as the kill goes out. A
  removed object received from another station is hidden too, and comes
  back if that station reports it again.

What's new in 1.32.0
--------------------
- The Internet page is now the Network page.
- Work offline: a switch on the Network page (and the Online pill at the
  top of the window) stops every internet connection: APRS-IS, weather,
  new map areas, FAA registry and Light List updates, and address lookups.
  If Dire Wolf runs an igate, it restarts for a few seconds without it
  (from a copy of your config; your direwolf.conf isn't changed). Your
  radio, your Pi's aircraft and ship feeds, and saved data keep working.
  CommsUnit remembers the setting after a restart. Messages and objects set to
  go by internet wait until you're back online.
- Each internet service has its own button: Reconnect (APRS-IS, Dire Wolf's
  igate), Refresh (weather, map tiles in view) or Check now (FAA registry
  and Light List, downloaded only if a newer one is out).
- Local network status: a Local pill at the top turns amber when a local
  source goes quiet and red when it can't be reached, naming the source.
  The Network page lists each local source (radio, 1090 aircraft, 978
  aircraft lists, ships) with its status, when data last arrived and a
  Reconnect button.
- Presentation mode (Tools > Presentation): record traffic (APRS from radio
  and internet, aircraft, ships and buoys) for 15 minutes to 2 hours, with
  weather radar if you like, then replay it at 1x, 2x or 4x. While a
  recording plays, nothing is transmitted (the TNC stops and APRS-IS pauses;
  both come back when you exit), passcodes are hidden, Messages are hidden
  unless you show them, and a banner says it's a replay.
- Fix: the pop-out map (or any window opened after the TNC had been running
  a while) showed no radio stations. New windows now attach to the running
  TNC, and CommsUnit keeps the last 2 days of radio stations, like it does for
  APRS-IS, so they show right away.

What's new in 1.32.1
--------------------
- Fix: some aircraft double flashed their red anti-collision beacon. Each
  position update redrew the icon and restarted its lights; the light timing
  now carries on across redraws, so the red beacon flashes once every 1.5
  seconds. (The white wingtip strobes double flash on purpose, like many
  airliners' do.)

What's new in 1.33.0
--------------------
- The map's List window uses the map's tags and colors: each aircraft and
  ship has a color swatch, and tagged ones carry a label: Coast Guard
  (orange and white), Law enforcement, Firefighting and Medical (flashing in
  their colors), Highlighted (yellow), Emergency with its squawk (flashing
  red), Search and rescue, and Ferry (green and white). Tagged aircraft and
  ships are listed first, emergencies at the very top. Search finds tags too
  ("coast", "ferry", "emergency").

What's new in 1.34.0
--------------------
- Aircraft are drawn as their real type: airliner, wide-body, four-engine
  jet, regional jet (engines on the tail, like the E145), business jet,
  turboprop (Q400, ATR, C-27J), four-engine turboprop (C-130), light twin,
  high-wing and low-wing singles, military jet, helicopter, the Coast Guard's
  MH-65 Dolphin and MH-60 Jayhawk, tandem-rotor helicopter (Chinook),
  tiltrotor (Osprey), drone, glider and balloon. Rotors spin; tandem and
  tiltrotor pairs turn opposite ways.
- Where the type comes from: your feeder's own type code (readsb or tar1090
  aircraft lists) first, then a one-time online lookup per aircraft
  (hexdb.io, saved in aircraft-types.tsv so it works offline afterwards),
  then the FAA registry and the aircraft's ADS-B category. Coast Guard
  callsigns C65xx and C60xx are Dolphins and Jayhawks even before a lookup.
  The aircraft window's Type row shows the type code and model. Turn the
  lookup off in Configuration > Aircraft and ships if you like.
- Highlight ships: a Highlight button in each ship's window gives it the
  same yellow rings and "Highlighted" list tag as aircraft. Configuration >
  Aircraft and ships > Ships has "Your own tags" for ships, by MMSI or name:
  highlight, cg, law, sar or ferry.

What's new in 1.35.0
--------------------
- Helicopter rotors now have the same number of blades as the real aircraft:
  2 for a Robinson or Bell 206, 3 for an AS350/H125, 4 for an EC135, MH-65
  or Black Hawk, 5 for an AW139 or H160, 6 for an MD 600. The blade table is
  built into CommsUnit, so it works offline. US helicopters CommsUnit hasn't looked
  up yet are matched by the model name in the FAA registry already saved on
  your PC. Where one type covers versions with different counts, the lowest
  is used. Unknown helicopters get two blades.
- Rotors are drawn as separate blades without the faint ring. The Chinook
  has two 3-blade rotors turning in opposite directions and a rounded nose.
- Helicopter bodies are slimmer. Types with a shrouded tail rotor (MH-65
  Dolphin, EC120, EC130, EC135, EC145 T2, EC155, H160) use the Dolphin body
  with the round tail.
- The aircraft popup shows the blade count, for example "4-blade rotor".

What's new in 1.36.0
--------------------
- Aircraft landing lights that follow what the aircraft is doing: off above
  10,000 ft, on below it, brightest on final approach (descending below
  2,500 ft) with wing lights flashing alternately (wig-wag), a short taxi
  light when moving on the ground, and helicopters lit below 1,000 ft under
  60 kt. They show with the Aircraft lights switch.
- CommsUnit now reads vertical rate and on-ground from every ADS-B source (raw
  Mode S, SBS and aircraft.json). The aircraft popup shows "climbing" or
  "descending" with the rate, or "On the ground".
- Navigation lights for airplanes and helicopters now have their own switch
  in the map's Aircraft section, on by default. The Marine section's switch
  is renamed Running lights and covers ships only.
- The map controls are split: the APRS section has what to show, tracks,
  your station, Remove after, Night lights and Add object; Show all, Zoom
  to new stations and Group crowded symbols moved to the Map section.
- APRS vehicles (car, police car, ambulance, fire truck, jeep, pickup, SUV,
  van, bus, RV, semi, work vehicle, tractor, motorcycle, bicycle, train) are
  drawn from above and turned to the direction they're going. Parked, they
  keep their last heading.
- Night lights (APRS section, on by default): from 30 minutes before sunset
  to 30 minutes after sunrise, worked out at each station's own position,
  vehicles show headlights, amber and red markers and taillights (parked:
  markers and taillights only), houses get a porch light, and EOCs,
  schools, hospitals, fire and police stations get lit windows.
- Light bars flash on police cars (red and blue), ambulances and fire trucks
  (red and white), and work vehicles' amber beacons, when the comment says
  responding, emergency, code 3 or en route, or the station sends the APRS
  emergency code. School buses flash amber while moving and red with the
  stop arm out when stopped (comment "loading" or "unloading"). The Flash
  lights button in a vehicle's popup turns it on or off by hand.
- The MH-60 Jayhawk / Black Hawk body is slimmer, like the other
  helicopters.

What's new in 1.37.0
--------------------
- The map's APRS controls are a panel like the others instead of a full-width
  bar. On a wide window all five panels (APRS, Aircraft, Marine, Weather,
  Map) sit in one row.
- Ships are drawn from above by type: container/cargo, tanker, passenger,
  tug, fishing, sailing, pleasure craft, high-speed craft, pilot, search and
  rescue, law enforcement, Coast Guard cutter, military, dredger and other.
  Stopped ships keep their last heading instead of turning into a circle.
- Washington State Ferries are double-ended, with one stack (Jumbo Mark II,
  Jumbo, Kwa-di Tabil, Evergreen State) or two (Issaquah, Super, Olympic).
  At night the bridge at the front shows red and green sidelights and the
  bridge at the back a white light; at anchor, white lights at both ends.
- Marine navigation lights are bigger and brighter, with the standard rules:
  masthead, sidelights and sternlight under way (no masthead under sail;
  towing adds a second masthead and a yellow towing light), white anchor
  lights at anchor, none when moored.
- Your own ship names: Configuration has a Ship names box (one ship per line,
  MMSI then name), and a ship showing only its MMSI has a Name this ship
  button. A name the ship sends over AIS still wins; yours never expire.
- Presentation mode has a Simulation: a ten-minute scene around your station
  that shows the map's features on cue (aircraft lights, helicopters,
  ferries, light bars, the school bus, night lights and more). Pick Real,
  Day or Night; Night shows every light. It loops, works offline and
  transmits nothing.

What's new in 1.38.0
--------------------
- Kitsap Transit fast ferries are drawn as catamarans in the Kitsap Fast
  Ferries livery: Rich Passage 1, Reliance and Lady Swift, and the larger
  Enetai and Commander.
- The APRS repeater symbol (/r) is a painted lattice tower with antennas and
  a dish, lit to FAA AC 70/7460-1M: a white strobe on top by day (40 a
  minute) and a red beacon and side markers flashing together at night (30 a
  minute), with night worked out at the tower.
- Station, object and ship windows show the new drawing. APRS windows also
  show the APRS symbol with its name and code (for example "APRS symbol:
  Police (/P)"); ship windows show the AIS type. The map's List window uses
  the same drawings.
- An Add object button in the map's upper right corner, there even when the
  controls are hidden or in full screen.

What's new in 1.39.0
--------------------
- Tagged aircraft (Coast Guard, law enforcement, firefighting, medical) now
  show the normal strobes, beacon, navigation and landing lights, and keep
  their tag colors; Coast Guard aircraft shift between orange and white.
  Pulsing rings stay only on aircraft you highlight and on emergencies.
- Kitsap Transit fast ferries are also recognized by MMSI, and Finest and
  Solano are added.

What's new in 1.40.0
--------------------
- APRS aircraft symbols (helicopter, small and large aircraft, glider,
  balloon) are drawn like the map's aircraft, turned to their course, with
  navigation lights and strobes.
- Your own aircraft and ship objects stay hidden the whole time CommsUnit is
  sending them, so the copy no longer shows up in the minutes after the real
  aircraft drops off the map.
- A Kill button in the window of any object your station sent: CommsUnit's
  own objects, aircraft and ships it's sending, and objects your callsign
  sent from another program (a one-off removal with the same name).

What's new in 1.41.0
--------------------
- Fixed: leaving presentation mode could leave the page reloading over and
  over and bring the simulated traffic back. Exiting now clears it.
- Fixed: the map kept jumping during a presentation. Zoom to new stations
  pauses while a recording or simulation plays; the simulation zooms to your
  station once, and markers are only redrawn when their picture changes.
- The simulation runs as five two-minute scenes (aircraft lights; ferries and
  ships; emergency vehicles; the school bus; helicopters and night lights),
  each clearing away when the next starts.
- Captions at the top of the map say what each scene shows and what to
  watch, and briefly highlight it. A Captions switch on the presentation
  banner hides them.
- The simulation checks the map around your station: ships and buoys go on
  water, vehicles and buildings on land. If the map isn't saved and you're
  offline, it says so on the banner and places things without checking.
- Aircraft always draw above ships and APRS stations.
- Ships tagged Coast Guard or search and rescue flash their hull orange and
  white, law enforcement red and blue, instead of rings; ships you highlight
  keep yellow rings.

What's new in 1.42.0
--------------------
- A weather alert at your station now shows on the map itself, top left,
  so it's there with the controls hidden, in full screen and in the pop-out
  map. With more than one alert it shows the most serious first (warning,
  then watch, then advisory) and how many more there are.
- Repeater towers flash out of step with each other instead of all at once.

What's new in 1.43.0
--------------------
- Landing lights are much easier to see: at night a long, bright beam with a
  glow at the nose and bigger wing lights; by day shorter and softer. Night
  is worked out at each aircraft's position.
- The weather alert for your station sits at the top center of the map. In
  a presentation, the captions move down below it.
- Repeater towers that would overlap on screen are drawn as one tower with
  a count. Click it for the list; zoom in and they separate, each flashing
  on its own timing.

What's new in 1.44.0
--------------------
- Landing lights and vehicle headlights are a middle length: the beam starts
  right at the nose or headlights, is brightest there, and fades within about
  one length of the aircraft or vehicle. Headlights get a glow like the
  landing lights. Shorter and softer by day, as before.
- Add object is no longer in the APRS panel; use the button on the map.

What's new in 1.45.0
--------------------
- A station or object pop-out now shows over the weather warning at the top
  of the map. The warning comes back to the front when the pop-out closes.
- Repeater towers grouped together when zoomed out no longer show a count.
  Click the tower to see how many are there and pick one.

What's new in 1.46.0
--------------------
- A small full screen button on the map, under the zoom buttons, fills the
  screen with just the map. Click it again or press Esc to exit. The old Full
  screen button above the map is gone.
- SDR receivers: "Download SDR tools for offline use" gets Zadig, AIS-catcher
  (regular and SDRplay) and dump1090 now, so driver installs and decoders work
  later without the internet. They're kept in %LOCALAPPDATA%\CommsUnit\sdr.
- Fixed: the SDRplay version of AIS-catcher failed to download because the
  newest AIS-catcher release doesn't include it. CommsUnit now looks back through
  recent releases for it.

What's new in 1.47.0
--------------------
- Lightning (Map controls > Weather): where lightning struck in the last 15
  minutes, from NOAA nowCOAST (about a 5 mile grid; North and South America
  and the Pacific), updated every 5 minutes and drawn over the radar.
  - A flashing bolt marks the busiest lightning in view.
  - A Lightning slider sets how strong the squares are drawn.
  - Lightning distance: 10 and 30 mile rings around your station, a line to
    the nearest lightning, and a note at the top of the map. It turns red
    while lightning is within 10 miles and stays red until 30 minutes after
    the last strike there.
  - Saved lightning shows while offline only while under 30 minutes old.
- Contrails behind jets at 26,000 ft and up: a line behind each engine that
  draws together into one short trail, dimmer at night. Propeller aircraft,
  helicopters and lower jets get none. Switch: Map controls > Contrails.
- APRS houses: the porch light is now beside the front door.

What's new in 1.48.0
--------------------
- Ship names right away: CommsUnit reads AIS-catcher's web view, which lists
  every ship it already knows, when it connects and every 3 minutes. New
  ships are named, typed and sized at once instead of after up to 6 minutes.
  Configuration > Aircraft and ships > Ships: on by default, with the
  address filled in (your receiver on port 8100, or 127.0.0.1:8110 for an SDR
  run by CommsUnit, which now turns AIS-catcher's web view on). Change it with
  Save address; Use the default puts it back. On your own receiver,
  AIS-catcher's web view must be on (-N 8100).
- Landing lights always use the full night look, day or night.

What's new in 1.49.0
--------------------
- Buoy and light timing now follows the Coast Guard's LED buoy lantern
  specification: for example Fl 4s is 0.4 seconds on and 3.6 off, Fl (2+1) 6s
  is 0.3/0.4/0.3/1.2/0.3/3.5, and Quick is 0.3 on and 0.7 off. Safe water
  Mo (A) 8s uses the standard 0.4/0.6/2.0/5.0. Colors and patterns are
  unchanged.

What's new in 1.50.0
--------------------
- Time rings: the Time rings button in an aircraft's or ship's window draws
  rings showing how far it gets at its current speed (aircraft 1, 2 and 5
  minutes; ships 5, 10 and 15 minutes), labeled with their times. They follow
  it and resize when its speed changes. Turn them on for several at once;
  each gets its own color. Hide time rings turns them off.

What's new in 1.51.0
--------------------
- KISS TNCs: Configuration > Radio > TNC can use a KISS TNC on a COM port
  (TinyTrak4, TNC-Pi, Mobilinkd, NinoTNC, a radio's built-in TNC) in place of
  Dire Wolf. CommsUnit shows what it hears, sends your messages, objects and
  position beacon through it, and serves a KISS TCP port (8001) so other
  programs can use it, from other computers too if you allow remote access.
  A TinyTrak4 needs AMODE KISS and 19200 baud.
- Tempest weather station: the new Weather station page shows your Tempest's
  readings (temperature, wind, rain, pressure, sun, lightning, battery) and
  48-hour graphs, read straight from the hub on your network with no internet.
  A small button on the map shows temperature and wind and opens the page.
  CommsUnit can send standard APRS weather reports by radio and/or APRS-IS, and
  the Tempest's lightning strikes feed Lightning distance.
- Backup and restore (Configuration > Station): download one file with all
  settings, map choices and your Dire Wolf configuration, and restore it.
  CommsUnit also keeps a daily copy (the last 14) and one before every restore.
- Tactical names: show a station or object as AID 3 or NET CONTROL, with an
  optional symbol. Tactical name button in its map window, or the list under
  Configuration > APRS, with CSV import and export.
- Bulletins (Messages > Bulletins): BLN bulletins and announcements heard by
  radio and internet, kept 48 hours, and your own sent on a repeat schedule.
- My objects: Export CSV and Import CSV. Imported objects go out one a minute.
- Stations heard on the radio without a position are placed near the first
  digipeater that heard them, with a dashed ring, until they report.

What's new in 2.0.0
- Dire Wolf Studio is now CommsUnit: an emergency communications (EmComm
  and AuxComm) station for hams. Same program, new name and icon. Field
  guides, ICS forms and a Winlink client are next.
- The program is CommsUnit.exe. You can delete DireWolfStudio.exe.
- Settings now live in %LOCALAPPDATA%\CommsUnit. The first time CommsUnit
  starts, it copies everything from %LOCALAPPDATA%\DireWolfStudio (settings,
  objects, map pieces, backups, history). The old folder is left alone; delete
  it once you're happy.
- "Start with Windows" moves over to CommsUnit by itself.
- The notes CommsUnit keeps in direwolf.conf (location, radio setup, CAT PTT)
  are now marked "# CommsUnit"; the old "# Dire Wolf Studio" lines still work.
- New home: github.com/WA7JH/commsunit (the old address forwards there).
- New map marks:
  - Digipeaters are a small mast. A fill-in or overlay digit shows at the
    corner.
  - Weather stations are a small anemometer that spins with the wind (still
    when calm). Its color follows the temperature, from blue when cold to red
    when hot, and a wind barb shows direction and speed. A station that hasn't
    reported for 2 hours turns gray.
  - An EOC shows lit windows and a lit door at night.

What's new in 2.1.0
- Weather stations are now a four-cup anemometer seen from the side, like a
  real weather mast. The cups carry the temperature color and circle faster
  with more wind. The post and arms are white on the dark map and black on
  the light map. The wind barb stays.
- A temperature color key shows above the Radar key while weather stations
  are on the map (in °C when the map uses kilometers).
- One button on the map hides and shows the map controls, in the same spot.
- Focus on a station or object now hides grouped repeater towers too.

What's new in 2.2.0
- Your Tempest is now its own weather station, on your map and on APRS.
  - Reports go out as your callsign with SSID 13 (for example WA7JH-13)
    unless you set a different "From callsign" on the Weather Station page.
    Your main callsign stays your regular station. If you had left "From
    callsign" blank, reports used to go out under your main callsign.
  - New Latitude and Longitude fields on the Weather Station page put the
    weather station where the Tempest is mounted. Leave them blank to use your
    station's location.
  - It shows on your own map straight away, as the anemometer with live
    temperature and wind, without waiting to hear it back from a digipeater or
    APRS-IS.

What's new in 2.3.0
- Connections: Configuration > Radio is now Configuration > Connections, with
  a card for each radio.
  - APRS keeps its own radio, locked to APRS.
  - Data radios carry packet (through Dire Wolf), VARA FM and/or VARA HF, and
    one radio can carry several. It listens for each, answers in whichever
    mode a station calls in, and keys the radio for one at a time.
  - Add a connection: four steps (what it's for, radio and cable, sound and
    push to talk, check and save).
  - Packet on a data radio becomes Dire Wolf channel 2 (or 4), written as a
    marked section at the end of direwolf.conf. If its sound card isn't
    plugged in, Dire Wolf starts without it so APRS still works.
- VARA FM and VARA HF: CommsUnit finds VARA, starts it minimized and drives
  it. Each VARA copy needs a one-time setup in its own window (TCP port,
  callsign, sound card); CommsUnit shows exactly what to set. CommsUnit keys
  the radio when VARA asks. Call a station from the card to test a link.
- Your position (fixed or GPS, latitude, longitude, grid square and symbol)
  moved to Configuration > Station. The APRS group keeps the beacon.
- Beacon Send to: Radio, Internet or Both. Both sends the same beacon
  straight to APRS-IS as well (needs the IGate login set up).
- New radio: Icom IC-7300MK2 (CI-V B6, USB (A) RTS, its own USB driver),
  separate from the original IC-7300 (CI-V 94).

What's new in 2.4.0
- Link CommsUnits together over IP: this network, an amateur data network
  (AREDN, HamWAN), a VPN or the internet. Configuration > Connections >
  Other CommsUnits.
  - Turn linking on at both stations. Stations on the same network show up on
    their own; others are added by address and port.
  - Pairing: the station being asked shows a 6-digit code to type on the
    other. Both then show the same security code for the link.
  - Shared per link and per direction: the map picture (APRS stations,
    objects and weather heard by radio, plus aircraft and ships), messages and
    bulletins, and your Tempest. ICS forms will follow with the forms.
  - Always signed. Encryption is a switch: off by default on amateur data
    networks (Part 97), on by default for VPN and internet.
  - Uses TCP port 7373 for links and UDP port 7374 to find stations nearby.

What's new in 2.5.0
- CommsUnit now runs the digipeater and IGate itself (Configuration > APRS),
  so they work with Dire Wolf or a KISS TNC such as a TinyTrak4.
  - Digipeater: fill-in (WIDE1-1) or wide area (WIDE1 and WIDE2), traced
    with your callsign, no repeats of the same packet within 30 seconds,
    optional aliases.
  - IGate: gates what the radio hears to APRS-IS (q construct qAR, your
    login), skipping NOGATE, RFONLY, TCPIP and third-party packets.
    Optionally sends internet messages to stations heard by radio in the last
    30 minutes, as third-party packets.
  - If direwolf.conf already had a digipeater or IGate, its settings carry
    over, and saving turns Dire Wolf's own lines off.

What's new in 3.98.0
--------------------
- Tags and names has one list of ships and one of aircraft. Yours and the ones linked CommsUnits
  share are together, each once, with who set it.
- A ship's name, type and tag are changed in the same place. The names from Your own ship names have
  moved into the list, and linked CommsUnits get them too. To keep one here, press Change and tick
  Keep on this station only.
- Aircraft are tagged with a form as well.
- Fixed: the list of ships left out names set at a linked CommsUnit.

What's new in 3.97.0
--------------------
- New cards on the map: what matters on top, three buttons, and Events, Actions and Details rolled
  up. A card opens the way you left the last one of its kind.
- Medical ships, such as the USNS Mercy, and fireboats are now sent to APRS automatically, with the
  Coast Guard, law enforcement and search and rescue ones. Ferries no longer have a switch: send
  one from its card.
- Smart rate for aircraft and ships sent to APRS: by speed, and down to every 30 minutes when
  they're still. Automatic sending that was at every 2 minutes uses it now; a rate you chose stays.
- A ship at anchor or tied up stays on APRS for an hour without being heard. It was removed after 10
  minutes, and then began again.
- Ships can be tagged Medical.

What's new in 3.96.0
--------------------
- Geofences can show on linked CommsUnits' maps: tick Share with linked CommsUnits. Changes follow,
  and each station chooses whether to alert for it. They go over the links only, never to APRS.
- Tag a ship with a form: its MMSI, its name or both, then the tag. Under Configuration > Tags and
  names, with Change and Remove for each one.
- Find Rokus lists the Rokus on your network, so you don't have to look up an address.
- A CommsUnit that reads the GPS on a Pi SkyHarbor Feeder passes it on to linked CommsUnits.
- Fixed: Or read it from a GPS, under Basics, left out the GPSes CommsUnit already uses. It now
  has this computer's, a Pi's and a linked CommsUnit's.
- Fixed: what was read from a GPS stayed on the screen after you picked another place.
- Fixed: a ship tag line with an MMSI, a name and a tag did nothing. It's understood now.
- Fixed: Digipeater and Internet gateway looked grayed out with a KISS TNC, though they work.
- The channel check before a VARA FM call says how long VARA heard something, and that noise alone
  can do it when the radio's squelch is open.

What's new in 3.95.2
--------------------
- Fixed: a name or type you give a ship now shows on the map right away, also when the ship isn't
  heard any more.
- Fixed: a ship that was gone could stay on the map.
- Fixed: an object another of your CommsUnits sends under your callsign showed only Kill, and came
  back at the next beacon. It now has Edit and Remove everywhere, and the one that sends it stops.
- Fixed: the geofence window showed the controls for every kind of zone, so an area you drew could
  be left unused. Only the ones for the zone you picked show now, and drawing an area picks it.
- A geofence that follows a drawing now has its outline and name on the map, and Show goes to it.
- Coast Guard ships that send "other" as their type, such as the icebreaker HEALY, now show as
  Coast Guard ships.

What's new in 3.95.1
--------------------
- Fixed: after CommsUnit updated itself, a window that stayed open kept showing the old version,
  without the new features. It now reloads by itself, or asks you to when you're typing.
- Fixed: after CommsUnit restarted, a window that stayed open could stop showing new traffic.

What's new in 3.95.0
--------------------
- More weather stations: Davis with a WeatherLink Live, Ecowitt and Ambient Weather, read over
  your own network like the Tempest. Pick yours on the Weather station page, which says how to
  set it up.

What's new in 3.94.0
--------------------
- Get a map for working without internet with one button: your county, 50 miles around your
  station, what the map shows, or a box you draw. Configuration > This computer > Map pack.
- It stays up to date: a new one about once a month, by itself, but never on a metered connection.
- Linked CommsUnits can copy maps from each other. They're asked first, and messages go first.
- Several maps work together as one, and the go-kit carries them all.

What's new in 3.93.0
--------------------
- Antenna tuning before a call, for Icom radios with CAT. It's off until you turn it on: change the
  radio's connection and pick how its antenna is tuned. Try it into a dummy load first.
- CommsUnit tunes only when the radio isn't where it was after the last good tune. It checks the SWR
  at low power, and calls if it's under 3 to 1. Otherwise: NO MATCH! CHECK ANTENNA.
- The SWR is also watched as each call starts, and a bad one stops the call.
- CommsUnit can ask an Icom radio where it can transmit, without transmitting, and refuses a Winlink
  call outside that.
- Fixed: the line for sharing a radio with linked CommsUnits appeared two or three times on its
  card, and came and went. The setting itself didn't change.
- Fixed: Show everything, in Events, sometimes did nothing.

What's new in 3.92.0
---------------------
- Winlink straight between two stations, with no gateway and no internet: Call a station, at the
  top of the Winlink page. Mark a message Send directly only to keep it for such a call.
- Let stations call me: others can leave mail for you and pick up theirs. It turns off by itself
  after 4 hours, or when you sign out. This replaces the older peer-to-peer listening, which
  stayed on: if you used it, turn listening on here.
- Mail for a linked CommsUnit can go over the link into its Winlink Inbox, with nothing
  transmitted. Both ends need 3.92.0.
- Simpler Winlink setup, in three steps: your account, the ways to send found from your radios,
  and which to use. Radio only is new.

What's new in 3.91.0
---------------------
- A new top bar. One status button says All OK, or names the problem. Click it for a list with
  a button that fixes each one. It replaces the Local, Online, Service, TNC and host buttons.
- Configuration opens on Basics: your callsign and where you are. Everything else is in one
  place each, in rows that say how it's set now. Find any setting searches all of it.
- Your callsign and its APRS SSID have a box each, with what each number is usually for.
- The APRS radio's card shows its beacon, digipeater and internet gateway, with a way to each.
- Plainer words: Start APRS instead of Start TNC. Dire Wolf's own settings are under Advanced.
- Small text is larger and brighter, and every page fits every window size.
- The seconds on the clock can be turned off: click the clock.

What's new in 3.90.0
---------------------
- A wrong clock is noticed, and one button fixes it. CommsUnit compares this computer's clock
  with internet time, a GPS, or a linked CommsUnit that knows the time, and offers Fix the clock
  when it's more than 10 seconds off. It never changes the clock by itself unless you told it to
  set it from the GPS. Links keep working meanwhile, and say whose clock is wrong.
- Ships are on the map as soon as CommsUnit starts: their positions come from AIS-catcher's
  list as well as their names, with their real age.
- Winlink: Empty Archive deletes everything in the Archive for good, after asking.
- Winlink by radio gives the control operator's call after the station's (like W7CLB/WA7JH) when
  their license class is higher than the station licensee's. Other sessions haven't changed.

What's new in 3.89.0
---------------------
- A new Incident page: a calendar of everything sent or handed in for an incident, by
  operational period, the same at every linked CommsUnit. Needed forms that aren't started
  stand out.
- Add a PDF or a picture of a paper form. CommsUnit reads the form's number and period from
  most PDFs, and shares it with linked CommsUnits.
- Anyone linked can change a form that was sent. It goes out as the next version, and the
  earlier ones are kept.
- A form sent for an incident now shows on the calendar at every linked CommsUnit, whoever
  it was sent to. Both ends need 3.89.0 or newer.

What's new in 3.88.0
---------------------
- Earthquakes from the US Geological Survey: on the map, turn them on under Tools,
  Earthquakes. Choose the smallest to show and how far away. An alert tells you about a 4.0
  or stronger within 100 miles.
- Send an earthquake to APRS for 2 hours with a click, or automatically from the strength and
  distance you choose. Automatic sending is off until you turn it on. Everything that holds
  for your objects holds for these too, and linked CommsUnits send each one only once.

What's new in 3.87.0
---------------------
- Events: give things on the map that belong together a name and a color. Click a station,
  object, aircraft, ship or drone and tick its events. The circle around it has a color for
  each event it's in. Tools, Events shows only one event on your map, lists what's in it, and
  finishes it. Linked CommsUnits get the same events.

What's new in 3.86.0
---------------------
- Chat groups: give a group a name, tick the linked CommsUnits in it, and only they see what's
  written there. Anyone in a group can change it or leave. A station that's off gets what it
  missed for up to 7 days. Every station in a group needs 3.86.0 or newer.

What's new in 3.85.0
---------------------
- A weather station at your own place is drawn just below your station on the map, not on top
  of it.
- Winlink gateways on HF can show a forecast, Good, Fair or Poor, for this hour. It needs
  VOACAP, a free program from the US government: the gateway list says where to get it.
- Test Winlink no longer takes your new mail. It stays at Winlink until you connect.
- Host services here and Message Pickup Stations are explained where you set them.

What's new in 3.84.0
---------------------
- WSJT-X can have your radio: CommsUnit opens an Icom, Kenwood or Yaesu only for a call and lets
  go after it. If another program has the radio, your call waits, and Close WSJT-X and call
  closes it for you. Scheduled calls wait too. A radio that listens all the time for APRS,
  packet or VARA calls stays with CommsUnit.
- An APRS object's window says whose radio sent it, and which digipeater repeated it and when,
  or that nothing was heard back yet.
- CommsUnit chat: delete a message or a conversation. One you wrote is deleted at every linked
  CommsUnit with 3.84.0 or newer. Chat is now really kept 7 days; older messages are deleted.
- SHARES: CommsUnit asks an Icom radio where it can transmit, without transmitting, and marks
  the channels outside that.
- The packet terminal can have its own SSID.
- An SSID above 15 is refused for anything that goes out by radio, with the reason. It used to
  go out as another number: -20 as -4.

What's new in 3.83.0
---------------------
- GPS on a Pi SkyHarbor Feeder: the GPS window shows the sky from a GPS plugged into your Pi,
  with the last 3 hours and blocked sky, marked From Sky Harbor. Add it under Configuration,
  Connections, Add a connection. Needs Feeder 2.16.0 or newer. A GPS on this computer comes
  first.
- Use the Pi's position for my station is a choice, off at first. This PC's clock is never
  set from the Pi.
- Fixed: in a narrow GPS window, the fix covered the Sky dome, From space and Flat buttons.
  It's below them now when there isn't room.

What's new in 3.82.0
--------------------
- Copy to mine: put a linked station's tags, ship names and tactical names in your own list,
  one at a time or all at once. It asks before replacing yours. A copy stays when they change
  theirs or the link is gone, and changes nothing at their station.
- Tags and names has its own place in Configuration, so a CommsUnit with no aircraft or ships
  of its own shows them too, with who set each one.
- An aircraft's or ship's window says which CommsUnit marked or named it.
- Tools, Emergencies on the map: the aircraft emergencies of the last 30 days.
- Save buttons turn orange when something stops the save, with the reason beside them, and
  purple again once it's fixed.
- Fixed: the List window opened under the zoom and Tools buttons, and a highlighted ship's
  window said "undefined". Save could say "Saved" when nothing was, such as an object with no
  name.

What's new in 3.81.0
--------------------
- Aircraft sent to APRS say who owns them in the comment, such as "Washington State Patrol",
  then the model if there's room. The name is the FAA registry's. Only agencies and companies
  are named, never a private person, and not a bank or trust that only holds the title.

What's new in 3.80.0
--------------------
- Linked CommsUnits share their whole map right away. When a link comes up, each one sends
  every aircraft, ship, buoy, drone, and APRS station and object it has. Before, a ship showed
  only when it next spoke, which could take minutes. Every linked CommsUnit needs 3.80.0.
- No duplicates: the newest report wins, and Last heard is the real time.
- What you've hidden on your map stays hidden, and is there as soon as you show it.
- Aircraft from every source are shared, not only the main one, and drones are shared too.
- A drone's pilot or takeoff point shows on linked CommsUnits, the shared map, the screen
  saver and the Roku. It's never sent to APRS.
- The shared map and the Roku show the APRS stations and objects linked CommsUnits hear.
- To APRS: an object's, aircraft's or ship's window says which CommsUnit sends it to APRS,
  under which callsign, how, how often and when it last went out.
- After a restart, the ships and buoys CommsUnit had are back at once.
- Fixed: for a CommsUnit that linked later, a station's status packet could take the place of
  its position, and only the newest of several APRS-IS objects from one sender came over.

What's new in 3.79.0
--------------------
- Fireboats: a new vessel type, red and amber like fire aircraft, with two water jets and a
  flashing red and white light bar. AIS has no fireboat type, so pick it yourself: click the
  ship, then Name and type, or add a ship tag, fire.
- Law enforcement boats have a red and blue light bar that flashes.
- With reduced motion turned on in Windows, flashing hulls on ships now stay still.

What's new in 3.78.1
--------------------
- Home is now called Personal use.
- Incident goes straight to signing in. At your own station it asks "Is this you?", so one
  click does it when you're called to help. The incident's name and operational period can be
  added later from the bar, or come from a linked CommsUnit. Drafts written before that get
  the name too.
- Go Mobile can take SHARES along, if you have to leave: only while SHARES is open, and under
  a password of 12 characters or more. Backups and the Go-kit leave it out.

What's new in 3.78.0
--------------------
- Home or Incident, at the top right. Home is your own station: it never asks who you are.
  Incident asks for the incident's name and operational period, puts them on every new
  form, asks who's at the keyboard, and brings Winlink, chat and Forms to the front. Each
  one keeps its own pages at the top of the side menu.
- Linked CommsUnits are asked if they want to join an incident. Those that join follow its
  operational period.
- Change operator, for the end of a shift: see what isn't finished, leave a note, and the
  next person signs in as themselves and sees both. If somebody forgets, CommsUnit asks
  "Still you?" when an operational period ends.
- A club call: everyone signs in with their own name and call. A club call can't be used to
  sign in, and it has no license class.
- A control operator: someone with a higher class who is here, watching, and can stop the
  transmitter. Their class decides what may be sent. CommsUnit shows when their call has
  to be added, like W7CLB/WA7JH, and sends it on APRS in a status packet.
- The operators log writes Radio Operator (RADO), the station call, the control operator,
  and how a radio session ended. After TX anyway you can add why it was needed.
- New forms are filled in with the name and position of whoever is signed in.
- Checked on pretend equipment only, not on the air.

What's new in 3.77.0
--------------------
- Sign in as a Radio operator or as Support, on your honor. Callsigns are checked against
  the FCC's license list on this computer, so it works without internet. Support writes
  messages and forms, and a radio operator sends them.
- License class: outside yours, a red window stops a Winlink radio session first, with
  Don't TX, Hold for higher class, or TX anyway. Held messages go to a linked Control
  Station whose operator has the class.
- Message check: before a message goes to Winlink or SHARES, CommsUnit points out names with
  medical details, birth dates, Social Security numbers, business and the like. Send it
  anyway with a reason. The Control Station sees both, and can approve, send back, or
  send at once for life safety.
- SHARES, for authorized users only: a connection with its own call sign and channel plan,
  kept encrypted on this computer. Send any form to a SHARES channel from any linked
  CommsUnit. The SHARES Control Station reviews each one, or always allows a station.
- Share a radio: a linked CommsUnit can run its Winlink session through your radio by VARA
  or ARDOP, with your permission. You can stop it at any time.
- APRS radios are shared: with one among the linked CommsUnits, everyone sends messages and
  objects through it. With more, they go out on each one that can't hear the others, for any
  number of stations.
- Anyone can add objects to the map, also Support and people without a license. A Control
  Station approves them if there is one. A station with an APRS radio sends them under its
  own callsign.
- Fixed: an aircraft could stay on the map for hours when the window missed that it was
  gone, for example after the computer slept. The same for ships and drones.
- Aircraft and ships sent to APRS by several linked stations go out once, unless the
  stations can't hear each other.
- An operators log keeps sign-ins, warnings, approvals and SHARES, without message text.
- All of this is new and hasn't been used on the air yet. Both stations need 3.77.0.

What's new in 3.76.0
---------------------
- A linked CommsUnit's GPS shows on every linked station: the 3D sky view, the signal
  strengths, Replay, Paths and Blocked sky, marked with the station it comes from. With
  more than one GPS among your stations, pick whose sky to see. It's only for looking:
  your station stays where it is. The station with the GPS decides, with Share this GPS
  with linked CommsUnits. Both stations need 3.76.0.
- The small sky in the top bar is drawn like the view you picked: Sky dome, From space
  or Flat. Without a GPS here, it shows a linked station's, with that station's name.
- Forms: all of Winlink's forms roll up under one arrow, and stay that way.
- Off stays off for aircraft and ships. The Save at the top of Configuration used to
  press Connect and turn the feed back on, and Ships could show Off while it was still
  trying to connect.
- Aircraft, Ships and the APRS radio have a Remove button on their cards. Removing the
  APRS radio leaves APRS-IS, Winlink over the internet, your other radios, and your
  callsign, beacon and digipeater settings as they are.
- Other CommsUnits: the form no longer forgets what you're typing when it tries to
  connect. A name you type for a station, such as a DDNS name, is kept. It used to be
  replaced with the station's IP address.
- Either linked station can make the connection, so only one end needs its port open
  (TCP 7373). Both ends need 3.76.0 for this.
- The station you pair with now uses the kind of network you picked, and encrypts what
  it sends on a VPN or internet link. It used to treat every link as local. For links
  paired before 3.76.0, press Change on both stations and check it.
- If Dire Wolf can't be started, the TNC no longer shows as running.
- The button at the top now reads Become the Control Station.

What's new in 3.75.0
--------------------
- ARDOP is a connection now, like VARA HF. On an HF radio's connection, press Change
  and tick ARDOP. CommsUnit opens the modem for each Winlink session, tunes and keys the
  radio, and closes it after. You used to start and set up the modem yourself.
- It uses the ARDOP that comes with Winlink Express, from a copy of its own, so Winlink
  Express stays as it is. ARDOP Burst is used when your Winlink Express has it (a beta,
  from December 2026) and the gateway does too. Without Winlink Express, CommsUnit
  can download ardopcf, which does classic ARDOP.
- ARDOP is new and hasn't been tried on the air yet. Start with a dummy load or low
  power, and please send feedback.
- The ARDOP box in the Winlink settings is gone. A modem you set up there keeps working
  until you remove it.
- Winlink: fetching the gateway list during a radio session could end the session.

What's new in 3.74.0
--------------------
- Net Control is now called Control Station, everywhere on screen and in the guides.
  Linking works with older versions as before.
- Aircraft emergencies end by themselves when the aircraft stops sending the code. They
  could stay on. A list of Recent emergencies keeps the last 30 days, also after a
  restart (Configuration, Connections, Aircraft).
- Lightning from a Tempest is checked against NOAA's lightning map before it counts.
  Motors and switches set the sensor off too, so there could be hundreds of false ones.
- The receive audio level moves for every packet. Those that came by way of a digipeater
  that only says WIDE2 were left out.
- Map pack: the command is for the area you last looked at on the map. It could come out
  as a single point.
- Winlink peer-to-peer listens on the radio you picked. It listened on the APRS radio.
- Winlink page: Send as and Connect every are set here only, and How mail goes out is part
  of Send/receive by. A gateway saved under Always use my gateway keeps working.
- Winlink gateways: star the ones you use. They come first, and they're the only ones
  CommsUnit connects to by itself. This replaces typing in approved frequencies;
  those you typed before still count.
- Pat, the Winlink program, is kept up to date by Update everything and by the Go-kit.
- Tactical addresses follow Winlink's own rule (up to 24 characters).
- Forms: the ICS forms group rolls up and stays that way, and every open form has a
  Cancel or Close button.
- ICS 309, Add this station's traffic: CommsUnit chat goes in without what was said.
- GPS sky view in 3D: a dome over the station, or the Earth from space with each satellite
  around it. Replay the last 3 hours, and see which parts of the sky are blocked.
- Ships: an icon for a wing in ground craft, with a flashing red light above 30 knots.
- The GPS is set up in one place, under Connections. Station uses it.
- Network: Update everything gets the newest weather, map, aircraft registry, Light
  List, Winlink gateways and Pat with one click.
- Documentation has CommsUnit's own guides. They open without internet.
- Ports for other programs says what to choose in the other program.
- An aircraft marked because of who owns it says so, with the owner's name.
- Traffic on the Station page is as tall as the left side, and narrow windows fit better.

What's new in 3.73.0
--------------------
- Forms: ICS forms and Winlink's forms are one page now, called Forms. Start a form from
  one list you can search. Star the ones you use most: they stay at the top, in the
  order you drag them to. Winlink's version of a form we have isn't listed twice.
- Sending a form by Winlink: the form goes to Sent, once, and says where it is: in the
  Outbox, sent and when, or what went wrong. Send now and Fix the password are right
  there. Take it back makes it a draft again. It used to be filed as another draft.
- Winlink Express opens our forms. 17 of them go out with Winlink's own attachment, and
  the same forms from Winlink Express open on our page. The date and time are in the
  subject, so an updated form is easy to tell from the one before.
- One operational period for an incident: set it once and it's on every new form and
  draft. Next period moves it along. Sent forms and net logs keep their own times.
- Package an incident: every form in one printout with a cover, or one .zip file that
  another CommsUnit can open. Drafts are in it, marked DRAFT.
- Delete an incident with its forms, or a draft from the list (with Undo).
- ICS forms: every time is 24-hour, on screen, in print and in messages, whatever clock
  Windows or App behavior is set to. Type 1930, 930 or 7:30 pm and it becomes 19:30,
  09:30 or 19:30. Date and time boxes have a Now button.
- Winlink's own forms are dark like CommsUnit and fit the width of the page. White paper
  and Full size switch that.
- Winlink settings: Test Winlink checks the callsign, Pat, the password, the server and
  the login, and says how to fix what fails. It doesn't transmit.
- An aircraft marked police, medical and so on now says why: your tag, a linked station's
  tag, the owner's name, or its callsign or address. Remove takes your own tag off.
- Demo Mode is out of the menu until you turn it on in Configuration, App behavior.
- Fixed: white scroll bars, and the Send row covering a form's last boxes.

What's new in 3.72.0
--------------------
- Winlink forms: a new page in the side menu with the forms Winlink Express uses: ICS,
  Red Cross, hospital, weather, radiograms and the states' own. Copy them once from
  Winlink Express on this computer (your own templates come along), or download them;
  after that they work without internet. Submitting a form makes a Winlink message with
  the same attachment Winlink Express makes.
- A Winlink message with one of these forms has an Open the form button, and Reply with
  the form when the form has a reply page, like the ICS 213.
- ICS forms: ICS 208 HM Site Safety and Control Plan, ICS 230-CG Daily Meeting Schedule
  and ICS 233-CG Open Action Tracker, from the back of FEMA's booklet.
- Radio Net Log: check-ins with call sign, location, times in and out, and comments.
  Click an empty time box, or Add a line now, and the time is filled in.
- ICS forms are grouped by incident. Choose the incident at the top of the list, or add
  one, and new forms start with its name. Mission number adds the state's number after
  the name, as in "Windstorm, Mission 26-1234": on new forms, and on drafts written
  before the number came. The All tab shows an incident's forms together.
- The incident name no longer goes into the person's name on the ICS 225, and date and
  time boxes on forms are dark like the rest.
- EMD-078: Washington's Emergency Worker Daily Activity Report, for 24 workers.
- Reference: FEMA's ICS Forms Booklet and Washington's blank EMD-078 can be saved for
  use without internet, beside the NIFOG and AUXFOG.
- Winlink Express says a port is in use when you open a form? Its forms need port 8001,
  which Dire Wolf shares for other programs. Configuration > Connections > Ports for
  other programs now says so: pick None there.

What's new in 3.71.0
--------------------
- Roku: the ambient sound no longer pauses about once a minute, when the surf repeated.
  It now comes from CommsUnit as one stream without an end.
- Roku: each wave drains away softly. The hiss of some used to be cut off all at once.
- Roku: the ship's horn and the airliner are heard now, far off and soft behind the
  surf, at random: a few minutes apart, never on a rhythm. Nothing starts suddenly.
  They no longer wait for ships or aircraft on the map, and there's no horn when the
  sound is turned on.
- Roku: the new APRS icons from 3.67.0, as on CommsUnit's map. They stand still on the
  TV: no flickering campfire, and no lit windows at night. Canoes, boats, ATVs and
  snowmobiles turn to the direction they're going.
- Press Install on Roku again to get it (Configuration > Station > Share the map).

What's new in 3.70.0
--------------------
- Roku: the same green clock as on CommsUnit's map, with seconds and UTC under it, at the
  top in the middle, and the weather below it. The weather line at the bottom is gone.
- A minute after the last button, a smaller, dimmer clock with a short weather line
  moves to a new place every minute, as before.
- Press Install on Roku again to get it (Configuration > Station > Share the map).

What's new in 3.69.0
--------------------
- A small sky view in the top bar, left of the clock, when this computer has a GPS:
  the satellites overhead, the fix, and how many are in use. Amber with no fix, red
  when the GPS is unplugged. Click it for the GPS window.

What's new in 3.68.1
--------------------
- A GPS that's unplugged and plugged into another USB socket is found again on its new
  COM port. If it uses a USB chip that radio cables use too, CommsUnit shows the port
  and a button to use it, and doesn't open it by itself.
- Devices plugged in while CommsUnit runs show right away: Connections offers to set
  them up, and every list of ports and sound cards on screen is filled again.
- Sound cards without a COM port are noticed too.
- The GPS card under Feeds and links keeps up by itself.
- The dot next to Station in the side menu is gone: TNC running, at the top, says the
  same.

What's new in 3.68.0
--------------------
- Put the pages in the side menu in your own order: drag one up or down. With the
  keyboard, Alt and the up or down arrow moves the selected page.
- Dragging a page out of More keeps it at the top; dragging it into More puts it away.
- "Put them back in order", under More, undoes it.

What's new in 3.67.0
--------------------
- New APRS icons: 126 more symbols are drawn in CommsUnit's own style, to match the
  vehicles, repeater tower, digipeater, weather station and EOC. Some had no real
  picture before, such as power plant, wreck and Wi-Fi node.
- A station's or object's window still shows the standard APRS symbol with its name
  and code. The larger picture is now CommsUnit's for every symbol, digipeaters,
  weather stations and the EOC included.
- Choosing a symbol (the setup guide, Station, Beacon and Add object) shows both
  pictures: CommsUnit's and the standard one.
- Building windows light up at night, and a campground has a flickering fire. ATVs,
  snowmobiles, canoes and boats turn to the direction they're going.
- Nothing changes on the air: other programs get the same symbol as before.
- Logos and emblems, such as the Red Cross, keep the standard picture. So does the
  Roku map.

What's new in 3.66.2
--------------------
- Transmit test limits hold when this computer's clock is set back. Before, a
  transmit tone could stay on far past its 10 seconds.
- Setting the clock back no longer holds up beacons, objects, bulletins, weather
  reports, message retries, Winlink's timed connections, weather notices, the
  digipeater or the IGate.

What's new in 3.66.1
--------------------
- Old aircraft no longer stay on the map as if they were live. When a receiver's
  aircraft.json stops being updated, its aircraft go within about a minute, and
  the source says its decoder may have stopped.
- Setting this computer's clock back no longer makes aircraft, drones and APRS
  stations stand still on the map until the clock catches up.
- The shared map's zoom buttons match its other buttons.

What's new in 3.66.0
--------------------
- A second APRS radio, on another frequency, for search and rescue or an event:
  Configuration, Connections, Add a connection, "APRS on another frequency". Type
  its frequency, and CommsUnit warns you if it isn't the standard one here.
- It gets its own map: a tab at the top of the map. To see both at once, tick it in
  Layers under APRS. Its stations have a ring in that radio's color.
- What a radio on another frequency hears is never sent to APRS-IS.
- Replies, acknowledgements and objects go out on the radio the station was heard
  on. An object can be sent on any APRS radio, under Send by.
- That radio can have its own SSID, send your position too, and digipeat on its own
  frequency.
- Linked CommsUnits get the same map, even without a radio on that frequency. Both
  need 3.66.0. Messages aren't shared, only stations and objects.

What's new in 3.65.0
--------------------
- GPS: plug a USB GPS receiver into this computer and add it under Configuration,
  Connections, Add a connection, GPS receiver. Its window shows a live sky view of
  the satellites, their signals, your position, grid square, speed and direction.
- Follow me on the map: the station moves with the GPS, and so does the grid square
  for Winlink and HF. Parked, it holds still.
- Smart beaconing: your position beacon goes out more often on the move and at each
  turn, and every 30 minutes when parked.
- Record my track, and save it as a GPX file for other mapping programs. Off at
  first. Tracks stay on this computer.
- The exact time, with no internet: CommsUnit warns when this computer's clock is
  off by more than a second. It can set the clock too, if you choose that. Windows
  needs administrator rights for it, which CommsUnit has as a Windows service.
- Linked CommsUnits see each other's live position on the map, and one without a
  GPS can set its clock from another's. One at the same place can use its position
  too. Sharing is on at first, with linked CommsUnits only; turn it off in the GPS
  window.

What's new in 3.64.0
--------------------
- Every connection shows a green RX when it can receive, and a red TX when it can
  transmit too, APRS-IS included. TX is solid red while it's transmitting. Open a
  connection to see why one is missing.
- A Digirig, radio or TNC that's unplugged says so, and starts again by itself
  when you plug it back in. Before, CommsUnit had to be restarted.
- Station page: a receive audio level for each radio, and Traffic for all of
  them in one list, each packet marked with its radio. Buttons show one radio, or
  the internet. Before, only the APRS radio's packets showed.
- CommsUnit adjusts the Windows recording level for every sound card radio, also
  with the window closed. This is now on unless you turned it off: click a radio
  under Receive audio level to change it. It moves less, and less often, than
  before, and one loud station no longer sways it. Setting a level by hand turns
  it off for that radio.
- The Receive audio test turns the level down when it's too loud.
- New radio: AnyTone AT-D878UV, with its setup steps. Set its volume to only 1
  bar, and turn its squelch off.
- Tested on real radios: the AT-D878UV and Baofeng UV-5R with a Digirig, and the
  Mobilinkd TNC4 over USB.
- Mobilinkd TNC4: found over USB when Windows calls it only "USB Serial Device",
  and its test no longer talks about KISS mode.
- Feeds and links roll up and open like the radios.
- Packet terminal: a radio no longer stays "not ready" now and then although it
  works.

What's new in 3.63.2
--------------------
- Packet terminal: calls no longer end with "Link to Dire Wolf closed" about
  half a second after they start. CommsUnit took its own link to Dire Wolf for a
  restart, and hung up.
- Packet terminal: Connection always shows, and lists every radio you have set
  up. The button names the radio it will use. Before, the list could be missing,
  and a call could go out on the APRS radio without saying so. A radio that isn't
  ready says why.
- Stopping or restarting the APRS radio's TNC no longer ends packet calls on your
  other radios.
- The map's Color key button looks and works like the other switches along the
  bottom, green when the key is showing. It stays in place; the key opens above.
- Setting up a connection: each step starts at its top. After the long list of
  radios, the next step was out of sight above the window.
- The log no longer says a receive audio test passed when nothing was heard.
- The guides no longer mention the old Operate menu.

What's new in 3.63.1
--------------------
- Winlink messages have a Delete button next to Archive. Before, Delete only
  showed once a message was in the Archive. A deleted message goes to the
  Archive, with Undo for the Inbox and your own folders; delete it there to
  remove it for good.

What's new in 3.63.0
--------------------
- Less on the map: Geofences, List, Weather and Address roll up into one Tools
  button. Click it to open them; pick one, or click the map, and it rolls up.
- Every button on the map has the same look as Layers and Draw, zoom and full
  screen included.
- The clock is in the middle of the top bar. In full screen, the same clock shows
  at the top of the map, with its menu. The shared map and the screen saver show
  it too. UTC is white. The small gray clock on the map is gone.
- Your favorite switches (APRS, Aircraft, Ships...) are at the bottom of the map.
- The weather button and Color key match them. The weather button mentions rain
  only when there has been some today.
- The chips in the top bar use the same colors: green is working or on, gray is
  off or something to click, amber and red need a look.
- Save buttons turn bright purple while there are unsaved changes.
- Weather notices show in full. Long ones were cut off.
- My station, turned off, hides your station completely. Your own beacon coming
  back over APRS still showed it.
- Presentation is now called Demo Mode.

What's new in 3.62.4
--------------------
- Changing your callsign or location under Station now changes it everywhere.
  The position beacon over the internet kept the old callsign and place until
  you saved the internet settings again, so a second station showed up at the
  old spot. A weather station set to At the station, linked stations and the
  shared map used that old place too.
- If your beacon under APRS already goes to the internet (Send to: Internet or
  Both), the separate internet beacon isn't sent as well.

What's new in 3.62.3
--------------------
- Side menu: open More and every page has a star next to it. Click it to keep
  that page at the top, click again to put it back under More. Before, you had
  to press Choose your pages first; that button is gone.

What's new in 3.62.2
--------------------
- Weather notices at your station: with more than one, the window ran off the
  bottom of the map and the last one couldn't be read. The window now fits the
  map and scrolls through all of them, the most serious first.

What's new in 3.62.1
--------------------
- The mouse wheel zooms the map one level at a time. One notch could jump three
  levels or more, depending on the mouse and its Windows settings. Keep turning
  and it keeps zooming, a level at a time. The same on the shared map and on the
  map that picks your position.

What's new in 3.62.0
---------------------
Clock, at the top of every page:
- Bigger, bold and green, with UTC centered under the local time.
- Click it to add up to three more time zones next to it, such as Eastern. Name
  them, move them or remove them. The day shows when it's another day there.
- UTC on or off and 24- or 12-hour time are in the same menu.

Layers:
- Names are now switched for each source: APRS, aircraft, drones, ships, and
  buoys and lights, each under its own switch.
- All names, on the Map tab, turns them all on or off, with My label. Your
  earlier choice carries over.
- The stars are the same green as everything else, here and in the side menu.

What's new in 3.61.0
---------------------
- Feedback, at the bottom of the side bar: report a problem or suggest a
  feature. It opens CommsUnit's page on GitHub with your answers filled in, and
  you send it from there. For a problem, the problem report is copied for you to
  paste in.
- GitHub is public and needs a free account. Without one, save it as a file and
  email it. CommsUnit leaves out passwords, keys, network addresses and your
  exact position, and sends nothing by itself.

What's new in 3.60.2
---------------------
Roku (press Install on Roku again):
- The radar no longer blanks while a new picture loads. The old one stays up
  until the new one is ready.
- The burn-in zoom changes over the same way, and going back out is instant.
- Snow on the ground loads again only when it's due, not with every radar update.

What's new in 3.60.1
---------------------
- Shared map: a Town names switch under Show, for the names drawn over the radar
  and snow. On at first; each viewer chooses for their own screen.
- Keep town names on top is now called Town names (Layers, Weather tab).

What's new in 3.60.0
---------------------
The map comes first:
- The map fills the window. Its controls moved into Layers, a panel that opens
  over the map, with tabs for APRS, Aircraft, Marine, Weather and Map.
- Favorites along the top of the map turn a layer on or off with one click.
  Click a star in Layers to choose yours.
- The color key can be folded away.

Easier to find your way:
- The side menu shows your everyday pages, and the rest are under More. Choose
  your own with Choose your pages.
- First-time setup asks what the station is for, and then only what that needs.
  Configuration can show only the sections you use: Show only what I use, under
  its menu. Until you choose, everything shows as before.
- Questions appear in CommsUnit's own window. Deleting a conversation or a
  geofence can be undone.

When something goes wrong:
- Copy a problem report, on problem cards and under App behavior: versions,
  connections, what went wrong and the end of the log, without passwords or keys.
- CommsUnit tells you if it can't save a setting or a form, or stop a test tone.

Also:
- The window opens with far fewer requests, which helps slow computers.
- Every field has a name for screen readers, and the map works from the keyboard.
- Night mode's small text is easier to read.
- Every release is now tested on Windows, with pretend aircraft, ships, weather
  and two linked stations, before it's published.

What's new in 3.59.1
---------------------
- Browse: the file window opens on top. It could open hidden under CommsUnit.
  If it does get covered, click Browse again to bring it back up.
- Shared map: a Weather map part under Show, with radar, snow in its own colors
  and snow on the ground, each with its own strength. All off at first, and each
  viewer chooses for their own screen.
- Shared map: the choices under Show are used again after the page reloads, and
  the Show button fits on a phone's screen.
- Shared map: a ship type you chose (such as icebreaker or ferry) shows there too.
- Browse works when CommsUnit runs as a Windows service. Its tray icon has to
  be on; without it, CommsUnit says so and you can paste the path.

What's new in 3.59.0
---------------------
Weather map:
- Snow on the ground: how deep it is, from NOAA, with its own strength slider.
- Snow in its own colors: where NOAA says it's snowing, the radar is blue to
  purple instead of green to red. The radar comes from the same place as before.
- Keep town names on top: the map's names stay readable over radar and snow.
- On the dark map, radar and lightning now show their true colors, and the
  radar key matches them. The dark map used to change them.
- The snow layers cover the lower 48 states.

Roku (press Install on Roku again):
- Weather map on the menu: radar, snow in its own colors and snow on the ground,
  with a strength for each.
- Dim always starts off, so the picture is never too dark to see when the
  channel opens. The first OK on Dim goes back to your last level.

Ships:
- Name and type, in every ship's window: give a ship a name, a type or both.
  Each can fill in until the ship sends its own, or always win. Linked
  CommsUnits get them too, unless you keep them on this station.

Objects:
- Drag an object sent by a linked CommsUnit to move it. It asks first, and the
  station that sends the object makes the move.

Map packs:
- The steps now say which pmtiles download is the Windows one.

What's new in 3.58.0
--------------------
Weather (Tempest):
- The weather button on the map shows rain since midnight, and how hard it's
  raining while it is.
- Roku: the weather line always shows rain today, also on a dry day, with the
  rate while it's raining. The wording gets shorter when the line is full.
- Roku: rain is on the small moving line too. For that one, press Install on
  Roku again.

Your own objects:
- The object's editor, My objects and the shared map say when each object was
  last sent: how long ago, counting, then the date and time.
- An object that can't go out now keeps the time it was really sent and says
  "Waiting to send". It used to say "not sent yet".

What's new in 3.57.0
--------------------
Map:
- The window of every station, object, aircraft, ship, buoy and drone now says
  when it was last heard the same way: how long ago, down to the second, then
  the date and time. The count runs while the window is open.
- While a window is open, its readings (altitude, speed and so on) now follow
  the item as it's heard.
- The shared map shows the same. It used to say "just now" for every aircraft,
  ship and buoy, however long ago each was really heard.

What's new in 3.56.0
--------------------
VARA FM:
- Choose FM System, NARROW or WIDE, in CommsUnit instead of in VARA's own
  window. For the APRS radio it's on its card under Configuration >
  Connections. For other radios, press Change on the connection and go to
  Name and save. Use NARROW for a mic jack or a 1200 cable, and WIDE only
  with a 9600 data port.
- Until you choose, nothing changes: each radio's VARA FM stays as it is. The
  VARA FM you installed yourself is never changed.

What's new in 3.55.0
--------------------
Drones:
- Set up an ESP32-S3 drone receiver with one button. Plug the board in by its
  USB port, then press "Load the program onto a board" under Configuration >
  Connections > Drones (Remote ID). CommsUnit loads the receiver program,
  checks it and starts listening. It needs no Python and no internet.
- It replaces whatever is on the board, so it asks first. It refuses other
  chips and locked boards without changing them.

What's new in 3.54.0
--------------------
Aircraft:
- With Aircraft unticked, no aircraft show, not even one in an emergency,
  and there's no red banner or alarm. Ticking Aircraft brings them back at
  once. The shared map works the same way with its own Aircraft switch. This
  undoes a change made in 3.53.0.
- The shared map and the Roku judge an aircraft emergency as they did before
  3.53.0.

Drones:
- Drones have their own box above the map, between Aircraft and Marine.
- Choose where drones come from as you do for aircraft and ships: a receiver
  on your network, one plugged into this computer, both, or Off. Off keeps
  your settings for next time. What you have set up now carries over.
- A receiver plugged into this computer has its own card with your radios
  under Connections, and is in the Add a connection list. Each card says how
  many drones are heard now.

What's new in 3.53.0
--------------------
Aircraft:
- Aircraft types from your Pi SkyHarbor Feeder (2.6.0 or newer), so new
  aircraft get the right shape without internet. CommsUnit finds it by
  itself at the receivers you already use.
- With those, types CommsUnit doesn't list are drawn by what they are, such
  as a single, a twin or a helicopter.
- An aircraft in an emergency always shows on the map and the shared map,
  even with Aircraft unticked. The shared map and the Roku now also count
  an emergency squawk (7500, 7600 or 7700) from every kind of receiver.

Geofences:
- Fixed: a drone already in a zone could alert twice, once by its radio
  address and again when its ID arrived.
- Several alerts at once chime one after another, up to three, instead of
  on top of each other.

What's new in 3.52.0
--------------------
Map without internet:
- Map packs: load a whole area's map from one file (.pmtiles or .mbtiles),
  so the map works without internet even where you've never looked. The
  shared map, the screen saver, the Roku and the Go-kit have it too. Under
  Configuration, Station, Map pack, which also shows how to make one.

Geofences:
- An altitude limit for aircraft and drones, for example only below
  3,000 ft.
- An alert for an aircraft, ship or drone that's already inside a zone when
  it's first heard, such as a helicopter that comes up from behind a hill.
- Something moving along a zone's edge no longer alerts again and again: it
  has to be 50 meters outside before it has left.
- Aircraft, ships and drones are checked every 2 seconds instead of 10.

SDR receivers:
- Each RTL-SDR is remembered by its serial number, so aircraft, ships and
  APRS keep their own SDR when you move them to other USB ports. If one is
  unplugged, CommsUnit waits for it instead of using another. SDRs that
  share a serial number still go by the order Windows lists them.
- The aircraft or ship decoder starts again by itself if it stops, or when
  its SDR is plugged back in.

Drones:
- Find Sky Harbor, under Drones, fills in the address of the drone list on
  your Pi SkyHarbor Feeder.

What's new in 3.51.1
--------------------
Drones:
- Fixed: the ESP32-S3 receiver's file, remoteid-esp32s3.bin, in 3.51.0
  was missing its program, so a board loaded with it doesn't work. Load the
  one from this release over it. CommsUnit itself hasn't changed.

What's new in 3.51.0
--------------------
Drones:
- Drones on the map, from the Remote ID they broadcast: ID, position,
  height, speed, and a dashed line to the pilot or the takeoff point.
  Receive only. Set it up under Connections, Add a connection, Drones.
- Two sources, together or alone: a USB Remote ID receiver on this
  computer, and a list of drones from another receiver on your network. A
  drone heard by both shows once.
- Drones are in the List, tracks, history and geofences, and on the shared
  map and the Roku. The pilot's position stays in CommsUnit's own window.
- The USB receiver is an ESP32-S3 board. Its program,
  remoteid-esp32s3.bin, is with this release on GitHub, and the user guide
  links to the steps to load it.
- Remote ID isn't verified, and not every drone sends it: no drone on the
  map doesn't mean there's no drone.

What's new in 3.50.0
--------------------
Roku:
- Dim, on the Roku's menu, for a dark room: off, 50, 70, 85 or 95%, right
  away and over the whole picture. Buttons and aircraft emergencies don't
  brighten it. If the screen still glows, turn down the TV's own backlight.
  Install on Roku again to get it.

What's new in 3.49.0
--------------------
Clock:
- UTC next to the local time, at the top of every page, on the map, the
  shared map, the screen saver and the Roku. Turn it off under App behavior
  on the Station page. Install on Roku again to get it on the TV.
Winlink:
- Connect every: a timer under the Send/receive button. Pick how often to
  connect to get and send mail, and see when the next connection is. It's
  the setting that was "Check for mail every" in Configuration.
- The timer now works with a radio picked under Send/receive by too: it
  calls the last gateway that worked, only on a frequency you've approved
  for automatic radio sessions. Otherwise it doesn't transmit, and says why.
Go Mobile:
- Go Mobile can build or update the Go-kit in the same step, so the
  installers and your station travel together.

What's new in 3.48.0
--------------------
Clock:
- A clock, local time, at the top of every page, on the map, on the shared
  map, on the screen saver and on the Roku. 24-hour, 12-hour or off, under
  App behavior on the Station page.
Ships:
- Coast Guard ships show in their real colors: cutters white with the red
  and blue stripe, icebreakers red, buoy tenders black. CommsUnit knows
  the icebreakers and the 225 ft and 175 ft buoy tenders by name; any
  other Coast Guard ship is drawn as a cutter. Names like "CG STORIS" are
  recognized now. Ship tags "icebreaker", "tender" and "cutter" set it too.
  Coast Guard hulls no longer flash, so their colors show.
Geofences:
- A soft chime of its own, not the aircraft emergency alarm: rising when
  something enters, falling when it leaves, twice when it stays too long.
  Test plays all three.
Configuration:
- Connections now holds Radios; Feeds and links (Internet (APRS-IS),
  Aircraft, Ships, SDR receivers); and Ports for other programs. Other
  CommsUnits has its own menu entry. The Aircraft and ships entry is gone.
APRS from an SDR:
- New: APRS, receive only, from an RTL-SDR, for a station with no radio
  that can transmit (no license needed). Add a connection > APRS, receive
  only, from an SDR. CommsUnit downloads rtl_fm and feeds it to Dire Wolf;
  nothing transmits.
Roku weather:
- Your Tempest's readings on the Roku, in a line above the bottom bar:
  temperature, humidity, wind, rain today, pressure and trend, and nearby
  lightning. Weather on the Roku's menu turns it off.
Burn-in:
- Roku: Burn-in protection on its menu, on at first. The map drifts
  slowly, the bars fade a minute after the last button, the picture dims
  after 10 minutes and the zoom changes now and then. Install on Roku
  again to get it.
- Screen saver: always the dark map, no fixed pills (one small dim line
  that moves), the map drifts, dims after 10 minutes and zooms now and
  then. An aircraft emergency brings the picture back to full on both.

What's new in 3.47.1
--------------------
VARA:
- CommsUnit opens VARA for a Winlink session or a call and closes it after.
  To let other stations call you by VARA, change the connection and tick
  Keep VARA running so other stations can call me.
- VARA FM on a shared APRS radio no longer stops on "Unable to open radio
  serial port". Copies made earlier are repaired by themselves.
- VARA FM on the APRS radio sets itself up when you tick its box: ports,
  sound card and push to talk. It also updates when you install a newer
  VARA FM. Check that FM System is NARROW for a mic jack or 1200 cable.
- The Winlink session log ends with what VARA did: transmissions, the
  longest one, signal and speed. Show every packet lists each transmission.
- Send/receive by says why VARA can't be used, not just "not running".
Radios:
- AnyTone AT-D578: CommsUnit keeps sending the hand mic's heartbeat while
  the radio transmits. It used to stop, which may have cut long
  transmissions short.
Winlink:
- Message progress shows on one line in the session log.

What's new in 3.47.0
--------------------
Map lights:
- Aircraft strobes and the red beacon are easier to see. The glow is back on
  small icons, strobe flashes last longer, and the strobes have a blue edge
  so they show on the light map.
- Light brightness, in the map's Aircraft controls: how bright and large the
  strobes and beacon are.
- Light brightness, in the map's APRS controls: the same for APRS aircraft,
  plus repeater tower lights, emergency vehicle light bars and night lights.
- Each Light brightness slider (APRS, Aircraft, Marine) is saved on its own.
Aircraft icons:
- Single-engine airplanes have a wider body, and their landing lights sit out
  on the wings instead of merging over the middle.
- The Pilatus PC-12 has its own icon.

What's new in 3.46.3
--------------------
Winlink page, rebuilt:
- One green button. With a radio picked, it connects to the last gateway that
  worked on that radio and names it. Choose gateway opens the list.
- Send/receive by now decides for new mail and the automatic checks too. With
  a radio picked, mail waits in the Outbox until you connect.
- The right side shows one thing at a time: a folder, a message, the gateway
  list or the session, with its steps and log.
- Move to folder can make a new folder, and a move can be undone.
- Last time in the gateway list updates when a session ends, and frequencies
  read 145.560 MHz.
Radios:
- Icom radios: CommsUnit sets the data mode (USB-D or FM-D) and frequency for
  a Winlink session or transmit test, then puts both back.
- Transmit tone, on a connection's card: a steady tone to set the transmit
  level. Icom radios report power, SWR and ALC, and a high SWR stops it.
- TX delay and TX tail for each radio.
- Packet calls through Dire Wolf go out at once instead of trying AX.25 v2.2
  first.
- A packet gateway that goes quiet for 2 minutes after connecting ends the
  call, and APRS comes back on.
- The channel check listens only to the radio in use. Before, packets on the
  APRS radio counted as signals on an HF channel.
- CommsUnit's VARA copies use ports from 28200: VARA loses a port above 32767.
- Find it finds a radio's COM port even when its name was changed in Windows.
- A new HF radio connection starts with VARA HF, not VARA FM.
- AnyTone AT-D578 setup steps: Speaker Mode and Ana Sq Level.
Windows:
- Starting CommsUnit again, or opening it from the tray, brings the open
  window forward instead of opening another. The same goes for the map window.
- An update no longer opens a second window when the first is minimized.
- Other programs' windows with CommsUnit in their title, such as the Claude
  app, are no longer grouped with CommsUnit on the taskbar.
Map:
- Anchor lights are larger and warmer, so they show on a light hull.

What's new in 3.46.2
--------------------
From testing on a Kenwood TH-D75 and a BTECH UV-PRO:
- Stop button. In the packet terminal, Connect turns into a red Stop while a
  call goes out. On the Winlink page, Send/receive turns into Stop while a
  session runs; it ends the session, puts the radio back on its home
  frequency and turns APRS on again.
- The packet terminal's button names the radio it will use.
- TH-D74/D75: tuning over the USB cable works. It used to fail with "The
  semaphore timeout period has expired".
- The TNC port test opens the port like the real connection does, so a USB
  radio can be heard in it.
- TH-D74/D75 setup: Find it says what to set Menu 983 to, and picking the
  other KISS port swaps the tuning port with it.
- Connections roll up to one line each. Click one to open it; a connection
  with a problem opens by itself.
- Save in the connection editor lights up for a new connection, and when
  anything changed at any step, not only the name.
- The Configuration menu no longer says "APRS, not set up" when APRS runs on
  a KISS TNC, and editing a connection no longer leaves "Unsaved changes" at
  the top of the page.
- Winlink page: the last session's result no longer runs into Session details,
  and a normal session no longer shows "APRS transmitting is off".

What's new in 3.46.1
--------------------
- Airline flights (flight numbers like QXE2072) are no longer marked as
  police, fire or medical because of words in the registered owner's name,
  so they don't flash red and blue. Roles you set yourself still apply.

What's new in 3.46.0
--------------------
- Go Mobile (Configuration > Station > Go-kit): one password-protected file
  with this whole station: settings, Dire Wolf configuration, Winlink mail
  and folders, objects and drawings, the Winlink password and your VARA FM
  and VARA HF registration. Saved in the kit's Go Mobile folder (or
  Downloads). Import it on another PC to be on the air with the same setup.
- Full backups: "Download a full backup..." makes the same kind of file.
  Set a backup password and the daily copies become full backups; the
  password is saved on this PC so they run on their own. The password is
  the only way in: if it's forgotten, the file can't be opened.
- The Go-kit section rolls up like the other sections.
- Mic-E stations (Kenwood, Yaesu and others) whose packets have unprintable
  bytes now show their real symbol and comment on the shared map and Roku,
  instead of a plain circle and a comment like "1c>-/]".
- The shared map shows weather readings when you click a weather station,
  including stations that send weather separately from their position, and
  its anemometer cups spin with the wind.

What's new in 3.45.1
--------------------
- The shared map (web view) now shows hospital ships with their own icon and
  flashing blue light, and the new monopole digipeater icon.

What's new in 3.45.0
--------------------
- Digipeaters are drawn as a small monopole cell tower with three green
  panel antennas, without the radio waves, so they crowd the map less. The
  Roku map uses the new picture too after you reinstall the channel.

What's new in 3.44.3
--------------------
- Repeater towers flash on the Roku map too: the white strobe by day and the
  red beacons at night, worked out from the sun at each tower. Reinstall the
  Roku channel from Map sharing to get it.

What's new in 3.44.2
- Digipeaters on the map are their tower and green signal arcs, without the
  white disc behind them. On the map, the shared map and the Roku.

What's new in 3.44.1
- Buoys look like buoys: floating on the water, with a light tower when
  they're lighted. Fixed beacons show their daymark (a green square or red
  triangle) on a post. On the map, the shared map and the Roku.
- Fixed: a buoy's light stopped flashing after its details were updated.
- Fixed: the window's taskbar icon could stay orange after the new logo.
  CommsUnit now clears the stored icon once after an update. Quit
  CommsUnit fully (tray icon > Quit) and start it again to see it.

What's new in 3.44.0
- Go-kit (Configuration > Station > Go-kit): choose a folder or USB drive
  and click Build the kit. It gathers CommsUnit and Dire Wolf (ready to run
  from the kit on any Windows PC, keeping their settings, mail and maps in
  the kit), your station's settings, Winlink mail and Pat, the map tiles
  you've viewed, the VARA FM and VARA HF installers, the Silicon Labs
  CP210x driver (and where to get the others), and the newest CommsUnit
  release. Update the kit fetches only what's newer. A CommsUnit without
  internet updates from the kit.
- Fixed: the taskbar icon could stay amber after 3.42 (the window kept the
  old picture). If a pinned shortcut still shows it, unpin and pin it again.

What's new in 3.43.0
- Night mode: everything in dim red on black, to keep your night vision in
  a dark EOC, a vehicle or a field station. The moon button at the top of
  the window (or Ctrl+Shift+N) switches it; under Station > App behavior it
  can come on at sunset and go off at sunrise, at the station's position.
  The map, icons and pictures turn red too. The shared map and Roku stay
  as they are.

What's new in 3.42.0
- A new look: navy, with #69BE28 green for buttons and selection, and a
  new green logo (the app, the Windows icon, browser tabs, the Roku
  channel). Warnings stay amber and always carry a warning sign, so they
  can't be mistaken for a button by anyone, color-blind or not.
- Every Save button looks and works the same: muted until you change
  something, then lit with "Unsaved changes" beside it; after clicking,
  "Saved" (or "Not saved" if it didn't go through). Leaving a page with
  unsaved changes asks first.
- Save to file and Save as CSV are now Download buttons.
- Install the Roku channel again for its new icon and splash screen.

What's new in 3.41.5
- Aircraft lights at normal icon sizes are small points again, without
  the glow around them: on a small plane the glowing red beacon and white
  strobes swamped the plane and looked like a police or fire light bar.

What's new in 3.41.4
- Fixed: map tiles that came and went, leaving blank squares. CommsUnit
  fetched only two tiles at a time, so with several screens (the map, a
  shared screen, a Roku) the rest timed out. Now six at a time, one fetch
  per tile however many screens ask, and a tile that fails is asked for
  again on the map, the shared map and the Roku.

What's new in 3.41.3
- Roku ambient sound: the ship's horn and the airliner now play (stereo
  clips, each played only once it has loaded). The horn sounds once when
  you turn Ambient sound on, so you know it works. Ambient sound starts off
  each time the channel opens. Install the channel again.

What's new in 3.41.2
- Roku: Play/Pause opens Show on the map (and closes it). Some Rokus keep
  the * button for their own sound menu. Install the channel again.

What's new in 3.41.1
- Fixed: Install on Roku failed with "Object reference not set to an instance
  of an object" in 3.41.0 (the ambient sounds were left out of the build).

What's new in 3.41.0
- Roku: Ambient sound, on the TV's Show on the map list (press *). Surf
  all the time, and now and then a ship's horn when ships are on the map or
  an airliner passing over when aircraft are. Off until you turn it on.
  Install the channel again (Share the map > Install on Roku) to get it.

What's new in 3.40.0
- The APRS connection is changed in the same guided editor as the others:
  Change on its card. It starts from what's already set up (direwolf.conf
  or the KISS TNC settings), so nothing has to be set up again. Moving
  between Dire Wolf and a KISS TNC is picking another interface.
- The APRS card shows Radio, Interface and Functions lines, with Change,
  Rename, Calibrate transmit level, and Settings by hand. The detailed TNC,
  radio, sound card and push to talk sections stay out of the way until
  Settings by hand opens them.
- For APRS the editor also offers the AIOC, DRA boards, USB sound adapters
  with a PTT pin, and the Yaesu SCU-17.
- Shared map and Roku: From APRS-IS on the Show menu hides stations and
  objects heard only on the internet. New screens start with it on unless
  you untick it under Share the map. Install the Roku channel again to get
  it on the TV.

What's new in 3.39.0
- Adding a Winlink or Packet connection is guided, in six steps: what it's
  for, your radio (picked from a list), how it connects (only the ways that
  radio can), Find it, a quick test, then name and save.
- Find it: CommsUnit looks in Windows for the devices that go with the
  radio and interface and fills them in: a Digirig's COM port paired with
  its own sound card, a radio's USB sound card and COM port, a Bluetooth
  radio or Mobilinkd by its name. Look again after plugging something in;
  Change by hand still sets anything yourself.
- Quick tests: listen to the receive audio, read the radio's frequency
  over CAT, key the radio for one second, or open a TNC's port and listen
  for packets. Changing a connection pauses it for each test.
- Radios listed: AnyTone AT-D578, Kenwood TH-D75 and TH-D74, BTECH UV-PRO,
  VGC VR-N76 and VR-N7500, Kenwood TM-V71/TM-D710, Yaesu FTM mobiles, Icom
  IC-7300, IC-7300MK2, IC-705, IC-9700, IC-7100, IC-7610, Yaesu FT-991A,
  FTDX10/FTDX101/FT-710 and FT-891, Kenwood TS-590 and TS-890, Elecraft,
  and other handhelds, mobiles and radios. Each shows the settings to make
  on the radio, with menu numbers where they're known.
- Mobilinkd TNC4, over Bluetooth or USB, is an interface choice for any
  radio with a mic or data jack.
- A TH-D74/D75 TNC connection can have a tuning port (the radio's other
  link), so CommsUnit can tune it and share it between Winlink and Packet.
- Connection cards show labeled Radio, Interface and Functions lines.

What's new in 3.38.0
- Weather station: its position is the station's, without asking. Choose
  "Somewhere else" only if the Tempest is mounted elsewhere, then Look up
  an address or Pick on the map. A position typed in before is kept under
  Somewhere else, but no longer used unless you choose it.

What's new in 3.37.0
- TNC connections for Winlink or Packet, without APRS: Add a connection >
  Winlink or Packet > Interface: TNC. Pick the TNC's COM port (USB or
  Bluetooth). CommsUnit runs the connected packet itself, as it does for the
  APRS TNC, and Winlink and the packet terminal can use it. Several TNCs can
  run at once. A TNC connection carries one function.

What's new in 3.36.0
- Configuration > Station > Position: Pick on the map. Click the map or drag
  the pin; it shows latitude, longitude and grid square, and Use this spot
  fills in your position. Saved map tiles work without the internet.

What's new in 3.35.0
- Winlink folders: make your own folders under Inbox, Outbox and the rest,
  and move messages into them. A folder can be shared with every linked
  CommsUnit: its messages are copied to them over the link (never by
  radio), and a station that was off catches up when it reconnects.
  Everyone can add to a shared folder; only the station that filed a
  message can take it out.

What's new in 3.34.0
- Port lists name Bluetooth ports by radio (for example "UV-PRO
  (Bluetooth)") and leave out incoming Bluetooth ports and ports from old
  pairings or unplugged adapters. A port a connection uses stays listed.
- ICS forms: Winlink is in the Send to list, with a To box; one Send button.
- APRS services, Groups and Bulletins have a How to use guide with examples.
- Winlink: Session details under Send/receive: a channel check before a
  radio call (is the channel busy, when was the gateway last decoded), what
  was sent and heard, and what Pat said.
- Icom radios: when tuning for Winlink, CommsUnit checks for a repeater
  shift (DUP+ or DUP-) and stops before transmitting off the gateway's
  frequency.
- The receive audio meter is hidden for a KISS TNC.

What's new in 3.33.1
- Kenwood TH-D74/D75: tested on a TH-D75. CommsUnit now wakes the radio and
  retries when it misses a tuning command over Bluetooth, and the setup
  steps (with every menu number) are next to the tuning port, which is no
  longer hidden under Timing and start-up commands.
- Station > Show CommsUnit's log: the log in a window, with a filter.
- When Windows Security blocks Pat, CommsUnit says so and how to allow it.
- The console says "KISS TNC stopped", not "Dire Wolf stopped", for a KISS TNC.

What's new in 3.33.0
- Each connection that carries packet runs its own Dire Wolf. Changing one
  connection restarts only its own, and the limit of two packet radios
  besides APRS is gone. The packet terminal reaches each by its name.
- Each VARA connection gets its own copy of VARA, made by CommsUnit from the
  one you installed, with its own ports and sound card. Your registration
  carries over; nothing to set up by hand.
- Private ports: CommsUnit's own links use 47100 and up (VARA copies 47200
  and up), so 8000 and 8001 stay free for other programs. One connection at
  a time shares the standard ports: the APRS connection unless you choose.
- Kenwood TH-D74/D75 as a TNC: set its tuning port under TNC, and Winlink
  can borrow it, tuned by CommsUnit. Not yet tested on a real radio.

What's new in 3.32.0
- A new Connections page. A connection is a radio, how it connects (Radio
  sound modem, Direct to the radio, or TNC) and what it's for: APRS,
  Winlink or Packet; ADS-B or AIS for an SDR. Radio connections and Feeds
  and links (APRS-IS, aircraft and ship feeds, linked CommsUnits, the
  weather station) are listed separately, with filters by function.
- The connection editor: name and radio, interface, functions, check and
  save. A radio CommsUnit can tune (CAT push to talk) can share functions,
  with a home function and home frequency it goes back to after Winlink;
  any other radio, and any TNC, has one function.
- One device, one connection: a sound card or COM port can't be used by
  two connections.
- Your setup moves over by itself. Connections that did Winlink and Packet
  on one frequency keep both. The 3.31 "tune by hand" option on a KISS TNC
  is turned off, and the page says so once.
- The packet terminal lists radios by connection name. It also fixes data
  radio channels being picked by position instead of channel number.
- ICS 217A Communications Resource Availability Worksheet added to the
  ICS forms.

What's new in 3.31.0
- Winlink packet over a KISS TNC, Bluetooth ones included (BTECH UV-PRO,
  VR-N76, Mobilinkd, TH-D74/D75...): CommsUnit does connected-mode AX.25
  itself and offers it on AGWPE port 8010 to Pat and the packet terminal.
- Tick "Winlink packet too" on the KISS TNC's APRS card. You tune the radio
  by hand: APRS pauses, CommsUnit tells you the frequency, and APRS comes
  back when you say the radio is back on the APRS frequency.

What's new in 3.30.0
- Every connection has a name you choose, shown everywhere (Winlink, the
  APRS paused chip, the log, linked stations). Names are unique.
- Connections start with how they connect: Sound card interface or
  Hardware TNC (KISS). Sound card connections can carry packet, VARA FM
  and VARA HF; tick only Packet to keep one on packet.
- APRS is on one connection at a time: Rename it on its card, or move APRS
  to another sound card connection with Use for APRS.

What's new in 3.29.0
- CommsUnit sends the beacons from direwolf.conf itself (position, object,
  custom and tracker beacons, with the GPS and SmartBeaconing). Dire Wolf
  runs from a copy without them, so a beacon change no longer restarts the
  TNC and pausing APRS is instant. Lines CommsUnit can't send stay with
  Dire Wolf.
- Winlink VARA FM on the APRS radio: Dire Wolf steps aside so VARA FM (a
  copy just for this radio) can have the sound card, then comes back.
- Sharing the APRS radio is now set on the APRS card in Configuration >
  Connections (packet, VARA FM, the frequency to go back to).
- An "APRS paused" chip in the top bar while Winlink has the radio.
- After a crash mid-session, the next start puts the radio back by itself.
- Updates are checked every hour.

What's new in 3.28.0
- Winlink on the APRS radio: for one-radio stations, packet Winlink can use
  the APRS radio. For each session CommsUnit turns all APRS transmitting
  off, tunes the radio to the gateway, then tunes it back and turns APRS on
  again. If it can't be put back, APRS stays off until it is (Try again on
  the Winlink page). Configuration > Winlink.
- CAT tuning for the AnyTone AT-D578 over Digirig's "with CAT" (UART)
  cable, with checks that side A really changed, is analog and simplex.
- A failed CAT tune now stops the Winlink session before anything is sent.

What's new in 3.27.0
- Winlink when the internet is down: Message Pickup Stations in
  Configuration > Winlink, and radio-only sessions on the Hybrid network
  (Automatic tries them when offline; or tick Radio-only in the gateway
  list).
- Peer-to-peer: type a station's callsign and Connect. Optional listener on
  a packet radio so other stations can connect to you.
- ICS forms by Winlink: Send by Winlink on any form (text plus the form
  attached); Open as ICS form on a CommsUnit station that receives it.
- CAT tuning: Winlink data radios with CAT push-to-talk (Icom, Kenwood,
  Yaesu) are tuned to the gateway before a radio session. Fixes radio
  sessions to gateways listed with a frequency, which Pat refused.

What's new in 3.26.0
- How Winlink mail goes out (Configuration > Winlink): Automatic tries the
  internet, a post office, VHF/UHF gateways, then HF, and retries on the
  next way each time one fails; Always use my post office or gateway; or Ask
  me before any radio session.
- Frequencies approved for automatic radio sessions: a radio session nobody
  started by hand runs only on one of these, where the radio is left tuned.
  Otherwise the Winlink page asks which gateway to use (an unattended
  station waits).
- A Winlink post office on your LAN or mesh (an RMS Relay), tried right
  after the internet.
- The Winlink page shows where waiting mail will go, with Change.
- Working offline also stops Winlink's internet sessions.

What's new in 3.25.0
- Winlink by radio: choose a radio under "Send/receive by" on the Winlink
  page (packet through Dire Wolf, VARA FM, VARA HF, or an ARDOP modem you
  run), pick a gateway, and connect. Pat does the session.
- The Winlink gateway list: the nearest gateways for each mode with their
  dial frequencies, from Winlink through Pat, refreshed daily and kept for
  working offline; how your last session with each gateway went.
- VARA stays CommsUnit's: for a Winlink session CommsUnit passes Pat through
  to the VARA modem and keys the radio itself, then puts VARA back to
  listening. The Winlink page notes when VARA runs unlicensed.
- Configuration > Winlink lists your ways out and takes an ARDOP modem's
  address.

What's new in 3.24.0
- Unattended station (Configuration > Station > Windows service): for a
  server nobody watches. It never becomes the Backup Net Control, hands Net
  Control over when asked, and shows no notices that wait for a click. Its
  choices go in the log.
- On a Windows service, web links (MarineTraffic and others) open in a new
  tab of the CommsUnit window, and Show in folder opens through the tray
  icon. On a normal install, if Windows can't open a link, Edge opens it.
- The map screen saver works with the Windows service: the tray icon sets
  it for the person signed in. The screen saver file goes in CommsUnit's
  data folder when the program folder can't be written.
- Map sharing waits for its port after a restart (an update, or the service
  starting or stopping) instead of reporting it as in use.
- Removing the Windows service: the open window reconnects to the copy that
  takes over, instead of a second window opening.
- No more services-host notice that waits for a click; a message says the
  station is the host, and Decline is in the section the host chip opens.
- Every section under Configuration > Station, and Winlink, rolls up.
- Kitsap Transit fast ferries get their blue in labels and the List window,
  and are named as such in their windows.
- First-time setup shows the callsign it will save as soon as it opens.

What's new in 3.23.2
- WLNK-1 login: when WLNK-1 has logged you out and answers an email (SP)
  or reply with "Login [123]:", CommsUnit now holds the rest of the message,
  answers the login, and then sends the whole message again. Before, the
  next lines went out and WLNK-1 took them as wrong login answers.
- Each step of a WLNK-1 login is noted in studio.log.
- Download Pat runs once at a time.

What's new in 3.23.1
- Winlink settings moved to Configuration > Winlink (the Settings button on
  the Winlink page goes there).
- Fix: an update could install twice and start two copies of CommsUnit.
  An update now installs once, and a second copy that finds the restarted
  one already running closes by itself.

What's new in 3.23.0
- Winlink (Operate > Winlink): a Winlink mailbox, with Pat doing the
  sessions over the internet. CommsUnit downloads Pat, sets it up and runs
  it. Inbox, Waiting for review, Outbox, Sent and Archive; send as your
  callsign or a tactical address; tactical mail fetched too.
- Winlink through Net Control: every linked CommsUnit shares Net Control's
  mailbox. Chips show who is reading a message and who owns the reply; only
  one station replies at a time (a claim ends when sent, cancelled, or after
  10 quiet minutes). Any linked station can send; Net Control approves each
  message, which goes out under its callsign or tactical address.
- Hospital ships (USNS Mercy, USNS Comfort, AIS type 58): their own icon,
  and a flashing blue light under way, on the map, the shared map and the
  Roku channel.
- Moored ships follow the Labels switch, even tagged ones.
- Password boxes now look like the other boxes.

What's new in 3.22.0
- APRS services: each service's commands are buttons above the message box
  in its conversation (SMS, WLNK-1, ANSRVR, WHO-IS, WXBOT, QRU, and Ask
  for any station). Winlink's buttons follow the conversation: Read 1,
  Read 2 after a mail list; Reply, Forward, Delete after reading one.
- Winlink: save your password (encrypted on this computer) and CommsUnit
  answers WLNK-1's login challenge for you, then sends your command again.
- WXBOT: airports near your station that report weather, or type a code;
  forecasts for your location, a city or a ZIP; nearest weather station.
- QRU: notes in its conversation the places that arrived on the map.
- WHERE and AVRS removed (they no longer answer).
- Station chat is now called CommsUnit chat.
- Fixes: saving hosted groups failed with 'Group names are 1 to 9 letters
  and numbers ("" isn't)'; the ships Connect button used Share the map's
  port; the KISS terminal's Send button didn't work (and Enter clicked Send
  packet); APRS service form messages appeared in the Windows service panel.

What's new in 3.21.0
- Text a phone now uses the APRS SMS gateway (callsign SMS, run by NA7Q).
  The old SMSGTE gateway has been offline since 2025. The phone's owner
  signs up once at aprs.wiki (the SMS Gateway page). New: "Get texts I
  missed". Works in the US, Puerto Rico, Canada, Australia and the UK.
- Map screen saver: Configuration > Station > Share the map > Screen
  saver shows the live map full screen when the computer sits idle. A
  key, click or mouse move ends it and Windows asks for your password.
- Taskbar: CommsUnit's window shows as CommsUnit with its own icon, joins
  a pinned CommsUnit button instead of making a second one, and pinning
  the window pins CommsUnit (not Edge). Pins made before are fixed.

What's new in 3.20.1
- After an update, the window that was open reconnects within a second or
  two, and CommsUnit no longer opens a second window beside it.
- Address search data copied from the services host now saves properly on
  Windows (the copies used to stop with "The given path's format is not
  supported").

What's new in 3.20.0
- Shared map in a browser: drawn with CommsUnit's own map code, so
  aircraft, ships, vehicles, towers and buoys look the same as in the app,
  with flashing strobes and beacons, nav and landing lights, light bars and
  buoy lights. New in Show: "Buoys and lights" and "Animations" (it also
  follows the device's reduce-motion setting).
- Roku: animated lights. Aircraft strobes, red beacons, nav lights,
  landing lights (with wig-wags on final); ships' running and anchor
  lights; buoys and lights flashing in their own colors and patterns. New
  in the * menu: "Buoys and lights" and "Animations". Install the channel
  on the Roku again to get this.
- Shortcuts keep working after an update: CommsUnit points shortcuts on
  the desktop, in the Start menu and on the taskbar back at the new
  program. New "Make a desktop shortcut" button in Configuration >
  Updates.

What's new in 3.19.0
- Roku: the TV's screensaver no longer covers the map. "Keep the TV awake"
  in the * (options) menu is on at first; turn it off to let the Roku's
  screensaver work as usual. The text in the top and bottom bars moves a
  few pixels every few minutes to guard against burn-in. Install the
  channel on the Roku again to get this.

What's new in 3.18.0
- Roku: a dark map, and the * (options) button opens "Show on the map" to
  turn the dark map, labels, APRS stations, APRS objects, aircraft, ships
  and drawings on or off. The TV remembers its choices. Install the
  channel on the Roku again to get this.
- Shared map in a browser: a Show menu with the same choices, remembered
  in each browser.
- Share the map: "New screens start with" sets what a new browser or Roku
  shows at first.

What's new in 3.17.0
- Geofences (on the map): a circle, an area you draw, or a drawing on the
  map, and what to watch in it (stations, objects, aircraft, ships, or
  certain calls and names). Alerts when it enters, leaves or stays too
  long: on screen with a sound, to linked stations, or by APRS message.
  Checked on the host every 10 seconds, also as the Windows service.
- Roku channel: CommsUnit's own icons, a readable button line, and when it
  can't reach CommsUnit it says why and which address it's using. You can
  choose which of the computer's addresses the Roku uses.
- The shared map uses CommsUnit's own icons too.
- Fixed: on a computer running the Windows service, the tray icon or the
  old "start at sign-in" could start a second station. They now wait for
  the service, and installing the service turns the old setting off.

What's new in 3.16.0
- Share the map: a live, view-only map for phones, tablets, laptops or a
  TV on your local network (LAN, mesh or VPN), protected by its own PIN.
  Viewers see stations, objects, drawings, aircraft and ships; nothing
  they do can change anything or transmit. Configuration > Station >
  Share the map.
- CommsUnit Map for Roku: a Roku channel that shows the shared map on a
  Roku TV. CommsUnit installs it on a Roku in developer mode; the steps
  are in the same section and in the user guide.

What's new in 3.15.1
- Fixed: an update could fail with "Access to the path ...CommsUnit.exe.old
  is denied" when the tray icon was still running from the version an
  earlier update set aside. The old copy is now moved out of the way when
  it can't be deleted, and the tray icon restarts itself from the new
  version after an update.
- If Windows still won't let CommsUnit replace its own file, the update
  finishes with a helper once CommsUnit closes (asking for administrator
  permission only if the folder needs it), then starts CommsUnit again. If
  the copy fails, the version you had starts again and the log says why.

What's new in 3.15.0
- All the FEMA ICS forms: added 201, 202, 203, 204, 206, 207, 208, 209,
  210, 213 RR, 215, 215A, 218, 220, 221 and 225 to the 205, 205A, 211,
  213, 214 and 309 already there. Position lists come filled in.
- ICS 207 draws the organization chart from its position list.
- Print IAP: a cover page and the newest 202, 203, 204s, 205, 205A, 206,
  207 and 208 for an incident, in one printout.
- Full window map: a new button under full screen fills the CommsUnit
  window with the map, leaving the screen and taskbar alone. Remembered.
- Ship and aircraft feeds now notice a connection that died without
  closing (a network outage, a rebooted Pi) and reconnect by themselves,
  instead of waiting for Reconnect.
- Fixed: in the evening, new ICS forms were dated tomorrow.

What's new in 3.14.1
- Fixed: Stop running as a service, clicked in a window connected to the
  service, showed "Failed to fetch". The service now answers the window
  first and says what's happening, then removes itself. With the tray icon
  running, CommsUnit then starts again as an ordinary program by itself.

What's new in 3.14.0
- Built-in updates. CommsUnit checks GitHub about once a day; when a newer
  version is ready, an amber Update chip shows at the top. Click it to see
  what's new and Install now: CommsUnit restarts in about 15 seconds and
  open windows reconnect by themselves. As a service, Windows starts the
  service again by itself.
- Linked stations get updates from the services host over the links, so a
  station without internet can update too.
- Configuration > Updates: Check now, Go back to the previous version, and
  settings for checking (on) and installing (off) automatically.
- A tray icon while CommsUnit runs as a Windows service and you're signed
  in: open the window, show the log, install an update, or restart the
  service. "Show a tray icon when I sign in" brings it back each sign-in.
- Installing the service now moves the window you have open over to the
  service, instead of leaving a stopped window behind.

What's new in 3.13.0
- Address search: once you have areas saved, + Add an area opens the
  download and file sections again to add more (a neighboring county,
  another state). Areas you already have are marked "saved".
- A green Service chip in the top bar when the window is connected to the
  Windows service. Click it for the service settings.
- Windows service: "Open the window when I sign in, minimized" puts the
  window on the taskbar at sign-in. The station runs either way.
- Fixed: chips and buttons that should have been hidden showed anyway: an
  empty chip in the top bar, both service buttons at once, and Become Net
  Control on a station that isn't linked.
- Releases on GitHub now carry these "What's new" notes, and the new quick
  start guide (docs/QUICK-START.md) helps new users get on the air.

What's new in 3.12.0
- The host chip in the top bar reads "Connected to: <host>" instead of
  "Host: <host>".
- A Sign off chip in the top bar, shown only while linked. It hands on Net
  Control or backup first and asks before disconnecting. After signing off
  it becomes Rejoin.

What's new in 3.11.0
- Run as a Windows service, for unattended stations: Configuration >
  Windows service > Install (one administrator prompt). Starts at boot,
  Windows restarts it if it stops, and it comes up as configured. The
  shortcut opens a window onto the service. No tray icon; pop-up messages
  go to the log and the window. If Windows blocks the sound card for the
  service, it says why and how to fix it. Uninstall removes it.
- direwolf.conf now holds only Dire Wolf's settings, plus labels. CAT push
  to talk, the radio you picked and the station location are kept in
  CommsUnit's settings. Older setups move over automatically on first start
  (the old file is kept as direwolf.conf.before-3.11), and so does a backup
  restored from any older version. Backups still hold both, and include the
  old lines so older versions can restore them too.
- Configuration's subtitle and each section say where settings are kept;
  the file view is labeled "Dire Wolf's file (direwolf.conf)".

What's new in 3.10.0
- Find an address (Address, on the map): searches address points saved on
  this computer, with no internet. Any word order, partial words, and
  Avenue/AVE-style spellings; directions like NE are optional. Place an
  object at the address in one click.
- Configuration, Address search: download your counties from OpenAddresses
  (your own free key; the counties around your station are suggested and
  checked for updates monthly), or add your own GeoJSON or CSV address file.
- Linked stations get the services host's address files over the links.
- Search online asks OpenStreetMap's Nominatim, one search at a time, when an
  address isn't saved; through the services host when there's no internet.

What's new in 3.9.0
- FAA registry and Light List from the services host: a linked station
  without them, or with an older copy, gets the host's over the links in the
  background. Interrupted copies pick up where they stopped. Progress is on
  the Network page.
- Shared tags: aircraft tags, ship tags and tactical names are shared with
  linked CommsUnits. Each list now has your own tags and, under them, the
  shared ones with who made them. Change or remove a shared entry everywhere.
  End a line with "private" to keep it on your station.
- Sign off: leaving for somewhere off the network? Sign off hands on Net
  Control, backup and services host roles, and the other stations show
  "Signed off" instead of a warning. Rejoin catches you up.
- Forms, highlights, object changes and the object log are now kept 7 days
  for stations that are away (before, 2 hours).

What's new in 3.8.0
- Packet terminal (Operate > Packet terminal): connected-mode packet through
  Dire Wolf's AGW port, for BBSes, nodes and other stations. Several sessions
  at once, digipeater/node path, incoming connections when you allow them,
  and Save session as text.
- Internet data for linked stations without internet: the services host
  fetches map tiles, weather radar, lightning and warnings for them and
  passes them over the links. The Online pill shows "Internet through"
  the host.
- ICS forms (Operate > ICS forms): ICS 213, 205, 205A, 211, 214 and 309.
  Send to one linked station or everyone, with delivery and read receipts;
  reply to an ICS 213; fill an ICS 309 from this station's traffic; print
  laid out like the paper form. Offline stations get forms when they
  reconnect.
- Reference (Operate > Reference): save the NIFOG and AUXFOG from CISA and
  open them without internet, and add any PDF of your own.

What's new in 3.7.2
- My objects rolls up: click its heading (the caret) to roll it up or open
  it. It remembers how you left it.
- Full screen map: the object window, notices and messages now show on top
  of the full screen map, so drawing, Add object and editing work there.
- Drawing: while drawing, clicks on stations and objects add a point
  instead of opening them. Finish and Undo point show only for areas and
  routes.

What's new in 3.7.1
- Object window: the buttons fit inside the window again. Delete is now a
  short button (it still removes the object from every map), and Send now
  matches the other buttons.

What's new in 3.7.0
- Highlights shared across linked CommsUnits: Highlight any station, object,
  aircraft or ship, with an optional note. Yellow rings show on every linked
  map, with who highlighted it and when. Remove highlight clears it
  everywhere. Highlighted items go to the top of the List. Offline stations
  catch up when they reconnect.
- Weather stations window (the Weather button next to List): every weather
  station in one sortable table with temperature color dots, wind, gust,
  humidity, pressure, rain, and when and how it was heard. Search, unit
  switch, and Save as CSV.
- Draw on the map: boxes, circles, ellipses, triangles, lines and corridors
  as APRS area objects, and areas and routes of up to 23 points as APRS
  multiline objects. Area and multiline objects from other stations (such
  as NWS warning polygons) now show as shapes.
- Weather labels on the map are rounded to whole numbers.
- Traffic shows APRS messages heard by linked CommsUnits (or passed from
  APRS-IS by the services host) once, whoever they're addressed to.

What's new in 3.6.1
- History playback: Close (and removing the last item) closes the time bar
  again.

What's new in 3.6.0
- Change any object: Edit and Remove everywhere in an object's window, for
  objects from linked CommsUnits or heard on the air.
  - A linked station's object: the change goes to that station, which sends
    it under its own call (waiting if it's offline).
  - Anything else: this station takes it over and sends it under your call.
  - Remove everywhere sends one last update marked CLEARED, then the kill.
  - A CommsUnit that hears one of its objects taken over nearby stops
    sending it and says so.
  - Changes and removed objects (in My objects) lists who changed what over
    the last 7 days, shared with linked stations, with Restore for the owner,
    the station that made the change and Net Control.
- Services host chip in the top bar of every linked station: who hosts,
  whether it's reachable, an arrow when data goes to it, and the last answer.
- APRS messages across linked stations: a message to a linked station
  reaches it however it was heard, and the ack (and replies) go back the way
  it came: through the linked station's radio, or APRS-IS through the host.
- Map search: Show only matches on the map, and objects in the list.
- History playback: History in any station, object, aircraft or ship window
  plays back its track and changes (7 days kept), at up to 300x, several at
  once, with GPX and CSV export.
- The services host notice no longer covers the Save button in windows.

What's new in 3.5.0
- Linked CommsUnits no longer drop their link every few seconds under busy
  traffic. (Two parts of CommsUnit sending at the same moment could number
  messages out of order, and the other station refused one as a replay.)
  The log now says why a link closed.
- Objects to APRS-IS through the services host: a linked station that can't
  reach APRS-IS itself hands its APRS-IS objects to the services host. They
  go out under the host's club call (Also send as) if it has one, else under
  the station's own call with the passcode saved at that station.
- The TNC restarts on its own after a saved change it needs, never in the
  middle of a packet or during a calibration tone or test.
- Serial terminal (KISS terminal page, or Open terminal in Configuration >
  TNC) for a TNC's own command mode: Esc x3 for a TinyTrak4, DISP, Back to
  KISS, KISS ON/RESTART, INTFACE KISS/RESET, Save to file. A KISS TNC on the
  same port is paused while connected and started again afterward.
- Send now for each object, and Send all now (3 seconds apart).
- The "Dire Wolf's IGate already sends a beacon" message only shows when
  that beacon can really reach APRS-IS. Otherwise CommsUnit offers to move
  it to its own internet beacon.
- The APRS connection card names the TNC that's actually running (KISS TNC
  on COM3, or Dire Wolf) and flags a TNC choice that isn't saved yet.

What's new in 3.4.0
- Also send as: objects under a club or group callsign (for example KC7Z)
  can go to APRS-IS. Under Internet (APRS-IS), enter the call and its
  passcode (Generate passcode works for any amateur call). It gets the same
  license check as yours, and active club licenses count. CommsUnit logs in
  a second time as that call, for objects only.
- First-time setup asks how the radio connects: a USB cable straight to the
  radio (IC-7300 and similar), a sound card interface, or a hardware TNC.
  Only the matching radios or settings are shown.
- Serial KISS TNC:
  - Test button: checks the COM port, that the TNC is in KISS mode (with
    Switch to KISS if it isn't), listens for 30 seconds, and can send one
    test packet.
  - Starts right away when its settings are saved, and at every launch. A
    card says why if the COM port won't open.
- Aircraft sources:
  - Add a source fills in the address from your main receiver and finds
    its 978 aircraft list.
  - A 404 offers the right address.
  - New source type reads dump978-fa's JSON on port 30979, so skyaware978
    isn't needed.
- Configuration:
  - Ships counts as set up once connected. It no longer says "ships off" or
    disappears when you roll it up.
  - The Save at the top saves every section with unsaved changes.
  - The caret only rolls a section up or down; a section being added has its
    own Remove button.
- Your own objects use the same map drawings as everything else, so
  repeaters show as lit towers.
- The map says when Windows animation effects are off (lights and flashing
  symbols stand still), with an Animate anyway switch.

What's new in 3.3.0
- Objects through Net Control: while there's a Net Control, objects made or
  changed at other stations go to it as requests. Net Control chooses per
  station: publish automatically, or need approval. Requests show on its map
  with Approve and Deny (with a note); a denied object goes back with the
  note to change and resend, and a waiting one can be cancelled.
- Net Control chooses how published objects go out (radio, APRS-IS through
  the services host, both, or only on the linked maps) and which station
  sends them on the air (nearest the object, the one that asked, or Net
  Control). Every linked map shows the published version.
- The TNC chip at the top starts and stops the TNC.

What's new in 3.2.0
- Net Control: a button at the top of every page. Become Net Control while
  nobody holds it; Request Net Control when another station does; on Net
  Control it turns into Release Net Control when someone asks. A Backup Net
  Control is chosen automatically and takes over if Net Control can't be
  reached for 2 minutes (then a new backup is chosen). A Net Control that
  comes back after a takeover can request it, but doesn't grab it back.
  Net Control is remembered across restarts.
- Object callsign: Net Control can set the callsign every station's objects
  go out under (for example the club call KC7Z). Each station's object list
  says so. With no Net Control, each station can choose its own.
- Services host (formerly APRS-IS gateway): a station can volunteer (Host
  services here) or Net Control can assign one. The chosen station must pass
  its checks, rechecked every minute: internet, an APRS-IS login, reaching
  every linked CommsUnit, and a location. If a check fails, the automatic
  choice takes over.

What's new in 3.1.0
- APRS-IS gateway: exactly one linked CommsUnit takes in APRS-IS and shares
  it with the rest, chosen automatically (fastest to the internet, then
  fewest hops to the others, then station ID). The chosen station can
  Decline; another takes over, or it's warned if no other has internet.
  APRS-IS on the map says which station it came through.
- Station chat: a new page for typed messages between the operators at
  linked CommsUnits, to everyone or one station, with delivery receipts.
  Kept 7 days and delivered to stations that were away when they link again.
- Settings are saved safely: a crash or power cut while saving can no longer
  wipe them, and a damaged settings file falls back to the last good copy.
- Configuration: every section has the roll-up arrow, including Connections
  and a section you've just added (which goes back behind Add).
- Station: a warning when Dire Wolf is using the Windows default sound
  devices, because no sound card is chosen or the chosen one isn't found.
  Packets would go to the PC speakers instead of the radio.
- The TNC won't start until the radio's sound card is chosen (when you start
  it, at launch, and on automatic restarts). Without one, Dire Wolf would
  transmit into the PC speakers. A card on the Station page says so.

What's new in 3.0.0
- Linked CommsUnits form a mesh. Each one passes along what it gets, so
  stations that aren't linked directly still share one picture (A to B to C).
- One picture, no duplicates: every item carries the station it came from
  and its own ID, and a copy arriving again by another path is dropped.
  Something heard by several stations is one item; its window says
  "Heard by" and lists them.
- What linked stations hear by radio shows as radio traffic on the map (Heard
  on the radio, here and linked), not as APRS-IS.
- Catch-up: each station keeps the last 2 hours (status for 24 hours), even
  across restarts. When a link comes back or a new station joins, it's sent
  everything recent and keeps only what it hadn't got.
- Linked stations table (Configuration, Connections): every CommsUnit in the
  mesh, how it's reached and in how many hops, when it was last heard from,
  its internet and how quickly it reaches it, and what it's running.
- Linking changed: all linked stations need 3.0 or newer. An older station is
  refused, with the reason on its card.
- A link that never comes up now shows why on its card.

What's new in 2.7.3 (includes 2.7.2)
- Map: one APRS switch shows or hides everything from APRS at once:
  stations, gateways, digipeaters, weather stations, objects and tracks.
  The separate APRS objects switch is gone.
- Map switches only show or hide. Aircraft and ships keep being collected
  while hidden, so turning them back on shows everything at once. To stop
  collecting, choose Off for them in Configuration. If a map switch had
  turned collection off before, collection comes back on and the map stays
  as it was.
- The map's Hide controls button works on the first click, even when the
  map is taller than the window.
- The map's choices apply right after a restart.

What's new in 2.7.1
- The APRS objects switch also hides your own objects and grouped repeater
  towers. Opening a hidden object from another page (Map it) focuses it,
  so just that one shows.

What's new in 2.7.0
- Map: an APRS objects switch shows or hides every object and item at once
  (yours and everyone else's). A focused object still shows.
- Internet connections come in two kinds in Add a connection:
  Internet, receive only (no license needed) shows APRS traffic around you
  and never sends; Internet, send and receive (amateur license) also sends.
  The old "collect APRS-IS in the background" setting is replaced by the
  receive-only connection, so Connections shows everything that's connected.
- With nothing set up, Connections shows only Add a connection. The APRS
  radio sections appear once you add an APRS radio.
- Generate passcode appears only for a callsign that looks amateur
  (prefix, digit, suffix). N0CALL, NOCALL and other non-calls get none.
- License check before sending to APRS-IS: US callsigns are looked up in
  FCC license data (callook.info) and must be active. Other countries get
  the format check. If the check fails, CommsUnit receives only. If the
  lookup can't be reached, a call that passed in the last 30 days keeps
  working.

What's new in 2.6.0
- Configuration shows only what you use. Sections you've set up roll up to
  one line each (click the title to open); sections you haven't set up wait
  behind Add at the top of each group.
- Connections: Add a connection is a list (APRS radio, packet data radio,
  Internet (APRS-IS), another CommsUnit). A new APRS radio first asks sound
  card (Dire Wolf) or serial KISS TNC, then shows only what that needs.
- Internet (APRS-IS) moved under Connections, with its own card. Answering
  queries moved to APRS. The Internet group is gone.
- Weather station windows: large, plain readings for temperature, humidity,
  wind (arrow, speed, gusts), pressure and rain, and how long ago it reported.
- Stacked markers: hover over a spot where stations or objects overlap to
  get a list, and pick the one you want.
