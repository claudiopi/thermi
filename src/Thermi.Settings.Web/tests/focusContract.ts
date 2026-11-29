import { fakeState, overlayOf, recording, text } from './fakeBridge';
import { firstRun } from './focusSteps';
import { laterRuns } from './focusLater';
import {
  wide,
  listFolded,
  role,
  button,
  metric,
  overlay,
  focusIn,
  selected,
  main,
  menuItem,
  renameBox,
  hotkey,
  clearHotkey,
  opened,
  knob,
  catalogSearch,
  catalogResults,
  sensorGroup,
  boardTemperature,
  items,
  threshold,
  warmer,
  withHotkeys,
  boardFan,
  renamedHot,
  noToggle,
  type FocusRun,
} from './focusTargets';

// The design prototype's focus contract, its steps in its order, as data; the targets and acts are in focusTargets.ts.
export type { Act } from './focusTargets';

export const focusContract: FocusRun[] = [
  { name: 'the list, fields and menus', start: fakeState, size: wide, colorScheme: 'dark', steps: firstRun },
  {
    name: 'the catalog',
    start: fakeState,
    size: wide,
    colorScheme: 'light',
    steps: [
      { name: 'Ctrl+N opens the catalog on its search', acts: [{ focus: metric('MetricName.CpuTemperature') }, 'Control+N'], focus: catalogSearch },
      { name: 'Down goes into the results', acts: [{ type: 'gpu temp' }, 'ArrowDown'], focus: catalogResults },
      { name: 'F2 renames a sensor, back on its row', acts: ['F2', 'End', { type: ' hot' }, 'Enter'], focus: catalogResults, holds: renamedHot },
      {
        name: 'Ctrl+Z in the search undoes the rename at once',
        acts: [{ focus: catalogSearch }, 'Control+Z'],
        focus: catalogSearch,
        holds: (fake) => !renamedHot(fake),
      },
      { name: 'Ctrl+Y on a row redoes it', acts: ['ArrowDown', 'Control+Y'], focus: catalogResults, holds: renamedHot },
      { name: 'Esc closes it, back where it opened', acts: ['Escape'], focus: metric('MetricName.CpuTemperature') },
      {
        name: 'Enter adds the first result and selects it',
        acts: ['Control+N', { type: boardTemperature }, 'Enter'],
        focus: selected,
        holds: (fake) => items(fake).length === 8,
      },
    ],
  },
  {
    name: 'live values refresh in place',
    start: () => fakeState({ finderPick: boardFan }),
    size: wide,
    colorScheme: 'dark',
    steps: [
      {
        name: 'A threshold knob keeps focus through refreshes',
        acts: [{ click: metric('MetricName.CpuTemperature') }, { focus: knob('UiText.CriticalFrom') }, { fake: warmer() }],
        focus: knob('UiText.CriticalFrom'),
      },
      {
        name: 'Arrow on the knob moves the line, focus stays',
        acts: ['ArrowDown'],
        focus: knob('UiText.CriticalFrom'),
        holds: (fake) => threshold(fake).critical === 94,
      },
      {
        name: 'Find it asks first, and its answer moves to Cancel',
        acts: [{ click: metric('MetricName.CpuFan') }, { focus: sensorGroup('CatalogText.FindIt') }, 'Enter', 'Enter'],
        focus: sensorGroup('UiText.Cancel'),
      },
      {
        name: 'When it finishes, the result takes it',
        acts: [{ fake: { finder: { phase: 'done', pick: boardFan } } }],
        focus: sensorGroup('CatalogText.UseIt'),
      },
    ],
  },
  {
    name: 'the driver',
    start: () => fakeState({ sensors: recording('no-admin'), driverAnswer: 'refused' }),
    size: wide,
    colorScheme: 'dark',
    steps: [
      { name: 'Install driver: Windows asks', acts: [{ focus: button('WindowText.InstallDriver') }, 'Enter'] },
      { name: 'No: the failure, on Try again', acts: [], focus: button('WindowText.TryAgain') },
      { name: 'Yes: it installs and the list keeps focus', acts: [{ fake: { driverAnswer: 'accepted' } }, 'Enter'], focus: selected },
    ],
  },
  {
    name: 'the window with its list folded',
    start: fakeState,
    size: listFolded,
    colorScheme: 'dark',
    steps: [
      { name: 'Narrow: the button opens the list on its row', acts: [{ focus: button('UiText.ShowList') }, 'Enter'], focus: selected },
      { name: 'Enter on a row folds it and goes into the pane', acts: ['ArrowDown', 'Enter'], focus: focusIn(main) },
      {
        name: 'A click on a row folds it, on the button',
        acts: [{ click: button('UiText.ShowList') }, { click: metric('MetricName.CpuLoad') }],
        focus: button('UiText.ShowList'),
      },
      {
        name: 'A click beside the open list folds it, on the button',
        acts: [{ click: button('UiText.ShowList') }, { at: { x: 500, y: 400 } }],
        focus: button('UiText.ShowList'),
      },
    ],
  },
  {
    name: 'the third review',
    start: withHotkeys({ toggle: 'Ctrl+Alt+H', clickThrough: 'Ctrl+Alt+T' }),
    size: wide,
    colorScheme: 'dark',
    steps: [
      {
        name: 'Clear a hotkey, focus stays on it',
        acts: ['Control+Comma', opened('WindowText.HotkeysField'), { focus: clearHotkey }, 'Enter'],
        focus: hotkey,
        holds: noToggle,
      },
      {
        name: "While capturing, thermi's hotkeys rest",
        acts: [{ focus: hotkey }, 'Enter', 'Control+Alt+T'],
        focus: hotkey,
        holds: (fake) => !fake.settings.overlays.some((one) => one.clickThrough === true),
      },
      {
        name: 'Color menu: Tab reaches the hex box',
        acts: [
          { click: overlay('Taskbar') },
          { focus: button('OverlayPageText.ColorsField') },
          'Enter',
          { focus: button('StyleColor.Warning') },
          'Enter',
          'Tab',
        ],
        focus: role('textbox', 'UiText.HexColor'),
      },
      {
        name: 'A bad hex stays',
        acts: [{ type: 'zz' }, 'Enter'],
        focus: role('textbox', 'UiText.HexColor'),
        holds: (fake) => overlayOf(fake.settings, 0).style?.colors?.warning === undefined,
      },
      {
        name: 'A good one returns to its opener',
        acts: [{ fill: role('textbox', 'UiText.HexColor'), value: '#123456' }, 'Enter'],
        focus: button('StyleColor.Warning'),
        holds: (fake) => overlayOf(fake.settings, 0).style?.colors?.warning === '#123456',
      },
      {
        name: 'New overlay: its row',
        acts: [{ focus: button('UiText.MoreActions') }, 'Enter', { focus: menuItem(() => text('UiText.NewOverlay')) }, 'Enter'],
        focus: overlay('Bottom right'),
        holds: (fake) => fake.settings.overlays.length === 3,
      },
      {
        name: "Merge into: the target's row",
        acts: [
          { focus: overlay('Bottom right') },
          'Shift+F10',
          { focus: menuItem(() => text('UiText.MergeInto')) },
          'Enter',
          { focus: menuItem(() => 'Taskbar') },
          'Enter',
        ],
        focus: overlay('Taskbar'),
        holds: (fake) => fake.settings.overlays.length === 2,
      },
      {
        name: "Delete this overlay: the next overlay's row",
        acts: [{ click: overlay('Top right') }, { focus: button('UiText.DeleteThisOverlay') }, 'Enter'],
        focus: overlay('Taskbar'),
        holds: (fake) => fake.settings.overlays.length === 1,
      },
    ],
  },
  {
    name: 'renaming in the narrow list',
    start: fakeState,
    size: listFolded,
    colorScheme: 'dark',
    steps: [
      { name: 'Narrow: F2 renames in the open list', acts: [{ focus: button('UiText.ShowList') }, 'Enter', 'F2'], focus: renameBox },
      {
        name: 'Enter keeps the name, the list stays open',
        acts: ['Control+A', { type: 'Die' }, 'Enter'],
        focus: selected,
        holds: (fake) => [...fake.settings.overlays, ...items(fake)].some((one) => one.name === 'Die'),
      },
      {
        name: 'Esc cancels a rename first',
        acts: ['F2', { type: 'zzz' }, 'Escape'],
        focus: selected,
        holds: (fake) => ![...fake.settings.overlays, ...items(fake)].some((one) => one.name?.includes('zzz') === true),
      },
      { name: 'The pane under the open list is inert', acts: ['Tab'], away: focusIn(main) },
      {
        name: 'Win+Up widens it: the list stays, focus on the row',
        acts: [{ focus: metric('MetricName.CpuLoad') }, { size: wide }],
        focus: metric('MetricName.CpuLoad'),
      },
    ],
  },
  {
    name: "widened on the list's button",
    start: fakeState,
    size: listFolded,
    colorScheme: 'dark',
    steps: [{ name: "Win+Up on the list's button: the selected row", acts: [{ focus: button('UiText.ShowList') }, { size: wide }], focus: selected }],
  },
  ...laterRuns,
];
