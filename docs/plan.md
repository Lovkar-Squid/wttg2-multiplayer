# WTTG2 multiplayer: build plan

Plan for a BepInEx 5 + HarmonyX multiplayer mod for Welcome to the Game II (Unity 2018.2.18f1, Mono, net35),
for two players over the internet. Companion documents: `docs/code-map.md` (what the game code does and where
to hook it; a private working note, not part of the public repository, see `docs/README.md`) and
`docs/decisions.md` (key decisions and open questions for the owner).

Hard rules of the project apply to every chunk: no game code, decompiled sources, game DLLs or assets in this
repo; game types are referenced by name only; no user names or user-profile paths in committed files; the game
install is read-only except for installing BepInEx and the mod for a test.

## 0. Status of the code map

`docs/code-map.md` was written from the decompile. Its key claims were spot-checked against
a local decompile (kept outside the repository) and the install before this plan relied on them:

| Claim | Result |
|---|---|
| `UIManager.TriggerGameOver(string)`, `TriggerHardGameOver(string)`, `TriggerLoadEnding()` are public static | confirmed |
| `DataManager.ClearGameData()`, `WriteData()` public static; private fields `_dataLookUp`, `_continueFile`, `_leetMode`; the static ctor reads `WTTG2.gd` from `Application.persistentDataPath` | confirmed |
| `HitManManager.stageHitmanPatrol()` / `triggerHitmanPatrol()` private, `GunFlashGameOver()` / `DeSpawn()` public | confirmed |
| `PowerBehaviour.SwitchPowerOn/ForcePowerOff/ForcePowerOn` public, `powerOff(bool)` private | confirmed |
| `Doors` has public `DoorTrigger` fields (`MainDoor`, `Door8`, ...); `DoorTrigger.openTheDoor/closeTheDoor` private, `ForceOpenDoor/ForceDoorClose` public | confirmed |
| `LightTrigger.triggerLights()` private; `CultSpawnDefinition.InvokeSpawnEvent()` public; `BreatherManager.PlayerSpawnedToDeadDrop()` public; `PoliceManager.processAttack()` and `HackerManager.triggerHack()` private; `TimeKeeper.updateClock()` private | confirmed |
| `StateManager.PlayerState` setter raises `PlayerStateChangeEvents` | confirmed |
| Motion sensor trip handler | it is `MotionSensorManager.motionSensorWasTripped(MotionSensorObject)` (private), on the manager, not on the sensor object |
| `UnityEngine.UNETModule.dll`, `UnityEngine.Networking.dll`, `System.dll` present in `WTTG2_Data/Managed` | confirmed |
| "Steam networking not exposed" (code map section 8) | **corrected**: the game's Steamworks.NET (`Assembly-CSharp-firstpass`, namespace `Steamworks`) contains `SteamNetworking.SendP2PPacket` and friends, so a Steam P2P transport is possible later without shipping Steamworks |
| `SteamManager.Awake`: if `SteamAPI.Init()` fails it only logs an error and the game keeps running | confirmed (matters for running a second instance on one PC) |
| BepInEx installed in the game folder | not yet (no `winhttp.dll`, no `BepInEx/`) |
| .NET SDKs on the dev machine | 8.0, 9.0 and 10.0 SDKs installed |

Everything the code map marks UNKNOWN (layer names, `Camera.main` tag, scene-wired UnityEvents, serialized
tuning numbers) is resolved at runtime by the smoke-test dumps described in M1 and M2.

## 1. Architecture

### 1.1 Model: one authority, mirrors everywhere else

- **Host-authoritative.** The host runs the real game simulation: clock, threat schedulers, random rolls, coins,
  inventory, the PC. The guest runs its own copy of the same scenes (a normal game load) but as a **mirror**: its
  schedulers are switched off with Harmony prefixes and its world state (doors, lights, power, clock, enemy
  mutex, threat visuals) is driven by host messages.
- **Guest actions are requests.** Anything the guest does to shared state (open a door, flip a light, flip the
  breaker, place a sensor, trigger a director threat) is sent as a request. The host validates it against the rules
  and the current state, applies it through the game's own public/private methods, and broadcasts the result. The
  guest applies the result like any other host event. The guest never changes shared state on its own.
- **Victim-local execution for jumpscares.** Kill sequences take over the local camera and controller (the
  `*Jumper` classes lock the local `roamController` and parent the camera to an enemy bone). So when a threat
  targets the guest (modes A, B, C), the host decides that it happens and sends a start event; the sequence then
  runs on the guest's machine (the guest's manager methods are called directly, with the scheduler still
  disabled), and the guest reports the outcome (survived / died). The host keeps `EnemyManager.State` and the
  power lock-out authoritative for both players.
- **Replay guard.** Every patch that broadcasts checks a static `Replay.Active` flag. The mirror code sets it while
  it calls game methods to apply a host event, so replayed calls do not echo back.
- **Mode = a set of switches.** A mode (`Operator`, `Guard`, `Director`, `Versus`, `Coop`) selects which patch
  groups are enabled on each side and which UI is shown. All patches are inert when no session is active, so the
  mod does nothing in single player.

### 1.2 Networking layer

**Choice: raw `System.Net.Sockets` TCP behind a small `ITransport` interface.** One TCP connection per session
(two players, so one connection), `NoDelay = true`, a reader thread and a writer thread, a lock-protected
`Queue<Message>` drained on the Unity main thread in the plugin's `Update`.

Why not the others:

| Option | For | Against | Verdict |
|---|---|---|---|
| Raw `System.Net.Sockets` (TCP) | In `System.dll` of the game; no dependency to ship; trivial framing; reliable and ordered for free; easy to test in-process on loopback; Tailscale gives direct reachability so no NAT punch is needed | No unreliable channel: a lost packet delays the next ones (head-of-line). With 2 players, ~1 KB/s of avatar data and interpolation on the receiver, this is invisible in practice | **Chosen** |
| UNET LLAPI (`NetworkTransport`) | Present in the install; UDP with reliable and unreliable channels | Deprecated; awkward polling API with error codes; ties the core to `UnityEngine` so it cannot be unit-tested without the engine; its configuration/limits are a source of hard-to-debug failures; nothing it adds is needed for two players | Rejected |
| LiteNetLib (an old net35-compatible release) | Good UDP library; unreliable + reliable channels | Must find and pin a release that still targets net35 (not verified); a second DLL to ship and load; NAT punch not needed with Tailscale | Kept as fallback if TCP latency proves bad |
| Steam P2P via the game's own `Steamworks.SteamNetworking` | No IP/Tailscale setup; uses the friend list | Both must run through Steam; older P2P API; second local instance cannot use it | Optional later transport (M11) behind the same `ITransport` |

The `ITransport` interface (`Start/Connect/Send/Poll/Close`, events `Connected/Disconnected`) keeps the option of
swapping in LiteNetLib or Steam P2P without touching protocol or game code.

No .NET 4 APIs anywhere (no `Task`, `async`, `ConcurrentQueue`, `ValueTuple`, `string.IsNullOrWhiteSpace`):
plain `Thread`, `lock`, `Queue<T>`, `Monitor`.

### 1.3 Message format

- **Frame**: `u32 length` (little endian, max 1 MiB, larger = protocol error and disconnect) + payload.
- **Payload**: `u8 type` + body written with `BinaryWriter` (little endian; strings are length-prefixed UTF-8).
  Vectors are three `float`s, rotations a yaw/pitch pair of `float`s (avatars) or Euler `float`s (objects).
- **Unknown types** inside the same protocol major version are skipped (the length prefix allows it) and logged
  once, so a minor version can add messages without breaking an older peer.
- **Type ranges** (one `enum MsgType : byte` in Core):

| Range | Group | Examples |
|---|---|---|
| 0x00-0x0F | Session | `Hello`, `Welcome`, `Reject`, `Ping`, `Pong`, `Bye`, `Resume`, `PhaseChanged` (title/loading/live), `Ready` |
| 0x10-0x1F | Presence | `AvatarState` (pos, yaw, pitch, controller state, `PLAYER_STATE`, `PLAYER_LOCATION`, flashlight on), `Chat`, `Ping marker` |
| 0x20-0x3F | World state | `FullSnapshot`, `DoorChanged`, `LightChanged`, `PowerChanged`, `Clock`, `EnemyMutex`, `MotionSensorPlaced/Returned/Tripped`, `ProductShipped`, `ItemState` |
| 0x40-0x5F | Threats | `ThreatStart`, `ThreatStep`, `ThreatEnd`, `ThreatWarning`, `VictimStart`, `VictimOutcome`, `RunEnded` |
| 0x60-0x6F | Requests | `Request` (u16 id, kind, args), `RequestResult` (id, accepted, reason) |
| 0x70-0x7F | Hacker feed | `FeedUrl`, `FeedKey`, `FeedCoins`, `FeedHack`, `FeedPurchase`, `FeedWifi` |
| 0x80-0x8F | Director | `DirectorState` (budget, cooldowns), `DirectorAction` is a `Request` kind |
| 0x90-0x9F | Versus | `VersusState`, `VersusSeed`, `VersusStart`, `VersusPause`, `VersusEnd`, `VersusResult` (plan M8 + M9; the attacks reuse the director messages both ways) |

- **Rates**: `AvatarState` at 15 Hz (only when changed, otherwise 2 Hz keep-alive), everything else on change.
  The receiver keeps a 3-sample buffer and renders ~100 ms in the past with linear interpolation (yaw with angle
  wrap), snapping on teleports (> 3 m jump or `PLAYER_LOCATION` change across the dead-drop teleport).

### 1.4 Handshake and version check

1. Guest connects and sends `Hello { magic "W2MP", protoMajor, protoMinor, modVersion, gameBuildId, playerName,
   password hash (optional), resumeToken (empty on first join) }`.
   `gameBuildId` is the module version id (MVID) of the game's `Assembly-CSharp` (read at runtime from
   `typeof(GameManager).Assembly.ManifestModule.ModuleVersionId`), so both players provably run the same game build.
2. Host answers `Reject { reason }` when: magic wrong, `protoMajor` differs, `gameBuildId` differs, password wrong,
   a guest is already connected, or the requested mode is not the host's mode. Both sides show the reason in the UI.
   A `modVersion` difference with the same `protoMajor` is accepted with a warning.
3. Otherwise `Welcome { sessionId, resumeToken, mode, role, hostName, leetMode, hostPhase }`.
4. The guest follows the host's phase: if the host is in a live game, the guest starts a new game with the same
   difficulty (see 1.6), sends `Ready` when its `StageManager.TheGameIsLive` fires, and the host replies with
   `FullSnapshot`, after which incremental events flow.

### 1.5 Disconnects and reconnect

- `Ping` every 1 s both ways; RTT shown in the UI. No data for 5 s = connection lost.
- Host keeps the guest slot for 120 s after a loss. The game keeps running on the host (default; see decisions).
- Guest retries every 2 s for 120 s with the `resumeToken`. On `Resume` the host sends a fresh `FullSnapshot`.
- **State-based sync is what makes this cheap**: anything continuous (doors, lights, power, clock, enemy mutex,
  active threat with its phase, placed sensors, delivered boxes, host avatar) is part of the snapshot; events only
  carry changes. A reconnect, a late join and a guest respawn all use the same "load world, send `Ready`, receive
  `FullSnapshot`" path.
- If the guest's game itself was closed, joining again is the same flow as a first join.

### 1.6 Session lifecycle and save isolation

- The plugin object lives for the whole process (BepInEx keeps it across scene loads), so the session survives the
  title -> game -> game over -> title cycle.
- **The guest must never touch its own single-player save.** While a guest session exists:
  - Prefix `DataManager.WriteData()` and `DataManager.ClearGameData()` -> skip (return false).
  - Before the guest's game scene loads, replace `DataManager._dataLookUp` with an empty lookup and set
    `_continueFile = false` (reflection) so the guest's world is generated fresh instead of from its own save,
    without deleting the file. Re-apply after each scene reload (`DataManager.Reset()` re-reads the disk).
  - The guest starts the game from code: set `DataManager.LeetMode` to the host's value, then call
    `TitleManager.Ins.DismissTitle()` (this skips the "are you sure" dialog that would wipe the save).
- **The host** plays a normal run; its save behaves as in single player by default (permadeath included). See
  decisions for the alternative (host saves locked during multiplayer).
- **Pause**: `PauseManager` sets `Time.timeScale = 0`. On the guest, pausing is blocked (prefix
  `PauseManager.Update` while live) and the Esc key opens the mod menu instead. On the host, pause works and
  broadcasts `PhaseChanged(paused)` so the guest shows a "host paused" overlay.
- **End of run**: host postfixes on `UIManager.TriggerGameOver/TriggerHardGameOver/TriggerLoadEnding` send
  `RunEnded { reason }`; the guest plays the same game-over screen locally (its save is protected) and both land on
  the title with the session still connected. The next New Game on the host pulls the guest along.
- `Application.runInBackground = true` is set by the plugin on both sides, so an unfocused window keeps networking
  and simulation running (needed for two instances on one PC and for alt-tab).

### 1.7 Guest scheduler kill-switch (shared by E, A, B, C)

One patch group, `GuestMirror`, enabled when role = guest. Each entry is a Harmony prefix returning `false`
(targets from the code map, parts A, D, E):

| System | Prefix-false target(s) |
|---|---|
| Clock / time's up | `TimeKeeper.updateClock` (clock is set from host `Clock` messages) |
| Threat grace timer | managers' `threatsActivated` handlers below (StageManager itself may keep counting) |
| Hitman | `HitManManager.stageHitmanPatrol`, `keyWasDiscovered`, `threatsActivated` |
| Cult | `CultManager.attemptSpawn`, `powerWentOff`, `attemptLightJump`, `threatsActivated`, `keyWasDiscovered` |
| Doll Maker | `DollMakerManager.triggerDollMakerSpawn`, `triggerMarkerTimesUp`, `forcePowerTrip`, `rePlaceMarker`, `ReleaseTheDollMaker` |
| Police | `PoliceManager.Update` |
| Breather | `BreatherManager.PlayerSpawnedToDeadDrop` (forwarded to the host as "guest entered dead drop" in A/C) |
| Blackouts | `PowerBehaviour.Update` |
| Hacker / virus | `HackerManager.Update`, `HackerManager.RollHack`, `VirusManager.Update` |
| Saves | `DataManager.WriteData`, `DataManager.ClearGameData` |
| Achievements | `SteamSlinger.UnlockSteamAchievement` while `Replay.Active` |

Each target is listed in one `HookTargets` table in code; a **hook audit** at plugin start resolves every target
with `AccessTools` and logs/flags any missing one, so a game update or a typo fails loudly instead of silently.

### 1.8 Threading and frame order

- Network threads only enqueue/dequeue byte arrays. Decoding, game calls and UI happen on the main thread.
- The plugin `Update` drains the inbound queue (bounded per frame), then the mode logic runs, then outbound
  presence is sampled. No Harmony patch sends directly from a game thread other than the main thread (there are
  none; the game is single-threaded).

## 2. Project layout

```
wttg2-multiplayer/
  CLAUDE.md
  README.md                      install, connect and play instructions (owner + friend)
  Directory.Build.props          shared settings; imports GamePaths.props if present
  GamePaths.props.example        template: <GameDir>path to the game install</GameDir>
  GamePaths.props                local copy, gitignored (the real path never gets committed)
  WTTG2MP.sln
  src/
    WTTG2MP/                     the ONE plugin assembly: WTTG2MP.dll (net35)
      WTTG2MP.csproj
      Core/                      no UnityEngine/game references allowed here
        Protocol/                MsgType, Message classes, Codec (BinaryWriter/Reader), Framing
        Transport/               ITransport, TcpTransport (threads + queues)
        Session/                 Handshake, SessionStateMachine, Heartbeat, ResumeTokens
        State/                   plain structs for snapshots (doors, lights, power, clock, threat phase)
        Rules/                   RequestValidator, CoopRules, DirectorBudget, SabotageRules
        Interp/                  Vec3/Angle math and the interpolation buffer
      Game/                      Unity + game code
        Plugin.cs                [BepInPlugin], config, Update pump, runInBackground
        HookTargets.cs           every Harmony target in one table + the hook audit
        Patches/                 one file per system (Doors, Lights, Power, Clock, Saves, Threats/*, Pc/*)
        Mirror/                  apply host events on the guest (Replay.Active guard)
        Avatar/                  the other player: the game's Adam model (R84-R86), the primitive ghost as fallback
        Modes/                   Operator, Guard, Director, Versus, Coop
        UI/                      IMGUI windows: Lobby (host/join), Operator console, Feed, Director, Versus
        Smoke/                   in-game smoke test runner (command-line driven)
  tests/
    WTTG2MP.Core.Tests/          net48 xUnit project; compiles src/WTTG2MP/Core/**/*.cs as linked sources
  tools/
    build.ps1                    dotnet build -c Release
    deploy.ps1                   copy WTTG2MP.dll to <GameDir>/BepInEx/plugins/WTTG2MP/
    smoke.ps1                    launch the game with -mp-smoke=<scenario>, wait for the result file, kill, print
    two-instances.ps1            launch a host and a guest window on one PC (see section 5)
    package.ps1                  zip the plugin folder for the friend (mod files only)
  docs/
    code-map.md, plan.md, decisions.md
```

- **One shipped assembly.** Core is a folder inside the plugin project, not a separate DLL. The test project
  compiles the same `Core/**/*.cs` files as linked sources and references no Unity or game DLL, so any Unity
  reference that leaks into Core breaks the test build: that is the enforcement.
- **Game DLL references without committing them.** `WTTG2MP.csproj` references, with `<Private>false</Private>`
  (never copied to the output):
  `$(GameDir)/WTTG2_Data/Managed/{Assembly-CSharp, Assembly-CSharp-firstpass, UnityEngine, UnityEngine.CoreModule,
  UnityEngine.IMGUIModule, UnityEngine.PhysicsModule, UnityEngine.AnimationModule, UnityEngine.UI, ...}.dll` and
  `$(GameDir)/BepInEx/core/{BepInEx.dll, 0Harmony.dll}`. `GameDir` comes from the gitignored `GamePaths.props` or
  the `WTTG2_GAME_DIR` environment variable; the build fails with a clear message if neither is set. The exact
  Unity module list is fixed in M1 from the install's `Managed` folder. DOTween is referenced only if a chunk needs
  it (it is inside the game's assemblies; again by reference only).
- **Build** with the installed SDK: `dotnet build -c Release`. The plugin targets `net35` using the
  `Microsoft.NETFramework.ReferenceAssemblies` NuGet package (no targeting pack install needed), `LangVersion`
  7.3 or later (C# features that compile to net35 IL are fine; no `ValueTuple`, no `async`). M1 verifies that this
  combination builds on the dev machine and that the DLL loads in the game's Mono.
- **.gitignore**: `bin/`, `obj/`, `GamePaths.props`, `*.user`, `artifacts/`, any `*.dll` (belt and braces).

## 3. Testing approach (applies to every chunk)

1. **Unit tests (no game)**: `dotnet test tests/WTTG2MP.Core.Tests`. Protocol round trips, framing under
   partial reads, handshake accept/reject matrix, session state machine incl. resume, interpolation, and every
   rules engine (requests, co-op deaths, director budget, sabotage). TCP loopback tests run two transports in one
   process.
2. **Runtime smoke test (real game, no human)**: `tools/smoke.ps1 -Scenario <name>` launches `WTTG2.exe` windowed
   with `-mp-smoke=<name>`; the plugin's smoke runner performs the scenario, writes
   `BepInEx/wttg2mp/smoke-<name>.json` (pass/fail per check + diagnostics), and quits. Steam should be running.
   Scenarios grow per chunk (listed in each chunk). The two-instance scenarios start a host and a guest window on
   the same PC (section 5).
3. **Human two-player test**: a short scripted checklist per chunk for the owner and the friend over Tailscale,
   recorded as a dated section in `docs/playtests.md` (created in M1).

An "agent night" below means one unattended overnight agent session (about 6-8 hours of build, test and fix).

## 4. Chunks

### M1 - Networking core, host/join UI, ghost player (2-3 agent nights)

- **Goal**: two game instances connect (host/join), the guest's game starts automatically with an isolated save,
  and each player sees the other as a ghost in the apartment. No gameplay sync yet.
- **Files**: `WTTG2MP.sln`, `Directory.Build.props`, `GamePaths.props.example`, `.gitignore`, `src/WTTG2MP/*`
  (`Core/Protocol`, `Core/Transport`, `Core/Session`, `Core/Interp`, `Game/Plugin.cs`, `Game/HookTargets.cs`,
  `Game/Patches/Saves.cs`, `Game/Patches/Pause.cs`, `Game/Avatar/*`, `Game/UI/LobbyWindow.cs`, `Game/Smoke/*`),
  `tests/WTTG2MP.Core.Tests/*`, `tools/{build,deploy,smoke,two-instances}.ps1`, `README.md`, `docs/playtests.md`.
- **Hooks**:
  - Session: subscribe `GameManager.StageManager.TheGameIsLive` (live), `GameManagerHook.OnDestroy` postfix
    (session world torn down), `TitleManager.Ins` for the title phase; guest auto start via
    `DataManager.LeetMode` + `TitleManager.Ins.DismissTitle()`.
  - Save isolation on the guest: prefix `DataManager.WriteData`, `DataManager.ClearGameData`; reflection on
    `DataManager._dataLookUp` / `_continueFile` before scene 2 loads.
  - Pause on the guest: prefix `PauseManager.Update` while live.
  - Avatar source (no patch): `roamController.Ins.transform`, main camera local pitch via
    `CameraManager.Get(CAMERA_ID.MAIN, out cam)`, `roamController.Ins.MyState`, `StateManager.PlayerState`,
    `StateManager.PlayerLocation`, `FlashLightBehaviour.Ins.LightOn`.
  - Ghost poses: `ComputerChairObject.Ins` (desk/computer), fixed peephole spot from the code map, hidden while
    `HIDING`.
- **Lobby UI** (IMGUI, toggled with F8, also shown on the title screen): name, mode (only "Ghost test" in M1), Host
  (port, optional password), Join (address:port, password), status line (phase, RTT, peer name, last error),
  Disconnect. Settings persist in `BepInEx/config/wttg2mp.cfg`.
- **Ghost**: capsule + head cube + floating name label (`TextMesh`), own unlit material, layer "Ignore Raycast",
  **no collider, no camera, no AudioListener, no `CharacterController`**, interpolated from `AvatarState`.
- **Tests**:
  - Unit: codec round trip for every M1 message; framing with 1-byte chunks and coalesced frames; oversize frame
    rejection; handshake matrix (proto major mismatch, build id mismatch, wrong password, second guest, OK);
    heartbeat timeout; resume token accept/expire; interpolation (wrap-around yaw, teleport snap); TCP loopback
    host+guest exchange 1000 messages in order.
  - Smoke `load`: plugin loaded, hook audit all green, config written. Smoke `newgame`: auto New Game reaches
    `TheGameIsLive`; dumps runtime facts the code map lists as UNKNOWN (main camera tag and layer, player layer,
    `InteractionManager` layer mask, `StageManager` default controller, `TimeKeeper.secondsToMin`, scene names
    loaded) into the smoke JSON. Smoke `pair` (two instances, section 5): host listens, guest joins, guest auto
    starts, both report a ghost receiving `AvatarState`, guest save file timestamp unchanged.
  - Human: over Tailscale, friend joins owner; both walk around the apartment and see each other; friend's single
    player save still continues afterwards; disconnect/reconnect with the cable-pull or `tailscale down` test.
- **Done when**: `dotnet build` and `dotnet test` green; smoke `load`, `newgame`, `pair` green; the human test
  checklist passes once; README explains install and connect.
- **Out of scope**: any world sync (a door opened by one is not opened for the other), threat suppression on the
  guest (threats start only after 450 s or the first key, so M1 sessions avoid them), modes.
- **Risk**: medium. Unknowns: net35 build with the modern SDK (mitigation: reference-assembly package, test day
  one), Mono socket quirks (mitigation: plain blocking sockets on threads), second instance behaviour (Steam init
  fails in the second process but the game continues, as verified in `SteamManager`).
- **Effort**: 2.5 nights.

### M2 - Mirror world foundation (2 agent nights)

- **Goal**: the guest's world is a faithful mirror of the host's shared state and runs no threats of its own. Base
  for E, A, B and C.
- **Files**: `Core/State/*` (snapshot structs + diff), `Game/Patches/{Clock,Doors,Lights,Power,GuestSchedulers}.cs`,
  `Game/Mirror/*`, `Game/HookTargets.cs` (extended), smoke scenario `mirror`.
- **Hooks**:
  - Kill-switch table of section 1.7 (all prefix-false on the guest).
  - Clock: host subscribes `TimeKeeper.UpdateClockEvents`; guest writes `gameHour`/`gameMin`/`curTimeStamp` and
    executes `UpdateClockEvents` so wall clocks update.
  - Doors: host postfix `DoorTrigger.openTheDoor/closeTheDoor` (private) and `DoneWithLockAnimations` (lock); id =
    `LookUp.Doors` field name; guest replays `ForceOpenDoor/ForceDoorClose` and the lock state; guest sets
    `LockOutAutoClose = true` on mirrored doors (auto-close uses the local `Camera.main` distance and would close
    host-opened doors on the guest).
  - Lights: host postfix `LightTrigger.triggerLights` (id = `transform.position.GetHashCode()`, state
    `LightsAreOn`); guest invokes the same private method when the state differs.
  - Power: host subscribes `PowerBehaviour.PowerOffEvent/PowerOnEvent` and postfixes `ForcePowerOn` (it does not
    raise `PowerOnEvent`); mirror `LockedOut`. Guest replays `ForcePowerOff/ForcePowerOn`.
  - Enemy mutex: host polls `EnemyManager.State` every frame (it is a field, not patchable) and sends changes;
    guest writes it.
  - Threat activation: host subscribes `StageManager.ThreatsNowActivated`; message only (guests ignore locally).
  - `FullSnapshot` built from all of the above + host avatar; sent on `Ready` and `Resume`.
- **Tests**: unit: snapshot encode/decode, diff (only changed entries), apply order. Smoke `mirror` (two instances):
  host script opens/closes `MainDoor`, toggles every `LightTrigger`, forces power off/on, advances the clock; guest
  reports matching states; guest kill-switch audit (`EnemyManager.State` stays as the host sets it; no
  `ThreatsNowActivated` handler armed a timer on the guest after `ManuallyActivateThreats` on the guest).
  Human: friend watches doors and lights follow the owner; a reconnect restores the same state.
- **Done when**: smoke `mirror` green; reconnect restores the snapshot; 20 minutes of host play with threats active
  produce no threat on the guest.
- **Out of scope**: enemy visuals, guest interactions, UI beyond a debug overlay.
- **Risk**: medium: scene-wired side effects of skipped methods (mitigation: hook audit + a "guest error log"
  that counts exceptions per patch in smoke runs).
- **Effort**: 2 nights.
- **Status (11 Oct 2026): built.** Smoke `mirror`, a 20-minute `soak` and a 15-minute `soak` with real host threats (cult, hitman) green, see
  `docs/playtests.md`. Deviations:
  the host reads and diffs its world instead of patching the setters (R12), a fixed apply order on the guest (R13),
  breaker replay (R14), the guest's own clicks stay local until M5 (R15), kill-switch scope (R16), ids (R17),
  version 0.3.0 / protocol 1.1 (R18). The human lines are open.

### M3 - Mode E "Operator": security console (2 agent nights) - first playable two-player mode

- **Goal**: the friend has no avatar; a security-room UI shows camera feeds of apartment and hallway, motion
  sensors, threat warnings and the hacker's status; remote actions are requests to the host.
- **Files**: `Game/Modes/Operator/*` (camera rig, feed selection, request buttons), `Game/UI/OperatorConsole.cs`,
  `Game/Patches/MotionSensors.cs`, `Core/Rules/RequestValidator.cs`, camera anchor config
  `BepInEx/config/wttg2mp.cameras.cfg` (our own data: positions picked in-game with a dev key).
- **Design**:
  - Guest's `roamController` is locked (`SetMasterLock(true)`) and parked at a safe point; its main camera is
    moved to the **selected feed's anchor** (so audio, `LightFadeLOD` and `Camera.main` checks behave as if the
    viewer stands there); small feeds are extra mod cameras rendering to `RenderTexture`s at low resolution and a
    staggered refresh rate (e.g. 1 thumbnail per frame).
  - Default anchors: main room, bathroom, peephole/outside main door (hall 10), stairwell, lobby, dead-drop room.
    Picked at runtime with a dev key that logs position/rotation (coordinates from the code map are the
    starting points).
  - Panels: host status (location, `PLAYER_STATE`, flashlight), clock, power, enemy mutex as a threat banner
    ("Something is in the hallway", "Police are coming" only if the hacker owns the police scanner, etc.),
    motion sensor list (placed sensors and trips), event log.
  - Remote actions (requests, host validates): toggle a room's lights, lock/unlock and close the main door, "ping"
    the hacker (sound + toast on the host). Host shows a toast for each applied request and can disable remote
    actions in its F8 menu.
- **Hooks**: motion sensors: host postfix `MotionSensorObject.PlaceMe(Vector3, Vector3)`,
  `MotionSensorManager.ReturnMotionSensor`, `MotionSensorManager.motionSensorWasTripped(MotionSensorObject)`;
  requests applied on the host through the private `LightTrigger.triggerLights`, `DoorTrigger.rightClickAction`
  (lock toggle, requires `DoorLockable` and not busy) and `DoorTrigger.ForceDoorClose`. Threat banners from
  `ThreatStart/End` (host postfixes on `HitManManager.triggerHitmanPatrol`, `CultSpawnDefinition.InvokeSpawnEvent`,
  `DollMakerManager.stageDoorSpawn`, `PoliceManager.processAttack`, `BreatherManager.PlayerSpawnedToDeadDrop`
  with state check, `PoliceManager.triggerWarning`, and the matching end methods `HitManManager.DeSpawn`,
  `CultManager.DeSpawn`, `DollMakerManager.ClearWarningTrigger`, `BreatherManager.TriggerSafeDeSpawn`).
- **Tests**: unit: request validation (cooldown per action, rejected while `EnemyManager.State == LOCKED`, rejected
  while the target door is busy, unknown light id). Smoke `operator` (two instances): guest requests a light
  toggle and a main-door lock, host applies and guest mirrors; feeds render (non-black pixel check on each
  `RenderTexture`); host places a motion sensor via code and trips it, guest console shows it. Human: one full
  run with the friend calling out what they see.
- **Done when**: a full night can be played with the friend operating; remote actions arrive within one RTT +
  animation; the console works at 1080p and 720p.
- **Out of scope**: enemies visible on the feeds (M4), director powers (M7).
- **Risk**: low-medium: GPU cost of feeds (mitigation: thumbnails at 256x144, one refresh per frame), camera
  culling of `LightFadeLOD` lights (mitigation: main camera follows the selected feed).
- **Effort**: 2 nights.
- **Status (11 Oct 2026): built.** Smokes `operator` (two instances: every remote action and refusal, feeds, blackout,
  motion sensor, threat events, resume) and `cameras` green, see `docs/playtests.md`. Deviations: anchors picked with
  the `cameras` smoke, the outside of the main door is hall 8 (not 10), plus a dead drop alley camera (R19); the player
  is locked where the intro left it instead of parked (R20); the banner follows the mirrored enemy mutex and the threat
  postfixes feed one `ThreatEvent` message (R21); placed sensors are read, not patched (R22); request rules (R23); mode
  selection, a minimum guest protocol per mode, 0.4.0 / protocol 1.2 (R24). The human lines are open.

### M4 - Threat mirroring, visual (3 agent nights) - completes E, prerequisite for A

- **Goal**: enemies acting against the host are visible on the guest (feeds in E, in the world in A):
  Hitman (Lucas) approach, lock-pick, patrol, exit; cult male spawn/despawn; doll maker at the door and the talk;
  SWAT staging; breather at the dead drop door; blackouts already work from M2.
- **Files**: `Game/Patches/Threats/{Hitman,Cult,DollMaker,Police,Breather}.cs`, `Game/Mirror/Threats/*`,
  `Core/State/ThreatPhase.cs`.
- **Hooks** (host broadcast -> guest visual replay, from code map part D/E):
  - Hitman: postfix `HitManManager.triggerHitmanPatrol`, `SpawnHitman(HitmanSpawnDefinition)`,
    `HitmanBehaviour.PatrolTo`, `TriggerAnim(string)`, `EnterMainRoom`, `EnterBathRoom`, `LeaveMainRoom`,
    `ExitMainRoom`, `HitmanProxyBehaviour.TriggerPath`, `HitManManager.DeSpawn`. Guest: `HitmanBehaviour.Ins.Spawn(def)`,
    `TriggerAnim`, `PatrolTo`, `HitmanBehaviour.Ins.DeSpawn()` (never `HitManManager.DeSpawn` on the guest).
    Definitions are identified by a stable key (definition asset name, checked at runtime to be unique).
  - Cult: postfix `CultSpawner.Spawn(Vector3, Vector3)` and `DeSpawn` (protected), `CultMaleBehaviour.WasSpawned`
    / `WasDeSpawned`; guest places the male via its spawner (visual only; `CultSeePlayer`/`CultPlayerDistance`
    must not fire on the guest: prefix-false `CultManager.StageCloseJump` on the guest in E).
  - Doll maker: postfix `DollMakerManager.stageDoorSpawn`, `DollMakerBehaviour.StageSpeech`, `DeSpawn`,
    `DollMakerMarkerBehaviour.SpawnMeTo`, `DollMakerManager.MarkerWasPlaced`.
  - Police: postfix `PoliceManager.processAttack` (+ `powerWasTripped` via `Traverse`), `TriggerRaidRoomRoam`,
    `triggerStairJumpPre`, `triggerFloor8PreJump`; guest runs the private `spawnForRaid` / `spawnInStairWay` /
    `spawnSwatInHallWay8` for staging visuals only.
  - Breather: postfix `triggerDoorPatrol`, `TriggerWalkToDoor`, `triggerOpenDoor`, `rollNextAttempt`,
    `TriggerSafeDeSpawn`; guest drives `BreatherPatrolBehaviour.PatrolSpawn` and the door tween.
  - Kills of the host are shown on the guest as a camera cut to the nearest feed + game-over banner (no local
    jumpscare for the operator).
- **Tests**: unit: threat phase state machine (start/step/end, idempotent replays, resync from snapshot mid-phase).
  Smoke `threats` (two instances): host forces each threat (`HitManManager` fire window set to 0 via reflection,
  `CultSpawnDefinition.InvokeSpawnEvent` on a definition for the current location, `DollMakerManager.ReleaseTheDollMaker`
  plus window 0, police `processAttack`), guest reports the matching actor active/visible and later despawned, and
  the guest log has no exceptions. Also a logging-only run that records the scene-wired call orders the code map
  could not see (`BeginPatrolEvents`, patrol point events, anim events).
- **Done when**: each threat is visible on the guest from start to end in smoke runs; a mid-threat reconnect shows
  the actor in a plausible phase; no guest-side kill can fire in E.
- **Out of scope**: guest as a target (M6).
- **Risk**: high: animator/NavMesh-driven actors and scene-wired events (mitigation: replay at the granularity of
  public steps + periodic position correction of the actor transform at 5 Hz from the host).
- **Effort**: 3 nights.
- **Status (11 Oct 2026): built.** Smoke `threats` (two instances, the host with the threat trace) green, plus the
  regressions, see `docs/playtests.md`. Deviations: enemies are mirrored as actor state (pose, visible parts, animator
  states and parameters) read on the host and applied on the guest, not by replaying their methods (R25); the replayed
  animations' events that hit the guest's camera or world are skipped (R26); visible steps, a threat tracker with a
  snapshot and a reconcile with the enemy mutex, sound cues (R27); the kill banner with a cut to the nearest camera (R28);
  the logging run's findings (R29); 0.5.0 / protocol 1.3 (R30); file list (R31). The human lines are open.

### Operator intel - the hacker's PC on the console (follow-up to E, owner request 11 Oct 2026)

- **Goal**: "make the operator see exactly when which site is open, and how long the hacker still has on the wifi
  before the police trace him". A "HACKER'S PC" panel on the operator console: the open site, since when, recent
  visits; the timed deep-web sites with when each opens and closes; the wifi network and the police trace's countdown
  with warning colours and log lines at 60/30/10 s; keys and coins.
- **Design**: the host reads its PC every frame (no patches) and sends one `PcState` message on change, countdowns
  once a second; Core computes the site windows and the trace's log events (decisions R32-R36).
- **Tests**: unit tests for the codec, the site schedule, the countdown display, the trace watcher, the sender's rate
  and both transports; smoke `intel` (two instances) with screenshots `smoke-operator-intel-*.png`.
- **Status (11 Oct 2026): built**, smoke `intel` and the regressions green, see `docs/playtests.md`. Version 0.6.0 /
  protocol 1.4. The human lines are open.

### Building cameras - the whole building on the operator console (follow-up to E, owner request 11 Oct 2026)

- **Goal**: "cameras around the whole building, with a full UI so the operator can see the lobby, hallways, stairwell
  and so on", plus infrared night vision when an area is dark but powered.
- **Design**: a `survey` smoke measured what the world really contains (docs/building-survey.md); 25 cameras in data
  on three pages; a building map (side section by floors) with camera icons, the hacker, live threat markers and
  sensors; only the big view live, thumbnails round robin on the visible page under a memory cap; breaker cameras go
  "no signal" in a blackout, the building's stay on (the game's own power model); IR from the game's Colorful effects
  and an IR illuminator, switched by a measured darkness (decisions R37-R41). The map and console logic are Core
  view-models (`BuildingModel`, `BuildingMapLayout`, `MapMarkers`, `CameraBoard`) for the coming uGUI overhaul.
- **Tests**: unit tests for the camera table and file, the building model, the map layout, marker mapping and merging,
  paging, round robin, the IR switch, the rate gate and the memory fit; smokes `survey` (one instance) and `building`
  (two instances: every camera with the map, map clicks, paging, FPS in four feed modes, IR, blackout, markers).
- **Status (11 Oct 2026): built**, smokes `building` and the regressions green, see `docs/playtests.md`. Version 0.7.0,
  protocol 1.4 unchanged. Next: the console's uGUI overhaul (owner request). The human lines are open.

### UI overhaul - every mod screen on uGUI (owner request 11 Oct 2026)

- **Goal**: "a much nicer, really cool UI", a mix of a retro CCTV terminal (scanlines, CRT feel, blinking REC, VHS time,
  grain, a glitch on danger), a dark-glass security dashboard (translucent panels, cyan accents, icons, fades, slides,
  progress bars) and the game's own computer OS (window chrome, tabs, the game's fonts and colours at runtime).
- **Design**: one Screen Space Overlay canvas built from code with a CanvasScaler (1600x900 reference, "shrink"), a nested
  canvas per screen, themed components (panel, button, toggle, tab bar, list, meter, badge, toast/banner, OS window),
  procedural textures and icons from Core, the game's fonts picked at runtime, the CCTV overlay and the glitch from tiny
  textures plus the game's own Colorful effects on the big view while a glitch runs; every function and hotkey kept; the
  building-cameras view-models reused (decisions R42-R47).
- **Tests**: unit tests for the raster shapes, procedural textures, icons, palette contrast, the console layout at eight
  screen sizes, easing, the glitch model, toasts and the VHS clock; smoke `ui` (two instances: every screen at 720p and
  1080p, the click path, FPS with the UI shown and hidden) and the regressions.
- **Done when**: every screen of 0.7.0 exists in uGUI with all its functions, screenshots of each at 1280x720 and
  1920x1080, the guest's frame rate not lower than with the IMGUI console.
- **Status (11 Oct 2026): built**, smoke `ui` and the regressions green, see `docs/playtests.md`. Version 0.8.0, protocol
  1.4 unchanged. The human lines are open.

### Operator + anomalies - an observation-duty variant of mode E (owner request 11 Oct 2026, 3.5-4 agent nights)

Owner answers (11 Oct 2026, decisions "Owner answers (11 Oct 2026)") are binding. Design decisions: R49-R60. Order: after
the owner's first play session with the friend, before M5 (the owner's words; mode A itself starts after chain6).

- **Goal**: an optional variant of mode E. Besides guarding the hacker, the Operator watches the camera feeds for
  anomalies, things that are wrong in the picture, and reports them (camera or room + type). Anomalies exist **only on
  the Operator's camera feeds**; the hacker's world never changes. Missed anomalies raise a danger level; at the limit
  the host sends a real game threat at the hacker. Rewards, each with its own lobby switch: a correct report removes
  the anomaly and a wrong one locks reporting for 30 s; DOS coins for the hacker per correct report (amount set in the
  lobby); a score screen at the end of the run. Our own content only: no name, text, image or asset of any other game,
  and only WTTG2 objects present at runtime in the player's own install plus things generated in code.
- **Genre notes (web research, general mechanics only)**: observation-duty games show a set of rooms on cameras; an
  anomaly appears every so often after a grace period; the player picks room + type and confirms; a correct report
  "fixes" the camera, a wrong one is punished on harder levels (a cooldown or a lock-out), because without a penalty
  players spam every type in every room; a warning comes at about three active anomalies and the night is lost at about
  four; the fair anomalies are the large ones (figures, lights, whole-object changes), tiny size changes feel unfair;
  room-wide types (lights, camera faults) need a room report, object types an object. What we take: the loop, a lock
  after a wrong report (owner), a warning before the limit, large-only anomalies on the easy preset, a camera-fault type.
  What we do differently (R49): danger instead of an instant loss (the limit sends a WTTG2 threat that the hacker can
  survive), anomalies that age (an old one weighs more), the clock pauses while a real threat runs, the operator has a
  second job (guarding), and two players share the consequence.

- **Status (11 Oct 2026): built**, smokes `props`, `anomaly` and the regressions green, see `docs/playtests.md`. Version
  0.9.0, protocol 1.5. Deviations (decisions R61-R65): four areas with eight props, not six (the corridors are empty);
  a 100 px visibility floor; proxies of static-batched props from their collider meshes; a report matches the area or a
  camera that sees it; the console-on signal is an `AnomalyAck` with id 0; Changed repaints; figure spots within 14 m. The
  human lines are open.

#### Rules

- **Lobby (host, before the game starts)**, in the F8 window under mode "Operator (mode E)": a variant switch
  `Classic` / `Operator + anomalies`, then (only with the variant on) a difficulty preset `Calm` / `Normal` / `Hard` and the
  owner's three switches:
  1. **Reports clear anomalies** (default on): a correct report removes the anomaly; a wrong report locks reporting for
     **30 s** (owner). Off: a correct report only marks the anomaly "reported" (it stops counting for danger, stays on
     the feed and fades out 3 min later); a wrong report does not lock, it counts as a false alarm (score) and adds a
     short-lived danger weight so spamming still costs something (R54).
  2. **DOS coins for the hacker** (default off) with an amount (default 10, 1-50, step 1): every correct report adds
     that many coins on the host through the game's `CurrencyManager.AddCurrency`.
  3. **Score at the end of the run** (default on).
  Config: `Operator/Variant`, `Operator/AnomalyDifficulty`, `Operator/ReportsClear`, `Operator/CoinsPerReport` (0 = off),
  `Operator/ShowScore`; command line `-mp-anomalies=on|off` for the smokes. The switches are locked while the host's
  game is live (they apply to the next New Game) and shown read-only to the guest.
- **Settings travel in the session handshake** (R50): `Welcome` gets an `AnomalySettings` block at its end; the Steam
  lobby data gets a `variant` key so an invite shows "Operator + anomalies" before joining; the settings are sent again
  at the start of every `AnomalySnapshot` (after every Ready, so a change made on the title between runs reaches a
  connected guest before the next run). The variant needs protocol 1.5 on the guest: `RequiredGuestMinor(Operator,
  anomalies) = 5`, refused with a readable reason (handshake and `LobbyMetadata.Check`); Classic still needs 1.4.
- **Authority** (R51): the host decides everything: the scheduler, which anomaly, which prop or camera, when; it
  validates reports, keeps the lock, computes danger, triggers threats, pays coins and keeps the score. The guest
  renders the anomalies it is told about on its own camera feeds, sends reports and one acknowledgement per anomaly
  (rendered / could not render). The guest never decides an outcome; the host never renders an anomaly.
- **Visible only to the Operator, the hacker's world never changes** (R52): every anomaly is applied **only around the
  Operator's camera renders** in the guest's process (render-scoped: on before the render, restored in a `finally`
  right after) or is the console's own picture (camera faults). Nothing is changed in the host's world; the host has no
  anomaly code that touches a game object. In the guest's own world nothing persists between frames, so the M2 mirror
  (which reads doors and lights in `Update`), the M4 actor mirror, `DistanceLOD` (which rewrites `renderer.enabled`
  every 0.1 s), `LightFadeLOD`, physics and the game's scripts never see an anomaly, and nothing the guest has can flow
  back: the guest sends only `Request`, `AnomalyReport` and `AnomalyAck`, none of which carries world state. The smoke
  proves it (Tests).
- **Anomaly catalogue for the real rooms**: below.
- **Report**: pick the camera (the big view's camera by default; or a thumbnail, a map icon or a room on the map) and a
  type, confirm. A report names a camera and its area; it is correct when an active, unreported anomaly of that type is
  in that area (camera faults: on that camera; figures: the area the figure stands in, from whichever camera it was seen).
- **Pacing**: grace 4 min after the console engages (and never before the operator console is on); then a spawn interval
  that shrinks through the night, a minimum spacing, at most one anomaly per object, caps per area and per type; no spawn
  while a real threat runs (R53).
- **Pressure**: danger = the sum of the weights of the active, unreported, **visible** anomalies, each weighing 1 when new
  and growing to 2 over 2 minutes; warning at 50 %, high at 75 %, the limit at 100 % sends a threat from a per-preset
  ladder; then everything resets (R55, R56).
- **Score** (switch 3): found, missed, false reports, average and slowest time to report, threats caused; shown to both
  players at the end of the run (R58).

#### Anomaly catalogue

Nine types. "Prop" means a renderer from the prop survey (step 1) that the curated table lists for an area. Every type
is made by the guest at render time and undone after the render; the host only sends `(id, type, area, prop or camera,
variant, seed)`. A camera "can see" an anomaly when the prop table (verified by the `props` smoke for the default
cameras, and by the guest at runtime for an edited camera file, R60) says so.

| Type | How it is made (guest, render-scoped) | Where / which cameras | IR night vision | Blackout ("no signal") | Undone by |
|---|---|---|---|---|---|
| **Missing** | the prop's renderers `enabled = false` for the render (works on static-batched renderers too; applied after `FeedRig.ShowNear`, so the feed's own LOD switch-on cannot undo it) | any listed prop of size >= 0.25 m (Calm >= 0.5 m) on any camera that sees it: chairs, the monitor, the TV remote, mugs and bottles, vases, pictures, the plunger, towels, lobby chairs and planters, mailboxes, trash bags and garbage cans in the alley, the stairwell trash, the maintenance room's mop bucket | visible (shape gone) | invisible while its cameras show no signal: its age stops and it weighs 0 (R55) | report / reset: the renderers are simply no longer hidden |
| **Moved** | the original hidden (as Missing) + a **proxy**: our own `GameObject` with only a `MeshFilter`/`MeshRenderer` using the prop's `sharedMesh` and `sharedMaterials`, at a new pose (moved 0.6-2.5 m along a free surface found by a downward ray at spawn time, or turned >= 60 degrees about the vertical). Proxies have no collider, no script, no audio; active only during the operator's renders | non-batched props only (the survey's `isPartOfStaticBatch` false and no "Combined Mesh"); Hard may use 0.4 m moves, Calm >= 1 m | visible | as Missing | report / reset: proxy destroyed, original shown |
| **Extra** | a proxy clone of a non-batched prop **already in that scene** at a free spot of the same area (another mug on the table, a second chair, a third trash bag), never a model from elsewhere | areas with at least two free spots found at spawn | visible | as Missing | proxy destroyed |
| **Changed** | the prop's `sharedMaterials` swapped for the render by tinted copies (strong hue shift: a red sofa, a green door, a black lamp shade) or a swap of two props' materials of the same area | lit areas only: the host spawns it only where the area is lit in its world (power on and the room's switch on; building "night areas" - stairwell, balcony, alley - never) | **colour is invisible in IR**: a Changed anomaly whose area goes dark is hidden (age stops, weight 0) until the light is back | as Missing | materials restored |
| **Door** | a closed door shown **ajar** (30-70 degrees) or a door that should be closed shown wide open: the door's visual renderers hidden + a proxy of the door leaf at the open angle (doors are under `NonStatic`) | tenant doors and fake doors in corridors 1/3/5/6/8/10, the stairwell's floor doors, the maintenance room door, the dead drop door, the balcony door and the bathroom door. **Never the apartment's main door** (its real state is the Operator's key information against the hitman, R59). Only on a door that is closed in the mirrored world; if the real door opens, the anomaly ends as "void" (not counted) | visible | as Missing | proxy destroyed |
| **Light** | a lamp's `Light.intensity` set to 0 (a dead lamp), its colour turned (deep red or cold blue) or a flicker (intensity modulated per render with a seeded pattern), plus its fixture renderer's emission tint where the survey found one; never `Light.enabled` (driven by `DistanceLOD` and `InteractiveLight`) and never `TriggerLight` or a `LightTrigger` (they save and raise game events) | **building lights only** (corridors 1-10 except 8, the stairwell's 21 lamps, the lobby, the maintenance room, the alley and the dead drop room): the apartment's and corridor 8's lamps belong to the hacker's switches and breaker and would be mistaken for real changes | colour and flicker need normal light, so the host spawns them only in lit areas; the IR "night areas" (stairwell, alley) get only the dead-lamp variant, which darkens part of the picture before the IR switch and stays visible as a darker patch in IR (the `props` smoke measures each lamp; a lamp whose loss is not measurable is not listed) | building lights are never on the breaker: unaffected | intensity/colour restored |
| **Camera fault** | the console's own picture: **static** (the NO SIGNAL noise without the text, on a camera that has power), **frozen** (the feed stops: the thumbnail is not refreshed and the big view shows the frame captured at spawn, with the VHS clock frozen), **wrong room** (camera A shows camera B's picture under A's name and clock; on the big view the main camera is placed at B's anchor) | one camera at a time; never a breaker camera during a blackout (its real "no signal" would be indistinguishable); camera ids by name in the default table (an operator file without that name acks "could not render" and the host voids it) | static and frozen look the same in IR; wrong room shows B's own signal (IR if B is dark) | blackout: faults are only spawned on powered cameras; a breaker camera whose power goes off ends its fault as void | the feed is live again |
| **Figure** | a dark human silhouette: at engage the guest bakes (`SkinnedMeshRenderer.BakeMesh`) one human model from its own enemy pool (a model in the guest's install, never shipped; preferably a body without a hat or gun) into a static mesh and draws it with a flat near-black unlit material so it reads as "a person", never as a specific enemy; standing in a corner, behind a door's glass, at the end of a corridor, on a stair landing; it may turn its head towards the camera between renders | areas with floor space for 0.5 x 0.5 m on a camera's view; **never in an area where a real threat actor is visible or the M4 tracker runs a threat there**, and never in the hacker's room (it would be read as the hacker or a real intruder) | in IR the illuminator lights the scene but the figure's unlit black stays black: a black shape in the green picture, very visible | as Missing | mesh hidden |
| **Strange** | a proxy of a non-batched prop in an impossible pose: upside down, floating 0.4-0.8 m with a slow bob, lying on its side on a wall, or 1.6x its size; the original hidden | as Moved, plus props at least 0.3 m | visible | as Missing | proxy destroyed |

What we do not use: anything audible (anomalies are silent, so the hacker cannot hear them in either world), the
hacker's ghost, the enemy actors themselves, real door/light state changes, size changes below 1.3x, colour changes on
props smaller than 0.3 m, and any camera fault that hides a real threat for more than one camera.

#### Report flow (new uGUI console)

- **Opening**: a `REPORT` button in the console's top bar and in the view's bottom-right corner, key **R**. A report card
  slides up over the bottom of the camera view (inside `ConsoleLayout.View`, never over the panels).
- **Camera / room**: the big view's camera is preselected ("CAM 03 Bathroom - Apartment 8, bathroom"). While the card is
  open, number keys, PageUp/PageDown, a thumbnail click or a map icon click change it (the camera keys keep their meaning);
  a click on a room box of the building map picks that room directly (the card then shows the room without a camera).
- **Type**: a 3x3 grid of type buttons with drawn icons (Core `Icons`: missing, moved, extra, changed, door, light, camera
  fault, figure, strange) and keys **Q W E / A S D / Z X C** in the same layout (no clash with 1-9, M, R, F8-F10; while the
  card is open these letters belong to it, as hotkeys already pause while a text field has the keyboard, R46).
- **Confirm**: Enter or the `SEND REPORT` button; Esc or R closes the card. One report in flight at a time.
- **Feedback**: the card shows "VERIFYING" with a 1.5 s bar (the host answers at once; the delay is presentation only).
  Correct: a green "ANOMALY CLEARED" on the card, a 0.4 s static burst on that camera's feed while the anomaly goes,
  a log line, "+10 DOS sent to the hacker" when coins are on. Correct with switch 1 off: "CONFIRMED - logged". Wrong:
  red "NOTHING UNUSUAL THERE", and with switch 1 on the REPORT button becomes a 30 s countdown ring ("LOCKED 0:27"),
  greyed card, the key does nothing. A report sent during a lock (a modified guest, or a race) is refused by the host
  with the remaining time and does not extend the lock. The lock survives a resume (it is in the snapshot).
- **Danger meter**: in the top bar a "SIGNAL INTEGRITY" bar (100 % = no danger) with the active-anomaly count hidden
  (the Operator should not learn how many there are from the UI; only the bar). Warning: amber bar, a glitch pulse (the
  existing `GlitchModel`, 0.5) and the log "Interference on the cameras". High: red, blinking, a short tone generated in
  code (`AudioClip.Create`, a 2-tone beep; no game or external sound). Limit: the threat banner of M3/M4 plus "THE
  INTERFERENCE DREW SOMETHING TO THE HACKER".
- **Reference view (Calm and Normal only)**: hold **Tab** to see the selected camera's clean reference frame (captured by the
  guest at engage and refreshed on a camera with no anomaly every 2 min with the same lighting). Hard has no reference.
- **Score card** (switch 3): at the end of the run a full-view card on the console and a card on the host (R58).
- Mouse and keyboard reach every step; the card's buttons go through the EventSystem like the rest (R46); the smoke checks
  the click path for the report card.

#### Pacing (host, Core `AnomalyScheduler`, deterministic with a seed, unit-tested)

| | Calm | Normal | Hard |
|---|---|---|---|
| Grace after the console engages | 4 min | 4 min | 3 min |
| Interval at the start / at the end of the night (linear over the night fraction from the host's clock, +-25 % jitter) | 150 s / 90 s | 110 s / 55 s | 80 s / 35 s |
| Minimum spacing between two spawns | 45 s | 30 s | 20 s |
| Danger limit (weights) | 7 | 6 | 5 |
| Types | no Strange size change, no Moved < 1 m, Changed only on props >= 0.5 m | all | all, smaller props, 0.4 m moves |
| Reference view (Tab) | yes | yes | no |
| Threat ladder at the limit (R56) | blackout, hack, cult | cult, blackout, hitman | hitman, cult, blackout |

Rules for every preset: at most one anomaly per object (prop, door, lamp, camera); at most two active per area and one
camera fault at a time; the same object not again within 10 min; types weighted so no type is more than 25 % of a night;
**no spawn while `EnemyManager.State` is not IDLE** and for 60 s after a threat ends; no spawn on an area whose cameras
are all without signal; Changed and coloured Light only where the area is lit (host world: power + switch states; the
night areas never); Figure never where a threat actor is or where the hacker is. A spawn that the guest cannot render
(`AnomalyAck` failed, or no ack within 5 s) is voided and not counted. Spawns stop at 4 AM (the night's end) and once the
mutex is LOCKED.

#### Pressure, escalation and reset (host, Core `DangerMeter` + `EscalationPlanner`, unit-tested)

- Weight of an anomaly: 0 when reported (switch 1 off) or hidden (all its cameras without signal; a Changed or coloured
  Light anomaly in a dark area); otherwise `1 + min(visibleAge / 120 s, 1)`; `visibleAge` only counts while it is visible
  and while no real threat runs (the clock pauses during threats, R53). A false alarm with switch 1 off adds 0.5 for 60 s.
  Danger = sum / limit, shown as the meter.
- Stages: Calm < 50 %, **Warning** >= 50 %, **High** >= 75 %, **Limit** >= 100 %. Hysteresis 5 % so the stage does not
  flicker. The Operator gets the meter, the glitch and the tone (above). **The hacker gets a subtle cue** (host toast, no
  world change): at High a small grey toast "The operator's cameras are acting up" and nothing else (R57). Configurable
  `Host/AnomalyCuesForHacker` (default on).
- **At the limit** the host walks the preset's ladder and fires the first entry whose gates pass (the game's own entry
  points; hooks below). Gates for every threat: live, mutex `IDLE`, not `LOCKED`, not being hacked. Lethal threats (cult,
  hitman) only once `StageManager.threatsActivated` is true (before that the ladder uses only the blackout). If nothing
  passes, it retries every 5 s; after 60 s with nothing possible it holds at the limit (the meter shows "HOLDING") and fires
  as soon as one gate passes. Police, doll maker, breather, the cult's dark spawn and light jump are never used (R56).
  | Threat | How (host) | Extra gates |
  |---|---|---|
  | Blackout | `PowerBehaviour.ForcePowerOff()` then clear `fireWindowActive` (review M3-4) | power on, not `LockedOut` |
  | Hack | private `HackerManager.triggerHack()` (the VPN still rolls: the hacker's own defence) | `openForHacks`, the hacker at the PC (`PLAYER_STATE.COMPUTER`) and online |
  | Cult | private `CultManager.attemptSpawn()` (the game picks a definition for the hacker's location and sets the mutex, `LockedOut` and `LockSave` itself) | power on, the location known and with normal spawns |
  | Hitman | private `HitManManager` fields `fireWindow` = 3 s, `fireTimeStamp` = now, `fireWindowActive` = true; the game's `stageHitmanPatrol` does the rest (respects location, lock pick, ambush) | power on; if the game had not armed the hitman yet (`hitmanActivated` false), a postfix on `HitManManager.DeSpawn` puts `fireWindowActive` back to false after **our** visit so the run does not gain a recurring hitman |
- **Reset after an escalation**: every active anomaly is cleared ("missed", a full-console static burst and "CAMERAS
  RESET"), danger goes to 0, the scheduler pauses until the threat ends + 60 s, a second escalation cannot fire within 8 min
  of the last one (danger may reach the limit again but then holds). Reported counts, the score and the lock are kept.
- The threat runs exactly as in single player: the hacker can survive it with correct play; the Operator's remote actions
  (lights, lock, knock) still help. A death is a normal game over (R28).

#### Rewards

- **Removal + lock** (switch 1): above. **Coins** (switch 2): `CurrencyManager.AddCurrency(amount)` on the host for each
  correct report while live and not LOCKED (the game rolls the coin text; it has no sound, so the host gets a toast
  "+10 DOS from the operator"); the PC panel's coin count shows it to the Operator. **Score** (switch 3): Core `AnomalyStats`
  counts spawned, found, missed (cleared by an escalation or still active at the end), false reports, report times
  (spawn to correct report, visible time only), escalations; points: +100 per found, + up to 50 for speed (linear to 0 at
  120 s), -40 per false report, -60 per missed, -150 per escalation, floor 0; a grade (S >= 90 % of the best possible, A, B,
  C, D).

#### Files

- Core (no Unity): `Core/Anomaly/AnomalyTypes.cs` (types, variants, clear causes, report outcomes, presets),
  `AnomalySettings.cs` (settings + codec + lobby key), `AnomalyScheduler.cs`, `ReportValidator.cs`, `DangerMeter.cs`,
  `EscalationPlanner.cs` (ladder, gates as inputs, cooldowns), `AnomalyStats.cs` (score), `AnomalyBoard.cs` (the guest's
  view-model: active list as told, lock countdown, report card state, meter), `Core/Config/AnomalyProps.cs` (the curated
  prop table: area, scene path + index, size, batched flag, allowed types, free spots, cameras; our own data like
  `CameraTable`), `Core/Protocol/AnomalyMessages.cs`, `MsgType` range **0xA0-0xAF** "Anomalies".
- Game: `Game/Modes/Operator/Anomalies/AnomalyHost.cs` (drives scheduler, validation, danger, rewards, sends),
  `Escalation.cs` (the threat entry points and gates), `AnomalyStage.cs` (guest: render-scoped apply/restore for the main
  camera and `FeedRig`), `PropResolver.cs` (scene paths to renderers, proxies, free spots, the runtime visibility check),
  `Silhouette.cs` (the baked figure), `CameraFaults.cs`; `Game/UI/OperatorConsole.Report.cs` (report card, meter, lock,
  reference view, score card), `LobbyWindow.cs` (variant, preset, three switches), `HostToasts.cs` (coins, cue, score card);
  `Game/Smoke/SmokeRunner.Props.cs` and `SmokeRunner.Anomaly.cs`; `tools/smoke.ps1` (`props`, `anomaly`);
  `tests/WTTG2MP.Core.Tests/AnomalyTests.cs`; `HookTargets.cs` (new members); docs.
- Messages (protocol 1.5, mod 0.9.0): host to guest `AnomalySpawn` 0xA0 (id, type, variant, area, prop key or camera
  name, seed, spawned-at), `AnomalyClear` 0xA1 (id, cause: cleared, confirmed, missed, void, reset), `AnomalySnapshot`
  0xA2 (settings, every active anomaly, lock end, danger, stage, stats; after every Ready), `AnomalyReportResult` 0xA3 (report
  id, outcome: correct, confirmed, wrong, locked, busy, disabled; anomaly id, lock seconds, coins paid), `DangerState` 0xA4
  (meter, stage, holding; on change, at most 4/s), `AnomalyScore` 0xA5 (the stats at the end); guest to host
  `AnomalyReport` 0xA8 (report id, camera name, area, type), `AnomalyAck` 0xA9 (id, rendered, reason). `Welcome` grows the
  settings block at its end. Every string capped, every count and enum checked on read.

#### Hooks (checked against the decompiled game for this plan; the hook audit gets every member)

- Host threats: `PowerBehaviour.ForcePowerOff` (public, no gates of its own) + private `fireWindowActive`;
  `HackerManager.triggerHack` (private) + `openForHacks`; `CultManager.attemptSpawn` (private; it checks IDLE and power,
  waits on an unknown location, sets the mutex, `LockedOut`, `LockSave`, then `InvokeSpawnEvent`) + `normalSpawnLookUp`;
  `HitManManager.fireWindow`, `fireTimeStamp`, `fireWindowActive`, `hitmanActivated` (private) and a postfix on
  `HitManManager.DeSpawn` (it calls `generateFireWindow` unconditionally); `StageManager.threatsActivated` (private, read
  only); `EnemyManager.State`, `PowerBehaviour.LockedOut`, `StateManager.BeingHacked`, `StateManager.PlayerState`,
  `StateManager.PlayerLocation`, `WifiManager.GetCurrentConnectedNetwork` (already read by R32).
- Host rewards: `CurrencyManager.AddCurrency(float)` (public static; throws before the coin text exists, so live only).
- Host run end (score): the existing `UIManager.TriggerGameOver/TriggerHardGameOver/TriggerLoadEnding` prefix (R28).
- Guest: Unity's `Camera.onPreCull` / `Camera.onPostRender` for the main camera (filtered to it), the `FeedRig.RenderInto`
  hook points (after `ShowNear`, before `Restore`), `Renderer.isPartOfStaticBatch`, `SkinnedMeshRenderer.BakeMesh` on a
  model from `ActorRegistry`, the M2 mirror's door states (Door anomalies end when a real door opens).
- No new Harmony patch on the guest. One new host patch (the `DeSpawn` postfix), guarded like every host patch
  (`IsHosting && !MirrorWorld`) and active only when our escalation started that visit.

#### Steps

1. **Prop survey** (one instance, smoke `props`): for every renderer of the `apartment` scene outside `EnemyPool`: path,
   active/enabled, bounds, location volume, `DistanceLOD` group, mesh name ("Combined Mesh"), `isPartOfStaticBatch`,
   material names and shaders (and how many renderers share each), layer, collider/animator/parent `NonStatic`; for
   every default camera an ID-colour render that gives each prop's visible pixel count; every door's leaf renderer and
   every lamp's fixture renderer; free floor and table spots per area (downward rays on a grid). Output
   `BepInEx/wttg2mp/prop-survey.txt` and highlight renders; the builder curates `AnomalyProps.cs` (8-15 props per area seen
   by a camera, plus doors and lamps) and records the counts in `docs/building-survey.md`. Spike in the same step: a
   render-scoped hide on the main camera (`onPreCull`/`onPostRender`) with the deferred renderer and PPv2, measured.
2. Core: types, settings, scheduler, validator, danger, escalation planner, stats, board, messages; unit tests.
3. Guest: `AnomalyStage`, `PropResolver`, proxies, `Silhouette`, `CameraFaults`, acks, the runtime visibility check.
4. Host: `AnomalyHost`, `Escalation`, coins, the `DeSpawn` postfix, the handshake and lobby data, the snapshot.
5. UI: lobby switches, report card, meter, lock ring, reference view, score cards, host toasts.
6. Smoke `anomaly`, regressions, docs (decisions, playtests, README, friend readme), version 0.9.0 / protocol 1.5.

#### Tests

- **Unit** (`AnomalyTests.cs`): settings codec and the `Welcome` block (an old 1.4 Welcome still reads), the handshake
  refusal of a 1.4 guest for the variant and acceptance for Classic, lobby metadata; scheduler (grace, the interval curve
  per preset, spacing, one per object, caps per area/type, 10-minute repeat block, no spawn while a threat runs or
  60 s after, no spawn on no-signal areas, Changed only where lit, Figure never near a threat or the hacker, stop at 4 AM
  and on LOCKED, void on a failed or missing ack, same seed = same night); report validation (area match, camera match
  for faults, figure by area, wrong type, nothing there, during the lock with the remaining time and no extension, one
  report in flight, a report for an anomaly already cleared, switch 1 off: confirmed, no lock, false-alarm weight);
  danger (weights grow 1 to 2 over 120 s of visible time, hidden and reported weigh 0, the pause during threats, stages
  with hysteresis, the limit); escalation (ladder per preset, gates, lethal only after threats activated, retry and hold,
  8-minute cooldown, reset clears everything and keeps the stats and lock); rewards (coins only with switch 2 and only for
  correct reports, the amount, none when not live or LOCKED; score points, speed bonus, grade, floor 0); codec round trips
  and limits for every new message over both transports (`Over_the_tcp_session_stack`, `Over_steam_p2p`).
- **Smoke `props`** (one instance): the survey above; checks: at least 6 areas with >= 8 usable props, every listed prop
  resolves, every listed camera sees its props (>= 0.4 % of a 256x144 frame, Calm >= 1 %).
- **Smoke `anomaly`** (two instances, TCP loopback, mode Operator, variant on, host with `-mp-nosave`, the host's
  scheduler replaced by forced spawns): for **every type** (and each variant of Camera fault and Strange) on a real default
  camera: the guest selects that camera, captures **before** and **after**
  (`BepInEx/wttg2mp/smoke-anomaly-<type>-before.png`, `-after.png`, the big view and the thumbnail), and checks a pixel
  difference inside the prop's screen rectangle; the host captures the same anchor in **its** world
  (`smoke-anomaly-<type>-host.png`) and it matches the guest's before picture (no anomaly in the hacker's world); the host's
  world state (doors, lights, power, actors, coins) is unchanged by a spawn; the guest's touched renderers, lights and
  doors are back to their exact state after each render (read in `Update`), the guest mirror reports 0 corrections, and
  the proxies are inactive outside renders. Then: **a correct report** (cleared, ack, after picture equals before);
  **a wrong report** (refused as wrong, `smoke-anomaly-locked.png`), a report during the lock refused with the remaining
  time, the lock ends after **30 s** and a report goes through; **coins on** (host coins +amount) and **coins off** (no
  change); switch 1 off (confirmed, still on the feed, no lock); the meter's stages with forced ages
  (`smoke-anomaly-warning.png`); **the limit** after `ManuallyActivateThreats` on the host: a threat starts on the host
  within 10 s (mutex CULT or HITMAN, the M4 banner on the guest), the anomalies are cleared, danger 0, the cooldown blocks
  a second escalation; the threat is ended with the `threats` smoke's helpers; a blackout escalation before threats are
  active; the report card's click path (EventSystem raycast + click) and its key path; a resume mid-anomaly (the snapshot
  restores the anomalies, the lock and the meter); the score at a forced run end (`smoke-anomaly-score.png` on both
  sides, numbers as expected); 0 exceptions, save untouched. Screenshots listed in `docs/playtests.md`.
- **Regressions**: `load`, `operator`, `building`, `ui`, `threats`, `mirror`, `steam`; the variant off must leave the
  `operator` and `ui` smokes byte-for-byte in their checks.
- **Human checklist** (owner + friend, `docs/playtests.md`): set the variant, preset Normal, all three switches in the lobby;
  the friend joins by Steam invite and sees the settings; play 30 minutes: the friend reports at least one of each type
  they find; one wrong report and the 30 s lock; coins arrive on the hacker's PC; the hacker never sees an anomaly (the
  owner looks at the same spots); let the danger reach the limit once and survive (or not) the threat; read the score
  card on both screens; say whether any anomaly felt unfair (too small, too dark, ambiguous type) and whether the pace left
  time for guarding; repeat 10 minutes on Hard.

#### Done when

`dotnet build`/`dotnet test` green; smokes `props`, `anomaly` and the regressions green with the screenshots looked at;
every type renders on at least two areas and is undone exactly; no anomaly is visible in the host's world in any smoke;
the three switches and the preset reach the guest through the handshake and behave as specified; the limit fires a real
threat only through the gates; the score card shows correct numbers; the console stays readable at 720p and 1080p with
the report card open; the human checklist passes once.

#### Out of scope

Anomalies in modes A-D; audio anomalies; anomalies the hacker can see or interact with; a click-on-object report (the
report is camera/room + type, owner); online leaderboards.

#### Risks

- **Props** (medium): many renderers are static-batched ("Combined Mesh" in the scene) and `DistanceLOD` rewrites
  `renderer.enabled`. Mitigation: render-scoped hiding after `ShowNear`, proxies only of non-batched meshes, the prop
  survey first, unresolved props voided by the ack.
- **Render-scoped hooks with the deferred renderer and PPv2** (medium): the main camera's `onPreCull` must run before
  culling. Mitigation: the step 1 spike; fallback: apply in `OperatorGuest.LateUpdate` and restore at
  `WaitForEndOfFrame` (still never seen by `Update` readers).
- **Fairness** (medium): anomalies too small, too dark (IR, night areas), or of an ambiguous type (Moved vs Strange, Door
  vs Missing). Mitigation: size minimums per preset, measured visibility per camera, lit-only colour types, clear type
  definitions in the card's tooltips, a reference view; the human run decides the numbers.
- **Escalation side effects** (medium): a forced hitman would recur for the run (handled by the `DeSpawn` postfix); a
  blackout may start the cult's dark-spawn roll (the game's own rule, as with the operator's breaker, review M3 I-2);
  the cult can kill (the hacker survives by not looking/hiding as in single player). Mitigation: gates, cooldown, ladder
  per preset, never police/doll maker/breather.
- **Load on the Operator** (low-medium): guarding plus spotting. Mitigation: presets, no spawns during threats, the meter.
- **Cost** (low): a few renderer flips and proxies per render; the smoke records the FPS with 6 active anomalies.
- **Effort**: step 1 0.5, step 2 0.75, step 3 1, step 4 0.5, step 5 0.5, step 6 0.75: about 4 nights.

### M5 - Mode A "Hacker + Guard": free guest avatar (2.5 agent nights)

**Pulled forward (12 Oct 2026, 0.10.0): the avatar part is built** (decisions R84-R88): `Game/Avatar/PlayerModel` shows the
other player as the game's Adam model, recoloured per player (the guard's look: navy jacket, light blue shirt, short dark
brown hair), animated from `AvatarState` alone (idle, walk, run, duck, lean, sit, type, brace, head look), with the CCTV
face blur on every security camera picture (`FaceBlurRenderer`, any mode). Mode A uses it as it is: the host sees the
guard with `LookId.Guard` (`PlayerLooks.ForPlayer(false)`), the guard sees the hacker with the hacker's look and his name
tag (tags are hidden only on camera pictures); a camera view of mode A calls `FaceBlurRenderer.Apply` and
`BeginCctv/EndCctv` around its render. Left for M5: the guard's own interactions, requests and the feed below.

**Built (12 Oct 2026, 0.11.0, protocol 1.7; decisions R90-R96).** Mode A is the lobby's third mode ("Guard (A)", config
`General/Mode = Guard`, `-mp-mode=guard`). Differences from the list below, each for the real game: the guard's clicks are
intercepted on the game's own handlers listed below and sent as requests (`Patches/GuestInteractions.cs`); the guard world
(delivered boxes, motion sensors, the doll maker's marker) is read from the host's world every frame and sent as one state
(`GuardWorld`, 0x2B) instead of postfixes on `ShipProduct`/`PlaceMe` (R92, as R12 did for doors); the hacker feed reuses the
operator console's PC and operator states (R93), so there is no `Patches/Pc/Feed.cs`; the auto-close hook is a postfix on
`DoorTrigger.updatePlayerDistance` (R91); `ProductsManager.ActivateShadowMarketProduct` runs through the game's own pick-up
(`ShippedProductObject.pickUpPackage`) on the host. Files: `Game/Modes/Guard/{GuardHost,GuardGuest,GuardObjects}.cs`,
`Game/Patches/GuestInteractions.cs`, `Game/UI/HackerFeed.cs`, `Core/State/{GuardWorld,HackerFeed}.cs`,
`Core/Protocol/GuardMessages.cs`, `Core/Rules/RequestValidator.cs` (extended), smoke `guard`, tests `GuardTests.cs`.

- **Goal**: the friend walks the apartment, hallway and alley as the guard in the mirror world; all shared actions
  are requests; the guard sees a live feed of the hacker's activity; the browser is not synced.
- **Files**: `Game/Modes/Guard/*`, `Game/Patches/GuestInteractions.cs`, `Game/Patches/Pc/Feed.cs`,
  `Game/UI/HackerFeed.cs`, `Core/Rules/RequestValidator.cs` (extended).
- **Hooks**:
  - Guest interactions intercepted with prefix-false + request: `DoorTrigger.leftClickAction/rightClickAction`
    (private), `LightTrigger.triggerLights`, `PowerBehaviour.SwitchPowerOn`, `PowerComputerTrigger` (blocked:
    PC is the hacker's), `switchToComputerController` (blocked), `ShippedProductObject` pickup (request; host runs
    `ProductsManager.ActivateShadowMarketProduct`), motion sensor placement (`MotionSensorObject.PlaceMe` request
    with pos/rot), `DollMakerMarkerTrigger` placement (request -> host `DollMakerManager.MarkerWasPlaced`).
  - Host-side for the guard's presence: prefix on the `DoorTrigger` auto-close check so a door does not close
    while the guard's ghost is within the close distance; the guard's ghost on the host gets a trigger collider
    only if needed by M6 rules.
  - Delivered boxes: host postfix `ProductsManager.ShipProduct`; guest replays the drone delivery visually.
  - Hacker feed (host postfixes): `AnnBehaviour.GotoURL` (URL text only), `TheCloud.KeyDiscoveredEvent`,
    `CurrencyManager.CurrencyWasAdded/Removed`, `CurrencyManager.PurchaseItem` (both overloads),
    `HackerManager.presentHackAni` / `PlayerWon` / `PlayerLost`, `WifiManager.OnlineWithNetwork/WentOffline`,
    `VirusManager.AddVirus/ClearVirus`, `PoliceManager.triggerWarning` (only if the scanner is owned).
- **Tests**: unit: request validation for guard actions (door locked -> "locked" result, breaker only when power is
  off, box pickup only once). Smoke `guard` (two instances): guest opens the main door by request, host and guest
  both show it open; guest flips the breaker during a forced blackout; guest picks up a delivered box and the host
  inventory has it; feed shows a URL visit and a coin change. Human: one run where the friend guards and fetches.
- **Done when**: the guard can do every shared interaction through requests with < 1 RTT + animation latency;
  the feed is readable; no desync after 30 minutes.
- **Out of scope**: the guard being hunted or killed (M6); guard using the PC.
- **Risk**: medium: doors pushing the guard (`MoveOutOfTheWay` uses the local player only) and hot zones that react
  to any collider (the guest has no collider on the host's ghost by default).
- **Effort**: 2.5 nights.

### M6 - Mode A co-op threat rules (3 agent nights)

**Built (12 Oct 2026, 0.12.0, protocol 1.8; decisions "M6 defaults (owner may change)" and R97-R102).** The table below is
Core `CoopRules` (unit-tested over every situation x place x stance), every number in `CoopSettings` / `[Coop]`. Differences
for the real game: the hitman's search catches a guard with the hitman's hallway-door jump where the guard stands (the game
has no jump for someone standing in the room); only the peephole delays the lock pick (the game has no brace at the main
door); doors the hitman armed for the hacker are held shut for the guard (a guard's click would spring the hacker's jump);
the breather's roll for the guard is the host's own roll; the host's end of the run plays on the guard's screen. Files:
`Core/Rules/{CoopRules,GuardLife}.cs`, `Core/Protocol/CoopMessages.cs`, `Game/Modes/Guard/{CoopHost,CoopGuest}.cs`,
`Game/Smoke/SmokeRunner.Coop.cs`, tests `CoopTests.cs`; smoke `coop-death`.

- **Goal**: threats can involve both players with clear rules; the guest can die and come back.
- **Rules v1** (configurable, owner to confirm in decisions.md):

| Threat | Target / rule |
|---|---|
| Hitman (Lucas) | Comes for the hacker as in single player. If he patrols the apartment and the guard is in `MAIN_ROON`/`BATH_ROOM` and not `HIDING`, or the guard peeks/flashlights like the hacker would, the guard is killed (victim-local jump on the guest). Hallway ambush jumps also arm for the guard's location when the guard is outside. A guard on the peephole or bracing the main door while he lock-picks extends the lock-pick timer (`LockPickingTime`) once per visit. |
| Cult (the Noir) | Normal and dark spawns pick a target player (default 50/50, guard weighted up when the guard is alone in a room); the spawn runs victim-local on the target's machine using the target's `PLAYER_LOCATION`; the target's local `CultSeePlayer`/`CultPlayerDistance` decide the kill; the result goes to the host. Lights-out desk jump stays on the hacker. |
| Police | Trace targets the hacker's wifi. A committed raid ends the run for both (the guard is arrested too if inside the apartment; outside, the guard survives and the run still ends because the hacker is arrested). |
| Breather | Rolls for whoever enters the dead drop (the guard usually fetches packages); runs victim-local; bracing is local. |
| Doll Maker | Door visit and kills target the hacker; the guard can carry and place the marker (placement request). |
| Blackouts | Shared; either player can flip the breaker. |
| Time's up / ending | Both. The ending scene plays for both from the host's choice. |

  - **Guest death** = "guard down": the guest's jump plays locally, its `TriggerGameOver` is intercepted (no scene 1
    load, no save wipe), the guest switches to the Operator console for 60 s (M3 reused), then reloads the game
    scene and respawns in the lobby through the normal join/snapshot path. Host-configurable alternative: guard
    death ends the run.
  - **Host death** ends the run for both.
- **Hooks**: host-side target selection: prefix `CultSpawnDefinition.InvokeSpawnEvent` (choose target; if guest,
  skip locally and send `VictimStart`); hitman patrol checks extended by a postfix on
  `HitmanPatrolBehaviour.mainRoomStageHunt` that starts a host-side watcher on the guard's reported state; guest
  victim execution calls the manager methods with `Replay.Active` (`CultManager.StageSpawn` path,
  `HitmanRoamJumper/HitmanHideJumper` jumps, `BreatherManager` sequence). Guest `UIManager.TriggerGameOver` /
  `TriggerHardGameOver` prefix -> `VictimOutcome(died)`. `BreatherManager.PlayerSpawnedToDeadDrop` forwarded to the
  host for the roll, `PlayerLeftDeadDrop` reported back.
- **Tests**: unit: `CoopRules` table (every threat x guard location x guard state -> outcome), guard-down timer and
  respawn state machine. Smoke `coop-death` (two instances): force a cult spawn targeting the guest, guest walks
  into it by script, guest reports death, enters operator view, respawns in the lobby; host unaffected. Human: two
  runs focused on hitman visits with the guard present.
- **Done when**: every row of the table is exercised once in smoke or human tests; a guard death never ends the
  host's run (unless the option says so) and never wipes any save.
- **Out of scope**: balancing numbers beyond defaults.
- **Risk**: high: victim-local jumps depend on singletons like `roamController.Ins` and scene-wired events; recovery
  after a local jump relies on the scene reload (accepted cost: ~20 s respawn).
- **Effort**: 3 nights.

### M7 - Mode B "Director" (2.5 agent nights)

Planned 23 Oct 2026 from the code of 0.12.1. The owner's feel choices are asked in `docs/questions-m7.md`; until they are
answered the **recommended option** of each question is the default below (marked "Q1".."Q6"), and every number is a host
setting. Open question 7 of the decisions ("may the director kill directly") is Q5 there.

- **Goal**: the friend is the antagonist. A director console (the operator console of mode E, unchanged where it can be)
  shows the cameras, the building map and the hacker's PC, plus a **threat deck**: the friend spends budget points that
  regenerate over time to send the game's own threats at the hacker, now or as a trap that springs when the hacker does
  something. The host validates everything and runs each threat through the entry points the cheats already use. The
  hacker can always survive with correct play; the run ends with a summary and a winner.
- **What exists and is reused** (nothing of it is rewritten):
  - The threat entry points of the cheats (decisions R72, `Game/Cheats/CheatActions.Run`): hitman via
    `Escalation.SendHitmanNow`, cult (`attemptSpawn`), police trace at 60 s, police scanner warning, blackout (with the random
    blackout disarmed), doll maker, armed breather roll, hacker attack, virus. Smoke `cheats` passed with all of them
    (docs/playtests.md, 215 checks), including the clean-up of a hitman or cult the game had not armed (`Escalation`'s
    `DeSpawn` postfixes) and the 3 s margin of held timers.
  - "No threats" (R73, `CheatActions.HoldTimers` + `CheatPatches`): stands the game's own threat timers still and fails the
    event-driven rolls. Mode B's "director only" source (Q2) is exactly this hold under its own flag.
  - The threat gates read on the host (`Escalation.ReadGates` -> Core `ThreatGates`) and the cheat context
    (`CheatValidator`'s gate order and refusal texts).
  - The anomaly run's pausable clock (`Core/Anomaly/RunClock`, R66: the host's pause stops it) for regeneration, cooldowns
    and respites.
  - The operator console (uGUI, `OperatorGuest` + `OperatorConsole.*`, `ConsoleLayout`): cameras with IR and "no signal" in
    a blackout, the 25-camera building map with the hacker and live threat markers, the PC panel (open site, timed sites, the
    wifi trace countdown, keys, coins), the threat banner and glitch, the event log, the CCTV face blur and hidden name tags
    on every camera picture (R86, R103). Its read-only "guard down" role (R98) shows how a second console role is added.
  - The operator's knock (`OperatorHost.Knock`) and ping toast (`HostToasts.ShowPing`), the anomaly score card's path for
    the run-end card (R58: the game-over prefix leaves 6 s), the request tracker pattern (`CheatTracker`).

#### Roles and session

- Mode `Director` (`ModeId.Director` = 3 already exists) becomes the lobby's fourth mode "Director (B)", config
  `General/Mode = Director`, command line `-mp-mode=director`. The host is the hacker and plays a normal run; the guest is the
  director in a mirror world (M2 kill-switch, M4 actor mirror), with no avatar, locked like the operator (R20).
- **Protocol 1.9**, `RequiredGuestMinor(Director) = 9` (the handshake and `LobbyMetadata.Check` refuse an older guest with a
  readable reason); mod version **0.13.0**. The director settings travel at the end of `Welcome` **after the cheat switch**
  (R78: new settings only at the end), in the Steam lobby data (key `director`, so an invite shows the budget preset) and in
  every `DirectorState` snapshot (after every Ready).
- In mode B the anomaly variant is off and the host's cheat switch is greyed out (the hacker's "no threats" would void the
  director, the director's cheats would bypass the budget). Mode E, A and the cheats are unchanged.
- Settings (`[Director]` in the host's `wttg2mp.cfg`, locked while the host's game is live, shown read-only to the guest):
  `Budget` preset (Q1), `Source` (Q2), `LucasFrom` (Q3), `HackerCue` (Q4), `Deadly` (Q5), `Winner` (Q6), and the numbers
  below (`StartPoints`, `RegenSeconds`, `Cap`, `RespiteLethal`, `RespiteAny`, `OpeningGrace`, `TrapExpiry`). Card costs and
  cooldowns are the Core deck table (our data, like `CheatTable`), not config, in v1.

#### The director's screen

The operator console in a third role, `ConsoleRole.Director` (beside Operator and GuardDown), so every camera, map and PC
feature stays as it is:

- **Top bar**: the anomaly meter's place (`ConsoleLayout.Meter`) shows the **BUDGET**: ten pips, a fill for the next point
  and "+1 in 0:12"; the top REPORT button's place (`TopReport`) shows a **RESPITE 0:42** badge while a respite runs (else
  "READY"), and "HELD" when the host's game is paused.
- **Left panel**: tabs MAP / PC as in mode E (no CHEATS tab). The map shows the hacker and the threats live; an armed trap
  draws a small trap icon next to the hacker marker with its trigger text.
- **Right panel**: the hacker's status (location, state, flashlight, online, being hacked) stays on top; the remote actions
  (they help the hacker) are replaced by the **DECK**; the motion sensors and the event log stay below.
- **The deck**: one row per card: icon (new Core `Icons`: knock, message, scanner, virus, blackout, hack, police, breather,
  cult, hitman, doll maker, wake), name, cost pips, a cooldown ring, and a status line that says exactly why the card cannot be
  played now ("READY", "needs 5 points (3.4)", "cooling 1:10", "respite 0:42", "the hacker is offline", "the night's threats
  have not begun", "a threat is running", "once per run: used"). The status comes from the host (it has the gates), so the
  guest never guesses. A click selects a card; below the list the **aim** row offers the card's triggers (radio buttons, "Now"
  preselected) and a **SEND** button; lethal cards need a second click within 3 s ("CONFIRM - SEND LUCAS"). The armed traps
  are listed under it with their time left and a CANCEL button. Keys: Q W E R T Y U I O P select cards 1-10 (only in mode B;
  1-9 stay the cameras, M the map), Enter sends, Backspace cancels the newest trap; the click path goes through the
  EventSystem like the rest (R46).
- **Feedback**: the card shows "SENT" / "ARMED" / the refusal in red; each event goes to the console's event log; the M3/M4
  banner and glitch show the threat itself as in mode E.
- **Run end**: a full-view **summary card** on the console (below).

#### Budget and timing

| Rule | Default (Q1 "Normal") |
|---|---|
| Start | 3 points when the host's game goes live |
| Regeneration | +1 point per 30 s of run time, cap **10**; run time is the `RunClock` (stops while the host is paused), and regeneration also stops while a threat holds the enemy mutex (a long visit does not fund the next one) and while the director is disconnected |
| Presets (Q1) | Slow: 1 per 45 s, cap 8 / Normal: 1 per 30 s, cap 10 / Fast: 1 per 20 s, cap 12 |
| Paid | when a card is sent or a trap is armed |
| Refund | full when the game refuses it (`Failed`, e.g. no cult spawn where the hacker is) or the director cancels a trap; half (rounded down) when a trap expires |
| Card cooldown | per card, starts when the card fires (table below) |
| Opening grace | the first 2 min of a run: only scares |
| Respite | after a lethal threat ends (mutex back to IDLE) no lethal card fires for **90 s**; after any threat, blackout or hack ends no threat card fires for **20 s** (scares are always allowed) |
| Traps | at most two armed, at most one of them lethal; a trap expires after 4 min (the breather's: at the next real dead drop roll) |

#### The threat deck (which threats and how they are aimed)

Every threat is aimed by the game itself at the hacker's position (the cult spawns in the hacker's room from
`normalSpawnLookUp[PlayerLocation]`, Lucas comes to the main door or waits in the hallway by the hacker's location, the
breather only at the dead drop, the trace and the hack only online), so the director aims by **timing**: "Now", or a trap
with a trigger. A trap fires on the first frame its trigger has held for 1 s (location volumes flicker at their borders) and
all its gates pass; if the trigger holds but a gate fails, it waits (until it expires).

| Card | Cost | Cooldown | Kind | Triggers | How (host, existing code) | Gates (ours, then the game's) |
|---|---|---|---|---|---|---|
| Knock | 1 | 20 s | scare | Now | `OperatorHost.Knock` (three bangs on the main door, both worlds) | live |
| Message | 0 | 30 s | scare | Now | `HostToasts.ShowPing("Director", text)`, text <= 80 characters | live |
| False police alert | 1 | 60 s | scare | Now | cheat `PoliceWarning` (the scanner's warning; the trace is unchanged) | the hacker owns the scanner |
| Virus | 2 | 5 min | nuisance | Now, at the PC | cheat `Virus` (VWIPE removes it) | - |
| Blackout | 3 | 2 min | nuisance | Now, at the PC, outside the apartment | cheat `Blackout` | cheat gates (mutex idle, no lock-out, power on, not hacked, threats begun) |
| Hacker attack | 3 | 3 min | nuisance | Now, online at the PC | cheat `HackAttack` (the VPN still rolls) | `ThreatGates` Hack (open for hacks, at the PC, online), mutex idle, not hacked, the trace not under 90 s |
| Police trace | 4 | 5 min | lethal (a roll) | Now, online | cheat `PoliceTrace` (60 s left; at 0 the game rolls the network's chance; going offline saves the hacker) | threats begun, online with a running trace above 60 s, not being hacked |
| Breather | 3 | 4 min | lethal | next dead drop visit (by nature) | cheat `Breather` (the next real roll is won) | threats begun, the first delivery picked up |
| Cult (Noir) | 5 | 3 min | lethal | Now, at the PC, away from the PC, in the bathroom, in the main room | cheat `Cult` (the game picks a spawn of the hacker's room; in a blackout the host plays a normal spawn itself, R117) | a normal spawn for the hacker's location (the power may be off); the cheat itself still needs the power on |
| Lucas (hitman) | 6 | 5 min | lethal | Now, at the PC, outside the apartment, in the bathroom | cheat `Hitman` (`stageHitmanPatrol`; disarmed again after the visit if the game had not armed him) | cheat gates + `LucasFrom` (Q3) |
| Doll maker | 8 | once per run | lethal (slow: his marker quest) | Now | cheat `DollMaker` (his release and the visit; then the game's quest) | his cheat gates (R78: before his quest began) |
| Wake the building | 4 | once per run | - | Now | `StageManager.ManuallyActivateThreats` (the game's own threat activation, as a key would do) | not yet activated, after the opening grace |

Only with Q5 "yes": a **Raid** card (10 points, once per run, only after 3 AM game time, threats begun, the hacker online):
the private `PoliceManager.processAttack` (the game's raid; it cannot be survived and ends the run, R74), with the named cue at
fire time whatever Q4 says. With Q5 "no" (recommended) the card does not exist.

Dropped from the old list, with the reason: "police heat" became the trace card (the only survivable police action, R74);
flickering the apartment's lights (the hacker's switches; a light off in the hacker's room can arm the cult's lights-off
jump); footsteps in the hall (no clean game sound); the door-knob rattle (Lucas' real tell, R57). Cult spot picking (which of
the room's spawns) is out of v1: the game's random pick stays.

#### Who sends threats (Q2)

- **Director only** (recommended): the R73 hold runs for the whole run under a `ThreatHold.Director` flag (shared with "no
  threats" in `CheatActions.HoldTimers` / `CheatPatches`, so nothing new is patched): the hitman, the cult's normal spawn, the
  police trace, the random blackout, the hacker attack and the doll maker's release delay stand still, and the cult's dark
  spawn on a power cut, its lights-off check and the breather's natural roll fail. Every danger of the night is then a card the
  director paid for (a director blackout is not lethal by itself). The game's own threat activation still happens (at 450 s or
  the first key) and only opens the lethal cards. **If the director's slot is lost for good** (the 120 s resume window ends),
  the hold lifts and the game's own threats resume for the rest of the run (toast and log on the host).
- **Game and director**: no hold; the director adds to the game's own schedule (harder; a director blackout can start the
  cult's dark-spawn roll, as a random blackout does in single player).

#### Fairness rules (the hacker can always survive with correct play)

1. **Only the game's own survivable sequences** (R56, R74): never a police raid, the cult's dark spawn or light jump as a card,
   a kill, a forced key discovery or a time skip. With Q5 "no" (recommended) there is no direct kill at all.
2. **One threat at a time**: every threat card needs the enemy mutex IDLE and the hacker not being hacked (the game's own
   gates also hold: `stageHitmanPatrol`, `attemptSpawn`).
3. **Respite** after every threat (90 s lethal, 20 s any) and the **opening grace** (2 min) are host rules the director cannot
   skip; a trap waits through them.
4. **Lethal cards only after the night's threats begun** (the game's flag, or the director pays for "Wake the building"), and
   Lucas per Q3.
5. **No trapped combinations**: no police trace while the hacker is being hacked and no hacker attack while the trace has less
   than 90 s left (the hack holds the hacker at the PC; step 0 checks in the decompile whether the hacker can disconnect during
   a hack and tightens or drops this rule).
6. **Budget is the cap**: costs, cooldowns and the regeneration limit how often; the cap stops banking a whole night.
7. **The hacker's pause stops everything** (run clock), and nothing fires while the host's game is paused.
8. **The warning** (Q4) gives the hacker a cue for lethal cards.
9. **Refusals cost nothing** (full refund); the director never holds a card that only helps (no breaker, no lock).
10. Every rule is a Core function with a unit test; the smoke hits each one in the real game.

#### What the hacker sees

- The normal game: every threat runs exactly as in single player, with the game's own tells (the knock, Lucas at the door,
  the scanner, the hack screen).
- **The cue** (Q4, recommended "vague"): 3 s before a lethal card fires, a small grey host toast "You feel watched..." (no
  sound, no world change, R57); "none" shows nothing; "named" shows "The director sent Lucas" at fire time. Scares and
  nuisances never get a cue (they are their own tell).
- The Message card as the ping toast ("Director: ...").
- In F8: mode B, the director's name and the settings read-only; the hold as a line ("the game's own threats are held: the
  director sends them"). Not the director's budget or traps.
- The summary card at the run end.

#### Logs

- Host mod log (and the guest's): one line per play, refusal (with the reason), trap armed/fired/expired/cancelled, threat end
  and outcome, with the game clock and the run time ("22:41 run 14:05 Director: Lucas armed (outside the apartment), 6 points,
  4.2 left"). Core `DirectorText` builds the lines on both sides from the events, like `CheatText`.
- The console's event log gets the same lines; the host shows no toast for them (that would leak the deck) except the cue.
- Smoke JSON: every check and the director stats.

#### End-of-run summary

Core `DirectorStats`, sent from the existing game-over/ending prefix (R58) as `DirectorSummary` and shown as a card on both
screens (the console's full-view card, the host's card like the anomaly score card; the lobby keeps the last one):

- **Result** (Q6, recommended): the hacker wins by reaching the ending; the director wins on the hacker's death or "TIMES
  UP!" at 4 AM; the cause in words ("Killed by Lucas at 2:14 AM after the director's trap 'outside the apartment'").
- Run time and game time reached, keys found, coins.
- Points earned, spent, refunded; cards played per kind; traps armed / fired / expired; refusals.
- Lethal threats sent and survived, the closest call (the shortest time between a lethal threat starting and the hacker
  being safe again, where the game tells us), time spent with a threat running.
- The last 12 events as a timeline.

#### Messages (protocol 1.9, MsgType range 0x80-0x8F "Director": host -> guest 0x80-0x87, guest -> host 0x88-0x8F)

- `DirectorState` 0x80: settings, budget (points, fraction to the next, regen held), respite left, per card (cooldown left,
  uses left, status reason + detail), armed traps (id, card, trigger, time left), stats so far. On change, at most 4/s, and
  after every Ready (the snapshot: a resume restores budget, cooldowns and traps).
- `DirectorResult` 0x81: request id, card, outcome (sent, armed, refused + reason + detail), points paid/refunded.
- `DirectorEvent` 0x82: card, phase (armed, fired, refused, expired, cancelled, ended, survived, died), trigger, game clock,
  detail.
- `DirectorSummary` 0x83: the stats and the result at the run end.
- `DirectorPlay` 0x88: request id, card, trigger, text (Message only, capped). `DirectorCancel` 0x89: trap id.
- Every string capped, every count and enum checked on read (`IOException`, never `InvalidDataException`). Plan 1.3 named
  `DirectorAction` a `Request` kind; it gets its own messages like the cheats, because it carries a card, a trigger and a
  cost answer.

#### Files

- Core (no Unity): `Core/Director/DirectorTypes.cs` (cards, triggers, reasons, phases, settings + codec + lobby key + presets),
  `DirectorDeck.cs` (the card table: cost, cooldown, kind, triggers, gates, the cheat it runs), `DirectorRules.cs` (budget,
  validator, respite, grace, traps, refunds; inputs: `ThreatGates` extended with the trace's seconds left, the scanner, the
  first delivery, the hacker's location and state), `DirectorStats.cs` (summary, result, timeline), `DirectorBoard.cs` (the
  guest's view-model: rows, status texts, budget display, the confirm step), `DirectorText` (log lines);
  `Core/Protocol/DirectorMessages.cs`; `MsgType` 0x80-0x89; `ProtocolInfo` 1.9; `Welcome` tail; `LobbyMetadata`.
- Game: `Game/Modes/Director/DirectorHost.cs` (reads the gates, ticks the rules on the run clock, runs cards through
  `CheatActions.Run` / `OperatorHost.Knock` / `HostToasts`, the hold flag, the cue, the summary, the snapshot after Ready),
  `DirectorGuest.cs` (tracker, board, sends plays); `Game/Modes/Operator/OperatorGuest.cs` (engage for a director guest,
  `ConsoleRole`); `Game/UI/OperatorConsole.Deck.cs` (deck, aim row, traps, budget, respite badge, summary card) and small
  changes in `OperatorConsole.Right.cs` (actions hidden in the director role); `LobbyWindow.cs` (mode B and its settings);
  `HostToasts.cs` (cue, summary card); `Game/Cheats/CheatActions.cs` + `CheatPatches.cs` (the hold under a second flag);
  `Game/Smoke/SmokeRunner.Director.cs`; `tools/smoke.ps1` (`director`, `-Mode director`); `HookTargets.cs` (the
  `ManuallyActivateThreats` entry; everything else is already audited); tests `tests/WTTG2MP.Core.Tests/DirectorTests.cs`;
  docs (decisions R106+, playtests, README, friend readme).

#### Hooks

No new Harmony patch. Host: the cheats' entry points (R72) and their audited fields, `Escalation`'s two `DeSpawn` postfixes, the
R73 hold, `OperatorHost.Knock`, `StageManager.ManuallyActivateThreats` (public), `StateManager.PlayerLocation` /
`PlayerState`, the wifi state already read by R32, the existing game-over/ending prefix for the summary. Guest: the console as
in mode E.

#### Steps

0. **Decompile checks** (read only, no game): can the hacker go offline during a hack (fairness rule 5); the order of the
   breather's armed (winning) seed and the hold's losing seed in `CheatPatches` (the armed one must win in mode B);
   `ManuallyActivateThreats` called once threats are active (harmless?); the doll maker's release and marker timers under the
   hold (his marker timer must run once he came). Findings go into decisions.
1. **Core**: types, deck, rules, stats, board, text, settings, messages, protocol 1.9; unit tests.
2. **Host**: `DirectorHost`, the hold flag, triggers, the cue, the summary, the lobby settings, `Welcome`, the Steam key, the
   snapshot.
3. **Guest**: the director role of the console, the deck, aim row, traps, budget, respite badge, summary card; the lobby's mode B.
4. **Smoke `director`**, regressions, docs, version 0.13.0 / protocol 1.9.

#### Tests

- **Unit** (`DirectorTests.cs`): budget (start, regeneration per preset on the run clock, the cap, held while paused, during a
  threat and while the director is gone), costs and refunds (refused by the game = full, cancel = full, expiry = half rounded
  down), cooldowns per card from the fire time, once-per-run cards, the opening grace (scares only), respites (90 s lethal, 20 s
  any, measured from the mutex going IDLE), lethal only after threats begun or "Wake the building", `LucasFrom` (each option),
  combination rules (trace while hacked, hack under 90 s of trace), every card's gates with the right reason and detail, traps
  (fires on a trigger held 1 s, waits through a failing gate and a respite, expires at 4 min, at most two and one lethal, the
  breather's trap until the next real roll), the hold lifted when the director's slot is lost, the cue's timing per option,
  stats and the result per option (ending, death, time's up), the timeline cap; settings codec, the `Welcome` tail (a 1.8
  `Welcome` still reads, a 1.8 guest is refused for mode B, mode E and A unchanged), lobby metadata; codec round trips and
  limits for every new message over both transports (`Over_the_tcp_session_stack`, `Over_steam_p2p`).
- **Smoke `director`** (two instances, TCP loopback, `-mp-mode=director`, host with `-mp-nosave`, `-mp-director-budget=fast`
  and a smoke-only budget top-up so the run does not wait for points; game state forced the way the `threats`, `cheats` and
  `coop-death` smokes do it, with a smoke override of the hacker's location and state for the triggers, because
  `PlayerLocation` is rewritten every frame): the guest's console engages in the director role (deck visible, no remote
  actions; `smoke-director-deck-720.png`, `-1080.png`); the budget grows on the run clock and stops while the host pauses; a
  card over budget is refused with the reason; during the opening grace a lethal card is refused and the knock goes through
  (the host plays it, both logs have the line); a lethal card before the threats begin is refused with the reason; "Wake the
  building" activates them; the blackout (host power off, the guest's breaker cameras "no signal"), the breaker back on by the
  smoke; the cult with the hacker's location forced (mutex CULT, the M4 banner on the guest, the cue toast on the host,
  `smoke-director-cue.png`), ended with the `threats` smoke's helpers; the respite refuses Lucas with the time left, then Lucas
  goes (mutex HITMAN, the visit ended by the helpers, the hitman disarmed after it if the game had not armed him); a trap
  "outside the apartment" fires when the forced location changes and not before; a trap that expires refunds half; a cancelled
  trap refunds all; the game's refusal (cult with no spawn for the forced location) refunds all; the police trace with the
  hacker online (the console's trace reads about 60 s); the hacker attack; the hold in "director only" (the game's hitman,
  cult and blackout timers stand still for 60 s of run time, read from the managers' fields) and lifted when the guest
  disconnects for longer than the resume window (shortened by the smoke); a resume mid-cooldown with an armed trap (the
  snapshot restores budget, cooldowns and the trap); the click path (EventSystem raycast + click) and the key path of the deck;
  a forced run end: the summary on both sides with the expected numbers (`smoke-director-summary.png`,
  `smoke-director-host-summary.png`); 0 exceptions, the save untouched (`ClearGameData` counted on the host).
- **Regressions**: `operator`, `ui`, `building`, `anomaly`, `cheats`, `threats`, `coop-death` (the console's roles), `guard`,
  `mirror`, `load`, `steam`; mode E's console checks must not change.
- **Human checklist** (owner + friend, `docs/playtests.md`): host mode B with the defaults; the friend joins by Steam invite and
  sees the settings; play a full night: the friend uses every card at least once and arms each kind of trap; the owner says
  whether each threat felt survivable and whether the cue was enough; the friend says whether the budget felt too slow or too
  fast and whether the deck's reasons were clear; one Lucas trap outside the apartment; read the summary on both screens; a
  second night on another preset.

#### Done when

`dotnet build` / `dotnet test` green; smoke `director` and the regressions green with the screenshots looked at; every card
works through the host gates in the smoke or the human run and the deck shows why a card is unavailable; the budget, respite
and fairness rules hold in the smoke; "director only" holds the game's own threats and lifts when the director is gone; the
summary shows correct numbers and the result on both screens; the console stays readable at 720p and 1080p; the human
checklist passes once.

#### Out of scope

Director-controlled enemy movement or paths; choosing the cult's spawn spot; new threats or sounds; a director avatar; the
director in modes A, C, D; anomalies or cheats in mode B; online leaderboards.

#### Risks

- **Balance** (medium): costs, regeneration and respites are guesses. Mitigation: presets (Q1), every number in the deck table
  or `[Director]`, the summary shows what happened, the human run sets the numbers.
- **The hold with director cards** (medium): the R73 hold was built for a switch the player flips, not for a whole run with
  cards on top (the breather's seed order, the doll maker's marker timer, the police trace held so it moves only by the card).
  Mitigation: step 0, unit tests, the smoke's hold checks.
- **Traps firing in odd states** (medium): location volumes flicker, the hacker can be in a jump or at the dead drop's door.
  Mitigation: the 1 s debounce, all gates re-checked at fire time, the game's own gates behind ours, refunds on refusal.
- **Information advantage** (design): the director sees every camera and the PC's trace countdown. Mitigation: respites, the
  combination rules, the cue (Q4); the hacker keeps the game's tells.
- **Console regressions** (low-medium): a third role inside `OperatorGuest` / `OperatorConsole`. Mitigation: the role is one
  switch, the regressions above, mode E's checks byte-for-byte.
- **Entry points** (low): all of them already passed the `cheats` smoke; "Wake the building" is the one new call (the
  `anomaly` smoke already uses it).
- **Effort**: step 0 0.25, step 1 0.5, step 2 0.5, step 3 0.75, step 4 0.5: about 2.5 nights.

#### Auto mode (0.13.2, owner answer 25 Oct 2026)

A switch on the director's console (the AUTO button, key `A`) puts a **robot director** at the deck while the director is away:
Core `DirectorRobot` plays through the same `DirectorRun.Validate`/`Play` as a human (so every budget, cost, respite, grace, Lucas and
cue rule holds, with nothing duplicated), with a human-like random wait, a reserve of points, a build-up from scares to deadly cards,
varied picks and a saving plan; the host runs it (request `DirectorAuto`, protocol 1.10), the robot's plays are marked "robot" in
the logs, the timeline and the summary, and switching off stops it in the same frame. Details and decisions: R111.

### M8 + M9 - Mode D "Hacker vs Hacker": race and rival attacks (about 4 agent nights)

Planned 2 Nov 2026 from the code of 0.14.0; replaces the old M8 (race, 1.5 nights) and M9 (sabotage, 2.5 nights). The owner's
feel choices were asked in `docs/questions-m8.md` and **answered on 10 Nov 2026** (decisions "Owner answers (10 Nov 2026)"):
Q1 a (same web), Q2 both ideas as a host switch "Death" ("Death loses" by default, or "Knocked out"), Q3 b (attacks cost DOS
coins, the price table a host setting), Q4 a at a lower rate (the game's own threats at about 70 %), Q5 a made subtle (a faint
in-world sign, a random lead, sometimes none), Q6 b (progress only); added later the same day: an anti-cheat for the DOS coins
(coins from outside the game's own paths are taken back, logged and shown to both) and the police card as a "tip-off" (the trace
time stays, the roll at its end is more likely to bring the police). The text below follows those answers; every number is a host
setting. Open question 8 of the decisions (the sabotage list, its cost, same difficulty) is Q3 there; the owner's idea of 11 Oct
2026 (each hacker can send Lucas and other threats at the other, the idea of Welcome to the Game 3 only: none of its code, names
or assets) is the core of this mode.

- **Goal**: two hackers, two apartments, one race. Each player plays a full, normal WTTG2 night in their own world; the first to
  reach the ending wins. Each player is also **the director of the other**: from a small attack window they spend DOS coins to send
  the game's own threats (Lucas, the cult, a police trace, a blackout, a hacker attack, a virus, ...) into the rival's world, under
  mode B's fairness rules, so every attack is survivable with correct play. A small rival panel shows how far the rival is; the race
  ends with a card on both screens.
- **In one sentence, the architecture**: one session (the existing connection, handshake, Steam lobby, invites and resume), two
  full worlds (the guest's world is no longer a mirror), and mode B's director engine running **twice, once in each world, with
  the rival as that world's director**.

#### Architecture: which "two worlds"

Three ways were weighed:

| Option | What it means | Verdict |
|---|---|---|
| One world, two apartments | One authority simulates both hackers | Impossible (D1): one enemy mutex, one player controller, the game's singletons; Lucas and the cult have one target |
| Two sessions | Each player hosts their own world and joins the other's as a guest (two connections, two handshakes, two resume slots, two Steam lobbies) | Rejected: the code has one `MpSession` per process with one role, every host/guest service exists once (`Plugin` wires them by role); two sessions would double the fragile parts (Steam lobby, invites, resume) and run each host service twice per process, for messages that are a few hundred bytes a second |
| **One session, two own worlds** | The existing connection; "host" only means who listens, leads the lobby and starts the race; in mode D both worlds are full single-player worlds and the messages are symmetric | **Chosen**: the cheapest robust way; nothing in the transport, framing, handshake, Steam lobby or resume changes |

**What the networking already supports** (nothing to build): `ModeId.Versus = 4` and the 0x90-0x9F message range are reserved;
the handshake refuses an old guest per mode (`ProtocolInfo.RequiredGuestMinor`) and the Steam lobby check does the same
(`LobbyMetadata.Check`); host settings travel at the end of `Welcome` (R78 pattern), in the lobby data and in a state message
after every Ready; the guest already follows the host into a new **isolated** game with the host's difficulty
(`MpSession.FollowHost` -> `GameBridge.StartIsolatedNewGame`, a fresh world that never touches its save); the resume token and
the "send the state again after Ready" pattern; frames up to 1 MiB, Steam P2P chunked at 16 KiB; the save guard (`SaveGuard`:
`NoSave`, `IsolatedWorld`); `Application.runInBackground`; two instances on one PC for the smokes.

**What must change** (one predicate split, then a list of switches; each item is a small gate change, none rewrites a system):

- `MpSession` gets two predicates used everywhere instead of the role: **`OwnsWorld`** (this process runs its own simulation:
  single player, a host, and a guest in mode D) and **`SendsWorld`** (the host in modes E, A, B: world sync, actors, PC state,
  operator and guard feeds go out). Today both are "role == host".
- The guest's world in mode D is **not a mirror**: `GuestMirror.Update` sets `MirrorWorld` only for a mirroring mode;
  `GuestSchedulers.Active` (the M2 kill-switch) is off; `GuestInteractions` stays mode A only; `PausePatches.BlockPause` lets the
  pause through (see Pause); `MicCheck.ForcedOff` treats the versus guest like a host (off by default, the host's lobby switch
  applies to both); `KeyWatch.Counting`, `AssistantData` and the Assistant panel get their full own-world tabs.
- The host services that **read or act on the own world** run on both sides in mode D, without sending world messages:
  `HostWorldSync` (the world read: clock, mutex, power), the threat tracker in `OperatorHost.Threats` (the own death and its
  reason, threat starts and ends), `Escalation.ReadGates`, `CheatActions` (the card entry points, R72), `CheatPatches` (the
  breather's seed, the R73 hold), `PcIntelHost` (the trace, read for the rival panel), `KeyWatch`.
- **Saves**: both worlds are isolated (`SaveGuard.IsolatedWorld` on the host for a versus run as `-mp-nosave` does today), so a
  race never writes or deletes either player's single-player save; the race cannot be continued after a crash (a world that is
  closed is out of the race, see Disconnects). This answers open question 1 for mode D only; E, A, B keep the host's save.
- **No avatars**: separate apartments, so neither side sends `AvatarState` (as the operator today); no ghost, no blur.
- **Message routing** (`Plugin.OnOtherMessage`): in mode D both roles hand every versus and director message to `VersusSide`.
- **Cheats and anomalies are off** in mode D (the lobby greys them, as in mode B): the cheats are host-only and would bypass the
  budget; the attacks reuse their entry points instead.
- **The coin guard** (owner answer 10 Nov 2026, added the same day; built in 0.15.1 after review M8 H-1, decisions R135): with cheats
  off a racer never holds more DOS coins than the game's own paths gave him. A ledger follows those paths (the stage's set, every
  add and removal including the attacks' payments and refunds, the VPNs' pending coins); a counter above it (a trainer, a memory
  editor) is set back, logged, toasted on both screens and shown on the end card; plays count on the ledger, not the counter.
- **Mode B's engine is lifted out of `DirectorHost`**: the body of `DirectorHost.Update` (the run on a `RunClock`, `ReadWorld`,
  `RunCard`, the hold, the cue, the breather hooks, the summary, `Answer`/`Flush`/`SendState`) moves into a `DirectorEngine`
  that sends through a small `PeerLink` (send, connected, ready, gone) instead of `Session.Host`. `DirectorHost` becomes a thin
  mode B wrapper with the same behaviour (proved by `DirectorTests` unchanged and the `director` smoke); `VersusSide` owns one
  engine on each side. The guest half (`DirectorGuest`: the tracker, `DirectorBoard`, the request ids) moves the same way into a
  `DeckClient` used by the director console and the versus attack window. `DirectorRun`, `DirectorDeck`, `DirectorRobot`,
  `DirectorStats` (Core) stay as they are, plus two opt-in hooks that mode B never sets: an **external price** (the run charges
  a card's coin price, never checks or regenerates points: the attacker's own machine holds the coins, Q3 b) and a **cue
  planner** (the subtle cue of Q5: lead, sign or none per attack). The old `DirectorRun.Grant` for a key bonus is dropped
  (there are no points to grant with Q3 b).
- **The direction of the director messages**: in mode B `DirectorState/Result/Event/Summary` go host -> guest and
  `DirectorPlay/Cancel/Auto` guest -> host. Their codecs do not depend on the direction, so in mode D they flow **both ways**:
  from the owner of a world to its attacker, and back. No new codec; the comment in `MsgType` gets the mode D rule.

#### The race

- **Lobby and start**: mode "Hacker vs Hacker (D)" in the F8 lobby, config `General/Mode = Versus`, `-mp-mode=versus`, Steam lobby
  key `versus` (the settings preset, so an invite shows it). The host picks the settings and starts New Game; the guest follows
  automatically (as in every mode). Same difficulty for both (the host's 1337 flag, as today); no handicap in v1.
- **Same web (Q1 a)**: both hackers search **the same deep web**: the same eight keys, the same sites, the same tapped pages and
  timed sites. The game builds its web in `TheCloud.prepTheMasterKey/prepWikis/prepWebsites/prepBookmarks`, and each of them first
  loads its data from `DataManager` (ids 1010, 1919, 2020, 2021) and only generates when nothing is there (keys and URLs are MD5s
  of `Time.time` and random numbers, so a shared seed would **not** reproduce them; copying the data does). So once the host's
  world is generated, the host serialises **`MasterKeyData`, `WikiSiteData`, `WebSitesData` and the whole `WifiNetworkData`
  container** (step 0, R119: bookmarks are never saved on a new game and are fixed defaults; the wifi's random part, BSSID,
  password, WEP port and WPA injection count, is in `WifiNetworkData`, not `WifiManagerData`) with the game's own `BinaryFormatter`
  (the types are the game's `[Serializable]` save types; the handshake's build check guarantees the same types on both sides),
  gzips them (about 8 KB) and sends `VersusSeed`. In the copy it sends, each site's tapped flag is set to "any page tapped": the game's
  `tapSites` writes two of them to the wrong index in the data (R119), and the host's own live world uses the right ones. The guest
  **stays on the title until the seed arrived** (or 20 s passed) and only then starts its New Game. It puts the objects into its isolated
  lookup with the public `DataManager.Save<T>` in a `sceneLoaded` handler that runs after `GameBridge`'s "game scene loaded"
  re-isolation and before `Stage` (verified in the game, R119); nothing is written to disk. Check: the Assistant's run id (an MD5
  of the key list, R114) and the site flags are equal on both sides. If the seed does not arrive or does not decode within 20 s, the
  guest generates its own web and both screens say "different webs this race" (the race still counts). With Q1 b every world
  generates its own web.
- **A fair start**: the host's world goes live first (the guest loads after it). When a world goes live it is **held**:
  `Time.timeScale = 0` plus the controls locked through `GameLock`, a full-screen "Waiting for <rival>'s world..." card. When
  both are live (the guest's `Ready`), the host sends `VersusStart` (start in 3 s); both show 3-2-1 and release together. Step 0
  (R120, run in the game): the hold is set inside `TheGameIsLive`, where the intro and the loading screen's fade have just started, and
  both freeze with the world (the player sees the loading screen until GO; the intro's ~7 s then run in both worlds alike). The game's
  Esc must be blocked while held (the pause is unlocked right after the event and its unpause would set the time scale back to 1). Each
  side's race clock (a `RunClock`) starts at GO and stops in the pause; it is the clock every race time is measured on, so the
  arrival time of a message never decides anything. The attack engines run on the same clock (the opening grace and the
  points start at GO, not when a world went live).
- **Winning (Q2: the host's lobby switch "Death", default "Death loses")**: in both positions the first to reach the ending wins,
  and two endings within 1 s of race time are a draw.
  - **Death loses**: a death (any game over but "TIMES UP!") loses at once: the rival wins, even with fewer keys. "TIMES UP!" at
    4 AM loses like a death. Two ends within 1 s of race time that name different winners (both out, both at the ending) = a draw.
  - **Knocked out**: a death does not end the race. The player is out for `KnockoutSeconds` of race time (default 60), then plays
    on in the same world with a penalty: `CoinLossPercent` of the DOS coins (default 30 %), `NotesLossPercent` of the notes
    (default 50 %, at least one when there are any) and, with `ForgetKey` (default on), one found key is forgotten (its key text
    document is taken away, so it must be found again). What is lost is chosen **deterministically from the race seed** (Core
    `Knockout.Plan`: the race seed, the side and the knock-out's number), so both sides and the tests agree. The save is never
    touched. The rival races on meanwhile. "TIMES UP!" puts a player out of the race; when both are out, the one with more keys
    wins, equal keys = a draw; a rival who reaches the ending first still wins.
  The host is the referee: each side reports its own end (`VersusEnd`: ending / death with the game's reason / times up, race time,
  game clock, keys found, coins, knock-outs); the host decides with `VersusRace` (Core) and sends `VersusResult` to both. A first
  end waits until the rival's race time passed it by the 1 s window (from `VersusState`), the rival's own end arrived, or 5 s of
  real time went by.
  - Detection reuses what exists: the game-over/ending prefix (R58) and `ThreatText.Ending`, `OperatorHost.Threats.HostDied`
    and its reason, as mode B's summary does. The old plan's `NoirTunnelBehaviour.veirfyKey` postfix is not needed.
- **After the result**: the loser's world plays its game over and goes to the title as in single player. The winner's world goes
  on as a plain single-player night (no more attacks, the hold lifted, the panel says "you won"): play on or quit; nothing is saved.
  The session stays; the host's next New Game starts the next race, the guest follows.
- **Pause** (decided, not asked): either player's Esc pause holds **both** worlds. The pausing side uses the game's own pause;
  the other side gets `VersusPause` and holds with the game's own pause events (step 0, R121): time scale 0 plus the game's
  `GamePaused` raised through its backing field (sounds pause, the desktop's raycasters go off, the controllers lock), the game's
  pause menu hidden under an opaque "<rival> paused the game" card, and the game's Esc blocked; `GameUnPaused` on release. Time
  scale 0 and `GameLock` alone would leave playing sounds running and the PC clickable. Only the one who paused can resume. Both race clocks stand, so race times stay comparable. If the pausing side's connection is lost, the other
  side's hold ends after the loss is detected (5 s).

#### What each player sees of the rival

- **The rival panel** (`VersusHud`, uGUI, top right under the status line, about 260 x 120 at 720p, 1080p checked; F7, the
  guard's feed key in mode A, hides and shows it; always on in the world and at the PC). From `VersusState` (both ways, on change,
  at most 2 per second, and after every Ready). **Progress only (Q6 b)**, Core `VersusPanel`:
  - the rival's name and the link (RTT, "connection lost - 0:41 left to come back");
  - **keys found 3/8** and the rival's game clock (keys found = every mode since 0.15.2: a click, a key file, a plain-sight page shown, a
    source view opened; decisions R138);
  - **alive / knocked out (back in 0:42) / finished / out (TIMES UP) / dead / left**; before GO "loading...".
  - Not shown (Q6 b): the rival's room, PC, network, threats, coins and traps. `VersusState` does not even carry them.
- **No cameras of the rival's apartment**: that apartment exists only in the rival's process; showing it would mean streaming
  rendered pictures (out of scope).
- **Your own** armed traps: a line under the panel ("1 trap armed"); your coins are the game's own counter.
- **The rival's attacks on you**: the game's own tells, the subtle cue (Q5, or none), and after an attack fired a log line in the
  attack window's log and the mod log ("22:41 <rival> sent Lucas (trap: outside the apartment)").

#### The attack window ("Rival.exe")

- **F5** (`[Versus] DeckKey`; F6-F11 are taken; step 0, R122: the game does not use F5, only the focused in-game browser receives it as a key) opens a uGUI window in the style of
  Cheats.exe (R76): the deck rows (icon, name, cost, cooldown bar, the status line), the aim row with the card's triggers ("Now"
  first), SEND (lethal cards need a second click within 3 s), the armed traps with CANCEL, your coins (the game's, minus open reservations), and the
  last eight attack lines both ways. Keys while it is open: Q-P select cards, Enter sends, Backspace cancels the newest trap, as on
  the director console.
- The rows, status lines and reasons are mode B's (`DirectorBoard`, from the `DirectorState` the **rival's** machine sends), so a
  status always says why a card cannot be played now ("the rival is offline", "respite 0:42", "the game has not armed Lucas
  yet").
- The window locks your own controls and frees the cursor (`GameLock`), and closes when a threat starts or ends **in your own
  world** (R78's rule), so attacking costs attention: your apartment does not wait. It works anywhere in your apartment, not only
  at the PC; it is refused while your world is held (start, pause) and after the race ended.

#### The attack deck

Mode B's deck unchanged (`DirectorDeck`: the cards, triggers, cooldowns, kinds, gates, entry points; all passed the `director`
and `cheats` smokes): Knock 1, Message 0 (a taunt, 80 characters, as the ping banner "RIVAL name: text"), False police alert 1,
Virus 2, Blackout 3, Hacker attack 3, Police trace 4, Breather 3 (trap at the next dead drop visit), Cult 5, Lucas 6, Doll maker 8
(once, after the rival visited his site, R113), Wake the building 4 (once). No raid, no direct kill, no time skip, no forced key
(R74, mode B Q5).

Each card is played in the **victim's** world by the victim's own machine, through the cheats' entry points (`CheatActions.Run`,
R72), exactly as the director's cards run in the hacker's world. The attacker's machine only sends `DirectorPlay` and shows the
answer.

**What attacks cost (Q3 b): DOS coins**, the game's own money, taken on the **attacker's** machine. The game's coins start at 100
and come from backdoor hacks (`HackerManager`, random, scaled by level, only with the BACKDOOR software) and the doll maker's
rewards (60, 235); they also buy the gear (scanner, VPN, sensors), so every attack is a choice against gear. The price table is
a host setting (`[Versus] Prices`, "knock=10,virus=20,..."; Core `VersusPrices`); the default is **10 coins per mode B point**
(knock 10, message 0, false alert 10, virus 20, blackout 30, hacker attack 30, police trace 40, breather 30, cult 50, Lucas 60,
doll maker 80, wake 40): the planner's guide of 25 per point would make a Lucas cost 150 of the 100 starting coins, so attacks
would hardly happen (owner: "tune so attacks still happen"; to be tuned in the human race). The flow (Core `AttackWallet`): the
attack window reserves the price when SEND is pressed (refused locally when the game's coins minus open reservations do not cover
it), the rival's answer settles it (sent or armed: `CurrencyManager.RemoveCurrency(paid)`; refused: released, nothing taken), and
the refund events of the rival's engine give coins back with `AddCurrency` (refused by the game after paying = all, cancelled =
all, expired trap = half; no cap). The victim's engine runs with an external price: it charges the card's price in the events, never
checks a budget and has no regeneration. No key bonus (there are no points to grant).

#### Fairness (every attack survivable with correct play)

All ten rules of mode B hold unchanged, because the victim's engine enforces them in the victim's world: only the game's own
survivable sequences; one threat at a time (mutex idle, not being hacked); the respites (90 s after a lethal threat, 20 s after
any), the opening grace (the first 2 min of the race: scares only); lethal cards only after the victim's night's threats began
(or "Wake the building"); Lucas only once the victim's game armed him (mode B Q3 b); no trace while hacked, no hack with under
90 s of trace; nothing while held; nothing against a knocked-out player (the "Knocked out" switch: their world is out, the
victim's engine refuses with "the rival is knocked out" and armed traps wait); the subtle cue (Q5); refusals cost nothing. Added for mode D:

1. **The respites count every threat**, the game's own included (they already measure the mutex), so a rival can never stack an
   attack on a Lucas the game sent (Q4 a keeps the game's own threats).
2. **The victim judges**: the attacker's machine never decides a gate; it sees only the panel and the status lines.
3. **Nothing after the race**: a dead or finished player cannot attack; the result stops both engines in the same frame (armed
   traps are dropped, no refunds needed).
4. **Two players, one rule book**: the same engine and numbers in both worlds; the settings are the host's and shown read-only
   to the guest; `Welcome` carries them.
5. **The police card follows the game's own rule** (owner answer 7 Nov 2026, R116): it is playable only when the game itself
   could run a police trace on the victim now (the victim's night's threats have begun, he is online on a network with the game's
   trace counting, no raid or other threat holds the enemy mutex); otherwise the card says why. Core `DirectorRun.GameCouldTrace` is
   the rule; the victim's engine applies it. **In mode D it is a tip-off** (owner answer 10 Nov 2026, later; 0.15.1, decisions R136):
   the trace time stays as the game has it; the police roll at its end hits with the network's chance plus `TipOffPercent` (50) of
   the rest; once per trace; going offline in time still saves the victim. Mode B keeps the cut to 60 s.

**The game's own threats (Q4 a, at a lower rate)**: both nights run the game's own schedule as in single player, but less often:
`[Versus] GameThreatPercent` (default 70 % of the game's rate, 100 = single player). The game side stretches the waits of the
game's own threat timers by 100/percent (Core `VersusSettings.GameThreatWaitFactor`, 70 % -> x1.43; step 2/3 picks the timers:
the hitman, cult, breather, random blackout and hacker windows, the same ones mode B's hold stands still). Attacks come on top,
with the respites above, which count the game's own threats too.

**The warning (Q5 a, subtle)**: no toast and no text that names the attack. Before a lethal attack fires, the victim's world shows
a faint in-world sign (a quiet sound or a short flicker of the lights) with a random lead of `CueLeadMin`..`CueLeadMax` seconds
(default 1-4 s), and `NoCuePercent` of the lethal attacks (default 25 %) come without any sign; scares and nuisances never have one.
The breather's sign comes at his roll. Lead, sign and "no cue" are drawn deterministically from the race seed and the attack's
number (Core `VersusCue.Plan`, run by the victim's engine through the cue planner hook). After the attack fired, the attack
window's log names it.

#### Disconnects

- **Both worlds keep running** (nothing is mirrored, so nothing stalls). The panel shows "connection lost" with the resume
  window; the attack window says "the rival is offline" (no new plays; the attacker's open reservations stay until their answer
  comes after the resume or the deck client's answer timeout releases them without taking coins); the victim's engine keeps their armed traps (paid; they may fire, and
  their refund events wait in the engine's state for the resume).
- **Resume** (the existing 120 s slot and token): both sides send `VersusState` and their engine's `DirectorState` after the
  `Ready`; cooldowns and traps were never lost (each lives in its world), the coins never left the attacker's world.
- **Gone for good** (the window ended, a `Bye`, a closed game): the race ends with **no result** ("<rival> left the race"), not a
  win, because a crash must not decide a race (a result already decided stands); each remaining world plays on as single player. A guest
  whose game was closed cannot rejoin the same race (its world was never saved); the host's next New Game starts a new one.
- A lost link while one side was pausing: the other side's hold ends (above).

#### The end card

`VersusResult` (from the host, to both) and a full card on each screen (the anomaly / director summary card's place on
`HostToasts`; the F8 lobby keeps the last one): YOU WIN / YOU LOSE / DRAW / NO RESULT; the cause in words ("<rival> was killed by
the cult at 2:14 AM, 2 s after your attack", "you reached the ending in 41:12"); two columns, you and the rival: keys found, race
time, game time reached, coins, knock-outs (with the coins, notes and keys they cost); attacks sent and received per kind, lethal
ones survived, refusals, coins spent and refunded; the closest call (mode B's stat); a merged timeline of the last 12 events of both worlds with race times. Built
from both engines' `DirectorStats` (attacks received by each world) and the two `VersusEnd` reports; Core `VersusSummary`.

#### Messages (protocol 1.12, range 0x90-0x9F "Versus", both directions unless noted)

- `VersusState` 0x90: progress only (Q6 b): life (loading, playing, knocked out, dead, finished, out by TIMES UP, left), keys
  found, game clock, race time, knock-out time left, knock-outs, the world's web id (the Assistant run id), held/paused; from the
  host after Ready also the settings.
- `VersusSeed` 0x91 (host -> guest): the `WebSeed` blob (magic, format, gzip flag, raw length, FNV-1a hash, entries of kind, data
  id and bytes), capped at 512 KiB packed and unpacked (`IOException` over the cap); or "no seed" with a reason (two webs).
- `VersusStart` 0x92 (host -> guest): start delay, the race seed (knock-out penalties and cues), the race number;
  `VersusReady` is the existing `Ready` plus a "world held" flag in `VersusState`.
- `VersusPause` 0x93: paused / resumed, by whom.
- `VersusEnd` 0x94: how (ending, death, times up, left), the game's reason text (capped), race time, game clock, keys, coins,
  knock-outs.
- `VersusResult` 0x95 (host -> guest): the result, the cause, both ends, the merged stats and timeline.
- Mode B's `DirectorState/Result/Event/Summary/Play/Cancel` both ways (above); `DirectorAuto` is refused in mode D (no robot).
- Settings `VersusSettings` (Q1-Q6 and the numbers: `SameWeb`, `Death`, `KnockoutSeconds`, `CoinLossPercent`,
  `NotesLossPercent`, `ForgetKey`, `GameThreatPercent`, `Cue`, `CueLeadMin`, `CueLeadMax`, `NoCuePercent`, `Prices`, `Lucas`,
  `RespiteLethal`, `RespiteAny`, `OpeningGrace`, `TrapExpiry`, `SeedTimeout`, `CountdownSeconds`) at the end of `Welcome` after
  the director settings (R78), in the lobby key `versus` (the death rule: an invite shows it) and in every `VersusState` sent by
  the host after Ready. Config `[Versus]`, locked while the host's game runs. `RequiredGuestMinor(Versus) = 12`; E, A, B keep their
  minimums. Version **0.15.0**.
- Every string capped, every enum and count checked on read; `IOException`, never `InvalidDataException`.

#### Files

- Core: `Core/Versus/VersusTypes.cs` (settings + codec + lobby key, life, end kinds, results), `VersusRace.cs` (the referee: ends,
  the 1 s draw window, both death rules, left/no result), `VersusHold.cs` (the start hold, countdown and pause state),
  `Knockout.cs` (the knock-out timer and the seeded penalty plan), `VersusCue.cs` (the subtle cue's plan), `AttackWallet.cs`
  (prices in coins, reservations, settles and refunds), `VersusPanel.cs` (the rival panel's view-model and texts),
  `VersusSummary.cs` (merged stats, timeline, cause texts), `WebSeed.cs` (the blob's framing, cap and checks; the game side does
  the `BinaryFormatter` part); `Core/Protocol/VersusMessages.cs`; `MsgType` 0x90-0x95; `ProtocolInfo` 1.12; `Welcome` tail;
  `LobbyMetadata`; `DirectorRun`'s external price and cue planner hooks.
- Game: `Game/MpSession.cs` (`OwnsWorld`, `SendsWorld`, the versus follow with the seed), `Game/Plugin.cs` (the switch list
  above, routing), `Game/Modes/Director/DirectorEngine.cs` + `PeerLink` (moved out of `DirectorHost`), `DeckClient.cs` (moved out of
  `DirectorGuest`), `Game/Modes/Versus/VersusSide.cs` (one per process: the own engine, the deck client, the race, state out,
  results), `VersusStartGate.cs` (hold, countdown, pause), `WebSeedGame.cs` (serialise, inject after isolation),
  `Game/UI/VersusHud.cs`, `Game/UI/VersusDeckWindow.cs`, `HostToasts.cs` (the end card), `LobbyWindow.cs` (mode D and its
  settings), `MpConfig.cs` (`[Versus]`), `HookTargets.cs` (new entries), `Game/Smoke/SmokeRunner.Versus.cs`, `tools/smoke.ps1`
  (`versus`, `-Mode versus`); tests `tests/WTTG2MP.Core.Tests/VersusTests.cs`; docs (decisions R115+, playtests, README, friend
  readme).

#### Hooks

No new Harmony patch for the attacks (all entry points are audited and passed `cheats` and `director`). New audit entries: the
four `TheCloud.prep*` methods (read only, to confirm the data ids), `DataManager.Save<T>`/`Load<T>` (public), `DataManager._dataLookUp`
(already audited) for the `WifiNetworkData` container, `WifiHotspotObject.prepWifiNetworks`, `PauseManager.Paused` and the backing
fields of its `GamePaused`/`GameUnPaused` events (raised for the remote pause, not patched), `PauseMenuHook` (hidden during it),
`PauseManager.UnLockPause` (read). The existing patches change only their gates (`OwnsWorld` / `SendsWorld`).

#### Steps

0. **Checks** (0.25 night; decompile and one short two-instance run; findings into decisions): the seed (which save objects make
   the web, whether `TheCloud` loads them on a fresh start with `_continueFile = false`, whether anything else in the web comes from
   `Time.time` after the load; the guest's run id equals the host's); when `TheGameIsLive` fires relative to the intro and whether
   `Time.timeScale = 0` + `GameLock` at that moment is safe (DOTween tweens, the intro, the clock); the remote pause the same way;
   F5 unused by the game; every `IsHosting` / `Role == Role.Host` / `IsGuestActive` use in `Game/` sorted into `OwnsWorld`,
   `SendsWorld` or "really the role" (the list goes into the step 2 commit). **Done 10 Nov 2026** (decisions R119-R123, the list in
   `docs/mode-d-switch-list.md`; a one-instance probe verified the seed injection and the start hold; the remote pause and the
   seed over the wire are still to run in step 2's smoke).
1. **Core** (0.5): versus types and settings, race referee (both death rules), start hold and pause, knock-out timer and
   penalty plan, subtle cue plan, coin prices and the attack wallet, panel, summary, seed framing, messages, protocol 1.12,
   `DirectorRun`'s external price and cue planner; unit tests. **Done 10 Nov 2026** (decisions R124; 39 new unit tests, 911 in
   all; protocol 1.12, the mod version stays 0.14.4 until step 4).
2. **Two own worlds** (1.0): `OwnsWorld`/`SendsWorld` and the switch list, saves isolated on both, the seed, the start hold and
   countdown, the pause both ways, the lobby's mode D and its settings, `Welcome`, the Steam key; the race end and the end card;
   the rival panel. Smoke `versus` part 1 (race, no attacks). **Done 10 Nov 2026** (decisions R125-R127), with two items of step 3
   moved forward on the owner's request: the knock-out in the game (the world copied at the death and continued with the penalty,
   R127) and the game's threats at the lower rate (R126). Smoke `versus` part 1 green (see playtests); `operator` and `director`
   rerun. The mod version stays 0.14.4 until step 4.
3. **Attacks** (1.0): `DirectorEngine` + `PeerLink` and `DeckClient` moved out of mode B (behaviour unchanged, `director` smoke
   green before going on), `VersusSide` with an engine in each world, the attack window, the coins (wallet, `CurrencyManager`), the
   subtle cue's signs, the log lines, the end card's attack stats. Smoke `versus` part 2. (The knock-out and the game's threats at the
   lower rate were done in step 2.) **Done 10 Nov 2026** (decisions R128-R130): the engine move committed alone with `director` 71/71;
   smoke part 2 is its own scenario `versus-attacks` (every card both ways, refusals, coins, a sign and a silent deadly attack, the
   window by F5 and clicks, the end card's columns); `director` and `versus` part 1 rerun. Left for step 4: the simulated link loss and
   resume with a trap, "gone for good" during attacks, the doll maker card played (only its refusal is smoked), an attack on a knocked-out world in the game.
4. **Smoke, regressions, docs** (0.75): the full `versus` smoke, the regressions, screenshots looked at, docs, version 0.15.0 /
   protocol 1.12, packages built from the tested DLL. **Done 10 Nov 2026** (decisions R131-R134): `versus`, `versus-attacks` and the new
   `versus-link` (link loss and resume with a trap, an attack on a knocked-out world, the doll maker card played, "gone for good" = no
   result) green, the regressions green, three small fixes, 0.15.0 packaged from the tested DLL. Open: the human checklist in
   `docs/playtests.md` (balance of prices, knock-out, game threats at 70 %, the cue).

#### Tests

- **Unit** (`VersusTests.cs`): the referee (ending first wins; death loses; times up loses; both ends within 1 s of race time =
  draw, 1.2 s apart = the earlier result; both dead; a death after the rival's ending changes nothing; left = no result; ends that
  arrive in the "wrong" order over the wire decide by race time); the start hold (both live -> countdown -> released; a lost link
  during the hold; a Ready twice); the pause (either side, only the pauser resumes, a lost link ends the other's hold; the race
  clocks stand); the knock-out rule (a death is no end, TIMES UP compares keys, an ending still wins) and its penalty plan
  (same seed = same loss, coins, notes, one forgotten key, settings off); the subtle cue (lead in range, about 1 in 4 without,
  deterministic); the coin prices (parse, defaults, clamps) and the wallet (reserve, settle, refunds, offline); `DirectorRun` with
  an external price (no budget gate, no regeneration, refunds in coins) and the cue planner; mode B's `DirectorTests` and
  `RobotTests` unchanged (the engine move); the panel texts per state (progress only, Q6 b); the summary (two columns,
  merged timeline cap, cause texts); the seed framing (cap, truncated, wrong format, gzip error -> `IOException`); settings codec,
  the `Welcome` tail (a 1.11 `Welcome` still reads, a 1.11 guest is refused for mode D with the reason, E/A/B unchanged), lobby
  metadata; round trips and limits for every new message over both transports (`Over_the_tcp_session_stack`, `Over_steam_p2p`);
  two `DirectorRun`s exchanging plays and states in one process (an in-memory `PeerLink`), both directions at once.
- **Smoke `versus`** (two instances, TCP loopback, `-mp-mode=versus`, both `-mp-nosave`, game state forced the way the
  `threats`, `cheats` and `director` smokes do it, with the location override, a smoke coin top-up and a short resume window):
  - part 1, the race: the guest's world is **not** a mirror (its hitman window and clock run on their own, `GuestSchedulers`
    inactive, no world messages received); the seed: the guest's run id equals the host's and both desktops list the same key
    sites; the start hold (both worlds' time stand until both are live, the countdown, both released within 0.2 s of race time);
    the panel on both sides (a reveal-key cheat call by the smoke on one side -> "keys found 1/8" on the other within 1 s, the
    location and "at the PC" follow; `smoke-versus-panel-720.png`, `-1080.png`); the pause both ways; a forced death on the guest
    -> host wins, the card on both (`smoke-versus-end-host.png`, `-guest.png`); a second race: a forced ending on the host; both
    saves untouched (`ClearGameData` and `WriteData` counted on both sides, the save file byte-identical).
  - part 2, the attacks: the window opens with F5 (key path and the EventSystem click path, R46), the status lines (grace refuses
    Lucas and lets the knock through; too few coins (refused before sending); "the game has not armed Lucas yet"); in **both directions** at least: knock
    (the bangs in the victim's world only), blackout (the victim's power off, the attacker's world untouched), cult with the
    victim's location forced (mutex CULT in the victim's world, the cue toast there, `smoke-versus-cue.png`), Lucas after the
    respite (mutex HITMAN, ended with the threats helpers, disarmed after), the police trace with the victim online (about 60 s),
    the hacker attack, the virus; a trap "outside the apartment" fires on the location change; a cancelled trap refunds; the key
    bonus (a key found by one side -> +1 for the other); a game threat (the smoke's cheat hitman) makes the rival's Lucas wait for
    the respite; a simulated loss: "the rival is offline", no new plays, resume restores cooldowns and a trap, the coins
    are settled once; gone
    for good -> "no result"; 0 exceptions on both sides.
- **Regressions**: `director` (the engine move), `operator`, `guard`, `coop-death`, `cheats`, `threats`, `mirror`, `load`,
  `steam`, `assistant`, `ui`; mode B's checks unchanged.
- **Human checklist** (owner + friend, `docs/playtests.md`): host mode D with the defaults, join by Steam invite, check the same
  web (one key site each), play a full race: each sends every kind of attack at least once and arms a trap; say whether every
  attack felt survivable, whether the coin prices let attacks happen, whether the cue was fair, whether the rival panel told enough; one race with
  "Knocked out"; pause once; one
  death or one ending decides; read both end cards; a second race.

#### Done when

`dotnet build` / `dotnet test` green; smoke `versus` and the regressions green with the screenshots looked at; a full race can be
played to a result shown on both screens; every card works in both directions through the victim's gates in the smoke or the
human race and the window always says why a card is unavailable; both saves untouched; the same web on both sides (or the
fallback announced); disconnects end in "no result", never a false win; mode B behaves exactly as in 0.14.0; the human checklist
passes once.

#### Out of scope

Cameras or any picture of the rival's apartment; a robot rival (the `DirectorRobot` would fit as a solo practice opponent later:
its `PeerLink` is in-process); more than two players; handicaps; new threats, sites or sounds; continuing a race after a crash;
leaderboards; the WTTG3 content itself (only the idea).

#### Risks

- **The guest's world on host-only paths** (medium-high): many services ask "am I the host" when they mean "is this my world".
  Mitigation: the two predicates and the step 0 list of every use, the smoke's symmetric checks (every own-world check on both
  sides), the mirror modes' regressions. Step 0: `HostWorldSync.Update` and `OperatorHost.Update` also need `s.Host`, so they are
  split into a read half and a send half (R123); KeyWatch and the Assistant already follow `MirrorWorld`.
- **The same web** (medium): the web may hold more than the four objects (wifi, the doll maker's site, timed sites'
  per-world stamps) or `TheCloud` may regenerate something on a fresh start. Mitigation: step 0, the run id check, the fallback
  to two webs (the race still works). Step 0 (R119): lowered to low; the injected world was identical except the game's own
  site-flag bug, which the host corrects in the copy it sends.
- **The start hold and the remote pause by time scale** (medium): tweens, the intro and the clock may react badly to a time scale
  of 0 outside the pause menu. Mitigation: step 0; fallback to holding the controls only and starting both race clocks at GO
  (a few seconds of the game's own timers run unequal). Step 0: the start hold is verified safe (R120); the remote pause raises the
  game's own pause events with its menu hidden (R121), which is not run yet (medium until step 2's smoke).
- **Moving mode B's engine** (medium): a regression in a mode the owner plays. Mitigation: a pure move first (no logic change),
  `DirectorTests`, `RobotTests` and the `director` smoke green before any versus code uses it.
- **Two full worlds on one PC in the smokes** (low-medium): both run all threats; frame rate and focus. Mitigation: windowed
  960x540, `runInBackground` (already used), longer waits; startup flake: rerun once (memory).
- **Balance** (medium): the coin prices, the knock-out penalty and the game's threats at 70 % are guesses. Mitigation: every
  number in `[Versus]`, the end card's stats, the human race.
- **Spite play** (design): a player far behind may only attack. Mitigation: attacks cost the coins that also buy the gear,
  cooldowns, respites.

#### Effort and cost

| Step | Nights |
|---|---|
| 0 checks | 0.25 |
| 1 Core | 0.5 |
| 2 two own worlds, race, panel, end card | 1.0 |
| 3 attacks (engine move, window, bonus) | 1.0 |
| 4 smoke, regressions, docs | 0.75 |
| **Total** | **3.5, about 4 with fixes** (the old M8 + M9 were 4.0) |

Cost: the two-instance smokes are most of it (each long smoke wait reloads the context, about $3 each); a rough guess is
$30-50 per night, so about $120-200 for the mode. The cheapest playable cut is steps 0-2 (a race without attacks, about 1.75
nights), then step 3 on its own.

### M10 - Mode C "Symmetric co-op" (4 agent nights, may stay partial)

- **Goal**: two equal avatars in one host-authoritative world, both can be hunted, both can use the PC (one at a
  time).
- **Plan in two steps**:
  1. **C1 (realistic)**: both players walk freely (A's guard avatar for the guest), threats target either player
     (M6 victim-local machinery with symmetric target selection), shared coins/inventory on the host, the PC is
     host-only; the guest gets the hacker feed. This is mostly configuration of M5/M6.
  2. **C2 (expensive, may stay partial)**: guest PC use. The guest runs the PC locally on mirrored data: before the
     guest's world stages, inject the host's generated `MasterKeyData` (1010), `WebSitesData` (2020),
     `WikiSiteData` (1919), `BookMarksData` (2021) and wifi network data into the guest's isolated
     `DataManager` lookup so `TheCloud` builds the same web; one PC lock ("who is at the PC", requested from the
     host); coins/inventory/key discovery/hacks are reported to the host as authority (`CurrencyManager`,
     `ProductsManager`, `TheCloud.KeyDiscoveredEvent`, `HackerManager` outcomes). Hacks target whoever is at the PC.
- **Tests**: unit: PC lock state machine, data injection plan. Smoke `coop`: both avatars, cult spawn targets the
  guest by rule; C2: guest's `TheCloud.MasterKey` equals the host's after injection.
- **Done when**: C1 fully playable; C2 reaches "guest can browse and find keys on the same web" or is documented as
  stopped with findings.
- **Risk**: very high for C2 (TheCloud generation details, ZFBrowser state, wifi/police per player).
- **Effort**: 1.5 nights for C1, 2.5+ for C2.

### M11 - Optional: Steam P2P transport and packaging (1 agent night)

- `SteamP2PTransport : ITransport` over the game's `Steamworks.SteamNetworking` (session request/accept,
  `SendP2PPacket`/`ReadP2PPacket`, reliable channel), join by Steam friend id from the lobby UI; only when
  `SteamManager.Initialized`. `tools/package.ps1` builds a zip with the plugin folder and a short README for the
  friend. Tests: unit tests unchanged (transport-agnostic); human test only (needs two Steam accounts).
- **Status (11 Oct 2026): built, moved forward to right after M1 on the owner's request.** Steam is now the default
  way to connect (friends-only lobby, overlay or in-mod invites, `+connect_lobby`), TCP is the fallback tab; see
  decisions R10/R11 and `docs/playtests.md` (smoke `steam`; the two-account checklist is open).

### Effort summary

| Chunk | Nights |
|---|---|
| M1 core + lobby + ghost | 2.5 |
| M2 mirror foundation | 2 |
| M3 E operator console | 2 |
| M4 threat mirroring | 3 |
| Operator + anomalies (E variant, before M5) | 4 |
| M5 A guard avatar | 2.5 |
| M6 A co-op rules | 3 |
| M7 B director | 2.5 |
| M8 + M9 D race and rival attacks (planned 2 Nov 2026) | 4 |
| M10 C co-op | 4 |
| M11 Steam P2P (optional) | 1 |
| **Total** | **~30.5** (the follow-ups intel, building cameras and UI overhaul are not in this table) |

First playable two-player mode (E) after M3, about 6.5 nights; E with visible enemies after M4.

## 5. Two clients on one PC

- Unity standalone builds allow several instances unless "force single instance" was set; WTTG2 has to be checked
  in M1 (smoke `pair`). **M1 result: WTTG2 does force a single instance; the first process releases the lock with
  `-mp-allow-second-instance` (decisions R1).** The game's `SteamManager` only logs an error when `SteamAPI.Init()` fails, so a second
  process without Steam simply runs without achievements.
- `tools/two-instances.ps1` starts `WTTG2.exe` twice in windowed mode
  (`-screen-fullscreen 0 -screen-width 960 -screen-height 540`) with
  `-mp-autohost=26950` on the first and `-mp-autojoin=127.0.0.1:26950 -mp-name=Guest` on the second.
- Both instances share `Application.persistentDataPath` (same save and options files). This is safe only because
  the guest never writes or deletes (section 1.6); the host's run may overwrite the owner's save as in single
  player. For smoke runs the host is started with `-mp-nosave` (host `WriteData`/`ClearGameData` also blocked).
- Both instances share `BepInEx/config`; role differences come from the command line, not from the config file.
  BepInEx log files: the second process may not get `LogOutput.log` if the first holds it; the plugin also writes
  its own per-process log `BepInEx/wttg2mp/log-<pid>.txt`.
- `Application.runInBackground = true` keeps the unfocused instance simulating.
- Mic: `MicManager` would use the same device in both; the smoke scripts disable the mic option.

## 6. Install and connect (owner and friend)

Short version for `README.md` (written in M1):

1. **Same game version.** Both update WTTG2 through Steam. The mod refuses a connection if the game builds differ.
2. **Install BepInEx 5** (x64, the latest 5.4.x release from the BepInEx GitHub releases page): unzip into the game
   folder (Steam: right-click the game, Manage, Browse local files) so that `winhttp.dll`, `doorstop_config.ini`
   and the `BepInEx` folder sit next to `WTTG2.exe`. Start the game once and quit; `BepInEx/plugins` and
   `BepInEx/config` now exist. Uninstall = delete those three items.
3. **Install the mod**: copy the `WTTG2MP` folder (containing `WTTG2MP.dll`) into `BepInEx/plugins/`. Both players
   must use the same mod version (the handshake warns/refuses otherwise).
4. **Tailscale**: both install Tailscale and sign in. Either both join the owner's tailnet, or the owner shares
   the gaming PC with the friend (Tailscale "Share" on the machine). The owner reads the PC's Tailscale address
   (`tailscale ip -4`, a `100.x.y.z` address).
5. **Host** (owner): start the game, press F8 (or use the panel on the title screen), choose the mode, set a port
   (default 26950) and optionally a password, click Host. On the first Host, Windows Firewall asks about
   `WTTG2.exe`: allow it on private networks (the Tailscale adapter is normally a private network). Then start
   New Game as usual.
6. **Join** (friend): start the game, press F8, enter `100.x.y.z:26950` and the password, click Join. The friend's
   game starts the session automatically; the friend's own single-player save is never touched.
7. If something fails, the F8 panel shows the reason (version mismatch, wrong password, timeout); the logs are in
   `BepInEx/LogOutput.log` and `BepInEx/wttg2mp/`.
