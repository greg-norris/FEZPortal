# TinyCLR 3.x storage, display, multimedia and system services reference

This is summarised from the official docs (https://www.ghielectronics.com/docs/tinyclr/feature/<name>), read in December 2026 for v3.0.4.1000. Items marked *observed* come from hands-on use on 3.0.3.1000.

## File systems (`feature/file-system`, `feature/sd-cards`)

Packages: `GHIElectronics.TinyCLR.IO`, `GHIElectronics.TinyCLR.Devices.Storage`.

```csharp
var sd = StorageController.FromName(SC20260.StorageController.SdCard);  // or UsbHostMassStorage
var drive = FileSystem.Mount(sd.Hdc);                 // drive.Name is e.g. "A:\"
using (var f = new FileStream(drive.Name + "log.txt", FileMode.OpenOrCreate)) { f.Write(b, 0, b.Length); f.Flush(); }
FileSystem.Flush(sd.Hdc);                             // ALWAYS before power-off or card removal
FileSystem.Unmount(sd.Hdc);
```

- **FAT16/FAT32 only, on MBR-partitioned media.** No GPT, exFAT or NTFS.
- *Observed:* with no card inserted, mounting throws `InvalidOperationException` (from `FileSystem.Initialize`). Wrap the mount in try/catch.
- The SD clock defaults to 25 MHz. For flaky cards, slow it with `Marshal.WriteInt32((IntPtr)0x00000004, divider)` (4 = 12 MHz, 5 = 10 MHz, 6 = 8 MHz).
- SPI-attached SD cards use the "ManagedFileSystem" driver from the TinyCLR-Drivers repo.
- **TinyFileSystem** (`GHIElectronics.TinyCLR.IO.TinyFileSystem`) runs on the onboard QSPI flash:
  - `new TinyFileSystem(new QspiMemory(), 1024)`, then `CheckIfFormatted()` → `Format()`/`Mount()`, then `Create`/`Open`.
  - The default size is 2 MB (leaving room for In-Field Update). The maximum is 10 MB with external deployment and 16 MB without.
  - Raw sector access goes through `controller.Provider.Read/Write`. It bypasses FAT and can corrupt it.

## SQLite (`feature/sqlite-database`): `GHIElectronics.TinyCLR.Data.SQLite`

- `using (var db = new SQLiteDatabase()) { db.ExecuteNonQuery("CREATE TABLE …"); var rs = db.ExecuteQuery("SELECT …"); }`. The result has `RowCount`, `ColumnNames`, and `Data` (rows as `ArrayList`).
- The no-argument constructor creates an in-memory database. The docs don't show how to open a file-backed database.
- **Not supported:** ALTER TABLE, ATTACH, AUTOINCREMENT, CTEs, subqueries, `IN()`, foreign keys, triggers, TEMP tables, PRAGMA, WAL, date/time functions, UTF-16, and hex/blob literals.

## Resources (`feature/resources`)

- In Visual Studio: Add → New Item → TinyCLR → Resources File, then drag files in. This generates accessors such as `Resources.GetBytes(Resources.BinaryResources.X)`, `GetString(StringResources.X)`, `GetBitmap(BitmapResources.X)` and `GetFont(FontResources.X)`.
- Read a large blob in pieces: `(byte[])Resources.ResourceManager.GetObject((short)Resources.BinaryResources.Big, offset, size)`.
- Resources still count toward the assembly size limit.

## Displays (`feature/displays`, `feature/graphics`): `GHIElectronics.TinyCLR.Devices.Display`, `GHIElectronics.TinyCLR.Drawing`

- **Native parallel RGB** (SC20260 only): `DisplayController.GetDefault().SetConfiguration(new ParallelDisplayControllerSettings{...})`, then `Enable()` and `Graphics.FromHdc(display.Hdc)`.
  - 4.3" 480×272: 10 MHz pixel clock; horizontal front porch 2, back porch 2, sync 41; vertical front porch 2, back porch 2, sync 10; all polarities false.
  - 7" 800×480: 24 MHz; horizontal front porch 16, back porch 46, sync 1; vertical front porch 7, back porch 23, sync 1. It needs a 768 KB framebuffer at RGB565.
  - The backlight GPIO must be driven high.
- **Virtual (SPI/I²C) displays** (ST7735, ST7789, ILI9341, SSD1306, SSD1351, ERC12864) use driver packages:
  - Draw into `Graphics.FromImage(new Bitmap(w, h))`.
  - Route `Graphics.OnFlushEvent += (g, data, x, y, w, h, …) => driver.DrawBuffer(data);`.
  - For example, an ST7735 on SC20100 uses `Spi4`, `SetDataAccessControl(...)` and `SetDrawWindow(...)`.
- HD44780 character LCDs: a sample class in the TinyCLR-Samples repo (not a NuGet package).
- The graphics engine has **no built-in font**. `BasicGraphics` (`GHIElectronics.TinyCLR.Drivers.BasicGraphics`) has one and also runs on SC13.

## Fonts and images (`feature/font-support`, `feature/image-decoders`)

- Fonts are `.tcfnt` files made by `GHIElectronics.TinyCLR.FontConverter.exe My.fntdef My.tcfnt`. The `.fntdef` statement order matters: `AntiAlias` comes before `ImportRange`. NETMF `.tinyfnt` files don't work.
- `new Bitmap(bytes, BitmapImageType.Jpeg | Gif | Bmp)`. JPEG must be baseline, GIF static only, BMP 256-colour or 24-bit. **No PNG.**
- MJPEG video is a sequence of JPEGs: decode each, draw it, repeat. Dispose each frame.

## UI library (`feature/user-interface`): `GHIElectronics.TinyCLR.UI`

```csharp
class Program : Application {
    Program(DisplayController d) : base(d) { }            // base(w, h) for virtual displays
    static void Main() { var app = new Program(display); app.Run(new Window { Child = … }); }
}
// From other threads:
Application.Current.Dispatcher.Invoke(TimeSpan.FromMilliseconds(1), _ => { label.TextContent = "x"; return null; }, null);
// Touch: app.InputProvider.RaiseTouch(x, y, TouchMessages.Down, DateTime.UtcNow);
// Buttons: app.InputProvider.RaiseButton(HardwareButton.Select, pressed, DateTime.UtcNow);
```

- **All element updates must happen on the UI thread.** `DispatcherTimer` ticks on that thread.
- Controls: StackPanel, Grid, Canvas, Border, Button, TextBox, CheckBox, RadioButton, ListBox, ComboBox, ScrollViewer, Slider, ProgressBar, Gauge, DataGrid, TreeView, Calendar, Menu, TabControl, Chart, Image, MessageBox, and more.
- Grid has **no row or column spanning**, a Gauge is always square, and a Menu has no popup layer (make it tall enough for its dropdown).
- The Designer edits `.tcui` XML files that generate `.tcui.g.cs` partial classes. It needs Visual Studio 2022 (17.x) per this page. A Designer screen can't be another element's `Child`.

## Camera, audio, VNC

- **Camera** (`feature/camera`): DCMI on SC20260 with `GHIElectronics.TinyCLR.Drivers.Omnivision.Ov9655`. Use `new Ov9655Controller(I2cController.FromName(SC20260.I2cBus.I2c1))`, `SetResolution(Ov9655Controller.Resolution.Vga)`, then `Capture()` in a loop. `FrameReceived += (data, size) => …`.
- **Audio** (`feature/audio-playback`): play WAV through the DAC with `new WavPlayer(DacController.GetDefault().OpenChannel(...)).Play(stream)`, which blocks. The output is line level and needs an amplifier. MP3 needs an external VS1053 (driver package). Storing raw PCM as a resource is simplest.
- **VNC server** (`GHIElectronics.TinyCLR.Vnc`):
  - `new VncServer("name", 5900, w, h)`, then `Start()` once the network is up.
  - Route `Graphics.OnFlushEvent → vnc.Send(data, x, y, w, h)`.
  - Clients: TightVNC or UltraVNC with Raw encoding. RealVNC isn't supported.

## System services

- **Watchdog** (`feature/watchdog-timer`, `GHIElectronics.TinyCLR.Devices.Watchdog`):
  - `var wd = WatchdogController.GetDefault(); wd.Enable(5000); … wd.Reset();`. Kick it from a thread that proves the app is healthy.
  - **Once enabled, it can't be disabled until a full reset or power cycle.** Don't enable it while step-debugging, because every breakpoint resets the board.
  - Set the timeout to about 2× the kick interval, allowing for GC pauses and blocking I/O.
- **RTC** (`feature/real-time-clock`, `GHIElectronics.TinyCLR.Devices.Rtc`):
  - At boot: `var rtc = RtcController.GetDefault(); if (rtc.IsValid) SystemTime.SetTime(rtc.Now);`. **`DateTime.Now` starts from zero on every power-up**, so this is needed.
  - VBAT charging: `BatteryChargeMode.None` for coin cells (charging one can damage it); `Slow` or `Fast` for supercaps.
  - 4 KB of battery-backed memory: `WriteBackupMemory`/`ReadBackupMemory`.
  - `rtc.Calibrate(pulse)` adjusts by ±512 ticks per 32 s.
  - SNTP sample: UDP to `pool.ntp.org:123`. The doc says a `Thread.Sleep(1)` is needed before sending.
- **Device info** (`feature/device-info`, `GHIElectronics.TinyCLR.Native.DeviceInformation`):
  - Read-only: `GetCpuUsageStatistic()` (0–100), `GetUniqueId()`, `Version`, `ManufacturerName`, `IsAppPinDisabled()`, `DebugInterface`.
  - **Ask before calling:**
    - `SetDeviceName(name)` works only once; changing it again needs Erase All.
    - `SetDebugInterface(...)` can lock out Visual Studio; recover with the bootloader's Erase All.
    - `AppPinDisable()`.
- **Power** (`feature/power-management`, `GHIElectronics.TinyCLR.Native.Power`):
  - `Sleep()` (register the wake GPIO handler first) and `Sleep(DateTime)`.
  - `Shutdown(true, wake)`: waking always restarts the app, and internal pull-ups are off, so add an external pull on WKUP.
  - `Reset()`, `Reset(false)` (into the bootloader), `GetResetSource()`, `GetSystemClock()`/`SetSystemClock(SystemClock.Low|High, …)` (needs a reset).
- **Memory** (`feature/memory`, `feature/unmanaged-heap`, `feature/external-memory`):
  - `new UnmanagedBuffer(n)` gives `.Bytes` in external SDRAM. **You must `Dispose()` it.** Graphics bitmaps go there automatically and are exempt.
  - `Memory.ExtendHeap(); Power.Reset();` moves the managed heap into SDRAM. It persists and reduces security.
  - `Debug.EnableGCMessages(true)` and `GC.GetTotalMemory(true)` help when diagnosing memory problems.
- **Marshal** (`feature/marshal`): `Marshal.ReadInt32/WriteInt32((IntPtr)reg)` works on peripheral register ranges only. `Interrupt.Disable()`/`Enable()` should cover microseconds, not milliseconds.
- **AppDomain / dynamic loading** (`feature/application-domain`): `Assembly.Load(peBytes)` (a `.pe` from a TinyCLR class library), then `AppDomain.CurrentDomain.CreateInstanceAndUnwrap(asm, type)` and reflection `Invoke`.
- **In-Field Update** (`feature/in-field-update`, `GHIElectronics.TinyCLR.Update`):
  - `new InFieldUpdate()`, then `LoadApplicationKey`, `LoadApplicationChunk` / `LoadFirmwareChunk` (1 KB multiples), `VerifyApplication`/`VerifyFirmware`, `FlashAndReset()`.
  - Never cut power while it flashes. Firmware and libraries must still match.
