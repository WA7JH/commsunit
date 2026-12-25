# Supported hardware

The radios and interfaces CommsUnit knows by name (3.39 and later). Pick them under **Configuration › Connections › Add a connection**, or **Change** on the APRS card. CommsUnit then shows only the ways that radio can connect, finds its sound card and ports in Windows, and shows what to set on the radio.

Anything not listed still works through **Other radio**, **Other handheld** or **Other mobile**, and **Change by hand**.

**Tested** means tried with CommsUnit on a real radio. The rest follow the manufacturer's documentation and haven't been tried with CommsUnit yet. If you try one, a note to WA7JH about how it went helps everyone.

## Radios

| Radio | How it connects | CommsUnit can tune it | Tested |
| --- | --- | --- | --- |
| AnyTone AT-D578UV (Plus, Pro, III) | Digirig with the D578 CAT cable (recommended), Digirig, SignaLink, Mobilinkd TNC4, serial PTT cable | Yes, with the Digirig CAT cable (side A, VFO, analog FM) | Yes: tuning and push to talk |
| AnyTone AT-D878UV | Digirig (recommended), Mobilinkd TNC4, SignaLink. Set the volume to **only 1 bar** and turn the **squelch off** | No | Yes: packet with a Digirig, and with a Mobilinkd TNC4 over USB, send and receive |
| Baofeng UV-5R (pick **Other handheld**) | Digirig, Mobilinkd TNC4, SignaLink | No | Yes: with a Digirig, send and receive |
| Kenwood TH-D75 | Built-in TNC over USB or Bluetooth (KISS), Digirig, Mobilinkd | Yes, over its other link (USB or Bluetooth) | Yes: KISS over USB (send and receive) and tuning over Bluetooth. Tuning over USB needs 3.46.2 |
| Kenwood TH-D74 | As the TH-D75 | Yes | No |
| BTECH UV-PRO | Built-in TNC over Bluetooth (KISS) | Not yet | Yes: KISS over Bluetooth, send and receive |
| VGC VR-N76, VR-N7500 | Built-in TNC over Bluetooth (KISS) | Not yet | No |
| Kenwood TM-V71 / TM-D710 | DATA jack: Digirig, SignaLink, Mobilinkd | No | No |
| Yaesu FTM-400 / FTM-500 / FTM-300 / FTM-6000 | DATA jack: Digirig, SignaLink, Mobilinkd | No | No |
| Icom IC-7300 | The radio's own USB port (recommended), Digirig, SignaLink | Yes, over CI-V on the same USB cable | Yes: over its USB port, tuning, push to talk, and Winlink by VARA HF (send and receive) |
| Icom IC-7300MK2, IC-705, IC-7100, IC-7610, IC-9700 | The radio's own USB port (recommended), Digirig, SignaLink | Yes, over CI-V on the same USB cable | No |
| Yaesu FT-991 / FT-991A | The radio's own USB port, Digirig, SignaLink, SCU-17 (APRS) | Yes, on the Enhanced COM port | No |
| Yaesu FTDX10 / FTDX101 / FT-710 | The radio's own USB port, Digirig, SignaLink, SCU-17 (APRS) | Yes | No |
| Yaesu FT-891 | Digirig with the FT-891 cable (CAT), Digirig, SignaLink | Yes, with the CAT cable | No |
| Kenwood TS-590S / TS-590SG, TS-890S / TS-990S | The radio's own USB port, Digirig, SignaLink | Yes | No |
| Elecraft K3 / KX3 / KX2 | Digirig, SignaLink | No | No |

A radio CommsUnit can tune can be shared: one connection can carry Winlink and Packet (or APRS, with Winlink borrowing it), and CommsUnit tunes it to the gateway and back.

## Interfaces

| Interface | Used for | Push to talk | Found automatically by |
| --- | --- | --- | --- |
| Digirig Mobile | Any connection | RTS on its COM port, or CAT with a CAT cable | Its CP210x COM port paired with its own sound card (they're in the same box) |
| SignaLink USB | Any connection | The SignaLink keys on sound | Its USB Audio CODEC sound card |
| A radio's own USB port | Any connection | CAT (CommsUnit also tunes) | The radio's sound card paired with its COM port |
| Mobilinkd TNC4 (tested over USB; Bluetooth not yet) | Winlink or Packet by packet, APRS | The TNC4 | Its Bluetooth name, or its USB port |
| A radio's built-in TNC | Winlink or Packet by packet, APRS | The radio | The radio's Bluetooth name, or its USB port |
| Other KISS TNC (TinyTrak, Kantronics, TNC-Pi…) | Winlink or Packet by packet, APRS | The TNC | Picked by hand |
| AIOC, Masters Communications DRA, CM108 adapters | APRS only (Dire Wolf keys them) | The adapter's GPIO pin | Their sound card |
| Yaesu SCU-17 | Any connection | RTS on its Standard COM port | Its sound card and Standard port |
| Any sound card with a serial PTT cable, or VOX | Any connection | RTS or DTR, or the radio's VOX | Picked by hand |

## Drone receiver

| Receiver | Hears | Tested |
| --- | --- | --- |
| ESP32-S3 board with [CommsUnit's Remote ID program](../firmware/remoteid-esp32s3/README.md) | Drones' Remote ID over Wi-Fi (channel 6) and Bluetooth 4 and 5 | No |

## Notes

- **AnyTone AT-D578 with a Digirig:** set **Speaker Mode** to **Mic Spk**, **Ana Sq Level** to **An SQ OFF** and **Hand Type** to **Uart-Det**, all under **Menu › Settings › Radio Set**. If there's no receive sound, check that **Mic Spk Set** is on channel A.
- **Icom radios** go to USB-D or FM-D by themselves for a Winlink session, and back after (3.46.3, not yet tried on a real radio).
- **Winlink and Packet over a TNC** go by packet only, not VARA: VARA needs the sound card itself.
- **Two of the same interface** (two Digirigs, say) are told apart because CommsUnit pairs each COM port with the sound card in the same box. Check the names it found on the Find it step.
- **Bluetooth radios** have to be paired in Windows first (**Settings › Bluetooth & devices › Add device**). CommsUnit uses the outgoing port and leaves out incoming ports and old pairings.
