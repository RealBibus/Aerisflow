# Aerisflow

[![GitHub](https://img.shields.io/badge/GitHub-RealBibus%2FAerisflow-181717?logo=github)](https://github.com/RealBibus/Aerisflow)
[![Supported](https://img.shields.io/badge/Supported-active%20development-brightgreen)](https://github.com/RealBibus/Aerisflow)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)

**Aerisflow 1.2.0** is a Windows application that adds animated weather effects to your desktop: snow, rain, leaves, sakura petals, haze, frost, and lightning. Particles fall over windows, accumulate along their top edges, slide when windows move, and react to user interactions.

The application runs in the system tray, has no main window, and is controlled through a compact menu. Graphics are rendered through the GPU into a transparent click-through overlay, so windows remain interactive.

## Features

- **Five modes:** `Auto`, `Calm`, `Storm`, `Leaves`, and `Sakura`.
- **Three precipitation types:** `Snow`, `Sleet`, and `Rain`. The selected type changes particle speed, sway, and rendering.
- **Snow drift physics:** accumulation on window top edges and the work area, slope formation, edge spillover, and shedding when a window moves abruptly.
- **Audio reactivity:** `Bass kick` uses the system audio output through WASAPI Loopback and affects particles and drifts. The microphone is not used.
- **Lightning:** the separate `Storm / lightning` switch adds flashes, brief window shaking, and snow shedding from window ledges.
- **Warm cursor:** a global hotkey enables a warm halo around the cursor that melts falling particles and locally erodes drifts.
- **Frost and haze:** procedural frost around screen edges and a separately toggleable haze effect.
- **Fullscreen behavior:** hide the entire effect in games or keep only falling particles without drifts, frost, or haze.
- **Appearance controls:** intensity, speed, opacity, wind gusts, drift height, and hue/saturation for snow, rain, and haze.
- **Flexible performance:** switch between 30 and 60 FPS.
- **Windows startup:** configurable from the tray menu or installer.
- **Updates:** stable and beta channels, automatic and manual checks, background downloads, and installation on exit, shutdown, or sign-out.
- **Installer:** self-contained builds, shortcuts, Windows Apps registration, uninstall support, and preservation of user settings during reinstallation.
- **Diagnostics:** single-instance protection and logs for the application, installer, and launcher.

## Requirements

### For development

- Windows 10 or Windows 11, x64;
- .NET 10 SDK;
- WPF and Windows Forms support;
- a DirectX-compatible GPU for the graphical overlay;
- PowerShell for building the installer and update package.

The main application and installer use **.NET 10**. The launcher uses **.NET 8**.

### For packaged builds

By default, `build-installer.ps1` creates a self-contained package that does not require a separate .NET installation.

When using `-FrameworkDependent`, you need:

- .NET 10 Desktop Runtime for `Aerisflow.exe` and the installer;
- .NET 8 Runtime for `Launcher.exe`.

Installation into `%ProgramFiles%\Aerisflow` requires administrator privileges. `UIAccess` over system panels also requires a trusted Authenticode signature and installation in the protected Program Files folder.

## Quick start from source

```bash
git clone https://github.com/RealBibus/Aerisflow.git
cd Aerisflow

dotnet restore Aerisflow/Aerisflow.csproj
dotnet build Aerisflow/Aerisflow.csproj -c Release
dotnet run --project Aerisflow/Aerisflow.csproj -c Release
```

After launching, the Aerisflow icon appears in the system tray. Click it with the left or right mouse button to open the settings menu.

> A local build from the repository directory is not considered an installed build: automatic updates and the launcher are available only when `current.json` and `Launcher.exe` are present.

## Usage

### Tray menu

The menu is divided into `SNOW`, `BEHAVIOR`, `COLOR`, `SYSTEM`, and `UPDATES` groups. Most settings apply immediately and are saved automatically.

| Group | Setting | Values and behavior |
|---|---|---|
| Snow | `Intensity` | 0.1–4.0, from light snow to `Whiteout`. Default: 0.6. |
| Snow | `Snow speed` | 0.4–2.5×. Default: 1.0×. |
| Snow | `Precipitation` | Cycles through `Snow` → `Sleet` → `Rain`. |
| Snow | `Wind swing` | 0–100%; strength of random wind gusts. Default: 35%. |
| Snow | `Drift height limit` | 2–40 px. Limits the height of existing and new drifts. |
| Snow | `Bass kick` | 0–100%; 0 disables system audio capture. Default: 60%. |
| Snow | `Opacity` | 15–100%. Default: 100%. |
| Snow | `Mode` | `Auto`, `Calm`, `Storm`, `Leaves`, `Sakura`. |
| Behavior | `Performance` | Switches between `Normal (30 FPS)` and `High (60 FPS)`. |
| Behavior | `In fullscreen games` | `Hide all` hides the entire layer in fullscreen apps; `Snow only` keeps falling particles but hides drifts, frost, and haze. |
| Behavior | `Storm / lightning` | Independently enables lightning and intensifies precipitation. Disabled by default. |
| Behavior | `Frost on edges` | Enables or disables procedural frost. |
| Behavior | `Haze` | Enables or disables haze. |
| Behavior | `Melt snow` | Enables melting of drifts. |
| Behavior | `Melt after` | 30, 60, 120, or 600 seconds; `Off · as needed` melts only overly tall drifts without a timer. |
| Behavior | `Warm cursor` | Shows the current state and hotkey. Click to assign a new combination; `Esc` cancels reassignment. |
| Color | `Snow hue` | Snow hue, 0–360°. Default: 205°. |
| Color | `Snow tint` | Snow saturation, 0–100%. Default: 12%. |
| Color | `Separate rain color` | Allows a separate rain hue. |
| Color | `Rain hue` | Rain hue when separate color is enabled. |
| Color | `Haze hue` | Haze hue, 0–360°. |
| Color | `Reset color` | Restores default colors. |
| System | `Start with Windows` | Manages startup through the current user's registry key. |
| Updates | `Auto-update` | Enables background checks and downloads. Manual checks remain available. |
| Updates | `Beta channel` | Off: standard releases; on: prereleases. |
| Updates | `Check for updates` | Starts a manual update check for an installed build. |
| — | `Clear snow` | Clears current particles and drifts. |
| — | `Quit` | Exits the application. |

### Warm cursor hotkey

The default combination is **Ctrl+Shift+M**.

1. Press the combination to show a warm glow around the cursor.
2. Move the cursor over falling particles or a drift.
3. Press the combination again to turn the effect off.

If the new combination is already used by another application, the previous hotkey remains active.

### Particle modes

- `Auto` — standard snow with normal density and configurable wind gusts.
- `Calm` — fewer, slower particles without additional base wind.
- `Storm` — dense, fast snow with strong lateral wind.
- `Leaves` — spinning leaves that land and gradually fade away.
- `Sakura` — petals with their own swaying and fading physics.

The `Storm / lightning` switch does not change the selected mode. It independently adds lightning; system panels and fullscreen applications are excluded as targets for window shaking.

## Graphical overlay

The primary renderer uses:

- Direct3D 11;
- Direct2D;
- DirectComposition;
- a transparent Windows overlay that does not intercept clicks.

The layer is raised above ordinary windows. Snow can visually pass over the taskbar, Start menu, notification center, and other system surfaces, but these surfaces are not used as drift supports: their DWM rectangles include transparent margins and shadows, which would make snow appear to float in mid-air.

A fully covered window does not accumulate snow along a visible edge. When a window is hidden, minimized, or covered, its drift sheds.

### Snow over the Start menu

A standard build shows snow over ordinary windows. For the layer to appear over the Start menu, Win+X, Quick Settings, the notification center, and tray overflow, you need:

- an Authenticode-signed build;
- a trusted certificate chain;
- `UIAccess` enabled;
- installation in `%ProgramFiles%\Aerisflow`.

Without a signature, the application still launches normally, but Windows may show SmartScreen and will not provide the elevated z-band for system panels. The `-Portable` flag creates a signed build without `UIAccess`.

## Installation

Build the installer from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1
```

Output files:

- `build\dist\AerisflowSetup.exe` — installer with an embedded application ZIP payload;
- `build\dist\README.txt` — brief user information;
- `build\release\<version>` — update manifest, signature, and files.

Run `AerisflowSetup.exe` as administrator. The installer:

- installs the application in `%ProgramFiles%\Aerisflow`;
- creates selected desktop and Start menu shortcuts;
- registers the app in Windows Settings → Apps;
- configures startup and launch after installation;
- preserves `settings.json`, `device.json`, and `current.json` during reinstallation;
- migrates data from the old per-user installation;
- supports uninstall through Windows Apps.

User data is stored separately in:

```text
%LocalAppData%\Aerisflow
```

### Build parameters

| Parameter | Purpose |
|---|---|
| `-Configuration Release` | Build configuration; `Release` is the default. |
| `-Version 1.2.0` | Explicit version; otherwise read from the `.csproj`. |
| `-Channel stable` or `-Channel beta` | Release channel written to the update manifest. |
| `-UpdateFormat zip` | One complete ZIP archive; the default format. |
| `-UpdateFormat legacy` | Separate files for older updater versions. |
| `-Rollout 100` | Stable release rollout percentage, 1–100. |
| `-FrameworkDependent` | Smaller installer without an embedded runtime. |
| `-Portable` | Signed build without `UIAccess`. |
| `-CodeSignPfx <file>` | Signs the app, launcher, and installer with a PFX certificate. |
| `-CodeSignThumbprint <thumbprint>` | Uses a certificate from the Windows certificate store. |
| `-CodeSignPassword <password>` | Password for the PFX file. |
| `-TimestampServer <url>` | Authenticode timestamp server URL. |
| `-Publish` | Creates a GitHub release and uploads assets through GitHub CLI. |

Example framework-dependent build:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 -FrameworkDependent
```

Example signed build:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 -CodeSignThumbprint "CERTIFICATE_THUMBPRINT" -TimestampServer "http://timestamp.digicert.com"
```

The full script also requires `Aerisflow/Keys/private.pem` to sign the update manifest. Do not confuse the update key pair with an Authenticode certificate; they are separate mechanisms.

## Updates

Updates are available for installed builds with `Launcher.exe` and `current.json`. The release source is [RealBibus/Aerisflow](https://github.com/RealBibus/Aerisflow/releases).

1. Twenty seconds after launch and then every two hours, the app checks GitHub Releases.
2. `stable` selects standard releases; `beta` selects prereleases.
3. `manifest.json` and `manifest.sig` are downloaded.
4. The manifest signature is verified with the built-in RSA public key.
5. The ZIP archive or every file in a legacy file-list manifest is verified using SHA-256.
6. The complete version is downloaded to `%LocalAppData%\Aerisflow\updates` without changing the running application.
7. On application exit, shutdown, or sign-out, the staged version is applied and `current.json` is switched to it.
8. `Launcher.exe` starts the selected version and supports falling back to the previous version after a failed launch.

The menu shows the version, release notes, download percentage, and status. Progress is also shown in the tray icon tooltip, and a system notification appears after the download completes.

- `Update & restart` downloads the update and restarts the application.
- `Install on shutdown` defers installation until shutdown or exit.
- `Auto-update` disables background checks and downloads, but not the manual `Check for updates` command.

### Publishing a release

```powershell
powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 -Version 1.2.0 -Channel stable -UpdateFormat zip -Publish
```

`-Publish` requires an installed and authenticated GitHub CLI (`gh`). Without this flag, the script only builds the installer and update files locally.

Use `-UpdateFormat legacy` for a migration release with older versions. New releases should use `zip`. Do not publish `private.pem`; the public key is already built into the application.

## Project structure

```text
Aerisflow/
├── Aerisflow/                  Main .NET 10 WPF application
│   ├── Native/                 Win32, tray, hotkeys, and window effects
│   ├── Snow/                   Particle simulation and GPU renderer
│   ├── UI/                     System tray menu
│   ├── Updater/                Settings, launcher integration, and updates
│   ├── Launcher/               Launcher.exe on .NET 8
│   ├── Tools/Aerisflow.Sign/   Update manifest signing
│   └── Keys/                   Update keys; never publish the private key
├── Installer/Aerisflow.Installer/
│                               .NET 10 WPF installer
├── build-installer.ps1         Installer and release build script
├── RELEASE_NOTES.md            Version 1.2.0 changes
└── README.md                   This document
```

## Files and logs

| Path | Purpose |
|---|---|
| `%ProgramFiles%\Aerisflow` | Installed executable files. |
| `%LocalAppData%\Aerisflow\settings.json` | Interface and effect settings. |
| `%LocalAppData%\Aerisflow\device.json` | Device identifier for update rollout. |
| `%LocalAppData%\Aerisflow\current.json` | Current and previous versions. |
| `%LocalAppData%\Aerisflow\updates` | Temporary files for downloaded updates. |
| `%LocalAppData%\Aerisflow\logs\Aerisflow.log` | Application, launcher, and installer log. |

During migration from an older installation, settings and state are first looked for in `%LocalAppData%\Aerisflow`, then in the old directory next to the executable.

## Troubleshooting

- **Snow does not appear:** check `%LocalAppData%\Aerisflow\logs\Aerisflow.log`. If the GPU overlay cannot be created, the tray menu remains available.
- **No snow over the Start menu:** you need a signed build, a trusted certificate, `UIAccess`, and installation in Program Files.
- **Windows shows SmartScreen:** the build is not signed with an Authenticode certificate.
- **Updates are unavailable:** the app was launched from source, or `Launcher.exe`/`current.json` is missing.
- **Music does not affect the effect:** set `Bass kick` above zero and check the system audio output. The effect uses system audio capture, not the microphone.
- **A hotkey cannot be assigned:** choose an available combination; an occupied combination does not replace the previous one.

## License

Aerisflow is distributed under the terms in [LICENSE](LICENSE): use, copying, modification, and distribution are allowed for non-commercial purposes with retention of the copyright notice and attribution. Commercial use is prohibited.

---

Supported - active development, monthly updates
