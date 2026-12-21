# What thermi shows

The README says it in a line each; this page says it whole: what each part reads, on which OS, and where it stops.

| | |
| --- | --- |
| **Sensors** | CPU and GPU temperatures, loads, power, clocks, voltages and fan speeds, and memory used. You pick the exact sensor behind each value. |
| **FPS** | The FPS, frame time, and 1 percent and 0.1 percent lows of the game in front. On Windows, from the frames Windows already traces, with no injection or hook into the game: Direct3D 9 to 12, Vulkan and OpenGL, on any GPU. On Linux, for the games that draw through Vulkan, native ones and Direct3D ones under Proton or Wine, from a small Vulkan layer thermi installs, which only counts their frames and can be kept out of any game, on GNOME, KDE Plasma 6, Hyprland, Sway and X11 desktops. They take no room while no game plays, and you can mark an app, as a video player or a browser, to see its frames too. Not on a Mac. |
| **Game sessions** | When a game closes, thermi keeps a summary of the session, with the time played, its average FPS, 1 percent low, longest frame, how hot the CPU and GPU got and how much power they drew, listed under the FPS item's chart. |
| **Fans** | Once an administrator turns on "thermi controls the fans", for the fans of boards whose fan chip thermi knows how to give back and the graphics card's (NVIDIA's and AMD's on Windows, AMD's before the RX 7000 on Linux), each fan runs on Auto, Quiet, Balanced, Max or a curve of your own from any temperature thermi reads. Each board fan is calibrated first, in about a minute. thermi never lets a fan run too slow for the heat: from 15 °C under a part's limit it climbs steadily, reaching full speed at the limit. A fan slows only once its temperature drops 2 °C, and gently, so it doesn't keep speeding up and slowing down. On Windows, a card's fan still rests at 0 RPM when its curve drops below the card's own minimum. If a fan program thermi knows runs as a service, thermi can stop it and give it back, and whenever its service stops or you turn fan control off, the fans go back to the board or the card. On Windows, and on Linux in beta; a Mac's or a laptop's fans it only reads. |
| **Ping** | The ping to `1.1.1.1`, or to a host you pick. |
| **Always on top** | Even over the Windows 11 taskbar when you click it. On the taskbar, in GNOME's top bar, just above KDE Plasma's panel, just below a Mac's menu bar, in a corner or floating, on any monitor, or, on Windows and Linux, on several at once, a copy on each. On a Mac, above the Dock and full-screen apps, on every Space, with values in the menu bar too. |
| **Calm until it matters** | Past a warning threshold a value gets an amber ring; past a critical one it turns red. A sensor thermi cannot read shows `–`, never `0`. |
| **In a status bar** | `thermi-cli bar` prints an overlay as it shows now, once a second, as Waybar's custom module reads it, its level as a CSS class to color it by; `--plain` prints the text alone, for polybar, i3blocks and other bars that show a line. On any OS, though bars that read it are Linux's: [the config to copy](agents/README.md#in-a-status-bar). |
| **History** | Each minute's lowest, average and highest for a week, and each hour's for a year: zoom through it on any item's chart, or export it as CSV. |
| **Processes** | Click the CPU or memory pill, or pick Processes… in thermi's menu, to see every program by what it uses, live, and end one, with what it started, after a confirmation. The system's, other users' and thermi's own sit on a tab of their own and are never ended, and a button opens Task Manager, Activity Monitor or the desktop's own monitor. On a Mac it lists your own processes. |
| **Live settings** | Pick what to show, the colors and the size: every change shows at once on the overlay, and Ctrl+Z, or ⌘Z on a Mac, takes it back. In English and Spanish. |

## Not yet

- Show over a game in exclusive full screen, where no overlay of this kind can draw. Borderless and windowed games work, and on Windows the FPS still shows on an overlay on another monitor and in the tray icon.
- On Linux, the FPS of OpenGL games and of games in Steam's Flatpak or Snap.
- On ChromeOS, more than the CPU's load and memory, and an overlay always on top: [INSTALL.md](INSTALL.md#on-chromeos).
- On a Mac, what [INSTALL.md](INSTALL.md#on-a-mac) lists under its Not yet.
