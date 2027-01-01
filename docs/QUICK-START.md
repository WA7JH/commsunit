<img src="images/logo.png" alt="CommsUnit logo" width="96">

# CommsUnit quick start guides

*CommsUnit 3.26 · Imagined by WA7JH · Built by Claude*

**[Download these guides as a PDF](CommsUnit-Quick-Start-Guides.pdf)** to print or share.

Five short guides. The **[CommsUnit user guide](USER-GUIDE.md)** covers everything in detail.

1. [Set up your station](#1-set-up-your-station)
2. [Link your stations](#2-link-your-stations)
3. [Run the Control Station](#3-run-the-control-station)
4. [Send Winlink email](#4-send-winlink-email)
5. [EOC staff: a one-page guide](#5-eoc-staff-a-one-page-guide)

---

## 1. Set up your station

From download to your first packets on the map in about 15 minutes.

### What you need

- A Windows 10 or 11 computer. CommsUnit uses the .NET Framework and Microsoft Edge that come with Windows.
- **Dire Wolf for Windows**, from the [Dire Wolf releases](https://github.com/wb2osz/direwolf/releases). CommsUnit runs it for you.
- **To work APRS by radio:** a radio with a built-in USB sound card (IC-7300, IC-705, FT-991A and similar), a sound card interface (Digirig, SignaLink, AIOC, CM108), or a hardware TNC (TinyTrak4, Mobilinkd).
- **No radio yet?** CommsUnit still shows APRS traffic from the internet, plus aircraft and ships if you have a feed. No license needed for that.

### Install

1. Unzip **Dire Wolf** into a folder you can write to, such as `C:\Radio\direwolf`. Avoid Program Files.
2. Download the latest **CommsUnit** zip from [Releases](https://github.com/WA7JH/commsunit/releases) and unzip it next to `direwolf.exe`.
3. Double-click **CommsUnit.exe**. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**.

### Run first-time setup

The setup guide opens by itself the first time:

1. **What the station is for:** APRS, Winlink, a map display, an emergency net, or a mix. The steps after this are only the ones you need.
2. **Your callsign**, with an SSID if you like (`WA7JH-10`).
3. **How your radio connects:** USB cable to the radio, sound card interface, or hardware TNC. Pick your radio or TNC from the list; CommsUnit fills in the sound card and push to talk.
4. **Your location:** an address, a grid square or coordinates.
5. **Receive test:** listen on 144.390 MHz (North America). Packets should appear within a few minutes.
6. **Transmit test:** CommsUnit keys the radio briefly. Check it transmits and unkeys.

![The first-time setup guide, step 1: what the station is for](images/setup-wizard.jpg)

Run it again any time from **Configuration > This computer > First-time setup**.

### Check that it works

| Look at | You should see |
| --- | --- |
| Top bar | **TNC running**, green |
| Station page | The receive meter moving, packets scrolling under **Traffic** |
| Map page | Stations you hear, with their APRS symbols |

- **Nothing decodes?** **Find my sound card** in Configuration, then set the audio level so the meter sits in the green.
- **Radio won't key?** **Test transmit** on the Station page. With a CAT-only cable, set push to talk to **Radio CAT command**.

![A working station: APRS, aircraft and ships over Puget Sound](map.png)

### Add the internet (optional)

**Configuration > Radios and feeds > Add a connection:**

- **Internet, receive only:** APRS traffic around you on the map. No passcode needed.
- **Internet, send and receive:** also sends your position, objects and messages. **Generate from my callsign** works out the APRS-IS passcode for your licensed call.

Without internet, CommsUnit keeps working by radio and uses the maps it has saved.

### Name your connections

In **Configuration > Radios and feeds**, click **Rename** on the APRS card and give it a name you'll recognize, like `Shack 2m`. Every radio you add gets its own name too, and that's how CommsUnit shows it everywhere.

### Next steps

| To do this | Go to |
| --- | --- |
| Send an APRS message or use WLNK-1, SMS, WXBOT | **Messages** |
| Put a shelter or road closure on the map | **Map > Add object** |
| See aircraft or ships | **Configuration > Radios and feeds > Add a connection** (Aircraft, Ships or SDR receiver) |
| Fill in and send ICS forms and Winlink's forms | **Forms** |
| Link with other CommsUnits | [Link your stations](#2-link-your-stations) |
| Show the map on a TV, Roku or screen saver | **Configuration > This computer > Share the map** |
| Run unattended as a Windows service | **Configuration > This computer > Windows service** |

Updates install themselves: when one is ready an amber **Update** chip appears at the top. Your settings live in `%LOCALAPPDATA%\CommsUnit`, and **Configuration > This computer > Backup and restore** saves them.

---

## 2. Link your stations

Linked CommsUnits share one map, one chat, ICS forms and messages, over a LAN, AREDN, HamWAN, a VPN or the internet. Each station only needs a link to one other: everything is passed along the mesh.

### Pair two stations

1. On both computers: **Configuration > Other CommsUnits**, tick **Let this station link with other CommsUnits**, give it a name (`Kitsap EOC`, `Shelter 2`), and **Save**. Allow CommsUnit through the Windows firewall if asked (port 7373, and UDP 7374 for finding stations nearby).
2. Stations on the same network show up with a **Pair** button. A station farther away is added by address and port, with its kind of network.
3. Click **Pair**. The other station shows a 6-digit code: type it on the station that asked.
4. Check that both show the same **security code**. If they don't, unpair and pair again.

![Kitsap EOC paired with Shelter 2 over an amateur data network](images/linked-stations.jpg)

Paired stations reconnect by themselves whenever both are running.

### What you get

| Shared | What it means |
| --- | --- |
| Map picture | Everything any station hears by radio, plus its aircraft, ships and weather, on every map. A station heard by several shows once. |
| CommsUnit chat | Typed messages between operators, to everyone or one station, with delivery shown |
| ICS forms | Forms sent to linked stations, with delivery and read receipts |
| Internet through the host | A station without internet gets APRS-IS, map tiles, radar and warnings from the services host |

Choose what each link shares, and in which direction, on its card.

### The top bar while linked

![The top bar at Shelter 2: connected to the Kitsap EOC host](images/topbar-linked.jpg)

- **Connected to: Kitsap EOC** is the services host: the one station that takes in APRS-IS and internet data for the rest. Green is good, amber means a problem, red means it can't be reached. It is chosen automatically.
- **Become the Control Station** takes charge of the net. See [Run the Control Station](#3-run-the-control-station).
- **Sign off** is for leaving the network. The others show when you signed off instead of a warning, and **Rejoin** catches you up on up to 7 days of forms, chat and changes.

### Good to know

- Every message on a link is signed. **Encrypt this connection** is off by default on amateur networks (Part 97) and on for VPN and internet links.
- Both stations need CommsUnit 3.0 or newer.
- After an outage, stations catch each other up on the last 2 hours of the map and 7 days of chat and forms.

---

## 3. Run the Control Station

The Control Station is the one linked station in charge: it approves objects, holds the shared Winlink mailbox, and reviews what other stations send. Everything also works with no Control Station.

### Take Control Station

The button at the top of every page shows where it stands:

| Button | Means |
| --- | --- |
| **Become the Control Station** | Nobody holds it. Click to take it. |
| **Request Control Station** | Another station holds it. Click to ask for it. |
| **★ Control Station** | You hold it. |
| **Release Control Station** | Someone asked. Release hands it over; **Keep it** says no. |

![The top bar at the Control Station](images/topbar-net-control.jpg)

A **Backup Control Station** is chosen automatically. If the Control Station can't be reached for 2 minutes, the backup takes over and every station is told.

### Your jobs at the Control Station

1. **Objects.** A shelter or road closure made at another station comes to you as a request: a pulsing marker on your map. Open it, then **Approve** or **Deny** with a note. In **Linked stations > Control Station**, set a trusted station to **publish automatically**.
2. **Object callsign.** Set the call every station's objects go out under, such as the club call.
3. **Winlink.** Your mailbox is everyone's. Messages from linked stations wait under **Winlink > Waiting for review**: **Approve and send**, or **Decline** with a note that goes back.
4. **Stuck replies.** If a station claimed a Winlink message and walked away, **Release claim** frees it. Claims also end by themselves after 10 quiet minutes.

![A message from Shelter 2 waiting for the Control Station's review](images/winlink-review.jpg)

### Hand it over

- When someone requests it, click **Release Control Station**.
- Leaving the network? **Sign off** passes the Control Station to the backup.
- The Control Station is remembered across a restart. A Control Station that comes back after a takeover doesn't grab it back; it can request it.
- An **unattended station** (Configuration > This computer > Windows service) hands the Control Station over by itself when another station asks.

---

## 4. Send Winlink email

**Winlink**, in the side menu, is a Winlink mailbox. Pat, the free Winlink client by LA5NTA, runs the sessions; CommsUnit downloads it, sets it up and runs it. It works over the internet and by radio: packet, VARA FM and VARA HF.

### Set it up once

1. Open **Configuration > APRS and Winlink** (or **Settings** on the Winlink page).
2. **Winlink account:** your callsign with no SSID, such as `WA7JH`.
3. **Password:** type it and **Save password**. It is encrypted on this computer and never shown, shared or backed up.
4. **Tactical addresses:** your group's, such as `KARS-EOC`. Mail to them is fetched too.
5. **Download Pat.** Then **Save**.
6. On the **Winlink** page: **Send as**, and **Connect every** (15 minutes is a good start).

![Configuration > APRS and Winlink](images/winlink-settings.jpg)

### Send and receive

1. **New message.** Address it to callsigns, tactical addresses or email addresses, separated by commas.
2. **Put in outbox.** It goes out within a minute, or click **Send/receive** to run a session now.
3. New mail lands in the **Inbox**, unread in gold. **Reply**, **Reply all** and **Forward** are on each message, and replies show under the message they answer.

### Send and receive by radio

1. Set up the radio in **Configuration > Radios and feeds > Add a connection > Winlink or Packet**. Pick Winlink, then your radio and how it connects. CommsUnit finds its sound card and ports, and **Test** checks it hears and transmits. Tick packet, VARA FM or VARA HF at the end.
2. On the Winlink page, choose it under **Send/receive by**, then click **Choose gateway**. The nearest gateways for that mode are listed with their dial frequency and how your last session went.
3. Tune the radio to the gateway's frequency and click **Connect**. Pat sends your outbox and fetches your mail.

Packet needs APRS running. CommsUnit keys the radio for VARA, as it does for its own sessions.

### Let CommsUnit pick the way

On the Winlink page, **Send/receive by** is **Automatic** to start with: the internet first, then a post office, then VHF/UHF, then HF, trying the next way if one fails. Star a gateway under **Choose gateway** (only where automatic control is allowed for your license and band) and CommsUnit will use it by itself. Otherwise it asks before any radio session. The Winlink page shows where waiting mail will go.

### When the internet is down

Before an event, add your group's **Message Pickup Stations** in Configuration > APRS and Winlink (HF gateways that hold your mail by radio when the internet is gone). Offline, Automatic tries them radio-only; by hand, tick **Radio-only** in the gateway list. To reach another station directly, type its callsign and **Connect** (peer-to-peer). On any ICS form, **Send by Winlink** sends it as a message with the form attached.

Only one radio? In Configuration > Radios and feeds, on the APRS card, tick **Winlink packet too** or **Winlink VARA FM too**. On a KISS or Bluetooth TNC (UV-PRO, Mobilinkd, TH-D74/D75), **Winlink packet too** works with the radio tuned by hand: CommsUnit tells you when and where. CommsUnit pauses APRS for the session, tunes the radio to the gateway and back, then turns APRS on again.

### When a Control Station is running

Every linked CommsUnit shares the Control Station's mailbox:

- A green chip shows who else has a message open.
- **Reply** claims the message. An **Owner** chip shows on every station, and Reply is locked for the others until you send, cancel, or go 10 minutes without typing.
- Messages you write go to the Control Station's **Waiting for review**, then out under its callsign or tactical address.

![The Control Station's shared Inbox: Shelter 2 owns the reply and the County EOC is reading](images/winlink-inbox.jpg)

### WLNK-1 from APRS

No internet or Pat? Open the **WLNK-1** conversation in **Messages**. The buttons (List my mail, Read, Reply, New email) send the commands for you, and CommsUnit answers the login challenge with your saved password.

![WLNK-1 in Messages, with the login answered automatically](images/wlnk1-messages.jpg)

---

## 5. EOC staff: a one-page guide

You don't need a license to use CommsUnit at the EOC. A licensed operator at the Control Station checks and sends everything that goes out by radio or Winlink, under their call.

### What you can do

| To do this | Go to |
| --- | --- |
| See shelters, road closures, aircraft and ships | **Map** |
| Read incoming Winlink email | **Winlink > Inbox** |
| Write a Winlink message | **Winlink > New message** |
| Fill in an ICS 213 or other form | **Forms > New form** |
| Talk to the radio operators | **CommsUnit chat** |

### Send a Winlink message

1. **Winlink > New message.**
2. **To:** an email address or a callsign. **Subject**, then the message.
3. **Send to the Control Station.** It waits under **Waiting for review** until the operator approves it. If it's declined, it comes back with a note saying why.

![Writing a message at Shelter 2: it goes to the Control Station for review](images/winlink-compose.jpg)

### Answer a message without stepping on anyone

- A green chip with a name means someone else is reading it.
- An **Owner** chip means someone is already replying, and **Reply** is greyed out for you. Wait for their reply to show under the message.
- Click **Reply** and the message is yours until you send or cancel. Cancel if you walk away, so someone else can answer.

### Ask the operator

Not sure who something should go to, or whether it's urgent? Use **CommsUnit chat** and send to the Control Station.
