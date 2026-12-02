using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace VideoBench {
    /// <summary>One frame size and JPEG quality to try, and what was measured for it.</summary>
    public class Mode {
        public readonly string Name;
        public readonly int Width, Height, Quality;
        public readonly bool Scale;     // stretch to fill the screen (else drawn centred, actual size)

        public Mode(string name, int width, int height, int quality, bool scale) {
            this.Name = name;
            this.Width = width;
            this.Height = height;
            this.Quality = quality;
            this.Scale = scale;
        }

        // Results (negative = not measured).
        public double FrameKB = -1, DecodeMs = -1, DrawMs = -1, FlushMs = -1;
        public double NetFps = -1, NetKBps = -1, PlayFps = -1, PipeFps = -1;
        public string Error;
    }

    /// <summary>
    /// The tests, for one mode at a time:
    ///  1. Decode: get one frame, then decode + draw + flush it repeatedly with no network
    ///     traffic, timing each step. Shows the best the screen side can do.
    ///  2. Wi-Fi only: stream frames and throw them away. Shows the best the network can do.
    ///  3. Play: stream, decode, draw, flush, one after another on one thread.
    ///  4. Pipelined: one thread receives the next frame while the other shows the current one,
    ///     which is how a real player would work. Close to min(1, 2) if the two overlap well.
    /// </summary>
    public class Bench {
        const int DecodeRuns = 30;

        readonly Screen screen;
        readonly string host;
        readonly int port, streamSeconds;
        readonly byte[][] buffers;

        public Bench(Screen screen, string host, int port, int streamSeconds, int bufferSize) {
            this.screen = screen;
            this.host = host;
            this.port = port;
            this.streamSeconds = streamSeconds;
            this.buffers = new[] { new byte[bufferSize], new byte[bufferSize] };
        }

        public void Run(Mode mode) {
            try {
                this.Status(mode, "1/4  Decode + draw speed (no Wi-Fi)...");
                this.TestDecode(mode);
                Log(mode.Name + ": " + D1(mode.FrameKB) + " KB/frame, decode " + D1(mode.DecodeMs) + " ms, draw " +
                    D1(mode.DrawMs) + " ms, flush " + D1(mode.FlushMs) + " ms");

                this.Status(mode, "2/4  Wi-Fi only, " + this.streamSeconds + " s...");
                this.TestNetwork(mode);
                Log(mode.Name + ": Wi-Fi only " + D1(mode.NetFps) + " fps, " + D1(mode.NetKBps) + " KB/s");

                this.TestPlay(mode);
                Log(mode.Name + ": play " + D1(mode.PlayFps) + " fps");

                this.TestPipelined(mode);
                Log(mode.Name + ": pipelined " + D1(mode.PipeFps) + " fps");
            }
            catch (Exception ex) {
                mode.Error = ex.Message;
                Log(mode.Name + ": FAILED: " + ex.Message);
            }
        }

        void TestDecode(Mode mode) {
            var buffer = this.buffers[0];
            int length;
            using (var client = new FrameClient(this.host, this.port)) {
                client.Send("IMAGE " + mode.Width + " " + mode.Height + " " + mode.Quality);
                length = client.ReadFrame(buffer);
            }
            if (length <= 0) throw new Exception(length < 0 ? "frame bigger than the buffer" : "server sent no frame");
            mode.FrameKB = length / 1024.0;

            long decode = 0, draw = 0, flush = 0;
            for (var i = 0; i < DecodeRuns; i++) {
                var t0 = DateTime.UtcNow.Ticks;
                var bitmap = new Bitmap(buffer, 0, length, BitmapImageType.Jpeg);
                var t1 = DateTime.UtcNow.Ticks;
                this.Draw(bitmap, mode);
                var t2 = DateTime.UtcNow.Ticks;
                this.screen.Flush();
                var t3 = DateTime.UtcNow.Ticks;
                bitmap.Dispose();
                decode += t1 - t0;
                draw += t2 - t1;
                flush += t3 - t2;
            }
            mode.DecodeMs = Ms(decode) / DecodeRuns;
            mode.DrawMs = Ms(draw) / DecodeRuns;
            mode.FlushMs = Ms(flush) / DecodeRuns;
        }

        void TestNetwork(Mode mode) {
            var buffer = this.buffers[0];
            var frames = 0;
            long start, end;
            using (var client = new FrameClient(this.host, this.port)) {
                client.Send(this.StreamCommand(mode));
                // Time from the first frame on, so connecting and the server's first encode don't count.
                var first = client.ReadFrame(buffer);
                if (first == 0) throw new Exception("server sent no frames");
                start = DateTime.UtcNow.Ticks;
                var bytesAtStart = client.BytesReceived;
                while (client.ReadFrame(buffer) != 0) frames++;
                end = DateTime.UtcNow.Ticks;
                mode.NetKBps = (client.BytesReceived - bytesAtStart) / 1024.0 / (Ms(end - start) / 1000.0);
            }
            mode.NetFps = frames / (Ms(end - start) / 1000.0);
        }

        void TestPlay(Mode mode) {
            var buffer = this.buffers[0];
            var frames = 0;
            long start, end;
            using (var client = new FrameClient(this.host, this.port)) {
                client.Send(this.StreamCommand(mode));
                var length = client.ReadFrame(buffer);
                if (length == 0) throw new Exception("server sent no frames");
                start = DateTime.UtcNow.Ticks;
                while ((length = client.ReadFrame(buffer)) != 0) {
                    if (length < 0) continue;
                    this.Show(buffer, length, mode);
                    frames++;
                }
                end = DateTime.UtcNow.Ticks;
            }
            mode.PlayFps = frames / (Ms(end - start) / 1000.0);
        }

        // Shared between the receive thread and the display thread in TestPipelined.
        readonly int[] lengths = new int[2];
        readonly AutoResetEvent[] full = { new AutoResetEvent(false), new AutoResetEvent(false) };
        readonly AutoResetEvent[] free = { new AutoResetEvent(true), new AutoResetEvent(true) };
        volatile string receiveError;
        volatile bool stopReceiving;

        void TestPipelined(Mode mode) {
            for (var i = 0; i < 2; i++) {
                this.full[i].Reset();
                this.free[i].Set();
            }
            this.receiveError = null;
            this.stopReceiving = false;

            var frames = 0;
            long start = 0, end = 0;
            using (var client = new FrameClient(this.host, this.port)) {
                client.Send(this.StreamCommand(mode));
                var receiver = new Thread(() => this.Receive(client));
                receiver.Start();
                try {
                    for (var n = 0; ; n++) {
                        var slot = n & 1;
                        this.full[slot].WaitOne();
                        var length = this.lengths[slot];
                        if (length == 0) break;
                        if (n == 0) start = DateTime.UtcNow.Ticks;     // as above, from the first frame on
                        else if (length > 0) {
                            this.Show(this.buffers[slot], length, mode);
                            frames++;
                        }
                        this.free[slot].Set();
                    }
                    end = DateTime.UtcNow.Ticks;
                }
                finally {
                    // If showing failed, the receiver may be waiting for a free buffer or for data:
                    // tell it to stop, wake it, and close the socket under it.
                    this.stopReceiving = true;
                    this.free[0].Set();
                    this.free[1].Set();
                    client.Dispose();
                    receiver.Join();
                }
            }
            if (this.receiveError != null) throw new Exception(this.receiveError);
            mode.PipeFps = frames / (Ms(end - start) / 1000.0);
        }

        void Receive(FrameClient client) {
            for (var n = 0; ; n++) {
                var slot = n & 1;
                this.free[slot].WaitOne();
                if (this.stopReceiving) return;
                int length;
                try {
                    length = client.ReadFrame(this.buffers[slot]);
                }
                catch (Exception ex) {
                    if (!this.stopReceiving) this.receiveError = ex.Message;
                    length = 0;
                }
                this.lengths[slot] = length;
                this.full[slot].Set();
                if (length == 0) return;
            }
        }

        void Show(byte[] buffer, int length, Mode mode) {
            var bitmap = new Bitmap(buffer, 0, length, BitmapImageType.Jpeg);
            this.Draw(bitmap, mode);
            bitmap.Dispose();
            this.screen.Flush();
        }

        void Draw(Bitmap bitmap, Mode mode) {
            if (mode.Scale) {
                this.screen.Graphics.DrawImage(bitmap, new Rectangle(0, 0, Screen.Width, Screen.Height),
                                               new Rectangle(0, 0, mode.Width, mode.Height), GraphicsUnit.Pixel);
            }
            else {
                this.screen.Graphics.DrawImage(bitmap, (Screen.Width - mode.Width) / 2, (Screen.Height - mode.Height) / 2);
            }
        }

        string StreamCommand(Mode mode) =>
            "STREAM " + mode.Width + " " + mode.Height + " " + mode.Quality + " " + this.streamSeconds;

        void Status(Mode mode, string step) {
            this.screen.Page(mode.Name, new[] { step, "", "Frames show on screen during tests 3 and 4." }, Screen.Text);
        }

        static double Ms(long ticks) => ticks / (double)TimeSpan.TicksPerMillisecond;

        /// <summary>One decimal place ("12.3"), or "-" for a result that wasn't measured.</summary>
        public static string D1(double value) {
            if (value < 0) return "-";
            var tenths = (long)(value * 10 + 0.5);
            return (tenths / 10) + "." + (tenths % 10);
        }

        static void Log(string text) => Debug.WriteLine("Bench: " + text);
    }
}
