# Thermi.Installer

thermi's MSIs, built with WiX 5 from a build `scripts/publish.ps1` published. `pwsh scripts/updates.ps1 pack --version <v> --out <zip> --msi <msi>` builds the zip and both MSIs; the release's are built by `.github/workflows/preview.yml`, for x64 and Arm64, and signed on Living once the owner set up its certificate (`docs/adr/0035-thermi-signs-on-its-own-pc-with-certum.md`).

The MSI owns almost nothing. It carries a bootstrap, the version it ships with `LICENSE` and `THIRD-PARTY-NOTICES.md` beside the programs, which `Build-Msi` refuses to build without, and runs that version's `thermi-sensors.exe --adopt`, which lays the version down exactly as an update keeps it; uninstalling runs `--remove` (`docs/adr/0008-updates.md`). So an MSI install and an update can never disagree about the layout. Its `REINSTALLMODE` is `amus`, so it lays down every file of the bootstrap even where the install before left a newer one, as when a later MSI ships an older package's DLL: Windows' installer would keep that file, then the upgrade's removal of the install before would take it away.

| | Per machine | Per user (`ThermiScope=perUser`) |
| --- | --- | --- |
| File | `thermi-<v>-<cpu>.msi` | `thermi-<v>-<cpu>-user.msi`, an UpgradeCode of its own |
| Folder | `C:\Program Files\thermi` | `%LOCALAPPDATA%\Programs\thermi` |
| Prompt | one UAC prompt | none |
| Sensors | the `thermi-sensors` service, as SYSTEM | the user's own host, without admin rights (`docs/adr/0016-admin-on-demand.md`) |
| Start at sign-in | Active Setup, once in each profile | the first install's `--adopt --user` |
| First page | the mark, Install with the administrator's shield, the box that brings the driver, checked, on a first install with no driver there, and, in a release, the box of updates, of the update server's checks with a channel or of GitHub's daily ask without | the mark, Install and, in a release, the box of updates, of the update server's checks with a channel or of GitHub's daily ask without |
| Options | `ADDDRIVER=1` installs the driver, as the box does; `SENSORSONLY=1` the sensors and `thermi-cli` alone, with the driver; `AUTOUPDATES=0` turns update checks off | `AUTOUPDATES=0` |

Both put `thermi-cli` on `PATH`. Every program they run goes through WiX's util extension, so no console window shows, and the overlay after an install by hand starts unelevated through Explorer.

An install by hand shows thermi's pages: the first, the progress, and a last that says thermi is running, which it already is, or that the install was cancelled or failed and changed nothing. With the UI, only that first page's box sets `ADDDRIVER`, and an upgrade shows no driver's box and brings no driver. An install with no UI, as an administrator's deployment, brings the driver only when asked, with `ADDDRIVER=1` or `SENSORSONLY=1` (`docs/adr/0022-the-installer-brings-the-driver.md`). The box of updates, checked unless the install before, or the person's own per-user install where the machine holds none, turned them off, and shown only in a build given a channel or one that tells GitHub's releases, each with its own line under it, as `Build-Msi` in `scripts/publish.ps1` finds, writes `Updates` under the scope's `SOFTWARE\thermi`, which the service and About read beneath the policy, as `AUTOUPDATES` does without the UI (`docs/specs/004-updates/spec.md`, R36). The pages are English, as a package carries one language.

`Package.wxs` is the package and `Pages.wxs` its pages, on the pictures of the mark `scripts/mark-icon.ps1` draws, `thermi-banner.bmp` and `thermi-page.bmp`; `Thermi.Installer.wixproj` builds it.
