# AnyTone AT-D578: frequency control over the mic-jack UART

AnyTone publishes no CAT specification. These notes are reverse-engineered. "Confirmed" means seen on WA7JH's AT-D578 through a Digirig Mobile on 2026-12-14.

## Connection

- Digirig Mobile in its logic-levels configuration, with the short AT-D578 cable "with CAT".
- Radio **Hand Type** at **Uart-Det**. Mic-jack pin 1 is shared by serial data and hardware PTT, so RTS keying doesn't work with this cable.
- **Speaker Mode** at **Mic Spk** and **Ana Sq Level** at **An SQ OFF** (both in **Menu › Settings › Radio Set**), so receive sound reaches the Digirig without a squelch cutting off the start of packets.
- 115200 baud, 8N1, no handshake. Keep RTS and DTR off.

## Two protocols on the same pins

| | Hand mic | BT-01 "COM mode" |
| --- | --- | --- |
| Framing | raw 8-byte commands | `+ADATA:00,nnn\r\n` + nnn bytes + `\r\n` |
| Push to talk | `41 01 00 00 00 00 00 06` on, `41 00 ...` off | not used by CommsUnit |
| Frequency | none | read and set |
| Front panel | works | locked until COM mode ends |
| Heartbeat | `06` each second, also while transmitting (since 3.47.1) | `61` each second |

CommsUnit keys the radio with the hand-mic protocol and enters COM mode only to tune.

## COM mode payloads

| Step | Send | Reply |
| --- | --- | --- |
| Wake | `61`, three times, 500 ms apart | none |
| Enter | `01` + `D578UV COM MODE` | `03 01 00 00` |
| Read side A / B | `04 2C 07 00 00 00` / `04 2D 07 00 00 00` | `04 2C` / `04 2D` + channel record |
| Select side A / B | `5A 02 00 00 00` / `5A 01 00 00 00` | `03 5A 00 00 5D` |
| Set frequency | `2F 03 00`, 4 bytes of frequency, `15 50 00 00`, nine `00`, `CF 09 00` | `03 2F 00 00 32` |
| Leave | empty payload | none |

Confirmed: wake, enter, reading both sides, and setting side A. Selecting and setting side B come from the Hamlib driver and are untested here.

## Channel record

| Byte | Meaning |
| --- | --- |
| 0-3 | Receive frequency, BCD, 10 Hz units (`14 65 20 00` = 146.520 MHz) |
| 4-7 | Transmit offset, same format |
| 8, bits 0-1 | 0 analog, 1 digital, 2 and 3 mixed |
| 8, bits 2-3 | Power: low, mid, high, turbo |
| 8, bit 4 | 1 = 25 kHz, 0 = 12.5 kHz |
| 8, bits 6-7 | 0 simplex, 1 plus, 2 minus |
| 9, bits 0-1 / 2-3 | Receive / transmit tone: none, CTCSS, DCS |

## Things to know

- **The acknowledgement proves nothing.** With side A in channel mode the radio acknowledges the set and stays where it was. Always read the frequency back.
- **Only the frequency changes.** The set command looks like a channel record, but power (turbo) and width (25 kHz) were unchanged afterwards. The commands for power, width, shift and tone are unknown.
- **Use the length in the header.** Reply sizes vary (118 and 121 bytes have been captured for the two sides).
- **The last byte of most replies is a checksum:** the sum of the bytes before it. It isn't a reliable sign of which side is active.

## Command-line tool

`tools/d578_control.py` (Python with pyserial) reads and sets either side and never sends a transmit command. Close CommsUnit first, since only one program can use the COM port.

```
py tools\d578_control.py --port COM7 read
py tools\d578_control.py --port COM7 set a 146.520
```

## Sources

Hamlib `rigs/anytone` (Michael Black, W9MDB); jrobertfisher's [AT-D578UV-software-mic](https://github.com/jrobertfisher/AT-D578UV-software-mic) captures; the AnyTone channel layout in [qdmr](https://github.com/hmatuschek/qdmr).
