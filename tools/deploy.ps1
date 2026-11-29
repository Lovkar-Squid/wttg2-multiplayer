# Copies WTTG2MP.dll into <GameDir>\BepInEx\plugins\WTTG2MP\ (builds first unless -NoBuild).
param([switch]$NoBuild)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $NoBuild) { & (Join-Path $PSScriptRoot 'build.ps1') }
$game = Get-GameDir
if (-not (Test-Path (Join-Path $game 'BepInEx\core\BepInEx.dll'))) {
    throw "BepInEx 5 is not installed in '$game' (see README.md)."
}
$dll = Get-PluginDll
if (-not (Test-Path $dll)) { throw "plugin not built: $dll" }
$target = Join-Path $game 'BepInEx\plugins\WTTG2MP'
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item $dll (Join-Path $target 'WTTG2MP.dll') -Force
Write-Host "deployed to $target"
