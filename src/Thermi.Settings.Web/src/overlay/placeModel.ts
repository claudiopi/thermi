import type { Monitor, Overlay, OverlayPlace, Rect, Snap, SnapSpot, Value } from '../bridge/bridge.g';
import type { TextKey } from '../texts/Texts';

// Where an overlay sits, as the Placement column and the page's subtitle say it: its spot, its display counted from
// the main one, and a display that is gone shown as the main one, as the overlay itself does.

type Say = (key: TextKey, ...blanks: (string | number)[]) => string;

export const cornerSpots: readonly SnapSpot[] = ['top-left', 'top-right', 'bottom-left', 'bottom-right'];

/** A snap spot's text key: `top-left` is `SnapSpot.TopLeft`. */
export function spotKey(spot: SnapSpot): TextKey {
  return `SnapSpot.${spot.replace(/(^|-)(\w)/g, (_, _dash: string, letter: string) => letter.toUpperCase())}`;
}

/** The displays as the window counts them: the main one first, the others in the order Windows gives them. */
export function displays(monitors: readonly Monitor[]): Monitor[] {
  return [...monitors.filter((one) => one.primary), ...monitors.filter((one) => !one.primary)];
}

export interface Placed {
  spot: SnapSpot;
  /** The display's place in `displays`, from 0. */
  display: number;
  /** Its display is not connected, so it shows on the main one. */
  gone: boolean;
  /** On the taskbar, how far its left edge sits from the taskbar's start, in pixels; none beside the notification area. */
  offset?: number;
}

/** The overlay's snap as it shows now, or null for one left where it was dropped. */
export function placedOf(overlay: Overlay, shown: readonly Monitor[]): Placed | null {
  if (overlay.snap === undefined && overlay.position !== undefined) {
    return null;
  }
  const snap: Snap = overlay.snap ?? { spot: 'taskbar' };
  const at = snap.monitor === undefined ? 0 : shown.findIndex((one) => one.id === snap.monitor);
  return { spot: snap.spot, display: Math.max(0, at), gone: at < 0, ...(snap.offset === undefined ? {} : { offset: snap.offset }) };
}

/**
 * Where a display's taskbar spot sits along it, as a share of its width: at the middle of the overlay where it shows, when
 * it sits on that taskbar, else at its offset, or at the end, beside the notification area, where choosing it puts it.
 */
export function alongOf(placed: Placed | null, display: number, monitor: Monitor, place: Rect | null): number {
  if (placed?.spot !== 'taskbar' || placed.display !== display) {
    return 1;
  }
  if (place !== null) {
    return (place.x + place.width / 2 - monitor.bounds.x) / monitor.bounds.width;
  }
  return placed.offset === undefined ? 1 : placed.offset / monitor.bounds.width;
}

/**
 * What the Position row says under its name: how a free overlay or one on the taskbar moves, why a taskbar spot floats
 * beside a taskbar on a side or one that hides, where a vertical one goes, or that one shows beside its taskbar where C#
 * says no room on it holds it, at `place`.
 */
export function positionHint(placed: Placed | null, vertical: boolean, shown: readonly Monitor[], place: OverlayPlace | null): TextKey | null {
  if (placed === null) {
    return 'OverlayPageText.FreeHint';
  }
  if (placed.spot !== 'taskbar') {
    return null;
  }
  const floats = shown[placed.display]?.floats;
  if (floats !== undefined) {
    return floats === 'side' ? 'OverlayPageText.TaskbarOnSide' : 'OverlayPageText.TaskbarHides';
  }
  if (vertical) {
    return 'OverlayPageText.AboveTaskbar';
  }
  return place?.beside === true ? 'OverlayPageText.NoRoomHint' : 'OverlayPageText.TaskbarHint';
}

/** The snap a spot of the map writes, as an overlay edit's value: the main display is left out, as the file does. */
export function snapAt(spot: SnapSpot, display: Monitor | undefined): { [field: string]: Value } {
  return display === undefined || display.primary ? { spot } : { spot, monitor: display.id };
}

/** "Move to display": the same spot on another display, a free overlay going to its top right. */
export function moveToDisplay(overlay: Overlay, display: Monitor): { [field: string]: Value } {
  return snapAt(overlay.snap?.spot ?? (overlay.position === undefined ? 'taskbar' : 'top-right'), display);
}

const capital = (text: string): string => text.charAt(0).toLocaleUpperCase() + text.slice(1);

/**
 * Where the overlay sits, as "On the taskbar" or "Top right corner, display 2". One C# shows beside its taskbar for want
 * of room on it, at `place`, is named by the right corner it shows in: the bottom one off GNOME's top bar.
 */
export function placeText(overlay: Overlay, shown: readonly Monitor[], say: Say, place: OverlayPlace | null = null): string {
  const placed = placedOf(overlay, shown);
  if (placed === null) {
    return say('NameText.Floating');
  }
  const bounds = shown[placed.display]?.bounds;
  const off = placed.spot === 'taskbar' && place?.beside === true && bounds !== undefined;
  const high = off && place.y + place.height / 2 < bounds.y + bounds.height / 2;
  const spot = capital(say(spotKey(off ? (high ? 'top-right' : 'bottom-right') : placed.spot)));
  return placed.display === 0 ? spot : say('OverlayPageText.SpotOnMonitor', spot, placed.display + 1);
}

/** A display's name on the map and in "Move to display". */
export function displayName(display: Monitor, index: number, say: Say): string {
  return display.primary ? say('OverlayPageText.MainDisplay', index + 1) : say('OverlayPageText.DisplayName', index + 1);
}

/**
 * What the map draws as boxes for an overlay: its copies, and a free one with copies itself, which they keep on its
 * monitor; a snapped overlay shows as its spot.
 */
export function mapWindows(places: readonly (OverlayPlace | null)[], overlay: number, free: boolean): OverlayPlace[] {
  const copies = places.flatMap((each) => (each?.copyOf === overlay ? [each] : []));
  const own = free && copies.length > 0 ? places[overlay] : null;
  return own === null || own === undefined ? copies : [own, ...copies];
}
