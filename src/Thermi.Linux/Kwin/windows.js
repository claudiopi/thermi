// thermi's KWin script: tells the overlay the apps' windows each second, top first, for the game in front. KWin's
// scripts call D-Bus but serve none, so it activates the overlay's windows action with them as JSON, each
// [process, monitor, fills, has the keys, shows], the monitor by its place among KWin's screens. It tells no more than
// 256 windows, and only those of a process KWin knows.
const MOST_WINDOWS = 256;

const fills = window => {
    if (window.fullScreen)
        return true;
    const area = workspace.clientArea(KWin.MaximizeArea, window.output, workspace.currentDesktop);
    const frame = window.frameGeometry;
    return frame.width >= area.width && frame.height >= area.height;
};

const shows = window =>
    !window.minimized && (window.onAllDesktops || window.desktops.includes(workspace.currentDesktop));

const tell = () => {
    const screens = workspace.screens;
    const windows = workspace.stackingOrder
        .filter(window => window.normalWindow && window.pid > 0)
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
