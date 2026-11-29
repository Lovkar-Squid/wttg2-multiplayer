# Runs an in-game smoke scenario and prints the result.
#   load     plugin loads, hook audit green, config written, title detected
#   newgame  auto New Game reaches TheGameIsLive; dumps runtime facts; save file untouched
#   assistant one instance, single player (0.14.0, the in-game Assistant panel): F6 opens it and locks the controls; no key hash, password
#            or key mark on any tab before the game showed it; the visited sites listed, the key cue marking a key site only with the
#            cue owned; a cracked network's password; the reveal-key cheat's keys with number and hash and the copy button; the notes
#            written to our own file, the game's save untouched; BepInEx/wttg2mp/smoke-assistant-*.png at 720p and 1080p;
#            0.14.1: the wifi helper lists every network the game has with its in-range marks, filter and the crackers' own times,
#            the tenants tab lists every tenant with the doll maker flag equal to the game's own test and a search, the threat guide
#            has its eight entries with Lucas's numbers from the game, the Lucas trainer plays the game's lock pick among similar sounds
#            and scores a right and a wrong answer
#   pair     two instances on this PC: host + guest, guest auto starts, ghosts receive AvatarState
#   save     the save isolation against a real WTTG2.gd: backs up any existing save (or creates a sentinel save
#            with the game's own writer), runs newgame without -mp-nosave, a guest that presses Continue by hand
#            (continue) and pair, checks after each run that the file is byte-identical, then restores the backup
#            (or removes the sentinel) in a finally block. Refuses to run while a WTTG2.exe is running.
#   steam    one instance with Steam initialised (the game is started with SteamAppId set, so SteamAPI_Init works
#            outside the Steam client; Steam must be running and signed in): Steam reported, Steam tab is the
#            default, Host via Steam creates a friends-only 2-slot lobby with valid lobby data, stopping leaves it,
#            joining the gone lobby is refused. A real P2P connection needs two Steam accounts (docs/playtests.md).
#   mirror   two instances on this PC (M2): the host changes doors, every light switch, power, clock and the enemy
#            mutex step by step and once while the guest is disconnected; the guest checks after each step that its
#            world reads the same, then audits its kill-switch (threats activated and every scheduler forced: nothing
#            may start). Both report exceptions logged in their process.
#   cameras  one instance (M3): dumps the room volumes, doors and switches, proposes a camera per operator room and
#            renders every proposal and every camera of wttg2mp.cameras.cfg to BepInEx/wttg2mp/cameras/*.png
#   survey   one instance (building cameras): dumps the loaded world (scenes, lights, breaker, doors, teleports, floors,
#            stairwell) to BepInEx/wttg2mp/building-survey.txt and renders probe cameras and every default camera,
#            normal and infrared, lights on and off (BepInEx/wttg2mp/survey/, survey-cams/); see docs/building-survey.md
#   props    one instance ("Operator + anomalies" step 1): every renderer of the apartment scene, an ID-colour render per
#            default camera (visible pixels per prop), door leaves, building lamps and their measured loss, free floor spots;
#            BepInEx/wttg2mp/prop-survey.txt, anomaly-props-proposed.txt, props/*.png; checks the curated table; the spike
#   camaudit one instance (camera fixes): every default camera (or those of BepInEx/wttg2mp/camaudit-cams.txt) checked
#            against the scene's colliders (inside geometry, a wall seen from behind, the near clip) and rendered at 1080p,
#            lights on and the breaker cameras with the switches off; BepInEx/wttg2mp/camaudit/ (contact sheets, camaudit.txt)
#   operator two instances in mode Operator (M3): the guest's console (locked player, camera rig, feeds render),
#            every remote action and its refusals through the host, blackout = no signal, motion sensor, threat
#            events and banner, a resume; screenshots of the console at 720p and 1080p in BepInEx/wttg2mp
#   threats  two instances in mode Operator (M4), the host with -mp-trace-threats: the host forces the hitman's search,
#            a cult spawn, the doll maker at the door and his power trip, the breather's patrol and a police raid that
#            arrests the hacker; the guest checks each actor is visible in its world where the host has it and gone
#            again, the steps in the console log, a resume mid-threat, the kill banner and camera cut, no guest game over
#   breather two instances in mode Operator (owner's play session of 11 Oct 2026): the host runs two breather visits through
#            the game's door mechanic; the hacker braces the first (the guest shows the visit and no death, its own world runs
#            no door mechanic) and not the second (the game's door kill: the guest shows the kill banner and the camera cut,
#            no game over of its own); BepInEx/wttg2mp/smoke-breather-*.png
#   intel    two instances in mode Operator (operator intel): the host opens the browser (wiki, a timed site that is
#            open, one that is shut, a bad address), switches wifi and starts the police trace with 65 s left; the guest
#            checks the console's PC panel, the 60/30/10 s log lines, pause and resume of the trace offline, keys (0.13.3: a
#            key site's first visit raises "key sites visited" only, the key sound of a click "keys found") and coins, a resume; screenshots in BepInEx/wttg2mp/smoke-operator-intel-*.png
#   building two instances in mode Operator (building cameras): every camera on the big screen with the building map
#            (smoke-building-cam-NN.png), map clicks, paging, the guest's FPS in four feed modes, lights off = infrared,
#            blackout = no signal on the breaker cameras only, sensor/doll maker/cult markers; BepInEx/wttg2mp/smoke-building-*.png
#   ui       two instances in mode Operator (UI overhaul): every mod screen at 1280x720 and 1920x1080 (console with a
#            normal feed, IR, blackout, threat glitch and banner, building map, hacker's PC, F8 lobby on both tabs, the
#            host's lobby on the title and its ping banner), the click path of thumbnails and map icons, the guest's FPS
#            with the console UI shown and hidden; BepInEx/wttg2mp/smoke-ui-*.png
#   anomaly  two instances in mode Operator with "Operator + anomalies" (the host forces the spawns): every type and variant
#            before/after on real cameras (the guest's feed, the console's screen, the host's own picture of the same camera),
#            the change visible inside the console's picture, the host's world unchanged, every touched object back after each
#            render, correct reports, the report card's click and key paths, the reference view, a wrong report and the 30 s
#            lock, a resume, the host's pause (the anomaly clock stands still), coins on/off, switch 1 off, the meter's stages,
#            the limit (a blackout before the threats, a real threat after), the cooldown, the hitman rung and his DeSpawn
#            postfix, the FPS with six anomalies, the score card on both screens at a forced run end;
#            BepInEx/wttg2mp/smoke-anomaly-*.png
#   cheats   two instances in mode Operator + anomalies, the host with -mp-cheats=on (review M-1 of the cheats chunk): every cheat
#            from the hacker's F9 entry and from the Operator's CHEATS tab call, each with its verdict, its effect in the host's
#            game and the log line on both sides (threats are ended again, the enemy mutex must be idle before the next one),
#            every gate of the validator once, "no threats" held for real, the host switching cheats off in mid-game (every
#            request refused, the tab gone, no threats off) and on again; the F9 window and the CHEATS tab at 720p and 1080p
#            in BepInEx/wttg2mp/smoke-cheats-*.png
#   guard    two instances in mode Guard (mode A, M5): the guest is the guard and uses the game's own click handlers: the
#            main door by request (the host's door stays open while the guard stands in it and closes after), lock, refused at
#            the locked door, unlock, a light, the breaker after a forced blackout, kept off the PC, a box the host's drone
#            delivers picked up into the host's inventory, the sensor it spawns taken, placed (once out of reach: refused), put
#            back, the doll maker's marker picked up and placed at a tenant door, the hacker feed (an address, a coin change), a
#            resume; the host's pictures of the guard (near, far, walking, dark room, each with a pixel check) and the guest's
#            own view: BepInEx/wttg2mp/smoke-guard-*.png
#   coop-death  two instances in mode Guard (M6): the host sends a cult spawn at the guard, the guard walks into it (the
#            close jump in the guard's world, guard down), the operator console for the host's 60 s (the hacker's face
#            blurred), the reload and the respawn in the lobby; the host's hitman search catches the guard in the main room
#            (down, respawn); during his visit the main door is held shut, the floor 1 door springs the ambush and with the
#            host's option on that death ends the run (no save touched); the host's run is untouched by the first deaths:
#            BepInEx/wttg2mp/smoke-coop-*.png
#   director two instances in mode Director (mode B, M7), the host with -mp-director-budget=fast: the director's console and deck,
#            the budget on the run clock (paused: held), grace, over budget, threats not begun, Wake the building, a blackout, the
#            respites, the cult with the cue, Lucas now and as a trap on a forced location, an expiring and a cancelled trap, the
#            game's refusal, the trace, the hacker attack, the hold of the game's timers, a resume with an armed trap, the Message
#            card, auto mode (0.13.2: the AUTO click, the robot plays legal cards marked robot, its respite on both screens, the key A
#            switches it off at once and the director has the deck back), the hold lifted when the director's slot is lost, the summary
#            at a forced run end on both screens;
#            BepInEx/wttg2mp/smoke-director-*.png
#   versus   two instances in mode Versus (mode D, M8 + M9 step 2, part 1: the race without attacks), the host with -mp-nosave and
#            -mp-versus-knockout=20: the guest's world is no mirror, the same web (run id, site flags, wifi), the start hold and the
#            countdown, the rival panel (a key found on one side), the pause both ways, a death under "Death loses", a second race under
#            "Knocked out" (a death in a hitman visit, the reload with the penalty, no threat left over) won by the host's ending, both
#            saves untouched; BepInEx/wttg2mp/smoke-versus-*.png
#   versus-attacks  two instances in mode Versus (mode D, M8 + M9 step 3, part 2: the attacks): every card in both directions through the
#            victim's gates (grace, Lucas not armed, respites that count the game's own threats, the trace only when the game could trace),
#            coins taken and refunded, too few coins refused before sending, the subtle cue with and without a sign, the attack window by
#            F5 and the click path, a trap on the location, a cancelled trap, the end card's attack columns; BepInEx/wttg2mp/smoke-versus-attack-*.png
#   soak     two instances (M2 done-when): the host activates its threats and lets them run for -SoakMinutes
#            (default 20; -SoakKeys n makes the host discover n keys first, which arms the hitman and the cult),
#            flipping the breaker after each blackout; the guest compares its world every minute and
#            checks every frame that its enemy mutex is the host's and that none of its own threat starts is reached.
#            -Mode guard|operator runs it in that mode (default: the config's mode, Ghost test on a fresh install).
# Every game process started here is killed when the run ends, also on failure.
# Exit code 0 = all checks passed.
param(
    [Parameter(Mandatory = $true)][ValidateSet('load', 'newgame', 'assistant', 'pair', 'save', 'steam', 'mirror', 'soak', 'cameras', 'survey', 'operator', 'threats', 'breather', 'intel', 'building', 'ui', 'props', 'anomaly', 'camaudit', 'cheats', 'pmsurvey', 'pmodel', 'pmfeeds', 'guard', 'coop-death', 'director', 'versus', 'versus-attacks', 'versus-link')][string]$Scenario,
    [int]$TimeoutSec = 0,
    [int]$Port = 26950,
    [int]$SoakMinutes = 20,
    [int]$SoakKeys = 0,
    [ValidateSet('', 'ghost', 'operator', 'guard', 'director')][string]$Mode = '',
    [switch]$NoDeploy
)
. (Join-Path $PSScriptRoot 'common.ps1')

if (-not $NoDeploy) { & (Join-Path $PSScriptRoot 'deploy.ps1') }
$game = Get-GameDir
$data = Get-ModDataDir $game
New-Item -ItemType Directory -Force -Path $data | Out-Null

function Get-Runs([string]$Name, [bool]$NoSave = $true) {
    $ns = @()
    if ($NoSave) { $ns = @('-mp-nosave') }
    switch ($Name) {
        'pair' {
            # the guest never gets -mp-nosave: it must be protected by the guest save guard itself
            return @(
                @{ Name = 'pair-host'; Args = @('-mp-smoke=pair-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'pair-guest'; Args = @('-mp-smoke=pair-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest') }
            )
        }
        'mirror' {
            return @(
                @{ Name = 'mirror-host'; Args = @('-mp-smoke=mirror-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'mirror-guest'; Args = @('-mp-smoke=mirror-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest') }
            )
        }
        'operator' {
            return @(
                @{ Name = 'operator-host'; Args = @('-mp-smoke=operator-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'operator-guest'; Args = @('-mp-smoke=operator-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'building' {
            return @(
                @{ Name = 'building-host'; Args = @('-mp-smoke=building-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'building-guest'; Args = @('-mp-smoke=building-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'ui' {
            return @(
                @{ Name = 'ui-host'; Args = @('-mp-smoke=ui-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'ui-guest'; Args = @('-mp-smoke=ui-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'anomaly' {
            return @(
                @{ Name = 'anomaly-host'; Args = @('-mp-smoke=anomaly-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-anomalies=on', '-mp-anomaly-difficulty=normal', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'anomaly-guest'; Args = @('-mp-smoke=anomaly-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'cheats' {
            return @(
                @{ Name = 'cheats-host'; Args = @('-mp-smoke=cheats-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-anomalies=on', '-mp-anomaly-difficulty=normal', '-mp-cheats=on', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'cheats-guest'; Args = @('-mp-smoke=cheats-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'pmfeeds' {
            return @(
                @{ Name = 'pmfeeds-host'; Args = @('-mp-smoke=pmfeeds-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'pmfeeds-guest'; Args = @('-mp-smoke=pmfeeds-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'guard' {
            return @(
                @{ Name = 'guard-host'; Args = @('-mp-smoke=guard-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=guard', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'guard-guest'; Args = @('-mp-smoke=guard-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guard', '-mp-mode=guard') }
            )
        }
        'coop-death' {
            return @(
                @{ Name = 'coop-death-host'; Args = @('-mp-smoke=coop-death-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=guard', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'coop-death-guest'; Args = @('-mp-smoke=coop-death-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guard', '-mp-mode=guard') }
            )
        }
        'director' {
            return @(
                @{ Name = 'director-host'; Args = @('-mp-smoke=director-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=director', '-mp-director-budget=fast', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'director-guest'; Args = @('-mp-smoke=director-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Director', '-mp-mode=director') }
            )
        }
        'versus-attacks' {
            return @(
                @{ Name = 'versus-attacks-host'; Args = @('-mp-smoke=versus-attacks-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=versus', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'versus-guest'; Args = @('-mp-smoke=versus-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Rival', '-mp-mode=versus') }
            )
        }
        'versus-link' {
            return @(
                @{ Name = 'versus-link-host'; Args = @('-mp-smoke=versus-link-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=versus', '-mp-versus-knockout=20', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'versus-guest'; Args = @('-mp-smoke=versus-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Rival', '-mp-mode=versus') }
            )
        }
        'versus' {
            return @(
                @{ Name = 'versus-host'; Args = @('-mp-smoke=versus-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=versus', '-mp-versus-knockout=20', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'versus-guest'; Args = @('-mp-smoke=versus-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Rival', '-mp-mode=versus') }
            )
        }
        'intel' {
            return @(
                @{ Name = 'intel-host'; Args = @('-mp-smoke=intel-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance') },
                @{ Name = 'intel-guest'; Args = @('-mp-smoke=intel-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'threats' {
            return @(
                @{ Name = 'threats-host'; Args = @('-mp-smoke=threats-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance', '-mp-trace-threats') },
                @{ Name = 'threats-guest'; Args = @('-mp-smoke=threats-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'breather' {
            return @(
                @{ Name = 'breather-host'; Args = @('-mp-smoke=breather-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-mode=operator', '-mp-nosave', '-mp-allow-second-instance', '-mp-trace-threats') },
                @{ Name = 'breather-guest'; Args = @('-mp-smoke=breather-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', '-mp-mode=operator') }
            )
        }
        'soak' {
            $m = @()
            if ($Mode) { $m = @("-mp-mode=$Mode") }
            return @(
                @{ Name = 'soak-host'; Args = @('-mp-smoke=soak-host', "-mp-autohost=$Port", '-mp-name=Host', '-mp-nosave', '-mp-allow-second-instance', "-mp-soak-minutes=$SoakMinutes", "-mp-soak-keys=$SoakKeys") + $m },
                @{ Name = 'soak-guest'; Args = @('-mp-smoke=soak-guest', "-mp-autojoin=127.0.0.1:$Port", '-mp-name=Guest', "-mp-soak-minutes=$SoakMinutes") + $m }
            )
        }
        'makesave' { return @(@{ Name = 'makesave'; Args = @('-mp-smoke=makesave') }) }
        'continue' { return @(@{ Name = 'continue'; Args = @('-mp-smoke=continue', '-mp-name=Guest') }) }
        'steam' { return @(@{ Name = 'steam'; Args = @('-mp-smoke=steam', '-mp-nosave', '-mp-name=Host'); Steam = $true }) }
        default { return @(@{ Name = $Name; Args = @("-mp-smoke=$Name") + $ns }) }
    }
}

# Starts the runs, waits for their JSON results, prints them and kills every process it started.
# Returns $true when every run passed.
function Invoke-SmokeRuns($runs, [int]$Timeout) {
    $procs = @()
    $allPass = $false
    try {
        foreach ($r in $runs) {
            $result = Join-Path $data ("smoke-" + $r.Name + ".json")
            if (Test-Path $result) { Remove-Item $result -Force }
        }
        foreach ($r in $runs) {
            if ($r.Steam) {
                # Steam sets these when it launches a game; without them SteamAPI_Init fails outside the client.
                $env:SteamAppId = $WttgSteamAppId
                $env:SteamGameId = $WttgSteamAppId
            }
            try { $procs += Start-Game $game $r.Args } finally {
                Remove-Item Env:SteamAppId -ErrorAction SilentlyContinue
                Remove-Item Env:SteamGameId -ErrorAction SilentlyContinue
            }
            Start-Sleep -Seconds 8 # the first process must release the single-instance mutex (plugin start) before the next one starts
        }

        $deadline = (Get-Date).AddSeconds($Timeout)
        $pending = @($runs | ForEach-Object { $_.Name })
        while ($pending.Count -gt 0 -and (Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 2
            $pending = @($pending | Where-Object { -not (Test-Path (Join-Path $data ("smoke-" + $_ + ".json"))) })
            $alive = @($procs | Where-Object { -not $_.HasExited })
            if ($pending.Count -gt 0 -and $alive.Count -lt $procs.Count) {
                Write-Host 'a game process exited before writing its result'
                Start-Sleep -Seconds 3
                $pending = @($pending | Where-Object { -not (Test-Path (Join-Path $data ("smoke-" + $_ + ".json"))) })
                break
            }
        }
        # give the processes a moment to quit on their own
        $grace = (Get-Date).AddSeconds(15)
        while ((@($procs | Where-Object { -not $_.HasExited })).Count -gt 0 -and (Get-Date) -lt $grace) { Start-Sleep -Seconds 1 }

        $allPass = $true
        foreach ($r in $runs) {
            $file = Join-Path $data ("smoke-" + $r.Name + ".json")
            if (-not (Test-Path $file)) {
                Write-Host ("[" + $r.Name + "] NO RESULT (timeout " + $Timeout + " s)")
                $allPass = $false
                continue
            }
            $j = Get-Content $file -Raw | ConvertFrom-Json
            Write-Host ("[" + $r.Name + "] " + $j.result.ToUpper() + " in " + $j.duration_s + " s")
            foreach ($c in $j.checks) {
                $mark = 'FAIL'
                if ($c.pass) { $mark = 'pass' }
                Write-Host ("  " + $mark + "  " + $c.name + "  " + $c.detail)
            }
            foreach ($p in $j.facts.PSObject.Properties) { Write-Host ("  fact " + $p.Name + " = " + $p.Value) }
            if ($j.result -ne 'pass') { $allPass = $false }
        }
    } finally {
        foreach ($p in $procs) { Stop-GameTree $p }
        Start-Sleep -Seconds 1
        $left = @(Get-Process -Name 'WTTG2' -ErrorAction SilentlyContinue | Where-Object { $procs.Id -contains $_.Id })
        if ($left.Count -gt 0) { Write-Host 'warning: some game processes are still running' }
    }
    return $allPass
}

function Get-SaveState([string]$Path) {
    if (-not (Test-Path $Path)) { return 'absent' }
    $i = Get-Item $Path
    $h = (Get-FileHash $Path -Algorithm SHA256).Hash.ToLower()
    return ('exists, ' + $i.Length + ' bytes, written ' + $i.LastWriteTimeUtc.ToString('o') + ', sha256 ' + $h)
}

$timeouts = @{ load = 150; newgame = 420; assistant = 720; pair = 540; makesave = 150; continue = 420; steam = 240; mirror = 720; cameras = 300; survey = 300; props = 600; camaudit = 420; pmsurvey = 360; pmodel = 360; pmfeeds = 960; guard = 960; 'coop-death' = 960; director = 1500; versus = 1400; 'versus-attacks' = 1400; 'versus-link' = 1400; anomaly = 1500; cheats = 1650; operator = 720; building = 900; ui = 900; threats = 1100; breather = 840; intel = 840; soak = (60 * $SoakMinutes + 720) }
$exit = 1

if ($Scenario -ne 'save') {
    if ($TimeoutSec -le 0) { $TimeoutSec = $timeouts[$Scenario] }
    if (Invoke-SmokeRuns (Get-Runs $Scenario) $TimeoutSec) { $exit = 0 }
} else {
    if (@(Get-Process -Name 'WTTG2' -ErrorAction SilentlyContinue).Count -gt 0) {
        Write-Host 'WTTG2.exe is running: close the game first (this scenario backs up and restores the save file)'
        exit 1
    }
    $save = Get-SaveFile $game
    $hadSave = Test-Path $save
    $backup = $null
    $ok = $true
    try {
        if ($hadSave) {
            $backupDir = Join-Path $data 'save-backup'
            New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
            $backup = Join-Path $backupDir ('WTTG2.gd.' + (Get-Date).ToString('yyyyMMdd-HHmmss'))
            Copy-Item $save $backup -Force
            Write-Host ('backed up the existing save to ' + $backup)
        } else {
            Write-Host 'no save on this PC: creating a sentinel save with the game''s own writer'
            $ok = Invoke-SmokeRuns (Get-Runs 'makesave') $timeouts['makesave']
            $j = Get-Content (Join-Path $data 'smoke-makesave.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
            if ($null -ne $j -and $j.facts.save_path -and ([IO.Path]::GetFullPath($j.facts.save_path) -ne [IO.Path]::GetFullPath($save))) {
                Write-Host ('save path mismatch: the game uses ' + $j.facts.save_path + ', the script expected ' + $save)
                $ok = $false
            }
            if (-not (Test-Path $save)) { $ok = $false }
        }
        $state0 = Get-SaveState $save
        Write-Host ('save before: ' + $state0)
        if ($ok) {
            foreach ($step in @('newgame', 'continue', 'pair')) {
                $t = $timeouts[$step]
                $pass = Invoke-SmokeRuns (Get-Runs $step $false) $t
                $state = Get-SaveState $save
                $same = $state -eq $state0
                $mark = 'FAIL'
                if ($same) { $mark = 'pass' }
                Write-Host ('  ' + $mark + '  save file byte-identical after ' + $step + ': ' + $state)
                if (-not ($pass -and $same)) { $ok = $false }
            }
        }
        if ($ok) { $exit = 0 }
    } finally {
        if ($hadSave) {
            Copy-Item $backup $save -Force
            Write-Host ('restored the save from ' + $backup + ' (the backup is kept)')
        } elseif (Test-Path $save) {
            Remove-Item $save -Force
            Write-Host 'removed the sentinel save (this PC had no save before)'
        }
    }
}
if ($exit -eq 0) { Write-Host "SMOKE $Scenario PASSED" } else { Write-Host "SMOKE $Scenario FAILED" }
exit $exit
