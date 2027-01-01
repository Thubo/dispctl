param(
    [Parameter(Mandatory)]
    [string]$Publisher,

    [Parameter(Mandatory)]
    [string]$GitHubRepo,

    [string]$Version,

    [Parameter(Mandatory)]
    [string]$Sha256,

    [ValidateSet('inno', 'zip')]
    [string]$InstallerType = 'inno',

    [string]$SchemaVersion = '1.28.0',

    [string]$ReleaseDate = (Get-Date -Format 'yyyy-MM-dd'),

    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'

if ($Publisher -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]*$') {
    throw "Invalid Publisher '$Publisher'. Use letters, digits, dots, or hyphens (e.g. your GitHub username)."
}

if ($GitHubRepo -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') {
    throw "Invalid GitHubRepo '$GitHubRepo'. Expected 'owner/repo' format."
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

if (-not $Version) {
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    [xml]$props = Get-Content -Path $propsPath -Raw
    $Version = $props.Project.PropertyGroup.Version.Trim()
}

if ($Version -notmatch '^\d+\.\d+\.\d+([-.][A-Za-z0-9.]+)?$') {
    throw "Invalid Version '$Version'. Expected semver format like '0.3.0'."
}

$shaUpper = $Sha256.Trim().ToUpperInvariant()
if ($shaUpper -notmatch '^[0-9A-F]{64}$') {
    throw "Invalid Sha256 '$Sha256'. Expected a 64-character hexadecimal SHA256 hash."
}

if ($ReleaseDate -notmatch '^\d{4}-\d{2}-\d{2}$') {
    throw "Invalid ReleaseDate '$ReleaseDate'. Expected YYYY-MM-DD."
}

if ($SchemaVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid SchemaVersion '$SchemaVersion'. Expected major.minor.patch format like '1.28.0'."
}

$packageId = "$Publisher.dispctl"
$targetDir = if ($OutputDir) {
    [System.IO.Path]::GetFullPath($OutputDir)
} else {
    Join-Path $PSScriptRoot "out\$packageId\$Version"
}

New-Item -ItemType Directory -Path $targetDir -Force | Out-Null

$owner = $GitHubRepo.Split('/')[0]
$repoUrl = "https://github.com/$GitHubRepo"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$SchemaVersion.schema.json

PackageIdentifier: $packageId
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $SchemaVersion
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$SchemaVersion.schema.json

PackageIdentifier: $packageId
PackageVersion: $Version
PackageLocale: en-US
Publisher: $Publisher
PublisherUrl: https://github.com/$owner
PublisherSupportUrl: $repoUrl/issues
PackageName: dispctl
PackageUrl: $repoUrl
License: MIT
LicenseUrl: $repoUrl/blob/main/LICENSE
ShortDescription: Native Windows 10/11 CCD display profile switcher and CLI
Description: >-
  dispctl is a lightweight, native Windows 10/11 display profile switcher built directly on the
  Windows CCD (Connecting and Configuring Displays) API.

  Identify monitors reliably by hardware identity (devicePath, EDID, friendly name), switch
  multi-monitor topology, refresh rates, HDR, and DPI scaling atomically using exact DXGI
  rational timings, validate changes with --dry-run, guard risky switches with --confirm
  auto-revert, generate silent taskbar shortcuts with custom icons via dispctlw.exe, and save,
  update, delete, and switch profiles or create Start Menu and desktop shortcuts from the system
  tray via dispctl-tray.exe.
Moniker: dispctl
Tags:
  - ccd
  - cli
  - display
  - monitor
  - multi-monitor
  - profiles
  - refresh-rate
ReleaseNotesUrl: $repoUrl/releases/tag/v$Version
Documentations:
  - DocumentLabel: User Guide
    DocumentUrl: $repoUrl/blob/main/docs/USER_GUIDE.md
ManifestType: defaultLocale
ManifestVersion: $SchemaVersion
"@

if ($InstallerType -eq 'inno') {
    $issPath = Join-Path $repoRoot 'packaging\inno\dispctl.iss'
    $issContent = Get-Content -Path $issPath -Raw
    if ($issContent -notmatch '(?m)^AppId=(.+?)\r?$') {
        throw "Could not find AppId in '$issPath'."
    }
    $rawAppId = $Matches[1].Trim()
    # Inno Setup escapes literal '{' as '{{'; unescape and append '_is1' for the Uninstall registry key.
    $productCode = ($rawAppId -replace '\{\{', '{') + '_is1'

    $installerUrl = "$repoUrl/releases/download/v$Version/dispctl-v$Version-win-x64-setup.exe"
    $installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$SchemaVersion.schema.json

PackageIdentifier: $packageId
PackageVersion: $Version
Platform:
  - Windows.Desktop
MinimumOSVersion: 10.0.17763.0
Scope: user
InstallerType: inno
UpgradeBehavior: install
RepairBehavior: installer
Commands:
  - dispctl
  - dispctlw
  - dispctl-tray
ReleaseDate: $ReleaseDate
Installers:
  - Architecture: x64
    InstallerUrl: $installerUrl
    InstallerSha256: $shaUpper
    ProductCode: '$productCode'
    AppsAndFeaturesEntries:
      - DisplayName: dispctl $Version
        ProductCode: '$productCode'
ManifestType: installer
ManifestVersion: $SchemaVersion
"@
}
else {
    $installerUrl = "$repoUrl/releases/download/v$Version/dispctl-v$Version-win-x64.zip"
    $installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$SchemaVersion.schema.json

PackageIdentifier: $packageId
PackageVersion: $Version
Platform:
  - Windows.Desktop
MinimumOSVersion: 10.0.17763.0
InstallerType: zip
NestedInstallerType: portable
NestedInstallerFiles:
  - RelativeFilePath: dispctl.exe
    PortableCommandAlias: dispctl
  - RelativeFilePath: dispctlw.exe
    PortableCommandAlias: dispctlw
  - RelativeFilePath: dispctl-tray.exe
    PortableCommandAlias: dispctl-tray
ReleaseDate: $ReleaseDate
Installers:
  - Architecture: x64
    InstallerUrl: $installerUrl
    InstallerSha256: $shaUpper
ManifestType: installer
ManifestVersion: $SchemaVersion
"@
}

[System.IO.File]::WriteAllText((Join-Path $targetDir "$packageId.yaml"), ($versionYaml -replace "`r?`n", "`n") + "`n", $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $targetDir "$packageId.locale.en-US.yaml"), ($localeYaml -replace "`r?`n", "`n") + "`n", $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $targetDir "$packageId.installer.yaml"), ($installerYaml -replace "`r?`n", "`n") + "`n", $utf8NoBom)

Write-Host "Generated WinGet $SchemaVersion ($InstallerType) manifests in:"
Write-Host "  $targetDir"
Write-Host ''
Write-Host 'Next step (validate locally):'
Write-Host "  winget validate --manifest `"$targetDir`""
