"""Video server for FEZPortalVideoPlayer.

Turns YouTube videos (or a video file) into small JPEG frames in real time and sends them to the
Portal over plain TCP. Silent: the Portal has no speaker yet. The Portal says what to play: a
YouTube link, an 11-character video ID, or search words (the top result plays).

    pip install yt-dlp imageio-ffmpeg pillow
    python video_server.py                                  # the Portal picks the videos
    python video_server.py https://youtu.be/0KtH6_i0wfA     # also fetch this one now (played for an empty request)
    python video_server.py clip.mp4 --size 320x182 --quality 60 --fps 10

YouTube videos are downloaded once (480p or less, video only) into the cache folder next to this
script, then played from there.

Protocol: the Portal sends "PLAY <what>\\n". Then each message is a 4-byte big-endian header:
    0                     the video ended (only with --once, or after an error message)
    top bit clear: n      a frame, n bytes of JPEG
    top bit set: n        a status line for the Portal's screen, n bytes of UTF-8
The server sends at most two messages the Portal hasn't asked for; after that, one more per byte
the Portal sends back. Frames that come up while the Portal is still busy are skipped, so the
picture stays in real time instead of falling behind.
"""

import argparse
import io
import os
import re
import shutil
import socket
import socketserver
import struct
import subprocess
import sys
import threading
import time
import unicodedata

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
INITIAL_CREDIT = 2   # the Portal has two frame buffers

# Video only (no sound needed), small, and H.264 if there's a choice (quick to decode here).
YOUTUBE_FORMAT = "bv*[height<=480][vcodec^=avc1]/bv*[height<=480]/b[height<=480]/b"

download_lock = threading.Lock()   # one download at a time (and never the same file twice at once)


def log(text):
    print(time.strftime("%H:%M:%S ") + text, flush=True)


def for_portal(text, limit=200):
    """The Portal's fonts are plain ASCII: drop accents and anything else they can't show."""
    text = unicodedata.normalize("NFKD", str(text)).encode("ascii", "ignore").decode("ascii")
    text = " ".join(text.split())
    return text if len(text) <= limit else text[:limit - 3] + "..."


def find_ffmpeg():
    exe = shutil.which("ffmpeg")
    if exe:
        return exe
    try:
        import imageio_ffmpeg
        return imageio_ffmpeg.get_ffmpeg_exe()
    except ImportError:
        sys.exit("ffmpeg not found: pip install imageio-ffmpeg (or install ffmpeg and put it on the PATH)")


def to_query(text):
    """What the Portal typed -> something yt-dlp understands."""
    text = text.strip()
    if re.match(r"^https?://", text, re.I):
        return text
    if " " not in text and ("youtu" in text.lower() or "/" in text):
        return "https://" + text                          # e.g. youtu.be/0KtH6_i0wfA
    if re.fullmatch(r"[A-Za-z0-9_-]{11}", text):
        return "https://youtu.be/" + text                 # a bare video ID
    return "ytsearch1:" + text                            # search words: the top result


def lookup(ydl, query):
    """yt-dlp's information about a video (for a search, the top result). Raises if there is none."""
    info = ydl.extract_info(query, download=False)
    if info.get("entries") is not None:              # a search: take the first result
        entries = list(info["entries"])
        if not entries:
            raise LookupError("Nothing found on YouTube for that.")
        info = entries[0]
        if not info.get("formats"):                   # a bare search entry: look the video itself up
            info = ydl.extract_info(info.get("webpage_url") or info.get("url"), download=False)
    return info


class Favorites:
    """The Portal's favorite videos, kept in favorites.txt next to this script: one per line,
    "link<TAB>title". Saved on the PC because the Portal may have no SD card."""

    LIMIT = 50

    def __init__(self, path):
        self.path = path
        self.lock = threading.Lock()

    def load(self):
        items = []
        try:
            with open(self.path, encoding="utf-8") as f:
                for line in f:
                    link, _, title = line.rstrip("\r\n").partition("\t")
                    if link:
                        items.append((link, title or link))
        except FileNotFoundError:
            pass
        return items

    def save(self, items):
        with open(self.path, "w", encoding="utf-8", newline="\n") as f:
            for link, title in items:
                f.write("%s\t%s\n" % (link, title))

    def add(self, text):
        """Looks the video up (search words become the video they find) and puts it first.
        Returns its title."""
        import yt_dlp
        with yt_dlp.YoutubeDL({"quiet": True, "no_warnings": True, "noplaylist": True}) as ydl:
            info = lookup(ydl, to_query(text))
        link = info.get("webpage_url") or text
        if info.get("extractor_key") == "Youtube" and info.get("id"):
            link = "https://youtu.be/" + info["id"]
        title = for_portal(info.get("title") or link, 120)
        with self.lock:
            items = [(l, t) for l, t in self.load() if l != link]
            items.insert(0, (link, title))
            self.save(items[:self.LIMIT])
        return title

    def remove(self, link):
        with self.lock:
            self.save([(l, t) for l, t in self.load() if l != link])


def fetch(query, cache_dir, status):
    """Downloads a video once into the cache. Returns (path, title). status(text) reports progress."""
    import yt_dlp

    last = [0.0]

    def progress(d):
        if d.get("status") != "downloading" or time.time() - last[0] < 0.5:
            return
        last[0] = time.time()
        total = d.get("total_bytes") or d.get("total_bytes_estimate")
        done = d.get("downloaded_bytes") or 0
        if total:
            status("Downloading %d%% of %.1f MB..." % (done * 100 // total, total / 1048576))
        else:
            status("Downloading %.1f MB..." % (done / 1048576))

    options = {
        "format": YOUTUBE_FORMAT,
        "outtmpl": os.path.join(cache_dir, "%(id)s.%(ext)s"),
        "noplaylist": True,
        "quiet": True,
        "no_warnings": True,
        "noprogress": True,           # progress goes to the Portal instead
        "progress_hooks": [progress],
    }
    os.makedirs(cache_dir, exist_ok=True)
    with yt_dlp.YoutubeDL(options) as ydl:
        status("Searching YouTube..." if query.startswith("ytsearch") else "Looking up the video...")
        info = lookup(ydl, query)
        title = info.get("title") or query
        path = ydl.prepare_filename(info)
        with download_lock:
            if os.path.exists(path):
                log("already downloaded: %s" % path)
            else:
                status("Downloading...")
                log("downloading %s (%sx%s)" % (title, info.get("width"), info.get("height")))
                ydl.process_ie_result(info, download=True)
    return path, title


class Session:
    """One Portal connection: finds the video, then decodes it in real time with ffmpeg, keeping the
    newest message (a status line or a frame) ready to send whenever the Portal has room."""

    def __init__(self, sock, peer, request, server):
        self.sock, self.peer, self.request = sock, peer, request
        self.args, self.server = server.args, server
        self.cond = threading.Condition()
        self.latest = None        # newest message, header included
        self.latest_seq = 0
        self.final = None         # last words before closing: a message (or b"") then the end marker
        self.credit = INITIAL_CREDIT
        self.closed = False
        self.process = None
        self.produced = self.sent = 0

    # -- sending ---------------------------------------------------------------------------------

    def publish(self, message, is_frame):
        with self.cond:
            self.latest = message
            self.latest_seq += 1
            if is_frame:
                self.produced += 1
            self.cond.notify_all()

    def status(self, text):
        data = for_portal(text).encode("ascii")
        self.publish(struct.pack(">I", 0x80000000 | len(data)) + data, False)

    def finish(self, text=None):
        """Ends the stream: shows text on the Portal (if any), then tells it the video ended."""
        data = for_portal(text).encode("ascii") if text else b""
        with self.cond:
            self.final = (struct.pack(">I", 0x80000000 | len(data)) + data if data else b"") + struct.pack(">I", 0)
            self.cond.notify_all()

    def run(self):
        threading.Thread(target=self.produce, daemon=True).start()
        self.reader = threading.Thread(target=self.read_credit, daemon=True)
        self.reader.start()
        sent_seq = 0
        last_report = time.time()
        report_produced = report_sent = 0
        try:
            while True:
                with self.cond:
                    while not self.closed and self.final is None and not (self.credit > 0 and self.latest_seq > sent_seq):
                        self.cond.wait(1.0)
                    if self.closed:
                        return
                    if self.final is not None:
                        message, done = self.final, True
                    else:
                        message, sent_seq, done = self.latest, self.latest_seq, False
                        self.credit -= 1
                self.sock.sendall(message)
                if done:
                    # Close gently: let the Portal read everything and hang up first. Closing with its
                    # "ready" bytes still unread would reset the connection and could lose the message.
                    self.sock.shutdown(socket.SHUT_WR)
                    self.reader.join(10)
                    return
                if message[0] & 0x80:
                    continue
                self.sent += 1
                now = time.time()
                if now - last_report >= 10:
                    produced, sent = self.produced - report_produced, self.sent - report_sent
                    log("%s: showing %.1f fps of %.1f (%d skipped while the Portal was busy)"
                        % (self.peer, sent / (now - last_report), produced / (now - last_report), produced - sent))
                    last_report, report_produced, report_sent = now, self.produced, self.sent
        except OSError:
            pass   # the Portal went away
        finally:
            self.close()

    def read_credit(self):
        """Each byte from the Portal is room for one more message."""
        try:
            while True:
                data = self.sock.recv(64)
                if not data:
                    break
                with self.cond:
                    self.credit += len(data)
                    self.cond.notify_all()
        except OSError:
            pass
        self.close()

    # -- making frames -----------------------------------------------------------------------------

    def produce(self):
        try:
            video, title = self.find_video()
        except Exception as ex:   # yt-dlp errors, nothing found, ...
            message = str(ex).replace("ERROR: ", "")
            log("%s: can't play %r: %s" % (self.peer, self.request, message))
            self.finish("Couldn't get that video: " + message)
            return
        log("%s: playing %s at %dx%d, quality %d, %g fps"
            % (self.peer, title, self.args.width, self.args.height, self.args.quality, self.args.fps))
        self.status("Starting " + title)
        try:
            self.stream(video)
        except Exception as ex:   # keep the server up whatever happens to one session
            log("%s: frame error: %s" % (self.peer, ex))
            self.finish("Video error: %s" % ex)

    def find_video(self):
        if not self.request:
            if not self.server.default_video:
                raise LookupError("Type a YouTube link, a video ID or search words.")
            return self.server.default_video
        return fetch(to_query(self.request), self.args.cache, self.status)

    def stream(self, video):
        args = self.args
        w, h = args.width, args.height
        frame_bytes = w * h * 3
        vf = ("scale=%d:%d:force_original_aspect_ratio=decrease,pad=%d:%d:(ow-iw)/2:(oh-ih)/2,fps=%g"
              % (w, h, w, h, args.fps))
        if args.flip:
            vf += ",hflip,vflip"   # turned 180 degrees here, so the Portal doesn't spend time on it
        start_at = args.start      # only the first time through; loops start from the beginning
        while not self.closed:
            cmd = [args.ffmpeg, "-loglevel", "error", "-ss", str(start_at), "-i", video,
                   "-an", "-sn", "-vf", vf, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]
            self.process = subprocess.Popen(cmd, stdout=subprocess.PIPE)
            start = time.time()
            index = 0
            while not self.closed:
                raw = self.process.stdout.read(frame_bytes)
                if len(raw) < frame_bytes:
                    break
                image = Image.frombytes("RGB", (w, h), raw)
                out = io.BytesIO()
                # Baseline 4:2:0 JPEG, the kind FEZPortalVideoBench measured.
                image.save(out, "JPEG", quality=args.quality, optimize=False, progressive=False, subsampling=2)
                # Keep to the video's own pace: frame n is due n/fps seconds after the start.
                delay = start + index / args.fps - time.time()
                if delay > 0:
                    time.sleep(delay)
                index += 1
                data = out.getvalue()
                self.publish(struct.pack(">I", len(data)) + data, True)
            self.process.kill()
            if self.closed:
                return
            if index == 0:
                raise RuntimeError("ffmpeg couldn't read the video")
            if args.once:
                self.finish()
                return
            log("%s: looping back to the start" % self.peer)
            start_at = 0

    def close(self):
        with self.cond:
            if self.closed:
                return
            self.closed = True
            self.cond.notify_all()
        if self.process:
            self.process.kill()
        try:
            self.sock.close()
        except OSError:
            pass


class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        peer = self.client_address[0]
        self.request.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        line = self.rfile.readline(1000).decode("utf-8", "replace").strip()
        command, _, rest = line.partition(" ")
        command = command.upper()
        if command in ("FAVS", "FAVADD", "FAVDEL"):
            self.favorites(peer, command, rest.strip())
            return
        if command != "PLAY":
            log("%s: unknown request %r" % (peer, line))
            return
        log("%s: asked for %r" % (peer, rest.strip() or "(the default video)"))
        Session(self.request, peer, rest.strip(), self.server).run()
        log("%s: disconnected" % peer)

    def favorites(self, peer, command, arg):
        """FAVS: the list. FAVADD text: look it up and add it. FAVDEL link: remove it.
        The answer is plain text ("OK<TAB>title" or "ERR<TAB>message" for FAVADD, then for FAVS one
        "link<TAB>title" line per favorite), and the connection is then closed."""
        favorites = self.server.favorites
        try:
            if command == "FAVADD":
                if not arg:
                    raise ValueError("Type a video on the keyboard page first.")
                title = favorites.add(arg)
                log("%s: added favorite %s" % (peer, title))
                answer = "OK\t%s\n" % title
            elif command == "FAVDEL":
                favorites.remove(arg)
                log("%s: removed favorite %s" % (peer, arg))
                answer = "OK\t\n"
            else:
                answer = "".join("%s\t%s\n" % (link, for_portal(title, 120)) for link, title in favorites.load())
        except Exception as ex:
            message = str(ex).replace("ERROR: ", "")
            log("%s: %s %r failed: %s" % (peer, command, arg, message))
            answer = "ERR\t%s\n" % for_portal(message)
        try:
            self.wfile.write(answer.encode("ascii", "replace"))
            self.wfile.flush()
            self.request.shutdown(socket.SHUT_WR)
        except OSError:
            pass


class Server(socketserver.ThreadingTCPServer):
    # Not on Windows: there SO_REUSEADDR lets a second server take the same port silently.
    allow_reuse_address = sys.platform != "win32"
    daemon_threads = True


def local_addresses():
    addresses = set()
    try:
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            addresses.add(info[4][0])
    except OSError:
        pass
    return sorted(a for a in addresses if not a.startswith("127."))


def main():
    parser = argparse.ArgumentParser(description="Video server for FEZPortalVideoPlayer")
    parser.add_argument("source", nargs="?",
                        help="video to fetch now and play when the Portal asks for nothing in particular (YouTube URL or file)")
    parser.add_argument("--size", default="240x136",
                        help="frame size; the Portal stretches it to 480x272 (default 240x136; sharper: 320x182)")
    parser.add_argument("--quality", type=int, default=50, help="JPEG quality 1-95 (default 50; 60 for 320x182)")
    parser.add_argument("--fps", type=float, default=15, help="frames per second to send (default 15)")
    parser.add_argument("--start", type=float, default=0, help="start this many seconds into the video")
    parser.add_argument("--once", action="store_true", help="play once instead of looping")
    parser.add_argument("--flip", action="store_true",
                        help="turn the picture 180 degrees (only if it's upside down but the Portal's text isn't)")
    parser.add_argument("--port", type=int, default=5000)
    parser.add_argument("--host", default="", help="address to listen on (default: all)")
    parser.add_argument("--cache", default=os.path.join(HERE, "cache"), help="where downloaded videos go")
    args = parser.parse_args()
    try:
        args.width, args.height = (int(v) for v in args.size.lower().split("x"))
    except ValueError:
        sys.exit("--size must look like 240x136")
    args.ffmpeg = find_ffmpeg()
    try:
        import yt_dlp  # noqa: F401  (checked now rather than on the first request)
    except ImportError:
        sys.exit("yt-dlp not found: pip install yt-dlp")

    default_video = None
    if args.source:
        if os.path.exists(args.source):
            default_video = (args.source, os.path.basename(args.source))
        else:
            try:
                default_video = fetch(to_query(args.source), args.cache, lambda text: log(text))
            except Exception as ex:
                sys.exit("Couldn't get %s: %s\nTry: pip install -U yt-dlp" % (args.source, ex))
        log("default video: %s" % default_video[1])

    try:
        server = Server((args.host, args.port), Handler)
    except OSError as ex:
        sys.exit("Can't listen on port %d (%s).\nIs another server (e.g. bench_server.py) still running? Stop it with Ctrl+C."
                 % (args.port, ex.strerror or ex))
    server.args, server.default_video = args, default_video
    server.favorites = Favorites(os.path.join(HERE, "favorites.txt"))
    log("listening on port %d; the Portal's ServerHost should be one of:" % args.port)
    for a in local_addresses():
        log("  %s" % a)
    log("Ctrl+C to stop")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
