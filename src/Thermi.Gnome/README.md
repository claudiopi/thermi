# Thermi.Gnome

thermi's GNOME Shell extension, in JavaScript, for GNOME Shell 46 to 51 (`docs/adr/0019-linux.md`). GNOME gives no program a way above the top bar and every window on Wayland, nor click-through, so on GNOME the overlay shows from inside the Shell: the extension puts each picture `thermi` paints in the Shell's top layer, draws Core's menus as the Shell's own popup menus, and sends back the pointer, the monitors and the apps' windows over the session's D-Bus. It paints nothing itself, and decides only whether an app's window fills its monitor, full screen, maximized or as large as its work area, as the Shell alone knows: even over a full-screen window, `thermi` says whether an overlay shows, and which app is the game in front.

`metadata.json` names the Shell versions it runs on and, as `thermi-protocol`, the version of the protocol it speaks. `extension.js` holds the extension and its overlays; an overlay's menu, the pointer's shape and its watch, and the checks and drawing every part shares each have a file of their own, and so do the icons in the top bar and the hotkeys, which `desktop.js` serves on an interface of their own.

The Shell runs the version it read at sign-in until the next one, so after an update `thermi` may talk to the earlier extension. It reads what that one declares and calls only that (`ShellFace`), so the protocol only grows: a change, once a version shipped, adds a call or a signal, or one under a new name in place of a shape, and never changes or drops one. It raises both `thermi-protocol` and `ShellLink.Protocol` in `src/Thermi.Linux/Gnome/ShellLink.cs`, and records the interfaces in `tests/Thermi.Tests/Rules/gnome-protocol.json`, which `RepoRulesTests` holds to the code.

| What | Who sends it |
| --- | --- |
| Each overlay's picture, premultiplied ARGB, its size, place and scale, and the boxes that take the pointer, where it draws, and how faded it shows | `thermi` (`Show`, `Move`, `Hide`, `Fade`) |
| A menu's rows, each under the row it opens from, one of them the default, which reads bold, a radio's choice with a dot and the rest of its group with an empty circle, and the box and the side it opens against, where the extension shows it whole on the box's monitor, on the other side or slid over the box where it must; the pointer's shape over an overlay; whether to tell the pointer anywhere, while an overlay fades | `thermi` (`Menu`, `Cursor`, `Watch`) |
| A picture of an overlay, as a PNG, for the clipboard | `thermi` (`Copy`) |
| The pointer on an overlay, where `thermi` put it even before the Shell laid it out there, or anywhere while watched, and a press another grab took, as a modal dialog's or the lock's, or one that came while such a grab held, of kind `cancel`; the keys pressed while it holds one, the row chosen, and -1 as the menu closes | the extension (`Pointer`, `Key`, `Chosen`) |
| The monitors, their scales and top bar with its Activities, clock and system menu, which no overlay covers, and which shows a full-screen window | the extension (`Monitors`, `MonitorsChanged`) |
| The apps' windows, the top of the stack first, each one's process, monitor, whether it fills it, has the keys and shows, from which `thermi` tells the game in front; to `thermi` alone, as Wayland tells no program another's windows | the extension, asked by `thermi` (`Windows`) |
| The Shell's token for a program `thermi` starts on a click, whose window then comes in front | the extension, asked by `thermi` (`Activation`) |
| That it came up, with its protocol's version | the extension (`Ready`) |
| thermi's icons, each by its key with its tooltip and a picture, or none to keep the one shown, an icon's menu, and the hotkeys to take as GTK accelerators; an icon out of the protocol is left out alone | `thermi` (`Icons`, `IconMenu`, `Hotkeys`) |
| A press on an icon, Enter, Space or the Menu key on the one the top bar's focus is on, the row chosen of its menu, a hotkey pressed; a hotkey another program holds is refused in `Hotkeys`' answer | the extension (`IconPressed`, `IconKey`, `IconChosen`, `Hotkey`) |

The overlay holds `ShellLink.Name` on the session's bus, apart from thermi's own id, which the settings window holds; when that name goes, the overlay is gone, and the extension takes down all it showed.
