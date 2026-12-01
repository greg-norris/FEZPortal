using System;

namespace HolidayLights.Lights {
    /// <summary>
    /// One timer on the Timer page: on and off times, the days it runs (days of the week and/or dates,
    /// which come back every year) and, optionally, its own lights. A period that runs past midnight
    /// belongs to the day it starts on. Days are counted from 1 January 0001 (a Monday), in local time.
    /// </summary>
    public class LightTimer {
        public const int AllDays = 0x7F, WorkDays = 0x3E, Weekends = 0x41;   // bit 0 Sunday ... bit 6 Saturday
        public static readonly string[] DayNames = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
        public static readonly string[] DayKeys = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };
        public static readonly string[] MonthNames = {
            "January", "February", "March", "April", "May", "June",
            "July", "August", "September", "October", "November", "December",
        };

        public bool Enabled;
        public int OnMinute, OffMinute;             // minutes after local midnight
        public int Weekdays = AllDays;              // days of the week it runs
        public readonly bool[] Dates = new bool[12 * 31];   // dates it runs, every year: DateIndex(month, day)

        // Its own lights (set with "Use lights on now"); otherwise it only turns the lights on and off.
        public bool OwnLights;
        public int Effect = LightSettings.Rainbow, Color, Brightness = 40, Speed = 50;

        public LightTimer(int onMinute, int offMinute) {
            this.OnMinute = onMinute;
            this.OffMinute = offMinute;
        }

        /// <summary>Switched on, with different on and off times (the same time for both does nothing).</summary>
        public bool Active => this.Enabled && this.OnMinute != this.OffMinute;

        public static int DateIndex(int month, int day) => (month - 1) * 31 + day - 1;

        /// <summary>0 for Sunday to 6 for Saturday.</summary>
        public static int WeekdayOf(long day) => (int)((day + 1) % 7);

        public static long DayOf(DateTime local) => local.Ticks / TimeSpan.TicksPerDay;

        public int DateCount {
            get {
                var n = 0;
                for (var i = 0; i < this.Dates.Length; i++) {
                    if (this.Dates[i]) n++;
                }
                return n;
            }
        }

        /// <summary>True when the timer runs on this day (its day of the week is ticked, or its date picked).</summary>
        public bool RunsOn(long day) {
            if ((this.Weekdays >> WeekdayOf(day) & 1) != 0) return true;
            if (!this.AnyDate) return false;
            var d = new DateTime(day * TimeSpan.TicksPerDay);
            return this.Dates[DateIndex(d.Month, d.Day)];
        }

        bool AnyDate {
            get {
                for (var i = 0; i < this.Dates.Length; i++) {
                    if (this.Dates[i]) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// When the timer has the lights on at this local minute (minutes since 1 January 0001), the minute
        /// its period started; otherwise -1.
        /// </summary>
        public long StartOfPeriod(long minute) {
            if (!this.Active) return -1;
            var day = minute / LightSettings.MinutesPerDay;
            var m = (int)(minute % LightSettings.MinutesPerDay);
            int on = this.OnMinute, off = this.OffMinute;
            if (on < off) return m >= on && m < off && this.RunsOn(day) ? day * LightSettings.MinutesPerDay + on : -1;
            if (m >= on) return this.RunsOn(day) ? day * LightSettings.MinutesPerDay + on : -1;
            if (m < off) return this.RunsOn(day - 1) ? (day - 1) * LightSettings.MinutesPerDay + on : -1;
            return -1;
        }

        /// <summary>"every day", "Mon-Fri", "weekends", "Mon, Wed", "Dec 24", "Mon-Fri + 2 dates", "no days".</summary>
        public string DaysText() {
            if (this.Weekdays == AllDays) return "every day";
            string days = null;
            if (this.Weekdays == WorkDays) days = "Mon-Fri";
            else if (this.Weekdays == Weekends) days = "weekends";
            else if (this.Weekdays != 0) {
                for (var i = 0; i < 7; i++) {
                    if ((this.Weekdays >> i & 1) != 0) days = days == null ? DayNames[i] : days + ", " + DayNames[i];
                }
            }
            var count = this.DateCount;
            if (count == 0) return days ?? "no days";
            var dates = count == 1 ? this.FirstDateText() : count + " dates";
            return days == null ? dates : days + " + " + dates;
        }

        string FirstDateText() {
            for (var i = 0; i < this.Dates.Length; i++) {
                if (this.Dates[i]) return MonthNames[i / 31].Substring(0, 3) + " " + (i % 31 + 1);
            }
            return "";
        }

        /// <summary>The days part of the lights.txt line: "days=all", "days=none" or "days=mon,tue", and " dates=12-24,12-25".</summary>
        public string DaysSetting() {
            string days;
            if (this.Weekdays == AllDays) days = "all";
            else if (this.Weekdays == 0) days = "none";
            else {
                days = "";
                for (var i = 0; i < 7; i++) {
                    if ((this.Weekdays >> i & 1) != 0) days += (days.Length > 0 ? "," : "") + DayKeys[i];
                }
            }
            var text = "days=" + days;
            var dates = "";
            for (var i = 0; i < this.Dates.Length; i++) {
                if (!this.Dates[i]) continue;
                int month = i / 31 + 1, day = i % 31 + 1;
                dates += (dates.Length > 0 ? "," : "") + (month < 10 ? "0" : "") + month + "-" + (day < 10 ? "0" : "") + day;
            }
            return dates.Length > 0 ? text + " dates=" + dates : text;
        }

        /// <summary>Reads "mon,tue" (or all / none) for <see cref="Weekdays"/>.</summary>
        public void ParseDays(string text) {
            if (text == "all") { this.Weekdays = AllDays; return; }
            this.Weekdays = 0;
            foreach (var part in text.Split(',')) {
                for (var i = 0; i < 7; i++) {
                    if (part == DayKeys[i]) this.Weekdays |= 1 << i;
                }
            }
        }

        /// <summary>Reads "12-24,12-25" into <see cref="Dates"/> (dates that can't be read are skipped).</summary>
        public void ParseDates(string text) {
            for (var i = 0; i < this.Dates.Length; i++) this.Dates[i] = false;
            foreach (var part in text.Split(',')) {
                var dash = part.IndexOf('-');
                int month, day;
                if (dash < 0 || !SettingsFile.ParseInt(part.Substring(0, dash), out month) ||
                    !SettingsFile.ParseInt(part.Substring(dash + 1), out day)) continue;
                if (month >= 1 && month <= 12 && day >= 1 && day <= 31) this.Dates[DateIndex(month, day)] = true;
            }
        }
    }
}
