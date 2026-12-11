using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HolidayLights.App;
using HolidayLights.Lights;

namespace HolidayLights.Device {
    /// <summary>
    /// The network thread (like PortalDesktop's data service, but only for the clock): joins a saved
    /// Wi-Fi network, sets the clock from an internet time server, and looks up the time zone from the
    /// internet address. Results go into <see cref="NetState"/> for the status bar and Wi-Fi page.
    /// It mostly waits (on Wi-Fi joins, DNS and the time server), so it costs the lights little CPU.
    /// It also sets up FEZ Duinos: joins a Duino's hotspot, hands it the home network and comes back.
    /// </summary>
    public class NetService : INetHost {
        const int TimeSyncHours = 6;
        const int ZoneHours = 12;
        const int RetrySeconds = 60;
        const string TimeServer = "pool.ntp.org";
        const string ZoneFile = "timezone.txt";   // the last looked-up offset, so the clock is right before Wi-Fi is up

        /// <summary>ip-api.com: free, no key, plain HTTP. Gives the time zone of the public IP address.</summary>
        const string ZoneUrl = "http://ip-api.com/json/?fields=status,message,timezone,offset";

        readonly NetState net;
        readonly Storage storage;
        readonly LightSettings settings;
        readonly Wifi wifi;

        volatile bool scanRequested;
        volatile WifiNetwork joinRequested;     // a network picked on the Wi-Fi page
        volatile string setupRequested;         // a Duino's hotspot picked on the Wi-Fi page
        string stayHotspot;                     // with no home network: the Duino hotspot to stay on
        DateTime setupShownUntil;
        int setupSeq;
        DateTime nextTime, nextZone, nextSignal;
        int autoJoinIndex;                      // round robin over saved networks when scanning fails

        public NetService(NetState net, Storage storage, LightSettings settings) {
            this.net = net;
            this.storage = storage;
            this.settings = settings;
            this.wifi = new Wifi(net);
        }

        /// <summary>
        /// Before the threads start: the clock from the RTC, the time zone, and the saved networks
        /// (copied from PortalDesktop's Portal\wifi.txt the first time, if that card has one).
        /// </summary>
        public void Load() {
            var known = TimeSync.LoadFromRtc();

            var text = this.storage.ReadText(WifiConfig.FileName);
            if (text == null && this.storage.Present) {
                text = this.storage.ReadText("Portal", WifiConfig.FileName);
                var copy = new WifiConfig();
                if (text != null) {
                    copy.Load(text);
                    Debug.WriteLine("Wi-Fi: " + copy.Networks.Count + " network(s) from Portal\\wifi.txt");
                }
                this.storage.WriteText(WifiConfig.FileName, text != null ? copy.ToText() : WifiConfig.DefaultText);
            }

            bool auto;
            int fixedOffset;
            lock (this.settings) {
                auto = this.settings.OffsetAuto;
                fixedOffset = this.settings.FixedOffsetSeconds;
            }
            lock (this.net) {
                if (text != null) this.net.Config.Load(text);
                this.net.TimeKnown = known;
                if (!auto) {
                    Clock.OffsetSeconds = fixedOffset;
                }
                else {
                    var zone = new SettingsFile(this.storage.ReadText(ZoneFile));
                    int offset;
                    if (SettingsFile.ParseInt(zone.Get("offset", ""), out offset)) Clock.OffsetSeconds = offset;
                    this.net.TimeZone = zone.Get("timezone", "");
                }
                this.net.Version++;
            }
        }

        public void Start() {
            new Thread(this.Run).Start();
        }

        // -- INetHost (called from the UI thread) ----------------------------------

        public void ScanWifi() {
            lock (this.net) {
                this.net.Scanning = true;
                this.net.ScanMessage = "";
                this.net.Version++;
            }
            this.scanRequested = true;
        }

        public void JoinWifi(string ssid, string password) => this.joinRequested = new WifiNetwork(ssid, password);

        public void SetUpDuino(string hotspot) => this.setupRequested = hotspot;

        public void SaveWifi() {
            string text;
            lock (this.net) text = this.net.Config.ToText();
            this.storage.WriteText(WifiConfig.FileName, text);
        }

        // -- Thread ------------------------------------------------------------------

        void Run() {
            while (true) {
                try {
                    // Requests from the Wi-Fi page come first.
                    this.ExpireSetupMessage();
                    var join = this.joinRequested;
                    if (join != null) {
                        this.joinRequested = null;
                        if (this.Join(join, true)) continue;
                        this.Wait(5000);   // leave "Can't join ..." up for a moment before falling back
                        continue;
                    }
                    var duino = this.setupRequested;
                    if (duino != null) {
                        this.setupRequested = null;
                        this.SetUp(duino);
                        continue;
                    }
                    if (this.scanRequested) {
                        this.scanRequested = false;
                        this.ScanNow();
                        continue;
                    }

                    if (!this.wifi.Connected) {
                        if (!this.AutoJoin()) this.Wait(15000);
                        continue;
                    }
                    this.Step();
                }
                catch (Exception ex) {
                    Debug.WriteLine("Net: " + ex.GetType().Name + ": " + ex.Message);
                }
                this.Wait(1000);
            }
        }

        /// <summary>Sleeps, but wakes early for a request from the Wi-Fi page.</summary>
        void Wait(int ms) {
            for (var waited = 0; waited < ms && this.joinRequested == null && this.setupRequested == null && !this.scanRequested; waited += 100) {
                Thread.Sleep(100);
            }
        }

        /// <summary>Does the most urgent piece of work, one request at most.</summary>
        void Step() {
            var now = DateTime.UtcNow;
            if (now >= this.nextTime) { this.SyncTime(); return; }
            bool auto;
            lock (this.settings) auto = this.settings.OffsetAuto;
            if (auto && now >= this.nextZone) { this.UpdateZone(); return; }
            if (now >= this.nextSignal) {
                this.wifi.UpdateSignal();
                this.nextSignal = now.AddSeconds(30);
            }
        }

        void ResetSchedule() {
            var now = DateTime.UtcNow;
            this.nextTime = this.nextZone = this.nextSignal = now;
        }

        // -- Wi-Fi -------------------------------------------------------------------

        /// <summary>
        /// Picks a saved network and joins it: the first one, or with auto-join on, the first saved
        /// network a scan finds in range (taking turns through them if scanning doesn't work).
        /// </summary>
        bool AutoJoin() {
            System.Collections.ArrayList saved;
            bool autoJoin;
            lock (this.net) {
                saved = this.net.Config.Networks;
                autoJoin = this.net.Config.AutoJoin;
            }
            if (saved.Count == 0) {
                // No home network: back to the Duino hotspot the Portal was linked to, if any.
                var hotspot = this.stayHotspot;
                if (hotspot != null) return this.wifi.Connect(hotspot, LightLink.HotspotPassword);
                this.SetStatus(WifiStatus.Off, "No Wi-Fi network set up");
                return false;
            }

            var pick = (WifiNetwork)saved[0];
            if (autoJoin && saved.Count > 1) {
                var seen = this.ScanNow();
                if (seen != null) {
                    pick = null;
                    foreach (WifiNetwork n in saved) {
                        if (Contains(seen, n.Ssid)) { pick = n; break; }
                    }
                    if (pick == null) {
                        this.SetStatus(WifiStatus.Failed, "No saved network in range");
                        return false;
                    }
                }
                else {
                    pick = (WifiNetwork)saved[this.autoJoinIndex++ % saved.Count];
                }
            }
            return this.Join(pick, false);
        }

        /// <summary>Joins a network and moves it to the top of the saved list.</summary>
        bool Join(WifiNetwork network, bool requested) {
            if (!this.wifi.Connect(network.Ssid, network.Password)) return false;
            this.stayHotspot = null;

            string text = null;
            lock (this.net) {
                if (this.net.Config.Remember(network.Ssid, network.Password)) text = this.net.Config.ToText();
                this.net.Version++;
            }
            if (text != null && !this.storage.WriteText(WifiConfig.FileName, text) && requested) {
                Debug.WriteLine("Wi-Fi: joined " + network.Ssid + " but couldn't save it (no SD card?)");
            }
            this.ResetSchedule();
            return true;
        }

        /// <summary>Scans and publishes the result; returns the names seen, or null if the scan failed.</summary>
        string[] ScanNow() {
            lock (this.net) {
                this.net.Scanning = true;
                this.net.Version++;
            }
            string[] seen = null;
            var message = "";
            try {
                seen = this.wifi.Scan();
                if (seen.Length == 0) message = "No networks found";
            }
            catch (Exception ex) {
                Debug.WriteLine("Wi-Fi scan: " + ex.Message);
                message = "Scan failed: " + ex.Message;
            }
            lock (this.net) {
                if (seen != null) this.net.Scan = seen;
                this.net.Scanning = false;
                this.net.ScanMessage = message;
                this.net.Version++;
            }
            return seen;
        }

        static bool Contains(string[] names, string name) {
            foreach (var n in names) {
                if (n == name) return true;
            }
            return false;
        }

        void SetStatus(WifiStatus status, string message) {
            lock (this.net) {
                this.net.Wifi = status;
                this.net.WifiMessage = message;
                this.net.Version++;
            }
        }

        // -- Setting up a FEZ Duino -------------------------------------------------------

        const int SetupSendMs = 500, SetupWaitMs = 10000;

        /// <summary>
        /// Joins a Duino's hotspot and gives it the home network (the first saved one), then goes back
        /// to the home network. With no home network saved it stays on the hotspot: that one Duino
        /// then gets the lights directly.
        /// </summary>
        void SetUp(string hotspot) {
            WifiNetwork home;
            lock (this.net) home = this.net.Config.Home;

            if (home == null) {
                this.stayHotspot = hotspot;
                this.ShowSetup(this.wifi.Connect(hotspot, LightLink.HotspotPassword)
                    ? "Linked to this Duino only (no home Wi-Fi saved)"
                    : "Can't join " + hotspot);
                return;
            }

            var packet = LightLink.EncodeWifi(++this.setupSeq, home.Ssid, home.Password);
            if (packet == null) {
                this.ShowSetup("The name or password of " + home.Ssid + " is too long for a Duino");
                return;
            }

            string result;
            var name = LightLink.DuinoName(hotspot);
            this.ShowSetup("Setting up " + name + "...");
            if (!this.wifi.Connect(hotspot, LightLink.HotspotPassword)) {
                result = "Can't join " + name + "'s hotspot";
            }
            else {
                this.ShowSetup("Giving " + name + " " + home.Ssid + "...");
                result = this.Hand(packet, this.setupSeq)
                    ? name + " joins " + home.Ssid + " in about 30 s"
                    : name + " didn't answer";
            }
            this.ShowSetup(result);
            Debug.WriteLine("Duino setup: " + result);

            // Back to the home network (if this fails, auto-join keeps trying as usual).
            this.Join(home, false);
        }

        /// <summary>Sends the "wifi" packet to the Duino until it answers (true) or about 10 seconds pass.</summary>
        bool Hand(string packet, int seq) {
            var bytes = LightLink.Bytes(packet);
            var reply = new byte[64];
            var duino = new IPEndPoint(IPAddress.Parse(LightLink.DuinoAddress), LightLink.Port);
            Socket socket = null;
            try {
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(IPAddress.Any, LightLink.SetupPort));
                for (var waited = 0; waited < SetupWaitMs; waited += SetupSendMs) {
                    socket.SendTo(bytes, 0, bytes.Length, SocketFlags.None, duino);
                    for (var i = 0; i < SetupSendMs / 50; i++) {
                        Thread.Sleep(50);
                        while (socket.Available > 0) {
                            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            var n = socket.ReceiveFrom(reply, 0, reply.Length, SocketFlags.None, ref from);
                            int ackSeq;
                            string id;
                            if (n > 0 && LightLink.DecodeWifiAck(LightLink.Text(reply, n), out ackSeq, out id) && ackSeq == seq) return true;
                        }
                    }
                }
                return false;
            }
            catch (Exception ex) {
                Debug.WriteLine("Duino setup: " + ex.Message);
                return false;
            }
            finally {
                if (socket != null) {
                    try { socket.Close(); } catch { }
                }
            }
        }

        void ShowSetup(string message) {
            this.setupShownUntil = DateTime.UtcNow.AddSeconds(60);
            lock (this.net) {
                this.net.SetupMessage = message;
                this.net.Version++;
            }
        }

        void ExpireSetupMessage() {
            var now = DateTime.UtcNow;
            if (now < this.setupShownUntil && now >= this.setupShownUntil.AddSeconds(-61)) return;
            lock (this.net) {
                if (this.net.SetupMessage.Length == 0) return;
                this.net.SetupMessage = "";
                this.net.Version++;
            }
        }

        // -- Time ----------------------------------------------------------------------

        void SyncTime() {
            var before = DateTime.UtcNow;
            try {
                var utc = TimeSync.SyncFromNetwork(TimeServer);
                lock (this.net) {
                    this.net.TimeKnown = true;
                    this.net.TimeSynced = true;
                    this.net.Version++;
                }
                // The schedule is kept in clock time; after a big jump start it over.
                var jump = (utc - before).Ticks / TimeSpan.TicksPerSecond;
                if (jump > 60 || jump < -60) this.ResetSchedule();
                this.nextTime = utc.AddHours(TimeSyncHours);
            }
            catch (Exception ex) {
                Debug.WriteLine("Time: " + ex.Message);
                this.nextTime = DateTime.UtcNow.AddSeconds(RetrySeconds);
            }
        }

        /// <summary>The time zone (with daylight saving time) of the internet address.</summary>
        void UpdateZone() {
            try {
                var json = HttpGet(ZoneUrl);
                if (JsonString(json, "status") != "success") throw new Exception(JsonString(json, "message") ?? "lookup failed");
                int offset;
                if (!JsonInt(json, "offset", out offset)) throw new Exception("no offset in the answer");
                var zone = JsonString(json, "timezone") ?? "";
                lock (this.net) {
                    Clock.OffsetSeconds = offset;
                    this.net.TimeZone = zone;
                    this.net.Version++;
                }
                var f = new SettingsFile("# The time zone last looked up from the internet (used until Wi-Fi is up).\r\n");
                f.Set("timezone", zone);
                f.Set("offset", offset.ToString());
                this.storage.WriteText(ZoneFile, f.ToText());
                Debug.WriteLine("Time zone: " + zone + " " + Clock.UtcOffset(offset));
                this.nextZone = DateTime.UtcNow.AddHours(ZoneHours);
            }
            catch (Exception ex) {
                Debug.WriteLine("Time zone: " + ex.Message);
                this.nextZone = DateTime.UtcNow.AddSeconds(RetrySeconds * 5);
            }
        }

        static readonly byte[] buffer = new byte[1024];

        /// <summary>A small plain-HTTP GET (the answer here is under 100 bytes).</summary>
        static string HttpGet(string url) {
            var request = (HttpWebRequest)WebRequest.Create(url);
            try {
                request.KeepAlive = false;
                request.Timeout = 15000;
                request.ReadWriteTimeout = 10000;
                request.UserAgent = "HolidayLights/1.0";
                using (var response = (HttpWebResponse)request.GetResponse()) {
                    var status = (int)response.StatusCode;
                    var total = 0;
                    using (var stream = response.GetResponseStream()) {
                        int read;
                        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
                    }
                    if (status < 200 || status > 299) throw new Exception("HTTP " + status);
                    return Encoding.UTF8.GetString(buffer, 0, total);
                }
            }
            finally {
                request.Dispose();
            }
        }

        /// <summary>The text of "name":"value" in a flat JSON object, or null.</summary>
        static string JsonString(string json, string name) {
            var start = ValueStart(json, name);
            if (start < 0 || start >= json.Length || json[start] != '"') return null;
            var end = json.IndexOf('"', start + 1);
            return end < 0 ? null : json.Substring(start + 1, end - start - 1);
        }

        /// <summary>The whole number of "name":-18000 in a flat JSON object.</summary>
        static bool JsonInt(string json, string name, out int value) {
            value = 0;
            var start = ValueStart(json, name);
            if (start < 0) return false;
            var end = start;
            while (end < json.Length && (json[end] == '-' || (json[end] >= '0' && json[end] <= '9'))) end++;
            return end > start && SettingsFile.ParseInt(json.Substring(start, end - start), out value);
        }

        static int ValueStart(string json, string name) {
            var key = json.IndexOf("\"" + name + "\"");
            if (key < 0) return -1;
            var colon = json.IndexOf(':', key + name.Length + 2);
            if (colon < 0) return -1;
            var i = colon + 1;
            while (i < json.Length && (json[i] == ' ' || json[i] == '\t')) i++;
            return i;
        }
    }
}
