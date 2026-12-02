using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using GHIElectronics.TinyCLR.Devices.Storage;
using GHIElectronics.TinyCLR.IO;
using GHIElectronics.TinyCLR.Pins;

namespace VideoBench {
    /// <summary>
    /// Where to find the frame server and which Wi-Fi to join. Starts from the constants in
    /// Program.cs, then takes anything set on the SD card:
    ///   VideoBench\bench.txt  - server=, port=, spimhz=, ssid=, password= (all optional)
    ///   HolidayLights\wifi.txt or Portal\wifi.txt - the first ssid=/password=, if bench.txt has none
    /// The card is only read, never written.
    /// </summary>
    public class Settings {
        public string Server = Program.ServerHost;
        public int Port = Program.ServerPort;
        public int WifiSpiHz = Program.WifiSpiHz;
        public string Ssid = Program.WifiSsid;
        public string Password = Program.WifiPassword;
        public string WifiSource = "Program.cs";

        /// <summary>Why the SD card couldn't be read, or null if it was.</summary>
        public string SdProblem;

        public void Load() {
            string drive;
            try {
                var controller = StorageController.FromName(SC20260.StorageController.SdCard);
                var mounted = FileSystem.Mount(controller.Hdc);
                if (mounted == null) throw new Exception("mount failed");
                drive = mounted.Name;
            }
            catch (Exception ex) {
                // No card in the slot shows up as InvalidOperationException in FileSystem.Initialize.
                this.SdProblem = "No SD card found (or it can't be read).";
                Debug.WriteLine("SD: not available: " + ex.Message);
                return;
            }

            var bench = Read(drive + "VideoBench\\bench.txt");
            if (bench != null) {
                var server = Get(bench, "server", "");
                if (server.Length > 0) this.Server = server;
                this.Port = ToInt(Get(bench, "port", null), this.Port);
                var mhz = ToInt(Get(bench, "spimhz", null), 0);
                if (mhz > 0) this.WifiSpiHz = mhz * 1000000;
                var ssid = Get(bench, "ssid", "");
                if (ssid.Length > 0) {
                    this.Ssid = ssid;
                    this.Password = Get(bench, "password", "");
                    this.WifiSource = "VideoBench\\bench.txt";
                }
            }
            if (this.Ssid.Length > 0) return;

            var files = new[] { "HolidayLights\\wifi.txt", "Portal\\wifi.txt" };
            for (var i = 0; i < files.Length; i++) {
                var text = Read(drive + files[i]);
                if (text == null) continue;
                var ssid = Get(text, "ssid", "");
                if (ssid.Length == 0) continue;
                this.Ssid = ssid;
                this.Password = Get(text, "password", "");
                this.WifiSource = files[i];
                return;
            }
        }

        static string Read(string path) {
            try {
                if (!File.Exists(path)) return null;
                var bytes = File.ReadAllBytes(path);
                var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;   // skip a UTF-8 BOM
                return new string(Encoding.UTF8.GetChars(bytes, start, bytes.Length - start));
            }
            catch (Exception ex) {
                Debug.WriteLine("SD: can't read " + path + ": " + ex.Message);
                return null;
            }
        }

        /// <summary>The value of the first "key=value" line for key, or fallback. Lines starting with # are comments.</summary>
        static string Get(string text, string key, string fallback) {
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++) {
                var line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (line.Substring(0, eq).Trim().ToLower() != key) continue;
                return line.Substring(eq + 1).Trim();
            }
            return fallback;
        }

        static int ToInt(string text, int fallback) {
            if (text == null || text.Length == 0) return fallback;
            try {
                return int.Parse(text);
            }
            catch {
                return fallback;
            }
        }
    }
}
