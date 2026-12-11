# Holiday Lights

Touch-screen control of an LPD8806 RGB LED strip (GE32RGB8806A, 160 LEDs) from the FEZ Portal.

## Wiring

| Strip | Portal                    |
|-------|---------------------------|
| CI (clock) | PI1 / SPI2 SCK       |
| DI (data)  | PI3 / SPI2 MOSI      |
| 5V    | 5 V supply (see Power)    |
| GND   | GND                       |

Connect the strip's input end (arrows on the strip point away from it). SPI runs at 2 MHz
(`LedStrip.ClockHz`).

## Power

Each LED draws up to 60 mA at full white, so 160 LEDs can need 9.6 A at 5 V. That is far more than the
Portal's 5 V pin or a USB port can supply. The program estimates the strip's current every frame and dims
the whole strip to stay under the **power limit** (1 A to start; change it on the Setup page). The status
bar shows the estimate, in yellow when the limit is dimming the lights.

For a bright strip, power it from its own 5 V supply rated above the limit, and connect that supply's
ground to the Portal's GND as well. Leave only clock, data and ground going to the Portal.

## First run

Open **Setup**: the first 10 LEDs should be red, the next 10 green and the next 10 blue, and the **last
10 white**. If the colours are in a different order, tap the order buttons until they match. Most LPD8806
strips are GRB.

## More than one strip

Join the next strip's input (CI, DI, 5V, GND) to the end of the previous one (CO, DO, 5V, GND), then set
**LEDs** on the Setup page (-32 / +32 is one metre): 320 for two 160-LED strips, up to 512. The white
test LEDs should then sit at the very end of the last strip; if they show up earlier, the count is too
small, and if they don't light at all, the data isn't getting through the joint (or the count is too big).

A strip's thin copper can't carry much current along 10 m: feed 5 V and GND into the joint between the
strips as well (from the same supply), or the far end goes dim and orange at high brightness.

## Using it

- Effects: Solid, Rainbow, Chase, Twinkle, Breathe, Comet and Classic (old-style bulb colours).
- **Holidays** (the last effect button) opens a page of holidays; tap one for its light themes. The
  Holidays button, the holiday and the theme that is on show in yellow. Each holiday page has its own
  Brightness and Speed sliders; the arrow at the top left goes back.

  | Holiday | Themes (`effect=` name in lights.txt) |
  |---------|---------------------------------------|
  | New Year's | Fireworks (`newyear-fireworks`), Champagne (`newyear-champagne`), Gold & silver (`newyear-goldsilver`), Midnight (`newyear-midnight`) |
  | Valentine's Day | Heartbeat (`valentines-heartbeat`), Sweethearts (`valentines-sweethearts`), Love sparkle (`valentines-sparkle`), Pink & red (`valentines-pinkred`) |
  | St. Patrick's Day | Shamrock (`stpatricks-shamrock`), Pot of gold (`stpatricks-potofgold`), Irish flag (`stpatricks-flag`), Clover drift (`stpatricks-drift`) |
  | Easter | Pastels (`easter-pastels`), Easter eggs (`easter-eggs`), Spring sparkle (`easter-sparkle`) |
  | Fourth of July | Fireworks (`july4-fireworks`), Flag (`july4-flag`), Sparklers (`july4-sparklers`), Parade (`july4-parade`) |
  | Halloween | Pumpkin (`halloween-pumpkin`), Spooky (`halloween-spooky`), Lightning (`halloween-lightning`), Candy corn (`halloween-candycorn`) |
  | Thanksgiving | Autumn leaves (`thanksgiving-leaves`), Harvest (`thanksgiving-harvest`), Candlelight (`thanksgiving-candles`) |
  | Hanukkah | Blue & white (`hanukkah-bluewhite`), Candles (`hanukkah-candles`), Starlight (`hanukkah-starlight`), Festival (`hanukkah-festival`) |
  | Christmas | Candy cane (`christmas-candycane`), Red & green (`christmas-redgreen`), Snowfall (`christmas-snowfall`), Christmas tree (`christmas-tree`) |

  Themes are listed in `Lights\Holidays.cs`: each is a pattern (stripes, bulbs, sparkle, fade, drift,
  fireworks, heartbeat, flicker, lightning or wave) with its own colours, so a new one is one line there.
  An old lights.txt with `effect=candycane` opens as Christmas / Candy cane.
- The colour bar (tap or drag) and the Warm / White swatches set the colour for Solid, Chase, Twinkle,
  Breathe and Comet. Picking a colour while another effect or a holiday theme runs switches to Solid.
- Brightness and Speed sliders follow your finger. ON / OFF is at the top right.
- Settings are saved to `HolidayLights\lights.txt` on the SD card a couple of seconds after a change, and
  come back at power-up. The file can be edited on a PC (`count=` changes the number of LEDs).

## Wi-Fi and the clock

The time is at the top right of every page, next to a Wi-Fi icon (like PortalDesktop). The Portal joins
Wi-Fi with its built-in ATWINC1510 module (SPI3, separate from the strip's SPI2), sets its clock from an
internet time server (`pool.ntp.org`, every 6 hours) and finds the time zone, with daylight saving time,
from its internet address (ip-api.com). The battery-backed RTC keeps the time between power-ups, so the
clock is right before Wi-Fi is up. Until the clock has been set once, it shows `--:--`.

- **Tap the time** to open the Timers page (below).
- **Tap the Wi-Fi icon** to open the Wi-Fi page: tap a network to join it (a keyboard comes up
  for its password), **Scan** looks again, **Forget** (tap twice) removes a saved network, and
  **Other network...** joins a hidden one. The switches at the bottom are auto-join (join whichever saved
  network is in range) and the **24-hour clock**; the time zone in use is shown next to them.
- Networks that worked are saved in `HolidayLights\wifi.txt` (most recent first, same format as
  PortalDesktop's `Portal\wifi.txt`). The first time, if the card has no `HolidayLights\wifi.txt` but
  has PortalDesktop's, its networks are copied, so a card set up for PortalDesktop joins straight away.
  You can also type `ssid=` and `password=` into `wifi.txt` on a PC.
- In `lights.txt`: `clock=12` or `24`, and `utcoffset=auto` or a fixed offset in hours such as
  `utcoffset=-5` or `utcoffset=5:30`. The last time zone looked up is kept in `HolidayLights\timezone.txt`.
- The lights don't need Wi-Fi: without it they work as before, and the clock runs from the RTC.

## More strips on FEZ Duinos

Any number of FEZ Duinos running [FEZDuinoHolidayLights](../FEZDuinoHolidayLights/README.md) can each
drive their own LPD8806 strip with the same lights as the Portal. The Portal and the Duinos all join your
home Wi-Fi; the Portal broadcasts the lights there, so every Duino gets the same packet at the same moment.
Everything you pick (effects, holiday themes, brightness, speed, ON / OFF, timers, the Setup page's test
pattern, LED count, colour order and power limit) shows on every strip, with their animations in step.

**Setting up a Duino** (once per Duino):

1. Join your home Wi-Fi on the Portal first.
2. A new Duino makes its own hotspot, **HolidayLights-** and 4 letters or digits (its id). On the Wi-Fi
   page it shows up with **Set up**. Tap it: no password to type.
3. The Portal joins the Duino's hotspot, gives it your home network's name and password, and goes back
   to your home Wi-Fi (about a minute in all; the page shows how it went). The Duino keeps the home
   network in its flash and joins it from then on, also after a power cut.

Once Duinos answer, the Wi-Fi icon turns green and the Wi-Fi page says `FEZ Duino linked` or
`3 FEZ Duinos linked`, with their strips' estimated current.

- If the Duino can't join the home network (a new password, or it's out of range), it brings its hotspot
  back after about 2 minutes. Set it up again the same way.
- With no home network saved, tapping a Duino's hotspot just stays on it: that one Duino is linked
  directly, as with the first version. The hotspot has no internet, so the clock runs from the RTC then.
- Some routers block broadcasts between devices (guest networks, "client isolation" or "AP isolation").
  If the Duinos join but never link, check that setting.
- Without a Duino, the link costs one small packet a second while Wi-Fi is up (`Device\DuinoLink.cs`).

## Timers

Tap the time at the top of any page to open the Timers page. There are 8 timers, two to a page (the
**<** and **>** arrows turn the pages); the status bar says what they do next. For each timer:

- Tick its box to use it.
- Set its **Lights on** and **Lights off** times: under each time, the buttons left of the `:` change the
  hour and the ones right of it the minutes, + on top and - underneath. An off time can be after midnight
  (the period belongs to the day it starts on).
- **Days** (`every day` at the right of its box) opens a calendar page: tick days of the week (**All**
  ticks or clears them all) and/or tap dates on the month calendar (**<** / **>** change the month).
  Dates come back every year, so 24 December works again next Christmas Eve. The timer runs on its
  ticked days and on its picked dates. Picked dates are yellow, days it runs anyway (by day of the week)
  blue, and today is outlined.
- **Lights**: **No change** (the default) just turns the lights on with whatever is picked at that moment.
  **Pick lights** (or a tap anywhere else on the lights card) opens the main page to choose the timer's
  own lights: an effect and colour, or a holiday theme (Holidays), with brightness and speed, shown live
  on the strip. The status bar says which timer it is for; **Done** (in the status bar, also on the
  Holidays and theme pages) keeps them for the timer, and the back arrow on the main page (or tapping the
  time) cancels. Either way the lights then go back to how they were, and the timers wait while you pick.
  When a timer with its own lights ends, the lights go back to what was picked before, unless they were
  changed by hand in the meantime.

How they work together:

- The timers only change things at their on and off times. In between, ON / OFF and the lights work by
  hand as usual.
- When periods overlap, the lights stay on until all of them have ended. A timer with its own lights
  beats one without (a Christmas Day timer with Candy cane keeps Candy cane even if an every-day timer
  starts during it); otherwise the period that started last decides.
- At power-up (or when the clock jumps, e.g. to a new time zone) the lights are set to what the timers
  say for that moment, so a power cut over an on or off time doesn't miss it.
- They need the clock: until the time is known (`--:--`), the timers wait.
- In `lights.txt`, one line per timer, `timer=` and `timer2=` up to `timer8=`, for example
  `timer3=yes 17:00-23:00 days=none dates=12-25 lights=christmas-candycane,0,60,50`: yes or no, the
  times (24-hour), `days=all`, `none` or e.g. `mon,tue,wed`, optional `dates=` (month-day), and
  `lights=nochange` or effect,colour,brightness,speed. A lights.txt from before (with `timeron=` lines)
  is still read, and saved in the new form.

## Preview on the PC

`powershell -NoProfile -ExecutionPolicy Bypass -File FEZPortalHolidayLights\Preview\preview.ps1`

Renders every page (the Wi-Fi page and its keyboard, the Timers page and the calendar too) to `Preview\bin\*.png` and
checks the bytes sent to the strip, the power limit, settings saving, the clock, the timer and the Wi-Fi
page's taps.
