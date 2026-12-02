using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Display;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Pins;
using VideoPlayer.Ui;

namespace VideoPlayer {
    /// <summary>
    /// Video player (no sound). Type a YouTube link, a video ID or search words on the Portal;
    /// Server\video_server.py on a PC fetches the video and streams it back as small JPEG frames,
    /// shown full screen. Tap the screen to stop and pick another.
    /// </summary>
    class Program {
        // --- Settings. Anything here can also be set in VideoPlayer\player.txt on the SD card. ---

        /// <summary>The PC running video_server.py (it prints its address when it starts).</summary>
        public const string ServerHost = "10.1.10.18";
        public const int ServerPort = 5000;

        /// <summary>
        /// SPI clock to the Wi-Fi module. FEZPortalVideoBench measured ~31 KB/s at 4 MHz (what the
        /// other Portal apps use), ~81 KB/s at 12 MHz and ~100 KB/s at 24 MHz.
        /// </summary>
        public const int WifiSpiHz = 24000000;

        /// <summary>
        /// The network joined at start-up, unless the SD card names one (see Settings.cs). Tap the
        /// Wi-Fi name on the home screen to join another; with an SD card that choice is kept.
        /// </summary>
        public const string WifiSsid = "Hacked", WifiPassword = "hackme123";

        /// <summary>
        /// Rotates the whole screen 180° (PortalDesktop and Holiday Lights use true, for a Portal
        /// mounted the other way up). It turns text and video together; the server's --flip turns
        /// only the video, so leave that off. False here: with true, this Portal showed everything
        /// upside down.
        /// </summary>
        const bool UpsideDown = false;

        /// <summary>Shows the frame rate in the top-left corner while playing.</summary>
        const bool ShowFps = true;

        /// <summary>What the text box holds the first time.</summary>
        const string FirstVideo = "https://youtu.be/0KtH6_i0wfA";

        const int FrameBufferSize = 48 * 1024;   // two of these; even 480x272 q75 frames are ~24 KB

        static Canvas canvas;
        static TouchInput touch;

        static void Main() {
            canvas = new Canvas(Graphics.FromHdc(StartDisplay()));
            Message("Video player", "Starting...", false);

            try {
                touch = new TouchInput(UpsideDown);
            }
            catch (Exception ex) {
                Debug.WriteLine("Touch: " + ex.Message);
            }

            var settings = new Settings();
            settings.Load();
            if (settings.Server.Length == 0) {
                Stop("No server address", "Set ServerHost in Program.cs, or server= in VideoPlayer\\player.txt on the SD card.");
            }
            wifi = new Wifi(settings.WifiSpiHz);
            wifiPage = touch == null ? null : new WifiPage(canvas, touch, wifi, settings);
            if (settings.Ssid.Length > 0) {
                JoinAtStart(settings.Ssid, settings.Password);
            }
            else if (wifiPage != null) {
                wifiPage.Run();
            }
            else {
                Stop("No Wi-Fi network", (settings.SdProblem ?? "No ssid= found on the SD card.") +
                     " Set WifiSsid and WifiPassword in Program.cs.");
            }

            var server = settings.Server + ":" + settings.Port;
            var player = new Player(canvas, touch, FrameBufferSize, ShowFps);
            var keyboard = new Keyboard();
            var favorites = touch == null ? null : new FavoritesPage(canvas, touch, settings.Server, settings.Port);
            var request = FirstVideo;
            while (true) {
                request = AskForVideo(keyboard, favorites, request, "PC " + server);
                try {
                    var result = player.Play(settings.Server, settings.Port, request, request);
                    if (result != null) {
                        Message("Video player", result, true);
                        WaitForTap();
                    }
                }
                catch (Exception ex) {
                    Debug.WriteLine("Player: " + ex.Message);
                    if (!wifi.Connected) {
                        Message("No Wi-Fi", "The Portal isn't on a Wi-Fi network. Tap the Wi-Fi name at the top of the home " +
                                "screen to pick one.", true);
                    }
                    else {
                        Message("Can't get the video", "No answer from the PC at " + server + " (" + ex.Message +
                                "). Is run_server.cmd running there?", true);
                    }
                    WaitForTap();
                }
            }
        }

        static Wifi wifi;
        static WifiPage wifiPage;

        /// <summary>
        /// Joins the saved network, waiting until it's in. With a touch panel, a tap opens the Wi-Fi
        /// page instead (to pick another network, or go on without one).
        /// </summary>
        static void JoinAtStart(string ssid, string password) {
            var footer = wifiPage == null ? null : "Tap to pick another network";
            Message("Video player", "Joining " + ssid + "...", footer);
            try {
                wifi.Begin(ssid, password);
            }
            catch (Exception ex) {
                Debug.WriteLine("Wi-Fi: " + ex.Message);
                if (wifiPage == null) Stop("Wi-Fi error", ex.Message);
                Message("Wi-Fi error", ex.Message, true);
                WaitForTap();
                wifiPage.Run();
                return;
            }
            if (wifiPage != null) {
                while (touch.Next() != null) { }
            }
            for (var tick = 1; !wifi.HasAddress; tick++) {
                if (wifiPage != null) {
                    int[] e;
                    while ((e = touch.Next()) != null) {
                        if (e[0] != TouchTracker.Up) continue;
                        wifiPage.Run();
                        return;
                    }
                }
                if (tick % 300 == 0) Message("Video player", "Joining " + ssid + " (try " + (tick / 300 + 1) + ")...", footer);
                Thread.Sleep(100);
            }
        }

        // The heart button (top right of the home screen) that opens the favorites page.
        const int HeartW = 44, HeartH = 30, HeartX = Theme.ScreenWidth - Theme.Margin - HeartW, HeartY = 2;

        // The Wi-Fi button left of it (its width follows the network name) that opens the Wi-Fi page.
        const int WifiRight = HeartX - 6, WifiMaxW = 170;
        static int wifiLeft = WifiRight;

        /// <summary>
        /// The home screen: a text box and keyboard, the Wi-Fi name and the heart for favorites.
        /// Returns what was typed when Play is pressed, or the favorite tapped. Without a touch
        /// panel it just plays the last request again.
        /// </summary>
        static string AskForVideo(Keyboard keyboard, FavoritesPage favorites, string last, string info) {
            if (touch == null) return last;
            keyboard.Reset("YouTube link, video ID or search words", "Play", false, 200);
            keyboard.Text = last;
            keyboard.ClearOnTap = true;
            DrawHome(keyboard, info);
            while (true) {
                int[] e;
                while ((e = touch.Next()) != null) {
                    if (e[0] != TouchTracker.Up) continue;
                    if (e[1] >= HeartX - 4 && e[2] < HeartY + HeartH + 2) {
                        var picked = favorites.Run(keyboard.Text.Trim());
                        if (picked != null) return picked;
                        DrawHome(keyboard, info);
                        continue;
                    }
                    if (e[1] >= wifiLeft - 4 && e[1] < HeartX - 4 && e[2] < HeartY + HeartH + 2) {
                        wifiPage.Run();
                        DrawHome(keyboard, info);
                        continue;
                    }
                    var result = keyboard.Tap(e[1], e[2]);
                    if (result == Keyboard.Done && keyboard.Text.Trim().Length > 0) return keyboard.Text.Trim();
                    if (result == Keyboard.Changed) DrawHome(keyboard, info);
                }
                Thread.Sleep(20);
            }
        }

        static void DrawHome(Keyboard keyboard, string info) {
            canvas.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
            canvas.DrawText("Video player", UiFont.Large, Theme.Accent, Theme.Margin, 8);

            // Wi-Fi button: the fan (lit when connected) and the network name.
            var connected = wifi.Connected;
            var name = connected ? wifi.Ssid : "No Wi-Fi";
            var nameW = canvas.MeasureText(name, UiFont.Small);
            if (nameW > WifiMaxW - 40) nameW = WifiMaxW - 40;
            wifiLeft = WifiRight - nameW - 40;
            canvas.FillRoundRect(Theme.PanelDark, wifiLeft, HeartY, WifiRight - wifiLeft, HeartH, 8);
            WifiPage.DrawWifiIcon(canvas, wifiLeft + 6, HeartY + 7, connected ? 3 : 0, Theme.AccentSoft, Theme.TextDim);
            canvas.DrawText(canvas.Ellipsize(name, UiFont.Small, nameW), UiFont.Small, connected ? Theme.White : Theme.Down,
                wifiLeft + 34, HeartY + 8);

            var right = wifiLeft - 8;
            canvas.DrawTextRight(info, UiFont.Tiny, Theme.TextDim, right, 6);
            canvas.DrawTextRight("Tap the box to clear it", UiFont.Tiny, Theme.TextDim, right, 19);
            canvas.FillRoundRect(Theme.PanelDark, HeartX, HeartY, HeartW, HeartH, 8);
            FavoritesPage.DrawHeart(canvas, Theme.Down, HeartX + HeartW / 2, HeartY + HeartH / 2 - 1, 5);
            keyboard.Draw(canvas);
            canvas.Flush();
        }

        /// <summary>A full-screen message: a title and wrapped text.</summary>
        static void Message(string title, string text, bool tapToContinue) =>
            Message(title, text, tapToContinue ? "Tap to continue" : null);

        /// <summary>A full-screen message: a title, wrapped text and a footer line (shown only with a touch panel).</summary>
        static void Message(string title, string text, string footer) {
            canvas.FillRect(Theme.Background, 0, 0, Theme.ScreenWidth, Theme.ScreenHeight);
            canvas.DrawTextCentered(title, UiFont.XLarge, Theme.Accent, Theme.ScreenWidth / 2, 70);
            var y = 110;
            var lines = canvas.Wrap(text, UiFont.Medium, Theme.ScreenWidth - 40);
            for (var i = 0; i < lines.Count && i < 5; i++) {
                canvas.DrawTextCentered((string)lines[i], UiFont.Medium, Theme.White, Theme.ScreenWidth / 2, y);
                y += canvas.LineHeight(UiFont.Medium) + 4;
            }
            if (footer != null && touch != null) {
                canvas.DrawTextCentered(footer, UiFont.Small, Theme.TextDim, Theme.ScreenWidth / 2, Theme.ScreenHeight - 28);
            }
            canvas.Flush();
        }

        /// <summary>Waits for a tap (or 5 seconds without a touch panel). Earlier touches are ignored.</summary>
        static void WaitForTap() {
            if (touch == null) {
                Thread.Sleep(5000);
                return;
            }
            while (touch.Next() != null) { }
            while (true) {
                int[] e;
                while ((e = touch.Next()) != null) {
                    if (e[0] == TouchTracker.Up) return;
                }
                Thread.Sleep(20);
            }
        }

        static void Stop(string title, string text) {
            Debug.WriteLine("Player: " + title + ": " + text);
            Message(title, text, false);
            Thread.Sleep(Timeout.Infinite);
        }

        /// <summary>Turns on the backlight and sets up the Portal's 4.3" 480x272 display.</summary>
        static IntPtr StartDisplay() {
            var backlight = GpioController.GetDefault().OpenPin(SC20260.GpioPin.PA15);
            backlight.SetDriveMode(GpioPinDriveMode.Output);
            backlight.Write(GpioPinValue.High);

            var display = DisplayController.GetDefault();
            display.SetConfiguration(new ParallelDisplayControllerSettings {
                Width = Theme.ScreenWidth,
                Height = Theme.ScreenHeight,
                DataFormat = DisplayDataFormat.Rgb565,
                Orientation = UpsideDown ? DisplayOrientation.Degrees180 : DisplayOrientation.Degrees0,
                PixelClockRate = 10000000,
                PixelPolarity = false,
                DataEnablePolarity = false,
                DataEnableIsFixed = false,
                HorizontalFrontPorch = 2,
                HorizontalBackPorch = 2,
                HorizontalSyncPulseWidth = 41,
                HorizontalSyncPolarity = false,
                VerticalFrontPorch = 2,
                VerticalBackPorch = 2,
                VerticalSyncPulseWidth = 10,
                VerticalSyncPolarity = false,
            });
            display.Enable();
            return display.Hdc;
        }
    }
}
