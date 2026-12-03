# 0038. The window's edits show on the overlay before they land

**Status**: Accepted

## Context

Spec 002 has a slider's change show on the overlay within 300 ms. The settings window and the overlay are two processes (`docs/adr/0005-settings-window-process.md`), and the overlay learned of an edit only from the file. The window wrote it through `ConfigStore`: the new text to a file beside it, flushed to the disk, then moved into place, so a power cut never leaves an empty file. The overlay's watcher then read it. On a quiet disk the whole path takes about 15 ms. On a busy one the flush waits behind every other write: on the CI's runner, with package containers installing side by side, it took over 300 ms, and a test that adds 350 ms to the flush of the settings file fails every time. A person sees the same lag while Steam installs a game.

## Decision

- **The window tells the overlay what it shows.** Each edit of the window's own, undo and redo too, is sent to the overlay as it shows, before its write begins: a new kind, `thermi-live`, carrying the settings file's text as the window shows it and the time of the edit on the monotonic clock both processes share. Core's `Live` is the message, App's `WindowEnd` sends it through Core's throttle at most once every 30 ms, the last always out.
- **The file stays the truth.** Once a write lands, or fails, as on a read-only file, the window sends `thermi-live` with the time of the last edit it held and no text. The overlay then reads the file and shows it alone.
- **The overlay layers it.** `Settings` shows what the window said under the overlay's own drags and edits, until a read of the file holds the same text, or the read after the window said its write landed or failed, or the window closes. What arrives older than what the window last said is late and changes nothing. So do settings that do not read, and on Linux any sent by a process other than the window, which owns its id on the bus. On Windows, every message is already checked to come from the window's hidden window, of this `thermi.exe`.
- **`edit-shown`** is the trace of an edit on screen before it lands, beside `edit-applied`, which still means saved and on screen.

## Rejected

- **Moving the file into place before the flush**, or not flushing it. The flush before the move is what keeps a power cut from leaving an empty settings file on file systems that do not order the two, as XFS.
- **The window writing for the overlay alone, without the file**, or the overlay taking edits from the window only. Agents, `thermi-cli` and a second window edit the file too, and a crash of either process would lose what the other had not written.

## Consequences

- A slider dragged moves the overlay at up to 30 paints a second, as the window shows it, whatever the disk is doing.
- The overlay may show an edit that never lands, as on a read-only file, until the window says so, at most a write's tries later, and then shows the file.
- The window sends the whole file's text, a few KB, at most 33 times a second while a slider moves, well under the 1 MB cap.
- Each OS's host adds the kind to what it carries: its name is in `WindowMessages.Names`.

## What it replaces in earlier ADRs

- `docs/adr/0009-overlay-and-window-messages.md` says no message writes the file by itself. That stays true: `thermi-live` changes what the overlay shows, never the file. Its table gains the row `thermi-live`, window → overlay, the settings' text and the edit's time, or the time alone once the write landed or failed, as each edit shows and once its write is done.
