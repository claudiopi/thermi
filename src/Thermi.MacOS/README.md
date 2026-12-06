# Thermi.MacOS

`thermi` on macOS, as the person (`docs/adr/0021-macos.md`): the overlays, each in an AppKit panel above the Dock and every app full screen, painted by CoreGraphics and CoreText, each with its menu of AppKit's and its values' tooltips, `thermi preview`, `thermi settings`, the settings window, the page in WKWebView in a process of its own, thermi's items in the menu bar with their menus, and the hotkeys. It shows no FPS, as macOS lets no program count another's frames, and a mirrored overlay no copies on the other monitors yet (`docs/specs/014-mirror/spec.md`). It keeps the history of the readings as the other OSes do, in `~/Library/Application Support/thermi/history` (`docs/specs/012-history/spec.md`).

| Folder | What lives there |
| --- | --- |
| `Agents` | `thermi register` and `thermi unregister`, which load the person's two LaunchAgents into launchd, or take them out and end every other process of thermi's, before AppKit starts; and the app opened from the Finder, which registers as they do and leaves the overlay to its agent, or from the `.dmg` runs it itself. |
| `Commands` | `thermi preview`, painted as the main monitor shows it. |
| `Desktop` | What the Mac tells of its screen: the monitors as Core's screens, with the menu bar as a taskbar with no room, the windows the window server lists, an app full screen, and the Mac's look; thermi's notices, as the Mac's own notifications; and macOS's Quit, as at logout, which the overlay and the window answer once what waits is written. |
| `Hotkeys` | The four hotkeys and Esc while a press holds, through Carbon's hot keys, which reach thermi, never the active app, with no permission asked; and Core's combinations as a Mac's keys. |
| `Link` | The link between the overlay and its window, over a socket of each in the person's temporary folder, which each end takes only from thermi's own program: what the window edits, what the overlay picks, which hotkeys it could not take and their rest while a hotkey's row records, and a start of `thermi show`, `thermi hide` or `thermi settings`, or the app opened again from the Finder, which the running overlay does as thermi's menu would. |
| `Logging` | The overlay's events on a Mac. |
| `MenuBar` | thermi's icon and the items' tray icons as the menu bar's items, and thermi's menu and an overlay's as the Mac's own menus, from the menu bar or a right-click on an overlay. |
| `Overlay` | The overlays' panels, each overlay painted and placed in its own, the host on AppKit's main thread, with its watchdog, and its second, which App Nap and timer coalescing never hold back and a wake from sleep reads again; and what macOS asks of the app: to quit, or for the window again. |
| `Overlay/Pointer` | The pointer's gestures on the panels, its moves anywhere, a drag's ghost and snap marks, Esc while a press holds, and what tells that the system took the pointer away. |
| `Overlay/Tips` | The values' tooltips, each in a panel of its own above the overlay. |
| `Painting` | The overlay's painter on CoreGraphics and CoreText, thermi's mark, its snap marks, and the picture they paint on. |
| `Processes` | The busiest processes: the person's own, as libproc lists them, their end, and each program's icon and name as the Finder shows them. |
| `Updates` | The hand-over to the app the service swapped in under a running thermi (`docs/adr/0036-mac-updates-that-go-back.md`): the overlay's, once no window or drag holds it, through launchd's agent or a start of its own, and About's line, its check by the app's service, and Restart to update. |
| `Window` | `thermi settings`: one window per person, with the page in WKWebView, served from the files embedded in thermi, its menu bar, and the bridge's host on a Mac: the Mac's look, the person's agents, which start the overlay and the service with no prompt, Open at login, AppKit's clipboard and file panels, and the Mac's fixes: `thermi-cli` linked onto the `PATH` (`docs/adr/0037-macos-second-round.md`) and notifications turned on again. |

Points are thermi's pixels on a Mac, from the main monitor's top left, as the window server lists windows; each monitor's backing scale is the painter's, so a Retina monitor shows the overlay sharp. One overlay runs per person: it holds a lock beside the settings, and writes there the monitors it places the overlays on, which `thermi-cli monitors` reads.

It targets `net10.0-macos`, .NET for macOS's bindings of Apple's frameworks, which build only on a Mac with Xcode: on Windows and Linux the solution builds it as a project of nothing. Its tests, in a session made for tests, are in `tests/Thermi.MacOS.Tests`, and those that run its AppKit code in their own process, as for the GC handles it leaves, in `tests/Thermi.MacOS.AppKit.Tests`.
