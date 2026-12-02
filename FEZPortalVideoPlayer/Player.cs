using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using VideoPlayer.Ui;

namespace VideoPlayer {
    /// <summary>
    /// Plays one video from video_server.py. Two threads, as in FEZPortalVideoBench's fastest test:
    /// the receive thread fills one of two buffers while this thread decodes and shows the other.
    /// Each frame is stretched to fill the screen (the server already pads it to the screen's shape).
    /// Until the first frame arrives, the server's status lines ("Downloading 40%") are shown.
    /// A tap anywhere stops playback.
    /// </summary>
    public class Player {
        readonly Canvas canvas;
        readonly TouchInput touch;
        readonly bool showFps;
        readonly byte[][] buffers;
        readonly int[] lengths = new int[2];
        readonly string[] texts = new string[2];
        readonly AutoResetEvent[] full = { new AutoResetEvent(false), new AutoResetEvent(false) };
        readonly AutoResetEvent[] free = { new AutoResetEvent(true), new AutoResetEvent(true) };
        readonly Rectangle screenRect = new Rectangle(0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
        volatile string receiveError;
        volatile bool stopReceiving;

        public Player(Canvas canvas, TouchInput touch, int bufferSize, bool showFps) {
            this.canvas = canvas;
            this.touch = touch;
            this.showFps = showFps;
            this.buffers = new[] { new byte[bufferSize], new byte[bufferSize] };
        }

        /// <summary>
        /// Asks the server for a video and plays it. Returns null when stopped with a tap, or a
        /// message to show when the server ended it (an error such as "Couldn't find that video", or
        /// "The video ended."). Throws if the server can't be reached or the connection breaks.
        /// </summary>
        public string Play(string host, int port, string request, string title) {
            for (var i = 0; i < 2; i++) {
                this.full[i].Reset();
                this.free[i].Set();
            }
            this.receiveError = null;
            this.stopReceiving = false;

            string result;
            using (var client = new FrameClient(host, port)) {
                client.Send("PLAY " + request);
                var receiver = new Thread(() => this.Receive(client));
                receiver.Start();
                try {
                    result = this.Show(title);
                }
                finally {
                    this.stopReceiving = true;
                    this.free[0].Set();
                    this.free[1].Set();
                    client.Dispose();
                    receiver.Join();
                }
            }
            return result;
        }

        string Show(string title) {
            var playing = false;
            string status = null;
            var frames = 0;
            var fpsText = "";
            var periodStart = DateTime.UtcNow;
            this.ShowStatus(title, "Asking the PC for the video...");
            for (var n = 0; ;) {
                var slot = n & 1;
                // Wait for the next message, watching for a tap meanwhile (downloads can take a while).
                if (!this.full[slot].WaitOne(50, false)) {
                    if (this.Tapped()) return null;
                    continue;
                }
                var length = this.lengths[slot];
                if (length == FrameClient.Ended) {
                    // A message from the server (e.g. "Couldn't get that video") says more than a broken connection.
                    if (status == null && this.receiveError != null) throw new Exception(this.receiveError);
                    return status ?? "The video ended.";
                }
                if (length == FrameClient.Status) {
                    status = this.texts[slot];
                    if (!playing) this.ShowStatus(title, status);
                }
                else if (length > 0) {
                    if (!playing) {
                        playing = true;
                        status = null;
                        this.canvas.Graphics.Clear();
                        periodStart = DateTime.UtcNow;
                    }
                    var bitmap = new Bitmap(this.buffers[slot], 0, length, BitmapImageType.Jpeg);
                    this.canvas.Graphics.DrawImage(bitmap, this.screenRect,
                                                   new Rectangle(0, 0, bitmap.Width, bitmap.Height), GraphicsUnit.Pixel);
                    bitmap.Dispose();
                    if (this.showFps && fpsText.Length > 0) {
                        this.canvas.FillRect(Color.Black, 0, 0, 64, 18);
                        this.canvas.DrawText(fpsText, UiFont.Small, Theme.Up, 4, 2);
                    }
                    this.canvas.Flush();
                    frames++;
                }
                this.free[slot].Set();
                n++;
                if (this.Tapped()) return null;

                if (playing) {
                    var now = DateTime.UtcNow;
                    var seconds = (now - periodStart).Ticks / (double)TimeSpan.TicksPerSecond;
                    if (seconds >= 2 || seconds < 0) {
                        var tenths = seconds > 0 ? (int)(frames * 10 / seconds + 0.5) : 0;
                        fpsText = tenths / 10 + "." + tenths % 10 + " fps";
                        Debug.WriteLine("Player: " + fpsText);
                        frames = 0;
                        periodStart = now;
                    }
                }
            }
        }

        /// <summary>True if the screen was tapped (any lift of a finger); other touch events are dropped.</summary>
        bool Tapped() {
            if (this.touch == null) return false;
            int[] e;
            var tapped = false;
            while ((e = this.touch.Next()) != null) {
                if (e[0] == TouchTracker.Up) tapped = true;
            }
            return tapped;
        }

        void ShowStatus(string title, string status) {
            var c = this.canvas;
            c.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
            var y = 70;
            var lines = c.Wrap(title, UiFont.XLarge, Theme.ScreenWidth - 40);
            for (var i = 0; i < lines.Count && i < 3; i++) {
                c.DrawTextCentered((string)lines[i], UiFont.XLarge, Theme.White, Theme.ScreenWidth / 2, y);
                y += c.LineHeight(UiFont.XLarge) + 4;
            }
            y += 12;
            lines = c.Wrap(status, UiFont.Medium, Theme.ScreenWidth - 40);
            for (var i = 0; i < lines.Count && i < 3; i++) {
                c.DrawTextCentered((string)lines[i], UiFont.Medium, Theme.Accent, Theme.ScreenWidth / 2, y);
                y += c.LineHeight(UiFont.Medium) + 4;
            }
            c.DrawTextCentered("Tap to go back", UiFont.Small, Theme.TextDim, Theme.ScreenWidth / 2, Theme.ScreenHeight - 28);
            c.Flush();
        }

        void Receive(FrameClient client) {
            for (var n = 0; ; n++) {
                var slot = n & 1;
                this.free[slot].WaitOne();
                if (this.stopReceiving) return;
                int length;
                try {
                    // The server starts with two messages' worth of credit (one per buffer); after that,
                    // each buffer that comes free asks for one more.
                    if (n >= 2) {
                        // If the server has already finished, this can fail; what it sent is still to be read.
                        try {
                            client.SendReady();
                        }
                        catch { }
                    }
                    length = client.ReadMessage(this.buffers[slot]);
                    if (length == FrameClient.Status) this.texts[slot] = client.StatusText;
                }
                catch (Exception ex) {
                    if (!this.stopReceiving) this.receiveError = ex.Message;
                    length = FrameClient.Ended;
                }
                if (length == FrameClient.TooBig) {
                    Debug.WriteLine("Player: a frame was too big for the buffer");
                    this.texts[slot] = null;
                }
                this.lengths[slot] = length;
                this.full[slot].Set();
                if (length == FrameClient.Ended) return;
            }
        }
    }
}
