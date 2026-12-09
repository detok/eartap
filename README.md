# EarTap

**Your inputs. One click.**

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE) ![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue) ![Version](https://img.shields.io/badge/version-1.3-blue)

A lightweight Windows system tray utility for toggling audio input monitoring without interrupting normal system audio.

## Why EarTap?

Switching your monitor between your PC and game console? If the monitor's audio output goes into your computer's line-in, you shouldn't have to dig through Windows sound settings every time. EarTap puts the **Listen to this device** switch in your notification area.

## Features

- Left-click for a compact input-volume flyout with a live 0–100% slider and monitoring toggle.
- Middle-click to toggle monitoring immediately.
- Right-click for explicit on/off controls and input selection.
- Select an active recording input; EarTap remembers it.
- Optional startup with Windows.
- Optional AutoSwitch: follow Windows Win+P projection modes.
- Green icon = on, gray = off, amber = unavailable or no input selected.
- No recording, extra audio loopback stream or telemetry. Update checks contact GitHub only.

## Install

1. [Download the source ZIP](https://github.com/detok/eartap/archive/refs/heads/main.zip) and extract it.
2. Double-click `Install.cmd` to build and install EarTap.
3. Locate the headphone icon in your notification area (check the hidden-icons arrow).
4. Right-click → **Select recording input** → choose your line-in.
5. Left-click to adjust the selected input volume or toggle monitoring in the flyout. Middle-click for the original quick toggle. Enable **Start with Windows** if desired.

Target: Windows 10/11 with the built-in .NET Framework 4.x C# compiler. No administrator privileges are requested. Review downloaded scripts before running them.

If you used the original MonitorSwitch prototype, exit it and run its original Uninstall.cmd before installing EarTap. Select your input again in EarTap.

## Input volume

Left-click the EarTap icon (or choose **Input volume...** in the right-click menu) to open a compact flyout near the tray. It reads the selected recording endpoint's current Windows level and adjusts it live as you drag the slider. The percentage reflects the value Windows reports, including any rounding imposed by the driver. Click elsewhere or press Escape to close. The monitoring button and middle-click retain manual control.

This changes the actual recording-device level, not the PC speaker volume, not a separate software mixer, and not the hardware microphone boost. Other applications using that input may also be affected. Volume changes never automatically turn monitoring on or off and AutoSwitch never changes the volume. The level is managed by Windows rather than stored separately by EarTap.

The volume feature uses [IAudioEndpointVolume](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolume), a documented Windows Core Audio interface. Unsupported or disconnected devices show an unavailable status. Windows runtime verification of the new flyout is pending.

## AutoSwitch (Win+P)

For a dual-monitor PC where the primary monitor is also used for a console:

1. Select your console's line-in in the EarTap tray menu.
2. Right-click the tray icon and enable **AutoSwitch (Win+P)**.
3. Press **Win+P → Second screen only**. EarTap enables Listen to this device.
4. Press **Win+P → Extend** (or Duplicate / PC screen only) to turn listening off.

EarTap reads Windows' projection topology; it does not switch the monitor's HDMI/DisplayPort input, change the Windows display layout, or change your default audio output. AutoSwitch is off by default and remembers your preference. It applies the rule after two consecutive one-second samples, including when first enabled or started. Unknown topology leaves audio unchanged. Manual changes remain in effect until the next detected projection mode change, once the initial automatic rule has settled. Use **Reapply automatic rule** to apply the current mode again or retry an error. The tray menu shows the detected projection mode.

The rule follows the Windows projection mode, not the identity of a particular physical monitor. Some drivers or temporary display configurations may report an unexpected or unavailable topology; disable AutoSwitch and use manual control if so. See [Microsoft's QueryDisplayConfig documentation](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig). The project owner reported AutoSwitch worked on their dual-monitor setup on December 6, 2026; other configurations may behave differently.

## Automatic updates

Install 1.3 or later once using the source installer. Right-click **Updates → Check for updates** to manually check, or enable **Automatically install updates**. When enabled, EarTap checks GitHub on startup (after 15 seconds) and every six hours; it downloads the latest stable published release and waits until input monitoring is off and the tray menu and volume flyout are closed before restarting. The setting is off by default. Manual installation is possible while monitoring is on. Windows and EarTap preferences stay in place; AutoSwitch reevaluates the projection mode on restart.

The updater only replaces the per-user installed copy, not portable builds. It checks the release version, SHA-256 checksum and assembly identity, stages the executable, then replaces it after the old process exits. It attempts to restore the previous executable if the updated process fails to remain running for four seconds. This is not a guarantee against all failures. The release and checksum are unsigned, so users must trust the official GitHub repository and its maintainers. A failed check leaves the current version running.

### Publishing

The Windows release workflow builds and runs logic tests on pushes to main, and publishes successful builds as stable GitHub releases with a monotonically increasing build number (1.3.<workflow run number>). The locally built source installer is version 1.3.0. Future feature-series changes must update the build version and workflow prefix together. Workflow reruns do not overwrite existing releases. GitHub Actions must be enabled and permitted to create releases.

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
