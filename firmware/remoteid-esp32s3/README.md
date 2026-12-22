# Remote ID receiver for the ESP32-S3

Turns an ESP32-S3 board into a USB receiver for the Remote ID that drones broadcast, over Wi-Fi (channel 6) and Bluetooth 4 and 5. It only listens. CommsUnit does the decoding.

**You need** a board with the ESP32-S3's own USB port, usually marked **USB** (not UART or COM).

**Load it**

1. Download `remoteid-esp32s3.bin` from the [latest CommsUnit release](https://github.com/WA7JH/commsunit/releases/latest).
2. Plug the board in by its **USB** port and find its COM port in Device Manager.
3. With [Python](https://www.python.org/downloads/) installed, run these, with your own COM port:

   ```
   py -m pip install esptool
   py -m esptool --chip esp32s3 --port COM5 write_flash 0x0 remoteid-esp32s3.bin
   ```

   If it can't connect, hold **BOOT**, press and release **RESET**, let go of **BOOT**, and try again.
4. Press **RESET**. In CommsUnit, choose the board's COM port under **Configuration > Connections > Drones (Remote ID)**. The number can change after loading.

**Build it yourself** with ESP-IDF 5.4.1: `idf.py build` in this folder.
