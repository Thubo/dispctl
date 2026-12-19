param(
    [switch]$SelfContained,
    [switch]$SkipTests,
    [string]$Configuration = 'Release',
    [string]$OutputDir = 'dist'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$sln = Join-Path $root 'dispctl.sln'
$dist = Join-Path $root $OutputDir

Write-Host "Building dispctl ($Configuration)..."
dotnet build $sln --configuration $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host 'Running unit tests...'
    dotnet test $sln --configuration $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (Test-Path $dist) {
    Remove-Item -Path $dist -Recurse -Force
}
New-Item -Path $dist -ItemType Directory | Out-Null

$scFlag = if ($SelfContained) { 'true' } else { 'false' }
$commonArgs = @(
    '--configuration', $Configuration,
    '--runtime', 'win-x64',
    '--self-contained', $scFlag,
    '-p:PublishSingleFile=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '--output', $dist
)
if ($SelfContained) {
    $commonArgs += @(
        '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:EnableCompressionInSingleFile=true'
    )
}

Write-Host "Publishing dispctl.exe (SelfContained=$scFlag)..."
dotnet publish (Join-Path $root 'src\DispCtl.Cli\DispCtl.Cli.csproj') @commonArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Publishing dispctlw.exe (SelfContained=$scFlag)..."
dotnet publish (Join-Path $root 'src\DispCtl.Launcher\DispCtl.Launcher.csproj') @commonArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ''
Write-Host "Published binaries in ${dist}:"
Get-ChildItem -Path $dist -Filter '*.exe' | Select-Object Name, @{ Name = 'SizeKB'; Expression = { [math]::Round($_.Length / 1KB, 1) } } | Format-Table -AutoSize
