# Builds the plugin (Release) and, with -Test, runs the Core unit tests.
param([switch]$Test)
. (Join-Path $PSScriptRoot 'common.ps1')

Push-Location $RepoRoot
try {
    & dotnet build (Join-Path $RepoRoot 'WTTG2MP.sln') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed' }
    if ($Test) {
        & dotnet test (Join-Path $RepoRoot 'WTTG2MP.sln') -c Release --no-build
        if ($LASTEXITCODE -ne 0) { throw 'dotnet test failed' }
    }
    Write-Host ('built ' + (Get-PluginDll))
} finally {
    Pop-Location
}
