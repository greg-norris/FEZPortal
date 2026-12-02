using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using GHIElectronics.TinyCLR.Devices.Storage;
using GHIElectronics.TinyCLR.IO;
using GHIElectronics.TinyCLR.Pins;

namespace VideoPlayer {
    /// <summary>A Wi-Fi network and its password ("" for an open network).</summary>
    public class WifiNetwork {
        public readonly string Ssid;
        public readonly string Password;

        public WifiNetwork(string ssid, string password) {
            this.Ssid = ssid;
            this.Password = password ?? "";
        }
    }

    /// <summary>
    /// Where to find the frame server and which Wi-Fi to join. Starts from the constants in
    /// Program.cs, then takes anything set on the SD card:
    ///   VideoPlayer\wifi.txt    - networks joined on the Wi-Fi page, last used first (written by this app)
    ///   VideoPlayer\player.txt  - server=, port=, spimhz=, ssid=, password= (all optional)
    ///   HolidayLights\wifi.txt and Portal\wifi.txt - their networks are offered on the Wi-Fi page too
    /// The first known network is joined at start-up: wifi.txt's, else player.txt's, else Program.cs's,
    /// else the other apps'. Only VideoPlayer\wifi.txt is ever written.
    /// </summary>
    public class Settings {
        public const int MaxNetworks = 8;
        const string WifiFile = "VideoPlayer\\wifi.txt";

        public string Server = Program.ServerHost;
        public int Port = Program.ServerPort;
        public int WifiSpiHz = Program.WifiSpiHz;

        /// <summary>Known networks, the one to join at start-up first. Replaced, never changed, on edits.</summary>
        public ArrayList Networks = new ArrayList();

        /// <summary>Why the SD card couldn't be read, or null if it was.</summary>
        public string SdProblem;

        StorageController storage;
        string drive;

        public string Ssid => this.Networks.Count > 0 ? ((WifiNetwork)this.Networks[0]).Ssid : "";
        public string Password => this.Networks.Count > 0 ? ((WifiNetwork)this.Networks[0]).Password : "";

        public void Load() {
            var list = new ArrayList();
            try {
                this.storage = StorageController.FromName(SC20260.StorageController.SdCard);
                var mounted = FileSystem.Mount(this.storage.Hdc);
                if (mounted == null) throw new Exception("mount failed");
                this.drive = mounted.Name;
            }
            catch (Exception ex) {
                // No card in the slot shows up as InvalidOperationException in FileSystem.Initialize.
                this.SdProblem = "No SD card found (or it can't be read).";
                Debug.WriteLine("SD: not available: " + ex.Message);
            }

            if (this.drive != null) {
                AddAll(list, Read(this.drive + WifiFile));
                var file = Read(this.drive + "VideoPlayer\\player.txt");
                if (file != null) {
                    var server = Get(file, "server", "");
                    if (server.Length > 0) this.Server = server;
                    this.Port = ToInt(Get(file, "port", null), this.Port);
                    var mhz = ToInt(Get(file, "spimhz", null), 0);
                    if (mhz > 0) this.WifiSpiHz = mhz * 1000000;
                    Add(list, Get(file, "ssid", ""), Get(file, "password", ""));
                }
            }
            Add(list, Program.WifiSsid, Program.WifiPassword);
            if (this.drive != null) {
                AddAll(list, Read(this.drive + "HolidayLights\\wifi.txt"));
                AddAll(list, Read(this.drive + "Portal\\wifi.txt"));
            }
            this.Networks = list;
        }

        public WifiNetwork Find(string ssid) {
            foreach (WifiNetwork n in this.Networks) {
                if (n.Ssid == ssid) return n;
            }
            return null;
        }

        /// <summary>Puts a network first (it's joined at the next start-up) and saves the list; false if it couldn't be saved.</summary>
        public bool Remember(string ssid, string password) {
            var list = new ArrayList();
            list.Add(new WifiNetwork(ssid, password));
            foreach (WifiNetwork n in this.Networks) {
                if (n.Ssid != ssid && list.Count < MaxNetworks) list.Add(n);
            }
            this.Networks = list;
            return this.Save();
        }

        public void Forget(string ssid) {
            var list = new ArrayList();
            foreach (WifiNetwork n in this.Networks) {
                if (n.Ssid != ssid) list.Add(n);
            }
            this.Networks = list;
            this.Save();
        }

        /// <summary>Writes VideoPlayer\wifi.txt (as ssid/password, ssid2/password2... like Portal\wifi.txt).</summary>
        bool Save() {
            if (this.drive == null) return false;
            var sb = new StringBuilder();
            sb.Append("# Wi-Fi networks for the video player, last used first. Written by the Wi-Fi page.\r\n");
            for (var i = 0; i < this.Networks.Count; i++) {
                var n = (WifiNetwork)this.Networks[i];
                var suffix = i == 0 ? "" : (i + 1).ToString();
                sb.Append("ssid").Append(suffix).Append("=").Append(n.Ssid).Append("\r\n");
                sb.Append("password").Append(suffix).Append("=").Append(n.Password).Append("\r\n");
            }
            try {
                var folder = this.drive + "VideoPlayer";
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                var path = this.drive + WifiFile;
                if (File.Exists(path)) File.Delete(path);   // WriteAllBytes doesn't shorten an existing file everywhere
                File.WriteAllBytes(path, Encoding.UTF8.GetBytes(sb.ToString()));
                FileSystem.Flush(this.storage.Hdc);
                return true;
            }
            catch (Exception ex) {
                Debug.WriteLine("SD: can't write " + WifiFile + ": " + ex.Message);
                return false;
            }
        }

        static void Add(ArrayList list, string ssid, string password) {
            if (ssid == null || ssid.Length == 0 || list.Count >= MaxNetworks) return;
            foreach (WifiNetwork n in list) {
                if (n.Ssid == ssid) return;
            }
            list.Add(new WifiNetwork(ssid, password));
        }

        /// <summary>Adds ssid/password, ssid2/password2... from a wifi.txt file (null is skipped).</summary>
        static void AddAll(ArrayList list, string text) {
            if (text == null) return;
            for (var i = 1; i <= MaxNetworks; i++) {
                var suffix = i == 1 ? "" : i.ToString();
                Add(list, Get(text, "ssid" + suffix, ""), Get(text, "password" + suffix, ""));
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
