# Thermi.Windows.Tests

The tests that need Windows: real named pipes, real windows, the painter, the settings file shared by two processes, the tray and the settings window's C# side. Core's behavior is tested in `tests/Thermi.Tests`; these check what Windows itself does to thermi.

They never touch the user's PC. Windows go on a desktop of the test's own (`TestWindows.OnOwnDesktop`), and every process a test starts goes through `DesktopProcess` to such a desktop, so nothing shows on the user's screen; a repo rule holds both. Files go under the test's output (`SettingsFolder.cs`), a registry key of a test's own under `HKCU\Software\thermi-tests`, deleted when it ends, tray icons to a fake notification area (`FakeTray.cs`), logs to a `ListLogger`. They need no admin rights and run on a fake clock, except `FullLoadTests`, which loads the CPU for real and so runs last, alone.

| Folder | What lives there |
| --- | --- |
| `Overlay` | The overlay host and its windows, drags, menus, the settings file and the sensor client, over a pipe of the test's own. |
| `Sensors` | `src/Thermi.Sensors.Windows`: the pipe server, the service, a device that stalls, the command line, on recorded sensors. |
| `Sensors/Frames` | The service's frames: the trace's life, and the processes that present, held while they run. |
| `Sensors/Children` | A sensor host and its CPU's and GPUs' processes, this assembly again: the host on a recording's devices, and children that write its CPU or its GPUs, die or fall silent only as their test signals, or are held as a game starves them. |
| `Sensors/Gpus` | What NVIDIA's power topology leaves out of the GPUs' process, and the library's NVIDIA loop it stops. |
| `Sensors/Reading` | What the service makes of what LibreHardwareMonitor reads: the units it sends, and the ids, 0.9.6's for each sensor it had, replayed from recordings through fakes of the library's devices. |
| `Games` | Which programs Windows knows as games, from a store of the test's own laid out as Game Bar's. |
| `OnTop` | Staying above the taskbar while another process raises its windows. |
| `Window` | The settings window's process, editor, undo and fan finder, and a window on a test's settings file. |
| `Window/Oracle` | The fans the oracle's real bridge answers from. |
| `Archives` | A history written from the recorded snapshots over ten days, which the window's tests and the oracle's history calls read, linked into `tests/Thermi.Tests` too. |
| `Updates` | The updater, the watchdog's switch, a machine install, on a folder of the test's own, and a start beside the overlay before. |
| `Updates/Catalog` | A release's files and its `thermi.cat`, byte for byte, for the catalog's check. |
| `Driver` | Installing the driver from the window. |
| `Logging` | The overlay's and the window's logs, and a child process that ends on a failure, which they log. |
| `Reports` | What a report takes of Windows' own: the administrator's copy of the dumps, run in both PowerShells, the PC's log folder and the real Application log. |
| `Processes` | `DesktopProcess`, which starts a process on the test's desktop, unelevated when asked: WebView2 in an elevated process, as on a GitHub runner, starts its browser on the user's desktop instead. |
| `Scripts` | The repo's own scripts' rules, as the ratchet's on a raise of its baseline, on a git repository of the test's own, the notices' on packages of the test's own, the jobs the CI's plan runs for a pull request's files, the coverage floors the CI's dashboard holds, and the runs it reruns for want of a runner, from runs GitHub answered for in `Runs`. |
| `Acceptance` | The tests a spec's acceptance steps name. |

Entry points worth knowing:

- `TestWindows.cs`: the test's own desktop, and the check that nothing reached the user's.
- `HostRun.cs`: runs an `OverlayHost` one test at a time, pumping its messages on a recorded snapshot.
- `TestRecordings.cs`: reads a recording, shared with `tests/Thermi.Tests`.

`pwsh scripts/check.ps1` runs them in steps of their own, those that run in parallel (`-Part Windows`) and those that run alone (`-Part WindowsAlone`), and shows how much of thermi and thermi-sensors they run, with no gate. `pwsh scripts/test.ps1 --project tests/Thermi.Windows.Tests --filter-method "*Name*"` runs some of them.
