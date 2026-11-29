# Playtests

Test results per chunk: automated smoke runs in the real game (`tools/smoke.ps1`) and the human two-player
checklists for the owner and the friend. Newest first.


## Keys without a click, review M8 lows (10 Nov 2026, 0.15.2, protocol 1.13)

The owner's key report (decisions R138) and the cheap lows of review M8: the cue seed on the victim's side (L-1, R139), a play's price taken
at SEND (L-2, R140). Unit tests: **937 passed, 0 failed** (new: each key mode by its own event, a key-less page in every mode, once each;
the wallet's hold at SEND, settle and give-back; the window's rounding); `dotnet build`: 0 errors, 0 warnings. `tools/package.ps1 -Test`
and `tools/package-installer.ps1`: `dist/WTTG2MP-0.15.2.zip` and `dist/WTTG2MP-0.15.2-installer.zip` hold the deployed, smoked DLL
(sha256 `e8331e2cec2560265bfb2cc16f7c7ce00beb72b9d59b909f76866224a7f54750`; the `-Test` build was byte-identical, checked inside both zips).

### Smoke runs (real game, two instances on one PC, TCP loopback; all on the DLL above)

| Scenario | Result (host / guest checks) |
|---|---|
| `versus-attacks` (cues from each side's own seed, pinned by `SmokeCueSeed`; the price at SEND) | pass 76 / 7, 0 exceptions |
| `versus` (both death rules, the knock-out and its return) | pass 46 / 11, 0 exceptions |
| `assistant` (single player; the keys without a click) | pass 40 |
| `director` (mode B unchanged: the wallet and cue code is mode D only) | pass 14 / 57, 0 exceptions |

New checks:
- `assistant`: `plain_sight_key_found_when_the_browser_shows_its_page` (key 4 on its home page, keys found 2 -> 3, through the game's
  `GotoURL` and its own tapped check), `source_code_key_found_when_its_source_is_opened_not_by_the_visit` (key 7 on a sub page
  `.../enter.html`: 3 after the loaded visit, 4 after the code button, the source viewer open), `keys_tab_lists_the_keys_found_without_a_click_and_no_other`
  (4 rows, no hash of an unfound key). The two pages get the modes for the test and have them put back (random webs).
- `versus-attacks`, both directions: `price_leaves_the_counter_at_send` ("Blackout|500->470|held 30" right after SEND); the existing
  `cult_with_a_sign` / `lucas_comes_without_a_sign` pass with the cue seeds now set on each side.

An earlier series on the first 0.15.2 build had the same results except `assistant`, which failed twice: once on the random-web word flake
(a wifi password "hitman" / "black" is also a word of the threat guide or a tenant's notes; passwords are now checked on the Wifi tab only,
where one could be shown), once because a key page took longer than 10 s to load (the game's loading time follows the wifi signal; now
40 s), and in one world the check found fewer than two unfound key home pages (now any tapped page, sub pages too). Smoke code only;
the whole series was then rerun on the final DLL (above). Not smoked: L-3 (a real save file in a versus run). The human checklist of
step 4 is still unplayed.


## Mode D review M8 fixes (10 Nov 2026, 0.15.1, protocol 1.13)

The fixes of review M8 (decisions R135-R137): the coin guard (H-1), the police tip-off (H-2), the respites after a knock-out (M-1).
Unit tests: **923 passed, 0 failed** (8 new in `VersusReviewFixTests`, two updated for 1.13); `dotnet build`: 0 errors, 0 warnings.
`tools/package.ps1 -Test` and `tools/package-installer.ps1`: `dist/WTTG2MP-0.15.1.zip` and `dist/WTTG2MP-0.15.1-installer.zip` hold the
deployed, smoked DLL (sha256 `184caa9cb824ed96756e198e7ab16b862672e00066e8bee5da0686921ad940ca`; the `-Test` build was byte-identical,
checked inside both zips).

### Smoke runs (real game, two instances on one PC, TCP loopback; one series, one retry allowed)

| Scenario | Result (host / guest checks) |
|---|---|
| `versus-attacks` | pass 74 / 7 (9 new checks, below), 0 exceptions |
| `versus` (both death rules; race 2 runs the knock-out return with the new respite restart) | pass 46 / 11 |
| `versus-link` (coins through the guard's top-up, knocked-out refusal) | pass 25 / 12 |
| `director` (mode B: the police card still cuts to 60 s) | pass 14 / 57 |
| `cheats` (the coin cheats through the patched coin methods, guard off) | pass 105 / 110 on the retry; the first run was the known startup flake ("a game process exited before writing its result") |
| `load` (hook audit green with the 8 new entries) | pass 7 |

New `versus-attacks` checks, both directions (`h2g_`, `g2h_`):
- `coin_guard_takes_back_a_trainers_coins`: the attacker's counter written by reflection to 99999 -> back at 500 within 0.5 s, catch 0 -> 1,
  toast "Coins appeared outside the game: 99499 taken back (Rival sees it)".
- `coin_guard_shown_to_the_rival`: the rival's count 0 -> 1 and its window log "Host: 99499 coins taken back (they appeared outside the game)".
- `tipoff_keeps_the_trace_time`: the card sent (40 coins), the victim's trace 150.0 -> 145.0 s in 5.0 s (not cut).
- `tipoff_raises_the_police_roll`: the victim's tip-off on, the roll's chance "26% -> 63%".
- `tipoff_ends_when_offline`: offline, the trace and the tip-off end.
- `end_card_shows_coins_taken_back`: both columns 1x 99499, the row on the card.

Not smoked: the tipped-off roll itself (it would end the race by a raid; the formula is unit-tested, the prefix swaps one field);
M-1's respite after the return (unit-tested; `versus` race 2 runs the code path). The human checklist of step 4 is still unplayed.


## Mode D "Hacker vs Hacker", step 4: smoke, regressions, release (10 Nov 2026, 0.15.0, protocol 1.12)

The full versus smoke (race, attacks, link and resume), the regressions, the screenshots looked at, three small fixes (decisions R131-R134)
and the release. Unit tests: **915 passed, 0 failed** (one new: the `Playing` snapshot); `dotnet build`: 0 errors, 0 warnings. The packages
`dist/WTTG2MP-0.15.0.zip` and `dist/WTTG2MP-0.15.0-installer.zip` hold the deployed, tested DLL (sha256
`e289e44f54f2f9bf2a4d000f84163668ed78fe9f9945245553566051c4aa407d`, checked inside both zips; `package.ps1 -NoBuild` from the tested build).

### Smoke runs (real game, two instances on one PC, TCP loopback)

Series 1 on the first 0.15.0 build (one retry allowed), then the last fix (smoke code only) and the scenarios that touch the changes again on
the final DLL above:

| Scenario | Result (host / guest checks) |
|---|---|
| `versus` (part 1: the race, both death rules) | pass 46 / 11; again on the final DLL: pass |
| `versus-attacks` (part 2: every card both ways, window, coins, cue, end card) | pass 65 / 7 (two new checks: both end-card columns filled); again on the final DLL: pass |
| `versus-link` (**new**, part 3: link loss and resume, knocked-out refusal, doll maker, leaving) | pass 25 / 12; final DLL: pass |
| `director` (mode B) | pass 14 / 57 (71, as before the mode D work) |
| `operator` (mode E) | pass 18 / 53 |
| `guard` (mode A) | pass 9 / 61 |
| `cheats` | pass 105 / 110 |
| `anomaly` | pass 11 / 61 |
| `assistant` | pass 37 on the final DLL; **failed twice on the first build with a false positive of the smoke itself**, see below |
| `load` | pass 7 (final DLL) |
| `steam` (Steam client online: lobby, invite path) | pass 18; a first run an hour earlier failed twice with `k_EResultNoConnection` while the Steam client was reconnecting (its own log), not a code problem |

- **`versus-link` in detail** (the plan's left-over items): a Virus trap "at the PC" armed on the guest's world (20 coins); the guest dropped its
  link: the host's panel read "connection lost - 2:00 left to come back", the attack window refused with "the rival is offline" (nothing sent,
  coins unchanged), the host's world ran on; the guest resumed after 2.0 s, the trap was there again in the guest's engine and on the host's
  board, the coins paid once (500 -> 480), the cancel by the click path gave all back (500). In "Knocked out" the guest died and its world
  reloaded from the copy: a Knock sent meanwhile was refused with `KnockedOut` and cost nothing; the race was not decided by the knock-out.
  After "Wake the building" and the page's own event the doll maker card was sent (80 coins) and the visit started or waited for the hacker to
  sit at the PC (the mod's own rule); then the guest left for good: **NO RESULT** on both screens, both worlds went on, no exception.
- **Not covered by a smoke** (still for the human race): a lost link while a rival's lethal attack is armed to fire during the gap; the
  doll maker's whole visit through to the hacker's survival; "gone for good" with the host as the one who leaves (the unit tests and the
  guest-side check of `EndSession` cover the logic).
- **Screenshots looked at**: `smoke-versus-panel-720/1080.png` (panel readable at both sizes), `-pause-guest` (opaque PAUSED card),
  `-knockout-guest` (back in 0:20, the penalty), `-attack-window-h2g` (Rival.exe: rows with prices, status lines, the log),
  `-attack-end-host` / `-end-guest` (the cards), `-link-noresult-host` (NO RESULT). Found by looking: the winner's own column of the end card
  was "-" (fixed, R131); the `-link-noresult-host` card has no rival numbers (known, R134).

### Findings fixed in this step (small)
1. The end card's column of a world that was still playing when the race was decided (R131).
2. A deadly threat still running at the result was logged as "killed you" for the winner (R132); a no-result card keeps the own attack numbers.
3. The `assistant` smoke's leak check matched passwords as substrings: the game's wifi passwords are plain words ("star", "mark"), which the
   panel's own text contains inside "start" and "key mark", so the smoke failed on random webs (passed once, failed twice, then passed
   with whole-word matching). Smoke code only; no product change.

### Human checklist (owner + friend, both on 0.15.0; mode D is complete in code but no human has played it)
- [ ] Host: F8, mode "Hacker vs Hacker (D)", Death "Death loses" (default). The friend joins by Steam invite (the invite shows the mode and the
      death rule). Host: New Game. Both see "Waiting for ...", then 3-2-1 together; the friend's game starts by itself.
- [ ] **Same web**: each opens the same key site: the same key text; both Assistants (F6) show the same run id on their first tab.
- [ ] **Panel**: top right, the rival's keys, game clock and state; F7 hides it. After one finds a key the other sees it within a second.
- [ ] **Pause**: each presses Esc once: the other sees "<name> paused the game", no sound runs on, the PC cannot be clicked; only the pauser
      resumes.
- [ ] **Attacks (F5, Rival.exe)**: each sends every kind of attack at least once (knock, message, false alert, virus, blackout, hacker
      attack, police trace, breather, cult, Lucas, doll maker after visiting his site, wake the building) and arms one trap ("outside the
      apartment", "at the PC"), cancels one. Check: the window says why a card cannot be played; a refused card costs nothing; coins go down by
      the price; the window closes by itself when a threat starts in your apartment.
- [ ] **Survivable**: say for each attack whether it felt survivable with correct play; whether the prices (knock 10, virus 20, blackout 30,
      Lucas 60, ...) let attacks happen with the 100 starting coins or are too dear / too cheap; whether the game's own threats at 70 % plus
      the attacks were too much.
- [ ] **The cue**: a deadly attack should be announced only by a faint sign (a quiet knob sound or a short flicker) 1-4 s before, and about one in
      four without any sign. Say whether that was fair, too obvious or too hidden.
- [ ] **Panel enough?** Did you miss anything about the rival (it shows keys, clock and state only, by the owner's answer)?
- [ ] **One race to the end**: one death or one ending decides. Read both end cards (result, cause, both columns, attacks sent and received,
      the timeline); the loser's game goes to the title, the winner plays on. A second race: the host goes to the title and starts New Game,
      the friend follows.
- [ ] **One race with "Knocked out"** (host picks it in F8): die once, wait out the card (60 s), check the coins (-30 %), notes (half) and one
      key lost, play on; the rival's attacks wait while you are out ("the rival is knocked out").
- [ ] **A lost link**: the friend turns their network off for 20 s: the panel says "connection lost", attacks say "the rival is offline", both
      worlds go on; after it returns the traps are still there. If the friend closes the game, the race ends with NO RESULT.
- [ ] After the session: both single-player saves (Continue) are as before (a race never saves).

Result: ____

## Mode D step 3: the attacks (10 Nov 2026, still 0.14.4, protocol 1.12)

Mode B's engine moved out (decisions R128), an engine in each versus world, the attack window on F5, coins, the subtle cue, the log
lines and the end card's attack columns (R129, R130). Unit tests: **914 passed, 0 failed** (3 new: a late world on the card, the attack
lines, the coin price of a run); `dotnet build`: 0 errors. Tested DLL sha256 `68deea63a19bc1f88c118fc3c15de969a907c48099c065958a82c3f8219ca2c8` (the deployed one;
no package built in this step).

### Smoke runs (real game, two instances, TCP loopback)

- **`director`** on the moved engine before any versus code: **71/71** (as before the move); again on the final code: **71/71**.
- **`versus-attacks`** (new, part 2): **pass, host 63/63, guest 7/7**, 0 exceptions on both. The game's own threat timers stood (rate
  0 by the smoke) so every threat was an attack; the race seed was chosen so each side's first deadly attack has a sign and the second
  none. In **both directions**: Rival.exe opens with F5 and closes with F5; a knock in the grace by the click path (row, SEND: 10 coins
  taken, the victim's engine fired, the attacker's world untouched); Lucas refused "threats not begun", then after Wake (40 coins)
  "not armed yet", then in the grace "grace"; too few coins refused before sending ("needs 60 coins (5 free)", the victim's engine saw
  no play); blackout (victim's power OFF, attacker's ON, 30 coins); cult with a sign (a flicker, mutex CULT, no text toast); Lucas
  refused by the lethal respite after the cult, then sent without a sign (mutex HITMAN, no sign); the smoke's cheat hitman (a "game"
  threat) makes the rival's Lucas wait ("respite 1:29"); the police trace refused while the victim is offline, then cut to 58 s
  online; the hacker attack (being hacked); the virus; the taunt (banner "RIVAL HOST: smoke says hi"); the false alert refused without
  the scanner and sent with one; the breather armed at the dead drop wins the game's roll there; the doll maker refused before his
  site was visited (nothing taken); a Lucas trap "outside the apartment" quiet in the main room and fired in the hallway; a cult trap
  cancelled by the window's CANCEL click (all 50 coins back); both windows' logs name the attacks, the victim's never shows an armed trap.
  The guest's death ends the race: both engines stop; both end cards show the same attack columns (each side sent and received 12,
  430 coins spent and 50 back; deadly attacks survived 4/5 in the host's world and 5/5 in the guest's; refused plays) and the merged timeline ("Lucas from Rival").
  Screenshots looked at: `smoke-versus-attack-window-h2g.png` / `-g2h.png` (the window at 720p: rows, prices, status lines from the
  rival's world, the both-ways log), `smoke-versus-attack-end-guest.png` / `-end-host.png` (the end card with the attack rows),
  `smoke-versus-attack-cult-*.png` (the victim during the cult: dark, the panel only, no text naming the attack).
  An earlier run failed 13 checks, all from the smoke's own order (it played "Wake the building" inside the opening grace, which the
  grace rightly refuses, so the night's threats never began); reordered, then green.
- **`versus`** (part 1) rerun on the step 3 code: **pass, host 46/46, guest 11/11**.

Not covered yet (step 4): the simulated link loss and resume with an armed trap and open reservations, "gone for good" during attacks,
the doll maker card played (only its refusal), an attack against a knocked-out player in the game (Core-tested).

## Mode D step 2: two own worlds, the race (10 Nov 2026, still 0.14.4, protocol 1.12)

The race without attacks (decisions R125-R127): `OwnsWorld` / `SendsWorld`, both saves isolated, the same web from the host's seed,
the start hold and 3-2-1, the pause both ways, the lobby's mode D with its settings, the race end and the end card, the rival panel,
both death rules ("Knocked out": the world copied at the death and continued with the penalty) and the game's threats at 70 %. Unit
tests: **911 passed, 0 failed** (two lobby tests now expect Versus to be adopted); `dotnet build`: 0 errors. Tested DLL sha256
`21fb926990b501b2869c20e61debf8fcb721e45d799ba5b7341ab899a50a08b0` (the deployed one; no package built in this step).

### Smoke runs (real game, two instances, TCP loopback)

- **`versus`** (new, part 1): **pass, host 46/46, guest 11/11**, 0 exceptions on both. Two races in one session:
  - race 1 ("Death loses"): the host's world held at its `TheGameIsLive` (time scale 0, `Time.time` standing, Esc blocked) until the
    guest's world was live and held; the seed 7.9 KB (46 objects: keys, wikis, 90 sites, 43 wifi networks); the countdown card 3-2-1;
    both released together (race times 2.01 and 1.84 s two seconds after GO, the difference is the frame and message delay of the
    measurement); the guest's world no mirror (mirror off, 0 kill-switch skips, 0 world messages); the same run id, the same sites,
    pages and site flags (the guest's data has 0 wrong site flags, the host's own data the game's 4, R119), the same wifi networks;
    a key revealed on the host showed "Keys 1/8" on the guest's panel within 1.5 s; the pause both ways (the held side: the game's
    pause events, game state PAUSED, the menu at alpha 0, the opaque card, Esc blocked, both race clocks standing to the millisecond,
    the guest's own resume refused, released with time scale 1 and LIVE); the guest's death (`TriggerGameOver("KILLED")`): YOU WIN /
    YOU LOSE on the two end cards, "Rival died (KILLED) at 10:00 PM"; the winner plays on.
  - race 2 ("Knocked out", 20 s for the smoke): the guest found two keys and wrote four notes, Lucas was sent (mutex HITMAN, breaker
    lock-out and save lock on), then `TriggerHardGameOver("ASSASSINATED")`: no game over; the knock-out card; the host's panel showed
    the rival knocked out; the world went to the title and came back as a Continue of its copy after 29 s real (the out-time was over
    by then): coins 10 -> 7, notes 4 -> 2, keys 2 -> 1 and key files 2 -> 1 (the plan's "3 coins, 2 notes and key 1"), the enemy mutex
    IDLE, no breaker lock-out, no save lock, time scale 1, no game lock, no hitman, the same run id (the same world); the race went on;
    the host's forced ending won ("Host reached the ending at 10:01 PM in 0:32"), the guest lost on its card and got its game over.
  - Saves: both guarded (the host also by the versus guard, not only `-mp-nosave`); there was no save file on this PC, so "untouched"
    only shows that none was created; `WriteData` and `ClearGameData` were blocked on both sides.
  - Screenshots looked at: `smoke-versus-panel-720.png` / `-1080.png` (the panel at the top right, readable at both sizes),
    `-hold-host.png`, `-pause-guest.png` / `-pause-host.png` (opaque PAUSED card), `-knockout-guest.png` (KNOCKED OUT, back in 0:20,
    the reason and the penalty), `-rival-ko-host.png`, `-end-host.png` / `-end-guest.png`, `-end2-host.png` / `-end2-guest.png` (the
    end cards; the timeline shows "Rival: knocked out" and "Rival: back in the race").
  - Two earlier runs found two bugs, fixed before this run: the guest's "held" flag was sent while its world was still loading (the
    host started the countdown too early), and the coin penalty did nothing in a world that never changed its coins (the game saves
    its coin counter only after the first change; the copy now gets one).
- **`operator`** (regression): **pass, host 18/18, guest 53/53**, on the same DLL.
- **`director`** (regression): host 14/14; guest 56/57, the one failure `summary_marks_the_robot` ("robot cards 2, auto mode on 2.5 s":
  the fast smoke robot played its two cards within 2.5 s of run time and the check wants more than 3 s); a rerun failed the same way.
  To rule out this step, the director smoke ran on the step 1 DLL (2d8a913, built in a temporary worktree, deployed and then replaced by
  the step 2 DLL again): **pass 71/71**. The host logs of all three runs show the same sequence (auto on, the robot's knock, its
  blackout, the smoke's `robotsoon` switching auto off); only the robot's random gap between its two cards differed (2.1 s in the
  passing run, 0.9 s in the failing ones), so auto mode was on for 3.4 s or 2.5 s of run time: the check's threshold was flaky, not
  mode B. The check now wants more than 1 s (the summary shows the robot line from 0.5 s on). Rerun with that: **`director` pass, host
  14/14, guest 57/57** ("auto mode on 1.9 s"), DLL sha256 `804fb6aa63738ba775fdf12a6531b2346ee920e518d07cc23b828ec25dc20c4c` (the
  step 2 code plus the smoke threshold; `versus` and `operator` ran on `21fb9269...`, which differs only in that smoke check).

### Known limits of this step
- The end card's rival column is empty ("-") for a rival who had no end of their own when the race was decided (the rival was still
  playing); their knock-outs show in the timeline only.
- No attacks yet (step 3): the attack columns of the end card are 0.

### Human checklist (owner + friend, when convenient; mode D is not released)
- [ ] Host: F8, mode "Versus (D)", Death loses; friend joins (Steam invite shows the mode). Host: New Game. Both see "Waiting for
      ...", then 3-2-1 together; the friend's game starts by itself a few seconds after the host's.
- [ ] Both open the same key site: the same key. The panel (top right) shows the rival's keys and clock; F7 hides it.
- [ ] Each presses Esc once: the other's screen shows "<name> paused the game", no sound runs on, the PC cannot be clicked; only
      the one who paused can resume.
- [ ] One dies: both end cards; the winner plays on, the loser's game goes to the title. Next race: the host goes to the title and
      starts New Game; the friend follows.
- [ ] One race with "Knocked out": die once, wait out the card, check the coins, notes and keys, play on; check nothing of the threat
      that killed you is still there.
- [ ] After the session: both single-player saves (Continue) are as before.

Result: ____

## Timed sites in the Assistant (7 Nov 2026, 0.14.4)

The Assistant's Sites tab starts with the timed deep-web sites (open or shut now, closes/opens at with the time left), through the
console's own reader and formatting (R118). Setup: mod **0.14.4**; `dist/WTTG2MP-0.14.4.zip` sha256
`b30a4fddea6de4a92c4c6444e88070114c6eea1ee923b442fb7cb8f2a05fecfd`, installer `dist/WTTG2MP-0.14.4-installer.zip` sha256
`4d62798fa254cbfc639a097fa3b4e9fd783c86d8b677af34e62d88cd116a49f8`, DLL sha256
`3189caa6319b919506b8faadfbb00c0ed98da06a93c3a8e788cd3117128e95b2` (`tools/package.ps1 -Test` built it, ran the tests and packed it;
the zips were packed again with `-NoBuild` after the README lines were added; `tools/package-installer.ps1` ran; a scan of both zips for
the user name, `Users\`, `AppData` and `SteamLibrary`: no hit). Unit tests: **872 passed, 0 failed** (7 new); `dotnet build`: 0 warnings.

**Not yet run in the game.** The owner's `WTTG2.exe` was running when the work began (checked with `tasklist`: PID 26776), so no game
was started, no smoke was run and nothing was deployed or touched in the game folder. Unverified in the game: the layout of the new
block at 720p and 1080p (11 rows above the visited list; the screenshots of the assistant smoke show it), the live refresh, and the
console list, whose code was moved into Core unchanged but not looked at again. The assistant smoke got one new check
(`sites_tab_lists_the_timed_sites_with_their_hours`), written and compiled but not run: `tools/smoke.ps1 -Scenario assistant` when the
game is closed (the packages hold a DLL that has not been smoke-tested).

Human check (owner, single player, a minute): F6, Sites tab: the timed sites are listed, open ones first with "closes ... (m:ss)", shut
ones with "opens ...", the numbers count down live and match the game clock; skip time with the cheat window and they follow; the
visited list is below and still scrolls; no address and no key hint anywhere in the block. As host in mode A/B the console's
"Timed sites" shows the same times.

## Director's cult card in a blackout (7 Nov 2026, 0.14.3)

Mode B: the Cult (Noir) card is playable while the power is off; the host plays a normal spawn of the hacker's room by itself, since the
game's `attemptSpawn` refuses in the dark (R117). Setup: mod **0.14.3**; `dist/WTTG2MP-0.14.3.zip` sha256
`c94b3cc8d85c25bcb371ef3754e78e1b002d7316d41460a5e0939afa01f24d0f`, installer `dist/WTTG2MP-0.14.3-installer.zip` sha256
`4df90b1d11b4a6de76a6bd66ce11e15b585adf90e1f83d88dfbe173efcb2d1d3`, DLL sha256
`9b96fd7ef7e544684cb3ca21981c7eba1f5425325b0e6166578986e65bccb4e1` (`tools/package.ps1 -Test` built it, ran the tests and packed it;
`tools/package-installer.ps1` ran; a scan of both zips for the user name, `Users\`, `AppData` and `SteamLibrary`: no hit). Unit tests:
**865 passed, 0 failed** (2 new, 1 row removed); `dotnet build`: 0 warnings.

**Not yet run in the game.** The owner's `WTTG2.exe` was running when the work began, so no game was started, no smoke
(`tools/smoke.ps1 -Scenario director`) was run and nothing was deployed or touched in the game folder. Unverified in the game: the
host's `SpawnCultInTheDark` (the figure appears in the dark, the mutex frees at its end, `LockedOut` and `LockSave` are released by the
game's `DeSpawn`) and the deck line in a blackout. The director smoke has no blackout-then-cult step yet. The packages hold a DLL
that has not been smoke-tested: run `tools/smoke.ps1 -Scenario director` when the game is closed before the friend gets the zip.

Human check (owner, mode B): play the blackout card, then the cult card while it is dark: a figure appears in the room, the deck says
nothing about the power; in a room without a normal cult spawn (the bathroom) the line says "no spawn here".

## Director's police trace (7 Nov 2026, 0.14.2)

Mode B: the game's own police trace now runs (the director's hold no longer stands it still; the owner's screenshot showed the
police timer frozen at 17:18) and the trace card is playable only when the game itself could run a trace now (R116). Setup: mod
**0.14.2**; `dist/WTTG2MP-0.14.2.zip` sha256 `2d26beac5e9c83f68740ce02453667a4e524cf4e25a227be052b9748752d8777`, installer
`dist/WTTG2MP-0.14.2-installer.zip` sha256 `57cdb857fcaf54ee02ef9bb01526783e9996e3f963965b13b12274a022d0ec8b`, DLL sha256
`d2dee580624112cd0e0a6acf7669fb920697638c108d233c8a199c6b566f8d8e` (`tools/package.ps1 -Test` built it, ran the tests and packed it;
`tools/package-installer.ps1` ran; both zips hold that DLL; a scan of both zips for the user name, `Users\`, `AppData` and
`SteamLibrary`: no hit). Unit tests: **864 passed, 0 failed** (2 new: the rule in `DirectorTests`, the robot in `RobotTests`);
`dotnet build`: 0 warnings.

**Not yet run in the game.** The owner's `WTTG2.exe` was running during the whole session, so no game was started, no smoke
(`tools/smoke.ps1 -Scenario director`) was run and nothing was deployed or touched in the game folder. Unverified in the game: the
hold leaving the trace alone (the console's trace counts down on its own and ends in the game's roll), the new deck lines, and the
existing director smoke's trace steps (written for the standing trace: `trace_at_60_s_on_the_console` should still hold, the
offline step too; a run may need a fix in the smoke itself). The packages hold a DLL that has not been smoke-tested: run
`tools/smoke.ps1 -Scenario director` when the game is closed before the friend gets the zip.

Human check (owner, mode B, a few minutes): go online with the threats begun and watch the console's police timer move; with the
trace running play the trace card (it jumps to 60 s); go offline, then try the card (the line says "the hacker is offline").

## Assistant panel 2 (7 Nov 2026, 0.14.1)

The Assistant window (F6) gets four new tabs (R115): the **Wifi helper** (every network with its kind, trace, how to crack it and where
the signal is best, from the game's own definitions), **Tenants** (all tenants, the doll maker's targets, a search), the **Threats**
guide and the **Lucas** trainer (the game's own sounds). Setup: mod **0.14.1**; `dist/WTTG2MP-0.14.1.zip` sha256
`3d061093e4aea7ee9b0ad2490c6c44de45894bd16fa96cfa141b34f66a8fc81c`, installer `dist/WTTG2MP-0.14.1-installer.zip` sha256
`c506829d2c3169dac227698d91b2feb80be51714cb4362f3a4b51fb0d24b7e0b`, DLL sha256
`db1d5127d982a3750fb319b52873f3c1c304da51f74a2cbe1c8ceb8f07673b57` (`tools/package.ps1 -Test` built it, ran the tests and packed it;
`tools/package-installer.ps1` ran; both zips hold that DLL; no user name or profile path in the zip's DLL or readme). Unit tests:
**862 passed, 0 failed** (78 new: `WifiGuideTests` 28, `TenantBookTests` 22, `ThreatGuideTests` 9, `LucasTrainerTests` 19); `dotnet build`:
0 warnings.

### What was NOT run (read this first)

**No smoke was run for 0.14.1 and this DLL has not been started in the game.** The owner's `WTTG2.exe` was running during the whole
session, so by the rule of the task no game was started, no smoke was run and nothing was deployed or touched in the game folder. (One
`tools/smoke.ps1 -Scenario assistant` call was made by mistake after a process list that was cut off; its deploy step failed on the
locked DLL before any game process was started and copied nothing: the deployed DLL is still the 2 Nov one.) Consequences:

- The new pages are compiled and their logic is unit-tested, but their drawing, their reading of the live game (the dongle spots,
  the crackers' components, the tenant table, Lucas's definition, the sound table) and the audio are **unverified in the game**. The
  hook audit's 62 new targets were not run either (their names are copied from the decompiled code).
- Smoke `assistant` was extended in code (checks for every new tab, screenshots `smoke-assistant-{wifi,tenants,threats,lucas}-{720,1080}.png`)
  and compiles, but it **has never run**: the first run may need fixes in the checks themselves.
- The `operator` smoke (F6 check) was not rerun; 0.14.1 changes nothing in it (F6 still toggles the panel) but its screenshot-free
  checks still have to be run on the final DLL.
- The packages hold a DLL that has not been smoke-tested (unlike every earlier package: R114's promise "the zip holds the tested DLL" is
  **not kept** for 0.14.1). Do not hand the zip to the friend before the series below passed on this exact DLL; if the series needs
  a fix, rebuild and package again (memory: package the deployed DLL with `-NoBuild`).

### To run when the game is closed (in this order, one DLL)
1. `tools/smoke.ps1 -Scenario assistant` (deploys), look at `BepInEx/wttg2mp/smoke-assistant-*.png` at 720p and 1080p (readable text, no
   overlap, the tab bar's seven labels fit).
2. `tools/smoke.ps1 -Scenario operator -NoDeploy`, then the hook audit result (381 + 62 targets) in its log.
3. Copy the deployed `WTTG2MP.dll` back to `src/WTTG2MP/bin/Release/` and run `tools/package.ps1 -NoBuild` and
   `tools/package-installer.ps1`; compare the DLL hash in both zips with the deployed one.

### Human checks (owner, single player, a few minutes)
- [ ] Wifi tab: the list shows every network; the toggle keeps only those in range; move the dongle to another spot and the in-range marks
  change; a WEP network's port range contains the open port the skyBREAK probe finds; a WPA network goes offline when you send as many
  injections at once as "knocks it offline" says (and not with one fewer); the password of a network you did not crack is nowhere.
- [ ] The trace numbers: connect to a network and compare the trace time and the percentage with the countdown above the list; on 1337 the
  first countdown is 70% of the listed time.
- [ ] Tenants tab: compare a few tenants with the lobby computer (name, age, notes); search "doll": only the doll maker's targets; put the
  marker on a listed target and on one that is not, and see what the game does.
- [ ] Threats tab: read it once for mistakes (every entry says what to do and what kills); Lucas's numbers match what you see.
- [ ] Lucas tab: Play, listen, answer; the door-knob rattle is the one Lucas makes when the locked door is picked (lock the door, wait for
  a visit and compare); nothing else in the game changes while it plays; the sound stops when you leave the tab or close the window.

## Assistant panel (2 Nov 2026, 0.14.0)

Our own in-game Assistant window on F6 (R114): keys with hashes and a copy button, sites visited with the key cue mark, wifi with the
police trace and cracked passwords, notes per run in our own file; its button opens the web tool the old F6 opened. Setup: mod
**0.14.0**; built from `23cf769` plus the version bump and the docs; `dist/WTTG2MP-0.14.0.zip` sha256
`94ecb80047f983e11d68f712a1a1dd257d1b32eb5d240cf66e3445de462be1ce`, installer `dist/WTTG2MP-0.14.0-installer.zip` sha256
`0f60a2e5655db051f37c75fa6ef2466437713232d25e895271577cbb99a217cf`, DLL sha256
`fa263eba3865545ee259858a43a2d2be89dbcc4da8ae8558fe41d82a7cb60a7f` (`tools/package.ps1 -Test` built, ran the tests and left the DLL
byte for byte equal to the deployed, smoke-tested one; `tools/package-installer.ps1` ran; both zips hold that DLL; no user name or
path in the zips). Unit tests: **784 passed, 0 failed** (37 new in `AssistantPanelTests`); `dotnet build`: 0 warnings. Hook audit
**381/381** in every run (5 new targets: the key cue icon, `OwnsKeyCue`, the game's cracked-network record, the network password,
`GetAllWifiNetworks`).

### Smoke runs (real game, no human)

One DLL for the series, deployed by the `assistant` run, the others with `-NoDeploy`; this PC, TCP loopback; every smoke passed on its
first try; after the series: game processes left: none.

| Smoke | Result | Time (host / guest) | Checks passed |
|---|---|---|---|
| `assistant` (new, one instance, single player) | **pass** | 58.4 s | 19 |
| `operator` (the F6 check changed) | **pass** | 122.3 s / 114.8 s | 71 |
| `intel` (keys on the console) | **pass** | 131.4 s / 123.7 s | 43 |
| `cheats` (the reveal-key cheat) | **pass** | 165.7 s / 158.0 s | 215 |

**Assistant** (a new New Game, no network): F6 opens the panel and the controls are locked; at the start no tab shows any of the
world's 8 key hashes or any of its 38 secured networks' passwords (all searched for in the visible text of the four tabs), the keys tab
says none yet, the notes start empty with their own file `assistant-notes-<run id>.txt` in the mod's data folder (run id: a 12-digit hash
of the keys). The browser on the wiki and on a key site (without the cue): 2 sites listed, 0 marked, "key sites visited 1/8", **keys
found 0**. With the key cue owned the key site's page lights the game's cue icon and exactly that site is marked KEY (the wiki is not).
Wifi: the network `TP-LINK_8907_5G` 2 of 3 bars, the trace countdown (16:14 of 16:17, 88 %), none cracked; after the game's cracker
call for one network its row shows `D59709 · password: <its password>` and no other network's password appears. The reveal-key cheat run
twice puts `KEY 1` and `KEY 2` with their hashes on the keys tab (the other six hashes are nowhere), "keys found 2/8", and the copy
button puts `1 - <hash>` and `2 - <hash>` on the clipboard. A note typed into the box is on disk about a second later in our own file
and the game's save file is unchanged (absent before and after); F6 closes the panel and gives the controls back.

**Operator**: the host's F6 opens the panel (controls locked, the web tool not asked), the panel's web button asks for the web tool
once, logs `https://fiercethundr.github.io/wttg2-assistant/` and opens no browser (smoke mode), the peer stays connected and the phase
Live, F6 closes it again.

Screenshots (BepInEx/wttg2mp, taken by the smoke): `smoke-assistant-keys-720.png`, `smoke-assistant-keys-1080.png`,
`smoke-assistant-sites-720.png`, `smoke-assistant-wifi-1080.png`, `smoke-assistant-notes-720.png`; the text is readable at 720p
(smallest text 12 px canvas units = 9.6 px at 720p, the console's floor) and 1080p.

### Human checks (owner, a few minutes, single player)
- [ ] F6 in a game: the window opens, the character stands still, F6 again closes it and you can move; during a threat the window closes by itself.
- [ ] Keys: open a key site and click the key: it appears on the keys tab with its number and hash; Copy, then paste somewhere: `1 - hash`.
- [ ] Buy the key cue in the shop, visit a key site: it is marked KEY on the sites tab; a site without a key is not.
- [ ] Wifi: crack a network with skyBREAK: the password is listed; the countdown matches the trace.
- [ ] Notes: type something, close the game, Continue the same run: the note is still there; a New Game starts with an empty box.
- [ ] "Open the web Assistant" opens the fan tool in the browser.

## Fixes A (2 Nov 2026, 0.13.3)

Keys on the console (R112: "keys found" only for keys the game really shows, "key sites visited" for the game's first-visit
count) and the director leftovers of `docs/reviews/m7.md` (R113: L-3 a pending threat refuses a second, L-4 the doll maker card
after the hacker's visit of his site, protocol **1.11**, L-5 documented, L-6 refunds at the cap, L-8 the trap note on the map and
the hold line in F8); the robot director records of 25 Oct (R111) from the stash. Setup: mod **0.13.3**; built from `4620d55` plus
the version bump; `dist/WTTG2MP-0.13.3.zip` sha256 `f65a997cf52b624f5886a09c7c54012a7f6c78f083878d0a8f54e9adb2d66c25`, installer `dist/WTTG2MP-0.13.3-installer.zip` sha256 `31e905f85eabf758b86a7d2d1227708b269645fbbee155e61a926fe04e012522`, DLL sha256
`a9b3e3461ae6dc2dd0ab9baf2948798884542c52be6cde02e7fd8fef0043f4ce` (`tools/package.ps1 -Test` built and ran the tests and rebuilt it byte for byte equal to the deployed DLL; `tools/package-installer.ps1` ran; both zips hold the smoke-tested DLL
byte for byte; no user name or path in the zips). Unit tests: **747 passed, 0 failed**; `dotnet build`: 0 warnings.

### Smoke runs (real game, no human)

One DLL for the series, deployed by the `director` run, the others with `-NoDeploy`; this PC, TCP loopback; a failed smoke was
run once more; after the series: game processes left: none. Hook audit 376/376 in every run.

| Smoke | Result | Time (host / guest) | Checks passed |
|---|---|---|---|
| `director` | **pass** | 153.9 s / 146.6 s | 71 |
| `intel` | **pass** | 130.6 s / 122.9 s | 43 |
| `operator` | **pass** | 121.4 s / 113.8 s | 69 |
| `guard` | **pass** | 279.9 s / 272.2 s | 70 |
| `cheats` | **pass** | 165.1 s / 157.5 s | 215 |
Every smoke passed on its first try (no rerun needed); 0 exceptions logged on both sides of every run.

**Intel** (the operator console's PC panel; the key lines): the host marks a tapped site as opened (as the browser does, without
the game's key event): the guest's panel reads `keys found 0/8 · key sites visited 1/8` and no "found a key" line is logged; the
key-found sound on a page without a key counts nothing; the key sound of a click on a tapped page (click-to-show) counts key 1:
`keys found 1/8 · key sites visited 1/8` and "The hacker found a key (1 of 8)" in the log; coins +25 as before.

**Cheats**: the reveal-key cheat (by the host, the operator's tab and F9) puts Key1.txt on the desktop and now also raises keys
found by exactly one (the gate in `RevealKey`; its own key sound is not counted twice); refused with cheats off, nothing changed.

**Director** (with the auto step of the stash: the run looks 400 s old, the robot plays only knock and blackout): 2 robot cards
fired (the blackout among them), 0 refused, `robot:` lines on both screens, the respite badge `RESPITE 0:20`, the key `A` stops it
at once. The over-budget doll maker check still reads "needs 8" (the budget gate comes before the new "site not visited" gate,
which is unit-tested). 71 checks.

**Operator** (incl. the F6 Assistant address only logged in a smoke run) and **Guard**: unchanged checks, all pass; the guard's
hacker feed now reads "keys found n/8 (key sites n/8)".

Not covered by a smoke: the trap note on the director's map and the hold line in the host's F8 (L-8; to look at in the human
run), the doll maker card after a real visit of his site (needs the site's address and the release window; unit-tested via
`DirectorWorld.DollMakerReleased`), the pending-threat refusal of a modified guest (L-3; unit-tested).

### Additions to the human checklist (0.13.3 on both PCs)

- [ ] Modes E/A/B: the hacker opens a key site and finds nothing yet: the console's "key sites visited" goes up, "keys found"
      does not; after the click that plays the key sound (or the Key file), "keys found" goes up and the log says "found a key".
- [ ] Mode B: the Doll maker card reads "site not visited" until the hacker opens his site; then it is playable and brings him sooner.
- [ ] Mode B: an armed trap shows as an amber "TRAP: ..." note on the hacker's map marker; the host's F8 shows "The game's own
      threats are held: the director sends them." during the night.


## M7 - review fixes (24 Oct 2026, still 0.13.0)

Fixes of `docs/reviews/m7.md` (decisions R109): M-1 (going offline ends the director's police trace), M-2 (the game's own
threats are held only while a director is there; a night nobody directed has no winner), L-9 (the selected deck row and the
event log), L-7 (the cue picture). Setup: mod **0.13.0**, protocol **1.9** unchanged; built from `a3cd06b`;
`dist/WTTG2MP-0.13.0.zip` sha256 `85d02e63ca50d252b657665b9cc58012fe774faadb6aa5107567b27fc1c86e4c`, installer
`dist/WTTG2MP-0.13.0-installer.zip` sha256 `458eb388bdcf0e1309997ec5496f29aebf9294b88e4e51b6c98aa191bcac9f41`, DLL sha256
`6a71263c3c93dcd1e9faa719b89db72581464ee070b7463a7c12c1f708b090e2` (`tools/package.ps1 -Test` rebuilt it byte for byte equal to
the deployed, smoke-tested DLL; `tools/package-installer.ps1` ran; both zips hold that DLL and no user name or path; the zips of
the section below are replaced). Unit tests: **696 passed, 0 failed** (+9: the offline trace, the hold per case, no winner
without a director, text on the accent face); `dotnet build`: 0 warnings, 0 errors.

### Smoke runs (real game, no human)

One DLL for the series, deployed by the `director` run, the others with `-NoDeploy`; this PC, TCP loopback; after the series:
game processes left: none. Hook audit 370/370 in every run.

| Smoke | Result | Time (host / guest) | Checks passed |
|---|---|---|---|
| `director` | **pass** | 147.2 s / 139.3 s | 63 (62 + `offline_ends_the_trace_as_survived`) |
| `operator` | **pass** | 126.7 s / 118.1 s | 68 |
| `guard` | **pass** | 282.9 s / 274.7 s | 70 |
| `cheats` | **pass** | 171.0 s / 162.6 s | 215 |

**Director**: as in the section below, plus: after the police trace card leaves 60 s, the hacker goes offline: the host reads
the trace stopped and no longer released, the director gets "the hacker survived Police trace" and the deck shows the cult in
the lethal respite ("respite 1:30"); back online the hacker attack still runs. `smoke-director-cue.png` now shows the cue toast
"You feel watched..." (taken 0.6 s after it is set); `smoke-director-deck-720.png` / `-1080.png`: the selected row (Knock,
"cooling 0:15") is a cyan face with dark text, the event log ends on whole lines above the footer. Summary numbers unchanged
(cards 10, traps 5/2/1/2, refusals 6, lethal 5/5, spent 46, refunded 9, timeline 12). 0 exceptions on both sides.

Not covered by a smoke: a mode B night that starts without a director (the host's smoke waits for its guest before New Game);
M-2 is unit-tested (`The_games_threats_are_held_only_while_a_director_is_there`, `A_night_nobody_directed_has_no_winner`) and
in the checklist below.

### Additions to the human checklist (mode B, below)

12. Friend: send the **Police trace** while the owner is online; owner: disconnect the wifi before it runs out. Friend: the
    deck no longer says "a threat is running" (the deadly cards show the respite instead) and the log says "the hacker survived
    Police trace".
13. Owner: start a mode B night **before the friend joins** (or after he left in the lobby): a toast "No director yet: the
    game's own threats run", and the game's threats behave as in single player. When the friend joins: "The director is
    here: the game's own threats are held". A night he never joins ends without a winner ("THE NIGHT IS OVER").


## M7 - Mode B "Director", and the game microphone (24 Oct 2026, 0.13.0)

Built without a human run. Setup: mod **0.13.0**, protocol **1.9**; `dist/WTTG2MP-0.13.0.zip` sha256 `cee89b92ed40ab0187c719219bfb0be8a247c5e46ba0583bd7a9a21f283131c6`, installer `dist/WTTG2MP-0.13.0-installer.zip` sha256 `f05f44d88dc220581dfc72c1133e1ffa092929d02ff61f81baa13e0b2e51c79a`, DLL sha256 `068736801ab2802ee664a47d477f75171f1b18149ec651a76448bf11e28ff115` (`tools/package.ps1 -Test` built and passed the tests, then the zip was repacked with `package.ps1 -NoBuild` from the tested, deployed DLL and `tools/package-installer.ps1` ran; both zips hold that DLL byte for byte; no user name or path in the zips). Unit tests: **687 passed, 0 failed**
(`DirectorTests`: budget, presets, regeneration held while paused / during a threat / without the director, costs and refunds,
cooldowns, once-per-run, grace, threats begun, Wake, `LucasFrom` per option, respites, combination rules, every card's gates,
the cue per option, traps (1 s hold, waiting through a gate and a respite, expiry half back, cancel, limits, armed in the grace,
the breather's), the trace release, survived and the closest call, the result per option, the death's cause, the timeline cap,
the board, the tracker, settings and their clamp, the `Welcome` tail (a 1.8 `Welcome` still reads), protocol 1.9 for mode B with
E and A unchanged, the lobby key, every message's round trip and bad values, both transports; `GameMicTests`: the mic rule and
the override around writes); `dotnet build -c Release`: 0 errors.

- **Game microphone** (owner answer from the 23 Oct play session, decisions "Owner answers (23 Oct 2026)"): off in every
  multiplayer mode, host switch "Game microphone (Lucas hears you)"; the `operator` and `director` smokes
  check `host_game_mic_off` / `guest_game_mic_off`: the option reads off in the session, the player's own value is kept and a
  write of the options file gets it.
- **Mode B** as planned with the owner's answers (decisions R106-R108).

### Smoke runs (real game, no human)

One DLL for the series (sha256 above), built from `d070fe9` and deployed by the `director` run; every other smoke ran with
`-NoDeploy`; this PC, TCP loopback; a failed smoke was run once more (`tools/smoke.ps1` closes every game process it starts,
also on failure; after the series: game processes left: none). Hook audit 370/370 (366 + the four microphone entries).

| Smoke | Result | Time (host / guest) | Checks passed |
|---|---|---|---|
| `director` | **pass** | 140.7 s / 132.9 s | 62 |
| `operator` | **pass** | 143.7 s / 133.6 s | 68 |
| `guard` | **pass** | 286.1 s / 277.9 s | 70; first try: a game process exited before writing its result (the startup flake), the rerun is the result |
| `cheats` | **pass** | 213.0 s / 204.9 s | 215 |
| `ui` | **pass** | 147.9 s / 139.6 s | 42 |
| `coop-death` | **pass** | 351.0 s / 342.2 s | 59 |
| `building` | **pass** | 185.9 s / 177.9 s | 39 |
| `anomaly` | **pass** | 315.8 s / 306.8 s | 72 |
| `threats` | **pass** | 380.9 s / 372.6 s | 47 |
| `mirror` | **pass** | 87.8 s / 79.2 s | 84 |
| `breather` | **pass** | 147.6 s / 139.3 s | 24 |
| `load` | **pass** | 10.3 s | 7 |
| `steam` | **pass** | 15.8 s | 18 |

**Director** (`tools/smoke.ps1 -Scenario director`; host `-mp-mode=director -mp-director-budget=fast -mp-nosave`): the guest's console
engages in the director role (Director.exe, the deck, no remote actions, no avatar sent, cheats off, the hold on); over budget
("needs 8 (3.5)"), the opening grace on a threat card (the deck's line and the host's refusal agree), the knock in the grace by
the key path (Q, Enter; the host's log line, replayed at the director's main door); the budget 11.00 -> 11.21 in 4 s and
unchanged for 4 s while the host is paused (badge HELD); screenshots of the deck at 720p and 1080p; threats not begun refuses the
cult, "Wake the building" by the click path (row, SEND) begins them; a blackout (the breaker cameras "no signal"), then the
20 s respite (0:19 left; no lethal respite at the run's start); the cult with the confirm step (two presses), the cue toast on the
host 3 s before (the toast is in `smoke-director-sent-host.png`; this run's `smoke-director-cue.png` was taken before it
appeared, review L-7, fixed in the run above), mutex CULT and the M4 banner on the director's console
(`smoke-director-sent-guest.png`, `smoke-director-sent-host.png`), survived; the lethal respite refuses Lucas with the time left,
then Lucas (mutex HITMAN); a Lucas trap "outside the apartment" stays quiet while the forced location is the main room and fires
once it is the hallway; a trap that expires (the smoke shortens the expiry) gives 1 of 3 points back; a cancelled cult trap by the
click path gives all 5 back; the game's refusal (simulated by the smoke on the host's card call) gives the point back; the police
trace leaves the console's trace at 60 s; the hacker attack runs; the breather loses the game's roll under the hold and wins it
once the director armed him (mutex BREATHER, the fired event); the hold stands the random blackout, the hitman's and the cult's
windows still for 10 s; a resume keeps the armed trap and the cooldowns; the Message card by the click path shows "DIRECTOR
Director: smoke says hi" on the host; with the resume window shortened to 1 s the director's loss lifts the hold for the rest of
the run; the forced "TIMES UP!" game over shows the summary on both screens (`smoke-director-summary.png`,
`smoke-director-host-summary.png`: THE DIRECTOR WINS, the numbers, the timeline). The summary's "points earned" leaves out the
smoke's top-ups (they bypass the earned counter). 0 exceptions on both sides; the guest's save untouched.

Not covered by the smoke (the human checklist covers them): the doll maker card, the virus firing, the false police alert, the
cue "Named"/"None" options and the other presets in the game (unit-tested), a real death by a director's card, Steam P2P in mode B
(the transport is mode-independent and unit-tested over P2P).

### Human test checklist (owner + friend over Steam, mode B)

Setup: both on 0.13.0 (the zip or the installer of this section). The owner hosts, the friend is the director.

1. Owner: F8, mode **Director (B)**, budget **Normal**, "Only the director sends threats" on (the defaults), "Game microphone"
   off. Host via Steam and invite the friend. Friend: accept the invite; F8 shows "you are the director" and the host's
   director settings read-only ("Normal budget: 3 to start, +1 per 30 s, at most 10; ...").
2. Owner: New Game. Friend: the console comes up as **Director.exe** with the THREAT DECK on the right (no lights, door,
   breaker or ping buttons), BUDGET at the top, the badge GRACE 2:00 counting down.
3. Friend, in the first two minutes: Knock (Q, Enter) and a Message; a Cult or Virus says "opening grace ...". Owner: hears
   the knock, sees the DIRECTOR banner; no other sign of the deck.
4. Friend: every card at least once over the night (Knock, Message, False police alert after the owner has the scanner,
   Virus, Blackout, Hacker attack, Police trace, Breather after the first delivery, Cult, Lucas once the game armed him,
   Doll maker, Wake the building before the first key if wanted). Each deadly card asks for a second click.
5. Friend: arm each kind of trap at least once (at the PC, away from the PC, outside the apartment, in the bathroom, in the
   main room, online, the breather's dead drop), cancel one (Backspace or CANCEL), let one expire (4 min, half back).
   **One Lucas trap "outside the apartment"**: owner, walk out of the apartment and see him come.
6. Owner: say for each threat whether it felt survivable with correct play, and whether "You feel watched..." 3 s before a
   deadly card was enough of a cue. Friend: say whether the budget felt too slow or too fast and whether each refusal line
   was clear ("needs 5 points (3.4)", "cooling 1:10", "respite 0:42", "the hacker is offline", ...).
7. Owner: pause once (Esc): the friend's badge reads HELD and the budget stops.
8. The end of the night (the ending, a death or TIMES UP): both screens show the summary with the winner, the points, the
   cards, the traps, the deadly threats survived, the closest call and the timeline. F8 keeps "Last night: ...".
9. A second night on another preset (Slow or Fast).
10. Optional: the friend leaves the session for more than 2 minutes mid-night: the owner gets "The director left: the
    game's own threats are back" and the game's own threats run again.
11. Every mode: talk on voice chat while hiding from Lucas: he must not hear it (the game's microphone check is off in a
    session; the host's F8 switch turns it back on).


## Mode A fixes 1 (23-24 Oct 2026, 0.12.1)

Written while the owner and the friend were playing on this PC; the smokes ran afterwards (24 Oct 2026, below). Setup: mod
**0.12.1**, protocol 1.8 (unchanged); `dist/WTTG2MP-0.12.1.zip` sha256
`017a17eab9d772c35377ebc822fd098b2b081d2f3e3b0052a7ac51eca34fde76`, installer `dist/WTTG2MP-0.12.1-installer.zip` sha256
`2fce752a7bff5e2fa07943ca7b51fe04a94835815f1ad3c324fc54622d4644a2`, DLL sha256
`ef1de7420e09e7616372d724e2418d5e29736fdac154f390cc09f69ae4279414` (both replace the zips of 23 Oct: `tools/package.ps1 -Test`
built and passed the tests, then the zip was repacked with `package.ps1 -NoBuild` from the tested, deployed DLL and
`tools/package-installer.ps1` ran; both zips hold that DLL byte for byte, and a scan of the zips and the DLL, ASCII and UTF-16,
finds no user name or path). Unit tests: **606 passed, 0 failed**; `dotnet build -c Release`: 0 warnings, 0 errors.

- Owner answers of 12 Oct 2026 (decisions R103): Lucas hunts the guard only in the room he searches (the hacker's); no name
  tags on security camera pictures (already so; the big view now hides them per render too).
- The delivery bug of the first mode A session (decisions R104): deliveries that waited for the busy drone (#6 police
  scanner, #7 motion sensor) never reached the guard. Cause and fixes in R104; the night is replayed in `DeliveryTests`.

### Smoke runs (real game, no human)

One DLL for the series (sha256 above), built from `af521b3` and deployed by the `operator` run; every other smoke ran with
`-NoDeploy`; this PC, TCP loopback. Hook audit **366/366** in every run (361 + the five new delivery hooks, review a1 I3).
Every smoke passed at the first try; every game process was closed afterwards (`tasklist`: none left). Before the series the
`guard` smoke also passed on the 23 Oct DLL (`f3f885a0...`, 70 checks, 278.8 s) and `coop-death` on a build with only the
new coop step (59 checks, 358.0 / 349.2 s).

| Smoke | Result | Time (host / guest) | Checks |
|---|---|---|---|
| `guard` | **pass** | 296.5 / 288.0 s | 70, with the new `RapidDeliveries` step (below) |
| `coop-death` | **pass** | 333.2 / 324.8 s | 59, with the new other-room step (below) |
| `operator` | **pass** | 125.6 / 117.5 s | 66, with the new per-render tag check (below) |
| `building` | **pass** | 192.3 / 185.2 s | 39 |
| `ui` | **pass** | 150.9 / 142.1 s | 42 |
| `anomaly` | **pass** | 300.0 / 292.6 s | 72 |
| `cheats` | **pass** | 165.5 / 156.9 s | 215 |
| `threats` | **pass** | 392.6 / 384.2 s | 47 |
| `mirror` | **pass** | 85.2 / 77.3 s | 84 |
| `breather` | **pass** | 138.2 / 127.5 s | 24 |
| `steam` | **pass** | 15.7 s | 18 |
| `load` | **pass** | 9.8 s | 7 |

**Guard, `RapidDeliveries` (R104).** Three ships in one go (#2-#4): each gets its own id and is in the guard's world at once,
all three `Queued` on both sides (the guard's drone was still coming back from #1), a click on the waiting #4 is refused
"Busy (still on the drone)". #2 lands in both worlds at the same spot (33.18, 6.95, 201.09), the guard picks it up while #3 and
#4 are still queued; the host holds the picked-up box back from the game's pool (held 0|1 -> 1|2). Two more ships while the
drone is busy (#5, #6): all four land for the guard (the drone lets go about 6.8 m up, the boxes fall onto the pile at y 0.1-0.5
in both worlds), worst distance to the host's box 0.66 m after 2 settles, the guard picks up all four (each accepted, gone in
both worlds), the shop shows none of the five shipped (`0/1` each: not shipped, one owned), and the held boxes are back in the
pool (held 0|6). The guard's world ran `ShipPackage #5`, `#6`, `SettlePackage #5`, `#6` and four `RemovePackage`s.

**Coop-death, the searched room (R103).** New step before the game's own search: the guard, carrying the sensor, goes into the
bathroom while the hacker hides in the main room. When the host's watch runs (`hunting=1`, the search the game started) the
guard is still alive 5 s later (grace 2 s + 3 s), at `BATH_ROOM`, and the guard's world knows the searched room (`MainRoom`).
The guard then walks back into the main room and the same search catches the guard there ("ASSASSINATED", down, respawn) as
before. The rest of the smoke as in M6 (cult death, the console with the hacker's face blurred and the tags hidden, the
peephole delay 10.0 s -> 20.0 s, the held doors, the ambush ending the run).

**Operator, tags and blur.** New check `no_name_tag_in_any_console_picture`: during the blur steps every camera render while the
console is engaged is looked at (`Camera.onPreRender`): 8086 renders, the hacker's tag inside the picture in 2788, shown in
**0**. The blur still works: a patch in 1293 of 1293 walking frames, the feed's face 36 colours against 441 unblurred, the close-up
feed 41 against 431, 4 blurred thumbnail renders in 4 s, IR big view and IR feed blurred. In the guard smoke the hacker keeps
his tag in the guard's own view (`hacker_has_his_name_tag`).

Smoke changes (no mod change was needed): `af521b3` (operator, the per-render tag check), `34b11e2` (coop-death, the other
room; `CoopGuest.HuntRoom` read-only getter for the smoke).

Still for the human run: the checks below; the smokes fake the hacker's hiding (state HIDING at the desk) and drive the drone
with the smoke's ships, so the real shop's ship timer and a real wardrobe hide are still unproven.

Human checks (owner + friend, 0.12.1 on both PCs, mode Guard (A)):
1. The hacker buys three or four items within a few seconds; the guard waits at the dead drop: every box flies in, one
   after the other, and each can be picked up; the shop's "SHIPPED!" goes away for each picked-up item.
2. The guard picks a box up while the drone is bringing the next one, and the hacker buys again right then: that box arrives too.
3. During Lucas' search with the hacker hiding in the main room, a guard in the bathroom (light on) survives; in the main
   room the guard must hide. The guard's warning names the room.
4. The guard-down console shows no name tags (faces blurred); in the world both players have their tags.


## M6 - review fixes (12 Oct 2026)

Setup: mod **0.12.0** (not bumped: no wire or config change), protocol 1.8; `dist/WTTG2MP-0.12.0.zip` sha256
`e253a243c6b6cc5e76467bc40e50785e5dead455d331286c5c5aece008b10eba`, installer `dist/WTTG2MP-0.12.0-installer.zip` sha256
`7117f8095139d9b0433841348da8847c69ca6081165ae2980684ef1d053b7a3d` (both replace the zips listed in the section below; packed
with `tools/package.ps1 -NoBuild` from the tested, deployed DLL, then `tools/package-installer.ps1`; both hold that DLL byte
for byte, and a byte scan of every file in them, ASCII and UTF-16, finds no user name or path). Fixes of `docs/reviews/m6.md`:
M1 (what the guard carries goes back when the guard is down), M2 (the bathroom door is held shut for a hacker in the
bathroom during a visit), L1 (an outcome for a sequence that is not running is dropped), L3 (the lock-pick delay needs a
running timer), and for M3 the hitman step of `coop-death` now runs through the game's own visit. Unit tests: **589 passed, 0
failed** (1 new: a sensor carried into a death is back after the respawn once the host sent it home; 4 new rows in the held
doors test). `dotnet build -c Release`: 0 warnings, 0 errors; each of the four fix commits builds and passes the tests on its own.

### Smoke runs (real game, no human)

One DLL for the series, SHA-256 `91fc1679e4ba70eade4a718abc05df74a6423e534e412c1c3883cc0bd42c3429`, built from `3ae7f82` and
deployed by the `coop-death` run; `guard` and `operator` ran with `-NoDeploy`; this PC, TCP loopback. Every game process was
closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `coop-death` | **pass** | 323.3 / 315.2 s | 11 + 46 checks, hook audit 361/361 (below) |
| `guard` | **pass** | 106.3 / 98.8 s | 9 + 48 checks; requests 15 sent, 13 applied, 2 refused (the locked door, `TooFar`); the host's pictures of the guard 30598 / 25075 / 25691 / 5048 changed pixels (near, far, walking, dark) |
| `operator` | **pass** | 118.1 / 109.9 s | 14 + 51 checks; a blur patch in 2449 of 2449 frames walking past the main room camera; feed face 36 colours blurred against 438; close-up feed 42 against 421; 4 blurred thumbnail renders in 4 s; IR big view and IR feed blurred |

**Coop-death, what changed.** The cult step and the run end by the option are as below (60.0 s down, 39.8 s to the lobby).
Step 2 is now **a real hitman visit**: the host gets a motion sensor the game's way (`ActivateShadowMarketProduct`, what a
box's pick-up does; it stands on its shelf spot in both worlds), the guard goes to the peephole with the game's own
`peepHoleController.DoTakeOver` (state `PEEPING`), and the host starts the visit from the game's own entry point, the
fail-safe spawn trigger (`HitmanSpawnTrigger.FailSafe` -> `HitManManager.SpawnHitman`, what the end of his proxy's walk
calls), with the main door locked. He walks to the door, his `lockPick` animation and the game's lock-pick timer start, and
the guard at the peephole holds him once: **10.0 s left -> 20.0 s** (`smoke-coop-peephole.png`). The guard leaves the
peephole, the host "hides" (the smoke host stays at the desk with `PlayerState` HIDING and the wardrobe's hide spot lent to
the hide controller, as the threats smoke does), the guard takes the sensor (placement mode, the host shows it in the guard's
hand). When the timer ends, the game's `mainRoomAttackAction` takes the hiding branch, `Patrol` -> `EnterMainRoom`, and the
game's own `mainRoomHunt` starts the host's watch (**1 search started by the game**, none by the smoke); 2 s later the guard,
standing in the main room with the sensor, is caught and shot ("ASSASSINATED"). On the host at that moment: "the sensor the
guard carried is back on its shelf spot (the guard is down)". The search ends through the game's `ReachedPatrolExitPoint`
and `HitManManager.DeSpawn` (the postfixes end the watch). After 60.0 s down and 39.7 s to the lobby the host shows the
sensor `Home` and the respawned guard's world shows it at its shelf spot; the guard takes it again and puts it back
(both accepted). Step 3: the main door is refused `HeldShut`, and with the hacker's place set to the bathroom
(`hackerloc:BATH_ROOM`, a smoke-only override in `CoopHost`: the game rewrites `PlayerLocation` from its location volumes
every frame) **the bathroom door is refused `HeldShut`** too; the floor 1 door springs the ambush and the option ends the run.
Host: 3 deaths, 2 held doors, 0 `ClearGameData` calls, 0 exceptions. Guest: 3 game overs taken, 0 blocked, the save untouched.

Found by the smoke while building the step (fixed in the smoke, not the mod): `HitManManager.spawn` alone does nothing (no
spawn data: the trigger passes it), and a sensor object of the guard's world is destroyed by the respawn's reload (a
destroyed Unity object compares equal to null, so the after-respawn checks were silently skipped in one run).

Observed, not checked: in the peephole picture the corridor is empty although Lucas picks the lock in the host's world;
whether the guard should see him there is a question for the human run (checklist item 5).

Checklist additions for the human run (section below): in item 6, also the hacker in the bathroom (not hiding) while Lucas
is in the apartment: the guard's click on the bathroom door reads "something holds it shut from the other side"; and
once, the guard carries a motion sensor (or the doll maker's marker) into a death: after the respawn it is back on its
shelf spot (the marker at the main door) and either player can take it.

**Still not run in the game** (review M3): the breather for the guard (the seed trick, the lifted methods, bracing,
survived and killed), police with the guard inside and outside, the doll maker, time's up and the ending with the guard, the
dark cult spawn, a hitman visit for a hacker who really hides in the wardrobe (here the host fakes the state), and the
mode E regression smokes `threats`, `mirror` and `cheats` on this DLL (review L4). M6 is not done until the human checklist
below has been played.


## M6 - Mode A co-op threat rules (12 Oct 2026)

Setup: mod **0.12.0**, protocol **1.8** (a mode A guest needs 1.8; mode E and Ghost test keep 1.4/1.5 and 1, so a 0.11.0
friend still plays those); `dist/WTTG2MP-0.12.0.zip` sha256 `02e7db59730dd3ec9fc494f1885f3c1474b3133ff2fb4cad24f2569c4ca9a2b1`,
installer `dist/WTTG2MP-0.12.0-installer.zip` sha256 `1eebc4564d49c0a5862c47c9f1330ce3e3d6c4a8f6aa52f76e3825300957d0e1`
(packed with `tools/package.ps1 -NoBuild` from the tested, deployed DLL, then `tools/package-installer.ps1`; both zips hold
that DLL byte for byte; a byte scan of it, ASCII and UTF-16, finds no user name or drive path). Decisions "M6 defaults
(owner may change)" and R97-R102. `dotnet build -c Release`: 0 warnings, 0 errors. Unit tests: **588 passed, 0 failed**
(44 new in `CoopTests.cs`: the whole rules table, 11 situations x 7 places x 8 stances = 616 outcomes, against a second
statement of the plan's rows; a down guard is never hurt or targeted; the switches; every game location's place; the
stance from the avatar state; the hitman's ambush doors per place and the hacker's held doors; the cult's weights (also
over 20 000 rolls); the run-end texts; the settings' clamping and wire format; the hitman's search watch (grace, hiding,
looking out counted like the game's peeks, the light, one kill per search) and the once-per-visit limits; the guard-down
state machine (60 s, reload, lobby, survived, a sequence that never ends, no second death while down, a world ending
mid-sequence, a respawn without a world, reset, the countdown text); every co-op message's round trip, cut texts and
refused bad values, the 1.8 handshake, both transports).

### Smoke runs (real game, no human)

One DLL for the series, SHA-256 `b5e0327781779d87e25a452db9907b61db4738408b0c811371e5fe67174bb6eb`, built from `d4b2033` with
the version bump of the next commit (`Directory.Build.props` 0.12.0) and deployed by the `coop-death` run; `guard` and
`operator` ran with `-NoDeploy`; this PC, TCP loopback. Every game process was closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `coop-death` (new) | **pass** | 285.6 / 277.3 s | 11 + 38 checks, hook audit **361/361** (below) |
| `guard` | **pass** | 107.1 / 99.1 s | 9 + 48 checks; requests 13 applied, 2 refused (the locked door, `TooFar`); the host's door open 4 s with the guard 0.97 m away; the host's pictures of the guard 31245 / 24523 / 26939 / 4994 changed pixels (near, far, walking, dark) |
| `operator` | **pass** | 117.8 / 110.2 s | 14 + 51 checks; a blur patch in 2403 of 2403 frames walking past the main room camera; feed face 36 colours blurred against 435; close-up feed 42 against 422; 5 blurred thumbnails in 4 s; IR big view and IR feed blurred |

**Coop-death in detail** (`smoke-coop-death-host.json`, `smoke-coop-death-guest.json`): both started with `-mp-mode=guard`, the
host with `-mp-nosave`, the night's threats held off. The guard stands up after the intro and the host's settings arrive (guard
down 60 s, the defaults). (1) **Cult**: the host lists the game's normal spawns (20: two per corridor end, two in the main room,
the lobby and the dead drop, one in the stairwell and on the balcony, none in the bathroom), sets the mutex as
`attemptSpawn` does and invokes main room spawn 0 (distance 3 m); the co-op prefix sends it to the guard and skips the host's
own spawn. In the guard's world the figure stands at (1.80, 39.25, 3.96); the guard walks at it from 5.5 m, the distance
stages the close jump (its save wipe blocked by the guest's save guard), the female's spot behind the guard is "in the mesh"
for 10 rolls and is freed by the fallback (R99), the hammer jump plays (`smoke-coop-cult-jump.png`) and its "KILLED" is taken:
guard down. The console comes on with "GUARD DOWN (KILLED) - BACK IN 1:00"; the host's run goes on (phase live, 0 game overs,
the guard's model hidden, the cult released: mutex idle, no lock-out); on CAM 02 the hacker's face is blurred (322 patches in
2 s), name tags hidden, the jump's double vision and lens blur off (`smoke-coop-console.png`; the host's picture meanwhile
`smoke-coop-host-while-down.png`). After **60.0 s** the world reloads; **39.6 s** later the guard stands in the lobby at the
game's own lobby spot (`smoke-coop-lobby.png`) and the host shows the guard again. (2) **Hitman search**: the guard stands in
the main room, the host starts the search watch (mutex HITMAN, the `mainRoomHunt` postfix); after the 2 s grace the guard is
caught, the hitman's jump plays in front of the guard (`smoke-coop-hitman-jump.png`) and ends in the game's own shot
("ASSASSINATED", the 8 s fallback was not needed); 60.0 s down, 39.6 s to the lobby, back on the host. (3) **Visit**: the host
turns "guard death ends the run" on (`endsrun:on`, not written to the config) and starts a visit; the guard's click on the main
door is refused `HeldShut` (the notice "something holds it shut from the other side"), the floor 1 stairwell door opens and
springs `HitmanFloor1Jump` in the guard's world (`smoke-coop-ambush-jump.png`); the death ends the run: the host's game over
"THE GUARD WAS KILLED" (`smoke-coop-host-runend.png`), the guard's console banner "THE GUARD'S DEATH ENDED THE RUN"
(`smoke-coop-runend.png`), both back on the title, the guard alive again with no respawn pending. Host: 3 deaths, 3
sequences, 1 run end by a guard death, **0 `ClearGameData` calls** on the host (`-mp-nosave` counts every call), 0 calls taken
or skipped on the host, 0 exceptions. Guest: 3 game overs taken, 0 blocked, no sequence error, the save file untouched (none
on this PC: absent -> absent; the jumps' four `ClearGameData` calls were blocked), 0 exceptions.

Found and fixed by the smoke (before the final series): `System.IO.InvalidDataException` does not exist in the game's Mono
(every co-op message failed to decode, the transport handler threw; Core now uses `IOException`); the cult female's spawn
behind the guard never cleared (R99); the guard-down console picture carried the cult's double vision.

Not run here: a real hitman visit, the breather, the lock-pick delay at the peephole, police, the doll maker and the night's
end with the guard present (they need a long night or a human; checklist below). The Steam P2P transport is unchanged; the
co-op messages pass its unit tests. Not rerun: the other regression smokes. (Corrected after the review, L4: M6 did
change code that mode E and mirror guests run, `GuestSchedulers.SkipPrefix`, the game-over and ending prefixes, the actor
apply loop, `MpSession`'s pose condition and `OperatorHost`'s threat events, each guarded to do nothing outside mode A;
`operator` passes, `threats`, `mirror` and `cheats` were not rerun.)

### Human test checklist (owner + friend, mod 0.12.0 on both PCs, mode Guard (A))

Every row of the plan's table, the ones the smoke did not reach first. Cheats (lobby switch "Cheats for both players") help
to bring a threat on: F9 > Hitman, Cult, Breather, Police trace 60 s.

1. Lobby: the host sees the switch "Host: a guard death ends the run" (off). A 0.11.0 friend is refused with "needs
   protocol 1.8".
2. **Hitman visit, guard hidden** (the hacker hides in the wardrobe, the guard in the shower, light off): Lucas comes in,
   searches, leaves; neither dies. The guard gets the notice "Lucas is searching the apartment - hide...".
3. **Hitman visit, guard exposed**: the guard stays standing in the main room when he comes in: about 2 s after his search
   starts he appears in front of the guard and shoots; the guard is down (the console, faces blurred, "BACK IN 1:00"), the
   hacker's run goes on (he keeps searching), the hacker gets the toast "... is down (killed by Lucas)". After 60 s the guard's
   game reloads and the guard stands in the lobby; the hacker sees the guard again.
4. **Hitman visit, guard looking out**: the guard hides but looks out of the hiding spot again and again (or turns the
   flashlight on): caught after the game's 5 looks (at once with the light).
5. **Peephole**: the hacker locks the main door; when Lucas picks the lock the guard looks through the peephole: the hacker
   gets "... holds the door: Lucas needs longer for the lock" once; the lock pick takes about 20 s instead of 10.
6. **Ambush**: the hacker goes out (e.g. to the stairwell) so Lucas waits outside; the guard on another floor opens that
   floor's stairwell door: Lucas is behind it (the guard's game shows the game's hallway jump). The door the hacker's own
   jump waits behind, and the main door while Lucas comes to it, read "something holds it shut from the other side".
7. **Cult**: over several figures, some come for the guard (the hacker gets "The cult came for ..."); the guard who looks
   at the figure and away again survives ("You got away"); one who walks up to it is killed by the hammer from behind.
   The hacker does not see the guard's figure (known limitation, R99).
8. **Breather**: the guard fetches a box at the dead drop (after the first delivery, the night's threats begun; the cheat's
   armed breather makes it certain): the breathing starts, bracing the door works as in the game, leaving through the door
   when he walks away is survived; letting go of the door too early kills the guard (down, respawn).
9. **Police**: let the trace finish with the guard inside the apartment: both see the end, the guard's screen "ARRESTED";
   again with the guard in the lobby: "THE HACKER WAS ARRESTED".
10. **Doll maker, blackout, end of the night**: the doll maker's kill ends both runs (the guard's screen "THE HACKER: YOU
    DISAPPOINTED THE DOLL MAKER"); in a blackout either player flips the breaker; at the night's end the guard's game plays
    the ending too.
11. **Option on**: the host switches "a guard death ends the run" on before New Game; a guard death ends the run for both
    ("THE GUARD WAS KILLED"); the host's Continue afterwards loads the last autosave (no save was deleted).
12. During guard down the console's remote action buttons do nothing, the hacker's face is blurred on every camera, and
    the guard can still drop and resume the connection (the countdown goes on).


## Mode A - review fixes (12 Oct 2026)

Setup: mod **0.11.0** (not bumped: no wire or config change; the host refuses more bad sensor placements), protocol 1.7;
`dist/WTTG2MP-0.11.0.zip` sha256 `2b52da8f81110354a81a97bc2cf6fbc9d84098203b4ce62ed00233d67afd322e`, installer
`dist/WTTG2MP-0.11.0-installer.zip` sha256 `9545926d923f574477d19c4a667c6481d4ed8e8d93d321d04515f71dbaab811c` (both replace
the zips listed in the section below; packed with `tools/package.ps1 -NoBuild` from the tested, deployed DLL, then
`tools/package-installer.ps1`; the friend's readme gained the L4 line). Fixes of `docs/reviews/m5.md`: M1 (a placed sensor's
position, rotation, location and the guard's pose are checked), the L1 and L4 statements in R90 and R92. Unit tests: **544
passed, 0 failed** (2 new: a NaN, infinite or out-of-range spot is `Failed`, an unknown location `UnknownTarget`, no fresh
pose `Busy`; a NaN spot survives the wire and is answered, not dropped). `dotnet build -c Release`: 0 warnings, 0 errors.

### Smoke runs (real game, no human)

One DLL for both runs, SHA-256 `f21857807fa7d3209a53e335ebcb18408c0df1ae58f75c99aa9f166f26edf356`, built from `07661d1` and
deployed by the `guard` run (`operator` then ran with `-NoDeploy`), TCP loopback; both zips hold the same DLL byte for byte, and a byte
scan of it (ASCII and UTF-16) finds no user name or drive path. Every game process was closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `guard` | **pass** | 108.5 / 99.6 s | 9 + 48 checks; hook audit 299/299; requests 15 sent, 13 ok, 2 refused (the locked door, `TooFar` at 6.0 m); the sensor placed 0 m from the guard's spot (so the new checks pass a real placement: finite spot, a known location, a fresh guard pose); the host's door open 4 s with the guard 0.97 m away, closed after; pictures of the guard: 30413 changed pixels at 2.0 m, 24788 at 4.4 m, 26328 walking at 3.1 m, 5066 in the dark at 3.0 m |
| `operator` | **pass** | 118.8 / 110.0 s | 14 + 51 checks; blur: a patch in 2582 of 2582 frames walking past the main room camera (nearest 4.4 m); normal big view 1 patch (18x20); main room feed's face 36 colours blurred against 447 without; close-up 2.0 m (39x46 on the big view; the feed's 60x70 rect 42 against 432); 4 blurred thumbnail renders in 4 s; IR big view and IR feed blurred |

Pictures regenerated and looked at (`BepInEx/wttg2mp/`): `smoke-guard-near/far/walking/dark/guest-view.png` (the guard in
navy and light blue with dark brown hair, the hacker in burgundy; the white dot at the centre of each is the game's own
crosshair, not part of the model) and `smoke-operator-blur-walk/normal/feed/closeup/closeup-feed/thumbnails/ir/ir-feed.png`
(the mosaic on the head; the close-up feed shows it cleanly over the face only).

The human checklist of the section below stands unchanged; item 8 can also see "busy, try again in a moment (the host does
not see you yet)" if the guard places a sensor in the first moment after a reconnect.


## Mode A "Hacker + Guard" (12 Oct 2026)

Setup: mod **0.11.0**, protocol **1.7** (a mode A guest needs 1.7; mode E and Ghost test keep their minimums);
`dist/WTTG2MP-0.11.0.zip` sha256 `6041ec192dee12134a9f13dec9139c6eeb655da448eba48ed57933515a0ef3e7`, installer `dist/WTTG2MP-0.11.0-installer.zip` sha256 `d30b4f697b174d4dda44f7a15ad522b429aba4ef376a1f3b6587056d4b2120b2`
(`tools/package.ps1 -Test` ran the tests; the Release build is not byte-identical from run to run, so the zips were then
packed with `-NoBuild` from the tested, deployed DLL; `tools/package-installer.ps1`). Decisions R90-R96. Unit tests: **542 passed, 0 failed** (36 new in
`GuardTests.cs`: every guard request rule (doors open/locked/busy/unknown, locking, the breaker only in a blackout, lights
without a cooldown, a box once and only after the drop, sensors one at a time and within reach, the marker where it lies
and at an open unit, the night's end, each mode keeps its own actions), the appended request fields and an operator request
byte-identical to 1.6, the guard world round trip, its tolerance and its bad values, the sender, the handshake and the Steam
lobby for mode A, the planner (deliveries flown in or put down, boxes gone with the guard's sound, sensors spawned, placed,
hidden, the guard's take/place/return finished only by a host state, the marker's steps), the hacker feed (baseline,
visits, coins, keys, wifi, a hack, the scanner's warning, deliveries, the line limit), and the CCTV blur rect of a moving
avatar (walking across the picture, ducking, turned four ways)).

### Smoke runs (real game, no human)

One DLL for the whole series, SHA-256 `c04a8eee7dd9482ee64a31950e73730edaaa4e8197e2d1d892421fa1554520f5`, built from
`657e40f` and deployed once, every scenario with `-NoDeploy` on this PC over TCP loopback (steam: Steam running); the zip
holds the same DLL byte for byte. Every game process was closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `guard` (new) | **pass** | 108.3 / 99.4 s | 9 + 48 checks (below); hook audit **299/299** |
| `operator` | **pass** | 120.1 / 111.5 s | 14 + 51 checks (10 new, the blur rerun with the hacker as the model): the operator sees the model in the Hacker look and no name tag; walking away from the main room camera and back **a patch in 2622 of 2622 frames** with his face in the big view (nearest 4.5 m); the normal big view 1 patch; the main room feed's face rect 36 colours blurred against 442 without; close-up 2.0 m in front of the hallway camera (rect 39x46 on the big view; the feed's 60x70 rect 42 colours against 414); blurred thumbnails; infrared big view and IR feed blurred; every remote action as before |
| `pmfeeds` | **pass** | 105.8 / 97.3 s | 6 + 27 checks |
| `pmodel` | **pass** | 63.2 s | 11 checks |
| `ui` | **pass** | 139.5 / 131.0 s | 11 + 31 checks; the console's cost **0.49 ms per frame** (pairs 0.43, 0.51, 0.47, 0.51; budget 1.67 ms) |
| `building` | **pass** | 176.5 / 168.0 s | 10 + 29 checks; FPS default 183.7, 0.6.0 mode 171.3, none 192.9, all live 23.6 |
| `anomaly` | **pass** | 295.4 / 286.4 s | 11 + 61 checks |
| `mirror` | **pass** | 79.2 / 70.8 s | 84 checks (Ghost test: the guest's own clicks stay local there, R15) |
| `cheats` | **pass** | 158.8 / 150.5 s | 215 checks |
| `threats` | **pass** | 378.8 / 369.8 s | 47 checks |
| `breather` | **pass** | 129.4 / 121.2 s | 24 checks |
| `intel` | **pass** | 126.3 / 117.8 s | 42 checks |
| `steam` | **pass** | 15.4 s | 18 checks (the lobby check; mode A's lobby data and protocol check are unit-tested) |
| `load` | **pass** | 9.8 s | 7 checks, hook audit 299/299 |
| `soak -Mode guard` (10 min) | **pass** | 649.2 / 640.0 s | both started with `-mp-mode=guard`, the host's threats activated: the guest's world matched the host's at each of the 10 minutes (0 s late), the guest stayed connected, 0 calls skipped on the host, 0 exceptions. No blackout or enemy happened to fire in the 10 minutes (the night's first threats come later), so this covers the mirror and the guard world over time, not the threats; the 30-minute check is checklist item 12 |

Every scenario passed on its first run. Not rerun: `pair` (its host result is missing since 0.9.4, see below), `save`,
`newgame`, `cameras`, `survey`, `props`, `camaudit`, `pmsurvey` (no code they use changed). Both transports: the protocol
change is message content only; TCP ran every two-instance smoke, the Steam P2P transport is unchanged (its unit tests pass;
a real P2P session needs two Steam accounts, checklist item 1).

**Guard smoke in detail** (`smoke-guard-host.json`, `smoke-guard-guest.json`): host 9 checks, guest 48 (both pass). Every interaction went through the game's own click
handler and was taken by the mode A patches (door 2, lock 2, light 2, breaker 1, PC 2, box 1, sensor 5, marker 2; 0 on the
host): the main door opened by request (answer after 12 ms, the guard's world open after 304 ms with the door's animation,
RTT 7 ms); with the guard standing beside it 1.0 m from the door (outside its push sphere; close distance 1.4 m) the host's
door stayed open 4 s and closed once the guard walked 4.4 m away; locked by request, a click on the locked door refused
with `Locked` (notice and the locked sound), unlocked; a light switched and back; after the host's forced blackout the
guard's breaker click brought the power back in both worlds; the PC's switch and power button blocked (the guard still
ROAMING, the host's PC unchanged); the host's drone delivered a motion sensor box (about 18 s; the guard's drone flew the
same delivery and its box landed at the drop spot), the guard picked it up and the host's inventory and owned sensors went
from 0 to 1, the box gone in both worlds; the new sensor stood on the same shelf spot in both worlds, the guard took it
(the host hid it, the guard in placement mode), a placement 6 m away was refused `TooFar`, the next one placed it 0 cm from
the guard's spot on the host, taken again and put back on the shelf; the doll maker's marker (spawned at the main door by
the smoke) showed in the guard's world, was picked up (host: carried by the guard) and placed at unit 101 (host: placed,
`activeUnitNumber` 101; the guard's world shows it at that door); the feed showed the address and "+25 DOS coins" and the
delivery lines, and the panel drew them. The host's pictures of the guard: 31195 changed pixels at 2.0 m, 24173 at 4.4 m,
26944 walking at 3.1 m, 5013 in the dark at 3.0 m (each in view, the model in the guard's look). A dropped connection resumed
with a full guard world and no step error; the guest's save untouched.

**Pictures** (`BepInEx/wttg2mp/`, looked at): `smoke-guard-near.png` (the guard 2 m from the hacker's eyes: navy jacket,
light blue shirt, dark brown short hair, the name tag), `-far.png` (4.4 m, the far end of the main room's clear floor),
`-walking.png` (mid-walk towards the host), `-dark.png` (the apartment's lights off, lit by the host's torch),
`-guest-view.png` (the guard's own view: the hacker in burgundy with his name tag, the hacker feed at the top right);
`smoke-operator-blur-walk.png` (the big view as the hacker turns nearest to the main room camera), `-normal.png` (the big
view, the mosaic on his head), `-feed.png` (that camera's feed at 1024x576), `-closeup.png` and `-closeup-feed.png` (2 m in
front of a camera), `-thumbnails.png` (another camera on the big screen, the hacker in the main room thumbnail), `-ir.png`
and `-ir-feed.png` (the dark main room in infrared). The unblurred comparison capture `smoke-operator-noblur-local.png`
stays on this PC (it shows the game's own model face).

### Human test checklist (owner + friend, mod 0.11.0 on both PCs)

1. Host: F8 on the title, mode **Guard (A)**, Host via Steam, invite. Friend: accept; the friend's panel reads "Mode: Hacker
   + Guard (you are the guard, feed: F7)". An older friend (0.10.0) is refused with "needs protocol 1.7".
2. Host: New Game; the guard's game follows. After the intro the guard right-clicks to get up from the desk.
3. Looks: the hacker sees the guard in a navy jacket, light blue shirt and short dark brown hair; the guard sees the hacker
   in burgundy and charcoal; both have name tags; walking, running, ducking and looking around read naturally, without
   jitter.
4. Doors: the guard opens the main, bathroom and balcony doors (both screens show them opening a moment later); standing in
   the doorway keeps the door open, walking a few steps away closes it; the guard locks and unlocks the main door; at the
   locked door the guard hears the locked sound and gets a notice. Standing in the main door's swing, the guard is pushed
   aside as the hacker would be.
5. Lights: the guard switches a room's lights; both see it.
6. Breaker: during a blackout (or the operator-less "cut the power" via cheats) the guard flips the breaker; the power comes
   back for both.
7. PC: the guard clicks the monitor and the PC's power button: a notice, nothing happens.
8. Delivery: the hacker buys a motion sensor; the guard sees and hears the drone at the drop spot, picks up the box; the
   hacker gets the sensor (on its shelf spot in both worlds). The guard picks it up, places it on a wall (too far: "out of
   reach"), the hacker's PC sensor menu lists it, and it trips on the hacker's PC when something passes. The guard picks it
   up again and puts it back on the shelf.
9. Feed (guard, F7 hides/shows): the hacker opens sites (address lines), earns and spends coins, finds a key, changes wifi,
   gets a police trace (countdown, 60/30/10 s lines), gets hacked (an alert).
10. Doll maker: after his visit the guard picks up the marker at the main door and places it at a tenant's door; the
    hacker's game continues the doll maker's quest (his next visit comes as in single player). Note: the hacker hears the
    marker's pick-up and put-down sounds wherever the guard is (R92).
11. Threats come for the hacker as in single player and never hurt the guard (the guard's own dangers are M6).
12. 30 minutes together: doors, locks, lights and power the same on both screens at the end; boxes, sensors and the marker
    where both expect them; the guard drops the network for 20 s (unplug or disable Wi-Fi): it reconnects and nothing jumps.
13. Mode E quick check: switch both to Operator (E); the console works as before, the hacker's face is blurred on the
    cameras (big view, thumbnails, infrared).
14. Fallback: one PC with `[PlayerModel] Enabled = false` in `wttg2mp.cfg` shows the other player as the light-blue ghost.


## Player model - review fixes (12 Oct 2026)

Setup: mod **0.10.0** (not bumped: no wire or config change; the guard's default hair colour changed), protocol 1.6;
`dist/WTTG2MP-0.10.0.zip` sha256 `ba95fdf4b590d69f7a3bea9f67bc5147ae150d41b20df3c90eb733ebb67c2cac`, installer
`dist/WTTG2MP-0.10.0-installer.zip` sha256 `0cf6637873017e810ce81335d9b9f2eb51e6352f4b4fcfae8bb748ec2848b842`
(`tools/package.ps1 -Test`, `tools/package-installer.ps1`; both replace the zips listed in the section below). Fixes of
`docs/reviews/pmodel.md` (M1, M2, L1, L2, L4, L5, L7, L8 in part), decisions R89. Unit tests: **506 passed, 0 failed** (new:
the guard's brightest hair pixel stays dark brown).

### Smoke runs (real game, no human)

One DLL for the whole series, SHA-256 `93f21e7c63568709dcee09b3083b51176724b34d4db7f9e90f94cabaad875d49`, built from
`c699578` and deployed once, every scenario with `-NoDeploy` on this PC over TCP loopback; both zips hold the same DLL byte
for byte. Every game process was closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `pmodel` | **pass** | 63.0 s | 12 checks (2 new): `blur_hidden_only_by_opaque_walls`: patches behind an opaque wall 0, a glass pane 1, an invisible blocker 1, a bare collider 1; `game_enums_match_the_pose_mapping`; `models_are_inert` now an allow list; hook audit 257/257; models 198 / 109 ms (recolour 105 ms) |
| `pmfeeds` | **pass** | 106.2 / 97.7 s | 6 + 27 checks (1 new): `face_blurred_behind_see_through_colliders`: the scan over all 24 cameras (each with its LOD areas on) stood the hacker 3.8 m from the dead drop room camera behind the door's window (`NonStatic/Door/Base`, a queue-3000 material): a patch on the big view and on the feed (the old test would have skipped it). Walk: a patch in 2367 of 2367 frames; close-up 34 colours against 366. Blur CPU **0.067 ms per picture** (was 0.057: the rays now collect every hit and classify it); faces skipped as hidden 131 per run (was 527) |
| `operator` | **pass** | 92.7 / 84.1 s | 14 + 41 checks |
| `building` | **pass** | 176.5 / 168.1 s | 10 + 29 checks; FPS default 187.4, 0.6.0 mode 168.8, none 192.6, all live 23.4 |
| `ui` | **pass** | 139.9 / 131.2 s | 11 + 31 checks; the console's cost **0.41 ms per frame** (pairs 0.46, 0.39, 0.10, 0.42 ms; budget 1.67 ms; 0.32 in the run below, within the pairs' spread) |
| `anomaly` | **pass** on the 2nd run | 293.2 / 284.1 s | 11 + 61 checks. The first run failed one check: `type_light-flicker` saw 0 changed pixels (noise 0), so the capture landed on a frame where the flickering lamp looked as before. A timing flake, unrelated to the model or the blur: the rerun on the same DLL passed all 72 (25 of 25 types rendered) |

Frame cost of the model (review L4): `building`'s "none" rate went from 203.8 fps (0.9.4) to 188.3 (0.10.0) and is 192.6
now; "default" 197.1, then 187.5, now 187.4. So the model costs about 0.3 ms per frame when it is in view. The body's
animator is off now and the name tag no longer calls `Camera.main` every frame; the walker graph still evaluates when the
model is idle.

The camera survey of the scan (`see_through.*` facts): the first ray hit is an opaque mesh almost everywhere. A collider
without its own mesh comes first on 22 of 336 rays in the main room, 33 at the desk, 13-27 on the stairwell cameras and 38
on the balcony; the dead drop room has 5 rays on see-through material (the door's window). A face behind such a collider
gets a patch even where a wall seems to stand.

Screenshots regenerated (`BepInEx/wttg2mp/smoke-pmodel-*.png`, looked at): `-poses.png` (the guard's hair dark brown, median
pixel `#402514`; hands relaxed at the bind pose in every pose, no clap), `-behind-glass.png` and `-behind-glass-feed.png`
(the mosaic in the dead drop door's window), and the others as in the section below.

Not rerun after the fixes: `steam`, `load`, `pair` (host result missing since 0.9.4, see below), `cheats`, `mirror`,
`threats`, `breather`.

Checklist change: item 2 below now says that a face behind glass or a door's window is blurred too, and that a mosaic may
show on a wall where only a collider stands; item 7's hair is darker.


## Player model - the hacker as a game model, the CCTV face blur (12 Oct 2026)

Setup: mod **0.10.0**, protocol 1.6 (unchanged); `dist/WTTG2MP-0.10.0.zip` sha256 `fdaa34974ca8836723bf461718e6c98612a3c82a67637adba452f6daa2312809`, installer
`dist/WTTG2MP-0.10.0-installer.zip` sha256 `a2a8f5c1ea74f696ee5acb368f7d65f209ad82c38e4088696460266f3ed23b6a` (`tools/package.ps1 -Test`, `tools/package-installer.ps1`).
Decisions R84-R88. Unit tests: **505 passed, 0 failed** (52 new in `PlayerModelTests.cs`: quaternion math, the retarget
formula with bones of other local axes, two-bone IK, the pose mapping for every player state, gait, facing, backing up,
teleports, seated yaw and neck limits, ducking, leaning, pitch limits; the blur rect from a pinhole camera: centred,
margin, distance, minimum size, clamping at the edges, off the picture, behind the camera, a head at the lens, a turned
head, the big view's lens shift, the mosaic grid; the looks against Lucas and each other, the guard's dark brown hair, the
config overrides; the recolour regions and shading).

### Smoke runs (real game, no human)

One DLL for the whole final series, SHA-256 `8ce806c6fd7e7993ba274e1899339234dcd6ea66e6f4cedcb8b5517397bce563`, built from
`2556f1e` and deployed once, every scenario with `-NoDeploy` on this PC over TCP loopback (steam: Steam running); the zip
holds the same DLL byte for byte. Every game process was closed afterwards (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `pmodel` (new) | **pass** | 62.9 s | 10 checks; both models built (guard 191 ms, hacker 108 ms, of which the texture recolour 104 ms), inert, every pose renders and maps (idle, walk, run, duck 0.97+, desk, typing, brace), blur on 256x144 (rect 20x21, 7x7 blocks, 28 colours, nothing outside changed) and 1920x1080 (383x419, 20 colours), no patch through a wall, IR chain on the model |
| `pmfeeds` (new) | **pass** | 102.2 / 93.5 s | 6 + 26 checks; the hacker is the model (Hacker look, rigs Hitman+Breather), inert; seated at the desk and typing at the PC, both blurred on the big view; walk 13.2 m to 5.6 m from the main room camera and back with the walk clip (weight 1.00): **a patch in 2363 of 2363 frames** with the face in the picture, 2350 over the face's centre; blurred thumbnails; close-up 2 m in front of the hallway camera: the feed's face rect 34 colours blurred against 361 without; turned 45/90/-60/150 degrees and ducked (crouch 1.00), a patch every time; the main room in IR, blurred on the big view and the IR feed. Blur CPU: **0.057 ms per picture** (481.8 ms for 8516 pictures, 0.059 ms per patch drawn) |
| `operator` | **pass** | 91.5 / 82.6 s | 14 + 41 checks |
| `building` | **pass** | 172.8 / 164.1 s | 10 + 29 checks; FPS default 187.5, 0.6.0 mode 172.9, none 188.3, all live 22.9 (the hacker's model in view at the desk) |
| `ui` | **pass** | 138.2 / 129.4 s | 11 + 31 checks; the console's cost **0.32 ms per frame** (pairs 0.41, 0.32, 0.33, -0.22 ms; budget 1.67 ms; shown 187.3 vs hidden 195.3 fps) |
| `anomaly` | **pass** | 294.7 / 284.9 s | 11 + 61 checks (normal difficulty); a first suite run found the per-frame exception below |
| `steam` | **pass** | 15.4 s | 18 checks |
| `load` | **pass** | 10.3 s | 7 checks |
| `pair` | host **no result**, guest pass | - / 45.1 s | the guest shows the host as the model (`avatar_kind = model`, inert, renders). The host process ends without a result right after the guest leaves; **the same on the untouched 0.9.4 build** (built from `9262e27` in a worktree and run once) and with `[PlayerModel] Enabled = false`, so it is older than this chunk and not caused by the model (pair was not in 0.9.4's final run either). Not investigated here. |

Screenshots (`BepInEx/wttg2mp/`, looked at): `smoke-pmodel-poses.png` (both looks, twelve poses: idle, walk x2, run,
backwards, duck, lean, head turn, desk, typing, brace, peephole), `smoke-pmodel-blur-256.png` / `-1920.png` (with
`-before`), `smoke-pmodel-desk.png` and `-desk-feed.png` (seated at the desk, the mosaic on his head), `-typing.png`,
`-walk-far.png` (13 m) and `-walk-near.png` (4.4 m, the nearest clear floor in front of the main room camera: an armchair
and a table stand under it), `-thumbnails.png` and `-thumb-main.png` (the main room as a blurred thumbnail),
`-closeup.png` (2 m in front of the hallway camera), `-closeup-feed.png` against `-closeup-noblur.png` (the same capture
with the blur off, only on this PC), `-turned.png`, `-ducked.png`, `-ir.png`, `-ir-feed.png`, `-ir-thumbnails.png`,
`-irstage-*.png` (the IR chain's stages), `-irstudio-*.png`.

Found and fixed on the way (each seen in a smoke picture): the body copy was left inactive (only the name tags rendered);
the breather's run swung an arm forward like a knife charge (the arms now keep the walk); one eyeball floated beside the
head, then both were 100x too large after a first fix (Adam's eye bones are bound away from the sockets and his eye meshes
in another unit; R85); the 1.28 m name tag covered a third of a camera picture at 2 m (tags are now off on CCTV pictures,
R86); the floor probe stood the hacker on a sofa (now only the apartment's floor counts); and in the first regression run
the anomaly guest froze after leaving its world: the avatar, destroyed with the scene, still looked alive through the new
interface (C#'s null test, not Unity's), so `GhostManager.Update` threw every frame (3.8 million log lines); now Unity's own
test is used.

### Human test checklist (owner + friend)

Mode E (the friend hosts and plays the hacker, the owner is the Operator; both on 0.10.0):

1. The hacker shows on the cameras as a man in a **burgundy jacket and a charcoal shirt** (not the light-blue ghost); he
   does not look like Lucas Holmes (bald, black suit). No name tag on any camera picture.
2. **Face blur**: his face is a coarse mosaic on the big view and on every thumbnail where he is in view, also in
   infrared (lights off); the mosaic follows the head when he walks past a camera, sits down,
   gets up, ducks (crouch key), leans (head tilt keys), turns away and back, and when he is far (a few blocks) or near.
   Nothing blurred when he is behind a solid wall or a closed door; behind glass or a door's window his face is blurred
   too (a rare mosaic on a wall where the game has an invisible blocker is expected).
3. **Animation**: standing still he idles; walking he walks at his speed (no sliding), running he runs; walking backwards
   looks like walking backwards; he turns to face where he walks, his head follows where he looks (up/down too).
4. At the desk he **sits** in the chair, at the PC his hands go to the keyboard; at the peephole he leans to the door;
   holding the door against the breather he pushes it; in a hiding spot he disappears.
5. Dead drop, alley, lobby, stairwell cameras: he is there with the blur, his feet on the floor.
6. The console stays smooth (no frame drop you notice when he is in view); the map, the HACKER panel, remote actions,
   anomalies (if on) work as before.

Ghost test (either hosts; both on 0.10.0):

7. The host sees the guest as the **guard** (navy jacket, light blue shirt, short dark brown hair, `#2E1C10`) with a name tag; the
   guest sees the host in the hacker's colours with a name tag; no blur (nobody looks through a camera).
8. Change a colour in `wttg2mp.cfg` `[PlayerModel]` (e.g. `GuardSuit = #2F5D3A`), start a new session: the new colour shows.
   `Enabled = false`: the old light-blue ghost shows. `FaceBlur = false` (Operator): no mosaic.
9. A 0.9.4 Operator joining a 0.10.0 host still works (the hacker is the ghost there, without a blur).


## Camera fixes, the stuck doll maker, the cheats smoke (11 Oct 2026)

Setup: mod **0.9.4**, protocol 1.6; `dist/WTTG2MP-0.9.4.zip` sha256 `da9ad81ab342eadc440811e3fc7f626b3b0496fbc0d0b3c0f8565025c19d2360`,
installer `dist/WTTG2MP-0.9.4-installer.zip` sha256 `d2e0cd05b896a8a3e5df8b5a8b540f0423024a0a4269ab292bca805facf3f8f8`
(`tools/package.ps1 -Test`, `tools/package-installer.ps1`). Decisions R79-R83. Unit tests: **453 passed, 0 failed**
(camera fit verdict and grid, camera file migration, watchdog, doll maker banner, the console's frame cost).

### Final run (after the review fixes, both fixer passes)

One DLL for the whole series, SHA-256 `d20f5c4a4d2b17e502120f15fa3ff03b624dcb56673c46463b9781868b02e64f`, built from
`a606605` and deployed once, every scenario with `-NoDeploy` on this PC over TCP loopback (steam: Steam running). The zip's
DLL is built from the next commit (review notes only; same sources, the embedded revision differs). Every scenario passed
on its first attempt; every game process was closed (`tasklist`: none left).

| Smoke | Result | Time (host / guest) | Notes |
|---|---|---|---|
| `building` | **pass** | 172.0 / 163.5 s | 10 + 29 checks; 24 cameras fit (`every_camera_inside_its_space`: clear of walls, no wall seen from behind, none just outside a culled area; the outdoor-only rule of `c45e78d`), `camera_check_catches_the_old_spots`: balcony (0.16 m outside `DistanceLODS/Outside`), maintenance room (inside geometry), street (11.3 % of the view through one-sided walls); `smoke-camfix-{balcony,maintenance-room,street}-{before,after}.png` regenerated and looked at (balcony: the dark slab before, the fire escape after; the maintenance room from inside; the alley camera instead of the street); FPS default 197.1, 0.6.0 mode 180.3, none 203.8, all live 23.4 |
| `operator` | **pass** | 92.7 / 84.3 s | 14 + 41 checks |
| `ui` | **pass** | 140.0 / 131.5 s | 11 + 31 checks; the console's cost **0.27 ms per frame** (median of pairs 0.20, 0.27, 0.43, 0.27 ms; budget 1.67 ms; 6.0 % at 204.6 vs 217.6 fps), see R83 |
| `anomaly` | **pass** | 295.0 / 286.1 s | 11 + 61 checks (with `-mp-anomaly-difficulty=normal`) |
| `cheats` | **pass** | 158.8 / 150.2 s | 105 + 110 checks: every cheat from the hacker's F9 entry and the Operator's tab with its effect in the host's game and both logs; the hitman's proxy on its path and stopped again (no late hitman), the console's trace at about 60 s, every gate, cheats off and on |
| `threats` | **pass** | 383.5 / 374.9 s | 10 + 37 checks; the doll maker's visit with the hacker away holds nothing (power cut allowed); the forced 0.9.3 stuck state refuses the cut, then **the watchdog releases it** (`releases 1`, last probe "nothing"): banner gone, mutex idle, lock-out off, the cut accepted, save lock off, the visit unhooked from the PC and re-armed on the retry |
| `mirror` | **pass** | 79.3 / 70.8 s | 32 + 52 checks |
| `breather` | **pass** | 128.3 / 120.1 s | 9 + 15 checks: a braced visit shows no death and runs no door mechanic on the guest; the door kill shows the kill banner and the camera cut |
| `steam` | **pass** | 15.5 s | 18 checks; the lobby check now in the host's mode, as a joining guest does |
| `load` | **pass** | 9.8 s | 7 checks |

Fixed between the first run and this one: the watchdog's probe (the parked hitman's renderer backed every hold, so nothing
was ever released; R81), the anomaly preset pinned per run, the cheats smoke's hitman end (his invisible proxy brought him
in about 30 s later and he killed the host) and its trace reset (it ran before the console was read), the breather's door
mechanic on the guest, the steam lobby check's mode, the ui FPS check (R83). While iterating, one of the two game
processes twice died during the splash right after the plugin loaded (no exception, no crash record; the smoke reports "a
game process exited before writing its result"); the same scenario started again passed.

### First run (before the review fixes)

| Smoke | Result | Notes |
|---|---|---|
| `camaudit` (new) | ran (fails by design on 0.9.3 spots) | 25 cameras of 0.9.3: maintenance room inside its ceiling (89 % back faces), street behind one-sided walls (11 %); balcony fits the geometry but stood 0.2 m outside the game's `Outside` LOD box; renders in `BepInEx/wttg2mp/camaudit/` |
| `building` | **PASS** | 24 cameras; `every_camera_inside_its_space`, `camera_check_catches_the_old_spots` (maintenance room, street); every camera at 1080p (`smoke-building-cam-NN.png`), breaker cameras lights off (`-lights-off.png`); `smoke-camfix-{balcony,maintenance-room,street}-{before,after}.png` |
| `threats` | **FAIL** (3 checks of the new safety-net step) | the doll maker's visit with the hacker in the hallway holds nothing: banner clear, mutex idle, lock-out off, retry armed, "Cut the power" accepted (pass). The forced 0.9.3 stuck state (mutex, lock-out, save lock, visit hooked on the PC) was cleared by another threat's despawn in the smoke world before the watchdog's turn in three runs (a cult figure, then an unidentified one), so the watchdog's release is **not proven in the game** (unit-tested only). Every other threats check passed. |
| `cheats` (new, review M-1) | **FAIL, 78 checks** | first run of the scenario: e.g. the hitman cheat shows no actor within 3 s, anomaly spawn/clear by the Operator change nothing and leave no host log line, NullReferenceException in the host's command handler for the hitman and doll maker posts, the cult refusal text differs. Not yet sorted into smoke bugs and cheat bugs. |
| `operator` | **PASS** | |
| `ui` | **PASS** | |
| `anomaly` | **FAIL, 3 checks** | `meter_warning_at_50_percent` (stage Calm at 53 %), `limit_after_the_threats_sends_a_real_threat`, `limit_hitman_rung_and_the_despawn_postfix`; not investigated (the street's anomaly targets were removed in this chunk; the props smoke passes with the new table) |
| `mirror` | **PASS** | |
| `steam` | **FAIL, 1 check** | `lobby_data_passes_guest_check`: "the host runs mode Operator, you chose GhostTest" (the mode left in the shared config by the operator smokes); not investigated |
| `props` | **PASS** | the curated table with the moved cameras and without the street targets |

Open then (all closed in the final run above): the cheats scenario's 78 failures, the three anomaly limit/meter checks, the steam lobby-mode check, and an in-game
proof of the threat watchdog (a smoke world without other threats running).


## Cheats (11 Oct 2026)

Setup: mod **0.9.3**, protocol **1.6**; `dist/WTTG2MP-0.9.3.zip` sha256 `6ad3dc1d5438ce67f9faca7b62449bb8c0588feac6496fc8a7da93e35881866f` (rebuilt after the review fixes L-1, L-2, L-3, L-6; same version), installer `dist/WTTG2MP-0.9.3-installer.zip`. Built while the owner was playing on this PC, so **no smoke run and no game
start** for this chunk: build and unit tests only (`tools/package.ps1 -Test`), then the human checklist below with the
zip. Decisions R70-R77.

### Unit tests

`dotnet test`: **445 passed, 0 failed** (26 new: 22 in `CheatTests.cs`, 2 in `SessionTests.cs`, 2 in `AnomalyTests.cs`): the cheat switch in `Welcome` (round trip, a 1.5 host means
off, a 1.5 reader stops before it) and from a real host session to the guest, the lobby key (on, off, missing = off, the
old overload), every cheat message's round trip, cut details and a bad state version; the cheat table (one entry per id
with label, help, a cooldown and a sane amount range; threat cheats need an idle mutex; the free items); the log lines
("Cheat: +500 DOS coins by the Operator", thousands, minutes and hours, details); the refusal text for every reason; the
history (last 30, long lines cut); the validator (order: known, on, live, paused, night over; amounts per cheat; the
shared cooldown per cheat; the gates for mutex, lock-out, power on/off, being hacked, threats begun, anomalies on; "no
threats" only switches to the other state); the guest tracker (answers, late answers, expiry, ids skip 0); the anomaly
run's "spawn now" (no timing, one per object, null when nothing fits).

### Smoke runs

Not run in this chunk (the owner was playing). To add later: a `cheats` scenario (host + guest, TCP loopback) that uses
every cheat once from each side and checks the result in the host's world, the guest's mirror and both logs, and "no
threats" holding the timers for a minute.

### Human test checklist (owner + friend, mod 0.9.3 on both PCs)

**Switches**
- [ ] Owner, title screen, F8: the switch "Cheats for both players" is off. Switch it on, host via Steam, the friend
      joins: the friend's F8 shows "The host's cheats: ON".
- [ ] Owner starts a game: in F8 the switch is greyed out ("locked while your game runs").
- [ ] Single player (no session): F8 shows "Cheats in single player"; with it off, F9 in a game shows a window saying
      how to turn cheats on; with it on, F9 works (as below).
- [ ] F11 (not F9) now opens the mirror debug overlay.

**Hacker (F9)**
- [ ] F9 opens "Cheats.exe" at the top right; the mouse moves freely and the player does not turn; F9 again or the
      window's X closes it and the controls come back. With F8 open at the same time, closing one keeps the other usable.
- [ ] Send the hitman from the window: the window closes by itself when he comes (also when a hack starts or a threat
      ends), and the controls are the game's.
- [ ] Coins: type 500, **Add**: the coin counter rolls up by 500, a toast "Cheat: +500 DOS coins by the hacker", the
      window's log shows it, the friend's console log too. **Remove** 100000: the coins go to 0, not below. +100 and +1000.
- [ ] Hitman (Lucas): he comes (the operator sees the banner "Something is in the hallway"). Hide as usual. Pressing it
      again while he is there: refused "not while a threat is running".
- [ ] Cult (Noir) at the desk: a figure appears in the apartment; in a room without a cult spawn it is refused with the
      room's name.
- [ ] Police trace (online, after the threats began): the operator's PC tab shows ~60 s; the scanner (if owned) warns
      at 30 s; go offline before 0 to escape. Before the threats began: refused.
- [ ] Police scanner warning with the scanner placed: it beeps; without one: refused.
- [ ] Blackout: the power goes off (the operator's breaker cameras show "no signal"); **Breaker on**: power back with
      the breaker sound.
- [ ] Doll maker (only before his quest): he comes to the door once you sit at the PC; the second time (also while his
      marker phase runs): refused. Blackout before the night's threats began: refused.
- [ ] Breather (after the first delivery was picked up, threats begun): go to the dead drop: he is there.
- [ ] Hacker attack at the PC, online: the hack starts (or "the VPN blocked it"); offline: refused. Virus: the virus is
      on the PC; VWIPE removes it.
- [ ] +10 min / +1 hour: the wall clock and the operator's VHS clock jump; a timed site opens when its window starts;
      near 4 AM the clock stops at 3:59 ("stopped before 4 AM"), never "TIMES UP".
- [ ] Free delivery: motion sensor: the drone brings a box; picking it up gives the sensor. Pressing it again while the
      box is on its way: refused "one is already on its way". Police scanner, VPN, wifi dongles likewise (a dongle level 3
      before level 2: refused with what it needs).
- [ ] Reveal the next key: a "Key1.txt" (then Key2, ...) appears on the PC's desktop with the key text.
- [ ] No threats ON: no new hitman, cult, blackout, hack or trace progress for several minutes (the operator's trace
      countdown stands still; the doll maker's marker timer too); a cheat threat still comes. OFF: the timers run on from
      where they stood (no burst of threats at once); the cult still comes later in the run.
- [ ] Free delivery with the shadow market page open: the item's button turns to "shipped" at once.

**Operator (console)**
- [ ] The left panel has three tabs MAP / PC / CHEATS; F9 opens CHEATS, M goes back to the map. Readable at 720p.
- [ ] Each button sends a request: "…" while waiting, then the green answer or the red reason (e.g. "Hitman (Lucas): not
      while a threat is running"). The hacker gets a toast "Cheat: ... by the Operator" for each.
- [ ] Coins: the coins shown match the PC tab; +1000 from the operator arrives on the hacker's counter.
- [ ] Operator + anomalies on: the "Anomalies" group shows; **Spawn an anomaly** puts one on a camera (find it!);
      **Clear all anomalies** empties the board and the integrity bar goes back to full.
- [ ] Owner turns cheats off on the title before the next game: the operator's CHEATS tab disappears (the console
      rebuilds with two tabs) and F9 does nothing.

**Safety**
- [ ] The friend's own single-player save is unchanged after the session (Continue as before).
- [ ] After a run with cheats, the owner's own save behaves as the game would (coins and items as cheated, nothing else).

Result: ____ (date, who, pass/fail per line, notes)


## Operator + anomalies - observation-duty variant of mode E (11 Oct 2026)

Setup: mod **0.9.0**, protocol **1.5**, two instances on this PC over Direct IP (TCP loopback, 127.0.0.1); the anomaly
host with `-mp-mode=operator -mp-anomalies=on -mp-nosave`, its scheduler replaced by forced spawns. The final series
(`anomaly`, `load`, `operator`, `building`, `ui`) used one DLL, SHA-256
`c0c99ce7a4c04836ccb80252743aef345760bee3d41b84d111978539ac8993ad` (deployed copy and build output equal), built from the
working tree after `cc4d67b` plus the meter-label fix; the first run deployed it, the rest ran with `-NoDeploy`.
`dotnet build -c Release`: 0 warnings, 0 errors.

### Unit tests

`dotnet test`: **415 passed, 0 failed** (365 before plus 50 new in `AnomalyTests.cs`; the layout test now also checks
the report card and meter rectangles at eight screen sizes): the default table (unique keys, known areas and cameras,
never the main door, never the apartment's or corridor 8's lamps, spots in their areas, every type on two areas or
more); the settings codec, the `Welcome` block and an old 1.4 `Welcome`, the 1.5 refusal for the variant and 1.4
acceptance for Classic, the lobby keys and the guest's lobby check; presets; the night fraction; the scheduler
(console-on and grace, interval and jitter, spacing, one per object, two per area, one camera fault, the 10-minute
block, no spawn during a threat and 60 s after, 4 AM and LOCKED, no spawn without signal, colour only where lit, figures
never beside a threat or the hacker, doors only when closed, Calm's sizes and no big Strange, the 25 % type share, same
seed = same night); the run (a failed or missing ack voids, an opened door voids, a correct report clears and scores, a
camera that sees it counts from another area, wrong = a 30 s lock without extension, a report for a cleared anomaly is
wrong, busy / not live / invalid / disabled, camera faults by camera and figures by area, switch 1 off confirms with no
lock and a 0.5 weight for 60 s and fades after 3 min, an escalation clears as missed and keeps stats and lock, the end
counts the rest as missed, the snapshot restores anomalies, lock and meter); danger (1 to 2 over 120 s, hidden and
reported weigh 0, threats stop the clock, stages with hysteresis, six new anomalies reach Normal's limit); escalation
(ladder per preset, lethal only after the threats, gates, retry and hold, the 8-minute cooldown); score (points, speed
bonus, grade, floor 0) and coins (switch 2 only, correct reports, live, clamped); the guest board (card flow, one report
in flight, lock text, integrity); every message's round trip and limits; both transports (`Over_the_tcp_session_stack`,
`Over_steam_p2p`).

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `props` (one instance) | **pass** | 47.2 s | 890 renderers, an exact ID-colour render per default camera, 61 building lamps (31 measurable), 66 spots; the curated table resolves, every prop and door is seen by a listed camera (>= 100 px), 4 areas with >= 8 props; **spike**: a hide in `onPreCull`/`onPostRender` on the main camera (deferred + PPv2) changes 5768 px and the renderer is enabled again right after the render |
| `anomaly` (host + guest) | **pass** | 265.6 / 257.6 s | 70 checks. **25 type cases** (every type, every variant of Camera fault, Strange and Light, Moved shifted and turned, each type on two areas): the feed's before/after captures differ; the host's own picture of the camera matches the guest's "before" in the anomaly's pixels (98-100 %); the host's world digest (power, switches, doors, mutex, coins, actors) is unchanged by every spawn; every touched object is back after the renders (**0 mismatches over 8000+ render applies/restores**); a correct report clears it and the picture equals "before" again. The report card's **click path** (EventSystem raycast + click on REPORT, a type, SEND REPORT) and **key path** (R, Q, Enter); the reference view (Tab); a wrong report locks for **30.0 s**, a report during the lock is refused with the rest and does not extend it, after the lock a report goes through; a **resume** restores the anomalies, the lock and the meter; **coins on** pay 10 DOS on the host, **off** pay nothing; **switch 1 off** confirms, keeps the anomaly on the feed, no lock, the false alarm weighs on the meter; meter **Warning** at 50 %, **High** with the tone; **the limit before the threats sends a blackout** and the cameras reset; **a second limit within 8 min holds**; after `ManuallyActivateThreats` **the limit sends the cult** (mutex CULT, the banner on the guest), ended with the threats smoke's helper; FPS with six anomalies on the camera **133.3 vs 132.2 fps** without; at a forced game over the **score card on both screens with equal numbers** (found, missed = the reset anomalies, false reports, 2 escalations); 48 acks, 0 failures; the figure is the baked cult male; 0 exceptions on both; save `absent -> absent`; hook audit 191/191 |
| `load` | **pass** | 10.4 s | plugin 0.9.0, hook audit 191/191, the lobby on the title |
| `operator` | **pass** | 91.8 / 84.7 s | Classic mode E unchanged: every remote action and refusal, feeds, blackout, sensor, threat events, resume |
| `building` | **pass** | 152.0 / 144.2 s | every camera with the map, map clicks, paging, IR, the blackout rule, markers; FPS: default feed mode 118.0, 0.6.0 mode 120.6, none 132.1, all 25 live 19.6 |
| `ui` | **pass** | 124.9 / 117.5 s | every screen at 720p and 1080p in Classic, the click path; the console UI costs 3.5 % (129.7 vs 134.3 fps) |

Screenshots (`BepInEx/wttg2mp/`, looked at): `smoke-anomaly-<case>-before.png` / `-after.png` (the feed, 256x144) for all
25 cases and `-before-screen.png` / `-after-screen.png` (the console) for missing, moved, moved-turn, extra, changed, door,
light-dead, light-red, figure, strange-upside-down, strange-floating, strange-on-its-side, strange-big, fault-static,
fault-frozen and fault-wrong-room; `-host.png` (the hacker's picture of the same camera) for every case;
`smoke-anomaly-console.png`, `-report.png` (the card open, 720p), `-report-1080.png`, `-report-result.png`,
`-reference.png`, `-locked.png` (the LOCKED ring), `-warning.png`, `-high.png`, `-limit-blackout.png`, `-holding.png`,
`-limit-threat.png`, `-score.png` and `-score-host.png`; the survey's ID renders in `props/`. All game processes started
by the runs were closed by the scripts (`tasklist`: none left).

### Re-run after the review fixes (11 Oct 2026)

Fixes for review `docs/reviews/anomalies.md` (M-1 pause clock, M-2 the whole camera frame on the big view, M-3 the hitman
rung in the game, the look items; decisions R66-R68). One DLL for the whole series, SHA-256
`6df923f662366548218ed1247cf8eaef5136ff17d8f3ece973f9e82e8d379376`, built from the working tree before the fix commits
(the `anomaly` run deployed it, the others ran with `-NoDeploy`); the friend zip is rebuilt from the committed tree
afterwards (same sources, only the embedded revision differs). `dotnet build -c Release`: 0 warnings, 0 errors.
`dotnet test`: **419 passed, 0 failed** (+4: the run clock, a paused run that neither ages nor times out nor unlocks, the
guest's held lock, the picture frustum; the layout test also checks the picture rectangle at eight screen sizes).

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `anomaly` (host + guest) | **pass** | 295.0 / 286.4 s | 72 checks. All 25 type cases as before, and every non-fault case now also **on the console's own screenshots**: inside the picture, in the anomaly's region (its feed pixels mapped onto the picture), 41-100 % of the region's steady 4x4 blocks change (floor 12.5 %; blocks that flicker between two "before" shots are left out). **Pause**: 6 s in the host's pause, the run clock and the anomaly's age stand still (198.943 s / 1.016 s before and after), the card opens but the report stays on the guest, after the pause both run on. **Hitman rung**: `Escalation.Fire(Hitman)`, the game's fire window sets the mutex HITMAN (guest banner "Something is in the hallway"), the game's `DeSpawn` ends the visit, the postfix disarms him (`HitmanDisarms` 1, fire window off, not activated by the game). 12200 applies / restores, 0 mismatches; lock 30.0 s; coins 10 -> 20; the score card on both screens equal (48 spawned, 32 found, 8 missed, 3 false, 3 escalations, 3702 / 6000, grade B); 49 acks, 0 failures; FPS with six anomalies 154.4 vs 153.9 without (the console turns the main camera's post-processing off); 0 exceptions; save `absent -> absent` |
| `operator` | **pass** | 91.0 / 83.4 s | Classic mode E with the new picture: every remote action and refusal, feeds, blackout, sensor, threat events, resume |
| `building` | **pass** | 151.7 / 144.2 s | every camera with the map, map clicks, paging, IR, the blackout rule, markers; FPS: default 141.4, 0.6.0 mode 126.6, none 150.2, all 25 live 19.9 |
| `ui` | **pass** | 123.8 / 116.4 s | every screen at 720p and 1080p; the console UI costs 5.6 % (147.5 vs 156.3 fps) |

Not re-run: `threats`, `mirror`, `steam` (the reviewer ran them green on the reviewed build; the fixes do not touch the
mirror, the threat actors or the lobby). Screenshots looked at (`BepInEx/wttg2mp/`, regenerated): the type cases'
`-before-screen.png` / `-after-screen.png` (now for the second-area cases too; the whole frame inside the picture, the
dark plate around it), `smoke-anomaly-paused.png` (PAUSED, "Host paused the game"), `-reference.png` (512x288, sharp),
`-report.png`, `-report-1080.png` (the key hints fit the panel), `-limit-blackout.png` (the reset line on its plate, the
static only on the picture), `smoke-ui-threat-720.png` (Classic: the glitch and the banner in the picture). All game
processes started by the runs were closed by the scripts (`tasklist`: none left).

### Human test checklist (owner + friend)

- [ ] Host: F8 on the title, mode Operator, Variant "Operator + anomalies", preset Normal, all three switches on (coins 10).
- [ ] The friend joins by Steam invite and sees "Operator + anomalies, Normal, ..." in their F8 panel.
- [ ] 30 minutes: the friend reports at least one of each type they find (missing, moved, extra, changed, door, light,
      camera fault, figure, strange); each correct report shows ANOMALY CLEARED and +10 DOS arrive on the hacker's PC.
- [ ] One deliberately wrong report: NOTHING UNUSUAL THERE, the REPORT button shows LOCKED with a ring for 30 s.
- [ ] The owner walks to the spots of a few anomalies the friend sees: nothing is different in the hacker's world.
- [ ] Let the danger reach the limit once: a real threat comes (cult, blackout or hitman), the console shows CAMERAS
      RESET; survive it (or not).
- [ ] At the end of the run both screens show the score card; the lobby keeps "Last run: ...".
- [ ] Say whether an anomaly felt unfair (too small, too dark, ambiguous type), whether the pace left time for guarding,
      and whether the street's newspaper stands ever show an Extra copy (decisions R65).
- [ ] 10 minutes on Hard (no reference view, the hitman first at the limit).
- [ ] The owner opens the pause menu for a minute: the friend's REPORT buttons read PAUSED, the meter does not move, no
      threat comes; after the pause everything goes on (decisions R66).
- [ ] The friend says whether the big view (the whole camera frame with a dark border, decisions R67) is big enough to
      spot small anomalies at their screen size.

## UI overhaul - every mod screen on uGUI (11 Oct 2026)

Setup: mod **0.8.0** (protocol 1.4 unchanged), two instances on this PC over Direct IP (TCP loopback, 127.0.0.1), both
with `-mp-mode=operator` where the scenario needs it. Every run in the table used one DLL, SHA-256
`616ba4a51c98da64c81cf6cecc2e756f8b2d7f7a9f677c7eb90776c3efa3506d` (deployed copy and build output equal), built from
commit `36f583d`, every run with `-NoDeploy` after one deploy. `dotnet build -c Release`: 0 warnings, 0 errors.

### Unit tests

`dotnet test`: **359 passed, 0 failed** (296 before plus 63 new in `UiTests.cs`): raster shapes (clear corners and a solid
middle, symmetry, the nine-slice border keeps the corner, outlines, anti-aliased edges, cut-outs, polygon winding),
procedural textures (glow falloff, scanlines, deterministic balanced grain, vignette, viewfinder corner), the 31 icons
(each drawn, inside its box, distinct from the others, scale-independent), the palette (hex parsing, WCAG contrast,
every text colour at 4.5:1 or better on the glass over a white, grey and black scene, the overlay text with its shadow
over a white picture, a colour and letter per marker kind, map areas by lane), the console layout at 1280x720,
1920x1080, 3840x2160, 1920x1200, 2560x1080, 1024x768, 1366x768 and 960x540 (the reference fits, regions inside and not
overlapping, thumbnails 16:9, the map fits the left panel, the banner inside the view), easing and envelopes, blinking,
the hash, the glitch model (a pulse decays to nothing, a weak pulse does not cut a strong one short, weak recurring
bursts while a threat runs and none after, bands follow the intensity and are stable within a tick), toasts (slide,
fade, expiry, at most four) and the VHS clock (the game's PM/AM hour index, seconds from the game minute, never 60).

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `ui` (host) | **pass** | 120.7 s | 11 checks: hosting in mode Operator, the lobby on the title (screenshot), guest joined, New Game, world and actors sent, the ping banner and a toast captured at 720p and 1080p, the trace never reached its roll, all guest steps done, 0 calls skipped on the host, 0 exceptions; hook audit 179/179 |
| `ui` (guest) | **pass** | 114.5 s | 30 checks: console UI on; the game's EventSystem (`StandaloneInputModule`) in use; the big-view glitch built from **the game's Glitch + Analog TV** effects; **click path**: the EventSystem raycast at thumbnail 3 hits `Thumb2` and a click selects camera 3, at the map icon of camera 10 hits its button and selects it; main room live; **UI cost under 10 %** (below); IR on the desk camera with the big view in IR; breaker off = **NO SIGNAL** on the big view, breaker on; the doll maker: **banner "Someone is at the door", a glitch pulse and 41 big-view glitch frames**; the doll maker on the map; the PC with a page open and the trace **running**; a light toggle and a ping applied; the lobby on the Steam tab, the Direct IP tab, closed; 0 mirror errors, 0 exceptions; save `absent -> absent`, Continue as before; console UI off on the title |
| `building` | **pass** | 155.1 / 147.8 s | regression of the building cameras: 10 + 27 checks (25 cameras, map clicks, paging, IR, blackout rule, markers) and the frame rate below |
| `operator` | **pass** | 92.9 / 85.6 s | regression of M3: 14 + 41 checks (every remote action and refusal, toasts and the ping on the host) |
| `intel` | **pass** | 126.0 / 118.8 s | regression of the intel chunk: 11 + 31 checks (the PC tab via `ShowMap`) |
| `threats` | **pass** | 303.4 / 296.2 s | regression of M4: 10 + 29 checks |
| `mirror` | **pass** | 80.3 / 73.0 s | regression of M2: 32 + 52 checks |
| `load` | **pass** | 10.4 s | 7 checks, plugin 0.8.0, hook audit 179/179, the lobby shown on the title on the tab that follows Steam |
| `steam` | **pass** | 16.4 s | 18 checks: Steam tab default, a real lobby created, checked and left |

All game processes started by the runs were closed by the scripts (`tasklist`: none left). (An earlier attempt of this
series was interrupted and left two overlapping script runs; they were killed and the whole series re-run from the
deploy.)

**Frame rate on the guest, before / after** (two instances on one PC sharing one GPU, 1280x720, vsync and frame cap
off). Same measurement both times: the building smoke's 5 s per feed mode; "before" is the 0.7.0 DLL with the IMGUI
console, run on this PC today before any change, "after" is the 0.8.0 DLL:

| Feed mode (building smoke) | 0.7.0 IMGUI (before) | **0.8.0 uGUI (after)** |
|---|---|---|
| **default, 8 thumbnails/s on the visible page** | 127.0 fps (worst frame 24 ms) | **133.2 fps** (worst frame 18 ms) |
| one thumbnail per frame | 108.9 | 124.9 |
| no thumbnails | 128.1 | 141.6 |
| all 25 cameras every frame | 21.8 | 20.9 |

And the cost of the new UI itself, measured in one process (smoke `ui`, the console UI shown and hidden, 4 s each,
twice, alternating): shown 131.3 / 134.3 fps, hidden 135.6 / 140.4 fps, so the whole console UI with its CCTV overlay,
grain and static costs **3.8 %** (132.8 vs 138.0 fps). The uGUI console is not slower than the IMGUI one: in the same
measurement the default mode went from 127.0 to 133.2 fps (IMGUI ran its layout and repaint passes every frame; the
spread between runs of two games on one GPU is up to about 10 %, see the building chunk). The threat glitch adds two
small blits on the big view only while it runs (about 1.6 s per event).

Screenshots (`BepInEx/wttg2mp/`, all looked at), each at 1280x720 and 1920x1080 unless noted:
`smoke-ui-console-720.png` / `-1080.png` (normal feed: REC, CAM 01, MAIN ROOM, FLOOR 8, VHS time, the map, the actions,
thumbnails with "LIVE ON THE BIG SCREEN" on the selected one), `smoke-ui-ir-*` (desk camera in IR, the IR badge and
"NIGHT VISION", IR thumbnails, the host's ghost with its name tag), `smoke-ui-blackout-*` (NO SIGNAL static on the big
view and the five breaker thumbnails, the building's thumbnails live, POWER OFF), `smoke-ui-threat-*` (the glitch at
0.8 intensity: tearing, analog noise, tinted bands, the red banner), `smoke-ui-map-*` (the doll maker in corridor 8, "1
threat on the map"), `smoke-ui-pc-*` (browser, wifi bars, the trace countdown with its bar, timed sites with OPEN/SHUT
badges), `smoke-ui-lobby-steam-*` (the Steam tab explaining that Steam is not running for this test process),
`smoke-ui-lobby-direct-*`, `smoke-ui-host-ping-*` (the host's ping banner and the toast of the operator's light switch),
and `smoke-ui-lobby-title-host-720.png` (the host's lobby on the title screen, Arial there: the game has not loaded its
OpenSans yet).

Friend zip: `tools\package.ps1 -NoBuild` packed exactly this tested DLL: `dist\WTTG2MP-0.8.0.zip`, 332603 bytes,
SHA-256 `2389068832196b2a05baece4d184030f6c7cf8292159a70971d87ed62cb1006f` (two entries:
`BepInEx/plugins/WTTG2MP/WTTG2MP.dll`, `WTTG2MP-README.txt`); a byte scan of the DLL (ASCII and UTF-16) finds no user
name, `Users\`, `C:\`, `D:\` or `AppData`.

Not covered by the smoke: a click with the real mouse (the EventSystem raycast and the click event are checked), typing
into the fields by keyboard, dragging the lobby window, hover tooltips, the Steam tab with Steam running inside a
two-instance run (the `steam` smoke covers the tab's Steam state in one process), the hacker's death banner (covered by
`threats`, not captured in this run), 4K and ultrawide windows (covered by the layout unit tests only).

### Re-run after the review (11 Oct 2026, on `8d0094f`)

The fixes of `docs/reviews/ui.md` (M-1, M-2, L-1 to L-8, commits `7f733ed`..`8d0094f`, decision R48). `dotnet build`:
0 warnings, 0 errors. `dotnet test`: **365 passed, 0 failed** (359 plus 6: the opaque OS window colours and the text-size
floors at 1280x720, 1366x768, 1920x1080 and 2560x1080).

Smoke `ui` (deploy, two instances, TCP loopback): **PASSED** three times on the way (host and guest PASS each run). The
first run showed two new defects in the screenshots, fixed and re-run: a wrapped log entry ran into the next one at
1080p and a cut PC line lost its "…" at 1080p (both measured at 720p: a 16:9 resolution change keeps the 1600x900
canvas, so nothing was rebuilt; now re-measured when the canvas scale changes), and the STAIRS label was cut by a camera
icon (now placed in a free floor row of the stairwell). The final run, on `8d0094f`, DLL SHA-256
`26a314feb63e45aaca041d9d452f976fee4ef74348b94e13adb91f8d14d76be8` (deployed copy and build output equal): UI cost
5.3 % (shown 133.0 vs hidden 140.4 fps; the earlier two runs of the fixes measured 2.4 % and 0.7 %, the spread of two
games on one GPU), under the 10 % check. All game processes were closed by the script (`tasklist`: none left).

Screenshots regenerated (all looked at): every `smoke-ui-*` of the list above, plus `smoke-ui-lobby-title-host-1080.png`,
`smoke-ui-lobby-title-guest-720.png` / `-1080.png` (the guest's lobby on the title after joining), `smoke-ui-floors-720.png`
(the second feed page) and `smoke-ui-pc-urls-720.png` (the timed sites with their addresses). What they show of the
fixes: the lobby window is opaque and the console behind it dimmed; the map's floor numbers, area names, legend and marker
tags are at 12 units (9.6 px at 720p), "no floor (never built)" is gone, no area name sits under an icon or a marker tag;
one key-hint row (the right panel's footer); the threat's bands stay inside the camera view; the PC's long URL lines end
in "…"; the log has a time column with wrapped text indented beside it and a fade at the bottom; the hacker block has
room between the status and its badges; NO SIGNAL's subtitle is bold on a dark plate.

Friend zip: `tools\package.ps1 -NoBuild` packed this DLL: `dist\WTTG2MP-0.8.0.zip`, 335480 bytes, SHA-256
`8fb99860bd64333a05b267067361800cad83847fd6909292977ce6ddc5efbd20` (two entries: the DLL and `WTTG2MP-README.txt`); a
byte scan of the DLL (ASCII and UTF-16) finds no user name, `Users\`, `C:\`, `D:\` or `AppData`.

### Human test checklist (owner + friend)

- [ ] Read the map, its legend and the event log at 1280x720 without leaning in (review ui M-1).
- [ ] The friend's console: the camera picture with REC blinking, the camera's name and floor and the time; scanlines
  and grain feel like an old CCTV monitor without hiding detail.
- [ ] Click thumbnails, page tabs and map icons; type a ping message (keys 1-9 do not switch cameras while typing);
  every remote action button works and greys out while it waits.
- [ ] A real threat: the banner slides in, the picture glitches for a moment and twitches now and then while it lasts.
- [ ] Blackout: NO SIGNAL static on the apartment cameras.
- [ ] F8 on the title and in game: the "Multiplayer.exe" window, both tabs, drag it by its title bar; hosting and joining
  through Steam work as before.
- [ ] The host sees the toast and the ping banner; the friend's frame rate feels at least as good as in 0.7.0.

## Building cameras - the whole building on the operator console (11 Oct 2026)

Setup: as the intel chunk, mod **0.7.0** (protocol 1.4 unchanged), two instances on this PC over Direct IP (TCP loopback,
127.0.0.1), both with `-mp-mode=operator`. Every run in the table used one DLL, SHA-256
`30d7dfe122775a68899d729c63b7ce02430955ed162d357c564a9b6e6905a533` (deployed copy and build output equal; no user name
or profile path in it), built from the sources of commits `400f622` + `28c7069` (with the version bump); every run after
`building` with `-NoDeploy`. `dotnet build`: 0 warnings, 0 errors.

### Unit tests

`dotnet test`: **296 passed, 0 failed** (254 before plus 42 new, `BuildingTests.cs` and new `AnchorFileTests` lines): the
camera table (the old nine first and in order, unique names, every default in a surveyed area with matching floor and
power, three pages of 9/9/7), the camera file (floor, power and page round trip; optional parts and their derivation
from the position; the untouched 0.4-0.6 file recognised, an edited one not; bad floors and powers refused); the
building model (built floors, floor of a height, the smallest area wins, the breaker areas, locations to areas); the map
layout (rows 10 to 1 then the street, thin unbuilt rows, floor 8's three bands, every box inside the canvas, points land
in their floor and band, the stairwell continuous, west on the left, an icon per camera and a click finds it); markers
(every actor tag to its threat, doors and lights no threat, idle threat actors off the map, a SWAT team merged into
"Police x4", sensors never merged); the camera board (keys on the visible page, page wrap, a full page continues as
"Name 2", round robin without the big view, a blackout cuts only breaker cameras, probes alternate big view and page);
the IR switch (hysteresis, the 1.5 s hold, the relative rule, the survey's bathroom and street numbers); the rate gate
(no burst after a pause); the memory fit.

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `survey` (one instance, on the step 1-2 sources) | **pass** | - | the world dump `building-survey.txt`, probe renders, every default camera normal and IR with the lights on and off; results in docs/building-survey.md |
| `building` (host) | **pass** | 155.2 s | 10 checks: hosting in mode Operator, guest joined, New Game, world and 13 actors sent, the sensor spawned and placed, all guest steps done, 0 calls skipped on the host, 0 exceptions; hook audit 179/179 |
| `building` (guest) | **pass** | 147.4 s | 27 checks: **25 cameras on 3 pages** (Main 9, Floors 9, Lobby & street 7); thumbnails 256x144 x 9 slots = 2592 KB under the 8192 KB cap; night vision ready (the game's Colorful effects and UI/Default); **25 map icons, a click on each picks its camera**; the hacker on the map; **FPS** (below); **only the visible page refreshes** (24 renders of "Floors" in 3 s at 8/s, 0 of the other pages); **every camera cycled on the big screen and renders** (25 screenshots); **lights off = infrared** (main room probe 0.035 vs lit baseline 0.221, desk too, big view IR, power on) and **lights on = live** again; breaker off: **6 of 6 breaker cameras "no signal" with 0 renders, 0 building cameras without signal, 20 building renders in 2.5 s**; breaker on; **the sensor, the doll maker (in corridor 8's row) and a cult figure on the map**; 0 mirror errors, 0 exceptions; save `absent -> absent`, Continue as before; console off on the title |
| `load` | **pass** | 9.4 s | 7 checks, plugin 0.7.0, hook audit **179/179** (14 new, R41) |
| `operator` | **pass** | 91.2 / 83.8 s | regression of M3: 14 + 41 checks; thumbnails at the set rate, the blackout rule of R39 |
| `intel` | **pass** | 124.3 / 116.9 s | regression of the intel chunk: 11 + 31 checks (screenshots on the PC tab) |
| `threats` | **pass** | 275.3 / 268.0 s | regression of M4: 10 + 29 checks |
| `mirror` | **pass** | 76.7 / 69.1 s | regression of M2: 32 + 52 checks |

**Frame rate** on the guest (smoke `building`, 1280x720, vsync and frame cap off, 5 s per mode, the host in the other
window on the same GPU; decisions R38):

| Feed mode | fps | worst frame | feed renders in 5 s |
|---|---|---|---|
| 0.6.0 style, one thumbnail per frame | 97.9 | 41 ms | 297 |
| **0.7.0 default, 8 thumbnails/s on the visible page** | **135.5** | 36 ms | 40 |
| no thumbnails | 143.6 | 40 ms | 3 |
| all 25 cameras every frame | 21.7 | 63 ms | 2765 |

(An earlier run on the previous DLL: 111.4 / 125.0 / 118.9 / 18.3 fps; the spread is two games sharing one GPU.)

Cameras in IR with the lights as they are (a night): the stairwell (4 cameras) and the alley (2), by design (R40);
every other camera live. IR thumbnails with the apartment's lights off: main room mean 0.035 -> 0.269 in IR, desk
0.073 -> 0.242, bathroom 0.088 -> 0.346.

Screenshots (guest, `BepInEx/wttg2mp/`), looked at: `smoke-building-map-720.png` (the map tab at the start),
`smoke-building-cam-01..25.png` (every camera with the map, the selected icon yellow), `-page-floors.png`,
`-page-ground.png`, `-ir-720.png` and `-ir-1080.png` (**IR: lights off, power on**: grey-green, grainy, vignette, the
IR badge on the big view and the thumbnails), `-ir-feed-*.png` (the thumbnails normal and IR), `-blackout.png` (NO
SIGNAL on the big view and the five apartment thumbnails; stairwell, lobby and dead drop thumbnails live),
`-blackout-stairwell.png`, `-map-threat-720.png` / `-1080.png` (the doll maker in corridor 8, "SOMEONE IS AT THE DOOR"),
`-map-cult.png`, `-pc-tab.png`. At 720p (GUI scale 0.80) the map's labels are small but readable; the first legend
line is cut at the panel's edge (left for the uGUI overhaul).
All game processes started by the runs were closed by the scripts (`tasklist`: none left).

Friend zip: `tools\package.ps1 -NoBuild` packed exactly this tested DLL with the updated friend readme:
`dist\WTTG2MP-0.7.0.zip`, 276648 bytes, SHA-256 `f64deb319a64d5abf6bcb19959b3a87ed70d713b54010495cae04d3498efd25f`
(two entries: `BepInEx/plugins/WTTG2MP/WTTG2MP.dll`, `WTTG2MP-README.txt`).

History: the first `building` run failed one check, "doll maker marker goes", and its map showed a "Hitman" marker on
floor 1 while no threat ran: the pooled hitman stands at the end of corridor 1 with his renderers on. Threat markers
now need their threat running (M4 tracker) or holding the enemy mutex. The doll maker's threat runs on until the
game's marker check and the smoke never walks him away, so his marker rightly stays; that check became a fact. The map
rows with more bands (floors 8 and 1) got more height after the first shots showed floor 8 crowded.

Not covered by the smoke: a click with the real mouse (the click mapping is checked through the function the console
calls), the hitman, the breather and the SWAT team on the map (their tags are unit-tested; `threats` covers their
mirroring), a camera added with F10 on page "Picked", a low `FeedMemoryMB`, IR switching while a light flickers.

### Re-run after the review (11 Oct 2026, on `3c7e431`)

The review (`docs/reviews/bcam.md`) found no blocking, major or medium defect, so no source changed. Its "Fixer notes"
verify L-1 to L-5 and leave them for the next round, L-1 (IR latching for a camera between the two marks) first. All
runs used the deployed, tested DLL, SHA-256 `30d7dfe122775a68899d729c63b7ce02430955ed162d357c564a9b6e6905a533`, all
with `-NoDeploy`, so the friend zip above is still the tested build. `dotnet build -c Release`: 0 warnings, 0 errors.
`dotnet test`: **296 passed, 0 failed**.

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `building` | **pass** | 151.1 / 143.2 s | host 10 + guest 27 checks; 25 cameras on 3 pages, 2592 KB under the 8192 KB cap, 25 map icons each picking its camera, 24 renders of "Floors" in 3 s and 0 elsewhere, 25 cameras rendered; lights off: main room IR (probe 0.035, baseline 0.221), lights on: live (0.218); blackout 6 of 6 breaker cameras no signal, 0 building cameras, 20 renders in 2.5 s; sensor, doll maker and cult on the map; FPS new 128.7 / 0.6.0-style 112.7 / none 131.1 / all live 19.8 |
| `load` | **pass** | 9.5 s | 7 checks, plugin 0.7.0, hook audit **179/179** |
| `operator` | **pass** | 91.4 / 83.6 s | 14 + 41 checks |
| `intel` | **pass** | 123.8 / 116.4 s | 11 + 31 checks |
| `threats` | **pass** | 299.6 / 292.0 s | 10 + 29 checks; 0 actor errors, kill once ("THE HACKER WAS ARRESTED", cut to the desk camera) |
| `mirror` | **pass** | 76.7 / 69.3 s | 32 + 52 checks |
| `steam` | **pass** | 15.1 s | 18 checks, plugin 0.7.0: a real Steam lobby created, its data checked, left on stop; a join of the gone lobby refused (review I-5; a two-account P2P session is still only on the M11 checklist) |

All game processes started by the runs were closed by the scripts (`tasklist`: none left). No new Unity crash report
(the newest is still the 04:32 one from M4).

### Human test checklist (owner + friend)

- [ ] The friend's console starts on page "Main" with the nine old cameras; the tabs and PageUp/PageDown show
  "Floors" and "Lobby & street"; keys 1-9 pick on the visible page.
- [ ] The building map: every camera icon opens its camera; the hacker's H follows the host from the apartment down
  the stairwell to the lobby and to the dead drop.
- [ ] Switch the main room's lights off: the main room and desk cameras turn green ("IR") within about 2 s, shapes
  visible, not every detail; lights on: back to normal.
- [ ] Blackout (breaker off): the apartment and corridor 8 cameras say "no signal", the stairwell and lobby cameras
  still show a picture.
- [ ] During a real hitman visit, doll maker, cult and breather: the marker appears on the map where the cameras show
  the enemy, and goes when the threat ends.
- [ ] The friend's frame rate feels the same as in 0.6.0.

## Operator intel - the hacker's PC on the console (11 Oct 2026)

Setup: as M4, mod **0.6.0** (protocol 1.4), two instances on this PC over Direct IP (TCP loopback, 127.0.0.1), both with
`-mp-mode=operator`. Every run below used one DLL, SHA-256
`6b09a25d85311df87e0e47c87da4e09d3a2a6944d608642b73e419ff915b2ba4` (deployed copy and build output equal; no user name
or profile path in it), built from the working tree that became commits `ffe725c` and `edec41e` (the SDK stamps the
then-HEAD `f250d5c` into it; the sources are the same); every run after `intel` with `-NoDeploy`. `dotnet build`: 0
warnings, 0 errors.

### Unit tests

`dotnet test`: **254 passed, 0 failed** (224 before plus 30 new, `PcIntelTests.cs`): the PC state round trip (every
field, empty, offline with a hot network), long strings cut on both ends, the visit list keeps the newest 8, broken
states are protocol errors (visit or site count over the limit, minute 60, NaN or too small clock speed, a bad trace
status or site window, infinite coins, truncation), out-of-range values clamped, content vs. countdown changes told
apart; **the site schedule** (the game's windows with their inclusive bounds, the next change of an open and a shut
site across the hour, none after 4 AM, real seconds minus the part of the minute already gone, every window and minute
has a change within the hour); **the countdown** (the console counts on for at most 1.5 s, not while the host is paused;
clock text; the 60/30/10 s levels); **the trace watcher** (the first state is the baseline, each mark once, a jump over
several marks reports the lowest, start/pause/resume/reset/raid, waiting for the threats then running, a network switch,
reset); **the sender's rate** (content at once but at most every 0.25 s, countdowns once a second, a Ready sends at once,
a failed send is retried, the message holds a copy); a full state with 32 sites **over the in-memory TCP stand-in and
over the Steam P2P transport**; the handshake refuses a 1.3 operator.

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `intel` (host) | **pass** | 123.8 s | 11 checks: hosting in mode Operator, guest joined, New Game, snapshot after Ready; **a timed site the schedule calls open (Deep Journal, first half, at minute 0) answered "found", one it calls shut (Ave Satan, third quarter) "not found": the game agrees with `SiteSchedule`**; never raided (the 65 s trace was stopped before its roll, no safety disconnect needed); 84 PC states sent; 0 calls skipped on the host; 0 exceptions. Runtime facts: 90 sites, 11 timed (R34), 41 networks (R33), 1 game minute = 30 s |
| `intel` (guest) | **pass** | 115.8 s | 31 checks: console on with the PC state (PC on, no browser, 11 timed sites, online on `TP-LINK_8907_5G` 2 bars, **trace "Waiting" 977 s of 977 s, 88 %** before the threats); its clock equals the mirrored clock; browser on the wiki ("The Deep Wiki", found, logged); the open and the shut timed site shown and logged ("Hacker opened Deep Journal", "Hacker tried ...: not found"); a bad address not found; **closing the browser shows "desktop / no browser"**; 5 visits listed; switch to `D59709`: "Online on D59709: the police trace starts when the night's threats begin"; the trace runs from 65 s ("The threats began"); log lines **"60 s left" at 58 s, "30 s left" (alert) at 29 s, "10 s left" (alert) at 9 s, red level**; **29 states in 29.0 s while only the countdowns changed**; offline: paused, `D59709` keeps 9 s for 300 s (the panel: back within 4:59), reconnect: "the trace resumes at 0:09"; a key (0 -> 1, "found a key (1 of 8)") and +25 coins; a dropped connection: resumed, a fresh state, no visit logged twice; 0 mirror errors, 0 exceptions; save `absent -> absent`, Continue as before; RTT 8 ms |
| `load` | **pass** | 9.4 s | 7 checks, plugin 0.6.0, hook audit **165/165** (19 new, R36) |
| `operator` | **pass** | 78.6 / 71.0 s | regression of M3: 14 + 41 checks |
| `mirror` | **pass** | 77.4 / 69.8 s | regression of M2: 32 + 52 checks |

Screenshots (guest, `BepInEx/wttg2mp/`), looked at: `smoke-operator-intel-browser-720.png`,
`-trace-720.png` (countdown 1:05, calm), `-30s-720.png` (orange 0:29), `-10s-720.png` (red, blinking), `-offline-1080.png`
(offline with the hot network), `-1080.png` and `-720.png` (the end state). At 720p (GUI scale 0.80) the panel holds all
11 timed sites on one line each next to the camera picture; the small address lines are readable but small.
All game processes started by the runs were closed by the scripts (`tasklist`: none left).

Friend zip: `tools\package.ps1 -NoBuild` packed exactly this tested DLL with the updated friend readme:
`dist\WTTG2MP-0.6.0.zip`, 234178 bytes, SHA-256 `cb20effac30c776a73ef8ee464364577efe39b3af22713300ad44ddde8c34127`
(two entries: `BepInEx/plugins/WTTG2MP/WTTG2MP.dll`, `WTTG2MP-README.txt`).

History: the first `intel` run failed one check, "browser closed shows the desktop": the smoke closed the browser with
`AppManager.CloseApp` only, which leaves the window active; the game's close button also hides the window (code map
part C, section 5 note), so the smoke now does both. Its 720p shots also showed the panel's header wrapping and 5 of the
11 sites cut off; the panel now lists the sites on one line each (addresses with "urls" or on hover).

Not covered by the smoke: a real roll at the end of the trace (hit or miss; the "restarted" log line is unit-tested), a
police raid started by the trace (`threats` covers the raid itself), the trace starting on its own when the threats begin
at 450 s or with the first key, the hacker typing in the browser (the console shows the address only after the
navigation), a site opening or closing while watched (unit-tested; the smoke ran at 10:00-10:03 PM), the tooltips.

### Re-run after the review (11 Oct 2026, on `d721643`)

The review (`docs/reviews/intel.md`) found no blocking and no major defect, so no source changed (see its "Fixer notes";
M-1, a page refresh not seen by the reader, is verified and left for the next round). All runs used the deployed, tested
DLL, SHA-256 `6b09a25d85311df87e0e47c87da4e09d3a2a6944d608642b73e419ff915b2ba4`, all with `-NoDeploy`, so the friend zip
above is still the tested build. A fresh build of `HEAD` differs from it only in the stamped commit. `dotnet build`: 0
warnings, 0 errors. `dotnet test`: **254 passed, 0 failed**.

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `intel` | **pass** | 125.7 / 118.1 s | host 11 + guest 31 checks; 83 PC states sent and received; log lines at 58 / 29 / 9 s (level 3); **29 states in 29.0 s** while only the countdowns ran; offline: `D59709` keeps 9 s for 300 s, the trace resumes at 9 s; keys 0 -> 1, coins 10 -> 35; resume: states 79 -> 81, "Hacker opened" lines 3 -> 3; RTT 7-8 ms |
| `load` | **pass** | 9.5 s | 7 checks, hook audit **165/165** |
| `operator` | **pass** | 80.5 / 73.8 s | 14 + 41 checks |
| `mirror` | **pass** | 80.0 / 72.4 s | 32 + 52 checks, 0 exceptions on the host |
| `threats` | **pass** | 295.6 / 288.3 s | 10 + 29 checks; 13 actors, 14 threat events, 2 snapshots, 2 full batches, 1276 actor states sent and received; kill once (Police, ARRESTED), 0 calls skipped on the host |
| `steam` | **pass** | 15.2 s | 18 checks: a real Steam lobby created, its data checked, left on stop; a join of the gone lobby refused (review L-6: the Steam transport now runs on 0.6.0 too; a two-account P2P session is still only on the M11 checklist) |

All game processes started by the runs were closed by the scripts (`tasklist`: none left). No new Unity crash report
(the newest is still the 04:32 one from M4).

### Human test checklist (owner + friend)

Not run yet. Result:
- [ ] The friend sees each site the owner opens, with the right name, and "desktop / no browser" when the browser closes.
- [ ] The timed sites: one the panel calls open loads for the owner, one it calls shut shows "not found"; the panel's
      "opens/closes" times match the wall clock in the apartment.
- [ ] The police trace: the owner stays online after the threats begin; the countdown is readable at a glance and its
      colours change at 60/30/10 s; the friend warns the owner in time; going offline and back within 60 s resumes it.
- [ ] With the police scanner bought, its warning sounds when the console shows about 30 s.
- [ ] Keys found and coins match the owner's screen.
- [ ] The friend reads the panel at their own resolution (720p if possible) and can fold it ("hide").

## M4 - Threat mirroring, visual (11 Oct 2026)

Setup: as M3, mod **0.5.0** (protocol 1.3), two instances on this PC over Direct IP on 127.0.0.1, both with
`-mp-mode=operator`; the `threats` host also with `-mp-trace-threats` (the logging run). The final runs below used one
DLL, SHA-256 `6816850f632597157b51e0cb72a358af503e37a1926ab13e38b04e3a2f392aae` (deployed copy and build output compared
with `sha256sum`), the Release build of `6958cba`; every run after `threats` with `-NoDeploy`. `dotnet build`: 0 warnings,
0 errors. Steam P2P carries the new messages over the same session stack (unit tests below); a real two-account Steam
run is still only on the M11 checklist.

### Unit tests

`dotnet test`: **224 passed, 0 failed** (192 before plus 32 new): quaternion interpolation; the actor state round trip
(every field), oversized, NaN and truncated actor states are protocol errors; event vs. motion changes; the actor
sender (a full batch first, then only changes; movement at most 10 per second and the resting pose still sent; a state
change in the same frame; a failed send or a Ready brings a full batch); the guest's pose track (interpolation 100 ms
in the past, teleport snap, motion after standing still starts from the last pose); the actor mirror (a full batch
forgets unknown actors, an appearing actor snaps, a late actor is created); the animator decision (play after a
snapshot, cross-fade on a new host state, the guest's own transitions left alone); **the threat phase state machine**
(start/step/end, idempotent replays, a step implies a start, the death once, **resync from a snapshot mid-phase**, the
reconcile with the enemy mutex, the doll maker and the ending kept); the killer from the game-over text, banners and
log lines, the hitman banner by step; the old two-byte `ThreatEvent` still reads; the nearest camera; the handshake
now refuses a 0.4.0 operator; and **a full actor batch, a threat snapshot and a kill event through the session stack over
the in-memory TCP stand-in and over the Steam P2P transport**.

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `threats` (host) | **pass** | 290.2 s | hosting in mode Operator, guest joined, New Game; the host's own threats held off (grace timer pushed out, mic check off); **13 actors** sent after Ready; then on the guest's commands: the hitman's search (`HitmanPatrolBehaviour.Patrol` with a lent hide spot), a cult spawn (`MainRoomSpawn2`, the definition farthest outside its kill distance), the doll maker's door visit and power trip, the breather's patrol, a police attack (room raid; the raid hot zone broke in by itself 0.07 s later) and the arrest; **kill reported once: Police (ARRESTED)**; 2 full actor batches and 2 threat snapshots (the second after the guest's resume); 14 threat events, 1237 actor states sent; 446 trace lines; 0 calls skipped on the host; 0 exceptions |
| `threats` (guest) | **pass** | 281.5 s | 29 checks (39 with the host's 10): console on with **13 actors, ids identical to the host's**; hitman visible, steps "coming in", "searching" in the log, banner "Someone is in the apartment", **pose 0.10 m from the host's** while he walks, his renderer seen by a camera; **a dropped connection mid-search: resumed, a fresh full batch, the hitman 0.05 m from the host's, still "searching"**; he leaves and is gone (216 s into the world); cult figure visible at **0.00 m**, gone again; doll maker at the door with the door light and the music cue, **0.00 m**, his power trip: gone, cameras dark, music off; breather in the alley **0.10 m**, gone; 4 SWAT men at the main door **0.00 m**, "SWAT team at the main door"; **the arrest: banner "THE HACKER WAS ARRESTED", the console cut to camera 2 (Desk), 0 game overs attempted on the guest**, then the guest followed the host to the title; 0 actor apply errors, 0 unknown actors, 22 animator plays, 43 cross-fades, 3 sound cues; one replayed `SwatManBehaviour.TossFlashBang` skipped (R26); 0 exceptions; save `absent -> absent`, Continue as before; RTT 10 ms. Screenshots `smoke-threats-{hitman,cult,dollmaker,breather,kill}.png`: the doll maker and the SWAT men are on the selected camera; in this run's hitman and cult shots the selected camera (1, Main room) does not show the enemy, the state checks above are the proof for those two (review M4-2, see the re-run below) |
| `load` | **pass** | 9.3 s | plugin 0.5.0, hook audit **146/146** (44 new: 15 host step hooks, 3 game-over hooks, the talk guard, 15 guest guards, 10 members the mirror and the cues read) |
| `operator` | **pass** | 81.1 / 72.6 s | regression of M3, 55 checks (answers 6-19 ms at RTT 4-7 ms, lock seen after 1012 ms, blackout on the console after 109 ms) |
| `mirror` | **pass** (2 of 3 on this DLL, see below) | 77.3 / 68.8 s, 77.7 / 68.9 s | regression of M2, all steps incl. the blackout steps; 38 mirror actions, 0 errors, 0 exceptions |
| `pair` | **pass** | 54.3 / 46.0 s | regression of M1 (Ghost test mode) |
| `steam` | **pass** | 14.9 s | regression of M11 (one instance, a real lobby) |

All game processes started by the runs were closed by the scripts (`tasklist`: none left).

**Open: one native crash.** In the first `mirror` run of the final series the guest process died about 5 s after the
step "light back in a blackout" (both earlier steps green); Unity wrote a crash report
(`%USERPROFILE%\AppData\LocalLow\Unity\CrashReports`, 11 Oct 04:32): an exception raised inside `UnityPlayer`/`mono`
with **no managed frame** on the crashing thread and nothing in the mod log. The same DLL then passed `mirror` twice in
a row, and the series before it (DLL of `7b65635`, same mirror code) passed it too. Not reproduced, cause unknown; it
may be a game/engine crash under two instances, or the mod's guest world. To watch in the human runs and the M4 review.

History of the `threats` smoke: the first run failed the hitman (the game's `HitmanPatrolBehaviour.Patrol` throws
without the hide controller's current hide spot - the game only calls it while the player hides - so the smoke now
lends it one) and the visibility checks were wrong for the hitman (one of his renderers stays on while parked: the
smoke now counts parts over the idle baseline and compares the host's and the guest's part masks); one later run timed
out waiting for a long search (10 stops, 190 s; the wait is 300 s now). The kill screenshot is taken 1 s after the cut
(the first one caught the motion blur of the camera jump). Not covered by the smoke: the hitman's lock pick and his
wait outside (the smoke starts him at the search), the breather at the door and its pushes (the smoke stops it before it
can open the door, which would kill the host), the doll maker's talk and marker, the cult's dark and lights-out spawns,
the stairwell and hallway raids, a real game's threat timing.

### Re-run after the review fixes (11 Oct 2026)

The review (`docs/reviews/m4.md`) found no blocking and no major defect; the fixer changed only Core input checks
(M4-5: every float of an actor state finite, a rotation near unit length, animator speed clamped to 0..8; M4-8: the
snapshot's reason cut to 120 characters). One DLL for all runs, SHA-256
`b6f418439b6d5fb12c0759d623c42ed67cf0ebb41b33b06b6627c529755949ec` (deployed copy and build output equal, stamped
`0.5.0+c15f1399`, no user name or profile path in it), every run after `load` with `-NoDeploy`. `dotnet build`: 0
warnings, 0 errors. `dotnet test`: **224 passed, 0 failed** (the new cases are asserts inside
`Oversized_or_broken_actor_states_are_protocol_errors` and `Snapshot_carries_a_death`).

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `load` | **pass** | 9.4 s | 7 checks, plugin 0.5.0, hook audit **146/146** |
| `threats` | **pass** | 311.3 / 302.7 s | host 10 + guest 29 checks; 13 actors with identical ids, 14 threat events, 1312 actor states, 2 full batches and 2 snapshots (resume mid-search: hitman **0.00 m**, still "searching"), hitman 0.09 m while walking, cult/doll maker/SWAT 0.00 m, breather 0.09 m; kill once (Police, ARRESTED), 0 game overs on the guest, 1 `TossFlashBang` skipped, 22 plays, 43 cross-fades, 3 cues, 0 exceptions; 471 trace lines. The guest's RTT fact read 281 ms at the moment it was taken (10 ms in the earlier run); nothing else was slow. Screenshots looked at: the hitman **is** on camera 1 this time (walking past the pillar towards the hallway), the breather is a dark figure at the bottom of "Dead drop alley", the doll maker and the SWAT men as before; the cult figure is **not** on the selected camera 1 (its spawn at -5.19, 39.25, 3.97 is outside that view), so M4-2 stays open for the cult |
| `operator` | **pass** | 81.7 / 73.3 s | 14 + 41 checks |
| `mirror` x3 | **pass** 3 of 3 | 78.9 / 70.4, 78.3 / 70.0, 78.8 / 70.5 s | 84 checks per run (host + guest), 36 mirror actions, 0 errors, 0 exceptions; **no new crash report** in the Unity `CrashReports` folder (the only M4-era one is still the 04:32 one) |
| `pair` | **pass** | 54.3 / 46.1 s | 25 checks (host + guest) |
| `steam` | **pass** | 14.9 s | 18 checks |

All game processes started by the runs were closed by the scripts (`tasklist`: none left). The native crash (M4-3) is
still unexplained: 3 more `mirror` runs and 1 `threats` run without it are weak evidence; the review's bisect (10 runs
each, a `-mp-no-actors` switch, the M3 DLL) is not done yet.

### Human test checklist (owner + friend)

Not run yet. Both PCs on mod **0.5.0** (the zip from `tools\package.ps1`), Steam (or Direct IP), mode Operator: the owner
hosts and plays the hacker, the friend operates. Includes the open M3 checklist above (run it in the same session); the
lines below are what M4 adds. Talk over Discord; the friend calls out what they see on the cameras. Note the time of
anything odd (logs: `BepInEx\wttg2mp\log-<pid>.txt`, lines with `threat event`, `enemy actors`, `threat cue`).

**Enemies on the cameras** (threats start about 7.5 minutes in, or when the owner finds a key; finding two keys arms the
hitman)
- [ ] **Hitman**: the friend sees him walk to the main door on "Main door (outside)" / "Hallway", hears the knob if the
      door is locked ("Someone is picking the main door's lock"), sees him come in and search the apartment on "Main
      room" / "Desk" / "Bathroom" while the owner hides, and leave again; the banner says where he is ("Someone is in
      the apartment" while he searches). His walk looks smooth (no jumps, no sliding feet worth mentioning) and he is
      where the owner sees him (compare by voice: "he is at the balcony door").
- [ ] **Cult**: when a figure appears for the owner, the friend sees it on the camera of that room at the same spot,
      and it is gone on the camera when it is gone for the owner.
- [ ] **Doll maker** (if released): the friend sees him with the manikin at the main door and hears his music; at the
      power trip the cameras go to "no signal" and the music stops; if the owner gets the talk, the friend hears the
      voice from the camera near the owner. (The "Main door (outside)" camera sits right above him: is "Hallway" better
      for this? Note it.)
- [ ] **Breather** (dead drop): the friend sees it on "Dead drop alley" / "Dead drop room", hears the breathing at the
      door, sees the door move when it pushes; the log names each step.
- [ ] **Police** (with the scanner, or anyway if it happens): the friend sees the SWAT team at the main door (or in the
      stairwell / hallway, by where the owner is) and the raid.
- [ ] **A death of the hacker** (any threat, or the owner lets one happen): the friend's big picture cuts to the camera
      nearest to the owner and a red banner says how ("THE HACKER IS DEAD (...)" / "THE HACKER WAS ARRESTED"); the
      friend's own game shows no jumpscare and no game-over screen; a few seconds later both games are on the title.
- [ ] Nothing ever hits the friend's camera (no shake, no flash bang, no blur), and the friend's power and doors only
      change when the owner's do.

**Reconnect**
- [ ] While an enemy is on the cameras, the friend switches the network off for ~10 s and back on: after "reconnecting"
      the enemy is back where the owner has it (not frozen at the old spot), the banner and the log are right.
- [ ] Ghost test mode (optional): the guest walks around and sees the enemies in its world; none can hurt it.

**Done when (plan M4)**
- [ ] Each threat that happened in the session was visible on the friend's side from start to end (list them).

Result: ____ (date, who, pass/fail per line, notes)

## M3 - Mode E "Operator" (11 Oct 2026)

Setup: as M2, mod **0.4.0** (protocol 1.2), two instances on this PC over Direct IP on 127.0.0.1, both started with
`-mp-mode=operator` (the Steam path carries the same messages over the same sessions; unit tests run them over the P2P
transport, see below). Every run below used one DLL, SHA-256
`73902b231728e603151614c5c4f3c68db0a3e80e4c6e17d604536341d0454ba7` (deployed copy and build output compared with
`sha256sum`; all runs with `-NoDeploy`), built from the sources of `31fae5b` (the docs commit changed no source file)
while `HEAD` was `f953156`. Note for reviewers: the .NET SDK stamps the current commit into the DLL's informational
version (this DLL says `0.4.0+f9531566...`), so a rebuild at a later commit has another hash although the sources are
the same (a rebuild of `31fae5b` gives `7e8bf5c1...`, stamped `0.4.0+31fae5b2...`); compare the stamp and the source
diff, not only the hash. No user name or profile path in the DLL.

### Unit tests

`dotnet test`: **192 passed, 0 failed** (148 before plus 44 new): the operator messages round-trip (state with sensors,
empty state, trips, threat events, requests, results; too many sensors and a truncated state are protocol errors; a
long ping text is cut), the operator state sender (first, on change, on Ready, retry after a failed send, sends a copy),
the threat banner (follows the enemy mutex; police and the scanner warning only with the scanner), the trip debouncer,
the request validator (every action accepted in a quiet world; **cooldown per action**; **refused while the enemy mutex
is LOCKED**; **refused while the main door is busy**; a busy light switch; **unknown light id**; no light switching in a
blackout; door rules; breaker rules incl. enemy active and being hacked; session gates; a text for every reason), the
guest's request tracker (match, late answers, timeout, ids wrap without 0), the handshake (mode Operator needs a guest
on protocol 1.2, Ghost test needs 1.1: review M2-7; a mode mismatch names both modes), a Steam guest adopting the
lobby's mode, the camera file parser (round trip, comments, bad lines with a reason, dot decimals in any locale, at most
12; nine since the review fixes), and **a request, its result, a full operator state, a threat event and a trip through the session stack over the
in-memory TCP stand-in and over the Steam P2P transport** (also closes review M2 I-5).

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `operator` (host) | **pass** | 76.6 s | hosting in mode Operator; guest joined; New Game; snapshot after Ready; placed a motion sensor by code (main room) and tripped it twice; police warning raised through the real `PoliceManager.triggerWarning`; enemy mutex LOCKED / CULT / IDLE on request of the guest script; **8 requests applied, 6 refused**; a toast for every applied action; the ping showed the blinking warning (screenshot) and one knock was played; **no ghost of the operator** (0 avatar samples); 0 calls skipped by the kill-switch; 0 exceptions; RTT 8 ms |
| `operator` (guest) | **pass** | 68.3 s | joined in mode Operator; mirror world; **console on 7.8 s after live** (player state DESK); rig: player locked, clicks locked, main camera off its parent and exactly on camera 1, cursor free; **0 AvatarState sent**; 9 feeds; host status shown ("Main room, at the desk"); **every feed renders** (each camera selected in turn: 18960-36314 of 36864 pixels lit, PNGs in `BepInEx/wttg2mp/operator/`); thumbnails refresh one per frame (150 renders in 1 s); screenshots at **1280x720 (GUI scale 0.80) and 1920x1080 (1.20)** reviewed: nothing overlaps, text readable. Requests (answer time / time until the guest's own world shows it, RTT 6 ms): light switch ok 13 ms / at once; same switch again **refused: cooldown**; lock main door ok 6 ms / **1016 ms** (the lock animation runs on both sides); lock again (after the cooldown) **refused: already locked**; unlock ok / 1011 ms; host opens the door, lock **refused: the door is open**; close ok / 22 ms; host mutex LOCKED, ping **refused: the night is over**; cut the power ok 18 ms / power off and **"NO SIGNAL" on every camera** after 96 ms, **0 feed renders while dark** (screenshot reviewed); breaker on ok / power and cameras back after 137 ms; cut the power again **refused: cooldown 60 s**; knock ok; ping ok; host turns remote actions off: the console shows it, knock **refused: turned off**; motion sensor: listed, **1 trip event for 2 trips** (debounced), in the log; police warning event reached the console (no banner: the hacker owns no scanner); mutex CULT: **banner "SOMEONE IS IN THE APARTMENT"** (screenshot reviewed); a dropped connection: resumed, the console stayed and got a fresh operator state; 12 mirror actions, 0 errors, 0 exceptions; back on the title the console is gone, save `absent -> absent`, Continue as before |
| `cameras` | **pass** | 53.5 s | 15 room volumes, doors, switches and their rooms dumped; a corner camera proposed per operator room; the 9 default cameras and the proposals rendered to `BepInEx/wttg2mp/cameras/*.png` (used to pick the defaults, R19) |
| `load` | **pass** | 9.3 s | plugin 0.4.0, hook audit **101/101** (28 new: 12 host postfixes for sensors and threats, the members the operator reads and calls, `DistanceLOD`) |
| `pair` | **pass** | 53.9 / 45.4 s | regression of M1 (Ghost test mode) |
| `mirror` | **pass** | 77.9 / 69.5 s | regression of M2, all steps incl. the blackout steps and the kill-switch audit |
| `steam` | **pass** | 14.9 s | regression of M11 |
| `save` | **pass** | 5 runs | `makesave` 17.0 s, `newgame` 41.0 s, `continue` 41.5 s, `pair` 54.4 / 45.8 s; the sentinel save byte-identical after each, removed at the end |

All game processes started by the runs were closed by the script (checked with `tasklist`). History: the first
`operator` run failed one check of the smoke itself (the second lock request came inside the lock's 2 s cooldown, so the
host answered "cooling down" before "already locked"; the validator checks the cooldown first by design); the step now
waits out the cooldown. While picking the cameras, the hallway and the stairwell rendered as empty space from afar until
the feeds switched on the game's `DistanceLOD` groups near each camera (R19).

Not covered by the smokes: a real threat (hitman, cult) seen on the console during a long run (the banner and the log
are fed by the mirrored mutex and the postfixes, checked above with a forced mutex and a real police warning; enemies
themselves are M4), the police scanner banner (needs the scanner bought), and Steam P2P with two accounts.

### Re-run after the review fixes (11 Oct 2026, on `7f274f0`)

Fixes for review M3-2, M3-3, M3-4, M3-5 and I-5 (see `docs/reviews/m3.md`, "Fixer notes"). Every run below used one
DLL: the Release build of `7f274f0` (stamped `0.4.0+7f274f04...`), SHA-256
`f0d42bf05b94cf2c1fac38ce523e0f6a47cf8d53a787b58f4648525f78fda403`; the deployed copy and the build output compared
with `sha256sum`, every run after `load` with `-NoDeploy`. `dotnet build`: 0 warnings, 0 errors. `dotnet test`:
**192 passed, 0 failed** (the camera-limit test now checks nine).

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `load` | **pass** | 9.3 s | hook audit **102/102** (new: `PowerBehaviour.fireWindowActive`, M3-4) |
| `operator` (host) | **pass** | 80.6 s | 14 checks as before: 8 requests applied, 6 refused, a toast each, ping and knock, no ghost, 0 skipped calls, 0 exceptions, RTT 9 ms |
| `operator` (guest) | **pass** | 72.3 s | 41 checks, all of the first run plus **M3-4**: the host armed the game's random blackout to fire 3 s later, the operator cut the power, the guest waited 4 s: **1 power-off event, random blackout disarmed** (`operator_blackout_disarms_the_random_one`); **M3-5**: the log says "A motion sensor was placed (1 placed)" before "Motion sensor 1 tripped (Main room)" (the state now goes before the trips). Answer times as before (6-19 ms at RTT 6 ms; lock seen after 1011 ms, blackout on the console after 93 ms); 0 exceptions |
| `mirror` | **pass** | 78.1 / 69.7 s | regression of M2, incl. the blackout steps; 36 mirror actions, 0 errors, 0 exceptions |
| `pair` | **pass** | 54.1 / 45.5 s | regression of M1 (Ghost test mode) |

All game processes started by the runs were closed by the script (checked with `tasklist`: none left). Not checked by a
smoke: M3-2 (keyboard focus of the ping field; IMGUI input cannot be faked by the smoke) and the F10 warning of M3-3;
both are lines of the human checklist below. The M3-4 check was not run against the old DLL to see it fail; without
the fix the armed window fires while the power is off and calls `powerOff()` again, which the counter would see as 2.
`steam` and `save` were not re-run (no change on their paths).

### Human test checklist (owner + friend)

Not run yet. Both PCs on mod 0.4.0 (the zip from `tools\package.ps1`), Steam (or Direct IP as in M1). The owner is the
host (the hacker), the friend the operator. Talk over Discord; the friend calls out what they see. Note the time of
anything odd (logs: `BepInEx\wttg2mp\log-<pid>.txt`, lines with `operator`).

**Before**
- [ ] Friend: note whether **Continue** is available on the title screen.
- [ ] Owner: F8 panel, Mode **Operator (mode E)**, "Host: allow the operator's remote actions" ticked, Host via Steam,
      invite the friend. Friend: accept; the friend's panel shows "Mode: Operator (you are the operator)" without
      choosing anything.

**Console**
- [ ] Owner starts a New Game. A few seconds after the friend's game is live, the friend sees the console: a big camera
      picture, nine small cameras along the bottom, the panel on the right. The friend cannot walk or look around; the
      mouse cursor is free.
- [ ] Friend clicks each small camera and presses 1-9: the big picture switches; every camera shows its place (main
      room, desk, bathroom, main door from the hallway, hallway, stairwell, lobby, dead drop room, dead drop alley).
      Which cameras show too little or a bad angle? (Owner can fix them with F10, README section 6: at most nine
      cameras, so replace a line rather than add one.)
- [ ] Friend clicks into the ping text field and types "cam 2 3": the big picture does **not** switch (review M3-2);
      Enter or a click on a camera ends the typing and 1-9 switch again.
- [ ] The friend sees the owner as the blue ghost on the cameras (desk camera at the start), and the panel says where
      the owner is and what they do ("Main room, at the computer", "Hallway 8, walking", ...). The owner sees no ghost.
      Check the ghost on at least two feeds (big picture **and** a small one), since no smoke measures it (review M3-1).
- [ ] Owner's game window at its normal size and the friend's at 1080p (or 720p): the console is readable, nothing
      overlaps.

**Remote actions** (each one: the owner sees a note bottom right; the result shows on both screens)
- [ ] Friend switches each room's lights off and on: the owner's lights follow within a moment.
- [ ] Friend locks the main door, then unlocks it: the owner sees and hears the lock turn.
- [ ] Owner opens the main door: the friend's "Lock" is greyed out; "Close it" closes it for the owner.
- [ ] Friend presses **Cut the power**: blackout for the owner (and the owner is thrown off the computer); the friend's
      cameras all show **NO SIGNAL** but the friend still hears the room. Friend presses **Breaker on**: the owner hears
      the breaker and the power is back; the cameras come back.
- [ ] Friend presses **Cut the power** again at once: refused, "cooling down (.. s)".
- [ ] Friend presses **Knock**: the owner hears three bangs on the main door (does it sound like a knock? loud enough?).
- [ ] Friend types a message and presses **Ping**: the owner sees a blinking yellow warning with the message and a sound.
- [ ] Owner unticks "allow the operator's remote actions" (F8): the friend's panel says the host turned them off and the
      buttons are greyed; tick it again: they work again.

**Threats** (threats start about 7.5 minutes in, or when the owner finds a key)
- [ ] At the owner's first random blackout the friend's cameras go to NO SIGNAL; the friend can flip the breaker for the
      owner (if the owner allows it).
- [ ] When the hitman comes, the friend's banner says "Something is in the hallway" and the log notes footsteps; the
      friend can lock the main door in time (or not) and warn the owner. (The enemy itself is not visible yet: M4.)
- [ ] Cult: banner "Someone is in the apartment". Police: a banner only if the owner bought the police scanner.
- [ ] Both a **start and an end** of a real hitman and, if it happens, a breather (dead drop) appear in the friend's log
      (review M3-1: these postfixes, incl. `BreatherManager.TriggerSafeDeSpawn`, never fired in a smoke). Note the times.
- [ ] Owner buys and places a motion sensor: the friend's panel lists it as "Sensor 1" with its room; when it trips, the
      log says "Motion sensor 1 tripped". With two sensors bought and only the second placed, it is still "Sensor 1"
      (review M3-5).
- [ ] Owner flips the breaker on, the friend cuts the power about a minute later: while the owner looks for the
      breaker, no second outage sound plays (review M3-4).

**Reconnect and end**
- [ ] Friend switches the network off for ~20 s: "Connection lost - reconnecting..." on the console; back on, the
      console still works and shows the current power, door and lights.
- [ ] Owner dies or quits to the title: the friend's game returns to the title and the console is gone.
- [ ] One full night played with the friend operating (plan done-when): note how it felt and what the operator missed.
- [ ] Friend: Disconnect; **Continue** on the title is exactly as before the test.

Result: ____ (date, who, pass/fail per line, notes)

## M2 - Mirror world foundation (11 Oct 2026)

Setup: as M1 below, mod 0.3.0 (protocol 1.1), two instances on this PC over Direct IP on 127.0.0.1 (the Steam path
carries the same messages over the same sessions; one Steam account cannot connect to itself, see M11).

### Unit tests

`dotnet test`: **142 passed, 0 failed** (112 before plus 30 new): world snapshot encode/decode with and without the
host's pose, truncated and bad-format snapshots are protocol errors, every world delta message round-trips, the clock
text matches the game's, the diff reports only changed entries (and new objects, never vanished ones), the breaker
flag only on a power-on, 200 random changes sent as diffs over the codec rebuild the same state, the sender (snapshot
first, then deltas; a failed send or a Ready falls back to a snapshot; the snapshot is a copy), the guest's pending set,
and the apply order (lights before a blackout, power before lights, a quiet power cycle for a light change in the
dark, busy switches wait, unlock before open, close before lock, doors without a lock, unknown objects stay pending,
clock/lock-out/enemy always enforced, a guest's own change is left alone) plus 30 random host sequences against a
simulated guest world with the game's light and door rules (converges, never a lamp on in a blackout).

### Smoke runs (real game, no human)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `load` | **pass** | 9.3 s | as before; hook audit **73/73** resolved and patched (51 new: 25 kill-switch prefixes, the achievement prefix, the breaker postfix and the members the mirror reads and calls) |
| `mirror` (host) | **pass** | 73.8 s | the host found 12 doors (the 10 `LookUp.Doors` and `door@-3.24,40.46,2.57`, `door@26.85,40.67,-4.94`) and 5 light switches, ids unique; each step below also checked that the host's own world reads the change; the guest's connection drop was seen (slot held), the host changed its world while the guest was away (main door open, 2 switches, blackout), the guest resumed and got a second snapshot; 0 calls skipped by the kill-switch on the host; 0 exceptions; 2 snapshots, 27 deltas |
| `mirror` (guest) | **pass** | 65.5 s | isolated mirror world, snapshot received; **the guest's world read the same as the host's after every step** (doors, locks, every light switch, power, lock-out, enemy mutex, threat flag; clock within the minute): initial, main door open / closed / locked / unlocked, every light switch toggled / back, blackout, breaker, blackout, forced power-on, lock-out on / off, clock rolled over to 11:00 PM, enemy mutex CULT / IDLE, **after the resume** (the snapshot brought the door, 2 switches and the blackout), restored, threats activated, final; kill-switch audit: 7 `ThreatsNowActivated` handlers skipped, no threat timer armed after `ManuallyActivateThreats`, then every scheduler window forced to elapse and `PlayerSpawnedToDeadDrop` called: hitman, cult, doll maker and breather starts all skipped, enemy mutex and power still the host's, no hack, the clock did not tick by itself; 29 mirror actions, 0 errors, nothing missing, 0 enemy-mutex corrections, **0 exceptions**; back on the title the save guard is off and the save is `absent -> absent` |
| `soak` 20 min (host) | **pass** | 1248.8 s | threats activated at once and left to the host's own schedulers for 20 min; the guest stayed connected; 1 blackout (the breaker flipped after 10 s), no enemy started (without found keys the hitman and the cult stay unarmed); 0 skipped calls and 0 exceptions on the host |
| `soak` 20 min (guest) | **pass** | 1240.6 s | the guest's world matched the host's at every minute (20 comparisons); **no start method of the guest's own schedulers was even called**; the guest's own 450 s threat activation came and all 7 handlers were skipped; the enemy mutex never differed from the host's (0 frames, 0 corrections); 42 mirror actions, 0 errors, 0 exceptions |
| `soak` 15 min, 4 keys (host) | **pass** | 948.7 s | as above, but the host discovered 4 keys at the start (`-SoakKeys 4`), which arms the hitman and the cult: **real threats ran in the host's world**: the cult (enemy mutex CULT at 508 s, back to IDLE at 568 s) and the hitman (HITMAN from 634 s to the end); the host survived the run, 0 exceptions, 0 skipped calls |
| `soak` 15 min, 4 keys (guest) | **pass** | 940.1 s | the guest's world matched the host's at all 14 minute comparisons and at the end; its enemy mutex followed CULT, IDLE and HITMAN with **0 frames of difference**; no start method of its own schedulers was called; 36 mirror actions, 0 errors, 0 exceptions |
| `save` | **pass** | 4 runs | regression with a real (sentinel) save: `newgame` 40.9 s, `continue` 41.3 s, `pair` 53.9 / 45.4 s; the file is byte-identical after each (the guest now also runs the kill-switch) |
| `steam` | **pass** | 14.9 s | regression of M11 (lobby, data check, leave, refused join), hook audit 73/73 |

All game processes started by the runs were closed by the script (checked with `tasklist`).

The 20-minute soak ran on the code of `9504371` deployed just before the version bump (version string 0.2.0, nothing
else differs); the other runs above were on a build close to `0f28225` that the review could not match byte for byte
with `HEAD` (review M2-1). They are superseded by the re-run below.

### Re-run after the review fixes (11 Oct 2026, on `e802d84`)

Every run below used one DLL: the Release build of `e802d84` (mod 0.3.0), SHA-256
`ede01a832475ceeed577bb609b757300aaa555ab28fff011d83866fc1ddff4b3`; the deployed copy and the build output were
compared with `sha256sum`, all later runs used `-NoDeploy`. `dotnet test`: **148 passed, 0 failed** (142 + 6 new for
review M2-4: an hour above 23, a minute above 59 or an unknown enemy state in a snapshot, a clock or an enemy message
is a protocol error).

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `mirror` (host) | **pass** | 77.8 s | as above, plus two steps in a blackout: one switch (`-669986969`) toggled while the power stays off, then toggled back; 0 skipped calls, 0 exceptions; 2 snapshots, 30 deltas |
| `mirror` (guest) | **pass** | 69.5 s | as above, plus **review M2-3**: the kill-switch is already on while the guest's world loads (`mirror_world_while_loading`); **review M2-2**: after each blackout step the guest matched with one quiet power cycle, 0 new action errors and exceptions, power off and **no lamp lit**, the computer hook and the 2 other blackout-locked colliders locked as before (the 5 light-switch hooks are also blackout-locked colliders, see R13); 40 mirror actions, 0 errors, 0 exceptions, save `absent -> absent` |
| `soak` 20 min, 4 keys (host) | **pass** | 1249.0 s | real threats in the host's world: cult (CULT at 526 s, IDLE at 586 s), hitman (HITMAN from 824 s to the end); no blackout this run; 47 deltas, 0 skipped calls, 0 exceptions |
| `soak` 20 min, 4 keys (guest) | **pass** | 1240.3 s | the guest's world matched the host's at all 19 minute comparisons and at the end; its enemy mutex followed with **0 frames of difference**; no start method of its own schedulers was called; 46 mirror actions, 0 errors, 0 exceptions. This is the done-when line literally (20 minutes with real threats, review I-2) |
| `load` | **pass** | 9.3 s | hook audit 73/73 |
| `pair` | **pass** | 54.2 / 45.6 s | regression of M1 |
| `steam` | **pass** | 14.9 s | regression of M11, hook audit 73/73 |
| `save` | **pass** | 4 runs | `makesave` 17.0 s, `newgame` 40.8 s, `continue` 41.3 s, `pair` 53.9 / 45.5 s; the sentinel save byte-identical after each, removed at the end |

All game processes started by the runs were closed by the script (checked with `tasklist`). Not reproduced in the
game: a guest session lost while its world loads (M2-3); the smoke shows the flag is on during the load, which is
what keeps such a world without threats.

### Human test checklist (owner + friend)

Not run yet. Both PCs on mod 0.3.0 (the zip from `tools\package.ps1`), Steam or Direct IP as in M11/M1. Press **F9**
on both PCs to see the mirror overlay. Note the time of anything odd (logs: `BepInEx\wttg2mp\log-<pid>.txt`).

**Before**
- [ ] Friend: note whether **Continue** is available on the title screen.

**Doors, lights, clock**
- [ ] Owner starts a New Game, the friend follows. Friend's F9 overlay: "mirror world", a snapshot, pending 0,
      errors 0. Owner's overlay: "sending".
- [ ] Owner opens the main door and walks away so it closes by itself: the friend sees (and hears) it open and close.
- [ ] Owner locks the main door (right click), then unlocks it: the friend sees the lock turn both times.
- [ ] Owner opens the bathroom and balcony doors: same on the friend's screen.
- [ ] Owner switches each room's lights off and on: the friend's rooms go dark and light with them.
- [ ] Both look at a clock (wall clock or the PC): same time, also a few minutes later.

**Blackout and breaker** (threats start about 7.5 minutes into the game, or when the owner finds the first key)
- [ ] At the owner's first blackout the friend's lights go out at the same moment (with the outage sound).
- [ ] Owner flips the breaker: the friend hears the breaker and the lights come back.
- [ ] (If it happens) a light switch the owner can use during a blackout (one used just before the power went out):
      the friend's room stays dark, and after the breaker the friend's lights match the owner's switches.

**Reconnect**
- [ ] Friend switches the network off for ~20 s. Meanwhile the owner opens the main door and switches a room's light
      off. Network back: within a few seconds of reconnecting, the friend's world shows the door open and that room
      dark.

**No threats on the friend's side** (play at least 20 minutes after threats started; the owner plays normally,
finds keys)
- [ ] The friend never sees a blackout the owner does not have, and the friend's clock never runs ahead of the owner's.
- [ ] The friend's game never ends on its own (no death, no time's up): it only returns to the title when the
      owner's does. (Enemies are not shown on the friend's side yet; that is M4.)
- [ ] Friend's overlay at the end: errors 0, enemy corrections 0.

**Known limitation (R15)**
- [ ] Friend opens a door or switches a light itself: it changes only the friend's world; when the owner uses the
      same door or switch, the friend's world follows the owner again.

**End**
- [ ] Friend: Disconnect; **Continue** on the title is exactly as before the test.

Result: ____ (date, who, pass/fail per line, notes)

## M11 - Steam P2P transport, Steam lobby and invites, package (11 Oct 2026)

Setup: as M1 below, mod 0.2.0, Steam client running and signed in on the test PC. Only one Steam account is
available here, so no automated run can open a real P2P connection (one account cannot connect to itself, and a
second process cannot sign in to Steam twice). The transport logic is covered by unit tests over an in-memory P2P
network; the Steam API calls by the `steam` smoke; the real connection by the human checklist below.

### Unit tests

`dotnet test`: **108 passed, 0 failed** (78 from M1 plus 30 new). New: P2P transport over an in-memory network
(connect/accept and 1000 messages in order both ways; a message 3 chunks long split and reassembled; host ignores
peers outside its lobby and the guest's connect times out; guest ignores a forged Close from a stranger; "not hosting"
answer; connect timeout to an offline host; bad peer id and self refused at once; Disconnect reaches the peer with its
reason after the data sent before it; a restarted guest replaces its old connection; data on an unknown connection
gets a Close so a restarted host is noticed at once; an oversized frame is a protocol error; wrong magic/version
refused; a Steam session failure closes the connection; Close tells the peer; a full HostSession/GuestSession
handshake, silence on both sides, and resume with the token over P2P), allowlist decisions (expected peer, unknown
peer, id 0, self, revoke/clear), SteamID parsing, lobby data check (same mod and build ok; non-mod lobby, protocol
major mismatch, missing protocol, build mismatch, empty build on either side, mode mismatch refused with a clear
message; build ids compare case-insensitively; other mod version with the same protocol only warns) and
`+connect_lobby` parsing (two-argument form, `=` form, rich-presence string, absent/broken/zero).

After the review fix P2P-1 (`05ecf60`): **112 passed, 0 failed** (4 new: a member kept for a resume stays allowed until
released; a kept member that enters again is not released, a never-allowed one is not kept; a guest that dropped off
the lobby during an outage resumes over P2P when kept, and stays "reconnecting" when revoked, which was the bug).

### Smoke runs (real game, no human), all on the same build (the step-5 commit)

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `steam` | **pass** | 15.1 s | started with `SteamAppId` set (as Steam does), plugin loaded, title detected, **`SteamManager.Initialized` true**, user signed in, **Steam tab is the default tab**; **Host via Steam** creates the lobby (state Hosting in 0.25 s), session hosts over Steam, lobby id is a lobby, 1 member / limit 2, owner is us, the lobby data passes the guest's check (proto 1, mod 0.2.0, build `92d04715-...`) and is refused for another build with the clear message; the transport allows nobody yet; **Stop hosting leaves the lobby**, no Steam transport left; joining the now deleted lobby is refused with "the lobby no longer exists (the host stopped hosting)". Hook audit 22/22, overlay disabled (not started by the Steam client), app id 720250 |
| `load` | **pass** | 10.1 s | as M1 plus: hook audit 22/22 (new: `SteamManager.s_instance`); started without Steam, **the window opens on the Direct IP / Tailscale tab** and the Steam tab explains why Steam is unavailable |
| `pair` | **pass** | 53.4 / 45.8 s | regression of the TCP path after the `MpSession` transport refactor (two instances, Direct IP on 127.0.0.1): all 25 host and guest checks as in M1; guest joined, followed the host into its game, isolated world, ghosts render (7183 / 5860 px), RTT 9 / 6 ms |

All game processes started by the runs were closed by the script (checked with `tasklist`).

Re-run after the review fix P2P-1 on `05ecf60` (11 Oct 2026): `steam` **pass** (16.9 s, all 18 checks as above, hook
audit 22/22), `pair` **pass** (54.0 / 47.5 s). All game processes closed (`tasklist` shows no `WTTG2.exe`). The fix
itself (a lobby "Disconnected" during a resume) needs two accounts: see the 60 s outage line in the checklist.

Package: `tools/package.ps1` built `dist/WTTG2MP-0.2.0.zip` with exactly `BepInEx/plugins/WTTG2MP/WTTG2MP.dll` and
`WTTG2MP-README.txt`; unzipping it gives that layout; no user name or profile path in the DLL.

### Human test checklist (owner + friend over Steam, two Steam accounts that are friends)

Not run yet. Both PCs: same game version; BepInEx 5 x64; the friend installs from `dist\WTTG2MP-0.2.0.zip` following
only its `WTTG2MP-README.txt` (this also tests the package); the owner deploys the same build. **Both start the game
from Steam.** Tick each line and note the time of anything odd (logs: `BepInEx\wttg2mp\log-<pid>.txt`, lines start with
`steam:`).

**Before**
- [ ] Friend: on the title screen, note whether **Continue** is available.
- [ ] Both: F8 panel on the title shows the **Steam** tab first, "Signed in to Steam as <name>".

**Invite through the overlay (game running on both)**
- [ ] Owner: **Host via Steam**: "Steam lobby open (1/2 players, friends only)".
- [ ] Owner: **Invite friend (Steam overlay)**: the overlay invite dialog opens; invite the friend.
- [ ] Friend: accept the invite in Steam (chat or overlay) while on the title screen: the friend joins by itself;
      both panels show the other's name and an RTT with "(Steam)" (write it down: ____ ms). Owner: "2/2 players".
- [ ] Owner: New Game: the friend's game follows; both see the other's ghost and it moves smoothly.
- [ ] Friend: **Leave to title**; owner's panel shows the friend gone and the lobby back to 1/2.

**Invite while the friend's game is closed (+connect_lobby)**
- [ ] Friend: quit the game. Owner: invite again from the in-mod friends list (**Invite** next to the friend's name;
      friends not in WTTG2 appear with "also friends not in WTTG2").
- [ ] Friend: accept the invite in the Steam chat: Steam starts the game; on the title screen the friend joins by
      itself (log: `started with +connect_lobby`).

**Join from the friends list**
- [ ] Friend: Disconnect. Friend's Steam tab lists the owner as "(hosting)" with **Join**: click it: joined.
- [ ] Friend, while in a game as guest: owner sends another invite: the friend's panel shows "Invite: ..." and
      "Go to the title screen" (no surprise join mid-game). **Dismiss** removes it.

**Refusals**
- [ ] Owner: Stop hosting. Friend: click Join on a stale entry (or accept the old invite): "the lobby no longer
      exists".
- [ ] Optional (needs a third account or a different mod build): a guest with another game build is refused with
      "the game builds differ" before any connection.

**Disconnect / reconnect**
- [ ] Friend disables the network for ~20 s mid-game: "Connection lost - reconnecting..." within ~5 s; network back:
      reconnects by itself (Steam may take a few seconds to re-route).
- [ ] Friend disables the network for ~60 s mid-game (long enough for Steam to drop the friend from the lobby: the
      owner's log shows `lobby member ... left (k_EChatMemberStateChangeDisconnected)` and `kept allowed while its slot
      is held`): network back within the 2 min: the friend resumes by itself (review P2P-1 retest). Owner's panel
      shows 1/2 players afterwards (the friend is no longer in the lobby; expected).
- [ ] Friend closes the game (Alt-F4) mid-game and starts it from Steam again: joins again from the friends list
      (or a new invite); the ghosts move again at once.
- [ ] Owner quits the game (Alt-F4) on the title while hosting: the friend's panel says the host ended the session.

**Fallback**
- [ ] One player starts WTTG2.exe directly (not from Steam): the panel opens on **Direct IP / Tailscale** and the Steam
      tab says Steam is not available. (Then start from Steam again.)

**End**
- [ ] Friend: Disconnect and check the title: **Continue** is exactly as before the test.

Result: ____ (date, who, pass/fail per line, RTT, relay or direct if known, notes)

## M1 - Networking core, lobby, ghost (10-11 Oct 2026)

Setup: Windows 11, Welcome to the Game II (Steam, game build id `92d04715-079c-4ec0-8f92-c68fa75ccbf8`),
Unity 2018.2.18f1, BepInEx 5.4.23.5 x64, mod 0.1.0, .NET SDK 10.0.401. Steam client running. The test PC has no
`WTTG2.gd` save of its own; the `save` scenario creates a temporary one (see below).

### Unit tests

`dotnet test` on `0e09a82`: **78 passed, 0 failed** (codec round trip of every M1 message, framing with 1-byte chunks /
coalesced frames / oversize and zero-length rejection, handshake matrix incl. proto-major and build-id mismatch and an
empty build id on either side, wrong password, second guest, resume and lost-slot takeover, heartbeat timeout and RTT,
resume token accept/expire, guest reconnect with its token, interpolation with yaw wrap, teleport/dead-drop snap and
a restarted sender, address parsing, TCP loopback: 1000 messages in order both ways, flush-before-close, Bye on host
stop, resume after a dropped socket, garbage bytes).

### Smoke runs (real game, no human), after the review fixes, on `0e09a82` (11 Oct 2026)

Durations are `duration_s` from the JSON results.

| Scenario | Result | Time | Checks |
|---|---|---|---|
| `load` | **pass** | 10.6 s | plugin loaded; hook audit 21/21 resolved and patched; `wttg2mp.cfg` written; `runInBackground`; title screen detected; lobby shown on the title |
| `newgame` | **pass** | 41.6 s | auto New Game (isolated, no "are you sure"); `TheGameIsLive` after 21.4 s; `ContinuedGame` false in the world; ghost renders (5562 px in a 256x256 probe, `Unlit/Color`); ghost has no collider/camera/listener/CharacterController and is on `Ignore Raycast`; direct `WriteData`/`ClearGameData` calls blocked; save `absent -> absent` (no save present, `-mp-nosave`) |
| `pair` (host) | **pass** | 52.0 s | hosting on 26950; guest joined; host New Game; host live; guest sent Ready; ghost receives AvatarState and renders (7183 px); RTT 9 ms; host runs with `-mp-nosave` |
| `pair` (guest) | **pass** | 44.7 s | joined; save guard active in the session; followed the host into its game automatically; live; isolated world, `ContinuedGame` false; pause blocked; ghost receives AvatarState and renders (7103 px); direct `WriteData`/`ClearGameData` blocked; after leaving the session still guarded; back on the title: guard off, Continue as before, save `absent -> absent` (guard calls verified, no save present) |
| `save` | **pass** | 4 runs | with a real save file, see below |

`save` (`tools/smoke.ps1 -Scenario save`, review M1-2): no save on the PC, so `makesave` (17.1 s) wrote a sentinel
`WTTG2.gd` with the game's own `DataManager.WriteData()` (904 bytes, an empty save; `WriteData` needs `PLAYER_STATE`
other than `BUSY`, so the step lifts it for that call). Then, all **without** `-mp-nosave` except the pair host:

| Step | Result | Time | Save-specific checks |
|---|---|---|---|
| `newgame` | **pass** | 41.7 s | isolated auto New Game, `ContinuedGame` false in the world, file byte-identical (SHA-256 + timestamp, checked by the plugin and by the script) |
| `continue` | **pass** | 43.3 s | Continue available on the title; a guest session is active (retrying a port nobody listens on) and the title's own Continue handler is called: the `TitleManager.loadGame` prefix isolates the world (log: `isolated world (loadGame while guest)`), `ContinuedGame` false, live after 22.9 s, `WriteData`/`ClearGameData` blocked, still guarded after leaving the session; back on the title the guard is off, Continue is available again (`True -> True`), file byte-identical |
| `pair` | **pass** | 51.1 / 46.2 s | as above; the guest (real save present) is isolated, back on the title Continue is `True -> True`, file byte-identical |

At the end the sentinel save was removed (the PC is back to "no save"). With an existing save the script keeps a
backup in `BepInEx\wttg2mp\save-backup\` and restores it in a `finally` block.

All game processes started by the runs were closed by the script (checked with `tasklist`).

Runtime facts dumped by `newgame` are recorded in `docs/decisions.md` (R7). Findings that changed the plan: the game
forces a single running instance (R1, worked around for local two-instance tests).

History of this chunk's smoke runs: the first `newgame` run found the ghost's body and head were not parented to the
ghost root (wrong layer, would leak on destroy) - fixed; the first `pair` run failed because the second `WTTG2.exe`
quit at once (single-instance lock) - fixed with `-mp-allow-second-instance`; the first `save` run failed in
`makesave` because `WriteData` is a no-op while `PLAYER_STATE` is `BUSY` (it is on the title) - fixed in the smoke
step. The pre-review results (10 Oct, `load` 13.8 s on `1e656dd`, the others on the build before it) are superseded
by the table above.

### Human test checklist (owner + friend over Tailscale)

Not run yet. Both PCs: same game version, BepInEx 5 and the same `WTTG2MP.dll` installed (README sections 2-3),
Tailscale connected (README section 4). Tick each line and note anything odd (with the time, so the logs in
`BepInEx\wttg2mp\` can be matched).

**Before**
- [ ] Friend: on the title screen, note whether **Continue** is available (it should be the same after the test).
- [ ] Both: the WTTG2 Multiplayer panel shows on the title screen; F8 hides and shows it.

**Connect**
- [ ] Owner: Host on port 26950 with a password. If Windows asks about the firewall, allow it.
- [ ] Friend: Join `<owner's 100.x.y.z>:26950` with a **wrong** password: the panel says "wrong password".
- [ ] Friend: Join with the right password: both panels show the other's name and an RTT (write it down: ____ ms).
- [ ] Owner: **Stop hosting**, then **Host** again on the same port: hosting starts (no "could not listen on port");
      the friend joins again with the right password.

**Into the game**
- [ ] Owner: New Game (normal). The friend's game starts on its own within a few seconds and loads the apartment.
- [ ] Both see the other as a light-blue ghost with the name label (at the start both sit at the desk).
- [ ] Both walk around the apartment, bathroom and hallway: the ghost follows smoothly, turns with the head, ducks
      when the player ducks. Sit at the desk / use the PC: the ghost sits in the chair.
- [ ] Turn the flashlight on (if picked up): the other sees a light beam from the ghost's head.
- [ ] Hide (wardrobe/shower, if available): the hidden player's ghost disappears and comes back afterwards.
- [ ] Friend presses Esc: no pause, the mod panel opens; Esc again closes it and the controls work again. Open it
      again and click **Close menu**: same result.
- [ ] Owner presses Esc (pause): the friend sees "Host paused the game"; unpause: the message goes away.

**Disconnect / reconnect**
- [ ] Friend runs `tailscale down` (or pulls the network cable) for ~20 s: within ~5 s the friend's game shows
      "Connection lost - reconnecting...", the owner's panel shows the slot being held. `tailscale up` again: it
      reconnects by itself, ghosts move again.
- [ ] Friend closes the game completely (Alt-F4) and starts it again, then joins from the title: accepted at once
      (no "already has a guest"), the friend's game follows the owner into a new game. **Both ghosts move again
      right away** (retest of review M1-1: before the fix the owner saw the friend's ghost frozen at its old spot).
- [ ] Friend: **Leave to title** in the mod panel (Esc): the friend's game returns to the title and the owner's panel
      shows the friend gone. Join again for the next lines.

**End**
- [ ] Owner: Esc, exit to main menu: the friend's game returns to the title by itself about 2 s later, and the
      friend's panel does **not** show "connection lost" around that moment (review m-7).
- [ ] Owner (on the title, still hosting): close the game with Alt-F4: the friend's panel says the host ended the
      session, not "connection lost - reconnecting" (review m-4).
- [ ] Friend: Disconnect, then check the title screen: **Continue** is exactly as before the test (and if a single
      player run existed, Continue still loads it).
- [ ] Keep each session under ~7 minutes: in M1 each world still runs its own threats after 7.5 minutes.

Result: ____ (date, who, pass/fail per line, RTT, notes)
