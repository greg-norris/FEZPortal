using System;
using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.App {
    /// <summary>
    /// The days one timer runs, opened by tapping its days on the Timer page: a button per day of the
    /// week (All ticks or clears them all) and a month calendar to pick dates, which come back every
    /// year. A timer runs on its ticked days and on its picked dates. On the calendar, picked dates are
    /// yellow, days the timer runs anyway (by day of the week) blue, the others dark; today is outlined.
    /// </summary>
    public class DaysPage : Page {
        const int CardX = Theme.Margin, CardW = Theme.ScreenWidth - Theme.Margin * 2;

        // Days of the week, Sunday first, then All.
        const int WeekY = 36, WeekH = 30, DayW = 52, DayPitch = 56, AllX = CardX + 7 * DayPitch, AllW = CardX + CardW - AllX;

        // The month, with arrows.
        const int MonthY = 71, MonthH = 26, ArrowW = 60;

        // The calendar: a column per day of the week, up to 6 weeks.
        const int HeadY = 101, GridY = 115, RowPitch = 26, CellH = 24, ColPitch = 66, CellW = 62, GridX = CardX;

        int timer;
        int year, month;   // the month shown
        Page returnTo;
        long drawnMinute = -2;
        int drawnVersion = -1;

        public DaysPage(LightsApp app) : base(app) { }

        /// <summary>The timer being set (0 to 7).</summary>
        public int Timer => this.timer;

        public int Year => this.year;
        public int Month => this.month;

        /// <summary>Shows the days of timer <paramref name="timer"/>, starting at this month; back returns to <paramref name="from"/>.</summary>
        public void Open(int timer, Page from) {
            this.timer = timer;
            this.returnTo = from;
            var now = this.App.LocalNow;
            this.year = now.Year;
            this.month = now.Month;
            this.App.Show(this);
        }

        public override bool ShowsStrip => false;

        LightTimer T => this.Settings.Timer[this.timer];

        static int DaysIn(int year, int month) {
            if (month == 2) return year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) ? 29 : 28;
            return month == 4 || month == 6 || month == 9 || month == 11 ? 30 : 31;
        }

        /// <summary>The column (0 Sunday) of the 1st of the month shown.</summary>
        int FirstColumn => LightTimer.WeekdayOf(LightTimer.DayOf(new DateTime(this.year, this.month, 1)));

        // -- Drawing -----------------------------------------------------------------

        public override void Draw(Canvas c) {
            var t = this.T;
            this.drawnMinute = this.App.MinuteNow;
            this.drawnVersion = this.Settings.Version;
            this.DrawBar(c, "Timer " + (this.timer + 1) + " days", true, t.DaysText());

            for (var i = 0; i < 7; i++) {
                Button(c, CardX + i * DayPitch, WeekY, DayW, WeekH, LightTimer.DayNames[i], (t.Weekdays >> i & 1) != 0, UiFont.Medium);
            }
            Button(c, AllX, WeekY, AllW, WeekH, "All", t.Weekdays == LightTimer.AllDays, UiFont.Medium);

            Button(c, CardX, MonthY, ArrowW, MonthH, "<", false, UiFont.Large);
            Button(c, CardX + CardW - ArrowW, MonthY, ArrowW, MonthH, ">", false, UiFont.Large);
            c.DrawTextCentered(LightTimer.MonthNames[this.month - 1] + " " + this.year, UiFont.Large, Theme.White, Theme.ScreenWidth / 2, MonthY + 4);

            for (var i = 0; i < 7; i++) {
                c.DrawTextCentered(LightTimer.DayNames[i], UiFont.Tiny, Theme.TextMuted, GridX + i * ColPitch + CellW / 2, HeadY);
            }

            var now = this.App.LocalNow;
            var first = this.FirstColumn;
            var days = DaysIn(this.year, this.month);
            for (var d = 1; d <= days; d++) {
                var cell = first + d - 1;
                int x = GridX + cell % 7 * ColPitch, y = GridY + cell / 7 * RowPitch;
                var picked = t.Dates[LightTimer.DateIndex(this.month, d)];
                var byWeekday = (t.Weekdays >> (cell % 7) & 1) != 0;
                if (now.Year == this.year && now.Month == this.month && now.Day == d) {
                    c.FillRoundRect(Theme.White, x - 2, y - 2, CellW + 4, CellH + 4, 9);
                }
                c.FillRoundRect(picked ? Theme.Accent : byWeekday ? Theme.Panel : Theme.PanelDark, x, y, CellW, CellH, 8);
                c.DrawTextCentered(d.ToString(), UiFont.Medium, picked ? Theme.PanelDark : byWeekday ? Theme.White : Theme.TextDim,
                    x + CellW / 2, y + (CellH - c.LineHeight(UiFont.Medium)) / 2);
            }
        }

        public override void Frame(Canvas c) {
            if (this.App.MinuteNow != this.drawnMinute || this.Settings.Version != this.drawnVersion || this.BarStatusOutOfDate()) {
                this.App.Invalidate();
            }
        }

        // -- Touch -------------------------------------------------------------------

        public override void Down(int x, int y) {
            var s = this.Settings;
            if (y < Theme.BarHeight) {
                if (this.PowerTap(x)) this.App.Invalidate();
                else if (x < BackW) this.App.TimerMenu.Open(this);
                else this.ClockTap(x);
                return;
            }

            if (y >= WeekY - 3 && y < WeekY + WeekH + 2) {
                lock (s) {
                    var t = this.T;
                    if (x >= AllX - 2) t.Weekdays = t.Weekdays == LightTimer.AllDays ? 0 : LightTimer.AllDays;
                    else t.Weekdays ^= 1 << LightSettings.Clamp((x - CardX + 2) / DayPitch, 0, 6);
                    this.Changed();
                }
                this.App.Invalidate();
                return;
            }

            if (y >= MonthY - 2 && y < MonthY + MonthH + 2) {
                if (x < CardX + ArrowW + 30) this.Turn(-1);
                else if (x >= CardX + CardW - ArrowW - 30) this.Turn(1);
                return;
            }

            if (y >= GridY - 1 && y < GridY + 6 * RowPitch) {
                var col = LightSettings.Clamp((x - GridX + 2) / ColPitch, 0, 6);
                var row = (y - GridY + 1) / RowPitch;
                var d = row * 7 + col - this.FirstColumn + 1;
                if (d < 1 || d > DaysIn(this.year, this.month)) return;
                lock (s) {
                    var dates = this.T.Dates;
                    var i = LightTimer.DateIndex(this.month, d);
                    dates[i] = !dates[i];
                    this.Changed();
                }
                this.App.Invalidate();
            }
        }

        void Turn(int direction) {
            this.month += direction;
            if (this.month < 1) { this.month = 12; this.year--; }
            else if (this.month > 12) { this.month = 1; this.year++; }
            this.App.Invalidate();
        }
    }
}
