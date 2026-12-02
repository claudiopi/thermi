# 0033. A mirrored overlay is one overlay on many monitors

**Status**: Accepted

## Context

A person with two, three or four monitors wants the same overlay on each: the same items, look and thresholds, wherever they look. Today they get it by hand, with Duplicate, "Move to display" and "Copy this whole look to all overlays", and every later change is made again on each copy. The settings hold at most four overlays, so four monitors with two overlays each cannot be had at all. What must stay each monitor's own is where it sits and the scale it draws at, since monitors differ in size, scale and taskbar.

Each overlay already has one window on Windows and one surface on Linux, placed by Core's `Snaps` and `TaskbarRow` from the screens, and the host reads the sensors once a second for all of them.

## Decision

- **A mirror is a field of one overlay**, `mirror`, never a group of overlays. The overlay shows on its own monitor, as today, and as a copy on every other monitor of its mirror that is connected: every monitor when `mirror` lists none, else those whose ids it lists, as a snap names its monitor (`MonitorIds`). A listed monitor that is gone stays listed, and its copy comes back with it.
- **A copy is the overlay**: its items, pills, look, size, graphs, thresholds, visibility and lock. Only its place is its own. Every edit, from the window, an agent, a hotkey or a gesture on any copy, is an edit of the one overlay, so it shows on every copy with nothing to sync, and undo takes it back once.
- **A copy sits at its overlay's spot on its monitor**: the same snap, on that monitor's taskbar at the same offset times the ratio of the two monitors' scales or at the same corner, or for a free position the same distance from the monitor's nearest edges, times the ratio of the two monitors' scales. It draws at its monitor's scale times the overlay's size.
- **A copy dragged keeps its own place**, a snap or a free position under its monitor's id in `mirror.places`, used while it lies on that monitor. A copy dropped on another monitor forgets its place and goes back to its spot.
- **Core expands the settings into what shows**: `MirrorCopies.Expand` turns the settings and the screens into one overlay per window, each copy with its place worked out, and says which overlay and monitor each is. The hosts place, size, show and paint each as they do an overlay today, so `TaskbarRow` keeps copies on one taskbar apart and the full-screen rule hides a copy only on the monitor whose app is full screen. A free copy, and a free overlay with a copy, are placed among the monitor their corner lies on alone (`MirrorView.ScreensOf`), so a box too big for its place never spills beside the next monitor's copy. A gesture on a copy is mapped back to its overlay, and its drop to `mirror.places`.
- **The readings are read once**: one feed, one history, one "Notify me" and one tray icon per item, whatever the copies. Only painting grows, once per copy, and the paint that changes nothing still draws nothing.
- **Copies do not count against the four overlays**, which stay what a person sets up.
- **The file keeps its version 6**: an earlier version keeps `mirror` as a field it does not know, and shows the overlay on its own monitor alone.

## Rejected

- **N overlays sharing one configuration**, a group with a source and its mirrors, each an overlay of the file. Every edit would have to be made N times or be followed by a sync, an undo step would span N overlays and could be taken back on some only, a person could edit a member apart and break the group, and four monitors would use up the four overlays.
- **Copies placed by the same desktop pixels**, as a free position is. Monitors differ in size and place, so a copy would land off its monitor or nowhere near the overlay's spot.

## Consequences

- One edit path and one undo step for everything a mirror shows; the window and the agents need only the one field.
- The hosts keep a window or surface per copy, not per overlay, and map a copy back to its overlay for every gesture: a gesture that forgot would edit another overlay.
- Painting grows with the copies. The overlay's budget, 48 MB and 0.5 % of a core, is measured with a mirror on two monitors (`scripts/measure.ps1`, the release check "Costs at rest").
- A person who wants other items on each monitor still uses Duplicate and "Move to display".
