import { useState } from 'react';
import type { CurvePoint, FanChoice, FanRow, FansPageView } from '../bridge/bridge.g';
import { Button, Checkbox, Dropdown, Icon, LinkButton, NumberField } from '../kit';
import { useText } from '../texts/Texts';
import { Dropping } from './Dropping';
import { choices, chosenOf, coolest, dutyText, heldDuty, hottest, leastDuty, moved } from './fanWords';
import { FanCurve } from './FanCurve';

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

interface NumbersProps {
  row: FanRow;
  most: number;
  curve: (points: CurvePoint[]) => void;
}

/** The curve's points as numbers, for the keyboard and a screen reader, each speed with its RPM once calibrated. */
function Numbers({ row, most, curve }: NumbersProps) {
  const t = useText();
  const points = row.curve ?? row.shape;
  const more = added(points);
  return (
    <div className="fan-numbers">
      <ol className="fan-points">
        {points.map((each, at) => (
          // A point keeps its place in the curve, which is what names it.
          <li key={at}>
            <NumberField
              label={t('FanText.PointTemperature', at + 1)}
              value={Math.round(each.temperature)}
              min={coolest}
              max={hottest}
              shown={`${Math.round(each.temperature)} °C`}
              onCommit={(temperature) => curve(moved(points, at, temperature, each.duty))}
            />
            <NumberField
              label={t('FanText.PointSpeed', at + 1)}
              value={Math.round(each.duty)}
              min={leastDuty(row)}
              max={100}
              shown={`${Math.round(each.duty)} %`}
              onCommit={(duty) => curve(moved(points, at, each.temperature, duty, leastDuty(row)))}
            />
            {row.rpm !== undefined && row.rpm !== null && <span className="fan-hint">{dutyText(row, heldDuty(row, each.duty), t)}</span>}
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
      <Button icon={<Icon name="add" />} disabled={more === null || points.length >= most} onClick={() => more !== null && curve(more)}>
        {t('FanText.AddPoint')}
      </Button>
    </div>
  );
}

export interface FanToolsProps {
  row: FanRow;
  view: FansPageView;
  onChoice: (choice: FanChoice) => void;
  /** Sets another fan's choice, as giving it this curve or taking it back does. */
  onOther: (fan: string, choice: FanChoice) => void;
}

/**
 * A custom curve's panel: the temperature it follows and, for each other fan of the same board or card, whether it runs the
 * same curve; the chart; and the points as numbers, folded. Each change goes to C#, which answers the curve it holds.
 */
export function FanTools({ row, view, onChoice, onOther }: FanToolsProps) {
  const t = useText();
  const [numbers, setNumbers] = useState(false);
  const curve = (points: CurvePoint[], sources: string[] = [...row.sources]): void => onChoice({ mode: 'curve', points, sources });
  const points = row.curve ?? row.shape;
  // A fan others share a curve from keeps it theirs: it is never given another's.
  const givers = new Set(view.fans.map((fan) => fan.same));
  const offered = (fan: FanRow): boolean => fan.id !== row.id && fan.device === row.device && fan.settable && !fan.folded;
  const mates = view.fans.filter((fan) => offered(fan) && fan.same !== row.id && !givers.has(fan.id));
  const sharing = view.fans.filter((fan) => fan.same === row.id);
  // Giving a fan this curve drops a curve or a fixed speed of its own: it asks first.
  const [giving, setGiving] = useState<FanRow | undefined>(undefined);
  const given = (fan: FanRow): void => onOther(fan.id, { mode: 'curve', points: [...points], sources: [...row.sources], shares: row.id });
  const own = (fan: FanRow): boolean => chosenOf(fan) === 'custom' || !(choices as readonly string[]).includes(chosenOf(fan));
  return (
    <div className="fan-tools">
      <div className="fan-follows">
        {view.temperatures.length > 0 && (
          <Dropdown
            label={t('FanText.Follows')}
            choices={view.temperatures.map((each) => ({
              value: each.id,
              text: each.value === undefined || each.value === null ? each.name : `${each.name} · ${Math.round(each.value)} °C`,
            }))}
            value={row.sources[0] ?? ''}
            onChange={(id) => curve([...points], [id])}
          />
        )}
        {[...sharing, ...mates].map((fan) => (
          <Checkbox
            key={fan.id}
            label={t('FanText.UseToo', fan.name)}
            checked={fan.same === row.id}
            onChange={(on) => {
              if (!on) onOther(fan.id, { mode: 'auto' });
              else if (own(fan)) setGiving(fan);
              else given(fan);
            }}
          />
        ))}
      </div>
      <FanCurve row={row} most={view.mostPoints} onCurve={(next) => curve(next)} />
      <p className="fan-hint">
        {t('FanText.ChartHint')}{' '}
        <LinkButton onClick={() => setNumbers(!numbers)}>{t(numbers ? 'FanText.HideNumbers' : 'FanText.TypeNumbers')}</LinkButton>
      </p>
      {numbers && <Numbers row={row} most={view.mostPoints} curve={(next) => curve(next)} />}
      <Dropping
        name={giving?.name ?? ''}
        open={giving !== undefined}
        onDrop={() => giving !== undefined && given(giving)}
        onClose={() => setGiving(undefined)}
      />
    </div>
  );
}
