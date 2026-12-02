using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using VideoPlayer.Ui;

namespace VideoPlayer {
    /// <summary>
    /// The Wi-Fi page, opened by tapping the Wi-Fi name at the top of the home screen (like
    /// PortalDesktop's Wi-Fi screen):
    ///   back arrow        - back to the home screen
    ///   Scan              - look for networks again (done each time the page opens)
    ///   a network         - join it: saved ones straight away, new ones ask for the password
    ///   Forget on a row   - drop a saved network (tap once more to confirm)
    ///   Other network...  - type the name of a hidden network
    /// Networks joined here go first in VideoPlayer\wifi.txt on the SD card, so the Portal joins the
    /// same one next time. Joining blocks the page for up to 30 seconds.
    /// </summary>
    public class WifiPage {
        // Header (as on the favorites page).
        const int ButtonY = 4, ButtonH = 32, HeaderH = 40;
        const int BackX = 6, BackW = 44;
        const int ScanW = 86, ScanX = Theme.ScreenWidth - Theme.Margin - ScanW;
        const int ArrowW = 40, DownX = ScanX - 6 - ArrowW, UpX = DownX - 4 - ArrowW;

        // The current connection, then the list.
        const int CardX = Theme.Margin, CardW = Theme.ScreenWidth - Theme.Margin * 2;
        const int StatusY = 42, StatusH = 40;
        const int RowsY = 88, RowH = 32, RowPitch = 36, RowsPerPage = 4, ForgetW = 62;
        const int FooterY = RowsY + RowsPerPage * RowPitch + 4;

        const int ListMode = 0, NameMode = 1, PasswordMode = 2;

        // Kinds of list rows.
        const int Current = 0, SavedInRange = 1, InRange = 2, SavedAway = 3, Other = 4;

        readonly Canvas canvas;
        readonly TouchInput touch;
        readonly Wifi wifi;
        readonly Settings settings;
        readonly Keyboard keyboard = new Keyboard();

        int mode, page;
        string[] scan = new string[0];
        bool scanned, scanning;
        string joinSsid;        // the network the keyboard is asking about
        string joining;         // the network being joined right now
        string confirmForget;   // network whose Forget button was tapped once
        string note = "";
        bool noteIsError;
        bool shownConnected;

        // The list as last built.
        string[] rowNames = new string[0];
        int[] rowKinds = new int[0];
        int rowCount;

        public WifiPage(Canvas canvas, TouchInput touch, Wifi wifi, Settings settings) {
            this.canvas = canvas;
            this.touch = touch;
            this.wifi = wifi;
            this.settings = settings;
        }

        /// <summary>Shows the page until the back arrow is tapped.</summary>
        public void Run() {
            this.mode = ListMode;
            this.page = 0;
            this.confirmForget = null;
            this.Scan();
            var idle = 0;
            while (true) {
                int[] e;
                while ((e = this.touch.Next()) != null) {
                    if (e[0] != TouchTracker.Up) continue;
                    if (this.mode == ListMode) {
                        if (this.ListTap(e[1], e[2])) return;
                    }
                    else {
                        this.KeyboardTap(e[1], e[2]);
                    }
                }
                // Redraw when the connection comes or goes by itself (say, still joining from start-up).
                if (this.mode == ListMode && ++idle >= 50) {
                    idle = 0;
                    if (this.wifi.Connected != this.shownConnected) this.Draw();
                }
                Thread.Sleep(20);
            }
        }

        int Pages => (this.rowCount + RowsPerPage - 1) / RowsPerPage;

        // -- Actions ---------------------------------------------------------------------------

        void Scan() {
            this.scanning = true;
            this.SetNote("Looking for networks...", false);
            this.Draw();
            try {
                this.scan = this.wifi.Scan();
                this.scanned = true;
                if (this.scan.Length == 0) this.SetNote("No networks found. Tap Scan to look again.", false);
                else this.Hint();
            }
            catch (Exception ex) {
                Debug.WriteLine("Wi-Fi: scan failed: " + ex.Message);
                this.SetNote("Can't scan for networks (" + ex.Message + ").", true);
            }
            this.scanning = false;
            this.page = 0;
            this.Drain();
            this.Draw();
        }

        void Join(string ssid, string password) {
            this.mode = ListMode;
            this.joining = ssid;
            this.confirmForget = null;
            this.SetNote("Connecting to " + ssid + ". This takes up to 30 seconds.", false);
            this.Draw();

            string problem = null;
            try {
                if (!this.wifi.Connect(ssid, password)) problem = "Can't join " + ssid + ". Check the password, or pick another network.";
            }
            catch (Exception ex) {
                Debug.WriteLine("Wi-Fi: " + ex.Message);
                problem = "Wi-Fi error joining " + ssid + ": " + ex.Message;
            }
            this.joining = null;

            if (problem == null) {
                var saved = this.settings.Remember(ssid, password);
                this.SetNote("Connected to " + ssid + "." + (saved
                    ? " The Portal joins it again next time."
                    : " It couldn't be saved to the SD card, so it's forgotten when the Portal restarts."), false);
                this.page = 0;
            }
            else {
                this.SetNote(problem, true);
            }
            this.Drain();
            this.Draw();
        }

        void AskPassword(string ssid) {
            this.joinSsid = ssid;
            this.mode = PasswordMode;
            this.keyboard.Reset("Password (leave empty for an open network)", "Join", true, 63);
            this.Draw();
        }

        void Turn(int delta) {
            var next = this.page + delta;
            if (next < 0 || next >= this.Pages) return;
            this.page = next;
            this.Draw();
        }

        /// <summary>Drops taps made while the page was busy (scanning or joining).</summary>
        void Drain() {
            while (this.touch.Next() != null) { }
        }

        void Hint() => this.SetNote("Tap a network to join it.", false);

        void SetNote(string text, bool error) {
            this.note = text;
            this.noteIsError = error;
        }

        // -- Touch -----------------------------------------------------------------------------

        /// <summary>Handles a tap on the list; true to leave the page.</summary>
        bool ListTap(int x, int y) {
            // While a Forget is waiting for its second tap, any other tap just keeps the network.
            if (this.confirmForget != null) {
                var forget = this.confirmForget;
                this.confirmForget = null;
                var at = this.RowAt(x, y);
                if (at >= 0 && this.rowNames[at] == forget && this.OnForget(at, x)) {
                    this.settings.Forget(forget);
                    this.SetNote("Forgot " + forget + ".", false);
                }
                else {
                    this.Hint();
                }
                this.Draw();
                return false;
            }

            if (y < HeaderH) {
                if (x < BackX + BackW + 4) return true;
                if (x >= ScanX - 2) this.Scan();
                else if (this.Pages > 1 && x >= UpX - 2 && x < DownX - 2) this.Turn(-1);
                else if (this.Pages > 1 && x >= DownX - 2) this.Turn(1);
                return false;
            }

            var index = this.RowAt(x, y);
            if (index < 0) return false;
            var name = this.rowNames[index];
            var kind = this.rowKinds[index];

            if (this.OnForget(index, x)) {
                this.confirmForget = name;
                this.SetNote("Tap Sure? to forget " + name + ", or anywhere else to keep it.", false);
                this.Draw();
                return false;
            }

            switch (kind) {
                case Current:
                    this.SetNote("Already connected to " + name + ".", false);
                    this.Draw();
                    break;
                case SavedInRange:
                case SavedAway:
                    this.Join(name, this.settings.Find(name).Password);
                    break;
                case InRange:
                    this.AskPassword(name);
                    break;
                case Other:
                    this.mode = NameMode;
                    this.keyboard.Reset("Network name (SSID)", "Next", false, 32);
                    this.Draw();
                    break;
            }
            return false;
        }

        /// <summary>The list index of the row at (x, y), or -1.</summary>
        int RowAt(int x, int y) {
            if (y < RowsY - 2 || x < CardX || x >= CardX + CardW) return -1;
            var row = (y - RowsY + 2) / RowPitch;
            if (row >= RowsPerPage) return -1;
            var index = this.page * RowsPerPage + row;
            return index < this.rowCount ? index : -1;
        }

        bool OnForget(int index, int x) =>
            this.IsSaved(this.rowNames[index], this.rowKinds[index]) && x >= CardX + CardW - ForgetW - 8;

        void KeyboardTap(int x, int y) {
            if (y < ButtonY + ButtonH && x < BackX + BackW + 4) {
                this.mode = ListMode;
                this.Draw();
                return;
            }
            var result = this.keyboard.Tap(x, y);
            if (result == Keyboard.None) return;
            if (result == Keyboard.Done) {
                var text = this.keyboard.Text;
                if (this.mode == NameMode) {
                    if (text.Length > 0) this.AskPassword(text);
                }
                else {
                    this.Join(this.joinSsid, text);
                }
                return;
            }
            this.Draw();
        }

        // -- The list ----------------------------------------------------------------------------

        /// <summary>Saved networks get a Forget button (the connected one may have been forgotten already).</summary>
        bool IsSaved(string name, int kind) =>
            kind == SavedInRange || kind == SavedAway || (kind == Current && this.settings.Find(name) != null);

        /// <summary>
        /// The connected network, saved networks in range, other networks in range, saved networks
        /// not seen, then "Other network...".
        /// </summary>
        void BuildRows(bool connected) {
            var saved = this.settings.Networks;
            var size = this.scan.Length + saved.Count + 2;
            this.rowNames = new string[size];
            this.rowKinds = new int[size];
            this.rowCount = 0;

            var current = connected ? this.wifi.Ssid : null;
            if (current != null && current.Length > 0) this.AddRow(current, Current);
            foreach (var name in this.scan) {
                if (name != current && this.settings.Find(name) != null) this.AddRow(name, SavedInRange);
            }
            foreach (var name in this.scan) {
                if (name != current && this.settings.Find(name) == null) this.AddRow(name, InRange);
            }
            foreach (WifiNetwork n in saved) {
                if (n.Ssid != current && !Contains(this.scan, n.Ssid)) this.AddRow(n.Ssid, SavedAway);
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

        // -- Drawing -----------------------------------------------------------------------------

        void Draw() {
            var c = this.canvas;
            c.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
            DrawBackButton(c);

            if (this.mode != ListMode) {
                var title = this.mode == NameMode ? "Other network" : "Join " + this.joinSsid;
                var tx = BackX + BackW + 12;
                c.DrawText(c.Ellipsize(title, UiFont.XLarge, Theme.ScreenWidth - Theme.Margin - tx), UiFont.XLarge, Theme.White, tx, 9);
                this.keyboard.Draw(c);
                c.Flush();
                return;
            }

            var connected = this.wifi.Connected;
            this.shownConnected = connected;
            this.BuildRows(connected);
            if (this.page >= this.Pages) this.page = 0;

            // Header: back, icon + title, page arrows, Scan.
            DrawWifiIcon(c, BackX + BackW + 10, ButtonY + 5, 3, Theme.Accent, Theme.Accent);
            c.DrawText("Wi-Fi", UiFont.XLarge, Theme.White, BackX + BackW + 38, 9);
            if (this.Pages > 1) {
                this.DrawArrowButton(UpX, true, this.page > 0);
                this.DrawArrowButton(DownX, false, this.page < this.Pages - 1);
            }
            c.FillRoundRect(this.scanning ? Theme.PanelLight : Theme.Accent, ScanX, ButtonY, ScanW, ButtonH, 8);
            c.DrawTextCentered(this.scanning ? "Scanning" : "Scan", UiFont.Large, this.scanning ? Theme.TextMuted : Theme.PanelDark,
                ScanX + ScanW / 2, ButtonY + 7);

            this.DrawStatus(c, connected);
            for (var row = 0; row < RowsPerPage; row++) {
                var index = this.page * RowsPerPage + row;
                if (index >= this.rowCount) break;
                this.DrawRow(c, this.rowNames[index], this.rowKinds[index], RowsY + row * RowPitch);
            }

            // Footer: what just happened, or a hint; the page number.
            var noteW = CardW - (this.Pages > 1 ? 50 : 0);
            var lines = c.Wrap(this.note, UiFont.Small, noteW);
            var ly = FooterY;
            for (var i = 0; i < lines.Count && i < 2; i++) {
                c.DrawText((string)lines[i], UiFont.Small, this.noteIsError ? Theme.Down : Theme.TextMuted, Theme.Margin, ly);
                ly += c.LineHeight(UiFont.Small) + 2;
            }
            if (this.Pages > 1) {
                c.DrawTextRight((this.page + 1) + "/" + this.Pages, UiFont.Small, Theme.TextDim, Theme.ScreenWidth - Theme.Margin, FooterY);
            }
            c.Flush();
        }

        void DrawStatus(Canvas c, bool connected) {
            c.FillRoundRect(Theme.PanelDark, CardX, StatusY, CardW, StatusH, 8);
            var rssi = connected ? Signal(this.wifi.Rssi()) : 0;
            DrawWifiIcon(c, CardX + 12, StatusY + 10, connected ? Bars(rssi) : 0, Theme.White, Theme.TextDim);

            const int textX = CardX + 44;
            const int room = CardW - 44 - 10;
            string title, detail;
            if (this.joining != null) {
                title = this.joining;
                detail = "Connecting... this takes up to 30 seconds";
            }
            else if (connected) {
                title = this.wifi.Ssid;
                detail = "Connected";
                if (this.wifi.IpAddress.Length > 0) detail += " · " + this.wifi.IpAddress;
                if (rssi != 0) detail += " · " + SignalWord(rssi) + " signal";
            }
            else {
                title = "Not connected";
                detail = this.wifi.Ssid.Length > 0 ? "Still trying " + this.wifi.Ssid + ". Pick a network below." : "Pick a network below.";
            }
            c.DrawText(c.Ellipsize(title, UiFont.Large, room), UiFont.Large, Theme.White, textX, StatusY + 4);
            c.DrawText(c.Ellipsize(detail, UiFont.Tiny, room), UiFont.Tiny, Theme.TextMuted, textX, StatusY + 24);
        }

        void DrawRow(Canvas c, string name, int kind, int y) {
            c.FillRoundRect(Theme.Panel, CardX, y, CardW, RowH, 8);
            var right = CardX + CardW - 10;

            if (this.IsSaved(name, kind)) {
                var fx = CardX + CardW - ForgetW - 4;
                var sure = this.confirmForget == name;
                c.FillRoundRect(sure ? Theme.Down : Theme.PanelDark, fx, y + 4, ForgetW, RowH - 8, 6);
                c.DrawTextCentered(sure ? "Sure?" : "Forget", UiFont.Small, Theme.White, fx + ForgetW / 2, y + 9);
                right = fx - 10;
            }

            string tag = null;
            var tagColor = Theme.TextMuted;
            if (kind == Current) { tag = "Connected"; tagColor = Theme.Up; }
            else if (kind == SavedInRange) tag = "Saved";
            else if (kind == SavedAway && !this.scanned) tag = "Saved";   // nothing scanned yet
            else if (kind == SavedAway) { tag = "Not in range"; tagColor = Theme.TextDim; }

            if (tag != null) {
                c.DrawTextRight(tag, UiFont.Tiny, tagColor, right, y + 10);
                right -= c.MeasureText(tag, UiFont.Tiny) + 10;
            }
            else {
                var cy = y + RowH / 2;
                c.ThickLine(Theme.AccentSoft, right - 8, cy - 6, right - 2, cy, 2);
                c.ThickLine(Theme.AccentSoft, right - 2, cy, right - 8, cy + 6, 2);
                right -= 18;
            }

            var color = kind == SavedAway && this.scanned ? Theme.TextMuted : kind == Other ? Theme.AccentSoft : Theme.White;
            c.DrawText(c.Ellipsize(name, UiFont.Medium, right - CardX - 12), UiFont.Medium, color, CardX + 12, y + 8);
        }

        void DrawArrowButton(int x, bool up, bool enabled) {
            var c = this.canvas;
            c.FillRoundRect(Theme.PanelDark, x, ButtonY, ArrowW, ButtonH, 8);
            var color = enabled ? Theme.White : Theme.Panel;
            var cx = x + ArrowW / 2;
            var cy = ButtonY + ButtonH / 2;
            if (up) c.FillTriangle(color, cx - 8, cy + 5, cx + 8, cy + 5, cx, cy - 6);
            else c.FillTriangle(color, cx - 8, cy - 5, cx + 8, cy - 5, cx, cy + 6);
        }

        static void DrawBackButton(Canvas c) {
            c.FillRoundRect(Theme.PanelDark, BackX, ButtonY, BackW, ButtonH, 8);
            var cx = BackX + BackW / 2;
            var cy = ButtonY + ButtonH / 2;
            c.ThickLine(Theme.White, cx + 5, cy - 9, cx - 4, cy, 3);
            c.ThickLine(Theme.White, cx - 4, cy, cx + 5, cy + 9, 3);
        }

        /// <summary>The Wi-Fi fan (from PortalDesktop), about 24x17 with its top-left near (x, y); bars 0-3 lit.</summary>
        public static void DrawWifiIcon(Canvas c, int x, int y, int bars, Color on, Color off) {
            var cx = x + 10;
            var cy = y + 15;
            c.FillArc(bars >= 3 ? on : off, cx, cy, 14, 11, 315, 90);
            c.FillArc(bars >= 2 ? on : off, cx, cy, 9, 6, 315, 90);
            c.FillCircle(bars >= 1 ? on : off, cx, cy - 1, 2);
        }

        /// <summary>dBm as a negative number (FEZPortalVideoBench saw this module report 88 for -88).</summary>
        static int Signal(int rssi) => rssi > 0 ? -rssi : rssi;

        static int Bars(int rssi) => rssi == 0 || rssi > -60 ? 3 : rssi > -72 ? 2 : 1;

        static string SignalWord(int rssi) => rssi > -60 ? "strong" : rssi > -72 ? "good" : "weak";
    }
}
