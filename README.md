<div align="center">

<img src="docs/img/macdock-logo-macos-dock-windows-11.svg" width="128" alt="MacDock logo: macOS-style Dock for Windows 11">

# MacDock: macOS Dock for Windows 11

**A free, open source macOS-style Dock that replaces the Windows 11 taskbar, with magnification, a Launchpad and live window thumbnails.**

[![Latest release](https://img.shields.io/github/v/release/GabrielHenriqueCA/MacDock?label=release)](https://github.com/GabrielHenriqueCA/MacDock/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/GabrielHenriqueCA/MacDock/ci.yml?branch=master&label=CI)](https://github.com/GabrielHenriqueCA/MacDock/actions/workflows/ci.yml)
[![MIT License](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Windows 11 x64](https://img.shields.io/badge/Windows%2011-x64-0078D4?logo=windows11&logoColor=white)](#requirements)
[![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)](#build-from-source)
[![Downloads](https://img.shields.io/github/downloads/GabrielHenriqueCA/MacDock/total?label=downloads)](https://github.com/GabrielHenriqueCA/MacDock/releases)

[Download](https://github.com/GabrielHenriqueCA/MacDock/releases/latest) · [Features](#features) · [FAQ](#faq) · [Build](#build-from-source)

<br>

<img src="docs/img/macdock-banner-macos-dock-windows-11.png" alt="MacDock banner: the macOS Dock on Windows 11, lightweight and native">

<br><br>

<!--
  Dock screenshot: docs/img/macdock-screenshot-macos-dock-windows-11-taskbar.png
  To retake it:
  1. With MacDock running, press Win+Shift+S and pick rectangle mode.
  2. Select only the Dock area (with a small margin of wallpaper).
  3. Open the capture in Snipping Tool and save it as
     docs/img/macdock-screenshot-macos-dock-windows-11-taskbar.png
     (English, keyword-rich file name, for image search).
-->
<img src="docs/img/macdock-screenshot-macos-dock-windows-11-taskbar.png" alt="MacDock screenshot: macOS-style Dock replacing the Windows 11 taskbar">

</div>

## Why MacDock

- **Light when idle.** At rest it uses about 0.5% of one CPU core and 68 MB of private memory.
- **Smooth where it counts.** On a 360 Hz monitor, magnification runs at ~183 fps with no hitches over 25 ms.
- **Installs without asking for anything.** One double-click exe: no admin rights and no .NET install,
  because the package ships everything it needs.
- **Stays out of Windows internals.** Only public Win32 and DWM APIs. No service, no driver, no DLL
  injection into Explorer.

> [!NOTE]
> The app's interface (tray menu, context menus, installer dialogs) is in Brazilian Portuguese. This README
> quotes each label as it appears on screen, followed by its English meaning.

## Features

| | Feature | How it works |
|---|---|---|
| 🔍 | **Magnification** | Icons grow under the mouse, with an adjustable maximum scale (`MaxScale`). |
| 🚀 | **Launchpad** | Full-screen grid over your blurred wallpaper, showing only installed apps (Store apps, programs and games). 7x5 pages, type to search, mouse wheel or arrow keys to change pages, Enter opens the first result, Esc or a click on the background closes it. |
| 🪟 | **Window picker** | Clicking an app with 2 or more windows shows live thumbnails (DwmRegisterThumbnail) above its icon. With 1 window, it focuses it, or minimizes it if it was already active. A closed app launches and its icon bounces. |
| 🧊 | **Glass** | Background drawn with Windows.UI.Composition and rounded clipping. The blur follows the Windows **Transparency effects** setting; with it off, the Dock uses translucent glass without blur. |
| 📋 | **macOS-style menus** | Right-click: the app's windows (✓ on the front one), Opções › (Options: Keep in Dock, Show in Explorer), Nova Janela (New Window), Mostrar Todas as Janelas (Show All Windows), Ocultar (Hide), Encerrar (Quit). |
| 📌 | **Pin sync** | Pinning an app to the taskbar from the Start menu adds it to the Dock; unpinning removes it. Drag to reorder pinned apps; drag one out of the Dock to remove it. Drop an `.exe`, `.lnk`, `.url` or folder from Explorer (or an open app's icon) among the pinned apps to pin it there: while you drag, the icons part to open a gap where it will land. Dropping over the running apps or the Trash doesn't pin. This only changes the Dock, never the Windows taskbar, even with pin sync on. |
| 🛍️ | **Store pins** | On first run the Dock imports your taskbar pins in the taskbar's real order (registry `Taskband\Favorites`), including Store apps that have no `.lnk` file. Pinning or unpinning a Store app on the taskbar later is synced too, without duplicates. |
| 🍎 | **Menu bar** | Optional macOS-style bar at the top of the primary monitor: logo menu (Sobre o MacDock, Configurações…, Bloquear, Suspender…, Reiniciar…, Desligar…), the front app's name with Nova Janela (New Window), Ocultar (Hide) and Encerrar (Quit), plus network, volume, battery and clock. It reserves its strip, so maximized windows stop below it, and it hides in full screen. Honest limit: it can't show the File/Edit menus of other apps (Windows has no reliable public API for that). Off by default; tray toggle: Mostrar a barra de menu (Show the menu bar). |
| 🎬 | **Full screen** | A video, F11 page or game in full screen on the Dock's monitor hides the Dock, and it comes back as soon as you leave. Maximized windows (with a title bar) don't count. |
| 🖥️ | **Multiple monitors** | One Dock, like on macOS: it starts on the primary monitor and moves to another one when you push the mouse against that monitor's bottom edge for about 300 ms (only where no other monitor sits below). Unplugging its monitor sends it back to the primary. Tray toggle: Dock segue o mouse entre telas (Dock follows the mouse across screens). |
| ⬇️ | **Auto-hide** | Optional, from the tray: the Dock slides down when a window covers it and comes back from the bottom edge of the screen. |
| 🔴 | **Notification badges** | A red number or dot on the icon, like macOS. The count comes from three sources, and the highest one wins (they are not added up). **Windows notifications:** reads the toasts waiting in the Notification Center per app (`UserNotificationListener`). It works without a store package, but it needs Windows to allow notification access (the first run may show the Windows prompt; if access is denied, this source stays off). Without a package Windows doesn't deliver the change event, so MacDock re-reads when a toast window appears or the focus changes, plus a check every 30 s. **Attention request:** when an app flashes its taskbar button, the icon gets a dot (ignored if that window is already in front). **Window title:** a count in the title, like `(3) App`, `Inbox (12)` or `App (3)`; other patterns such as `Windows 11 (64 bits)` or `File (1).txt` are ignored. Above 99 it shows `99+`. It goes away when you focus the app (dot and notifications), when the notifications are dismissed, or when the title count changes or disappears. Only apps that are in the Dock get badges. Turn it off in Configurações (Efeitos) or with `ShowBadges`. |
| 🧞 | **Genie effect** | Minimizing an app from the Dock (clicking its active window, or Ocultar / Hide) makes the window flow into its icon, and restoring it from the Dock plays the reverse. Minimizing with the window's own button keeps the normal Windows animation. While a genie plays, MacDock turns off the Windows minimize animation (so you don't get both) and puts it back right after; the original value is saved in `%APPDATA%\MacDock\min-animation.json` and restored on quit, after a crash, and when you turn the effect off. A window minimized with the window button has no saved image, so it restores with the Windows animation. Turn it off in Configurações (Efeitos) or with `GenieEffect`. |

Uniform icons: every icon becomes a squircle of the same size. Icons that are already a square block are
cropped to that shape; the rest sit on a rounded plate with a soft shadow.

Dock order: pinned apps (with the Launchpad second) | separator | open apps that aren't pinned | separator |
Recycle Bin.

## Install

### Requirements

- Windows 11 x64.
- No .NET to install: the release package is self-contained.

### Three steps

1. Download `MacDock-Setup-<version>-win-x64.exe` from the
   [Releases page](https://github.com/GabrielHenriqueCA/MacDock/releases/latest).
2. Double-click the file.
3. Click **Instalar** (Install).

> [!NOTE]
> The exe isn't digitally signed, so Windows may show "Windows protected your PC". Click **More info** >
> **Run anyway**.

MacDock copies itself to `%LOCALAPPDATA%\Programs\MacDock`, adds a Start menu shortcut, shows up under
**Settings > Apps** and opens the Dock. On first launch it registers itself to start with Windows; to turn
that off, use **Iniciar com o Windows** (Start with Windows) in the tray icon menu. To update, run the Setup
of a newer version: it closes the running MacDock and replaces the exe.

> [!WARNING]
> While it runs, MacDock hides the Windows taskbar. To bring it back without uninstalling, use the tray
> icon: uncheck **Esconder a barra do Windows** (Hide the Windows taskbar) or click **Sair do MacDock**
> (Quit MacDock). When you shut down or restart, the taskbar stays hidden so the next sign-in opens with
> just the Dock.

<details>
<summary><strong>Advanced alternative: zip + PowerShell</strong></summary>

Each release also ships `MacDock-<version>-win-x64.zip` with the exe and the scripts `Install-MacDock.ps1`
and `Uninstall-MacDock.ps1`:

```powershell
powershell -ExecutionPolicy Bypass -File Install-MacDock.ps1
powershell -ExecutionPolicy Bypass -File Uninstall-MacDock.ps1 -RemoverDados
```

The exe also accepts `--silencioso` (install or uninstall without prompts) and, together with
`--desinstalar`, `--apagar-dados` (delete user data).

</details>

## Uninstall

- **Settings > Apps > Installed apps > MacDock > Uninstall**, or
- MacDock tray icon > **Desinstalar o MacDock** (Uninstall MacDock).

Uninstalling closes MacDock, restores the Windows taskbar and removes the startup entry, the shortcut, the
Settings > Apps entry and the program folder. It then asks whether to delete `%APPDATA%\MacDock` (settings
and log) and `%LOCALAPPDATA%\MacDock` (icon cache).

> [!TIP]
> **If the Windows taskbar doesn't come back:**
> 1. Open the Start menu (Windows key), type `MacDock` and open it; then, in the tray, uncheck
>    **Esconder a barra do Windows** or click **Sair do MacDock**.
> 2. Or press **Win+R** and run `"%LOCALAPPDATA%\Programs\MacDock\MacDock.exe" --desinstalar`.
> 3. If none of that works: **Ctrl+Shift+Esc** > **Run new task** > `explorer.exe` > Enter. If the taskbar is
>    still set to auto-hide, go to Settings > Personalization > Taskbar > Taskbar behaviors and uncheck
>    **Automatically hide the taskbar**.

## Settings

Open **Configurações…** (Settings) from the tray icon or from the menu bar logo. The window has four sections (Dock, Efeitos, Sistema, Sobre), applies every change immediately and saves it to `%APPDATA%\MacDock\settings.json`. **Restaurar padrões** (Restore defaults) resets every option and keeps your pinned apps. The most used toggles are also in the tray icon menu.

<details>
<summary><strong>Full settings.json reference</strong></summary>

| Field | Default | What it does |
|---|---|---|
| `IconSize` | 42 | base icon size (24 to 128) |
| `Magnification` | true | magnify icons under the mouse (also in the tray) |
| `MaxScale` | 1.8 | maximum magnification scale (1 to 3) |
| `MaxFps` | 0 | frame cap for animations (0 = the display's maximum; 30 to 1000) |
| `HideNativeTaskbar` | true | hide the Windows taskbar (also in the tray) |
| `ReserveScreenSpace` | false | reserve the Dock's strip (AppBar) so maximized windows stop above it |
| `StartWithWindows` | true | register in Run at startup (also in the tray) |
| `ShowLaunchpad` | true | show the Launchpad icon |
| `SyncTaskbarPins` | true | sync with apps pinned from the Start menu |
| `AutoHide` | false | slide down when a window covers the Dock, come back from the edge (also in the tray) |
| `FollowMouseAcrossScreens` | true | with 2 or more monitors, move the Dock to the monitor whose bottom edge the mouse pushes (also in the tray) |
| `ShowMenuBar` | false | show the macOS-style menu bar at the top of the primary monitor (also in the tray) |
| `ShowBadges` | true | show notification count badges on Dock icons |
| `GenieEffect` | true | genie animation when minimizing a window to the Dock |
| `Pinned` | | list of pinned apps |

Internal fields you don't need to edit: `Version` (file format version, migrated automatically) and
`PinnedInitialized` (whether taskbar pins were already imported).

</details>

<details>
<summary><strong>Diagnostics: log, flags and environment variables</strong></summary>

Log: `%APPDATA%\MacDock\macdock.log`.

| Flag or variable | What it does |
|---|---|
| `MACDOCK_DEBUG=1` | writes counters and timings to the log |
| `MACDOCK_BACKDROP=swca` | forces the fallback glass (Acrylic via SetWindowCompositionAttribute, square corners) instead of Windows.UI.Composition |
| `MacDock.exe --listar-apps` | lists the app catalog to `%APPDATA%\MacDock\apps.txt` |
| `MacDock.exe --teste-monitores` | logs the monitors (physical pixels, DPI) and the one the Dock would use, then exits |
| `MacDock.exe --teste-fixados` | logs the taskbar pins read from the registry (count, order and type: `.lnk`, Store AUMID or file), then exits |
| `MacDock.exe --teste-menubar` | shows the menu bar for 8 s without reserving the top strip (`MACDOCK_MB_SECONDS` changes the time; `MACDOCK_MB_DEMO=logo\|app\|confirmar` opens a menu or a confirmation preview that cancels itself) |
| `MacDock.exe --teste-seletor` | shows the window picker for the app with the most windows for 5 s |
| `MacDock.exe --teste-launchpad` | opens the Launchpad for 6 s |
| `MacDock.exe --teste-badges` | tests each badge source and exits, using only windows of its own: reads the Notification Center (access, how many notifications per app, and whether the change event exists), makes a test window flash and waits for the Windows signal, and opens a child test window that changes its title to `(3) ...` and `Caixa de entrada (12) ...` to check the title count. It then lists the apps that have a badge right now and logs which sources work without a package. Only app names and numbers are logged. `MACDOCK_BADGE_DEMO=1` also opens a test Dock with fake badges (7, dot, 99+, 1) for `MACDOCK_BADGE_SECONDS` seconds (default 8); `MACDOCK_BADGE_TOGGLE=1` turns `ShowBadges` off and on during the demo without saving |
| `MacDock.exe --teste-config` | opens the Settings window for 8 s on an in-memory copy of the settings and exits; nothing is applied or saved (`MACDOCK_CFG_SECONDS`, `MACDOCK_CFG_SECTION=dock\|efeitos\|sistema\|sobre\|confirmar`, `MACDOCK_CFG_LIGHT=1`, `MACDOCK_CFG_SHOTS=folder` saves a PNG of each section) |
| `MacDock.exe --teste-instalador` | shows the install dialog with the logo and exits without installing anything |
| `MacDock.exe --teste-fluidez` | test Dock with a simulated cursor; logs fps, hitches and CPU |
| `MacDock.exe --teste-fluidez-launchpad` | flips Launchpad pages and measures |
| `MacDock.exe --teste-genio` | minimizes a test window of its own with the genie effect, restores it, logs duration, fps and the system minimize animation before and after, then exits |
| `MacDock.exe --teste-soltar` | test Dock that simulates drag to pin at fixed positions and logs the insertion indexes |

The `--teste-*` flags and `--listar-apps` never install anything.

</details>

## Performance

Measured with `--teste-fluidez` on a 360 Hz monitor.

| Scenario | Result |
|---|---|
| Idle Dock | ~0.5% of one core, 68 MB private memory |
| Magnification | ~183 fps, no hitches over 25 ms |
| Launchpad page flip | ~300 fps |
| Launchpad icons (111 apps) | ~37 ms cached, ~1153 ms uncached |
| Dock returning after full screen | immediate (measured: 1 ms) |

New app icons are extracted on a background thread, so launching an app doesn't stall the icon bounce.
The Launchpad icon cache lives in `%LOCALAPPDATA%\MacDock\icones` and is loaded right after the Dock opens.
To spend less CPU on animations, set `MaxFps` (e.g. 120).

## Security and privacy

- **No admin rights.** Everything is written to your own account: registry only under `HKCU` (startup
  entry, uninstall entry) and files in `%APPDATA%\MacDock`, `%LOCALAPPDATA%\MacDock` and
  `%LOCALAPPDATA%\Programs\MacDock`.
- **No network.** The code doesn't use `HttpClient`, `WebRequest`, `WebClient` or sockets. MacDock sends
  and downloads nothing.
- **No service, driver or DLL injection.** Only public Win32 and DWM APIs.
- **Taskbar state is protected.** The original Windows taskbar state is saved to
  `%APPDATA%\MacDock\native-taskbar.json` and restored when you quit, when you turn the option off in the
  tray, or on the next launch if the app crashed.

See [SECURITY.md](SECURITY.md) for the security design and how to report a vulnerability.

## How it works

```mermaid
flowchart LR
    subgraph App["MacDock.App (WPF)"]
        Dock["Dock, glass, icons"]
        LP["Launchpad"]
        Picker["Window picker"]
        Tray["Tray and installer"]
        MenuBar["Menu bar"]
    end
    subgraph Core["MacDock.Core (library)"]
        Logic["Pure logic: magnification, layout, ordering"]
        Win["Windows, monitors, icons, pins (Taskband)"]
        Shell["Native taskbar, AppBar, app catalog"]
        Settings["settings.json"]
    end
    subgraph OS["Windows"]
        Win32["Win32: user32, gdi32, shell32"]
        DWM["DWM: thumbnails, window bounds"]
        Comp["Windows.UI.Composition"]
    end
    App --> Core
    Core --> Win32
    Core --> DWM
    App --> Comp
```

Core holds the testable logic and the P/Invoke calls; App draws the interface. To hide the Windows taskbar,
MacDock sets the native taskbar to auto-hide and hides it (SW_HIDE). The Dock floats: no screen strip is
reserved, so maximized windows take the whole screen and the Dock stays on top. The optional menu bar is the
exception: it reserves a thin strip at the top (AppBar) and releases it when you turn it off or quit.

```
MacDock.sln
assets/brand/              logo and brand assets (SVG sources and PNGs)
src/MacDock.Core/          library (net8.0-windows)
  Native/                  P/Invoke: user32, gdi32, kernel32, dwmapi, shell32, COM interfaces
  Windows/                 windows, AUMID, grouping, events, actions, full-screen detection, monitors
  Icons/                   256 px extraction and normalization (margin crop, block detection)
  Pinned/                  taskbar pins (.lnk folder and Taskband registry: real order, Store apps)
  Shell/                   Recycle Bin, app launching, native taskbar, AppBar, Run at startup, app catalog
  Dock/                    pure logic: magnification curve, layout, ordering
  Settings/                settings.json
  MenuBar/                 menu bar pure logic: clock, layout, active app, network/volume/battery rules
  Setup/                   installer: paths and decisions (pure, tested)
src/MacDock.App/           WPF app (entry point)
  Dock/                    Dock, glass, uniform icons, Launchpad, window picker, menus
  Tray/                    tray icon
  Setup/                   double-click installer and --desinstalar
  MenuBar/                 macOS-style menu bar (glass, AppBar at the top, status items, dialogs)
tests/MacDock.Core.Tests/  xUnit tests for the pure logic
installer/                 Install-MacDock.ps1 and Uninstall-MacDock.ps1
scripts/                   native taskbar backup and restore (see docs/scripts.md)
build/Package.ps1          builds dist/MacDock-Setup-<version>-win-x64.exe and the zip
build/Make-Icons.ps1       renders the logo PNGs, the .ico and the README images
docs/                      scripts notes, README images
SECURITY.md                security policy and design
```

## Build from source

Requires the .NET 8 SDK.

```powershell
dotnet build MacDock.sln -c Release
dotnet test MacDock.sln -c Release
dotnet run --project src/MacDock.App -c Release
```

The App targets `net8.0-windows10.0.22621.0` to get Windows.UI.Composition. The only NuGet package is
xUnit.

To build the distribution files in `dist/`, `MacDock-Setup-<version>-win-x64.exe` (single self-contained
exe that installs itself) and `MacDock-<version>-win-x64.zip` (exe + scripts + LEIAME):

```powershell
powershell -ExecutionPolicy Bypass -File build/Package.ps1
```

### Cutting a release

1. Bump `Version` in `src/MacDock.App/MacDock.App.csproj`.
2. Create and push the tag `v<version>`.
3. The [`release.yml`](.github/workflows/release.yml) workflow runs the tests, packages the app and
   attaches the Setup and the zip to the GitHub Release.

Every push to `master` and every pull request runs [`ci.yml`](.github/workflows/ci.yml) (build and tests).

## Roadmap

- [x] Magnification, glass, menus and drag and drop
- [x] Launchpad with search and icon cache
- [x] Window picker with live thumbnails
- [x] Sync with Start menu pins
- [x] Double-click installer and uninstall from Settings > Apps
- [x] Multiple monitors (the Dock follows the mouse to another monitor's bottom edge)
- [x] Settings window
- [x] Menu bar (optional, off by default)
- [x] Import Store pins that aren't `.lnk` files (Taskband registry)
- [x] Keep the real order of imported pins (`Taskband\Favorites`)
- [x] Notification badges, genie effect and drag to pin

Everything planned is done. Have an idea? [Open an issue](https://github.com/GabrielHenriqueCA/MacDock/issues) and tell me about it.

## FAQ

<details>
<summary><strong>Does it work with multiple monitors?</strong></summary>

Yes. There is one Dock. It opens on the primary monitor; push the mouse against the bottom edge of another
monitor for about 300 ms and it moves there. Full screen only hides it when it happens on the Dock's monitor.
To keep it on the primary monitor, turn off Dock segue o mouse entre telas (Dock follows the mouse across
screens) in the tray menu.

</details>

<details>
<summary><strong>Does it work on Windows 10?</strong></summary>

It isn't supported. MacDock was built and tested only on Windows 11 x64.

</details>

<details>
<summary><strong>Is it safe?</strong></summary>

The code is open ([SECURITY.md](SECURITY.md)). MacDock doesn't ask
for admin rights, writes to the registry only under `HKCU`, doesn't touch the network and injects nothing
into Explorer.

</details>

<details>
<summary><strong>Why does SmartScreen warn me?</strong></summary>

Because the exe isn't digitally signed. Click **More info** > **Run anyway**. If you'd rather not, build it
yourself from source.

</details>

<details>
<summary><strong>How do I get the Windows taskbar back?</strong></summary>

In the tray, uncheck **Esconder a barra do Windows** (Hide the Windows taskbar) or click
**Sair do MacDock** (Quit MacDock). Uninstalling also restores it. If something goes wrong, follow the steps
under [Uninstall](#uninstall).

</details>

<details>
<summary><strong>Does MacDock change Windows settings?</strong></summary>

Two, and both are put back:

- **The taskbar.** With `HideNativeTaskbar` on, MacDock sets the Windows taskbar to auto-hide and keeps it
  hidden. The original state is saved in `%APPDATA%\MacDock\native-taskbar.json` and restored when you quit,
  when you turn the option off in the tray, and on the next launch if the app crashed.
- **The minimize animation.** Only while the genie effect is on, and only during each genie, MacDock turns
  off the Windows minimize animation (`SPI_SETANIMATION`, nothing is written to your profile). The original
  value is saved in `%APPDATA%\MacDock\min-animation.json` and restored right after the genie, when you quit,
  when you turn the effect off, and on the next launch if the app crashed.

Uninstalling closes MacDock first, so both go back to how they were.

</details>

<details>
<summary><strong>Does it drain the battery?</strong></summary>

At rest the Dock uses about 0.5% of one core. Usage goes up during animations (magnification, Launchpad),
which run at the display's refresh rate. On a laptop, setting `MaxFps` to 60 or 120 in `settings.json`
lowers the CPU those animations use.

</details>

## Contributing

Issues and pull requests are welcome. Before opening a PR, run `dotnet test MacDock.sln -c Release`.
The pure logic lives in `MacDock.Core` with tests in `tests/MacDock.Core.Tests`; changes there should come
with a test. See the [Roadmap](#roadmap) for what is planned, and open an issue to discuss bigger changes first.

## License

MIT. See [LICENSE](LICENSE).

MacDock is an independent project and is not affiliated with, sponsored or endorsed by Apple Inc. macOS and
Mac are trademarks of Apple Inc., registered in the U.S. and other countries.
