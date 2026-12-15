# Security Policy

## Supported versions

Only the latest release receives security fixes. Please update to the newest version before reporting.

## Reporting a vulnerability

Please do not open a public issue for security problems. Use a private GitHub Security Advisory instead:

<https://github.com/GabrielHenriqueCA/MacDock/security/advisories/new>

Include the MacDock version, your Windows version, and the steps to reproduce. You will get a reply as
soon as possible, and the fix will be credited to you if you wish.

## Security design

- **No administrator rights.** MacDock runs and installs as a regular user, per user, under
  `%LOCALAPPDATA%\Programs\MacDock`.
- **Registry access is limited to `HKCU`.** The app only reads and writes under `HKEY_CURRENT_USER`
  (startup entry, uninstall entry, taskbar favorites and theme, read-only). It never touches `HKLM`.
- **No network.** The code does not use `HttpClient`, `WebRequest`, `WebClient` or sockets. MacDock sends
  and downloads nothing.
- **No service, driver or injection.** Only public Win32 and DWM APIs are used. MacDock installs no
  Windows service or driver and does not inject DLLs into Explorer or other processes.
- **The Windows taskbar state is saved and restored.** The original state is stored in
  `%APPDATA%\MacDock\native-taskbar.json` and restored when you quit, when you turn the option off, and on
  the next launch if the app crashed.
- **The minimize animation is saved and restored.** With the genie effect on, the Windows minimize animation
  is turned off only while each genie plays (`SPI_SETANIMATION`, without writing to the user profile). The
  original value is stored in `%APPDATA%\MacDock\min-animation.json` and restored right after the genie, when
  you quit, when you turn the effect off, after a fatal error, and on the next launch if the app crashed. Only
  `0` and `1` are accepted from that file.
- **Badges keep only app names and counts.** Notification badges read which app each notification belongs to
  and how many there are. The notification text and window titles are never stored, and the log only gets app
  names and numbers (window titles are compared by hash, not saved).
- **Saved state is validated.** The taskbar state file is user-editable, so only the valid
  `ABM_SETSTATE` bits (auto-hide and always-on-top) are applied; a corrupted file falls back to defaults.
  Dock settings are deserialized into fixed types (no polymorphic deserialization), migrated by version
  and clamped to safe ranges on load, and written atomically.
- **Backup and restore scripts are constrained.** `scripts/Restore-Taskbar.ps1` only accepts the known
  backup files, refuses `.reg` files with keys outside the taskbar and search settings under `HKCU`, and
  uses fixed source and destination folders instead of paths taken from the backup manifest.
- **Personal data stays local.** Logs and app lists stay on your machine, and backups under
  `scripts/backup/` are git-ignored.
