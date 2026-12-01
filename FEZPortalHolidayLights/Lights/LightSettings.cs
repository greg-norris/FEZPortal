namespace HolidayLights.Lights {
    /// <summary>
    /// What the strip should do, plus the strip's own setup. The UI thread changes it and the light
    /// thread reads it, both inside lock(settings). Kept in HolidayLights\lights.txt on the SD card so
    /// the lights come back the same after a power cut.
    /// </summary>
    public class LightSettings {
        public const string FileName = "lights.txt";

        // Effects, in the order of the buttons on the main page; the holiday themes follow them
        // (effect MainEffects + i is Holidays.Themes[i]).
        public const int Solid = 0, Rainbow = 1, Chase = 2, Twinkle = 3, Breathe = 4, Comet = 5, Classic = 6;
        public const int MainEffects = 7;
        static readonly string[] MainNames = { "Solid", "Rainbow", "Chase", "Twinkle", "Breathe", "Comet", "Classic" };
        static readonly string[] MainKeys = { "solid", "rainbow", "chase", "twinkle", "breathe", "comet", "classic" };
        public static readonly string[] EffectNames = AllEffects(MainNames, false);
        static readonly string[] EffectKeys = AllEffects(MainKeys, true);

        static string[] AllEffects(string[] main, bool keys) {
            var themes = Holidays.Themes;
            var list = new string[main.Length + themes.Length];
            for (var i = 0; i < main.Length; i++) list[i] = main[i];
            for (var i = 0; i < themes.Length; i++) list[main.Length + i] = keys ? themes[i].Key : themes[i].Name;
            return list;
        }

        public static bool IsHoliday(int effect) => effect >= MainEffects;

        /// <summary>The holiday theme for an effect number (IsHoliday(effect) must be true).</summary>
        public static HolidayTheme ThemeOf(int effect) => Holidays.Themes[effect - MainEffects];

        /// <summary>Effects that use the picked colour (the others bring their own colours).</summary>
        public static bool UsesColor(int effect) =>
            effect == Solid || effect == Chase || effect == Twinkle || effect == Breathe || effect == Comet;

        // The picked colour: a hue (0-359) from the colour bar, or one of the whites.
        public const int WarmWhite = -1, CoolWhite = -2;

        /// <summary>Byte order the strip's chips expect. Most LPD8806 strips are GRB.</summary>
        public static readonly string[] Orders = { "GRB", "RGB", "BRG", "RBG", "GBR", "BGR" };

        public const int MaxCount = 512;
        public const int MinPowerLimit = 250, MaxPowerLimit = 10000, PowerLimitStep = 250;

        public bool On = true;
        public int Effect = Rainbow;
        public int Color = 0;               // hue 0-359, WarmWhite or CoolWhite
        public int Brightness = 40;         // 0-100
        public int Speed = 50;              // 0-100, 50 = normal
        public int Order;                   // index into Orders
        public int Count = 160;
        public int PowerLimit = 1000;       // mA the strip may draw (estimated)

        // The clock in the status bar.
        public bool Use24Hour;              // also switched on the Wi-Fi page
        public bool OffsetAuto = true;      // time zone from the internet address
        public int FixedOffsetSeconds;      // when OffsetAuto is false

        // The timers (Timer page, opened by tapping the time): up to 8, each switched on by itself, with
        // its own days and, optionally, its own lights. In lights.txt: timer=, timer2= ... timer8=.
        public const int MinutesPerDay = 24 * 60;
        public const int Timers = 8;
        public readonly LightTimer[] Timer = new LightTimer[Timers];

        /// <summary>While a timer's own lights are on, that timer (else -1); the lights picked before it
        /// are kept to go back to when it ends.</summary>
        public int PickTimer = -1;
        int savedEffect, savedColor, savedBrightness, savedSpeed;

        public LightSettings() {
            for (var i = 0; i < Timers; i++) this.Timer[i] = new LightTimer(DefaultOn(i), DefaultOff(i));
        }

        // Timer 2 starts as a morning one (6 to 8 AM), the others as evenings (5 to 11 PM).
        static int DefaultOn(int timer) => timer == 1 ? 6 * 60 : 17 * 60;
        static int DefaultOff(int timer) => timer == 1 ? 8 * 60 : 23 * 60;

        /// <summary>Goes up on every change, so the UI knows to redraw and the file to be saved.</summary>
        public int Version;

        SettingsFile file = new SettingsFile(DefaultText);

        public const string DefaultText =
            "# Holiday Lights settings. The Portal saves this file when you change something on the screen.\r\n" +
            "\r\n" +
            "# Number of LEDs: 160 for one 5 m GE32RGB8806A strip, 320 for two joined (also on the Setup page).\r\n" +
            "count=160\r\n" +
            "# Byte order the strip expects: GRB, RGB, BRG, RBG, GBR or BGR (also on the Setup page).\r\n" +
            "order=GRB\r\n" +
            "# Most current the strip may draw, in milliamps. Each LED draws up to 60 mA at full white,\r\n" +
            "# so 160 LEDs can need 9.6 A. Keep this below what your 5 V supply can deliver;\r\n" +
            "# the Portal dims the whole strip when a pattern would draw more.\r\n" +
            "powerlimit=1000\r\n" +
            "\r\n" +
            "# What the lights are doing (restored at power-up).\r\n" +
            "on=yes\r\n" +
            "# solid, rainbow, chase, twinkle, breathe, comet or classic, or a holiday theme such as\r\n" +
            "# christmas-candycane (the README lists them all).\r\n" +
            "effect=rainbow\r\n" +
            "# A hue from 0 to 359 (0 red, 120 green, 240 blue), or warm or white.\r\n" +
            "color=0\r\n" +
            "# 0 to 100\r\n" +
            "brightness=40\r\n" +
            "speed=50\r\n" +
            "\r\n" +
            "# The clock at the top of the screen (set from the internet over Wi-Fi; see wifi.txt).\r\n" +
            "# 12 or 24 hour clock (also on the Wi-Fi page).\r\n" +
            "clock=12\r\n" +
            "# Time zone: auto uses the time zone of your internet address (with daylight saving time).\r\n" +
            "# Or give a fixed offset from UTC in hours, for example utcoffset=-5 or utcoffset=5:30\r\n" +
            "utcoffset=auto\r\n" +
            "\r\n" +
            "# Timers (also on the Timer page: tap the time at the top): timer= and timer2= up to timer8=.\r\n" +
            "# yes or no, then the on and off times (24-hour), days=all, none or e.g. mon,tue,wed,\r\n" +
            "# dates=12-24,12-25 (month-day, every year; it runs on those dates as well as on its days), and\r\n" +
            "# lights=nochange (it turns on whatever is picked) or effect,color,brightness,speed such as\r\n" +
            "# lights=christmas-candycane,0,60,50.\r\n" +
            "timer=no 17:00-23:00 days=all lights=nochange\r\n" +
            "timer2=no 06:00-08:00 days=all lights=nochange\r\n";

        /// <summary>Reads lights.txt (null = use the defaults).</summary>
        public void Load(string text) {
            if (text == null) text = DefaultText;
            var f = new SettingsFile(text);
            this.file = f;
            this.Count = Clamp(f.GetInt("count", 160), 1, MaxCount);
            this.Order = IndexOf(Orders, f.Get("order", "GRB").ToUpper(), 0);
            this.PowerLimit = Clamp(f.GetInt("powerlimit", 1000), MinPowerLimit, MaxPowerLimit);
            this.On = f.Get("on", "yes").ToLower() != "no";
            var effect = f.Get("effect", "rainbow").ToLower();
            if (effect == "candycane") effect = "christmas-candycane";   // on the main page before the holiday pages
            this.Effect = IndexOf(EffectKeys, effect, Rainbow);
            this.Color = ParseColor(f.Get("color", "0"));
            this.Brightness = Clamp(f.GetInt("brightness", 40), 0, 100);
            this.Speed = Clamp(f.GetInt("speed", 50), 0, 100);
            this.Use24Hour = f.Get("clock", "12") == "24";
            int offset;
            this.OffsetAuto = !App.Clock.ParseOffset(f.Get("utcoffset", "auto"), out offset);
            this.FixedOffsetSeconds = this.OffsetAuto ? 0 : offset;
            for (var i = 0; i < Timers; i++) this.LoadTimer(i, f);
            this.LoadPick(f.Get("timerpick", ""));
            this.Version++;
        }

        /// <summary>"yes 17:00-23:00 days=mon,tue dates=12-24 lights=nochange" (a file from before the
        /// days and lights has "timer=yes" with the times on timeron= and timeroff= lines).</summary>
        void LoadTimer(int i, SettingsFile f) {
            var t = this.Timer[i];
            var suffix = TimerSuffix(i);
            t.OnMinute = DefaultOn(i);
            t.OffMinute = DefaultOff(i);
            t.Weekdays = LightTimer.AllDays;
            t.ParseDates("");
            t.OwnLights = false;

            var parts = f.Get("timer" + suffix, "no").Trim().ToLower().Split(' ');
            t.Enabled = parts[0] == "yes";
            if (parts.Length == 1) {
                t.OnMinute = ParseMinute(f.Get("timeron" + suffix, ""), t.OnMinute);
                t.OffMinute = ParseMinute(f.Get("timeroff" + suffix, ""), t.OffMinute);
            }
            for (var k = 1; k < parts.Length; k++) {
                var part = parts[k];
                var eq = part.IndexOf('=');
                if (eq < 0) {
                    var dash = part.IndexOf('-');
                    if (dash > 0) {
                        t.OnMinute = ParseMinute(part.Substring(0, dash), t.OnMinute);
                        t.OffMinute = ParseMinute(part.Substring(dash + 1), t.OffMinute);
                    }
                    continue;
                }
                var key = part.Substring(0, eq);
                var value = part.Substring(eq + 1);
                if (key == "days") t.ParseDays(value);
                else if (key == "dates") t.ParseDates(value);
                else if (key == "lights") this.ParseLights(t, value);
            }
        }

        /// <summary>"nochange", or "effect,color,brightness,speed" for a timer's own lights.</summary>
        void ParseLights(LightTimer t, string text) {
            t.OwnLights = false;
            var parts = text.Split(',');
            if (parts.Length != 4) return;
            var effect = IndexOf(EffectKeys, parts[0], -1);
            int brightness, speed;
            if (effect < 0 || !SettingsFile.ParseInt(parts[2], out brightness) || !SettingsFile.ParseInt(parts[3], out speed)) return;
            t.OwnLights = true;
            t.Effect = effect;
            t.Color = ParseColor(parts[1]);
            t.Brightness = Clamp(brightness, 0, 100);
            t.Speed = Clamp(speed, 0, 100);
        }

        static string LightsText(int effect, int color, int brightness, int speed) =>
            EffectKeys[effect] + "," + ColorText(color) + "," + brightness + "," + speed;

        /// <summary>timerpick= in lights.txt: "3,rainbow,0,40,50" while timer 3's own lights are on.</summary>
        void LoadPick(string text) {
            this.PickTimer = -1;
            var comma = text.IndexOf(',');
            int timer;
            if (comma < 0 || !SettingsFile.ParseInt(text.Substring(0, comma), out timer) || timer < 1 || timer > Timers) return;
            var t = new LightTimer(0, 0);
            this.ParseLights(t, text.Substring(comma + 1));
            if (!t.OwnLights) return;
            this.PickTimer = timer - 1;
            this.savedEffect = t.Effect;
            this.savedColor = t.Color;
            this.savedBrightness = t.Brightness;
            this.savedSpeed = t.Speed;
        }

        static int ParseColor(string text) {
            text = text.ToLower();
            int hue;
            if (text == "warm") return WarmWhite;
            if (text == "white") return CoolWhite;
            return SettingsFile.ParseInt(text, out hue) ? ((hue % 360) + 360) % 360 : 0;
        }

        static string ColorText(int color) => color == WarmWhite ? "warm" : color == CoolWhite ? "white" : color.ToString();

        /// <summary>The lights.txt text for the current settings (the file's comments are kept).</summary>
        public string ToText() {
            var f = this.file;
            f.Set("count", this.Count.ToString());
            f.Set("order", Orders[this.Order]);
            f.Set("powerlimit", this.PowerLimit.ToString());
            f.Set("on", this.On ? "yes" : "no");
            f.Set("effect", EffectKeys[this.Effect]);
            f.Set("color", ColorText(this.Color));
            f.Set("brightness", this.Brightness.ToString());
            f.Set("speed", this.Speed.ToString());
            f.Set("clock", this.Use24Hour ? "24" : "12");
            for (var i = 0; i < Timers; i++) {
                var t = this.Timer[i];
                var suffix = TimerSuffix(i);
                f.Set("timer" + suffix, (t.Enabled ? "yes " : "no ") + MinuteText(t.OnMinute) + "-" + MinuteText(t.OffMinute) + " " +
                    t.DaysSetting() + " lights=" + (t.OwnLights ? LightsText(t.Effect, t.Color, t.Brightness, t.Speed) : "nochange"));
                f.Remove("timeron" + suffix);   // the older format's lines
                f.Remove("timeroff" + suffix);
            }
            if (this.PickTimer >= 0) {
                f.Set("timerpick", (this.PickTimer + 1) + "," + LightsText(this.savedEffect, this.savedColor, this.savedBrightness, this.savedSpeed));
            }
            else {
                f.Remove("timerpick");
            }
            return f.ToText();
        }

        static string TimerSuffix(int timer) => timer == 0 ? "" : (timer + 1).ToString();

        /// <summary>"17:30" (24-hour, as in lights.txt) to minutes after midnight, or the fallback.</summary>
        public static int ParseMinute(string text, int fallback) {
            var colon = text.IndexOf(':');
            int hour, minute;
            if (colon < 0 || !SettingsFile.ParseInt(text.Substring(0, colon), out hour) ||
                !SettingsFile.ParseInt(text.Substring(colon + 1), out minute)) return fallback;
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59) return fallback;
            return hour * 60 + minute;
        }

        /// <summary>True when at least one timer is in use.</summary>
        public bool AnyTimer {
            get {
                for (var i = 0; i < Timers; i++) {
                    if (this.Timer[i].Active) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// The timer in charge at this local minute (minutes since 1 January 0001), or -1 when none has the
        /// lights on. When periods overlap, a timer with its own lights beats one without; otherwise the
        /// period that started last wins (on a tie, the higher-numbered timer).
        /// </summary>
        public int TimerWinner(long minute) {
            var best = -1;
            long bestStart = -1;
            for (var i = 0; i < Timers; i++) {
                var t = this.Timer[i];
                var start = t.StartOfPeriod(minute);
                if (start < 0) continue;
                if (best >= 0) {
                    var b = this.Timer[best];
                    if (b.OwnLights && !t.OwnLights) continue;
                    if (b.OwnLights == t.OwnLights && start < bestStart) continue;
                }
                best = i;
                bestStart = start;
            }
            return best;
        }

        /// <summary>
        /// The next local minute after this one at which the timers change something (the lights go on or
        /// off, or another timer takes over), looking up to 8 days ahead; -1 when there is none.
        /// <paramref name="winner"/> is the timer in charge from then (-1: the lights go off).
        /// </summary>
        public long TimerNext(long minute, out int winner) {
            winner = -1;
            var today = minute / MinutesPerDay;
            for (var d = 0; d <= 8; d++) {
                long best = -1;
                for (var i = 0; i < Timers; i++) {
                    var t = this.Timer[i];
                    if (!t.Active) continue;
                    for (var k = 0; k < 2; k++) {
                        var at = (today + d) * MinutesPerDay + (k == 0 ? t.OnMinute : t.OffMinute);
                        if (at <= minute || (best >= 0 && at >= best)) continue;
                        var w = this.TimerWinner(at);
                        if (w == this.TimerWinner(at - 1)) continue;
                        best = at;
                        winner = w;
                    }
                }
                if (best >= 0) return best;
            }
            return -1;
        }

        /// <summary>
        /// Puts the lights the way a timer says (call inside lock(settings)): on, with the timer's own lights
        /// if it has them (keeping the picked lights to go back to); off when <paramref name="winner"/> is -1.
        /// Returns true when something changed.
        /// </summary>
        public bool ApplyTimer(int winner) {
            var version = this.Version;
            if (winner >= 0 && this.Timer[winner].OwnLights) {
                var t = this.Timer[winner];
                if (this.PickTimer < 0) {
                    this.savedEffect = this.Effect;
                    this.savedColor = this.Color;
                    this.savedBrightness = this.Brightness;
                    this.savedSpeed = this.Speed;
                }
                if (this.PickTimer != winner) {
                    this.PickTimer = winner;
                    this.Version++;
                }
                this.SetLights(t.Effect, t.Color, t.Brightness, t.Speed);
            }
            else {
                this.RestorePick();
            }
            var on = winner >= 0;
            if (this.On != on) {
                this.On = on;
                this.Version++;
            }
            return this.Version != version;
        }

        /// <summary>Back to the lights picked before a timer's own lights, unless they were changed by hand since.</summary>
        void RestorePick() {
            if (this.PickTimer < 0) return;
            var t = this.Timer[this.PickTimer];
            if (this.Effect == t.Effect && this.Color == t.Color && this.Brightness == t.Brightness && this.Speed == t.Speed) {
                this.SetLights(this.savedEffect, this.savedColor, this.savedBrightness, this.savedSpeed);
            }
            this.PickTimer = -1;
            this.Version++;
        }

        void SetLights(int effect, int color, int brightness, int speed) {
            if (this.Effect == effect && this.Color == color && this.Brightness == brightness && this.Speed == speed) return;
            this.Effect = effect;
            this.Color = color;
            this.Brightness = brightness;
            this.Speed = speed;
            this.Version++;
        }

        /// <summary>Gives timer i the lights that are on now (call inside lock(settings)).</summary>
        public void UseLightsNow(int i) {
            var t = this.Timer[i];
            t.OwnLights = true;
            t.Effect = this.Effect;
            t.Color = this.Color;
            t.Brightness = this.Brightness;
            t.Speed = this.Speed;
            this.Version++;
        }

        /// <summary>Minutes after midnight as "17:30".</summary>
        public static string MinuteText(int minute) {
            int h = minute / 60, m = minute % 60;
            return (h < 10 ? "0" : "") + h + ":" + (m < 10 ? "0" : "") + m;
        }

        /// <summary>The picked colour as 0xRRGGBB.</summary>
        public int Rgb => ColorRgb(this.Color);

        public static int ColorRgb(int color) =>
            color == WarmWhite ? 0xFF9A4A : color == CoolWhite ? 0xFFFFFF : Effects.Hue(color);

        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        static int IndexOf(string[] list, string value, int fallback) {
            for (var i = 0; i < list.Length; i++) {
                if (list[i] == value) return i;
            }
            return fallback;
        }
    }
}
