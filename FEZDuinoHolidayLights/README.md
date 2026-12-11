# Holiday Lights on a FEZ Duino

More LPD8806 LED strips that show the same lights as the FEZ Portal running
[FEZPortalHolidayLights](../FEZPortalHolidayLights/README.md). The Portal and any number of FEZ Duinos join
your home Wi-Fi; the Portal broadcasts its lights there and every Duino follows: effect, colour, holiday
theme, brightness, speed, ON / OFF, the timers and the Setup page's test pattern. Their animations are kept
in step, so a chase or rainbow moves along all the strips together.

A Duino learns your home network from the Portal, so nothing is typed into it and no password is in the
code. Every Duino runs the same build.

The light code is the Portal app's own: this project links `FEZPortalHolidayLights\Lights\*.cs` (and
`App\Net.cs`) instead of copying them, so a new effect or holiday theme added there turns up here as well.
Redeploy **all** boards after changing that code: the Portal sends effects by number.

## Wiring

| Strip | FEZ Duino |
|-------|-----------|
| CI (clock) | D13 / PA5 (SPI6 SCK) |
| DI (data)  | D11 / PA7 (SPI6 MOSI) |
| 5V    | 5 V supply (see Power) |
| GND   | GND |

Wi-Fi uses SPI3 on the Duino, so the strip has SPI6 to itself. As on the Portal, connect the strip's input
end (the arrows on the strip point away from it).

## Power

The same rules as on the Portal: 160 LEDs can draw 9.6 A at full white, far more than the Duino's 5 V pin
or USB can give. The Duino uses the Portal's **power limit** (Setup page) and dims its strip to stay under
it. For a bright strip, use a separate 5 V supply and join its ground to the Duino's GND.

The Duino also takes the Portal's **LED count** and **colour order**, so all the strips should be the same
kind and length (or set the count to the longest one).

## Setting up a Duino

1. Join your home Wi-Fi on the Portal (once).
2. Deploy this project to the FEZ Duino. With no home network known, it makes its own hotspot,
   **HolidayLights-** and its 4-character id (also printed in the Output window: `FEZ Duino 0F3C`).
   Its user LED (PE11) gives **two quick flashes every 2 seconds** while it waits.
3. On the Portal, tap the Wi-Fi icon. The Duino's hotspot is in the list with **Set up**: tap it.
4. The Portal joins the hotspot, hands over the home network's name and password and goes back to the
   home network. The Duino saves them and joins (its LED **blinks fast** while joining).
5. Within about 30 seconds the Duino's LED stays **on**, the Portal's Wi-Fi icon turns **green**, and the
   Wi-Fi page counts it: `FEZ Duino linked` or `3 FEZ Duinos linked`, with the strips' estimated current.

Repeat for each Duino. After that they join the home network by themselves at every power-up.

| Duino LED | Meaning |
|-----------|---------|
| On | The Portal's lights are arriving |
| Slow blink (1 s on, 1 s off) | On the home network, waiting for the Portal |
| Fast blink | Joining the home network |
| Two quick flashes every 2 s | Its hotspot is up, waiting to be set up |

## How it decides

- **At power-up** with a home network saved, it tries to join it 4 times (about 2 minutes, so a router
  restarting after a power cut has time to come back). If that fails it brings up its hotspot.
- **On the home network**, if the network is gone for 5 seconds it starts joining again, the same way.
- **On its hotspot** with a home network saved, if no Portal has talked to it for 5 minutes it tries the
  home network again. So after a router outage everything comes back by itself.
- **A new password** on your Wi-Fi: the Duinos can't join, bring their hotspots back, and you set each
  one up again from the Portal (step 3). The newest network handed over replaces the old one.
- **The hand-over is only taken on the hotspot**, never from the home network, so nobody else on it can
  point a Duino somewhere else. The hotspot uses WPA2 with the password in `LightLink.HotspotPassword`
  (**happyholidays**), which the Portal knows.

## Good to know

- **Where the network is kept:** the chip's configuration flash (SecureStorage's Configuration region,
  `WifiStore.cs`). It survives power-offs and redeploys; an **Erase All** in TinyCLR Config wipes it, and
  then the Duino needs setting up again. Each hand-over adds a small record, and the region is erased only
  when it fills up (after about 1000).
- **No home network on the Portal:** tapping a Duino's hotspot then just stays on it, linked to that one
  Duino (the first version's way). The hotspot has no internet, so the Portal's clock runs from its RTC.
- **Wi-Fi drops:** a Duino keeps showing the last lights it was sent, and catches up within a second of
  the Portal coming back.
- **After a power-up** a Duino runs Rainbow at 40% until the Portal links (it doesn't keep the lights).
- **Broadcasts:** some routers block them between devices (guest networks, "client isolation" or "AP
  isolation"). If a Duino's LED does the slow blink (joined) but never stays on, check that setting.
- The link is plain UDP on port 47811 (the Portal uses 47812 for the hand-over), one line of text per
  packet; see `Lights\LightLink.cs` in the Portal project. The Portal sends when something changes and
  once a second anyway; each Duino answers each packet with its id.
- The hotspot's channel is `DuinoWifi.Channel`; its name prefix and password are in `LightLink`.

## Not yet tried on hardware

This project builds against the 3.0.3.1000 packages (including `GHIElectronics.TinyCLR.Devices.SecureStorage`)
and its link code passes the Portal's PC preview checks, but it hasn't run on a FEZ Duino yet. Things to
check first:

- **The hotspot comes up** (`Hotspot: "HolidayLights-...." at 192.168.4.1` in the Output window) and the
  Portal can join it. If it can't, try `WiFiSecurityMode.Open` (and no password) in `DuinoWifi.cs` to tell
  a security problem from anything else.
- **The hand-over:** `Wi-Fi: the Portal gave <name>` on the Duino, then `Wi-Fi: joining <name>` and an
  address. This switches the Wi-Fi module from hotspot to station without a reset, which is the least
  tried part.
- **The saved network survives a power-off** (`Wi-Fi store: 1 record(s) ..., home network <name>`).
- **Broadcasts arrive:** `Portal linked` on the Duino once it is on the home network.
- **The colours and length** match the Portal's strip with the Setup page's test pattern on.
