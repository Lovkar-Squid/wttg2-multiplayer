# Decisions and open questions

Key technical decisions for the WTTG2 multiplayer mod, with the reasons, and the questions the owner should
answer. Details are in `docs/plan.md`; game facts are in `docs/code-map.md`.

## Decisions

### D1. Host-authoritative mirror model
The host runs the only real simulation (clock, threat schedulers, random rolls, coins, PC). The guest loads the
same scenes but its schedulers are switched off with Harmony prefixes and its shared state is driven by host
messages. Guest actions on shared state are requests that the host validates and applies.
**Why**: the game is full of local randomness (`UnityEngine.Random`, `Time.time` windows) and a single global enemy
mutex (`EnemyManager.State`); two independent simulations would diverge within minutes. One authority makes every
mode (E, A, B, C) a variation of "which switches are on". Mode D is the exception (D7).

### D2. Victim-local execution for jumpscares
When a threat targets the guest, the host decides it and keeps the enemy mutex, but the sequence runs on the
guest's machine and the guest reports the outcome.
**Why**: every kill sequence takes over the local camera and controller (`*Jumper` classes, `roamController.Ins`,
camera parented to enemy bones). They cannot be driven remotely frame by frame.

### D3. Transport: raw `System.Net.Sockets` TCP behind `ITransport`
**Why**: present in the game's `System.dll`, no extra DLL, reliable and ordered, unit-testable in-process on
loopback, and Tailscale removes the need for NAT punch-through. Two players at ~1 KB/s do not need UDP.
UNET LLAPI was rejected (deprecated, engine-bound, untestable outside Unity); LiteNetLib (an old net35 release) is
the fallback if TCP head-of-line delay is ever noticeable; Steam P2P via the game's own Steamworks.NET
(`SteamNetworking`, present in `Assembly-CSharp-firstpass`) is an optional later transport (M11).
**Update (11 Oct 2026)**: M11 is built and Steam P2P is now the default way to connect; TCP stays as the
"Direct IP / Tailscale" fallback behind the same `ITransport` (R10).

### D4. Hand-rolled binary protocol
Length-prefixed frames (`u32` length, `u8` type, `BinaryWriter` body), message type ranges per subsystem, unknown
types skipped. Handshake checks a magic, protocol major version, the game build (MVID of `Assembly-CSharp`) and an
optional password. Reconnect uses a resume token and a full state snapshot.
**Why**: net35 has no modern serializers; the messages are small and few; the game build check prevents subtle
desyncs after a Steam update on one side only.

### D5. State snapshots instead of event logs
Every continuous piece of shared state is part of a `FullSnapshot`; events only carry changes.
**Why**: one mechanism covers late join, reconnect and guest respawn (the guest reloads the scene and asks for a
snapshot).

### D6. Guest save isolation
While a guest session exists, `DataManager.WriteData` and `ClearGameData` are blocked on the guest and its in-memory
data is replaced by an empty lookup before the game scene loads; the guest's game is started from code (skipping
the "new game" confirmation that deletes the save).
**Why**: the game is permadeath and deletes `WTTG2.gd` on every death and on New Game; the friend's own run must
never be affected by joining.

### D7. Mode D runs two full simulations
In Hacker vs Hacker each player is the authority of their own world; only progress and sabotage events cross the
network. Saves are locked on both sides for the session.
**Why**: there is nothing to mirror (separate apartments), and sabotage maps onto public methods or private
scheduler fields of the receiver's own managers.

### D8. One plugin assembly, Core folder without Unity
`WTTG2MP.dll` (net35) contains everything. `Core/` (protocol, transport, session, rules, interpolation) must not
reference Unity or the game; the net48 test project compiles those files as linked sources, so a leak breaks the
test build.
**Why**: one DLL is easiest to install for the friend; the rules and networking are where most logic bugs will be
and they can be tested without the game.

### D9. Game DLLs referenced from the local install only
`GamePaths.props` (gitignored) or `WTTG2_GAME_DIR` points at the install; references use `Private=false`; BepInEx
and HarmonyX come from the install's `BepInEx/core`. The build targets net35 via the
`Microsoft.NETFramework.ReferenceAssemblies` package with the installed .NET SDK (8/9/10 are present).
**Why**: CLAUDE.md forbids committing game DLLs or user paths.

### D10. IMGUI for all mod UI
Lobby, operator console, feed, director and versus panels use `OnGUI`.
**Why**: no asset bundles needed (we must not ship game assets and do not want to build our own Unity project),
works on Unity 2018 Mono, good enough for tool-like panels. Camera feeds are `RenderTexture`s drawn with
`GUI.DrawTexture`.
**Superseded (11 Oct 2026, 0.8.0)**: all mod UI is now uGUI built from code (R42-R47). The reason for IMGUI (no asset
bundles) holds for uGUI too: the game ships `UnityEngine.UI`, and every sprite and icon is drawn from code.

### D11. Ghost avatar built from primitives
A capsule + head + name label, no collider, no camera, layer "Ignore Raycast".
**Why**: the player prefab carries cameras, UI and singletons and must not be cloned; game models must not be
shipped. (Instantiating an existing game model at runtime from the user's own install would be allowed by the
rules and is a possible later cosmetic option.)
**Update (12 Oct 2026, 0.10.0)**: done: the other player is the game's Adam model, copied inert at runtime and recoloured
per player (R84-R86); this ghost is the fallback when no model can be built.

### D12. A hook audit and a smoke runner inside the plugin
All Harmony targets live in one table checked at startup; a command-line smoke runner (`-mp-smoke=<scenario>`)
exercises each chunk in the real game and writes a JSON result, including two-instance scenarios on one PC.
**Why**: much of the game's behaviour is wired in scenes and animation events that the decompile cannot show;
runtime checks are the only way an unattended agent can verify its work.

### D13. Installing BepInEx into the owner's game folder for tests
M1 installs BepInEx 5 (x64) and the mod into the Steam install. This is additive (`winhttp.dll`,
`doorstop_config.ini`, `BepInEx/`), no game file is modified, and removing those three items restores the game.
CLAUDE.md allows this when a step says it installs the mod for a test; M1 is that step.

### D14. Pause in multiplayer
The guest cannot pause (Esc opens the mod menu); the host's pause works and shows a "host paused" overlay on the
guest. A dropped guest does not pause the host's game by default.
**Why**: the game pauses by `Time.timeScale = 0`, which would freeze one side only.

### D15. Default co-op rules for mode A (summary; full table in plan M6)
Lucas (the Hitman) comes for the hacker; the guard dies if caught exposed in the room he searches (the hacker's room,
owner answers 12 Oct 2026) or in a hallway ambush. The Noir (the cult) pick a target player per spawn. Police end the run for both. The Breather hunts
whoever is at the dead drop. The Doll Maker targets the hacker, the guard may place the marker. Guard death = 60 s in
the operator console, then respawn in the lobby. Hacker death ends the run.
Note: the decompiled code never names "Lucas" or "Noir"; this plan maps Lucas to the Hitman (`HitManManager`,
`HitmanBehaviour`) and the Noir to the cult (`CultManager`, `CultMaleBehaviour`/`CultFemaleBehaviour`), as in the
game's lore.

## Open questions for the owner

1. **Host save**: should the host's normal save (and permadeath wipe) stay active in multiplayer, or should
   multiplayer runs never touch the host's single-player save either (both saves locked, no Continue for MP runs)?
   Default in the plan: host saves as in single player.
2. **Guard death rule (mode A)**: "guard down, 60 s operator view, respawn in the lobby" (default) or "any death ends
   the run" or something in between (e.g. respawn costs DOS coins)?
3. **Who do Lucas and the Noir hunt?** Confirm the default table (plan M6), especially: may the cult target the
   guard 50/50, and should the guard be able to delay Lucas at the door?
4. **Operator powers (mode E)**: which remote actions do you want at first: lights per room, main-door lock/close,
   ping the hacker? Anything else (breaker, hallway lights, fake knock to lure)? Should the operator have free
   "virtual" motion sensors, or only see the ones the hacker bought and placed?
5. **Camera positions (mode E)**: are main room, bathroom, outside the main door (floor 10 hall), stairwell, lobby
   and dead-drop room the right six feeds? Should feeds have limits (e.g. cameras go dark in a blackout)?
6. **Disconnect behaviour**: keep the host's game running while the guest reconnects (default), or freeze the host
   (it would also freeze all threats) until the guest is back or 2 minutes pass?
7. **Director budget (mode B)**: is "1 point per 30 s, cap 10, 90 s between lethal threats" a good starting point?
   Should the director be allowed to kill the hacker directly, or only send threats the hacker can survive with
   correct play (default: only send; the game's own rules decide)?
   **Planned 23 Oct 2026**: plan M7 uses these defaults; the open choices are Q1 and Q5 of `docs/questions-m7.md`.
8. **Versus sabotage (mode D)**: list OK (Send Lucas, police trace, blackout, hacker attack, virus)? Should
   sabotage cost DOS coins (default) or have its own currency? Same difficulty for both (default) or a handicap?
   **Planned 2 Nov 2026**: plan M8 + M9 (one chunk): mode B's whole deck both ways, same difficulty, no handicap; the
   currency and the other feel choices are Q1-Q6 of `docs/questions-m8.md`.
9. **Difficulty**: allow 1337 ("leet") mode in multiplayer from the start, or normal only until M6?
10. **Voice**: will you use Discord (default assumption: yes, the mod has no voice chat)? The game's microphone
    feature (Lucas hears you) stays local to each player; should it be disabled in multiplayer so Discord talk does
    not get the hacker killed?
11. **Steam P2P**: is Tailscale fine long term, or do you want M11 (join through Steam) early?
    **Answered 10 Oct 2026: M11 right after M1** (see below).
12. **Mode C scope**: is C1 (two free avatars, PC host-only) enough, or is guest PC use (C2) a must?
13. **Port / network**: OK to use TCP port 26950 by default? Do you prefer the friend joining your tailnet or
    a shared machine?
14. **Publishing**: the plan assumes the mod stays private (CLAUDE.md). Should the README still be written so the
    friend can install from a zip you send, without access to this repo (default: yes, via `tools/package.ps1`)?

## Facts to verify at runtime (tracked, not questions)

- Whether WTTG2 allows two instances on one PC (M1 smoke `pair`): **no, see R1** (worked around).
- Layer names, `MainCamera` tag, `InteractionManager` mask, `StageManager` default controller,
  `TimeKeeper.secondsToMin` (M1 smoke `newgame` dump): **done, see R7**.
- Scene-wired call orders for Hitman patrol, cult spawners, breather steps and police hot zones (M4 logging run): **done,
  see R29** (the breather's door steps after its patrol were not reached: the smoke stops it before it can open the door).
- That net35 + `Microsoft.NETFramework.ReferenceAssemblies` builds with the installed SDK and the DLL loads in the
  game's Mono (M1, day one): **confirmed** (SDK 10.0.401, BepInEx 5.4.23.5, CLR 2.0.50727).

## Owner answers (10 Oct 2026)

- **BepInEx in the Steam install for tests: yes.** Additive only (`winhttp.dll`, `doorstop_config.ini`, `BepInEx/`);
  game files are never modified; removing those three restores the game.
- **Operator powers (mode E), all from the start:** lights per room, main-door lock/unlock, ping the hacker
  (a warning on the hacker's screen), and the breaker (power off/on) plus a fake knock on the door.
- **Operator cameras go dark during a blackout** (scarier).
- **Publishing:** a private zip for the owner and his friend first; a public release (Nexus Mods + public GitHub,
  MIT licence for our own code) later, after they have tested it. Never ship game code or assets.
- The owner plays with a **friend** over the internet (Tailscale first; Steam P2P later is possible because the
  game's own Steamworks.NET has `SteamNetworking.SendP2PPacket`).
- Unanswered questions keep the plan's defaults until the owner says otherwise.
- **Steam first (10 Oct 2026)**: the friend should join through Steam, without Tailscale or port forwarding, so M11
  (Steam P2P + invites + package) moves forward to right after M1. Tailscale stays as the fallback.

## Owner answers (11 Oct 2026)

- Mode A starts right after chain6, on API credits (the $200 grant that expires 13 Oct 2026 first).
- Guard avatar (the friend's body in mode A): a human model from the game itself, instantiated at runtime from the
  player's own install (never shipped), with colours clearly different from Lucas Holmes so nobody confuses them.
- Hair: **short**, **dark brown**. Prefer a game model that already has short hair; if none fits, add a simple
  short-hair mesh generated in code at runtime on the head bone (no external asset). A nicer hair mesh may replace
  it later.
- **Blurred face on the cameras** (also mode E): once players have a real player model, the hacker seen by the
  Operator in mode E uses that model instead of the primitive ghost, and his face is blurred/pixelated on every
  camera feed (big view, thumbnails, IR), like a CCTV privacy blur that follows the head. The same blur applies to
  any player avatar seen through a security camera in any mode.
- **"Operator + anomalies"** (optional variant of mode E, inspired by the genre of "I'm on Observation Duty"; our
  own content only, none of that game's names, images or assets): besides guarding the hacker, the Operator must
  spot anomalies on the camera feeds and report them (camera/room + type).
  - Anomalies are visible **only to the Operator on the cameras**; the hacker's world does not change.
  - Missed anomalies **bring a threat to the hacker**: the more active unreported anomalies, the higher the danger;
    at the limit a real game threat (e.g. Lucas or the cult) is sent at the hacker.
  - Rewards: **all three, each with its own switch in the lobby before the game starts**: a correct report removes
    the anomaly (a wrong report locks reporting for 30 s); optional DOS coins for the hacker per correct report;
    optional score at the end of the run.
  - Built after the owner's first play session with his friend, before M5.
- **Mode D ("Hacker vs Hacker") idea (11 Oct 2026, for M8/M9):** like Welcome to the Game 3, where you can send killers
  and hackers at your rivals: each hacker can send Lucas (and other threats) at the other player. Only the idea is
  taken (WTTG3 is a different game; none of its code, names or assets); it is built with WTTG2's own threats and
  fits the plan's M9 sabotage list (send Lucas, police trace, blackout, hacker attack, virus; DOS coin costs).

## Owner answers (12 Oct 2026)

- **Lucas and the guard (review m6 I1):** Lucas kills the guard only in the room Lucas really searches (the game's own
  patrol: the room the hacker is in), not in any apartment room. A guard in the other room survives that search.
- **Name tags on security cameras:** no. Player name tags are not shown on CCTV feeds (the face blur stays); they show
  only in the world (mode A).

Built in 0.12.1 (R103).

## Corrections and findings from M1 (10 Oct 2026, verified in the real game)

### R1. WTTG2 allows only one running copy (plan section 5 was wrong)
The game is built with Unity's "force single instance": the player creates a named mutex (`...-SingleInstanceMutex-`)
at start-up and a second `WTTG2.exe` quits at once with exit code 0, even without BepInEx. Renaming the first window
does not help (it is not window based).
**Fix**: the switch `-mp-allow-second-instance` makes the plugin in the FIRST process close its own handle to that
mutex at start-up (it scans its own handles for a `Mutant` whose name contains `SingleInstanceMutex`). The next process
then starts normally. No game file is changed. `tools/smoke.ps1 -Scenario pair` and `tools/two-instances.ps1` pass it
to the host process and wait 8 s before starting the guest. Normal players never need it (one game per PC).

### R2. A restarted guest takes over its lost slot
Plan 1.5 holds a lost guest's slot for 120 s for a resume, and also says a guest whose game was closed joins again
"like a first join". Both cannot hold: the restarted game has no resume token and would be refused as "session full"
for up to two minutes. **Decision**: while the slot's guest is *lost* (not connected), a new join that passes the
build, password and mode checks takes the slot over with a fresh token; the old token is then dead. A *connected*
guest still makes the session full. With two players the newcomer is the same friend.

### R3. AvatarState carries both the body root and the head
`AvatarState` sends the roam controller root (capsule centre) and the main camera world position (head) plus the
camera's world yaw/pitch. The receiver builds the ghost from feet (root minus half the CharacterController height,
measured 1.83 m) up to the head, so ducking, sitting and leaning show without extra state. At the PC the main camera
zooms into the monitor, so the sender keeps sending the last seated head position while `PLAYER_STATE.COMPUTER`.
A hidden player (`HIDING`) hides the ghost.

### R4. Guest follows the host back to the title (no RunEnded yet)
M1 has no `RunEnded` message (that is M2+). The guest leaves its world 2 s after the host's phase becomes Title, using
the same path as the pause menu's "exit to main menu" (`Time.timeScale = 1`, load scene 1). Joining is only allowed
from the title screen; the guest's own running game is never thrown away by a join.

### R5. Save isolation details
- Saves stay blocked for the whole isolated world, not only while connected: a guest that disconnects mid-run keeps
  playing with writes blocked until the title screen loads again (by then `GameManagerHook.OnDestroy` ->
  `DataManager.Reset()` has re-read the real save from disk).
- Besides the guest's auto start, a prefix on `TitleManager.loadGame` isolates any game a connected guest starts by
  hand (New Game or Continue), so a guest can never play on its real save during a session.
- On the test PC there was no `WTTG2.gd` at all, so "save untouched" was absent -> absent; the smoke runs therefore
  also call `DataManager.WriteData()` and `ClearGameData()` directly while guarded and check both were blocked (an
  unguarded write would have created the file).
- Since the M1 review (M1-2) `tools/smoke.ps1 -Scenario save` proves it against a real save: it creates a sentinel
  save with the game's own `WriteData` (or backs up the real one), then runs `newgame` without `-mp-nosave`, a guest
  that presses Continue by hand (`continue`, exercises the `loadGame` prefix) and `pair`; after each run the file is
  byte-identical (SHA-256 and timestamp), the isolated world has `DataManager.ContinuedGame == false`, and after the
  return to the title the guard is off and Continue is available again. The original state is restored in a
  `finally`. Note: `WriteData` is a no-op while `PLAYER_STATE` is `BUSY`, which it is on the title screen.

### R8. Ghost poses use the sender's own head, not the chair or a fixed peephole spot
Plan M1 placed the seated ghost on `ComputerChairObject.Ins` and a peeping ghost on a fixed peephole spot from the
code map. The code instead uses the sender's real head position (R3): it is exact for every pose (desk, PC, peephole,
ducking, leaning) without per-pose tables, and the chair is in the same place in both worlds anyway. Only the PC
needs a special case (the camera zooms into the monitor), handled by keeping the last seated head.

### R9. Resume is a Hello with a token, not a separate message
The plan lists a `Resume` message. A reconnecting guest instead sends a normal `Hello` carrying its resume token:
the host runs the same build, password and mode checks either way, and one message type keeps the handshake order
fixed. A fresh (not resumed) join, including a take-over (R2), resets the receiver's ghost, because the other
process may have restarted and its clock with it (review M1-1).

### R6. Steam in test runs
Started outside the Steam client (as the scripts do), `SteamAPI_Init()` fails and the game logs an error but runs
normally (achievements off), as the code map predicted. Two instances work with Steam running.

### R7. Runtime facts (the code map's UNKNOWNs, from smoke `newgame`)
| Fact | Value |
|---|---|
| Scene names | 0 `splash`, 1 `titleScreen`, 2 `PreLoadBox` (Single), then additive 3 `loadBox` and 4 `apartment` |
| Main camera | object `mainCamera`, tag `MainCamera`, layer 12 `Player`; `CameraManager.Get(MAIN)` is the same object as `Camera.main` |
| Player root | layer 12 `Player`; `CharacterController` height 1.83, radius 0.22, centre (0,0,0) |
| `InteractionManager.Layer` | layer 9 `Interaction` only |
| Layers | 0 Default, 1 TransparentFX, 2 Ignore Raycast, 4 Water, 5 UI, 8 Enemy, 9 Interaction, 10 ComputerInteraction, 11 PostProcessLayer, 12 Player, 13 PeepHoleLayer, 14 HotZones, 15 EnemyHotZones, 16 EnemyTrigger, 17 Cult, 28-31 Alpha/Beta/Charlie/Delta |
| `StageManager` default controller | `START` (new game begins with the start cinematic; `PLAYER_STATE` is `STAGING` 3 s after live) |
| `TimeKeeper.secondsToMin` | 30 (the night lasts 3 real hours) |
| New Game to `TheGameIsLive` | about 21-26 s after `DismissTitle` |
| Shaders in the build | `Unlit/Color` and `Sprites/Default` are present (the ghost uses `Unlit/Color`) |
| Game build id (MVID of Assembly-CSharp) | `92d04715-079c-4ec0-8f92-c68fa75ccbf8` on 10 Oct 2026 |

The ghost lives on layer 2 `Ignore Raycast`, which is outside the interaction mask and is not the `Player` layer, so
interaction raycasts, door checks and enemy sensors ignore it.

## M11: Steam P2P and packaging (11 Oct 2026)

### R10. Steam P2P transport, lobby and invites
- **Transport.** `SteamP2PTransport : ITransport` uses the game's own Steamworks.NET (ISteamNetworking:
  `SendP2PPacket` reliable, `IsP2PPacketAvailable`/`ReadP2PPacket`, channel 0; nothing extra is shipped). Steam P2P has
  no connections, so the Unity-free Core class `P2PTransport` adds a 5-byte header (`kind`, `token`) with
  Connect/Accept/Data/Close packets. The token is new per connect attempt, so packets of a restarted process never mix
  with a new connection, and data for an unknown token is answered with a Close (a restarted host is noticed at once,
  like a TCP reset). Data packets carry the **same framed stream as TCP** (u32 length + payload, reassembled by
  `FrameDecoder`, 16 KiB per packet), so the codec, the 1 MiB limit and protocol errors are identical, and
  `HostSession`/`GuestSession`, heartbeat, resume and the handshake are unchanged. No threads: packets are read in
  `Poll` on the main thread (Steam callbacks run there too, from the game's `SteamManager.Update`).
- **Who may connect.** `P2PSessionRequest_t` is accepted only from an expected peer (`P2PAllowlist`): the guest expects
  the host it connects to; the host expects the members of its own lobby. A request that arrives before Steam reports
  the new lobby member is held and accepted when the member shows up. A member that leaves, is kicked or banned is
  revoked at once; a member that only drops off Steam ("Disconnected", e.g. its network is gone) stays allowed while
  the host has or holds a guest slot, because Steam does not put it back into the lobby and its P2P resume must still
  get through; it is revoked once the slot is free (review P2P-1). Packets from anyone else are dropped by the
  transport as well. `P2PSessionConnectFail_t` closes the connection with a readable reason (not running the game,
  not signed in, timeout). Session closes are delayed 2 s so a final Bye/Close still leaves.
- **Lobby.** The host creates a **friends-only lobby with 2 slots**; its data carries a marker, protocol major/minor,
  mod version, game build id (MVID), mode and host name. The guest joins from an accepted invite
  (`GameLobbyJoinRequested_t`, registered as soon as Steam is up; `+connect_lobby <id>` when Steam starts the game for
  the invite; a rich-presence connect string) or from the in-mod friends list, and **checks the lobby data before
  connecting** (`LobbyMetadata.Check`, same rules as the handshake: protocol major, build id - empty fails closed -
  and mode must match; another mod version only warns). The handshake still runs over P2P (defence in depth). The
  lobby is left whenever its session stops. Joining waits for the title screen (as Direct IP); an invite that arrives
  mid-game or while hosting is kept and shown in the panel. No password over Steam: Steam identity + friends-only
  lobby + allowlist are the access control.
- **Availability.** Steam is used only when the game's `SteamManager` exists and is initialised; the mod reads its
  private `s_instance` (hook audit) so it never creates a `SteamManager` itself. Without Steam the panel opens on the
  **Direct IP / Tailscale** tab and the Steam tab explains why.
- **Testing.** The game's `SteamManager` only initialises Steam when the game is launched by Steam or with the
  `SteamAppId` environment variable (R6). `tools/smoke.ps1 -Scenario steam` sets `SteamAppId=720250` for its one
  process, which is exactly what Steam does; nothing in the install is changed (no `steam_appid.txt`). A real P2P
  connection needs two Steam accounts and is a human test (`docs/playtests.md`).
- **Not used**: the newer `ISteamNetworkingSockets`/`ISteamNetworkingMessages` (not in the game's Steamworks.NET
  version), Steam rich presence for joining (lobby invites and the friends list cover it), unreliable channels.

### R11. The friend's zip does not include BepInEx
`tools/package.ps1` packs only `BepInEx/plugins/WTTG2MP/WTTG2MP.dll` and a short README; the README links the official
BepInEx 5 x64 release (`BepInEx_win_x64_5.4.23.5.zip`). BepInEx's LGPL-2.1 licence would allow shipping its unmodified
release files with the licence text, but linking is the better choice here:
- the friend gets BepInEx from its official source, not a DLL loader (`winhttp.dll`) inside a zip from a person,
  which is also what antivirus tools flag;
- our zip stays our own code only, which keeps the later public release (Nexus/GitHub, decisions above) simple: no
  third-party binaries, no licence notices to carry and update;
- one extra download is a small cost; the README names the exact file and warns against 6.x and x86.
The mod version moves to 0.2.0 (protocol still 1.0, so 0.1.0 and 0.2.0 interoperate over Direct IP; Steam needs
0.2.0 on both sides).

## M2: mirror world foundation (11 Oct 2026)

### R12. The host reads its world and sends differences; it does not patch the setters
Plan M2 lists host postfixes on `DoorTrigger.openTheDoor/closeTheDoor/DoneWithLockAnimations` and
`LightTrigger.triggerLights`, subscriptions to `PowerOffEvent/PowerOnEvent` plus a `ForcePowerOn` postfix, and the
`UpdateClockEvents` subscription. The code instead reads the shared state every frame (`Game/Mirror/WorldObjects.cs`:
door `amOpend`/`Locked`, `LightTrigger.LightsAreOn`, `EnvironmentManager.PowerState`, `PowerBehaviour.LockedOut`,
`EnemyManager.State`, the clock, the threat flag) and the Core `WorldSyncSender` sends a `FullSnapshot` the first time
and after every `Ready` (also after a resume), then only the parts that changed (`WorldDiff`).
**Why**: a snapshot has to read all of that state anyway, so one code path serves snapshots and deltas; every caller of
every setter is covered (scene-wired and animation-event callers, `ForcePowerOn` which raises no event,
`powerOff(false)` on load) without knowing them; the host's game gets no extra patches; there is nothing to re-enter.
The cost is about twenty field reads per frame. Only one host patch remains: a postfix on `PowerBehaviour.SwitchPowerOn`
that marks the next power-on as "by the breaker" (R14), because the state alone cannot tell the two apart. The threat
flag comes from a `ThreatsNowActivated` subscription (in 1337 mode the game raises the event without setting its own
flag). So the plan's `Patches/{Clock,Doors,Lights}.cs` do not exist; the reading lives in `Mirror/WorldObjects.cs`.

### R13. The guest applies the host's world in a fixed order (game facts behind it)
`Core/State/MirrorPlanner` decides each frame which game calls bring the pending parts of the guest's world to the
host's state:
- `InteractiveLight.TriggerLight` switches the lamp even during a blackout, and `PowerBehaviour` restores the value it
  saved at the blackout afterwards. Switching a light while the guest's power is off would light a lamp in the dark and
  corrupt that saved value. So lights are switched only with the power on: when the power comes back in the same
  update it comes back first; when the host's world stays dark, the guest makes a quiet `powerOn` /
  `powerOff(false)` cycle around the switches; a blackout is applied after the switches.
  Verified in the game by the `mirror` smoke (review M2-2): a switch toggled and toggled back while both worlds stay
  dark matches on the guest with one quiet cycle each, every lamp stays dark, no error, and the computer and the
  other blackout-locked colliders are locked again afterwards. Runtime fact from that run: all 5 light switches'
  hooks are among `PowerBehaviour`'s blackout-locked trigger colliders, so in normal play a switch cannot be clicked
  in a blackout. The case still happens: a switch used less than 0.75 s before a blackout (its cooldown end unlocks
  its own hook) and every switch the guest toggles in the quiet cycle (same cooldown, so it is clickable on the
  guest until the next blackout; the guest's own clicks stay local, R15).
- **Code map correction (B1)**: `DoorTrigger.amBusy` stays true for the whole time a door is open (only the end of the
  closing animation clears it), so a door cannot be clicked shut and `DoingSomething` is true while open. A door is
  "settled closed" only when neither busy nor open. Locking needs that state (`rightClickAction` checks `!amBusy` and
  `DoorLockable`); `ForceOpenDoor` ignores the lock. So a door the host opened is unlocked first (it was unlocked when
  the host opened it) and opened when the unlock animation is done; a door the host closed and locked is closed first
  and locked after the close animation.
- The guest calls `ForceOpenDoor` (it pushes the guest's own player out of the door path like the game does) after
  setting `LockOutAutoClose`, because the auto-close measures the guest's own camera distance; `ForceDoorClose` clears
  that flag again. Busy light switches (0.75 s cooldown) and busy doors are retried in later frames.
- Clock, power lock-out and the enemy mutex are plain values that nothing on the guest changes any more (kill-switch,
  R16), so the guest enforces them every frame; a correction of the enemy mutex is counted and logged (the smoke runs
  saw none).
The order is unit-tested, including a simulated guest world that models the light and door rules above against 30
random host sequences.

### R14. A breaker flip is replayed with the breaker
`PowerBehaviour.SwitchPowerOn` plays the breaker and power-on sounds, moves the breaker handle back and raises
`PowerOnEvent` (which locks the breaker box interaction again); `ForcePowerOn` does none of that, also on the host. The
host therefore marks a power-on that came through `SwitchPowerOn` (`PowerChanged.ByBreaker`) and the guest replays it
with `SwitchPowerOn` (it also re-arms the guest's blackout window, which the kill-switch never lets fire); every other
power-on is replayed with `ForcePowerOn`, exactly as on the host. A snapshot has no cause and uses `ForcePowerOn`.

### R15. The guest's own clicks are not blocked yet
Only what the **host** changes becomes pending on the guest. A door, light switch or breaker the guest uses itself in
M2 changes only the guest's world until the host changes that object again, or a resume snapshot resets everything to
the host's state. **Why**: blocking them would lock the guest into the apartment in the ghost test (the main door
could only be opened by the host), and M5 turns exactly these clicks into requests to the host. The mirror never
fights a local click every frame.

### R16. Kill-switch scope and lifetime
- All targets of plan 1.7, plus the `threatsActivated` handlers of every manager that has one (Hitman, Cult, Doll
  Maker, Police, Breather, Power) and `HackerManager.activateThreats` (the plan's "threat grace timer" row).
  Skipping them also skips `CultManager`'s forced-spawn timer. `SteamSlinger.UnlockSteamAchievement` is skipped while
  the mirror replays a host event.
- Active while this process is a guest in a session (connecting, connected or reconnecting), and for the rest of a
  world that was entered as a guest even if the session ends (no orphan world starts its own threats); off again on the
  title screen. "Entered as a guest" starts when the guest starts or loads the world (title with a start requested,
  or the game scene loading during a guest session), not when it goes live, so a session lost during the load is
  covered too (review M2-3). Never active on the host (the smoke runs check 0 skipped calls on the host).
- The guest's own `StageManager` keeps counting its 450 s and raises `ThreatsNowActivated`; nothing reacts to it.
  `TimeKeeper.updateClock` is skipped, so the guest has no time's-up, autosave or minute tick of its own: its clocks
  show the host's time.

### R17. Object ids and the runtime counts
Doors use their `LookUp.Doors` field name (10 doors); any other `DoorTrigger` uses its rounded world position,
`door@x,y,z` (2 more in the apartment world: `door@-3.24,40.46,2.57`, `door@26.85,40.67,-4.94`). Light switches use
the id the game saves them under (`LightTrigger.myID`, the position hash). The `mirror` smoke found 12 doors and
5 light switches in both processes, no duplicate id, and nothing the host sent was missing on the guest. An id the guest
does not know triggers a rescan and is dropped after 10 s with a warning (none happened).

### R18. Version 0.3.0, protocol 1.1
The world messages use the 0x20-0x26 range (`FullSnapshot`, `DoorChanged`, `LightChanged`, `PowerChanged`, `Clock`,
`EnemyMutex`, `ThreatsActivated`); `ProtoMinor` is 1. As planned (1.4), a peer with an older minor version is still
accepted with a warning and skips the new messages, but then the guest has neither the mirror nor the kill-switch:
both players must run 0.3.0 (README).

## M3: mode E "Operator" (11 Oct 2026)

### R19. Camera anchors are picked in the game; the hallway outside the main door is HALL_WAY8
The plan's default feeds name "peephole/outside main door (hall 10)". The game's own location volumes (smoke `cameras`
dump) show that the corridor outside the apartment's main door is `PLAYER_LOCATION.HALL_WAY8` (y ~41, the apartment's
height); `HALL_WAY10` is a corridor at y ~52. The anchors were picked with the `cameras` smoke (it dumps the room volumes,
doors and switches and renders candidate cameras to PNG; the PNGs were reviewed) and are the defaults of
`BepInEx/config/wttg2mp.cameras.cfg` (our own data): Main room, Desk, Bathroom, Main door (outside, in the hallway),
Hallway, Stairwell, Lobby, Dead drop room, Dead drop alley. The alley is one room more than the plan's six: the breather
comes to the dead drop door from the alley side. The dev key **F10** (`Debug/CameraPickKey`) appends the current view as
a new line, so a human can improve the spots in the game.
Game facts found on the way (code map B2/B5): the game hides whole areas with `DistanceLOD` (renderers and lights off
when `Camera.main` is farther than `cullDistance`), so a mod camera far from the main camera saw the hallway and the
stairwell as empty space. The feed renderer switches on the `DistanceLOD` groups within reach of a feed's camera for
that one render and restores them right after. `LightFadeLOD` (light intensity by distance from `Camera.main`) is not
overridden, so a thumbnail of a far, dim area (stairwell) is darker than when it is the selected camera.

### R20. The operator's rig: the player stays where the intro left it
Plan M3 parks the guest's player "at a safe point". The guest's player is instead locked where the game left it after
the start cinematic (at the desk, `PLAYER_STATE.DESK`): no teleport, nothing the game does not already do. The console
turns on once the player state is no longer `STAGING`/`BUSY` (about 8 s after live; 12 s at most). Then every
controller gets `SetMasterLock(true)` (re-applied every second), `InteractionManager.LockInteraction()`, the crosshair is
hidden, and the main camera is taken off its parent and set to the selected camera in `LateUpdate` every frame (the
desk controller's mouse look would otherwise turn it). The operator sends no `AvatarState`, so the host shows no ghost;
the hacker's ghost is visible on the operator's cameras. Once on, the console stays for the rest of that world, also if
the session ends (like the mirror world, R16); it is torn down on the title screen. Feeds: 256x144 RenderTextures, one
mod camera each (no AudioListener, not tagged, occlusion culling off), one feed rendered per frame, none during a
blackout. "Cameras go dark during a blackout" (owner answer): every camera shows "no signal" while the host's power is
off; sound still comes from the selected camera's spot.

### R21. The threat banner follows the mirrored enemy mutex; threat events feed the log
The banner is computed from `EnemyManager.State` as mirrored by M2 (state, so a resume or late join shows it at once)
plus the host's police-warning flag: hitman "Something is in the hallway", cult "Someone is in the apartment", doll maker
"Someone is at the door", breather "Something is waiting at the dead drop", police "Police are coming" and the scanner's
trace warning **only if the hacker owns the police scanner** (`InventoryManager.GetProductCount(POLICE_SCANNER)`). The
plan's host postfixes (`HitManManager.triggerHitmanPatrol/DeSpawn`, `CultSpawnDefinition.InvokeSpawnEvent`,
`CultManager.DeSpawn`, `DollMakerManager.stageDoorSpawn/ClearWarningTrigger`, `PoliceManager.processAttack` (only when the
mutex became POLICE: the method re-arms itself while the player is busy), `PoliceManager.triggerWarning`,
`BreatherManager.PlayerSpawnedToDeadDrop` (prefix and postfix: only a won roll) and `TriggerSafeDeSpawn`) send one
`ThreatEvent` message with a phase (start, warning, end) instead of three message types; the operator's log shows them.
Harmony runs postfixes even when a prefix skipped the original, so on the guest the kill-switch's skipped calls would
reach these postfixes: every one checks "this process hosts and its world is not a mirror".

### R22. Motion sensors: placed sensors are read, trips are patched and debounced
Instead of postfixes on `MotionSensorObject.PlaceMe` and `MotionSensorManager.ReturnMotionSensor`, the host reads the
manager's list of owned sensors every frame (placed, location, position), as R12 does for the world: it also covers
sensors restored from a save (`SetPlaceMe`, no event). Trips need the postfix on `motionSensorWasTripped`; the game calls
it every physics frame while something is in front of a sensor, so the host reports one trip per sensor per 5 s.

### R23. Remote actions and their rules
Requests are checked on the host against its own world as read that frame (`Core/Rules/RequestValidator`, unit-tested),
in this order: known action, operator mode, remote actions allowed (host's F8 toggle, `Host/AllowRemoteActions`), host
live, enemy mutex not LOCKED (the night is over), a cooldown per action (lights 1.5 s, lock/unlock/close 2 s, ping 5 s,
breaker on 5 s, knock 20 s, cut the power 60 s), then per action: the light switch must exist, the power must be on (the
game locks the switches in a blackout, R13) and the switch must be past its 0.75 s cooldown; lock/unlock needs the main
door closed, idle, lockable and not already in that state; close needs it open and not animating; cutting the power is
refused when it is already off, while an enemy is active (`LockedOut` or a non-idle mutex) or while the hacker is being
hacked (the same gates the game's own random blackout has). Actions are applied through the game's own methods
(`triggerLights`, `rightClickAction`, `ForceDoorClose`, `ForcePowerOff`, `SwitchPowerOn` with its sounds), so the M2 mirror
brings the result to the operator; measured on loopback: answer ~6 ms, light mirrored at once, lock mirrored after ~1 s
(the lock animation runs on both sides). Cutting the power is a real blackout with all its game effects (the hacker is
thrown off the computer, the cult's dark spawn may roll), hence the long cooldown. The game has no knock: the fake knock
is three `SoundLookUp.LoudDoorBang` at the main door's audio hub, played in both worlds. A ping shows a blinking warning
on the host with the game's `CantBuyItem` sound. Every applied action shows a toast on the host.

### R24. Modes, the handshake's minimum guest version, version 0.4.0 / protocol 1.2
The lobby panel has a mode selector (Ghost test, Operator; config `General/Mode`, `-mp-mode=` on the command line). A
guest that joins through Steam takes the mode from the host's lobby data, so an invite works without choosing; over
Direct IP both pick the same mode (a mismatch is refused naming both modes). The handshake now also refuses a guest whose
protocol minor is below what the host's mode needs: 1 for Ghost test (the M2 mirror and kill-switch), 2 for Operator.
This closes review M2-7 (a 0.2.0 guest no longer joins silently without its kill-switch). New messages:
`OperatorState` 0x27, `MotionSensorTripped` 0x28, `ThreatEvent` 0x40, `Request` 0x60, `RequestResult` 0x61. Mod 0.4.0.

## M4: threat mirroring, visual (11 Oct 2026)

### R25. Enemies are mirrored as actor state, not by replaying their methods
Plan M4 lists host postfixes on the enemies' steps (`HitmanBehaviour.PatrolTo`, `TriggerAnim`, `EnterMainRoom`,
`CultSpawner.Spawn/DeSpawn`, `DollMakerBehaviour.StageSpeech`, the police `spawn*` methods, `BreatherPatrolBehaviour.PatrolSpawn`,
...) and a guest that calls the same methods, with a 5 Hz position correction as the fallback. The code does what R12 did
for the world: the host **reads** every enemy actor every frame and the guest **puts its own copy of that actor into the
same state**. An actor (`Game/Mirror/Threats/ActorRegistry.cs`) is the transform that moves, its animator and its
renderers and lights. Its state (`Core/State/ActorState.cs`) is: which renderers/lights are on (bit mask), world pose,
the animator state of every layer (the target state while a transition runs) with its normalized time, the animator's
float/int/bool parameters and its speed, a few child poses (the doll maker's manikin) and actor switches (the hitman's
footstep sounds). The host sends a full batch after every Ready (also after a resume), then the actors that changed:
appearing, vanishing, a new animator state or a switch at once, movement at most 10 times a second per actor
(`ActorSyncSender`). The guest renders the pose 100 ms in the past between the host's samples (`ActorTrack`; teleports
over 3 m snap) in `LateUpdate`, switches the parts, and moves the animator only when the host reported something new
(`AnimSync`: cross-fade into a new host state, `Play` at the host's time after a full batch; a state the guest's animator
reached on its own by an exit-time transition is not pulled back to the host's older report). Root motion is off on the
guest's actors (the host's pose drives them).
**Why**: every enemy method has side effects meant for the victim's world: `EnterMainRoom` subscribes door handlers that
open the guest's main door, `PatrolTo` drives a NavMesh agent towards points whose arrival events are scene-wired to the
manager's next step, `StageSpeech` and `SpawnBehindPlayer` use the guest's own `roamController`, the police and doll
maker spawns set timers that end in game overs. Replaying them on the guest means re-implementing each threat's flow
with its side effects stripped, per threat. Reading state covers every path, scene-wired and animation-driven
included, with one mechanism, and a snapshot of it puts a guest that resumed mid-threat into the right place at once
(plan done-when). The cost is ~13 actors read per frame on the host and about 1 KB/s while something moves.
The ids are a type tag plus the scene path (`Hitman:EnemyPool/Hitman`); the four pooled SWAT clones share a path and are
numbered by creation order (both worlds build the pool in the same `Awake`). Two objects that are not enemy behaviours
are actors too: the dead drop door the breather pushes (local pose, driven only while the breather holds the enemy
mutex, otherwise the door is the M2 mirror's) and the doll maker's door light (a light, no pose).
The plan's host postfixes still exist where they carry information the state does not: the visible steps (R27) and the
hacker's death (R28). Works in every mode (the ghost-test guest sees the enemies in its world too).

### R26. The guest's guards against replayed animation events
The guest's actors play the host's animations, and Unity fires the animation events of those clips on the guest too.
Plain ones stay (voices, footsteps, the gun shot and flash, body and floor hits as sounds). Those that act on the guest's
own player or world are skipped in a mirror world (kill-switch counter, R16): `CultMaleBehaviour.BodyHit/HeadHit` and
`CultFemaleBehaviour.HammerHit` (camera hits), `CultMaleBehaviour.TriggerLoadEnding`, `DollMakerBehaviour.TriggerPower`
(would cut the guest's power), `TriggerStab/TriggerSlash`, `BreatherBehaviour.KnifeStab/QuickKnifeStab/KnifeSlash` and
`TriggerGameOver`, `SwatManBehaviour.TossFlashBang` (would blind the guest; the `threats` smoke saw it fire once and
skipped) and `TakeOverCamera`. `DollMakerBehaviour.TriggerTheTalk` keeps the voice only (no speech timers, which would
take the guest's camera and change its doors and enemy state). Belt and braces for plan M4 "no guest-side kill can fire
in E": `UIManager.TriggerGameOver/TriggerHardGameOver/TriggerLoadEnding`, `HitManManager.GunFlashGameOver` and
`CultManager.StageCloseJump` (the plan's own example) are skipped in a mirror world; the `threats` smoke checks that no
game over was even attempted on the guest. Nothing else of the enemies runs on the guest: their colliders stay off
(their `Awake`/`Build` disable them and nothing enables them), their NavMesh agents stay off, their managers are
switched off by the M2 kill-switch.

### R27. Threat steps, the threat tracker and the threat snapshot
`ThreatEvent` (R21) gets two fields at its end (`Step`, `Detail`; a 1.2 peer reads the old two bytes) and two phases:
`Step` (a visible step: the hitman approaches, picks the lock, comes in, searches, leaves, waits outside; a cult figure
appears; the doll maker's talk, power trip and marker; the raid's branch - room, stairwell, hallway - and the breach; the
breather's patrol, its breathing at the door, its pushes and its walking away) and `Kill` (R28). The step hooks are host
postfixes in `Game/Patches/Threats/*.cs` (the plan's file list), one line each. `Core/State/ThreatPhase.cs`'s
`ThreatTracker` is the plan's "threat phase state machine": both sides feed it the events; a repeated start, a repeated
step or the end of a threat that is not running changes nothing and is not sent or logged (the game calls some hooks
twice); a step implies a start; the host sends a `ThreatSnapshot` (every running threat with its step, and the death)
after every Ready, so a resume mid-threat shows the right phase. The host also reconciles the tracker with the enemy
mutex: a mutex value without a start for 2 s starts that threat, a running threat whose mutex is gone for 2 s ends. This
covers paths without a hook (review M3 I-4: the hitman's proxy spawn never calls `triggerHitmanPatrol`; the cult's
lights-out jump; a smoke that sets the mutex). The doll maker is not ended by it (the mutex is idle during his marker
phase). The hitman's banner follows his step ("Someone is in the apartment" while he searches instead of "in the
hallway"). Sounds the threats play outside their animations are replayed as cues on new events only: the door knob
during the lock pick, the doll maker's music from his arrival to the power trip, the breather's breathing at the door.

### R28. The hacker's death on the operator's console
A host prefix on `UIManager.TriggerGameOver/TriggerHardGameOver` sends a `Kill` event with the game's text, from which
the killer is known ("ASSASSINATED" hitman, "KILLED" cult, "YOU DISAPPOINTED THE DOLL MAKER", "ARRESTED", "YOU WERE
KILLED" breather; `TriggerLoadEnding` sends "the end of the night"). The console cuts to the camera nearest to the
hacker's last head position (height counts three times, so a camera on the hacker's floor wins over one below him) and
shows a red banner ("THE HACKER WAS ARRESTED", "THE HACKER IS DEAD (KILLED)") until the world ends; the guest then follows
the host to the title as before (R4). No jumpscare runs on the operator's side (plan). The snapshot after a resume also
carries the death. Review M3 I-3 is fixed on the way: the snapshot's host pose also feeds the console, so the hacker's
status and the camera cut work right after a resume.

### R29. Runtime facts found by the `threats` smoke and its logging run
The host of the `threats` smoke runs with `-mp-trace-threats`: every method of 23 enemy classes (279 methods) logs its
calls. Findings (code map parts D and E; [S] items are now seen):
- **Actors in the world** (both worlds, same ids): `Hitman` (4 renderers; one of them stays on while he is parked at the
  origin, so "visible" in the smoke means more than at idle), `HitmanProxy` (no renderer, layer Enemy: the decoy is an
  invisible walker, only its footsteps would be heard), `CultMale` and `CultFemale` (under `EnemyPool/CultPool`; the
  see-and-hide spawner of the main room spawn is a component of `CultMaleGame`, not a separate body), `DollMaker` (5
  renderers incl. the manikin), `DollMakerMarker`, `Breather` (BreatherPatrolBehaviour sits on the same object: the patrol
  moves the breather itself), four `SwatMan2(Clone)` (layer EnemyHotZones, 3 renderers and the gun light each). 13 with
  the door and the door light.
- **Hitman search** (HitmanPatrolBehaviour.Patrol, as when the hacker hides): `EnterMainRoom` -> the animation's
  wild-card event 1.9 s later opens the main door -> the second one 5.6 s later starts the walk in (2.9 s path) ->
  `mainRoomHunt` -> `PatrolTo(PPn)`; on arrival the patrol point's scene-wired event calls `PickNextPatrol` (look-around
  animation, 8 s timer, next point) - confirmed. With all five lights on and the PC on he made 10 stops (`patrolCount =
  max(3, 2 * mess)`); `patrolOut` -> `ReachedPatrolExitPoint` -> `LeaveMainRoom` -> door -> `exitRoom` -> 6 s path ->
  `HitManManager.DeSpawn`. The whole visit took 190 s. `Patrol()` needs the hide controller's current hide spot
  (`hideController.Ins.HideTrigger`, null unless the player hides): the game only calls it while the hacker hides; the
  smoke lends it one.
- **Cult**: `CultSpawnDefinition.InvokeSpawnEvent` -> (scene-wired) `CultSeeAndHideSpawn.StageSpawn` and
  `CultManager.StageSpawn`; the spawner's `DeSpawnEvents` call `CultManager.DeSpawn` and `CultMaleBehaviour.WasDeSpawned`
  - confirmed. A despawn that skips the spawner's own flow leaves its 60 s auto-despawn timer and look-away checks armed
  (they end a later threat's mutex); the smoke ends the figure through the spawner's balcony-door exit, which stops both.
- **Doll maker**: `forcePowerTrip` -> power off; switching the power back on arms the warning hot zone `DollMakerOne`
  (scene-wired to `PlayerHitWarningTrigger`, not exercised).
- **Police**: with the hacker in the main room, the room-raid hot zones (`RaidTriggers`) call `TriggerRaidRoomRoam`
  0.07 s after `processAttack` (the raid starts at once; [I] confirmed), `performRoomRaid` -> door kick, flash bang
  (`TossFlashBang` animation event), the charge, the arrest after 12.5 s.
- The trace is a postfix, so a method is logged after the methods it called (inner calls first).

### R30. Version 0.5.0, protocol 1.3
New messages `Actors` 0x29 and `ThreatSnapshot` 0x41; `ThreatEvent` grew (R27). `ProtoMinor` is 3 and mode Operator needs
a guest on 1.3 (a 0.4.0 operator would see no enemies, no steps and no death); Ghost test still needs 1.1. Mod 0.5.0.
The plugin now references `UnityEngine.AnimationModule` from the install (by reference only, like the others).

### R31. Plan file list for M4
The plan names `Game/Patches/Threats/{Hitman,Cult,DollMaker,Police,Breather}.cs`, `Game/Mirror/Threats/*` and
`Core/State/ThreatPhase.cs`; they exist, plus `Patches/Threats/Guards.cs` (R26, R28), `Core/State/ActorState.cs` and
`Core/Interp/Quat.cs` (R25), `Mirror/Threats/ThreatCues.cs` (R27) and `Dev/ThreatTrace.cs` (R29).

## Operator intel: the hacker's PC on the console (11 Oct 2026)

Owner request (11 Oct 2026): "make the operator see exactly when which site is open, and how long the hacker still has on
the wifi before the police trace him". A follow-up chunk to M3/M4 (mode E), built before M5.

### R32. The host reads the hacker's PC and sends one state; nothing is patched
`Game/Modes/Operator/PcIntelHost.cs` reads, every frame on the host, the same way R12 reads the world and R25 the
enemies: the browser window (`WindowBehaviour.Window` active, `IAmMinned`), the address after the last navigation
(`AnnBehaviour.lastURL`; not the address box, which would show the hacker's typing), the site and page the game resolved
it to (`TheCloud.curWebsiteDef/curWebPageDef`, set in the same `GotoURL` call; null = the game answered "not found"; a
real-web address counts as found through the game's own `SoftValidateURL`), the PC's power (`ComputerPowerHook.PowerOn`),
the timed sites (`TheCloud.Websites` with `HasWindow`), the game clock with the seconds into the current minute
(`TimeKeeper.curTimeStamp`, `secondsToMin`), the wifi (`WifiManager.GetCurrentConnectedNetwork`, bars as the game shows
them), the police trace (R33), keys and coins (R36). A change of the address is a visit (game clock, address, title,
found or not; the last 8 travel with the state and count up, so the console logs each once, also across a resume). One
message, `PcState` 0x2A, carries all of it (`Core/State/PcState.cs`, strings cut to 200/80/40 characters, every count and
number checked on read). The console shows it in a panel on the left ("HACKER'S PC", foldable), and the log gets the
visits, the trace's events, keys found and the PC or browser going on or off.

### R33. The police trace is a timer and a roll, per network, and the console shows exactly that
What the game does (`PoliceManager`, code map part E 1.1-1.2, re-read for this chunk): going online starts a timer of the
network's `networkTrackRate` seconds (x0.7 in 1337 mode); at 0 the game rolls the network's `networkTrackProbability`. A
hit sends the police (if the enemy mutex is idle and the power is on; otherwise it retries after half the time, and
after 5, 10 or 30 s while the hacker is busy, peeping, being hacked or nowhere); a miss starts the full timer again.
**The timer stands still until the night's threats begin** (`threatsActive`), and then restarts from the full window.
Going offline stops it and keeps the time left for that network for 60 s (`hotNetworks`): reconnecting within 60 s
resumes it, later it starts fresh. So it is neither a percentage nor a budget, but "time until a roll" plus "chance of
the roll". The console shows: the network and its bars, the countdown to the roll (big, yellow at 60 s, orange at 30 s,
red and blinking at 10 s), the roll's chance and the network's full trace time; "stands still until the threats begin"
before that; offline, the hot network and how long it is remembered; "trace complete: the police are coming" once the
mutex is POLICE. The "(?)" header's tooltip explains the rules. The log gets: online/started (or resumed), waiting for the
threats, the threats began, 60/30/10 s left (30 and 10 as alerts; only the lowest mark when several are crossed between
two states), restarted (the countdown went up on the same network: a missed roll or a retry), paused offline, complete
(`Core/State/PcState.cs` `TraceWatch`, unit-tested).
The trace is shown **whether or not the hacker owns the police scanner**: the owner asked for it. The banner rule of R21
(police named only with a scanner) is unchanged.
Runtime facts (smoke `intel`): 41 networks, trace times 310-1500 s, chances 5-95 %; the game starts on
`TP-LINK_8907_5G` (open, 977 s, 88 %).

### R34. Timed deep-web sites: the game's windows, computed on the console from the host's clock
`TheCloud.ValidateURL` lets a site with `HasWindow` answer only while the game minute is inside its `WindowTime`: first,
second, third or fourth quarter, or first or second half of **every** hour, **bounds included** (minute 15 opens both the
first and the second quarter, minute 30 both halves). The window is fixed per site (asset data, not random); the address
is rolled per run (an MD5 name unless the site is static), so the console lists the host's addresses. The host sends the
list (title, address, window, visited) and its clock; `Core/State/PcState.cs` `SiteSchedule` gives open/shut and the
next change in game time (`NextChange`; none after 4 AM, when the night ends) and in real time (minutes x `secondsToMin`
minus the seconds already into the minute). The console lists every site on one line (open first, soonest change first;
"urls" shows the addresses, or hover a site). The smoke checks the schedule against the game itself: the host opened a
site the schedule calls open and one it calls shut, and the game answered "found" and "not found" accordingly.
Runtime facts: 90 sites, 11 with a window (YOU THERE?, Deep Journal, Borrow My Daughter: first half; IAMHERE: first
quarter; Ave Satan, Fifty Seven, Number Station, Your Data: third quarter; Brutal Underground: second half; THANATOS,
Little Friends: fourth quarter); some of them can hold a key. One game minute is 30 s.

### R35. Rate: on change, countdowns once a second; the console counts on for at most 1.5 s
`PcStateSender` sends the full state the first time and after every Ready (also after a resume), a changed content at
once but at most every 0.25 s, and a change of only the countdowns (trace, time on the page, hot network, seconds into the
minute) at most once a second; nothing while nothing changes. The smoke measured 30 states in 29.3 s while only the
countdowns ran; a state is about 1.2 KB with 11 sites and 8 visits (estimated from the field sizes). The console counts the countdowns on between two states
for at most 1.5 s and not while the host is paused, so a paused host freezes them instead of running them down.

### R36. Keys, coins, version 0.6.0, protocol 1.4
Keys found are read from `BreatherManager.keyDiscoveryCount` (it counts every `KeyDiscoveredEvent` and is saved);
`HitManManager`'s counter stops once the hitman is armed. Coins are `CurrencyManager.CurrentCurrency`. New message
`PcState` 0x2A, `ProtoMinor` 4; mode Operator needs a guest on 1.4 (a 0.5.0 operator would have no PC panel); Ghost test
still needs 1.1. Mod 0.6.0. 19 new members in the hook audit (165 in all). New files: `Core/State/PcState.cs`,
`Game/Modes/Operator/PcIntelHost.cs`, `Game/Smoke/SmokeRunner.Intel.cs`, `tests/.../PcIntelTests.cs`.

## Building cameras (11 Oct 2026)

Owner request (11 Oct 2026): "cameras around the whole building, with a full UI so the operator can see the lobby,
hallways, stairwell and so on", plus infrared night vision for dark areas. A follow-up chunk to mode E, before the uGUI
console overhaul.

### R37. Cameras only where the survey found geometry; 25 cameras in data, on pages of nine
The smoke `survey` measured the loaded world (docs/building-survey.md): corridors exist on floors 1, 3, 5, 6, 8 and 10
only (a ray down along floors 2, 4, 7, 9 finds nothing), one stairwell shaft with landings on every floor, the lobby with
three decorative ceiling domes, a maintenance room and the balcony on floor 8. There is **no elevator car** (doors and a
frame only), no street in front of the lobby, no roof: the lobby's front door is a teleport to a street 230 m away, which
leads to the dead drop alley. The camera set keeps the nine cameras of 0.4-0.6 first (page "Main", keys 1-9 as before)
and adds page "Floors" (every modelled corridor from its stairwell end, corridor 8 from the elevator end, stairs top /
middle / bottom) and page "Lobby & street" (lobby wide and entrance from the game's own domes, balcony, maintenance room,
the street, the alley from both ends as the dead drop approach). An "elevator inside" camera is impossible.
The table is C# data (`Core/Config/CameraTable.cs`); `wttg2mp.cameras.cfg` gets three optional parts per line (floor,
power, page) and a format mark. A file equal to the old nine defaults is replaced by the new table on first start; an
edited file is kept and its floors and power are derived from the positions (`BuildingModel`). At most 45 cameras; a page
holds 9 (a fuller page continues as "Name 2"); PageUp/PageDown or `[`/`]` switch pages, number keys pick on the visible
page.

### R38. Only the big view renders at full rate; thumbnails round robin on the visible page under a memory cap
The big view is the game's own main camera (R20), so it is live every frame and keeps the game's post effects and
audio position. The thumbnails share one disabled camera; `CameraBoard.NextThumbnail` refreshes them round robin, only
the visible page's, never the selected one, never a camera without power, at `Operator/ThumbnailsPerSecond` (default 8:
a page of eight thumbnails refreshes about once a second; 0.6.0 refreshed one thumbnail every frame). The slot textures
(nine, reused on every page) are sized by `FeedBudget.Fit` to `Operator/FeedMemoryMB` (default 8 MB; 256x144 x 9 slots
needs about 2.6 MB with a 32-bit depth bound, so the default changes nothing and a low cap shrinks them). A darkness
probe (64x36, R40) runs 6 times a second. Measured on the guest (two instances on one PC, 1280x720, vsync off):
| Feed mode (5 s each, the host running in the other window) | final run | first run |
|---|---|---|
| 0.6.0: one thumbnail every frame (60/s) | 97.9 fps | 111.4 fps |
| **0.7.0 default: 8 thumbnails/s on the visible page** | **135.5 fps** | **125.0 fps** |
| no thumbnails (0.5/s) | 143.6 fps | 118.9 fps |
| all 25 cameras rendered every frame | 21.7 fps | 18.3 fps |

So rendering every camera live would cost about 85 % of the frame rate; the paged round robin costs a few percent at
most and is faster than 0.6.0's one-per-frame (the two runs differ by the noise of two games sharing one GPU).
Also new: the stairwell's 21 lamps fade with distance to `Camera.main` (`LightFadeLOD`), which made far stairwell
thumbnails black (R19's open point); a feed now gives each such lamp the intensity, range and shadows it would have with
the main camera at the feed, and restores them after the render, as it does for `DistanceLOD`.

### R39. Blackout: the apartment's breaker cameras go "no signal", the building's stay on
The owner decided that the cameras inside the apartment show "no signal" in a blackout. The game's power model has one
breaker (`PowerBehaviour`); its light list is the apartment's 10 lamps **and the 6 lights of the floor 8 corridor**; no
other light of the building is on any list, and nothing else in the game reacts to the power state. So a camera hangs on
the **breaker** if its area does (apartment, bathroom, corridor 8: Main room, Desk, Bathroom, Main door (outside),
Hallway, Hall 8) and on the **building** otherwise (stairwell, other corridors, lobby, maintenance room, balcony, street,
alley, dead drop room), which stay on in a blackout. That is the game's own per-area model, not an invented one; each
camera's power is in the camera file and can be changed. Breaker cameras without power are neither rendered nor probed.

### R40. IR night vision from the game's own effects, switched by a measured darkness
When a camera with power sees a dark picture, it switches to an infrared look: a grey-green, grainy, slightly scanlined
and vignetted picture, brighter than the real scene but with less detail. How (no shader of ours, no AssetBundle):
- **Light**: the game renders with ambient intensity 0 and deferred shading, so lifting the picture after the render only
  amplifies noise, and a flat ambient change inside the frame is ignored by the deferred renderer (both measured in the
  survey). Instead an **IR illuminator** (a wide spot light without shadows, as real IR cameras carry) is switched on
  only around that camera's render, 0.6 m behind the lens: near shapes are bright, far ones fade into the dark, so the
  operator sees shapes and movement but not every detail.
- **Look**: the game ships the Colorful image effects; `Brightness Contrast Gamma` (gamma 1.8) lifts the darks,
  `Analog TV` makes it grey with noise and faint scanlines, a blit with the game's `UI/Default` shader tints it green,
  `TV Vignette` darkens the edges. The chain runs on a thumbnail's RenderTexture after its render and, for the big view,
  as an image effect on the main camera that is enabled only while the selected camera is in IR.
- **When**: a 64x36 probe render in normal light measures the mean brightness; a camera is dark below 0.072 or below 40 %
  of the brightest it has been (when that was a lit picture, >= 0.15), and light again above 0.095 and 55 %, with a 1.5 s
  hold (`Core/State/CameraBoard.cs` `CameraSignal`). The survey's numbers set the marks: lit rooms and corridors
  0.15-0.40, the main room with every switch off 0.035, the bathroom with its own switch off 0.088 (baseline 0.38), the
  dim stairwell, balcony and night alley 0.04-0.07, the street under its lamps 0.11. So the stairwell, the balcony and
  the alley run in IR at night by design ("night areas"); a room whose lights go off switches within about 2 s.
- **Blackout** still shows "no signal" on breaker cameras (R39); IR is only for powered cameras. An "IR" badge marks the
  big view and each IR thumbnail. `Operator/NightVision = false` turns it off.
If an effect's shader is missing (a game update), night vision reports itself unavailable and the cameras show the plain
picture.

### R41. The building map, and view-models apart from the drawing; version 0.7.0
The console's left panel has two tabs (key M): **BUILDING MAP** (default) and **HACKER'S PC** (operator intel,
unchanged). The map is a side section: one row per floor from 10 down to 1 (unbuilt floors as thin "no floor" rows), the
street (dead drop) as its own row below, the stairwell as a column at the east end, rooms above the corridor in a row,
the balcony above floor 8. It shows a camera icon per camera (selected yellow, IR green, no signal dark red; a tick
shows the side it looks at; click = big view), the hacker (from the host's avatar), every threat actor the M4 mirror
shows (hitman and his proxy, SWAT as "Police", cult figures, the doll maker and his marker, the breather; close ones of
a kind merged as "Police x4") and the placed motion sensors. All of it is computed in Core view-models with no Unity
type (`BuildingModel`, `BuildingMapLayout`, `MapMarkers`, `CameraBoard`, unit-tested); `OperatorConsole` only draws them,
so the uGUI overhaul can reuse them. The other console sections are unchanged. No wire change: protocol stays 1.4;
mod 0.7.0. 14 members added to the hook audit (the `DistanceLOD` and `LightFadeLOD` fields a feed reads).

## UI overhaul (11 Oct 2026)

Owner request (11 Oct 2026): "a much nicer, really cool UI", a mix of a retro CCTV terminal (scanlines, CRT feel, blinking
REC, VHS time stamp, grain, a glitch when danger is detected), a modern dark-glass security dashboard (translucent panels,
cyan accents, clean icons, fades and slides, progress bars) and the look of the game's own computer OS (window chrome,
tabs, the game's fonts and colours, loaded at runtime from the user's install). No wire change: protocol 1.4, mod 0.8.0.

### R42. One uGUI overlay canvas built from code; no OnGUI left
Every mod screen (operator console, building map, hacker's PC, F8 lobby, host toasts and ping banner, the guest's
"host paused / connection lost" banner, the F9 mirror overlay) is uGUI from the game's own `UnityEngine.UI` (plus a
reference to `UnityEngine.UIModule`), built at runtime under one Screen Space Overlay canvas (`Game/UI/Kit/UiRoot.cs`,
sorting order 32000, above the game's own UI). A `CanvasScaler` fits the 1600x900 reference into the window ("shrink"):
at 16:9 (720p, 1080p, 4K) the canvas is exactly 1600x900, a wider or taller window gets a wider or taller canvas. The
console's regions come from Core `ConsoleLayout` (unit-tested for 720p, 1080p, 4K, 16:10, 21:9, 4:3, 1366x768 and the
smoke's 960x540: inside the canvas, no overlap, the map fits the left panel, thumbnails 16:9). Each screen is a nested
canvas (a layer), so a changing text rebuilds only its own layer's batch; texts refresh at 10 Hz and only when they
changed, rectangles are written only when they moved. Clicks go through the scene's EventSystem (the game has one with a
`StandaloneInputModule`; the mod adds its own only while a scene has none). The plugin has no `OnGUI` any more (IMGUI ran
its layout and repaint passes every frame). The ghost's name is a small world-space canvas (`Avatar/GhostLabel.cs`)
instead of a `TextMesh`; it hides with the ghost.

### R43. The theme: the game's fonts at runtime, sprites and icons drawn from code
`Game/UI/Kit/UiTheme.cs` lists `Resources.FindObjectsOfTypeAll<Font>()` on every scene load and picks per role by name:
the computer's **OpenSans** (Bold for window titles, tabs and headers, Regular for the body), **Andale Mono** for numbers
and the CCTV overlay, **Agency FB Bold** (`AGENCYB`, the game's display face) for alert banners. Found in the game
(smoke `ui`): on the title only Arial, AGENCYR and AGENCYB are loaded (the lobby uses Unity's built-in Arial there); in
the apartment also OpenSansSemibold/Light/Bold/Regular, Andale Mono and the bitmap fonts `windows_command_prompt`,
`windows_command_prompt16` and `Andale Mono32`. The bitmap fonts are not dynamic (one baked size) and are not used. A
missing font falls back to an operating system monospace font (`Font.CreateDynamicFontFromOSFont`, Consolas) or Arial.
Nothing of the game is shipped or copied: the fonts are referenced in memory while the game runs.
Sprites, icons and textures are generated in code: Core `Raster` (signed-distance shapes with one pixel of anti-aliasing),
`ProcTex` (rounded nine-slice panels and outlines, glow, scanlines, grain, vignette, viewfinder corners) and `Icons` (31
icons on a 24-unit grid: camera, REC, bulb, lock, door, power, knock, bell, wifi, warning, map, monitor, sensor, ...);
the game side turns them into white textures with that alpha once. Colours are Core `Palette` (dark glass, cyan accent,
VHS white, alert colours), unit-tested for a WCAG contrast of 4.5:1 for every text colour on the glass over a white, grey
and black scene. The window chrome ("Operator.exe", "Multiplayer.exe": icon, title, minimise and close glyphs, an accent
line) is drawn in the style of the game's OS windows rather than taken from game sprites: those are only loaded in the
apartment (the lobby also shows on the title) and drawn chrome scales cleanly to 4K.

### R44. The CCTV overlay and the threat glitch are cheap on purpose
Over the picture: tiled scanlines (a 1x3 texture, one period every 3 screen pixels), film grain (a 128x128 noise texture
whose UV offset jumps at 30 Hz), a vignette, viewfinder corners, the blinking REC dot, `CAM 03`, the camera's name and
floor, a VHS time stamp from the host's clock (`VhsClock`: the game's hour index counts PM for 0-11 and AM from 12; the
seconds come from how far the host's game minute has run) and `SP > PLAY` / `PAUSE` / `STOP`. "NO SIGNAL" is grey
static (the same noise, a new offset every frame) with a rolling bright band. All of it is RawImages on tiny textures:
no screen grab, no shader of ours. **The glitch**: Core `GlitchModel` fires a pulse on a new threat banner (1.0), a
threat event (0.6), a motion sensor trip (0.45) or the hacker's death (1.0), decaying over 1.6 s, plus weak 0.3 s bursts
every 2.5-5 s while a threat runs (deterministic, unit-tested). The intensity drives tinted horizontal bands over the
picture (changing every 1/20 s like a VHS tracking error), stronger grain, a jitter of the banner, and on the big view
the game's own Colorful image effects on the main camera, enabled only while the intensity is above zero. Unity strips
shaders no scene uses, so the chain is built from what the build contains: the smoke found **Glitch** (tearing) and
**Analog TV**; RGB Split and Chromatic Aberration are not in the build. Measured cost: R47.

### R45. Feed thumbnails are made opaque after the render
IMGUI drew the feeds with alpha blending off; uGUI blends by alpha, and the game's deferred renderer leaves alpha 0 in the
picture, so most thumbnails came out black in the first run (only the ghost and the IR feeds showed). `FeedRig` now blits
each normal thumbnail through the game's `UI/Default` shader with a sample add of alpha 1 (the trick night vision's tint
already uses): one extra blit of a 256x144 texture per thumbnail render (8 per second).

### R46. Every function and hotkey kept; the click path is checked in the game
F8 (lobby, also Esc for the guest), 1-9 (cameras of the visible page), PageUp/PageDown and `[` `]` (pages), M (map / PC),
F9 (mirror overlay), F10 (pick a camera), clicks on thumbnails, page tabs and map icons, the remote action buttons, the
ping text (Enter or a click elsewhere ends typing; hotkeys are ignored while a mod text field has the keyboard), the
PC tab's "urls/names" switch and "hide/show" fold, hover explanations on the "(?)" headers, sites, cameras and buttons,
the lobby's fields, tabs, toggles, friends list and buttons, and a draggable lobby window (by its title bar, like the
game's OS windows). The selected camera's thumbnail says "LIVE ON THE BIG SCREEN" (it is not rendered as a thumbnail,
R38). The `ui` smoke checks the click path with the EventSystem's own raycast: at a thumbnail's and a map icon's screen
point it finds the mod's button, and a pointer click on it selects that camera.

### R47. Smoke `ui`, frame rate, version 0.8.0
New smoke `ui` (two instances, TCP loopback, mode Operator) captures every screen at 1280x720 and 1920x1080
(`BepInEx/wttg2mp/smoke-ui-*.png`, listed in docs/playtests.md) and measures the guest's frame rate with the console UI
shown and hidden. Measured (docs/playtests.md): the building smoke's default feed mode went from 127.0 fps with the
0.7.0 IMGUI console to 133.2 fps with the uGUI console (same measurement, same PC, two instances on one GPU), and the
whole console UI costs 3.8 % of the frame rate (shown 132.8 vs hidden 138.0 fps in one process). Mod 0.8.0, protocol
1.4 unchanged (no message changed), hook audit unchanged (179).

### R48. A text-size floor, opaque OS windows, effects inside the view (UI review fixes)
The canvas scale at 1280x720 is 0.8, so 9-11 unit labels were 7-9 px. Core `TextSize` sets the floor (12 units, 11 for a
monospaced face: 9.6 / 8.8 px at 720p, unit-tested) and the one text factory (`Ui.Text`) applies it, so no screen can
go below it. The game renders in linear colour space (`building-survey.txt`: `colorSpace Linear`): blending happens in
linear light, so a dark layer at 97 % alpha still lets a bright scene through as about 20 % grey. The lobby window body
and title bar are therefore opaque, with a dim backdrop over the console; the translucent console panels stay (their
look is intended), but the glitch bands and the grain are kept inside the camera view so they never sit under the
panels' text and buttons. Map area names move to a free spot of their box or hide when a camera icon or a marker
covers them. Long PC lines are cut with a measured "…", and the event log is a time column plus wrapping text.

## Operator + anomalies: design decisions (11 Oct 2026, planning)

Planned variant of mode E from the owner answers of 11 Oct 2026; the plan is `docs/plan.md` "Operator + anomalies".
Built on 11 Oct 2026 (see "Operator + anomalies: as built" below). The owner's answers (anomalies only on the Operator's cameras, the hacker's world unchanged,
danger and a real threat at the limit, the three lobby switches, the 30 s lock) are taken as given; the points below are
the planner's choices where the owner said nothing.

### R49. Our own observation loop, not a copy of the genre
A short web read of the genre (general mechanics only) gave the loop (anomalies appear after a grace period and more
often later, a camera/room + type report, a penalty for wrong reports, a warning before the limit, large anomalies are
fair and tiny ones are not). Our version differs on purpose: the limit does not end the run but sends a WTTG2 threat the
hacker can survive; anomalies age (an old one weighs twice a new one); the anomaly clock pauses while a real threat runs,
because then the Operator must guard the hacker; the content is only WTTG2's own objects in the player's install and
things drawn in code. Type names, UI texts and feedback lines are ours ("NOTHING UNUSUAL THERE", "SIGNAL INTEGRITY",
"Figure" rather than any genre term); no name, text, image or asset of another game is used.

### R50. The settings are the host's, sent in Welcome, the Steam lobby data and every snapshot; protocol 1.5
The variant, the preset and the three switches are host settings like the 1337 flag: the guest does not choose them and
cannot be refused for them. They ride at the end of `Welcome` (older fields first, as R27 extended `ThreatEvent`), in the
Steam lobby data (an invite shows the variant), and at the start of every `AnomalySnapshot`, so a change on the title
between runs reaches a connected guest. They lock while the host's game is live. The variant needs a 1.5 guest
(`RequiredGuestMinor` takes the variant into account); Classic stays at 1.4, so a 0.8.0 friend can still play Classic.

### R51. The host decides everything; the guest renders and reports
The scheduler, the choice of anomaly and object, validation, the lock, danger, the threat, coins and the score live on
the host (Core classes, unit-tested). The guest gets `(id, type, variant, area, prop or camera, seed)` and renders it; it
sends a report (camera name + area + type) and one acknowledgement per anomaly. The two new guest messages carry no world
state; the host validates both (an unknown id, area, type or camera is refused or ignored) and handles them only in the
variant. An acknowledgement can only void an anomaly (not counted), never score one.

### R52. Anomalies are render-scoped on the guest, so neither world keeps them
Every anomaly is applied just before an Operator camera renders (the main camera's `onPreCull`, the feed rig's render
after its LOD switch-on) and restored in a `finally` right after; proxies (our own objects with a mesh and materials of
a prop, no collider, script or sound) are active only inside those renders; camera faults are the console's own picture.
**Why**: (a) the host's world is never touched, which is the owner's rule; (b) the guest's world never holds an anomaly
between frames, so the M2 mirror, the M4 actors, `DistanceLOD` (which rewrites `renderer.enabled` every 0.1 s and would
undo a plain hide), `LightFadeLOD`, physics and game scripts never see one and nothing can leak back; (c) the feed rig
already works this way for `DistanceLOD`/`LightFadeLOD` (R19, R38), so the pattern is proven in this code. Real door and
light state are never changed (they are mirrored and saved). The smoke proves the hacker's view of each anomaly spot is
unchanged and that the guest's touched objects are back to their exact state after every render.

### R53. Pacing: a curve over the night, spacing, one per object, and a pause during real threats
Intervals shrink linearly over the night (host clock), with jitter, a minimum spacing and caps per area and type, at most
one anomaly per object and no repeat within 10 min (the genre's lesson that repeats feel cheap). No spawn while the enemy
mutex is not IDLE and for 60 s after, and the danger clock stops meanwhile: the Operator's first job is the hacker.
Presets Calm / Normal / Hard change intervals, the limit, minimum sizes, the reference view and the threat ladder.

### R54. Switch 1 off: reports confirm instead of clear, and false alarms still cost something
The owner tied "a correct report removes the anomaly" and "a wrong report locks for 30 s" into one switch. With it off, a
correct report marks the anomaly reported (weight 0, it stays on the feed and fades after 3 min, so the Operator must
remember what was reported), and a wrong report gives no lock but a false-alarm weight of 0.5 for 60 s and a score
penalty, so trying every type in every room is still not free. **Owner to confirm.**

### R55. Danger counts only what the Operator could see
An anomaly weighs 1 when new and grows to 2 over 120 s of **visible** time; it weighs 0 while every camera that sees it has
no signal (blackout on the breaker cameras), while it is a colour anomaly in a dark area (IR shows no colour), or once it is
reported. So a blackout or a dark room never punishes the Operator for what the cameras could not show. Stages at 50 / 75 /
100 % of the preset's limit with 5 % hysteresis.

### R56. The threats sent at the limit, and the ones never sent
Read in the decompiled game for this plan: `CultManager.attemptSpawn` (it checks the mutex and the power, waits on an
unknown location, sets the mutex, `LockedOut` and `LockSave`, then picks a spawn for the hacker's location), the hitman's
private fire window (`stageHitmanPatrol` keeps the game's gates and respects where the hacker is), `HackerManager.triggerHack`
(the VPN still rolls) and `PowerBehaviour.ForcePowerOff` (no gates of its own, so ours: power on, not `LockedOut`, mutex
IDLE, not being hacked). These run the game's own sequences, which the hacker can survive with correct play. Lethal ones only
after the game's own threat activation. Never used: the police (`processAttack` has no way to survive and leaves the mutex
set), the doll maker (a long quest with saved state), the breather (only works at the dead drop), the cult's dark spawn and
light jump (near-certain death, no clean end). The hitman's `DeSpawn` re-arms his window unconditionally; when our
escalation started a hitman the game had not armed yet, a host postfix disarms him again, so the run does not gain a
recurring hitman. After an escalation every anomaly is cleared as missed, danger is 0, spawns pause until the threat ends
+ 60 s, and a second escalation waits 8 min.

### R57. The hacker's cue is a toast, not a change in the world
A cue for the hacker is useful (two players share the consequence) but the owner's rule is that the hacker's world does
not change. So the cue is a small host toast at the High stage ("The operator's cameras are acting up"), no sound, no light
flicker, no knock; `Host/AnomalyCuesForHacker` turns it off. The game's door-knob rattle was rejected because it is the
hitman's real tell.

### R58. Score and coins
Coins go through `CurrencyManager.AddCurrency` on the host (the game shows the rolling coin text; a host toast says where
they came from). The score counts found, missed, false reports, report times (visible time only), escalations, with points
and a grade; the host sends it at the run end (from the existing game-over prefix, which leaves 6 s before the scene
load) and both players see a card; the lobby keeps the last run's card.

### R59. Things that must stay trustworthy are never anomalies
The apartment's main door (the Operator's information against the hitman), the apartment's and corridor 8's lamps (the
hacker's own switches and breaker), the hacker's ghost and every enemy actor are never used; a Figure never appears where a
real threat or the hacker is; a camera fault is never put on a breaker camera in a blackout and only one runs at a time.
An anomaly must never be mistaken for, or hide, real danger.

### R60. A curated prop table from a runtime survey; the guest acknowledges every anomaly
The existing survey has only renderer counts per area, and many renderers are static-batched (the scene holds "Combined
Mesh" objects; moving such a transform does not move its geometry). So step 1 is a prop survey (paths, bounds, batching,
materials, LOD groups, per-camera visible pixels from an ID-colour render, door leaves, lamp fixtures, free spots), and the
builder curates `Core/Config/AnomalyProps.cs` (our own data: object paths and numbers, like the camera table). Hiding works
on batched renderers; moved, extra and strange use proxies of non-batched meshes only. The guest resolves each anomaly
against its own world and its own camera file (which the operator may have edited) and acknowledges it; a failed or
missing acknowledgement voids the anomaly, so a missing prop or an edited camera list never punishes the Operator.

## Operator + anomalies: as built (11 Oct 2026)

Built from the plan; R49-R60 hold. Where the real game or the code differed from the plan, the points below say what was
done instead.

### R61. The real building's props, and proxies of static-batched props
The `props` smoke (docs/building-survey.md "Anomaly props") counted the renderers per camera exactly. Corrections:
- **Four areas** have eight or more props a default camera shows (apartment 20, lobby 18, dead drop room 15, bathroom 9),
  not six: the corridors are empty floors (only lamp fixtures and doors). The smoke checks four; the rest of the building
  gets doors, lamps, figures and camera faults.
- **Visibility floor 100 px** of the 256x144 ID render (0.27 %, about 80x50 px of the big view at 1080p) instead of 0.4 %:
  0.4 % kept only a handful of props per room. Calm keeps its larger minimum sizes (0.5 m) instead of a 1 % pixel floor.
- **Proxies of batched props are possible**: 735 of 890 renderers are static-batched (their filter holds the scene's
  unreadable "Combined Mesh"), but 210 batched props keep their original mesh in their own `MeshCollider` (readable) and
  others have a mesh asset of their own name in memory. A proxy draws that mesh with the prop's materials at the prop's
  transform (`PropResolver.CopyMesh`). So Moved, Extra and Strange work on most furniture, not only on the few non-batched
  props; "Batched" in the table now means "only hiding works".
- **Doors**: the corridors' tenant doors are one combined mesh per floor, so the door targets are the stairwell doors of
  floors 1, 6, 8 and 10, the maintenance door, the dead drop door, the bathroom door and three fake maintenance-room doors
  on the stairwell landings. A door proxy turns about a vertical hinge at one end of its width. A door with a `DoorTrigger`
  (found above it or within 1.5 m) voids its anomaly when it opens for real.
- **Lamps**: 18 building lamps whose loss changes a camera's mean brightness by >= 0.02. The lamp fixture's emission tint
  of the plan is not done (only the light itself changes); the measured lamps are clearly visible without it.
- **Spots**: floor spots where a 0.3 m capsule is free from 0.4 to 1.6 m and a camera sees the feet, middle and head; of
  the survey's 66 the 47 within 14 m of a listed camera are kept (a figure 22 m down a corridor was 9 pixels, R65).

### R62. A report matches the area or a camera that sees the anomaly
A camera's own area is not always the area of what it shows (the stairwell cameras show the floors' stairwell doors, the
lobby cameras the floor 1 corridor). A report is correct when the anomaly of that type is in the reported area **or** the
reported camera is one of the cameras listed for it; camera faults still need their own camera.

### R63. The guest side, the console-on signal and a paused run
`AnomalyGuest` (owned by `OperatorGuest`) holds the board, the stage, the reference frames and the warning tone. The
"console engaged" moment the grace period starts from is an `AnomalyAck` with id 0 and kind `ConsoleOn` (the plan's two
guest messages stay the only ones). While the guest is not connected and ready the host's run does not tick: nothing
ages, spawns or times out. The host sends an `AnomalySnapshot` after every Ready in mode Operator also for Classic, so a
guest learns that the variant is off. Reference frames (Calm, Normal) are 256x144 captures per camera (about 3.7 MB) taken
at engage and refreshed every 2 minutes on a camera that shows no anomaly; a frozen camera fault shows a 256x144 capture
taken at the spawn. The render-scoped stage needs no fallback: the step 1 spike showed `Camera.onPreCull` /
`onPostRender` work with the deferred renderer and PPv2.

### R64. Version 0.9.0, protocol 1.5, files
Messages 0xA0-0xA5 and 0xA8-0xA9, the settings block at the end of `Welcome`, the lobby keys `variant` and `anomaly`;
`RequiredGuestMinor(Operator, anomalies) = 5`, Classic 4. Mod 0.9.0. New hook-audit members: the escalation's `DeSpawn`
postfix, the hitman's fire-window fields, `CultManager.attemptSpawn` and `normalSpawnLookUp`, `HackerManager.triggerHack`
and `OpenForHacks`, `GameManager.HackerManager`, `CurrencyManager.AddCurrency`, `DoorTrigger.DoorTransform`. Files as the plan
lists, plus `Core/Anomaly/AnomalyRun.cs` (the run that ties scheduler, validator, danger, planner and score together) and
`Game/Modes/Operator/Anomalies/AnomalyGuest.cs`; camera faults live in `AnomalyStage` (no separate `CameraFaults.cs`).

### R65. What the anomaly smoke changed
- **Changed repaints**: the material copy gets a saturated colour (red, green or blue; black was dropped) and a white main
  texture. A plain tint of a dark texture in a dim room (the dead drop room's shelves) changed 13 pixels; repainted it is
  plainly another colour.
- **Extra falls back**: when the host's spot has no room for the copy, the guest tries the area's other spots a camera of
  the prop sees, and places a prop up to 1.2 m wide on the spot anyway (a person fits there). The street's newspaper
  stands rendered no visible copy in the smoke (their collider mesh seems not to be a render mesh); the smoke uses the
  maintenance room for the second Extra area. To check in the human run; if it stays invisible the stands lose Extra.
- **Comparing the two worlds**: the host's picture of a camera differs a little everywhere from the guest's (its main
  camera stands elsewhere, so distance-faded lights differ), so the smoke compares only the pixels the anomaly changed:
  there the hacker's picture must be nearer to the guest's "before" than to its "after" (75 %+; measured 98-100 %). Cameras
  in infrared are compared in infrared on both sides.
- **A smoke-side reset resends the snapshot** (the guest's board drops a stale lock with it).
- The figure is the baked cult male of the guest's enemy pool (a standing person), drawn flat near-black; the primitive
  person is only the fallback.

## Operator + anomalies: review fixes (11 Oct 2026)

The chunk review (docs/reviews/anomalies.md) approved it with three medium findings; these points record how they were
fixed and which look issues went with them.

### R66. The anomaly run has its own clock; the hacker's pause stops it
`AnomalyHost` keeps a `RunClock` (Core): real seconds that pass only while the host's game is live and **not paused**
and the guest is connected and ready. Everything of the run reads it (ages, the 5 s acknowledgement timeout, the 30 s
lock, the 60 s quiet after a threat, the planner's retry, hold and cooldown, the fade of a confirmed anomaly), so the
game's pause menu (time scale 0, phase still Live) stands the whole run still instead of letting anomalies age and the
limit send a threat into the pause; a lost guest does the same (it used to stop only aging and spawns). While paused the
host answers a report "not live" (the card says NOT NOW: THE GAME IS PAUSED OR OVER); the guest does not send one (its
REPORT buttons read PAUSED) and holds its own lock countdown while the host's `Paused` flag is set.

### R67. The big view shows the camera's whole frame
The review measured that the console's big view showed only the middle ~52 % x 75 % of the selected camera's frame (the
panels cover the rest), while the props survey, the scheduler and the smoke judged visibility on the whole frame: six
of the smoke's cases were not visible on the console. Now the main camera keeps rendering the whole screen, but its
projection is an off-centre frustum (`PictureFrustum`, Core) that puts the camera's own 16:9 frame (its field of view,
the same frame as its feed) exactly into the console's **picture** rectangle (`ConsoleLayout.Picture`: the view's width,
below the OSD lines, above the REPORT button; 828x466 of the 1600x900 canvas). The frustum is set as a physical camera
(sensor size, focal length, lens shift), not as a projection matrix: the game's post-processing layer resets the
projection matrix before every render (the first smoke run showed the old crop), and a physical camera's reset projection
is rebuilt from its lens; the console restores the plain camera and its field of view when it closes. Around the picture a near-opaque dark
plate covers the widened rest of the render, so the picture reads as one camera frame and the panels sit on dark glass.
While the console is on, the main camera's
`PostProcessLayer` (the hacker's-eye grading, exposure, film grain and TAA) is switched off and switched on again when
the console closes: with it the big view was much darker and grainier than the same camera's feed (the smoke's open
maintenance door was plain in the feed and barely visible on the big view), and the feed is the picture the props survey
and the anomalies' visibility are measured on; the console's own CRT overlay keeps the CCTV look.
This holds in Classic mode E too (the guard also sees the whole frame now). Objects on the big view are about half as
large as before; the props floor of R61 (100 px of the 256x144 ID render) is now about 55x35 px of the picture at 1080p
and 35x25 px at 720p. The frozen fault, the reference view, the camera-fault static, the blackout static, the grain and
the glitch bands cover the picture only; the threat banner sits at the picture's top. The anomaly smoke checks every
non-fault case on the console's own screenshots inside the picture (before against after, a second "before" for the
noise).

### R68. Stills in the console's resolution and light; the hitman rung in the game
The frozen camera fault and the reference frames are 512x288 captures (R63 said 256x144: the 5x enlargement was blocky and
told "frozen" at a glance) taken in the camera's current light (IR when its picture is IR). A reference is not taken while
its camera has no signal, and is retaken as soon as the camera's light changes (normal / IR), still not while an anomaly is
on it. The VHS clock stands still while the big view shows a frozen fault. About 13 MB for the reference frames of the 30
default cameras. The anomaly smoke now also sends the hitman rung through `Escalation.Fire` and the game's own fire
window, ends his visit with the game's `DeSpawn` and checks that the postfix disarmed him again (the game had not armed
him). Not changed (low findings, see the review's fixer notes): the cult's `DeSpawn` re-arm (L-1), a VPN-deflected hack
counting as the escalation (L-2), the restore of a piece whose `Apply` threw (L-3).

## Installer (11 Oct 2026)

### R69. One-click installer that fetches BepInEx from its official release
The owner asked for an installer because unzipping by hand went wrong for the friend (the F8 panel did not open).
`tools/package-installer.ps1` builds `dist/WTTG2MP-<version>-installer.zip` from the tested friend zip (same DLL):
`Install.bat` -> `install.ps1` finds the game through Steam (registry, `libraryfolders.vdf`, `appmanifest_720250.acf`;
folder picker as fallback), refuses BepInEx 6 or x86, installs BepInEx 5.4.23.5 x64 only when missing by downloading
the official GitHub release (or a copy of that zip placed next to the installer), copies the plugin and the README and
unblocks the files. `Uninstall.bat` removes the plugin, and BepInEx only when our installer put it there (marker file)
and the player agrees. This keeps R11: no third-party binaries in our zips. Tested on a stand-in game folder (fresh
install, reinstall, uninstall) and with Steam detection on the owner's PC.

## Cheats (11 Oct 2026)

Owner request (11 Oct 2026, during the first play session with his friend): "a way to turn on cheats, e.g. add DOS coins,
trigger things, etc.". Built without a game run (the owner was playing on this PC): unit tests and the build only; the
human checklist is in docs/playtests.md, smoke runs come later.

### R70. One switch per session, set by the host before the game; a config entry for single player
The host's lobby switch **Cheats for both players** (config `[Cheats] AllowInMultiplayer`, off by default) is a host setting
like the anomaly variant (R50): it is copied into the session when hosting starts, follows the lobby on the title, and
locks while the host's game is live (it applies to the next New Game). It travels at the end of `Welcome` after the
anomaly block (protocol **1.6**; a 1.5 reader stops before it, a 1.6 reader of a 1.5 host reads "off"), in the Steam lobby
data (`cheats` = 1/0, so an invite shows it) and in a `CheatState` message (0xB0) after every Ready and whenever it or "no
threats" changes, so a change on the title between runs reaches a connected guest. A 0.9.2 guest can still join (the mode
needs no new minor): it skips the cheat messages and simply has no cheats. With **no session**, `[Cheats]
AllowInSinglePlayer` (also a switch in F8 while no session runs) turns the cheats on for the local player; it is not locked.

### R71. Host authority: one validator for both players, requests like the remote actions
Every cheat runs in the host's world (or the single player's), never in a mirror world. The hacker's own panel and the
guest's `CheatRequest` (0xB8) go through the same Core `CheatValidator`: a known cheat, cheats on, live, not paused, the
night not over (mutex LOCKED), the amount, a cooldown per cheat shared by both players (0.5-60 s), then the cheat's gates
against the host's world (mutex idle, no power lock-out, power on/off, not being hacked, the night's threats begun,
anomalies on). The game side then runs it through the game's own entry points (R72), which keep their own gates; a
refusal from there is `Failed` with the game's reason ("the cult has no spawn where the hacker is (KITCHEN)"). The host
answers every request with `CheatResult` (0xB1) and sends `CheatEvent` (0xB2) for every cheat that ran, by either player.
The line is built from the event on both sides (Core `CheatText`: "Cheat: +500 DOS coins by the Operator", with the
result's detail in brackets) and goes to the mod log, the cheat window's log and, on the host, a toast; on the operator's
side also the console's event log. The guest's panel greys a button out while its request waits (10 s, then "no
answer"). The guest's world gets every result the way it gets any change: through the M2/M4 mirror and the PC state.

### R72. The cheats and the game's entry points (read in the decompile for this chunk)
| Cheat | How | Gates (ours + the game's) |
|---|---|---|
| DOS coins +/- (amount, +100, +1000) | `CurrencyManager.AddCurrency` / `RemoveCurrency` (the game's removal stops at 0; never a negative add) | amount 1-100,000 |
| Hitman (Lucas) | his private `stageHitmanPatrol`, as his fire window calls it (window flag cleared first) | mutex idle, no lock-out, power on, no hack (his own gates) |
| Cult (Noir) | `CultManager.attemptSpawn` (picks a spawn for the hacker's room, sets the mutex) | mutex idle, power on, a normal spawn for the hacker's location (else refused, so the game's location-wait is never left armed) |
| Police trace: 60 s left | the trace's start stamp moved so 60 s remain; the game's Update warns (scanner, 30 s) and rolls at 0 | the night's threats, the hacker online with a running trace, more than 60 s left |
| Police scanner warning | the private `PoliceManager.triggerWarning` (raises `FireWarning`; only the owned scanner listens) | the scanner owned |
| Blackout / breaker on | `ForcePowerOff` + the random blackout disarmed (as the operator's cut, R23) / `SwitchPowerOn` | as R23 and the night's threats (R78) / power off |
| Doll maker | `ReleaseTheDollMaker` (public; it also begins the night's threats, as in the game) then his private `triggerDollMakerSpawn` | not yet activated or satisfied, his release window not fired yet (R78), mutex idle, power on |
| Breather | armed: his next `PlayerSpawnedToDeadDrop` roll is won (R73) | the night's threats, the first delivery picked up |
| Hacker attack | the private `triggerHack` (window flag cleared first, as its Update does; the VPN still rolls) | `OpenForHacks`, the hacker online (R78), mutex idle, no hack running |
| Virus | `VirusManager.ForceVirus` (it writes the save at once, as the game does on a virus) | - |
| Skip time +10 min / +1 h | `gameHour`/`gameMin` moved forward, the minute stamp reset, `TimeData` saved and `UpdateClockEvents` raised, as the minute tick does; capped at 3:59 AM (4 AM is "TIMES UP!", a loss) | not at 3:59 AM yet |
| Free delivery | the shop's own `ShipProduct` with the shipped flag, as the shop's ship timer does (the drone delivers; picking it up activates it); an open shop page refreshes (`RefreshMe`) | not owned, not already on its way, the required product owned, stock left |
| Reveal the next key | `TextDocManager.CreateTextDoc("KeyN.txt", "N - key")` for the first key file the desktop lacks, as a click-to-file key site does | a key file missing |
| No threats | R73 | - |
| Spawn an anomaly / clear all | the scheduler's own pick now (`AnomalyRun.SpawnNow`: no timing, all placement rules) / the run's clear (void, danger and lock reset) | anomalies on, the operator's console on |

Items offered: motion sensor, police scanner, remote VPN, wifi dongle level 2 and 3 (`HARDWARE_PRODUCTS` 2, 4, 3, 0, 1).
The floppy disk and Blue Whisper are not offered (quest items whose effects were not checked), nor zero-day software
(installs, not deliveries).
The hitman and a cult figure we send for a manager the game had **not** armed are disarmed again after their visit: both
`DeSpawn`s start a new window unconditionally. The hitman's postfix (R56) now also works in single player; the cult got the
same postfix, which also fixes review anomalies L-1 for the escalation.

### R73. "No threats" stands the threat timers still instead of skipping them
The research showed that every scheduled threat is a real-time window (`Time.time - stamp >= window`) checked in an
`Update`. Skipping those `Update`s (a Harmony prefix) would fire every overdue window the moment the switch goes off, and
skipping the breather's or doll maker's `Update` would break a running breather or freeze the marker quest. So while the
switch is on, the host adds `Time.deltaTime` to the start stamps every frame (hitman, cult normal spawn, police trace,
random blackout, hacker attack, the doll maker's release delay and his marker timer): their elapsed time stands still and
they run on from there when it ends; nothing is patched for them. Our update may run after the managers' in a frame, so
each held timer also keeps at least 3 s of its window (a frame hitch can never carry a nearly due one over the edge).
The cult's `attemptSpawn` is skipped with its window armed again (its `Update` clears the flag before the call; without
the re-arm its normal spawns would be gone for the run). The event-driven rolls fail while it is on: the cult's normal spawn
(also its location wait), its dark spawn on a power cut and its lights-off check are skipped (the lights-off check re-arms
when the lights come on again, as in the game), and the breather's roll gets a losing seed (the trick below). The anomaly
limit waits (no escalation). A threat already running goes on, and cheats still send threats. The switch ends with the world. The breather cheat uses the same trick the other way: a
one-shot prefix on `PlayerSpawnedToDeadDrop` sets a `UnityEngine.Random` seed whose first `Range(0, 100)` is below 20 (he
wins at every key count; the game's roll is that method's first random number) and the postfix restores the game's
random state; it is used up only by a visit where the game really rolls (threats begun, first delivery, mutex idle).

### R74. What was left out, and why
- **God mode**: every death starts by deleting the save (`ClearGameData`) and handing the camera and controls to a
  `*Jumper`; the game over comes seconds later. Blocking the game over would leave the camera hijacked, the mutex and
  `LockSave` set and the save gone. Only stopping threats before they start is safe: that is "no threats".
- **A police raid now**: a raid cannot be survived (no despawn path; every branch arrests) and leaves the mutex set. The
  survivable version is the trace at 60 s: the operator sees the countdown and the hacker can go offline.
- **Opening a timed site directly**: the sites answer by the game minute; the time skip moves the clock into a site's
  window, which is the game's own rule. **Forcing a key discovery** (`ForceKeyDiscover`) was left out: it changes the
  run's difficulty for good (threat activation, hitman, cult modes); revealing the key text does not.
- The cult's dark spawn and light jump as cheats (near-certain death, R56).

### R75. Saves
A cheat changes only what the game itself saves, in the host's (or single player's) own save, through the game's own
save calls: coins and shop flags (saved in memory, written at the game's next autosave), the clock's `TimeData`, the
virus (written at once, as the game does), the doll maker's release and the threat activation, key text files. The guest
never runs a cheat, and its saves stay blocked as before (D6). Nothing writes a file of ours.

### R76. UI
**F9** (`[Cheats] PanelKey`) opens "Cheats.exe" on the hacker's side (also the ghost-test guest and the single player):
coins (amount field, Add / Remove, +100, +1000, the current coins), the threats, time, free deliveries, the key, the "no
threats" switch, the anomaly cheats when the host runs the variant, the last answer (green or why it was refused) and the
last eight cheat lines; three columns, 12-13 unit text (the R48 floor), hover help on every button. While it is open in a
game the player's controls are locked and the cursor is free, like F8: both windows share one reference-counted lock
(`Kit/GameLock`), and the game's `CursorManager` no longer re-locks the mouse while one is open (the 0.9.1 fix covered only
the console). The operator's console gets a third left tab, **CHEATS** (the tabs read MAP / PC / CHEATS while cheats are
on; F9 shows it, M goes back to the map) with the same view in two columns, the coins from the PC state. The F8 lobby
shows the host's switch, the single-player switch (no session) and, for the guest, the host's switch read-only. The
mirror overlay moved from F9 to **F11** (a saved F9 is moved on start).

### R77. Version 0.9.3, protocol 1.6, files
Messages 0xB0 `CheatState`, 0xB1 `CheatResult`, 0xB2 `CheatEvent` (host -> guest) and 0xB8 `CheatRequest` (guest -> host),
the cheat switch at the end of `Welcome`, the lobby key `cheats`. New files: `Core/Cheats/CheatTable.cs` (ids, groups,
gates, cooldowns, amounts, items, the log text), `Core/Cheats/CheatRules.cs` (validator, guest tracker, history),
`Core/Protocol/CheatMessages.cs`, `Game/Cheats/CheatCenter.cs` (both roles), `Game/Cheats/CheatActions.cs` (the game calls,
"no threats", the breather's roll), `Game/UI/CheatView.cs`, `Game/UI/CheatPanel.cs`, `Game/UI/Kit/GameLock.cs`, tests
`CheatTests.cs`. The hook audit lists every member the cheats touch.

### R78. What the code review changed (before the first test)
An independent review of the chunk against the decompile found no broken field or patch and these points, all fixed:
- **Hacker attack offline**: the game's hack window re-arms with a zero freeze stamp when it runs offline, which fires hacks
  offline and pushes the next one back by the whole uptime on reconnect. The cheat now needs the hacker online.
- **Doll maker twice**: his marker phase runs with the mutex idle before `IsActivated` is saved; a second door visit then
  overlapped the marker timer. The cheat is refused once his release window has fired (he came this run).
- **No threats** now also holds the doll maker's marker timer (it ends in a kill), keeps a 3 s margin, and re-arms the
  cult's window when it skips its spawn (R73).
- **Blackout before the threats**: the breaker's `SwitchPowerOn` arms the random blackouts, so a cheat blackout would have
  started them early; the blackout cheat needs the night's threats (the breaker cheat does not: it is the player's click).
- **Free delivery with the shop open**: the shop's own `RefreshMe` runs on every shop item after the delivery, so the item
  reads "shipped" and cannot be bought a second time.
- **Window lock**: `GameLock` gives back the controls' state of the moment the first mod window opened; a lock the game
  took meanwhile (a jumpscare) would be undone. The F9 window therefore closes whenever the enemy mutex or the hack state
  changes. (F8 behaves as before.)
- **Welcome's anomaly block must not grow** any more: a 1.6 peer reads the byte after it as the cheat switch; the comment
  in `AnomalySettings.Read` says so. New settings go at the end of the message.
- Left as is: skipping the cult's lights-off check leaves its timer stale until the lights come on again (the game gets
  easier, nothing breaks).

## Camera fixes and the stuck doll maker (11 Oct 2026, 0.9.4)

From the owner's first live session (0.9.1, the friend hosting as the hacker, the owner as the Operator).

### R79. Every camera must stand inside its space, checked in the game

The owner's CAM 22 (maintenance room) looked through walls at odd angles with the city backdrop where a wall should be,
CAM 21 (balcony) showed a dark plane under the skyline, CAM 23 (street) a flat backdrop with a dark wall plane. A camera
spot is now measured against the scene's colliders (`Game/Smoke/CameraCheck.cs`, verdict in `Core/Config/CameraFit.cs`,
unit-tested): an overlap test of the camera's body (0.08 m: the corners of the 0.05 m near plane at a 95 degree view),
and a 32 x 18 ray grid through the view, each ray cast once against front faces and once with back faces. The renderer
culls back faces, so a ray whose first surface is a back face looks through a wall from behind (the backdrop shows
where the wall stands). A camera fails when its body touches geometry, more than 1 % of its rays meet a back face first,
or more than 1 % meet a surface closer than 0.2 m. The `building` smoke fails when any camera does not fit and checks
that the old spots of the maintenance room and the street are caught; the one-instance `camaudit` smoke measures and
renders every camera (1080p, lights on, the breaker cameras with the switches off) and any spot listed in
`BepInEx/wttg2mp/camaudit-cams.txt`, for trying spots without a rebuild.

Audit of all 25 cameras of 0.9.3: 22 fit, the maintenance room (inside its ceiling, 89 % of the rays on back faces) and
the street (11 % back faces: the dead drop's walls are one-sided, built to be seen from the alley) fail, the desk is
0.09 m from the wall behind it (fits at 0.08 m, picture unchanged). The balcony fits the geometry but showed the wrong
picture (R80). Every other camera's 1080p picture was looked at: inside its room or corridor, looking along the path
in (doors, corridors from the stairwell door to the elevator, the stairs, the lobby door and desk, the alley from the
street end to the fence); no change needed.

### R80. The three cameras

- **Maintenance room**: (25.67, 42.26, -1.85) sat in the room's ceiling plane at the far corner. Now (26.0, 41.85, -4.6),
  pitch 25, yaw 25, fov 90: just inside the door, looking over the room (whiteboard, closet, shelves, workbench, lamp);
  whoever comes in passes under the camera. The room's inside is x 25.35-27.5, z -4.88 to -1.59, ceiling 42.23.
- **Balcony**: the game's `DistanceLODS/Outside` group (fire escape, balcony props, the fake rooms 703 and 903) has a box
  x -8.1..3.5, z 1.4..7.4 and a cull distance of **0.1 m**; the camera at z 7.6 stood 0.2 m outside it, so the group was
  off for the big view (Camera.main stands at the camera) and the picture was the slab under the skyline. Now
  (3.0, 42.7, 6.3), pitch 25, yaw -110, fov 90: inside that box and within 3 m of the apartment's group, so the fire
  escape, the apartment's window and the balcony floor show. `ViewLods` gives the big view and the feeds one rule for
  the game's DistanceLOD groups (the spot or the eye point 1 m below it within the cull distance, or a hot zone under the
  camera) and forces them on with the game's own `OverwriteCulling` while the big view stands there.
- **Street**: dropped. The street is backdrop: the lobby door teleports the hacker into the alley at x 9 and the alley
  mouth (x 2.9) teleports back, so nobody walks on the street; its building walls are one-sided. The alley cameras
  (from the street end, at the dead drop, from the fence) cover the arrival, the path and the door. Its anomaly targets
  (two newspaper stands, five floor spots) went with it. "Lobby & street" now has six cameras, 24 in all.

Existing camera files: a line that still holds one of these three old defaults exactly is replaced (or removed for the
street) on load (`CameraTable.Migrate`); lines moved by hand or picked with F10 stay.

### R81. The doll maker's visit while the hacker is away from the PC

`DollMakerManager.triggerDollMakerSpawn` takes the enemy mutex (DOLL_MAKER), locks the breaker out and sets the save
lock at once, but stages him at the door only on the hacker's next `computerController` enter. A hacker who is out
(hallway, balcony, dead drop) left the game holding all three with nobody at the door, for as long as he stayed away.
The console's banner follows the mirrored mutex ("Someone is at the door") and every power action is refused while the
mutex is held, so the Operator saw a visitor that was not there and could not act (the owner's screenshot: banner for
good, "Cut the power: refused, not while something is out there"). The host's own game was in that state too; no hook
of ours missed an end, the game simply has none until the PC.

- In a hosted session the host's prefix lets the visit wait on the game's own 30 s retry (the branch it takes when the
  mutex is busy) while the hacker is not at the PC, so nothing is held while he is away and the visit still starts with
  him at the PC (within 30 s instead of at once). Single player is unchanged.
- The doll maker's mutex also spans the power trip and the time until his talk in the apartment; the banner now says
  "The visitor cut the power" after the trip and "Someone is behind the hacker" at the talk instead of "at the door".
- **Watchdog** (`Core/State/ThreatWatchdog.cs`, host, once a second): a hold of the mutex or the lock-out with no threat
  figure in the world (hitman, proxy, cult, doll maker or his door light, SWAT, breather), nothing the game waits for
  (power off after a trip, the doll maker's trigger armed in the apartment) and no threat event for 5 minutes is
  released: the doll maker's pending visit is unhooked from the PC and re-armed on the retry, the mutex goes idle, the
  lock-out and the save lock go, the console's running threats end. It covers paths no hook sees (a cheat, a time skip,
  a threat whose end the game never reaches); a player death or the night's end resets the host as before.
- **Only the held threat's figures back a hold, and only away from the parking spot.** The game parks every figure it
  despawns at the world origin (`DeSpawn` sets the position to zero; the building stands at y 39 and up, the alley at
  z 200), and the hitman keeps one of his four renderers on there. The first watchdog asked "is any figure's renderer
  on", so the parked hitman backed every hold and nothing was ever released: the threats smoke's stuck state stayed
  ("The visitor is waiting for the hacker", releases 0). Now a DOLL_MAKER hold is backed only by the doll maker (or his
  door light, or a wait for the hacker), a HITMAN hold by the hitman or his proxy, CULT by the cult figures, BREATHER
  by the breather, POLICE by the SWAT men, a lock-out alone by any figure; a renderer within 5 m of the origin is
  parked. The probe names what it found (`OperatorHost.LastBacking`, in the smoke's report). The threats smoke now shows
  the release in the game (docs/playtests.md).

### R82. Version 0.9.4

The camera table (24 cameras), the doll maker prefix and the watchdog change no message: protocol stays 1.6, a 0.9.3
peer can join. The cheats smoke (`-mp-cheats=on|off` on the command line, never written to the config) closes review
M-1; after its two smoke bugs were fixed (the hitman's proxy kept walking after the smoke ended him and brought him
in about 30 s later, the trace's reset ran before the console was read) it passes from both sides (docs/playtests.md).

### R83. The ui smoke counts the console's cost in milliseconds per frame

The ui smoke's FPS check ("the console UI costs under 10 %") failed on 0.9.4 at 18.1 % (152.8 vs 186.5 fps). Measured
on the real game: the feeds render 8 times a second with the console shown and hidden alike, about 2.9 ms of CPU each,
so they are not in the difference; the LOD groups each feed of the shown page switches on are the same under the camera
fixes' rule and the spot-only rule before it; the code that runs only while the console is shown did not change. The same
build gave 18.1, 10.4, 11.9, 9.9 and 6.0 % in five runs, the 0.9.3 build 4.5 and 10.0 %: the noise of two games on one
GPU at 160-220 fps (vsync off), where 10 % of a frame is under 0.5 ms and a fixed cost is a larger share of a shorter
frame. The check is now the median of four alternating shown/hidden pairs (3 s each) of the extra milliseconds per
frame, against 10 % of a 60 fps frame (1.67 ms; `Core/Ui/FrameCost.cs`, unit-tested); the share stays a fact, and the
feeds' renders per second and CPU time per window and the LOD groups per shown feed are reported too.

## Player model (12 Oct 2026, 0.10.0)

The avatar part of M5, built before mode A so the Operator sees the hacker as a person in mode E (owner answers of
11 Oct 2026: a human model of the game, colours clearly not Lucas Holmes, the guard's short dark brown hair, the CCTV
face blur). D11's primitive ghost stays as the fallback.

### R84. The model is the game's Adam, copied inert at runtime and recoloured per player

**Survey** (smoke `pmsurvey`: every animator and skinned mesh of the loaded world, rendered from a studio below the world;
`BepInEx/wttg2mp/pmsurvey/`). All human models are enemies kept hidden in `EnemyPool`, plus one NPC:

| Model | Look | Clips | Verdict |
|---|---|---|---|
| `Hitman` (Lucas Holmes) | bald, black suit, white shirt, pistol | idle, walkSlow1, look idles, door/jump scares | the one to avoid; lends idle and walk clips |
| `SwatMan2` x4 | helmet, goggles, vest, rifle | standIdle, walk, rush, crouchIdle (all holding the rifle) | a uniform, no face |
| `CultMaleGame` | white mask, black T-shirt, jeans | idles only | the cult's mask is the cult |
| `CultFemaleGame` | masked, hammer | idle, jump scares | no |
| `Breather` | hood, surgical mask, blue gloves, blood | idle, walk, rush, jump scares | a killer's look; lends the run clip |
| `DollMaker` | manikin face, apron | speech, jumps | no |
| `AdamLOL/Adam` (the ending NPC, `AdamLOLHook` keeps him hidden in every world) | a real face, **short dark hair**, suit, white shirt, tie | only "clap" | **chosen** |

**Why Adam**: the only human with an ordinary face and short hair (the owner preferred a model that already has short
hair, so no hair mesh is generated), not a threat anyone fears on sight, and present in every world. His suit is black
like Lucas's, so the colours change: the body texture is recoloured (Core `Recolor`, unit-tested): near-black unsaturated
pixels are the suit (jacket, trousers, tie) and get the look's colour with their shading kept, bright unsaturated ones the
shirt; skin stays; the shoes share the suit's black and are left alone through a box of the texture measured on the atlas;
the head texture's dark pixels are the hair (and brows) when the look has a hair colour. The texture is drawn into a
render texture on the GPU (the game's copy is not readable), read back once per look (~110 ms for 1024x1024), kept in
memory; nothing is written to disk.

**Looks** (Core `PlayerLooks`, easy to change: `[PlayerModel] HackerSuit/HackerShirt/HackerHair/GuardSuit/GuardShirt/GuardHair`
in `wttg2mp.cfg`, `#RRGGBB`; a bad entry is logged and the default kept):

| Player | Jacket | Shirt | Hair |
|---|---|---|---|
| Hacker (the host in modes E and A) | burgundy `#6A1E28` | charcoal `#3C4048` | the model's own near-black |
| Guard (the friend in mode A) | navy `#1E2E52` | light blue `#B4C8DE` | dark brown `#2E1C10` (was `#3E2716`, see R89) |

Neither is black and white; the two shirts differ by brightness, so they tell apart in infrared too. In mode E only the
hacker is ever seen (the Operator sends no avatar).

**Inert copy** (`Game/Avatar/InertClone.cs`): the template is instantiated under an inactive holder, so no `Awake` or
`OnEnable` of the game runs on the copy (no singleton such as `HitmanBehaviour.Ins` is overwritten), then every component
but transforms, mesh renderers, mesh filters and the animator is destroyed (dependents before what they require): game
behaviours, colliders, rigid bodies, NavMesh agents, audio, lights, cameras, particles. The animator's events are off. The
copy lives on layer "Ignore Raycast" like the ghost. The smokes check it (no collider, camera, listener, audio source,
character controller, and no behaviour outside our namespace and uGUI).

**Fallback**: when `AdamLOL`, the hitman's rig or a bone is missing (a game update), or `[PlayerModel] Enabled = false`, the
primitive ghost is built as before, with the reason in the log.

### R85. Animation: the enemies' mocap retargeted onto Adam, procedural poses on top

Adam has no idle or walk clip. All four rigs share Mixamo bone names, but playing the hitman's clips on Adam directly
broke the arms: the clips carry bone positions and local rotations in the hitman's bone axes (smoke `pmsurvey`'s
transfer sheet). So a clip plays on a **hidden, stripped copy of its own rig** (a `PlayableGraph` mixer evaluated by hand),
and each driven bone's change from its rest rotation is carried to Adam's bone: Pt = Ps * Gs^-1 * Gt in the model's root
frame (Core `Retarget.MapGlobal`, unit-tested with bones of other local axes). Both rest poses come from the meshes' bind
poses (both A-poses); Adam keeps his own bone lengths, the hips get the clip's bob scaled to his height. Sources: the
hitman's `idle` and `walkSlow1` (a calm walk), the breather's `rush` for running (legs and hips; his arms reach for a
knife, so the arms keep the walk's swing at a faster rate). Adam's bones are first put at their bind pose (the scene copy
holds stale values) through the mesh that binds each bone with the fewest bones (the hands and head meshes carry some
bones unweighted with stale bind poses); his eye bones are bound away from the sockets, so each eye mesh gets a twin bone
seated between that side's brow and cheek bones.

**Pose mapping** (Core `AvatarMotion`, unit-tested; it uses only what `AvatarState` already sends, no wire change):
- `PLAYER_STATE` HIDING hides the model (as the ghost), DESK and COMPUTER sit, COMPUTER types, BRACE pushes the door;
- idle / walk / run weights from the controller state (RUNING) and the measured speed (moving above 0.25 m/s, run from
  3.6 m/s), smoothed over 0.18 s; the walk clip's rate follows the speed (1.15 m/s natural), backwards plays it in reverse;
- the body faces the walking direction (or its opposite when backing up, more than 110 degrees from the look) and turns
  at 360-540 degrees/s; standing still it follows the look once that is 50 degrees off; the head turns to the look within
  75 degrees (70 seated) and pitches -50..60;
- ducking from the eye height over the feet (0.6 m is a full duck), legs by two-bone IK under lowered hips;
- leaning (the game's head tilt, the peephole) from the eyes' offset over the feet, bending the spine up to 30/35 degrees,
  faded out while walking;
- seated: hips at seat height, IK legs with the feet in front, the yaw taken when the player sat down, the model placed so
  its eyes are the sender's eyes (the roam root means nothing at the desk); arms on the desk or forward to the keyboard.

The network state is interpolated as before (100 ms behind, `InterpolationBuffer`), then smoothed again in the pose
mapping. The model is scaled so its eye height matches the camera height of the local player (same prefab on both PCs:
0.89, Adam is a tall man). The name tag stays above the head bone (it follows ducking and sitting) where a player sees the
other with their own eyes, and is hidden on security camera pictures (R86).

### R86. The CCTV face blur: per picture, the head box projected with that camera, a GPU mosaic of that rect

Of the two cheap options the task named, the **projected rect** was chosen over a camera-only pixelated billboard: a
billboard can only show a fake mosaic (without a grab pass it cannot pixelate what is behind it), would need a layer
that only security cameras render (the big view is the game's own main camera) and would hang in the air when the head
turns. The rect method blurs what the camera really saw there, so it follows the head through every pose and works the
same on every picture:
- each avatar gives a face box (from the head bone: centre, the head's own axes, 0.22 x 0.28 x 0.25 m scaled); its eight
  corners are projected with the very camera that rendered the picture (`WorldToViewportPoint`: the big view's lens shift
  counts), Core `FaceBlur.RectFromViewport` takes the bounds plus an 18 % margin, at least 4 pixels, clamped to the picture
  (a box cut by the near plane covers the whole picture side it reaches into), and `FaceBlur.Grid` picks 7 blocks across
  the larger side (fewer only when a block would be under 2 pixels); both unit-tested with a Core pinhole camera;
- a face behind a wall is skipped (a ray from the lens to the face's centre and to its top), so the patch does not show
  where someone stands behind a wall; since R89 only an opaque mesh's own collider counts as a wall (the blur fails
  closed: glass, invisible blockers and bare colliders never hide a face);
- the rect is scaled down on the GPU in two bilinear steps (a block is the face's average colour) and drawn back with point
  filtering through the game's `UI/Default` shader with alpha forced to 1 (the deferred picture's alpha is 0);
- **where**: `FeedRig` blurs every security camera render it makes after its final step (thumbnails normal and IR, the
  anomaly stills and reference frames, smoke captures); the big view (the main camera at the selected camera) gets an image
  effect added after the night-vision one, so it covers the final picture. `FaceBlurRenderer` keeps every avatar of any
  mode, so a later mode's cameras get the same blur by calling it.
- **Name tags** are hidden on security camera pictures: a CCTV picture has none, at 2 m the tag covered a third of the
  picture and the patch, and the console's map and HACKER panel already name the hacker. While the console is on every
  view is a camera, so the tag is off; `FeedRig` also hides it around each render for later modes.
- **Cost**: a few blits of tiny textures per patch: the `pmfeeds` smoke measured 0.057 ms of CPU per picture (projection,
  occlusion rays and drawing; 8516 pictures), and the `ui` smoke's console cost stayed at 0.32 ms per frame (budget 1.67 ms).
  `[PlayerModel] FaceBlur = false` turns it off.

### R87. Smokes of the chunk and runtime facts

- `pmsurvey` (one instance): the model survey above (`pmsurvey.txt`, renders, the transfer sheet, Adam's textures).
- `pmodel` (one instance): both looks in a studio, twelve poses on a contact sheet (`smoke-pmodel-poses.png`), the copies
  inert, the blur on a 256x144 and a 1920x1080 picture (the face's rect a flat mosaic, nothing else changed), no patch
  through an opaque wall but one behind glass, an invisible blocker and a bare collider (R89), the game's enum values,
  and the night-vision chain on the model.
- `pmfeeds` (two instances, TCP, mode Operator): the hacker seated at the desk and at the PC, then stood up by the desk's
  own switch to the roam controller (locked) and moved by the smoke along a collision-checked floor line in front of the
  main room camera (13 m to 5-6 m and back: an armchair and a table stand under that camera), through the thumbnails, 2 m in front of the hallway camera (turning four ways,
  ducking), and in the dark main room in IR. Checked: the model, the poses, a patch in every frame the face was in the big
  view (2363 of 2363 in the final run), the thumbnails, the IR picture and IR feed, the close-up feed a mosaic against the same capture with
  the blur off.
- Facts: build of a model 110-190 ms (texture recolour ~110 ms of it, once per look), clip speeds walk 1.15 m/s (no root
  motion in the clip, the default) and run 4.2 m/s, scale 0.89.

### R88. Version 0.10.0, protocol 1.6 unchanged, files

No message changed: protocol stays 1.6 and a 0.9.4 peer can join (it shows the ghost; the hacker's look does not depend on
the other side). The hook audit was unchanged in 0.10.0 (R89 adds nine enum values; the new game references are compile-time: `AdamLOLHook.Ins`,
`HitmanBehaviour.Ins`, `BreatherBehaviour.Ins`, `roamController.HeadTiltHolder/DefaultCameraPOS`). New files:
`Core/Avatar/{AvatarMotion,Retarget,FaceBlur,PlayerLooks}.cs` (Quat and Vec3 got their operators),
`Game/Avatar/{IAvatarView,InertClone,ModelKit,PlayerModel,Recolorer,FaceBlurRenderer}.cs`,
`Game/Smoke/SmokeRunner.{PlayerModel,PlayerStudio,PlayerFeeds}.cs`, tests `PlayerModelTests.cs`. Config section
`[PlayerModel]`.

### R89. Review fixes (12 Oct 2026, still 0.10.0)

From `docs/reviews/pmodel.md` (verdict: accept; two medium findings, eight low):
- **The face blur fails closed (M1).** The occlusion rays used to skip a face behind any collider, so a face seen through
  glass or past an invisible blocker stayed sharp. Now a hit hides the face only when it is the collider of a mesh drawn
  opaque right there (`FaceBlurRenderer.Opaque`): an enabled mesh renderer on the collider's own object, casting more than a
  shadow, its bounds around the hit, every material below the AlphaTest queue (2450) without alpha keywords or a
  transparent/fade/cutout/glass shader. Anything else never hides a face; the cost of a wrong guess is a mosaic over a
  wall, never a sharp face. A feed classifies the colliders while its LOD areas are switched on (`FeedRig` collects before
  `Restore`), the big view under its own view's LODs. The `pmfeeds` scan over every camera found the real case: **the dead
  drop room door's window** (`NonStatic/Door/Base`, a queue-3000 material): the old test would have left a face at that
  window sharp; now it is blurred on the big view and the feed. The same scan shows what the rays hit first per camera:
  in the apartment 4-10 % of a view is a collider without its own mesh (the main room 14+8 of 336 rays, the desk 28+5),
  the stairwell 4-8 %, the balcony 11 %; everywhere else the first hit is an opaque mesh. So a patch over a wall is rare.
- **The pose mapping's enum values are checked against the installed game (M2).** `HookTargets.EnumValue` reads
  `PLAYER_STATE` DESK, COMPUTER, PEEPING, HIDING, BRACE and `GAME_CONTROLLER_STATE` IDLE, WALKING, RUNING, DUCKING by
  reflection at start-up and fails the hook audit on a mismatch (257 entries now). A cast such as
  `(byte)PLAYER_STATE.BRACE`, as the review suggested, is folded into a constant when the mod is compiled and would not
  notice a game update. A mismatch makes `PlayerModel.TryCreate` fail with the reason, so the other player is the ghost.
- **Look (L1, L2, L5).** The guard's hair: highlights capped at 1.4x the hair colour (was 2.2x) and the default darkened to
  `#2E1C10` (was `#3E2716`); the median hair pixel on the contact sheet is now `#402514`. The body copy's animator is
  switched off before it ever runs, so the game's controller no longer plays Adam's clap on the bones the pose leaves alone
  (fingers and face stay at the bind pose: relaxed, slightly curled hands in every pose). An eye hidden for missing socket
  bones stays hidden.
- **Smaller (L4, L7, L8).** The name tag caches its camera instead of `Camera.main` per frame; a rig that fails to build
  destroys its `PlayableGraph`; the smokes' inert check is an allow list of components (anything else is named);
  `README.md` says that `pmsurvey` writes the game's textures into the install's `BepInEx/wttg2mp/pmsurvey/`.
- **Not done:** L3 (pre-warming the look; the first build stays a ~0.2 s hitch when the other player appears), L6 (no smoke
  runs the ghost fallback with `[PlayerModel] Enabled = false`; human checklist item 8), the rest of L7 (pixel proofs at the
  desk and in IR) and L8's `LabelsHidden` reset. See the review's fixer notes.

## Mode A "Hacker + Guard" (12 Oct 2026, 0.11.0)

Plan M5 on top of the player model chunk (R84-R89): the friend walks the building as the guard in the mirror world, every
shared interaction is a request to the host, and the guard reads a live feed of the hacker's PC. Mode A is the lobby's
third mode, "Guard (A)" next to "Operator (E)" (config `General/Mode = Guard`, `-mp-mode=guard|a`, Steam lobby mode 2).

### R90. The guard's clicks are requests; the guard's world never changes a shared thing itself

The game wires every click as a private handler subscribed to an `InteractionHook` event in `Awake`, so the mod prefixes the
handlers (`Game/Patches/GuestInteractions.cs`): `DoorTrigger.leftClickAction` (open) and `rightClickAction` (lock),
`LightTrigger.triggerLights`, `PowerBehaviour.SwitchPowerOn` (the breaker switch calls it), `ShippedProductObject.pickUpPackage`,
`MotionSensorObject.enterPlacementMode` / `PlaceMe`, `MotionSensorManager.ReturnMotionSensor`,
`DollMakerMarkerBehaviour.wasPickedUp`, `DollMakerMarkerTrigger.placeMarker`, and the PC's `PowerComputerTrigger.powerOnComputer`
and `switchToComputerController.switchToComputerCon`, which only show a notice (the PC is the hacker's). A prefix takes the call
only in the guard's mirror world and never under `Replay` (the M2 mirror and the guard world call the same methods), so the
host, single player, Ghost test (R15 stays there) and the operator are untouched; the host's smoke counts 0 calls taken.

- **State driven.** A result changes nothing visible by itself (only a refusal shows a notice; a locked door also plays the
  game's locked sound in the guard's world): the doors, lights and power come back through the M2 mirror, the rest through
  the guard world (R92). So a host state sent before the result can never undo the guard's action.
- **No cooldowns for the guard.** The operator's cooldowns (R23) stop a remote player from spamming; the guard stands in the
  world, so only the game's own busy states decide (a light switch's 0.75 s, a door in its animation). The validator
  (`RequestValidator`, mode A branch, unit-tested) checks: the door exists, is closed, idle and unlocked (else `Locked`); a
  lock needs a lockable, closed, idle door; the breaker only in a blackout; a box only once and only after the drone let go;
  a sensor only from its shelf or a wall, one at a time, placed within 2.5 m of the guard's head as the host shows it (`TooFar`);
  the marker only where it lies, placed at a tenant door still open on the host; nothing once the night is over. The
  operator's actions are unknown in mode A and the guard's in mode E (`NotGuard`).
- **The placement is the one thing the guard's request writes into the host's save** (review M5 M1), so its values are
  checked: a position or rotation with a NaN, an infinity or a component beyond 100 000 is `Failed`, a location that is not
  one of the game's `PLAYER_LOCATION` values is `UnknownTarget`, and without a fresh pose of the guard (`TryPeerHead`) the
  reach cannot be judged, so it is `Busy` (the guard places again). The check lives in the validator, not in
  `Codec.ReadVec3`: a bad request is answered, not dropped as a malformed message.
- **Only the sensor's spot has a reach test** (review M5 L1). For a door, light, breaker, box or marker the host trusts the
  guard's click (the game's own click needs the crosshair on the object); the state checks above still stop anything the
  host's world does not allow.
- **"Open" is the game's click on a closed door.** An open door is busy in the game and cannot be clicked shut (code map B1,
  R13); it closes by its auto-close. A door that checks its path (the main door) pushes the host's player aside on the host
  and the guard aside in the guard's world when it opens, as in single player (`roamController.MoveOutOfTheWay`).
- Local and unshared stays local: the desk chair, hiding spots, the peephole, bracing, the guard's own flashlight, the lobby
  computer, the dead drop teleports.
- The requests reuse `RequestMsg` with fields appended after its 1.6 body only for the guard's actions (door id, position,
  rotation, location); an operator request is byte-identical to 1.6.

### R91. The host's doors measure the guard too

`DoorTrigger` measures `Camera.main` every 0.1 s (`updatePlayerDistance`, `InvokeRepeating`) and closes an open door once that
is beyond `closeDistance` (the main door's is 1.4 m). A postfix on `updatePlayerDistance` (host, mode A, live) lowers the
measured distance to the guard's head as the host shows it (`GhostManager.TryPeerHead`), so a door the guard opened stays
open while the guard stands in it and closes once the guard walks away (smoke: open 4 s with the guard 1.0 m from the door,
closed after the guard walked 4.4 m away). In the guard's world the mirror opens doors with `LockOutAutoClose` (R13), so
they close when the host's do.

### R92. The guard world: boxes, sensors and the marker as one host state

The plan's postfixes (`ProductsManager.ShipProduct`, `MotionSensorObject.PlaceMe`, `DollMakerMarkerTrigger`) are replaced by
reading the host's world every frame (as R12 does for doors): `GuardHost` reads `ProductsManager.currentShippedProducts`
(each box gets a delivery id, its product, landed or not, its position), the owned sensors (shelf, placed, carried by the
hacker or by the guard) and the marker (lying somewhere with its unit, carried by the hacker or the guard, or not in the
world) with the tenant units still open, and sends `GuardWorld` (0x2B) after every Ready and on change (5 cm counts as no
change); the first state after a Ready is marked full. The guest's `GuardWorldPlanner` (Core, unit-tested) turns it into steps:
- **Boxes.** A new delivery is flown in by the guard's own drone (the game's `ShipProduct`: the guard sees and hears it); a
  box the guest never saw arrive (a full state) is put down directly (`directShipProduct`, then the host's spot). A box gone
  on the host vanishes the way the game's pick-up hides it and goes back to the guest's pool, with the pick-up sound when it
  was the guard's. The guard's pick-up runs the game's own `pickUpPackage` on the host, so the product goes into **the
  hacker's** inventory (inventory is per player; the hacker's PC and threats use it) and a motion sensor box spawns the
  sensor in both worlds (the shelf spots pop in the same order, so slot i is the same spot).
- **Sensors.** The host never enters the placement mode for the guard (the game's pick-up and placement set the host's
  `PLAYER_STATE`, which would take the hacker off the desk): the guard's sensor is hidden on the host, placed with
  `SetPlaceMe` like a saved one, or sent home with `SpawnMe`; the save's placed list and the PC's sensor menu follow through
  the manager's own `MotionSensorPlaced` / `MotionSensorWasReturned` event delegates (the menu is their only listener). In
  the guard's world the guard's own pick-up, placement and return run the game's methods once the host state shows them
  (placement preview, sound, ROAMING after).
- **Marker.** The host runs the game's own pick-up and placement (their events arm the tenant doors and the doll maker's
  quest) and hides the marker icon the pick-up shows on the hacker's screen; the guard's world runs them too when the
  state shows them. Known limitation: those two sounds go through the game's non-positional `AudioSlinger`, so the hacker
  hears the put-down and pick-up wherever the guard is.
- **Other products' objects** (review M5 L4). The guard may pick up any box; the host's `ActivateShadowMarketProduct` then
  spawns the remote VPN, the police scanner, the floppy disk or Blue Whisper in the host's world only (their managers listen
  to `ShadowMarketProductWasActivated`, which the guest never runs). Known limitation: the guard's world shows the boxes and
  the sensors, not those objects; nothing breaks, and the guard has nothing of the hacker's to click. Mirror them only if
  the owner wants it.
- **When the guard leaves** (session end, or a fresh join from a restarted game), a carried sensor goes back to its shelf
  and a carried marker back to the main door; a resume keeps them.

### R93. The hacker feed is the operator console's PC and operator states

The plan's feed postfixes (`AnnBehaviour.GotoURL`, `TheCloud.KeyDiscoveredEvent`, `CurrencyManager`, `PurchaseItem`,
`HackerManager`, `WifiManager`, `VirusManager`, `PoliceManager.triggerWarning`) are not added: the host already reads the PC
for the operator (R32-R35) and now sends the PC and operator states in mode A too. Core `HackerFeed` (unit-tested) compares
each state with the last: address visits (found or not), coins (a purchase shows as "spent"), keys, wifi online / offline /
switched, the police trace's notes (the 60/30/10 s marks, paused offline), a hack starting and ending, the police scanner's
warning (only when the hacker owns the scanner, as on the console), the PC and the browser, and from the guard world the
deliveries (on the way, dropped, picked up). Not in the feed: a virus (no state carries it yet). The browser itself is not
synced (plan). The panel (`Game/UI/HackerFeed.cs`) sits at the top right of the guard's screen: a status block (address,
coins, keys, wifi, trace, hack) and the newest nine lines with the game clock; **F7** hides it (`[Guard] FeedKey`).

### R94. Avatars in mode A, and the blur

The player model chunk already built what the owner asked for (R84-R89): in mode A the host sees the guard as the game's
Adam in the guard's look (navy jacket, light blue shirt, Adam's own short hair recoloured dark brown), the guard sees the
hacker in the hacker's look (burgundy, charcoal) with his name tag; idle/walk/run from the mirrored speed, the duck, the
head following the look, the network state interpolated 100 ms behind and smoothed again; the ghost stays the fallback.
Checked in the game by the `guard` smoke with pixel checks (the host's picture with and without the guard model) near,
far, walking and in the dark room under the host's torch, and the guard's own view. Mode A has no security camera of its
own yet; any later camera view (the guard-down console of M6) renders through `FeedRig`, which blurs every player face
(R86). Mode E was rerun with the model: the `operator` smoke now walks the hacker past the main room camera and saves the
blur pictures (`smoke-operator-blur-*.png`: the big view while walking, the normal big view and feed with a pixel proof
against the same capture without the blur, the thumbnails, the infrared big view and feed).

Review pmodel L3 is done here: when a session's world goes live, the other player's look is recoloured ahead
(`PlayerModel.Prewarm`, behind the start cinematic), so the first appearance no longer stalls for the texture work.

### R95. Smoke `guard` and runtime facts

`tools/smoke.ps1 -Scenario guard` (two instances, TCP loopback): see `docs/playtests.md`. Facts found on the way: standing
the guard up before the start cinematic's last tween has handed over to the desk controller lets that tween seat the guard
again (camera at the desk, `PLAYER_STATE.DESK`): the smoke waits until the guard has been seated for 1.5 s (a human cannot
stand up earlier: the intro holds the controls). A guard standing in the main door's path is pushed by the guest's mirrored
open and the push's end unlocks the controller (the smoke stands beside the door). The drone needs about 18 s from
`ShipProduct` to the drop.

### R96. Version 0.11.0, protocol 1.7, files

Protocol 1.7: the guard's request kinds and appended fields, `GuardWorld`; a mode A guest needs 1.7 (handshake and the Steam
lobby check say so); mode E and Ghost test keep their minimums (1.4/1.5 and 1), so a 0.10.0 friend can still play them with
a 0.11.0 host. New files: `Core/State/{GuardWorld,HackerFeed}.cs`, `Core/Protocol/GuardMessages.cs`,
`Game/Modes/Guard/{GuardHost,GuardGuest,GuardObjects}.cs`, `Game/Patches/GuestInteractions.cs`, `Game/UI/HackerFeed.cs`,
`Game/Smoke/SmokeRunner.Guard.cs`, tests `GuardTests.cs`. Config `[Guard] FeedKey`. The hook audit grows from 257 to 299
entries (the 13 patches and 29 members of R90-R92), all resolved in the installed game.

## M6 defaults (owner may change)

Plan M6 "Rules v1" with the defaults for the owner's open questions 2 and 3 (unanswered, so the plan's defaults hold). All of
them are host settings in one place: Core `CoopSettings` (defaults, ranges, wire format), filled from `[Coop]` in the host's
`wttg2mp.cfg` and sent to the guard in `CoopState`. The lobby (F8, mode Guard (A), host) has the switch for the first line.

| Setting (`[Coop]`) | Default | Meaning |
|---|---|---|
| `GuardDeathEndsRun` | **off** | Off: **guard down**: the dead guard watches the operator console for `GuardDownSeconds`, then the guard's world reloads and the guard stands in the lobby. On: the guard's death ends the run for both (the host's game over "THE GUARD WAS KILLED"). No save is written or deleted either way. |
| `GuardDownSeconds` | **60** | The guard-down time (10-600 s). The console keeps the CCTV face blur on every player model (owner decision). |
| `CultGuardWeight` / `CultGuardAloneWeight` | **1 / 1.5** | Every cult spawn (normal or dark) picks its target: the guard's weight against the hacker's 1, so 50/50, and 60/40 for the guard when the guard is alone (not in the hacker's room). Only when the guard's room has a spawn of that kind. The lights-out desk jump stays the hacker's. |
| `LockPickDelaySeconds` | **10** | The guard at the peephole while Lucas picks the main door's lock adds this, **once per visit** (the game's own lock pick is 10 s). 0 = off. |
| `HitmanHuntsGuard` | on | During Lucas' search a guard in the room he searches (the hacker's room, owner answers 12 Oct 2026) must hide like the hacker: exposed, lit (also lit in a hiding spot) or looking out too often (the game's peek rule) = caught. A guard in the other apartment room is safe. |
| `HuntGraceSeconds` | 2 | A guard still stepping into a hiding spot when the search starts is not caught at once. |
| `HitmanAmbushesGuard` | on | During his visit, a guard outside the apartment who opens the door the game arms for that place meets him (the game's own hallway ambush), once per visit. |
| `BreatherHuntsGuard` | on | The guard arriving at the dead drop gets the game's own breather roll. |

Police, doll maker, blackouts and the night's end follow the plan's table without a setting (R100).

## M6: mode A co-op threat rules (12 Oct 2026, 0.12.0)

### R97. The rules are a Core table; the host decides, the guard's machine runs the sequence
Core `CoopRules.Outcome(threat situation, guard place, guard stance)` is the plan's table, unit-tested over every combination
(11 situations x 7 places x 8 stances) against a second, independent statement of the plan's rows. The place comes from the
guard's mirrored `PLAYER_LOCATION` (main room, bathroom, balcony, hallway 8, the rest of the building, the dead drop), the
stance from the mirrored `PLAYER_STATE`, the flashlight and a "looking out of a hiding spot" bit the guard reports in
`GuardStatus` (the hide controller's peek value, not in `AvatarState`). The hook audit checks the copied enum values. The host
(`CoopHost`) decides; the sequence runs on the guard's machine (`CoopGuest`, decisions D2) through the game's own code, with
the kill-switch lifted for exactly that threat's methods (`GuestSchedulers.Lifted`) and its figures taken from the actor
mirror (`ThreatActorsGuest.Taken`) for the time of the sequence. Protocol 1.8: `VictimStart` 0x42, `VictimOutcome` 0x43,
`GuardStatus` 0x44, `GuardEvent` 0x45, `CoopState` 0x46; a mode A guest needs 1.8 (mode E and Ghost test keep theirs).

### R98. Guard down is a state machine; the death is the game's own game over, taken
Core `GuardLife`: Alive -> Dying (a sequence runs) -> Down (the console) -> Respawning (reload, lobby) -> Alive. The guard's
game reaches the end of a jump by the game's own `UIManager.TriggerGameOver`/`TriggerHardGameOver` (the cult's 5 s timer, the
hitman's `GunFlashGameOver`, the breather's animation event); in a guard world that call is taken while a sequence runs (no
fade, no scene load; the jump's `ClearGameData` was already blocked by the guest's save guard) and the outcome goes to the
host. A game over without a sequence of ours stays blocked as in M4. The console is the operator console of M3 in a read-only
mode (`OperatorGuest.GuardDownView`: no remote actions, the banner "GUARD DOWN (KILLED) - BACK IN 0:42", the name tags off and
the face blur on, R86). The jump's camera effects (the cult's double vision, the flash's lens blur on `MainCameraHook`) are
switched off every frame while the guard is down: the first smoke's console picture was doubled and noisy. After the time the world is left for the title and the session's normal path loads it again (the
guest follows the live host, sends Ready, gets the snapshots); once the intro has seated the guard (R95) the guard is stood
up and moved with the game's own `roamController.SpawnMeTo` to the lobby spot of `SpawnToLobbyTrigger` (the dead drop's way
back). While down or reloading the guard sends no pose, the host hides the guard's model and refuses the guard's requests
(`GuardDown`); a sequence never starts on a guard who is not free. If the host's run ends meanwhile there is no respawn.
**What the guard carries** (review m6 M1): when the host learns the guard is down (the guard's `GuardStatus` Down or the
outcome `Died`), a carried motion sensor goes back to its shelf spot and a carried marker back to the main door, as when the
guard leaves (`GuardHost.ReturnCarried`); the respawned world starts with empty hands, so the host must not keep them "in the
guard's hand". An outcome for a sequence that is not running is dropped (review m6 L1): only the host starts sequences.

### R99. Each threat against the guard, as built
- **Cult.** A host prefix on `CultSpawnDefinition.InvokeSpawnEvent` rolls the target (the weights above) for every spawn of
  the game's normal or dark list, also those sent by cheats and the anomaly ladder. For the guard the host skips its own spawn
  (the mutex, lock-out and save lock the game set stay) and names a spawn of the guard's room by its index in the game's list;
  the guard's game invokes that definition, so its scene-wired spawner, `CultSeePlayer`, `CultPlayerDistance` and
  `StageCloseJump` decide the kill as in single player. **Found by the smoke**: the close jump puts the cult female 0.85 m
  behind the guard and re-rolls every 0.2 s while her trigger capsule reports "in the mesh"; in the guard's world it
  reported that on every roll (10 of 10, while an overlap query found nothing at the check), so the jump never came. After
  10 re-rolls her colliders are switched off until the sequence ends and the game's next roll goes ahead with its own
  jump. Survived = the guard's `CultManager.DeSpawn` ran; the host then runs
  its own `CultManager.DeSpawn` (mutex idle, lock-out and save lock off, a new window). Known limitation: the hacker does not
  see the figure that stands in the guard's world (a toast says the cult came for the guard).
- **Hitman, search.** Postfixes on `HitmanPatrolBehaviour.mainRoomHunt` / `ReachedPatrolExitPoint` / `HitManManager.DeSpawn`
  start and stop a Core `HuntWatch` on the host. The game has no jump for someone standing in the room during the search (the
  hacker always hides there), so the caught guard gets the hitman's hallway-door jump where the guard stands: the guard's own
  hitman appears 1.1 m in front, `hallDoorJumpIdle` then `hallDoorJump`, and his gun flash ends in `GunFlashGameOver`. If the
  animation event never comes, the guard is down after 8 s anyway. The search goes on for the hacker.
- **Hitman, lock pick.** While he picks the lock (his `lockPick` animation until his next one) a guard at the peephole in the
  main room adds `LockPickDelaySeconds` to the game's lock-pick timer, once per visit. **Plan correction**: the plan also named
  "bracing the main door"; the real game has a brace only at the dead drop door (`braceController`), so only the peephole holds
  Lucas. The delay needs his lock-pick timer still running (more than 0.25 s left): the `lockPick` flag lasts until his next
  animation, which waits while the hacker is busy (review m6 L3).
- **Hitman, ambush.** During a visit (mutex HITMAN) a door the guard opens by request that the game arms for the guard's
  place (`CoopRules.AmbushDoors`, the table of `HitManManager.outSideMainRoomAction`) springs that door's own jump class
  (`HitmanFloor1Jump` ... `HitmanStairWayDoor10Jump`, created by name) in the guard's world, once per visit.
- **Held doors (plan correction).** The game arms its jumps on the door events of the host's world. A guard's door request is
  opened with the game's own `ForceOpenDoor`, which raises those events, so the guard opening the main door while Lucas comes
  to it, or a door armed for the hacker's place while he waits outside, would spring the **hacker's** jump. The host refuses
  those doors to the guard during a visit (`HeldShut`, "something holds it shut from the other side"); the plan had no rule for
  this. The bathroom door too while the hacker is in the bathroom during a visit (he is not hiding, so no search): the game
  puts `HitmanBathroomJump` on that door's open event (`mainRoomAttackAction`, `checkBathroomDoorJump`; review m6 M2). It is
  held from the start of the visit, a little before the game arms it.
- **Breather.** The guard's game reports arriving at the dead drop (`PlayerSpawnedToDeadDrop` is switched off on the guest; a
  postfix sends `GuardEvent`); the host runs the game's own roll (`PlayerSpawnedToDeadDrop`, so keys, the first delivery, the
  night's threats and the cheats' armed roll all count) and, won, sends the sequence; the guard's game wins its own roll by a
  seed (the R73 trick) and runs the whole breather locally, bracing included. Survived = its `TriggerSafeDeSpawn` or the guard
  leaving the dead drop; the host then calls its `PlayerLeftDeadDrop` (mutex idle). A lost roll gives the host's save lock back.
- A sequence without an outcome is released by the host after 260 s; a guard who leaves releases it at once.

### R100. Police, doll maker, blackouts, the night's end
No new mechanics: a police raid, the doll maker's kill, time's up and the ending end the hacker's run as before. New: the host
now sends threat events in mode A too, and the guard's game plays the same end with the game's own screen: "ARRESTED" when the
guard was in the apartment or on the balcony, "THE HACKER WAS ARRESTED" outside, "THE HACKER: <reason>" for a death, the
game's ending scene for the ending (`CoopRules.RunEndText`). A guard who is down sees the end on the console. Blackouts stay
shared (either player flips the breaker, M5), the doll maker's marker stays the guard's to carry (M5).

### R101. Saves
A guard death writes and deletes nothing: the guest's save guard blocks the jump's `ClearGameData` as always, the taken game
over has no save call, and the host only releases its threat through the game's own end methods. With "guard death ends the
run" the host sets `DataManager.LockSave` and plays `UIManager.TriggerGameOver`, which itself touches no save: the host's save
stays as the last autosave left it (unlike a hacker death, whose jump deletes it). The smoke counts every `ClearGameData` call
on the host.

### R102. Version 0.12.0, protocol 1.8, files
New files: `Core/Rules/{CoopRules,GuardLife}.cs`, `Core/Protocol/CoopMessages.cs`, `Game/Modes/Guard/{CoopHost,CoopGuest}.cs`,
`Game/Smoke/SmokeRunner.Coop.cs`, tests `CoopTests.cs`. Config `[Coop]`, command line `-mp-guard-death=ends|down` (never
written). New hook-audit entries: the six host and four guest patches above, the cult's spawn lists, the hitman's lock-pick
timer and data, the jump classes by name, the lobby spawn, and the 21 enum values the rules copy. Core code throws
`IOException` for bad wire values: `InvalidDataException` compiles and passes the unit tests but does not exist in the game's
Mono (the first smoke run failed on it).

## Mode A fixes 1 (23 Oct 2026, 0.12.1)

The owner's answers of 12 Oct 2026 and the first live bug from the owner's and his friend's first mode A session (23 Oct 2026).

### R103. The owner's answers, built
- **Lucas searches only the hacker's room** (review m6 I1). The game's search picks its patrol points by the hacker's
  `PLAYER_LOCATION` (`HitmanPatrolBehaviour.pickPatrolPoint`: the main room's for a hacker in the main room, the bathroom's
  for one in the bathroom). Core `CoopRules.SearchedRoom(hackerLocation)` names that room (main room, bathroom, else Unknown)
  and the search row of `CoopRules.Outcome` takes it: a guard is hunted only when standing in that room; in the other apartment
  room, on the balcony or anywhere else the guard survives the search, also exposed and lit. `HuntWatch.Observe` takes the
  searched room from the host every frame (`CoopHost.SearchedRoom`, the smoke's `hackerloc` override counts too). The table
  test walks threat x place x stance x searched room (11 x 7 x 8 x 3) against the second statement of the rows, and explicit
  cases cover both readings of I1. The guard's warning names the room: `CoopState` carries `HuntRoom` (one byte appended, protocol
  1.8 unchanged; a 0.12.0 host sends none and the guard gets the old "searching the apartment" warning), so the guard reads
  "Lucas is searching this room - hide ..." in the searched room and "Lucas is searching the bathroom - stay out of it" in
  the other. The other reading of I1 (Lucas waiting at the bathroom door for a hacker who did not hide) is not a search, so
  it hunts nobody; the bathroom door stays held shut for the guard as in review m6 M2.
- **No name tags on security camera pictures.** This was already the behaviour since R86 and R98: every feed render
  (thumbnails, IR, stills, the anomaly pictures) goes through `FeedRig.RenderInto`, which hides every avatar's tag for that
  render (`FaceBlurRenderer.BeginCctv`/`EndCctv`), and the console's big view hid them through `LabelsHidden` while the
  console is on (mode E and the guard-down console of mode A). New: the big view's own effect (`FaceBlurEffect`, on the main
  camera exactly while the console is on) hides the tags for each of its renders too, so a tag cannot show in the frame the
  console is switched on in, before `GhostManager` set `LabelsHidden`. The face blur is unchanged. In the world (mode A: the
  guard and the hacker meeting) both players keep their tags.

### R104. Deliveries that waited for the drone never reached the guard (live bug, 23 Oct 2026)
**What happened.** The host (hacker) bought nine items; the host log has "delivery #1..#9 is on its way" and the guard picked
up #1-#5, #8 and #9. #6 (police scanner) and #7 (motion sensor) never showed at the dead drop, while the later #8 and #9 did,
and the shop kept "SHIPPED!" for them. #5, #6 and #7 were bought within a few seconds.

**The game's shipping (decompile).** The shop's ship timer sets `productIsShipped` and calls `ProductsManager.ShipProduct`,
which pops a `ShippedProductObject` from a pool of five (`PooledStack`, which makes a new one when empty) and calls
`DroneDeliver`: the box is shown and clickable at once, and `DroneBehaviour.DeliverPackage` either takes it (parents it to the
drone) or, **while the drone is busy, only adds it to `pendingProducts`**; the drone flies one box at a time (about 18 s to
the drop, 3 s hanging, then the way back) and takes the next from its queue when it is back. The pool **instantiates its boxes
under `shippedProductsParent`**, the same parent `DroneDrop` puts a delivered box under. The "SHIPPED!" button clears only in
`ActivateShadowMarketProduct`, which the pick-up runs (`ShadowMarketProductWasActivated` refreshes the shop).

**The cause.** `GuardObjects.Landed` was "the parent is the products' parent". A box waiting in the drone's queue has that
parent, so the host sent #6 and #7 as landed, at the pool's spot (the origin: #6 was the pooled box of the picked-up #3,
whose pick-up timer had moved it there; #7 a never-used pool box). The guard's planner treats a new landed box as one it never
saw arrive and puts it down directly at the host's position (`directShipProduct`, then that spot), so the guard's world made
#6 and #7 at the origin, below the building, instead of flying them in; when the host's drone later brought them to the drop,
the guard's world already had them and changed nothing. On the host they lay at the drop, but the hacker never went there,
so for both players they never arrived, and the shop stayed "SHIPPED!" because nobody picked them up. #4, #5, #8 and #9 were
each shipped while the drone was idle, so they read as flying. The unit test `DeliveryTests` replays that night on a model of
the game's pool, queue and timers and gets exactly #6 and #7 wrong with the old rule. The host's validator had the same blind
spot ("a box only after the drone let go"): a click on a queued box would have been accepted. The Remote VPN "SHIPPED!" in the
owner's screenshot is most likely #9 on its way (its stock reads one VPN owned, so #9 was not picked up yet when it was taken).

**The fixes (0.12.1).**
- **The real phase.** Core `Deliveries.PhaseOf(underDropParent, waitingForDrone)`: Queued (in the drone's `pendingProducts`),
  Flying (under the drone), Landed. `GuardObjects.Phase` reads the drone's queue; a queued box is not landed for the guard
  world, the validator ("still on the drone"), the hacker feed's "dropped" line or the guard's own world. A queued box goes to
  the guard as "on its way", so the guard's drone queues it too, in the host's order.
- **The pick-up's timer (a second way to lose a box).** `pickUpPackage` hides the box, puts it back into the pool at once, and
  one second later moves it to the origin through a `TimeSlinger` timer. A delivery shipped within that second gets the same
  object; if the drone is idle it takes it, the timer then moves it off the drone, and it is released somewhere else than the
  drop. Single player hardly meets this (the hacker cannot be at the drop and at the shop), but with the guard picking up while
  the hacker buys it is a real race, and in the same frame it would also give the new delivery the old delivery's id (the host
  numbers boxes by object). A host postfix on `ProductsManager.productWasPickedUp` (mode A, live) takes the box straight out of
  the pool again into Core `PoolHold`, which gives it back once the timer has moved it to the origin (at least 1 s, at most
  120 s; the pool makes a new box meanwhile if it runs empty). The hacker's own pick-ups count too.
- **The guard's world lets go of its drone's box.** A box picked up on the host while the guard's drone still has it (the
  guard's drone runs a network delay behind): one still in the guest drone's queue leaves the queue, one under the drone is
  only hidden and goes back to the pool after the drone dropped it (else the pool could hand the drone's own box to the next
  delivery).
- **The guard finds a box where the hacker would.** New planner step `SettlePackage`: a guest box that has lain for 3 s more
  than 1.5 m from the host's landed box (a tumble off the pile, a box made at the wrong place by 0.12.0, a box that fell on the
  guard) is put at the host's spot (`GuardGuest.Settled` counts them; logged).
- **Checked and unchanged.** Our pick-up is the game's own `pickUpPackage` on the host, so it frees the spot (`productWasPickedUp`:
  off the shipped list, back to the pool), ends the shipment and resets the shop exactly as the game's click does
  (`ActivateShadowMarketProduct`: inventory, `productIsShipped` and `productIsPending` off, saved, the shop refreshed). Every
  delivery lands at the same drop point (the drone's path), so boxes pile up there as in single player; the host numbers each
  delivery once per box object while it is shipped, and with the hold no object comes back within the frame of its pick-up,
  so two deliveries never share an id. Neither doors nor the guard standing at the drop touch a delivery: the drone flies a
  path outside, the dead drop has no lock, and the guard's model on the host has no collider (`InertClone`); in the guard's
  world a box can fall on the guard and roll, which the settle step covers.
- New hook-audit entries: the postfix, `ProductsManager.shippedProductPool`, `BehaviourManager.DroneBehaviour`,
  `DroneBehaviour.pendingProducts` and `currentShippingProduct`.
- **Smoke, written, not run** (the owner was playing): the `guard` smoke's new step `RapidDeliveries` (after the hacker feed):
  the host ships the remote VPN, the police scanner and the floppy disk in one go; all three fly in for the guard; the third is
  `Queued` on the host and in the guard's world and the guard's click on it is refused `Busy`; the first lands in both worlds
  and the guard picks it up while the others are on their way (the host's hold count goes up); the host ships Blue Whisper and
  the level 2 wifi dongle while the drone is busy; all four remaining boxes land in the guard's world within 300 s, each within
  1.5 m of the host's; the guard picks every one up (accepted, gone in both worlds); the shop shows none of the five shipped;
  the held boxes are back in the pool.

### R105. Version 0.12.1, protocol 1.8 unchanged, files
0.12.1 connects to 0.12.0 both ways (the appended `CoopState` byte is ignored by 0.12.0, missing from a 0.12.0 host); the delivery
fix is mostly the host's, so a 0.12.1 host already sends the right phases to a 0.12.0 guard, but both should use 0.12.1. New
files: `Core/State/Deliveries.cs`, tests `DeliveryTests.cs`. Not yet run in the game (see `docs/playtests.md`).

## Owner answers (23 Oct 2026): M7 mode B "Director" (docs/questions-m7.md)

Answer: "1a, 2a, 3b, 4a, 5a, 6a".
- **Q1 budget:** normal: start with 3 points, +1 every 30 s, at most 10 saved.
- **Q2 who sends threats:** only the director; the game's own random threats are paused for the run (back if the director
  leaves).
- **Q3 Lucas:** only once the game itself has armed Lucas (as in the normal game, later in the night).
- **Q4 warning:** a vague cue 3 s before a deadly threat ("You feel watched..."), nothing for knocks, blackouts and hacks.
- **Q5 direct kill:** no; only threats the hacker can survive with correct play.
- **Q6 winner:** yes; the hacker wins by reaching the ending, the director if the hacker dies or time runs out at 4 AM;
  a summary card with the result, the threats and a timeline on both screens.

**Game microphone (owner answer from the 23 Oct 2026 play session, built in 0.13.0).** In the second mode A night (host log
`2026-10-23-host-modeA-2-lucas.log`: Lucas' visit, lock pick, then "Hitman Kill (ASSASSINATED)") the hacker hid in the bathroom
while talking to the guard on voice chat, and Lucas caught him. The game's own microphone check heard the voice chat: the
option `Options.Mic` is on by default (`OptionDataHook.Awake` writes it for a fresh options file), `MicManager` opens the
microphone when the world goes live if the option is on, and `HitmanPatrolBehaviour.mainRoomHunt` counts loud levels while
Lucas searches the room and then stages the caught doom. Decision:
- In **every multiplayer mode** the game's microphone check is **off by default**. The host's lobby has the switch **"Game
  microphone (Lucas hears you)"** (config `[Host] GameMicrophone`, off; locked while the host's game runs, because the game opens
  the microphone when the world goes live). With it on, the host's game uses the player's own Mic option as in single player.
  A guest's game never listens in a session (its world never runs Lucas' search for its own player; mode A's guard is judged
  by the host's rules). Single player is unchanged.
- The player's options are **never rewritten on disk**: the game keeps one `Options` object, the same one its options lookup
  writes, so the override is in memory only (Core `GameMic` + `MicOverride`, game side `Patches/MicCheck`): applied every frame
  in a game world and in a prefix on `MicManager.gameLive`, given back when the world ends or the session stops, and a
  prefix/postfix pair on `DataManager.WriteOptionData` (the pause menu's mouse sensitivity saves through it) writes the
  player's own value and takes the override again after the write. Unit tests `GameMicTests`; the `operator` smoke checks on
  both sides that the option reads off in a session, that the player's value is kept and that a write gets it (passed
  24 Oct 2026, both `*_game_mic_off`).

## M7: mode B "Director" (24 Oct 2026, 0.13.0)

Built from plan M7 with the owner's answers of 23 Oct 2026 as the defaults (Q1 Normal, Q2 director only, Q3 Lucas once the game
armed him, Q4 vague cue, Q5 no direct kill, Q6 a winner and a summary card).

### R106. Step 0: what the decompile says, and what changed for it
- **Going offline during a hack** (fairness rule 5): not possible. `HackerManager` disables the desktop's `GraphicRaycaster`
  and makes the hack overlay block raycasts, so the wifi menu's disconnect cannot be clicked. Rule 5 stays as planned: no police
  trace while the hacker is being hacked, no hacker attack while the trace has less than 90 s.
- **The breather's seeds** (the risk in the plan): `CheatPatches` gave "no threats" the losing seed even when the breather was
  armed (`win = armed && !lose`). Now an armed breather wins unless "no threats" is on; under mode B's hold he wins only when
  his gates pass at the roll (`CheatPatches.BreatherMayWin`: grace, respites, mutex idle, not hacked), otherwise the roll is
  lost and he stays armed for the next visit. The cheats keep their behaviour (cheats are off in mode B).
- **`StageManager.ManuallyActivateThreats`** checks its own `threatsActivated` flag: a second call does nothing. The "Wake
  the building" card uses it as is.
- **The doll maker under the hold**: the R73 hold also stands his marker timer still, which would freeze his quest for ever
  after the director sent him. Mode B's hold (`CheatActions.HoldTimers(holdMarker: false, ...)`) leaves the marker timer
  alone; his release delay stays held, so he only comes when the director plays the card.
- **The police trace under the hold** (found while building): the hold stands the trace still, so the card's "60 s left"
  would never run down. While the director's trace runs the hold leaves the police timer alone; the release ends when the
  trace starts a new window (the game's roll went the hacker's way, or another network: more than 65 s left) or the world ends.
  **Changed 7 Nov 2026 (0.14.2, R116): the hold no longer stands the police trace still at all** (owner answer: the game's own trace
  runs as in single player); the release now only marks the card's own window (other threats wait, the respite follows it).

### R107. The rules as built (Core `Director/*`, unit-tested in `DirectorTests`)
- **Gate order**, which decides the deck's status line: the card and its trigger, live / night over / paused, once per run,
  already armed, cooldown, **budget**, the trap limits, then the **standing gates** (threats begun, Lucas armed, the scanner,
  the first delivery, the doll maker still to come, the threats not yet awake for "Wake"), then the **situational gates**
  (opening grace, respites, one threat at a time, not hacked, power, lock-out, online, at the PC, the trace's seconds, a cult
  spawn where the hacker is). A trap is armed when everything but the situational gates passes, and it fires on the first frame
  its trigger has held 1 s and every gate passes; a gate that fails at fire time (also after the cue) puts it back to waiting.
- **Q3 "b"** reads the game's own `HitManManager.hitmanActivated` (set by its key count). A Lucas card before it says "the game
  has not armed Lucas yet" (or "the night's threats have not begun").
- **Q5 "no"**: no Raid card and no `Deadly` setting; fairness rule 1 is unconditional.
- **The breather's card** is a trap by nature ("at the next dead drop visit"), never expires, can be cancelled; his cue (Q4)
  comes at the roll, not 3 s before (the roll is the moment he is sent).
- **Respites**: "lethal busy" is the enemy mutex not idle (and not LOCKED) or the director's trace running; "any busy" adds
  the power off and a hack. The 90 s / 20 s respites start when the busy state ends. Regeneration also stands while the mutex is
  held, while the host is paused (the run clock, R66) and while the director is not connected (also before the first join).
- **Survived and the closest call**: a lethal card that fired is survived when the hacker is safe again (the busy state ends);
  if no busy state follows within 60 s it counts neither way. A death names the director's card only while that threat still
  ran ("The hacker died (ASSASSINATED) at 2:14 AM after the director's Lucas trap 'outside the apartment'").
- **The result** (Q6): the game's ending (`ThreatText.Ending`) = the hacker wins; a game over = the director wins ("TIMES UP!"
  by time, any other text as a death); the world ending otherwise (the host left) = no winner. `Winner = false` shows the
  summary without a winner.
- **The director gone for good**: the host's session back to `Listening` after the director had been ready in this run (the
  resume window ended, or a Bye). The hold lifts for the rest of the run, the hacker gets a small toast "The director left: the
  game's own threats are back", and the timeline notes it.
- **The trace card** (changed 7 Nov 2026, R116): playable only when the game itself could run a police trace now
  (`DirectorRun.GameCouldTrace`: threats begun, mutex idle, online, a trace counting), and then only while the trace has more than
  1:00 left; the game's own trace runs in mode B (the hold never holds it), the card only shortens it. The robot uses the same check.
- The cards run through the cheats' entry points (R72) with `CheatActions.Run`, the knock through `OperatorHost.Knock` (the
  director's world replays it on the "fired" event), the Message card as the ping banner "DIRECTOR name: text".

### R108. Mode B on both sides, protocol 1.9, version 0.13.0
- Host: `Game/Modes/Director/DirectorHost.cs` (the run on the anomaly run's `RunClock`, the hold flag `CheatCenter.DirectorHold`
  next to "no threats", the cue toast, the summary card on `HostToasts`, the state at most 4 per second and after every Ready).
  The host's mod log gets every line ("10:41 PM run 14:05 Director: Lucas armed (outside the apartment), 6 points"); the host
  shows no toast for the deck, only the cue. Cheats are off in mode B (the lobby greys the switch) and the anomaly variant is
  mode E's only.
- Director: the operator console in a third role (`OperatorGuest.DirectorView`): every camera, map and PC feature, the deck in the
  right panel instead of the remote actions (`OperatorConsole.Deck.cs`), the BUDGET meter and the GRACE/RESPITE/HELD badge in the
  top bar, the armed traps with CANCEL, the summary card over the view. Keys Q-P select cards 1-10, Enter sends (lethal cards
  need a second press within 3 s), Backspace cancels the newest trap; 1-9 stay the cameras.
- Messages 0x80 `DirectorState`, 0x81 `DirectorResult`, 0x82 `DirectorEvent`, 0x83 `DirectorSummary`, 0x88 `DirectorPlay`, 0x89
  `DirectorCancel`; the director settings after the cheat switch at the end of `Welcome`; the Steam lobby key `director` (the
  budget preset). Protocol **1.9**: a mode B guest needs 1.9 (the handshake and the lobby check refuse an older one with the
  reason); modes E and A keep their minimums, so a 0.12.1 friend still joins them.
- Config `[Director]` (Budget, Source, LucasFrom, HackerCue, Winner, StartPoints, RegenSeconds, Cap, RespiteLethal, RespiteAny,
  OpeningGrace, TrapExpiry), locked while the host's game runs; command line `-mp-mode=director` and `-mp-director-budget=`.
- New hook audit entries: none for the director (every entry point was already audited); the mic check added four (366 -> 370).

### R109. Review fixes (24 Oct 2026, still 0.13.0; `docs/reviews/m7.md`)
- **M-1:** the director's police trace is also over when the trace stops counting (the hacker went offline: the game's
  `userWentOffline` clears `triggerActive`; or a raid, which the mutex then carries). Before, only a new window over 65 s ended
  it, so going offline (the escape the card names) left every threat card on "a threat is running", no respite and no
  "survived". Back online on the hot network the hold keeps the trace standing, so it stays escaped. (Since 0.14.2 the trace
  runs on the hot network's time: R116.)
- **M-2:** "Only the director sends threats" holds the game's own threats only **while a director is connected or inside his
  resume window** (Core `DirectorRun.HoldsGameThreats`). A night started before the friend joined, or one he never joins, runs
  the game's own threats; when he joins the hold begins (the hacker gets a toast either way, the host's log a line). A night no
  director was ever connected to has **no winner** (`DirectorRun.DirectorSeen`), instead of "THE DIRECTOR WINS" at TIMES UP.
- **L-9:** the selected deck row is a solid cyan face with dark text (`Palette.TextOnAccent`); the review asked for white, but
  the button's hover tint brightens a cyan face to light cyan, where white and grey both read badly and dark text keeps a
  contrast over 7. The director's event log shows whole one-line entries above the footer.
- **L-7:** the cue screenshot is taken 0.6 s after the toast is set, so `smoke-director-cue.png` shows it.
- Left as they are for the owner's call: L-3 (a modified guest could queue two deadly cards in one frame), L-4 (the doll
  maker's release begins the night's threats; not gated on "threats begun"), L-5 (the breather's cue at his roll), L-6 (a
  refund at the cap is counted in full in the summary), L-8 (plan details not drawn: the trap icon on the map, pips vs meter,
  no hold line on the host's F8).

## 0.13.1: link to the WTTG2 Assistant (25 Oct 2026)

### R110. A link, a key and a button; nothing bundled
- The fan tool "WTTG2 Assistant" (FierceThundr, GPL-3.0, <https://fiercethundr.github.io/wttg2-assistant/>) is opened in the
  player's own web browser with `Application.OpenURL`. It is **only a link**: none of its code or text is copied or shipped, so its
  licence does not touch the mod; README and the friend's readme carry a credits line (link, author, licence, "linked, not
  included").
- **F6** (config `[Assistant] Key`; F7 is the feed, F8 the panel, F9 cheats, F10 camera pick, F11 overlay) and a **WTTG2
  Assistant** button in the F8 panel, which is drawn on the title screen, in single player and in every mode. The key is read in
  the plugin's own update, so it needs no session. The operator and director console footers are unchanged (the footer is one
  line of text; F6 works there too).
- Address: config `[Assistant] Url`, default the page above. Core `AssistantLink.Resolve` accepts only http(s); an empty or other
  entry (file:, javascript: ...) uses the default, so a hand-edited config cannot make the key open a local file. Tested in
  `AssistantLinkTests`. Version 0.13.1; protocol unchanged (1.9).

## Owner answers (25 Oct 2026)

Answer, in the owner's words: the director gets an **"Auto mode"** switch for when he has to step away. A **robot director** then
plays the deck for him, by exactly the same rules a human director has: the same budget and points, card costs, one threat at a
time, the respites after a deadly threat and after any threat, scares only in the first 2 minutes, Lucas only once the game armed
him, no direct kill, the "You feel watched..." cue. Switching it off gives control back at once. Built in 0.13.2 (R111).

## 0.13.2: auto mode, the robot director (25 Oct 2026)

### R111. The robot is a player of the deck, not a second rule book
- **One set of rules.** The robot (Core `Director/DirectorRobot.cs`) never judges legality: every candidate card goes through
  `DirectorRun.Validate` (the check a human's play gets, the deck's status line) and the play through `DirectorRun.Play`, with a
  `robot` mark on the call. A rule added to the run holds for the robot at once; nothing is copied. It only adds taste.
- **Taste** (all in the robot, none of it a rule): a human-like random wait (first move 4-9 s after the switch, 9-28 s between
  plays, shorter when the budget is nearly full, 3-7 s to look again when nothing was worth it); a **reserve** of 2-3 points
  early and 1-2 later (waived when the budget is full: it then spends); preference for cards that are **legal now** (it plays "Now",
  and the breather's trap only when the deck says READY for it); **variety** (never the same card twice in a row unless it is the
  only one it may play; what it played in its last four plays is 0.35 as likely); a **build-up** over the first 30 run minutes (scares
  and knocks first; virus, blackout, hack and wake from about 3 minutes; trace, cult, breather from 6-9; Lucas from 12; the doll
  maker from 18; deadly cards weigh more the later it is, none before 6 minutes); and a **saving plan** (found by the tests: scares
  cost more than the budget grows, so a robot that spends every point never reaches a deadly card): late in the night it sometimes
  picks a deadly card it could soon play, spends only what the budget can spare above its price, and gives the plan up after 5
  minutes or when the card cannot come (Lucas not armed, no delivery...). While saving it does not repeat the one cheap card left.
- **Deterministic**: its own xorshift generator seeded per run (the same on every runtime); the host seeds with the tick count, the
  smoke and the tests with a fixed seed. No Unity, no clock of its own: it works on the run clock (it stands while the host pauses).
- **Host authority.** The director's button / key `A` sends `DirectorAuto` (0x8A) as a request; the host switches its robot, the
  next `DirectorState` carries the flag. The robot steps after `DirectorRun.Tick` in the host's update, so a switch-off in the inbox
  is handled before the robot's next look: it stops in the same frame and nothing is queued. It also stands down when the
  director's slot is lost for good (the game's own threats are back), when the run ends and when nobody is connected (the budget
  does not grow then either). Auto mode is **per run**: a new night starts with the director at the deck.
- **While it is on** the director's own plays are refused (`DirectorReason.AutoMode`, "auto mode is on: switch it off to play"; the
  deck's lines still show the true state, SEND is greyed, cancelling a trap stays possible). The robot does not take over a
  human's armed traps and does not cancel them.
- **Marks.** Events carry a `Robot` flag: every line, log and timeline entry of a robot card says `robot: ` ("Director: robot:
  Knock sent, 1 point"); `auto mode ON` / `OFF` are events too (phases 12, 13). The summary gains `RobotCards` and `AutoSeconds`
  ("Robot director: 5 of the cards, auto mode on for 12:30"). The winner rule is unchanged (`ResultOf`).
- **Both screens.** The director's console: the button shows `AUTO: ON/OFF` (blinking while on), the budget label ends with
  `· ROBOT`, SEND reads `ROBOT PLAYS`, the answer line says the robot is playing. The hacker's screen (HostToasts): one small tag at
  the top left, `ROBOT DIRECTOR IS PLAYING`; the deck, budget and traps stay on the director's screen as before.
- **Wire**: protocol **1.10** (`RequiredGuestMinor(Director)` 10: an older director would meet the new event phases): `DirectorAuto`
  0x8A, `AutoOn` appended to the state (read only when present), `Robot` appended to the event, summary format 2 (robot fields at
  the end, a format 1 summary still reads). Modes E and A are unchanged.
- **0.13.1 follow-up**: in a smoke run (`-mp-smoke`) the F6 key and the panel button only **log** the Assistant address; no browser
  is opened (`MpConfig.OpenAssistant`); the operator smoke presses F6 through the key's own path and checks it.
- Unit tests `RobotTests` (19): legal cards only (every play re-checked from outside: grace, one threat at a time, both respites,
  Lucas, budget) over six simulated 40-minute nights; scares only in the grace; Lucas waits for the game; respites; reserve; random
  waits; variety (with the "only one it may play" case); the build-up; spending over a long night; off at once and on again waits;
  no director / run ended; determinism by seed; the robot marks in lines, timeline and summary and over the wire; the board; the
  winner rule.

## 0.13.3: Fixes A (2 Nov 2026)

### R112. Keys found and key sites visited are two numbers
- **Report (owner, 25 Oct 2026)**: the friend heard the key sound on a site but found no key, while the console's key count had
  already gone up. The count followed `BreatherManager.keyDiscoveryCount`, i.e. `TheCloud.KeyDiscoveredEvent`, which the game fires
  on the **first visit** of a tapped (key holding) site, before any key is shown (and also once every third hack, and eight times at
  the start of 1337 mode: it is the threats' clock, not a key count).
- **Keys found** (Core `State/KeyTally`, host `Patches/KeyWatch`): a key counts when the game really reveals it, each key number
  once: the key-found sound of a click (`AnnBehaviour.checkToSeeIfPageIsTapped`'s PlainKeyShow and FileKeyShow both play
  `SoundLookUp.KeyFound`; a postfix on `audioSlinger.PlaySound` counts it only while the browser shows a tapped page in a click mode,
  key = the page's `HashIndex + 1`), every `Key<N>.txt` that `TextDocManager.CreateTextDoc` makes (the click-to-file key and the
  reveal-key cheat; the cheat's own key sound is muted for the count with `KeyWatch.Quiet`), and the key files already on the desktop
  of a loaded game. Not counted: a plain-sight key and a key in the page's source code (the game gives no sign the hacker saw them;
  they still show under key sites visited). *Changed in 0.15.2 (R138): both count now, when the page is shown or its source opened.* The reveal-key cheat now skips a key the hacker already found and counts as a found key.
- **Key sites visited**: the tapped websites with `WasVisted` (read with the sites list, once a second): what the game's event
  follows, without the hack and 1337 extras, and right after a load.
- **Nothing the hacker could not know**: both are plain counts; no site is marked as holding a key, the visit log is unchanged, and
  the "found a key" log line now comes only with a real find. Every console with the HACKER'S PC panel (modes E, A, B: the operator
  console in all three roles) shows `keys found 2/8 · key sites visited 3/8` under the status row (tooltip explains both); the
  status row's key number and the guard's hacker feed show keys found (the feed adds the key sites). The director's summary
  "keys" is keys found too.
- **Wire**: `PcState` format 2 appends `KeySites` (a format 1 state reads as 0 key sites; an older reader ignores the trailing
  byte). Protocol unchanged (1.10).
- Unit tests `KeyTallyTests` (file names, first visit is not a find, click sound only on a tapped click page, file and sound count
  once, seed and reset, limits, format 2 and 1).

## Owner answers (2 Nov 2026)

- **L-4 (the "Doll maker" card)**: the card is available only after the hacker has visited the Doll Maker's site, as in the
  game; its deck line says why it is not playable yet; it no longer starts the night's threats by itself.
- **L-5 (the breather's cue)**: keep as is; the cue at his roll is fine.
- **L-3, L-6, L-8** (from the same list): refuse a new threat while one is still pending in the same frame; count a refund at the
  point cap only for what was really refunded; draw the cheap plan details (the trap note on the map, the hold line in the host's
  F8), else note why not.
- **Keys on the console** (report of 25 Oct 2026): show "key sites visited" and "keys found" separately, the latter counted only
  when the game really reveals a key; never show what the hacker could not know yet. Built as R112.

### R113. Director leftovers from the M7 review (L-3, L-4, L-5, L-6, L-8)
- **L-3**: `DirectorRun` refuses a threat card (lethal, blackout, hack) with "a threat is running" while another threat entry is
  `Pending` (waiting for its cue or for this frame's fire), for a play, a status line, the robot and a trap that would start firing;
  after a threat fires in a `Tick`, the rest of that tick treats the world as busy (`w.MutexIdle = false`), so a trap whose trigger
  holds does not fire a second threat on the stale world. Scares and the message still go. Tests: two plays in one frame (one cue,
  one payment), a trap waiting through the cue and the fire tick.
- **L-4** (owner answer above): what starts the Doll Maker's quest in the game is his web page: its `PageEvent` (scene-wired) calls
  `DollMakerManager.ReleaseTheDollMaker`, which sets `dollMakerReleased`, begins the night's threats
  (`StageManager.ManuallyActivateThreats`) and starts his release window; a loaded game restores the flag. The host now reads that
  flag into `DirectorWorld.DollMakerReleased`; the card's standing gate refuses with the new reason `DollMakerNotReleased` ("the
  hacker has not visited the Doll Maker's site yet", short "site not visited"), and the card falls under "lethal only after the
  night's threats began" like the others (a visit began them). The host plays it through `CheatActions.DollMakerCard`, which never
  calls `ReleaseTheDollMaker`: the card only brings a released doll maker to the door now instead of at the end of his window. The
  mode E cheat is unchanged. The robot's saving plan treats the new reason as "cannot come" (it is not in its waitable list).
  **Wire**: the new reason byte would be a protocol error for a 0.13.2 director, so protocol **1.11** and
  `RequiredGuestMinor(Director)` 11; E and A unchanged.
- **L-5** (owner: keep): the breather's vague cue comes at his roll; recorded in R107 and now in his card's help text.
- **L-6**: `Refund` returns what it really gave back (to the cap, whole points rounded) and `Stats.Refunded` and the event's points
  (cancelled, expired, refused) count that; a trap cancelled at the cap reads "0 points back". Test: under the cap all of it, at the
  cap nothing.
- **L-8**: drawn: the armed traps as a note on the hacker's marker on the director's map ("TRAP: Cult (Noir) in the bathroom", amber;
  several: "2 TRAPS: ..."), Core `DirectorBoard.MapTrapNote`; the host's F8 shows "The game's own threats are held: the director
  sends them." while a director night runs with the hold (and "The director left: the game's own threats are back." after the
  hold was lifted). Not drawn, by choice: a separate trap icon on the map (the note on the marker says the same and needs no new
  icon art or placement logic), ten budget pips instead of the meter and a cooldown ring instead of the bar (the meter and bar
  already read well at the console's size), keys for cards 11 and 12 (mouse only, as planned).

### R114. The in-game Assistant panel (0.14.0, owner request of 2 Nov 2026)
- **What**: our own window "Assistant.exe" (uGUI, console style, 560 wide, draggable, 720p and 1080p checked) inspired by the fan web tool
  WTTG2 Assistant (FierceThundr, GPL-3.0) but written from scratch: none of its code, texts or data is used or bundled; README, the
  friend readme and the credits say "inspiration". Unlike the web tool it fills itself from the game. Protocol unchanged (1.11): the panel
  is local, nothing is sent.
- **F6** (config `[Assistant] Key`) now toggles the panel (single player, host, the title screen, and guests); the footer button **Open
  the web Assistant** does what F6 did (`MpConfig.OpenAssistant`, still log-only in smoke runs); the F8 menu keeps a web button
  ("Web Assistant (fan tool; the panel is F6)"). The window locks the player's controls and frees the cursor through `GameLock` like the
  cheat window, and closes when the world starts or ends or when a threat starts or ends (so its lock never outlives the state it
  was taken in). It is not locked for the Operator's console (the cursor is free there).
- **Keys tab** (first priority): the keys of the world the hacker has really been shown, with number and hash value, "keys found n/8 ·
  key sites visited m/8" and a copy button (`N - hash` per line, `GUIUtility.systemCopyBuffer`). It reuses the 0.13.3 `KeyTally` (R112); the
  hashes come from the game's key list (`TheCloud.keys`, key N at index N-1, as the key files and pages write them). Because the panel must
  also work in single player, `KeyWatch` no longer counts only for a host: it counts in every world of the process's own
  (`KeyWatch.Counting`, set by the plugin: not a guest's mirror). `Core.Assistant.KeyBook` lists only keys `KeyTally.Has` says were shown.
- **Sites tab**: the sites the hacker opened, newest first, address and title. Sources: the browser's visits (our own `PcIntelHost`
  instance, the one the operator intel uses, never sent: `Update(null, false)`) and the game's `WasVisted` flags (a loaded game's earlier
  visits). `Core.Assistant.VisitedSites` reduces an address to its site and lists it once. **KEY mark**: the game's own key cue icon
  (`DesktopUI.ANN_KEY_CUE`, which `AnnBehaviour` turns on for a key page only when `InventoryManager.OwnsKeyCue`) is read while the browser is
  open and not minimized; the current site is then marked. So the mark exists only for a hacker who owns the cue and only for what he
  could see; without the cue the tab says how to get it and marks nothing. No other hint of which sites hold keys is shown anywhere.
- **Wifi tab**: network and bars, the police trace as the operator console shows it (`PcIntelHost` state through
  `Core.Assistant.AssistantText.Trace`: running countdown with chance and full time, waiting for the threats, offline with the hot
  network, the raid), and **the passwords of cracked networks**: the game keeps `SteamSlinger.crackedWifiNetworks` (network hash to a flag
  that `CrackWifiNetwork` sets when skyBREAK prints "PASSWORD FOUND"); the panel lists the networks whose flag is set with the
  `networkPassword` the cracker showed. The game keeps that record until it is closed (not in the save), so after a restart a Continue shows
  none: the tab says "remembered until the game is closed". A password typed into the join dialog by hand is not listed (the game does not
  record it). No network that was not cracked is read for its password.
- **Notes tab**: a multi-line field, up to 6000 characters, saved one second after the last edit (and when the window closes or the game
  quits) to `BepInEx/wttg2mp/assistant-notes-<run>.txt` by `Core.Assistant.NoteBook` (UTF-8 without BOM, written to a temp file and moved
  over, failures shown in the tab and kept for the next try). **Per run**: the run id is a 12-hex-digit MD5 prefix of the world's key list,
  which the game keeps in its save, so Continue finds the notes again and a new game starts empty; the id does not reveal the keys.
  Never in the game's save: the smoke checks the save file is byte-identical. Guests in a mirror world use `guest-<host name>`.
- **Who sees what**: the hacker's side (single player, host) gets all four tabs. The guest of Operator, Director or Guard has no PC of its
  own (its game is the mirror of the host's), so its keys, sites and wifi tabs say where the hacker's data is (the console, the hacker
  feed) and only the notes and the web button work; the operator's console already shows the key counts, the trace and the sites.
  Not built (budget, by choice): showing the operator's received PC state inside the panel for guests, the hash of a key site's other
  pages, a cracked-network list that survives a restart (it would need our own record of every cracker run), per-site notes.
- **Tests**: `AssistantPanelTests` (37): the key list shows only found keys with their hash and the copy text, site addresses and marks (a
  mark only when asked, once), the wifi wording and levels, the notes file (saved after the pause, found again by the same run, another
  run empty, capped at 6000, LF only, no BOM, a failed save reported and retried, no run = no file, file names cannot leave the folder).
  Smoke `assistant` (single instance): F6, no hash/password/mark on any tab at the start (all 8 hashes and every secured network's
  password searched for in the visible text), the visits, the cue marking only with the cue, a cracked network, the reveal-key cheat's two
  keys with number and hash, the copy, the notes file, F6 closing, the save untouched; screenshots `smoke-assistant-*.png`. The operator
  smoke's F6 check now checks the toggle, the lock and the web button separately.

## Owner answers (7 Nov 2026)

- **Assistant panel 2**: add all four sections to our own Assistant panel: a Wifi helper, a Tenants tab, a Threat guide and a Lucas
  trainer. Tenants are shown all at once, like the web tool. Rules: every fact comes from the game itself (its code, data and runtime
  state, read with our own code) and every text is written by us; nothing of the fan web tool's code, texts or data tables
  (GPL-3.0) is copied. A wifi password is never shown before the hacker cracked the network. Built as R115.
- **Director's police trace card** (mode B, and the attack deck of mode D): the card may only be played when the game itself could
  run a police trace on the hacker right now, by the game's own rules (`PoliceManager`: the night's threats have begun, the hacker is
  online on a network whose trace the game counts, no raid or other threat holds the enemy mutex). Otherwise the card is not playable
  and its line says why (threats not begun, a threat is running, offline, no trace running; like the Lucas and Doll maker cards). The
  robot director follows the same rule (it validates through the same check). Cheats are not changed.
- **The game's own police trace runs in mode B**: as in single player, the hacker's wifi trace counts down and ends in the game's own
  police roll; the director's hold (R106, `CheatActions.HoldTimers`) no longer stands it still. Everything else the hold pauses
  stays paused. With the trace running, the trace card only shortens a running trace (to 60 s), under the rule above. Built as R116.
- **The Cult (Noir) card in a blackout** (mode B): the director may send the cult card while the power is off too. Fairness rule
  unchanged: only a threat the hacker can survive with correct play. Built as R117.
- **Timed sites in the Assistant**: the Assistant shows which timed deep-web sites are open right now and until when, and when the
  shut ones open next, like the "Timed sites" list on the Operator/Director console: reuse that reader and formatting (game clock,
  open/shut, closes at / opens at with the time left), no second schedule reader. At the top of the Sites tab, refreshing live, in
  single player and every mode. Only the timed sites and their hours: no hint which sites hold keys. Built as R118.

## 0.14.1: Assistant panel 2 (7 Nov 2026)

### R115. Wifi helper, Tenants, Threats, Lucas trainer in the Assistant panel
- **Shape**: the window is 640 wide and has seven text tabs: Keys, Sites, Wifi, Tenants, Threats, Lucas, Notes. The new text pages
  share one list widget (`AssistantList`: a scroll view of `PanelLine`s with a kind per line, pooled text objects per kind, laid out
  again only when the list's signature changed, same console palette, 13 to 15 units of text on the 1600x900 canvas so 720p and 1080p
  read alike). The pages' text is built in `Core/Assistant` (no Unity), the game side only reads the game and draws. Protocol
  unchanged (1.11): everything is local.
- **Availability**: Keys, Sites, Wifi and Tenants need the player's own world (as before, a guest in a mirror world is told where the
  hacker's data is; the mirror's tenants and wifi would be the guest's own random draw, not the host's). Threats and Lucas work in
  any running world (Threats shows the normal-mode numbers and says so when no own world gives the difficulty); Notes works
  everywhere.
- **Wifi helper** (`WifiGuide`, `AssistantData.RefreshWifi`): every network of every dongle spot (`WifiManager.wifiHotSpots`, the same
  `WifiNetworkDefinition`s the game uses), grouped by name, listed in range first and then by kind; a toggle shows only the networks
  that reach the dongle now (`GetCurrentWifiNetworks`). Per network: the kind, the police trace (the game's `networkTrackRate`, the
  1337 first window at 70%, the percentage the roll compares, and the average wait: the roll draws 0..100 so it hits with pct/101, a
  failed roll restarts the full time), WEP: the channel and the port range the open port is drawn from (`Random.Range` with an
  exclusive end, so `[start, end-1]`) with the time the probe needs (10 ports a second), WPA/WPA2: the channel, the injections needed
  (range, exclusive end), how many go out safely per burst (the game takes the network offline at `networkMaxInjectionAmount`, so
  max-1), the wait between bursts (`networkInjectionCoolOffTime`, counted from the last injection of a burst) and the offline time,
  and the crack time of the cracker; where the signal reaches (the room of each dongle spot by the game's own location volumes, a
  room with several spots numbered; the dongle's boost counts, three bars at most). Above the list: the step-by-step commands of
  skyBREAK for WEP, WPA and WPA2 (`wep|wpa|wpa2`, `scan`, `probe`/`inject`, `crack`, then the wifi menu and the password), with the
  scan and crack times **read from the game's cracker components** (`skyBreakWEPBehavior`, `WPA`, `WPA2`) and whether the WPA and
  WPA2 crackers are owned (`skyBreakBehavior.wpaCracking`), the difficulty and the dongle. Not shown on purpose: the BSSID, the exact
  open port and the exact injection count of this run (they are what `scan`, `probe` and `inject` are for; only the definition's
  ranges are shown) and any password that was not cracked: `RefreshWifi` copies a password into the model only for a definition the
  game's own record (`SteamSlinger.crackedWifiNetworks`) says was cracked, and `WifiGuide` writes it only then (unit-tested: a
  secured network that is not cracked, an open network, a cracked flag without a password). Found while reading the code: the
  WPA/WPA2 `crack` command does not take the network offline (only too many injections do); the code map's line to that effect was
  wrong.
- **Tenants** (`TenantBook`, `AssistantData.RefreshTenants`): the game's own tenant table (`TenantTrackManager.tenantData`, drawn once
  when the world is staged, per floor), all tenants at once grouped by floor in the lobby computer's order with unit, name, age and
  notes, a search box (every word must appear in the unit, name, age, notes, the floor or "doll"/"target"). The doll maker's rule is
  the game's own test (`TenantTrackManager.CheckIfFemaleTenant`: the sex flag female, or `canBeTagged`): such a tenant is marked "The
  doll maker can take this tenant"; the marker on any other unit (or none) makes him come for the hacker. The smoke compares the
  panel's flag with the game's method for every tenant.
- **Threat guide** (`ThreatGuide`): one entry each for Lucas (the hitman), the cult, the police, the breather, the doll maker, hacker
  attacks, viruses and blackouts: what it is, how you notice it, how you live, what kills. Written by us from the code
  (HitManManager/HitmanPatrolBehaviour, CultManager, PoliceManager, BreatherManager, DollMakerManager, HackerManager, VirusManager,
  PowerBehaviour); numbers that sit in code are written in (the breather's chance table, the VPN table, the 1337 factors 0.4, 0.7,
  0.95), Lucas's numbers (keys needed, wait, lock picking time, peek limit and check interval) are read from the game's hitman
  definition at runtime, and numbers that live in scene assets and could not be read (the cult's key thresholds, the blackout and
  hacker windows, the virus chances) are left out rather than guessed. "Lucas" is the game's Hitman (the code never names him).
- **Lucas trainer** (`LucasTrainer`, `TrainerAudio`): a quiz of the game's own sounds. The "lock pick" is the door knob rattle
  `SoundLookUp.DoorKnobSFX` that `HitManManager.mainDoorSpawnAction` plays on the main door when it is locked and Lucas starts to
  pick it (the animator's own LockPick1/2 states are animations, there is no other lock pick sound in the code). The similar sounds
  are 16 other entries of the same table (door bang, door slams, item pick-up and put-down, clicks, floor and body hits); only
  entries that hold a clip at runtime are used, the clip is played on an audio source of ours (2D, volume 0.3 to 0.7), not through
  the game's hubs, so no game state changes. The player presses Play, listens, answers; right or wrong is shown with the sound's name,
  with a score, a streak and the best streak, "Hear it again", "Hear the real lock pick" and a reset. About half of the rounds are
  the lock pick, never the same sound three times in a row. Nothing is saved or shipped. Not built: a time pressure mode, sounds of
  the other threats (the footsteps, the breather's cue), a saved best score.
- **Hook audit**: 62 new targets (the fields and members the new pages read, named in `HookTargets`), so a game update that moves
  one shows in the audit.
- **Tests**: `WifiGuideTests` (28), `TenantBookTests` (22), `ThreatGuideTests` (9), `LucasTrainerTests` (19): 78 new unit tests, 862
  in all. Smoke `assistant` is extended (checks for every new tab and screenshots `smoke-assistant-{wifi,tenants,threats,lucas}-720.png`
  and `-1080.png`); **it was not run for 0.14.1: the owner's WTTG2.exe was running during the whole build, so no game was started,
  no smoke was run and nothing was deployed** (docs/playtests.md).

## 0.14.2: the director's police trace (7 Nov 2026)

### R116. The game's own trace runs in mode B; the trace card follows the game's rule
- **Found by the owner**: on the director console the police timer stood at 17:18 and did not move (screenshot of 7 Nov 2026). The
  hold stood the trace's start stamp still every frame (R73, R106), so the hacker's wifi trace never reached the game's police roll
  and the director's trace card was the only way a trace could end.
- **The hold**: `DirectorHost` calls `CheatActions.HoldTimers(false, false)`: the trace is never held in mode B. The "no threats" cheat
  (cheats are off in mode B) still holds it. The hitman, cult, random blackout, hacker attack and the doll maker's release delay stay
  held; the doll maker's marker timer runs as before. The game's own trace therefore counts down, warns (with the scanner) and rolls
  as in single player; when the roll hits and the hacker is safe to take (`processAttack`: not hacked, not peeping, not busy, power on,
  mutex idle) the raid comes, which counts as a lethal threat the director did not play (the run's respite and the mutex gates see
  it as any other). The texts that say "the game's own threats are held" now add "(the police trace still runs)": the hacker's
  toast and the host's log when the director comes, the host's F8 line, the director's deck line.
- **The rule** (Core `DirectorRun.GameCouldTrace`, unit-tested): the game could run a trace on the hacker now when the night's threats
  have begun (`ThreatsBegun`, the game's own `PoliceManager.threatsActive`), no raid or other threat holds the enemy mutex, the
  hacker is online on a network (`PoliceManager.triggerActive` with a network, which `userWentOnline` sets for every network: all
  networks have a trace rate and chance) and the trace is counting. Each failure has its own deck line: "the night's threats have not
  begun", "a threat is running", "the hacker is offline", "no trace above 1:00 (none is running)". The card then also needs the
  running trace to have more than 60 s left (it shortens the trace to 60 s; "no trace above 1:00 (0:42 left)" otherwise), and the old
  gates stay (grace, respites, not hacked, budget, cooldown). The robot director validates every candidate through the same run,
  so it follows the rule without its own copy (`RobotTests`: a night with the hacker offline plays no trace card). The "online"
  trap trigger arms as before and fires only when the rule passes.
- **Not changed**: cheats (the cheat's police trace keeps its own checks), the card's cost (4), cooldown (300 s) and effect, the
  director's trace release window (the other threats wait while the card's 60 s run; 65 s end), mode D's engine (it uses the same
  Core rule when built: see the attack deck in plan.md).
- **Tests**: 864 unit tests (2 new: `The_trace_card_is_playable_only_when_the_game_could_run_a_trace_now`,
  `The_robot_never_plays_the_trace_card_when_the_game_could_not_run_a_trace`). The game side (the hold no longer touching the trace)
  is one argument and is not unit-testable; the director smoke was **not run** (WTTG2.exe was running): docs/playtests.md.

## 0.14.3: the cult card in a blackout (7 Nov 2026)

### R117. The Cult (Noir) card is playable in the dark; the host plays the figure's normal spawn
- **What refused it**: two things. Core `DirectorRun.Situational` returned `PowerOff` for the cult card ("the power is off"), and the
  host's call (`CheatActions.Cult` -> `Escalation.Fire(Cult)` -> the game's private `CultManager.attemptSpawn`) would not have
  spawned anyway: `attemptSpawn` needs `PowerState == ON` and, when the power is off, halves its window and re-arms instead.
- **What the game itself runs in the dark**: only `CultManager.powerWentOff` (a cut while the mutex is idle, after the cult's key
  count armed the power-off attack, rolling 30-90 % by key count): the same bookkeeping as a normal spawn (mutex CULT, `LockedOut`,
  `LockSave`) and then one of `darkSpawnLookUp[PlayerLocation]`. Its sequence is the normal one (the same spawners, the 60 s timer,
  seen and looked away from, the distance threshold that stages the close jump, `DeSpawn` frees the mutex).
- **The choice**: not the game's dark spawn. Its definitions (which rooms have one, the distance and see-player flags) are scene
  assets that this mod has never read or run (the 20 normal spawns were listed by a smoke; the dark ones never), R56 rated them
  near-certain death, and in an unlit apartment the hacker cannot see a figure that stands still 2.5-4 m away. The survivable variant
  the game has is the **normal spawn of the hacker's room** (known table, known flags, run and survived in the smokes), so the host
  does what `attemptSpawn`'s spawn branch does by itself when the power is off (`Escalation.SpawnCultInTheDark`: mutex IDLE and a
  known location with normal spawns required, then the mutex CULT, `LockedOut`, `LockSave`, one random normal spawn of the room,
  `InvokeSpawnEvent`). With the power on nothing changes (`attemptSpawn` itself). The game's `DeSpawn` frees the mutex and the
  breaker lock-out as before, and the postfix that disarms a cult the game had not armed (R56) still applies. The gate for "a spawn
  where the hacker is" stays the normal table (`NoCultSpawn`, "no spawn here"): the same rooms with and without power. Survival is the
  game's: do not walk into the figure's distance, look at it and away, or wait out the 60 s; the hacker still turns the breaker on
  when he wants (the figure's `LockedOut` only holds back the random blackout, `PowerBehaviour.Update`).
- **Where it is the same rule**: Core `Situational` (no `PowerOff` for the cult any more; grace, respites, mutex, being hacked,
  budget, cooldown, `NoCultSpawn` stay), the card's trap triggers (the traps never checked the power), the robot (it validates through
  the same run, so it may play the cult in a blackout; no separate copy), the card's line ("...; also in a blackout") and plan.md's
  card table. The blackout, Lucas and doll maker cards still say "the power is off" when it is.
- **Not changed**: the cult cheat (its gate `PowerOn` in the cheat table stays: cheats are not the director's rule), mode A's
  escalation (`EscalationPlanner` still needs the power on), the cost (5), the cooldown (3 min), the lethal respite, the cult's
  own dark spawn and light jump (never sent, R56).
- **Tests**: 865 unit tests (1 new in `DirectorTests`: playable in a blackout, other gates still refuse, the other power cards still
  refuse, a trap arms; 1 new in `RobotTests`: the robot plays it in a blackout; the old "Cult needs the power" row of the gates
  table is removed). The host part (one function against the game) is not unit-testable; the director smoke was **not run**
  (WTTG2.exe was running): docs/playtests.md.

## 0.14.4: timed sites in the Assistant (7 Nov 2026)

### R118. The Sites tab starts with the timed sites list
- **One reader, one formatting**: the only reader of the game's site windows and clock stays `PcIntelHost` (it already runs for the
  Assistant in single player, `AssistantData.Pc`, and for the console as host in every mode). What the console did with it (open or
  shut by the game's own window rule, the next flip, real seconds left, the sort, "closes 1:15 AM (0:42)" / "opens ..." / "open till the
  end" / "shut for tonight", the clock line) moved unchanged from `OperatorConsole.Pc.cs` into Core `TimedSites` / `TimedSiteRow`
  (`Core/State/TimedSites.cs`); the console and the Assistant both call it, so the two lists cannot drift. The console's output is
  the same as before (it passes the carry since the last state, the Assistant reads live and passes 0).
- **Where**: the top of the Sites tab (a header, the game clock line, one row per site: OPEN/SHUT badge, title, closes/opens time with
  the real time left, tinted when the change is within a minute), above the visited sites list, which moves down. 11 rows of 22 units
  plus the header fit above a usable visited list on the 1600x900 canvas at 720p and 1080p, so no tab of its own.
- **What it does not show**: no address, no "visited" flag, nothing about keys: `SiteInfo` carries a title, an address, a window and a
  visited flag, the tab uses the title and the window only. With the sites not read yet it says "none known yet".
- **Availability**: as the rest of the Sites tab: an own world (single player, or the host's own world in any mode); a guest in the
  host's mirror world is sent to the console, as before. Protocol unchanged.
- **Tests**: 872 unit tests (7 new, `TimedSitesTests`: open/shut wording, countdown with seconds into the minute and carry, sort,
  end of night, "soon" flag, clock line, empty input). A smoke check (`sites_tab_lists_the_timed_sites_with_their_hours`) is added to
  the assistant smoke; it was **not run** (WTTG2.exe was running): docs/playtests.md.

## Mode D step 0 checks (10 Nov 2026)

Step 0 of plan M8 + M9 (mode D "Hacker vs Hacker"), on the code of 0.14.4. Decompile reading plus one short probe in the game:
a temporary smoke scenario (never committed, deleted after the run; the deployed DLL was restored byte-identical) that played two
isolated New Games in **one** instance. World 1's web objects were serialised with `BinaryFormatter` and gzipped. World 2 got them
injected and was held from its `TheGameIsLive` for 8 s. One instance stands in for two worlds here: the guest's world is just
another isolated New Game, and the two-instance path (the seed over the wire, the remote pause) is not built yet. It took four launches
of 40 s to 5 min each: the first three failed on bugs in the probe itself (a null home page in the print, bookmarks missing from the lookup, a
diagnostic line touching `TheCloud` before it existed). Each failure is a finding below. The fourth run passed everything but one
expected difference (below). No behaviour of the mod was changed. The sort of every host/guest check is in
`docs/mode-d-switch-list.md`.

### R119. The web seed: three save objects plus the wifi networks, injected after the re-isolation
- **What makes the web** (`TheCloud.stageMe`, on `StageManager.Stage`): `prepWebsites` (`WebSitesData` 2020: every site's address,
  visited, tapped, and per page the key discovery mode, tapped, key index and key hash), `prepWikis` (`WikiSiteData` 1919: the three
  wiki addresses, the sites listed on each, the site holding the second wiki link), `prepBookmarks` (`BookMarksData` 2021),
  `prepTheMasterKey` (`MasterKeyData` 1010: the eight keys), then `tapSites`. Each `prep*` first calls `DataManager.Load<T>(id)` and generates
  only when nothing is there. `tapSites` runs only when `WebSitesData` was generated (`itsNewATap`), so an injected one is never
  re-tapped.
- **Bookmarks are not part of the seed**: on a new game `prepBookmarks` never saves (probe: `BookMarksData` not in the lookup); its
  content is the two fixed defaults. The seed is `MasterKeyData` + `WikiSiteData` + `WebSitesData`.
- **The wifi is worth sharing, and the object is `WifiNetworkData`, not `WifiManagerData`** (the plan was wrong).
  `WifiHotspotObject.prepWifiNetworks` keeps one `WifiNetworkData` per network (id = `networkName.GetHashCode()`) with what is random
  per world: the BSSID, the password, the WEP open port (which decides how long `probe` takes) and the WPA/WPA2 injection count.
  `WifiManagerData` only holds the dongle spot, the connection and the dongle level, which a new game sets the same way every time.
  The whole `WifiNetworkData` container (43 objects in the probe) goes into the seed. With different ports and injection counts
  one hacker's cracking would take longer than the other's by luck.
- **Fresh start with `_continueFile = false`**: `DataManager.Load` never looks at `_continueFile`; it reads the in-memory lookup only.
  Injecting into the lookup therefore works on a fresh start. The timing: the mod's re-isolation runs in `sceneLoaded` of scene 2
  (`GameBridge.ApplyIsolation("game scene loaded")` replaces the lookup), and `Stage` fires later, on `WorldManager.WorldLoaded`
  after the additive world chunks. `TheCloud` itself does not exist yet at `sceneLoaded` (it lives in a chunk). A `sceneLoaded` handler
  subscribed after `GameBridge`'s is the injection point. Probe: injected with `PlayerState` STAGING (so `DataManager.Save` is not
  skipped, it skips only BUSY or `LockSave`), read back from the lookup, and world 2 built the injected web.
- **Nothing in the web comes from `Time.time` after the load**: `Time.time` only feeds the generators (key and address MD5s). After
  a load, the remaining randomness is cosmetic or runtime: where `GetCurrentPageSourceCode` inserts the second wiki link and a
  source-code key in the page source (`Random.Range` positions; the text is the same), and the fake-site hack roll's 30 s cooldown.
  The timed sites' windows (`HasWindow`, `WindowTime`) are scene data, the same in both worlds.
- **Run id**: the Assistant's run id is an MD5 of the key list, so it is equal exactly when the keys are. Without the seed it is
  never equal (each world generates its own keys from `Time.time` and random numbers). Probe: run id `b89864cb25a0` in both worlds,
  the same eight keys, the same 45 wifi definitions (BSSID, password, port, injections), and the same addresses, wikis, second
  link, discovery modes, tapped pages and key indexes for every site.
- **One difference, from a bug of the game**: `tapSites`' second loop marks the site flag at `Sites[index3]` (an index into
  the wiki's list) instead of `Sites[list3[index3]]`. A freshly generated world therefore has its live site flags right but two
  wrong site flags in its data: two sites flagged without a key, two key sites not flagged. Probe: 4 of 4 mismatches in all
  three generated worlds. A world built from the data (a Continue in single player, or our seed) takes the data's flags, so the
  rival's "key sites visited" count and the game's `KeyDiscoveredEvent` (the threats' clock, which fires on the first visit of a
  flagged site) would differ on those sites. The keys themselves are page flags and are equal. **Decision for step 2**: the host
  sends a copy of `WebSitesData` whose site flags it sets to "any page of the site is tapped" (what its own live world uses), and
  never changes its own data. The two worlds then match exactly. The smoke compares the site flags too.
- **Size**: 23.9 KB serialised, 8.3 KB gzipped (with the wifi container), far under the plan's 512 KiB cap.
- **When the guest starts**: `MpSession.FollowHost` starts the guest's New Game as soon as the host is Loading or Live. The host can
  serialise only after its own `Stage`. If both loaded at once, the guest's `Stage` could come before the seed. **Decision for step 2**:
  in mode D the guest stays on the title until `VersusSeed` arrived (or the 20 s timeout, then two webs), and then starts. The start
  hold makes the extra wait free.

### R120. The start hold at `TheGameIsLive` is safe; the pause must be blocked while held
- **When it fires**: `StageManager.stageLevel` fires `Stage`, then 0.5 s later (`TimeSlinger`) `setGameLive` raises `TheGameIsLive`.
  The intro starts **in** that event: `startController.postBaseLive` (default controller of a new game) starts a DOTween sequence of
  about 6.75 s (black screen fades from 1.75 to 4.75 s, the camera moves from 4.75 to 6.75 s) and then hands over to the desk
  (`deskController.TakeOverFromStart`, tutorial events). `LoadingScreenManager.gameIsLive` fades the loading screen out with DOTween
  (1 s delay, 1 s, 0.75 s). Right after the event, `setGameLive` unlocks the pause (`PauseManager.UnLockPause`) and starts the threat timer.
- **Why time scale 0 is safe**: every game timer runs on `Time.time` (scaled): `Timer`, `DOSTween`, `TimeKeeper` (the clock), the
  hacker, sound delays, `AudioPodObject`, `InvokeRepeating`, the threat managers' stamps. Their pause compensation adds
  `Time.time - freezeStamp`, which is 0 while time stands, so nothing jumps on release. The game's DOTween tweens use the default
  scaled update; only the pause menu's own tweens are unscaled. Nothing in the game's code reads `realtimeSinceStartup` except the
  browser's double-click timer.
- **Probe** (world 2 held from inside its `TheGameIsLive` with `Time.timeScale = 0` and `GameLock`): over 8 s, `Time.time` stood at
  62.879, the clock at 10:00 PM, the intro's black screen and the loading screen at alpha 1, the player in STAGING, 0 exceptions.
  After release the intro ran normally (desk reached after 7.8 s, loading screen gone, black screen 0) and the world ran on.
  During the hold the player sees the loading screen, not the apartment, so nobody can look around early. The hold card can sit on
  top of it. The loading music keeps playing (audio ignores the time scale).
- **Must do in step 2**: block the game's Esc while held. The pause is unlocked right after `TheGameIsLive`; the game's unpause sets
  `Time.timeScale = 1` and would break the hold. Use the existing `PausePatches.UpdatePrefix` gate (switch list, Plugin.cs:125). The
  hold also re-asserts the time scale every frame. Not tested in the probe: Esc during the hold, `GameLock` in the remote pause.
- `GameLock` at that moment is harmless: the active controller is the intro's `startController`, already master-locked, and its
  locks are saved and restored unchanged.

### R121. The remote pause: the game's own pause events, without its menu
- The game's pause (`PauseManager.Update`) sets `Time.timeScale = 0`, `GameState` PAUSED and raises `GamePaused`. Many systems answer
  that event, not the time scale: `SoundObject` and the audio hubs pause their sounds, `GraphicsRayCasterCatcher` turns off the
  desktop's raycasters, `baseController`/`InteractionManager` lock, `TimeKeeper`, `timeSlinger` and `tweenSlinger` freeze,
  `HackerManager`, the police scanner, the VPN and motion sensor placement pause. With time scale 0 + `GameLock` alone, time and
  timers stand, but sounds that are playing keep playing (an approaching Lucas's steps go on while the world is frozen). The PC's
  raycasters stay on, and `GameLock` does not touch them. The rival could keep clicking and reading the browser behind a card that is not opaque.
- **Decision for step 2**: the held side raises the game's own `GamePaused` (the event's backing field via `AccessTools`; nothing is
  patched) with time scale 0, and `GameUnPaused` on release. The game's pause menu (`PauseMenuHook`, which also answers `GamePaused`)
  is hidden at once (its canvas group off, the mod's card on top), and the game's Esc is blocked while held, so only the pausing player can resume.
  `GameLock` is not used for the remote pause (the controllers lock themselves on the event, and two lock owners would restore each
  other). The hold card is opaque. Fallback if hiding the menu misbehaves: time scale 0, an opaque card, the desktop raycasters
  off by hand (the `GraphicsRayCasterCatcher` objects) and `AudioListener.pause`. **Not run in the game yet** (needs step 2's
  messages): the two-instance smoke checks it.
- The start hold (R120) does not need the events: at that moment no sound or desktop is running yet, and the loading screen covers everything.

### R122. F5 is free
- No `KeyCode.F5` in the game's code, and none of the Unity input axes (`globalgamemanagers`) is bound to F5 (the named buttons there:
  escape, left ctrl, space). The mod uses F6-F11, not F5. The only F5 in the game is the embedded browser's key table
  (`ZenFulcrum KeyMappings`): with the browser focused, F5 is forwarded to the page like any key. The game's pages have no reload
  handler, and the in-game browser shows no reload on any key in the code. The versus smoke presses F5 at the focused browser once to
  confirm nothing happens to the page.

### R123. Every host/guest check sorted (`docs/mode-d-switch-list.md`)
- 74 uses of `IsHosting`, `Role == Role.Host` and `IsGuestActive` in `Game/` (56 in the mod's code, 18 in the smokes): 6 are
  **OwnsWorld**, 9 are **SendsWorld**, 2 are **split** (see below) and 39 are **really the role**. All 18 smoke uses are the role.
- **Finding**: `HostWorldSync.Update` and `OperatorHost.Update` (and every service gated on `sync.HasWorld`) need `s.Host` itself,
  not only the role. They use `s.Host.HasGuest`, `GuestReady` and `Send` after the world read. In mode D the guest has no
  `HostSession`, so these two methods are split into a read half (`OwnsWorld`) and a send half (`SendsWorld`). That is a little more
  than the plan's "one predicate split". The rest stays gate changes.
- **Cheaper than planned**: `KeyWatch`, `AssistantData` and the Assistant panel already ask `GuestMirror.MirrorWorld`, so they
  follow from one gate (`GuestMirror.Update`, Plugin.cs:194).
- Three inverse (`Role.Guest`) checks change too: no avatar from either side (MpSession.cs:283), no ghost (Plugin.cs:207), and the
  cheat panel's wallet (CheatPanel.cs:110, only if the panel is ever shown in mode D).

### Still to run (two instances, step 2's smoke)
The seed over the wire and its 20 s fallback, the run id on both sides of a real session, the remote pause both ways (sound,
desktop clicks, the hidden menu, only the pauser resumes), Esc during the start hold, F5 at the focused browser.

## Owner answers (10 Nov 2026)

Mode D "Hacker vs Hacker" (`docs/questions-m8.md`); they override plan M8 + M9 where they differ (the plan text is updated to them).

- **Q1 = a:** the same web for both (the same 8 keys and sites, copied from the host's world).
- **Q2 = both of his two ideas, as a host lobby switch "Death":**
  1. "Death loses" (like answer a): first to the ending wins; a death or TIMES UP loses at once; both within 1 s = draw.
  2. "Knocked out": a death does not end your race. You are out for a while (default 60 s, setting), then you go on in your own
     world, but you lose things: some of your notes, some of your DOS coins (default 30 %), and maybe one key you had found
     (default: one found key is forgotten, i.e. its key file/entry is taken away; setting on/off). Your save is never wiped. The
     rival keeps racing meanwhile. First to the ending still wins; TIMES UP at 4 AM = the one with more keys wins, else a draw.

  Default switch position: "Death loses" (simplest); the host picks before the start.
- **Q3 = b:** attacks cost DOS coins (the game's money), not points. Prices must be tuned so attacks still happen (the planner's
  guide was 25 coins per mode B point; make the price table a host setting).
- **Q4 = a, but a bit less:** the game's own threats keep running, but somewhat less often than in single player so the night is
  not too hard together with the rival's attacks (a host setting, default about 70 % of the game's rate).
- **Q5 = a, but not obvious and not too easy to counter:** a vague cue before a deadly attack, but subtle: no plain text toast that
  names it; e.g. a faint in-world sign (a quiet sound, a short flicker), with a random lead time (about 1-4 s) and sometimes no cue
  at all (default: about 1 in 4 attacks without a cue). Host settings.
- **Q6 = b:** the rival panel shows progress only: keys found, game clock, alive / knocked out / finished.
- **Anti-cheat (added the same day):** with cheats off, a player in mode D can never hold more DOS coins than he could really have
  earned (no trainers such as WeMod or memory editors). Money that appears outside the game's own paths is taken back, logged and
  shown to both. Keys get no anti-cheat (owner: there are no key cheats). *Missed by steps 1-4 (review M8 H-1); built in 0.15.1, R135.*
- **Police in mode D (later the same day):** the police attack becomes a "tip-off": the rival's trace time stays as the game has it,
  but the police roll at its end is more likely to bring the police; going offline in time still saves him. *Missed by steps 1-4
  (review M8 H-2); built in 0.15.1, R136.*

## Mode D step 1: Core (10 Nov 2026)

Step 1 of plan M8 + M9, built on the owner answers of 10 Nov 2026. Core only (no Unity, no game run needed): nothing in the game
uses it yet, so modes E, A, B, cheats, anomalies, the Assistant and both transports behave as in 0.14.4. The mod version stays
0.14.4 until step 4 (0.15.0); the protocol is already 1.12.

### R124. The versus Core, as built (`Core/Versus/*`, `Core/Protocol/VersusMessages.cs`)
- **Types and settings** (`VersusTypes.cs`): sides, the death rule (`DeathLoses` default, `KnockedOut`), life (loading, playing,
  knocked out, dead, finished, out by TIMES UP, left), end kinds, outcome, verdict, cue sign. `VersusSettings` holds every answer
  as a host setting: `SameWeb`, `Death`, `KnockoutSeconds` 60, `CoinLossPercent` 30, `NotesLossPercent` 50, `ForgetKey` on,
  `GameThreatPercent` 70 (`GameThreatWaitFactor` = 100/percent for the game side's threat timers), `Cue` on with
  `CueLeadMin`/`Max` 1-4 s and `NoCuePercent` 25, the `Prices` table, `Lucas` (game armed), mode B's respites, grace and trap
  expiry, `SeedTimeout` 20 s, `CountdownSeconds` 3. Clamped on read; a bad enum on the wire is an `IOException`. The wire form is
  at the end of `Welcome` after the director settings (a 1.11 `Welcome` still reads, `Versus` null) and optional in `VersusState`.
  `ToDirector()` gives the engine's settings for each world (the game's threats on, no text cue, no winner of its own, no points).
- **Prices in coins** (`VersusPrices`): default **10 coins per mode B point** (Lucas 60, cult 50, police trace 40, blackout and
  hacker attack 30, virus 20, knock and false alert 10, message 0, doll maker 80, wake 40). The planner's guide of 25 per point
  would put a Lucas at 150 of the 100 starting coins; the owner asked for prices that let attacks happen. Config form
  "knock=10,virus=20,..." onto the defaults, bad items named and skipped; 0..5000 per card. To be tuned in the human race.
- **The attacker's wallet** (`AttackWallet`): reserve at SEND (refused when the game's coins minus open reservations do not cover
  it), settle on the rival's answer (sent/armed: take what the rival's engine charged, never more than there is, the rest counted
  as a shortfall; refused: release), refunds only from the rival engine's events (refused after paying, expired, cancelled), so
  nothing comes back twice. A lost link keeps the reservations (the answers may come after the resume); the deck client's answer
  timeout `Expire`s one without taking coins; the race end drops all.
- **The engine in the victim's world** (`DirectorRun`, two opt-in hooks mode B never sets): an external price
  (`new DirectorRun(settings, prices.Of)`: no budget gate, the events carry the coin price, refunds without a cap, no regeneration)
  and a cue planner (`Cues`: each lethal card asks for its plan; with a sign the card fires after the lead and the cue event's
  detail is the sign, "a quiet sound" or "a flicker", never the card; without one it fires at once; the breather's sign comes at his
  roll; scares and nuisances never ask). New world flag `KnockedOut` and reason `KnockedOut` ("the rival is knocked out"): no card
  plays or fires against a knocked-out player, traps wait. Mode B's `DirectorTests` and `RobotTests` pass unchanged except one
  protocol assert (now "at least 1.11") and one Welcome length helper (the 1.12 tail).
- **The subtle cue** (`VersusCue.Plan`): drawn from the race seed, the victim's side and the attack's number with our own SplitMix64
  (`VersusRandom`; not `System.Random`, whose algorithm is a runtime detail): 25 % without a sign, else a lead in 1-4 s (0.1 s
  steps) and a sound or a flicker. Unit-tested over 2000 draws.
- **The referee** (`VersusRace`, the host's): ends are measured on each side's race clock. "Death loses": each end names a
  winner (an ending its side, a death or TIMES UP the rival); two ends within 1 s that name different winners are a draw, else the
  earlier decides, whatever order they arrive in. "Knocked out": a death is no end (refused by `Report`), the first ending wins
  (two within 1 s: draw), TIMES UP puts a player out, both out compares keys (equal: draw). A single first end waits until the
  rival's race time (`Progress`, from `VersusState`) passed it by 1 s, the rival's own end arrived, or 5 s of real time went by
  ("Death loses"; with "Knocked out" a TIMES UP waits for the rival's own end). A side gone without an end of its own voids the race
  (no result); a side that left after its own end (it died, then closed the game) does not; a decided result stands. The cause text
  names both players and is the same on both cards.
- **The start hold and pause** (`VersusHold`, one per side): held from the own world's `TheGameIsLive` until GO; the host's
  `TakeStart` is true once when both are live (a Ready twice starts nothing twice); the countdown begins on both sides with
  `VersusStart`; either player pauses both, only the pauser resumes, a lost link ends only the pause the rival put on this world,
  the rival gone before GO lets the world play alone (`Solo`). `RaceRunning` drives the race's `RunClock`, so both race clocks
  stand together.
- **The knock-out** (`Knockout.Plan`, `KnockoutTimer`): out for `KnockoutSeconds` of race time (it stands in the pause); the penalty
  is drawn from the race seed, the side and the knock-out's number: 30 % of the coins (rounded to 0.001 as the game rounds its own
  losses), 50 % of the notes (at least one when there are any; the indexes, ascending), one found key with `ForgetKey` (the key
  list is sorted first, so the order the game reports does not matter). The game's notes are `NotesBehaviour`'s list of strings
  and a found key is its key text document on the desktop (`KeyTally`); the game side applies the plan in step 3.
- **The rival panel** (`VersusPanel`): name, link (RTT, "connection lost - 0:41 left to come back", "left the race"), keys x/8,
  game clock, alive / knocked out (back in 0:42) / finished / out (TIMES UP) / dead / left, the own trap count under it, the result.
  `VersusState` carries progress only (Q6 b): no room, PC, network, threat, coins or traps of the rival exist on the wire.
- **The summary** (`VersusSummary`, `VersusResult`): the outcome, the decision, the rule, the cause, two columns (end, keys, race
  time, game time, coins, knock-outs and what they cost, attacks sent and received per kind, deadly ones survived, closest call,
  coins spent and refunded, refused plays, traps armed) built from both worlds' engine summaries (each world's engine counts the
  attacks it received, so the rival's column takes its spending from it), and a merged timeline (by race time, ties host first then
  order, the last 12). `Lines(side)` is the end card's text from either side.
- **The web seed framing** (`WebSeed`): magic "WSED", format 1, a gzip flag, the raw length and an FNV-1a hash, then entries (kind,
  data id, bytes). Packed and raw are each capped at 512 KiB; every fault (cap, truncation, magic, format, flags, a gzip error, a
  hash mismatch, trailing bytes) is an `IOException`; gzip errors are caught as `Exception` and wrapped, so `InvalidDataException`
  is never named (the game's Mono lacks it). The flag lets the game send raw bytes (about 24 KB) if its Mono cannot compress.
- **Messages** (protocol **1.12**, 0x90-0x95): `VersusState` (life, keys, clock, race time, knock-out time left, knock-outs, web id,
  held, paused, the host's settings optional), `VersusSeed` (ok or "no seed" with a reason, the blob capped), `VersusStart` (delay
  clamped to 0-10 s, race seed, race number), `VersusPause` (paused, by), `VersusEnd` (kind, reason, race time, clock, keys, coins,
  knock-outs, coins/notes/keys lost), `VersusResult` (the summary). Strings capped, enums and counts checked. The director messages'
  comment in `MsgType` has the mode D rule (both ways). `RequiredGuestMinor(Versus) = 12`, E/A/B unchanged; `ModeName(Versus)` =
  "Hacker vs Hacker". `SessionConfig.Versus` / `HostSession.Versus` put the settings into `Welcome`. Lobby: key `versus` (the death
  rule), `LobbyCheck.VersusRule`; `TryReadMode` does **not** adopt Versus yet (an invite to a mode the game side cannot run yet is
  refused by the check); step 2 turns it on with the lobby's mode D.
- **Not in Core / left for later steps**: the game side of all of it (step 2: the two own worlds, seed, hold, pause, race end and
  card, panel; step 3: the engine move, the attack window, coins through `CurrencyManager`, the signs, the knock-out's game over
  replacement and penalty, the game's threats at the lower rate). The plan's `DirectorRun.Grant` (a key bonus in points) is dropped:
  with coins there are no points to grant.
- **Tests**: `VersusTests` (39): settings defaults, codec and clamps, lobby value; prices; the referee under both rules (window,
  order, timeout, leaving, keys); hold and pause with the race clocks; knock-out plan and timer; cue distribution; the engine with
  coins and the cue planner, knocked out; the wallet; two engines and wallets attacking each other at once; panel texts; summary,
  merge, round trip; seed round trip and every fault; every message's round trip and limits; `Welcome` tail and a 1.11 `Welcome`;
  handshake and lobby for 1.12; both transports (`Over_the_tcp_session_stack`, `Over_steam_p2p`) with the versus messages and
  director messages both ways. 911 unit tests in all, green; the mod DLL builds. No game was started (none was needed).


## Mode D step 2: two own worlds, the race (10 Nov 2026)

Step 2 of plan M8 + M9 on the Core of step 1 (R124), with the knock-out and the game's threats at the lower rate moved forward from step 3
(the owner's task for this step). The attacks (the engine move, the attack window, the coins) stay step 3. Modes E, A, B, the cheats, the
anomalies, the Assistant and both transports keep their behaviour: every changed gate reads the same as before outside mode D.

### R125. One session, two own worlds: the switch list as built
- **`MpSession`**: `Versus` (a session in mode D), `OwnsWorld` (`!IsGuestActive || Mode == Versus`: single player, a host, a versus guest)
  and `SendsWorld` (`IsHosting && Mode != Versus`), and `SendToPeer` (any message from either role). The switch list's OwnsWorld lines
  became `OwnsWorld` gates (the kill-switch `GuestSchedulers.Active = !OwnsWorld || MirrorWorld`, `OperatorFeed.HostActive`, the mic
  rule, the pause gate, `GuestMirror.Update` only for a mirroring guest, the "Host paused" banner only for one); its SendsWorld lines
  `SendsWorld` gates (the snapshot and deltas of `HostWorldSync`, `ThreatActorsHost`, the operator states, threat events, PC intel and
  request answers of `OperatorHost`). The two splits of R123 are done: `HostWorldSync.Update` and `OperatorHost.Update` read the own world
  for any `Active && OwnsWorld` process (so the versus guest has the threat tracker, the watchdog, the clock read and the key tally) and
  send only with `SendsWorld`. No avatar is sent in mode D (no ghost). Every versus message (and anything else) goes to `VersusSide`
  before the plugin's role branches. Cheats are off in mode D (`HostCheatsNow`, `cfg.Cheats`), as in mode B.
- **Saves**: `SaveGuard.VersusSession` blocks `WriteData` and `ClearGameData` for both roles of a versus session, and `loadGame`
  isolates the world (the host's too, without `-mp-nosave`). A race never writes or deletes either save.
- **Settings**: `[Versus]` in wttg2mp.cfg (Death, SameWeb, KnockoutSeconds, CoinLossPercent, NotesLossPercent, ForgetKey,
  GameThreatPercent, Cue, CueLeadMin/Max, NoCuePercent, Prices, SeedTimeout, CountdownSeconds); mode B's respites, grace, trap expiry
  and Lucas rule are shared from `[Director]` (one rule book). `-mp-mode=versus|d`, `-mp-versus-death=loses|knockout`,
  `-mp-versus-knockout=<s>` (the smoke). The settings go into `Welcome` (step 1's tail), follow the lobby on the title like the director
  settings, travel in every host `VersusState`, and the Steam lobby key `versus` follows the death rule; `LobbyMetadata.TryReadMode`
  adopts Versus now (two unit tests updated). The F8 lobby has the tab "Versus (D)": the death rule (two tabs), the same-web switch,
  the game's threat rate (-/+ 10 %), the description, locked while the host's game runs; the guest sees the host's settings read-only;
  "Last race: YOU WIN - ..." under it.

### R126. The race in the game (`Game/Modes/Versus/*`, `Game/UI/VersusHud.cs`)
- **One race per host world**: a race begins when a world goes Loading (not a knock-out's reload). The guest tracks the host's worlds
  (an epoch per Title -> Loading) and starts its New Game only when the host's seed for that world arrived, the host said "no seed"
  (own webs, or its web could not be read), or `SeedTimeout` passed after the host's world went live (then "different webs this race").
  A host world inside a running race (the host's knock-out reload) is no new race. After a result the guest follows the host back to
  the title as in the other modes, or returns by itself when the host starts the next race while the guest still plays on.
- **The seed** (`WebSeedGame`): at its world's `TheGameIsLive` the host serialises `MasterKeyData`, `WikiSiteData`, `WebSitesData`
  (site flags set from the pages, R119) and every `WifiNetworkData` with `BinaryFormatter`, packs them with Core `WebSeed` (gzip; raw if
  the Mono cannot compress) and sends `VersusSeed`. The guest decodes it into a fresh `DataLookUp` that `GameBridge.PendingLookUp`
  installs at every isolation of its next world (the title's start, `loadGame`, the game scene's re-isolation) and drops after the
  scene loaded. The same mechanism carries the knock-out's copy (`PendingContinue`). The seed is not injected with `DataManager.Save`
  (it would skip a BUSY player or a save lock); the objects go into the lookup's containers directly.
- **The start hold** (`WorldHold`, R120): inside `TheGameIsLive` (the plugin's phase event fires in it) time scale 0 and `GameLock`,
  re-asserted every frame and in LateUpdate; the game's Esc is blocked (`PausePatches.BlockPause`). The opaque card says "Waiting for
  <rival>'s world..." and then 3, 2, 1. The host sends `VersusStart` once its own world is live and the guest's `VersusState` says
  "waiting and held" (the `Ready` alone could be a resume of an old world). Both release when their countdown ends; each race clock
  (a `RunClock`) runs only while `VersusHold.RaceRunning`.
- **The pause** (R121): the side whose game paused (polled `PauseManager.Paused`) sends `VersusPause`; the other side holds with time
  scale 0, `GameState` PAUSED and the game's own `GamePaused` raised through its backing field, the game's pause menu kept at alpha 0
  without raycasts under the opaque card "<rival> paused the game", Esc blocked; `GameUnPaused` and `LIVE` on release. Only the pauser
  resumes (`VersusHold`); a link lost for 5 s ends the hold the rival put on this world.
- **Ends and the referee**: each side reports its own end from the threat tracker (the game-over and ending hooks, as mode B's
  summary does): the ending, a death ("Death loses"), TIMES UP, or "left" when its world ends without one (the race then has no
  result). The guest sends `VersusEnd` until it went out; the host's `VersusRace` takes both, the guest's race time from its states,
  and decides; the result (`VersusSummary`, the attack columns empty until step 3) goes to the guest in `VersusResult`. The host builds
  the timeline from its own lines and the guest's state changes and end. A guest whose host is gone for good shows NO RESULT itself.
- **After the result**: the hold is lifted for good; the winner plays on as a plain night; a loser who is still alive (the rival
  reached the ending first) gets the game's own game over 8 s after the card ("THE RIVAL WON THE RACE"); nothing is saved.
- **The rival panel and the end card** (`VersusHud`): the panel at the top right (260 x 120 at 720p, scaled to the height; F7, the
  guard's feed key, hides it) from Core `VersusPanel`: the rival's name and link, keys x/8, the rival's game clock, alive / knocked out
  (back in 0:42) / finished / out (TIMES UP) / dead / left, the verdict after the race, and "different webs this race" when the seed
  did not take (or the run ids differ). The end card (25 s, the F8 lobby keeps the last line) shows `VersusSummary.Lines` for the side.
- **The game's own threats at the lower rate** (Q4): while the race runs in a world, `CheatActions.SlowTimers` moves the start
  stamps of the hitman's, the cult's, the random blackout's, the hacker's and the doll maker's release timers on by `dt * (1 - rate)`
  each frame, so they run at `GameThreatPercent` of their speed (each wait x 100/percent). Not the police trace (owner answer 7 Nov) and
  not the doll maker's marker. Off after the result.

### R127. "Knocked out" without unwinding a jump scare: the world is copied at the death and continued
- **The problem**: every deadly sequence of the game ends in `UIManager.TriggerGameOver`/`TriggerHardGameOver` after its own jump
  (the hitman's and the cult's jumpers move and parent the camera, lock the controllers, set the enemy mutex, the breaker lock-out and
  the save lock, start timers and post effects). Undoing each in place would need a restore per threat and per jump, each to be tested
  in the game, and would still leave timers of the dead sequence behind.
- **The decision**: the game-over hook (`ThreatGuards.GameOverPrefix`, a versus "Knocked out" race after GO, not TIMES UP) takes the
  death: no fade, no scene load, no save wipe (the kills' `ClearGameData` is blocked by the save guard anyway). The live in-memory save
  (`DataManager._dataLookUp`, which holds the managers' own data objects by reference, so it is the world as it is at the death) is
  deep-copied with `BinaryFormatter`; Core `Knockout.Plan` (race seed, side, knock-out number) picks the penalty from the coins, the
  notes in `NotesData` and the keys of the key tally, and it is taken out of the copy (every `CurrencyData`, the `NotesData` list, the
  forgotten key's `Key<N>.txt` in `TextDocManagerData`). The world then goes to the title and the copy is loaded as the game's own
  Continue would load it (`GameBridge.StartIsolatedContinue`: `_continueFile` true, the copy as the lookup, isolated, nothing on disk).
  Every threat of the old world is gone with its scene (`EnemyManager.Clear` resets the mutex on the destroy, the new world's managers
  start from their data: activation flags and key counts, no running sequence). The new world is held from its `TheGameIsLive` behind the
  knock-out card until the out-time is over on the race clock, then released; the key tally gets back the keys found before (minus the
  forgotten one), since plain-sight keys leave no file.
- **What it means for the player**: the out-time is race time (the rival races on); the game clock of the knocked-out world stands
  meanwhile (it is reloaded where it was; the world is held, not running), so a knock-out costs race time, not night time. The world
  continues from the death's state, not from the last autosave, so nothing but the penalty is lost. The penalty is the Core plan's
  (default 30 % of the coins, 50 % of the notes, one found key).
- **Cost**: the reload takes about as long as a Continue (title, loading screen; ~20-40 s on this PC with two instances), which is
  part of the out-time; when it is longer than `KnockoutSeconds` the world is released as soon as it is live.
- If taking the copy fails, the game over plays (the race then has no result: that world left without an end the referee counts).

## Mode D step 3: the attacks (10 Nov 2026)

Step 3 of plan M8 + M9 on steps 1-2 (R124-R127). Modes E, A, B, the cheats, the anomalies, the Assistant and both transports keep their
behaviour: mode B runs the moved engine through a thin wrapper, and every new path is gated on a versus session. Still 0.14.4 / protocol 1.12.

### R128. Mode B's engine and deck moved out, no behaviour change
- **`DirectorEngine`** (`Game/Modes/Director/`) is the body of the old `DirectorHost.Update` (run clock, world read, `RunCard`, answers,
  events, state, summary, the breather hooks, the robot) behind a **`PeerLink`** (connected, ready, gone, name, send). An `EngineFrame`
  says per frame whether the run is on, paused, knocked out, ended by a death. `EngineOptions.ModeB` keeps mode B's own parts (auto mode,
  "Director only"'s hold, "the director left", the summary toast); mode D turns them off and sets the coin price, the cue planner (the
  signs instead of the cue toast), the "RIVAL" banner and its own log lines.
- **`DeckClient`** is the body of the old `DirectorGuest` (board, tracker, answers, events) with hooks for mode D: the reservation before a
  play goes out, the answer (settle), the time-out (release), every event (refunds). `DirectorHost` and `DirectorGuest` are thin
  wrappers with the same public members (the smokes and the console use them unchanged); the smoke statics forward to the engine.
- Core: `DirectorRun.PriceOf(card)` (points in mode B, the coin price with an external price) for the answer's `Paid`.
- Proof: 911 unit tests unchanged and green, `director` smoke **71/71** on the moved code (as before), committed alone before any versus
  code used it.

### R129. Two engines, one in each world; the coins on the attacker's machine
- `VersusSide` (partial `VersusSide.Attacks.cs`) runs one engine on each side with the rival as its director: settings
  `VersusSettings.ToDirector()` (mode B's respites, grace, trap expiry and Lucas rule; the game's threats on; no points), price
  `VersusPrices.Of`, cue planner `VersusCue.Planner(race seed, own side)`. Its run starts at GO, runs on the race clock (paused while
  the world is held, by either player's pause or the start hold), keeps its cooldowns and traps through a knock-out (the reload is not
  read: a "knocked out" world refuses every card and armed traps wait) and stops in the frame of the result or of the own end.
- **Every fairness rule of mode B holds because the victim's engine judges in the victim's world**; nothing new was needed in Core for
  the plan's added rules: the respites measure the mutex, so the game's own threats count (the smoke: a cheat hitman makes the rival's
  Lucas wait with "respite 1:29"); the trace card is `DirectorRun.GameCouldTrace` (the smoke: refused while the victim is offline); the
  attacker never decides a gate.
- **Coins** (`AttackWallet`): SEND reserves the price (refused locally, nothing sent, when the game's coins minus open reservations do
  not cover it: "needs 60 coins (5 free)"); the answer settles it (`CurrencyManager.RemoveCurrency` of what the victim's engine charged);
  the rival engine's refund events (refused after paying, expired = half, cancelled = all) give coins back with `AddCurrency`; a play
  without an answer in 10 s is released; the result drops all.
- **The subtle cue** (`VersusSigns`): "a quiet sound" = the game's door-knob sound at 35 % volume on the main door's audio hub (so the
  game's pause applies); "a flicker" = the lit lights within 14 m dimmed to a quarter twice for 0.1 s (intensity only; in the dark the
  sound instead). No toast; the victim's window shows an attack only after it fired (never an armed trap or a sign).
- **Messages**: in mode D every director message goes both ways through `VersusSide` (plays and cancels to the own engine, states,
  answers, events and summaries to the deck); `DirectorAuto` is ignored (no robot). Mode D's director messages are not counted as world
  messages (the part 1 check "nothing mirrored" stays).
- **The end card**: at the result each side stops its engine and sends its summary; `VersusSummary.SetWorld(side, summary)` (new, Core)
  puts each world's numbers into the columns (replacing, so a late summary fills the card once); the host's `VersusResult` already
  carries what it has. Both cards end equal. The timeline gets "Lucas from Rival" lines of both worlds.
- **Log lines** (`VersusAttackLines`, Core): "22:41 race 14:05 Rival sent Lucas (trap: outside the apartment)", "your Cult was refused:
  ..., 50 coins back", "you survived Rival's Lucas (safe after 0:41)"; the mod log has every line of both engines.

### R130. The attack window "Rival.exe" (F5)
- `UI/VersusDeckWindow.cs`, config `[Versus] DeckKey = F5`: Cheats.exe's style; the deck rows with the price in DOS coins (red when the
  free coins do not cover it), the status line from the rival's world (mode B's `DirectorBoard`), the aim row or the taunt's field, SEND
  with the deadly-card confirm, armed traps with CANCEL, the coins line (with the coins held for a play) and the respite, and the last
  eight attack lines of both directions. Keys Q-P, Enter, Backspace. It locks the controls (`GameLock`), works anywhere in the
  apartment, is refused with a toast when held, knocked out, before GO or after the race, and closes when a threat starts or ends in the
  own world. The F8 lobby lists the price table in the versus tab (the prices stay a config/host setting, `[Versus] Prices`).

## Mode D step 4: smoke, regressions, release (10 Nov 2026, 0.15.0, protocol 1.12)

Step 4 of plan M8 + M9: the full `versus` smoke (part 1 `versus`, part 2 `versus-attacks`, and a new part 3 `versus-link` for what step 3 left
open), the regressions, the screenshots, three small fixes the smokes and the screenshots found, the docs and the version. Modes E, A, B,
the cheats, the anomalies, the Assistant and both transports are unchanged (their smokes are in `docs/playtests.md`).

### R131. The end card's column of a world that was still playing (`VersusEndKind.Playing`)
- Found by looking at `smoke-versus-attack-end-host.png`: the **winner's own column** of the card was "-" for keys, race time, game time and
  coins, because the card's numbers come from a side's own end (`VersusEnd`) and a winner whose rival died has none (the same hole step 2 noted
  for the rival's column).
- Fix: a new `VersusEndKind.Playing = 5`, "not an end, the numbers of a world still playing when the race was decided". At the result each side
  without an end of its own fills its own column of its card with such a snapshot and the guest sends its snapshot to the host (a
  `VersusEnd` message); the host puts it into the rival's column and redraws. **`VersusRace.Report` refuses a Playing report** (it is no
  end: it neither decides nor uses up the side's later end). The codec checks the enum as before; the message is the old `VersusEnd`, so
  protocol 1.12 is unchanged (the type was never released). The host's own snapshot travels inside the `VersusResult` summary, so both
  cards end equal. Unit test `A_playing_snapshot_is_no_end_and_round_trips`; smoke checks `end_card_both_columns_filled_on_host/guest`.

### R132. A threat still running at the result is no kill
- Found in the guest's log of `versus-link`: "Rival's Doll maker killed you (the race is over)" and a "survived 4/5" on a winner's card.
  `StopAttacks` stopped the own engine with the reason text "the race is over", and the engine reads every non-null reason as a death.
- Fix: the reason is `null` unless this world's own end was a death (the engine then ends the run as "left", no `Died` event, no kill line).
  A deadly attack that was still in flight when the race was decided stays neither survived nor fatal.
- A **no-result card** (the rival left before sending its engine numbers) now keeps this side's own attack numbers from its wallet
  (attacks fired in the rival's world, coins taken and refunded); the rival's column of the received attacks stays empty.

### R133. What `versus-link` showed (all by the game, no new code needed)
- A trap survives a lost link: the guest dropped its connection, the host saw "connection lost - 2:00 left to come back" on its panel, the
  host's attack window refused with "the rival is offline" (`DeckClient.SendRaw` refused, 0 coins taken), the host's world ran on, the guest
  resumed after 2.0 s, and both sides had the trap again (the guest's engine, the host's board after the resent `DirectorState`); the coins
  were paid once (500 -> 480) and the cancel by the click path after the resume gave all 20 back.
- An attack on a knocked-out world is answered by that world's engine with `KnockedOut` and costs nothing (500 -> 500), although the world
  was reloading from its copy.
- The doll maker card: the smoke has to fake the visit **after** "Wake the building", because the game's own `threatsActivated` copies the data's
  `IsReleased` over the manager's field; it uses the game's `ReleaseTheDollMaker()` (the page's event), since only the real call also starts
  the release window the card's "available" test needs. Then the card is sent (80 coins) and, with the hacker not at the PC, the mod's own
  rule (`DollMakerPatches`, 30 s retries) defers his visit until the hacker sits at the PC; the smoke accepts the mutex or that deferral.
- The guest leaving for good (`MpSession.Stop`) ends the race with NO RESULT on both screens, both worlds play on, no exception.

### R134. Release 0.15.0 and known limits
- Version 0.15.0 (`Directory.Build.props`, `Plugin.Version`), protocol 1.12 (unchanged since step 1), `RequiredGuestMinor(Versus) = 12`.
- Known limits, left as they are: a no-result card has no rival-world numbers (what was received); the winner's world is "alive" with
  `Playing` numbers frozen at the result; the Steam smoke needs a Steam client that is online (it failed twice with `k_EResultNoConnection` while
  the client was reconnecting, passed an hour later; not a code change); the assistant smoke's leak check compared passwords as substrings
  and failed on random webs ("star" inside "start"), now whole words (smoke code only); the balance (prices, the knock-out penalty, the game's threats at 70 %, the
  cue) is untested by a human and every number is a `[Versus]` setting.

## Review M8 fixes (10 Nov 2026, 0.15.1, protocol 1.13)

Review `docs/reviews/m8.md` found two owner answers of 10 Nov not built (H-1 the coin anti-cheat, H-2 the police tip-off; both were
missing from these decisions too, now added under "Owner answers") and one fairness gap after a knock-out (M-1). Modes E, A, B, the
cheats, the anomalies, the Assistant and both transports keep their behaviour: every new path is gated on a versus race (the coin
patches do nothing outside one; mode B's police card still cuts the trace to 60 s).

### R135. The coin guard (owner answer 10 Nov 2026; review H-1)
- **Core `CoinLedger`**: what the counter should hold. It follows the game's own paths: the stage's `SetCurrency` (a new or continued
  world, before it is live), every `AddCurrency` (the game's rewards, the attacks' refunds) and `RemoveCurrency` (purchases, the
  game's losses, the attacks' payments; never below 0, as the game), the remote VPNs' `AddPendingCurrency` and the tick that pays them
  (`processPendingCurrency`: at most what the ledger saw being held back). `Check(counter)`: above the ledger by more than 0.01 =
  the amount to take back (counted: catches, total); below = followed down (losing coins gains nothing). `Trusted(counter)` =
  `min(counter, ledger)`.
- **Game `CoinGuard`**: prefixes on those five game methods (`HookTargets`, audited) feed the ledger while a race runs in this
  world (`VersusSide` sets `Active` every frame: in a race, not decided, no own end). Each frame of a live world, and before each of
  those calls (so a written counter cannot buy anything in between), the counter is checked; an excess is set back with the game's
  own `SetCurrency` after its private `updateCurrencyText` rolled the text back. A `SetCurrency` while the world is live is no game
  path (the game calls it only at its stage), so its excess is taken back too. Why a ledger of the game's calls and not the counter's
  deltas: a trainer that writes the field leaves no call, and one that stops `RemoveCurrency` from subtracting is caught because
  the ledger subtracts the amount itself.
- **Shown to both**: the own side logs a warning, toasts "Coins appeared outside the game: N taken back (Rival sees it)", adds a line
  to the attack window's log and the race timeline. `VersusState` format 2 carries the total and the count; the rival logs, toasts
  "Rival: N coins appeared outside the game and were taken back", adds it to its window's log (the host also to the timeline). The
  end card has a row "Coins taken back (not earned)" when either side was caught (`VersusColumn.CoinsTakenBack/CoinCatches`, summary
  format 2; each side fills its own count and the rival's from its states, the larger count wins).
- **Plays count on the ledger**: the attack window's free coins, the reservation at SEND and the settle use `Trusted`, so a written
  counter buys no attack even in the frame it was written; the knock-out's copy and penalty use it too (a trainer's coins neither
  count for the 30 % nor survive the reload). Review L-2 (gear bought while an answer is pending makes a play cheaper) is not
  changed by this: the settle still takes at most what is there.
- **Not guarded**: keys (owner: no key cheats); a trainer that injects calls of the game's own `AddCurrency` (it is a game path; no
  common trainer does this for a Unity game, and a stack check could take legit coins in the game's Mono).

### R136. The police card is a tip-off in mode D (owner answer 10 Nov 2026, later; review H-2)
- Core: `DirectorRun.PoliceTipOff` (opt-in like `Cues`; mode D sets it). The card keeps its gates (`GameCouldTrace`: threats begun,
  online, a trace counting, the mutex idle), price (40), cooldown and status line, but "no trace above 1:00" is no reason any more (the
  time is the game's). Fired, it holds `TraceReleased` for **this trace**: until the time left jumps up (the game's new window after a
  missed roll, or a hit that found a threat running), the victim goes offline (the trace stops) or the world is not live. It counts as
  the lethal threat meanwhile (respites after it, survived/fatal on the card, one at a time), as the old card did.
- Game: the card's call is `CheatActions.PoliceTipOffCheck` (the gates only; the trace is not touched; the event's detail names no
  network or time). While the victim's engine holds the tip-off, `PoliceTipOff`'s prefix on the game's private
  `PoliceManager.attemptAttack` raises the network's `networkTrackProbability` for that one call to
  `VersusSettings.TippedOffChance(p) = p + (1 - p) * TipOffPercent / 100` and the postfix restores it (also every frame, should the
  call throw), so the game's own roll, raid and retries run unchanged. Going offline before the end stops the trace (the game's
  `userWentOffline`) and with it the tip-off.
- Setting: `[Versus] TipOffPercent` (default **50**: a 30 % network rolls 65 %, a 60 % one 80 %), host setting, at the end of the versus
  settings (format 2; a 1.12 reader ignores the trailing byte, a 1.12 blob reads the default).
- Texts: the card is "Police tip-off" in mode D (window row, tooltip, log lines, end card); the fired line is "Rival tipped off the
  police: the trace's roll is more likely to bring them". The Assistant's Threats tab has no attack text (it describes the game's own
  threats), so nothing changed there.

### R137. After a knock-out the respites count from the return (review M-1)
- The knocked-out world reads "mutex idle", so the lethal threat ended in the frame of the death and the 90 s respite ran during the
  out-time (30 s left at the defaults, none with `KnockoutSeconds >= 90`); traps armed before could fire at once.
- Fix: `DirectorRun.BackInRace(now)` (Core) restarts the lethal and the any respite from now; `VersusSide.KnockoutStep` calls it
  through `DirectorEngine.BackInRace` in the frame the player is back. Armed traps and new deadly cards go through the same gates, so
  they wait for the respite (unit test `After_a_knock_out_the_respites_count_from_the_return`).

### Protocol 1.13
- `ProtoMinor` 13, `RequiredGuestMinor(Versus)` 13: both worlds must run the coin guard and the tip-off (a 0.15.0 world would cut the
  trace and keep a trainer's coins), so a 0.15.0 guest is refused for mode D with "update the mod"; E, A, B keep their minimums. The
  wire changes are appended (`VersusSettings` format 2, `VersusState` format 2, `VersusSummary` format 2), so nothing else breaks.
- Version 0.15.1.

## 0.15.2: keys that need no click, review M8 lows (10 Nov 2026, protocol 1.13)

Owner report of 10 Nov 2026: the "keys found" count missed keys that need no click. Plus the cheap lows of review M8 (L-1, L-2).
Modes E, A, B, the cheats, the anomalies, the Assistant and both transports keep their behaviour apart from the key count (which
every console, the Assistant, the director's summary and the rival panel read). Nothing on the wire changed: protocol stays 1.13 and a
0.15.1 player can still play with a 0.15.2 one (each side counts its own keys and holds its own coins and cues).

### R138. A plain-sight key counts when its page is shown, a source-code key when its source is opened (supersedes part of R112)
- **The game's four modes** (`KEY_DISCOVERY_MODES`, per page of a tapped site): `PLAIN_SIGHT`: `AnnBehaviour.checkToSeeIfPageIsTapped`
  (run by `pageLoaded` once the browser shows a valid page) writes the key on the page at once (`PickPTag`), no click, no sound.
  `SOURCE_CODE`: `TheCloud.GetCurrentPageSourceCode` (only caller: the browser's code button, `AnnBTNAction(CODE)`) inserts the key as a
  comment into a tapped page's source and opens the source viewer; a second press on the same page shows the same text again.
  `CLICK_TO_PLAIN_SIGHT` / `CLICK_TO_FILE`: a click plays `KeyFound` (and makes `Key<N>.txt`); counted since 0.13.3. `CheckIfSiteWasTapped`
  is the page's own `IsTapped`, so a key-less page of a key site counts nothing in any mode.
- **Built**: Core `KeyMode` (the four modes by meaning; the game side maps them by name) and `KeyTally.OnPageShown` (plain sight only) and
  `OnSourceShown` (source code only), next to `OnKeySound` (click modes only) and the key files; each key number once, as before.
  `KeyWatch.PageShownPostfix` on `AnnBehaviour.checkToSeeIfPageIsTapped` and `SourceShownPostfix` on `TheCloud.GetCurrentPageSourceCode`
  (both audited in `HookTargets`, with the four enum members), gated on `KeyWatch.Counting` like the others (not a guest's mirror).
- **Why at those points**: they are the moments the game itself shows the key. A page that is loading cannot open its source (the game
  locks the code button until `aniLoadingPageStop`), and the tapped check runs only after `SoftValidateURL`, so a wrong or offline
  address finds nothing. Seeing the key is enough: the owner said keys get no anti-cheat, and the count says nothing about which sites hold
  keys (both numbers stay plain counts; the visit log is unchanged).
- **Knock-out**: a forgotten key that had no file (plain sight or source) is simply no longer counted; the player can find it again on its
  page. The carried keys are re-marked after the reload as before.
- **Texts**: the PC panel's tooltip no longer says a plain-sight key is not counted; it lists the page and the source.
- **Tests**: unit tests for each mode and each event (`Each_mode_is_found_by_its_own_event`, a key-less page in every mode, once each, the
  limits). Assistant smoke checks `plain_sight_key_found_when_the_browser_shows_its_page`,
  `source_code_key_found_when_its_source_is_opened_not_by_the_visit` and `keys_tab_lists_the_keys_found_without_a_click_and_no_other`: two
  key home pages not found yet get the two modes for the test (the webs are random) and have them put back; the browser goes there with
  the game's `GotoURL` and the code button's own `AnnBTNAction(CODE)`. The smoke's earlier visit of a key site now sets a plain-sight home
  page to source code while it is used, since that visit would find the key.

### R139. The cue before a deadly attack is drawn from the victim's own seed (review M8 L-1)
- `VersusSide` makes a `cueSeed` per race on each side (`System.Random`) and never sends it; the engine for the attacks on this world plans its
  cues with it (`VersusCue.Planner(cueSeed, ...)`). The race seed (sent in `VersusStart`) still drives the knock-out penalty, where knowing it
  gains nothing. `VersusCue` takes any seed; its doc comment no longer says the cue "cannot be predicted" from a shared seed.
- Smokes: `VersusSide.SmokeCueSeed` pins it on both sides (the host's versus-attacks and versus-link smokes and the guest smoke set the same
  `CueSeed()`), so the "sign for the first deadly attack, none for the second" checks keep working.

### R140. A play's price leaves the game's counter at SEND (review M8 L-2)
- Before: the price was only reserved at SEND and taken at the answer, at most what the counter then held, so gear bought during the wait
  made a play cheaper or free. Now `AttackWallet.Reserve` holds the price and the game takes it at once with the game's
  `CurrencyManager.RemoveCurrency` (a game path for the coin guard); the answer settles: sent or armed keeps it (a different charge of the
  rival's engine is settled: less is given back, more is taken as far as there are coins, the rest is `Shortfall`); refused, no answer
  (the deck's timeout or a failed send) and the race's or session's end give the held price back with `AddCurrency`. Refund events of the
  rival's engine (refused after paying, expired or cancelled traps) are unchanged and separate, so nothing is paid back twice
  (an immediate refusal's event carries 0).
- `Free(coins)` is now the counter itself (the held coins have left it); the window's coin line shows the held coins from the wallet and
  rounds coin amounts down to a tenth (`AttackWallet.Show`: never "needs 60 coins (60 free)" for 59.96).
- Smoke check `price_leaves_the_counter_at_send` (both directions): the counter right after SEND of a blackout is 500 -> 470 with 30 held.
- Known edge, unchanged: an answer that arrives after the deck's timeout settles nothing (the play may have run; before it was free too,
  now the price was given back at the timeout).

### Review M8 lows not changed
- **L-3** (a versus smoke with a real save file): not cheap (it needs a save copied into the isolated profile, two deaths and an autosave
  minute in one smoke). Code reading in the review found no write path; `smoke.ps1 -Scenario save` covers the isolation for the other modes.
- **L-4** (the attack window's status lines tell the attacker a little about the rival's world: "no scanner", "site not visited",
  "the rival is offline"): a decision for the owner, not a bug. Kept as it is for now: a status always says why a card cannot be played, so
  refusals are not a mystery and cost nothing; blurring the gear and network reasons to "not available now" is a small change if the owner
  wants Q6 b to cover the window too.
