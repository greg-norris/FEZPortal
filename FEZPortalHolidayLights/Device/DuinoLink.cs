using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HolidayLights.App;
using HolidayLights.Lights;

namespace HolidayLights.Device {
    /// <summary>
    /// Sends the lights to the FEZ Duinos running FEZDuinoHolidayLights, so their strips show the same
    /// as the Portal's (see <see cref="LightLink"/>). On a shared network (home Wi-Fi) it broadcasts,
    /// so any number of Duinos get the same packet at the same moment; on a Duino's own hotspot it
    /// sends to that Duino. While Wi-Fi is up this thread sends a small UDP packet when the lights
    /// change (at most every 50 ms, so a slider drag follows along) and once a second anyway, and
    /// counts the Duinos that answer. Without a Duino it costs one tiny packet a second.
    /// </summary>
    public class DuinoLink {
        const int LoopMs = 50;
        const int MaxDuinos = 16;

        readonly LightSettings settings;
        readonly LightEngine engine;
        readonly NetState net;
        readonly LinkState state = new LinkState();
        readonly byte[] receive = new byte[64];
        readonly EndPoint hotspotDuino = new IPEndPoint(IPAddress.Parse(LightLink.DuinoAddress), LightLink.Port);
        readonly EndPoint everyone = new IPEndPoint(IPAddress.Parse(LightLink.BroadcastAddress), LightLink.Port);

        // The Duinos heard from: id, last answer and its strip's current.
        readonly string[] ids = new string[MaxDuinos];
        readonly DateTime[] heard = new DateTime[MaxDuinos];
        readonly int[] currents = new int[MaxDuinos];

        Socket socket;
        int seq;

        public DuinoLink(LightSettings settings, LightEngine engine, NetState net) {
            this.settings = settings;
            this.engine = engine;
            this.net = net;
        }

        public void Start() {
            var thread = new Thread(this.Run);
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        void Run() {
            var sentVersion = -1;
            var sentTest = false;
            var lastSend = DateTime.MinValue;
            while (true) {
                try {
                    bool up, onHotspot;
                    lock (this.net) {
                        up = this.net.Wifi == WifiStatus.Connected && this.net.IpAddress.Length > 0;
                        onHotspot = LightLink.IsDuinoHotspot(this.net.WifiSsid);
                    }
                    if (!up) {
                        // A new network gets a new socket (and the Duinos have to answer again).
                        this.Close();
                        this.ForgetAll();
                        this.Publish(DateTime.UtcNow);
                        Thread.Sleep(500);
                        continue;
                    }
                    if (this.socket == null) {
                        this.socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                        try {
                            this.socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
                        }
                        catch (Exception ex) {
                            Debug.WriteLine("Duino link: no broadcast option (" + ex.Message + "), sending anyway");
                        }
                        this.socket.Bind(new IPEndPoint(IPAddress.Any, LightLink.Port));
                    }

                    var now = DateTime.UtcNow;
                    int version;
                    bool test;
                    lock (this.settings) {
                        version = this.settings.Version;
                        test = this.engine.TestPattern;
                    }
                    if (version != sentVersion || test != sentTest || now < lastSend || now >= lastSend.AddMilliseconds(LightLink.SendMs)) {
                        LightLink.Capture(this.settings, this.engine, this.state);
                        this.state.Seq = ++this.seq;
                        var bytes = LightLink.Bytes(LightLink.Encode(this.state));
                        this.socket.SendTo(bytes, 0, bytes.Length, SocketFlags.None, onHotspot ? this.hotspotDuino : this.everyone);
                        lastSend = now;
                        sentVersion = version;
                        sentTest = test;
                    }

                    while (this.socket.Available > 0) {
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        var n = this.socket.ReceiveFrom(this.receive, 0, this.receive.Length, SocketFlags.None, ref from);
                        int ackSeq, ma;
                        string id;
                        // Our own broadcast can come back here too; it isn't an ack, so it is skipped.
                        if (n > 0 && LightLink.DecodeAck(LightLink.Text(this.receive, n), out ackSeq, out ma, out id)) {
                            this.Heard(id, ma, now);
                        }
                    }
                    this.Publish(now);
                }
                catch (Exception ex) {
                    Debug.WriteLine("Duino link: " + ex.GetType().Name + ": " + ex.Message);
                    this.Close();
                    Thread.Sleep(2000);
                }
                Thread.Sleep(LoopMs);
            }
        }

        void Heard(string id, int milliamps, DateTime now) {
            var free = -1;
            var oldest = 0;
            for (var i = 0; i < MaxDuinos; i++) {
                if (this.ids[i] == id) {
                    if (this.heard[i] == DateTime.MinValue) Debug.WriteLine("Duino link: " + id + " up");
                    this.heard[i] = now;
                    this.currents[i] = milliamps;
                    return;
                }
                if (this.ids[i] == null && free < 0) free = i;
                if (this.heard[i] < this.heard[oldest]) oldest = i;
            }
            var slot = free >= 0 ? free : oldest;
            this.ids[slot] = id;
            this.heard[slot] = now;
            this.currents[slot] = milliamps;
            Debug.WriteLine("Duino link: " + id + " up");
        }

        void ForgetAll() {
            for (var i = 0; i < MaxDuinos; i++) {
                this.ids[i] = null;
                this.heard[i] = DateTime.MinValue;
            }
        }

        /// <summary>Counts the Duinos that answered lately and puts the count and their current into NetState.</summary>
        void Publish(DateTime now) {
            var count = 0;
            var milliamps = 0;
            for (var i = 0; i < MaxDuinos; i++) {
                if (this.ids[i] == null || this.heard[i] == DateTime.MinValue) continue;
                if (now >= this.heard[i] && now < this.heard[i].AddMilliseconds(LightLink.LostMs)) {
                    count++;
                    milliamps += this.currents[i];
                }
                else {
                    Debug.WriteLine("Duino link: " + this.ids[i] + " down");
                    this.ids[i] = null;
                    this.heard[i] = DateTime.MinValue;
                }
            }
            lock (this.net) {
                // The current only redraws the screen when it moves by 100 mA or more.
                var changed = this.net.DuinoCount != count || (milliamps + 50) / 100 != (this.net.DuinoMilliamps + 50) / 100;
                if (!changed) return;
                this.net.DuinoCount = count;
                this.net.DuinoMilliamps = milliamps;
                this.net.Version++;
            }
        }

        void Close() {
            if (this.socket == null) return;
            try {
                this.socket.Close();
            }
            catch { }
            this.socket = null;
        }
    }
}
