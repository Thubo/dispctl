# Publishing `dispctl` to WinGet

This guide walks through submitting `dispctl` to Microsoft's official Windows Package Manager repository (`microsoft/winget-pkgs`) so anyone can install it with:

```powershell
winget install <YourGitHubHandle>.dispctl
```

`dispctl` ships **both** a per-user Inno Setup installer (`dispctl-v0.3.2-win-x64-setup.exe`, default for WinGet so users get an automatic Start Menu shortcut and immediate `Win + R` support) **and** a single-file portable `.zip` (`dispctl-v0.3.2-win-x64.zip`).

---

## 1. Publish a GitHub Release First

WinGet downloads the release zip directly from GitHub Releases.

1. Push your repo to GitHub (`main` branch).
2. Tag and push a release version matching `<Version>` in `Directory.Build.props`:
   ```powershell
   git tag v0.3.2
   git push origin v0.3.2
   ```
3. Wait for [`.github/workflows/release.yml`](../.github/workflows/release.yml) to finish. It builds true single-file NativeAOT `dispctl.exe`, `dispctlw.exe`, and `dispctl-tray.exe`, runs all unit tests, compiles the per-user Inno Setup installer `dispctl-v0.3.2-win-x64-setup.exe`, packages `dispctl-v0.3.2-win-x64.zip`, and attaches both `.sha256` checksum files to the GitHub Release.
4. Copy the 64-character hex hash from `dispctl-v0.3.2-win-x64-setup.exe.sha256` (or the `.zip.sha256` if publishing a portable manifest).

---

## 2. Generate the WinGet Manifests

Run the included generator script from the repository root:

```powershell
.\packaging\winget\New-WingetManifest.ps1 `
    -Publisher YourGitHubHandle `
    -GitHubRepo yourgithubhandle/dispctl `
    -Sha256 <64-char-hex-hash>
```

*(Defaults to `-InstallerType inno` for `Setup.exe` and `-SchemaVersion 1.28.0`; pass `-InstallerType zip` for the portable `.zip`. It automatically reads `<Version>` from `Directory.Build.props`, or you can pass `-Version 0.3.2` explicitly.)*

This creates the 3 required **WinGet schema 1.28.0** files under `packaging\winget\out\YourGitHubHandle.dispctl\0.3.2\`:
- `YourGitHubHandle.dispctl.yaml` (version manifest)
- `YourGitHubHandle.dispctl.locale.en-US.yaml` (metadata/description)
- `YourGitHubHandle.dispctl.installer.yaml` (download URL, SHA256, and installer/command definitions for `dispctl`, `dispctlw`, and `dispctl-tray`)

---

## 3. Validate & Test Locally

Validate the generated YAML against WinGet's strict schema checker:

```powershell
winget validate --manifest "packaging\winget\out\YourGitHubHandle.dispctl\0.3.2"
```

*(Optional)* Test installing from your local manifest before opening a PR:

```powershell
winget settings --enable LocalManifestFiles
winget install --manifest "packaging\winget\out\YourGitHubHandle.dispctl\0.3.2"
dispctl list
winget uninstall YourGitHubHandle.dispctl
winget settings --disable LocalManifestFiles
```

---

## 4. Submit to `microsoft/winget-pkgs`

1. Fork [`microsoft/winget-pkgs`](https://github.com/microsoft/winget-pkgs) on GitHub.
2. Copy the generated folder into your fork at:
   ```text
   manifests/<first-letter-lowercase>/<Publisher>/dispctl/<Version>/
   ```
   For example, for `Acme.dispctl` version `0.3.2`:
   ```text
   manifests/a/Acme/dispctl/0.3.2/
   ```
3. Commit, push to your fork, and open a Pull Request against `microsoft/winget-pkgs`.
4. Microsoft's automated validation bots will test your download URL, hash, install, and uninstall, then merge it (typically within hours to a day).

> **Tip:** Once you have your first version merged, you can also use Microsoft's official `wingetcreate` CLI (`winget install Microsoft.WingetCreate`) to submit updates interactively.

---

## 5. Optional: Automate Future Releases

Once your first PR is merged into `microsoft/winget-pkgs`, you can automate every future version bump by adding `.github/workflows/winget-releaser.yml`:

1. Create a **classic** GitHub Personal Access Token (PAT) with `public_repo` scope.
2. Add it to your repository secrets as `WINGET_TOKEN`.
3. Save this workflow:

```yaml
name: Publish to WinGet

on:
  release:
    types: [published]

jobs:
  winget:
    runs-on: ubuntu-latest
    steps:
      - uses: vedantmgoyal9/winget-releaser@v2
        with:
          identifier: 'YourGitHubHandle.dispctl'
          token: ${{ secrets.WINGET_TOKEN }}
```

---

## Why WinGet Upgrades Don't Break Shortcuts or Startup

When `dispctl` detects that it is running from a WinGet package folder (`...\Microsoft\WinGet\Packages\...`), both `dispctl shortcut` (`dispctlw.exe`) and `dispctl-tray.exe`'s **Start with Windows** toggle automatically point to the stable symlinks under `%LOCALAPPDATA%\Microsoft\WinGet\Links\` instead of the versioned package folder. That way, pinned taskbar shortcuts and startup entries continue working seamlessly after `winget upgrade`.
