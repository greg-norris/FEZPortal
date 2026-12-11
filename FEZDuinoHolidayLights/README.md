# Holiday Lights on a FEZ Duino

A second LPD8806 LED strip that shows the same lights as the FEZ Portal running
[FEZPortalHolidayLights](../FEZPortalHolidayLights/README.md). The FEZ Duino makes its own Wi-Fi hotspot,
the Portal joins it, and every change on the Portal's screen (effect, colour, holiday theme, brightness,
speed, ON / OFF, the timers, the Setup page's test pattern) shows on both strips. Their animations are kept
in step, so a chase or rainbow moves along both strips together.

The light code is the Portal app's own: this project links `FEZPortalHolidayLights\Lights\*.cs` (and
`App\Net.cs`) instead of copying them, so a new effect or holiday theme added there turns up here as well.
Redeploy **both** boards after changing that code: the Portal sends effects by number.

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

The Duino also takes the Portal's **LED count** and **colour order**, so both strips should be the same
kind and length (or set the count to the longer one).

## Linking the Portal

1. Deploy this project to the FEZ Duino. Its user LED (PE11) **blinks** while it waits for the Portal.
2. On the Portal, tap the Wi-Fi icon, pick **HolidayLights** and type the password **happyholidays**.
3. Within a second or two the Duino's LED stays **on**, the Portal's Wi-Fi icon turns **green**, and the
   Wi-Fi page says `FEZ Duino linked`, with the Duino strip's estimated current.

The hotspot name, password and channel are at the top of `Hotspot.cs`. If you change them, join the new
name on the Portal.

## Good to know

- **No internet on the hotspot.** The Portal's clock keeps running from its battery-backed RTC, so the
  timers keep working, but it can't set the time from the internet while it is on the Duino's hotspot.
  Set the clock first (join your home Wi-Fi once), then join HolidayLights.
- **Wi-Fi drops:** the Duino keeps showing the last lights it was sent. When the Portal rejoins, the Duino
  catches up within a second.
- **After a power-up** the Duino runs Rainbow at 40% until the Portal links (it has no settings file of
  its own).
- **One Portal:** the Duino's hotspot hands out one address (192.168.4.2), so only one station can join.
- The link is plain UDP on port 47811, one line of text per packet (see `Lights\LightLink.cs` in the
  Portal project). The Portal sends when something changes and once a second anyway; the Duino answers
  each packet.

## Not yet tried on hardware

This project builds against the 3.0.3.1000 packages and its link code passes the Portal's PC preview
checks, but it hasn't run on a FEZ Duino yet. Things to check first:

- **The hotspot comes up** (`Hotspot: "HolidayLights" at 192.168.4.1` in the Output window) and the
  Portal can join with WPA2. If it can't, try `WiFiSecurityMode.Open` in `Hotspot.cs` (and no password)
  to tell a security problem from anything else.
- **The Portal gets 192.168.4.2** (`Hotspot: 192.168.4.2 joined` on the Duino).
- **The colours and length** match the Portal's strip with the Setup page's test pattern on.
