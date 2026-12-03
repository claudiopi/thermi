# Thermi.MacOS.Tests

The tests that need macOS: `src/Thermi.Sensors.MacOS` on recordings of what a Mac's IOKit answered, its socket and the person's LaunchAgents, `thermi-cli` from zsh, bash and SSH, and `src/Thermi.MacOS`'s overlay, menu bar items and window on the Mac's own screen. Core's behavior is tested in `tests/Thermi.Tests`; these check what macOS itself does to thermi.

A step of spec 008 that cannot pass yet is skipped with the task it waits on. In `tests/Thermi.MacOS.Tests/Acceptance/PackageTests.Updates.cs`, A18's rows wait for the Developer ID's signed and notarized apps (T29), or About's line (T31), and A19 for the hand-over at the quiet moment (T31). A test whose last part cannot run yet checks the rest, then skips saying why, as for thermi's item in the menu bar (T25).

Run them on a Mac with `pwsh scripts/check.ps1 -Part MacOS`, in a session made for tests (below), or some with `pwsh scripts/test.ps1 --project tests/Thermi.MacOS.Tests --filter-method "*Name*"`.

Each process a test starts goes through `OwnSession`, which gives it a home and a temporary folder of the test's own over an environment cleared of the person's; a repo rule holds it. Each session's thermi and `thermi-cli` read a socket of the test's own, which `THERMI_SENSORS_SOCKET` names, at a short path: a Mac takes a socket's path of at most 104 bytes.

A Mac has one screen and one launchd for its user, which no session of a test's own holds apart, as a Linux compositor or a Windows desktop does. So what shows thermi, drives the pointer or loads an agent runs only in a session made for tests, `OwnSession.OnScreen()`: the CI's macOS runner and the test Mac's user of its own set `THERMI_TEST_SESSION` to their user's name; anywhere else such a test skips, and on the CI it fails, so a job never passes on skips. In a login over SSH, as the test Mac is often reached, every process a test starts stays in that login, where `thermi-cli` only reads, so a test of its writes takes `OwnSession.AtTheMac()`, which skips there and fails on the CI. A plain `OwnSession` starts only what `PlainSession` lets it, programs that start no other they are told to: a shell, ssh or `osascript` would show or load as surely as thermi or `launchctl`. The rows that need a Retina monitor or a second one, which the CI's runner lacks, pass on the test Mac (`docs/RELEASES.md`). The tests run one at a time, as they share the Mac's one screen, keyboard, Dock and launchd, and each puts back the preferences and the monitors it changed.

| Folder | What lives there |
| --- | --- |
| `Acceptance` | The tests spec 008's acceptance steps name. |
| `Desktop` | The Mac's screen, pointer, keyboard, menus, notifications and launchd, as a session made for tests drives and reads them. |

Entry points worth knowing:

- `SensorFeed.cs` serves a recording through the real `thermi-sensors`, or its first second over and over, so the screen matches the preview of that second's snapshot; `Raw.cs` changes a copy of one as another Mac would differ.
- `Desktop/TestMac.cs` is a session made for tests with the service, thermi under `--trace`, `thermi preview` and the monitors as AppKit tells them.
- `tests/Shared/Traced.cs` names the events thermi writes under `--trace`, which the tests wait for, as on Linux.

The screen is read through `screencapture` and drawn on through osascript's JavaScript, which posts CoreGraphics' events and reads notifications through System Events, which finds no menu of thermi's: thermi's trace tells when one opens and closes, and the keys choose in it; a session made for tests lets osascript use the accessibility and the screen's recording. Where `THERMI_TEST_CAPTURES` names a folder, each screen and picture a test takes, and thermi's logs, go there too, for a person to see; the CI uploads them as `mac-captures`. A11 checks the app `scripts/macos-app.ps1` packed only where `THERMI_TEST_TEAM` names the Developer ID team it was signed by, as the CI's `.dmg` job does where the repository's secrets reach it; anywhere else it skips. Every wait is for what it waits on to say so, and bounded (`tests/Shared/Bound.cs`); only launchd's agents, Launch Services' apps, a button of the settings window's page to click, thermi's items in the menu bar, the Dock's windows after Mission Control, and the window a press on an overlay would reach, which the window server sets a moment after thermi said its overlay takes the pointer, each looked at once a second of thermi's, and a notification and macOS's question before it, every quarter of a second, which tell a test of nothing, are looked at again until they are there. The notifications' tests skip where Notification Center does not run, as on the CI's runner, so a person runs them on the test Mac.
