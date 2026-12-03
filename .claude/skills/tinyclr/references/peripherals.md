# TinyCLR 3.x peripherals reference

This is summarised from the official docs (https://www.ghielectronics.com/docs/tinyclr/feature/<name>), read in December 2026 for v3.0.4.1000. Doc samples mostly use `FEZBit.*` pin constants. Substitute your board's class from `GHIElectronics.TinyCLR.Pins` (`SC20260`, `SC20100`, `SC13048`, `FEZPortal`, …). Each section names its source page.

## Two APIs for GPIO, PWM, SPI, I2C and UART

Most bus packages ship **two APIs in one NuGet**, and they can be mixed:
- **GHI TinyCLR API** (`GHIElectronics.TinyCLR.Devices.*`): `XxxController.FromName(...)` / `GetDefault()`. It has extra features such as debounce, software buses, I2C slave mode, and UART polarity and DE control.
- **.NET IoT API** (`System.Device.Gpio`, `System.Device.Pwm`, `System.Device.Spi`, `System.Device.I2c`, `System.IO.Ports`). It needs the matching `System.*.dll` referenced. Its bus and chip IDs are **controller number − 1** (I2c1 → 0, PWM Controller1 → chip 0).

Factory style isn't consistent:
- `GetDefault()`: GPIO, DAC, USB Host, USB Client, Watchdog, RTC.
- `FromName(id)`: ADC, PWM (**there is no default PWM**), I2C, SPI, UART, CAN, Storage, Network.

## GPIO (`feature/gpio`): `GHIElectronics.TinyCLR.Devices.Gpio`

```csharp
var pin = GpioController.GetDefault().OpenPin(SC20260.GpioPin.PA15);
pin.SetDriveMode(GpioPinDriveMode.Output);      // InputPullUp, InputPullDown, Input
pin.Write(GpioPinValue.High);
var btn = GpioController.GetDefault().OpenPin(SC20260.GpioPin.PE3);
btn.SetDriveMode(GpioPinDriveMode.InputPullUp);
btn.ValueChangedEdge = GpioPinEdge.FallingEdge;   // | RisingEdge
btn.DebounceTimeout = TimeSpan.FromMilliseconds(20); // default 20 ms (TinyCLR API only)
btn.ValueChanged += (s, e) => { /* e.Edge */ };
```

The .NET IoT version: `new GpioController().OpenPin(n, PinMode.Output)`, `Write(n, PinValue.High)`, `RegisterCallbackForPinValueChangedEvent(...)`. It has no built-in debounce.

- **At most 16 interrupt pins at once, and their pin numbers must be unique across ports.** PA1 and PB1 can't both be interrupts. Wi-Fi uses one slot.
- Each pin sources up to 20 mA, with 140 mA total. Inputs tolerate 5 V, but the chip can't be powered from 5 V. Never connect two outputs together.
- Hold pin objects in fields or `Dispose` them. A pin that gets garbage-collected stops working.
- `LowLevelController.TransferFeature(src, dst, settings)` remaps a peripheral's alternate function to another pin. It doesn't validate anything and doesn't reserve the pin, so call it right before the peripheral's `Enable()`.

## PWM (`feature/pwm`): `GHIElectronics.TinyCLR.Devices.Pwm`

```csharp
var ctl = PwmController.FromName(SC20260.Timer.Pwm.Controller3.Id);
var ch = ctl.OpenChannel(SC20260.Timer.Pwm.Controller3.PB0);   // use the board's constant
ctl.SetDesiredFrequency(1000);
ch.SetActiveDutyCyclePercentage(0.25);   // 0..1
ch.Start();
```

- The docs give a frequency range of **15.4 Hz – 10 kHz** on SITCore. Software PWM on any pin: `PwmController.FromName(<Board>.Timer.Pwm.Software.Id)`, at a CPU cost.
- **`Stop()` leaves the pin floating, not low, and doesn't free it.** `Dispose()` the channel before reopening the pin as GPIO, or you get a sharing violation. To hold a low output, keep it running at 0% duty or add a pull-down.
- With ActiveLow polarity, 0% duty means high. PWM and `DigitalSignal` share timers.
- Servos: `GHIElectronics.TinyCLR.Drivers.Motor.Servo`.

## ADC (`feature/analog-in`) and DAC (`feature/analog-out`)

```csharp
var adc = AdcController.FromName(SC20260.Adc.Controller1.Id);
var ch = adc.OpenChannel(SC20260.Adc.Controller1.PA0);  // channel number ≠ pin number: use the constants
double r = ch.ReadRatio();   // 0..1 of 3.3 V;  ReadValue() = raw
var dac = DacController.GetDefault().OpenChannel(SC20100.Dac.PA4);
dac.WriteValue(0.5);          // ratio of VDD, 12-bit
```

- ADC resolution is 16-bit on SC20xxx and 12-bit on SC13xxx. `SamplingTime` (TimeSpan) rounds up to fixed hardware steps.
- Internal channels:
  - SC20xxx: `Adc.Controller3.InternalTemperatureSensor`, `.InternalReferenceVoltage`, `.VBAT` (VBAT/4).
  - SC13xxx: Controller1, with channel 0 = VREFINT and channel 18 = VBAT/3.
- The DAC output is weak. Buffer it (op-amp) before driving a speaker or load.

## Signal control (`feature/signal-control`): `GHIElectronics.TinyCLR.Devices.Signals`

- **`DigitalSignal`** is timer-backed and runs asynchronously. Pins come from `<Board>.Timer.DigitalSignal.ControllerN.*`.
  - `Generate(uint[] data, offset, count[, multiplier])` takes at most 64K elements, in 100 ns ticks by default.
  - `Capture(count, edge, waitForEdge, timeout)` returns **nanoseconds**, up to about 17.9 s.
  - `ReadPulse(...)`, with the events `OnGenerateFinished`, `OnCaptureFinished` and `OnReadPulseFinished`.
  - An odd element count leaves the line low at the end; an even count leaves it high.
- **`PulseFeedback`** handles ultrasonic and capacitive sensing: `new PulseFeedback(trig, echo, PulseFeedbackMode.EchoDuration)`, then `Trigger()` returns a TimeSpan.
- **`SignalCapture.Read(out init, TimeSpan[] buf)`** blocks (values in **µs**). If the signal stops early, it **never returns**.
- **`SignalGenerator.Write(TimeSpan[])`** blocks, and works on any pin.

## SPI (`feature/spi`): `GHIElectronics.TinyCLR.Devices.Spi`

```csharp
var spi = SpiController.FromName(SC20260.SpiBus.Spi2);
var dev = spi.GetDevice(new SpiConnectionSettings {
    ChipSelectType = SpiChipSelectType.Gpio, ChipSelectLine = gpio.OpenPin(SC20260.GpioPin.PA6),
    Mode = SpiMode.Mode0, ClockFrequency = 4_000_000 });
dev.Write(buf);  dev.TransferFullDuplex(tx, rx);   // Write(buf, offset, length) exists too
```

- `DataBitLength` was read-only in 3.0.3.1000 (*observed*).
- The 3.0.2.3000 release notes cut the SC20xxx SPI4/5 maximum from 60 to 32 MHz. The SPI page still says 60.
- Software SPI: `SpiControllerSoftwareProvider`.

## I2C (`feature/i2c`): `GHIElectronics.TinyCLR.Devices.I2c`

```csharp
var dev = I2cController.FromName(SC20260.I2cBus.I2c1)
    .GetDevice(new I2cConnectionSettings(0x38, 400_000));   // TinyCLR: (address, busSpeed)
dev.WriteRead(new byte[] { reg }, rx);
```

- .NET IoT: `I2cDevice.Create(new I2cConnectionSettings(busId, address))`. **The argument order is reversed** compared with the TinyCLR API.
- Speeds: 100 kHz and 400 kHz.
- Slave mode (TinyCLR only): `new I2cConnectionSettings(addr, I2cMode.Slave)` with `FrameReceived`/`ErrorReceived` and 256-byte buffers by default.
- Software I2C: `I2cController.FromName(<Board>.I2cBus.Software, sda, scl[, pullups])`. External 2.2 kΩ pull-ups are better.

## UART (`feature/uart`): `GHIElectronics.TinyCLR.Devices.Uart`

```csharp
var uart = UartController.FromName(SC20260.UartPort.Uart5);
uart.SetActiveSettings(new UartSetting { BaudRate = 115200, DataBits = 8,
    Parity = UartParity.None, StopBits = UartStopBitCount.One, Handshaking = UartHandshake.None });
uart.Enable();
uart.DataReceived += (s, e) => { var n = s.BytesToRead; /* s.Read(buf, 0, n) */ };
```

- .NET IoT style: `new SerialPort(<Board>.UartPort.Uart6, 115200, Parity.None, 8, StopBits.One)`, then `Open()`.
- Extras: `EnableDePin` for RS-485 (DE is the same pin as RTS), `Invert{Tx,Rx}Polarity`, `SwapTxRxPin`, and break via `Write(buf, off, len, TimeSpan)`.
- Signals are 3.3 V logic. **RS-232 needs a MAX3232-style level shifter**; connecting directly can damage the chip.
- On the SC20260, UART5 is the serial *debug* port when MOD is low.

## USB host (`feature/usb-host`): `GHIElectronics.TinyCLR.Devices.UsbHost`

- Set up with `UsbHostController.GetDefault()`, handle `OnConnectionChangedEvent` (`e.DeviceStatus`, `e.Type`, `e.Id`, `e.InterfaceIndex`), then call `Enable()`.
- Device classes:
  - `Keyboard` (KeyDown/KeyUp), `Mouse`, `Joystick`.
  - Mass storage: `StorageController.FromName(SC20260.StorageController.UsbHostMassStorage)` + `FileSystem.Mount`, and call `Unmount` on disconnect.
  - `RawDevice` for anything else.
- **No USB hubs.** Sticks with a built-in hub won't enumerate. Mass storage must be FAT16/FAT32.

## USB client (`feature/usb-client`, `feature/usb-pc-comm`): `GHIElectronics.TinyCLR.Devices.UsbClient`

- **By default Visual Studio uses the USB client port for deploying and debugging.** To use it for your own device, switch debugging to serial (MOD pin low).
- HID devices:
  - `new Mouse(UsbClientController.GetDefault(), absolute)`, `Keyboard`, `Joystick`.
  - `MassStorage` + `AttachLogicalUnit(storage.Hdc)`. On QSPI it takes the whole 16 MB and wipes TinyFileSystem and external-deployment data.
- PC communication:
  - `new Cdc(ctl, new UsbClientSetting { Mode = UsbClientMode.Cdc, ... })` appears as a virtual COM port at about **64 KB/s**.
  - `UsbClientMode.WinUsb` needs a `Guid` and is Windows-only.
  - WebUSB works in Chrome/Edge (samples in the ghi-electronics/TinyCLR-WebUSB repo).
  - Wait for `DeviceState.Configured`, then use `Stream.Read/Write`.

## CAN (`feature/can`): `GHIElectronics.TinyCLR.Devices.Can`

```csharp
var can = CanController.FromName(SC20260.CanBus.Can1);
can.SetNominalBitTiming(new CanBitTiming(13, 2, 3, 1, false)); // prop+phase1, phase2, prescaler, SJW
can.Enable();
can.MessageReceived += (s, e) => { s.ReadMessage(out var msg); };
can.WriteMessage(new CanMessage { ArbitrationId = 0x123, Data = bytes, Length = 8 });
```

- The source clock is **48 MHz on SC20xxx and 40 MHz on SC13xxx**. The docs' timing table says "40 MHz", but its values only work for 48 MHz. Compute timings from `can.SourceClock`.
- CAN-FD (SC20xxx only): `SetDataBitTiming`, `FdCan = true`, `BitRateSwitch = true`, up to 64 bytes.
- Filters: `can.Filter.AddMaskFilter` / `AddRangeFilter` (range filters are SC20xxx only).
- The bus needs 120 Ω termination at each end.

## Modbus (`feature/modbus`) and 1-Wire (`feature/1-wire`)

- Modbus (`GHIElectronics.TinyCLR.Devices.Modbus`):
  - RTU master: `new ModbusMaster(new ModbusRtuInterface(uart, baud, 8, stop, parity))`, then `ReadHoldingRegisters(slave, start, count, timeoutMs)`. Set up the UART's DE pin for RS-485 yourself.
  - TCP slave: subclass `ModbusDevice`, then `new ModbusTcpListener(dev, 502, maxConnections: 5, idleTimeoutMs: 1000)`.
- 1-Wire (`GHIElectronics.TinyCLR.Devices.Onewire`): `new OneWireController(pin)`, `FindAllDevices()`, `TouchReset()`, `WriteByte`/`ReadByte`. The doc's DS18B20 wait loop `while (ReadByte()==0)` has no timeout; add one.
