# 009-first-run: Tasks

**Status**: done; how it was built is in git's history.

## Open

- **A real laptop's snapshot**: A1's Intel CPU without the driver is derived from an admin recording, as the library behaves without it. Replace it with a `thermi-sensors --dump` from an Intel laptop without the driver and whose board reports no fans, and one of the same laptop without admin rights.
- **Windows 10's taskbar**: A9's recordings are Windows 11's. Record a Windows 10 taskbar with its search box, to show UI Automation reads the box as a button the first place keeps clear of.
- **The release check "The first run"** in `docs/RELEASES.md`, on an installed preview.
- **A desktop test of the lock's tooltip**: A2 proves the lock installs only after `TipShown`, but no test shows that Windows' `TTN_SHOW` reaches it for the tool that showed, or that a quick click pops the tooltip; the release check covers both. A test on the tests' own desktop cannot: there the control takes the tool from the overlay's moves, but shows none on `TTM_POPUP`, as no real pointer is over the overlay, and moving the real one would reach the person's desktop.
