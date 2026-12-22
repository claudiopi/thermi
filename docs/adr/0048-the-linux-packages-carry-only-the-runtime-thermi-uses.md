# 0048. The Linux packages carry only the runtime thermi uses

**Status**: Proposed

## Context

A Linux package of thermi is self-contained, so no distribution must ship .NET (ADR 0019). In 0.12.0 that made `thermi_amd64.deb` 41.6 MB to download and 96 MB installed in `/usr/lib/thermi`, nearly all of it .NET's whole runtime: XML, data sets, LINQ expressions, Visual Basic's runtime and the rest, which thermi never calls, and the libraries a debugger and a crash dump need. A tester who builds a distribution that runs from RAM asked why; a small distribution, a Chromebook's Linux and a first download all pay for it.

Both programs run from one folder, `/usr/lib/thermi`: `thermi`, with `thermi-cli`, and `thermi-sensors` (ADR 0023). Each was published apart into it, so each brought the whole runtime and the second publish wrote over the first's same files.

## Decision

- **One trimmed publish makes the folder.** `Thermi.Linux` references `Thermi.Sensors.Linux` and roots its assembly, so .NET's trimmer keeps what either program reaches and drops the rest, and `thermi-sensors` comes with its own launcher and runtime settings beside thermi's. Measured on amd64, with what the next point leaves out: 29 MB installed instead of 96, and on arm64 28 instead of 102.
- **What thermi runs is trim-safe, as the compiler checks.** The trim analyzer runs on every build of the projects in that folder, `Thermi.Core`, `Thermi.App`, `Thermi.Cli`, `Thermi.Linux` and `Thermi.Sensors.Linux`, and a warning fails it as any other does. JSON goes through the source-generated contexts, never reflection, which the trimmed runtime turns off.
- **The runtime's debugging libraries stay out.** `libmscordbi.so` and `libmscordaccore.so`, which a debugger and a dump need, `createdump`, the GCs a setting swaps in, `libclrgc.so` and `libclrgcexp.so`, and `libcoreclrtraceptprovider.so`, LTTng's tracing. A crash still leaves systemd-coredump its core, which `dotnet-dump` reads with the runtime's libraries from Microsoft's symbol server.
- **The `.deb` and the `.rpm` are compressed with xz**, which dpkg and rpm have read for over a decade: a tenth smaller than gzip for the same files, as nfpm packs them. The tarball stays a `.tar.gz`, whose name the README's links, the AUR's `PKGBUILD` and a rollback's packing read.
- **A test holds the size.** The packages' tests fail when a `.deb` or `.rpm`, or the folder it installs, grows past its budget, so a package that brings back what trimming dropped is seen in its PR.

## Rejected

- **The distribution's .NET**: Debian 13 ships none, and an Ubuntu LTS has the versions of its own day, so thermi would follow theirs, or bring Microsoft's repository with it.
- **Native AOT**: each program would carry a runtime of its own, three with `thermi-cli`, and what GirCore and the MCP SDK do under it is unproven; trimming gets most of the gain with the same runtime every test runs.
- **Each program trimmed into a folder of its own**: two copies of the runtime, and every path of the units, the rules and the policies moves.

## Consequences

- The `.deb` of `thermi` goes from 41.6 MB to 10.5 on amd64, and from 39.4 to 9.7 on arm64; `thermi-sensors`' likewise.
- A new use of reflection in the shared projects fails the build on every OS, not only on Linux: a type serialized must be in a context, and a type reached by name must say so with its annotations.
- Tests run thermi untrimmed; the packages' tests and the release checks run the trimmed folder, so a path only reflection reached and no analyzer saw shows there. The MCP SDK was one: it reads each tool's parameters through JSON's reflection where its options hold no context for their types, which no analyzer warns of, so `thermi-cli mcp` gives it a context of thermi's own, and the packages' tests start it.
- Trimming drops the code .NET ships compiled ahead: `System.Private.CoreLib.dll` goes from 15.6 MB to 3.1, and the JIT compiles what thermi runs of it. Measured on a busy 24-core PC, 0.12.0's service beside 0.12.1-beta.242's, each started by hand as the person, so its megabytes compare with the other's and not with the installed service's budget:

  | The service | 0.12.0 | Trimmed |
  | --- | --- | --- |
  | Its socket appears, in three starts | after 58 to 129 ms | after 150 to 186 ms |
  | Anonymous memory after 3 hours | 43 MB | 54 MB |
  | All its private memory after 3 hours | 84 MB | 84 MB |

  The JIT is the likely cause of the 11 MB, not a proven one, and the gap varies by run: in this one it was 7 MB within 3 minutes and 11 after a step in minute 105, and in another, of 6 minutes, about 1. The overlay's and the window's starts were not measured.
- Attaching a debugger to an installed thermi needs those libraries put back by hand.
