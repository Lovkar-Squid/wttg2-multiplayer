# Shared helpers for the tools scripts (dot-source this file).
$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot

# Steam app id of Welcome to the Game II (public store id).
$WttgSteamAppId = '720250'

function Get-GameDir {
    $props = Join-Path $RepoRoot 'GamePaths.props'
    if (Test-Path $props) {
        [xml]$x = Get-Content $props
        $dir = $x.Project.PropertyGroup.GameDir
        if ($dir) { return $dir.Trim() }
    }
    if ($env:WTTG2_GAME_DIR) { return $env:WTTG2_GAME_DIR }
    throw 'Game folder unknown: copy GamePaths.props.example to GamePaths.props and set GameDir, or set WTTG2_GAME_DIR.'
}

function Get-PluginDll {
    return Join-Path $RepoRoot 'src\WTTG2MP\bin\Release\WTTG2MP.dll'
}

function Get-ModDataDir([string]$GameDir) {
    return Join-Path $GameDir 'BepInEx\wttg2mp'
}

# The game's save file: Unity's persistentDataPath (LocalLow\<company>\<product>, names from app.info) + WTTG2.gd.
function Get-SaveFile([string]$GameDir) {
    $info = @(Get-Content (Join-Path $GameDir 'WTTG2_Data\app.info'))
    $localLow = Join-Path $env:USERPROFILE 'AppData\LocalLow'
    return Join-Path (Join-Path (Join-Path $localLow $info[0].Trim()) $info[1].Trim()) 'WTTG2.gd'
}

# Starts WTTG2.exe windowed with extra arguments; returns the Process.
function Start-Game([string]$GameDir, [string[]]$ExtraArgs, [int]$Width = 960, [int]$Height = 540) {
    $exe = Join-Path $GameDir 'WTTG2.exe'
    $gameArgs = @('-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height") + $ExtraArgs
    Write-Host ("starting WTTG2.exe " + ($gameArgs -join ' '))
    return Start-Process -FilePath $exe -WorkingDirectory $GameDir -ArgumentList $gameArgs -PassThru
}

# Kills a game process and its child processes (crash handler, browser helpers).
function Stop-GameTree($Process) {
    if ($null -eq $Process) { return }
    try {
        if (-not $Process.HasExited) {
            & taskkill.exe /PID $Process.Id /T /F 2>&1 | Out-Null
        }
    } catch { }
}
