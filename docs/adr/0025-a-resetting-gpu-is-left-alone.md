# 0025. A GPU whose driver resets is left alone a minute

**Status**: Accepted

## Context

On an i9-12900K with an RTX 5050, under a game and a video, the GPU's own microcode failed (nvlddmkm event 13, "Graphics FECS Exception: UCODE Fatal Error"), and the driver reset the GPU (TDR, then a function-level reset) three times in two minutes before it bugchecked in its own reset path. thermi's reads of the GPU were normal until the fault, and the first slow one came a second after it.

ADR 0015 reads a device whose update failed again the next second it is due. So through the resets the service kept asking the driver, through NVAPI, NVML and D3DKMT, each second. LibreHardwareMonitor 0.9.6 also kept the NVML handle from before the reset: its power read faulted with an access violation, which .NET cannot catch, and the service died twice in 30 s and started again mid-recovery, opening NVAPI and NVML once more.

## Decision

- **A GPU rests after an update that failed or stalled.** A device carries a rest, `DeviceUpdate.Rest`, which `LhmSensorSource` sets to a minute (`LhmSensorSource.GpuRest`) for NVIDIA, AMD and Intel GPUs and to none for every other device. A device with a rest whose update fails, or stalls past the patience and then returns, is not updated again until it is woken (`DeviceUpdates.Wake`), which its rest allows a minute after that update returned (`DeviceUpdates.Woke`): a long stall still leaves the driver its full minute. A GPU that never read, as one the library lists but cannot read, never rests, and is left out each second as ADR 0015 says.
- While it rests it is late, as ADR 0015 says, from when that update came due, and the 10-minute rescan leaves the GPUs as they are: its last values go out for 3 s, then as missing. The catalog does not change, and no frozen value looks live.
- **A GPU back from its rest is read through the GPUs opened again.** When a GPU's rest has passed, `GpuReopening` turns the library's GPUs off and on, as the rescan every 10 minutes does, and wakes the GPUs that rested only once that returned well. The wake comes only from there, never from the clock alone, so no GPU is read on what it held before. An opening that fails is told to the event log, and the GPUs rest a minute more. Closing them shuts NVML down and unloads it, and opening them gets new handles, so no read uses one from before the reset.
- **A GPU that went silent rests too.** One that read values and then none, three updates in a row that returned well, as after its driver was replaced under the service, rests as one whose update failed (`GpuReopening.Read`, `DeviceUpdates.Rest`), and so is opened again a minute later. That happens once until it reads values again, so a GPU whose driver is gone for good waits for the rescan, and one that never read a value never rests.
- The opening is an update of its own, run on the updates' threads with their patience, logged when slow and bound by the read limit as a device's is. So a driver still recovering, which may block it, holds back no other device. It never starts while a GPU's update still runs, which closing would pull from under; other devices' updates do not hold it back. While it is due or runs, no GPU is updated, and each is late from then (`DeviceUpdates.Hold`), so a GPU that did not rest sends its last values for 3 s and then as missing, never as live.

## Rejected

- **A rest for every device**: a board whose bus a fan controller holds stalls for a second and is fine the next (ADR 0015). A minute without its fans and temperatures would cost the fan finder its run. Only a GPU's stall points at a driver that resets.
- **LibreHardwareMonitor 0.9.7-pre785**, whose change 3aa9c6c5 gets the NVML handle before each read: no stable release has it, and that pre-release also renames and renumbers sensors thermi's settings name (SmallData becomes Data in bytes, AMD CPU, NVIDIA load and NVMe indices move) and maps the GPU's registers through a new PawnIO module on every update. It needs a migration and a decision of its own.
- **Reading the GPU in a process of its own**: it would survive any fault in the vendor's libraries, at the cost of a second process and a second copy of the library's state. With the handles renewed and the GPU left alone while it resets, nothing still needs it.
- **Watching for TDRs in the event log**: the service would need to read the System log each second, and a stall or failure is already the first sign it sees.

## Consequences

- After a GPU reset, its items go blank for about a minute and come back.
- The rest is a GPU's, not its driver's: a second GPU of the same vendor is still read each second while the first rests.
- While an opening blocks, a GPU whose group it closed drops out of the snapshots until it returns, as a GPU the driver lost would, and the others show as missing: the overlay shows all their items as missing.
- A reset between two reads that never shows as a failure, a stall or silence keeps the old NVML handle until the next rescan, at most 10 minutes later. A GPU that is only slow once, past half a second, is blank for a minute too. That has not been seen outside a reset.
- What to watch: the event log's slow-update lines for a GPU, which now mean a minute without it.

## What it replaces in earlier ADRs

- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "An update that fails ... is updated again when next due" holds for every device but a GPU, which is updated again once its minute has passed.
