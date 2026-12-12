# Changelog

## 1.0.1 (2026-12-12)
Bug fixes from a code review. Made with Claude Fable 5.2 (review and fixes) and Claude Opus 5.5.

- **Fixed:** the gauge is now found inside the game's own window instead of assuming fullscreen on the main monitor. Windowed mode and second monitors work, including monitors placed left of or above the main one.
- **Fixed:** when the gauge can't be captured (window minimized, gauge off-screen, capture failed), the LEDs go dark instead of showing the last reading.
- **Fixed:** LED commands are only sent when the LEDs change, plus a refresh once a second. Before, an "off" command went to the wheel about 60 times a second while no game was running.
- **Fixed:** an unplugged wheel is reconnected cleanly. The old connection is released, and "no wheel found" is logged once instead of every 3 seconds.
- **Fixed:** wheel connections that refused the LED command are now closed instead of left open.
- **Fixed:** shutting SimHub down while a reconnect was in progress could leave the wheel connection open.
- **Fixed:** timing uses a steady clock, so changing the Windows clock no longer upsets the readings.
- **Fixed:** in the settings file, a decimal comma (`0,25`) and comments after a value now work, and impossible values fall back to the defaults instead of breaking the reader.
- **Changed:** debug mode is off by default.
- **Tests:** checks for the capture area (windowed, multi-monitor, off-screen), the settings file and the LED steps, plus a mode that replays the plugin's own debug captures.

## 1.0.0 (2026-12-12)
First release of the Motorfest fork, based on G923 LED Plugin v1.3.3 by Grzegorz Ginalski.

- **New:** a screen-gauge mode for The Crew Motorfest. When Motorfest is the active window and SimHub has no game data, the plugin reads the on-screen rev gauge and drives the G923 rev LEDs from it.
- **New:** settings file `Documents\G923LedPlugin-Motorfest\motorfest_gauge.ini` (optional), with gauge position, capture rate and a debug mode.
- **New:** offline test tool (`test\GaugeTest.cs`) and build script (`build.ps1`).
- **Changed:** the code uses C# 5 syntax so it builds with the C# compiler that comes with Windows.
- **Removed:** Xbox/PC wheel support. This fork works with the PlayStation/PC G923 only (USB 046D:C266 / C24F).
- **Unchanged:** the PS/PC LED commands, LED thresholds (65% start, 95% blink) and blink timing. All other games work exactly as with the original plugin.
