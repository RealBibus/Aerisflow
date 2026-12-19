# Aerisflow

Snow on your desktop — it's snowing on your screen.

A small recreation of the [Aerisflow](https://github.com/mbezruchko/Aerisflow) idea: a tiny app that
lives in the system tray and lets soft snow drift across your screen, settle along the tops of your
windows and slip off when you drag them.

## Features

- **Falls** — every flake keeps its own pace and sways in a slow, gusting breeze. Presets (far, mid,
  near, powder, lump) drive the size, fall speed, brightness and sway, and particles are plain structs,
  so the simulation runs without allocating as snow spawns.
- **Settles** — each flake starts a little heap where it lands, and the heaps build into procedural
  drifts at the bottom of the screen, on shell panels and on top of open windows,
  slumping to a natural slope as they grow and spilling over an edge once a column can't hold its angle.
- **Sticks** — snow is glued to the surface it lies on. Drag a window and the bank rides it rigidly with
  no lag and no accidental shedding, exactly as if it were frozen to the glass.
- **Shakes** — a real shake or a hard yank breaks the grip: whole columns slide off the ends, crumble
  into lumps and fall. Jerk a window upward and its snow lifts, flies up with it and comes back down;
  jerk hard enough and it tears off entirely.
- **Drops** — close, minimize or fully cover a window and its bank lets go at once, falling in clumps that
  burst into powder where they land, so the snow lands on the next surface below instead of vanishing.
- **Parts** — sweep the cursor through a drift and it digs a hollow and throws up powder; falling flakes
  scatter out of the way gently instead of flying.
- **Hides** — a bank is only drawn where its window's top edge is actually visible, never across a window
  standing in front of it.
- **Storm** — a separate on/off switch controls lightning independently of the mode. With it on,
  periodic lightning hits an ordinary window: the screen flashes, the bank on that window's ledge jumps
  and crumbles, and only that window is briefly shaken before it is put back exactly where it was.
  The Storm mode preset itself adds a dense veil of tiny flakes and soft white powder drifting sideways,
  like a windy, half-whiteout evening.
- **Landing** — snow lands across the whole top edge of the window in front; windows hidden behind it do not
  grow floating banks. Always-on-top HUDs are covered by snow rather than cutting a gap in the ledge.
- **Leaves** — two extra modes: ordinary leaves and sakura petals. They tumble and flutter with their own
  physics, settle on the surfaces below and fade away gradually instead of building a bank.
- **Drift limit** — one slider in the tray menu caps the height of every bank, on windows and on shell panels.
- **Menus** — the overlay stays topmost and is re-raised every frame, so snow stays visible over ordinary
  windows and shell flyouts. The signed installer build additionally requests UIAccess, which puts the
  layer in the Start panel's z-band so snow is drawn over the menu opened with Win, Win+X, quick settings,
  notification center and tray overflow instead of behind it.
- **Frost** — a procedural rim of fern-like crystals slowly grows along the screen edges. It can be turned
  off separately from the snow.
- **Fullscreen Off** — when the fullscreen option is off, only falling flakes are drawn: no window ledges
  and no shell-panel bank. Maximized windows with an auto-hidden taskbar are no longer mistaken for a game.
- **Warm cursor** — a configurable global hotkey toggles a warm halo around the pointer that melts both
  falling flakes and settled banks nearby.
- **Melt timer** — with melting enabled, choose 30/60/120/600 seconds or Off, which melts only overfull
  banks and never stops new snow from falling.

## Rendering

The primary renderer is a native, click-through overlay: a borderless window with
`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP`, filled by a DirectComposition visual
drawn with Direct2D on a D3D11 device. No WPF visual tree sits under the snow, so flakes and drifts
composite straight through the GPU over ordinary windows, and the overlay is re-raised every frame so
ordinary topmost windows cannot bury it. The overlay passes hit-testing through to the desktop, so apps
and shell surfaces stay clickable.

## Snow on the Start menu

The panel opened with the Windows key is covered by falling snow even though Windows 11 hosts it in
`SearchHost.exe` instead of `StartMenuExperienceHost.exe`. The taskbar, Start and other shell flyouts
(search, notification center, quick settings, tray overflow) are **not** landing surfaces: their reported
DWM rectangles include transparent glass and shadow margins, so a bank placed there looks suspended over
the interface. Flakes still pass visually over them, while drifts only collect on ordinary window ledges
and the work-area floor.

Windows puts Start in a stronger z-band than a normal `HWND_TOPMOST` window. The installer build uses a
signed `uiAccess="true"` manifest and installs into `Program Files` so the snow layer joins that band and
is actually drawn over the panel. Local debug and unsigned builds still show snow over ordinary windows,
but Windows will draw Start above them.

Win+X and the taskbar right-click menu are not an exception: snow is drawn over them like over any
other window. They are still detected to suppress lightning and to avoid a suspended drift bank on
their transparent margins, but the overlay itself stays topmost and is never lowered, hidden or masked.

## Tray menu

Clicking the tray icon opens a Windows 11 style flyout: a borderless window (`None` style, no resize,
hidden from the taskbar) whose single root card uses a dark translucent background (`#B01C1C1C`) with a
hairline border (`#25FFFFFF`). Corners are rounded through the DWM corner preference and the shell
backdrop uses the transient (acrylic) window type; the card fades and slides in over 160 ms. It drops to
the bottom right of the working area, just above the taskbar.

The card is minimal: intensity slider with pink accent, speed, drift-height cap, opacity sub-row, mode
(Auto, Calm, Storm, Leaves, Sakura), a separate storm switch, weather sync, melt switch and a melt-after
delay (shown only while melting is on), a configurable warm-cursor hotkey, and thin app-styled scrollbars —
tap a row to expand a sub-control, chevrons cycle values, explanations live in system tooltips. Clear and
quit actions sit below a hairline separator.

The flyout is created on demand and released as soon as it closes, so an idle app keeps none of its
visual tree in memory. Snow keeps drawing over it instead of the layer dropping behind it.

## Building

Requires .NET 10 SDK and Windows.

```
dotnet build
dotnet run
```

## Installer

`AerisflowSetup.exe` is a custom WPF installer with the same dark acrylic card as the tray flyout. It must
run as administrator and installs the binaries into `%ProgramFiles%\Aerisflow` — the trusted location
Windows requires for UIAccess over the Start menu. Settings, device id, and the version pointer stay in
`%LocalAppData%\Aerisflow` and are migrated automatically from the old per-user layout. The installer
creates Start menu and desktop shortcuts, registers the app in Windows Settings > Apps, and can enable
Start with Windows.

Build it with:

```
powershell -ExecutionPolicy Bypass -File build-installer.ps1 -CodeSignPfx cert.pfx -CodeSignPassword ***
```

The result is `build\dist\AerisflowSetup.exe`. Add `-FrameworkDependent` for a much smaller installer
that requires the .NET 10 desktop runtime. A code-signing certificate whose chain reaches Trusted Root is
required for UIAccess; without `-CodeSignPfx` or `-CodeSignThumbprint` the build still works, but the
released app cannot draw over Start. Use `-Portable` to create a signed build without UIAccess for
computers where the certificate is not trusted; it launches normally but does not draw over Start.
The installer grants the current user write access only to its own
`Program Files\Aerisflow` folder so the app can apply signed updates without a UAC prompt.

Start with Windows is written to the per-user `Run` key and resolves the real executable path (the
stable `Launcher.exe` in Program Files when an update root is present, otherwise the current app exe).
Stale `StartupApproved` records are cleared too, so an entry disabled by Task Manager starts working again
when the switch is turned on.

## Automatic updates

The app reads releases from `RealBibus/Aerisflow` on GitHub. Every installed build checks on launch
(after 20 seconds) and then every two hours:

1. `manifest.json` and `manifest.sig` are downloaded from the newest non-prerelease GitHub release.
2. The RSA-SHA256 signature is verified with the public key baked into the app; unsigned or modified
   manifests are ignored.
3. The signed manifest describes either one ZIP archive (current format) or the legacy list of files.
   The archive and every legacy file are verified against SHA-256 before they are used. Unchanged legacy
   files are copied from the current version instead of being downloaded again.
4. The complete version is staged into `%LocalAppData%\Aerisflow\updates\app-<version>` without touching
   the running app. ZIP entries are checked so they cannot escape the staging folder.
5. On sign-out, shutdown or a normal exit the staged files are copied into the matching `app-<version>`
   folder in Program Files, then `current.json` in LocalAppData is switched. The next launch uses it
   through `Launcher.exe`. A staged version is also adopted at startup if the previous shutdown was abrupt.

During migration from 1.1.x, the updater and launcher accept both the old pointer next to
`Launcher.exe` and the current pointer in LocalAppData. The newer pointer is mirrored to both locations
so an older launcher can still boot the updated app. Settings and the device id are migrated from the
old per-user folder as well.

There is no modal prompt: the download happens quietly in the background. The tray flyout shows the
current percentage and an "installs on shutdown" status, the tray icon tooltip shows download progress,
and Windows shows a system notification when the download is ready.
The `Auto-update` switch disables all background checks and downloads; `Check for updates` still works
manually. `Restart now` is available for impatient users.

### Publishing a release

`build-installer.ps1` also creates a signed update bundle in `build\release\<version>`:

By default, releases after 1.2 use one ZIP archive instead of separate application assets:

```
AerisflowSetup.exe   self-contained installer with the application payload embedded
manifest.json        signed update manifest with archive name, size and SHA-256
manifest.sig         RSA signature of the manifest
app-<version>.zip    complete application update archive
UPLOAD.txt           exact asset list (not uploaded)
```

For the 1.2 migration release, use `-UpdateFormat legacy` so versions that still use the old updater can
install it. That mode emits the legacy per-file assets and a `files` list in `manifest.json`:

```
powershell -ExecutionPolicy Bypass -File build-installer.ps1 -Version 1.2.0 -UpdateFormat legacy
```

For subsequent releases the default is `-UpdateFormat zip`; the updater in 1.2 understands both formats.
Create a GitHub release tagged `v<version>` in `RealBibus/Aerisflow`, mark it as a normal (not
pre-release) release, and upload every file from that folder. The update signing key stays private in
`Aerisflow\Keys\private.pem`; only `public.txt` (already compiled into the app) may be published.

> `build-installer.ps1` signs the app, launcher and setup with Authenticode when a code-signing
> certificate is supplied (`-CodeSignPfx` or `-CodeSignThumbprint`). UIAccess also requires that
> certificate chain to be trusted by Windows and the executable to stay under Program Files. Unsigned
> builds launch normally, but UIAccess is embedded only when a certificate is supplied. Without it,
> Windows SmartScreen shows an "unknown publisher" warning and Start is drawn above the snow. The update
> manifest itself is always signed with the repository RSA key, so update payloads cannot be swapped
> silently.
