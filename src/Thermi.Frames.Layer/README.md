# Thermi.Frames.Layer

thermi's Vulkan layer, `VK_LAYER_THERMI_frames`, in C: the `thermi` package installs it, and the Vulkan loader loads it into every program that uses Vulkan, where it counts each present and sends the times to the sensor service, which turns them into each process's FPS (`docs/adr/0032-fps-on-linux-from-a-vulkan-layer.md`). It runs inside other people's programs, so it changes no call, never waits on a present, and stays out of thermi's own programs, compositors, processes under seccomp and the games its list names.

`Thermi.Frames.Layer.targets` builds it with the system's C compiler into the output of the project that imports it, on Linux alone. `thermi_frames.json` is its manifest, with the library's path and the layer's name filled in for each architecture as it is installed.

| File | What lives there |
| --- | --- |
| `layer.c` | The chain into the loader: the instance's and device's creation, the table of devices, and the present it counts. |
| `frames.c` | What runs on a present, the connection to the service and whom it trusts, and where the layer stays out. |
