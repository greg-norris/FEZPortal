using System;
using System.Diagnostics;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Devices.Network;
using GHIElectronics.TinyCLR.Devices.Spi;
using GHIElectronics.TinyCLR.Drivers.Microchip.Winc15x0;
using GHIElectronics.TinyCLR.Pins;

namespace VideoBench {
    /// <summary>
    /// The Portal's built-in ATWINC1510 Wi-Fi module on SPI3, set up like PortalDesktop and
    /// FEZPortalHolidayLights, except that the SPI clock is a setting: the other apps use 4 MHz,
    /// which on its own caps the data rate at 4 Mbit/s (500 KB/s) before any overhead.
    /// </summary>
    public class Wifi {
        NetworkController controller;
        volatile bool hasAddress;

        public string IpAddress = "";

        /// <summary>Joins a network. Blocks up to about 30 seconds; returns true once there is an IP address.</summary>
        public bool Connect(string ssid, string password, int spiHz) {
            this.Setup(spiHz);
            this.controller.SetInterfaceSettings(new WiFiNetworkInterfaceSettings {
                Ssid = ssid,
                Password = password,
                DhcpEnable = true,
                DynamicDnsEnable = true,
            });
            this.controller.SetAsDefaultController();
            this.controller.Enable();

            for (var i = 0; i < 300 && !this.hasAddress; i++) Thread.Sleep(100);
            return this.hasAddress;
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

        void Setup(int spiHz) {
            var gpio = GpioController.GetDefault();

            var enable = gpio.OpenPin(SC20260.GpioPin.PA8);
            enable.SetDriveMode(GpioPinDriveMode.Output);
            enable.Write(GpioPinValue.High);

            var communication = new SpiNetworkCommunicationInterfaceSettings {
                SpiApiName = SC20260.SpiBus.Spi3,
                SpiSettings = new SpiConnectionSettings {
                    ChipSelectLine = gpio.OpenPin(SC20260.GpioPin.PA6),
                    ClockFrequency = spiHz,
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
