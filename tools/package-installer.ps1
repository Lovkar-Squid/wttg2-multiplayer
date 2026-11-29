# Builds dist\WTTG2MP-<version>-installer.zip from the friend zip dist\WTTG2MP-<version>.zip (made by package.ps1), so the
# installer carries exactly the tested DLL. Inside one folder WTTG2MP-<version>-installer\:
#   Install.bat, Uninstall.bat, install.ps1, uninstall.ps1, common.ps1   (tools\installer)
#   files\WTTG2MP.dll, files\version.txt
#   WTTG2MP-README.txt
# BepInEx is not included: install.ps1 downloads its official release on the player's PC (decisions R11, R69).
param([string]$Version)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $RepoRoot 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.ModVersion } | Select-Object -First 1).ModVersion.Trim()
}
$dist = Join-Path $RepoRoot 'dist'
$friendZip = Join-Path $dist ('WTTG2MP-' + $Version + '.zip')
if (-not (Test-Path $friendZip)) { throw "missing $friendZip (run tools\package.ps1 first)" }
$name = 'WTTG2MP-' + $Version + '-installer'
$zip = Join-Path $dist ($name + '.zip')
if (Test-Path $zip) { Remove-Item $zip -Force }

$scripts = @('Install.bat', 'Uninstall.bat', 'install.ps1', 'uninstall.ps1', 'common.ps1')
foreach ($s in $scripts | Where-Object { $_ -like '*.ps1' }) {
    $bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "installer\$s"))
    if (@($bytes | Where-Object { $_ -gt 127 }).Count -gt 0) { throw "installer\$s has non-ASCII bytes (Windows PowerShell 5.1 would misread them)" }
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$src = [IO.Compression.ZipFile]::OpenRead($friendZip)
$z = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($s in $scripts) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $PSScriptRoot "installer\$s"), "$name/$s", [IO.Compression.CompressionLevel]::Optimal)
    }
    $map = @{ 'BepInEx/plugins/WTTG2MP/WTTG2MP.dll' = 'files/WTTG2MP.dll'; 'WTTG2MP-README.txt' = 'WTTG2MP-README.txt' }
    foreach ($e in $src.Entries) {
        $target = $map[$e.FullName.Replace('\', '/')]
        if (-not $target) { throw ('unexpected entry in the friend zip: ' + $e.FullName) }
        $out = $z.CreateEntry("$name/$target", [IO.Compression.CompressionLevel]::Optimal)
        $r = $e.Open(); $w = $out.Open()
        try { $r.CopyTo($w) } finally { $w.Dispose(); $r.Dispose() }
    }
    $v = $z.CreateEntry("$name/files/version.txt")
    $w = New-Object IO.StreamWriter($v.Open(), (New-Object Text.ASCIIEncoding))
    try { $w.Write($Version) } finally { $w.Dispose() }
} finally { $z.Dispose(); $src.Dispose() }

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
Write-Host ("packed " + $zip + " (" + (Get-Item $zip).Length + " bytes, sha256 " + $hash + ")")
$z = [IO.Compression.ZipFile]::OpenRead($zip)
try { foreach ($e in $z.Entries) { Write-Host ("  " + $e.FullName + "  " + $e.Length + " bytes") } } finally { $z.Dispose() }
