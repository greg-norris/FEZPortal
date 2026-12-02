using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Devices.Network;
using GHIElectronics.TinyCLR.Devices.Spi;
using GHIElectronics.TinyCLR.Drivers.Microchip.Winc15x0;
using GHIElectronics.TinyCLR.Pins;

namespace VideoPlayer {
    /// <summary>
    /// The Portal's built-in ATWINC1510 Wi-Fi module on SPI3, set up like PortalDesktop and
    /// FEZPortalHolidayLights, except that the SPI clock is a setting (24 MHz here; the other apps use 4 MHz,
    /// which FEZPortalVideoBench showed is 3x slower). Can join another network at any time (the
    /// Wi-Fi page) and scan for networks in range.
    /// </summary>
    public class Wifi {
        readonly int spiHz;
        NetworkController controller;
        volatile bool hasAddress;

        public string IpAddress = "";

        /// <summary>The network last asked for (joined or still trying), or "" before the first join.</summary>
        public string Ssid = "";

        public Wifi(int spiHz) {
            this.spiHz = spiHz;
        }

        public bool HasAddress => this.hasAddress;

        /// <summary>True while joined to <see cref="Ssid"/> with an IP address.</summary>
        public bool Connected {
            get {
                try {
                    return this.hasAddress && this.controller != null && this.controller.GetLinkConnected();
                }
                catch {
                    return false;
                }
            }
        }

        /// <summary>Joins a network. Blocks up to about 30 seconds; returns true once there is an IP address.</summary>
        public bool Connect(string ssid, string password) {
            this.Begin(ssid, password);
            return this.WaitForAddress(30);
        }

        /// <summary>
        /// Starts joining a network (leaving the current one) and returns at once; the module keeps
        /// trying until it gets in. Watch <see cref="HasAddress"/>.
        /// </summary>
        public void Begin(string ssid, string password) {
            if (this.controller == null) this.Setup();
            else if (this.controller.IsEnable) this.controller.Disable();

            this.Ssid = ssid;
            this.hasAddress = false;
            this.IpAddress = "";
            this.controller.SetInterfaceSettings(new WiFiNetworkInterfaceSettings {
                Ssid = ssid,
                Password = password,
                DhcpEnable = true,
                DynamicDnsEnable = true,
            });
            this.controller.SetAsDefaultController();
            this.controller.Enable();
        }

        /// <summary>Waits up to the given time for an IP address (the module keeps trying to join).</summary>
        public bool WaitForAddress(int seconds) {
            for (var i = 0; i < seconds * 10 && !this.hasAddress; i++) Thread.Sleep(100);
            return this.hasAddress;
        }

        /// <summary>
        /// Names of the networks in range, strongest first as the module reports them (no
        /// duplicates or blanks). Blocks a few seconds. The driver powers the module up for the scan
        /// if needed, but it has to know the SPI wiring first.
        /// </summary>
        public string[] Scan() {
            if (this.controller == null) this.Setup();
            var found = Winc15x0Interface.Scan();
            var list = new ArrayList();
            if (found != null) {
                foreach (var name in found) {
                    if (name != null && name.Length > 0 && !list.Contains(name)) list.Add(name);
                }
            }
            return (string[])list.ToArray(typeof(string));
        }

        /// <summary>Signal strength of the access point in dBm (0 if unknown).</summary>
        public int Rssi() {
            try {
                return Winc15x0Interface.GetRssi();
            }
            catch {
                return 0;
            }
        }

        void Setup() {
            var gpio = GpioController.GetDefault();

            var enable = gpio.OpenPin(SC20260.GpioPin.PA8);
            enable.SetDriveMode(GpioPinDriveMode.Output);
            enable.Write(GpioPinValue.High);

            var communication = new SpiNetworkCommunicationInterfaceSettings {
                SpiApiName = SC20260.SpiBus.Spi3,
                SpiSettings = new SpiConnectionSettings {
                    ChipSelectLine = gpio.OpenPin(SC20260.GpioPin.PA6),
                    ClockFrequency = this.spiHz,
                    Mode = SpiMode.Mode0,
                    ChipSelectType = SpiChipSelectType.Gpio,
                    ChipSelectHoldTime = TimeSpan.FromTicks(10),
                    ChipSelectSetupTime = TimeSpan.FromTicks(10),
                },
                GpioApiName = SC20260.GpioPin.Id,
                InterruptPin = gpio.OpenPin(SC20260.GpioPin.PF10),
                InterruptEdge = GpioPinEdge.FallingEdge,
                InterruptDriveMode = GpioPinDriveMode.InputPullUp,
                ResetPin = gpio.OpenPin(SC20260.GpioPin.PC3),
                ResetActiveState = GpioPinValue.Low,
            };

            this.controller = NetworkController.FromName(SC20260.NetworkController.ATWinc15x0);
            this.controller.SetCommunicationInterfaceSettings(communication);
            this.controller.NetworkAddressChanged += this.OnAddressChanged;
            this.controller.NetworkLinkConnectedChanged += (s, e) => Debug.WriteLine("Wi-Fi: link " + (e.Connected ? "up" : "down"));
        }

        void OnAddressChanged(NetworkController sender, NetworkAddressChangedEventArgs e) {
            var bytes = sender.GetIPProperties().Address.GetAddressBytes();
            this.hasAddress = bytes[0] != 0;
            this.IpAddress = this.hasAddress ? bytes[0] + "." + bytes[1] + "." + bytes[2] + "." + bytes[3] : "";
            Debug.WriteLine("Wi-Fi: address " + this.IpAddress);
        }
    }
}
