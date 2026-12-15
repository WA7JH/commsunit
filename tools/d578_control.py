#!/usr/bin/env python3
"""
d578_control.py - read and set frequency on an AnyTone AT-D578UV over the
mic-jack UART (Digirig Mobile + "CAT" cable), by emulating the BT-01 mic.

Setup (Windows):
    py -m pip install pyserial
    py d578_control.py --list
    py d578_control.py --port COM5 read a
    py d578_control.py --port COM5 set a 146.520
    py d578_control.py --port COM5              (interactive)

This script never sends a transmit (PTT) command. The radio's front panel is
locked while it is connected and is released on exit.

Unofficial, reverse-engineered protocol. Sources:
  Hamlib rigs/anytone (W9MDB), jrobertfisher/AT-D578UV-software-mic captures,
  and the AnyTone channel layout documented by qdmr.
"""
import argparse
import sys
import threading
import time

try:
    import serial
    from serial.tools import list_ports
except ImportError:
    sys.exit("pyserial is missing. Run:  py -m pip install pyserial")

HEADER = b"+ADATA:00,"
BANDS = ((108_000_000, 174_000_000), (220_000_000, 225_000_000),
         (400_000_000, 480_000_000))


class RadioError(Exception):
    pass


def frame(payload):
    return HEADER + b"%03d\r\n" % len(payload) + payload + b"\r\n"


def bcd_to_hz(raw):
    text = raw.hex()
    if not text.isdigit():
        raise RadioError(f"Reply did not contain a valid frequency ({text})")
    return int(text) * 10


def parse_mhz(text):
    try:
        hz = round(float(text) * 1_000_000)
    except (ValueError, OverflowError):
        raise RadioError(f"'{text}' is not a frequency. Use MHz, e.g. 146.520")
    if not any(lo <= hz <= hi for lo, hi in BANDS):
        raise RadioError(f"{text} MHz is outside 108-174, 220-225 and 400-480")
    if hz % 10:
        raise RadioError("The radio's resolution is 10 Hz")
    return hz


def decode_channel(rec):
    """Decode the start of an AnyTone channel record."""
    if len(rec) < 10:
        raise RadioError("Channel reply was too short")
    flags, signal = rec[8], rec[9]
    names = ("none", "CTCSS", "DCS", "?")
    return {
        "hz": bcd_to_hz(rec[0:4]),
        "offset_hz": bcd_to_hz(rec[4:8]),
        "mode": ("FM", "DMR", "FM+DMR rx", "DMR+FM rx")[flags & 3],
        "power": ("Low", "Mid", "High", "Turbo")[(flags >> 2) & 3],
        "width": "25 kHz" if flags & 0x10 else "12.5 kHz",
        "shift": ("simplex", "+", "-", "?")[(flags >> 6) & 3],
        "rx_tone": names[signal & 3],
        "tx_tone": names[(signal >> 2) & 3],
    }


def describe(vfo, ch):
    shift = ch["shift"]
    if shift in "+-":
        shift = f"shift {shift}{ch['offset_hz'] / 1e6:.3f} MHz"
    return (f"VFO {vfo.upper()}: {ch['hz'] / 1e6:.5f} MHz  {ch['mode']}  "
            f"{ch['width']}  power {ch['power']}  {shift}  "
            f"tone tx {ch['tx_tone']} / rx {ch['rx_tone']}")


class D578:
    def __init__(self, port, debug=False):
        self.debug = debug
        self.buf = b""
        self.lock = threading.Lock()
        self.stop = threading.Event()
        self.thread = None
        self.ser = serial.Serial()
        self.ser.port = port
        self.ser.baudrate = 115200
        self.ser.timeout = 0.05
        self.ser.write_timeout = 1
        # Digirig uses RTS for hardware PTT, so never assert it.
        self.ser.rts = False
        self.ser.dtr = False

    def __enter__(self):
        self.ser.open()
        try:
            self._connect()
        except BaseException:
            self.close()
            raise
        return self

    def __exit__(self, *exc):
        self.close()

    def _connect(self):
        for _ in range(3):
            self._send(b"a")
            time.sleep(0.5)
        for _ in range(3):
            self._send(b"\x01D578UV COM MODE")
            if self._wait(b"\x03\x01", 1.0):
                break
        else:
            raise RadioError(
                "The radio did not answer. Check: correct COM port, Hand Type "
                "= Uart-Det, Digirig set for logic levels, CAT cable plugged "
                "into both Digirig jacks, no other program using the port.")
        self.thread = threading.Thread(target=self._keepalive, daemon=True)
        self.thread.start()

    def close(self):
        self.stop.set()
        if self.thread:
            self.thread.join(3)
        if self.ser.is_open:
            try:
                self._send(b"")          # leave COM mode, unlock the panel
                self.ser.flush()
                time.sleep(0.2)
            except serial.SerialException:
                pass
            self.ser.close()

    def _keepalive(self):
        while not self.stop.wait(1.0):
            try:
                with self.lock:
                    self._send(b"a")
            except serial.SerialException:
                return

    def _send(self, payload):
        data = frame(payload)
        if self.debug:
            print("  TX", data.hex(" "))
        self.ser.write(data)

    def _next_frame(self):
        """Pull one complete length-prefixed frame out of the buffer."""
        start = self.buf.find(HEADER)
        if start < 0:
            self.buf = self.buf[-(len(HEADER) - 1):]
            return None
        self.buf = self.buf[start:]
        if len(self.buf) < 15:
            return None
        digits = self.buf[10:13]
        if not digits.isdigit() or self.buf[13:15] != b"\r\n":
            self.buf = self.buf[1:]
            return self._next_frame()
        end = 15 + int(digits) + 2
        if len(self.buf) < end:
            return None
        payload, self.buf = self.buf[15:end - 2], self.buf[end:]
        if self.debug:
            print("  RX", payload.hex(" "))
        return payload

    def _wait(self, prefix, timeout):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            self.buf += self.ser.read(self.ser.in_waiting or 1)
            while (payload := self._next_frame()) is not None:
                if payload.startswith(prefix):
                    return payload
        return None

    def read(self, vfo):
        key = bytes((0x04, 0x2C if vfo == "a" else 0x2D))
        with self.lock:
            for _ in range(3):
                self.ser.reset_input_buffer()
                self.buf = b""
                self._send(key + b"\x07\0\0\0")
                reply = self._wait(key, 1.0)
                if reply:
                    return decode_channel(reply[2:])
        raise RadioError(f"No frequency reply for VFO {vfo.upper()}")

    def set(self, vfo, hz):
        bcd = bytes.fromhex(f"{hz // 10:08d}")
        with self.lock:
            self._send(bytes((0x5A, 0x02 if vfo == "a" else 0x01, 0, 0, 0)))
            self._wait(b"", 0.5)
            self._send(b"\x2F\x03\x00" + bcd + b"\x15\x50\0\0" + bytes(9)
                       + b"\xCF\x09\x00")
            self._wait(b"", 0.5)
        time.sleep(0.2)
        result = self.read(vfo)          # the radio's word, not our hope
        if result["hz"] != hz:
            raise RadioError(
                f"Not changed: asked for {hz / 1e6:.5f}, radio reports "
                f"{result['hz'] / 1e6:.5f} MHz. Is this side in VFO mode?")
        return result


def find_port():
    """Digirig Mobile uses a Silicon Labs CP210x USB serial chip."""
    found = [p.device for p in list_ports.comports() if p.vid == 0x10C4]
    if len(found) == 1:
        return found[0]
    raise RadioError("Could not pick a port automatically. Run with --list, "
                     "then use --port COMx")


def run(radio, words):
    cmd = words[0].lower()
    if cmd == "read" and len(words) <= 2:
        for vfo in (words[1].lower() if len(words) == 2 else "ab"):
            if vfo not in "ab":
                raise RadioError("VFO must be a or b")
            print(describe(vfo, radio.read(vfo)))
    elif cmd == "set" and len(words) == 3 and words[1].lower() in ("a", "b"):
        vfo = words[1].lower()
        print(describe(vfo, radio.set(vfo, parse_mhz(words[2]))))
    else:
        raise RadioError("Commands: read [a|b]   set a|b MHz   quit")


def main():
    ap = argparse.ArgumentParser(description="AnyTone D578 frequency control")
    ap.add_argument("--port", help="e.g. COM5 (default: find the Digirig)")
    ap.add_argument("--list", action="store_true", help="list serial ports")
    ap.add_argument("--debug", action="store_true", help="show raw bytes")
    ap.add_argument("command", nargs="*", help="read [a|b] | set a|b MHz")
    args = ap.parse_args()

    if args.list:
        for p in list_ports.comports():
            print(p.device, "-", p.description)
        return 0
    try:
        if args.command and args.command[0].lower() == "set" \
                and len(args.command) == 3:
            parse_mhz(args.command[2])   # catch typos before connecting
        port = args.port or find_port()
        print(f"Connecting on {port}...")
        with D578(port, args.debug) as radio:
            if args.command:
                run(radio, args.command)
                return 0
            print("Connected. Commands: read [a|b]   set a|b MHz   quit")
            while True:
                words = input("d578> ").split()
                if not words:
                    continue
                if words[0].lower() in ("quit", "exit", "q"):
                    return 0
                try:
                    run(radio, words)
                except RadioError as err:
                    print(err)
    except (KeyboardInterrupt, EOFError):
        print()
        return 0
    except (RadioError, serial.SerialException) as err:
        print(f"Error: {err}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
