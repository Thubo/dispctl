# dispctl

Switch Windows 10/11 multi-monitor layouts, refresh rates, HDR, and DPI scaling from the command line, silent taskbar shortcuts, or the system tray. Profiles match monitors by hardware identity, so switching keeps working even when a monitor is detached or Windows renumbers your displays.

- **Hardware-aware matching** — Matches monitors by `devicePath`, EDID, friendly name, or GDI fallback, even across identical dual monitors.
- **One-command snapshots** — Arrange your screens in Windows Display Settings, then save them with `dispctl save my_config`.
- **Atomic switching** — Restore resolution, refresh rate, position, primary display, rotation, HDR, and DPI scaling together (`dispctl apply my_config`).
- **Built-in safety nets** — Preview changes with `--dry-run`, or auto-revert if you do not confirm within a timer using `--confirm`.
- **Silent shortcuts & self-sufficient system tray** — Pin zero-flash `.lnk` shortcuts (`dispctlw.exe`) with custom icons, or save, update, delete, and switch profiles right from the notification area (`dispctl-tray.exe`) with zero terminal usage.
- **Easy diagnostics** — Generate privacy-safe bug reports with `dispctl diag` and trace logs with `--verbose --log <path>`.

> **Why CCD?** Legacy display switchers rely on `ChangeDisplaySettingsEx` and `\\.\DISPLAY1` numbering, which breaks when Windows renumbers screens and struggles to wake detached monitors. `dispctl` talks directly to Windows's native **CCD (Connecting and Configuring Displays)** API (`QueryDisplayConfig`, `DisplayConfigGetDeviceInfo`, `SetDisplayConfig`) with zero third-party display dependencies.

For step-by-step walkthroughs, recipes, and full `profiles.json` documentation, see the **[User Guide](docs/USER_GUIDE.md)**.

---

## Installation

Requires **Windows 10 or Windows 11 (64-bit / x64)**. Release builds are standalone NativeAOT executables — **no .NET install required**.

### Option 1: WinGet *(once published to `winget-pkgs`)*

```powershell
winget install <Publisher>.dispctl
```

*(Maintainers: see [Publishing to WinGet](docs/PUBLISHING_WINGET.md) for manifest generation and submission steps.)*

### Option 2: Per-User Installer (`Setup.exe`, Recommended for Non-CLI Users)

1. Download the latest `dispctl-v*-win-x64-setup.exe` from **Releases**.
2. Run it — **no admin rights or .NET install required**. It installs to `%LOCALAPPDATA%\dispctl\bin`, creates a **Start Menu → `dispctl`** shortcut, broadcasts the `PATH` update so `Win + R` works immediately, and enables **Start dispctl in the system tray when I sign in** by default (you can uncheck it during setup or toggle it anytime in the tray menu).

### Option 3: Portable `.zip` (GitHub Releases)

1. Download the latest `dispctl-v*-win-x64.zip` from **Releases**.
2. Extract it to a permanent folder so shortcuts do not break — for example, `%LOCALAPPDATA%\dispctl\bin`.
3. *(Optional)* Add that folder to your User `PATH`, then **open a new terminal window**:
   ```powershell
   $installDir = "$env:LOCALAPPDATA\dispctl\bin"
   $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
   if ($userPath -notlike "*$installDir*") {
       [Environment]::SetEnvironmentVariable('Path', "$userPath;$installDir", 'User')
   }
   ```

*(Prebuilt binaries are currently unsigned, so Windows SmartScreen may prompt on first run — click **More info → Run anyway**, or build from source below.)*

---

## Quick Start

```powershell
# 1. Inspect connected and detached displays
dispctl list

# 2. Arrange your monitors in Windows Display Settings, then snapshot them
dispctl save my_config

# 3. Preview the exact plan without changing your screens
dispctl apply my_config --dry-run

# 4. Apply a saved profile atomically (add --confirm for auto-revert safety)
dispctl apply my_config

# 5. Create a silent desktop shortcut you can pin to the taskbar
dispctl shortcut my_config --name "My Config"
```

### Included Executables

| Binary | Purpose |
| --- | --- |
| `dispctl.exe` | Console CLI for terminals, PowerShell scripts, and automation (`--json`, exit codes `0`–`3`). |
| `dispctlw.exe` | Windowless launcher used by desktop/taskbar shortcuts (no console flash; native popup only on error; logs to `%LOCALAPPDATA%\dispctl\last_run.log`). |
| `dispctl-tray.exe` | Self-sufficient system tray app: switch profiles (active checkmark), **Save Current Layout...**, **Inspect / Edit Current Profile...**, **Edit / Update / Delete Profile** (live JSON validation + **Save & Apply**), **Create Desktop Shortcut**, **Start Menu Shortcut**, **Start with Windows**, **Confirm Mode (15s auto-revert)**, **Save Debug Dump**, and **Debug Log Mode**. |

---

## Commands

| Command | Description |
| --- | --- |
| `dispctl list [--json]` | List all available physical and virtual displays (active and detached). |
| `dispctl profiles [--config <path>]` | List profiles defined in the active `profiles.json`. |
| `dispctl save <profile> [--config <path>]` | Snapshot the current active display layout (including HDR and DPI scaling) into `profiles.json`. |
| `dispctl delete <profile> [--config <path>]` | Delete a saved profile from `profiles.json`. |
| `dispctl apply <profile> [--dry-run] [--confirm [seconds]] [--force] [--config <path>]` | Validate or apply a saved profile atomically via CCD (optional auto-revert safety timer). |
| `dispctl set --monitor <match> [--res <WxH>] [--refresh <hz>] [--pos <X,Y>] [--primary] [--enable\|--disable] [--rotation <0\|90\|180\|270>] [--hdr <on\|off>] [--scale <percent>] [--dry-run] [--confirm [seconds]] [--force] [--config <path>]` | Apply an ad-hoc change to a single display without editing a profile. |
| `dispctl shortcut <profile> [--out <dir>] [--name <title>] [--icon <path[,index]>] [--config <path>]` | Create a Windows `.lnk` shortcut pointing to `dispctlw.exe`, with an optional custom icon. |
| `dispctl diag [--out <path>] [--json] [--config <path>]` | Generate a privacy-safe diagnostic report (OS, displays, config, raw CCD paths/modes, HDR/DPI probes, supported GDI modes, DXGI output mode counts, and recent log tail). |
| `dispctl --version` | Print the version. |
| `dispctl --help` | Print CLI usage. |

Global options supported on any command:
- `--verbose` — Write detailed CCD and planning trace lines to **stderr** (keeps stdout clean for `--json`).
- `--log <path>` — Append a timestamped session log (trace, output, error, exit code, elapsed time) to `<path>`.

### Exit Codes
- `0` — Success
- `1` — Runtime / Win32 API failure
- `2` — Invalid arguments, missing profile, or blocked zero-display plan
- `3` — Reverted (changes applied with `--confirm` were declined or timed out and rolled back cleanly)

---

## Configuration (`profiles.json`)

`dispctl` resolves your profile file in this order:
1. Explicit `--config <path>`
2. `./profiles.json` next to the executable (portable mode)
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

## Troubleshooting & Bug Reports

If a switch fails or behaves unexpectedly, capture a read-only diagnostic dump and a verbose trace log:

```powershell
# Save a diagnostic report (user profile paths are masked as <USERPROFILE>, <APPDATA>, <LOCALAPPDATA>)
dispctl diag --out dispctl-diag.txt

# Reproduce a command with detailed trace logging
dispctl apply my_config --verbose --log debug.log
```

You can also click **Save Debug Dump** or toggle **Debug Log Mode** inside `dispctl-tray.exe`. See the **[User Guide](docs/USER_GUIDE.md#troubleshooting--faq)** for common error codes and solutions.

---

## Building from Source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows:

```powershell
# Framework-dependent single-file exes (fast, tiny, requires .NET 10 runtime)
.\build.ps1

# Trimmed self-contained single-file exes (no runtime or C++ Build Tools required)
.\build.ps1 -SelfContained

# NativeAOT native binaries (requires VS C++ Build Tools; used by GitHub Releases)
.\build.ps1 -NativeAot
```

If PowerShell blocks local scripts on your machine, invoke the build script with:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Run tests directly:

```powershell
dotnet test --solution dispctl.sln --configuration Release
```

---

## License

[MIT](LICENSE)
