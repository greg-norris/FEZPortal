# FEZPortalVideoPlayer

Plays YouTube videos on the FEZ Portal, without sound. You choose the video on the Portal's touch
screen. The Portal can't decode YouTube's video itself, so a PC does the work: it downloads the
video and sends it as small JPEG pictures in real time. The Portal shows each one stretched to
full screen.

```
Portal: "PLAY <what you typed>" --> PC: yt-dlp finds and downloads it, ffmpeg -> 240x136 JPEG, 15 fps
Portal: decode, stretch, show    <-- Wi-Fi/TCP --
```

## Running it

1. **On the PC**, double-click or run `Server\run_server.cmd`. The first time, it sets up
   yt-dlp, ffmpeg and Pillow in `Server\.venv`. It prints this PC's address. When Windows
   Firewall asks, allow Python on **private** networks.
2. **On the Portal**, check `ServerHost` in `Program.cs` matches that address. Wi-Fi is set by
   `WifiSsid`/`WifiPassword` in `Program.cs`. All of these can also go in `VideoPlayer\player.txt`
   on the SD card. Then run **Build > Rebuild Solution** and deploy with F5.

## Using it

The Portal opens on a text box with a keyboard. Type any of these, then press **Play**:

- a YouTube link: `https://youtu.be/0KtH6_i0wfA` or `youtu.be/0KtH6_i0wfA`
- just the video ID: `0KtH6_i0wfA`
- search words: `fez fast easy` plays the top YouTube result

Tap the text box to clear it. While the PC finds and downloads the video, the Portal shows its
progress.

**Wi-Fi:** tap the Wi-Fi name at the top, left of the heart. It's red **No Wi-Fi** when the
Portal isn't connected. The Wi-Fi page shows the current connection and the networks in range:

- Tap a network to join it. New networks ask for a password on the keyboard. Joining takes up
  to 30 seconds.
- **Scan** looks again, **Other network...** joins a hidden network by name, and **Forget**
  (then **Sure?**) removes a saved network.
- A network you join here is saved first in `VideoPlayer\wifi.txt` on the SD card, so the
  Portal joins it at the next start. Without a card it lasts until a restart. Networks from
  `player.txt`, `Program.cs`, `HolidayLights\wifi.txt` and `Portal\wifi.txt` are listed as saved too.
- While the Portal is joining at start-up, tap the screen to open the Wi-Fi page instead.

**Favorites:** tap the heart in the top-right corner. On the favorites page:

- **+ Add** saves what's in the text box. Search words are saved as the video they found.
- Tap a video to play it.
- Tap **x** on a video, then **Delete?**, to remove it.
- Use **‹** to go back and **▲ ▼** to page through longer lists.

The list is kept on the PC in `Server\favorites.txt` (one `link<TAB>title` per line, newest
first, up to 50), so it works without an SD card. Videos are downloaded once into `Server\cache` (480p or less, video only), so they
start quickly the next time. The video loops. **Tap the screen** to stop it and choose another.
The frame rate shows in the top-left corner (`ShowFps` in `Program.cs`).

## Server settings

```
Server\run_server.cmd --size 320x182 --quality 60 --fps 10
Server\run_server.cmd clip.mp4
```

A video given on the command line is fetched right away and played when the Portal's text box is
empty. A local file can only be given there; the Portal can only ask for YouTube videos.

| Option | Default | Notes |
|---|---|---|
| `--size` | `240x136` | `320x182` is sharper but reaches only about 9 fps |
| `--quality` | `50` | JPEG quality. Higher means bigger frames and fewer fps |
| `--fps` | `15` | Frames per second sent. If the Portal falls behind, frames are skipped |
| `--start` | `0` | Start this many seconds in |
| `--once` | off | Play once instead of looping |
| `--flip` | off | Turn the picture 180 degrees on the PC. To turn the whole screen, use `UpsideDown` in `Program.cs` instead |

These come from `FEZPortalVideoBench`. Wi-Fi tops out at about 100 KB/s with the Wi-Fi module's
SPI clock at 24 MHz. 240x136 at q50 is about 5 KB per frame, so 15 fps fits with room to spare.

If YouTube downloads start failing, update yt-dlp: `Server\.venv\Scripts\python -m pip install -U yt-dlp`.
Long videos take a while to download the first time, and `Server\cache` grows. Delete what you
don't need.
