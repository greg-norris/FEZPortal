using GHIElectronics.TinyCLR.Devices.Spi;
using GHIElectronics.TinyCLR.Pins;

namespace HolidayLights.Duino {
    /// <summary>
    /// The LPD8806 LED strip on the FEZ Duino's Arduino SPI header pins (SPI6): clock on D13 (PA5),
    /// data on D11 (PA7). The Wi-Fi module has SPI3 to itself. The strip has no chip select and sends
    /// nothing back. The bytes come ready-made from <see cref="Lights.StripOutput"/>, as on the Portal.
    /// </summary>
    public class DuinoStrip {
        /// <summary>The same clock as the Portal's strip (see its LedStrip.ClockHz).</summary>
        public const int ClockHz = 2000000;

        readonly SpiDevice spi;

        public DuinoStrip() {
            var controller = SpiController.FromName(FEZDuino.SpiBus.Spi6);
            this.spi = controller.GetDevice(new SpiConnectionSettings {
                ChipSelectType = SpiChipSelectType.None,
                ClockFrequency = ClockHz,       // 8-bit words are the default (DataBitLength is read-only in 3.0)
                Mode = SpiMode.Mode0,
            });
        }

        public void Write(byte[] buffer, int length) => this.spi.Write(buffer, 0, length);
    }
}
