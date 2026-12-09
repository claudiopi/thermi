import { useId, useState } from 'react';
import type { CurvePoint, FanChoice, FanMode, FanRow, FansPageView } from '../bridge/bridge.g';
import { Button, Dialog, Dropdown, Icon, Switch } from '../kit';
import { useText, type TextKey } from '../texts/Texts';
import { FanCurve } from './FanCurve';

export const presets: readonly FanMode[] = ['auto', 'quiet', 'balanced', 'max'];
export const presetText: Record<string, TextKey> = { auto: 'FanText.Auto', quiet: 'FanText.Quiet', balanced: 'FanText.Balanced', max: 'FanText.Max' };

export interface FanLineProps {
  row: FanRow;
  view: FansPageView;
  /** Sets the fan's choice, or with null its way back to "Same as all". */
  onChoice: (choice: FanChoice | null) => void;
  onPump: () => void;
  onCalibrate: () => void;
}

/** What the fan does now, in one line, from where the service says it stands. */
function useSays(row: FanRow, view: FansPageView): string {
  const t = useText();
  const temperature = row.temperature === undefined || row.temperature === null ? '' : `${Math.round(row.temperature)} °C`;
  const duty = Math.round(row.duty ?? row.floor);
  if (row.stalled) return t('FanText.StalledLine');
  if (row.state === 'no-way-back') return t('FanText.FullUntilBack');
  if (view.program !== undefined && view.program !== null) return t('FanText.ProgramRuns', view.program);
  if (row.state === 'taken') return t('FanText.TakenLine');
  if (row.state === 'temperature-lost' || row.state === 'cpu-temperature-lost') return t('FanText.LostLine');
  if (!view.on) return t('FanText.BoardRuns');
  if (!row.settable) return t('FanText.BoardUntilCalibrated');
  if (row.state === 'held' && row.mode !== 'auto') return t('FanText.Follows', temperature, duty);
  return row.state === 'auto' ? t('FanText.BoardRuns') : t('FanText.AutoHeld', duty);
}

/** A fan's row: its name and what it does, its speed, its drop-down, and the arrow that opens its curve and options. */
export function FanLine({ row, view, onChoice, onPump, onCalibrate }: FanLineProps) {
  const t = useText();
  const id = useId();
  const [open, setOpen] = useState(false);
  const [advanced, setAdvanced] = useState(false);
  const [dropping, setDropping] = useState<FanChoice | null | undefined>(undefined);
  const says = useSays(row, view);
  const ownShape = row.own && (row.mode === 'curve' || row.mode === 'fixed');
  const allText = t(presetText[view.all] ?? 'FanText.Auto');
  const choices = [
    ...(row.own && row.mode === 'curve' ? [{ value: 'curve', text: t('FanText.CustomCurve') }] : []),
    ...(row.own && row.mode === 'fixed' ? [{ value: 'fixed', text: t('FanText.FixedSpeed', Math.round(row.fixed ?? row.floor)) }] : []),
    { value: 'same', text: t('FanText.SameAsAll', allText) },
    ...presets.map((mode) => ({ value: mode, text: t(presetText[mode] ?? 'FanText.Auto') })),
  ];
  const chosen = (value: string): void => {
    const choice: FanChoice | null = value === 'same' ? null : { mode: value as FanMode };
    if (value === row.mode && row.own) return;
    // A curve or a fixed speed of its own is lost once another is chosen, and nothing undoes a fan's choice: it asks first.
    if (ownShape) setDropping(choice);
    else onChoice(choice);
  };
  const curve = (points: CurvePoint[]): void => onChoice({ mode: 'curve', points, sources: [...row.sources] });
  const opens = row.settable || row.stalled;
  return (
    <div className="fan-row">
      <div className="fan-head">
        <div className="fan-name">
          <div className="fan-title">
            {row.name}
            {row.pump && <span className="fan-tag">{t('FanText.Pump')}</span>}
          </div>
          <div className="fan-says">{says}</div>
        </div>
        <div className="fan-rpm">
          <b>{row.speed === undefined || row.speed === null ? '–' : Math.round(row.speed).toLocaleString()}</b> <small>RPM</small>
        </div>
        <div className="fan-pick">
          {row.settable && <Dropdown label={t('FanText.FanSpeed', row.name)} choices={choices} value={row.own ? row.mode : 'same'} onChange={chosen} />}
        </div>
        {opens && (
          <Button
            kind="subtle"
            icon={<Icon name={open ? 'chevronUp' : 'chevronDown'} />}
            label={t('FanText.Open', row.name)}
            aria-expanded={open}
            aria-controls={id}
            onClick={() => setOpen(!open)}
          />
        )}
      </div>
      {open && (
        <div className="fan-open" id={id} role="group" aria-label={t('FanText.Curve', row.name)}>
          {row.stalled && <p className="fan-hint">{t('FanText.Stalled', row.name)}</p>}
          {row.settable && row.mode === 'auto' && <p className="fan-hint">{t('FanText.AutoSays')}</p>}
          {row.settable && row.mode !== 'fixed' && <FanCurve row={row} onCurve={curve} />}
          {row.settable && row.mode !== 'curve' && (
            <p className="fan-hint">
              {row.curve === undefined || row.curve === null ? `${t('FanText.Faded')} ` : ''}
              {t('FanText.DragHint')}
              {row.own ? '' : ` ${t('FanText.DragLeavesAll')}`}
            </p>
          )}
          <div className="fan-actions">
            {row.settable && row.mode !== 'auto' && <Button onClick={() => onChoice({ mode: 'auto' })}>{t('FanText.GiveFanBack')}</Button>}
            <Button kind="subtle" aria-expanded={advanced} onClick={() => setAdvanced(!advanced)}>
              {t('FanText.Advanced')}
            </Button>
          </div>
          {advanced && (
            <div className="fan-advanced">
              <Switch label={t('FanText.Pump')} checked={row.pump} disabled={row.pump} onChange={onPump} />
              <p className="fan-hint">{t(row.pump ? 'FanText.PumpMarked' : 'FanText.PumpHint')}</p>
              <p className="fan-hint">{t('FanText.CalibrationHint', Math.round(row.floor))}</p>
              <Button shield onClick={onCalibrate}>
                {t('FanText.Calibrate')}
              </Button>
            </div>
          )}
        </div>
      )}
      <Dialog
        open={dropping !== undefined}
        title={t('FanText.DropTitle', row.name)}
        main={t('FanText.Drop')}
        destroys
        onMain={() => {
          onChoice(dropping ?? null);
          setDropping(undefined);
        }}
        cancel={t('FanText.Keep')}
        onCancel={() => setDropping(undefined)}
      >
        {t('FanText.DropText')}
      </Dialog>
    </div>
  );
}
