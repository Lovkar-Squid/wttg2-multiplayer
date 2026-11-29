# Shared by install.ps1 and uninstall.ps1: finding Welcome to the Game II through Steam.
# Keep this file ASCII only: Windows PowerShell 5.1 reads BOM-less scripts in the ANSI code page.
$AppId = '720250'

function Say([string]$Text, [string]$Color = 'Gray') { Write-Host $Text -ForegroundColor $Color }

function Get-SteamLibraries {
    $roots = @()
    foreach ($key in 'HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam') {
        $p = Get-ItemProperty $key -ErrorAction SilentlyContinue
        if ($p -and $p.SteamPath) { $roots += $p.SteamPath }
        if ($p -and $p.InstallPath) { $roots += $p.InstallPath }
    }
    $libs = @()
    foreach ($root in ($roots | ForEach-Object { $_ -replace '/', '\' } | Select-Object -Unique)) {
        $libs += $root
        $vdf = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path $vdf) {
            foreach ($line in Get-Content $vdf) {
                if ($line -match '"path"\s+"(.+)"') { $libs += ($Matches[1] -replace '\\\\', '\') }
            }
        }
    }
    $libs | Where-Object { $_ } | Select-Object -Unique
}

function Find-GameDir {
    foreach ($lib in Get-SteamLibraries) {
        $acf = Join-Path $lib "steamapps\appmanifest_$AppId.acf"
        if (-not (Test-Path $acf)) { continue }
        $dir = 'Welcome to the Game II'
        $m = Select-String -Path $acf -Pattern '"installdir"\s+"(.+)"' | Select-Object -First 1
        if ($m) { $dir = $m.Matches[0].Groups[1].Value }
        $game = Join-Path $lib "steamapps\common\$dir"
        if (Test-Path (Join-Path $game 'WTTG2.exe')) { return $game }
    }
    return $null
}

function Select-GameDir {
    Add-Type -AssemblyName System.Windows.Forms
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = 'Pick the "Welcome to the Game II" folder (the one with WTTG2.exe in it)'
    if ($dlg.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { return $dlg.SelectedPath }
    return $null
}

# The game folder: the given one, else through Steam, else picked by the user; $null if none has WTTG2.exe.
function Resolve-GameDir([string]$GameDir) {
    if (-not $GameDir) { $GameDir = Find-GameDir }
    if (-not $GameDir) {
        Say 'Could not find Welcome to the Game II through Steam. Please pick its folder.' Yellow
        $GameDir = Select-GameDir
    }
    if ($GameDir -and (Test-Path (Join-Path $GameDir 'WTTG2.exe'))) { return $GameDir }
    return $null
}
