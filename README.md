# WTTG2 Multiplayer: Night Shift

> Not related to the other "WTTG2 Multiplayer" co-op mod by CringyG / RaiiNz (up to four players in one shared run). Night Shift is a separate project with asymmetric roles.

A free, unofficial fan mod that lets **two people play Welcome to the Game II together** over Steam. One of you is the
hacker at the PC, as in the normal game. The other one watches the cameras, walks the building as a guard, sends the
game's own threats as the director, or races you as a second hacker in an apartment of their own.

Version **0.15.2**, a BepInEx 5 plugin. MIT licence. Made by Lovkar.

> **Beta: bugs are possible.** The mod has been played by very few people so far. Most of it is covered by unit tests and
> by automatic runs of the real game, but not by many players on many PCs. If something goes wrong, please open an issue
> on the [GitHub Issues page](../../issues) and attach `BepInEx\LogOutput.log` from your game folder (see
> [Reporting a bug](#reporting-a-bug)).

**Not affiliated with Reflect Studios.** This repository and the mod's downloads contain **no game files**: no game code,
DLLs, models, textures, sounds or fonts. You need your own copy of the game.

## Contents

- [The modes](#the-modes)
- [Also in the mod](#also-in-the-mod)
- [Requirements](#requirements)
- [Install](#install)
- [Host and join over Steam](#host-and-join-over-steam)
- [Keys](#keys)
- [Known issues](#known-issues)
- [Reporting a bug](#reporting-a-bug)
- [Troubleshooting](#troubleshooting)
- [Credits](#credits)
- [Support](#support)
- [Building from source](#building-from-source)

## The modes

The host picks the mode in the F8 panel before hosting. Over Steam the guest follows the host's mode by itself. In every
mode except Hacker vs Hacker the host's game is the real one: the guest's world mirrors it (doors, locks, lights,
blackouts, the breaker, the clock) and runs no threats of its own. The guest's own single-player save is never written
or deleted.

### E: Operator

The guest has no body and runs a **security console**:

- **24 cameras** on three pages (the apartment, every built floor and the stairwell, the lobby, balcony, maintenance room
  and the dead drop alley), with a CCTV look: REC, time stamp, scanlines, "NO SIGNAL" in a blackout.
- **Infrared night vision**: a camera whose area is dark but powered switches to a grainy grey-green IR picture by itself.
- **Building map**: the building from the side with every camera, the hacker, the enemies the cameras could see and the
  motion sensors.
- **The hacker's PC**: the open site and the last visits, the timed deep-web sites (open now, when they close or open),
  keys found, DOS coins, the wifi network and the **police trace countdown**.
- **Remote actions**, applied by the host's game: lights per room, lock, unlock or close the main door, cut the power or
  switch the breaker on, a fake knock, and a ping that warns the hacker.
- The enemies of the host's world (Lucas, the cult, the doll maker, the police, the breather) appear on the cameras with
  their sounds. Nothing can hurt the operator. The hacker's face is blurred on every camera picture, like real CCTV.
- **Operator + anomalies** (optional variant): spot what is wrong in the pictures (something missing, moved, extra, a
  lamp dead or odd, a door ajar, a camera fault, a dark figure, an impossible pose) and report it. Unreported anomalies
  drain the signal; at zero a real threat comes for the hacker. Three presets (Calm, Normal, Hard), an optional coin
  reward and a score card. Anomalies exist only on the operator's cameras.

### A: Hacker + Guard

The guest walks the building as the **guard**, with a body of their own. Doors, light switches and the breaker work as in
the game, but each click is carried out by the host's game. The guard fetches the drone's boxes at the dead drop, carries
and places the motion sensors and the doll maker's marker, and reads a live **hacker feed** of what happens on the PC
(F7 hides it). The threats can hunt the guard too: the cult may pick the guard, Lucas kills a guard he finds while he
searches, the breather can wait at the dead drop. A dead guard watches the cameras for 60 seconds and respawns in the
lobby (the host can make a guard death end the run instead).

### B: Director

The guest is the **antagonist**. They get the operator's console, but instead of helping buttons a **threat deck** of the
game's own threats, bought with points: knock, message, false police alert, virus, blackout, hacker attack, police trace,
breather, cult, Lucas, doll maker, wake the building. A card fires now or as a **trap** (at the PC, away from it, outside
the apartment, in the bathroom, online...). Fair-play rules keep every night survivable: only scares in the first two
minutes, one threat at a time, rest after a threat, Lucas only once the game armed him, a vague "You feel watched..." cue
before a deadly card, no direct kill. The game's own random threats are paused, so every danger is the director's. A
summary card names the winner. **AUTO**: a **robot director** plays the deck by the same rules when the director has to
step away.

### D: Hacker vs Hacker

A **race**. Each player plays a full night in their **own apartment** on the **same deep web** (the same keys, sites and
wifi networks). Both games count down 3-2-1 and start together; the first to reach the ending wins. A small panel shows
the rival's progress (keys found, game clock, alive, knocked out or finished; F7 hides it). Esc pauses both games.

- **Attacks (F5, "Rival.exe")**: each hacker is also the director of the other. Attacks cost **DOS coins** (the same coins
  that buy your gear) and run in the rival's game under the director's fair-play rules. A deadly attack is announced only
  by a faint sign (a quiet knob sound or a flicker), and sometimes by none.
- **Police tip-off** makes the police roll at the end of the rival's trace more likely; going offline in time still saves
  them.
- **Coin guard**: coins that appear outside the game's own paths (a trainer, a memory editor) are taken back, and both
  players see it.
- The host picks the death rule: **death loses**, or **knocked out** (60 s out, then play on with a penalty). Nothing is
  saved in a race. If a game crashes, the race ends with "no result".

### Ghost test

Both players walk around and see each other. Mainly a connection test.

## Also in the mod

- **Assistant window (F6)**, in every mode, in single player and on the title screen. It fills itself from the game and
  never shows what you could not know yet:
  - **Keys** the game really showed you, with their numbers and hashes, and a copy button.
  - **Sites**: the timed deep-web sites (open or shut, when they change) and the sites you visited; with the shop's key
    cue, sites where it lit up are marked KEY.
  - **Wifi**: your network, the police trace countdown, the passwords you cracked, the skyBREAK steps, and every network
    with its trace time and chance, crack time and best dongle spot.
  - **Tenants** floor by floor, with a search box and the doll maker's targets.
  - **Threats**: how to notice and survive each threat.
  - **Lucas trainer**: tell Lucas's lock pick apart from similar door sounds (the sounds come from your installed game).
  - **Notes**, saved per run in the mod's own folder, never in the game's save.
  - A button that opens the fan web tool WTTG2 Assistant in your browser (see [Credits](#credits)).
- **Cheats (F9)**, optional: the host switches them on for both players before a game, or you switch them on for single
  player. DOS coins, threats on demand, skip time, free deliveries, reveal the next key, "no threats", and with anomalies
  spawn or clear them. Every cheat goes through the game's own systems and both players see it in the log. There is no god
  mode. Cheats are off in Director and Hacker vs Hacker.
- **Players as people**: each player sees the other as a character model built at runtime from your own install, recoloured
  so nobody takes them for an enemy, with a name tag. They walk, run, duck, lean, sit at the desk and type.
- **Voice chat is safe**: in a session the game's own microphone check is off, so Lucas cannot hear your voice chat. The
  host can switch it back on.
- **Your save is safe**: a guest's single-player save is never written or deleted during a session.

## Requirements

- **Your own copy of Welcome to the Game II on Steam**, on both PCs, with **the same game version** (let Steam update it).
  The mod refuses to connect when the game builds differ.
- **Windows** (built and tested on Windows 11, 64-bit).
- **BepInEx 5, x64** (5.4.x, not 6, not x86). The installer downloads BepInEx 5.4.23.5 x64 from its
  [official GitHub release](https://github.com/BepInEx/BepInEx/releases) if it is missing. BepInEx is not bundled.
- **The same mod version on both PCs.**
- **Steam** running and signed in, the two accounts are **Steam friends**, and both start the game **from Steam**.
- Voice chat: use Discord or similar; the mod has no voice chat.

## Install

Do this on **both** PCs.

**With the installer (easiest)**

1. Download `WTTG2MP-0.15.2-installer.zip` from the Releases page and unzip it somewhere (not into the game folder).
2. Double-click **`Install.bat`**. It finds the game through Steam, downloads BepInEx 5 x64 from its official GitHub release
   if BepInEx is missing, and copies the mod. It is a plain `.bat` and `.ps1` script: you can read it before you run it.
3. Start the game from Steam. On the title screen the **WTTG2 Multiplayer: Night Shift** panel appears in the top-left corner. **F8**
   shows or hides it.

**By hand**

1. Download `BepInEx_win_x64_5.4.23.5.zip` from <https://github.com/BepInEx/BepInEx/releases> and unzip it into the game
   folder (Steam, right-click the game, Manage, Browse local files) so that `winhttp.dll`, `doorstop_config.ini` and the
   `BepInEx` folder sit next to `WTTG2.exe`. Start the game once and quit.
2. Unzip `WTTG2MP-0.15.2.zip` into the game folder (merge the `BepInEx` folder). You should have
   `BepInEx\plugins\WTTG2MP\WTTG2MP.dll`.

**Uninstall**: run `Uninstall.bat` from the installer folder, or delete `winhttp.dll`, `doorstop_config.ini` and the
`BepInEx` folder from the game folder. No game file is ever changed.

## Host and join over Steam

**Host** (the hacker; the one whose game is the real one):

1. Start the game from Steam and press **F8** on the title screen.
2. Set your name and pick the **mode** at the top of the panel (and its options, such as anomalies or cheats).
3. Click **Host via Steam**. The panel shows "Steam lobby open (1/2 players, friends only)".
4. Invite your friend: **Invite friend (Steam overlay)**, or **Invite** next to their name in the panel's friends list.
5. When the panel shows 2/2 players, start **New Game** or **Continue** as usual. Your friend's game follows by itself.

**Guest**:

1. Accept the invite in Steam (the chat message, or Shift+Tab in the game). If the game is not running, Steam starts it and
   you join once the title screen is up. Or: F8 on the title screen, **Steam** tab, **Join** next to the host's name.
2. Wait on the title screen. When the host starts a game, yours starts by itself.

Only the two lobby members can connect; no password is needed over Steam. If Steam does not work for you, the panel's
**Direct IP / Tailscale** tab is a fallback (the host opens a TCP port, 26950 by default, to the guest's Tailscale address;
the password there is not encryption, so use it only inside a VPN such as Tailscale).

## Keys

| Key | What it does |
|---|---|
| **F5** | Hacker vs Hacker: opens the attack window "Rival.exe". |
| **F6** | Opens or closes the Assistant window (every mode, single player, title screen). |
| **F7** | Guard: hides or shows the hacker feed. Hacker vs Hacker: hides or shows the rival panel. |
| **F8** | Opens or closes the multiplayer panel (as a guest also Esc). |
| **F9** | Opens the cheat window when cheats are on (the operator gets a CHEATS tab instead). |

Operator console: **1-9** cameras, **PageUp/PageDown** pages, **M** map or hacker's PC, **R** report an anomaly, **Tab**
reference frame (Calm and Normal). Director deck: **Q-P** cards 1-10, **Enter** send, **Backspace** cancel a trap, **A**
robot director. Extras: **F10** adds your current view as an operator camera, **F11** a debug overlay. Every key can be
changed in `BepInEx\config\wttg2mp.cfg`.

## Known issues

The full list is in [docs/release/known-issues.md](docs/release/known-issues.md). The short version:

- **Little human testing.** The mod has been played by two people (the author and one friend). Hacker vs Hacker
  (0.15), the Director's robot and the newer Assistant tabs were checked by automatic runs only; their balance is untested
  by people. Every number is a setting in the host's `wttg2mp.cfg`.
- **Automatic tests run two game windows on one PC.** Bad internet links, other GPUs, low-end PCs, Steam Deck and
  Linux/Proton are untested.
- **Game updates can break the mod.** It hooks the game's own code. Both players need the same game build.
- **One rare native crash** of a guest's game was seen once in automatic testing and never came back.
- **The guest cannot pause** (except in Hacker vs Hacker, where Esc pauses both games). When the host pauses, the guest
  sees "Host paused the game".
- **Two players only.** One host and one guest.
- **Guard mode:** clicks are requests to the host's game, so you see the result a moment later.
- **The Assistant's cracked wifi passwords** last only until the game is closed.
- **Antivirus tools** sometimes flag BepInEx's loader (`winhttp.dll`). That is BepInEx, not this mod.
- **English only.**

## Reporting a bug

Open an issue on the [GitHub Issues page](../../issues) with:

- the mod version, the game version and the mode;
- what you did and what happened;
- `BepInEx\LogOutput.log` from the game folder (and, if you can, the `log-<number>.txt` files in `BepInEx\wttg2mp\`).

Look through the logs first: they can hold your Steam name and lobby information. Remove anything you do not want to post.

## Troubleshooting

| The panel says | Fix |
|---|---|
| Steam is not available | Start the game from the Steam Play button with Steam signed in. |
| The Steam overlay is off | Invite from the friends list in the panel, or enable the overlay in Steam. |
| the game builds differ | Update the game through Steam on both PCs. |
| mod protocol version differs / needs protocol ... | Use the same mod version on both PCs. |
| the host already has a guest | Only one guest at a time. |
| (no panel at all) | BepInEx is missing or wrong: check `BepInEx\plugins\WTTG2MP\WTTG2MP.dll` and that BepInEx is **5**, **x64**. |

Logs: `BepInEx\LogOutput.log` and `BepInEx\wttg2mp\log-<process id>.txt` in the game folder.

## Credits

- Mod and code by **Lovkar**, [MIT licence](LICENSE).
- [**BepInEx**](https://github.com/BepInEx/BepInEx) (LGPL-2.1), the mod loader, and
  [**HarmonyX**](https://github.com/BepInEx/HarmonyX) (MIT), which BepInEx ships for patching. Both are **linked, not
  bundled**: the installer downloads BepInEx from its official release.
- [**WTTG2 Assistant**](https://fiercethundr.github.io/wttg2-assistant/) by FierceThundr (GPL-3.0), a fan web tool for the
  game, is the **inspiration** for the in-game Assistant window. The window is written from scratch: none of the tool's
  code, texts or data is used. The mod only links to it (a button opens it in your browser); it is **not included**.
- **Welcome to the Game II** is made by Reflect Studios. This mod is **not affiliated with, endorsed by or supported by
  Reflect Studios**. It contains no game files; everything it shows from the game (character models, fonts, sounds) is read
  from your own install while the game runs. The mod is **free**.

## Support

The mod is free and stays free. If you want to support the work:

- Patreon: <https://www.patreon.com/cw/Lovkar>
- Ko-fi: https://ko-fi.com/lovkar

## Building from source

Requirements: Windows, a .NET SDK 8 or newer, and the game with BepInEx 5 installed (the plugin references the game's and
BepInEx's DLLs from your install; they are never copied into the repository).

1. Copy `GamePaths.props.example` to `GamePaths.props` and set `GameDir` to your game folder (gitignored), or set the
   environment variable `WTTG2_GAME_DIR`.
2. `tools\build.ps1 -Test` builds the plugin (`net35`, the game's Mono profile) and runs the unit tests.
3. `tools\deploy.ps1` copies `WTTG2MP.dll` into the game's `BepInEx\plugins\WTTG2MP\`.
4. `tools\package.ps1` builds `dist\WTTG2MP-<version>.zip` (the plugin and `WTTG2MP-README.txt` from
   `tools\friend-readme.txt`); `tools\package-installer.ps1` builds the installer zip from it (`tools\installer\`). BepInEx is
   never bundled. The version comes from `ModVersion` in `Directory.Build.props` and must match `Plugin.Version`.
5. `tools\WTTG2MP-test-2-windows.bat` (or `tools\two-instances.ps1 -Mode operator|guard|director|ghost`) starts a host and
   a guest window on one PC over 127.0.0.1 for a solo test.
6. `tools\smoke.ps1 -Scenario <name>` runs the real game with an automatic test and prints the checks (scenarios and the human
   checklists are described in `docs/playtests.md`).

The unit tests cover the Unity-free Core (`src/WTTG2MP/Core`, rules, protocol, transport, modes) and need no game:
`dotnet test tests/WTTG2MP.Core.Tests`.

Layout: `src/WTTG2MP/Core` (game-independent logic), `src/WTTG2MP/Game` (Unity and Harmony side: patches, modes, UI,
Steam transport), `tests/` (xUnit), `tools/` (build, package, installer, smoke tests). Design notes: `docs/plan.md`
(architecture and build chunks), `docs/decisions.md` (decisions with reasons), `docs/playtests.md` (test results and
checklists), `docs/building-survey.md` (the game world as measured for the cameras). See `docs/README.md` for what is not
in this repository.

Contributions and bug reports are welcome. Please never add game code, decompiled sources, game DLLs or game assets to a
pull request.
