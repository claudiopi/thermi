# 011-gpu-process: Tasks

**Status**: done; how it was built is in git's history.

## Open

- **The child's unexplained memory**: on a Ryzen 9 9950X with an RTX 5060 Ti and an AMD iGPU, 9 MB of the GPU process's 38.8 MB are neither the runtime's nor NVML's, NVAPI's or ADL's (ADR 0027). Find what holds them before the line is moved again, as R18's release check, "Costs at rest" in `docs/RELEASES.md`, measures it.
