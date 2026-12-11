using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.App {
    /// <summary>
    /// Wi-Fi, opened by tapping the Wi-Fi icon in the status bar (like PortalDesktop): the
    /// current connection, networks in range and saved ones (tap to join, Forget to remove), "Other
    /// network..." for hidden networks, and the auto-join and 24-hour clock switches. Passwords are
    /// typed on the on-screen keyboard, which covers the picture of the strip while it is up.
    /// A FEZ Duino's hotspot ("HolidayLights-...") shows "Set up": tapping it gives that Duino the home
    /// network, with no password to type.
    /// </summary>
    public class WifiPage : Page {
        const int ListMode = 0, NameMode = 1, PasswordMode = 2;

        // Layout (below the picture of the strip).
        const int CardX = Theme.Margin, CardW = Theme.ScreenWidth - Theme.Margin * 2;
        const int StatusY = 53, StatusH = 42;
        const int ScanW = 86, ScanH = 28, ScanX = CardX + CardW - ScanW - 7, ScanY = StatusY + 7;
        const int ListY = 99, ListH = 141;
        const int RowX = CardX + 8, RowW = CardW - 16, RowsY = 120, RowH = 26, RowPitch = 29, RowsPerPage = 4;
        const int ForgetW = 62;
        const int ToggleY = 244, ToggleH = 26, ClockToggleX = 250;

        // Kinds of list rows
        const int Current = 0, SavedInRange = 1, InRange = 2, SavedAway = 3, Other = 4;

        readonly Keyboard keyboard = new Keyboard();
        Page returnTo;
        int mode, page;
        string joinSsid;
        string confirmForget;   // network whose Forget button was tapped once
        int pagerLeft = Theme.ScreenWidth, pagerMid;
        int drawnNet = -1;

        // The list as last built from the state.
        string[] rowNames = new string[0];
        int[] rowKinds = new int[0];
        int rowCount;

        public WifiPage(LightsApp app) : base(app) { }

        /// <summary>Shows the page; its back arrow returns to <paramref name="from"/>.</summary>
        public void Open(Page from) {
            this.returnTo = from;
            this.App.Show(this);
        }

        public override void Opened() {
            this.mode = ListMode;
            this.page = 0;
            this.confirmForget = null;
            this.App.Host.ScanWifi();
        }

        public override bool ShowsStrip => this.mode == ListMode;

        string Title => this.mode == PasswordMode ? this.joinSsid : this.mode == NameMode ? "Other network" : "Wi-Fi";

        int Pages => (this.rowCount + RowsPerPage - 1) / RowsPerPage;

        NetState Net => this.App.Net;

        // -- Drawing -----------------------------------------------------------------

        public override void Draw(Canvas c) {
            this.DrawBar(c, c.Ellipsize(this.Title, UiFont.Large, 150), true);
            if (this.mode != ListMode) {
                this.keyboard.Draw(c);
                return;
            }
            lock (this.Net) {
                this.BuildRows();
                if (this.page >= this.Pages) this.page = 0;
                this.DrawStatus(c);
                this.DrawList(c);
                this.drawnNet = this.Net.Version;
            }
            this.DrawToggles(c);
        }

        public override void Frame(Canvas c) {
            if (this.mode == ListMode) {
                int version;
                lock (this.Net) version = this.Net.Version;
                if (version != this.drawnNet) {
                    this.App.Invalidate();   // the list or connection changed: redraw it all
                    return;
                }
            }
            if (this.BarOutOfDate()) {
                this.DrawBar(c, c.Ellipsize(this.Title, UiFont.Large, 150), true);
                c.Flush(0, 0, Theme.ScreenWidth, Theme.BarHeight);
            }
        }

        /// <summary>Call inside lock(net).</summary>
        void DrawStatus(Canvas c) {
            var s = this.Net;
            c.FillRoundRect(Theme.PanelDark, CardX, StatusY, CardW, StatusH, Theme.Radius);
            WifiIcon(c, CardX + 12, StatusY + 10, s.Bars, Theme.White, s.Wifi == WifiStatus.Failed ? Theme.Down : Theme.TextDim);

            const int textX = CardX + 44;
            const int room = ScanX - textX - 8;
            string title, detail;
            if (s.Wifi == WifiStatus.Connected) {
                title = s.WifiSsid;
                // With FEZ Duinos the link matters more than the signal.
                detail = s.DuinoCount == 1 ? "FEZ Duino linked - its strip about " + Amps(s.DuinoMilliamps) :
                    s.DuinoCount > 1 ? s.DuinoCount + " FEZ Duinos linked - about " + Amps(s.DuinoMilliamps) : "Connected";
                if (s.IpAddress.Length > 0) detail += " - " + s.IpAddress;
                if (s.SignalStrength != 0) detail += " - " + SignalWord(s.SignalStrength) + " signal";
            }
            else {
                title = s.WifiMessage;
                detail = s.Wifi == WifiStatus.Connecting ? "This takes up to 30 seconds" : "Pick a network below";
            }
            if (s.SetupMessage.Length > 0) detail = s.SetupMessage;   // how setting up a Duino went
            c.DrawText(c.Ellipsize(title, UiFont.Large, room), UiFont.Large, Theme.White, textX, StatusY + 5);
            c.DrawText(c.Ellipsize(detail, UiFont.Tiny, room), UiFont.Tiny, Theme.TextMuted, textX, StatusY + 26);

            c.FillRoundRect(s.Scanning ? Theme.PanelLight : Theme.Accent, ScanX, ScanY, ScanW, ScanH, 8);
            c.DrawTextCentered(s.Scanning ? "Scanning" : "Scan", UiFont.Small, s.Scanning ? Theme.TextMuted : Theme.PanelDark,
                ScanX + ScanW / 2, ScanY + (ScanH - c.LineHeight(UiFont.Small)) / 2);
        }

        /// <summary>Call inside lock(net).</summary>
        void DrawList(Canvas c) {
            var s = this.Net;
            c.FillRoundRect(Theme.PanelDark, CardX, ListY, CardW, ListH, Theme.Radius);
            c.DrawText("Networks", UiFont.Small, Theme.White, RowX + 2, ListY + 5);
            var note = s.Scanning ? "Looking for networks..." : s.ScanMessage;
            var noteRight = CardX + CardW - 10;

            // Pager when the list doesn't fit.
            this.pagerLeft = this.pagerMid = Theme.ScreenWidth;
            if (this.Pages > 1) {
                var label = (this.page + 1) + " / " + this.Pages;
                var w = c.MeasureText(label, UiFont.Small);
                var right = CardX + CardW - 14;
                Chevron(c, right, ListY + 12, 1);
                var lx = right - 12 - w;
                c.DrawText(label, UiFont.Small, Theme.White, lx, ListY + 5);
                Chevron(c, lx - 10, ListY + 12, -1);
                this.pagerLeft = lx - 24;
                this.pagerMid = lx + w / 2;
                noteRight = this.pagerLeft - 8;
            }
            if (note.Length > 0) {
                var noteX = RowX + 2 + c.MeasureText("Networks", UiFont.Small) + 10;
                c.DrawText(c.Ellipsize(note, UiFont.Tiny, noteRight - noteX), UiFont.Tiny, Theme.TextMuted, noteX, ListY + 6);
            }

            for (var i = 0; i < RowsPerPage; i++) {
                var index = this.page * RowsPerPage + i;
                if (index >= this.rowCount) break;
                this.DrawRow(c, this.rowNames[index], this.rowKinds[index], RowsY + i * RowPitch);
            }
        }

        /// <summary>Call inside lock(net).</summary>
        void DrawRow(Canvas c, string name, int kind, int y) {
            var s = this.Net;
            c.FillRoundRect(Theme.Panel, RowX, y, RowW, RowH, 8);
            var right = RowX + RowW - 6;

            if (this.IsSaved(name, kind)) {
                var fx = RowX + RowW - ForgetW - 3;
                var sure = this.confirmForget == name;
                c.FillRoundRect(sure ? Theme.Down : Theme.PanelDark, fx, y + 3, ForgetW, RowH - 6, 6);
                c.DrawTextCentered(sure ? "Sure?" : "Forget", UiFont.Tiny, Theme.White, fx + ForgetW / 2, y + 6);
                right = fx - 8;
            }

            string tag = null;
            var tagColor = Theme.TextMuted;
            if (s.Wifi == WifiStatus.Connecting && name == s.WifiSsid && kind != Other) { tag = "Connecting..."; tagColor = Theme.Accent; }
            else if (kind == Current) { tag = "Connected"; tagColor = Theme.Up; }
            else if (kind == SavedInRange) tag = "Saved";
            else if (kind == SavedAway && s.Scan.Length == 0) tag = "Saved";   // nothing scanned yet
            else if (kind == SavedAway) { tag = "Not in range"; tagColor = Theme.TextDim; }
            else if (kind == InRange && LightLink.IsDuinoHotspot(name)) { tag = "Set up"; tagColor = Theme.Accent; }
            else Forward(c, right - 6, y + RowH / 2);

            if (tag != null) {
                c.DrawTextRight(tag, UiFont.Tiny, tagColor, right, y + 6);
                right -= c.MeasureText(tag, UiFont.Tiny) + 10;
            }
            else {
                right -= 18;
            }

            var color = kind == SavedAway ? Theme.TextMuted : kind == Other ? Theme.AccentSoft : Theme.White;
            c.DrawText(c.Ellipsize(name, UiFont.Medium, right - RowX - 10), UiFont.Medium, color, RowX + 10, y + 5);
        }

        /// <summary>Auto-join on the left, the 24-hour clock (and the time zone) on the right.</summary>
        void DrawToggles(Canvas c) {
            bool autoJoin;
            string zone;
            lock (this.Net) {
                autoJoin = this.Net.Config.AutoJoin;
                zone = this.Net.TimeZone;
            }
            var s = this.Settings;
            c.FillRoundRect(Theme.PanelDark, CardX, ToggleY, CardW, ToggleH, Theme.Radius);
            CheckBox(c, CardX + 10, ToggleY + 5, autoJoin);
            c.DrawText("Auto-join saved networks", UiFont.Small, Theme.White, CardX + 34, ToggleY + 7);

            CheckBox(c, ClockToggleX, ToggleY + 5, s.Use24Hour);
            const int labelX = ClockToggleX + 24;
            c.DrawText("24-hour clock", UiFont.Small, Theme.White, labelX, ToggleY + 7);
            // Where the time comes from: the zone looked up, or the fixed offset in lights.txt.
            var source = !s.OffsetAuto ? Clock.UtcOffset(s.FixedOffsetSeconds) : zone.Length > 0 ? Clock.ZoneCity(zone) : Clock.UtcOffset(Clock.OffsetSeconds);
            var left = labelX + c.MeasureText("24-hour clock", UiFont.Small) + 10;
            c.DrawTextRight(c.Ellipsize(source, UiFont.Tiny, CardX + CardW - 10 - left), UiFont.Tiny, Theme.TextDim, CardX + CardW - 10, ToggleY + 8);
        }

        static void Chevron(Canvas c, int tipX, int cy, int direction) {
            var backX = tipX - 4 * direction;
            c.ThickLine(Theme.AccentSoft, backX, cy - 5, tipX, cy, 2);
            c.ThickLine(Theme.AccentSoft, tipX, cy, backX, cy + 5, 2);
        }

        static void Forward(Canvas c, int x, int cy) {
            c.ThickLine(Theme.AccentSoft, x + 1, cy - 6, x + 7, cy, 3);
            c.ThickLine(Theme.AccentSoft, x + 7, cy, x + 1, cy + 6, 3);
        }

        static string SignalWord(int rssi) => rssi > -60 ? "strong" : rssi > -72 ? "good" : "weak";

        /// <summary>Saved networks get a Forget button (the connected one may have been forgotten already). Call inside lock(net).</summary>
        bool IsSaved(string name, int kind) =>
            kind == SavedInRange || kind == SavedAway || (kind == Current && this.Net.Config.Find(name) != null);

        // -- The list ----------------------------------------------------------------

        /// <summary>
        /// The connected network, saved networks in range, other networks in range, saved networks not
        /// seen, then "Other network...". Call inside lock(net).
        /// </summary>
        void BuildRows() {
            var s = this.Net;
            var saved = s.Config.Networks;
            var scan = s.Scan;
            var size = scan.Length + saved.Count + 2;
            this.rowNames = new string[size];
            this.rowKinds = new int[size];
            this.rowCount = 0;

            var current = s.Wifi == WifiStatus.Connected ? s.WifiSsid : null;
            if (current != null && current.Length > 0) this.AddRow(current, Current);
            foreach (var name in scan) {
                if (name != current && s.Config.Find(name) != null) this.AddRow(name, SavedInRange);
            }
            foreach (var name in scan) {
                if (name != current && s.Config.Find(name) == null) this.AddRow(name, InRange);
            }
            foreach (WifiNetwork n in saved) {
                if (n.Ssid != current && !Contains(scan, n.Ssid)) this.AddRow(n.Ssid, SavedAway);
            }
            this.AddRow("Other network...", Other);
        }

        void AddRow(string name, int kind) {
            this.rowNames[this.rowCount] = name;
            this.rowKinds[this.rowCount] = kind;
            this.rowCount++;
        }

        static bool Contains(string[] names, string name) {
            foreach (var n in names) {
                if (n == name) return true;
            }
            return false;
        }

        // -- Touch -------------------------------------------------------------------

        public override void Down(int x, int y) {
            if (y < Theme.BarHeight) {
                if (this.PowerTap(x)) {
                    this.App.Invalidate();
                }
                else if (x < BackW) {
                    if (this.mode != ListMode) {
                        this.mode = ListMode;
                        this.App.Invalidate();
                    }
                    else {
                        this.App.Show(this.returnTo ?? this.App.Main);
                    }
                }
                else if (this.mode == ListMode) {
                    this.ClockTap(x);   // the time opens the Timer page
                }
                return;
            }
            if (this.mode != ListMode) {
                this.KeyboardTap(x, y);
                return;
            }

            var s = this.Net;
            var host = this.App.Host;
            if (Inside(x, y, ScanX - 4, ScanY - 4, ScanW + 8, ScanH + 8)) {
                bool scanning;
                lock (s) scanning = s.Scanning;
                if (!scanning) host.ScanWifi();
                this.App.Invalidate();
                return;
            }

            if (y >= ToggleY - 2) {
                if (x < ClockToggleX - 8) {
                    lock (s) {
                        s.Config.AutoJoin = !s.Config.AutoJoin;
                        s.Version++;
                    }
                    host.SaveWifi();
                }
                else {
                    var settings = this.Settings;
                    lock (settings) {
                        settings.Use24Hour = !settings.Use24Hour;
                        this.Changed();   // saved in lights.txt
                    }
                }
                this.App.Invalidate();
                return;
            }

            if (y >= ListY && y < RowsY && x >= this.pagerLeft) {
                this.Turn(x < this.pagerMid ? -1 : 1);
                return;
            }

            if (y < RowsY || y >= RowsY + RowsPerPage * RowPitch || x < RowX || x >= RowX + RowW) return;
            var index = this.page * RowsPerPage + (y - RowsY) / RowPitch;
            if (index >= this.rowCount) return;
            var name = this.rowNames[index];
            var kind = this.rowKinds[index];

            bool saved;
            lock (s) saved = this.IsSaved(name, kind);
            // Forget takes two taps.
            if (saved && x >= RowX + RowW - ForgetW - 6) {
                if (this.confirmForget == name) {
                    this.confirmForget = null;
                    lock (s) {
                        s.Config.Forget(name);
                        s.Version++;
                    }
                    host.SaveWifi();
                }
                else {
                    this.confirmForget = name;
                }
                this.App.Invalidate();
                return;
            }
            this.confirmForget = null;

            switch (kind) {
                case SavedInRange:
                case SavedAway:
                    WifiNetwork network;
                    lock (s) network = s.Config.Find(name);
                    if (network != null) host.JoinWifi(name, network.Password);
                    break;
                case InRange:
                    // A Duino's hotspot needs no password: the Portal knows it.
                    if (LightLink.IsDuinoHotspot(name)) host.SetUpDuino(name);
                    else this.AskPassword(name);
                    break;
                case Other:
                    this.mode = NameMode;
                    this.keyboard.Reset("Network name (SSID)", "Next", false, 32);
                    break;
            }
            this.App.Invalidate();
        }

        void AskPassword(string ssid) {
            this.joinSsid = ssid;
            this.mode = PasswordMode;
            this.keyboard.Reset("Password (leave empty for an open network)", "Join", true, 63);
        }

        void KeyboardTap(int x, int y) {
            var result = this.keyboard.Tap(x, y);
            if (result == Keyboard.None) return;
            if (result == Keyboard.Done) {
                var text = this.keyboard.Text;
                if (this.mode == NameMode) {
                    if (text.Length == 0) return;
                    this.AskPassword(text);
                }
                else {
                    this.App.Host.JoinWifi(this.joinSsid, text);
                    this.mode = ListMode;
                }
            }
            this.App.Invalidate();
        }

        void Turn(int direction) {
            if (this.Pages <= 1) return;
            this.page = (this.page + direction + this.Pages) % this.Pages;
            this.App.Invalidate();
        }
    }
}
