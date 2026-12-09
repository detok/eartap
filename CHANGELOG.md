# Changelog

## 1.3.0 — 2026-12-09

- Optional automatic GitHub release checks and installation; manual update check in tray menu.
- SHA-256 and assembly version validation, staged replacement and attempted rollback on early restart failure.
- Automatic installation waits for monitoring to be off.
- Windows runtime and first publication verification pending.

## 1.2.0 — 2026-12-09

- Left-click opens a compact selected-input volume flyout with a live slider and monitoring button.
- Middle-click preserves quick monitoring toggle; right-click adds Input volume.
- Reads and writes the selected capture endpoint via documented Core Audio endpoint volume APIs, without changing playback volume or capture mute.
- AutoSwitch and stored input preferences preserved; volume is independent of projection changes.
- Flyout closes on focus loss or Escape; unsupported endpoints show an unavailable state.
- Windows runtime verification of the new controls is pending.

## 1.1.0 — 2026-12-06

- Opt-in Win+P AutoSwitch: Second screen only enables monitoring; PC screen only, Duplicate and Extend disable it.
- Read-only projection detection with two-sample debounce and unknown-state safety.
- Manual override, detected-mode status, and reapply command.
- Saved AutoSwitch preference; no change to audio endpoint implementation.
- Windows runtime verification pending.

## 1.0.0 — 2026-12-06

- First EarTap source version, renamed from MonitorSwitch.
- System tray input monitoring toggle, explicit on/off, endpoint selection and status indicators.
- Optional startup, saved input, local build, per-user install and uninstall.
- MIT license, documentation and manual compatibility tests.
- Original prototype successfully tested by the project owner.
