# Docs

- `plan.md`: architecture and the build plan, chunk by chunk.
- `decisions.md`: every design decision with its reason (the `R<number>` entries quoted in code comments).
- `playtests.md`: automatic smoke results per version and the human test checklists per mode.
- `building-survey.md`: what the game world contains, measured in the running game, for the operator cameras.
- `mode-d-switch-list.md`: how the host/guest checks were split for mode D (two own worlds).
- `release/known-issues.md`: the honest list of what is and is not tested.

These documents were written during development of a then-private project and are kept as they were. Some of them refer to
working notes that are **not part of this public repository**:

- `docs/code-map.md`: notes on the game's code (where the mod hooks it). Left out because it quotes the game's code too
  closely; the mod's own patches in `src/WTTG2MP/Game/Patches` name every game type and method they hook.
- `docs/reviews/*`: internal code reviews.
- `docs/questions-*.md`: design questions for the owner; the answers are recorded in `decisions.md`.
- The project's rules file for the coding assistant (`CLAUDE.md`); its rules are summed up below.

Rules for every change: no game code, decompiled sources, game DLLs or game assets in this repository; game types are
referenced by name only; no personal names or user-profile paths in committed files; the game install is never modified
except to install BepInEx and the mod.
