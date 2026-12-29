# Thermi.Linux.Tests

The tests that need Linux: `src/Thermi.Sensors.Linux` on recorded trees of `/sys` and `/proc`, its socket, `thermi-cli` from bash, zsh and fish, and `src/Thermi.Linux`'s overlay and window against a headless GNOME Shell, KWin, Sway and an X11 desktop. Core's behavior is tested in `tests/Thermi.Tests`; these check what Linux itself does to thermi.

Run them on Linux with `pwsh scripts/check.ps1 -Part Linux`, or some with `pwsh scripts/test.ps1 --project tests/Thermi.Linux.Tests --filter-method "*Name*"`. They need what the Linux tests' job of `.github/workflows/ci.yml` installs, the desktops, shells and tools, plus Docker for the containers and a lingering user (`loginctl enable-linger`). The containers reach no network: they boot from an image of each distribution that `Prepared.cs` makes once from its mirrors, with every package a test installs, and Docker keeps, as the CI's cache does across runs.

They never touch the person's desktop: each compositor and process a test starts goes through `OwnSession`, which gives it a home, a runtime folder, Wayland and X11 displays and a D-Bus session bus of the test's own, over an environment cleared of the person's; a repo rule holds it. The one thing of theirs a test uses is their systemd user manager: `UserUnits` asks it for a scope, `thermi-tests-<pid>-<guid>`, to run a manager of the test's own in, which loads only the test's units, logs nowhere, as a user manager can log to no console but `/dev/console` and the person's journal is theirs, and stops with it; a run that died leaves its scope, which the next run stops. A run started in a logind session, as over SSH, also has it start each process in a scope of its own, out of that session, where thermi would take `thermi-cli` for an agent from elsewhere if the session is remote; the person's journal then notes each scope's start. What needs other users, systemd or a package's install runs in a clean container of the distribution, through `Container`, which reaches no network; the image it boots from, which `Prepared` makes once, fetches from the mirrors `Mirrors` picks, the first that answers. Each session's thermi reads a socket of the test's own, which `THERMI_SENSORS_SOCKET` names: unprivileged namespaces, which could hide the service's socket, are off on Ubuntu, so on a PC with thermi installed the service would serve the tests its own readings.

| Folder | What lives there |
| --- | --- |
| `Acceptance` | The tests spec 006's acceptance steps name, spec 007's for the layer in the packages, spec 015's for the busiest processes, and spec 017's for the updates switch. |
| `Coverage` | The shim that gives every process of the tests, units and what a compositor starts too, the tests' session, which coverage's lock needs. |
| `Desktops` | A headless desktop of the test's own, and what a person and the desktop do on it. |
| `Desktops/Surfaces` | What a desktop off GNOME changes under a running overlay: a panel that starts later, a window gone full screen, a panel raised over it, the window manager's close, and overlays hidden and shown often; the overlay's menu there as GTK draws it; KDE Plasma's panel, what it holds and the colour it is painted in; and the room a compositor's answers to the panels' probe say they keep. |
| `Desktops/X11` | The X servers the desktops run on, Xvfb and Xorg on its dummy driver, Xfce's desktop, and the pixel that tells when its screen shows what was drawn. |
| `Frames` | thermi's Vulkan layer in a game of the tests' own, `presenter.c`, on Mesa's software driver, clients of the frames' socket that are no layer, and the game in front that the overlay and `thermi-cli` read on each compositor of the tests' own, or from what a real compositor's socket answered, served again. |
| `Gnome` | What thermi's GNOME Shell extension takes from the session's bus and the pointer, with a stand-in for thermi. |
| `Hotkeys` | That every key a hotkey takes has its name on the Linux desktops, what a desktop off GNOME gives of them, and that a portal's answer goes on on the GLib main loop. |
| `Processes` | The busiest processes' page's reads and ends on the real kernel, of a process of the test's own, and the start on Linux of `tests/Shared/Spinner.cs`, a program of the test's own that spins a core; and `OwnPrograms.cs`, which makes the scripts and the copies of programs that tests run. |
| `Readers` | The service's readers over trees made for hardware the recorded PCs lack. |
| `Scripts` | The CI's plan, and what `channel-sync.ps1` sends up, on Linux, where their jobs run them. |
| `Tray` | What thermi's tray icons take from the session's bus, with a tray of the test's own. |
| `Window` | What the settings window asks of the person's session on its own: starting at sign-in, the desktop's look from its portal, and starting and ending the overlay; and what it serves the page, its own files on its own origin and nothing else. |

Entry points worth knowing:

- `SensorFeed.cs` serves a recorded tree through the real `thermi-sensors`, as the person's own service, or one second of it over and over, so a screen holds still.
- `Desktops/Scene.cs` shows thermi above a window and a panel, with the screen before and after.
- `tests/Shared/Traced.cs` names the events thermi writes under `--trace`, which the tests wait for; it, a running program's lines and the bounds of a wait are shared with the macOS tests.
- The contract's schema check is `tests/Thermi.Tests/Contract/SchemaCheck.cs`, shared rather than copied.

Every test waits for what it waits on to say so, a line, a bus name or a traced event, never for a time: it arms the wait before what makes it happen. A wait that never ends would hang the run, so each is bounded (`tests/Shared/Bound.cs`): a helper's wait runs out first and says what it waited for and the program's last lines on stderr, and each test's `Timeout` ends the rest.

A test never runs a file it wrote itself: Linux runs none that is open to write, and a process another test starts at that moment holds it open a little longer. `Processes/OwnPrograms.cs` makes a script as a link to `Processes/stand-in.sh`, and has `cp` copy a program; what a package holds, `tar` writes. A repo rule holds it for scripts and the build's programs copied, and review for the rest.

A session's bus starts only the D-Bus services a test needs, the settings' store and the accessibility bus, and what a desktop asks with `OwnSession.Activates`, never the file monitors, calendars, accounts and portals a desktop's own starts: each holds inotify instances, of which a user has 128 by default, most taken by their own desktop, and several sessions run at once. For the same reason the Shell's `ibus-daemon` is a stand-in that ends at once.
