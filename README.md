# dispctl

A lightweight, open-source, native **Windows 10/11 CCD display profile switcher** with zero third-party display dependencies.

Legacy display-switching tools rely on `ChangeDisplaySettingsEx` and `\\.\DISPLAY1` numbering, which breaks when Windows renumbers displays, fights Windows 11's display database, and struggles to wake detached monitors. **`dispctl`** calls Windows's modern **CCD (Connecting and Configuring Displays)** API directly (`QueryDisplayConfig`, `DisplayConfigGetDeviceInfo`, `SetDisplayConfig`) so you can:

- **Identify monitors by hardware identity** (`devicePath`, EDID, friendly name) — even when detached or renumbered.
- **Snapshot your current arrangement** into readable JSON (`dispctl save work`).
- **Restore multi-monitor topology, resolution, refresh rate, position, primary display, and rotation** atomically (`dispctl apply work`).
- **Validate changes safely** with `--dry-run` (calls `SetDisplayConfig(SDC_VALIDATE)` without touching your screens) or `--confirm` auto-revert.
- **Control per-monitor HDR and DPI scaling** alongside topology, resolution, and refresh rate.
- **Generate silent taskbar/desktop shortcuts** (`dispctl shortcut work`) powered by `dispctlw.exe` (zero console flash; native popup only on error).
- **Switch profiles from the system tray** with `dispctl-tray.exe` (native Win32 tray menu with active-profile checkmark, optional confirm mode, and Windows startup toggle).

See the **[User Guide](docs/USER_GUIDE.md)** for full walkthroughs, recipes, `profiles.json` reference, and troubleshooting.

---

## Installation

### Option 1: WinGet *(once published to `winget-pkgs`)*

```powershell
winget install <Publisher>.dispctl
```

*(Maintainers: see [Publishing to WinGet](docs/PUBLISHING_WINGET.md) for manifest generation and submission steps.)*

### Option 2: GitHub Releases (portable `.zip`)

1. Download the latest `dispctl-v*-win-x64.zip` from **Releases** (self-contained — no .NET install required).
2. Extract it to a permanent folder, e.g. `%LOCALAPPDATA%\dispctl\bin`.
3. *(Optional)* Add that folder to your User `PATH`:
   ```powershell
   $installDir = "$env:LOCALAPPDATA\dispctl\bin"
   $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
   if ($userPath -notlike "*$installDir*") {
       [Environment]::SetEnvironmentVariable('Path', "$userPath;$installDir", 'User')
   }
   ```
   *(Prebuilt binaries are unsigned, so Windows SmartScreen may show a prompt on first launch — click **More info → Run anyway**, or build from source below.)*

---

## Quick Start

```powershell
# 1. Inspect connected and detached displays
dispctl list

# 2. Arrange your monitors in Windows Display Settings, then snapshot them
dispctl save my_config

# 3. Preview the exact CCD plan (safe, read-only)
dispctl apply my_config --dry-run

# 4. Apply a saved profile atomically
dispctl apply my_config

# 5. Create a silent desktop shortcut (can be pinned to the taskbar)
dispctl shortcut my_config --name "My Config"
```

### Taskbar Shortcuts (`dispctlw.exe`)

Shortcuts created by `dispctl shortcut` target the companion windowless launcher **`dispctlw.exe`** so switching displays never flashes a console window. Errors open a native popup and write details to `%LOCALAPPDATA%\dispctl\last_run.log`.

### System Tray Quick-Picker (`dispctl-tray.exe`)

Run **`dispctl-tray.exe`** (optionally with `--config <path>`) to keep a lightweight native Win32 icon in your notification area. Left- or right-click it to:
- Switch between saved profiles (the profile matching your current live layout is checked automatically).
- Toggle **Confirm Mode (15s auto-revert)** before switching.
- Open `profiles.json` or `last_run.log` directly.
- Save a privacy-safe diagnostic dump (**Save Debug Dump**) or toggle persistent **Debug Log Mode**.
- Toggle **Start with Windows** (per-user `HKCU\...\Run` entry).

---

## Commands

| Command | Description |
| --- | --- |
| `dispctl list [--json]` | List all available physical & virtual displays (active and detached). |
| `dispctl profiles [--config <path>]` | List profiles defined in the active `profiles.json`. |
| `dispctl save <profile> [--config <path>]` | Snapshot the current active display layout into `profiles.json`. |
| `dispctl apply <profile> [--dry-run] [--confirm [seconds]] [--force] [--config <path>]` | Validate or apply a saved profile atomically via CCD (optional auto-revert safety timer). |
| `dispctl set --monitor <match> [--res <WxH>] [--refresh <hz>] [--pos <X,Y>] [--primary] [--enable\|--disable] [--rotation <0\|90\|180\|270>] [--hdr <on\|off>] [--scale <percent>] [--dry-run] [--confirm [seconds]] [--force]` | Apply an ad-hoc change to a single display without editing a profile. |
| `dispctl shortcut <profile> [--out <dir>] [--name <title>] [--icon <path[,index]>] [--config <path>]` | Create a Windows `.lnk` shortcut pointing to `dispctlw.exe`, with an optional custom icon. |
| `dispctl diag [--out <path>] [--json] [--config <path>]` | Generate a privacy-safe diagnostic report (OS, displays, config, raw CCD paths/modes, HDR/DPI probes, supported GDI modes, and recent log tail). |
| `dispctl --version` | Print the version. |
| `dispctl --help` | Print CLI usage. |

Global options supported on any command:
- `--verbose` — Write detailed CCD/planning trace lines to stderr (keeps stdout clean for `--json`).
- `--log <path>` — Append a timestamped session log (trace, output, error, exit code, elapsed time) to `<path>`.

### Exit Codes
- `0` — Success
- `1` — Runtime / Win32 API failure
- `2` — Invalid arguments, missing profile, or blocked zero-display plan
- `3` — Reverted (changes applied with `--confirm` were declined or timed out and rolled back cleanly)

---

## Configuration (`profiles.json`)

`dispctl` checks for your profile file in this order:
1. Explicit `--config <path>`
2. `./profiles.json` next to `dispctl.exe` (portable mode)
3. `%APPDATA%\dispctl\profiles.json` (default)

See [`examples/profiles.example.json`](examples/profiles.example.json) for a starter config.

### Monitor Matching Priority
1. `devicePath` — Exact Windows device path (disambiguates identical dual monitors on different ports)
2. `edid` — Manufacturer + product hex ID (e.g. `ABCD:1234`), preferring `connectorInstance` if specified
3. `name` — Case-insensitive wildcard (`*`, `?`) or substring match against friendly monitor name
4. `gdiDevice` — Exact GDI name fallback (e.g. `\\.\DISPLAY1`)

### Unlisted Displays
- `"unlisted": "disable"` *(default)* — Cleanly detaches any active monitor (or virtual display driver) not listed in the profile.
- `"unlisted": "keep"` — Leaves unlisted active displays enabled where they are.

---

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
# Framework-dependent single-file exes (fast, tiny, requires .NET 8 runtime)
.\build.ps1

# Trimmed self-contained single-file exes (no runtime or C++ Build Tools required)
.\build.ps1 -SelfContained

# NativeAOT native binaries (tiny ~2-4 MB, requires VS C++ Build Tools; used by GitHub Releases)
.\build.ps1 -NativeAot
```

Run tests directly:

```powershell
dotnet test dispctl.sln --configuration Release
```

---

## License

[MIT](LICENSE)
