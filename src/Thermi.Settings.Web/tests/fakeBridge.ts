import type { BrowserContext, Page } from '@playwright/test';
import type { Bridge, DesktopPick, Edit, FakeState, Item, OracleCall, Overlay, Settings, Undone, UndoSteps, WindowReadings } from './bridgeTypes';
import { installFakeCatalog } from './fakes/fakeCatalog';
import { installFakeFixes } from './fakes/fakeFixes';
import { installFakeHistory } from './fakes/fakeHistory';
import { installFakeLooks } from './fakes/fakeLooks';
import { installFakePictures } from './fakes/fakePictures';
import { fakeState } from './fakes/fakeState';
import { installFakeViews } from './fakes/fakeViews';
import { installFakeWindow } from './fakes/fakeWindow';
import { askOracle } from './oracle';
import { settled } from './pageChecks';

export { expect } from '@playwright/test';
export * from './axeChecks';
export * from './bridgeTypes';
export * from './fakes/fakeState';
export { test } from './oracle';
export * from './pageChecks';

// The page's tests fake the C# side behind the bridge, from the recorded snapshots, and check what
// the settings hold afterwards: never a text, the DOM's shape, or that a call was made.

// Runs in the page, before its own script, so it may use nothing from this module but its types. What the C# side
// decides, each edit, undo, redo, gesture and saved look, the fake never decides: it asks the oracle for the real
// bridge's answer to the same call from the same start, and takes the settings, looks and undo steps it then showed.
function installFake(initial: FakeState): void {
  const state = initial;
  const listeners: ((change: { sensors: boolean }) => void)[] = [];
  const readingListeners: ((readings: WindowReadings) => void)[] = [];
  const pickers: ((pick: DesktopPick) => void)[] = [];
  // A listener, kept until the page takes it back, as the host's script keeps it.
  const listen = <T>(list: T[], listener: T): (() => void) => {
    list.push(listener);
    return () => {
      list.splice(list.indexOf(listener), list.includes(listener) ? 1 : 0);
    };
  };
  let steps: UndoSteps = { undo: null, redo: null };
  // The settings' changes, and the last of them the page has read, none before its first read: a test reads the
  // settings only once the page has.
  let changes = 0;
  let read = -1;
  // The answers on their way from the oracle, a round trip to the test that a busy PC makes long: until they come, the
  // page still shows what it showed before the call.
  let answering = 0;
  // Who waits for the page to catch up, woken as an answer lands or the page reads the settings: a task later, once the
  // page has asked what it asks on what came, as the texts it reads once the settings and the status are in.
  const waiting: (() => void)[] = [];
  const caught = (): boolean => answering === 0 && read === changes;
  const wake = (): void => {
    if (!caught()) {
      return;
    }
    const later = new MessageChannel();
    later.port1.onmessage = () => {
      later.port1.close();
      if (caught()) {
        waiting.splice(0).forEach((done) => done());
      }
    };
    later.port2.postMessage(null);
  };
  const answered = async <T>(answer: Promise<T> | undefined): Promise<T | undefined> => {
    answering += 1;
    try {
      return await answer;
    } finally {
      answering -= 1;
      wake();
    }
  };
  // As C# tells it, with whether the sensors or the service may have changed.
  const changed = (sensors = false): void => {
    changes += 1;
    listeners.forEach((listener) => listener({ sensors }));
  };

  // As the real bridge's wire, a missing argument goes as null; a call the oracle lacks rejects, as one C# fails.
  const ask = async (method: OracleCall['method'], ...args: unknown[]): Promise<unknown> => {
    const answer = await answered(window.thermiOracle?.({ method, args: args.map((arg) => arg ?? null) }));
    if (answer === undefined || answer === null || 'missing' in answer) {
      throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
    }
    state.settings = answer.settings ?? state.settings;
    state.looks = answer.looks ?? state.looks;
    state.worn = answer.worn ?? state.worn;
    steps = answer.steps;
    changed();
    if (answer.error !== undefined) {
      throw new Error(answer.error);
    }
    return answer.result ?? null;
  };

  // As `ask`, for the fans' calls, whose answers are the service's and C#'s and change no settings, look or undo step.
  const askFans = async <T>(method: OracleCall['method'], ...args: unknown[]): Promise<T> => {
    const answer = await answered(window.thermiOracle?.({ method, args: args.map((arg) => arg ?? null) }));
    if (answer === undefined || answer === null || 'missing' in answer) {
      throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
    }
    if (answer.error !== undefined) {
      throw new Error(answer.error);
    }
    return answer.result as T;
  };

  // What the window opened on, held while the state holds it late, as a busy C# side answers it after the settings.
  const startsHeld: (() => void)[] = [];
  window.thermiFake = {
    state,
    // New values of the same sensors are a second's readings, as C# raises them; anything else is a change.
    set(change) {
      const ids = (sensors: FakeState['sensors']): string => sensors.map((sensor) => sensor.id).join('\n');
      const readings = Object.keys(change).every((key) => key === 'sensors') && change.sensors !== undefined && ids(change.sensors) === ids(state.sensors);
      Object.assign(state, change);
      if (!state.startLate) {
        startsHeld.splice(0).forEach((answer) => answer());
      }
      if (readings) {
        // With the view and the status they give, as C# sends them.
        const bridge = window.thermi;
        void Promise.all([bridge?.view(), bridge?.status()]).then(([view, status]) => {
          if (view !== undefined && status !== undefined) {
            readingListeners.forEach((listener) => listener({ view, status }));
          }
        });
      } else {
        changed('sensors' in change || 'service' in change);
      }
    },
    pick: (pick) => pickers.forEach((picker) => picker(pick)),
    answered,
    caughtUp: async () =>
      new Promise<void>((done) => {
        waiting.push(done);
        wake();
      }),
  };

  // The views, the look files, the pictures, the catalog, the history, the finder and the window's status are each installed apart, after this.
  const notInstalled = async (): Promise<never> => Promise.reject(new Error('A part of the fake is not installed.'));
  window.thermi = {
    settings: async () => {
      read = changes;
      wake();
      return structuredClone(state.settings);
    },
    problem: async () => state.problem,
    edit: async (edit: Edit) => (await ask('edit', edit)) as string | null,
    gesture: async (active) => {
      await ask('gesture', active);
    },
    view: notInstalled,
    preview: notInstalled,
    lookSamples: notInstalled,
    welcome: notInstalled,
    presets: notInstalled,
    tipsSeen: async () => {
      await ask('tipsSeen');
    },
    chart: async () => null,
    spanChart: notInstalled,
    exportSpan: notInstalled,
    historySize: notInstalled,
    clearHistory: notInstalled,
    exitThermi: async () => undefined,
    runningApps: async () => state.runningApps,
    processes: async (sort) => (sort === null ? null : state.processes),
    fans: async () => askFans('fans'),
    setFan: async (fan, choice) => askFans('setFan', fan, choice),
    markPump: async (fan) => askFans('markPump', fan),
    giveFansBack: async () => askFans('giveFansBack'),
    switchFans: async (ask) => askFans('switchFans', ask),
    endProgram: async () => null,
    programFace: async () => null,
    systemMonitor: async () => state.systemMonitor,
    openSystemMonitor: async () => {
      state.monitorOpened += 1;
    },
    undo: async () => (await ask('undo')) as Undone | null,
    redo: async () => (await ask('redo')) as Undone | null,
    status: notInstalled,
    steps: async () => steps,
    about: notInstalled,
    checkUpdates: async () => undefined,
    restartToUpdate: notInstalled,
    turnUpdatesOn: notInstalled,
    open: notInstalled,
    agents: notInstalled,
    copy: notInstalled,
    // Windows' clipboard, held by another app, fails the paste before C# reads any look.
    pasteLook: async (overlay) => (state.clipboard === null ? 'Refusal.PasteFailed' : ((await ask('importLook', overlay, state.clipboard)) as string | null)),
    snapshot: async () => ({
      service: state.service,
      sensors:
        state.service === 'stopped'
          ? []
          : state.sensors.map((sensor) => ({ ...sensor, name: state.settings.sensorNames?.[sensor.id] ?? sensor.name })),
    }),
    history: async (id) => {
      const value = state.service === 'running' ? (state.sensors.find((sensor) => sensor.id === id)?.value ?? null) : null;
      return Array.from({ length: 600 }, () => value);
    },
    texts: async () => state.texts,
    monitors: async () => state.monitors,
    places: async () => state.places,
    report: async () => undefined,
    looks: async () => state.looks,
    worn: async () => state.worn,
    saveLook: async (overlay, name) => (await ask('saveLook', overlay, name)) as string | null,
    renameLook: async (name, to) => (await ask('renameLook', name, to)) as string | null,
    deleteLook: async (name) => (await ask('deleteLook', name)) as string | null,
    exportLook: notInstalled,
    exportSavedLook: notInstalled,
    // Windows' file dialog, cancelled, gives C# no look to read.
    importLook: async (overlay, text) => {
      const picked = text ?? state.importFile;
      return picked === null ? null : ((await ask('importLook', overlay, picked)) as string | null);
    },
    catalog: notInstalled,
    // What a search finds and marks is C#'s, so the fake asks the oracle, as for an edit; it changes nothing.
    search: async (query, among) => {
      const answer = await answered(window.thermiPure?.({ method: 'search', args: [query, among] }));
      if (answer === undefined || 'missing' in answer) {
        throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
      }
      return answer.result as Awaited<ReturnType<Bridge['search']>>;
    },
    findCpuFan: notInstalled,
    cancelFind: notInstalled,
    finder: async () => state.finder,
    installDriver: async () => {
      if (state.driverAnswer === 'failed') {
        throw new Error('The install failed.');
      }
      if (state.driverAnswer === 'refused') {
        return 'not-installed';
      }
      if (state.driverAnswer === 'restart') {
        return 'restart-windows';
      }
      state.sensors = state.sensors.map((sensor) => (sensor.hardwareType === 'Cpu' && sensor.value === 0 ? { ...sensor, value: 50 } : sensor));
      changed(true);
      return 'installed';
    },
    startService: async () => {
      if (state.serviceAnswer === 'refused') {
        return false;
      }
      state.service = 'running';
      changed(true);
      return true;
    },
    installExtension: notInstalled,
    fix: notInstalled,
    // The window's own state, which only the maximize button changes in a page; a move or a close is only counted.
    caption: async (action) => {
      state.moves += action === 'move' ? 1 : 0;
      state.closes += action === 'close' ? 1 : 0;
      if (action === 'maximize') {
        state.maximized = !state.maximized;
        changed();
      }
    },
    startOverlay: notInstalled,
    restore: async () => {
      state.problem = null;
      changed();
    },
    startWithWindows: async () => state.startWithWindows,
    setStartWithWindows: async (on) => {
      state.startWithWindows = on;
      changed();
    },
    hotkeyHeld: async (combination) => {
      if (state.failingHotkeys.includes(combination)) {
        throw new Error('The check failed.');
      }
      return state.heldHotkeys.includes(combination);
    },
    restHotkeys: async (rest) => {
      state.hotkeysResting = rest;
      changed();
    },
    changed: (listener) => listen(listeners, listener),
    readings: (listener) => listen(readingListeners, listener),
    // The real overlays are the fake's: what the page tells them it edits is kept, and a test picks on them.
    editing: async (overlay, selected, pointed) => {
      state.editing = { overlay, selected, pointed };
    },
    picked: (listener) => listen(pickers, listener),
    start: async () => (state.startLate ? new Promise((resolve) => startsHeld.push(() => resolve(state.start))) : state.start),
  };
}

// Runs in the page after every other part of the fake. While the state holds replies late, each read is answered with
// what the C# side held when it was asked, as a busy bridge answers, and the answers wait for the test to let them go.
function installLateReplies(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi as unknown as Record<string, (...args: unknown[]) => Promise<unknown>> | undefined;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const held: (() => void)[] = [];
  // A method's answer waits for the test to let it go when it was late as it was asked, or is late once it is answered.
  const hold = (method: string, late: { asked?: () => boolean; answered?: () => boolean }): void => {
    const answer = bridge[method];
    if (answer === undefined) {
      throw new Error(`The fake has no ${method}.`);
    }
    bridge[method] = async (...args: unknown[]) => {
      const askedLate = late.asked?.() ?? false;
      const now = await answer(...args);
      return askedLate || (late.answered?.() ?? false) ? new Promise((resolve) => held.push(() => resolve(now))) : now;
    };
  };
  for (const method of ['settings', 'view', 'snapshot', 'texts', 'status', 'steps', 'problem', 'startWithWindows', 'chart', 'catalog', 'presets']) {
    hold(method, { answered: () => fake.state.lateReplies });
  }
  // Whether the page has heard of the last change: a chart it asks as it hears, with the change's own reads, comes, and one
  // asked after, as the change's render asks, is held while the state holds charts late. This listener is the first.
  let heard = false;
  window.thermi?.changed(() => {
    heard = false;
    queueMicrotask(() => {
      heard = true;
    });
  });
  for (const method of ['chart', 'spanChart']) {
    hold(method, { asked: () => fake.state.lateCharts && heard });
  }
  fake.release = () => {
    fake.state.lateReplies = false;
    held.splice(0).reverse().forEach((answer) => answer());
  };
}

/** Opens the page on a fake of the C# side holding the given state, its settings as C# shows that file. */
export async function openWindow(page: Page, state: FakeState = fakeState()): Promise<void> {
  await page.addInitScript(installFake, await askOracle(page, state));
  await page.addInitScript(installFakeViews);
  await page.addInitScript(installFakeLooks);
  await page.addInitScript(installFakePictures);
  await page.addInitScript(installFakeCatalog);
  await page.addInitScript(installFakeFixes);
  await page.addInitScript(installFakeHistory);
  await page.addInitScript(installFakeWindow);
  await page.addInitScript(installLateReplies);
  await page.goto('/');
  // A person's first key comes once the window shows its settings, not while the page is still starting; on the
  // welcome, which comes over them once C# answers it apart, once its first choice has the focus it takes.
  await page.evaluate(async () => window.thermiFake?.caughtUp());
  if (state.welcome.length > 0) {
    await page.waitForFunction(() => document.activeElement?.getAttribute('role') === 'radio');
  }
  await page.evaluate(settled);
}

/** Lets the answers a late fake holds go, the newest first. */
export async function releaseReplies(page: Page): Promise<void> {
  await page.evaluate(() => window.thermiFake?.release?.());
}

/** A page of its own on the given state, for a table whose rows each start apart. */
export async function windowWith(context: BrowserContext, state: FakeState): Promise<Page> {
  const page = await context.newPage();
  await openWindow(page, state);
  return page;
}

/**
 * What the fake holds now: the settings the page's edits left, and the rest of the C# side, once the page has read
 * them and drawn what it read, so the test's next key lands on the page as it shows them, as a person's does.
 */
export async function fakeOf(page: Page): Promise<FakeState> {
  await page.evaluate(async () => window.thermiFake?.caughtUp());
  await page.evaluate(settled);
  return page.evaluate(() => {
    if (window.thermiFake === undefined) {
      throw new Error('The fake bridge is not installed.');
    }
    return window.thermiFake.state;
  });
}

export async function settingsOf(page: Page): Promise<Settings> {
  return (await fakeOf(page)).settings;
}

/** Moves the fake's state on, as the C# side would: the service stops, readings change, the finder ends. */
export async function setFake(page: Page, change: Partial<FakeState>): Promise<void> {
  await page.evaluate((next) => window.thermiFake?.set(next), change);
}

export function itemOf(settings: Settings, id: string): Item {
  const item = settings.overlays.flatMap((overlay) => overlay.items).find((candidate) => candidate.id === id);
  if (item === undefined) {
    throw new Error(`The settings have no item ${id}.`);
  }
  return item;
}

export function overlayOf(settings: Settings, index: number): Overlay {
  const overlay = settings.overlays[index];
  if (overlay === undefined) {
    throw new Error(`The settings have no overlay ${index}.`);
  }
  return overlay;
}
