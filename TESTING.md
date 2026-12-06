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
