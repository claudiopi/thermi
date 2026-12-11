// What the page's tests fake behind the bridge, whose shapes the build generates from the C# side.

import type {
  AgentsView,
  AutoUpdates,
  ChartView,
  DesktopBar,
  DesktopPick,
  ExtensionState,
  HostOs,
  FinderView,
  GamesView,
  Language,
  Mark,
  Monitor,
  Overlay,
  OverlayPlace,
  PresetView,
  Problem,
  ProcessView,
  RunningApp,
  SystemMonitor,
  Sensor,
  Service,
  Settings,
  SpanAsk,
  Style,
  UndoSteps,
  UpdatesChange,
  WindowCaption,
  WornLook,
} from '../src/bridge/bridge.g';

export type * from '../src/bridge/bridge.g';

/** Everything the C# side holds that the page can see, which a test sets and reads back. */
export interface FakeState {
  settings: Settings;
  defaultOverlay: Overlay;
  sensors: Sensor[];
  service: Service;
  overlayRunning: boolean;
  problem: Problem | null;
  /** Failed is the call itself failing, as an exception on the C# side rejects it; restart, a driver that loads only once Windows restarts. */
  driverAnswer: 'accepted' | 'refused' | 'failed' | 'restart';
  serviceAnswer: 'accepted' | 'refused';
  /** Refused is a Start that started no overlay, as C# answers where neither the unit nor a run of its own started. */
  overlayAnswer: 'accepted' | 'refused';
  monitors: Monitor[];
  /**
   * Where each overlay shows, and whether beside its taskbar, as C# works it out; with none, as before C# answers, the map's
   * taskbar spot sits at the offset.
   */
  places: (OverlayPlace | null)[];
  looks: Record<string, Style>;
  /** The look each overlay wears, as C# decides it from the settings and the saved looks. */
  worn: (WornLook | null)[];
  /**
   * What each item's row says in place of its value while the PC reports nothing for it, by the item's id, as C# says it
   * in the item's view; Core decides which and tests it, so the fake only carries it.
   */
  unreported: Record<string, string>;
  exported: string | null;
  /** The text of the look file Windows' dialog picks for an import, or null when it is cancelled. */
  importFile: string | null;
  /** The text Windows' clipboard holds for a paste, or a copy put there, or null while another app holds the clipboard. */
  clipboard: string | null;
  /** The apps running with a window, as C# lists them for the person to mark one. */
  runningApps: RunningApp[];
  /** The busiest programs C# lists; null where it lists none. */
  processes: ProcessView | null;
  /** The sensor service's fans, a scene of the oracle's fake service by its name; none where it reports no fan. */
  fans?: FansScene;
  /** How many times the page read the fans, and how many changes of them it sent. */
  fansRead: number;
  fansSet: number;
  /** The OS's own monitor the busiest page offers, null where none is found; and how often the page opened it. */
  systemMonitor: SystemMonitor | null;
  monitorOpened: number;
  startWithWindows: boolean;
  /** General's updates switch and channel as C# reads them from the OS, which About carries. */
  autoUpdates: AutoUpdates;
  /** How the OS's prompt answers each change of the switch or the channel, as the test sets it; and each change that reached C#. */
  updatesAnswer: UpdatesChange;
  updatesAsked: { call: 'setAutoUpdates' | 'setUpdateChannel'; to: boolean }[];
  /** Whether a version ready waits with its switch not held, which About and the title bar offer to restart into; and where the window was as each did. */
  updateReady: boolean;
  restarts: DesktopPick[];
  /** Whether the system's package manager brings the updates, from the repository thermi's package added. */
  repository: boolean;
  /** The newer release C# found on GitHub, which About links to, or null; and each link the page opened. */
  released: string | null;
  opened: string[];
  /** The AI agents section as C# words it: the setups for thermi-cli, and the last changes agents made. */
  agents: AgentsView;
  heldHotkeys: string[];
  /** Combinations whose check fails, as an exception on the C# side rejects it. */
  failingHotkeys: string[];
  hotkeysResting: boolean;
  finder: FinderView;
  finderPick: string | null;
  texts: Record<string, string>;
  /** Every translation, each named in its own language. */
  languages: Language[];
  /** C#'s welcome, its pictures aside, where the window opened on it, as the overlay's first start opens it; else none. */
  welcome: Omit<PresetView, 'picture'>[];
  /**
   * C#'s presets for each overlay, their pictures aside, in the orientation it offers where the overlay sits; asked for
   * the other, C# paints them in it.
   */
  presets: Omit<PresetView, 'picture'>[][];
  /** What the window was opened on, as a double-click on a value asks, or null. */
  start: DesktopPick | null;
  /** What the page last told the real overlay it edits: the overlay, the selected item and the item pointed at. */
  editing: { overlay: number | null; selected: string | null; pointed: string | null } | null;
  /** While true, every read is answered with what C# held when asked, but only once a test lets the answers go. */
  lateReplies: boolean;
  /** While true, the fans and the busiest programs are answered only once a test lets them go, as a slow first listing is. */
  lateTabs: boolean;
  /** While true, the fans and the busiest programs are refused, as a bridge whose call throws. */
  tabsFail: boolean;
  /**
   * While true, a chart asked once the page has heard of a change, as the render that change commits asks it, is answered
   * only once a test lets it go: as Edge holds a commit's layout behind a font it looks up for the first time.
   */
  lateCharts: boolean;
  /** While true, what the window opened on is answered only once a test sets it false, the settings on time. */
  startLate: boolean;
  /**
   * While true, the desktop's answer, which every read of the status and the texts waits on, comes ten frames late, as a
   * busy runner's round trip to the test can: a key or a click then comes before the page draws what came before it.
   */
  lateDesktop: boolean;
  /** The OS the host runs on, 'windows' or 'linux' as C# names it, which decides the fixes C# offers. */
  os: string;
  /** The desktop's accent, as Linux's settings portal gives it, or null. */
  accent: string | null;
  /** The bar an overlay snaps onto as onto the taskbar, as C# names it, whose words name it. */
  bar: string;
  /** Whether the window is maximized, which the caption the page draws on Linux says. */
  maximized: boolean;
  /** How many times the page asked the window to move from its title row. */
  moves: number;
  /** How many times the page asked the window to close. */
  closes: number;
  /** Whether the desktop is in high contrast, as Linux's settings portal says. */
  contrast: boolean;
  /** Where thermi's GNOME Shell extension is in a GNOME session, as C# names it, or null for none. */
  extension: string | null;
  /** What GNOME's prompt for the extension answers. */
  extensionAnswer: 'accepted' | 'refused';
  /** How many times the page asked GNOME to sign out, which leaves the extension unread until the next sign-in. */
  signOuts: number;
  /** Whether the page cleared the history, after which C# answers its charts and size from none. */
  historyCleared: boolean;
  /** Whether the clear fails, as an exception on the C# side rejects it, and clears nothing. */
  clearFails: boolean;
  /** What C# answers an export: null when written, else the key of why the file refused it, as `HistoryChartTests` proves it answers. */
  exportRefused: string | null;
  /** The span of the history the page last asked C# for, and C#'s answer, or null before it asked one. */
  span: { ask: SpanAsk; chart: ChartView | null } | null;
  /** The games C# last answered an item's options with, or null before it answered any. */
  games: GamesView | null;
  /** Whether a shell finds thermi-cli, which only a Mac's app may leave off the PATH. */
  cliOnPath: boolean;
  /** What macOS's prompt for an administrator answers, to link thermi-cli onto the PATH. */
  cliAnswer: 'done' | 'refused' | 'failed';
  /** Whether the person let thermi show its notifications, as macOS says. */
  notices: 'allowed' | 'declined';
  /** How many times the page opened thermi's notifications in System Settings, where only the person turns them on. */
  noticeSettings: number;
}

/** A call of the page that changes what the C# side holds, as the bridge's wire carries it. */
export interface OracleCall {
  method: 'edit' | 'gesture' | 'undo' | 'redo' | 'tipsSeen' | 'saveLook' | 'renameLook' | 'deleteLook' | 'importLook'
    | 'fansSeen' | 'fans' | 'setFan' | 'markPump' | 'agreeFan' | 'giveFansBack' | 'switchFans';
  args: unknown[];
}

/**
 * A call whose answer holds whatever came before it, which the oracle keeps apart from any start: the bridge's search;
 * the fake catalog's, which Core answers from the sensors, the language and the names it gives; the fake window's
 * desktop, which Core answers from what the host says of it and the language; and the history's calls, which C#
 * answers on a recorded history from the settings, sensors and language they name, and whether the page cleared it.
 */
export interface PureCall {
  method: 'search' | 'catalogSearch' | 'desktop' | 'spanChart' | 'games' | 'historySize' | 'clearHistory';
  args: unknown[];
}

/**
 * What Core decides of a desktop: the fields of the window's status it sets, whether it offers the driver, and the texts
 * it says in the desktop's own words, by the key of each. The bridge leaves out a field that is null.
 */
export interface DesktopAnswer {
  offersDriver: boolean;
  os: HostOs;
  accent?: string;
  extension?: ExtensionState;
  contrast: boolean;
  bar: DesktopBar;
  caption?: WindowCaption;
  words: Record<string, string>;
}

/** What Core's catalog search finds: each device, with what matched of its name, and its sensors in order with theirs. */
export interface CatalogFound {
  id: string;
  marks: Mark[];
  sensors: { id: string; marks: Mark[]; lineMarks: Mark[]; alias?: string | null; aliasMarks: Mark[] }[];
}

/**
 * What the real bridge answered a call, the settings it then showed, its looks and the looks the overlays wear when they
 * changed, and its undo steps.
 */
export interface OracleAnswer {
  result?: unknown;
  error?: string;
  settings?: Settings;
  looks?: Record<string, Style>;
  worn?: (WornLook | null)[];
  steps: UndoSteps;
}

/** What the real bridge starts from: the settings file, the saved looks, the readings, and the window's language. */
export interface OracleStart {
  settings: Settings;
  looks: Record<string, Style>;
  /** A recording of tests/Thermi.Tests/Recordings by its name's end, or the sensors themselves. */
  sensors: 'admin' | 'no-admin' | 'admin-net-disk' | Sensor[];
  service: Service;
  texts: 'en' | 'es' | 'pseudo';
  problem: Problem | null;
  /** The fake service's fans by their scene, where the test gives one. */
  fans?: FansScene;
}

/** A scene of the fans the oracle's fake service starts from, as Thermi.Windows.Tests' `OracleFans` builds it. */
export type FansScene = 'off' | 'program' | 'crash' | 'balanced' | 'calibrating' | 'uncalibrated' | 'unsettled' | 'mac' | 'amd';

interface FakeControl {
  state: FakeState;
  set(change: Partial<FakeState>): void;
  /** A value or an overlay's edge clicked or pointed at on a real overlay. */
  pick(pick: DesktopPick): void;
  /** Lets the late answers go, the newest first, as a busy bridge's can arrive, and answers on time from then. */
  /** Lets the held answers go, newest first; with `oldest`, the oldest alone, as a slow answer overtaken by a later ask. */
  release?(oldest?: boolean): void;
  /** The oracle's answer to a call, counted as on its way until it comes. */
  answered<T>(answer: Promise<T> | undefined): Promise<T | undefined>;
  /**
   * Once the page has every answer it asked for, and has read the settings since they last changed: as the fake gets
   * there, never by polling, whose checks a busy browser runs only as it draws a frame.
   */
  caughtUp(): Promise<void>;
}

interface AxeResults {
  violations: { id: string; nodes: { target: string[] }[] }[];
}

declare global {
  interface Window {
    thermiFake?: FakeControl;
    /** The C# side's answer to a call, from the oracle's table, or why it has none. */
    thermiOracle?: (call: OracleCall) => Promise<OracleAnswer | { missing: string } | null>;
    /** The C# side's answer to a call that holds whatever came before it, from the oracle's table, or why it has none. */
    thermiPure?: (call: PureCall) => Promise<{ result: unknown } | { missing: string }>;
    axe?: { run(context: { exclude: string[][] }): Promise<AxeResults> };
  }
}
