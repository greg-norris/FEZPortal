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
    /// Holiday Lights on a FEZ Duino: another LPD8806 strip that shows the same lights as the FEZ
    /// Portal. The Duino joins the home Wi-Fi network and takes the lights the Portal broadcasts there
    /// (<see cref="LightLink"/>), so any number of Duinos can follow one Portal. The light code is the
    /// Portal's own (linked from FEZPortalHolidayLights\Lights), so every effect and holiday theme looks
    /// the same on every strip.
    ///
    /// The Duino learns the home network from the Portal: until it has one (or when it can't join it)
    /// it makes its own hotspot, "HolidayLights-" + its id. Tapping that on the Portal's Wi-Fi page
    /// hands the home network over; the Duino keeps it in flash (<see cref="WifiStore"/>) and joins it.
    ///
    /// The user LED: on while the Portal's lights arrive; a slow blink on the home network waiting for
    /// the Portal; a fast blink while joining; two quick flashes every 2 seconds while its hotspot waits
    /// to be set up. Until the Portal first links (and after a power-up) the strip runs Rainbow at 40%.
    /// </summary>
    class Program {
        // Same frame pacing as the Portal (see its Program.cs): at most half the CPU for the lights.
        const int FrameMs = 30, MinRestMs = 12, ResendMs = 500;

        const int JoinTries = 4;            // about 2 minutes: long enough for a router restarting after a power cut
        const int LostWifiMs = 5000;        // the home network gone this long: join it again
        const int RetryHomeMinutes = 5;     // on the hotspot with a home network known and no Portal: try home again
        const int HandOverMs = 2000;        // after the hand-over, keep answering the Portal this long

        const int LedLinked = 0, LedHome = 1, LedJoining = 2, LedHotspot = 3;

        static GpioPin led;
        static volatile int ledMode = LedJoining;

        static LightSettings settings;
        static LightEngine engine;
        static readonly LinkState state = new LinkState();
        static readonly byte[] buffer = new byte[256];
        static DuinoWifi wifi;
        static WifiStore store;
        static string id, homeSsid, homePassword;

        static void Main() {
            led = GpioController.GetDefault().OpenPin(FEZDuino.GpioPin.Led);
            led.SetDriveMode(GpioPinDriveMode.Output);
            new Thread(RunLed).Start();

            settings = new LightSettings();     // the defaults until the Portal says otherwise
            engine = new LightEngine(settings);
            DuinoStrip strip = null;
            try {
                strip = new DuinoStrip();
            }
            catch (Exception ex) {
                Debug.WriteLine("Strip: " + ex.Message);
            }
            var lights = new Thread(() => RunLights(strip));
            lights.Priority = ThreadPriority.BelowNormal;
            lights.Start();

            id = LightLink.IdFrom(DeviceInformation.GetUniqueId());
            Debug.WriteLine("FEZ Duino " + id);
            try {
                store = new WifiStore();
                store.Load(out homeSsid, out homePassword);
            }
            catch (Exception ex) {
                // Without the store it still works, but forgets the home network at power-off.
                Debug.WriteLine("Wi-Fi store: " + ex.GetType().Name + ": " + ex.Message);
                store = null;
            }

            wifi = new DuinoWifi();
            while (true) {
                if (homeSsid != null && JoinHome()) {
                    Serve(false);       // until the home network is lost
                    continue;
                }
                try {
                    wifi.StartHotspot(LightLink.HotspotName(id));
                }
                catch (Exception ex) {
                    Debug.WriteLine("Hotspot: " + ex.GetType().Name + ": " + ex.Message);
                }
                Serve(true);            // until the Portal hands over a network, or it's time to try home again
            }
        }

        /// <summary>Joins the home network, trying a few times. False when it can't (then the hotspot comes up).</summary>
        static bool JoinHome() {
            ledMode = LedJoining;
            for (var i = 0; i < JoinTries; i++) {
                try {
                    if (wifi.Join(homeSsid, homePassword)) return true;
                }
                catch (Exception ex) {
                    Debug.WriteLine("Wi-Fi: " + ex.GetType().Name + ": " + ex.Message);
                }
                Thread.Sleep(2000);
            }
            return false;
        }

        /// <summary>
        /// Receives the Portal's packets and answers them, until it is time to change the Wi-Fi: on the
        /// home network when it is lost; on the hotspot after a hand-over, or (with a home network
        /// known) after a few quiet minutes, to try home again.
        /// </summary>
        static void Serve(bool hotspot) {
            var started = DateTime.UtcNow;
            var lastPacket = DateTime.MinValue;
            var handedOver = DateTime.MinValue;
            var lostSince = DateTime.MinValue;
            Socket socket = null;
            try {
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
                            if (n <= 0) continue;
                            var text = LightLink.Text(buffer, n);
                            int seq;
                            string ssid, password;
                            if (LightLink.Decode(text, state)) {
                                LightLink.Apply(state, settings, engine);
                                if (lastPacket == DateTime.MinValue || now >= lastPacket.AddMilliseconds(LightLink.LostMs)) {
                                    Debug.WriteLine("Portal linked");
                                }
                                lastPacket = now;
                                int milliamps;
                                lock (engine) milliamps = engine.Milliamps;
                                Send(socket, LightLink.EncodeAck(state.Seq, milliamps, id), from);
                            }
                            else if (hotspot && LightLink.DecodeWifi(text, out seq, out ssid, out password)) {
                                // Only on the hotspot: nobody else on the home network can change it.
                                if (handedOver == DateTime.MinValue) {
                                    Remember(ssid, password);
                                    handedOver = now;
                                }
                                lastPacket = now;
                                Send(socket, LightLink.EncodeWifiAck(seq, id), from);
                            }
                        }
                    }
                    catch (Exception ex) {
                        // Most likely the Wi-Fi isn't up (yet); try again with a new socket.
                        Debug.WriteLine("Link: " + ex.GetType().Name + ": " + ex.Message);
                        Close(ref socket);
                        Thread.Sleep(1000);
                    }

                    if (hotspot) {
                        if (handedOver != DateTime.MinValue && Elapsed(handedOver, now, HandOverMs)) return;
                        var quietSince = lastPacket == DateTime.MinValue ? started : lastPacket;
                        if (homeSsid != null && Elapsed(quietSince, now, RetryHomeMinutes * 60000)) return;
                    }
                    else if (wifi.Joined) {
                        lostSince = DateTime.MinValue;
                    }
                    else if (lostSince == DateTime.MinValue) {
                        lostSince = now;
                    }
                    else if (Elapsed(lostSince, now, LostWifiMs)) {
                        Debug.WriteLine("Wi-Fi: lost " + homeSsid);
                        return;
                    }

                    var linked = lastPacket != DateTime.MinValue && !Elapsed(lastPacket, now, LightLink.LostMs);
                    ledMode = linked ? LedLinked : hotspot ? LedHotspot : LedHome;
                    Thread.Sleep(20);
                }
            }
            finally {
                Close(ref socket);
            }
        }

        /// <summary>Keeps the home network from the Portal (in flash, so it is known after a power-up).</summary>
        static void Remember(string ssid, string password) {
            Debug.WriteLine("Wi-Fi: the Portal gave " + ssid);
            if (ssid == homeSsid && password == homePassword) return;
            homeSsid = ssid;
            homePassword = password;
            if (store == null) return;
            try {
                store.Save(ssid, password);
            }
            catch (Exception ex) {
                Debug.WriteLine("Wi-Fi store: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>True once ms have passed since start (also when the clock went backwards).</summary>
        static bool Elapsed(DateTime start, DateTime now, int ms) => now < start || now >= start.AddMilliseconds(ms);

        static void Send(Socket socket, string text, EndPoint to) {
            var bytes = LightLink.Bytes(text);
            socket.SendTo(bytes, 0, bytes.Length, SocketFlags.None, to);
        }

        static void Close(ref Socket socket) {
            if (socket == null) return;
            try { socket.Close(); } catch { }
            socket = null;
        }

        /// <summary>The user LED, in 125 ms steps (see the class summary for what it means).</summary>
        static void RunLed() {
            var step = 0;
            while (true) {
                bool on;
                switch (ledMode) {
                    case LedLinked: on = true; break;
                    case LedHome: on = step % 16 < 8; break;              // 1 s on, 1 s off
                    case LedJoining: on = step % 2 == 0; break;           // 4 blinks a second
                    default: on = step % 16 == 0 || step % 16 == 2; break; // two flashes every 2 s
                }
                led.Write(on ? GpioPinValue.High : GpioPinValue.Low);
                step++;
                Thread.Sleep(125);
            }
        }

        /// <summary>The light thread (as on the Portal): work out a frame, send it, rest until the next one.</summary>
        static void RunLights(DuinoStrip strip) {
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
