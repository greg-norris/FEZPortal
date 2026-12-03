# TinyCLR 3.x networking and security reference

This is summarised from the official docs (https://www.ghielectronics.com/docs/tinyclr/feature/<name>), read in December 2026 for v3.0.4.1000. Items marked *observed* come from hands-on use on 3.0.3.1000.

## Network controllers (`feature/networking-core`)

Packages:
- `GHIElectronics.TinyCLR.Devices.Network`: `NetworkController` and settings.
- `GHIElectronics.TinyCLR.Networking`: sockets, DNS, mDNS. Use the standard `System.Net.Sockets.Socket`.

Every interface follows the same order:

```csharp
var nc = NetworkController.FromName(SC20260.NetworkController.EthernetEmac); // or ATWinc15x0, Enc28j60, Ppp
nc.SetInterfaceSettings(new EthernetNetworkInterfaceSettings {    // or WiFi… / Ppp…
    MacAddress = mac, DhcpEnable = true, DynamicDnsEnable = true });
nc.SetCommunicationInterfaceSettings(new BuiltInNetworkCommunicationInterfaceSettings()); // or Spi… / Uart…
nc.SetAsDefaultController();
nc.NetworkAddressChanged += (s, e) => {
    var a = s.GetIPProperties().Address.GetAddressBytes(); ready = a[0] != 0; };
nc.Enable();
// wait for `ready` (DHCP can take seconds; on failure it falls back to AutoIP 169.254.x.x)
```

- **Set the MAC before `Enable()`.** Every shipped device needs a unique MAC; the doc's `00:04:00:00:00:00` is only a placeholder. The WINC1500 has a factory MAC.
- Static IP: set `DhcpEnable = false` plus `Address`, `SubnetMask`, `GatewayAddress` and `DnsAddresses`. PPP doesn't support static IP. One doc page spells it `DhcpEnabled`; the Ethernet samples use `DhcpEnable`.
- DNS: `Dns.GetHostEntry(name)`, using the first non-null `AddressList` entry.
- mDNS: `MulticastDnsEnable = true`, then `MulticastDns.Start("name", TimeSpan.FromHours(1))` answers to `name.local`.
- Several interfaces can be up at once. `SetAsDefaultController()` picks which one routes outgoing traffic.

## Ethernet (`feature/ethernet`)

- **Built-in EMAC** (SC20xxx with an external PHY):
  - Reset the PHY first: drive PG3 low for 100 ms, then high for 100 ms (SCM20260E/D; PD8 on SCM20100E).
  - Controller `SC20260.NetworkController.EthernetEmac` with `BuiltInNetworkCommunicationInterfaceSettings`.
- **ENC28J60** (10BASE-T over SPI): `SC20260.NetworkController.Enc28j60` with `SpiNetworkCommunicationInterfaceSettings` (Mode0, 4 MHz).
- **W5500** (`GHIElectronics.TinyCLR.Drivers.WIZnet.W5500` + `Drivers.BasicNet` + `Drivers.BasicNet.Sockets`), typically on the SC13048 (no EMAC):
  - `new W5500Controller(spi, cs, reset, irq)` with `NetworkInterfaceSettings`.
  - **It has its own `Dns` and `Socket` classes, not `System.Net.Sockets`.**

## Wi-Fi (`feature/wifi`): ATWINC15x0

- Packages: `Devices.Network`, plus `Drivers.Microchip.Winc15x0` for `Winc15x0Interface.Scan()`, `GetRssi()` and `FirmwareUpdate()`.
- Call `SetCommunicationInterfaceSettings(new SpiNetworkCommunicationInterfaceSettings{...})` **before** any `Winc15x0Interface` method. Interface settings: `WiFiNetworkInterfaceSettings { Ssid, Password, DhcpEnable, DynamicDnsEnable }`.
- WPA/WPA2 work in both client and AP mode. The tested module firmware is ATWINC1500-MR210PB.
- *Observed:* throughput depends on the SPI `ClockFrequency`. It was about 30 KB/s at 4 MHz, 80 KB/s at 12 MHz and 100 KB/s at 24 MHz.

## PPP and cellular (`feature/ppp`, `feature/cellular`)

1. Reset the modem.
2. Open a UART at 115200 8N1 with no handshaking.
3. Send `AT` until you get `OK`, then `AT+CGDCONT=1,"IP","<APN>"` and `ATDT*99***1#`.
4. Open `NetworkController.FromName(SC20260.NetworkController.Ppp)` with `PppNetworkInterfaceSettings { AuthenticationType = PppAuthenticationType.Pap, Username, Password }` and `UartNetworkCommunicationInterfaceSettings { ApiName = SC20260.UartPort.Uart8, BaudRate = 115200, ... }`.
5. Call `Enable()`.

To send AT commands while connected:
- Call `nc.Suspend()`, then send `+++` with **no CR/LF and one second of silence before and after**. The doc's helper wrongly appends `\r`.
- Send `ATO` to go back online, `Dispose()` the UART, then `nc.Resume()`.

Tested modems: LTE IoT 2 click, SIM900 and NimbeLink Skywire.

## HTTP, MQTT and cloud services

- **HTTP** (`GHIElectronics.TinyCLR.Networking.Http`): `HttpWebRequest` (set `KeepAlive = false` and a `ReadWriteTimeout`) and `HttpListener("http", 80)` for servers.
- **MQTT client** (`GHIElectronics.TinyCLR.Networking.Mqtt`; there is no broker):
  ```csharp
  var mqtt = new Mqtt(new MqttClientSetting { BrokerName = host, BrokerPort = 8883,
      CaCertificate = ca, ClientCertificate = null, SslProtocol = SslProtocols.Tls12 });
  mqtt.Connect(new MqttConnectionSetting { ClientId = id, UserName = u, Password = p });
  mqtt.PublishReceivedChanged += (s, e) => { /* topic, payload */ };
  mqtt.Subscribe(new[] { "topic/#" }, new[] { QoSLevel.AtLeastOnce }, 1);
  mqtt.Publish("topic", bytes, QoSLevel.MostOnce, false, 2);
  ```
- **Azure IoT Hub** (`feature/azure`): MQTT plus `GHIElectronics.TinyCLR.Drivers.Azure.SAS`.
  - Username `{hub}.azure-devices.net/{deviceId}/?api-version=2021-04-12`; password from `new SharedAccessSignatureBuilder{Key, Target = "{hub}.azure-devices.net/devices/{id}", TimeToLive}.ToSignature()`.
  - Root CA: DigiCert Global Root G2.
  - **The device clock must be within about 5 minutes of UTC.** Set it from SNTP or the RTC first; the doc's `SystemTime.SetTime(DateTime.UtcNow)` doesn't fix a wrong clock.
- **AWS IoT** (`feature/aws`): MQTT with an X.509 client certificate.
  - Set `clientCert.PrivateKey = keyBytes`, with `UserName`/`Password` null.
  - Use the `-ats` endpoint and Amazon Root CA 1. The clock must be within a few hours of UTC.
  - Don't ship a `"Resource": ["*"]` policy.
- **IFTTT** (`feature/ifttt`): an HTTPS GET to `https://maker.ifttt.com/trigger/{event}/with/key/{key}`, with up to three values.
- **EtherNet/IP** (`feature/ethernet-ip`): `GHIElectronics.TinyCLR.EthernetIP.Scanner` (`ScannerController`) and `.Adapter` (`AdapterController`). Enable Ethernet first.

## TLS (`feature/tls`, `feature/tls-client`, `feature/tls-server`)

- **TLS 1.2 only.** The handshake runs inside the SITCore's internal memory, and entropy comes from the hardware TRNG. Certificates can be PEM or DER, embedded as binary resources.
- Client: `req.HttpsAuthentCerts = new[] { new X509Certificate(Resources.GetBytes(Resources.BinaryResources.RootCa)) };`. Since 3.0.0.3000 HTTPS can also run with no CA certificate.
- *Observed:* only `HttpsAuthentCerts[0]` reaches TLS. When different hosts use different roots, try one root per request and remember which works for each host.
- *Observed:* each TLS session needs a contiguous ~16 KB managed block. An allocation failure followed by `InvalidOperationException` in `AuthenticateAsClient` means low or fragmented memory, not a certificate problem.
- Server: `new SslStream(socket).AuthenticateAsServer(new X509Certificate(certBytes) { PrivateKey = keyBytes }, SslProtocols.Tls12)`. On `InvalidOperationException`, close the socket and accept the next connection. Make the certificates with OpenSSL (own CA plus a server certificate with SANs), and install the CA on client PCs.

## Cryptography and hashing (`feature/cryptography`, `feature/hashing`, `feature/password`)

- `GHIElectronics.TinyCLR.Cryptography` / `System.Security.Cryptography` provides:
  - RSA (`RSACryptoServiceProvider`) and AES (`AesCryptoServiceProvider`); AES-GCM since 3.0.3.1000.
  - `MD5`, `SHA1`, `HMACSHA1` and `HMACSHA256`. Plain SHA-256 isn't listed.
  - `Crc16`, which can be computed in chunks by passing the previous hash.
  - `Xtea` (128-bit key, data a multiple of 8 bytes). The docs call it legacy; prefer AES.
- One-time passwords: `GHIElectronics.TinyCLR.Drivers.OneTimePassword`. `new OneTimePassword(base32)`, then `Generate(DateTime.UtcNow, TimeSpan.FromSeconds(30))` for TOTP or `Generate(counter)` for HOTP. TOTP needs a correct UTC clock.

## Secure storage, IP protection and secure boot

**Several of these are permanent. Ask the user before running any of them.**

- **Secure Storage** (`GHIElectronics.TinyCLR.Devices.SecureStorage`): `new SecureStorageController(SecureStorage.Configuration | SecureStorage.Otp)`, with 32-byte blocks and `Read`/`Write`/`IsBlank`/`Erase`.
  - Configuration region: 128 KB on SC20xxx, 8 KB on SC13048. `Erase()` clears the whole region, and Erase All wipes it.
  - **OTP region (64 KB / 2 KB): writes are permanent and survive Erase All.** On SC13048 every write uses up a block, even all-0xFF data. Test on the configuration region first.
- **IP Protection** (`feature/ip-protection`):
  - **`DeviceInformation.SetDebugInterface(DebugInterface.Disable)` locks out Visual Studio.** It also disables the APP and MOD pins. Only a full **Erase All** undoes it, and that wipes the app. Plan for In-Field Update before doing it.
  - `[assembly: AssemblyConfiguration("secure")]` keeps an assembly out of external flash.
  - Keep keys out of SDRAM and the extended heap, because external memory can be probed.
- **Secure Boot** (`feature/secure-boot`) is a chain: boot ROM → GHI-signed bootloader → GHI-signed firmware. There's nothing for the app to configure.
