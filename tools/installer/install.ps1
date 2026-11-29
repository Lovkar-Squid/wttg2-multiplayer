# WTTG2 Multiplayer installer (run it through Install.bat).
# Finds Welcome to the Game II through Steam, installs BepInEx 5 x64 from its official GitHub release if it is missing
# (decisions R11, R69: BepInEx is never shipped inside our zip), then copies the WTTG2MP plugin.
# Keep this file ASCII only: Windows PowerShell 5.1 reads BOM-less scripts in the ANSI code page.
param([string]$GameDir, [switch]$DetectOnly)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$BepVersion = '5.4.23.5'
$BepZipName = "BepInEx_win_x64_$BepVersion.zip"
$BepUrl = "https://github.com/BepInEx/BepInEx/releases/download/v$BepVersion/$BepZipName"
$Files = Join-Path $PSScriptRoot 'files'
$ModVersion = '?'
if (Test-Path (Join-Path $Files 'version.txt')) { $ModVersion = (Get-Content (Join-Path $Files 'version.txt') -Raw).Trim() }

# 'x64', 'x86' or '?' from the PE header of a DLL.
function Get-DllArch([string]$Path) {
    try {
        $b = [IO.File]::ReadAllBytes($Path)
        $pe = [BitConverter]::ToInt32($b, 0x3C)
        switch ([BitConverter]::ToUInt16($b, $pe + 4)) { 0x8664 { return 'x64' } 0x014C { return 'x86' } }
    } catch { }
    return '?'
}

function Install-BepInEx([string]$Game) {
    $zip = Join-Path $PSScriptRoot $BepZipName
    if (Test-Path $zip) {
        Say "Using $BepZipName next to the installer."
    } else {
        $zip = Join-Path $env:TEMP $BepZipName
        Say "Downloading BepInEx $BepVersion (x64) from its official GitHub release..."
        try {
            Invoke-WebRequest -Uri $BepUrl -OutFile $zip -UseBasicParsing
        } catch {
            throw ("the download failed (" + $_.Exception.Message + ").`nDownload $BepZipName yourself from https://github.com/BepInEx/BepInEx/releases, put it next to Install.bat and run Install.bat again.")
        }
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try { $names = @($z.Entries | ForEach-Object { $_.FullName.Replace('\', '/') }) } finally { $z.Dispose() }
    if (($names -notcontains 'winhttp.dll') -or ($names -notcontains 'BepInEx/core/BepInEx.dll')) {
        throw "$zip is not the BepInEx 5 x64 release (winhttp.dll or BepInEx/core/BepInEx.dll missing). Delete it and run Install.bat again."
    }
    Expand-Archive -Path $zip -DestinationPath $Game -Force
    Set-Content -Path (Join-Path $Game 'BepInEx\WTTG2MP-installed-BepInEx.txt') -Value "BepInEx $BepVersion was installed by the WTTG2MP installer; Uninstall.bat may remove it." -Encoding ASCII
    Say "BepInEx $BepVersion installed." Green
}

try {
    Say "WTTG2 Multiplayer $ModVersion - installer" Cyan
    Say ''
    $dll = Join-Path $Files 'WTTG2MP.dll'
    if (-not (Test-Path $dll)) { throw 'files\WTTG2MP.dll is missing. Unzip the WHOLE installer zip first, then run Install.bat from the unzipped folder.' }

    $GameDir = Resolve-GameDir $GameDir
    if (-not $GameDir) {
        throw 'WTTG2.exe was not found there. Install Welcome to the Game II through Steam first (your own copy), then run Install.bat again.'
    }
    Say "Game folder: $GameDir" Green
    if ($DetectOnly) { exit 0 }

    while (Get-Process -Name 'WTTG2' -ErrorAction SilentlyContinue) {
        Say 'The game is running. Close it, then press Enter.' Yellow
        [void](Read-Host)
    }

    $core = Join-Path $GameDir 'BepInEx\core\BepInEx.dll'
    $loader = Join-Path $GameDir 'winhttp.dll'
    if (Test-Path $core) {
        $v = [Diagnostics.FileVersionInfo]::GetVersionInfo($core).FileVersion
        if (-not ("$v".StartsWith('5.'))) {
            throw "BepInEx $v is installed, but this mod needs BepInEx 5 (x64). Delete winhttp.dll, doorstop_config.ini and the BepInEx folder from the game folder, then run Install.bat again."
        }
        if ((Test-Path $loader) -and ((Get-DllArch $loader) -eq 'x86')) {
            throw 'The x86 (32-bit) BepInEx is installed, but the game is 64-bit. Delete winhttp.dll, doorstop_config.ini and the BepInEx folder from the game folder, then run Install.bat again.'
        }
        if (-not (Test-Path $loader)) {
            Say 'BepInEx is there but winhttp.dll is missing: reinstalling BepInEx.' Yellow
            Install-BepInEx $GameDir
        } else {
            Say "BepInEx $v is already installed: kept." Green
        }
    } else {
        Install-BepInEx $GameDir
    }

    $pluginDir = Join-Path $GameDir 'BepInEx\plugins\WTTG2MP'
    New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
    Copy-Item $dll (Join-Path $pluginDir 'WTTG2MP.dll') -Force
    $readme = Join-Path $PSScriptRoot 'WTTG2MP-README.txt'
    if (Test-Path $readme) { Copy-Item $readme (Join-Path $GameDir 'WTTG2MP-README.txt') -Force }
    Get-ChildItem (Join-Path $GameDir 'BepInEx') -Recurse -File | Unblock-File -ErrorAction SilentlyContinue
    if (Test-Path $loader) { Unblock-File $loader -ErrorAction SilentlyContinue }
    Say "WTTG2MP $ModVersion installed." Green

    Say ''
    Say 'All done. Next:' Cyan
    Say '  1. Start Welcome to the Game II from Steam (Play button), with Steam signed in.'
    Say '  2. Accept your friend''s Steam invite (chat message, or Shift+Tab in the game).'
    Say '     Or press F8 on the title screen, "Steam" tab, and join your friend.'
    Say '  3. Wait on the title screen: when your friend starts, your game starts by itself.'
    Say '  The full guide is WTTG2MP-README.txt in the game folder. Uninstall.bat removes the mod again.'
    exit 0
} catch {
    Say ''
    Say ('Install failed: ' + $_.Exception.Message) Red
    exit 1
}
