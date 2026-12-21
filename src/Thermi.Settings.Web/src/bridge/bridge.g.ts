// Generated from Thermi.Core by src/Thermi.Settings.Types, which the .NET build runs: never edit it by hand.

export type Value = string | number | boolean | null | Value[] | { [key: string]: Value };

export interface About {
  version: string;
  languages: Language[];
  windows: string;
  updates: string;
  restart: boolean;
  repository: boolean;
  release: boolean;
  autoUpdates: AutoUpdates | null;
}

export type AgentAccess = 'change' | 'read';

export interface AgentChangeView {
  when: string;
  did: string;
  what: string;
}

export interface AgentsView {
  command: string;
  file: string;
  changes: AgentChangeView[];
}

export interface AutoUpdates {
  on: boolean;
  lock: UpdatesLock | null;
  noticeOnly: boolean;
  channel: UpdatesChannel | null;
}

export type BarEdge = 'bottom' | 'top';

export type CaptionAction = 'move' | 'title-double-click' | 'minimize' | 'maximize' | 'close';

export interface CatalogGroup {
  id: string;
  name: string;
  kind: DeviceKind | null;
  sensors: CatalogRow[];
  marks: Mark[];
}

export interface CatalogRow {
  id: string;
  name: string;
  from: NameFrom;
  kind: SensorKind;
  value: string | null;
  why: NoValue | null;
  minute: (number | null)[];
  note: string | null;
  tip: string | null;
  marks: Mark[];
  lineMarks: Mark[];
  alias: string | null;
  aliasMarks: Mark[];
}

export interface CatalogView {
  groups: CatalogGroup[];
  count: number;
  hidden: number;
  suggestion: string | null;
  stopped: boolean;
}

export type ChartEmpty = 'stopped' | 'driver' | 'none' | 'off' | 'unrecorded';

export type ChartSpan = 'minutes' | 'hour' | 'day' | 'week' | 'month' | 'year';

export interface ChartView {
  max: number;
  step: number;
  from: number;
  to: number;
  readings: (number | null)[];
  points: string[];
  warning: number | null;
  critical: number | null;
  warningText: string | null;
  criticalText: string | null;
  colors: ColorStop[];
  stats: string | null;
  summary: string;
  empty: ChartEmpty | null;
  pushed: string | null;
  title: string | null;
  fromText: string;
  toText: string;
  fires: string | null;
  startText: string;
  nowText: string | null;
  low?: boolean;
  spans: boolean;
  span?: SpanView;
}

export interface ColorStop {
  at: number;
  level: Level;
}

export type Combine = 'max' | 'average' | 'sum';

export type CornerStyle = 'round' | 'soft' | 'square';

export interface CurvePoint {
  temperature: number;
  duty: number;
}

export type DesktopBar = 'taskbar' | 'top-bar' | 'panel' | 'none' | 'menu-bar';

export interface DesktopPick {
  overlay: number;
  item: string | null;
  how: SelectHow;
}

export type DeviceKind = 'cpu' | 'gpu' | 'ram' | 'board' | 'ssd' | 'network' | 'battery' | 'system' | 'game';

export type DriverInstall = 'installed' | 'not-installed' | 'restart-windows' | 'refused';

export type Edit =
  | { kind: 'thermi'; field: string; value: Value }
  | { kind: 'overlay'; overlay: number; field: string; value: Value }
  | { kind: 'style'; overlay: number; field: string; value: Value }
  | { kind: 'typed'; overlay: number; field: TypedField; typed: string }
  | { kind: 'item'; item: string; field: string; value: Value }
  | { kind: 'look'; overlay: number | null; name: string | null }
  | { kind: 'addItem'; overlay: number; sensor: string }
  | { kind: 'removeItem'; item: string }
  | { kind: 'moveItem'; item: string; by: number }
  | { kind: 'dropItem'; item: string; overlay: number | null; before: string | null; apart: boolean }
  | { kind: 'movePill'; item: string; by: number }
  | { kind: 'dropPill'; item: string; overlay: number; before: string | null }
  | { kind: 'newOverlay' }
  | { kind: 'duplicateOverlay'; overlay: number }
  | { kind: 'mergeOverlay'; overlay: number; into: number }
  | { kind: 'deleteOverlay'; overlay: number }
  | { kind: 'nudgeOverlay'; overlay: number; dx: number; dy: number }
  | { kind: 'reset' }
  | { kind: 'preset'; overlay: number; preset: OverlayPreset; orientation?: Orientation }
  | { kind: 'line'; item: string; line: Line; value: number | null }
  | { kind: 'typedLine'; item: string; line: Line; typed: string }
  | { kind: 'addLine'; item: string; line: Line }
  | { kind: 'resetLines'; item: string }
  | { kind: 'sensorName'; sensor: string; name: string };

export type ExtensionState = 'missing' | 'disabled' | 'all-off' | 'other-version' | 'next-sign-in' | 'enabled';

export type FanAsk = 'custom' | 'factory';

export interface FanChoice {
  mode: FanMode;
  duty?: number;
  points?: CurvePoint[];
  sources?: string[];
  shares?: string;
}

export type FanFinderRefusal = 'no-board-fans' | 'driver-may-be-missing';

export type FanMode = 'auto' | 'quiet' | 'balanced' | 'max' | 'fixed' | 'curve';

export interface FanRamp {
  from: number;
  to: number;
}

export interface FanRow {
  id: string;
  name: string;
  fan?: string;
  lost: boolean;
  speed?: number;
  duty?: number;
  mode: FanMode;
  curve?: CurvePoint[];
  shape: CurvePoint[];
  sources: string[];
  temperature?: number;
  floor: number;
  ramp?: FanRamp;
  state: FanState;
  pump: boolean;
  stalled: boolean;
  settable: boolean;
  calibrate: boolean;
  ask?: FanAsk;
  card: boolean;
  device: string;
  rpm?: number[];
  folded: boolean;
  same?: string;
}

export type FanState = 'auto' | 'held' | 'held-with-chip' | 'checking' | 'temperature-lost' | 'cpu-temperature-lost' | 'speed-lost' | 'stalled' | 'taken' | 'fan-program' | 'no-way-back';

export type FanSwitchAnswer = 'done' | 'refused' | 'failed';

export type FanSwitchAsk = 'on' | 'off' | 'calibrate' | 'take' | 'give-back';

export interface FanTemperature {
  id: string;
  name: string;
  value?: number;
}

export type FansBlocked = 'service-stopped' | 'per-user-install' | 'driver-missing' | 'laptop' | 'mac' | 'no-fan-offered';

export interface FansCalibrating {
  name: string;
  at: number;
  of: number;
  waiting?: boolean;
}

export interface FansPageView {
  on: boolean;
  blocked?: FansBlocked;
  program?: string;
  stoppable: boolean;
  taken?: string;
  uncalibrated: boolean;
  calibrating?: FansCalibrating;
  unsettled: boolean;
  temperatures: FanTemperature[];
  mostPoints: number;
  giveBack: boolean;
  refused: boolean;
  fans: FanRow[];
}

export interface Findable {
  title: string;
  detail: string;
  aliases: string[];
  words: string[];
}

export type FinderPhase = 'idle' | 'running' | 'done' | 'cancelled';

export interface FinderView {
  phase: FinderPhase;
  pick: string | null;
  progress?: number;
  text?: string;
  detail?: string;
  refusal?: FanFinderRefusal;
}

export type FixAnswer = 'done' | 'refused' | 'failed';

export interface Found {
  index: number;
  title: Mark[];
  detail: Mark[];
  alias: string | null;
  aliasMarks: Mark[];
}

export interface GameFact {
  name: string;
  value: string;
}

export interface GameRow {
  game: string;
  summary: string;
  facts: GameFact[];
  from: number;
  to: number;
  span: ChartSpan;
}

export interface GamesView {
  sessions: GameRow[];
  empty: string | null;
}

export type GraphStyle = 'auto' | 'none' | 'bars' | 'line';

export type HistoryMode = 'on' | 'off';

export type HostFix = 'add-cli-to-path' | 'turn-notices-on';

export type HostOs = 'windows' | 'linux' | 'macos';

export type HotkeyRole = 'toggle' | 'nextStyle' | 'clickThrough' | 'resetMinMax';

export interface Hotkeys {
  toggle?: string;
  nextStyle?: string;
  clickThrough?: string;
  resetMinMax?: string;
}

export interface Item {
  id: string;
  name?: string;
  metric?: string;
  sensor?: string;
  sensors?: string[];
  combine?: Combine;
  auto?: string;
  label?: string;
  own?: boolean;
  tray?: boolean;
  color?: string;
  warnBy?: WarnBy;
  threshold?: Threshold;
  offset?: number;
  stat?: ItemStat;
  smooth?: number;
  decimals?: number;
  bits?: boolean;
  graph?: GraphStyle;
  alertOnly?: boolean;
  notify?: boolean;
}

export type ItemStat = 'now' | 'min' | 'max' | 'average';

export interface ItemView {
  value: string | null;
  level: Level | null;
  type: string;
  auto?: string;
  warnBy: WarnByChoice[];
  warnByName: string | null;
  judged: boolean;
  bits: boolean;
  lit?: number;
  offsetShown?: string;
  offer?: SensorOffer;
  tag?: string;
  label?: string;
  unreported?: string;
}

export type KeptFromEnd = 'os-needs' | 'thermi' | 'not-yours' | 'raised' | 'serves-an-app';

export interface Language {
  code: string;
  name: string;
}

export type Level = 'normal' | 'warning' | 'critical';

export type Line = 'warning' | 'critical';

export interface LookColors {
  background: string;
  normal: string;
  warning: string;
  critical: string;
  label: string;
  value: string;
}

export interface LookSamples {
  default: OverlayPicture;
  saved: Record<string, OverlayPicture>;
}

export interface Mark {
  from: number;
  to: number;
}

export type MarkState = 'calm' | 'warm' | 'hot' | 'stopped' | 'high-contrast' | 'app';

export interface Mirror {
  monitors?: string[];
  places?: Record<string, MirrorPlace>;
}

export interface MirrorPlace {
  snap?: Snap;
  position?: Position;
}

export interface Monitor {
  id: string;
  primary: boolean;
  bounds: Rect;
  workArea: Rect;
  scale: number;
  taskbar: boolean;
  floats?: TaskbarFloat;
  edge?: BarEdge;
}

export type NameFrom = 'library' | 'likely' | 'own';

export type NoValue = 'reads-nothing' | 'driver-may-be-missing' | 'stopped' | 'resting' | 'no-frames' | 'frames-unread' | 'frames-need-install-for-everyone' | 'frames-name-held' | 'frames-need-newer-kernel' | 'frames-need-layer' | 'frames-from-console' | 'frames-need-sign-in' | 'no-lows' | 'ping-off' | 'ping-timed-out' | 'ping-unreachable' | 'ping-unknown-host' | 'ping-no-network' | 'ping-waiting' | 'ping-refused' | 'unreported';

export type NoticeState = 'allowed' | 'declined';

export interface Opacity {
  background?: number;
  overlay?: number;
}

export type Opened = 'settings-file' | 'agents-log' | 'source' | 'report' | 'notices' | 'release';

export type Orientation = 'horizontal' | 'vertical';

export interface Overlay {
  size?: number;
  name: string;
  snap?: Snap;
  position?: Position;
  mirror?: Mirror;
  visibility?: Visibility;
  clickThrough?: boolean;
  locked?: boolean;
  oled?: boolean;
  fade?: boolean;
  hidden?: boolean;
  graph?: GraphStyle;
  style?: Style;
  items: Item[];
}

export interface OverlayPicture {
  png: string;
  width: number;
  height: number;
  taskbar: string | null;
}

export interface OverlayPlace {
  x: number;
  y: number;
  width: number;
  height: number;
  beside?: boolean;
  copyOf?: number;
  monitor?: string;
}

export type OverlayPreset = 'standard' | 'gaming' | 'minimal';

export type PillLayout = 'pills' | 'each' | 'one';

export type PillTheme = 'system' | 'dark' | 'light';

export interface PillView {
  label: string;
  items: string[];
}

export interface Position {
  x: number;
  y: number;
}

export interface PresetView {
  preset: OverlayPreset;
  picture: OverlayPicture;
  items: string[];
  orientation: Orientation;
}

export type Problem = 'broken' | 'newer' | 'locked' | 'missing';

export interface ProcessView {
  programs: ProgramView[];
  kept: ProgramView[];
  sort: ProgramSort;
  measured: boolean;
  ownOnly: boolean;
  raised: boolean;
}

export interface ProgramFace {
  icon?: string;
  title?: string;
}

export type ProgramSort = 'cpu' | 'memory' | 'name';

export interface ProgramView {
  name: string;
  cpu: number;
  cpuText: string;
  memory: number;
  memoryText: string;
  processes: number;
  kept?: KeptFromEnd;
  instances?: ProgramView[];
  part?: ThermiPart;
  shown?: string;
}

export interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface RunningApp {
  name: string;
  knownGame: boolean;
}

export type SelectHow = 'click' | 'double-click' | 'point-in' | 'point-out' | 'size' | 'processes-by-cpu' | 'processes-by-memory' | 'about' | 'restart' | 'fans';

export interface Sensor {
  id: string;
  hardwareType: string;
  hardware: string;
  type: string;
  name: string;
  value: number | null;
  board?: string;
}

export type SensorKind = 'temperature' | 'load' | 'clock' | 'power' | 'fan' | 'control' | 'data' | 'throughput' | 'duration' | 'time' | 'address' | 'frame-rate' | 'frame-time' | 'voltage' | 'latency';

export interface SensorOffer {
  first: string[];
  more: string[];
}

export interface SensorView {
  service: Service;
  sensors: Sensor[];
  taken?: boolean;
  fans: boolean;
}

export type Service = 'running' | 'stopped' | 'stale';

export interface Settings {
  version: number;
  hotkeys?: Hotkeys;
  language?: string;
  temperature?: TemperatureUnit;
  windowTheme?: WindowTheme;
  agents?: AgentAccess;
  history?: HistoryMode;
  agentsEnd?: boolean;
  sensorNames?: Record<string, string>;
  pingHost?: string;
  fpsAnyApp?: boolean;
  fpsApps?: string[];
  tipsSeen?: boolean;
  fansSeen?: boolean;
  overlays: Overlay[];
}

export interface Snap {
  spot: SnapSpot;
  monitor?: string;
  offset?: number;
}

export type SnapSpot = 'taskbar' | 'top-left' | 'top-right' | 'bottom-left' | 'bottom-right';

export interface SpanAsk {
  span: ChartSpan;
  from?: number;
  to?: number;
  width: number;
}

export interface SpanView {
  span: ChartSpan;
  from: number;
  to: number;
  lows: (number | null)[];
  highs: (number | null)[];
  endText: string;
}

export interface Style {
  gap?: number;
  units?: boolean;
  name?: string;
  layout?: PillLayout;
  orientation?: Orientation;
  noLabels?: boolean;
  preset?: StylePreset;
  label?: TextStyle;
  value?: TextStyle;
  opacity?: Opacity;
  pills?: PillTheme;
  colors?: StyleColors;
  font?: StyleFont;
  corners?: CornerStyle;
  effect?: TextEffect;
}

export interface StyleColors {
  normal?: string;
  warning?: string;
  critical?: string;
  label?: string;
  value?: string;
  background?: string;
}

export type StyleFont = 'segoe' | 'bahnschrift' | 'consolas';

export type StylePreset = 'standard' | 'compact' | 'large' | 'custom';

export type SystemMonitor = 'task-manager' | 'activity-monitor' | 'system-monitor';

export type TaskbarFloat = 'side' | 'hides';

export type TemperatureUnit = 'c' | 'f';

export type TextEffect = 'auto' | 'shadow' | 'outline' | 'none';

export interface TextStyle {
  size: number;
  weight: TextWeight;
}

export type TextWeight = 'regular' | 'semibold' | 'bold';

export type ThermiPart = 'overlay' | 'window' | 'sensors' | 'elevated' | 'cli';

export interface Threshold {
  warning?: number;
  critical?: number;
}

export type TypedField = 'size' | 'background' | 'gap' | 'label-size' | 'value-size';

export interface UndoSteps {
  undo: string | null;
  redo: string | null;
}

export interface Undone {
  said: string;
  item: string | null;
  overlay: number | null;
}

export type UpdatesChange = 'done' | 'cancelled' | 'refused' | 'failed' | 'no-agent';

export interface UpdatesChannel {
  beta: boolean;
  lock: UpdatesLock | null;
}

export type UpdatesLock = 'not-built' | 'policy' | 'not-owner' | 'aur' | 'no-repository' | 'switch-off';

export type Visibility = 'always' | 'hide-in-fullscreen' | 'only-in-fullscreen';

export interface WarnBy {
  metric?: string;
  sensor?: string;
  auto?: string;
}

export interface WarnByChoice {
  warnBy?: WarnBy;
  name: string;
}

export interface WindowCaption {
  maximized: boolean;
  buttons: boolean;
}

export interface WindowChange {
  sensors: boolean;
}

export interface WindowReadings {
  view: WindowView;
  status: WindowStatus;
}

export interface WindowStatus {
  overlay: boolean;
  driver: boolean;
  hotkeys: HotkeyRole[];
  failed: HotkeyRole[];
  problem: string | null;
  hotkeysRefused: boolean;
  lightTaskbar: boolean;
  forEveryone: boolean;
  os: HostOs;
  startElevates: boolean;
  accent: string | null;
  extension: ExtensionState | null;
  contrast: boolean;
  bar: DesktopBar;
  caption: WindowCaption | null;
  cliOnPath: boolean;
  notices: NoticeState;
  restart: boolean;
}

export type WindowTheme = 'system' | 'light' | 'dark';

export interface WindowView {
  pills: PillView[][];
  items: Record<string, ItemView>;
  values: Record<string, string>;
  mark: MarkState;
  colors: LookColors[];
  fitted: boolean[];
}

export interface WornLook {
  saved: string | null;
}

export interface Bridge {
  settings(): Promise<Settings>;
  problem(): Promise<Problem | null>;
  edit(edit: Edit): Promise<string | null>;
  gesture(active: boolean): Promise<void>;
  view(): Promise<WindowView>;
  preview(overlay: number, room: number): Promise<OverlayPicture | null>;
  welcome(): Promise<PresetView[]>;
  presets(overlay: number, room: number, orientation: Orientation | null): Promise<PresetView[]>;
  tipsSeen(): Promise<void>;
  fansSeen(): Promise<void>;
  lookSamples(scale: number): Promise<LookSamples>;
  chart(id: string): Promise<ChartView | null>;
  spanChart(id: string, ask: SpanAsk): Promise<ChartView | null>;
  exportSpan(id: string, ask: SpanAsk): Promise<string | null>;
  games(id: string): Promise<GamesView | null>;
  historySize(): Promise<string>;
  clearHistory(): Promise<boolean>;
  exitThermi(): Promise<void>;
  runningApps(): Promise<RunningApp[]>;
  processes(sort: ProgramSort | null): Promise<ProcessView | null>;
  endProgram(name: string, shown: string | null): Promise<number | null>;
  systemMonitor(): Promise<SystemMonitor | null>;
  openSystemMonitor(): Promise<void>;
  programFace(name: string): Promise<ProgramFace | null>;
  fans(): Promise<FansPageView>;
  setFan(fan: string, choice: FanChoice): Promise<FansPageView>;
  markPump(fan: string): Promise<FansPageView>;
  agreeFan(fan: string): Promise<FansPageView>;
  giveFansBack(): Promise<FansPageView>;
  switchFans(ask: FanSwitchAsk): Promise<FanSwitchAnswer>;
  undo(): Promise<Undone | null>;
  redo(): Promise<Undone | null>;
  status(): Promise<WindowStatus>;
  steps(): Promise<UndoSteps>;
  about(): Promise<About>;
  checkUpdates(): Promise<void>;
  restartToUpdate(at: DesktopPick): Promise<void>;
  setAutoUpdates(on: boolean): Promise<UpdatesChange>;
  setUpdateChannel(beta: boolean): Promise<UpdatesChange>;
  open(what: Opened): Promise<void>;
  agents(): Promise<AgentsView>;
  copy(text: string): Promise<boolean>;
  pasteLook(overlay: number): Promise<string | null>;
  snapshot(): Promise<SensorView>;
  history(id: string): Promise<(number | null)[]>;
  texts(): Promise<Record<string, string>>;
  monitors(): Promise<Monitor[]>;
  places(): Promise<(OverlayPlace | null)[]>;
  report(error: string): Promise<void>;
  looks(): Promise<Record<string, Style>>;
  worn(): Promise<(WornLook | null)[]>;
  saveLook(overlay: number, name: string): Promise<string | null>;
  renameLook(name: string, to: string): Promise<string | null>;
  deleteLook(name: string): Promise<string | null>;
  exportLook(overlay: number): Promise<void>;
  exportSavedLook(name: string): Promise<void>;
  importLook(overlay: number, text: string | null): Promise<string | null>;
  catalog(search: string, kinds: SensorKind[], all: boolean): Promise<CatalogView>;
  search(query: string, among: Findable[]): Promise<Found[]>;
  findCpuFan(): Promise<void>;
  cancelFind(): Promise<void>;
  finder(): Promise<FinderView>;
  installDriver(): Promise<DriverInstall>;
  startService(): Promise<boolean>;
  installExtension(): Promise<boolean>;
  fix(fix: HostFix): Promise<FixAnswer>;
  startOverlay(): Promise<boolean>;
  caption(action: CaptionAction): Promise<void>;
  restore(): Promise<void>;
  startWithWindows(): Promise<boolean>;
  setStartWithWindows(on: boolean): Promise<void>;
  hotkeyHeld(combination: string): Promise<boolean>;
  restHotkeys(rest: boolean): Promise<void>;
  editing(overlay: number | null, selected: string | null, pointed: string | null): Promise<void>;
  start(): Promise<DesktopPick | null>;
  changed(listener: (value: WindowChange) => void): () => void;
  readings(listener: (value: WindowReadings) => void): () => void;
  picked(listener: (value: DesktopPick) => void): () => void;
}

declare global {
  interface Window {
    thermi?: Bridge;
  }
}
