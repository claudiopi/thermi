import Meta from 'gi://Meta';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';

// Far more windows than a desktop shows, so no answer outgrows a call.
const MOST_WINDOWS = 256;

// Never the desktop's, a dock's or a tooltip.
const APP_TYPES = [Meta.WindowType.NORMAL, Meta.WindowType.DIALOG, Meta.WindowType.MODAL_DIALOG, Meta.WindowType.UTILITY];

// The top bar's boxes no overlay covers, in the order Monitors tells them: the clock, the system menu, and Activities
// with what sits beside it.
export const keptBoxes = () => [Main.panel._centerBox, Main.panel._rightBox, Main.panel._leftBox];

// Each monitor, with the top bar's height on the one that shows it, and the left and right edges of each of the bar's
// boxes no overlay covers.
export function monitorParts() {
    const panel = Main.layoutManager.panelBox;
    const kept = keptBoxes().flatMap(box => {
        const [left] = box.get_transformed_position();
        const [width] = box.get_transformed_size();
        return [left, left + width];
    });
    return Main.layoutManager.monitors.map(monitor => {
        const bar = monitor.index === Main.layoutManager.primaryIndex && panel.visible;
        return [
            monitor.x, monitor.y, monitor.width, monitor.height, monitor.geometry_scale, bar ? panel.height : 0,
            monitor.index === Main.layoutManager.primaryIndex, global.display.get_monitor_in_fullscreen(monitor.index),
            ...bar ? kept : kept.map(() => 0),
        ];
    });
}

// Full screen, maximized both ways, or as large as its monitor's work area, as a borderless game is. GNOME 49 asks
// is_maximized where earlier ones gave the ways it is maximized.
function fills(window) {
    if (window.is_fullscreen())
        return true;
    if (typeof window.is_maximized === 'function' ? window.is_maximized() : window.get_maximized() === Meta.MaximizeFlags.BOTH)
        return true;
    const frame = window.get_frame_rect();
    const area = Main.layoutManager.getWorkAreaForMonitor(window.get_monitor());
    return frame.width >= area.width && frame.height >= area.height;
}

// The top of the stack first. A window whose process the Shell does not know, as one of another host, is none, and so
// is one on no monitor yet, as while monitors change.
export function appWindows() {
    const workspace = global.workspace_manager.get_active_workspace();
    const focus = global.display.focus_window;
    return global.display.sort_windows_by_stacking(global.display.list_all_windows())
        .filter(window => APP_TYPES.includes(window.get_window_type()) && window.get_pid() > 0 && window.get_monitor() >= 0)
        .reverse()
        .slice(0, MOST_WINDOWS)
        .map(window => [
            window.get_pid(), window.get_monitor(), fills(window), window === focus,
            !window.minimized && window.located_on_workspace(workspace),
        ]);
}
