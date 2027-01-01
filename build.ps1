param(
    [switch]$SelfContained,
    [switch]$NativeAot,
    [switch]$SkipTests,
    [string]$Configuration = 'Release',
    [string]$OutputDir = 'dist'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$sln = Join-Path $root 'dispctl.sln'
$dist = Join-Path $root $OutputDir

Push-Location $root
try {

if ($SelfContained -and $NativeAot) {
    throw 'Specify either -SelfContained or -NativeAot, not both.'
}

if ($NativeAot) {
    $vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
    $hasVcTools = $false
    if (Test-Path $vswhere) {
        $vcInstall = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        $hasVcTools = -not [string]::IsNullOrWhiteSpace($vcInstall)
    }
    if (-not $hasVcTools) {
        throw 'NativeAOT requires Visual Studio Build Tools with C++ Desktop workload (link.exe). Install them or run with -SelfContained.'
    }
}

Write-Host "Building dispctl ($Configuration)..."
dotnet build $sln --configuration $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host 'Running unit tests...'
    dotnet test --solution $sln --configuration $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (Test-Path $dist) {
    Remove-Item -Path $dist -Recurse -Force
}
New-Item -Path $dist -ItemType Directory | Out-Null

if ($NativeAot) {
    $commonArgs = @(
        '--configuration', $Configuration,
        '--runtime', 'win-x64',
        '-p:PublishAot=true',
        '-p:StripSymbols=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        '--output', $dist
    )
    $modeLabel = 'NativeAOT'
}
elseif ($SelfContained) {
    $commonArgs = @(
        '--configuration', $Configuration,
        '--runtime', 'win-x64',
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:PublishTrimmed=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        '--output', $dist
    )
    $modeLabel = 'SelfContained+Trimmed'
}
else {
    $commonArgs = @(
        '--configuration', $Configuration,
        '--runtime', 'win-x64',
        '--self-contained', 'false',
        '-p:PublishSingleFile=true',
        '-p:DebugType=none',
        '-p:DebugSymbols=false',
        '--output', $dist
    )
    $modeLabel = 'FrameworkDependent'
}

Write-Host "Publishing dispctl.exe ($modeLabel)..."
dotnet publish (Join-Path $root 'src\DispCtl.Cli\DispCtl.Cli.csproj') @commonArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Publishing dispctlw.exe ($modeLabel)..."
dotnet publish (Join-Path $root 'src\DispCtl.Launcher\DispCtl.Launcher.csproj') @commonArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Publishing dispctl-tray.exe ($modeLabel)..."
dotnet publish (Join-Path $root 'src\DispCtl.Tray\DispCtl.Tray.csproj') @commonArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ''
Write-Host "Published binaries in ${dist}:"
Get-ChildItem -Path $dist -Filter '*.exe' | Select-Object Name, @{ Name = 'SizeMB'; Expression = { [math]::Round($_.Length / 1MB, 2) } } | Format-Table -AutoSize
}
finally {
    Pop-Location
}
