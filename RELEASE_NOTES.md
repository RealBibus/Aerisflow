# Aerisflow 1.2.0

A major Aerisflow update with new leaf and sakura modes, standalone lightning, a warm cursor, drift height limits, a redesigned tray menu, a new installer, and a more reliable update system.

## New features

### Leaves and sakura

- Added the **Leaves** and **Sakura** modes.
- Leaves and petals have their own physics: they tumble, sway, land on surfaces, and gradually fade away.
- When the particle type changes, existing snowflakes are replaced correctly, so incompatible effects are not mixed on screen.

### Lightning and storms

- Added a separate **Storm / lightning** switch, independent of the selected mode.
- Lightning produces a flash, slightly shakes the target window, and knocks snow off its ledge.
- System windows, the taskbar, service popup windows, and fullscreen applications are excluded from lightning shake targets.
- The **Storm** menu mode controls dense snow and strong wind; lightning is enabled separately.

### Warm cursor

- Added a global hotkey for a warm halo around the cursor. The default is **Ctrl+Shift+M**.
- The key combination can be reassigned directly in the tray menu.
- The warm halo melts falling particles and locally erodes snow drifts without melting an entire bank at once.
- If the new combination is already used by another application, the previous combination remains active.

### Drift height limit

- Added the **Drift height limit** slider, from 2 to 40 px.
- Changes apply while the app is running: excessively tall parts of existing drifts are trimmed.

### Automatic updates

- Added the **Auto-update** switch.
- When disabled, background checks and new downloads are turned off; manual checks through **Check for updates** remain available.
- Stable/beta channels and the manual **Update & restart** and **Install on shutdown** actions are preserved.

## Improvements to snow and window handling

- Snow is now matched more accurately to the visible top edge of a window. If a window is completely covered by another window, its drift falls away instead of floating in mid-air.
- The taskbar, Start, system menus, and other Windows shell surfaces are no longer treated as ordinary windows for drift formation. Snow can fall over them, but it no longer forms floating banks in their shadow margins.
- In a signed build with UIAccess, the snow layer can appear over Start, Win+X, Quick Settings, the notification center, and the tray overflow.
- Fullscreen detection has been improved with transition stabilization to prevent the layer from flickering when focus changes.
- An ordinary maximized window with an automatically hidden taskbar is no longer mistaken for a fullscreen game.
- Background borderless windows no longer hide snow; fullscreen detection takes the active window into account.
- The melt timer supports **30 / 60 / 120 / 600 seconds** and **Off**. In Off mode, drifts melt when they become excessively tall so the screen is not buried in snow.
- Updated handling of DWM bounds, cloaked, minimized, transparent, and service windows.
- The GPU render loop now retries a failed frame and recreates resources instead of stopping prematurely.

## Tray menu and settings

- The interface is divided into **Snow**, **Behavior**, **Color**, **System**, and **Updates** groups.
- Added controls for the new modes, lightning, drift height, warm cursor, and automatic updates.
- Preserved intensity, speed, wind, bass reaction, frost, haze, snow/rain/haze colors, fullscreen mode, and 30/60 FPS switching.
- Updated the default color palette with softer snow and less saturated hues.
- The update card now shows the version, release notes, download percentage, status, and download errors.
- The tray icon tooltip also shows download progress; a system notification appears when downloading finishes.
- Settings, the device ID, and the current-version pointer are migrated from the old per-user installation to `%LocalAppData%\Aerisflow`.
- Migration from 1.1.x supports both locations of `current.json`; the newer pointer is synchronized between the old and new locations so an older launcher can still start the update.

## Installer

- `AerisflowSetup.exe` is now a single self-contained file: the application, launcher, icon, and service `current.json` are packed inside it as an embedded ZIP payload.
- The `build\dist` folder contains only the installer and `README.txt`, without a duplicate installer executable.
- Installation takes place in `%ProgramFiles%\Aerisflow` and requires administrator privileges.
- Settings and update state are stored in `%LocalAppData%\Aerisflow`.
- Reinstallation preserves `settings.json`, `device.json`, and `current.json`; the old per-user installation is migrated automatically.
- Added an embedded UIAccess manifest and Authenticode signing support through `-CodeSignPfx`, `-CodeSignThumbprint`, and `-TimestampServer`.
- Unsigned builds launch normally, but UIAccess is enabled only when a signing certificate is supplied. Without a trusted signature, Windows may show a SmartScreen warning and snow will not receive the elevated z-band over Start.
- Shortcuts, Windows Apps registration, uninstall, and startup behavior are preserved.

## Update system

- Update manifests continue to use RSA-SHA256 signatures; files and archives are verified with SHA-256.
- Downloads are staged in `%LocalAppData%\Aerisflow\updates` without affecting the running application.
- Updates are applied on exit, shutdown, or sign-out; the launcher supports falling back to the previous version.
- Added safe ZIP extraction: entry paths are checked so an archive cannot escape the staging directory.
- Release **1.2.0** uses the legacy format with separate files so the old 1.1.x updater can install it.
- Starting with subsequent releases, a single `app-<version>.zip` is used by default; the manifest now includes an `archive` block with the file name, size, and SHA-256.
- The build script supports `-UpdateFormat legacy` and `-UpdateFormat zip`; the default is `zip`.
- Validation and download errors are no longer shown as «Up to date»; progress is preserved when the tray menu is closed.

## Fixes

- Fixed application startup when building without a code-signing certificate. `uiAccess` is now enabled only for signed builds, so Windows no longer blocks unsigned executables with `requires elevation`.
- Verified that both `Aerisflow.exe` and `Launcher.exe` start successfully.
- The app, launcher, and installer are Authenticode-signed when `-CodeSignThumbprint` or `-CodeSignPfx` is supplied.
- Added diagnostic logging to the installer, launcher, and application at `%LocalAppData%\Aerisflow\logs\Aerisflow.log`.
- Fixed the false “already installed” state by requiring an actual `Aerisflow.exe` and cleaning stale per-user state during uninstall.
- Added `-Portable` for signed builds without UIAccess on computers where the signing certificate is not trusted.

## Technical changes

- The project has been restructured: the old `RB-Aerisflow` directory has been replaced by `Aerisflow` and `Installer`.
- Removed the old `MainWindow`, the fallback WPF renderer `SnowCanvas`, and obsolete build artifacts.
- The primary renderer is a native click-through overlay using Direct3D 11, Direct2D, and DirectComposition.
- The app uses .NET 10, the launcher uses .NET 8, and Vortice and NAudio are used for GPU and audio.
- The release version is now **1.2.0**.

## Commits included in the 1.2 preparation

- `6a3d45e` — preparing gitignore for the 1.2 update
- `99a489e` — work on big 1.2 update
- `47208b6` — preparation for the 1.2 release
- `b4bfc03` — work on 1.2
- `61eca6d` — deleted old files
