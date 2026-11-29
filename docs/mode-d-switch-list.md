# Mode D switch list: every host/guest check in `Game/`

Step 0 of plan M8 + M9 (mode D "Hacker vs Hacker"), made from the code of 0.14.4 (10 Nov 2026). Every use of
`IsHosting`, `Role == Role.Host` (and `!=`) and `IsGuestActive` in `src/WTTG2MP/Game/` is sorted into one of three groups. The
step 2 commit turns the first two into the new predicates of `MpSession`:

- **OwnsWorld**: the code reads or acts on *this process's own simulation*. True in single player, for a host, and for a
  guest in mode D. Today it is written as "host" (or "not a guest") because only the host had a world of its own.
- **SendsWorld**: the code sends the host's world to a guest that mirrors it, or serves a guest that watches the host's
  world (modes E, A, B: world sync, actors, PC and operator states, guard feeds, requests). False on both sides in mode D.
- **Role**: really about the role: who listens, leads the lobby, holds the session's settings, starts the race, referees;
  transport plumbing; labels. Unchanged in mode D.

Line numbers are those of commit 9f9f3ef. 74 uses: 56 in the mod's code, 18 in the smoke runners.

**Built in step 2 (10 Nov 2026, decisions R125):** `MpSession.OwnsWorld`, `SendsWorld`, `Versus` and `SendToPeer`; every OwnsWorld and
SendsWorld line below is now that gate (Plugin.cs: the mic rule, the pause gate plus the versus hold, the kill-switch, `OperatorFeed`,
`GuestMirror.Update`, the "Host paused" banner; `HostWorldSync` and `OperatorHost` split into their read and send halves;
`ThreatActorsHost` on `SendsWorld`); no avatar in mode D (MpSession.cs:283); every message of a versus session goes to `VersusSide`
before the role branches (Plugin.cs:279). The Role lines are unchanged. `DirectorHost` keeps its mode B gate; the engine move is step 3.

## Findings that change step 2

1. **The host services are coupled to `s.Host`, not only to the role.** `HostWorldSync.Update`, `OperatorHost.Update` (and
   through `sync.HasWorld` every service behind them) return early unless `s.Role == Role.Host && s.Host != null`, and use
   `s.Host.HasGuest`, `s.Host.GuestReady` and `s.Host.Send` further down. In mode D the guest has no `HostSession`, so these
   two methods need a real split into a read half (gated by `OwnsWorld`, no `s.Host` access) and a send half (gated by
   `SendsWorld`). That is two method splits, not a one-line gate each; everything else in the list is a gate change.
2. **Three services are already world-based** and need no change: `KeyWatch.Counting = !GuestMirror.MirrorWorld`,
   `AssistantData.Update(!GuestMirror.MirrorWorld)`, `AssistantPanel.Update(GuestMirror.MirrorWorld)` (Plugin.cs:153, 203,
   204). They follow automatically once a versus guest's `MirrorWorld` stays false, which is the one gate at Plugin.cs:194.
3. **`Role.Guest` uses** (the inverse checks) are listed at the end; three of them change for mode D (avatars, ghosts, the
   cheat panel's wallet).

## Mod code (56)

### Game/MpSession.cs (12)

| Line | Use | Group | Mode D |
|---|---|---|---|
| 59 | `IsGuestActive` definition | Role | stays; `OwnsWorld` and `SendsWorld` are added beside it |
| 61 | `IsHosting` definition | Role | stays |
| 63 | `Active = IsHosting \|\| IsGuestActive` | Role | stays |
| 68 | `PeerConnected` | Role | transport plumbing |
| 75 | `RttMs` | Role | plumbing |
| 85 | `PeerName` | Role | plumbing |
| 155 | `Role = Role.Host` (StartHostOn) | Role | assignment |
| 226 | `SendChat` picks host or guest transport | Role | plumbing |
| 270 | the host sends its phase, 1337 flag and paused flag (`host.SetPhase`) | Role | the guest still follows the host into New Game; in mode D the guest must wait for `VersusSeed` (or the 20 s timeout) before `StartIsolatedNewGame` (see decisions, step 0), and the paused flag must not drive a mirror banner |
| 323 | `SendAvatar` picks the transport | Role | plumbing (no avatar is sent in mode D, see line 283 below) |
| 370 | `StatusText` | Role | label |
| 402 | `SessionError` | Role | plumbing |

### Game/Plugin.cs (14)

| Line | Use | Group | Mode D |
|---|---|---|---|
| 118 | `SteamLobby.Cheats`: the host's session switch | Role | stays (cheats off in mode D, as in B) |
| 119 | `SteamLobby.Director`: the host's director settings | Role | stays; a `Versus` getter beside it |
| 123 | `SaveGuard.GuestSessionActive = IsGuestActive` | Role | stays: a guest never writes the save; the versus host is isolated by `SaveGuard.IsolatedWorld` at its race start |
| 124 | `MicCheck.ForcedOff(..., Role == Role.Host, ...)` | OwnsWorld | the versus guest is treated like a host (plan) |
| 125 | `PausePatches.BlockPause = IsGuestActive && Live` | OwnsWorld | `!OwnsWorld && Live` (a mirror guest cannot pause), plus "held" (start hold, remote pause: the game's own Esc must not run while held, see decisions) |
| 134 | `AvatarReceived` -> `CoopHost.OnAvatar` only on the host | SendsWorld | the guard's avatar into the host's world, mode A; no avatars in mode D |
| 151 | `GuestSchedulers.Active = IsGuestActive \|\| MirrorWorld` | OwnsWorld | `!OwnsWorld` (the M2 kill-switch is for mirror worlds only) |
| 152 | `OperatorFeed.HostActive = IsHosting && !MirrorWorld` | OwnsWorld | `OwnsWorld && Session.Active`: the threat feed is what the own-death and threat tracking read on both sides |
| 194 | `GuestMirror.Update(IsGuestActive)` | OwnsWorld | `IsGuestActive && !OwnsWorld` (`MirrorWorld` only for a mirroring mode); this one gate also fixes KeyWatch and the Assistant (finding 2) |
| 244 | guest's "connection lost" banner (`Status.Tick`) | Role | stays for the guest; in mode D the rival panel shows the link on both sides |
| 279 | `OnOtherMessage`: the host branch | Role | in mode D both roles hand versus and director messages to `VersusSide` before the role branches (plan) |
| 333 | `SyncAnomalySettings`: the host's settings follow the lobby | Role | stays; the versus settings sync the same way |
| 369 | guest banner "Host paused the game" | SendsWorld | a mirror guest watching the host's world; in mode D the remote-pause card replaces it (`IsGuestActive && !OwnsWorld`) |
| 370 | guest banner "Connection lost - reconnecting..." | Role | stays |

### Game/Mirror and Game/Modes (10)

| File:line | Use | Group | Mode D |
|---|---|---|---|
| Mirror/HostWorldSync.cs:48 | early return unless live host with `s.Host` | **split**: OwnsWorld (scan, `objects.Read`, `HasWorld`) / SendsWorld (lines 81-89: snapshot and deltas to the guest) | finding 1 |
| Mirror/Threats/ThreatActors.cs:46 | actor states to the guest | SendsWorld | off in mode D |
| Modes/Operator/OperatorHost.cs:87 | `live` needs a host | **split**: OwnsWorld (the threat tracker `threats`, `Reconcile`, the watchdog, `ReadState`, the PC read `pc`) / SendsWorld (`sender`, `threatSend`, the trips sent, `Answer` of requests) | finding 1; the watchdog then also guards the versus guest's world |
| Modes/Operator/Anomalies/AnomalyHost.cs:84 | mode E host only | SendsWorld | unchanged (anomalies off in mode D) |
| Modes/Guard/GuardHost.cs:132 | mode A host only | SendsWorld | unchanged |
| Modes/Guard/CoopHost.cs:186 | mode A host only | SendsWorld | unchanged |
| Modes/Guard/GuardGuest.cs:218 | the guard's request needs a connected guest session | Role | mode A only, unchanged |
| Modes/Operator/OperatorGuest.cs:276 | the operator's request needs a connected guest session | Role | modes E/B only, unchanged |
| Modes/Director/DirectorHost.cs:101 | mode B host only | OwnsWorld (the engine) | `DirectorHost` stays the mode B wrapper with this gate; the moved `DirectorEngine` runs in every own world of mode D, one per side, owned by `VersusSide` |
| Modes/Director/DirectorGuest.cs:129, 147, 162, 171 (4) | plays, raw plays, auto, cancel need a connected guest session | Role | mode B unchanged; in mode D the same calls go through `DeckClient` over `PeerLink`, which is "connected" for either role |

### Game/Cheats/CheatCenter.cs (7)

| Line | Use | Group | Mode D |
|---|---|---|---|
| 69 | `Enabled`: the host's session switch | Role | stays (off in mode D) |
| 86 | `LocalUser`: host = Hacker | Role | stays; a versus guest would be a hacker too, irrelevant while cheats are off; the cards do not go through `CheatCenter` (they call `CheatActions`, R72) |
| 97 | `AnomaliesOn`: mode E host | SendsWorld | unchanged (false in mode D) |
| 112 | a guest's cheat goes to the host as a request | Role | unchanged |
| 133 | the host queues cheat requests | Role | unchanged |
| 183 | the host's switch follows the lobby until its game is live | Role | unchanged |
| 276 | the host sends `CheatEvent` to the guest | SendsWorld | off in mode D (cheats off; if a card ever runs through `CheatCenter.Run`, nothing may go to the rival as a cheat event) |

### Game/UI (10)

| File:line | Use | Group | Mode D |
|---|---|---|---|
| UI/CheatView.cs:242 | "Cheats are off" text for the host | Role | unchanged |
| UI/LobbyWindow.cs:496 | the cheat switch locks while the host's game is live | Role | unchanged |
| UI/LobbyWindow.cs:532 | the mic switch locks while the host's game is live | Role | unchanged; the host's switch applies to both in mode D |
| UI/LobbyWindow.cs:612, 613, 614 (3) | "(you are the hacker / operator / director / guard)" | Role | mode D adds "(hacker vs <rival>)" for both roles |
| UI/LobbyWindow.cs:635, 640 (2) | host-only setting rows (remote actions, guard death) | Role | the `[Versus]` rows are host-only the same way, read-only for the guest |
| UI/LobbyWindow.cs:682 | "Stop hosting" / "Disconnect" | Role | unchanged |
| UI/MirrorOverlay.cs:66 | the dev overlay shows the host's send counters | SendsWorld | the "world:" summary line belongs to `OwnsWorld` if the overlay is kept for mode D (dev only) |

## Smoke runners (18, all Role)

`Game/Smoke/SmokeRunner*.cs`: 15 host scripts wait for `GameBridge.Phase == Title && s.IsHosting` before their New Game
(Anomaly.cs:52, Breather.cs:40, Building.cs:38, Cheats.cs:198, Coop.cs:49, SmokeRunner.cs:470, Director.cs:42, Guard.cs:48,
Intel.cs:36, Mirror.cs:60, Operator.cs:41, PlayerFeeds.cs:43, Soak.cs:31, Threats.cs:46, Ui.cs:38); SmokeRunner.cs:635 checks the
guest's session and save guard; Soak.cs:169 stops the guest's soak when its session ends; Steam.cs:51 checks hosting via Steam.
All are the test harness's own role (set by the command line) and stay; the `versus` smoke adds its own.

## The inverse checks (`Role == Role.Guest` / `!= Role.Guest`), for completeness

Not counted above. Mode-specific or role plumbing unless marked:

- MpSession.cs:68, 76, 86, 219, 227, 275, 380, 403: plumbing (275 is `FollowHost`, see line 270 above).
- **MpSession.cs:283** (`operatorGuest`: who sends no avatar): **changes**: in mode D neither side sends `AvatarState`.
- Plugin.cs:99 (mode B source), 133 (operator console avatar), 138, 140 (mode A host's peer-gone), 154 (`GuestInteractions`, mode A
  mirror only), 293 (the guest branch of `OnOtherMessage`, see 279): unchanged. **Plugin.cs:207** (ghosts): **changes**: no
  ghost in mode D (no avatars arrive, so it is idle; the gate keeps it explicit).
- CheatCenter.cs:70, 76, 79 (`Local`), 85, 95, 102, 136, 143, 156, 175, 204, 205, 211, 285: cheats, off in mode D, unchanged.
- **UI/CheatPanel.cs:110** ("the ghost-test guest has no wallet of the host's"): **changes** to `!OwnsWorld` if the panel is
  ever shown to a versus guest (it has its own wallet); with cheats off it is not shown.
- Modes/Director/DirectorGuest.cs:39, 104; Modes/Guard/CoopGuest.cs:107; Modes/Guard/GuardGuest.cs:127, 137;
  Modes/Operator/OperatorGuest.cs:411, 412 (already `MirrorWorld`); UI/CheatView.cs:241; UI/LobbyWindow.cs:425, 490, 526, 552,
  685: mode-specific or guest UI (settings read-only), unchanged.
