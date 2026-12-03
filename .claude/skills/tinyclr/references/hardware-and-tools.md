# TinyCLR 3.x hardware, boot and tooling reference

This is summarised from the official docs (https://www.ghielectronics.com/docs/tinyclr/), read in December 2026 for v3.0.4.1000. For pinouts, always check the board's own page (`sbc`, `som`, `soc`, `dev`).

## Chips and modules (`soc`, `som`, `dev`, `sbc`)

| Part | CPU | User RAM | User flash | External memory | Ethernet | LCD | USB host |
|---|---|---|---|---|---|---|---|
| SC13048Q | Cortex-M4 80 MHz | 128 KB | 220 KB (+8 MB QSPI option) | – | no (use W5500/ESP32) | no (SPI displays only) | no |
| SC20100S/B | Cortex-M7 480 MHz | 512 KB | 640 KB (+8 MB QSPI) | – | yes | no (SPI displays) | yes |
| SC20260B | Cortex-M7 480 MHz | 512 KB (+32 MB SDRAM option) | 2 MB internal | SDRAM + QSPI | yes | yes, plus camera | yes |
| SCM20100E | SC20100 module | – | – | none | yes | no | yes |
| SCM20260N | SC20260 module | – | – | 32 MB SDRAM, 16 MB flash | **no** | yes | yes |
| SCM20260E / D | SC20260 module | – | – | 32 MB SDRAM, 16 MB flash | yes | E: no, D: yes | yes |

- The FEZ Portal is built on the SCM20260N, so it has no Ethernet.
- The FEZ Bit (Experimenter Kit) is SC20100 with Wi-Fi, a 1.8" display, microSD and an accelerometer. The docs' samples use its `FEZBit.*` pin constants.
- GPIO: 20 mA per pin, 140 mA total, 5 V-tolerant inputs. Supply is 1.62–3.6 V (SC20xxx) or 1.71–3.6 V (SC13xxx).
- Dev boards: power from the barrel jack (6–12 V) whenever a display is attached. Use USB-A-to-C cables, because C-to-C is unreliable.
- SCM20260D Dev touch interrupt is **PJ14**. On the FEZ Portal it's **PG9**.

## Special pins (`special-pins`)

| Pin | At boot | Notes |
|---|---|---|
| RESET | low holds the chip in reset | permanent internal pull-up |
| LDR | low during reset → **bootloader** | internal pull-up |
| APP | low shortly after boot → don't run the app, wait for deployment | use this to recover from an app that crashes or hangs at start; it can be disabled (`DeviceInformation.AppPinDisable`) |
| MOD | high (default) = USB debugging, low = serial debugging | serial debug is UART1, or **UART5 on SC20260** |
| WKUP | wakes the chip from `Power.Shutdown` | needs an external pull |
| VBAT | RTC and backup RAM supply | can charge a supercap |

LDR, APP, MOD and WKUP work as normal GPIO once the board has started.

## Recovering a board

1. **App crashes or hangs at boot:** hold APP low and reset. The app won't start, so you can deploy a fixed one or erase it with `GHIElectronics.TinyCLR.Config.exe -cmd:erase-app`.
2. **Bricked firmware or debugging locked out:** hold LDR low and reset to enter the bootloader. Then use TinyCLR Config to erase and reflash.
   - The bootloader can also be driven by hand over serial (CR+LF; destructive commands ask for `Y` to confirm):
     - `V` version, `N` device type, `E` erase all, `R` run, `B` baud 921600.
     - `X` uploads a `.ghi` over 1K XMODEM; `U` uploads a `.glb`.
   - The bootloader itself never needs updating. USB drivers are only needed on Windows 7/8.
   - `Power.Reset(false)` reboots into the bootloader from code.

## Tooling

- **Visual Studio extension** "TinyCLR OS Project":
  - Templates: TinyCLR Application, TinyCLR UI Application, Class Library.
  - It checks the firmware version when you deploy. F5 debugs; Ctrl+F5 deploys without debugging.
  - It has a "dual" desktop mode, where you use `Console.WriteLine` instead of `Debug.WriteLine`.
  - The migration page names VS 2026 as the supported IDE; the UI page says the Designer needs VS 2022 17.x.
- **VS Code extension** (`tinyclr-os-vscode`): SDK-style projects (`dotnet add package`, `dotnet build`), with the commands "TinyCLR: New Project" and "TinyCLR: Add Resources". Windows only.
- **TinyCLR Config** (`GHIElectronics.TinyCLR.Config.exe`): see SKILL.md §4 for its command-line interface. Its device settings include extending the heap (reduces security), the debug interface, and the device name.

## Migrating from v2 (`migration`)

- v3 is mostly API-compatible, and NuGet package names are unchanged.
- **Recommended approach:** create a new TinyCLR Application, copy only the `.cs` files across (not the `.csproj` or `.sln`), and reinstall the same packages at the v3 version.
- The .NET IoT APIs (`System.Device.Gpio/Pwm/Spi/I2c`, `System.IO.Ports.SerialPort`) are new alongside the GHI ones. The original `Devices.*` APIs still work.
- New language features: generics, async/await, top-level statements, LINQ.
- The release notes list the specific renames. Check them when a v2 API won't compile.
- Update v2 boards to v3 firmware with TinyCLR Config.
