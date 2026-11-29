# Builds dist\WTTG2MP-<version>.zip for the friend: the plugin folder and a short README, nothing else.
#   BepInEx\plugins\WTTG2MP\WTTG2MP.dll
#   WTTG2MP-README.txt   (from tools\friend-readme.txt)
# Unzipped into the game folder it lands in the right place. BepInEx itself is NOT included: the README links the
# official release instead (see docs\decisions.md, R11). The script refuses to pack anything but these two files.
param([switch]$NoBuild, [switch]$Test)
. (Join-Path $PSScriptRoot 'common.ps1')

[xml]$props = Get-Content (Join-Path $RepoRoot 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.ModVersion } | Select-Object -First 1).ModVersion.Trim()
if (-not $version) { throw 'ModVersion not found in Directory.Build.props' }
$pluginSrc = Get-Content (Join-Path $RepoRoot 'src\WTTG2MP\Game\Plugin.cs') -Raw
if ($pluginSrc -notmatch ('Version = "' + [regex]::Escape($version) + '"')) {
    throw "Plugin.Version in Plugin.cs does not match ModVersion $version in Directory.Build.props"
}

if (-not $NoBuild) {
    if ($Test) { & (Join-Path $PSScriptRoot 'build.ps1') -Test } else { & (Join-Path $PSScriptRoot 'build.ps1') }
}
$dll = Get-PluginDll
if (-not (Test-Path $dll)) { throw "plugin not built: $dll" }
$dllVersion = [Reflection.AssemblyName]::GetAssemblyName($dll).Version
if ($dllVersion.ToString(3) -ne $version) { throw "built DLL is version $dllVersion, expected $version (rebuild)" }

$dist = Join-Path $RepoRoot 'dist'
$stage = Join-Path $dist ('stage-' + $version)
$zip = Join-Path $dist ('WTTG2MP-' + $version + '.zip')
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
$pluginDir = Join-Path $stage 'BepInEx\plugins\WTTG2MP'
New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
Copy-Item $dll (Join-Path $pluginDir 'WTTG2MP.dll')
$readme = (Get-Content (Join-Path $PSScriptRoot 'friend-readme.txt') -Raw).Replace('{VERSION}', $version)
[IO.File]::WriteAllText((Join-Path $stage 'WTTG2MP-README.txt'), $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"), (New-Object Text.UTF8Encoding $false))

# Only our two files may go into the zip (no game files, no BepInEx, no stray build output).
$expected = @('BepInEx\plugins\WTTG2MP\WTTG2MP.dll', 'WTTG2MP-README.txt')
$found = @(Get-ChildItem $stage -Recurse -File | ForEach-Object { $_.FullName.Substring($stage.Length + 1) } | Sort-Object)
if ((Compare-Object $expected $found).Count -ne 0) { throw ('unexpected files staged: ' + ($found -join ', ')) }

# Entries are written one by one with '/' separators (ZipFile.CreateFromDirectory on Windows PowerShell writes '\',
# which some unzip tools do not treat as folders).
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($rel in $expected) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, (Join-Path $stage $rel), $rel.Replace('\', '/'), [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $z.Dispose() }
Remove-Item $stage -Recurse -Force

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
Write-Host ("packed " + $zip + " (" + (Get-Item $zip).Length + " bytes, sha256 " + $hash + ")")
$z = [IO.Compression.ZipFile]::OpenRead($zip)
try { foreach ($e in $z.Entries) { Write-Host ("  " + $e.FullName + "  " + $e.Length + " bytes") } } finally { $z.Dispose() }
