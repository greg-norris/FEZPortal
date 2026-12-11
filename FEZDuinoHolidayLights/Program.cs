using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Native;
using GHIElectronics.TinyCLR.Pins;
using HolidayLights.Lights;

namespace HolidayLights.Duino {
    /// <summary>
    /// Holiday Lights on a FEZ Duino: a second LPD8806 strip that shows the same lights as the FEZ
    /// Portal. The Duino makes a Wi-Fi hotspot (<see cref="Hotspot"/>); the Portal joins it and sends
    /// its lights over UDP (<see cref="LightLink"/>). The light code is the Portal's own (linked from
    /// FEZPortalHolidayLights\Lights), so every effect and holiday theme looks the same on both strips.
    ///
    /// The user LED: blinking while it waits for the Portal, on while the Portal is linked.
    /// Until the Portal first links (and after a power-up) the strip runs Rainbow at 40%.
    /// </summary>
    class Program {
        // Same frame pacing as the Portal (see its Program.cs): at most half the CPU for the lights.
        const int FrameMs = 30, MinRestMs = 12, ResendMs = 500;

        static GpioPin led;

        static void Main() {
            led = GpioController.GetDefault().OpenPin(FEZDuino.GpioPin.Led);
            led.SetDriveMode(GpioPinDriveMode.Output);

            var settings = new LightSettings();     // the defaults until the Portal says otherwise
            var engine = new LightEngine(settings);
            DuinoStrip strip = null;
            try {
                strip = new DuinoStrip();
            }
            catch (Exception ex) {
                Debug.WriteLine("Strip: " + ex.Message);
            }
            var lights = new Thread(() => RunLights(engine, strip));
            lights.Priority = ThreadPriority.BelowNormal;
            lights.Start();

            var hotspot = new Hotspot();
            try {
                hotspot.Start();
            }
            catch (Exception ex) {
                // The strip still runs on its own; the LED stays blinking.
                Debug.WriteLine("Hotspot: " + ex.GetType().Name + ": " + ex.Message);
            }

            Listen(settings, engine);
        }

        /// <summary>Receives the Portal's packets, puts them on the strip and answers each one.</summary>
        static void Listen(LightSettings settings, LightEngine engine) {
            var state = new LinkState();
            var buffer = new byte[128];
            var lastPacket = DateTime.MinValue;
            var blink = false;
            var nextBlink = DateTime.MinValue;
            Socket socket = null;

            while (true) {
                var now = DateTime.UtcNow;
                try {
                    if (socket == null) {
                        socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                        socket.Bind(new IPEndPoint(IPAddress.Any, LightLink.Port));
                    }
                    while (socket.Available > 0) {
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        var n = socket.ReceiveFrom(buffer, 0, buffer.Length, SocketFlags.None, ref from);
                        if (n <= 0 || !LightLink.Decode(LightLink.Text(buffer, n), state)) continue;
                        LightLink.Apply(state, settings, engine);
                        if (lastPacket == DateTime.MinValue || now >= lastPacket.AddMilliseconds(LightLink.LostMs)) {
                            Debug.WriteLine("Portal linked");
                        }
                        lastPacket = now;
                        int milliamps;
                        lock (engine) milliamps = engine.Milliamps;
                        var ack = LightLink.Bytes(LightLink.EncodeAck(state.Seq, milliamps));
                        socket.SendTo(ack, 0, ack.Length, SocketFlags.None, from);
                    }
                }
                catch (Exception ex) {
                    // Most likely the Wi-Fi isn't up (yet); try again with a new socket.
                    Debug.WriteLine("Link: " + ex.GetType().Name + ": " + ex.Message);
                    if (socket != null) {
                        try { socket.Close(); } catch { }
                        socket = null;
                    }
                    Thread.Sleep(1000);
                }

                // The user LED: on while linked, else blinking once a second.
                var linked = lastPacket != DateTime.MinValue && now >= lastPacket && now < lastPacket.AddMilliseconds(LightLink.LostMs);
                if (linked) {
                    led.Write(GpioPinValue.High);
                }
                else if (now >= nextBlink || now < nextBlink.AddSeconds(-1)) {
                    blink = !blink;
                    led.Write(blink ? GpioPinValue.High : GpioPinValue.Low);
                    nextBlink = now.AddMilliseconds(500);
                }
                Thread.Sleep(20);
            }
        }

        /// <summary>The light thread (as on the Portal): work out a frame, send it, rest until the next one.</summary>
        static void RunLights(LightEngine engine, DuinoStrip strip) {
            var lastSend = DateTime.MinValue;
            var nextLog = DateTime.UtcNow.AddSeconds(10);
            long workTicks = 0;
            var frames = 0;
            while (true) {
                var start = DateTime.UtcNow;
                try {
                    var changed = engine.Step(start);
                    if (strip != null && (changed || start < lastSend || start >= lastSend.AddMilliseconds(ResendMs))) {
                        strip.Write(engine.Buffer, engine.SendLength);
                        lastSend = start;
                    }
                    if (changed) frames++;
                }
                catch (Exception ex) {
                    Debug.WriteLine("Lights: " + ex.Message);
                }
                var end = DateTime.UtcNow;
                var work = (end - start).Ticks;
                if (work > 0) workTicks += work;
                var ms = (int)(work / TimeSpan.TicksPerMillisecond);

                if (end >= nextLog || end < nextLog.AddSeconds(-20)) {
                    Debug.WriteLine("Lights: " + frames / 10 + " frames/s, " +
                                    (frames > 0 ? workTicks / frames / TimeSpan.TicksPerMillisecond : 0) + " ms each, " +
                                    Memory.ManagedMemory.FreeBytes / 1024 + " KB free");
                    frames = 0;
                    workTicks = 0;
                    nextLog = end.AddSeconds(10);
                }
                var rest = FrameMs - ms;
                if (rest < MinRestMs) rest = MinRestMs;
                if (rest < ms) rest = ms;
                Thread.Sleep(rest);
            }
        }
    }
}
