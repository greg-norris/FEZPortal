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
    /// The link between the FEZ Portal and the FEZ Duino (shared by both projects; no hardware here,
    /// so the PC preview tests it). The Duino runs a Wi-Fi hotspot at <see cref="DuinoAddress"/>; once
    /// the Portal has joined it, the Portal sends a UDP packet to the Duino when the lights change and
    /// once a second anyway, and the Duino answers each with a short "ack".
    ///
    /// Packets are one line of text, so they are easy to read in a network capture:
    ///   to the Duino:  HL1 seq on effect color brightness speed order count powerlimit test phase-ms
    ///   to the Portal: HL1 ack seq milliamps
    /// Effect numbers are LightSettings' own, so both boards must run the same Lights code (they build
    /// from the same files).
    /// </summary>
    public static class LightLink {
        public const int Port = 47811;
        public const string DuinoAddress = "192.168.4.1";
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

        public static string EncodeAck(int seq, int milliamps) => Magic + " ack " + seq + " " + milliamps;

        /// <summary>True for a Duino's answer; milliamps is its strip's estimated current.</summary>
        public static bool DecodeAck(string text, out int seq, out int milliamps) {
            seq = milliamps = 0;
            if (text == null) return false;
            var parts = text.Trim().Split(' ');
            return parts.Length == 4 && parts[0] == Magic && parts[1] == "ack" &&
                SettingsFile.ParseInt(parts[2], out seq) && SettingsFile.ParseInt(parts[3], out milliamps);
        }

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
