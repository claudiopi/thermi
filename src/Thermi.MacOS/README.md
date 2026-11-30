# Thermi.MacOS

`thermi` on macOS, as the person (`docs/adr/0021-macos.md`): the overlays, each in an AppKit panel above the Dock and every app full screen, painted by CoreGraphics and CoreText, `thermi preview`, and `thermi settings`, the settings window, the page in WKWebView in a process of its own. The menu bar's items and the overlay's menu are still to come, as `docs/specs/008-macos/spec.md` says. It is not released: 0.9 ships Windows and Linux only.

| Folder | What lives there |
| --- | --- |
| `Agents` | `thermi register` and `thermi unregister`, which load the person's two LaunchAgents into launchd, or take them out, before AppKit starts; and the app opened from the Finder, which registers as they do and leaves the overlay to its agent, or from the `.dmg` runs it itself. |
| `Commands` | `thermi preview`, painted as the main monitor shows it. |
| `Desktop` | What the Mac tells of its screen: the monitors as Core's screens, with the menu bar as a taskbar with no room, the windows the window server lists, an app full screen, and the Mac's look. |
| `Link` | The link between the overlay and its window, over a socket of each in the person's temporary folder, which each end takes only from thermi's own program: what the window edits, what the overlay picks, and a second start of `thermi settings` or the app opened again from the Finder, which asks for the window. |
| `Logging` | The overlay's events on a Mac. |
| `Overlay` | The overlays' panels, each overlay painted and placed in its own, and the host on AppKit's main thread. |
| `Overlay/Pointer` | The pointer's gestures on the panels, its moves anywhere, a drag's ghost and snap marks, Esc while a press holds, and what tells that the system took the pointer away. |
| `Painting` | The overlay's painter on CoreGraphics and CoreText, its snap marks, and the picture both paint on. |
| `Window` | `thermi settings`: one window per person, with the page in WKWebView, served from the files embedded in thermi, its menu bar, and the bridge's host on a Mac: the Mac's look, the person's agents, which start the overlay and the service with no prompt, Open at login, and AppKit's clipboard and file panels. |

Points are thermi's pixels on a Mac, from the main monitor's top left, as the window server lists windows; each monitor's backing scale is the painter's, so a Retina monitor shows the overlay sharp. One overlay runs per person: it holds a lock beside the settings, and writes there the monitors it places the overlays on, which `thermi-cli monitors` reads.

It targets `net10.0-macos`, .NET for macOS's bindings of Apple's frameworks, which build only on a Mac with Xcode: on Windows and Linux the solution builds it as a project of nothing. Its tests, in a session made for tests, are in `tests/Thermi.MacOS.Tests`.
