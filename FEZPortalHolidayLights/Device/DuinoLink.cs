using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HolidayLights.App;
using HolidayLights.Lights;

namespace HolidayLights.Device {
    /// <summary>
    /// Sends the lights to a FEZ Duino running FEZDuinoHolidayLights, so its strip shows the same as the
    /// Portal's (see <see cref="LightLink"/>). The Duino makes its own Wi-Fi hotspot; join it on the
    /// Wi-Fi page like any network. While Wi-Fi is up this thread sends a small UDP packet when the
    /// lights change (at most every 50 ms, so a slider drag follows along) and once a second anyway,
    /// and marks the link up while the Duino answers. Without a Duino it costs one tiny packet a second.
    /// </summary>
    public class DuinoLink {
        const int LoopMs = 50;

        readonly LightSettings settings;
        readonly LightEngine engine;
        readonly NetState net;
        readonly LinkState state = new LinkState();
        readonly byte[] receive = new byte[64];
        readonly EndPoint duino = new IPEndPoint(IPAddress.Parse(LightLink.DuinoAddress), LightLink.Port);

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
            var lastAck = DateTime.MinValue;
            while (true) {
                try {
                    bool up;
                    lock (this.net) up = this.net.Wifi == WifiStatus.Connected && this.net.IpAddress.Length > 0;
                    if (!up) {
                        // A new network gets a new socket (and the Duino has to answer again).
                        this.Close();
                        lastAck = DateTime.MinValue;
                        this.SetLinked(false, 0);
                        Thread.Sleep(500);
                        continue;
                    }
                    if (this.socket == null) {
                        this.socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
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
                        this.socket.SendTo(bytes, 0, bytes.Length, SocketFlags.None, this.duino);
                        lastSend = now;
                        sentVersion = version;
                        sentTest = test;
                    }

                    var milliamps = -1;
                    while (this.socket.Available > 0) {
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        var n = this.socket.ReceiveFrom(this.receive, 0, this.receive.Length, SocketFlags.None, ref from);
                        int ackSeq, ma;
                        if (n > 0 && LightLink.DecodeAck(LightLink.Text(this.receive, n), out ackSeq, out ma)) {
                            lastAck = now;
                            milliamps = ma;
                        }
                    }
                    var linked = lastAck != DateTime.MinValue && now >= lastAck && now < lastAck.AddMilliseconds(LightLink.LostMs);
                    this.SetLinked(linked, milliamps);
                }
                catch (Exception ex) {
                    Debug.WriteLine("Duino link: " + ex.GetType().Name + ": " + ex.Message);
                    this.Close();
                    Thread.Sleep(2000);
                }
                Thread.Sleep(LoopMs);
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

        /// <param name="milliamps">The Duino's latest estimate, or -1 to keep the last one.</param>
        void SetLinked(bool linked, int milliamps) {
            lock (this.net) {
                // The current only redraws the screen when it moves by 100 mA or more.
                var changed = this.net.DuinoLinked != linked ||
                    (milliamps >= 0 && (milliamps + 50) / 100 != (this.net.DuinoMilliamps + 50) / 100);
                if (milliamps >= 0) this.net.DuinoMilliamps = milliamps;
                if (!changed) return;
                if (linked != this.net.DuinoLinked) Debug.WriteLine("Duino link: " + (linked ? "up" : "down"));
                this.net.DuinoLinked = linked;
                this.net.Version++;
            }
        }
    }
}
