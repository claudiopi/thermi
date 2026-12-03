# 0024. Network logons read the sensors; changes stay at the PC

**Status**: Accepted

## Context

thermi is for people whose agents run for hours, and many reach the PC those agents run on from another one: an agent on a laptop runs `ssh pc "thermi-cli mcp"`, or `thermi-cli read`, to see how hot the box is. Linux and the Mac already answer there (ADR 0019, ADR 0021). Windows reads nothing: ADR 0003's pipe lets local interactive users read and denies NETWORK, so `thermi-cli` over SSH finds no service.

Windows tells a logon's kind by a group in its token. That group decides who the pipe lets in:

| Logon | Made by | Token holds | Reads today |
| --- | --- | --- | --- |
| At the PC, or over Remote Desktop | the person, with their password | INTERACTIVE | yes |
| SSH, WinRM, PsExec, SMB | a client that proved the account's password or key; SSH's key logon is an S4U logon of sshd's, as SYSTEM | NETWORK | no, NETWORK is denied, even for administrators |
| A scheduled task | Task Scheduler, with the password kept or as S4U | BATCH | administrators only |
| A service | the service manager | SERVICE | administrators only |

A network logon of an account proves what a sign-in at the PC proves: its password or key. The same accounts that read at the PC are the ones that can make one.

**What a reader learns** is each second's snapshot: every sensor's value, the hardware's model names, the network adapters' names and traffic, and the frame slots of ADR 0014, which hold process ids and counts, never a name. The overlay and `thermi-cli` match the game in front to a slot on their own side. No serial number, address or user name goes on the pipe. Reading needs no write: the pipe is one-way and the service never reads it (ADR 0003), so a reader can steer nothing.

**Writes never reach the service.** `edit`, `look`, `find_cpu_fan` and `start_with_windows` write the person's own settings file, saved looks and Run key from `thermi-cli`, as the person. So no service gate can stop them, and no rule of thermi's is a wall against a network logon of the same account, which could edit the file by hand. Whether a remote agent changes the overlay is a policy for the person, kept by the code that writes.

## Decision

- **The pipe lets network logons read.** `SensorPipeServer` gives NETWORK the same read that INTERACTIVE has, `Read | Synchronize`, which is what `thermi-cli`'s read-only open asks for. The Deny NETWORK entry goes from both pipes, the service's and a per-user host's, whose user and administrators then read it over SSH too. As at the PC, this admits any account that can log on, not only the person. It admits more than people: any process holding `SeImpersonatePrivilege`, as every service does, can make a network logon of an account through S4U, so a scheduled task or a service that wants the readings can have them. Readings are what a person at the PC sees, so that is accepted.
- **No other PC connects.** NETWORK is also what an SMB client from another PC holds, as `\\pc\pipe\thermi-sensors`, and .NET never sets `PIPE_REJECT_REMOTE_CLIENTS`. So the service makes its pipe through CsWin32's `CreateNamedPipe` with that flag, and Windows refuses a remote client before any access check. The Deny NETWORK entry did that job until now.
- **Changes stay at the PC.** `AgentRules.Refused` decides from the settings and an `AgentCaller`: a raised caller gets `RaisedReadsOnly`, a remote one `RemoteReadsOnly`, and agents the person set to only read get `AgentsReadOnly`. Every write of the command line and of the MCP server asks it, `undo` and `redo` included. On Windows, `IAgentEnvironment.Remote` is true when the process's token holds NETWORK. Linux and the Mac answer it their own way and share the decision.
- **Raised reads too.** `thermi-cli` run raised, as from an elevated terminal or as root, reads, and each write, of the command line or of an MCP tool, is refused with `RaisedReadsOnly` before it writes, through the same `AgentRules` check. A remote caller that is also raised is told `RemoteReadsOnly`, its first cause: an administrator's full token over SSH on Windows, and root over SSH on Linux, as `sudo thermi-cli`, which drops sshd's variables but stays in sshd's logind session, so Linux still tells it remote.
- **Today's per-session share holds.** Every network logon's processes run in session 0, so they share one session's 8 connections. That is room for a person's agents. Someone else holding them keeps out only the network readers, never an overlay.

## Rejected

- **Interactive only, as now**: an agent reaching the PC over SSH reads nothing, which Linux and the Mac already answer.
- **Authenticated Users**: it adds every service and scheduled task outright, as virtual service accounts and IIS pools, which never sign in as a person; they reach NETWORK only by making a logon on purpose.
- **The person's SID alone, from the client's token** (`ImpersonateNamedPipeClient`, or `GetNamedPipeClientProcessId` and its process's token): a machine service has no one person, and admitting "who is signed in now" would refuse the box reached only over SSH that this ADR is for. The access list says the same in the kernel, before any code of thermi's runs.
- **Opt in, by a setting or a flag set once as administrator**: a step every remote setup needs, to guard readings any local account already reads.
- **A second pipe for network readers**: a second name to make first and trust, for the same lines.

## Consequences

- `thermi-cli read`, `status`, `sensors`, `watch` and MCP's read tools answer over SSH and WinRM, as on Linux and the Mac. Every change refuses with its own cause.
- A local account with no desktop session can now read from a network logon what it could read by signing in. On a PC shared with people who should not see its sensors, that is new.
- On Linux, a process an SSH session starts through `systemd-run --user`, which runs it in the user's manager, in no logind session, without SSH's variables, counts as local and may write: the refusal is a policy, not a wall, as on Windows.
- Follow-ups: the Mac's `IAgentEnvironment.Remote`; SSH and WinRM tried on a real Windows PC from another before the release. Linux answers it with sshd's variables, or logind's own session of the caller, which logind finds by its cgroup: remote and of no graphical kind. A remote desktop's session (xrdp's, GNOME Remote Desktop's) is a person at a screen, as Windows' RemoteInteractive is, and may write; with no logind or no session, it is local.
- What to watch: an SMB client from another PC must never connect, which `LocalAndNetworkLogonsReadThePipeAndNoOtherPcDoes` checks through this PC's own name. SSH and WinRM are checked on the release PC, not in the CI.

| OS | Who reads over SSH | Who changes over SSH |
| --- | --- | --- |
| Windows | any account that logs on, as at the PC | none |
| Linux | any local user, the socket being `0666` (ADR 0019) | none, once Linux's `IAgentEnvironment.Remote` reads SSH's logon |
| macOS | the person alone, whose LaunchAgent serves the socket (ADR 0021) | the person, until the Mac's `IAgentEnvironment.Remote` reads SSH's logon too |

Amended on 02/12/2026: the Mac's follow-up is done, so over SSH a Mac's `thermi-cli` changes nothing, as Windows' and Linux's. `MacAgentEnvironment.Remote` counts a login remote by sshd's variables, which an MCP client, `sudo` or `env -u` may drop, or by the Security framework's session of the login, which sshd marks remote and none of them leave. Screen Sharing is the person at the screen, as Windows' Remote Desktop is, and may write.

## What it replaces in earlier ADRs

- `docs/adr/0003-sensor-service.md`: "The pipe allows local interactive users to read, administrators and SYSTEM full control, and denies network access." Instead, local interactive and network logons may read, administrators and SYSTEM keep full control, and no other PC's client connects.
- `docs/adr/0016-admin-on-demand.md`: the user's host's pipe "rejects remote clients, as ADR 0003's pipe does". It still does, through `PIPE_REJECT_REMOTE_CLIENTS`, and its user and administrators read it over SSH too.
