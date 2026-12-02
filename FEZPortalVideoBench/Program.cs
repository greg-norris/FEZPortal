using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Display;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Native;
using GHIElectronics.TinyCLR.Pins;

namespace VideoBench {
    /// <summary>
    /// Video benchmark: how fast can the Portal receive JPEG frames over Wi-Fi, decode them and put
    /// them on the screen? Run Server\bench_server.py on a PC first (see README.md). Results are
    /// shown on the screen at the end and written to the Output window.
    /// </summary>
    class Program {
        // --- Settings. Anything here can also be set in VideoBench\bench.txt on the SD card. ---

        /// <summary>The PC running bench_server.py (it prints its address when it starts).</summary>
        public const string ServerHost = "10.1.10.18";
        public const int ServerPort = 5000;

        /// <summary>
        /// SPI clock to the Wi-Fi module. The other Portal apps use 4 MHz, which limits the data rate
        /// to at most 500 KB/s before overhead. The module allows up to 48 MHz; try 12 or 24 next.
        /// </summary>
        public const int WifiSpiHz = 24000000;

        /// <summary>Leave empty to use HolidayLights\wifi.txt or Portal\wifi.txt from the SD card.</summary>
        public const string WifiSsid = "Hacked", WifiPassword = "hackme123";

        /// <summary>Like PortalDesktop and Holiday Lights: the screen rotated 180°.</summary>
        const bool UpsideDown = true;

        const int StreamSeconds = 8;
        const int FrameBufferSize = 96 * 1024;   // two of these; bigger frames are counted but skipped

        static readonly Mode[] Modes = {
            new Mode("Full screen 480x272, quality 50", 480, 272, 50, false),
            new Mode("Two-thirds 320x182, q60, stretched", 320, 182, 60, true),
            new Mode("Half size 240x136, q75, stretched", 240, 136, 75, true),
            new Mode("Half size 240x136, q50, stretched", 240, 136, 50, true),
        };

        static void Main() {
            var screen = new Screen(Graphics.FromHdc(StartDisplay()));
            screen.Page("Video benchmark", new[] { "Reading settings..." }, Screen.Text);

            var settings = new Settings();
            settings.Load();
            if (settings.Server.Length == 0) {
                Fail(screen, "No server address", new[] {
                    "Set server=<PC's IP address> in VideoBench\\bench.txt",
                    "on the SD card, or ServerHost in Program.cs.",
                    "bench_server.py prints the address when it starts.",
                });
            }
            if (settings.Ssid.Length == 0) {
                Fail(screen, "No Wi-Fi network", settings.SdProblem != null
                    ? new[] {
                        settings.SdProblem,
                        "Insert the card that has HolidayLights\\wifi.txt or",
                        "Portal\\wifi.txt, or set WifiSsid and WifiPassword",
                        "in Program.cs.",
                    }
                    : new[] {
                        "Put ssid= and password= in VideoBench\\bench.txt,",
                        "or keep HolidayLights\\wifi.txt / Portal\\wifi.txt on the card,",
                        "or set WifiSsid and WifiPassword in Program.cs.",
                    });
            }

            var spiMHz = settings.WifiSpiHz / 1000000;
            screen.Page("Video benchmark", new[] {
                "Joining " + settings.Ssid + " (from " + settings.WifiSource + ")...",
                "Wi-Fi SPI clock " + spiMHz + " MHz",
            }, Screen.Text);
            var wifi = new Wifi();
            bool joined;
            try {
                joined = wifi.Connect(settings.Ssid, settings.Password, settings.WifiSpiHz);
            }
            catch (Exception ex) {
                Fail(screen, "Wi-Fi error", new[] { ex.Message });
                return;
            }
            if (!joined) Fail(screen, "Wi-Fi", new[] { "Couldn't join " + settings.Ssid + " within 30 s." });

            var rssi = wifi.Rssi();
            var header = "Wi-Fi SPI " + spiMHz + " MHz, signal " + rssi + " dBm, CPU " + ClockName() +
                         ", " + Memory.ManagedMemory.FreeBytes / 1024 + " KB free";
            Debug.WriteLine("Bench: " + header);
            Debug.WriteLine("Bench: Portal " + wifi.IpAddress + ", server " + settings.Server + ":" + settings.Port);

            Bench bench = null;
            try {
                bench = new Bench(screen, settings.Server, settings.Port, StreamSeconds, FrameBufferSize);
            }
            catch (OutOfMemoryException) {
                Fail(screen, "Out of memory", new[] {
                    "Two " + FrameBufferSize / 1024 + " KB frame buffers don't fit.",
                    "Make FrameBufferSize in Program.cs smaller.",
                });
            }
            for (var i = 0; i < Modes.Length; i++) bench.Run(Modes[i]);

            ShowResults(screen, header);
            Thread.Sleep(Timeout.Infinite);
        }

        /// <summary>Three lines per mode, also written to the Output window as one block.</summary>
        static void ShowResults(Screen screen, string header) {
            screen.Clear();
            screen.Title("Video benchmark results", 6);
            screen.Line(header, Screen.Muted, 10, 30);
            var y = 48;
            // Squeeze the lines together if all the modes wouldn't otherwise fit on the screen.
            var step = screen.SmallLine;
            var gap = 6;
            if (y + Modes.Length * (3 * step + gap) > Screen.Height) {
                gap = 2;
                step = (Screen.Height - y - Modes.Length * gap) / (Modes.Length * 3);
            }
            Debug.WriteLine("===== Video benchmark results =====");
            Debug.WriteLine(header);
            for (var i = 0; i < Modes.Length; i++) {
                var m = Modes[i];
                var total = m.DecodeMs < 0 ? -1 : m.DecodeMs + m.DrawMs + m.FlushMs;
                var lines = new[] {
                    m.Name + " - " + Bench.D1(m.FrameKB) + " KB per frame",
                    "  Decode " + Bench.D1(m.DecodeMs) + " + draw " + Bench.D1(m.DrawMs) + " + flush " +
                        Bench.D1(m.FlushMs) + " = " + Bench.D1(total) + " ms (max " +
                        Bench.D1(total > 0 ? 1000 / total : -1) + " fps)",
                    m.Error != null
                        ? "  FAILED: " + m.Error
                        : "  Wi-Fi " + Bench.D1(m.NetFps) + " fps (" + Bench.D1(m.NetKBps) + " KB/s) | play " +
                          Bench.D1(m.PlayFps) + " | pipelined " + Bench.D1(m.PipeFps) + " fps",
                };
                for (var j = 0; j < lines.Length; j++) {
                    screen.Line(lines[j], j == 0 ? Screen.Text : (m.Error != null && j == 2 ? Screen.Bad : Screen.Muted), 10, y);
                    y += step;
                    Debug.WriteLine(lines[j]);
                }
                y += gap;
            }
            Debug.WriteLine("===================================");
            screen.Flush();
        }

        static string ClockName() {
            try {
                var clock = Power.GetSystemClock();
                return clock == SystemClock.High ? "High" : clock == SystemClock.Low ? "Low" :
                       clock == SystemClock.Overclock ? "Overclock" : "?";
            }
            catch {
                return "?";
            }
        }

        static void Fail(Screen screen, string title, string[] lines) {
            for (var i = 0; i < lines.Length; i++) Debug.WriteLine("Bench: " + title + ": " + lines[i]);
            screen.Page(title, lines, Screen.Bad);
            Thread.Sleep(Timeout.Infinite);
        }

        /// <summary>Turns on the backlight and sets up the Portal's 4.3" 480x272 display.</summary>
        static IntPtr StartDisplay() {
            var backlight = GpioController.GetDefault().OpenPin(SC20260.GpioPin.PA15);
            backlight.SetDriveMode(GpioPinDriveMode.Output);
            backlight.Write(GpioPinValue.High);

            var display = DisplayController.GetDefault();
            display.SetConfiguration(new ParallelDisplayControllerSettings {
                Width = Screen.Width,
                Height = Screen.Height,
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
