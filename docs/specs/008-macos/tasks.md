# 008-macos: Tasks

**Status**: approved; 21 of 33 tasks; the rest built but T29's tap, each waiting on a person's hand test or the CI. The Mac's app is signed with thermi's Developer ID and notarized in the CI, the preview and the release workflow. Paused on 29/11/2026 until the drags worked with a real pointer; on 02/12/2026 the owner's hand test on his Mac passed the rows it names below, and the README says thermi runs on macOS.

## Parity with Windows, on 29/11/2026 and the hand test of 02/12/2026

The first preview on a real Mac showed the overlay's drags doing nothing with a real pointer, though the CI's posted events passed them. So each row of input counts as done only once a person tried it by hand.

| Area | State |
| --- | --- |
| Sensors: SMC, HID, IOReport, with no root | done |
| `thermi-cli` and MCP | done; `preview` paints none, as on Linux |
| Overlay painting, placement, snaps, the menu bar as taskbar, full screen, Spaces | done on the CI; a drop just below the menu bar, and an overlay's picture and frame changing together at its corner as it resizes (481046a4), checked by the owner's hand at Retina on 02/12/2026, which no test pins; not yet seen on two monitors |
| Overlay gestures: drag, join, split, move, Esc, ⌘ and the wheel, Fade | drags of pills into and out of overlays checked by the owner's hand on 02/12/2026, and a drop painted before the carried pill hides (95af917e), which rests on that hand test and A8's drag; Esc, ⌘ and the wheel, and Fade wait for a person's pointer |
| A double-click opens the settings window | built; waits for a person's pointer |
| The overlay's menu, Copy as image, Undo (T17) | built; waits for a person's pointer |
| Tooltips and Busiest now (T18) | built; waits for a person's pointer |
| Sleep and wake, the watchdog, App Nap (T19) | built; waits for a person's sleep and wake |
| How thermi ends, Open at login kept, Login Items (T20) | built; waits for a person's logout and Login Items |
| The overlay and window's link (T21) | done |
| Mirror, a copy on each monitor (spec 014) | missing: a Mac offers no Mirror, and shows a file's mirrored overlay on its own monitor alone |
| The settings window in WebKit, appearance, accent, ⌘ shortcuts, traffic lights (T22 to T24) | built; the page's tests pass in WebKit; opened and used with the overlay running, checked by the owner's hand on 02/12/2026; its ⌘ shortcuts wait for a person's keyboard |
| Add to PATH, the window's fix that links `thermi-cli` as root (ADR 0037) | checked by the owner's hand with an administrator's password on 02/12/2026 |
| thermi's menu bar icon and the items' icons, with their menus (T25) | built; waits for a person's pointer |
| Hotkeys (T26) | built; waits for a person's keyboard |
| Notices (T27) | built; waits for a session with Notification Center |
| The icon's Show overlays, Hide overlays and Settings, and a reopen (spec 002's R215 to R217) | built; waits for a person's pointer |
| Spec 009's first place, from the menu bar's items | missing: the Mac answers unknown |
| The app's icon and the name "thermi", and the `.dmg` signed with the Developer ID and notarized, with its window and icons | done; the CI checks the app's icon (`ProgramIconTests`), the `.dmg`'s background and window, and its file's and volume's icons, and captures them |
| Signing and notarizing with the Developer ID (T29) | done in the CI, the preview and the release workflow; the tap's update missing |
| The Homebrew cask (T28) | built, with its `binary` stanza, as the person; installed by the CI's job |
| The updater, the hand-over and the levers (T30 to T32) | built; the release build names the Mac's channel, `<THERMI_UPDATES_FROM>macos/`, and the team, and a Mac updates itself once `THERMI_CHANNELS` lists `mac` (`docs/RELEASES.md`) |
| The release checks on the owner's Mac, with real input, Retina and two monitors (T33) | missing |

## B1. The ground

- [x] T1. ADR 0021 accepted, and the rules of `AGENTS.md` that name Windows extended to macOS: a `*.MacOS` project's files use a macOS-only API, the native calls declared by hand are listed with why, macOS's window tests run only in a session made for tests. (R9, R16)
- [x] T2. The macOS job in `.github/workflows/ci.yml`, required by `CI gate`, running Core's tests on macOS first, and the solution building `Thermi.MacOS` as nothing off macOS. (R1)
- [x] T3. The acceptance tests, written red and skipped. (all)

## B2. The sensors

- [x] T4. The recordings of the Mac mini M4 with `--raw`, at rest and under load, and of the CI's virtual machine, and their snapshots. (R8)
- [x] T5. `Thermi.Sensors.MacOS`'s readers over a recorded source: the SMC, the HID sensors, IOReport, the GPU, the Mach counters, drives, adapters, the battery, the uptime, local IP and clock. (R5)
- [x] T6. Apple silicon's names in Core's `SensorMap`, by chip family, M1 to M4, from Stats' keys and the M4's recording. (R6)
- [x] T7. The socket's server and client under launchd, with the peer check. (R7)
- [x] T8. `thermi register` and `thermi unregister`, the app's first start, which registers as they do and leaves the overlay to its agent, or from the `.dmg` runs it alone, and the agents' plists. (R1, R7, R14)

## B3. thermi-cli

- [x] T9. `Thermi.MacOS.Cli`'s `IAgentEnvironment` and `thermi-cli`, the SDK finding it, and `find-cpu-fan`'s load on the performance cores. (R2, R22)
- [x] T10. A settings file from Windows and Linux, and FPS missing on macOS. (R23)

## B4. The overlay

- [x] T11. The painter on CoreGraphics and CoreText, each monitor at its own scale, Increase contrast and Reduce motion, and `thermi preview`; and A10's row of the FPS items taking no room in what it paints. (R10, R23)
- [x] T12. The session made for tests: on the CI's runner and the test Mac's user, the screen read back through its capture. (R9)
- [x] T13. The `NSPanel` per overlay: its level, above the Dock and below menus, Spaces, full screen and Only in full screen, clicks through, no focus, and no element VoiceOver stops at. (R9)
- [x] T14. Dragging and snaps to the visible frame, the Dock's moves, monitors known by vendor, model and serial, and monitor changes; and `thermi-cli`'s monitors as the running overlay places its overlays, A9's row of the overlay on a Retina monitor. (R11, R22)
- [x] T15. The menu bar as a taskbar with no room: a snap below it, a drop on it refused, the band it keeps hiding, and "Match menu bar". (R24)
- [x] T16. The desktop gestures, ⌘ and the wheel, a pinch, and Fade near the pointer; spec 002's drag distance, ⌥, a drag taken by the system ending as Esc, the resize corner, click-through and the cursors. (R13) The drags did nothing on the owner's Mac with a real pointer until their fix; on 02/12/2026 he dragged pills into and out of overlays by hand there. An overlay takes a press only over what it draws where thermi last heard the pointer, so A8's and A22's tests press only once thermi says it heard the pointer come, and a right-click only goes on once thermi says its menu opens.
- [ ] T17. The menu, beside the overlay, with Copy as image and Open Activity Monitor, and its Undo of a gesture, which A8 takes; and the overlay's agent: Open at login, its restart and Exit thermi. (R12, R14)
- [ ] T18. The values' tooltips, a still pointer under an overlay shown again, and Busiest now: the pointer seeded from `NSEvent`'s place at start, so a click on a pill before any move takes it. (R25) Busiest now names nothing on the GPU: a Mac tells each process's GPU use only in its accelerator's statistics in IOKit, which thermi does not read yet.
- [ ] T19. Sleep and wake, the main loop's watchdog, and the second's beat: App Nap and timer coalescing held off, the tick's, the press watch's and the look's timers on the thread pool among them, with every overlay hidden too, and the service's agent not taken for background work. (R14, R26, R29) A3's row of the person's `thermi-cli` read no line in its first 5 s once on the CI, as launchd started the service, a background agent, with no log to tell why; with the service run as apps run it passes again on the test Mac. A26's two rows show thermi, so they run with a person at the test Mac or on the CI.
- [ ] T20. How thermi ends: a Quit event, logout, SSH and root; Open at login kept by `thermi register` and Undo, and Login Items' switch. (R27, R28) `thermi register` keeps Open at login, and A25's row of a register again runs.
- [x] T21. The link between the overlay and the window, over a socket only the person opens. (R31)

## B5. The settings window

- [x] T22. The window's process with WKWebView, opened every way, a faded overlay's double-click among them, which A8 takes, with its previews painted by CoreGraphics, and the page's Playwright tests on WebKit in the macOS job. (R17) The app opened from the Finder while an overlay runs then opens the window, as the first start now only leaves the overlay to its agent and ends.
- [ ] T23. The Mac's appearance, accent, contrast and Reduce motion, the overlay's mark in the accent, Open at login, the Mac's words, and macOS's fixes, the overlay's start and the notifications among them, in every translation. (R18) The hotkeys' texts that name Win, Ctrl and Alt wait for the Mac's rules of T26, "Open Activity Monitor" and Busiest now's for the overlay's menu of T17 and tooltips of T18, which take the Mac's words from Core as the window does, and macOS asking for the notifications at all for T27.
- [ ] T24. The window as a Mac's: its traffic lights, zoom, full screen and tiling, its first place, the Dock, ⌘-Tab and its own menu bar, ⌘Q, its level while in front, and ⌘ in the shortcuts and fields. (R30) Its place for each setup of monitors remains: it opens at its first place each time. The overlay it edits rises above it even where it would cover the title bar's buttons.

## B6. Menu bar, hotkeys and notices

- [ ] T25. thermi's icon and the items' tray icons as menu bar items, with their menus: the template icon, its VoiceOver name, a click that shows hidden overlays, Control-F8, and an item's click opening its overlay's menu; one host for thermi's menu and an overlay's; and `thermi show`, `thermi hide` and the app opened again, which go to the overlay that runs (A35). (R19) Its clicks and menus wait for a person's check with real input.
- [ ] T26. The hotkeys through Carbon's hot keys, and Core's rules of the Mac's combinations. (R20) The window hears which hotkeys the overlay holds, and has them rest while its field takes keys, over their link (ca382d12); A16's step for the rest runs on the CI's session alone.
- [ ] T27. The notices through UserNotifications, spec 002's and the window's failure among them: a click running the first button, a notice going with its subject, Notify me waiting out full screen, and notifications declined. (R21)

## B7. Packing and updates

- [x] T28. The app bundle, signed with the hardened runtime, the `.dmg` and the Homebrew cask, built and opened in the CI. (R1, R16) The `.dmg`, signed with the Developer ID, the hardened runtime and `com.apple.security.cs.allow-jit` alone, is built, opened and each program started from it in the CI by `scripts/macos-app.ps1`; the cask, written by `scripts/updates.ps1 cask`, is installed quarantined, reinstalled with Open at login off, which stays off as `thermi unregister` keeps it beside the settings, and uninstalled.
- [ ] T29. The release workflow's signing and notarizing with the owner's Developer ID, and the tap's update. (R1, R4) The signing and notarizing are built, as `docs/RELEASES.md` says, and proven by the CI's `.dmg` job, which Gatekeeper accepts. thermi's tap does not exist yet, which is the owner's call, so the README offers the `.dmg` alone until it does.
- [ ] T30. The service's updater: the manifest's Mac app, the code signature's team ID and notarization, the swap and going back. (R3) Built as `docs/adr/0036-mac-updates-that-go-back.md` says, with Windows' watchdog and probation; a build signed ad hoc refuses every app with why. A37 and A39 run now: the probe, and the swap, the way back and the probation on apps of the test's own. A18 runs once T29 names the team in the release build as `ThermiUpdatesTeam`, staples the ticket and packs the rows' apps; About's line for an app the person cannot write is Core's, which `AboutOnAMacSaysWhatItsAppIs` proves.
- [x] T31. The hand-over to a new version right after the swap, from every window of thermi's, one opened from the Finder too, which `thermi unregister` also ends; and About's check and Restart to update. (R1, R3) The service swaps the app as soon as a version passes and records it as `Installed` in `update/state.json`; a process tells the app swapped in under it by its program's inode. The overlay hands over as soon as no window is open and no drag or gesture is under way, with no wait for the person to leave (R3): launchd's agent through `launchctl kickstart -k`, a shell's by starting the program in place as it ends. The window ends as it closes, and its About checks by the app's own service, offers Restart to update while it runs from an app swapped away, and says why an app the person cannot replace takes no update. The settings page and thermi's own assemblies are in memory from the start; a part of .NET's own that a process first needs after the swap comes from the new app's, until it hands over. An overlay whose app went to the Trash goes on and starts nothing (A42), and About's line for an app the person cannot write is tested on a build with a test channel, which `scripts/check.ps1` builds beside the tests' own and measures too (A43).
- [x] T32. The levers on the Mac's app. (R4)
- [ ] T33. The macOS release checks run on the test Mac, with real captures of the overlay, the macOS tests among them, whose Retina and two-monitor rows pass there alone. (R1, R3, R10, R11, R12, R13, R14, R15, R17, R18, R19, R22, R24, R25, R26, R27, R30)
