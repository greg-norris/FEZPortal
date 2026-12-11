using System;
using System.Collections;
using System.Text;
using HolidayLights.Lights;

namespace HolidayLights.App {
    public enum WifiStatus { Off, Connecting, Connected, Failed }

    /// <summary>What the Wi-Fi page asks the network thread to do (the Portal's NetService, a stand-in in the preview).</summary>
    public interface INetHost {
        /// <summary>Looks for networks in range (the result arrives in NetState.Scan).</summary>
        void ScanWifi();

        /// <summary>Joins a network; it is saved in wifi.txt once it works.</summary>
        void JoinWifi(string ssid, string password);

        /// <summary>Writes wifi.txt after the saved list or auto-join changed on the Wi-Fi page.</summary>
        void SaveWifi();

        /// <summary>
        /// A FEZ Duino's hotspot was tapped: join it, give that Duino the home network (the first saved
        /// one) and come back. With no home network saved, stay on the hotspot, linked to that Duino.
        /// </summary>
        void SetUpDuino(string hotspot);
    }

    /// <summary>
    /// The Wi-Fi connection and clock, as the screen shows them. The network thread writes it and the
    /// UI thread reads it, both inside lock(net); <see cref="Version"/> goes up on every change so the
    /// status bar and Wi-Fi page know when to redraw.
    /// </summary>
    public class NetState {
        public WifiStatus Wifi = WifiStatus.Off;
        public string WifiSsid = "";
        public string WifiMessage = "Starting Wi-Fi...";
        public string IpAddress = "";
        public int SignalStrength;             // dBm, 0 = unknown

        public string[] Scan = new string[0];   // network names in range, from the last scan
        public bool Scanning;
        public string ScanMessage = "";

        /// <summary>True once the clock has a real time (from the RTC or the internet).</summary>
        public bool TimeKnown;
        public bool TimeSynced;                 // set from the internet at least once
        public string TimeZone = "";            // e.g. "America/New_York" when looked up

        /// <summary>FEZ Duinos answering the lights (on the same network, or the one whose hotspot this is).</summary>
        public int DuinoCount;
        public int DuinoMilliamps;              // their strips' estimated current, added up

        public bool DuinoLinked => this.DuinoCount > 0;

        /// <summary>How setting up a Duino went (shown on the Wi-Fi page for a while); empty when none.</summary>
        public string SetupMessage = "";

        public readonly WifiConfig Config = new WifiConfig();

        public int Version;

        /// <summary>Signal bars for the Wi-Fi icon: 0 when not connected, else 1 to 3.</summary>
        public int Bars => this.Wifi != WifiStatus.Connected ? 0 :
            this.SignalStrength == 0 || this.SignalStrength > -60 ? 3 : this.SignalStrength > -72 ? 2 : 1;
    }

    /// <summary>A saved Wi-Fi network.</summary>
    public class WifiNetwork {
        public readonly string Ssid;
        public readonly string Password;

        /// <summary>A FEZ Duino's own hotspot: set up from the Wi-Fi page, never saved or auto-joined.</summary>
        public bool IsDuino => LightLink.IsDuinoHotspot(this.Ssid);

        public WifiNetwork(string ssid, string password) {
            this.Ssid = ssid;
            this.Password = password ?? "";
        }
    }

    /// <summary>
    /// HolidayLights\wifi.txt: saved networks, most recently used first, in the same format as
    /// PortalDesktop's Portal\wifi.txt (ssid/password, ssid2/password2, ...). The list is replaced,
    /// never changed in place, so the network thread can keep using a list it already has.
    /// </summary>
    public class WifiConfig {
        public const string FileName = "wifi.txt";
        public const int MaxNetworks = 8;

        const string Header =
            "# Wi-Fi networks Holiday Lights can join, most recently used first (up to 8).\r\n" +
            "# You can also pick one on the Portal: tap the Wi-Fi icon at the top.\r\n" +
            "# More by hand: ssid2=Name and password2=secret, then ssid3/password3 and so on.\r\n";
        const string AutoJoinComment =
            "# yes: when the Wi-Fi is lost, join whichever saved network is in range.\r\n" +
            "# no: only ever join the first network above.\r\n";

        /// <summary>Written to a card that has no wifi.txt (and no PortalDesktop one to copy).</summary>
        public const string DefaultText =
            Header +
            "ssid=\r\n" +
            "password=\r\n" +
            AutoJoinComment +
            "autojoin=yes\r\n";

        public ArrayList Networks = new ArrayList();
        public bool AutoJoin = true;

        public void Load(string text) {
            var f = new SettingsFile(text);
            var list = new ArrayList();
            for (var i = 1; i <= MaxNetworks; i++) {
                var suffix = i == 1 ? "" : i.ToString();
                var ssid = f.Get("ssid" + suffix, "");
                if (ssid.Length == 0 || Find(list, ssid) != null) continue;
                list.Add(new WifiNetwork(ssid, f.Get("password" + suffix, "")));
            }
            this.Networks = list;
            this.AutoJoin = f.Get("autojoin", "yes").ToLower() != "no";
        }

        public WifiNetwork Find(string ssid) => Find(this.Networks, ssid);

        static WifiNetwork Find(ArrayList list, string ssid) {
            foreach (WifiNetwork n in list) {
                if (n.Ssid == ssid) return n;
            }
            return null;
        }

        /// <summary>The network a Duino should join: the first saved one that isn't a Duino's hotspot (null if none).</summary>
        public WifiNetwork Home {
            get {
                foreach (WifiNetwork n in this.Networks) {
                    if (!n.IsDuino) return n;
                }
                return null;
            }
        }

        /// <summary>Puts a network at the top of the saved list (not a Duino's hotspot). Returns true when the list changed.</summary>
        public bool Remember(string ssid, string password) {
            if (LightLink.IsDuinoHotspot(ssid)) return false;
            var first = this.Networks.Count > 0 ? (WifiNetwork)this.Networks[0] : null;
            if (first != null && first.Ssid == ssid && first.Password == password) return false;
            var list = new ArrayList();
            list.Add(new WifiNetwork(ssid, password));
            foreach (WifiNetwork n in this.Networks) {
                if (n.Ssid != ssid && list.Count < MaxNetworks) list.Add(n);
            }
            this.Networks = list;
            return true;
        }

        public void Forget(string ssid) {
            var list = new ArrayList();
            foreach (WifiNetwork n in this.Networks) {
                if (n.Ssid != ssid) list.Add(n);
            }
            this.Networks = list;
        }

        public string ToText() {
            var sb = new StringBuilder();
            sb.Append(Header);
            for (var i = 0; i < this.Networks.Count; i++) {
                var n = (WifiNetwork)this.Networks[i];
                var suffix = i == 0 ? "" : (i + 1).ToString();
                sb.Append("ssid").Append(suffix).Append("=").Append(n.Ssid).Append("\r\n");
                sb.Append("password").Append(suffix).Append("=").Append(n.Password).Append("\r\n");
            }
            if (this.Networks.Count == 0) sb.Append("ssid=\r\npassword=\r\n");
            sb.Append(AutoJoinComment);
            sb.Append("autojoin=").Append(this.AutoJoin ? "yes" : "no").Append("\r\n");
            return sb.ToString();
        }
    }

    /// <summary>
    /// Local time. The system clock runs in UTC (from the RTC and internet time); local time adds the
    /// time zone's offset, looked up from the internet address (with daylight saving time) or fixed
    /// in lights.txt.
    /// </summary>
    public static class Clock {
        static int offsetSeconds;

        /// <summary>Seconds to add to UTC for local time.</summary>
        public static int OffsetSeconds {
            get => offsetSeconds;
            set => offsetSeconds = value;
        }

        public static DateTime ToLocal(DateTime utc) => utc.AddSeconds(offsetSeconds);

        static string Two(int v) => v < 10 ? "0" + v : v.ToString();

        /// <summary>"7:05 PM" or "19:05".</summary>
        public static string ShortTime(DateTime t, bool use24h) {
            if (use24h) return Two(t.Hour) + ":" + Two(t.Minute);
            var h = t.Hour % 12;
            if (h == 0) h = 12;
            return h + ":" + Two(t.Minute) + (t.Hour < 12 ? " AM" : " PM");
        }

        /// <summary>"New York" from "America/New_York" (by hand: no string.Replace on the Portal).</summary>
        public static string ZoneCity(string zone) {
            var slash = zone.LastIndexOf('/');
            var chars = zone.Substring(slash + 1).ToCharArray();
            for (var i = 0; i < chars.Length; i++) {
                if (chars[i] == '_') chars[i] = ' ';
            }
            return new string(chars);
        }

        /// <summary>"UTC-05:00".</summary>
        public static string UtcOffset(int seconds) {
            var sign = seconds < 0 ? "-" : "+";
            if (seconds < 0) seconds = -seconds;
            return "UTC" + sign + Two(seconds / 3600) + ":" + Two(seconds / 60 % 60);
        }

        /// <summary>
        /// A fixed offset from lights.txt in hours: "-5", "5.5" or "5:30" (also "+5:45"). False when
        /// it isn't one (then "auto" is used).
        /// </summary>
        public static bool ParseOffset(string text, out int seconds) {
            seconds = 0;
            if (text == null) return false;
            text = text.Trim();
            if (text.Length == 0) return false;
            var negative = text[0] == '-';
            if (text[0] == '-' || text[0] == '+') text = text.Substring(1);
            var sep = text.IndexOf(':');
            if (sep < 0) sep = text.IndexOf('.');
            int hours, minutes = 0;
            if (sep < 0) {
                if (!SettingsFile.ParseInt(text, out hours)) return false;
            }
            else {
                int part;
                if (!SettingsFile.ParseInt(text.Substring(0, sep), out hours)) return false;
                var rest = text.Substring(sep + 1);
                if (rest.Length == 0 || !SettingsFile.ParseInt(rest, out part) || part < 0) return false;
                if (text[sep] == ':') minutes = part;
                else minutes = rest.Length == 1 ? part * 6 : rest.Length == 2 ? part * 60 / 100 : -1;   // .5 = 30 min, .75 = 45 min
            }
            if (hours < 0 || hours > 14 || minutes < 0 || minutes > 59) return false;
            seconds = (hours * 3600 + minutes * 60) * (negative ? -1 : 1);
            return true;
        }
    }
}
