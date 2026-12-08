# 0045. LibreHardwareMonitor 0.9.7, from its preview

**Status**: Accepted by the owner on 2026-12-08, for spec 019: the preview pinned exactly, its NVIDIA loop stopped, thermi's sensor ids kept as they were, and measured before a beta carries it.

## Context

Spec 019 sets what FanControl sets (ADR 0044). LibreHardwareMonitor 0.9.6, which thermi ships, sets several boards' fans but gives them back badly:

- It never gives back the MSI boards' NCT6683D, NCT6686D and NCT6687D (LHM#2527), nor a Winbond chip's (LHM#2529).
- On an ITE chip, the owner's IT8689E among them, it never gives back headers 0 to 2 while another header is held (LHM#2528).
- At every first hold it drives the fan at 0 % for an instant (LHM#2549).

0.9.7 fixes them all, and the NVML handle ADR 0025 wanted renewed. But no stable 0.9.7 is announced: its maintainers answer a request for one with "take a recent master build", and nuget.org carries one preview per build of master, 0.9.7-pre785 today. FanControl itself runs on such builds.

ADR 0025 set that preview aside for three things it brings:

- **Renamed sensor ids.** thermi keeps LibreHardwareMonitor's ids in the settings, in the person's own names for sensors and in the history's series.
- **Changed units.** Its data are in bytes, no longer GB.
- **A PawnIO module that maps the GPU's registers.**

Reading it since showed more:

- **An NVIDIA loop.** It runs every second on the thread pool, calls NVAPI through a driver's reset, and closes and adds GPUs off thermi's threads.
- **New writes and reads.** NCT6687DR writes that hold the bus for seconds, a probe that writes to an NCT6701D, and DiskInfoToolkit 2, which reads every drive's SMART at each of its updates, every 5 s at thermi's pace for drives.

## Decision

- **thermi ships `LibreHardwareMonitorLib` 0.9.7-pre785, pinned exactly.** Renovate leaves it alone. A later preview, or 0.9.7 itself, is a change of its own, measured as this one is.
- **The numbers stay as 0.9.6 gave them.** The Windows service turns each data reading back into GB as it reads it: 2^30 bytes for memory, network and drives' reads and writes, and 10^9 for a drive's free and total space, as 0.9.6 counted them. Linux's and the Mac's readers already give GB, so the overlay, the history and the agents see the same numbers on every OS.
- **thermi's sensor ids stay as they were.** An id thermi keeps, in the settings, the person's own names for sensors, the history and `fans.json`, is thermi's contract, not LibreHardwareMonitor's numbering. So the Windows service names each sensor as 0.9.6 named it, and only in the snapshots it sends; nothing a person keeps is rewritten.
  - A sensor 0.9.6 had keeps its 0.9.6 id, which the service works out from the sensors' names and counts, since a table of ids alone cannot know a CPU's cores or a board's tables. That covers NVIDIA's "GPU Memory" load, an AMD Zen CPU's temperatures and voltages in 0.9.6's order, an NVMe drive's levels, and a drive's prefix.
  - A sensor new in 0.9.7, as a Zen core's own temperature or an NVIDIA card's memory temperatures, gets LibreHardwareMonitor's id with its index marked `n`, as `/amdcpu/0/temperature/n3`, which no 0.9.6 id has, so it never takes an id an older sensor had.
  - The translation is a table of rules by device and sensor name, tested on recorded snapshots of both versions, the Zen CPU whose per-core temperatures took its CCDs' indices among them. Each later update of LibreHardwareMonitor extends it the same way.
- **The NVIDIA loop is stopped.** The GPUs' child (ADR 0027) stops it by reflection as soon as it has opened the GPUs, and waits up to a second for it to end, as the library's own close does, so ADR 0025's minute of rest holds. Where the child finds no such loop, or it does not end, its first line does not say it stopped it, the host logs that, and the child keeps reading; thermi then offers no GPU fan control, as the loop may close and add GPUs under a fan it holds.
- **An NVIDIA card's hot spots and memory temperatures stay listed.** The library drops them each time PawnIO's read of them fails and lists them again as it reads; the service keeps each it once sent, reading nothing meanwhile, so the catalog is not sent again each time.
- **PawnIO's driver stays at 2.2.0** (ADR 0010). LibreHardwareMonitor carries its modules, 0.2.11, inside itself and needs no newer driver; the notices list the two new ones. Their GPU module reads the card's registers in the GPUs' child, which shows the hot spot and memory temperatures it reads.
- **Measured before a beta carries it.** `scripts/measure.ps1` and `scripts/soak.ps1` run on the installed build on both test PCs: the catalog grows by about 54 temperatures and 5 memory readings for each NVIDIA GPU, the GPUs' memory on AMD's and Intel's, a temperature for each AMD core, the Core VIDs, and Granite Ridge's 22 SMU sensors where its PM table is read, and the CPU's and the drives' reads each second cost more. The tests replay 0.9.7 recordings derived from 0.9.6's by reading its source, since a dump writes thermi's ids, not the library's. Real dumps of both versions, a minute apart on both test PCs, a Gigabyte IT8689E with a Ryzen 9950X and an NCT6798D, gave every 0.9.6 id again, with its type and a value alike but where the PC's state moved; only an NVMe's temperature and a DIMM's maker came out under new names.

## Rejected

- **Staying on 0.9.6**: thermi could not then give back the owner's Gigabyte board, MSI's NCT668x boards or a Winbond chip, nor take a fan without a stop. It would set less than FanControl does.
- **Moving the ids once**, as this ADR first had it: the service told each moved sensor's old id, and the settings, the person's names and the history rewrote theirs. Its review found three faults:
  - The first snapshot is often incomplete: a GPUs' child that answers late, a slow device, a Zen CPU's CCDs before their first update. What it missed kept its old id for good.
  - Ids are ambiguous across versions: 0.9.7's first per-core temperature, `temperature/3`, is 0.9.6's first CCD. Whatever wrote a 0.9.7 id into a file still to move, `thermi-cli` with the overlay closed, the old overlay that switches at a quiet moment (ADR 0008) or the settings window, was moved onto the wrong sensor.
  - A version that goes back after its probation found no history, as the old files were gone.
- **A fork of LibreHardwareMonitor built by thermi**: a second project to keep up with, sign and trust, for fixes a pinned preview already has.

## Consequences

- A preview of LibreHardwareMonitor ships to every Windows user. Its next build may rewrite the Gigabyte controller's classes (LHM PR #2587), which ADR 0044's way back after a crash reads by reflection: the pin and the tests' fakes of it catch that before it ships.
- An NCT6701D is written once as the board is opened, as LibreHardwareMonitor finds it. An NCT6687DR's fan writes may hold the bus for seconds, which ADR 0044's 2 s wait for the bus covers.
- A SATA drive's id changes its prefix in LibreHardwareMonitor, which the translation turns back. DiskInfoToolkit 1 told an SSD by the rotation rate the drive reports, and 2 reads no rotation rate: the service tells it by the SMART profile 2 reads the drive with, a maker's or a generic SSD's, which it takes once for each drive; a drive DiskInfoToolkit has not read yet sends nothing on its first read, and one it has still not read on the next, as a Storage Spaces disk or one it filters out, which it never reads, goes out under the library's ids marked new, and the service's log says so once. An SSD that 2 reads by the generic profile, no maker's attributes and no "SSD" in its name, is named "hdd", unlike 0.9.6, and its settings and history start anew. Whether a drive's number stays that of Windows' physical drive is checked on a PC with one.
- An ASUS board's embedded controller keeps its ids and names on every board 0.9.6 read, by the library's tables at both versions. The boards 0.9.7 adds, the X870E Hero, Apex and Dark Hero and the Strix Z890-E among them, had no embedded controller in 0.9.6, so their ids name nothing 0.9.6 named and go out as the library gives them. A Super I/O chip's sensors are numbered by their inputs, so a board whose names or scales 0.9.7 fixed keeps its ids: the Gigabyte X870 Elite's first chip reads nine voltages it did not read before, and its second names six of its voltages "Voltage #n" where it named them, under the same ids.
- A GPUs' line carries about 14 KB for each NVIDIA card, so the host reads one of up to 192 KB, thirteen cards, where 64 KB held four; ADR 0030's 256 KB for the CPU's line stays above it, and holds 0.9.7's 480 bytes a thread for a 192-core CPU.
- What to watch: the services' memory and CPU in the measures, and LibreHardwareMonitor's issues about its previews.

## What it replaces in earlier ADRs

- `docs/adr/0025-a-resetting-gpu-is-left-alone.md`: the rejection of 0.9.7-pre785 is lifted. Its renamed ids are turned back into 0.9.6's by the service, its units are turned back into GB, and its NVIDIA loop is stopped, so the minute of rest holds.
- `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: the host reads a GPUs' line of up to 192 KB, not 64 KB, which five NVIDIA cards pass.
