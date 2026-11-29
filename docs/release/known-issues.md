# Known issues (mod 0.15.2)

Plain and honest, based on `docs/playtests.md` and `docs/decisions.md` as of the 0.15.2 release. **This is a beta: bugs are
possible.** Please report them on the GitHub Issues page with `BepInEx\LogOutput.log` (section 4).

## 1. What has and has not been tested

- **People.** The mod has been played by **two people**: the author and one friend, over the internet, on a few evenings in
  October 2026 (modes Operator and Guard). Their reports fixed real bugs (deliveries that never reached the guard, voice chat that
  Lucas could hear, the key count). **Hardly anyone else has played it yet.**
- **The written human checklists** in `docs/playtests.md` (one per mode) are **not ticked off**. Treat every mode as "works in
  automatic tests and, for the older modes, in a few real nights", not as "fully played".
- **Hacker vs Hacker (mode D, 0.15)** was built and tested by automatic runs only (both death rules, the knock-out, every attack,
  the coin guard, the police tip-off). Its human checklist is unplayed, and its **balance** (attack prices, the knock-out penalty,
  the game's own threats at 70 %, the warning sign before a deadly attack) is untested by people. Every number is a `[Versus]`
  setting in the host's `wttg2mp.cfg`.
- **Mode Director (B)** and the **robot director (AUTO)** were built after the last long human sessions. Their rules are covered by
  unit tests and automatic game runs. Their *feel* (budget speed, the "You feel watched..." cue) is not confirmed by people.
- **The Assistant window (F6)** was checked by automatic runs and screenshots. Its human checks are still open.
- **Automatic tests** ("smoke tests") start the real game with **two windows on one PC** over a loopback connection. They pass on
  this build (937 unit tests pass too). They do **not** prove that the mod works on a bad internet link, on other PCs or on other
  graphics cards.
- **One PC type.** Everything was built and tested on one Windows 11 PC. Other Windows versions, other GPUs and low-end PCs are
  untested. The operator console costs about 0.3-0.5 ms per frame there; a slow PC may feel more.
- **Steam connection.** The code path is tested by automatic runs (a real Steam lobby is created and checked, one account); a
  signed-off test with two Steam accounts is not recorded. Not tested at all: Family Sharing, strict NAT or firewall cases, Steam Deck, Linux/Proton.
- **Direct IP over Tailscale** works but is the less tested path. Its password is a plain hash sent without encryption: only use
  it inside a VPN such as Tailscale.
- **A long night.** The longest automatic run is 20 minutes. Full nights of several hours were only played by hand, and not in
  every mode.

## 2. Things that can break

- **Game updates.** The mod hooks the game's own code (hundreds of hooks, checked at start). A game update can break some of them.
  Both players need the **same game build**; the mod refuses to connect otherwise. If a hook is missing after an update, a feature
  may stop working and the log says which.
- **Mod versions.** Both players should use the **same mod version**. A protocol that is too old for the chosen mode is refused
  with a message (mode D needs 0.15.1 or later on both PCs).
- **One rare native crash.** In an automatic run the guest's game once died about 5 s after a "light back in a blackout" step (an
  exception inside Unity, nothing in the mod log). It never came back in later runs. The cause is unknown.
- **Startup flake.** In automatic runs a game window sometimes dies in the splash screen. A second start works.
- **Antivirus.** BepInEx's loader (`winhttp.dll`) is sometimes flagged by antivirus tools. The mod's installer is a plain `.bat`
  and `.ps1` script that downloads BepInEx from its official GitHub release. Read it before you run it.

## 3. Limits by design

- **The host's game is the real game** (all modes except Hacker vs Hacker). The guest's world mirrors the host's and runs no threats
  of its own. If the host quits, the session ends.
- **The guest cannot pause.** Esc opens the mod panel. When the host pauses, the guest sees "Host paused the game". In Hacker vs
  Hacker either player's Esc pauses both games, and only the one who paused can resume.
- **Two players only.** One host and one guest.
- **Guard mode:** the guard's clicks are requests. Expect a short delay (about 10 ms on a home network plus the door's animation).
  The guard sees the boxes and motion sensors, but not the remote VPN, the police scanner or the floppy a box holds. When the cult
  comes for the guard, the hacker does not see the figure (a message says it came). After a guard's death the guard's world reloads
  and the guard stands in the lobby after about 40 s.
- **Ghost test only:** if the guest opens a door or a switch by itself, only the guest's world changes until the host uses it.
- **Guest death:** in some modes the guest's game goes back to the title and, while still connected, is sent into a new game again.
  Use **Disconnect** to stop it.
- **Hacker vs Hacker:** nothing is saved in a race. If one game closes, the race ends with "no result", and that end card has no
  numbers for the rival's world. Cheats and anomalies are off. An attack answer that arrives after the window's timeout settles
  nothing (the price was already given back).
- **Cheats:** there is **no god mode** and no police-raid cheat. Both would leave the game in a broken state. Cheats are off in
  Director and Hacker vs Hacker.
- **Anomalies** exist only on the operator's cameras. The hacker's world never changes.
- **Cameras:** 24 cameras, in the game's built corridors only (floors 1, 3, 5, 6, 8 and 10; no elevator car). Floors 2, 4, 7 and 9
  were never built in the game.
- **Assistant window:** the list of cracked wifi passwords lasts only until the game is closed, and a password typed in by hand is
  not listed. For a guest of Operator, Director or Guard the keys, sites and wifi tabs point to the console or the hacker feed.
- **Player model:** it is built at runtime from the game's own character. If that fails (a game update), a light-blue ghost shows
  instead.
- **The game's microphone check** is off in every session (so voice chat is safe). The host can switch it on.
- **Language:** English only.
- **Not built:** a symmetric co-op mode (both players as hackers in one world) is planned but not in this release.

## 4. How to report a problem

Open an issue on GitHub with: mod version, game version, mode, what you did, and `BepInEx\LogOutput.log` plus the files in
`BepInEx\wttg2mp\` (logs are named `log-<number>.txt`). Look through the logs for personal data first (they can hold your Steam
name and lobby information) and remove it before you post them.
