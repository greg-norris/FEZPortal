using System;
using System.Diagnostics;
using System.Net;
using GHIElectronics.TinyCLR.Devices.Gpio;
using GHIElectronics.TinyCLR.Devices.Network;
using GHIElectronics.TinyCLR.Devices.Spi;
using GHIElectronics.TinyCLR.Pins;
using HolidayLights.Lights;

namespace HolidayLights.Duino {
    /// <summary>
    /// The FEZ Duino's ATWINC1510 Wi-Fi module as an access point (a hotspot) for the Portal to join.
    /// The Duino is at <see cref="LightLink.DuinoAddress"/> (192.168.4.1) and its DHCP server gives the
    /// one station it accepts (the Portal) the next address, 192.168.4.2. There is no internet on this
    /// network: the Portal's clock keeps running from its battery-backed RTC.
    /// </summary>
    public class Hotspot {
        /// <summary>The network the Portal joins. Change both here and on the Portal (Wi-Fi page).</summary>
        public const string Name = "HolidayLights";

        /// <summary>WPA2 password: 8 to 63 characters.</summary>
        public const string Password = "happyholidays";

        /// <summary>Wi-Fi channel 1 to 11; try another if a neighbour's network is busy on this one.</summary>
        public const uint Channel = 6;

        NetworkController controller;

        public void Start() {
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

            var address = IPAddress.Parse(LightLink.DuinoAddress);
            var settings = new WiFiNetworkInterfaceSettings {
                // DhcpEnable first: in access point mode it starts the DHCP server, which the Mode
                // setter only creates when DhcpEnable is already true.
                DhcpEnable = true,
                Mode = WiFiMode.AccessPoint,
                Ssid = Name,
                Password = Password,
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
            Debug.WriteLine("Hotspot: \"" + Name + "\" at " + LightLink.DuinoAddress + ", channel " + Channel);
        }
    }
}
