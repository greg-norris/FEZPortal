using System.Drawing;
using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.App {
    /// <summary>
    /// One full-screen page. Everything runs on the UI thread; settings are changed through
    /// <see cref="Change"/> so the light thread sees whole changes.
    /// </summary>
    public abstract class Page {
        protected readonly LightsApp App;

        protected Page(LightsApp app) {
            this.App = app;
        }

        protected LightSettings Settings => this.App.Settings;

        /// <summary>Called when the page is shown.</summary>
        public virtual void Opened() { }

        /// <summary>False while the page needs the space under the status bar (the Wi-Fi keyboard).</summary>
        public virtual bool ShowsStrip => true;

        /// <summary>Draws the whole page (the app flushes the screen afterwards).</summary>
        public abstract void Draw(Canvas c);

        /// <summary>On every pass of the UI loop: redraw and flush whatever changed.</summary>
        public virtual void Frame(Canvas c) { }

        public virtual void Down(int x, int y) { }
        public virtual void Move(int x, int y) { }
        public virtual void Up(int x, int y) { }

        /// <summary>Marks a settings change (call inside lock(Settings) after changing a field).</summary>
        protected void Changed() => this.Settings.Version++;

        protected static bool Inside(int x, int y, int left, int top, int width, int height) =>
            x >= left && x < left + width && y >= top && y < top + height;

        /// <summary>A rounded button: yellow when selected, blue otherwise.</summary>
        protected static void Button(Canvas c, int x, int y, int w, int h, string label, bool selected, UiFont font) {
            c.FillRoundRect(selected ? Theme.Accent : Theme.Panel, x, y, w, h, Theme.Radius);
            c.DrawTextCentered(label, font, selected ? Theme.PanelDark : Theme.White, x + w / 2, y + (h - c.LineHeight(font)) / 2);
        }

        /// <summary>A small pill-shaped button for the status bar.</summary>
        protected static void BarButton(Canvas c, int x, int w, string label, Color bg, Color fg) {
            c.FillRoundRect(bg, x, 4, w, Theme.BarHeight - 8, 7);
            c.DrawTextCentered(label, UiFont.Small, fg, x + w / 2, 4 + (Theme.BarHeight - 8 - c.LineHeight(UiFont.Small)) / 2);
        }

        // -- Status bar: title (with a back arrow on inner pages), the estimated current, the time and
        //    Wi-Fi, ON / OFF ---------------------------------------------------------------------------

        protected const int PowerX = 406, PowerW = 66, BackW = 150;

        /// <summary>Done, while picking a timer's lights (where the main page has Setup).</summary>
        protected const int DoneX = 250, DoneW = 50;

        /// <summary>While picking a timer's lights: keeps them for the timer when x is on Done; true if it was.</summary>
        protected bool DoneTap(int x) {
            if (this.App.PickingFor < 0 || x < DoneX - 6 || x >= DoneX + DoneW + 3) return false;
            this.App.FinishPicking(true);
            return true;
        }

        /// <summary>Right edge of the Wi-Fi icon, left of ON / OFF; the time sits left of the icon.</summary>
        protected const int ClockRight = PowerX - 8;

        int drawnMilliamps = -1;
        bool drawnLimited;
        bool drawnOn;
        long drawnMinute = -1;
        int drawnNet = -1;
        int clockLeft = Theme.ScreenWidth, clockSplit, clockRight;

        protected void DrawBar(Canvas c, string title, bool back) => this.DrawBar(c, title, back, null);

        /// <param name="status">Shown in yellow after the title instead of the estimated current (null: the current).</param>
        protected void DrawBar(Canvas c, string title, bool back, string status) {
            var s = this.Settings;
            c.FillRect(Theme.PanelDark, 0, 0, Theme.ScreenWidth, Theme.BarHeight);
            var x = DrawTitle(c, title, back);

            // Estimated current, in yellow while the power limit is dimming the strip.
            int milliamps, wanted;
            lock (this.App.Engine) {
                milliamps = this.App.Engine.Milliamps;
                wanted = this.App.Engine.WantedMilliamps;
            }
            var limited = wanted > milliamps + 5;
            x += c.MeasureText(title, UiFont.Large) + 12;
            var picking = this.App.PickingFor;
            if (picking >= 0) {
                // Picking a timer's lights: say which timer, and Done (where the main page has Setup).
                c.DrawText(c.Ellipsize("for timer " + (picking + 1), UiFont.Small, DoneX - 6 - x), UiFont.Small, Theme.Accent, x, 9);
                BarButton(c, DoneX, DoneW, "Done", Theme.Accent, Theme.PanelDark);
            }
            else if (status != null) {
                c.DrawText(c.Ellipsize(status, UiFont.Small, ClockRight - 100 - x), UiFont.Small, Theme.Accent, x, 9);
            }
            else {
                var text = !s.On ? "Off" : limited ? "Limited to " + Amps(s.PowerLimit) : "About " + Amps(milliamps);
                c.DrawText(text, UiFont.Small, limited && s.On ? Theme.Accent : Theme.TextMuted, x, 9);
            }
            this.drawnMilliamps = milliamps;
            this.drawnLimited = limited;
            this.drawnOn = s.On;

            this.DrawClock(c, ClockRight);
            if (s.On) BarButton(c, PowerX, PowerW, "ON", Theme.Up, Theme.PanelDark);
            else BarButton(c, PowerX, PowerW, "OFF", Theme.PanelLight, Theme.TextDim);
        }

        /// <summary>The back arrow (on inner pages) and the title; returns where the text after it starts.</summary>
        protected static int DrawTitle(Canvas c, string title, bool back) {
            var x = 10;
            if (back) {
                c.ThickLine(Theme.Accent, 18, 8, 11, 15, 3);
                c.ThickLine(Theme.Accent, 11, 15, 18, 22, 3);
                x = 28;
            }
            c.DrawText(title, UiFont.Large, Theme.White, x, 6);
            return x;
        }

        /// <summary>
        /// The time and the Wi-Fi icon, ending at <paramref name="right"/> (like PortalDesktop's status
        /// bar). Tapping the time opens the Timer page, the icon the Wi-Fi page (see <see cref="ClockTap"/>).
        /// </summary>
        protected void DrawClock(Canvas c, int right) {
            var net = this.App.Net;
            int bars, version;
            bool failed, duino;
            lock (net) {
                bars = net.Bars;
                failed = net.Wifi == WifiStatus.Failed;
                duino = net.DuinoLinked;
                version = net.Version;
            }
            // Green while the FEZ Duino has the lights too.
            WifiIcon(c, right - 20, 7, bars, duino ? Theme.Up : Theme.White, failed ? Theme.Down : Theme.TextDim);
            var text = this.App.TimeText();
            var tr = right - 26;
            c.DrawTextRight(text, UiFont.Medium, Theme.White, tr, 7);
            this.clockLeft = tr - c.MeasureText(text, UiFont.Medium);
            this.clockSplit = tr + 3;   // halfway between the time and the icon
            this.clockRight = right;
            this.drawnMinute = this.App.MinuteNow;
            this.drawnNet = version;
        }

        /// <summary>
        /// Opens the Timer page when x is on the time, the Wi-Fi page when it is on the Wi-Fi icon; true
        /// if it was on either (a page doesn't open itself again).
        /// </summary>
        protected bool ClockTap(int x) {
            if (x < this.clockLeft - 6 || x >= this.clockRight + 4) return false;
            if (x < this.clockSplit) {
                if (this != this.App.TimerMenu) this.App.TimerMenu.Open(this);
            }
            else if (this != this.App.WifiMenu) {
                this.App.WifiMenu.Open(this);
            }
            return true;
        }

        /// <summary>A 16x16 check box with its top-left at (x, y).</summary>
        protected static void CheckBox(Canvas c, int x, int y, bool on) {
            if (on) {
                c.FillRoundRect(Theme.Accent, x, y, 16, 16, 4);
                c.ThickLine(Theme.PanelDark, x + 3, y + 8, x + 6, y + 12, 2);
                c.ThickLine(Theme.PanelDark, x + 6, y + 12, x + 12, y + 4, 2);
            }
            else {
                c.FillRoundRect(Theme.TextMuted, x, y, 16, 16, 4);
                c.FillRoundRect(Theme.Panel, x + 2, y + 2, 12, 12, 3);
            }
        }

        /// <summary>For a bar drawn with a status instead of the current: true when ON / OFF, the time or Wi-Fi changed.</summary>
        protected bool BarStatusOutOfDate() => this.Settings.On != this.drawnOn || this.ClockOutOfDate();

        /// <summary>True when the minute or the Wi-Fi state shown in the bar changed.</summary>
        protected bool ClockOutOfDate() {
            int version;
            lock (this.App.Net) version = this.App.Net.Version;
            return version != this.drawnNet || this.App.MinuteNow != this.drawnMinute;
        }

        /// <summary>Wi-Fi signal icon, 20x16 with its top-left at (x, y): up to three bars lit.</summary>
        protected static void WifiIcon(Canvas c, int x, int y, int bars, Color on, Color off) {
            var cx = x + 10;
            var cy = y + 15;
            c.FillArc(bars >= 3 ? on : off, cx, cy, 14, 11, 315, 90);
            c.FillArc(bars >= 2 ? on : off, cx, cy, 9, 6, 315, 90);
            c.FillCircle(bars >= 1 ? on : off, cx, cy - 1, 2);
        }

        /// <summary>True when ON / OFF (switched by hand or by the timer), the current, the time or Wi-Fi shown in the bar is out of date.</summary>
        protected bool BarOutOfDate() {
            if (this.Settings.On != this.drawnOn) return true;
            int milliamps, wanted;
            lock (this.App.Engine) {
                milliamps = this.App.Engine.Milliamps;
                wanted = this.App.Engine.WantedMilliamps;
            }
            var limited = wanted > milliamps + 5;
            return (milliamps + 50) / 100 != (this.drawnMilliamps + 50) / 100 || limited != this.drawnLimited || this.ClockOutOfDate();
        }

        /// <summary>Turns the lights on or off when x is on the ON / OFF button; true if it was.</summary>
        protected bool PowerTap(int x) {
            if (x < PowerX - 6) return false;
            var s = this.Settings;
            lock (s) { s.On = !s.On; this.Changed(); }
            return true;
        }

        /// <summary>Picks an effect (and turns the lights on, if they were off).</summary>
        protected void PickEffect(int effect) {
            var s = this.Settings;
            lock (s) {
                s.Effect = effect;
                if (!s.On) s.On = true;
                this.Changed();
            }
        }

        // -- Brightness and speed sliders, at the bottom of the main and holiday pages -------------

        protected const int BrightnessY = 202, SpeedY = 238, SliderH = 34, TrackX = 118, TrackW = 282, ValueRight = 472;

        protected void DrawSliders(Canvas c) {
            var s = this.Settings;
            c.FillRect(Theme.Background, 0, BrightnessY, Theme.ScreenWidth, Theme.ScreenHeight - BrightnessY);
            Slider(c, BrightnessY, "Brightness", s.Brightness, s.Brightness + "%");
            // "0.25x" below normal speed, "2.5x" above it.
            var hundredths = (int)(LightEngine.Rate(s.Speed) * 100 + 0.5);
            var tenths = (hundredths + 5) / 10;
            var rate = hundredths < 100 ? "0." + (hundredths < 10 ? "0" : "") + hundredths : tenths / 10 + "." + tenths % 10;
            Slider(c, SpeedY, "Speed", s.Speed, rate + "x");
        }

        protected static void FlushSliders(Canvas c) => c.Flush(0, BrightnessY, Theme.ScreenWidth, Theme.ScreenHeight - BrightnessY);

        static void Slider(Canvas c, int y, string label, int value, string valueText) {
            var cy = y + SliderH / 2;
            c.DrawText(label, UiFont.Medium, Theme.TextMuted, 10, cy - 8);
            c.FillRoundRect(Theme.Track, TrackX, cy - 3, TrackW, 6, 3);
            var kx = TrackX + value * TrackW / 100;
            if (kx > TrackX) c.FillRoundRect(Theme.Accent, TrackX, cy - 3, kx - TrackX, 6, 3);
            c.FillCircle(Theme.White, kx, cy, 10);
            c.DrawTextRight(valueText, UiFont.Large, Theme.White, ValueRight, cy - 9);
        }

        /// <summary>Sets brightness (or speed) from a finger at x; true when the value changed.</summary>
        protected bool SetSlider(bool brightness, int x) {
            var value = LightSettings.Clamp(((x - TrackX) * 100 + TrackW / 2) / TrackW, 0, 100);
            var s = this.Settings;
            lock (s) {
                if (brightness) {
                    if (s.Brightness == value) return false;
                    s.Brightness = value;
                }
                else {
                    if (s.Speed == value) return false;
                    s.Speed = value;
                }
                this.Changed();
            }
            return true;
        }

        /// <summary>A row of colour dots (a theme's or holiday's colours), centred on cx.</summary>
        protected static void Dots(Canvas c, int[] colors, int count, int cx, int cy) {
            const int r = 5, pitch = 15;
            var x = cx - (count - 1) * pitch / 2;
            for (var i = 0; i < count; i++) {
                var rgb = colors[i % colors.Length];
                c.FillCircle(Theme.PanelDark, x, cy, r + 1);   // an outline, so dark colours show on blue and yellow
                c.FillCircle(Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF), x, cy, r);
                x += pitch;
            }
        }

        /// <summary>"0.42 A" from milliamps.</summary>
        protected static string Amps(int milliamps) {
            var hundredths = (milliamps + 5) / 10;
            var frac = hundredths % 100;
            return hundredths / 100 + "." + (frac < 10 ? "0" : "") + frac + " A";
        }
    }
}
