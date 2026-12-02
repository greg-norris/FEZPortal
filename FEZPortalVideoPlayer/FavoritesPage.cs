using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using VideoPlayer.Ui;

namespace VideoPlayer {
    /// <summary>
    /// The favorites page, opened with the heart on the home screen. The list lives on the PC
    /// (Server\favorites.txt), so it works without an SD card and shows each video's title.
    ///   back arrow   - back to the keyboard
    ///   + Add        - save what's in the text box (search words are saved as the video they find)
    ///   a row        - play that video
    ///   x on a row   - remove it (tap once more to confirm)
    /// </summary>
    public class FavoritesPage {
        const int HeaderH = 40, RowsY = 44, RowH = 40, RowPitch = 44, RowsPerPage = 4, DeleteW = 48;
        const int FooterY = RowsY + RowsPerPage * RowPitch + 4;
        const int BackX = 6, BackW = 44, AddW = 86, AddX = Theme.ScreenWidth - Theme.Margin - AddW;
        const int ArrowW = 40, DownX = AddX - 6 - ArrowW, UpX = DownX - 4 - ArrowW;
        const int ButtonY = 4, ButtonH = 32;

        readonly Canvas canvas;
        readonly TouchInput touch;
        readonly string host;
        readonly int port;

        ArrayList links = new ArrayList(), titles = new ArrayList();
        int page;
        int pendingDelete = -1;     // row index waiting for its second tap
        string note = "";
        bool noteIsError;

        public FavoritesPage(Canvas canvas, TouchInput touch, string host, int port) {
            this.canvas = canvas;
            this.touch = touch;
            this.host = host;
            this.port = port;
        }

        /// <summary>Shows the page. Returns the link to play, or null to go back to the keyboard.</summary>
        public string Run(string typed) {
            this.pendingDelete = -1;
            this.SetNote("Loading favorites...", false);
            this.Draw();
            this.Load();
            this.Draw();
            while (true) {
                int[] e;
                while ((e = this.touch.Next()) != null) {
                    if (e[0] != TouchTracker.Up) continue;
                    var x = e[1];
                    var y = e[2];
                    if (this.pendingDelete >= 0 && !this.IsDeleteButton(this.pendingDelete, x, y)) {
                        // Any tap other than "Delete?" keeps the video (and does nothing else).
                        this.pendingDelete = -1;
                        this.Hint();
                        this.Draw();
                        continue;
                    }
                    if (y < HeaderH) {
                        if (x < BackX + BackW + 4) return null;
                        if (x >= AddX - 2) this.Add(typed);
                        else if (this.Pages > 1 && x >= UpX - 2 && x < DownX - 2) this.Turn(-1);
                        else if (this.Pages > 1 && x >= DownX - 2 && x < AddX - 2) this.Turn(1);
                        continue;
                    }
                    var row = (y - RowsY + 2) / RowPitch;
                    if (y < RowsY - 2 || row >= RowsPerPage) continue;
                    var index = this.page * RowsPerPage + row;
                    if (index >= this.links.Count) continue;
                    if (x >= Theme.ScreenWidth - Theme.Margin - DeleteW || index == this.pendingDelete) {
                        this.Delete(index);
                    }
                    else {
                        return (string)this.links[index];
                    }
                }
                Thread.Sleep(20);
            }
        }

        int Pages => this.links.Count == 0 ? 1 : (this.links.Count + RowsPerPage - 1) / RowsPerPage;

        /// <summary>True if (x, y) is on the "Delete?" button of the given favorite.</summary>
        bool IsDeleteButton(int index, int x, int y) {
            var row = index - this.page * RowsPerPage;
            if (row < 0 || row >= RowsPerPage) return false;
            var top = RowsY + row * RowPitch;
            return y >= top - 2 && y < top + RowH + 2 && x >= Theme.ScreenWidth - Theme.Margin - DeleteW - 40;
        }

        void Turn(int delta) {
            var next = this.page + delta;
            if (next < 0 || next >= this.Pages) return;
            this.page = next;
            this.pendingDelete = -1;
            this.Draw();
        }

        void Add(string typed) {
            if (typed.Length == 0) {
                this.SetNote("Type a link, ID or search words on the keyboard page first, then come back and tap + Add.", true);
                this.Draw();
                return;
            }
            this.SetNote("Looking up \"" + typed + "\"...", false);
            this.Draw();
            var answer = this.Ask("FAVADD " + typed);
            if (answer == null) return;
            if (answer.Length >= 3 && answer.Substring(0, 3) == "OK\t") {
                this.Load();
                this.page = 0;
                this.SetNote("Added: " + Line(answer.Substring(3)), false);
            }
            else {
                this.SetNote(Error(answer), true);
            }
            this.Draw();
        }

        void Delete(int index) {
            if (this.pendingDelete != index) {
                this.pendingDelete = index;
                this.SetNote("Tap Delete? again to remove it, or anything else to keep it.", false);
                this.Draw();
                return;
            }
            this.pendingDelete = -1;
            var title = (string)this.titles[index];
            if (this.Ask("FAVDEL " + this.links[index]) == null) return;
            this.Load();
            if (this.page >= this.Pages) this.page = this.Pages - 1;
            this.SetNote("Removed: " + title, false);
            this.Draw();
        }

        /// <summary>Fetches the list from the PC.</summary>
        void Load() {
            var answer = this.Ask("FAVS");
            if (answer == null) return;
            if (answer.Length >= 4 && answer.Substring(0, 4) == "ERR\t") {
                this.SetNote(Error(answer), true);
                return;
            }
            this.links = new ArrayList();
            this.titles = new ArrayList();
            var lines = answer.Split('\n');
            for (var i = 0; i < lines.Length; i++) {
                var line = Line(lines[i]);
                if (line.Length == 0) continue;
                var tab = line.IndexOf('\t');
                var link = tab < 0 ? line : line.Substring(0, tab);
                this.links.Add(link);
                this.titles.Add(tab < 0 || tab == line.Length - 1 ? link : line.Substring(tab + 1));
            }
            if (this.page >= this.Pages) this.page = this.Pages - 1;
            this.Hint();
        }

        void Hint() {
            this.SetNote(this.links.Count == 0
                ? "No favorites yet. Type a video on the keyboard page, then come here and tap + Add."
                : "Tap a video to play it.  x removes it.", false);
        }

        /// <summary>One request to the PC; null (with the reason shown) if it can't be reached.</summary>
        string Ask(string line) {
            try {
                return FrameClient.Request(this.host, this.port, line);
            }
            catch (Exception ex) {
                Debug.WriteLine("Favorites: " + ex.Message);
                this.SetNote("No answer from the PC at " + this.host + " (" + ex.Message + "). Is run_server.cmd running?", true);
                this.Draw();
                return null;
            }
        }

        void SetNote(string text, bool error) {
            this.note = text;
            this.noteIsError = error;
        }

        static string Line(string text) {
            var end = text.Length;
            while (end > 0 && (text[end - 1] == '\r' || text[end - 1] == '\n')) end--;
            return text.Substring(0, end);
        }

        static string Error(string answer) {
            var text = Line(answer);
            return text.Length > 4 && text.Substring(0, 4) == "ERR\t" ? text.Substring(4) : "The PC gave an unexpected answer.";
        }

        // -- Drawing ---------------------------------------------------------------------------

        void Draw() {
            var c = this.canvas;
            c.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);

            // Header: back, heart + title, page arrows, + Add.
            c.FillRoundRect(Theme.PanelDark, BackX, ButtonY, BackW, ButtonH, 8);
            var cx = BackX + BackW / 2;
            var cy = ButtonY + ButtonH / 2;
            c.ThickLine(Theme.White, cx + 5, cy - 9, cx - 4, cy, 3);
            c.ThickLine(Theme.White, cx - 4, cy, cx + 5, cy + 9, 3);
            DrawHeart(c, Theme.Down, BackX + BackW + 22, cy, 6);
            c.DrawText("Favorites", UiFont.XLarge, Theme.White, BackX + BackW + 40, 9);
            if (this.Pages > 1) {
                this.DrawArrowButton(UpX, true, this.page > 0);
                this.DrawArrowButton(DownX, false, this.page < this.Pages - 1);
            }
            c.FillRoundRect(Theme.Accent, AddX, ButtonY, AddW, ButtonH, 8);
            c.DrawTextCentered("+ Add", UiFont.Large, Theme.PanelDark, AddX + AddW / 2, ButtonY + 7);

            // Rows.
            var width = Theme.ScreenWidth - Theme.Margin * 2;
            for (var row = 0; row < RowsPerPage; row++) {
                var index = this.page * RowsPerPage + row;
                if (index >= this.links.Count) break;
                var y = RowsY + row * RowPitch;
                c.FillRoundRect(Theme.Panel, Theme.Margin, y, width, RowH, 8);
                var textW = width - DeleteW - 20;
                c.DrawText(c.Ellipsize((string)this.titles[index], UiFont.Medium, textW), UiFont.Medium, Theme.White, Theme.Margin + 10, y + 4);
                c.DrawText(c.Ellipsize((string)this.links[index], UiFont.Tiny, textW), UiFont.Tiny, Theme.TextDim, Theme.Margin + 10, y + 23);

                var dx = Theme.ScreenWidth - Theme.Margin - DeleteW;
                if (index == this.pendingDelete) {
                    var w = DeleteW + 40;
                    c.FillRoundRect(Theme.Down, dx - 40, y, w, RowH, 8);
                    c.DrawTextCentered("Delete?", UiFont.Medium, Theme.White, dx - 40 + w / 2, y + 12);
                }
                else {
                    c.FillRoundRect(Theme.PanelDark, dx + 4, y + 4, DeleteW - 8, RowH - 8, 6);
                    var mx = dx + DeleteW / 2;
                    var my = y + RowH / 2;
                    c.ThickLine(Theme.TextMuted, mx - 6, my - 6, mx + 6, my + 6, 2);
                    c.ThickLine(Theme.TextMuted, mx - 6, my + 6, mx + 6, my - 6, 2);
                }
            }

            // Footer: what just happened, or a hint; the page number.
            var noteW = Theme.ScreenWidth - Theme.Margin * 2 - (this.Pages > 1 ? 50 : 0);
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

        void DrawArrowButton(int x, bool up, bool enabled) {
            var c = this.canvas;
            c.FillRoundRect(Theme.PanelDark, x, ButtonY, ArrowW, ButtonH, 8);
            var color = enabled ? Theme.White : Theme.Panel;
            var cx = x + ArrowW / 2;
            var cy = ButtonY + ButtonH / 2;
            if (up) c.FillTriangle(color, cx - 8, cy + 5, cx + 8, cy + 5, cx, cy - 6);
            else c.FillTriangle(color, cx - 8, cy - 5, cx + 8, cy - 5, cx, cy + 6);
        }

        /// <summary>A heart about 4r wide, centred on (cx, cy): two circles on top of a triangle.</summary>
        public static void DrawHeart(Canvas c, System.Drawing.Color color, int cx, int cy, int r) {
            c.FillCircle(color, cx - r, cy - r / 2, r);
            c.FillCircle(color, cx + r, cy - r / 2, r);
            c.FillTriangle(color, cx - 2 * r + 1, cy, cx + 2 * r - 1, cy, cx, cy + 2 * r);
        }
    }
}
