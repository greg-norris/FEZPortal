using System;
using System.Drawing;
using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.App {
    /// <summary>Where the settings are kept (the SD card on the Portal, a stand-in in the preview).</summary>
    public interface ISettingsStore {
        bool Present { get; }

        /// <summary>Writes lights.txt; false when there is nowhere to write it.</summary>
        bool Save(string text);
    }

    /// <summary>
    /// The UI: owns the pages, routes touches, draws the live picture of the strip under the status
    /// bar on every page, and saves the settings a couple of seconds after the last change (so
    /// dragging a slider doesn't write the SD card dozens of times).
    /// Timing uses the system clock, which jumps when it is first set from the internet: anything
    /// scheduled too far ahead after a jump back is brought forward.
    /// </summary>
    public class LightsApp {
        public const int StripY = 33, StripH = 14;
        const int StripFrameMs = 125;   // the picture of the strip: 8 a second for 160 LEDs, 4 for 320, leaves time for touch
        const int RowLeds = 160;
        const int SaveDelaySeconds = 2;
        const int TimerCatchUpMinutes = 15;   // a bigger clock jump than this is a new time, not time passing

        public readonly LightSettings Settings;
        public readonly LightEngine Engine;
        public readonly ISettingsStore Store;
        public readonly NetState Net;
        public readonly INetHost Host;
        readonly Canvas canvas;
        readonly int[] stripColors;

        public readonly MainPage Main;
        public readonly SetupPage Setup;
        public readonly HolidaysPage HolidayMenu;
        public readonly ThemesPage ThemeMenu;
        public readonly WifiPage WifiMenu;
        public readonly TimerPage TimerMenu;
        public readonly DaysPage DaysMenu;

        Page current;
        bool dirty = true;
        int savedVersion;
        DateTime saveDue = DateTime.MinValue, nextStrip = DateTime.MinValue;
        DateTime utcNow = DateTime.UtcNow;
        long timerMinute = -1;          // the local minute the timer last looked at (-1: not yet, or no clock)

        public LightsApp(LightSettings settings, LightEngine engine, ISettingsStore store, NetState net, INetHost host, Canvas canvas) {
            this.Settings = settings;
            this.Engine = engine;
            this.Store = store;
            this.Net = net;
            this.Host = host;
            this.canvas = canvas;
            this.stripColors = new int[LightSettings.MaxCount];
            this.savedVersion = settings.Version;
            this.Main = new MainPage(this);
            this.Setup = new SetupPage(this);
            this.HolidayMenu = new HolidaysPage(this);
            this.ThemeMenu = new ThemesPage(this);
            this.WifiMenu = new WifiPage(this);
            this.TimerMenu = new TimerPage(this);
            this.DaysMenu = new DaysPage(this);
            this.current = this.Main;
        }

        public Page Current => this.current;

        // -- Picking a timer's lights ----------------------------------------------------
        // The main, Holidays and theme pages pick the lights for a timer (live on the strip); Done in
        // the status bar keeps them for the timer, and the lights go back to how they were.

        int pickingFor = -1;
        bool pickOn;
        int pickEffect, pickColor, pickBrightness, pickSpeed;

        /// <summary>The timer whose lights are being picked, or -1.</summary>
        public int PickingFor => this.pickingFor;

        /// <summary>Starts picking timer <paramref name="timer"/>'s lights on the main page, from its own lights if it has them.</summary>
        public void StartPicking(int timer) {
            var s = this.Settings;
            lock (s) {
                this.pickOn = s.On;
                this.pickEffect = s.Effect;
                this.pickColor = s.Color;
                this.pickBrightness = s.Brightness;
                this.pickSpeed = s.Speed;
                var t = s.Timer[timer];
                if (t.OwnLights) {
                    s.Effect = t.Effect;
                    s.Color = t.Color;
                    s.Brightness = t.Brightness;
                    s.Speed = t.Speed;
                }
                s.On = true;   // to see them
                s.Version++;
            }
            this.pickingFor = timer;
            this.Show(this.Main);
        }

        /// <summary>Ends picking: <paramref name="keep"/> gives the timer the lights now on. The lights go back
        /// to how they were before, and the Timers page shows again.</summary>
        public void FinishPicking(bool keep) {
            var timer = this.pickingFor;
            if (timer < 0) return;
            this.pickingFor = -1;
            var s = this.Settings;
            lock (s) {
                if (keep) s.UseLightsNow(timer);
                s.On = this.pickOn;
                s.Effect = this.pickEffect;
                s.Color = this.pickColor;
                s.Brightness = this.pickBrightness;
                s.Speed = this.pickSpeed;
                s.Version++;
            }
            this.Show(this.TimerMenu);   // its back arrow still goes where it did before
        }

        public void Show(Page page) {
            // Leaving the lights pages while picking a timer's lights: forget them.
            if (this.pickingFor >= 0 && page != this.Main && page != this.HolidayMenu && page != this.ThemeMenu) this.FinishPicking(false);
            // The Setup page's test pattern runs only while it is open.
            if (page != this.Setup) {
                lock (this.Settings) this.Engine.TestPattern = false;
            }
            this.current = page;
            page.Opened();
            this.dirty = true;
        }

        public void Invalidate() => this.dirty = true;

        /// <summary>The time for the status bar ("7:05 PM" or "19:05"), or "--:--" until the clock is set.</summary>
        public string TimeText() {
            bool known;
            lock (this.Net) known = this.Net.TimeKnown;
            return known ? Clock.ShortTime(Clock.ToLocal(this.utcNow), this.Settings.Use24Hour) : "--:--";
        }

        /// <summary>The local minute the bar should show (changes when the clock ticks over or is set), -1 before it is set.</summary>
        public long MinuteNow {
            get {
                bool known;
                lock (this.Net) known = this.Net.TimeKnown;
                return known ? Clock.ToLocal(this.utcNow).Ticks / TimeSpan.TicksPerMinute + (this.Settings.Use24Hour ? 1L << 40 : 0) : -1;
            }
        }

        /// <summary>The local time now; only meaningful once the clock is set.</summary>
        public DateTime LocalNow => Clock.ToLocal(this.utcNow);

        /// <summary>The local minute now, counted from 1 January 0001 (what the timers work in).</summary>
        public long LocalMinute => this.LocalNow.Ticks / TimeSpan.TicksPerMinute;

        /// <summary>A touch event from <see cref="Device.TouchInput"/>: kind 0 down, 1 move, 2 up.</summary>
        public void Touch(int kind, int x, int y) {
            // Still touching: wait a little longer before saving.
            if (this.saveDue != DateTime.MinValue) this.saveDue = DateTime.UtcNow.AddSeconds(SaveDelaySeconds);
            if (kind == 0) this.current.Down(x, y);
            else if (kind == 1) this.current.Move(x, y);
            else this.current.Up(x, y);
        }

        /// <summary>Redraws what changed and saves pending settings. Call every 20-30 ms.</summary>
        public void Update(DateTime utcNow) {
            this.utcNow = utcNow;
            // After the clock was set back, don't wait for times that were worked out before.
            if (this.nextStrip > utcNow.AddSeconds(5)) this.nextStrip = utcNow;
            if (this.saveDue != DateTime.MinValue && this.saveDue > utcNow.AddSeconds(SaveDelaySeconds + 5)) this.saveDue = utcNow;
            this.RunTimer(utcNow);

            var c = this.canvas;
            if (this.dirty) {
                c.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
                this.current.Draw(c);
                if (this.current.ShowsStrip) this.DrawStrip(c);
                c.Flush();
                this.dirty = false;
                this.nextStrip = utcNow.AddMilliseconds(StripFrameMs);
            }
            else {
                this.current.Frame(c);
                if (utcNow >= this.nextStrip && this.current.ShowsStrip) {
                    this.DrawStrip(c);
                    c.Flush(0, StripY, Theme.ScreenWidth, StripH);
                    this.nextStrip = utcNow.AddMilliseconds(StripFrameMs * ((this.Engine.Count + RowLeds - 1) / RowLeds));
                }
            }
            this.SaveWhenSettled(utcNow);
        }

        /// <summary>
        /// The timers: when the local time reaches a change (a timer's on or off time on one of its days,
        /// or another timer taking over), the lights are put the way the timer in charge says: on, with its
        /// own lights if it has them, or off (see LightSettings.TimerWinner and ApplyTimer). In between, ON /
        /// OFF and the lights stay as they were left, so they can still be changed by hand. When the clock
        /// is first known (at power-up, or once the internet sets it) or jumps (a new time zone), the lights
        /// are put the way the timers say for now, so a power cut over a change doesn't miss it.
        /// </summary>
        void RunTimer(DateTime utcNow) {
            bool known;
            lock (this.Net) known = this.Net.TimeKnown;
            if (!known) {
                this.timerMinute = -1;
                return;
            }
            var minute = Clock.ToLocal(utcNow).Ticks / TimeSpan.TicksPerMinute;   // minutes since 1 Jan 0001, local
            var last = this.timerMinute;
            if (minute == last) return;
            // Set back a little (by the internet time): wait for the clock to catch up, so a change isn't made twice.
            if (last >= 0 && minute < last && last - minute <= TimerCatchUpMinutes) return;
            // While a timer's lights are being picked, wait: the minutes since are looked at afterwards.
            if (this.pickingFor >= 0) return;
            this.timerMinute = minute;

            var s = this.Settings;
            lock (s) {
                if (!s.AnyTimer) return;
                var jumped = last < 0 || minute < last || minute - last > TimerCatchUpMinutes;
                if (!jumped) {
                    // Only when the timer in charge changed since the last look (usually a minute ago).
                    var passed = false;
                    for (var m = last + 1; m <= minute && !passed; m++) passed = s.TimerWinner(m) != s.TimerWinner(m - 1);
                    if (!passed) return;
                }
                if (!s.ApplyTimer(s.TimerWinner(minute))) return;
            }
            this.dirty = true;
        }

        void SaveWhenSettled(DateTime utcNow) {
            var version = this.Settings.Version;
            if (version == this.savedVersion) return;
            if (this.saveDue == DateTime.MinValue) {
                this.saveDue = utcNow.AddSeconds(SaveDelaySeconds);
                return;
            }
            if (utcNow < this.saveDue) return;
            string text;
            lock (this.Settings) text = this.Settings.ToText();
            this.Store.Save(text);
            this.savedVersion = version;
            this.saveDue = DateTime.MinValue;
        }

        /// <summary>
        /// A dot per LED along the top of the screen, showing what the strip shows: one row for up to
        /// 160 LEDs, more rows (one per 160) for longer strips, so the dots stay apart.
        /// </summary>
        void DrawStrip(Canvas c) {
            var count = this.Engine.CopyShown(this.stripColors);
            c.FillRect(Theme.PanelDark, 0, StripY, Theme.ScreenWidth, StripH);
            if (count <= 0) return;
            var rows = (count + RowLeds - 1) / RowLeds;
            var perRow = (count + rows - 1) / rows;
            const int inner = StripH - 4;
            var rowH = (inner - 2 * (rows - 1)) / rows;
            if (rowH < 1) rowH = 1;
            var w = Theme.ScreenWidth / perRow - 1;
            if (w < 1) w = 1;
            var off = Color.FromArgb(32, 44, 84);
            var colors = this.stripColors;
            var lift = Lift;
            var y = StripY + 2;
            var col = 0;
            for (var i = 0; i < count; i++) {
                var rgb = colors[i];
                // Lift dim LEDs a little so the pattern stays visible on the screen.
                var color = rgb == 0 ? off : Color.FromArgb(lift[(rgb >> 16) & 0xFF], lift[(rgb >> 8) & 0xFF], lift[rgb & 0xFF]);
                c.FillRect(color, col * Theme.ScreenWidth / perRow, y, w, rowH);
                if (++col == perRow) {
                    col = 0;
                    y += rowH + 2;
                }
            }
        }

        // Channel level -> level drawn on the screen (dim channels lifted).
        static readonly byte[] Lift = MakeLift();

        static byte[] MakeLift() {
            var table = new byte[256];
            for (var v = 1; v < 256; v++) table[v] = (byte)(40 + v * 215 / 255);
            return table;
        }
    }
}
