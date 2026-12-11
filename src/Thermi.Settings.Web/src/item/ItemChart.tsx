import { useRef } from 'react';
import type { ChartSpan, ChartView, Edit, SpanAsk } from '../bridge/bridge.g';
import { bridge, useEdit, useSpanChart } from '../bridge/useWindow';
import { Chart } from '../chart/Chart';
import { plotWidth, useChartSize } from '../chart/chartSize';
import { askOf, chartSpans, type SpanShown } from '../chart/spans';
import { Button, Icon, Menu, Segmented, type MenuEntry } from '../kit';
import { enumChoices } from '../overlay/lookModel';
import { useNews } from '../status/useNews';
import { useText, type TextKey } from '../texts/Texts';

export interface ItemChartProps {
  id: string;
  name: string;
  /** The item's last 10 minutes, which say whether it has a history to reach back through. */
  chart: ChartView;
  /** Whether the item has a meter, whose lines the chart sets. */
  judged: boolean;
  changes: number;
  /** The span shown and its zoom, which its page holds, as a game chosen from its list zooms it too. */
  shown: SpanShown;
  onShow: (shown: SpanShown) => void;
}

function chartMenu(chart: ChartView, item: string, edit: (edit: Edit) => void, say: ReturnType<typeof useText>): MenuEntry[] {
  return [
    { kind: 'action', id: 'reset', text: say('UiText.ResetThreshold'), onRun: () => edit({ kind: 'resetLines', item }) },
    ...(chart.warning === null
      ? [
          {
            kind: 'action' as const,
            id: 'warning',
            text: say('UiText.AddWarningLine'),
            onRun: () => edit({ kind: 'addLine', item, line: 'warning' }),
          },
        ]
      : []),
    ...(chart.critical === null
      ? [
          {
            kind: 'action' as const,
            id: 'critical',
            text: say('UiText.AddCriticalLine'),
            onRun: () => edit({ kind: 'addLine', item, line: 'critical' }),
          },
        ]
      : []),
  ];
}

/**
 * An item's chart with its spans: the last 10 minutes, or a span of the history the person chose, zoomed or moved, or a
 * game's chosen from its list, which C# holds to what the history has. The history is read only while one of its spans shows.
 */
export function ItemChart({ id, name, chart: tenMinutes, judged, changes, shown, onShow }: ItemChartProps) {
  const t = useText();
  const edit = useEdit();
  const news = useNews();
  const row = useRef<HTMLDivElement>(null);
  const { span, zoom } = shown;
  const [box, size] = useChartSize();
  const history = tenMinutes.spans && span !== 'minutes';
  const ask = history ? askOf(span, zoom, plotWidth(size)) : null;
  const spanned = useSpanChart(id, ask, changes);
  const chart = history ? (spanned ?? tenMinutes) : tenMinutes;
  // The button goes with the zoom, so the focus goes back to the plot it zoomed.
  const zoomOut = (): void => {
    onShow({ span, zoom: null });
    row.current?.closest('.t-chart')?.querySelector<SVGSVGElement>('.t-plot')?.focus();
  };
  // C# answers why a file refused the export, as one another program holds, which the toast says.
  const exportSpan = (asked: SpanAsk): void =>
    void bridge()
      ?.exportSpan(id, asked)
      .then((refusal) => {
        if (refusal !== null) {
          news.show({ message: t(refusal as TextKey) });
        }
      });
  const head = !tenMinutes.spans ? undefined : (
    <div className="t-spans" ref={row}>
      <Segmented
        label={t('UiText.ChartSpans')}
        choices={enumChoices(t, 'ChartSpan', chartSpans)}
        value={span}
        onChange={(value) => onShow({ span: value as ChartSpan, zoom: null })}
      />
      {ask !== null && (
        <div className="t-spans-end">
          {zoom !== null && (
            <Button className="t-small-button" onClick={zoomOut}>
              {t('UiText.ZoomOut')}
            </Button>
          )}
          <Button className="t-small-button" onClick={() => exportSpan(ask)}>
            {t('UiText.ExportSpan')}
          </Button>
        </div>
      )}
    </div>
  );
  return (
    <Chart
      item={id}
      name={name}
      chart={chart}
      edit={edit}
      metered={judged}
      head={head}
      box={box}
      size={size}
      onZoom={history ? (next) => onShow({ span, zoom: next }) : undefined}
      options={
        !judged ? undefined : (
          <Menu
            // In words, so it never reads as the title row's "…".
            trigger={
              <Button kind="subtle" className="t-small-button" icon={<Icon name="more" />}>
                {t('UiText.ChartActions')}
              </Button>
            }
            entries={chartMenu(chart, id, (one) => void edit(one), t)}
          />
        )
      }
    />
  );
}
