using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using HolidayLights.App;
using HolidayLights.Lights;
using HolidayLights.Ui;

namespace HolidayLights.Preview {
    /// <summary>
    /// Renders the Holiday Lights pages to PNGs on the PC with the same drawing code and fonts as the
    /// Portal, drives them with simulated touches, and checks the bytes that go to the strip.
    /// </summary>
    static class Program {
        class FakeStore : ISettingsStore {
            public string Saved;
            public bool Present => true;
            public bool Save(string text) {
                this.Saved = text;
                Console.WriteLine("(would save lights.txt)");
                return true;
            }
        }

        /// <summary>Stands in for the Portal's network thread: a scan finds three networks, joins are recorded.</summary>
        class FakeNet : INetHost {
            readonly NetState net;
            public string Joined, JoinedPassword, SetUp;
            public int Saves;
            public FakeNet(NetState net) { this.net = net; }
            public void ScanWifi() {
                lock (this.net) {
                    this.net.Scan = new[] { "HomeNet", "Neighbours 5G", "CoffeeShop" };
                    this.net.Scanning = false;
                    this.net.Version++;
                }
            }
            public void JoinWifi(string ssid, string password) {
                this.Joined = ssid;
                this.JoinedPassword = password;
                lock (this.net) {
                    this.net.Wifi = WifiStatus.Connecting;
                    this.net.WifiSsid = ssid;
                    this.net.WifiMessage = "Connecting to " + ssid + "...";
                    this.net.Version++;
                }
            }
            public void SaveWifi() => this.Saves++;
            public void SetUpDuino(string hotspot) => this.SetUp = hotspot;
        }

        static string outDir;
        static int failures;

        static int Main(string[] args) {
            if (args.Length != 3) {
                Console.Error.WriteLine("usage: LightsPreview <font dir> <sd card dir> <out dir>");
                return 1;
            }
            var fontDir = args[0];
            var sdDir = args[1];
            outDir = args[2];
            Directory.CreateDirectory(outDir);

            // The sample file on the SD card copy must match the built-in defaults.
            var sample = File.ReadAllText(Path.Combine(sdDir, LightSettings.FileName)).Replace("\r\n", "\n");
            Check("SdCard lights.txt matches the built-in defaults", sample == LightSettings.DefaultText.Replace("\r\n", "\n"));
            var wifiSample = File.ReadAllText(Path.Combine(sdDir, WifiConfig.FileName)).Replace("\r\n", "\n");
            Check("SdCard wifi.txt matches the built-in default", wifiSample == WifiConfig.DefaultText.Replace("\r\n", "\n"));
            ClockChecks();

            var settings = new LightSettings();
            settings.Load(null);
            Check("defaults: 160 LEDs, GRB, 1 A, rainbow", settings.Count == 160 && LightSettings.Orders[settings.Order] == "GRB" &&
                  settings.PowerLimit == 1000 && settings.Effect == LightSettings.Rainbow);

            EncodingChecks();
            TouchChecks();

            var engine = new LightEngine(settings);
            var store = new FakeStore();
            var canvas = new Canvas(Theme.ScreenWidth, Theme.ScreenHeight, fontDir);
            // Connected, with the clock set and New York's time zone (UTC-5 in December).
            var net = new NetState();
            net.Config.Load("ssid=HomeNet\r\npassword=secret1\r\nssid2=Cabin\r\npassword2=pw\r\n");
            net.Wifi = WifiStatus.Connected;
            net.WifiSsid = "HomeNet";
            net.IpAddress = "192.168.1.42";
            net.SignalStrength = -58;
            net.TimeKnown = true;
            net.TimeZone = "America/New_York";
            Clock.OffsetSeconds = -5 * 3600;
            var host = new FakeNet(net);
            var app = new LightsApp(settings, engine, store, net, host, canvas);
            var t = new DateTime(2026, 12, 24, 23, 0, 0);

            // Every main-page effect, a couple of seconds in.
            for (var effect = 0; effect < LightSettings.MainEffects; effect++) {
                var e = effect;
                var b = MainButton(e);
                app.Touch(0, b.X, b.Y);
                app.Touch(2, b.X, b.Y);
                if (effect == LightSettings.Chase) Tap(app, 200, 176);              // a blue-green from the colour bar
                if (effect == LightSettings.Twinkle) Tap(app, 442, 176);            // cool white
                if (effect == LightSettings.Comet) Tap(app, 40, 176);               // orange-red
                Run(app, engine, ref t, 2000);
                Save(canvas, "main-" + LightSettings.EffectNames[e].ToLower().Replace(" ", ""));
                Console.WriteLine(LightSettings.EffectNames[e] + ": about " + engine.Milliamps + " mA (wanted " + engine.WantedMilliamps + ")");
            }
            Check("tapping an effect selects it", settings.Effect == LightSettings.Classic);
            Check("Candy cane is off the main page", IndexOfName(LightSettings.EffectNames, "Candy cane") >= LightSettings.MainEffects);

            HolidayChecks(app, engine, canvas, settings, ref t);

            // Back on the main page, with Classic again for the checks below.
            var classic = MainButton(LightSettings.Classic);
            Tap(app, classic.X, classic.Y);
            Check("Classic is on again", settings.Effect == LightSettings.Classic && app.Current == app.Main);

            // Picking a colour while Classic runs switches to Solid.
            Tap(app, 120, 176);
            Check("a colour tap on Classic switches to Solid", settings.Effect == LightSettings.Solid && settings.Color >= 0);

            // Drag the brightness all the way up on warm white: the power limit kicks in.
            Tap(app, 376, 176);
            app.Touch(0, 200, 218);
            app.Touch(1, 300, 218);
            app.Touch(1, 470, 218);
            app.Touch(2, 470, 218);
            Check("dragging brightness to the end gives 100", settings.Brightness == 100);
            Run(app, engine, ref t, 100);
            Save(canvas, "main-limited");
            Check("warm white at 100% is held to the 1 A limit", engine.WantedMilliamps > 1000 && engine.Milliamps <= 1000);
            Console.WriteLine("warm white at 100%: wanted " + engine.WantedMilliamps + " mA, sent " + engine.Milliamps + " mA");

            // Speed slider and the hue drag.
            app.Touch(0, 118, 255);
            app.Touch(2, 118, 255);
            Check("speed at the left end is 0 (0.25x)", settings.Speed == 0 && Math.Abs(LightEngine.Rate(0) - 0.25) < 0.001);
            app.Touch(0, 20, 176);
            app.Touch(1, 338, 176);
            app.Touch(2, 338, 176);
            Check("dragging along the colour bar ends at the far end", settings.Color == 359);

            // Off.
            Tap(app, 440, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "main-off");
            Check("OFF sends all LEDs dark", !settings.On && engine.Milliamps == 0);
            Tap(app, 440, 15);

            // Saving waits for the finger to settle.
            Run(app, engine, ref t, 4000);
            Check("settings were saved", store.Saved != null && store.Saved.IndexOf("effect=solid") >= 0 && store.Saved.IndexOf("brightness=100") >= 0);
            var reloaded = new LightSettings();
            reloaded.Load(store.Saved);
            Check("saved file reads back the same", reloaded.Color == settings.Color && reloaded.Speed == settings.Speed &&
                  reloaded.Brightness == settings.Brightness && reloaded.Effect == settings.Effect);

            // Setup: the test pattern runs while it is open.
            Tap(app, 275, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "setup");
            Check("Setup turns the test pattern on", engine.TestPattern);
            Check("160 LEDs send 490 bytes, last 10 white", engine.SendLength == 490 && IsWhite(engine.Buffer, 5, 150) && IsWhite(engine.Buffer, 5, 159) &&
                  !IsWhite(engine.Buffer, 5, 149));
            Tap(app, 100, 126);     // RGB
            Tap(app, 410, 214);     // power limit +
            Run(app, engine, ref t, 100);
            Save(canvas, "setup-rgb");
            Check("order RGB and limit 1.25 A", LightSettings.Orders[settings.Order] == "RGB" && settings.PowerLimit == 1250);

            // A second 160-LED strip joined on: +32 five times.
            for (var i = 0; i < 5; i++) Tap(app, 450, 178);
            Run(app, engine, ref t, 300);
            Save(canvas, "setup-320");
            Check("count 320 after five +32 taps", settings.Count == 320 && engine.Count == 320);
            Check("320 LEDs send 980 bytes (10 latch bytes each end)", engine.SendLength == 980 && StripOutput.LatchBytes(320) == 10);
            Check("test pattern: last 10 of 320 white, the end of strip 1 off", IsWhite(engine.Buffer, 10, 310) && IsWhite(engine.Buffer, 10, 319) &&
                  !IsWhite(engine.Buffer, 10, 159) && engine.Buffer[10 + 159 * 3] == 0x80);
            Check("latch bytes after LED 320 are zero", engine.Buffer[10 + 320 * 3] == 0 && engine.Buffer[979] == 0);

            // Back to the main page: Rainbow along both strips, drawn as two rows.
            Tap(app, 30, 15);       // back
            Check("back leaves the test pattern", !engine.TestPattern && app.Current == app.Main);
            var rainbow = MainButton(LightSettings.Rainbow);
            Tap(app, rainbow.X, rainbow.Y);
            app.Touch(0, 200, 218);  // brightness back to 40%
            app.Touch(1, 230, 218);
            app.Touch(2, 230, 218);
            Run(app, engine, ref t, 2000);
            Save(canvas, "main-320-rainbow");
            Console.WriteLine("Rainbow on 320 LEDs at " + settings.Brightness + "%: about " + engine.Milliamps + " mA (wanted " + engine.WantedMilliamps + ")");
            Check("rainbow lights the second strip too", engine.Buffer[10 + 300 * 3] != 0x80 || engine.Buffer[10 + 300 * 3 + 1] != 0x80 || engine.Buffer[10 + 300 * 3 + 2] != 0x80);

            // Back down to one strip: LEDs 161-320 are still sent, as off.
            Tap(app, 275, 15);
            for (var i = 0; i < 5; i++) Tap(app, 246, 178);   // -32
            Tap(app, 30, 15);
            Run(app, engine, ref t, 300);
            Check("back to 160: still sends 320 LEDs, the second strip off", settings.Count == 160 && engine.SendLength == 980 &&
                  engine.Buffer[10 + 200 * 3] == 0x80 && engine.Buffer[10 + 319 * 3 + 2] == 0x80 && engine.Buffer[10 + 100 * 3] != 0x80);

            TimerChecks(app, engine, canvas, settings, store, ref t);
            WifiChecks(app, engine, canvas, settings, net, host, store, ref t);
            LinkChecks(settings, engine, ref t);

            Console.WriteLine(failures == 0 ? "All checks passed." : failures + " check(s) FAILED.");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>The FEZ Duino link: packets both ways, and a second engine (the Duino's) following the Portal's.</summary>
        static void LinkChecks(LightSettings settings, LightEngine engine, ref DateTime t) {
            lock (settings) {
                settings.On = true;
                settings.Effect = LightSettings.Chase;
                settings.Color = LightSettings.WarmWhite;
                settings.Brightness = 70;
                settings.Speed = 80;
                settings.Count = 200;
                settings.PowerLimit = 2000;
                engine.TestPattern = false;
                settings.Version++;
            }
            for (var i = 0; i < 40; i++) {
                t = t.AddMilliseconds(30);
                engine.Step(t);
            }

            var sent = new LinkState();
            LightLink.Capture(settings, engine, sent);
            sent.Seq = 7;
            var text = LightLink.Encode(sent);
            var bytes = LightLink.Bytes(text);
            var got = new LinkState();
            Check("a link packet reads back the same (" + text + ")", LightLink.Decode(LightLink.Text(bytes, bytes.Length), got) &&
                  got.Seq == 7 && got.On && got.Effect == LightSettings.Chase && got.Color == LightSettings.WarmWhite &&
                  got.Brightness == 70 && got.Speed == 80 && got.Order == settings.Order && got.Count == 200 &&
                  got.PowerLimit == 2000 && !got.Test && got.PhaseMs == sent.PhaseMs && sent.PhaseMs > 0);
            Check("a link packet fits in one small datagram", bytes.Length < 64);
            var bad = new LinkState();
            Check("bad packets are refused", !LightLink.Decode("HL1 1 1 999 0 40 50 0 160 1000 0 0", bad) &&
                  !LightLink.Decode("HL1 1 1 0 0 40 50 0 0 1000 0 0", bad) && !LightLink.Decode("HL2 1 1 0 0 40 50 0 160 1000 0 0", bad) &&
                  !LightLink.Decode("HL1 1 1 0 0 40 50 0 160 1000 0", bad) && !LightLink.Decode("hello", bad) &&
                  LightLink.Text(new byte[] { 0x48, 0x00, 0x31 }, 3) == null && bad.Seq == 0);
            int seq, ma;
            string ackId;
            Check("an ack reads back with the Duino's id", LightLink.DecodeAck(LightLink.EncodeAck(7, 1234, "AB12"), out seq, out ma, out ackId) &&
                  seq == 7 && ma == 1234 && ackId == "AB12" && !LightLink.DecodeAck(text, out seq, out ma, out ackId) &&
                  !LightLink.DecodeAck("HL1 ack 7 1234", out seq, out ma, out ackId) && !LightLink.DecodeAck("HL1 ack 7 1234 XYZ1", out seq, out ma, out ackId));

            // Setting up a Duino: its hotspot, its id, and the home network handed over.
            Check("Duino hotspots are told apart from other networks", LightLink.IsDuinoHotspot("HolidayLights-AB12") &&
                  !LightLink.IsDuinoHotspot("HolidayLights-") && LightLink.IsDuinoHotspot("HolidayLights") && !LightLink.IsDuinoHotspot("HomeNet") &&
                  !LightLink.IsDuinoHotspot("HolidayLightsNet") && LightLink.DuinoName("HolidayLights-AB12") == "Duino AB12" &&
                  LightLink.DuinoName("HolidayLights") == "The Duino" &&
                  !LightLink.IsDuinoHotspot(null) && LightLink.HotspotName("0F3C") == "HolidayLights-0F3C");
            Check("a Duino's id is 4 hex digits from its unique id", LightLink.IdFrom(new byte[] { 1, 2, 3, 0x0F, 0x3C }) == "0F3C" &&
                  LightLink.IdFrom(null) == "0000");
            int wseq;
            string wssid, wpass, wid;
            var wifiPacket = LightLink.EncodeWifi(3, "My Home Wi-Fi \u00e9", "pa ss=word!");
            Check("the home network reads back, spaces and accents too (" + wifiPacket + ")",
                  LightLink.DecodeWifi(LightLink.Text(LightLink.Bytes(wifiPacket), wifiPacket.Length), out wseq, out wssid, out wpass) &&
                  wseq == 3 && wssid == "My Home Wi-Fi \u00e9" && wpass == "pa ss=word!");
            var longest = LightLink.EncodeWifi(99999, new string('n', 32), new string('p', 63));
            Check("the longest name and password fit the Duino's buffer (" + longest.Length + " bytes)", longest != null && longest.Length <= 256 &&
                  LightLink.DecodeWifi(longest, out wseq, out wssid, out wpass) && wpass.Length == 63);
            Check("an open network (no password) reads back", LightLink.DecodeWifi(LightLink.EncodeWifi(4, "Cafe", ""), out wseq, out wssid, out wpass) &&
                  wssid == "Cafe" && wpass == "");
            Check("too long or empty names and passwords are refused", LightLink.EncodeWifi(1, new string('n', 33), "x") == null &&
                  LightLink.EncodeWifi(1, "Home", new string('p', 64)) == null && LightLink.EncodeWifi(1, "", "x") == null);
            Check("bad Wi-Fi packets are refused", !LightLink.DecodeWifi("HL1 wifi 1 4G6F 70", out wseq, out wssid, out wpass) &&
                  !LightLink.DecodeWifi("HL1 wifi 1 486F6 70", out wseq, out wssid, out wpass) &&
                  !LightLink.DecodeWifi("HL1 wifi 1 - 70", out wseq, out wssid, out wpass) &&
                  !LightLink.DecodeWifi(text, out wseq, out wssid, out wpass));
            Check("the Duino's answer to the hand-over reads back", LightLink.DecodeWifiAck(LightLink.EncodeWifiAck(3, "AB12"), out wseq, out wid) &&
                  wseq == 3 && wid == "AB12" && !LightLink.DecodeWifiAck(LightLink.EncodeAck(3, 0, "AB12"), out wseq, out wid));

            var config = new WifiConfig();
            config.Load("ssid=HolidayLights\r\npassword=happyholidays\r\nssid2=HomeNet\r\npassword2=secret\r\n");
            Check("the home network is the first saved one that isn't a Duino", config.Home != null && config.Home.Ssid == "HomeNet");
            Check("a Duino's hotspot is never saved", !config.Remember("HolidayLights-CD34", "happyholidays") && config.Find("HolidayLights-CD34") == null);

            // The Duino: its own settings and engine, started at a different moment.
            var duino = new LightSettings();
            var duinoEngine = new LightEngine(duino);
            var dt = t.AddMilliseconds(7);
            for (var i = 0; i < 10; i++) {
                dt = dt.AddMilliseconds(30);
                duinoEngine.Step(dt);
            }
            LightLink.Apply(got, duino, duinoEngine);
            Check("the Duino takes the Portal's lights", duino.On && duino.Effect == LightSettings.Chase && duino.Color == LightSettings.WarmWhite &&
                  duino.Brightness == 70 && duino.Speed == 80 && duino.Count == 200 && duino.PowerLimit == 2000);

            // Both run on, the Portal sending once a second; the phases should end up together.
            var duinoT = dt;
            for (var step = 0; step < 200; step++) {
                t = t.AddMilliseconds(30);
                engine.Step(t);
                duinoT = duinoT.AddMilliseconds(31);   // the Duino's clock runs a little fast
                duinoEngine.Step(duinoT);
                if (step % 33 == 0) {
                    LightLink.Capture(settings, engine, sent);
                    LightLink.Decode(LightLink.Encode(sent), got);
                    LightLink.Apply(got, duino, duinoEngine);
                }
            }
            var gap = Math.Abs(engine.Phase - duinoEngine.Phase);
            Check("the Duino's animation keeps up with the Portal's (" + gap.ToString("F3") + " s apart)", gap < 0.15);

            // A big difference (e.g. the Duino just powered up) is fixed in one frame, not drifted out.
            var late = new LightEngine(new LightSettings());
            var lateT = t;
            late.Step(lateT);
            late.SyncPhase(engine.Phase);
            lateT = lateT.AddMilliseconds(30);
            late.Step(lateT);
            var jump = Math.Abs(engine.Phase - late.Phase);
            Check("a newly linked Duino jumps straight to the Portal's phase (" + jump.ToString("F3") + " s apart)", engine.Phase > 1 && jump < 0.1);

            // The Setup page's test pattern shows on the Duino too.
            lock (settings) engine.TestPattern = true;
            LightLink.Capture(settings, engine, sent);
            LightLink.Decode(LightLink.Encode(sent), got);
            LightLink.Apply(got, duino, duinoEngine);
            Check("the test pattern goes to the Duino", duinoEngine.TestPattern);
            lock (settings) engine.TestPattern = false;
        }

        /// <summary>The Holidays button, the Holidays page and every holiday's themes.</summary>
        static void HolidayChecks(LightsApp app, LightEngine engine, Canvas canvas, LightSettings settings, ref DateTime t) {
            var holidays = MainButton(LightSettings.MainEffects);   // the last button
            Tap(app, holidays.X, holidays.Y);
            Run(app, engine, ref t, 100);
            Save(canvas, "holidays");
            Check("the last main button opens the Holidays page", app.Current == app.HolidayMenu && settings.Effect == LightSettings.Classic);

            for (var h = 0; h < Holidays.Names.Length; h++) {
                var list = Holidays.EffectsOf(h);
                Check(Holidays.Names[h] + " has 1 to 4 themes", list.Length >= 1 && list.Length <= 4);
                var hb = HolidayButton(h);
                Tap(app, hb.X, hb.Y);
                Check("tapping " + Holidays.Names[h] + " opens its themes", app.Current == app.ThemeMenu && app.ThemeMenu.Holiday == h);
                for (var i = 0; i < list.Length; i++) {
                    var tb = ThemeButton(i);
                    Tap(app, tb.X, tb.Y);
                    Check("tapping " + LightSettings.EffectNames[list[i]] + " starts it", settings.Effect == list[i] && settings.On);
                    // Long enough for fireworks and lightning to show up.
                    Run(app, engine, ref t, 3000);
                    var lit = 0;
                    for (var k = 0; k < engine.Count; k++) {
                        var p = 5 + k * 3;
                        if (engine.Buffer[p] != 0x80 || engine.Buffer[p + 1] != 0x80 || engine.Buffer[p + 2] != 0x80) lit++;
                    }
                    var theme = LightSettings.ThemeOf(list[i]);
                    Save(canvas, "theme-" + theme.Key);
                    Console.WriteLine(Holidays.Names[h] + " / " + theme.Name + ": " + lit + " LEDs lit, about " + engine.Milliamps + " mA (wanted " + engine.WantedMilliamps + ")");
                    Check(theme.Name + " (" + Holidays.Names[h] + ") lights the strip", lit > 0 && engine.Milliamps <= settings.PowerLimit);
                }
                Tap(app, 30, 15);   // back to the Holidays page
                Check("back from " + Holidays.Names[h] + " goes to the Holidays page", app.Current == app.HolidayMenu);
            }

            // The Holidays page and button show the holiday that is on.
            var xmas = Holidays.EffectsOf(Holidays.Christmas);
            var christmas = HolidayButton(Holidays.Christmas);
            Tap(app, christmas.X, christmas.Y);
            Save(canvas, "christmas-before");
            var first = ThemeButton(0);
            Tap(app, first.X, first.Y);
            Check("Candy cane is the first Christmas theme", settings.Effect == xmas[0] && LightSettings.EffectNames[xmas[0]] == "Candy cane");
            app.Touch(0, 200, 254);   // speed slider works here too
            app.Touch(1, 259, 254);
            app.Touch(2, 259, 254);
            Check("speed slider on a holiday page", settings.Speed == 50);
            Run(app, engine, ref t, 2000);
            Save(canvas, "christmas");

            // Candy cane is still red and white stripes, five LEDs wide.
            var frame = new int[160];
            var fx = new Effects(160);
            fx.Render(xmas[0], 0, 160, 0, 0, frame);
            Check("Candy cane: 5 red, 5 white", frame[0] == 0xFF0000 && frame[4] == 0xFF0000 && frame[5] == 0xFFFFFF && frame[9] == 0xFFFFFF && frame[10] == 0xFF0000);

            Tap(app, 30, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "holidays-christmas-on");
            Tap(app, 30, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "main-holiday-on");
            Check("back twice reaches the main page", app.Current == app.Main);

            // lights.txt: a theme saves and reads back; the old "candycane" name still works.
            var copy = new LightSettings();
            copy.Load(settings.ToText());
            Check("a holiday theme saves and reads back", copy.Effect == settings.Effect && settings.ToText().IndexOf("effect=christmas-candycane") >= 0);
            copy.Load("effect=candycane");
            Check("effect=candycane from an old lights.txt is Christmas candy cane", copy.Effect == xmas[0]);
            for (var i = 0; i < LightSettings.EffectNames.Length; i++) {
                copy.Effect = i;
                var back = new LightSettings();
                back.Load(copy.ToText());
                if (back.Effect != i) Check("effect " + LightSettings.EffectNames[i] + " reads back", false);
            }
        }

        /// <summary>The Timer page (the time in the status bar) and the timer switching the lights.</summary>
        static void TimerChecks(LightsApp app, LightEngine engine, Canvas canvas, LightSettings settings, FakeStore store, ref DateTime t) {
            var timers = settings.Timer;
            Tap(app, 345, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer");
            Check("tapping the time opens the Timer page at timers 1 and 2", app.Current == app.TimerMenu && app.TimerMenu.FirstTimer == 0);
            var defaults = timers.Length == 8 && timers[0].OnMinute == 17 * 60 && timers[0].OffMinute == 23 * 60 &&
                           timers[1].OnMinute == 6 * 60 && timers[1].OffMinute == 8 * 60;
            for (var i = 0; i < timers.Length; i++) {
                if (timers[i].Enabled || timers[i].OwnLights || timers[i].Weekdays != LightTimer.AllDays || timers[i].DateCount != 0) defaults = false;
                if (i >= 2 && (timers[i].OnMinute != 17 * 60 || timers[i].OffMinute != 23 * 60)) defaults = false;
            }
            Check("8 timers, all off, every day, no lights of their own; 5-11 PM except timer 2 (6-8 AM)", defaults);

            // Layout: pager y 36-64 (< left, > right); switch rows y 69-101 (box on the left, the days to the right);
            // boxes at x 8, 125, 242, 359 (112 wide): hour buttons on the left, minutes on the right, + at y 156-182,
            // - at y 186-212; lights buttons at y 244-266 (Use lights on now, then No change).
            // Timer 1 on at 6:05 PM (hour +, minute + five times), off at 10:55 PM (minute - five times).
            Tap(app, 8 + 20, 169);
            Tap(app, 8 + 90, 169);
            Tap(app, 125 + 90, 199);
            Check("minute steps are 1 minute: 6:01 PM, and 11:00 PM - 1 is 10:59 PM",
                  timers[0].OnMinute == 18 * 60 + 1 && timers[0].OffMinute == 22 * 60 + 59);
            for (var i = 0; i < 4; i++) {
                Tap(app, 8 + 90, 169);
                Tap(app, 125 + 90, 199);
            }
            Check("the steps set timer 1 to 6:05 PM and 10:55 PM", timers[0].OnMinute == 18 * 60 + 5 && timers[0].OffMinute == 22 * 60 + 55);
            Tap(app, 40, 85);
            Check("the left switch turns timer 1 on", timers[0].Enabled && !timers[1].Enabled);

            // Waiting on the main page, so its status bar can be checked after the timer switches.
            // Off by hand at 6:00 PM in New York (23:00 UTC); a new time, so the timers set what they say for now (off).
            var effect = settings.Effect;
            Tap(app, 30, 15);
            lock (settings) { settings.On = false; settings.Version++; }
            t = new DateTime(2026, 12, 24, 23, 0, 30);
            Pass(app, ref t, 60);
            Check("before the on time the lights stay off", !settings.On);
            Run(app, engine, ref t, 100);
            Save(canvas, "main-timer-before");
            Pass(app, ref t, 5 * 60);
            Check("at 6:05 PM the timer turns the lights on, with the same effect", settings.On && settings.Effect == effect);
            Run(app, engine, ref t, 2000);
            Save(canvas, "main-timer-on");
            // ON / OFF changed without the page being told: the status bar still follows it.
            lock (settings) { settings.On = false; settings.Version++; }
            Run(app, engine, ref t, 200);
            Save(canvas, "main-off-quietly");
            lock (settings) { settings.On = true; settings.Version++; }
            Run(app, engine, ref t, 200);
            Tap(app, 345, 15);
            Check("back on the Timer page", app.Current == app.TimerMenu);

            // ON / OFF by hand still works until the next time.
            Tap(app, 440, 15);
            Pass(app, ref t, 10 * 60);
            Check("off by hand stays off after the on time", !settings.On);

            // The clock jumps to 10:50 PM: the lights go to what the timer says (on), then off at 10:55.
            t = new DateTime(2026, 12, 25, 3, 50, 0);
            Pass(app, ref t, 10);
            Check("after the clock jumps, the lights follow the timer (on)", settings.On);
            Pass(app, ref t, 6 * 60);
            Check("at 10:55 PM the timer turns the lights off", !settings.On);

            // On by hand, then the internet sets the clock back 3 minutes, over 10:55 again: no second change.
            Tap(app, 440, 15);
            t = t.AddMinutes(-3);
            Pass(app, ref t, 5 * 60);
            Check("a small step back of the clock doesn't repeat the off", settings.On);

            // Timer 2: on at 5:00 AM (hour - on the third box), off at 8:00 AM.
            Tap(app, 242 + 20, 199);
            Tap(app, 280, 85);
            Check("timer 2 on, from 5:00 AM to 8:00 AM", timers[1].Enabled && timers[1].OnMinute == 5 * 60 && timers[1].OffMinute == 8 * 60);
            lock (settings) { settings.On = false; settings.Version++; }
            t = new DateTime(2026, 12, 25, 12, 57, 0);   // 7:57 AM on Friday 25 December in New York
            Pass(app, ref t, 10);
            Check("at 7:57 AM timer 2 has the lights on", settings.On);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-on");
            Pass(app, ref t, 3 * 60);
            Check("at 8:00 AM timer 2 turns the lights off", !settings.On);

            // Timer 1's days: Monday to Friday, and 24 December.
            Tap(app, 200, 85);
            Run(app, engine, ref t, 100);
            Check("tapping timer 1's days opens its Days page at December 2026",
                  app.Current == app.DaysMenu && app.DaysMenu.Timer == 0 && app.DaysMenu.Year == 2026 && app.DaysMenu.Month == 12);
            Tap(app, 436, 51);   // All: clears them
            Check("All clears the days when they are all ticked", timers[0].Weekdays == 0);
            for (var d = 1; d <= 5; d++) Tap(app, 8 + d * 56 + 26, 51);
            Check("Mon to Fri ticked", timers[0].Weekdays == LightTimer.WorkDays);
            Tap(app, 303, 205);  // 24 December 2026 (a Thursday: row 4, column 5)
            Check("tapping 24 December picks it", timers[0].Dates[LightTimer.DateIndex(12, 24)] && timers[0].DateCount == 1);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-days");
            Check("the days read Mon-Fri + Dec 24", timers[0].DaysText() == "Mon-Fri + Dec 24");
            Tap(app, 450, 84);
            Check("> shows January 2027", app.DaysMenu.Year == 2027 && app.DaysMenu.Month == 1);
            Tap(app, 30, 84);
            Tap(app, 30, 84);
            Check("< twice shows November 2026", app.DaysMenu.Year == 2026 && app.DaysMenu.Month == 11);
            Tap(app, 30, 15);
            Check("back from the Days page returns to the Timer page", app.Current == app.TimerMenu);
            var sat = LightTimer.DayOf(new DateTime(2026, 12, 26));
            Check("Mon-Fri + Dec 24: not Saturday 26 Dec 2026, yes Thursday 24 Dec 2026 and Saturday 24 Dec 2033 (by its date)",
                  !timers[0].RunsOn(sat) && timers[0].RunsOn(LightTimer.DayOf(new DateTime(2026, 12, 24))) &&
                  timers[0].RunsOn(LightTimer.DayOf(new DateTime(2033, 12, 24))));

            // Timer 3 (page 2): Christmas Day only, 5-11 PM, with Candy cane at 60% as its own lights.
            Tap(app, 450, 50);
            Check("> turns to timers 3 and 4", app.TimerMenu.FirstTimer == 2);
            var candy = Holidays.EffectsOf(Holidays.Christmas)[0];
            var pickedEffect = settings.Effect;
            var pickedBrightness = settings.Brightness;
            var wasOn = settings.On;

            // Pick lights opens the main page for timer 3, with the lights on to see them; back cancels.
            Tap(app, 79, 255);
            Check("Pick lights opens the main page for timer 3, lights on", app.Current == app.Main && app.PickingFor == 2 && settings.On);
            var twinkle = MainButton(LightSettings.Twinkle);
            Tap(app, twinkle.X, twinkle.Y);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-pick");
            Tap(app, 30, 15);
            Check("back cancels: timer 3 unchanged, the lights as they were, the Timers page (still page 2)",
                  app.Current == app.TimerMenu && app.PickingFor < 0 && !timers[2].OwnLights && settings.Effect == pickedEffect &&
                  settings.On == wasOn && app.TimerMenu.FirstTimer == 2);

            // Christmas / Candy cane at 60%, then Done on the theme page.
            Tap(app, 140, 230);   // the card's first line also picks
            var holidaysButton = MainButton(LightSettings.MainEffects);
            Tap(app, holidaysButton.X, holidaysButton.Y);
            var christmasButton = HolidayButton(Holidays.Christmas);
            Tap(app, christmasButton.X, christmasButton.Y);
            var candyButton = ThemeButton(0);
            Tap(app, candyButton.X, candyButton.Y);
            lock (settings) { settings.Brightness = 60; settings.Version++; }
            Check("picking shows Candy cane live", app.Current == app.ThemeMenu && settings.Effect == candy && settings.On);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-pick-theme");
            Tap(app, 275, 15);    // Done
            Check("Done gives timer 3 Candy cane at 60% and puts the lights back as they were",
                  app.Current == app.TimerMenu && app.PickingFor < 0 && timers[2].OwnLights && timers[2].Effect == candy && timers[2].Brightness == 60 &&
                  settings.Effect == pickedEffect && settings.Brightness == pickedBrightness && settings.On == wasOn);
            Check("Pick lights is lit up once the timer has lights of its own", timers[2].OwnLights);

            // Picking again starts from the timer's own lights; tapping the time cancels too.
            Tap(app, 79, 255);
            Check("picking again starts from Candy cane", app.PickingFor == 2 && settings.Effect == candy && settings.Brightness == 60);
            Tap(app, 345, 15);
            Check("tapping the time while picking cancels", app.Current == app.TimerMenu && app.PickingFor < 0 &&
                  settings.Effect == pickedEffect && timers[2].Effect == candy);

            Tap(app, 40, 85);
            Tap(app, 200, 85);
            Check("timer 3's Days page", app.Current == app.DaysMenu && app.DaysMenu.Timer == 2);
            Tap(app, 436, 51);
            Tap(app, 369, 205);  // 25 December 2026
            Tap(app, 30, 15);
            Check("timer 3: no days of the week, just 25 December, and back on page 2",
                  timers[2].Enabled && timers[2].Weekdays == 0 && timers[2].DaysText() == "Dec 25" && app.TimerMenu.FirstTimer == 2);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-page2");

            // Christmas Day: timer 3 (own lights) beats timer 1 (no change, Mon-Fri) while both are on.
            t = new DateTime(2026, 12, 25, 21, 59, 0);   // 4:59 PM on Friday 25 December
            Pass(app, ref t, 10);
            Check("at 4:59 PM on Christmas Day the lights are off", !settings.On);
            Pass(app, ref t, 2 * 60);
            Check("at 5:00 PM timer 3 turns on Candy cane at 60%", settings.On && settings.Effect == candy && settings.Brightness == 60 && settings.PickTimer == 2);
            Pass(app, ref t, 66 * 60);
            Check("at 6:05 PM timer 1 starts, but timer 3's own lights stay", settings.On && settings.Effect == candy);
            Pass(app, ref t, 296 * 60);
            Check("at 11:00 PM the lights go off, back to the lights picked before", !settings.On && settings.Effect == pickedEffect &&
                  settings.Brightness == pickedBrightness && settings.PickTimer < 0);

            // What comes next, from 11:30 PM on Christmas Day: timer 2 at 5:00 AM on Saturday.
            int winner;
            var now = new DateTime(2026, 12, 25, 23, 30, 0).Ticks / TimeSpan.TicksPerMinute;
            var next = settings.TimerNext(now, out winner);
            Check("next after 11:30 PM on 25 Dec is timer 2 at 5:00 AM",
                  winner == 1 && next == new DateTime(2026, 12, 26, 5, 0, 0).Ticks / TimeSpan.TicksPerMinute);

            // Overlaps, over midnight with days, and going back after a change by hand (on their own settings).
            var o = new LightSettings();
            o.Load(null);
            o.Timer[0].Enabled = o.Timer[1].Enabled = true;                 // timer 1: 5-11 PM, no change
            o.Timer[1].OnMinute = 18 * 60; o.Timer[1].OffMinute = 19 * 60;  // timer 2: 6-7 PM, its own lights
            o.Timer[1].OwnLights = true; o.Timer[1].Effect = candy;
            var dec1 = new DateTime(2026, 12, 1).Ticks / TimeSpan.TicksPerMinute;
            Check("overlap: timer 1 at 5:30, timer 2 (own lights) at 6:30, timer 1 again at 7:30",
                  o.TimerWinner(dec1 + 17 * 60 + 30) == 0 && o.TimerWinner(dec1 + 18 * 60 + 30) == 1 && o.TimerWinner(dec1 + 19 * 60 + 30) == 0);
            o.ApplyTimer(1);
            Check("timer 2's lights go on", o.On && o.Effect == candy && o.PickTimer == 1);
            var picked = o.ToText();
            Check("lights.txt keeps the lights to go back to", picked.IndexOf("timerpick=2,rainbow,") >= 0);
            var back = new LightSettings();
            back.Load(picked);
            back.ApplyTimer(0);
            Check("after a restart, timer 1 taking over goes back to Rainbow", back.PickTimer < 0 && back.Effect == LightSettings.Rainbow && back.On);
            o.Effect = LightSettings.Twinkle;   // changed by hand while timer 2's lights were on
            o.ApplyTimer(-1);
            Check("a change by hand is kept when the timer ends", o.Effect == LightSettings.Twinkle && !o.On && o.ToText().IndexOf("timerpick") < 0);
            var night = new LightSettings();
            night.Timer[0].Enabled = true;
            night.Timer[0].OnMinute = 22 * 60;
            night.Timer[0].OffMinute = 2 * 60;
            night.Timer[0].Weekdays = 1 << 5;   // Fridays
            var fri = new DateTime(2026, 12, 25).Ticks / TimeSpan.TicksPerMinute;
            Check("Fridays 10 PM to 2 AM: on Fri 11 PM and Sat 1 AM, off Sat 11 PM and Sun 1 AM",
                  night.TimerWinner(fri + 23 * 60) == 0 && night.TimerWinner(fri + 25 * 60) == 0 &&
                  night.TimerWinner(fri + 47 * 60) < 0 && night.TimerWinner(fri + 49 * 60) < 0);

            // lights.txt.
            var text = settings.ToText();
            var copy = new LightSettings();
            copy.Load(text);
            var same = true;
            for (var i = 0; i < LightSettings.Timers; i++) {
                LightTimer a = timers[i], b = copy.Timer[i];
                if (a.Enabled != b.Enabled || a.OnMinute != b.OnMinute || a.OffMinute != b.OffMinute || a.Weekdays != b.Weekdays ||
                    a.DateCount != b.DateCount || a.OwnLights != b.OwnLights || (a.OwnLights && (a.Effect != b.Effect || a.Color != b.Color ||
                    a.Brightness != b.Brightness || a.Speed != b.Speed))) same = false;
            }
            Check("all 8 timers save and read back", same && copy.Timer[0].Dates[LightTimer.DateIndex(12, 24)] && copy.Timer[2].Dates[LightTimer.DateIndex(12, 25)]);
            Check("timer lines in lights.txt", text.IndexOf("timer=yes 18:05-22:55 days=mon,tue,wed,thu,fri dates=12-24 lights=nochange") >= 0 &&
                  text.IndexOf("timer3=yes 17:00-23:00 days=none dates=12-25 lights=christmas-candycane,") >= 0 && text.IndexOf("timer8=no") >= 0);
            copy.Load("timer=yes\r\ntimeron=18:05\r\ntimeroff=22:55\r\ntimer2=yes\r\ntimeron2=05:00\r\ntimeroff2=08:00\r\n");
            var upgraded = copy.ToText();
            Check("a lights.txt from before the days reads its timers, and is saved in the new form",
                  copy.Timer[0].Enabled && copy.Timer[0].OnMinute == 18 * 60 + 5 && copy.Timer[1].OnMinute == 5 * 60 &&
                  copy.Timer[0].Weekdays == LightTimer.AllDays && upgraded.IndexOf("timeron") < 0 &&
                  upgraded.IndexOf("timer2=yes 05:00-08:00 days=all lights=nochange") >= 0);
            copy.Load("timer=yes 25:00-7 days=mon,xyz dates=13-01,02-30 lights=nosuch,1,2,3\r\n");
            Check("bad timer values fall back", copy.Timer[0].Enabled && copy.Timer[0].OnMinute == 17 * 60 && copy.Timer[0].OffMinute == 23 * 60 &&
                  copy.Timer[0].Weekdays == 1 << 1 && copy.Timer[0].DateCount == 1 && !copy.Timer[0].OwnLights);

            // 24-hour times, then all timers off and back to the main page.
            lock (settings) { settings.Use24Hour = true; settings.Version++; }
            Tap(app, 30, 50);
            Run(app, engine, ref t, 100);
            Save(canvas, "timer-24h");
            lock (settings) {
                settings.Use24Hour = false;
                for (var i = 0; i < LightSettings.Timers; i++) timers[i].Enabled = false;
                settings.Version++;
            }
            Tap(app, 30, 15);
            Check("back from the Timer page goes to the main page", app.Current == app.Main);

            t = new DateTime(2026, 12, 24, 23, 10, 0);   // back to 6:10 PM for the Wi-Fi checks
            Run(app, engine, ref t, 100);
        }

        /// <summary>Lets time pass for the timer, 10 seconds at a time (without working out frames).</summary>
        static void Pass(LightsApp app, ref DateTime t, int seconds) {
            for (var elapsed = 0; elapsed < seconds; elapsed += 10) {
                t = t.AddSeconds(10);
                app.Update(t);
            }
        }

        /// <summary>The time in the status bar, the Wi-Fi page and its keyboard.</summary>
        static void WifiChecks(LightsApp app, LightEngine engine, Canvas canvas, LightSettings settings, NetState net, FakeNet host,
                               FakeStore store, ref DateTime t) {
            Check("the bar shows local time (23:xx UTC is 6 PM in New York)", app.TimeText().StartsWith("6:") && app.TimeText().EndsWith(" PM"));
            Console.WriteLine("status bar time: " + app.TimeText());

            // The Wi-Fi icon in the bar opens the Wi-Fi page; the scan fills the list.
            Tap(app, 388, 15);
            Run(app, engine, ref t, 100);
            Save(canvas, "wifi");
            Check("tapping the Wi-Fi icon opens the Wi-Fi page", app.Current == app.WifiMenu && net.Scan.Length == 3);

            // Rows: HomeNet (connected), Neighbours 5G, CoffeeShop (in range), Cabin (saved, away), Other network...
            Tap(app, 200, 120 + 1 * 29 + 13);
            Run(app, engine, ref t, 50);
            Check("a new network opens the keyboard", !app.WifiMenu.ShowsStrip);
            Tap(app, 32, 98);     // q
            Tap(app, 126, 98);    // e
            Tap(app, 173, 98);    // r
            Run(app, engine, ref t, 50);
            Save(canvas, "wifi-password");
            Tap(app, 420, 74 + 3 * 49 + 22);   // enter ("Join")
            Run(app, engine, ref t, 100);
            Check("Join hands the network and password to the network thread", host.Joined == "Neighbours 5G" && host.JoinedPassword == "qer");
            Check("back to the list after Join", app.WifiMenu.ShowsStrip);
            Save(canvas, "wifi-connecting");

            // 24-hour clock switch.
            Tap(app, 300, 257);
            Run(app, engine, ref t, 100);
            Check("the 24-hour switch changes the bar's time", settings.Use24Hour && app.TimeText().StartsWith("18:"));
            Check("the 24-hour clock is saved in lights.txt", settings.ToText().IndexOf("clock=24") >= 0);
            Save(canvas, "wifi-24h");

            // On the FEZ Duino's hotspot, with the Duino answering: green icon, and a note on the page.
            WifiStatus wasWifi;
            string wasSsid, wasIp;
            lock (net) {
                wasWifi = net.Wifi;
                wasSsid = net.WifiSsid;
                wasIp = net.IpAddress;
                net.Wifi = WifiStatus.Connected;
                net.WifiSsid = "HolidayLights";
                net.IpAddress = "192.168.4.2";
                net.DuinoCount = 1;
                net.DuinoMilliamps = 850;
                net.Version++;
            }
            Run(app, engine, ref t, 100);
            Save(canvas, "wifi-duino");
            lock (net) {
                net.WifiSsid = "HomeNet";
                net.IpAddress = "192.168.1.40";
                net.DuinoCount = 3;
                net.DuinoMilliamps = 2550;
                net.Version++;
            }
            Run(app, engine, ref t, 100);
            Save(canvas, "wifi-duinos");
            lock (net) {
                net.Wifi = wasWifi;
                net.WifiSsid = wasSsid;
                net.IpAddress = wasIp;
                net.DuinoCount = 0;
                net.Version++;
            }
            Run(app, engine, ref t, 100);

            // A Duino's hotspot in range: "Set up", and a tap hands it to the network thread (no keyboard).
            lock (net) {
                net.Scan = new[] { "HolidayLights-AB12" };
                net.Version++;
            }
            Run(app, engine, ref t, 100);
            Save(canvas, "wifi-duino-hotspot");
            Tap(app, 200, 120 + 13);
            Run(app, engine, ref t, 50);
            Check("tapping a Duino's hotspot sets that Duino up", host.SetUp == "HolidayLights-AB12" && app.WifiMenu.ShowsStrip);
            lock (net) {
                net.SetupMessage = "Duino AB12 joins HomeNet in about 30 s";
                net.Version++;
            }
            Run(app, engine, ref t, 100);
            Save(canvas, "wifi-duino-setup");
            lock (net) {
                net.SetupMessage = "";
                net.Version++;
            }
            host.ScanWifi();
            Run(app, engine, ref t, 100);

            // Auto-join switch: saved through the network thread.
            var saves = host.Saves;
            Tap(app, 60, 257);
            Check("the auto-join switch saves wifi.txt", !net.Config.AutoJoin && host.Saves == saves + 1);
            Tap(app, 60, 257);

            // Back returns to where the page was opened from; from Setup, the test pattern comes back.
            Tap(app, 30, 15);
            Check("back from Wi-Fi returns to the main page", app.Current == app.Main);
            Run(app, engine, ref t, 100);
            Save(canvas, "main-24h");
            Tap(app, 275, 15);                  // Setup
            Run(app, engine, ref t, 100);
            Tap(app, 460, 15);                  // the Wi-Fi icon on the Setup page (no ON / OFF there)
            Check("the Setup page's Wi-Fi icon opens Wi-Fi and stops the test pattern", app.Current == app.WifiMenu && !engine.TestPattern);
            Tap(app, 30, 15);
            Check("back returns to Setup with the test pattern", app.Current == app.Setup && engine.TestPattern);
            Run(app, engine, ref t, 100);
            Save(canvas, "setup-clock");
            Tap(app, 30, 15);
            settings.Use24Hour = false;
            settings.Version++;

            // Before the clock is set: dashes, and the icon dim.
            lock (net) {
                net.TimeKnown = false;
                net.Wifi = WifiStatus.Off;
                net.WifiMessage = "No Wi-Fi network set up";
                net.Version++;
            }
            Run(app, engine, ref t, 100);
            Check("no time yet shows --:--", app.TimeText() == "--:--");
            Save(canvas, "main-no-wifi");

            // A clock set back by years: saving and the strip picture keep going.
            Run(app, engine, ref t, 4000);
            lock (settings) {
                settings.Brightness = 41;
                settings.Version++;
            }
            Run(app, engine, ref t, 100);
            var back = t.AddYears(-3);
            Run(app, engine, ref back, 4000);
            Check("after the clock jumps back, settings are still saved", store.Saved != null && store.Saved.IndexOf("brightness=41") >= 0);
        }

        static void ClockChecks() {
            int s;
            Check("utcoffset=-5 is -5 h", Clock.ParseOffset("-5", out s) && s == -5 * 3600);
            Check("utcoffset=5:30 is +5.5 h", Clock.ParseOffset("5:30", out s) && s == 5 * 3600 + 1800);
            Check("utcoffset=5.5 is +5.5 h", Clock.ParseOffset("5.5", out s) && s == 5 * 3600 + 1800);
            Check("utcoffset=+5:45 is +5.75 h", Clock.ParseOffset("+5:45", out s) && s == 5 * 3600 + 2700);
            Check("utcoffset=-3.75", Clock.ParseOffset("-3.75", out s) && s == -(3 * 3600 + 2700));
            Check("utcoffset=auto is not a fixed offset", !Clock.ParseOffset("auto", out s) && !Clock.ParseOffset("", out s));
            var settings = new LightSettings();
            settings.Load("utcoffset=-8\r\nclock=24\r\n");
            Check("lights.txt utcoffset and clock read", !settings.OffsetAuto && settings.FixedOffsetSeconds == -8 * 3600 && settings.Use24Hour);
            settings.Load(null);
            Check("defaults: auto time zone, 12-hour clock", settings.OffsetAuto && !settings.Use24Hour);
            var t = new DateTime(2026, 12, 1, 0, 7, 0);
            Check("12:07 AM / 00:07", Clock.ShortTime(t, false) == "12:07 AM" && Clock.ShortTime(t, true) == "00:07");
            Check("1:30 PM", Clock.ShortTime(new DateTime(2026, 12, 1, 13, 30, 0), false) == "1:30 PM");

            var w = new WifiConfig();
            w.Load(WifiConfig.DefaultText);
            Check("default wifi.txt has no networks", w.Networks.Count == 0 && w.AutoJoin);
            w.Remember("A", "1");
            w.Remember("B", "2");
            w.Remember("A", "3");
            var copy = new WifiConfig();
            copy.Load(w.ToText());
            Check("wifi.txt: most recent first, a re-joined network moves up", copy.Networks.Count == 2 &&
                  ((WifiNetwork)copy.Networks[0]).Ssid == "A" && ((WifiNetwork)copy.Networks[0]).Password == "3" &&
                  ((WifiNetwork)copy.Networks[1]).Ssid == "B");
            copy.Forget("A");
            copy.AutoJoin = false;
            var again = new WifiConfig();
            again.Load(copy.ToText());
            Check("wifi.txt: forget and autojoin=no read back", again.Networks.Count == 1 && !again.AutoJoin);
        }

        static int IndexOfName(string[] names, string name) {
            for (var i = 0; i < names.Length; i++) {
                if (names[i] == name) return i;
            }
            return -1;
        }

        static Point HolidayButton(int h) => new Point(6 + h % 3 * 158 + 76, 54 + h / 3 * 72 + 33);
        static Point ThemeButton(int i) => new Point(6 + i % 2 * 237 + 115, 54 + i / 2 * 70 + 32);

        /// <summary>Taps the driver reported late still come through as one Down and one Up.</summary>
        static void TouchChecks() {
            var t = new TouchTracker();
            t.Pressed(10, 20);
            t.Moved(12, 21);
            t.Moved(14, 22);
            t.Lifted(14, 22, true);
            Check("normal tap: down, one merged move, up", Events(t) == "D10,20 M14,22 U14,22");

            t.Moved(100, 50);                    // the press itself was missed
            t.Lifted(101, 50, true);
            Check("missed press: the first move starts the touch", Events(t) == "D100,50 U101,50");

            t.Lifted(200, 60, true);             // only the lift was seen
            Check("quick tap seen only at the lift still taps", Events(t) == "D200,60 U200,60");

            t.Lifted(0, 0, false);               // a lift with no position and no touch: nothing
            Check("a lift with no touch and no position is ignored", Events(t) == "");

            t.Pressed(5, 5);
            t.Pressed(300, 100);                 // the lift in between was missed
            t.Lifted(0, 0, false);
            Check("missed lift: the old touch ends before the new one", Events(t) == "D5,5 U5,5 D300,100 U300,100");
        }

        /// <summary>Whether LED i (after the latch bytes) is sent as white (all three bytes the same and lit).</summary>
        static bool IsWhite(byte[] buffer, int latch, int i) {
            var p = latch + i * 3;
            return buffer[p] > 0x80 && buffer[p] == buffer[p + 1] && buffer[p] == buffer[p + 2];
        }

        static string Events(TouchTracker t) {
            var text = "";
            int[] e;
            while ((e = t.Next()) != null) text += (text.Length > 0 ? " " : "") + "DMU"[e[0]] + e[1] + "," + e[2];
            return text;
        }

        /// <summary>The bytes for a few known frames.</summary>
        static void EncodingChecks() {
            var frame = new int[160];
            var buffer = new byte[StripOutput.BufferSize(160)];
            int wanted;
            Check("160 LEDs: 5 latch bytes each end, 490 bytes", StripOutput.LatchBytes(160) == 5 && buffer.Length == 490);

            frame[0] = 0xFF0000;    // red
            frame[1] = 0x00FF00;    // green
            frame[2] = 0x0000FF;    // blue
            var ma = StripOutput.Encode(frame, 160, 100, 0, 10000, buffer, out wanted);   // GRB
            Check("GRB red is 80 FF 80", buffer[5] == 0x80 && buffer[6] == 0xFF && buffer[7] == 0x80);
            Check("GRB green is FF 80 80", buffer[8] == 0xFF && buffer[9] == 0x80 && buffer[10] == 0x80);
            Check("GRB blue is 80 80 FF", buffer[11] == 0x80 && buffer[12] == 0x80 && buffer[13] == 0xFF);
            Check("unlit LEDs are 0x80", buffer[14] == 0x80 && buffer[484] == 0x80);
            Check("latch bytes are zero", buffer[0] == 0 && buffer[4] == 0 && buffer[485] == 0 && buffer[489] == 0);
            Check("three channels at full: 60 mA", ma == 60 && wanted == 60);

            StripOutput.Encode(frame, 160, 100, 1, 10000, buffer, out wanted);   // RGB
            Check("RGB red is FF 80 80", buffer[5] == 0xFF && buffer[6] == 0x80 && buffer[7] == 0x80);

            for (var i = 0; i < 160; i++) frame[i] = 0xFFFFFF;
            ma = StripOutput.Encode(frame, 160, 100, 0, 1000, buffer, out wanted);
            Check("full white wants 9.6 A and is held to 1 A", wanted == 9600 && ma <= 1000 && ma > 900);
            Console.WriteLine("full white: wanted " + wanted + " mA, sent " + ma + " mA, LED byte " + (buffer[5] & 0x7F) + "/127");

            StripOutput.Encode(frame, 160, 0, 0, 1000, buffer, out wanted);
            Check("brightness 0 is dark", wanted == 0 && buffer[5] == 0x80);
        }

        /// <summary>Runs the light thread and the UI loop side by side for a while, 25 ms at a time.</summary>
        static void Run(LightsApp app, LightEngine engine, ref DateTime t, int ms) {
            for (var elapsed = 0; elapsed < ms; elapsed += 25) {
                t = t.AddMilliseconds(25);
                engine.Step(t);
                app.Update(t);
            }
        }

        static Point MainButton(int effect) => new Point(5 + effect % 4 * 119 + 56, 54 + effect / 4 * 50 + 22);

        static void Tap(LightsApp app, int x, int y) {
            app.Touch(0, x, y);
            app.Touch(2, x, y);
        }

        static void Check(string what, bool ok) {
            Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
            if (!ok) failures++;
        }

        static void Save(Canvas canvas, string name) {
            var path = Path.Combine(outDir, name + ".png");
            canvas.Bitmap.Save(path, ImageFormat.Png);
            using (var zoom = new Bitmap(960, 544))
            using (var g = Graphics.FromImage(zoom)) {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(canvas.Bitmap, 0, 0, 960, 544);
                zoom.Save(Path.Combine(outDir, name + ".2x.png"), ImageFormat.Png);
            }
            Console.WriteLine("Wrote " + path);
        }
    }
}
