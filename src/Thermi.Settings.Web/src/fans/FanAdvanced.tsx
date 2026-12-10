import type { CurvePoint, FanChoice, FanRow, FansPageView } from '../bridge/bridge.g';
import { Button, CardRow, Dropdown, Icon, NumberField, Switch } from '../kit';
import { useText } from '../texts/Texts';
import { between, coolest, hottest } from './fanWords';

export interface FanAdvancedProps {
  row: FanRow;
  view: FansPageView;
  /** Sets the fan's choice, or with null its way back to "Same as all". */
  onChoice: (choice: FanChoice | null) => void;
  onPump: () => void;
  onCalibrate: () => void;
}

/**
 * A point added where the curve's points lie furthest apart, halfway between them; null where every two are a degree
 * apart, with no temperature between them for a point of its own.
 */
function added(points: readonly CurvePoint[]): CurvePoint[] | null {
  const gap = (index: number): number => (points[index]?.temperature ?? 0) - (points[index - 1]?.temperature ?? 0);
  let at = 1;
  for (let index = 2; index < points.length; index++) {
    if (gap(index) > gap(at)) at = index;
  }
  const [low, high] = [points[at - 1], points[at]];
  if (low === undefined || high === undefined || gap(at) < 2) return null;
  const middle = { temperature: Math.round((low.temperature + high.temperature) / 2), duty: Math.round((low.duty + high.duty) / 2) };
  return [...points.slice(0, at), middle, ...points.slice(at)];
}

/**
 * A fan's advanced options, folded on its opened row: the temperature its curve follows, a fixed speed, the curve's points
 * as numbers for the keyboard and a screen reader, the pump's mark and its calibration. Each change goes to C#, which
 * answers the choice it holds.
 */
export function FanAdvanced({ row, view, onChoice, onPump, onCalibrate }: FanAdvancedProps) {
  const t = useText();
  const fixed = row.own && row.mode === 'fixed';
  const points = row.curve ?? row.shape;
  const curve = (next: CurvePoint[], sources: string[] = [...row.sources]): void => onChoice({ mode: 'curve', points: next, sources });
  // A typed temperature stays between its neighbours', as a dragged one does.
  const point = (at: number, temperature: number, duty: number): void =>
    curve(points.map((each, index) => (index === at ? { temperature: between(points, at, temperature), duty } : each)));
  const more = added(points);
  const degrees = (value: number): string => `${Math.round(value)} °C`;
  return (
    <div className="fan-advanced">
      {!fixed && view.temperatures.length > 0 && (
        <CardRow label={t('FanText.Temperature')} description={t('FanText.TemperatureHint')}>
          <Dropdown
            label={t('FanText.Temperature')}
            choices={view.temperatures.map((each) => ({
              value: each.id,
              text: each.value === undefined || each.value === null ? each.name : `${each.name} · ${degrees(each.value)}`,
            }))}
            value={row.sources[0] ?? ''}
            onChange={(id) => curve([...points], [id])}
          />
        </CardRow>
      )}
      <CardRow label={t('FanText.Fixed')} description={t('FanText.FixedHint', Math.round(row.floor))}>
        {fixed && (
          <NumberField
            label={t('FanText.Fixed')}
            value={Math.round(row.fixed ?? row.floor)}
            min={Math.round(row.floor)}
            max={100}
            shown={`${Math.round(row.fixed ?? row.floor)} %`}
            onCommit={(duty) => onChoice({ mode: 'fixed', duty })}
          />
        )}
        <Switch
          label={t('FanText.Fixed')}
          stateText={t(fixed ? 'FanText.On' : 'FanText.Off')}
          checked={fixed}
          onChange={(on) => onChoice(on ? { mode: 'fixed', duty: Math.max(Math.round(row.floor), Math.round(row.duty ?? row.floor)) } : null)}
        />
      </CardRow>
      {!fixed && row.sources.length > 0 && (
        <CardRow label={t('FanText.Points')} description={t('FanText.PointsHint')} wraps>
          <ol className="fan-points">
            {points.map((each, at) => (
              // A point keeps its place in the curve, which is what names it.
              <li key={at}>
                <NumberField
                  label={t('FanText.PointTemperature', at + 1)}
                  value={Math.round(each.temperature)}
                  min={coolest}
                  max={hottest}
                  shown={degrees(each.temperature)}
                  onCommit={(temperature) => point(at, temperature, each.duty)}
                />
                <NumberField
                  label={t('FanText.PointSpeed', at + 1)}
                  value={Math.round(each.duty)}
                  min={Math.round(row.floor)}
                  max={100}
                  shown={`${Math.round(each.duty)} %`}
                  onCommit={(duty) => point(at, each.temperature, duty)}
                />
                <Button
                  kind="subtle"
                  icon={<Icon name="delete" />}
                  label={t('FanText.RemovePoint', at + 1)}
                  disabled={points.length <= 2}
                  onClick={() => curve(points.filter((_, index) => index !== at))}
                />
              </li>
            ))}
          </ol>
          <Button icon={<Icon name="add" />} disabled={more === null || points.length >= view.mostPoints} onClick={() => more !== null && curve(more)}>
            {t('FanText.AddPoint')}
          </Button>
        </CardRow>
      )}
      <CardRow label={t('FanText.Pump')} description={t(row.pump ? 'FanText.PumpMarked' : 'FanText.PumpHint')}>
        <Switch label={t('FanText.Pump')} stateText={t(row.pump ? 'FanText.On' : 'FanText.Off')} checked={row.pump} disabled={row.pump} onChange={onPump} />
      </CardRow>
      <CardRow label={t('FanText.Calibration')} description={t('FanText.CalibrationHint', Math.round(row.floor))}>
        <Button shield onClick={onCalibrate}>
          {t('FanText.Calibrate')}
        </Button>
      </CardRow>
    </div>
  );
}
