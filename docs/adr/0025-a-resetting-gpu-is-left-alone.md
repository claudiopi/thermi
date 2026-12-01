# 0025. A GPU whose driver resets is left alone a minute

**Status**: Accepted

## Context

On an i9-12900K with an RTX 5050, under a game and a video, the GPU's own microcode failed (nvlddmkm event 13, "Graphics FECS Exception: UCODE Fatal Error"), and the driver reset the GPU (TDR, then a function-level reset) three times in two minutes before it bugchecked in its own reset path. thermi's reads of the GPU were normal until the fault, and the first slow one came a second after it.

ADR 0015 reads a device whose update failed again the next second it is due. So through the resets the service kept asking the driver, through NVAPI, NVML and D3DKMT, each second. LibreHardwareMonitor 0.9.6 also kept the NVML handle from before the reset: its power read faulted with an access violation, which .NET cannot catch, and the service died twice in 30 s and started again mid-recovery, opening NVAPI and NVML once more.

## Decision

- **A GPU rests after an update that failed or stalled.** A device carries a rest, `DeviceUpdate.Rest`, which `LhmSensorSource` sets to a minute (`LhmSensorSource.GpuRest`) for NVIDIA, AMD and Intel GPUs and to none for every other device. A device with a rest whose update fails, or stalls past the patience and then returns, is not updated again until its rest has passed from when that update came due.
- While it rests it is late, as ADR 0015 says, from when that update came due: its last values go out for 3 s, then as missing. The catalog does not change, and no frozen value looks live.
- **The library is one that re-gets the NVML handle before each read**, LibreHardwareMonitor's change 3aa9c6c5 (its pull request 2539), so a reset no longer leaves a stale handle that crashes the service.

## Rejected

- **A rest for every device**: a board whose bus a fan controller holds stalls for a second and is fine the next (ADR 0015). A minute without its fans and temperatures would cost the fan finder its run. Only a GPU's stall points at a driver that resets.
- **Reading the GPU in a process of its own**: it would survive any fault in the vendor's libraries, at the cost of a second process and a second copy of the library's state. With the handle fixed and the GPU left alone while it resets, nothing still needs it.
- **Watching for TDRs in the event log**: the service would need to read the System log each second, and a stall or failure is already the first sign it sees.

## Consequences

- After a GPU reset, its items go blank for about a minute and come back. A GPU that is only slow once, past half a second, is blank for a minute too. That has not been seen outside a reset.
- What to watch: the event log's slow-update lines for a GPU, which now mean a minute without it.

## What it replaces in earlier ADRs

- `docs/adr/0015-a-stalled-device-holds-back-none.md`: "An update that fails ... is updated again when next due" holds for every device but a GPU, which is updated again once its minute has passed.
