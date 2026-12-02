# 014. The mirror

**Status**: done

**Budget**: 16 .NET and 2 page cases

A person with two, three or four monitors wants the same overlay on each, and today makes it by hand with Duplicate and "Move to display", then makes every later change again on each copy. This spec lets one overlay mirror on every monitor, or on those chosen: each monitor shows a copy of it at the same spot, drawn at its own scale, and any change shows on every copy at once and is undone once. As `docs/adr/0033-a-mirrored-overlay-is-one-overlay-on-many-monitors.md` decides, a mirror is a field of one overlay, never a group of overlays.

## Requirements

### What shows where

- R1. An overlay's `mirror` field makes it show on its own monitor, as without it, and as a copy on each other connected monitor of its mirror: every monitor when the mirror lists none, else each monitor whose id it lists, as a snap names its monitor. A monitor's id is the one its EDID gives (`MonitorIds`), as a snap names it, never its place in Windows' list. A monitor connected later shows a copy at once when the mirror lists none, and none when it lists others. A list of no monitor is no mirror. A listed monitor that is not connected shows no copy and stays listed, and its copy shows again once it is back. Each monitor shows at most one of an overlay's copies: where the overlay's own monitor is not connected and it shows on the main monitor instead, as a snap to a missing monitor does, no copy shows there besides it.
- R2. A copy shows what its overlay shows, from the same readings: its items in their order, pills, look, size, graphs, thresholds and levels. Any change of the overlay, from the window, an agent, a hotkey or a gesture on any of its copies, shows on every copy with the next paint.
- R3. A copy sits on its own monitor at its overlay's spot: snapped to the taskbar, on that monitor's taskbar at the same offset from its start times the ratio of the two monitors' scales, or beside its notification area or clock without one; snapped to a corner, at that monitor's same corner; free, at the same distance from that monitor's nearest edges of its work area as the overlay from its own, times the ratio of the two monitors' scales. It is drawn at its monitor's scale times the overlay's size, and kept whole on its monitor as an overlay is.
- R4. A copy dragged and dropped on its own monitor keeps the place it was dropped at, a snap or a free position, as its own, on that monitor alone. A copy dropped on another monitor forgets its own place and goes back to its overlay's spot on its monitor. Dragging the overlay itself moves the overlay alone, and the copies that keep no place of their own follow its spot.
- R5. Copies keep out of the way of every other overlay and copy on one taskbar as overlays do, and each copy shows or hides by its own monitor: "Hide in full screen" hides only the copies on a monitor whose app in front is full screen, and "Only in full screen" shows only those. The overlay's own hide and the "Hide overlays" hotkey hide every copy.
- R6. Copies do not count against the four overlays a person may set up.

### Undo and the settings file

- R7. Turning the mirror on or off, or changing its monitors, is one undo step, and each drop of a copy another; undoing either changes every copy at once.
- R8. The settings file keeps its version 6: `mirror` is a field of an overlay, `{}` for every monitor or `{ "monitors": [ids] }` for those chosen, with each copy's own place under `places` by its monitor's id. An earlier version 6 keeps it as a field it does not know, written back as it came, and shows the overlay on its own monitor alone.

### The window and the agents

- R9. The overlay's place in the settings window has a switch to show it on the other monitors too, offered while two or more monitors are connected or the overlay mirrors, and then each other monitor to choose, every one at first; a hidden overlay offers only the switch, and its monitors once it shows again. The monitors' map shows each copy where it shows, as it shows the overlay.
  Release check: A mirror on three monitors.
- R10. An agent mirrors an overlay with the `edit` command's overlay field `mirror`, `{}`, `{ "monitors": [ids] }` with ids `monitors` gives, or null for off, by the window's own rules, and `config` shows it. The agents' contract only grows.

### Linux

- R11. On Linux each copy shows on its own monitor on the desktop's surface, as an overlay does: through GNOME Shell's extension, as a layer surface on its output, or as a dock window on X11.

### What it costs

- R12. The sensors are read once a second whatever the copies: one feed, one history, one "Notify me" and one tray icon per item, never one per copy.
  Release check: Costs at rest.
  Release check: A mirror on three monitors.

### The overlay's menu

- R13. The overlay's own menu, on every OS, has "Show on other displays too", after "Lock position", offered while two or more monitors are connected or the overlay mirrors, and checked while it mirrors: chosen, it mirrors the overlay on every monitor, or turns its mirror off, as one undo step of the menu. Choosing the monitors stays in the window.

## Design

- **The rule** (R1, R3–R6) is pure, in `Thermi.Core`'s `Placement`: `MirrorCopies.Expand` turns the settings and the screens into what shows, one overlay per window, the overlay itself first and then a copy per monitor of its mirror, each copy the overlay with its place on that monitor worked out and no mirror of its own, and says which overlay and monitor each is. The hosts hand that to what they place, size, show and paint an overlay by today, `Snaps`, `TaskbarRow`, `OverlayVisibility` and `ThermiMark`, so copies on one taskbar keep apart and a full screen is judged per copy's monitor with no new rule; each places a window among the monitors `MirrorView.ScreensOf` gives it, which keeps a free copy, and a free overlay with a copy, whole on the monitor it is counted on. The settings the tray, the history and "Notify me" read stay the person's, never the expanded ones (R12).
- **Gestures** (R2, R4) on a copy are the overlay's: each host maps a copy's window back to its overlay's index for every edit, and a copy's drop goes to `MirrorCopies.Drop`, which writes its place under its monitor's id in `mirror.places`, or forgets it for a drop on another monitor.
- **The edits** (R7, R8, R10) are `OverlayEdits.SetMirror`, from the page's and the agents' overlay field `mirror` and the overlay's menu (R13), which Core's `Menus.OfOverlay` offers by the monitors each host gives it and `MenuEdits.EditOf` turns into the edit, and `MirrorCopies.Drop`; `ConfigFields` tracks the mirror with its copies' places as one field, which an undo writes back whole, and a step names it by what changed, so turning it on and a copy's drop are steps of their own. `MirrorConfig` keeps what a later version adds, as every part of the settings does.
- **The window** (R9) asks the bridge for each copy's place beside the overlays', `OverlayPlaces.Of` working them out from the expanded settings, and sends the `mirror` field from a switch and the monitors' checkboxes in `Placement.tsx`.
- **Windows** (R1, R5, R12): `OverlayHost` keeps one `OverlayWindow` per window `MirrorCopies.Expand` gives, each knowing its overlay and monitor. The host's environment gives the screens, so the tests show three monitors that are not there.
- **Linux** (R11): `OverlayHost` keeps one `DesktopOverlay` per window `MirrorCopies.Expand` gives, and each surface places it as it places an overlay.
- **Rejected**: overlays of the file kept in step as a group. Every edit would be made once per member or synced after, an undo step would span the members and could be taken back on some only, and four monitors would use up the four overlays (`docs/adr/0033-a-mirrored-overlay-is-one-overlay-on-many-monitors.md`).
