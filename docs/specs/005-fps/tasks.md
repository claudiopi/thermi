# 005-fps: Tasks

**Status**: approved again for Only while playing and the marked apps (R16 to R21); progress 8 of 9; B4 is spec 007's. How R1 to R15 were built is in git's history.

## B1. Core and Windows

- [x] T1. The settings `fpsAnyApp` and `fpsApps`, their rules, edits and undo (R17, R20, R21).
- [x] T2. `FrontGame` ranks known games, marked apps and the rest, with `FrontWindow`, `AppName` and `GameChoice` (R16, R17, R18).
- [x] T3. `GameLibraries` in Core, and Windows' `KnownGames` from Game Bar's store (R16).
- [x] T4. Windows' `FrontApp` names each app and says whether it is a game, and `SystemFeed` passes the settings (R16, R18).
- [x] T5. The overlay of FPS alone and the edges its place holds (R19).

## B2. The window

- [x] T6. The bridge's `RunningApps`, which `IWindowHost` answers on Windows from the shown windows (R20).
- [x] T7. The switch and the marked apps in the FPS items' options (R20).

## B3. Agents

- [x] T8. `thermi-cli apps` and its schema, and the edits in `docs/agents/README.md` (R21).

## B4. Linux

- [ ] T9. Linux's `FrontApp` and running apps (R16, R18). Done: `FrontApp`, in spec 007. Left: the running apps, under Open.

## Open

- **Linux's running apps**: `IWindowHost.RunningApps` and `IAgentEnvironment.RunningApps` answer none on Linux, so the window's list of apps to mark and `thermi-cli apps` are empty there; Windows' come from `RunningApps.List`. Linux's would come from the windows the overlay's desktop tells, asked on the session's bus as its game is. Done when both list them and T9 is checked.
- **Accept ADR 0014 once its comparison holds**: `docs/adr/0014-frames-from-etw.md` is still proposed; done when the release check "FPS against Zwift and PresentMon" in `docs/RELEASES.md` passes and the ADR says accepted.
