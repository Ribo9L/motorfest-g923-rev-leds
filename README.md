# G923 rev lights for The Crew Motorfest (SimHub plugin)

Get the **rev LEDs on your Logitech G923 (PlayStation/PC)** working in **The Crew Motorfest on PC**.

Motorfest sends no telemetry to SimHub or any other tool, and it doesn't drive the LEDs itself on PC. This plugin works around that by reading the rev gauge on screen: it measures how far the yellow fill has moved toward the red zone and lights the LEDs from that.

It's a fork of [Logitech G923 RPM LED controller](https://github.com/grzesiug/Logitech-G923-RPM-LED-controller) by Grzegorz Ginalski. All the games that plugin supports keep working exactly as before. Motorfest is added on top.

## What you need
- **Wheel:** a Logitech G923 **PlayStation/PC** version. The Xbox/PC version is not supported by this fork.
  - **Logitech G29: might work, but it's untested.** The plugin also recognizes the G29 (USB ID `046D:C24F`), just like the original plugin did. It sends the same LED command that Logitech wheels with rev LEDs have used since the G27. If you try it on a G29, please [open an issue](../../issues) and say whether it worked.
- **SimHub:** [SimHub](https://www.simhubdash.com/) on Windows.
- **Game:** The Crew Motorfest on PC, in **borderless or windowed** mode. Exclusive fullscreen can hide the game from screen capture.

## Compatibility
- ✅ Windows 11: tested
- ❓ Windows 10: should work, untested
- ❓ Linux (Wine/Proton): untested, screen capture likely won't work without manual setup
- ❌ macOS: not supported

## Install
1. **Download** `G923LedPlugin.dll` from the [Releases](../../releases) page.
2. **Close SimHub.**
3. **Copy** the DLL into your SimHub folder (usually `C:\Program Files (x86)\SimHub\`). If the original G923 LED plugin is already there, this replaces it. `HidSharp.dll` already comes with SimHub.
4. **Quit Logitech G HUB** completely (tray icon → Quit). Otherwise it fights the plugin for the LEDs.
5. **Start SimHub.** Under Settings → Plugins, make sure **G923 LED Plugin v1.3.3 + Motorfest** is enabled.
6. **Start Motorfest and drive.** You don't need to pick a game in SimHub for Motorfest.

## How it works
- **When it reads:** only while Motorfest is the active window and SimHub has no data from a supported game.
- **What it reads:** a small square of the screen around the rev gauge, about 30 times a second.
- **The LEDs:** the first one lights at 65% of the redline, and all 5 are lit from about 89%. From 95% they blink. That's the same behavior as the original plugin.
- **Same redline on every car:** the red zone always starts at the same place on the gauge (75% of the scale). The plugin uses that, so the numbers on the dial don't matter. Tested on an F1 car (0–20k) and a Porsche (0–10k).
- **When the LEDs stay off:** planes, boats, menus, the map and photo mode. None of them show the yellow-and-red rev gauge.

## Anti-cheat
The plugin **only reads pixels from the screen**, the same way recording or streaming software does. It never opens the game's process, reads its memory or changes its files.

Motorfest uses BattlEye anti-cheat, though, and neither Ubisoft nor BattlEye has said anything about tools like this. **Use it at your own risk.**

## Privacy
- The plugin only captures a **small square of the screen around the rev gauge** (about 460×460 pixels on a 1440p screen), not your whole screen, and only while Motorfest is the active window. Anything on top of the gauge at that spot, like a notification, ends up in the capture too.
- Captures **only exist in memory**. Each one is turned into a single number (how full the rev gauge is), and the next capture overwrites it.
- **Nothing leaves your PC.** The plugin has no network code at all: no internet, no telemetry, no updates. The only thing it sends anywhere is LED commands to your wheel over USB.
- **What it saves:** a few lines in SimHub's own log (`SimHub\Logs\SimHub.txt`): at startup (version and the settings in use), when the wheel connects, and when something goes wrong. No screen content goes in there. With `Debug = 1` it also:
  - writes a line every 2 seconds with the game window's size and position and the gauge reading
  - saves a snapshot of the captured square every 15 seconds to `Documents\G923LedPlugin-Motorfest\debug\`, keeping only the 10 newest

  Debug is off by default.
- It's open source, so anyone can check this in the [`src`](src) folder. The screen capture is in `src/MotorfestGauge.cs`. To be sure the DLL matches the code, build it yourself (see **Build from source**).

## Screen sizes
Motorfest draws its HUD inside a centered 16:9 frame, even on ultrawide screens, and the plugin finds the gauge the same way. It looks inside the game's own window, so a smaller window or a second monitor works too (since v1.0.1).

| Screen | Status |
|---|---|
| 3440×1440 (21:9) | Tested in-game |
| 16:9 (1920×1080, 2560×1440) | Tested offline with screenshots cropped to 16:9 |
| 16:10 and other screens narrower than 16:9 | Untested |

If the LEDs don't react, see **Settings and troubleshooting** below.

## Settings and troubleshooting
You can optionally create `Documents\G923LedPlugin-Motorfest\motorfest_gauge.ini`. Copy [`motorfest_gauge.ini`](motorfest_gauge.ini) from this repo, then restart SimHub after any change.

- **Check your settings:** when SimHub starts, `SimHub\Logs\SimHub.txt` lists the settings in use (look for `Motorfest gauge reader started`). Any line of the settings file that was ignored or corrected, like a misspelled name or a value out of range, shows up just before it as a warning.
- **See what the plugin sees:** set `Debug = 1`.
  - It writes a line to `SimHub\Logs\SimHub.txt` every 2 seconds (look for `[Motorfest]`).
  - It saves a snapshot of the captured gauge every 15 seconds to `Documents\G923LedPlugin-Motorfest\debug\`.
- **Gauge in a different place:** if the snapshots show the gauge off-center, for example on a 16:10 screen or with a changed HUD, adjust `GaugeX`, `GaugeY` and `GaugeRadius`.
- **No LEDs at all:** check that G HUB is fully closed, that the game is in borderless mode, and that the plugin is enabled in SimHub.
- **HDR:** untested. With HDR on, screen captures can come out with washed-out colors, and the plugin may not recognize the gauge. If the LEDs stay dark, try turning HDR off.
- **Something covering the gauge:** the plugin reads the screen, so an overlay or another window on top of the rev gauge blocks it.

## Build from source
No Visual Studio or .NET SDK is needed. The build uses the C# compiler that comes with Windows:

```powershell
.\build.ps1          # -> build\G923LedPlugin.dll
.\build.ps1 -Test    # also builds the offline gauge test
```

The offline test runs the gauge reader on your own screenshots:

```powershell
test\bin\GaugeTest.exe redline.png high idle.png idle plane.png none
```

## Files
- `src/G923LedPlugin.cs`: the plugin, a fork of v1.3.3 (PS/PC only).
- `src/MotorfestGauge.cs`: the screen-gauge reader.
- `src/RevLeds.cs`: the LED thresholds and steps, shared by the plugin and the test.
- `test/GaugeTest.cs`: the offline test.
- `motorfest_gauge.ini`: the default settings.

## How this was made
The Motorfest part of this project was written by **Claude Opus 5.5** (Anthropic's AI model, set to *High* effort) in Claude Code. That covers the screen-gauge reader, the rewritten plugin code, the tests, the build script and these docs. [Ribo9L](https://github.com/Ribo9L) directed it, supplied the screenshots, and tested it in-game on a real G923.

Along the way, Claude measured the gauge geometry from in-game screenshots and confirmed that Motorfest has no usable telemetry. It also confirmed that the game doesn't drive the G923 LEDs itself on PC, even though it ships Logitech's wheel SDK. The original G923 LED plugin it builds on was written by Grzegorz Ginalski.

## Credits and license
- **Original plugin:** [Logitech G923 RPM LED controller](https://github.com/grzesiug/Logitech-G923-RPM-LED-controller) by Grzegorz Ginalski, MIT License.
- **This fork:** MIT License, see [LICENSE](LICENSE).

Not affiliated with Ubisoft, Logitech or SimHub. The Crew Motorfest is a trademark of Ubisoft.
