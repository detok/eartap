# Manual testing

The project owner reported the original MonitorSwitch prototype works on their system on 2026-12-06. This is not a comprehensive compatibility result for EarTap.

## Windows smoke test

- Build and install as a normal user. Confirm the tray icon appears and a second instance does not launch.
- Select a recording input. Confirm the tooltip and menu reflect its Listen setting.
- Play a signal through that input. Toggle on/off using left-click and explicit menu commands; verify the audible result and the Windows Sound > Recording > Properties > Listen checkbox.
- Play normal PC audio concurrently and verify it continues. Verify recording still works.
- Change the Listen checkbox externally and confirm EarTap refreshes within five seconds.
- Disconnect and reconnect a removable input; check unavailable and recovered states.
- Restart EarTap and confirm the selected input persists. Enable and disable startup; verify behavior at next sign-in.
- Exit and uninstall; verify shortcut, executable and startup entry are removed, and the monitoring setting stays unchanged.

Report Windows version, architecture, sound card and driver, and which checks passed. Avoid disclosing endpoint identifiers.

## AutoSwitch smoke test (1.1)

- With AutoSwitch off, switch between all four Win+P modes; audio monitoring must not change automatically.
- With two screens in Extend, select a working line-in and enable AutoSwitch. Within about two seconds, monitoring should be off and the menu should show Extend.
- Win+P → Second screen only: monitoring should turn on. Verify audio and the actual Listen checkbox.
- Return to Extend: monitoring should turn off. Repeat several times and also test PC screen only and Duplicate.
- Manually toggle after the mode settles. Wait at least five seconds; the override must remain until a different valid projection mode settles or Reapply is selected.
- Disconnect a monitor or test a temporary/unsupported topology; unknown readings must not change monitoring. Check reported mode against Win+P. Reconnect and test again.
- Disconnect the selected audio input; verify automatic failure is reported without a recurring dialog. Reconnect and use Reapply.
- Restart with AutoSwitch enabled, confirm the rule applies to the initial stable mode. Disable it, restart, and confirm manual-only behavior.
- Run `Test.cmd` for the pure projection tracker checks. The tests do not exercise the native display APIs or audio device.

## Input volume smoke test (1.2)

- Select a working Line In. Left-click EarTap and compare the displayed level with Windows Sound > Recording > Properties > Levels.
- Drag to several levels, including 0 and 100, and verify the Windows recording level follows. Hardware may round. Confirm PC speaker volume, capture mute and other endpoint settings do not change.
- Change the input level externally while the flyout is open; it should refresh after about a second. Ensure dragging does not fight the refresh.
- Toggle Listen using the flyout button, right-click menu and middle-click. Verify Win+P AutoSwitch still changes only Listen, never volume.
- Click outside or press Escape; verify the flyout closes. Try on both monitors, including different DPI scaling and taskbar placement.
- Select a different input and open the flyout; verify it reads and changes only the new endpoint.
- Disconnect the selected input with the flyout open, verify no crash and a disabled slider, then reconnect and verify it recovers if the same endpoint ID remains.
- Exit from the tray and verify the flyout and tray icon are removed. Restart and confirm selected input and AutoSwitch preferences persist.

## Updater smoke test (1.3)

- Install 1.3.0 from source and check for updates after a newer release exists. Verify the reported version and decline once; the app must continue working.
- Accept the update and verify the executable version, selected input, startup preference, volume and AutoSwitch after restart.
- Enable automatic updates, publish a newer release, and verify installation is deferred while monitoring is on. Switch monitoring off and close the flyout/menu; verify restart.
- Disconnect the network during a check; the app must remain responsive and usable. Verify no update on an invalid checksum or mismatched assembly version in a test environment.
- Test an intentionally failing candidate in an isolated test installation and verify rollback. Do not publish a deliberately broken release.
- Verify portable builds do not replace themselves and that the update setting is off by default.
