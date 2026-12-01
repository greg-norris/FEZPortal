using System;
using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.App {
    /// <summary>
    /// The timers, opened by tapping the time in the status bar: 8 timers, two to a page (the arrows at
    /// the top turn the pages). Each has a switch, the days it runs (tap them for the Days page with its
    /// calendar), a "Lights on" and "Lights off" box (hour and minute + / - buttons) and its lights:
    /// "No change" turns on whatever is picked; "Pick lights" (or a tap anywhere else on the card) opens
    /// the main page to pick its effect, colour, brightness and speed, live on the strip, until Done
    /// (LightsApp.StartPicking). The status bar says what the timers do next. LightsApp.RunTimer does
    /// the switching.
    /// </summary>
    public class TimerPage : Page {
        const int CardX = Theme.Margin, CardW = Theme.ScreenWidth - Theme.Margin * 2;
        const int PerPage = 2, Pages = LightSettings.Timers / PerPage;

        // Page arrows.
        const int PagerY = 36, PagerH = 28, ArrowW = 60, PrevX = CardX, NextX = CardX + CardW - ArrowW;

        // Per timer: a switch row (with the days), over its two boxes, over its lights.
        const int SwitchY = 69, SwitchH = 32, DaysTapX = 100;

        // Four boxes: the first timer's on and off, the second's on and off. Each has the time, then the
        // hour buttons on the left and the minute buttons on the right: + on top, - underneath.
        const int BoxGap = 5, BoxW = (CardW - 3 * BoxGap) / 4, PairW = BoxW * 2 + BoxGap;
        const int BoxesY = 106, BoxesH = 110;
        const int PlusY = BoxesY + 50, MinusY = BoxesY + 80, StepW = 34, StepH = 26, StepInset = 5;

        // Lights: what it turns on, with "Use lights on now" and "No change".
        const int LightsY = 221, LightsH = 48, PillY = LightsY + 23, PillH = 22;
        const int UseX = 6, UseW = 130, KeepX = UseX + UseW + 4, KeepW = 83;

        Page returnTo;
        int page;
        long drawnMinute = -2;
        int drawnVersion = -1;

        public TimerPage(LightsApp app) : base(app) { }

        /// <summary>Shows the page; its back arrow returns to <paramref name="from"/> (the Days page returns here).</summary>
        public void Open(Page from) {
            if (from != this.App.DaysMenu) this.returnTo = from;
            this.App.Show(this);
        }

        /// <summary>The first timer shown (0, 2, 4 or 6).</summary>
        public int FirstTimer => this.page * PerPage;

        public override bool ShowsStrip => false;

        static int BoxX(int box) => CardX + box * (BoxW + BoxGap);

        // -- Drawing -----------------------------------------------------------------

        public override void Draw(Canvas c) {
            var s = this.Settings;
            bool known;
            lock (this.App.Net) known = this.App.Net.TimeKnown;
            this.drawnMinute = this.App.MinuteNow;
            this.drawnVersion = s.Version;
            this.DrawBar(c, "Timers", true, this.NextText(known));

            // Pager.
            Button(c, PrevX, PagerY, ArrowW, PagerH, "<", false, UiFont.Large);
            Button(c, NextX, PagerY, ArrowW, PagerH, ">", false, UiFont.Large);
            c.DrawTextCentered("Timers " + (this.FirstTimer + 1) + " and " + (this.FirstTimer + 2) + "   (page " + (this.page + 1) + " of " + Pages + ")",
                UiFont.Medium, Theme.TextMuted, Theme.ScreenWidth / 2, PagerY + 6);

            for (var slot = 0; slot < PerPage; slot++) {
                var i = this.FirstTimer + slot;
                var t = s.Timer[i];
                var x = BoxX(slot * 2);

                c.FillRoundRect(Theme.PanelDark, x, SwitchY, PairW, SwitchH, Theme.Radius);
                CheckBox(c, x + 9, SwitchY + 8, t.Enabled);
                c.DrawText("Timer " + (i + 1), UiFont.Medium, Theme.White, x + 31, SwitchY + 8);
                // The days, as a link to the Days page.
                var right = x + PairW - 10;
                c.ThickLine(Theme.AccentSoft, right - 5, SwitchY + 10, right, SwitchY + 16, 2);
                c.ThickLine(Theme.AccentSoft, right, SwitchY + 16, right - 5, SwitchY + 22, 2);
                c.DrawTextRight(c.Ellipsize(t.DaysText(), UiFont.Small, PairW - DaysTapX - 18), UiFont.Small, Theme.AccentSoft, right - 10, SwitchY + 10);

                this.DrawBox(c, slot * 2, t.Enabled, true, t.OnMinute);
                this.DrawBox(c, slot * 2 + 1, t.Enabled, false, t.OffMinute);
                this.DrawLights(c, x, t);
            }
        }

        void DrawBox(Canvas c, int box, bool enabled, bool on, int minute) {
            var x = BoxX(box);
            c.FillRoundRect(Theme.PanelDark, x, BoxesY, BoxW, BoxesH, Theme.Radius);
            c.DrawTextCentered(on ? "Lights on" : "Lights off", UiFont.Medium, Theme.White, x + BoxW / 2, BoxesY + 4);
            c.DrawTextCentered(this.TimeOfDay(minute), UiFont.XLarge, enabled ? Theme.Accent : Theme.TextDim, x + BoxW / 2, BoxesY + 22);
            // Hours on the left, minutes on the right, like the time: + above, - below, ":" between them.
            int hourX = x + StepInset, minuteX = x + BoxW - StepInset - StepW;
            Button(c, hourX, PlusY, StepW, StepH, "+", false, UiFont.Large);
            Button(c, hourX, MinusY, StepW, StepH, "-", false, UiFont.Large);
            Button(c, minuteX, PlusY, StepW, StepH, "+", false, UiFont.Large);
            Button(c, minuteX, MinusY, StepW, StepH, "-", false, UiFont.Large);
            c.DrawTextCentered(":", UiFont.XLarge, Theme.TextMuted, x + BoxW / 2, (PlusY + MinusY + StepH - c.LineHeight(UiFont.XLarge)) / 2);
        }

        /// <summary>A timer's lights: its own (name, brightness and colours) or "no change", and the two buttons.</summary>
        void DrawLights(Canvas c, int x, LightTimer t) {
            c.FillRoundRect(Theme.PanelDark, x, LightsY, PairW, LightsH, Theme.Radius);
            c.DrawText("Lights:", UiFont.Tiny, Theme.TextMuted, x + 8, LightsY + 6);
            var tx = x + 8 + c.MeasureText("Lights:", UiFont.Tiny) + 5;
            if (!t.OwnLights) {
                c.DrawText("no change (whatever is picked)", UiFont.Tiny, Theme.TextDim, tx, LightsY + 6);
            }
            else {
                int[] colors;
                var name = LightsName(t.Effect, t.Color, out colors) + ", " + t.Brightness + "%";
                const int dotPitch = 15;
                var dotsW = colors == null ? 0 : (colors.Length - 1) * dotPitch + 12 + 6;
                name = c.Ellipsize(name, UiFont.Small, x + PairW - 8 - dotsW - tx);
                c.DrawText(name, UiFont.Small, Theme.White, tx, LightsY + 5);
                if (colors != null) {
                    var w = c.MeasureText(name, UiFont.Small);
                    Dots(c, colors, colors.Length, tx + w + 12 + (colors.Length - 1) * dotPitch / 2, LightsY + 11);
                }
            }
            Pill(c, x + UseX, UseW, "Pick lights", t.OwnLights);
            Pill(c, x + KeepX, KeepW, "No change", !t.OwnLights);
        }

        static void Pill(Canvas c, int x, int w, string label, bool selected) {
            c.FillRoundRect(selected ? Theme.Accent : Theme.Panel, x, PillY, w, PillH, 8);
            c.DrawTextCentered(label, UiFont.Tiny, selected ? Theme.PanelDark : Theme.White, x + w / 2, PillY + (PillH - c.LineHeight(UiFont.Tiny)) / 2);
        }

        /// <summary>"Rainbow", "Christmas: Candy cane" or "Solid", with the colours to show (null for none).</summary>
        static string LightsName(int effect, int color, out int[] colors) {
            colors = null;
            if (LightSettings.IsHoliday(effect)) {
                var theme = LightSettings.ThemeOf(effect);
                colors = theme.Colors;
                return Holidays.Names[theme.Holiday] + ": " + theme.Name;
            }
            if (LightSettings.UsesColor(effect)) colors = new[] { LightSettings.ColorRgb(color) };
            return LightSettings.EffectNames[effect];
        }

        /// <summary>What the timers do next, for the status bar: "Next: off at 11:00 PM", "Next: timer 3 tomorrow 5:00 PM".</summary>
        string NextText(bool known) {
            var s = this.Settings;
            if (!s.AnyTimer) return "No timers on";
            if (!known) return "Waiting for the clock";
            int winner;
            var now = this.App.LocalMinute;
            var at = s.TimerNext(now, out winner);
            if (at < 0) return "Nothing in the next week";
            var days = at / LightSettings.MinutesPerDay - now / LightSettings.MinutesPerDay;
            var time = this.TimeOfDay((int)(at % LightSettings.MinutesPerDay));
            string when;
            if (days == 0) when = "at " + time;
            else if (days == 1) when = "tomorrow " + time;
            else {
                var day = at / LightSettings.MinutesPerDay;
                when = LightTimer.DayNames[LightTimer.WeekdayOf(day)] + " " + time;
            }
            return winner < 0 ? "Next: off " + when : "Next: timer " + (winner + 1) + " " + when;
        }

        /// <summary>"5:30 PM" or "17:30" for a minute of the day, as the status bar shows times.</summary>
        string TimeOfDay(int minute) => Clock.ShortTime(new DateTime(2000, 1, 1, minute / 60, minute % 60, 0), this.Settings.Use24Hour);

        public override void Frame(Canvas c) {
            // A new minute changes "Next: ..."; the timers (or a tap) change the settings.
            if (this.App.MinuteNow != this.drawnMinute || this.Settings.Version != this.drawnVersion) {
                this.App.Invalidate();
                return;
            }
            if (this.BarStatusOutOfDate()) this.App.Invalidate();
        }

        // -- Touch -------------------------------------------------------------------

        public override void Down(int x, int y) {
            var s = this.Settings;
            if (y < Theme.BarHeight) {
                if (this.PowerTap(x)) this.App.Invalidate();
                else if (x < BackW) this.App.Show(this.returnTo ?? this.App.Main);
                else this.ClockTap(x);
                return;
            }

            if (y >= PagerY - 3 && y < PagerY + PagerH + 2) {
                if (x < PrevX + ArrowW + 30) this.Turn(-1);
                else if (x >= NextX - 30) this.Turn(1);
                return;
            }

            var slot = x < BoxX(2) - BoxGap / 2 ? 0 : 1;
            var timer = this.FirstTimer + slot;
            var left = BoxX(slot * 2);

            if (y >= SwitchY - 3 && y < SwitchY + SwitchH + 2) {
                if (x >= left + DaysTapX) {
                    this.App.DaysMenu.Open(timer, this);
                    return;
                }
                lock (s) {
                    s.Timer[timer].Enabled = !s.Timer[timer].Enabled;
                    this.Changed();
                }
                this.App.Invalidate();
                return;
            }

            // Step buttons: the left half of a box is the hour, the right half the minutes; the top row +, the bottom row -.
            if (y >= PlusY - 5 && y < MinusY + StepH + 4) {
                var box = LightSettings.Clamp((x - CardX + BoxGap / 2) / (BoxW + BoxGap), 0, 3);
                var hour = x < BoxX(box) + BoxW / 2;
                var plus = y < (PlusY + StepH + MinusY) / 2;
                this.Step(this.FirstTimer + box / 2, box % 2 == 0, hour, plus);
                this.App.Invalidate();
                return;
            }

            // Lights: No change, or anywhere else on the card picks the lights (on the main page, live on the strip).
            if (y >= LightsY - 3) {
                if (y >= PillY - 4 && x >= left + KeepX - 2) {
                    lock (s) {
                        if (s.Timer[timer].OwnLights) {
                            s.Timer[timer].OwnLights = false;
                            this.Changed();
                        }
                    }
                    this.App.Invalidate();
                }
                else {
                    this.App.StartPicking(timer);
                }
            }
        }

        void Turn(int direction) {
            this.page = (this.page + direction + Pages) % Pages;
            this.App.Invalidate();
        }

        /// <summary>An hour or a minute earlier or later on a timer's on or off time (11:00 PM - 1 minute is 10:59 PM).</summary>
        void Step(int timer, bool on, bool hour, bool plus) {
            var s = this.Settings;
            lock (s) {
                var t = s.Timer[timer];
                var m = on ? t.OnMinute : t.OffMinute;
                m += (hour ? 60 : 1) * (plus ? 1 : -1);
                m = (m + LightSettings.MinutesPerDay) % LightSettings.MinutesPerDay;
                if (on) t.OnMinute = m;
                else t.OffMinute = m;
                this.Changed();
            }
        }
    }
}
