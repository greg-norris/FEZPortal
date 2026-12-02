"""Frame server for FEZPortalVideoBench.

Serves JPEG frames to the Portal over plain TCP. The Portal asks for each frame size and quality
it wants to test, so nothing needs configuring here except, optionally, a real video to use
instead of the built-in test animation.

    python bench_server.py                   # built-in test animation
    python bench_server.py --video clip.mp4  # frames from a video (needs ffmpeg on the PATH)

Protocol (one text line per request; each frame is a 4-byte big-endian length + JPEG bytes):
    IMAGE w h quality            -> one frame
    STREAM w h quality seconds   -> frames as fast as the Portal reads them, then a 0 length
"""

import argparse
import io
import math
import random
import socket
import socketserver
import struct
import subprocess
import sys
import threading
import time

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

SOURCE_W, SOURCE_H = 480, 272   # the Portal's screen


# ---------------------------------------------------------------------------------------------
# Frame sources (lists of 480x272 RGB images)
# ---------------------------------------------------------------------------------------------

def test_animation(count):
    """A panning landscape with moving balls and a frame counter. The noisy texture keeps the
    JPEGs about as big as real video would be (a flat test pattern compresses far too well)."""
    # Tuned so 480x272 frames come out about 16 KB at quality 50 and 24 KB at quality 75.
    width, height = SOURCE_W * 2, SOURCE_H
    fine = Image.effect_noise((width, height), 110).filter(ImageFilter.GaussianBlur(0.6))
    coarse = Image.effect_noise((width // 8, height // 8), 90).resize((width, height), Image.BICUBIC)
    texture = ImageChops.add(fine.point(lambda v: v * 0.5), coarse.point(lambda v: v * 0.5))
    ground = Image.merge("RGB", (texture.point(lambda v: v * 0.5 + 25),
                                 texture.point(lambda v: v * 0.65 + 50),
                                 texture.point(lambda v: v * 0.35 + 15)))
    sky = Image.new("RGB", (width, height))
    draw = ImageDraw.Draw(sky)
    for y in range(height):
        t = y / height
        draw.line([(0, y), (width, y)], fill=(int(40 + 90 * t), int(90 + 100 * t), int(200 + 40 * t)))
    clouds = (Image.effect_noise((width // 16, height // 16), 120).resize((width, height), Image.BICUBIC)
              .point(lambda v: max(0, v - 175) * 4))
    sky = Image.composite(Image.new("RGB", (width, height), (245, 245, 250)), sky, clouds)

    # Hills: everything below a wavy horizon is textured ground, with some trees.
    def horizon_y(x):
        return 150 + 25 * math.sin(x / 70.0) + 12 * math.sin(x / 23.0)
    mask = Image.new("L", (width, height), 0)
    draw = ImageDraw.Draw(mask)
    draw.polygon([(x, horizon_y(x)) for x in range(0, width + 1, 4)] + [(width, height), (0, height)], fill=255)
    scene = Image.composite(ground, sky, mask)
    draw = ImageDraw.Draw(scene)
    rnd = random.Random(1)
    for _ in range(40):
        x = rnd.randrange(width)
        y = horizon_y(x) + rnd.randrange(5, 100)
        r = rnd.randrange(6, 16)
        draw.rectangle([x - 2, y, x + 2, y + r], fill=(70, 45, 25))
        draw.ellipse([x - r, y - 2 * r, x + r, y + 2], fill=(20 + rnd.randrange(30), 70 + rnd.randrange(50), 25))

    try:
        font = ImageFont.truetype("arialbd.ttf", 28)
    except OSError:
        font = ImageFont.load_default()

    frames = []
    for i in range(count):
        offset = int(i * (width - SOURCE_W) / count)
        frame = scene.crop((offset, 0, offset + SOURCE_W, SOURCE_H))
        draw = ImageDraw.Draw(frame)
        for k, color in enumerate([(255, 80, 70), (255, 220, 60), (240, 240, 250)]):
            phase = i / count * 2 * math.pi * (k + 1) + k
            x = SOURCE_W / 2 + math.cos(phase) * (180 - 40 * k)
            y = 120 + math.sin(phase * 1.3) * 70
            draw.ellipse([x - 22, y - 22, x + 22, y + 22], fill=color, outline=(20, 20, 20), width=2)
        draw.rectangle([8, 8, 150, 44], fill=(0, 0, 0))
        draw.text((16, 10), "%03d" % i, font=font, fill=(255, 255, 255))
        frames.append(frame)
    return frames


def video_frames(path, fps, max_frames):
    """Decodes a video with ffmpeg, letterboxed to 480x272."""
    vf = ("scale=%d:%d:force_original_aspect_ratio=decrease,pad=%d:%d:(ow-iw)/2:(oh-ih)/2,fps=%g"
          % (SOURCE_W, SOURCE_H, SOURCE_W, SOURCE_H, fps))
    cmd = ["ffmpeg", "-loglevel", "error", "-i", path, "-vf", vf, "-frames:v", str(max_frames),
           "-f", "rawvideo", "-pix_fmt", "rgb24", "-"]
    try:
        raw = subprocess.run(cmd, check=True, stdout=subprocess.PIPE).stdout
    except FileNotFoundError:
        sys.exit("ffmpeg isn't on the PATH (winget install ffmpeg), or run without --video.")
    size = SOURCE_W * SOURCE_H * 3
    frames = [Image.frombytes("RGB", (SOURCE_W, SOURCE_H), raw[i:i + size])
              for i in range(0, len(raw) - size + 1, size)]
    if not frames:
        sys.exit("ffmpeg produced no frames from " + path)
    return frames


# ---------------------------------------------------------------------------------------------
# Encoded frames, made once per (width, height, quality) the Portal asks for
# ---------------------------------------------------------------------------------------------

class FrameCache:
    def __init__(self, sources):
        self.sources = sources
        self.cache = {}
        self.lock = threading.Lock()

    def get(self, w, h, q):
        key = (w, h, q)
        with self.lock:
            if key not in self.cache:
                start = time.time()
                encoded = []
                for img in self.sources:
                    if img.size != (w, h):
                        img = img.resize((w, h), Image.LANCZOS)
                    buf = io.BytesIO()
                    # Baseline (not progressive) 4:2:0 JPEG: the safest choice for a small decoder.
                    img.save(buf, "JPEG", quality=q, optimize=False, progressive=False, subsampling=2)
                    encoded.append(buf.getvalue())
                avg = sum(len(e) for e in encoded) / len(encoded) / 1024
                log("encoded %d frames at %dx%d q%d: %.1f KB each on average (%.1f s)"
                    % (len(encoded), w, h, q, avg, time.time() - start))
                self.cache[key] = encoded
            return self.cache[key]


def log(text):
    print(time.strftime("%H:%M:%S ") + text, flush=True)


# ---------------------------------------------------------------------------------------------
# The server
# ---------------------------------------------------------------------------------------------

class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        peer = self.client_address[0]
        self.request.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        try:
            while True:
                line = self.rfile.readline(200)
                if not line:
                    return
                parts = line.decode("ascii", "replace").split()
                if not parts:
                    continue
                cmd, args = parts[0].upper(), parts[1:]
                if cmd == "IMAGE" and len(args) == 3:
                    w, h, q = (int(a) for a in args)
                    frames = self.server.frames.get(w, h, q)
                    self.send_frame(frames[0])
                    log("%s: IMAGE %dx%d q%d (%d bytes)" % (peer, w, h, q, len(frames[0])))
                elif cmd == "STREAM" and len(args) == 4:
                    w, h, q, seconds = (int(a) for a in args)
                    self.stream(peer, self.server.frames.get(w, h, q), w, h, q, seconds)
                else:
                    log("%s: unknown request %r" % (peer, line))
                    return
        except (ConnectionError, OSError) as ex:
            log("%s: connection ended (%s)" % (peer, ex))

    def send_frame(self, data):
        self.wfile.write(struct.pack(">I", len(data)) + data)

    def stream(self, peer, frames, w, h, q, seconds):
        start = time.time()
        sent = total = 0
        while time.time() - start < seconds:
            data = frames[sent % len(frames)]
            self.send_frame(data)      # blocks while the Portal is busy: TCP paces us to its speed
            sent += 1
            total += len(data)
        self.wfile.write(struct.pack(">I", 0))
        elapsed = time.time() - start
        log("%s: STREAM %dx%d q%d: %d frames in %.1f s = %.1f fps, %.1f KB/s"
            % (peer, w, h, q, sent, elapsed, sent / elapsed, total / 1024 / elapsed))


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
    parser = argparse.ArgumentParser(description="JPEG frame server for FEZPortalVideoBench")
    parser.add_argument("--port", type=int, default=5000)
    parser.add_argument("--host", default="", help="address to listen on (default: all)")
    parser.add_argument("--video", help="use frames from this video file (needs ffmpeg)")
    parser.add_argument("--fps", type=float, default=15, help="frames per second to take from --video")
    parser.add_argument("--frames", type=int, default=120, help="how many frames to keep and loop")
    args = parser.parse_args()

    if args.video:
        log("decoding %s with ffmpeg..." % args.video)
        sources = video_frames(args.video, args.fps, args.frames)
    else:
        sources = test_animation(args.frames)
    log("%d source frames ready" % len(sources))

    frames = FrameCache(sources)
    for w, h, q in [(480, 272, 50), (320, 182, 60), (240, 136, 75), (240, 136, 50)]:   # the Portal's default modes
        frames.get(w, h, q)

    server = Server((args.host, args.port), Handler)
    server.frames = frames
    addresses = local_addresses()
    log("listening on port %d" % args.port)
    for a in addresses:
        log("  this PC: %s  ->  put  server=%s  in VideoBench\\bench.txt (or ServerHost in Program.cs)" % (a, a))
    log("Ctrl+C to stop")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
