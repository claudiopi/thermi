import { type ReactNode, useEffect, useId, useRef, useState } from 'react';
import type { CurvePoint, FanChoice, FanMode, FanRow, FansPageView } from '../bridge/bridge.g';
import { Button, Dialog, Dropdown, Icon } from '../kit';
import { useText } from '../texts/Texts';
import { FanAdvanced } from './FanAdvanced';
import { FanCurve } from './FanCurve';
import { choicesOf, saysOf } from './fanWords';

export interface FanLineProps {
  row: FanRow;
  view: FansPageView;
  /** Sets the fan's choice, or with null its way back to "Same as all". */
  onChoice: (choice: FanChoice | null) => void;
  onPump: () => void;
  onCalibrate: () => void;
  /** The person's yes to thermi's first curve on an AMD card, which the row asks for before its choice goes. */
  onAgree?: () => void;
  /** Whether the row opens as it shows, brought into view, as "Fan speed…" on its value asks. */
  opened?: boolean;
}

/** What a drag of a preset's curve does: it makes the curve the fan's own, from Balanced's where it has none. */
function DragHint({ row }: { row: FanRow }) {
  const t = useText();
  const faded = row.curve === undefined || row.curve === null;
  return (
    <p className="fan-hint">
      {faded ? `${t('FanText.Faded')} ` : ''}
      {t('FanText.DragHint')}
      {row.own ? '' : ` ${t('FanText.DragLeavesAll')}`}
    </p>
  );
}

/** A fan's opened row: why it stalled, its curve with what a drag does, its give-back to the board, and its advanced options. */
function FanOpen({ id, row, view, onChoice, onPump, onCalibrate }: FanLineProps & { id: string }) {
  const t = useText();
  const [advanced, setAdvanced] = useState(false);
  // A curve follows a temperature: with none known, Advanced's choice of one comes first.
  const curve = row.sources.length === 0 ? null : (points: CurvePoint[]): void => onChoice({ mode: 'curve', points, sources: [...row.sources] });
  const settable = row.settable;
  return (
    <div className="fan-open" id={id} role="group" aria-label={t('FanText.Curve', row.name)}>
      {row.stalled && <p className="fan-hint">{t('FanText.Stalled', row.name)}</p>}
      {settable && row.mode === 'auto' && <p className="fan-hint">{t('FanText.AutoSays')}</p>}
      {settable && row.mode !== 'fixed' && <FanCurve row={row} onCurve={curve} />}
      {settable && curve !== null && row.mode !== 'curve' && <DragHint row={row} />}
      {settable && (
        <div className="fan-actions">
          {row.mode !== 'auto' && <Button onClick={() => onChoice({ mode: 'auto' })}>{t('FanText.GiveFanBack')}</Button>}
          <Button kind="subtle" aria-expanded={advanced} onClick={() => setAdvanced(!advanced)}>
            {t('FanText.Advanced')}
          </Button>
        </div>
      )}
      {advanced && settable && <FanAdvanced row={row} view={view} onChoice={onChoice} onPump={onPump} onCalibrate={onCalibrate} />}
    </div>
  );
}

/** A choice that would hold a card ADLX tunes for the first time asks the person first, as C# holds none without a yes. */
function useAsk({ row, view, onChoice, onAgree }: FanLineProps): [(choice: FanChoice | null) => void, ReactNode] {
  const t = useText();
  const [asking, setAsking] = useState<FanChoice | null | undefined>(undefined);
  const asked = (choice: FanChoice | null): void => {
    const holds = choice === null ? view.all !== 'auto' : choice.mode !== 'auto';
    if (row.ask !== undefined && row.ask !== null && holds) setAsking(choice);
    else onChoice(choice);
  };
  const dialog = (
    <Dialog
      open={asking !== undefined}
      title={t('FanText.AskTitle', row.name)}
      main={t('FanText.AskYes')}
      onMain={() => {
        onAgree?.();
        onChoice(asking ?? null);
        setAsking(undefined);
      }}
      cancel={t('FanText.Keep')}
      onCancel={() => setAsking(undefined)}
    >
      {t(row.ask === 'factory' ? 'FanText.AskFactory' : 'FanText.AskCustom')}
    </Dialog>
  );
  return [asked, dialog];
}

/** A fan's row: its name and what it does, its speed, its drop-down, and the arrow that opens its curve and options. */
export function FanLine(props: FanLineProps) {
  const { row, view, opened = false } = props;
  const t = useText();
  const id = useId();
  // Only a row with an arrow opens: one a person may set, or one stalled.
  const [open, setOpen] = useState(opened && (row.settable || row.stalled));
  const line = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (opened) line.current?.scrollIntoView({ block: 'nearest' });
  }, [opened]);
  const [dropping, setDropping] = useState<FanChoice | null | undefined>(undefined);
  const [onChoice, asking] = useAsk(props);
  const says = saysOf(row, view);
  const ownShape = row.own && (row.mode === 'curve' || row.mode === 'fixed');
  const chosen = (value: string): void => {
    const choice: FanChoice | null = value === 'same' ? null : { mode: value as FanMode };
    if (value === row.mode && row.own) return;
    // A curve or a fixed speed of its own is lost once another is chosen, and nothing undoes a fan's choice: it asks first.
    if (ownShape) setDropping(choice);
    else onChoice(choice);
  };
  const speed = row.speed ?? null;
  return (
    <div ref={line} className="fan-row">
      <div className="fan-head">
        <div className="fan-name">
          <div className="fan-title">
            {row.name}
            {row.pump && <span className="fan-tag">{t('FanText.Pump')}</span>}
          </div>
          <div className="fan-says">{says === null ? '' : t(...says)}</div>
        </div>
        <div className="fan-rpm">
          {speed !== null && (
            <>
              <b>{Math.round(speed).toLocaleString()}</b> <small>{t('FanText.Rpm')}</small>
            </>
          )}
        </div>
        <div className="fan-pick">
          {row.settable && (
            <Dropdown label={t('FanText.FanSpeed', row.name)} choices={choicesOf(row, view, t)} value={row.own ? row.mode : 'same'} onChange={chosen} />
          )}
        </div>
        {(row.settable || row.stalled) && (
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
      {open && <FanOpen {...props} onChoice={onChoice} id={id} />}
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
      {asking}
    </div>
  );
}
