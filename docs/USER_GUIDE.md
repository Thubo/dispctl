# dispctl User Guide

A practical, step-by-step guide to installing, configuring, and using **dispctl** on Windows 10 and Windows 11.

---

## Table of Contents

- [Requirements & Installation](#requirements--installation)
- [Step-by-Step Walkthrough](#step-by-step-walkthrough)
- [`dispctl.exe`, `dispctlw.exe`, and `dispctl-tray.exe`](#dispctlexe-dispctlwexe-and-dispctl-trayexe)
- [Common Recipes](#common-recipes)
- [`profiles.json` Reference](#profilesjson-reference)
- [Troubleshooting & FAQ](#troubleshooting--faq)
- [Uninstalling](#uninstalling)

---

## Requirements & Installation

### Requirements
- **Windows 10 or Windows 11 (64-bit / x64)**
- **No .NET install required** when using the self-contained `.zip` from GitHub Releases. *(If you build from source without `-SelfContained`, the .NET 8 Runtime is required.)*

### Installing with WinGet *(once published)*

```powershell
winget install <Publisher>.dispctl
```

WinGet automatically adds `dispctl`, `dispctlw`, and `dispctl-tray` to your `PATH`, handles clean upgrades (`winget upgrade`), and keeps taskbar shortcuts created by `dispctl shortcut` working across upgrades.

### Installing from GitHub Releases (portable `.zip`)

1. Download the latest `dispctl-v*-win-x64.zip` from the repository's **Releases** page.
2. *(Optional)* Verify the checksum against the companion `.sha256` file:
   ```powershell
   Get-FileHash .\dispctl-v0.2.0-win-x64.zip -Algorithm SHA256
   ```
3. Unzip it into a permanent folder — avoid leaving it in `Downloads` so shortcuts never break. A good default is `%LOCALAPPDATA%\dispctl\bin`:
   ```powershell
   $installDir = "$env:LOCALAPPDATA\dispctl\bin"
   New-Item -ItemType Directory -Path $installDir -Force | Out-Null
   Expand-Archive .\dispctl-v0.2.0-win-x64.zip -DestinationPath $installDir -Force
   ```
4. *(Optional)* Add that folder to your **User `PATH`** so you can run `dispctl` from any terminal without typing the full path:
   - **PowerShell:**
     ```powershell
     $installDir = "$env:LOCALAPPDATA\dispctl\bin"
     $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
     if ($userPath -notlike "*$installDir*") {
         [Environment]::SetEnvironmentVariable('Path', "$userPath;$installDir", 'User')
     }
     ```
     Open a new terminal window for the change to take effect.
   - **Windows UI:** Press `Win`, search **Edit environment variables for your account**, select `Path` → **Edit** → **New**, paste `%LOCALAPPDATA%\dispctl\bin`, and click **OK**.

### Portable Mode

If you want `dispctl` to keep everything inside one folder (for example on a USB drive or synced folder), place an empty or existing `profiles.json` in the **same folder as `dispctl.exe`**. When present, it takes priority over `%APPDATA%\dispctl\profiles.json`.

### Windows SmartScreen Notice

Prebuilt release binaries are currently unsigned. The first time you run `dispctl.exe` or `dispctlw.exe` downloaded from the internet, Windows may show a blue *"Windows protected your PC"* SmartScreen prompt. Click **More info → Run anyway**, or build the binaries yourself from source using `.\build.ps1`.

---

## Step-by-Step Walkthrough

You don't need to edit any JSON files to get started.

### 1. Check your detected displays

```powershell
dispctl list
```

`dispctl` shows every display Windows CCD knows about — including monitors that are currently **detached** (disabled in Display Settings) and virtual display drivers.

```text
ACME-27Q (active, primary)
  GDI   : \\.\DISPLAY1
  EDID  : AAA1:1001
  Mode  : 2560x1440 @ 143.98 Hz  pos=(0,0)  rot=0deg
  Path  : \\?\DISPLAY#AAA1001#0&00000000&0&UID101#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
BETA-24F (active)
  GDI   : \\.\DISPLAY2
  EDID  : BBB2:2002
  Mode  : 1920x1080 @ 59.94 Hz  pos=(2560,0)  rot=0deg
  Path  : \\?\DISPLAY#BBB2002#0&00000000&0&UID102#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
```

### 2. Snapshot your first layout

Arrange your screens however you like in **Windows Settings → System → Display** (resolution, refresh rate, primary monitor, stacking/side-by-side layout), then run:

```powershell
dispctl save work
```

This creates (or updates) `%APPDATA%\dispctl\profiles.json` with your active monitors, their hardware IDs, and their exact layout.

### 3. Snapshot a second layout

Switch Windows Display Settings to your other layout (for example, disabling your secondary monitor and setting your gaming monitor to 120 Hz), then run:

```powershell
dispctl save gaming
```

You can inspect all saved profiles anytime with:

```powershell
dispctl profiles
```

### 4. Preview safely with `--dry-run`, then switch

`--dry-run` asks Windows CCD to validate the requested layout (`SDC_VALIDATE`) **without changing anything on your screens**:

```powershell
dispctl apply work --dry-run
```

If validation succeeds, switch for real:

```powershell
dispctl apply work
dispctl apply gaming
```

### 5. Create silent shortcuts for your Desktop or Taskbar

```powershell
dispctl shortcut work --name "Work Mode"
dispctl shortcut gaming --name "Gaming Mode" --icon "C:\Icons\gaming.ico"
```

You can pass either a `.ico` file path or a Windows resource DLL with an index (e.g. `--icon "%SystemRoot%\System32\imageres.dll,109"` or `--icon shell32.dll,15`) so pinned taskbar icons are visually distinct.

### Safety Net: Auto-Revert with `--confirm`

Pass `--confirm` (default 15 seconds) or `--confirm 10` (1–120 seconds) when testing a risky profile or refresh rate:

```powershell
dispctl apply gaming --confirm 15
```

- In `dispctl.exe`, press **`Y`** / **`Enter`** to keep or **`N`** / **`Esc`** to revert immediately.
- In `dispctlw.exe` (shortcuts), a topmost timed dialog asks whether to keep the changes.
- If you do nothing (or decline), `dispctl` automatically rolls back to your previous active display configuration and exits with code `3`.

This places `.lnk` files on your Desktop pointing to `dispctlw.exe` (no console window flash). To pin one to your taskbar:

1. Right-click the `.lnk` file on your Desktop.
2. Click **Show more options** (Windows 11) → **Pin to taskbar**.
3. You can delete the Desktop copy afterward if you prefer — Windows keeps its own pinned copy.

---

## `dispctl.exe`, `dispctlw.exe`, and `dispctl-tray.exe`

All three binaries share the exact same engine, but serve different purposes:

| Binary | Type | Use Case | Output / Errors |
| --- | --- | --- | --- |
| `dispctl.exe` | Console CLI | Terminals, PowerShell scripts, CI/automation | Prints structured text (or `--json`) to stdout/stderr with exit codes `0`, `1`, `2`, `3`. |
| `dispctlw.exe` | Windowless GUI (`WinExe`) | Desktop shortcuts, Taskbar pins, Stream Deck, hotkeys | Runs silently with zero console flash. Logs the last run to `%LOCALAPPDATA%\dispctl\last_run.log` and shows a Windows error dialog **only** if something fails. |
| `dispctl-tray.exe` | System tray app (`WinExe`) | One-click profile switching from the Windows notification area | Lists saved profiles dynamically with a checkmark on the active match, optional **Confirm Mode (15s auto-revert)**, quick links to `profiles.json` / `last_run.log`, **Save Debug Dump**, **Debug Log Mode**, and a per-user **Start with Windows** toggle. Supports `--config <path>`, `--verbose`, and `--log <path>`. |

### Using the System Tray Picker

1. Run `dispctl-tray.exe` (or `dispctl-tray.exe --config "C:\Configs\my-displays.json"`).
2. Left- or right-click the monitor icon in the Windows notification area.
3. Click any saved profile to switch immediately (enable **Confirm Mode** first if you want a 15-second auto-revert safety prompt).
4. Check **Start with Windows** to register a per-user entry under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` — no administrator rights required. Uncheck it anytime to remove the entry.

`dispctl-tray.exe` is single-instance (launching it twice won't duplicate icons) and automatically restores its tray icon if Windows Explorer restarts.

---

## Common Recipes

### Ad-hoc tweaks without a profile (`dispctl set`)

You can match a monitor by profile alias, friendly name substring, wildcard (`*` / `?`), EDID, `devicePath`, or GDI device name:

```powershell
# Change refresh rate on a monitor
dispctl set --monitor "ACME-27Q" --refresh 120

# Change resolution and refresh rate together
dispctl set --monitor "ACME-27Q" --res 2560x1440 --refresh 60

# Rotate a secondary display to portrait (0, 90, 180, or 270)
dispctl set --monitor "BETA-24F" --rotation 90

# Make a monitor primary and place it at a new position
dispctl set --monitor "ACME-27Q" --primary --pos 0,0

# Disable or re-enable a monitor (keeps all other active displays as-is)
dispctl set --monitor "BETA-24F" --disable
dispctl set --monitor "BETA-24F" --enable

# Toggle HDR on/off and set Windows DPI scaling
dispctl set --monitor "ACME-27Q" --hdr on --scale 125%
dispctl set --monitor "ACME-27Q" --hdr off --scale 100%
```

Add `--dry-run` to any `set` command to validate before applying. Both `--option value` and `--option=value` syntax are supported.

### Keeping vs. disabling unlisted monitors

Each profile has an `"unlisted"` setting in `profiles.json`:

- `"unlisted": "disable"` *(default)* — Any active monitor or virtual display driver **not** listed in the profile is detached cleanly in the same atomic update.
- `"unlisted": "keep"` — Unlisted active monitors (e.g. a virtual display or TV you toggle separately) are left enabled where they are.

### Scripting & automation (`--json` and exit codes)

Parse live display info cleanly in PowerShell:

```powershell
$displays = dispctl list --json | ConvertFrom-Json
$displays | Where-Object isActive | Format-Table friendlyName, width, height, refreshHz, isPrimary
```

Exit codes returned by both `dispctl.exe` and `dispctlw.exe`:
- `0` — Success
- `1` — Runtime / Win32 display driver error
- `2` — Invalid arguments, unknown flag, missing profile, or blocked zero-display plan
- `3` — Reverted (changes applied with `--confirm` were declined or timed out and rolled back cleanly)

### Keyboard shortcuts & Stream Deck

- **Windows hotkey:** Right-click any shortcut created by `dispctl shortcut` → **Properties** → click **Shortcut key** → press a combo like `Ctrl+Alt+1` → **OK**.
- **Stream Deck / AutoHotkey:** Point the action directly at `dispctlw.exe` with arguments such as `apply gaming` (zero console flash).
- **Custom output folder or config:**
  ```powershell
  dispctl shortcut gaming --out "C:\Shortcuts" --name "Gaming 120Hz" --config "C:\Configs\my-displays.json"
  ```

---

## `profiles.json` Reference

### Config lookup order

`dispctl` resolves `profiles.json` in this exact order:

1. Explicit `--config <path>` argument
2. `./profiles.json` in the same directory as `dispctl.exe` *(portable mode)*
3. `%APPDATA%\dispctl\profiles.json` *(default)*

### Example file

```json
{
  "version": 1,
  "monitors": {
    "main": {
      "name": "ACME-27Q",
      "edid": "AAA1:1001",
      "devicePath": "\\\\?\\DISPLAY#AAA1001#..."
    },
    "side": {
      "name": "BETA-24F",
      "edid": "BBB2:2002",
      "devicePath": "\\\\?\\DISPLAY#BBB2002#..."
    }
  },
  "profiles": {
    "my_config": {
      "unlisted": "disable",
      "displays": [
        { "monitor": "main", "width": 2560, "height": 1440, "refreshHz": 144, "x": 0,    "y": 0, "primary": true },
        { "monitor": "side", "width": 1920, "height": 1080, "refreshHz": 60,  "x": 2560, "y": 0, "primary": false }
      ]
    }
  }
}
```

### `monitors` fields (alias matching)

`dispctl` matches monitors using this 4-tier priority order and never assigns the same physical display twice:

| Field | Priority | Description |
| --- | --- | --- |
| `devicePath` | 1 | Exact Windows display device path. Uniquely distinguishes **identical dual monitors** plugged into different ports. |
| `edid` | 2 | Hex `MANUFACTURER:PRODUCT` ID (e.g. `AAA1:1001`). |
| `connectorInstance` | 2 (tie-breaker) | Optional port number used when multiple monitors share the same `edid`. |
| `name` | 3 | Case-insensitive friendly monitor name; supports `*` and `?` wildcards or plain substring matching. |
| `gdiDevice` | 4 | Exact GDI name fallback (e.g. `\\.\DISPLAY1`). Least stable because Windows can renumber these. |

### `displays` fields

| Field | Required | Description |
| --- | --- | --- |
| `monitor` | Yes | A key from `monitors` **or** a direct selector (friendly name, wildcard, EDID, `devicePath`, or GDI name). |
| `width` / `height` | No | Resolution in pixels (must be `> 0`). If omitted, reuses the display's current active resolution. |
| `refreshHz` | No | Target refresh rate in Hz (`> 0` and `<= 1000`). If omitted, keeps the current active refresh rate. |
| `x` / `y` | No | Desktop position in pixels (see coordinate rules below). |
| `primary` | No | `true` to mark this display as the Windows primary monitor. |
| `rotation` | No | Clockwise rotation in degrees: `0`, `90`, `180`, or `270`. |
| `hdr` | No | Optional per-monitor HDR state (`true` = on, `false` = off). |
| `scale` | No | Optional Windows DPI scaling percentage (`100`, `125`, `150`, `175`, `200`, ... `500`). |

### Coordinates & Primary Display Normalization

Windows always places the **primary display at `(0, 0)`**:
- **Right** of primary: positive `x` (e.g. `x: 2560, y: 0`)
- **Left** of primary: negative `x` (e.g. `x: -1920, y: 0`)
- **Below** primary: positive `y` (e.g. `x: 0, y: 1080`)
- **Above** primary: negative `y` (e.g. `x: 0, y: -1080`)

If you mark a display with `"primary": true` at a non-zero coordinate, `dispctl` automatically shifts **all** displays so the primary sits at `(0, 0)` while preserving their relative arrangement.

### Fractional Refresh Rates

Many monitors report NTSC/fractional timings such as `59.94 Hz` or `119.98 Hz`. You can simply write `"refreshHz": 60` or `"refreshHz": 120` — `dispctl` preserves exact fractional timings within ±1 Hz and dynamically verifies the applied rate afterward.

---

## Troubleshooting & FAQ

### Filing a Bug Report / Debug Dump & Logging

When reporting an issue on GitHub or diagnosing why a monitor/refresh rate/HDR/DPI change failed:

1. **Capture a full diagnostic snapshot** (read-only — never changes your displays):
   ```powershell
   dispctl diag --out dispctl-diag.txt
   ```
   Pass `--json` for structured output. The report includes your Windows version, runtime, active/detached displays, `profiles.json` summary, raw CCD paths/modes, HDR/DPI query return codes, supported GDI modes, and the tail of `last_run.log`. User profile paths (`%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`) are automatically masked as `<LOCALAPPDATA>`, `<APPDATA>`, and `<USERPROFILE>` so your username is not exposed.

2. **Reproduce a failing command with verbose trace logging**:
   ```powershell
   dispctl apply work --verbose --log debug.log
   ```
   - `--verbose` writes detailed `[+ms]` CCD and planning trace lines to **stderr** (stdout stays clean for `--json`).
   - `--log <path>` appends a timestamped session block (OS, version, args, trace, output, error, exit code, elapsed ms) to `<path>`.

3. **From the System Tray (`dispctl-tray.exe`)**:
   - Click **Save Debug Dump** to generate `%LOCALAPPDATA%\dispctl\dispctl-diag-<timestamp>.txt` and open it immediately.
   - Toggle **Debug Log Mode** (or launch with `dispctl-tray.exe --verbose` / `--log <path>`) to append lifecycle events and profile switches to `%LOCALAPPDATA%\dispctl\debug.log`.

`dispctlw.exe` (taskbar/desktop shortcuts) automatically includes the debug trace and elapsed time in `%LOCALAPPDATA%\dispctl\last_run.log` on every run.

### A taskbar shortcut failed — how do I see what happened?
`dispctlw.exe` pops up an error dialog and writes the full details to:
```text
%LOCALAPPDATA%\dispctl\last_run.log
```
You can also reproduce it in a terminal using `dispctl apply <profile> --dry-run`.

### A monitor wasn't matched or says "skipped"
- Make sure the monitor is physically connected and powered on.
- Run `dispctl list` to check its current `devicePath` and `edid`. If you moved it to a different GPU port or replaced a cable/monitor, re-run `dispctl save <profile>` to update `profiles.json`.

### "Refusing to apply: zero matched displays would remain active"
This safety guard prevents you from accidentally disabling every monitor and ending up with a blank screen. Fix the monitor match in `profiles.json` — only pass `--force` if you explicitly intend to override the guard.

### Common Win32 CCD Error Codes
| Code | Meaning | What to try |
| --- | --- | --- |
| `5` | Access denied | Desktop is locked, a UAC prompt is active, or the command ran in a non-interactive session. |
| `31` | Driver failed to apply configuration | The GPU rejected that combination of resolution, refresh rate, or topology. Run `dispctl apply <profile> --dry-run` and check supported rates in Windows Display Settings. |
| `50` | Not supported | Requested mode/feature isn't supported by the driver or display. |
| `87` | Invalid parameter | Check coordinates, rotation, or refresh rate values in `profiles.json`. |

### Unknown option error (e.g. `--dryrun`)
`dispctl` strictly rejects typos and unexpected flags with exit code `2` rather than silently ignoring them. Check `dispctl --help` for exact flag names (e.g. `--dry-run`).

### Why does my taskbar icon keep running an old profile?
When you pin a `.lnk` file to the Windows taskbar, Windows makes a copy of it. If you recreate or rename a shortcut, unpin the old taskbar icon and pin the new one.

---

## Uninstalling

1. Delete your install folder (e.g. `%LOCALAPPDATA%\dispctl\bin`).
2. Delete your profiles and log folder if you don't want to keep them:
   - `%APPDATA%\dispctl` *(contains `profiles.json`)*
   - `%LOCALAPPDATA%\dispctl` *(contains `last_run.log`)*
3. If you added `%LOCALAPPDATA%\dispctl\bin` to your User `PATH`, remove that entry in **Edit environment variables for your account**.
4. Unpin any `dispctl` shortcuts from your Taskbar, delete any `.lnk` files from your Desktop, and (if enabled) uncheck **Start with Windows** in `dispctl-tray.exe` before deleting the folder.
