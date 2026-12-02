using System.Drawing;

namespace VideoBench {
    /// <summary>
    /// The 480x272 display: text pages between tests, and direct access to the Graphics for
    /// drawing frames. Uses a single brush (a new SolidBrush per colour makes finalizable garbage).
    /// </summary>
    public class Screen {
        public const int Width = 480, Height = 272;

        public static readonly Color Background = Color.FromArgb(18, 22, 30);
        public static readonly Color Text = Color.FromArgb(230, 234, 240);
        public static readonly Color Muted = Color.FromArgb(140, 150, 165);
        public static readonly Color Accent = Color.FromArgb(110, 190, 255);
        public static readonly Color Good = Color.FromArgb(120, 220, 140);
        public static readonly Color Bad = Color.FromArgb(255, 120, 110);

        public readonly Graphics Graphics;
        readonly Font small, large;
        readonly SolidBrush brush = new SolidBrush(Color.White);

        public Screen(Graphics graphics) {
            this.Graphics = graphics;
            this.small = Resources.GetFont(Resources.FontResources.FontSmall);
            this.large = Resources.GetFont(Resources.FontResources.FontLarge);
        }

        public int SmallLine => this.small.Height + 3;

        public void Clear() {
            this.brush.Color = Background;
            this.Graphics.FillRectangle(this.brush, 0, 0, Width, Height);
        }

        public void Title(string text, int y) {
            this.brush.Color = Accent;
            this.Graphics.DrawString(text, this.large, this.brush, 10, y);
        }

        public void Line(string text, Color color, int x, int y) {
            this.brush.Color = color;
            this.Graphics.DrawString(text, this.small, this.brush, x, y);
        }

        /// <summary>A whole page: a title and some lines, shown at once.</summary>
        public void Page(string title, string[] lines, Color color) {
            this.Clear();
            this.Title(title, 10);
            var y = 44;
            for (var i = 0; i < lines.Length; i++) {
                this.Line(lines[i], color, 10, y);
                y += this.SmallLine;
            }
            this.Graphics.Flush();
        }

        public void Flush() => this.Graphics.Flush();
    }
}
