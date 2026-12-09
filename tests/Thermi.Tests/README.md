# Thermi.Tests

Behavior tests for `src/Thermi.Core`, for what `src/Thermi.App` decides as a host drives it, for `thermi-cli`'s commands and MCP server in `src/Thermi.Cli`, for the levers of `src/Thermi.Releases` and the records of `src/Thermi.Client`, and the repo rules. They run on Windows, Linux and macOS, without hardware or admin rights: recorded sensor data goes in, and what the overlay, the window or an agent would show comes out.

Run them with `pwsh scripts/check.ps1`, or some of them with `pwsh scripts/test.ps1 --project tests/Thermi.Tests --filter-method "*Name*"`.

| Folder | What lives there |
| --- | --- |
| `Recordings` | Snapshots from real PCs, made with `thermi-sensors --dump`, named by CPU and GPU; `Trees` holds Linux's recorded files and `Mac` what a Mac's IOKit answered, each beside the snapshots its replay makes; `Desktops` what a compositor's IPC socket answered of its windows, which the Linux tests serve again; the MacBook Air M1's is made from the Mac mini's, with an M1's keys, DVFS tables in hertz and GPU, no fan and a battery; `Reports` the event log's, the journal's and the cores' answers a report reads, and a log of made-up names with what a report makes of it. `Processes` holds two listings of the processes a second apart on each OS, each with its parents, while a program of the recorder's own spun one core, cut to the programs the tests name and with each user's folder made one of the system's; `thermi-cli record-processes` makes them, spinning the core itself, in the shape Core's `RecordedProcesses` writes and the tests read back. A `.jsonl` file is a series, one snapshot a second. A new recording is how a sensor bug is reproduced. |
| `Configs` | Settings files as each version wrote them, and as Linux writes them, so every version and OS keeps reading. |
| `Golden` | The pipe's lines byte for byte, as the service writes them. |
| `Acceptance` | The tests a spec's acceptance steps name. |
| `Agents` | The rig that runs `thermi-cli`'s commands, as a host runs them, and an MCP session, on a settings file and a recorded service of the test's own. |
| `Bridge` | The page's bridge, through its real wire. |
| `Logging` | What the overlay and the window write on the standard error with `--trace`, where a test reads it. |
| `Contract` | The agents' contract: every answer against its schema, and schema 1 as it shipped. |
| `Sensors` | What the sensors' names say on a Mac, each Apple chip family's SMC keys, the rates Linux's and the Mac's services count from counters that only grow, and where a host puts its GPUs' sensors. |
| `Rules` | The rules of `AGENTS.md` that no compiler checks: sizes, comments, paths, names in docs, specs, undo. |
| `Fans` | What the fan service keeps in `fans.json` across its runs, and what a held mark writes back on Linux. |

Entry points worth knowing:

- `TestFiles.cs` reads a series and finds the repo's root; a single snapshot is read with `tests/Thermi.Windows.Tests/TestRecordings.cs`, and a settings file of the test's own is `tests/Thermi.Windows.Tests/SettingsFolder.cs`, both shared rather than copied.
- `Rules/RepoRulesTests.cs` is where a new repo rule gets its check.

Name a test after the behavior it proves, as it reads in a spec's acceptance steps.
