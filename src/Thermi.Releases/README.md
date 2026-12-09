# Thermi.Releases

`thermi-releases`, the owner's levers on the update channels of Windows' zips and the Mac's app (`docs/adr/0008-updates.md`, `docs/adr/0036-mac-updates-that-go-back.md`), which `scripts/updates.ps1` runs. The same levers on Linux's repositories are `scripts/repository.ps1`'s, which `scripts/updates.ps1 --repository` runs instead. Each lever writes the channel's next signed manifest into a folder laid out as the server is. Core decides every lever (`src/Thermi.Core/Updates/Levers.cs`); this only reads and writes files. Nothing of it ships.

| Lever | Does |
| --- | --- |
| `keys` | Makes the release and backup key pairs. |
| `publish` | Puts a build's zips and the Mac's app on a channel, with a rollout and an urgent flag. |
| `promote` | Takes beta's version to stable, or stable's own to more PCs, never fewer and never on a channel turned off. |
| `rollback` | Withdraws a channel's version. |
| `disable` | Turns a channel off. |
| `refresh` | Signs a channel again before it expires. |
| `revoke` | Names the release key as revoked, signed with the backup key. |
| `unrevoke` | Clears a channel's revocation, once PCs run a build with the new release key. |
| `status` | Shows each channel. |
| `cask` | Writes the cask of a build's own app, which no channel offers, as the CI installs what it packed. |
| `serve` | Answers a channels folder over HTTP on this PC, for a test build. |

Given `--tap <folder>`, each lever also writes thermi's Homebrew cask into that tap's `Casks`, for the Mac's app the stable channel then offers; thermi's tap itself does not exist yet.

| File | What it is |
| --- | --- |
| `Program.cs` | The levers' command line. |
| `ChannelFolder.cs` | A folder laid out as the update server is: each channel's signed manifest, the zips, and each channel's history. |
| `KeyFiles.cs` | The release and backup key pairs, as PEM files, never written over one there. |
| `Server.cs` | `serve`. |
| `Cask.cs` | thermi's Homebrew cask, for the Mac's app stable offers. |
