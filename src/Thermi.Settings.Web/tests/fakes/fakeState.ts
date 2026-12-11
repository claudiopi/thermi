import { readFileSync } from 'node:fs';
import type { FakeState, Item, Overlay } from '../bridgeTypes';
import { recording, text, texts } from '../pageChecks';

// The state a test starts the fake from: what the C# side would hold on the author's PC.

function defaultItems(): Item[] {
  return [
    { id: 'cpu.temperature', name: text('MetricName.CpuTemperature'), metric: 'cpu.temperature', threshold: { warning: 90, critical: 95 } },
    { id: 'fan.cpu', name: text('MetricName.CpuFan'), metric: 'fan.cpu' },
    { id: 'cpu.load', name: text('MetricName.CpuLoad'), metric: 'cpu.load' },
    { id: 'cpu.power', name: text('MetricName.CpuPower'), metric: 'cpu.power' },
    { id: 'gpu.load', name: text('MetricName.GpuLoad'), metric: 'gpu.load' },
    { id: 'ram.used', name: text('MetricName.RamUsed'), metric: 'ram.used', warnBy: { metric: 'ram.load' } },
  ];
}

// The presets as C# offers them on the admin recording, their pictures aside, on the taskbar and in a corner, which
// Thermi.Tests' WelcomeTests holds to C#.
const offered = JSON.parse(readFileSync(new URL('../oracle/welcome.json', import.meta.url), 'utf8')) as Record<'taskbar' | 'corner', FakeState['welcome']>;

/** The welcome as C# shows it: a start that opened the window on the welcome sets it as the state's. */
export const welcomed = offered.taskbar;

/** The second monitor's EDID id; the primary one is left out of a snap. */
export const secondMonitor = 'DEL-A1B2-7XQ9K13';

/** Two overlays, the default one on the taskbar and a GPU one at the top right, two monitors and the admin recording. */
export function fakeState(change: Partial<FakeState> = {}): FakeState {
  const taskbar: Overlay = { name: 'Taskbar', items: defaultItems() };
  const topRight: Overlay = {
    name: 'Top right',
    snap: { spot: 'top-right' },
    items: [
      { id: 'gpu.temperature', name: text('MetricName.GpuTemperature'), metric: 'gpu.temperature', threshold: { warning: 80, critical: 88 } },
    ],
  };
  return {
    settings: { version: 6, overlays: [taskbar, topRight] },
    defaultOverlay: structuredClone(taskbar),
    sensors: recording('admin'),
    service: 'running',
    overlayRunning: true,
    problem: null,
    driverAnswer: 'accepted',
    serviceAnswer: 'accepted',
    overlayAnswer: 'accepted',
    monitors: [
      {
        id: 'SAM-7F0A-H4ZR900123',
        primary: true,
        bounds: { x: 0, y: 0, width: 2560, height: 1440 },
        workArea: { x: 0, y: 0, width: 2560, height: 1392 },
        scale: 1.5,
        taskbar: true,
        edge: 'bottom',
      },
      {
        id: secondMonitor,
        primary: false,
        bounds: { x: 2560, y: 0, width: 1920, height: 1080 },
        workArea: { x: 2560, y: 0, width: 1920, height: 1032 },
        scale: 1,
        taskbar: true,
        edge: 'bottom',
      },
    ],
    places: [],
    looks: { Night: { pills: 'dark', opacity: { background: 0.4 }, font: 'bahnschrift', corners: 'soft' } },
    // C#'s, from the oracle's start.
    worn: [],
    unreported: {},
    exported: null,
    importFile: null,
    clipboard: null,
    runningApps: [],
    processes: null,
    systemMonitor: null,
    monitorOpened: 0,
    fansRead: 0,
    fansSet: 0,
    startWithWindows: false,
    autoUpdates: { on: true, lock: null, noticeOnly: false, channel: { beta: false, lock: null } },
    updatesAnswer: 'done',
    updatesAsked: [],
    updateReady: false,
    restarts: [],
    repository: false,
    released: null,
    opened: [],
    agents: {
      command: 'claude mcp add thermi -- thermi-cli mcp',
      file: '{\n  "mcpServers": {\n    "thermi": {\n      "command": "thermi-cli",\n      "args": [\n        "mcp"\n      ]\n    }\n  }\n}',
      // One change, so every check of the Settings page sees the list too.
      changes: [
        {
          when: '11/26/2026 9:41 AM',
          did: text('AgentDid.Edit'),
          what: `${text('ChangedField.History')} ${text('HistoryMode.On')} → ${text('HistoryMode.Off')}`,
        },
      ],
    },
    heldHotkeys: [],
    failingHotkeys: [],
    hotkeysResting: false,
    finder: { phase: 'idle', pick: null },
    finderPick: null,
    texts: texts(),
    languages: (['en', 'es'] as const).map((code) => ({ code, name: texts(code)['UiText.LanguageName'] ?? code })),
    welcome: [],
    // C#'s: across on the taskbar, upright in the top right corner.
    presets: [offered.taskbar, offered.corner],
    start: null,
    editing: null,
    lateReplies: false,
    lateTabs: false,
    tabsFail: false,
    lateCharts: false,
    startLate: false,
    lateDesktop: false,
    os: 'windows',
    accent: null,
    contrast: false,
    maximized: false,
    moves: 0,
    closes: 0,
    // A Mac's host says its menu bar, as no other does.
    bar: change.os === 'macos' ? 'menu-bar' : 'taskbar',
    extension: null,
    extensionAnswer: 'accepted',
    signOuts: 0,
    historyCleared: false,
    clearFails: false,
    exportRefused: null,
    span: null,
    games: null,
    cliOnPath: true,
    cliAnswer: 'done',
    notices: 'allowed',
    noticeSettings: 0,
    ...change,
  };
}

const reading = (state: FakeState, of: (hardwareType: string) => boolean): FakeState => ({
  ...state,
  sensors: state.sensors.map((sensor) => (of(sensor.hardwareType) ? { ...sensor, value: null } : sensor)),
});

/**
 * What real hardware does that a recording on a good day never shows, each a start of its own or a change the C# side
 * raises once the page is open: a reading that is no number, which the bridge's JSON carries as null; every reading
 * missing; readings that froze, which C# says by calling the service stale; the CPU's sensors gone mid-session, as a
 * driver that resets drops them.
 */
export const hostile: { name: string; start: () => FakeState; then?: (state: FakeState) => Partial<FakeState> }[] = [
  { name: 'NoNumber', start: () => reading(fakeState(), (type) => type === 'Cpu') },
  { name: 'NothingReads', start: () => reading(fakeState(), () => true) },
  { name: 'Frozen', start: () => fakeState({ service: 'stale' }) },
  { name: 'SensorsGo', start: fakeState, then: (state) => ({ sensors: state.sensors.filter((sensor) => sensor.hardwareType !== 'Cpu') }) },
];
