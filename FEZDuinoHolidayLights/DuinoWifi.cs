using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Devices.Network;
using GHIElectronics.TinyCLR.Devices.Spi;
using GHIElectronics.TinyCLR.Pins;
using HolidayLights.Lights;

namespace HolidayLights.Duino {
    /// <summary>
    /// The FEZ Duino's ATWINC1510 Wi-Fi module, one of two ways at a time:
    /// - joined to the home network (a station), where the Portal's broadcasts reach it; or
    /// - its own hotspot, "HolidayLights-" + its id, at <see cref="LightLink.DuinoAddress"/> (192.168.4.1),
    ///   for the Portal to join and hand over the home network. Its DHCP server gives the one station
    ///   it accepts (the Portal) 192.168.4.2. No internet there.
    /// Only used from the main thread.
    /// </summary>
    public class DuinoWifi {
        /// <summary>Wi-Fi channel 1 to 11 for the hotspot; try another if a neighbour's network is busy on this one.</summary>
        public const uint Channel = 6;

        const int JoinTimeoutMs = 30000;

        NetworkController controller;
        volatile bool hasAddress, linkUp;
        bool station;

        /// <summary>True while joined to a network with an address (always false in hotspot mode).</summary>
        public bool Joined => this.station && this.hasAddress && this.linkUp;

        /// <summary>Joins a network as a station; blocks up to 30 seconds. True once it has an address.</summary>
        public bool Join(string ssid, string password) {
            this.Prepare();
            this.station = true;
            Debug.WriteLine("Wi-Fi: joining " + ssid);
            this.controller.SetInterfaceSettings(new WiFiNetworkInterfaceSettings {
                Ssid = ssid,
                Password = password,
                DhcpEnable = true,
                DynamicDnsEnable = true,
            });
            this.controller.SetAsDefaultController();
            this.controller.Enable();
            for (var waited = 0; waited < JoinTimeoutMs && !this.hasAddress; waited += 100) Thread.Sleep(100);
            if (!this.hasAddress) Debug.WriteLine("Wi-Fi: can't join " + ssid);
            return this.hasAddress;
        }

        /// <summary>Makes the hotspot the Portal joins to set this Duino up.</summary>
        public void StartHotspot(string name) {
            this.Prepare();
            this.station = false;
            var address = IPAddress.Parse(LightLink.DuinoAddress);
            var settings = new WiFiNetworkInterfaceSettings {
                // DhcpEnable first: in access point mode it starts the DHCP server, which the Mode
                // setter only creates when DhcpEnable is already true.
                DhcpEnable = true,
                Mode = WiFiMode.AccessPoint,
                Ssid = name,
                Password = LightLink.HotspotPassword,
                SecurityMode = WiFiSecurityMode.WPA_WPA2,
                Channel = Channel,
                Address = address,
                SubnetMask = new IPAddress(new byte[] { 255, 255, 255, 0 }),
                GatewayAddress = address,
                DnsAddresses = new IPAddress[] { address },
            };
            settings.AccessPointClientConnectionChanged += (sender, client, mac) =>
                Debug.WriteLine("Hotspot: " + client + " joined (" + mac + ")");

            this.controller.SetInterfaceSettings(settings);
            this.controller.SetAsDefaultController();
            this.controller.Enable();
            Debug.WriteLine("Hotspot: \"" + name + "\" at " + LightLink.DuinoAddress + ", channel " + Channel);
        }

        /// <summary>Sets the module up the first time, else turns it off before it is set up a new way.</summary>
        void Prepare() {
            this.hasAddress = false;
            this.linkUp = false;
            if (this.controller != null) {
                if (this.controller.IsEnable) this.controller.Disable();
                return;
            }

            var gpio = GpioController.GetDefault();
            var enable = gpio.OpenPin(FEZDuino.GpioPin.WiFiEnable);
            enable.SetDriveMode(GpioPinDriveMode.Output);
            enable.Write(GpioPinValue.High);

            var communication = new SpiNetworkCommunicationInterfaceSettings {
                SpiApiName = FEZDuino.SpiBus.WiFi,
                SpiSettings = new SpiConnectionSettings {
                    ChipSelectLine = gpio.OpenPin(FEZDuino.GpioPin.WiFiChipselect),
                    ClockFrequency = 4000000,
                    Mode = SpiMode.Mode0,
                    ChipSelectType = SpiChipSelectType.Gpio,
                    ChipSelectHoldTime = TimeSpan.FromTicks(10),
                    ChipSelectSetupTime = TimeSpan.FromTicks(10),
                },
                GpioApiName = SC20100.GpioPin.Id,
                InterruptPin = gpio.OpenPin(FEZDuino.GpioPin.WiFiInterrupt),
                InterruptEdge = GpioPinEdge.FallingEdge,
                InterruptDriveMode = GpioPinDriveMode.InputPullUp,
                ResetPin = gpio.OpenPin(FEZDuino.GpioPin.WiFiReset),
                ResetActiveState = GpioPinValue.Low,
            };

            this.controller = NetworkController.FromName(SC20100.NetworkController.ATWinc15x0);
            this.controller.SetCommunicationInterfaceSettings(communication);
            this.controller.NetworkAddressChanged += this.OnAddressChanged;
            this.controller.NetworkLinkConnectedChanged += this.OnLinkChanged;
        }

        void OnAddressChanged(NetworkController sender, NetworkAddressChangedEventArgs e) {
            var bytes = sender.GetIPProperties().Address.GetAddressBytes();
            this.hasAddress = bytes[0] != 0;
            if (this.hasAddress) this.linkUp = true;
            Debug.WriteLine("Wi-Fi: address " + bytes[0] + "." + bytes[1] + "." + bytes[2] + "." + bytes[3]);
        }

        void OnLinkChanged(NetworkController sender, NetworkLinkConnectedChangedEventArgs e) {
            Debug.WriteLine("Wi-Fi: link " + (e.Connected ? "up" : "down"));
            this.linkUp = e.Connected;
            if (!e.Connected) this.hasAddress = false;
        }
    }
}
