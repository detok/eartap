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
