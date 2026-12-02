# FEZPortalVideoBench

Measures how fast the FEZ Portal can receive JPEG frames over Wi-Fi, decode them and show them.
It's the first step toward a video player that gets its frames from a PC or Raspberry Pi
(`yt-dlp` + `ffmpeg` there, plain JPEGs to the Portal).

## Running it

1. **On the PC** (Python with Pillow):

   ```
   python Server\bench_server.py
   ```

   It prints the PC's address, e.g. `server=10.1.10.18`. When Windows Firewall asks, allow
   Python on **private** networks, or the Portal can't connect.

2. **Tell the Portal where the server is**, either:
   - set `ServerHost` in `Program.cs`, or
   - copy `SdCard\VideoBench` to the root of the SD card and fill in `server=` in `bench.txt`.

   Wi-Fi comes from `HolidayLights\wifi.txt` or `Portal\wifi.txt` on the card. You can also set
   `ssid=`/`password=` in `bench.txt` or in `Program.cs`.

3. **Deploy and run** from Visual Studio. The whole run takes about two minutes. Results show on
   the screen at the end and in the Output window, between `===== Video benchmark results =====`
   lines.

## What it measures

Each mode (full screen 480x272 at JPEG quality 50 and 75, and 240x136 stretched to full screen)
goes through four tests:

| Test | What it shows |
|---|---|
| Decode + draw + flush | Speed with no Wi-Fi: the same frame decoded 30 times. This is the screen-side limit. |
| Wi-Fi only | Frames streamed for 8 s and thrown away. This is the network limit. |
| Play | Receive, then decode and show, on one thread. |
| Pipelined | One thread receives the next frame while the other shows the current one. This is how a real player would work. |

The built-in test animation is tuned to give frames about as big as real video: about 16 KB at
q50 and 24 KB at q75 for full screen. To use a real clip instead:
`python Server\bench_server.py --video clip.mp4` (needs `ffmpeg` on the PATH).

## Things to try next

- **Wi-Fi SPI clock** (`spimhz=` in `bench.txt` or `WifiSpiHz` in `Program.cs`). The other
  Portal apps use 4 MHz, which on its own limits the data rate to 500 KB/s. The WINC1500 allows
  up to 48 MHz; try 12, then 24. If Wi-Fi stops joining, go back down.
- **Smaller or lower-quality frames** if Wi-Fi is the limit; **fewer pixels** if decoding is.
