# Changelog

## 1.0.0 (2026-12-12)
First release of the Motorfest fork, based on G923 LED Plugin v1.3.3 by Grzegorz Ginalski.

- **New:** a screen-gauge mode for The Crew Motorfest. When Motorfest is the active window and SimHub has no game data, the plugin reads the on-screen rev gauge and drives the G923 rev LEDs from it.
- **New:** settings file `Documents\G923LedPlugin-Motorfest\motorfest_gauge.ini` (optional), with gauge position, capture rate and a debug mode.
- **New:** offline test tool (`test\GaugeTest.cs`) and build script (`build.ps1`).
- **Changed:** the code uses C# 5 syntax so it builds with the C# compiler that comes with Windows.
- **Removed:** Xbox/PC wheel support. This fork works with the PlayStation/PC G923 only (USB 046D:C266 / C24F).
- **Unchanged:** the PS/PC LED commands, LED thresholds (65% start, 95% blink) and blink timing. All other games work exactly as with the original plugin.
