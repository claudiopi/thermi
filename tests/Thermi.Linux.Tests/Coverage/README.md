# Coverage

Why every process of the Linux tests runs with `libsamesession.so` preloaded, which the build makes from `samesession.c`.

The Linux tests measure coverage with coverlet, which writes each measured process's hits into one file as the process ends. Only one process may write that file at a time. coverlet serialises the writes in two steps:

| Step | Scope | How long a process waits |
| --- | --- | --- |
| A named mutex | One session: .NET scopes a name without `Global\` by `getsid` | As long as it takes |
| A lock file beside the hits | Every process | 25 tries, 20 ms apart, then it throws as the process exits |

systemd gives each unit a session of its own, and a compositor each program it starts, as Sway's `exec` does. So a thermi the tests' user manager runs (`UserUnits`), or that a desktop of the tests starts, met the tests' own processes only at the lock file. One slow write there made a `thermi preview` of a test end with "Failed to acquire lock file", now and then.

The shim answers `getsid` with the tests' session, which `SameSession` gives every process `OwnSession` starts and every unit of `UserUnits`, so all their writes queue at the same mutex. It changes every named mutex of theirs alike: thermi's settings' `Local\` mutex too, which in a real session a unit's thermi and a terminal's `thermi-cli` do not share.

Written against coverlet 10.1.1. Delete this folder, its target in `Thermi.Linux.Tests.csproj` and `SameSession`'s variables in `OwnSession` and `UserUnits` once coverlet waits for its lock file as long as it waits for its mutex, or names the mutex `Global\`.
