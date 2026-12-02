// KWin's scripts call D-Bus but serve none, so this tells the overlay the windows, top first, by activating its action.
// Each is [process, monitor, fills, has the keys, shows], the monitor by its place among KWin's screens.
const MOST_WINDOWS = 256;

const fills = window => {
    if (window.fullScreen)
        return true;
    const area = workspace.clientArea(KWin.MaximizeArea, window.output, workspace.currentDesktop);
    const frame = window.frameGeometry;
    return frame.width >= area.width && frame.height >= area.height;
};

const shows = window =>
    !window.minimized
    && (window.onAllDesktops || window.desktops.includes(workspace.currentDesktop))
    && (window.activities.length === 0 || window.activities.includes(workspace.currentActivity));

// A window between outputs, as one closing, has none, and KWin's area of no output is no area.
const tell = () => {
    const screens = workspace.screens;
    const windows = workspace.stackingOrder
        .filter(window => window.normalWindow && window.pid > 0 && window.output)
        .reverse()
        .slice(0, MOST_WINDOWS)
        .map(window => [window.pid, screens.indexOf(window.output), fills(window), window === workspace.activeWindow, shows(window)]);
    callDBus('io.github.claudiopi.thermi.Overlay', '/io/github/claudiopi/thermi/windows', 'org.gtk.Actions', 'Activate',
        'windows', [JSON.stringify(windows)], {});
};

const each = new QTimer();
each.interval = 1000;
each.timeout.connect(tell);
each.start();
workspace.windowActivated.connect(tell);
