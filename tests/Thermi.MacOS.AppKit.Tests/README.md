# Thermi.MacOS.AppKit.Tests

The tests that run thermi's own AppKit code inside their process, for what only that process can show: the GC handles that .NET's bindings for macOS leave behind as thermi reads and paints each second. Everything thermi shows on the screen is tested in `tests/Thermi.MacOS.Tests`, which runs thermi as a program of its own.

The project is an app of .NET for macOS, and the program in its bundle is xunit's runner. It links the files of `src/Thermi.MacOS` it tests, because no project can reference an app. It builds only on a Mac with Xcode. On any other OS it is an empty project, as `src/Thermi.MacOS` is.

Run it on a Mac with `pwsh scripts/check.ps1 -Part MacOS`, which builds it, counts its cases in its own entry of `tests/test-count.json`, and runs it. For a quicker run, build it in Release and start the program inside its `.app` under `bin`, which takes xunit's own options. Nothing here shows a window, but AppKit must see a monitor, so it runs as a person signed in at the screen, or in a session of the CI's. Its coverage is not measured: `tests/Thermi.MacOS.Tests` measures the Mac app's.

| Folder | What lives there |
| --- | --- |
| `.` | The tests, and `GcHandles.cs`, which reads the GC handles from the runtime's own events. |
