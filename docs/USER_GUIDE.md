# dispctl User Guide

A practical, step-by-step guide to installing, configuring, and using **dispctl** on Windows 10 and Windows 11.

---

## Table of Contents

- [Requirements & Installation](#requirements--installation)
- [Step-by-Step Walkthrough](#step-by-step-walkthrough)
- [Comparing the Three Executables](#comparing-the-three-executables)
- [Common Recipes](#common-recipes)
- [`profiles.json` Reference](#profilesjson-reference)
- [Troubleshooting & FAQ](#troubleshooting--faq)
- [Uninstalling](#uninstalling)

---

## Requirements & Installation

### Requirements
- **Windows 10 or Windows 11 (64-bit / x64)**
- **No .NET install required** when using the standalone **NativeAOT** `.zip` from GitHub Releases. *(If you build from source without `-SelfContained` or `-NativeAot`, the .NET 10 Runtime is required.)*

### Installing with WinGet *(once published)*

```powershell
winget install <Publisher>.dispctl
```

WinGet automatically adds `dispctl`, `dispctlw`, and `dispctl-tray` to your `PATH`, handles clean upgrades (`winget upgrade`), and keeps taskbar shortcuts and tray startup entries working across upgrades.

### Installing with the Per-User Installer (`Setup.exe`)

1. Download the latest `dispctl-v0.3.2-win-x64-setup.exe` from the repository's **Releases** page.
2. Run the installer — **no administrator rights or .NET install required**.
   - Installs to `%LOCALAPPDATA%\dispctl\bin`.
   - Adds a **Start Menu → `dispctl`** shortcut so you can launch the tray picker immediately without a terminal.
   - Adds `dispctl` to your User `PATH` (checked by default) and notifies Windows Explorer immediately so `Win + R` works right away.
   - Enables **Start dispctl in the system tray when I sign in** by default (can be unchecked during setup or toggled anytime in the tray menu).

### Installing from GitHub Releases (portable `.zip`)

1. Download the latest `dispctl-v*-win-x64.zip` from the repository's **Releases** page.
2. *(Optional)* Verify the checksum against the companion `.sha256` file:
   ```powershell
   Get-FileHash .\dispctl-v0.3.2-win-x64.zip -Algorithm SHA256
   ```
3. Unzip it into a permanent folder — avoid leaving it in `Downloads` so shortcuts never break. A good default is `%LOCALAPPDATA%\dispctl\bin`:
   ```powershell
   $installDir = "$env:LOCALAPPDATA\dispctl\bin"
   New-Item -ItemType Directory -Path $installDir -Force | Out-Null
   Expand-Archive .\dispctl-v0.3.2-win-x64.zip -DestinationPath $installDir -Force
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

Prebuilt release binaries are currently unsigned. The first time you run `dispctl.exe`, `dispctlw.exe`, or `dispctl-tray.exe` downloaded from the internet, Windows may show a blue *"Windows protected your PC"* SmartScreen prompt. Click **More info → Run anyway**, or build the binaries yourself from source using `.\build.ps1`.

---

## Step-by-Step Walkthrough

You do not need to edit any JSON files to get started.

### 1. Check your detected displays

```powershell
dispctl list
```

`dispctl` shows every display Windows CCD knows about — including monitors that are currently **detached** (disabled in Display Settings) and virtual display drivers.

```text
ACME-27Q (active, primary)
  GDI   : \\.\DISPLAY1
  EDID  : AAA1:1001
  Mode  : 2560x1440 @ 143.98 Hz  pos=(0,0)  rot=0deg  scale=100%  hdr=off
  Path  : \\?\DISPLAY#AAA1001#0&00000000&0&UID101#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
BETA-24F (active)
  GDI   : \\.\DISPLAY2
  EDID  : BBB2:2002
  Mode  : 1920x1080 @ 59.94 Hz  pos=(2560,0)  rot=0deg  scale=100%
  Path  : \\?\DISPLAY#BBB2002#0&00000000&0&UID102#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
```

### 2. Snapshot your first layout

Arrange your screens however you like in **Windows Settings → System → Display** (resolution, refresh rate, primary monitor, stacking/side-by-side layout, HDR, and DPI scaling), then run:

```powershell
dispctl save my_config
```

This creates (or updates) `%APPDATA%\dispctl\profiles.json` with your active monitors, their hardware IDs, exact positions, HDR state (when supported), and DPI scaling percentage.

### 3. Snapshot a second layout

Switch Windows Display Settings to your other layout (for example, disabling your secondary monitor and keeping only your primary screen active), then run:

```powershell
dispctl save single_monitor
```

You can inspect all saved profiles anytime with:

```powershell
dispctl profiles
```

You can also remove a saved profile from the CLI anytime with `dispctl delete <profile>` (or from **Delete Profile** in `dispctl-tray.exe`).

### 4. Preview safely with `--dry-run` and `--confirm`, then switch

`--dry-run` asks Windows CCD to validate the requested layout (`SDC_VALIDATE`) **without changing anything on your screens**:

```powershell
dispctl apply my_config --dry-run
```

If validation succeeds, switch for real:

```powershell
dispctl apply my_config
dispctl apply single_monitor
```

When testing a new refresh rate, resolution, or HDR setting, add `--confirm` (default **15 seconds**, or pass `1`–`120` seconds):

```powershell
dispctl apply single_monitor --confirm 15
```

- In **`dispctl.exe`**, press **`Y`** / **`Enter`** to keep or **`N`** / **`Esc`** to revert immediately.
- In **`dispctlw.exe`** and **`dispctl-tray.exe`**, a topmost timed confirmation dialog asks whether to keep the changes.
- If you do nothing (or decline), `dispctl` automatically rolls back to your previous active display configuration and exits with code **`3`**.

### 5. Create silent shortcuts for your Desktop or Taskbar

```powershell
dispctl shortcut my_config --name "My Config"
dispctl shortcut single_monitor --name "Single Monitor" --icon "C:\Icons\monitor.ico"
```

This places `.lnk` files on your Desktop pointing to `dispctlw.exe` (no console window flash). You can pass either a `.ico` file path or a Windows resource DLL with an index (e.g. `--icon "%SystemRoot%\System32\imageres.dll,109"` or `--icon shell32.dll,15`) so pinned taskbar icons are visually distinct.

To pin a shortcut to your taskbar:

1. Right-click the `.lnk` file on your Desktop.
2. Click **Show more options** (Windows 11) → **Pin to taskbar**.
3. You can delete the Desktop copy afterward if you prefer — Windows keeps its own pinned copy.

### 6. Or use the System Tray Quick-Picker

Run `dispctl-tray.exe` (or `dispctl-tray.exe --config "C:\Configs\my-displays.json"`) to switch profiles straight from the Windows notification area without creating shortcuts. See [Using the System Tray Picker](#using-the-system-tray-picker) below for details.

---

## Comparing the Three Executables

All three binaries share the exact same engine, but serve different workflows:

| Binary | Type | Use Case | Output / Errors |
| --- | --- | --- | --- |
| `dispctl.exe` | Console CLI | Terminals, PowerShell scripts, CI/automation | Prints structured text (or `--json`) to stdout and debug traces (`--verbose`) to stderr. Exit codes `0`–`3`. |
| `dispctlw.exe` | Windowless GUI (`WinExe`) | Desktop shortcuts, Taskbar pins, Stream Deck, hotkeys | Runs silently with zero console flash. Logs every run (including debug trace and elapsed ms) to `%LOCALAPPDATA%\dispctl\last_run.log` and shows a popup **only** if something fails. |
| `dispctl-tray.exe` | System tray app (`WinExe`) | Zero-terminal profile management & one-click switching | Lists saved profiles (active checkmark), **Save Current Layout...**, **Inspect / Edit Current Profile...**, **Edit / Update / Delete Profile** (with live validation and **Save & Apply**), **Create Desktop Shortcut**, **Start Menu Shortcut**, **Start with Windows**, **Confirm Mode (15s auto-revert)**, quick links to `profiles.json` / `last_run.log`, **Save Debug Dump**, and **Debug Log Mode**. Supports `--config <path>`, `--verbose`, and `--log <path>`. |

### Using the System Tray Picker (Zero-Terminal Workflow)

1. Launch **dispctl** from the Start Menu (or run `dispctl-tray.exe`, optionally with `--config "C:\Configs\my-displays.json"`).
2. Left- or right-click the monitor icon in the Windows notification area.
3. Arrange your monitors in Windows Display Settings, then click **Save Current Layout...** to save your first profile (no terminal needed).
4. Click any saved profile to switch immediately (enable **Confirm Mode** first if you want a 15-second auto-revert safety prompt).
5. Use **Inspect / Edit Current Profile...** (or the **Edit Profile** submenu) to view or manually tweak a profile's JSON with live validation and one-click **Save & Apply**, or use **Update Profile**, **Delete Profile**, and **Create Desktop Shortcut** to manage layouts and create silent `.lnk` shortcuts for pinning to your taskbar.
6. Check **Start with Windows** (per-user `HKCU\...\Run` entry, no admin required) and/or **Start Menu Shortcut** (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\dispctl.lnk`).

`dispctl-tray.exe` is single-instance (launching `dispctl` again opens the running instance's menu instead of duplicating icons) and automatically restores its tray icon if Windows Explorer restarts. On Windows 11, it promotes its tray icon to visible on the taskbar by default on first run without overriding your choice if you later hide it. For safety, **Open profiles.json**, **Open last_run.log**, and **Save Debug Dump** only open `.json`, `.txt`, and `.log` files with Windows's default shell handler; any other file extension is opened safely in Notepad.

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

Add `--dry-run` to validate before applying, or `--confirm 15` for automatic rollback if you do not confirm. Both `--option value` and `--option=value` syntax are supported.

### Keeping vs. disabling unlisted monitors

Each profile has an `"unlisted"` setting in `profiles.json`:

- `"unlisted": "disable"` *(default)* — Any active monitor or virtual display driver **not** listed in the profile is detached cleanly in the same atomic update.
- `"unlisted": "keep"` — Unlisted active monitors (e.g. a virtual display or TV you toggle separately) are left enabled where they are.

### Scripting & automation (`--json` and exit codes)

Parse live display info cleanly in both Windows PowerShell 5.1 and PowerShell 7+:

```powershell
$displays = dispctl list --json | Out-String | ConvertFrom-Json
$displays | Where-Object isActive | Format-Table friendlyName, width, height, refreshHz, isPrimary, scalePercent, hdrEnabled
```

Exit codes returned by `dispctl.exe` and `dispctlw.exe`:
- `0` — Success
- `1` — Runtime / Win32 display driver error
- `2` — Invalid arguments, unknown flag, missing profile, or blocked zero-display plan
- `3` — Reverted (changes applied with `--confirm` were declined or timed out and rolled back cleanly)

### Keyboard shortcuts & Stream Deck

- **Windows hotkey:** Right-click any shortcut created by `dispctl shortcut` → **Properties** → click **Shortcut key** → press a combo like `Ctrl+Alt+1` → **OK**.
- **Stream Deck / AutoHotkey:** Point the action directly at `dispctlw.exe` with arguments such as `apply my_config` (zero console flash).
- **Custom output folder or config:**
  ```powershell
  dispctl shortcut my_config --out "C:\Shortcuts" --name "My Config" --config "C:\Configs\my-displays.json"
  ```

---

## `profiles.json` Reference

### Config lookup order

`dispctl` resolves `profiles.json` in this exact order:

1. Explicit `--config <path>` argument
2. `./profiles.json` in the same directory as the executable *(portable mode)*
3. `%APPDATA%\dispctl\profiles.json` *(default)*

### Example file

See [`examples/profiles.example.json`](../examples/profiles.example.json) for the full starter file:

```json
{
  "version": 1,
  "monitors": {
    "main": {
      "name": "Example Primary Monitor"
    },
    "secondary": {
      "name": "Example Secondary Monitor"
    }
  },
  "profiles": {
    "my_config": {
      "unlisted": "disable",
      "displays": [
        { "monitor": "main",      "width": 2560, "height": 1440, "refreshHz": 144, "x": 0,    "y": 0, "primary": true,  "scale": 100, "hdr": false },
        { "monitor": "secondary", "width": 1920, "height": 1080, "refreshHz": 60,  "x": 2560, "y": 0, "primary": false, "scale": 100 }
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

When reporting an issue on GitHub or diagnosing why a monitor, refresh rate, HDR, or DPI change failed:

1. **Check the last silent launcher/tray run**:
   `dispctlw.exe` and `dispctl-tray.exe` automatically write the last execution result (including full debug trace and elapsed time) to:
   ```text
   %LOCALAPPDATA%\dispctl\last_run.log
   ```
2. **Capture a full diagnostic snapshot** (read-only — never changes your displays):
   ```powershell
   dispctl diag --out dispctl-diag.txt
   ```
   Pass `--json` for structured output. The report includes your Windows version, runtime, active/detached displays, `profiles.json` summary, raw CCD paths/modes, HDR/DPI query return codes, supported GDI modes, DXGI output mode counts (to flag DirectX/DXGI mode-enumeration mismatches), and the tail of `last_run.log`. User profile paths (`%LOCALAPPDATA%`, `%APPDATA%`, `%USERPROFILE%`) are automatically masked as `<LOCALAPPDATA>`, `<APPDATA>`, and `<USERPROFILE>` so your username is not exposed.
3. **Reproduce a failing command with verbose trace logging**:
   ```powershell
   dispctl apply my_config --verbose --log debug.log
   ```
   - `--verbose` writes `[+ms]` CCD and planning trace lines to **stderr** (stdout stays clean for `--json`).
   - `--log <path>` appends a timestamped session block (OS, version, args, trace, output, error, exit code, elapsed ms) to `<path>`.
4. **From the System Tray (`dispctl-tray.exe`)**:
   - Click **Save Debug Dump** to generate `%LOCALAPPDATA%\dispctl\dispctl-diag-<timestamp>.txt` and open it immediately.
   - Toggle **Debug Log Mode** (or launch with `dispctl-tray.exe --verbose` / `--log <path>`) to append lifecycle events and profile switches to `%LOCALAPPDATA%\dispctl\debug.log`.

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

1. If `dispctl-tray.exe` is running, open its tray menu, uncheck **Start with Windows**, and click **Exit** so the executable is not locked.
2. Uninstall with WinGet (`winget uninstall <Publisher>.dispctl`), **or** delete your portable install folder (e.g. `%LOCALAPPDATA%\dispctl\bin`).
3. *(Optional)* Delete your saved profiles and logs:
   - `%APPDATA%\dispctl` *(contains `profiles.json`)*
   - `%LOCALAPPDATA%\dispctl` *(contains `last_run.log`, `debug.log`, and `dispctl-diag-*.txt`)*
4. If you added `%LOCALAPPDATA%\dispctl\bin` to your User `PATH`, remove that entry in **Edit environment variables for your account**, and unpin/delete any `dispctl` shortcuts from your Taskbar and Desktop.
