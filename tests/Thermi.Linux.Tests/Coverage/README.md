# Coverage

Why the tests' systemd units run thermi with `libsamesession.so` preloaded, which the build makes from `samesession.c`.

The Linux tests measure coverage with coverlet, which writes each measured process's hits into one file as the process ends. Only one process may write that file at a time. coverlet serialises the writes in two steps:

| Step | Scope | How long a process waits |
| --- | --- | --- |
| A named mutex | One session: .NET scopes a name without `Global\` by `getsid` | As long as it takes |
| A lock file beside the hits | Every process | 25 tries, 20 ms apart, then it throws in `ProcessExit` |

systemd gives each unit a session of its own, so a thermi the tests' user manager runs (`Desktops/UserUnits.cs`) meets the tests' own processes only at the lock file. One slow write there made a `thermi preview` of a test end with "Failed to acquire lock file", now and then.

The shim answers `getsid` with the tests' session, which `UserUnits` hands every unit in `THERMI_TESTS_SESSION`, so the units' writes queue at the same mutex as the tests'. It changes nothing else.

Delete this folder, its target in `Thermi.Linux.Tests.csproj` and the variables `UserUnits` sets once coverlet waits for its lock file as long as it waits for its mutex, or names the mutex `Global\`.
