# 0046. The person picks the update channel, where an administrator's policy does not

**Status**: Accepted, approved by Claudio (channel, 8/12) and Thermi under his delegation (9/12).

**Changed on 9/12, before any build shipped it**: "a version already ready from beta stays ready" became "a version made ready under the channel left is never switched to". The cold review of the elevated verbs found that a beta downloaded before an administrator chose stable would still install at the next quiet moment, restart or start of the service, until a check of stable dropped it. Approved by Thermi under Claudio's delegation.

## Context

Every platform has a stable and a beta channel from 0.10 (`docs/RELEASES.md`), and each day's beta carries main's head. Who follows which is decided in three ways today. On Windows, only an administrator's policy, `UpdateChannel` under `HKLM\SOFTWARE\Policies\thermi`, picks beta (`docs/adr/0008-updates.md`). On a Mac, nothing: the service checks stable alone (`docs/adr/0036-mac-updates-that-go-back.md`). On Linux, a person who edits `Suites:` or `baseurl=` in thermi's repository file by hand.

The owner approved on 2026-12-08 a choice in the settings window, Stable or Beta, on every OS. Spec 017's switch already writes, with the least right that can, where each OS's updater looks (`docs/adr/0042-one-switch-turns-updates-on-and-off.md`). The channel is a second value in the same places, so the question is only who may write it and what outranks it.

## Decision

The channel is kept beside spec 017's switch, written by the same means, and read by the updater before each step.

| Where | The choice | Who writes it |
| --- | --- | --- |
| Windows, machine install | `UpdateChannel` = `beta` or `stable` under `HKLM\SOFTWARE\thermi` | the `thermi-elevated` service, whose `channel-beta` and `channel-stable` write that value and nothing else, behind one UAC prompt |
| Windows, per-user install | the same value under the person's `SOFTWARE\thermi` | the window, as the person, with no prompt |
| Mac | `channel` in the service's `update/state.json` | the window, as the person, under `update/check.lock` |
| Linux | `Suites:` in `thermi.sources`, the end of `baseurl=` in `thermi.repo` | `thermi-sensors updates beta` or `stable` through pkexec, under spec 017's polkit action, one password prompt |

- **The policy outranks the person.** On Windows, a policy's `UpdateChannel`, of any value, decides, beta for `beta` and stable for anything else, and the window grays the choice out. Without it, the install's value decides, and stable where there is none. An organization that pins stable keeps it pinned.
- **An administrator chooses for a machine.** In a machine install one service serves every account, so a beta chosen by one user would reach all of them: the prompt is the same as for turning updates off. A per-user install and a Mac are the person's alone, as each changes nothing past their own account.
- **No going back.** Leaving beta for stable never installs an older version: thermi stays on the version it runs until stable offers a newer one, as the updater never goes below the running version (spec 004, R9) and neither apt nor dnf downgrades on an upgrade. A version made ready under the channel left is never switched to: the chosen channel's next check decides on it.
- **Upgrades keep it.** The MSIs never write `UpdateChannel`, so every install over another keeps it; Linux's post-install writes the repository file only when it is missing (spec 017, R12); the Mac's state is the service's own.

## Rejected

- **A channel stored in the settings file, sent to the service.** The settings are the person's, and any account could steer a machine's SYSTEM service to builds of a day's main.
- **Going back to stable's version at once.** It needs a downgrade path the updater refuses on purpose, as a rollback only reaches the version this PC kept, and on Linux a `distro-sync` the system's updaters never run.
- **A beta choice for agents.** Like spec 017's switch, it changes what every account installs and needs a prompt `thermi-cli` never raises; agents read it.

## Consequences

- A person on a Windows machine install, or on Linux, needs an administrator's password to try beta.
- Back on stable, a PC runs the beta version until stable passes it, so About's line keeps saying beta until then.
- The Mac's service reads its manifest at `v1/macos/beta.json` too, which each day's beta already publishes.

## What it replaces in earlier ADRs

- In 0036's "A policy and the beta channel", "A Mac checks the stable channel" becomes: a Mac checks the channel its state names, stable unless the person chose beta in the settings window.
- In 0008's "Channels and policy", "The window shows them and changes neither: a person who wants the beta or no updates is an administrator anyway, and a switch in the window would need a prompt and a second path to trust" becomes: the window changes the install's own channel, behind the elevated service's prompt in a machine install, and a policy's value still outranks it.
