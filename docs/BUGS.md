# Bugs

How a bug goes from a report to a fix on your PC, for people and agents alike. Bug fixes need no spec: the red test is the contract.

1. **Report.** An issue from the bug template (`.github/ISSUE_TEMPLATE/bug.yml`): thermi's version, Windows' version, the Linux distribution and desktop or macOS's version, the hardware, what was expected and what was seen, a screenshot, what the sensors read, and the zip `thermi-cli report` writes. On Windows the sensors' reading is `thermi-sensors --dump` as administrator and not; on Linux, `thermi-sensors --tree` with `sudo` and without, which copies the kernel's files the service reads; on a Mac, `thermi-sensors --raw`, which records what the SMC, the HID sensors, IOReport and the rest answered, as the person. Security bugs go privately, as `SECURITY.md` says.

   The zip holds thermi's logs, the event log's or the journal's lines of thermi's, `status`, a snapshot, the settings and the versions, with every name, address and Wi-Fi replaced (`docs/agents/README.md`). Two things are the person's choice, never asked for by default: `--keep-names`, which leaves the names in, and on Linux `--dumps`, which adds thermi's cores, the memory of its processes as they crashed. On Windows no report holds the service's dumps, which only an administrator reads: when a crash needs them, the person runs the command `report` prints on stderr, the same as the answer's `copyDumps`, in PowerShell as administrator, and may attach the folder it makes, which holds the service's memory as it crashed with no name replaced, as the answer's `dumpsHold` says: that too is the person's choice.
2. **Triage.** A person or an agent gives it the labels below, and asks for whatever the report lacks.
3. **Reproduce.** The dump becomes a recording in `tests/Thermi.Tests/Recordings`, a Linux tree one in `tests/Thermi.Tests/Recordings/Trees`, and a Mac's raw recording one in `tests/Thermi.Tests/Recordings/Mac`, which the tests replay through the service's own readers, with anything personal taken out, such as a device's serial. The first commit is a test at the edge that fails on it: a new row when the behavior already has its test.
4. **Fix.** On a branch `fix/<issue>-<slug>`, then the loop of `AGENTS.md`: the comment-trimmer, `pwsh scripts/check.ps1`, the reviewer. The PR says `Fixes #<issue>` and what the person will see once it ships.
5. **Verify.** A person checks the fix on an installed build before it merges, and the release notes name it.

| Label | Means |
| --- | --- |
| `bug` | Something thermi does wrong. The template sets it. |
| `severity: crash` | thermi, the window or the service ends or hangs. |
| `severity: wrong value` | A value is wrong, missing, or old but shown as live. |
| `severity: cosmetic` | It looks wrong, and nothing else is. |
| `area: overlay`, `area: window`, `area: sensors`, `area: fps`, `area: agents`, `area: updates`, `area: install` | Where it lives. |
