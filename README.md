# EarTap

**Your inputs. One click.**

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE) ![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue) ![Version](https://img.shields.io/badge/version-1.1.0-blue)

A lightweight Windows system tray utility for toggling audio input monitoring without interrupting normal system audio.

## Why EarTap?

Switching your monitor between your PC and game console? If the monitor's audio output goes into your computer's line-in, you shouldn't have to dig through Windows sound settings every time. EarTap puts the **Listen to this device** switch in your notification area.

## Features

- Left-click to toggle monitoring immediately.
- Right-click for explicit on/off controls and input selection.
- Select an active recording input; EarTap remembers it.
- Optional startup with Windows.
- Optional AutoSwitch: follow Windows Win+P projection modes.
- Green icon = on, gray = off, amber = unavailable or no input selected.
- No recording, extra audio loopback stream, network communication or telemetry.

## Install

1. [Download the source ZIP](https://github.com/detok/eartap/archive/refs/heads/main.zip) and extract it.
2. Double-click `Install.cmd` to build and install EarTap.
3. Locate the headphone icon in your notification area (check the hidden-icons arrow).
4. Right-click → **Select recording input** → choose your line-in.
5. Left-click to toggle monitoring. Enable **Start with Windows** if desired.

Target: Windows 10/11 with the built-in .NET Framework 4.x C# compiler. No administrator privileges are requested. Review downloaded scripts before running them.

If you used the original MonitorSwitch prototype, exit it and run its original Uninstall.cmd before installing EarTap. Select your input again in EarTap.

## AutoSwitch (Win+P)

For a dual-monitor PC where the primary monitor is also used for a console:

1. Select your console's line-in in the EarTap tray menu.
2. Right-click the tray icon and enable **AutoSwitch (Win+P)**.
3. Press **Win+P → Second screen only**. EarTap enables Listen to this device.
4. Press **Win+P → Extend** (or Duplicate / PC screen only) to turn listening off.

EarTap reads Windows' projection topology; it does not switch the monitor's HDMI/DisplayPort input, change the Windows display layout, or change your default audio output. AutoSwitch is off by default and remembers your preference. It applies the rule after two consecutive one-second samples, including when first enabled or started. Unknown topology leaves audio unchanged. Manual changes remain in effect until the next detected projection mode change, once the initial automatic rule has settled. Use **Reapply automatic rule** to apply the current mode again or retry an error. The tray menu shows the detected projection mode.

The rule follows the Windows projection mode, not the identity of a particular physical monitor. Some drivers or temporary display configurations may report an unexpected or unavailable topology; disable AutoSwitch and use manual control if so. See [Microsoft's QueryDisplayConfig documentation](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig). This new feature requires a Windows runtime test.

## Build from source

Run `Build.cmd` from the repository root. It creates `dist\EarTap.exe`, which can run without installation. The installer copies the executable to `%LOCALAPPDATA%\EarTap` and creates a Start menu shortcut.

Exit any running instance before updating. To remove EarTap, exit it and run `Uninstall.cmd`. Exiting, selecting a different input or uninstalling leaves the existing Windows monitoring state unchanged.

## How it works

EarTap reads and writes the Windows MMDevice Core Audio property store for the selected capture endpoint. It does not mute the recording input, change the default playback device, or switch your physical monitor's HDMI source. Preferences are stored in the current user's registry.

The Listen property is undocumented. Windows or driver changes may affect compatibility. EarTap reads the property back after writing and reports errors; readback alone does not establish physical audio output.

The project owner reported a successful Windows test of the original MonitorSwitch prototype on December 6, 2026. The renamed package and other configurations have not yet been independently runtime-tested. See [manual tests](TESTING.md).

Technical background: [Windows Listen property investigation](https://stackoverflow.com/questions/57929296/).

## Contributing

Bug reports and pull requests are welcome. Include your Windows version, sound card/driver, and whether the manual Listen checkbox works. Avoid sharing private endpoint IDs or recordings.

## License

[MIT](LICENSE). Free to use, modify and distribute under the license terms.

Made for people who just want to hear their stuff.
