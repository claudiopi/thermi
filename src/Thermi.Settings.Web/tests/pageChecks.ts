import type { Locator, Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import type { Sensor } from './bridgeTypes';

// What the page's tests read from the repo and do on the page: the recordings, the texts by key, the rows by role,
// and when the page has settled.

const repo = new URL('../../../', import.meta.url);

function repoFile(path: string): string {
  return readFileSync(new URL(path, repo), 'utf8');
}

/** A recording's sensors, as the service read them on the author's PC. */
export function recording(name: 'admin' | 'no-admin' | 'admin-net-disk'): Sensor[] {
  const file = repoFile(`tests/Thermi.Tests/Recordings/ryzen-9950x-rtx-5060-ti-${name}.json`);
  return (JSON.parse(file) as { sensors: Sensor[] }).sensors;
}

/**
 * The recorded PC with its adapters and drive, plus a second drive made up from its first, and, for a laptop, a battery
 * as LibreHardwareMonitor reports one: a charge, a rate while it discharges and a time that Windows estimates.
 */
export function withDrivesAndBattery(laptop: boolean): Sensor[] {
  const sensors = recording('admin-net-disk');
  const drive = sensors.filter((sensor) => sensor.hardwareType === 'Storage');
  const second = drive.map((sensor) => ({
    ...sensor,
    id: sensor.id.replace(/^\/(\w+)\/\d+/, '/$1/9'),
    hardware: 'Samsung SSD 870 EVO 1TB',
    value: sensor.value === null ? null : sensor.value / 3,
  }));
  const battery: Sensor[] = [
    { id: '/battery/bat0/level/0', hardwareType: 'Battery', hardware: 'LGC 5B10W51867', type: 'Level', name: 'Charge Level', value: 64 },
    { id: '/battery/bat0/power/0', hardwareType: 'Battery', hardware: 'LGC 5B10W51867', type: 'Power', name: 'Discharge Rate', value: -12.4 },
    { id: '/battery/bat0/timespan/0', hardwareType: 'Battery', hardware: 'LGC 5B10W51867', type: 'TimeSpan', name: 'Remaining Time (Estimated)', value: 8040 },
  ];
  return [...sensors, ...second, ...(laptop ? battery : [])];
}

/** The recorded PC with a game in front, as the service and the overlay read it: its frame rate and its longest frame. */
export function withGame(): Sensor[] {
  return [
    ...recording('admin'),
    { id: '/game/0/framerate/0', hardwareType: 'Game', hardware: 'Game', type: 'FrameRate', name: 'FPS', value: 72 },
    { id: '/game/0/frametime/0', hardwareType: 'Game', hardware: 'Game', type: 'FrameTime', name: 'Frame time', value: 18.4 },
  ];
}

const translations = new Map<string, Record<string, string>>();

/** The texts of a language, keyed `Enum.Member`, as the bridge gives them to the page. */
export function texts(language: 'en' | 'es' = 'en'): Record<string, string> {
  const known = translations.get(language);
  if (known !== undefined) {
    return known;
  }
  const xml = repoFile(`src/Thermi.Core/Translations/Texts${language === 'en' ? '' : `.${language}`}.resx`);
  const read: Record<string, string> = {};
  for (const match of xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)) {
    read[match[1] ?? ''] = (match[2] ?? '')
      .replaceAll('&lt;', '<')
      .replaceAll('&gt;', '>')
      .replaceAll('&quot;', '"')
      .replaceAll('&apos;', "'")
      .replaceAll('&amp;', '&');
  }
  translations.set(language, read);
  return read;
}

/** An English text by its key, with its blanks filled, to find an element by its accessible name. */
export function text(key: string, ...blanks: (string | number)[]): string {
  const value = texts()[key];
  if (value === undefined) {
    throw new Error(`Texts.resx has no ${key}.`);
  }
  return value.replace(/\{(\d+)\}/g, (blank: string, index: string) => String(blanks[Number(index)] ?? blank));
}

/** A name that starts with the given one, for rows whose name goes on with their place or count. */
export function startingWith(name: string): RegExp {
  return new RegExp(`^${escaped(name)}`);
}

/** A name that ends with the given one, for a row named by what C# names, as a fan, in a language of its own. */
export function endingWith(name: string): RegExp {
  return new RegExp(`${escaped(name)}$`);
}

function escaped(name: string): string {
  return name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** The pseudo-language: every text 40 % longer and in brackets, so a cut one shows. */
export function pseudo(english: Record<string, string>): Record<string, string> {
  return Object.fromEntries(Object.entries(english).map(([key, value]) => [key, `[${value}${'·'.repeat(Math.ceil(value.length * 0.4))}]`]));
}

/** The list of overlays, pills and items. */
export function list(page: Page): Locator {
  return page.getByRole('tree');
}

/** The row the list has selected. */
export function selectedRow(page: Page): Locator {
  return list(page).getByRole('treeitem', { selected: true });
}

/** Selects a row of the list by its name, as a click would. */
export async function select(page: Page, name: string): Promise<void> {
  await list(page).getByRole('treeitem', { name: startingWith(name) }).first().click();
}

/** A toast: passing news that moves nothing. */
export function toast(page: Page): Locator {
  return page.getByRole('status').filter({ visible: true });
}

/**
 * Runs in the page: done once a frame, and then the work the page queued before it, changed nothing, which is what a
 * person sees. Two frames are not enough: a busy browser draws its next frame before the page's queued work, as React's
 * render is, so a check two frames on can meet the page halfway through. A message posted after a frame comes after it.
 */
export async function settled(): Promise<void> {
  await new Promise<void>((done) => {
    let changed = true;
    const changes = new MutationObserver(() => {
      changed = true;
    });
    changes.observe(document.body, { subtree: true, childList: true, attributes: true, characterData: true });
    const next = (): void => {
      requestAnimationFrame(() => {
        const after = new MessageChannel();
        after.port1.onmessage = () => {
          after.port1.close();
          if (changed) {
            changed = false;
            next();
          } else {
            changes.disconnect();
            done();
          }
        };
        after.port2.postMessage(null);
      });
    };
    next();
  });
}

/** Opens a combobox by keys and picks the option whose name is typed. */
export async function chooseByKeys(page: Page, combobox: Locator, option: string): Promise<void> {
  await combobox.focus();
  await combobox.press('Alt+ArrowDown');
  await page.keyboard.type(option);
  await page.keyboard.press('Enter');
}

/**
 * Presses keys on a control as a person does, on one they see: one out of view, focused, WebKit scrolls into view only at
 * its next frame, after the keys, and so after what the test read of the page.
 */
export async function pressOn(control: Locator, ...keys: string[]): Promise<void> {
  await control.scrollIntoViewIfNeeded();
  await control.focus();
  for (const key of keys) {
    await control.press(key);
  }
}
