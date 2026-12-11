using System.Text;

namespace HolidayLights.Lights {
    /// <summary>What the Portal tells the FEZ Duino: everything its strip needs to show the same lights.</summary>
    public class LinkState {
        public int Seq;
        public bool On;
        public int Effect, Color, Brightness, Speed;
        public int Order, Count, PowerLimit;
        public bool Test;
        public long PhaseMs;            // the Portal's animation phase, so both strips move together
    }

    /// <summary>
    /// The link between the FEZ Portal and its FEZ Duinos (shared by both projects; no hardware here,
    /// so the PC preview tests it).
    ///
    /// Normally the Portal and every Duino are on the same Wi-Fi network (your home Wi-Fi). The Portal
    /// broadcasts a UDP packet when the lights change and once a second anyway, every Duino on the
    /// network takes it, and each answers with a short "ack" carrying its id.
    ///
    /// A Duino that doesn't know the home network yet (or can't join it) makes its own hotspot,
    /// "HolidayLights-" + its id (<see cref="HotspotPrefix"/>), at <see cref="DuinoAddress"/>. Tapping
    /// it on the Portal's Wi-Fi page sends it the home network's name and password (a "wifi" packet),
    /// after which it joins that network. With no home network saved, the Portal stays on the hotspot
    /// and sends the lights to that one Duino directly.
    ///
    /// Packets are one line of ASCII text, so they are easy to read in a network capture:
    ///   lights, to the Duinos: HL1 seq on effect color brightness speed order count powerlimit test phase-ms
    ///   its answer:            HL1 ack seq milliamps id
    ///   Wi-Fi, to a hotspot:   HL1 wifi seq ssid-hex password-hex   (UTF-8 bytes as hex, "-" when empty)
    ///   its answer:            HL1 wifiok seq id
    /// Effect numbers are LightSettings' own, so all boards must run the same Lights code (they build
    /// from the same files).
    /// </summary>
    public static class LightLink {
        public const int Port = 47811;

        /// <summary>The Portal's port for setting up a Duino (the lights link keeps <see cref="Port"/>).</summary>
        public const int SetupPort = 47812;

        /// <summary>A Duino's own hotspot: its name starts with this, then the Duino's id.</summary>
        public const string HotspotPrefix = "HolidayLights-";

        /// <summary>The hotspot's WPA2 password (the Portal knows it, so nobody has to type it).</summary>
        public const string HotspotPassword = "happyholidays";

        /// <summary>The Duino on its own hotspot; the Portal gets 192.168.4.2 there.</summary>
        public const string DuinoAddress = "192.168.4.1";

        /// <summary>Where the lights go on a shared network: every device on it.</summary>
        public const string BroadcastAddress = "255.255.255.255";

        public const int MaxSsidBytes = 32, MaxPasswordBytes = 63;
        public const int SendMs = 1000;    // resend this often even when nothing changed
        public const int LostMs = 4000;    // no answer for this long: not linked

        const string Magic = "HL1";
        const int Fields = 12;

        /// <summary>The Portal's lights now (takes lock(settings) itself).</summary>
        public static void Capture(LightSettings settings, LightEngine engine, LinkState s) {
            lock (settings) {
                s.On = settings.On;
                s.Effect = settings.Effect;
                s.Color = settings.Color;
                s.Brightness = settings.Brightness;
                s.Speed = settings.Speed;
                s.Order = settings.Order;
                s.Count = settings.Count;
                s.PowerLimit = settings.PowerLimit;
                s.Test = engine.TestPattern;
            }
            s.PhaseMs = (long)(engine.Phase * 1000);
        }

        /// <summary>Puts received lights into the Duino's settings (takes lock(settings) itself) and lines up the animation.</summary>
        public static void Apply(LinkState s, LightSettings settings, LightEngine engine) {
            lock (settings) {
                if (settings.On != s.On || settings.Effect != s.Effect || settings.Color != s.Color ||
                    settings.Brightness != s.Brightness || settings.Speed != s.Speed || settings.Order != s.Order ||
                    settings.Count != s.Count || settings.PowerLimit != s.PowerLimit) {
                    settings.On = s.On;
                    settings.Effect = s.Effect;
                    settings.Color = s.Color;
                    settings.Brightness = s.Brightness;
                    settings.Speed = s.Speed;
                    settings.Order = s.Order;
                    settings.Count = s.Count;
                    settings.PowerLimit = s.PowerLimit;
                    settings.Version++;
                }
                engine.TestPattern = s.Test;
            }
            engine.SyncPhase(s.PhaseMs / 1000.0);
        }

        public static string Encode(LinkState s) =>
            Magic + " " + s.Seq + " " + (s.On ? 1 : 0) + " " + s.Effect + " " + s.Color + " " + s.Brightness + " " +
            s.Speed + " " + s.Order + " " + s.Count + " " + s.PowerLimit + " " + (s.Test ? 1 : 0) + " " + s.PhaseMs;

        /// <summary>Reads a packet into s; false (s unchanged) when it isn't a valid one.</summary>
        public static bool Decode(string text, LinkState s) {
            if (text == null) return false;
            var parts = text.Trim().Split(' ');
            if (parts.Length != Fields || parts[0] != Magic) return false;
            var v = new int[Fields - 2];
            for (var i = 0; i < v.Length; i++) {
                if (!SettingsFile.ParseInt(parts[i + 1], out v[i])) return false;
            }
            long phase;
            if (!ParseLong(parts[Fields - 1], out phase)) return false;
            int seq = v[0], on = v[1], effect = v[2], color = v[3], brightness = v[4], speed = v[5],
                order = v[6], count = v[7], limit = v[8], test = v[9];
            if (on < 0 || on > 1 || test < 0 || test > 1) return false;
            if (effect < 0 || effect >= LightSettings.EffectNames.Length) return false;
            if (color < LightSettings.CoolWhite || color > 359) return false;
            if (brightness < 0 || brightness > 100 || speed < 0 || speed > 100) return false;
            if (order < 0 || order >= LightSettings.Orders.Length) return false;
            if (count < 1 || count > LightSettings.MaxCount) return false;
            if (limit < LightSettings.MinPowerLimit || limit > LightSettings.MaxPowerLimit) return false;
            s.Seq = seq;
            s.On = on == 1;
            s.Effect = effect;
            s.Color = color;
            s.Brightness = brightness;
            s.Speed = speed;
            s.Order = order;
            s.Count = count;
            s.PowerLimit = limit;
            s.Test = test == 1;
            s.PhaseMs = phase;
            return true;
        }

        public static string EncodeAck(int seq, int milliamps, string id) => Magic + " ack " + seq + " " + milliamps + " " + id;

        /// <summary>True for a Duino's answer; milliamps is its strip's estimated current, id tells Duinos apart.</summary>
        public static bool DecodeAck(string text, out int seq, out int milliamps, out string id) {
            seq = milliamps = 0;
            id = null;
            if (text == null) return false;
            var parts = text.Trim().Split(' ');
            if (parts.Length != 5 || parts[0] != Magic || parts[1] != "ack" || !IsId(parts[4]) ||
                !SettingsFile.ParseInt(parts[2], out seq) || !SettingsFile.ParseInt(parts[3], out milliamps)) return false;
            id = parts[4];
            return true;
        }

        // -- Setting up a Duino ----------------------------------------------------------

        /// <summary>
        /// True for a Duino's own hotspot (tapping it on the Wi-Fi page sets that Duino up). "HolidayLights"
        /// alone is the first version's hotspot: it may still be saved on the Portal, and must never be
        /// taken for the home network.
        /// </summary>
        public static bool IsDuinoHotspot(string ssid) =>
            ssid != null && (ssid == LegacyHotspot || (ssid.Length > HotspotPrefix.Length && ssid.IndexOf(HotspotPrefix) == 0));

        const string LegacyHotspot = "HolidayLights";

        /// <summary>"Duino 0F3C" for its hotspot's name.</summary>
        public static string DuinoName(string hotspot) =>
            hotspot != null && hotspot.Length > HotspotPrefix.Length ? "Duino " + hotspot.Substring(HotspotPrefix.Length) : "The Duino";

        /// <summary>The Duino's hotspot name for its id.</summary>
        public static string HotspotName(string id) => HotspotPrefix + id;

        /// <summary>A Duino's id: 4 hex digits from its chip's unique id.</summary>
        public static string IdFrom(byte[] uniqueId) {
            if (uniqueId == null || uniqueId.Length < 2) return "0000";
            var n = uniqueId.Length;
            return Hex(new byte[] { uniqueId[n - 2], uniqueId[n - 1] });
        }

        static bool IsId(string text) {
            if (text.Length != 4) return false;
            for (var i = 0; i < text.Length; i++) {
                if (HexDigit(text[i]) < 0) return false;
            }
            return true;
        }

        /// <summary>The home network for a Duino. Null when the name or password is too long (or the name empty).</summary>
        public static string EncodeWifi(int seq, string ssid, string password) {
            var name = Encoding.UTF8.GetBytes(ssid ?? "");
            var secret = Encoding.UTF8.GetBytes(password ?? "");
            if (name.Length == 0 || name.Length > MaxSsidBytes || secret.Length > MaxPasswordBytes) return null;
            return Magic + " wifi " + seq + " " + Hex(name) + " " + (secret.Length == 0 ? "-" : Hex(secret));
        }

        public static bool DecodeWifi(string text, out int seq, out string ssid, out string password) {
            seq = 0;
            ssid = password = null;
            if (text == null) return false;
            var parts = text.Trim().Split(' ');
            if (parts.Length != 5 || parts[0] != Magic || parts[1] != "wifi" || !SettingsFile.ParseInt(parts[2], out seq)) return false;
            var name = Unhex(parts[3]);
            var secret = parts[4] == "-" ? new byte[0] : Unhex(parts[4]);
            if (name == null || secret == null || name.Length == 0 || name.Length > MaxSsidBytes || secret.Length > MaxPasswordBytes) return false;
            ssid = Encoding.UTF8.GetString(name, 0, name.Length);
            password = Encoding.UTF8.GetString(secret, 0, secret.Length);
            return true;
        }

        public static string EncodeWifiAck(int seq, string id) => Magic + " wifiok " + seq + " " + id;

        public static bool DecodeWifiAck(string text, out int seq, out string id) {
            seq = 0;
            id = null;
            if (text == null) return false;
            var parts = text.Trim().Split(' ');
            if (parts.Length != 4 || parts[0] != Magic || parts[1] != "wifiok" || !IsId(parts[3]) ||
                !SettingsFile.ParseInt(parts[2], out seq)) return false;
            id = parts[3];
            return true;
        }

        const string HexDigits = "0123456789ABCDEF";

        public static string Hex(byte[] bytes) {
            var chars = new char[bytes.Length * 2];
            for (var i = 0; i < bytes.Length; i++) {
                chars[i * 2] = HexDigits[bytes[i] >> 4];
                chars[i * 2 + 1] = HexDigits[bytes[i] & 15];
            }
            return new string(chars);
        }

        /// <summary>The bytes of a hex string, or null if it isn't one.</summary>
        public static byte[] Unhex(string text) {
            if (text == null || text.Length % 2 != 0) return null;
            var bytes = new byte[text.Length / 2];
            for (var i = 0; i < bytes.Length; i++) {
                int hi = HexDigit(text[i * 2]), lo = HexDigit(text[i * 2 + 1]);
                if (hi < 0 || lo < 0) return null;
                bytes[i] = (byte)(hi * 16 + lo);
            }
            return bytes;
        }

        static int HexDigit(char c) =>
            c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;

        public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

        public static string Text(byte[] bytes, int length) {
            // Only plain ASCII is valid; anything else is not a packet of ours.
            for (var i = 0; i < length; i++) {
                if (bytes[i] < 32 || bytes[i] > 126) return null;
            }
            return Encoding.UTF8.GetString(bytes, 0, length);
        }

        static bool ParseLong(string text, out long value) {
            value = 0;
            var negative = text.Length > 0 && text[0] == '-';
            var start = negative ? 1 : 0;
            if (start >= text.Length || text.Length - start > 18) return false;
            for (var i = start; i < text.Length; i++) {
                var c = text[i];
                if (c < '0' || c > '9') return false;
                value = value * 10 + (c - '0');
            }
            if (negative) value = -value;
            return true;
        }
    }
}
