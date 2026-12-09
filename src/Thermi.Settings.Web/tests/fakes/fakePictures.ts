import type { FakeState, Overlay, OverlayPicture, PresetView, Style } from '../bridgeTypes';

// The C# side's pictures of an overlay and of each look's sample, as the fake gives them. For real, Core's scene is
// painted by the overlay's own painter, which Thermi.Windows.Tests holds to the overlay's "Copy as image"; the fake
// draws rough pills in SVG from its views and the settings, only so the page shows something that changes as they do.
// It draws no text: an SVG image's text asks Edge for a font, which a busy Edge answers seconds late. The pills' words
// go in each one's description instead.
// It runs in the page after the fake and its views, so it may use nothing but types.
export function installFakePictures(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const state = fake.state;
  // Core's PillColors but the label's, which no text draws: fill, border and value. Match taskbar follows the fake's dark taskbar.
  const themes = { dark: ['#20201E', '#31312F', '#EFEFEE'], light: ['#F3F3F1', '#DADAD8', '#1A1A1A'] } as const;
  const fonts = { segoe: 'Segoe UI', bahnschrift: 'Bahnschrift', consolas: 'Consolas' } as const;
  const height = 38;
  const escape = (said: string): string => said.replace(/[<>&]/g, (one) => `&#${one.charCodeAt(0)};`);

  interface Run {
    label: string;
    values: string[];
  }
  // As Core's layout roughly: the view's pills, one per value, or all in one bar.
  const runsOf = (runs: Run[], style: Style): Run[] =>
    style.layout === 'one'
      ? [{ label: runs[0]?.label ?? '', values: runs.flatMap((run) => run.values) }]
      : style.layout === 'each'
        ? runs.flatMap((run) => run.values.map((value) => ({ label: run.label, values: [value] })))
        : runs;

  // In device pixels, as C# paints at the monitor's scale, here the page's; one wider than `room`, when it is more than 0,
  // is painted smaller to fit it.
  const paint = (runs: Run[], style: Style, size: number, taskbar: string | null, room = 0): OverlayPicture => {
    const [themed, border, value] = themes[style.pills === 'light' ? 'light' : 'dark'];
    const fill = style.colors?.background ?? themed;
    const values = (run: Run): string => run.values.map((one) => (style.units === false ? (one.split(' ')[0] ?? one) : one)).join('  ');
    const widths = runs.map((run) => 24 + (style.noLabels === true ? 0 : run.label.length + 1) * 7 + values(run).length * 7);
    const vertical = style.orientation === 'vertical';
    const widest = Math.max(0, ...widths);
    const gap = style.gap ?? 8;
    const radius = style.corners === 'square' ? 0 : style.corners === 'soft' ? height / 4 : height / 2;
    let at = 0;
    const shapes = runs.map((run, index) => {
      const width = vertical ? widest : (widths[index] ?? 0);
      const [x, y] = vertical ? [0, at] : [at, 0];
      at += (vertical ? height : width) + gap;
      const named = style.noLabels === true ? '' : `${escape(run.label)} `;
      return (
        `<rect x="${x + 0.5}" y="${y + 0.5}" width="${width - 1}" height="${height - 1}" rx="${radius}" fill="${fill}" ` +
        `fill-opacity="${style.opacity?.background ?? 1}" stroke="${border}"/>` +
        `<rect x="${x + 12}" y="${y + 16}" width="${Math.max(0, width - 24)}" height="6" rx="3" fill="${value}"/>` +
        `<desc>${named}${escape(values(run))}</desc>`
      );
    });
    const [w, h] = vertical ? [widest, Math.max(0, at - gap)] : [Math.max(0, at - gap), height];
    const svg =
      `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" opacity="${style.opacity?.overlay ?? 1}" ` +
      `data-font="${fonts[style.font ?? 'segoe']}">${shapes.join('')}</svg>`;
    const scale = size * window.devicePixelRatio;
    const fitted = room > 0 && w * scale > room ? room / w : scale;
    return { png: `data:image/svg+xml,${encodeURIComponent(svg)}`, width: Math.round(w * fitted), height: Math.round(h * fitted), taskbar };
  };

  // The taskbar's color behind an overlay that shows across on it, as C#'s pictures carry it.
  const behind = (one: Overlay | undefined, orientation: Style['orientation']): string | null =>
    (one?.snap?.spot ?? (one?.position === undefined ? 'taskbar' : null)) === 'taskbar' && orientation !== 'vertical' ? '#1C1C1C' : null;

  bridge.preview = async (overlay, room) => {
    const one = state.settings.overlays[overlay];
    if (one === undefined) {
      return null;
    }
    const view = await bridge.view();
    const runs = (view.pills[overlay] ?? []).map((pill) => ({ label: pill.label, values: pill.items.map((id) => view.items[id]?.value ?? '—') }));
    return paint(runsOf(runs, one.style ?? {}), one.style ?? {}, one.size ?? 1, behind(one, one.style?.orientation), room);
  };

  // C#'s welcome and presets as the state holds them: each choice drawn as pills of the items it names, found by their
  // names in the settings, in its orientation on its overlay; one they lack shows as one not read yet.
  const labels: Record<string, string> = {
    cpu: 'MetricLabel.Cpu',
    fan: 'MetricLabel.Cpu',
    gpu: 'MetricLabel.Gpu',
    ram: 'MetricLabel.Ram',
  };
  const choices = async (answered: FakeState['welcome'], overlay: number, room: number): Promise<PresetView[]> => {
    const view = await bridge.view();
    const holder = state.settings.overlays[overlay];
    const all = state.settings.overlays.flatMap((each) => each.items);
    return answered.map(({ preset, items, orientation }) => {
      const style = { ...holder?.style, orientation };
      const taskbar = behind(holder, orientation);
      const runs: Run[] = [];
      for (const name of items) {
        const item = all.find((one) => one.name === name);
        const label = state.texts[labels[item?.metric?.split('.')[0] ?? ''] ?? ''] ?? '';
        const value = (item === undefined ? undefined : view.items[item.id]?.value) ?? '—';
        const last = runs.at(-1);
        if (last?.label === label) {
          last.values.push(value);
        } else {
          runs.push({ label, values: [value] });
        }
      }
      return { preset, picture: paint(runsOf(runs, style), style, holder?.size ?? 1, taskbar, room), items, orientation };
    });
  };
  bridge.welcome = async () => choices(state.welcome, 0, 0);
  bridge.presets = async (overlay, room, orientation) =>
    choices((state.presets[overlay] ?? []).map((one) => ({ ...one, orientation: orientation ?? one.orientation })), overlay, room);

  // As Core's LookSample: the CPU's temperature and load, the GPU's load and the RAM in use, side by side in the look.
  bridge.lookSamples = async (scale) => {
    const view = await bridge.view();
    const value = (id: string): string => view.items[id]?.value ?? '—';
    const runs: Run[] = [
      { label: state.texts['MetricLabel.Cpu'] ?? '', values: [value('cpu.temperature'), value('cpu.load')] },
      { label: state.texts['MetricLabel.Gpu'] ?? '', values: [value('gpu.load')] },
      { label: state.texts['MetricLabel.Ram'] ?? '', values: [value('ram.used')] },
    ];
    const sample = (look: Style): OverlayPicture => paint(runs, look, scale / window.devicePixelRatio, null);
    return { default: sample({}), saved: Object.fromEntries(Object.entries(state.looks).map(([name, look]) => [name, sample(look)])) };
  };
}
