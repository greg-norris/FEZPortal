---
name: tinyclr
description: Building, deploying and debugging C# apps for GHI Electronics TinyCLR OS 3.x on SITCore boards (SC13xxx, SC20100, SC20260, FEZ Portal, FEZ Duino, FEZ Bit, etc.). Use whenever a project references GHIElectronics.TinyCLR.* NuGet packages, has the TinyCLR project-type GUID {A1948822-69DD-4150-919B-F3F42EFB71CC}, uses .tcfnt fonts or .tcui screens, or the user mentions TinyCLR, SITCore, TinyCLR Config, FEZ boards, deploy errors like "reference mscorlib cannot be used with this version of the firmware" or "Cannot find any entrypoint", or on-device problems like slow touch, heap/allocation failures or TLS errors.
---

# TinyCLR OS 3.x

TinyCLR OS is a managed .NET runtime for GHI's SITCore microcontrollers. It **interprets IL** on the device. Apps are C# in Visual Studio (or VS Code), built against .NET Framework 4.8 reference stubs and deployed over USB. It is not .NET Framework or .NET Core: the BCL subset differs, and code that compiles on the PC can still fail the device build or fail at run time.

**Official docs:** https://www.ghielectronics.com/docs/tinyclr/. When a question isn't covered here, read the relevant page before guessing:

| Topic | Page (append to `https://www.ghielectronics.com/docs/tinyclr/`) |
|---|---|
| What the runtime can't do | `limitations` |
| Versions, known issues | `release-notes`, `downloads` |
| Feature index (GPIO … SQLite … TLS) | `features`, then `feature/<name>` (e.g. `feature/spi`, `feature/wifi`, `feature/font-support`) |
| Board pinouts | `sbc` (FEZ boards), `som`, `soc`, `dev`, `special-pins` |
| Extra device drivers (displays, LEDs, sensors) | `drivers` |
| API reference | `tinyclr/api` |
| Config tool / CLI | `tinyclr-config` |
| v2 → v3 changes | `migration` |

**Version notes:** the hands-on findings below (marked *observed*) were made on firmware **3.0.3.1000**. At the time of writing the docs list **3.0.4.1000** as current. Check the release notes for anything version-sensitive.

**Reference files in this skill.** Read the one you need before writing code for that area:
- [references/peripherals.md](references/peripherals.md): GPIO, PWM, ADC/DAC, DigitalSignal and pulse measurement, SPI, I2C, UART, USB host and client, CAN, Modbus, 1-Wire.
- [references/networking-security.md](references/networking-security.md): Ethernet, Wi-Fi, PPP, sockets, DNS, HTTP, MQTT, Azure, AWS, TLS client and server, crypto, secure storage, IP protection.
- [references/storage-display-system.md](references/storage-display-system.md): SD and file systems, SQLite, resources, displays, the UI library, camera, audio, VNC, watchdog, RTC, power, device info, unmanaged memory, in-field update.
- [references/hardware-and-tools.md](references/hardware-and-tools.md): chip and module specs, special pins (LDR, APP, MOD), board recovery, Visual Studio and VS Code tooling, v2 → v3 migration.

## 0. Ask before any irreversible or lock-out operation

Never run these without the user's explicit OK, and tell them how to recover first:

| Call | Effect |
|---|---|
| `DeviceInformation.SetDebugInterface(DebugInterface.Disable)` (or changing the debug interface) | Visual Studio can no longer deploy or debug; the APP and MOD pins stop working. Only a bootloader **Erase All** undoes it, and that wipes the app. |
| `SecureStorageController(SecureStorage.Otp).Write(...)` | **Permanent.** OTP survives Erase All. |
| `DeviceInformation.SetDeviceName(...)` | Works once; changing it again needs Erase All. |
| `DeviceInformation.AppPinDisable()` | Removes the APP-pin escape hatch for an app that crashes at boot. |
| `Memory.ExtendHeap()` / TinyCLR Config "Extend heap" | Persistent, needs a reset, and puts the managed heap in external SDRAM, which can be probed. |
| `WatchdogController.Enable(...)` | Can't be turned off until a reset. It resets the board at every breakpoint while debugging. |
| `Power.SetSystemClock(..., persist)`, erasing via TinyCLR Config, `UsbClient` `MassStorage` on QSPI | Persistent, or destroys stored data. |

## 1. Versions must match exactly

The firmware on the board, the VS/VS Code extension and **every** `GHIElectronics.TinyCLR.*` NuGet package must be the same version. A mismatch shows up when you deploy, not when you build:

- `the reference mscorlib cannot be used with this version of the firmware` / `Firmware checksum 0x… does not match the assembly checksum 0x…`
- `Cannot find any entrypoint!` (*observed*)

When upgrading:
1. Find out which firmware the board runs (TinyCLR Config, or `GHIElectronics.TinyCLR.Config.exe -cmd:ping` / `-cmd:assemblies`) before changing anything.
2. Update every package in `packages.config` / `PackageReference`, the matching `<Reference ... Version=...>` / `HintPath` entries, and every `<Import>` / `<Error Condition>` path in the `.csproj`. To change the firmware instead, use TinyCLR Config, or `-cmd:update-firmware --port:<port> --file:firmware.ghi`.
3. Search the `.csproj` for the old version string afterwards. Hand-written targets (see §2) hard-code it.

## 2. Project file requirements

Projects come from the VS extension templates ("TinyCLR Application", "TinyCLR UI Application") or from VS Code's "TinyCLR: New Project" (SDK-style, `dotnet build`). Both are Windows-only.

For classic **packages.config** projects (*observed*):
- Every package's `build\net48\<Package>.props` must be `<Import>`ed at the top of the `.csproj`. The props copy the device DLLs into `bin\<Config>\pe\`, which is what gets deployed. If one is missing, the build succeeds but deploy fails.
- **Some packages ship no `.props`.** `GHIElectronics.TinyCLR.Drivers.FocalTech.FT5xx6` is one (as of 3.0.3.1000). Add a copy target yourself, and update its version on every upgrade:

  ```xml
  <!-- FT5xx6 has no .props; stage its DLL for the debugger. Update the version on package upgrades. -->
  <Target Name="CopyFt5xx6ForDebugger" AfterTargets="AfterBuild">
    <Copy SourceFiles="packages\GHIElectronics.TinyCLR.Drivers.FocalTech.FT5xx6.3.0.3.1000\lib\net48\GHIElectronics.TinyCLR.Drivers.FocalTech.FT5xx6.dll"
          DestinationFiles="$(OutDir)pe\GHIElectronics.TinyCLR.Drivers.FocalTech.FT5xx6.dll"
          OverwriteReadOnlyFiles="true" SkipUnchangedFiles="false" />
  </Target>
  ```
  If this path is stale, the build fails with `Could not copy ... FT5xx6.dll because it was not found`.
- The device packages also ship `System.*` facade DLLs (the .NET IoT-style API), and these need their own `<Reference>` too:
  - `Devices.Gpio` → `System.Device.Gpio.dll`
  - `Devices.Spi` → `System.Device.Spi.dll`
  - `Devices.I2c` → `System.Device.I2c.dll`
  - `Devices.Uart` → `System.IO.Ports.dll`
- `OutputType` is `Exe`, `TargetFrameworkVersion` is `v4.8`, and `ProjectTypeGuids` starts with `{A1948822-69DD-4150-919B-F3F42EFB71CC}`.
- Visual Studio may decide a project built from the command line is up to date and skip redeploying it. Tell the user to **Rebuild Solution**, then F5 (or Ctrl+F5 to deploy without debugging).

## 3. Language and BCL

**Supported in v3** (docs: `feature/generics`, `feature/collections`, `feature/tasks`, `release-notes`):
- C# generics: classes, methods, constraints, interfaces, generic delegates.
- `List<T>`, `Dictionary<K,V>`, `HashSet<T>`, `Stack`, `Queue`, plus `ArrayList` and `Hashtable`.
- LINQ-to-Objects (`GHIElectronics.TinyCLR.Linq` package), `Task`/`Task.Run`/`Task.Delay`/`WhenAll`/`WhenAny`, `async`/`await`, `CancellationToken`. Exceptions from a task surface as `AggregateException`.
- Tuples/`ValueTuple` (1–7 elements), records, Index/Range, `System.Text.RegularExpressions` (`Matches`, `Regex.Replace`, `Split`), reflection (cache `MethodInfo`; it's slow), `System.Threading.Timer` (keep callbacks short).
- `StringBuilder`, `Encoding.UTF8` (the only encoding the docs show), `Convert.ToBase64String`/`FromBase64String`, `BitConverter` (including `SwapEndianness`).
- Serialization:
  - JSON/BSON: `GHIElectronics.TinyCLR.Data.Json`, `JsonConverter.Serialize(obj).ToString()`. Public fields and properties only.
  - Binary: `Reflection.Serialize`/`Deserialize` with `[Serializable]` and a parameterless constructor. Not compatible with the desktop `BinaryFormatter`.
  - XML: `GHIElectronics.TinyCLR.Data.Xml`, `XmlReader`/`XmlWriter` only, no async.
- Numeric `ToString` formats: only **N, F, D, G and X**. `E`, `R`, `P` and `C` throw.
- `DateTime.Now` starts from zero on every power-up. Set it with `SystemTime.SetTime(...)` from the RTC or SNTP.
- The docs variously say C# 11 and C# 12.

**Documented limitations** (`limitations` page):
- No multidimensional arrays (`int[,]`); use jagged arrays (`int[][]`).
- Compiled IL is capped at **64 KB per assembly** (metadata counts toward it), and at most 64 assemblies can be loaded. Split big apps into libraries.
- `await` on a `Task<T>` is not supported (awaiting a plain `Task` is). Use `.Result`.
- In an unconstrained generic, `bool` and `char` widen to 32-bit (`ToString()` gives a number). `default(T)` for a value type doesn't compare equal to the literal.
- LINQ lacks `Join`/`GroupJoin`, `Union`/`Intersect`/`Except`, `Zip`, `DefaultIfEmpty`, `IQueryable` and PLINQ. `List<T>` lacks `AsReadOnly` and `Slice`. `Dictionary` enumeration order isn't guaranteed.
- No `[InlineArray]`, no collection expressions targeting `Span<T>`, no `"…"u8` literals.

**Observed on 3.0.3.1000** (not in the docs; re-check on newer versions):

| Problem | Workaround |
|---|---|
| `foreach` over a `string` fails the **device** build with a bare `CS7038 Failed to emit module` | `for (int i = 0; i < s.Length; i++) { var c = s[i]; }` |
| No `string.Replace` | hand-written loop or `StringBuilder` |
| No `DateTime.AddMonths` | month and year arithmetic by hand |
| No `Environment.TickCount` or `Stopwatch` | `DateTime.UtcNow` (expect jumps when the clock is set) |
| `SpiConnectionSettings.DataBitLength` is read-only (CS0200) | leave the default of 8 |

**Always run the real MSBuild on the device project** before you call a change done. A desktop build accepts code the device build rejects.

## 4. Tools, deploying and debugging

- **TinyCLR Config** (`GHIElectronics.TinyCLR.Config.exe`) is a GUI and CLI for firmware updates, erasing, app deploy (`.tca`), device config and RTC. Useful CLI commands:
  - Discovery: `-cmd:ports --json`, `-cmd:ping`, `-cmd:assemblies`, `-cmd:deployment-map`.
  - App: `-cmd:build-tca --project:App.csproj`, `-cmd:load-app`, `-cmd:save-app`, `-cmd:erase-app`.
  - Device: `-cmd:get-config`/`set-config`, `-cmd:get-rtc`/`set-rtc`, `-cmd:reboot` (a known issue means it may need to be sent twice).
  - Exit codes: 0 ok, -1 usage, -2 connection, -3 operation, -4 input, -5 unexpected.
- **Recovery:**
  - If an app crashes or hangs at boot, **hold APP low and reset**. The app won't start, so you can redeploy or run `-cmd:erase-app`.
  - If the firmware is broken or debugging is locked out, **hold LDR low and reset** to enter the bootloader, then use TinyCLR Config. `Power.Reset(false)` also enters the bootloader.
  - Details are in [references/hardware-and-tools.md](references/hardware-and-tools.md).
- **Debugging:** breakpoints over USB, or serial (the MOD pin picks which at startup; the SC20260 serial debug port is UART5). `Debug.WriteLine` output appears in VS, but release builds strip it. In the extension's desktop ("dual") mode, `Debug.WriteLine` doesn't work; use `Console.WriteLine`.
- **Emulator** (`feature/emulator`): runs the app on the PC with stubbed hardware (GPIO/I2C/SPI/PWM/ADC outputs are ignored and reads return defaults). The docs call it new and still being validated. *Observed on 3.0.3.1000:* the bundled `emulator.exe` ignored its command-line arguments. Try the documented workflow first.
- **Desktop preview alternative:** put drawing behind a small `Canvas` class with a device implementation (TinyCLR `System.Drawing`) and a desktop one (real `System.Drawing` rendering to PNG). Then build a console app that links the same UI sources and renders screens for inspection.

## 5. Performance: the CPU is an IL interpreter

- Per-item loops are expensive. Use lookup tables and counters instead of per-item method calls, divisions and `double` maths in hot paths. Watch for hidden allocations (LINQ, boxing, string concatenation) in per-frame code.
- *Observed:* a background thread that loops (animation, LED frames, polling) makes touch and UI noticeably laggy. `ThreadPriority.BelowNormal` alone isn't enough. Have the thread sleep at least as long as each iteration's work took (at or under about 50% CPU).
- Redraw only what changed, and use `Graphics.Flush(x, y, w, h)` for partial updates.
- For truly timing-critical code, RLP (`GHIElectronics.TinyCLR.RuntimeLoadableProcedures`) calls native C. For WS2812/APA102 LEDs, use the drivers in `GHIElectronics.TinyCLR.Drivers.*` instead of writing your own bit-banging.

## 6. Memory, finalizers, disposal

- **Dispose hardware objects or keep them in fields.** A GPIO pin or bus that gets garbage-collected stops working.
- *Observed (Drawing 3.0.3.1000 IL):* **`Brush`, `Image`, `Bitmap` and `Graphics` all have finalizers**, and `Brush.Dispose()` only suppresses its finalizer. A `new SolidBrush(color)` per draw call or per colour change fills the finalizer queue. The app gets **slower the longer it runs**, and only a restart clears it. Keep one brush and change its colour:

  ```csharp
  readonly SolidBrush brush = new SolidBrush(Color.Black);
  Color brushColor = Color.Black;
  SolidBrush BrushFor(Color c) {
      if (brushColor != c) { brush.Color = c; brushColor = c; }
      return brush;
  }
  ```
- `Dispose()` each decoded `Bitmap` as soon as you're done with it. On SoMs with SDRAM, bitmaps live in the unmanaged heap.
- Diagnostics (`GHIElectronics.TinyCLR.Native`): `Memory.ManagedMemory.FreeBytes/UsedBytes`, `Memory.UnmanagedMemory.FreeBytes`, `Memory.IsExtendedHeap()`, `GC.GetTotalMemory(true)`, `Debug.EnableGCMessages(true)`.
- Pinned buffers: `Memory.ManagedMemory.Allocate(n)`, and free them with `Memory.ManagedMemory.Free(...)`.
- **Extended heap:** `Memory.ExtendHeap(); Power.Reset();` (or the "Extend heap" option in TinyCLR Config) trades the unmanaged heap for a much larger managed heap in external SDRAM. It persists. The docs say it reduces security (external memory can be probed). **Ask the user before enabling it.**

## 7. Networking and TLS

- Packages: `GHIElectronics.TinyCLR.Devices.Network` (controllers), `GHIElectronics.TinyCLR.Networking` (sockets), `.Networking.Http` (`HttpWebRequest`, `HttpListener`), `.Networking.Mqtt`, `.Networking.Ftp`. Interfaces include Wi-Fi (ATWINC15x0), Ethernet, PPP/cellular, and several at once.
- TLS is **1.2 only**. Root CAs can be PEM or DER (store them as binary resources). Set `req.HttpsAuthentCerts = new X509Certificate[] { new X509Certificate(Resources.GetBytes(...)) };`. Since 3.0.0.3000, HTTPS also has a "no CA certificate" option.
- *Observed (3.0.3.1000 IL):* **`HttpsAuthentCerts` passes only element `[0]` to TLS.** Extra roots in the array are ignored. A wrong root shows up as `InvalidOperationException` in `NetworkControllerApiWrapper::AuthenticateAsClient`, wrapped in a `WebException`. When hosts use different CAs, try one root per request and remember which works for each host.
- *Observed:* each HTTPS connection needs **one contiguous ~16 KB managed block**. `Failed allocation for 1047 blocks, 16752 bytes` followed by an `InvalidOperationException` in `AuthenticateAsClient` means the heap is full or fragmented, not that the certificate is wrong. Run `GC.Collect()`, release large buffers, and open fewer connections at once.
- ATWINC15x0 Wi-Fi: call `SetCommunicationInterfaceSettings(...)` **before** any `Winc15x0Interface` method (`Scan()`, `GetRssi()`, `FirmwareUpdate()`). To join, call `SetInterfaceSettings(new WiFiNetworkInterfaceSettings { Ssid, Password, DhcpEnable = true, DynamicDnsEnable = true })`, then `SetAsDefaultController()` and `Enable()`. Then wait for `NetworkAddressChanged` with a non-zero address.
- *Observed:* **the WINC SPI clock limits throughput.** It was about 30 KB/s at 4 MHz, about 80 KB/s at 12 MHz, and about 100 KB/s at 24 MHz, where the CPU becomes the limit. Raise `ClockFrequency` for data-heavy apps.

## 8. Graphics, UI, fonts, images

- **Screen setup:** configure `DisplayController.GetDefault()` with `SetConfiguration(new ParallelDisplayControllerSettings{...})` (or SPI display settings), call `Enable()`, then get `Graphics.FromHdc(display.Hdc)`. Draw with `DrawString`/`FillRectangle`/`DrawImage`, then `Flush()`. Packages: `GHIElectronics.TinyCLR.Drawing`, `.Devices.Display`. The graphics engine has **no built-in font**.
- **Small SPI displays** (ST7735, ST7789, ILI9341, SSD1306…) use driver packages from `drivers`. `BasicGraphics` works on SC13 parts and includes a font.
- **UI library** (`GHIElectronics.TinyCLR.UI`): WPF-like, with `.tcui` XML screens plus code-behind, a UI Designer (Visual Studio only), `MainApp.Run(window)`, and `Dispatcher.Invoke` to update the UI from other threads. A Designer screen can't be another window's `Child` (`ArgumentException: element has parent`).
- **Fonts:** `.tcfnt` binary resources, loaded with `Resources.GetFont(Resources.FontResources.X)`. Make them with GHI's Font Converter: write a `.fntdef` text file, then run `GHIElectronics.TinyCLR.FontConverter.exe My.fntdef My.tcfnt`. Statement order in `.fntdef` matters (`AntiAlias` comes before `ImportRange`). Old NETMF `.tinyfnt` files don't work. *Observed:* bold faces such as Tahoma Bold stay readable at 11–14 px.
- **Images:** `new Bitmap(bytes, BitmapImageType.Jpeg|Gif|Bmp)` decodes natively. A `(byte[], offset, count, type)` overload also exists (*observed*). JPEG must be **baseline**, GIF is static only, BMP must be 256-colour or 24-bit, and **PNG isn't supported**. `Graphics.DrawImage(img, destRect, srcRect, GraphicsUnit.Pixel)` scales, so decoding a half-size frame and stretching it is a cheap speed-up. `Resources.GetBitmap(...)` loads embedded images.

## 9. Touch

- Capacitive (`GHIElectronics.TinyCLR.Drivers.FocalTech.FT5xx6`): `new FT5xx6Controller(i2c.GetDevice(FT5xx6Controller.GetConnectionSettings()), gpio.OpenPin(irqPin))`, with `TouchDown`/`TouchMove`/`TouchUp` events and an `Orientation` property. Resistive panels use `GHIElectronics.TinyCLR.Drivers.Touch.ResistiveTouch`.
- *Observed (3.0.3.1000 IL):* the FT5xx6 driver keeps **no event queue**. On each interrupt it reads the panel's registers at that moment. If the CPU is busy and the handler runs late, the press is already gone and only `Move` or `Up` arrive, so code that starts a tap only on `TouchDown` misses presses (users "have to press a few times"). To handle it:
  - Start a gesture on **whichever event arrives first** (Down, Move or Up), and treat an `Up` with no earlier Down as a complete tap.
  - Keep handlers tiny: queue `{kind, x, y}` and handle it on the UI thread.
  - On `TouchUp` the panel reports the last point; `(0, 0)` means it has none.
  - If the display is rotated 180° without using the driver's `Orientation`, flip coordinates yourself.

## 10. Things that trip people up across peripherals

Full API detail is in the reference files. These are the rules that most often cause bugs:
- **Pin constants:** use the board's class in `GHIElectronics.TinyCLR.Pins`. Classes include `FEZPortal`, `FEZBit`, `FEZDuino`, `FEZFeather`, `FEZFlea`, `FEZPico`, `FEZStick`, `SC13048`, `SC20100` and `SC20260`. Doc samples mostly use `FEZBit.*`. **ADC channel numbers aren't pin numbers**, so always use the constants.
- **Interrupts:** at most 16 GPIO interrupts at once, and their **pin numbers must be unique across ports** (PA1 and PB1 conflict). Wi-Fi uses one.
- **Two APIs:** each bus has a GHI API (`FromName`/`GetDefault`) and a .NET IoT API (`System.Device.*`), and the .NET IoT bus and chip IDs are controller number − 1. I2C settings arguments are `(address, speed)` in the GHI API and `(busId, address)` in .NET IoT. There is no default PWM controller.
- **PWM `Stop()`** leaves the pin floating and still claimed. `Dispose()` the channel before reusing the pin as GPIO.
- **USB client** is the Visual Studio debug port by default. Switch to serial debugging (MOD low) before using it for HID, CDC or mass storage.
- **Files:** FAT16/32 on MBR only. Call `FileSystem.Flush(hdc)` before power-off or card removal. USB host doesn't support hubs.
- **UI library:** touch all elements on the UI thread only, and use `Application.Current.Dispatcher.Invoke` from other threads.
- **Clock:** the system clock restarts from zero at power-up. Restore it from the RTC (`RtcController.GetDefault().Now` when `IsValid`) or SNTP. TLS, Azure SAS and TOTP all need correct UTC.

## 11. Board reference: FEZ Portal (SCM20260N: 32 MB SDRAM, 16 MB flash, no Ethernet)

Use `GHIElectronics.TinyCLR.Pins.FEZPortal`, which has named pins. Its values match the `SC20260` pins in brackets, and the docs' `sbc` page.

| Function | Wiring |
|---|---|
| Display | 4.3" 480×272 parallel RGB565. `FEZPortal.GpioPin.Backlight` (PA15) driven high. It is also `FEZPortal.Timer.Pwm.Controller2.Backlight`, so PWM can dim it |
| Touch | FT5xx6 at I²C address `0x38` on `FEZPortal.I2cBus.Touch` (I2C1), interrupt `FEZPortal.GpioPin.TouchInterrupt` (PG9) |
| Wi-Fi | ATWINC15x0 on `FEZPortal.SpiBus.Spi3`. Pins (all `FEZPortal.GpioPin.*`): `WiFiChipSelect` (PA6); `WiFiInterrupt` (PF10, falling edge, pull-up); `WiFiReset` (PC3, active low); `WiFiEnable` (PA8, drive high). Controller `SC20260.NetworkController.ATWinc15x0` (`FEZPortal` has no network class) |
| On-board | `FEZPortal.GpioPin.Led` (PB0), `Buzzer` (PB1, also PWM `Controller3.Buzzer`), `ButtonApp` (PB7), `ButtonLdr` (PE3) |
| mikroBUS | `FEZPortal.SpiBus.MikroBus` (SPI2), `I2cBus.MikroBus`, `UartPort.MikroBus` (UART2) |
| SPI2 | SCK PI1, MOSI PI3 |
| SD card | `FEZPortal.StorageController.SdCard`. With no card inserted, mounting throws `InvalidOperationException` (*observed*) |

Display timing that works:

```csharp
display.SetConfiguration(new ParallelDisplayControllerSettings {
    Width = 480, Height = 272, DataFormat = DisplayDataFormat.Rgb565,
    Orientation = DisplayOrientation.Degrees0,   // Degrees180 if the unit is mounted upside down
    PixelClockRate = 10000000, PixelPolarity = false,
    DataEnablePolarity = false, DataEnableIsFixed = false,
    HorizontalFrontPorch = 2, HorizontalBackPorch = 2, HorizontalSyncPulseWidth = 41, HorizontalSyncPolarity = false,
    VerticalFrontPorch = 2, VerticalBackPorch = 2, VerticalSyncPulseWidth = 10, VerticalSyncPolarity = false,
});
display.Enable();
var screen = Graphics.FromHdc(display.Hdc);
```

For other boards, take the pins from the docs' `sbc`/`som`/`dev` pages, not from this table.

## Working checklist

Before you say a change is done:
1. Firmware, extension and every TinyCLR package are the same version, and the `.csproj` has no stale version strings.
2. The device project builds with the real MSBuild, not just a desktop preview or the emulator.
3. Nothing on the limitations list: multidimensional arrays, `await Task<T>`, an assembly over 64 KB IL, unsupported format specifiers, or the *observed* gaps in §3.
4. Nothing from §0 runs without the user's explicit OK.
5. No per-frame or per-colour `SolidBrush`/`Bitmap` allocations, and background loops sleep enough to leave the UI thread CPU time.
6. Tell the user what was verified on hardware and what was only built. Timing, touch and memory problems often show up only on the device.
