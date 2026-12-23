# Remote ID receiver for the ESP32-S3

Turns an ESP32-S3 board into a USB receiver for the Remote ID that drones broadcast, over Wi-Fi (channel 6) and Bluetooth 4 and 5. It only listens. CommsUnit does the decoding.

**You need** a board with the ESP32-S3's own USB port, usually marked **USB** (not UART or COM).

**Load it** from CommsUnit 3.55.0 or newer: plug the board in, then press **Load the program onto a board** under **Configuration > Connections > Drones (Remote ID)**.

**Or load it by hand**

1. Download `remoteid-esp32s3.bin` from the [latest CommsUnit release](https://github.com/WA7JH/commsunit/releases/latest).
2. Plug the board in by its **USB** port and find its COM port in Device Manager.
3. With [Python](https://www.python.org/downloads/) installed, run these, with your own COM port:

   ```
   py -m pip install esptool
   py -m esptool --chip esp32s3 --port COM5 write_flash 0x0 remoteid-esp32s3.bin
   ```

   If it can't connect, hold **BOOT**, press and release **RESET**, let go of **BOOT**, and try again.
4. Press **RESET**. In CommsUnit, open **Configuration > Connections > Drones (Remote ID)**, choose **Use a receiver plugged into this computer**, then the board's COM port. The number can change after loading.

**Build it yourself** with ESP-IDF 5.4.1: `idf.py build` in this folder.
