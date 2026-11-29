# Starts a host window and a guest window of the game on this PC for manual testing (plan section 5).
# The host listens on -Port and never writes the save file (-mp-nosave); the guest joins 127.0.0.1.
# Start New Game on the host window; the guest follows automatically. Close both windows when done
# (or run with -Stop to kill every WTTG2.exe this script started earlier). -Mode operator starts mode E (the guest
# window becomes the operator console), -Mode guard mode A (the guest walks the building as the guard), -Mode director
# mode B (the guest is the director). -Width/-Height set both windows' size.
param([int]$Port = 26950, [ValidateSet('ghost', 'operator', 'guard', 'director')][string]$Mode = 'ghost', [int]$Width = 960, [int]$Height = 540, [switch]$NoDeploy, [switch]$Stop)
. (Join-Path $PSScriptRoot 'common.ps1')

$pidFile = Join-Path $env:TEMP 'wttg2mp-two-instances.pids'
if ($Stop) {
    if (Test-Path $pidFile) {
        foreach ($id in Get-Content $pidFile) {
            $p = Get-Process -Id $id -ErrorAction SilentlyContinue
            if ($p -and $p.ProcessName -eq 'WTTG2') { Stop-GameTree $p }
        }
        Remove-Item $pidFile -Force
    }
    return
}

if (-not $NoDeploy) { & (Join-Path $PSScriptRoot 'deploy.ps1') }
$game = Get-GameDir
$h = Start-Game $game @("-mp-autohost=$Port", '-mp-name=Host', '-mp-nosave', '-mp-allow-second-instance', "-mp-mode=$Mode") $Width $Height
Start-Sleep -Seconds 8 # the host releases the single-instance mutex at plugin start
$g = Start-Game $game @("-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', "-mp-mode=$Mode") $Width $Height
Set-Content -Path $pidFile -Value @($h.Id, $g.Id)
Write-Host ("host pid " + $h.Id + ", guest pid " + $g.Id + "; stop both with: tools\two-instances.ps1 -Stop")
