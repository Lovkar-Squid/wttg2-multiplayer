# WTTG2 Multiplayer uninstaller (run it through Uninstall.bat).
# Removes the WTTG2MP plugin. BepInEx goes too only when our installer put it there (marker file) and the user says yes
# (or -All is given): other mods may use it. Keep this file ASCII only (Windows PowerShell 5.1).
param([string]$GameDir, [switch]$All)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

try {
    Say 'WTTG2 Multiplayer - uninstaller' Cyan
    Say ''
    $GameDir = Resolve-GameDir $GameDir
    if (-not $GameDir) { throw 'WTTG2.exe was not found, so there is nothing to remove.' }
    Say "Game folder: $GameDir" Green
    while (Get-Process -Name 'WTTG2' -ErrorAction SilentlyContinue) {
        Say 'The game is running. Close it, then press Enter.' Yellow
        [void](Read-Host)
    }

    $pluginDir = Join-Path $GameDir 'BepInEx\plugins\WTTG2MP'
    if (Test-Path $pluginDir) { Remove-Item $pluginDir -Recurse -Force; Say 'WTTG2MP plugin removed.' Green }
    else { Say 'The WTTG2MP plugin was not installed.' }
    $readme = Join-Path $GameDir 'WTTG2MP-README.txt'
    if (Test-Path $readme) { Remove-Item $readme -Force }

    $marker = Join-Path $GameDir 'BepInEx\WTTG2MP-installed-BepInEx.txt'
    if (Test-Path $marker) {
        $remove = $All
        if (-not $remove) {
            Say 'BepInEx was installed by this mod''s installer. Remove BepInEx too? Only say yes if no other mod uses it. (y/n)' Yellow
            $remove = ((Read-Host) -match '^(y|yes|d|da)$')
        }
        if ($remove) {
            foreach ($f in 'winhttp.dll', 'doorstop_config.ini', '.doorstop_version', 'changelog.txt') {
                $p = Join-Path $GameDir $f
                if (Test-Path $p) { Remove-Item $p -Force }
            }
            Remove-Item (Join-Path $GameDir 'BepInEx') -Recurse -Force
            Say 'BepInEx removed. The game is back to normal.' Green
        } else {
            Say 'BepInEx kept.'
        }
    }
    exit 0
} catch {
    Say ''
    Say ('Uninstall failed: ' + $_.Exception.Message) Red
    exit 1
}
