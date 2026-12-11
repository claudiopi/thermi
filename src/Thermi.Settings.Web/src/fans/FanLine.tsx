import { useEffect, useRef, useState } from 'react';
import type { FanChoice, FanMode, FanRow, FansPageView } from '../bridge/bridge.g';
import { Button, Icon, LinkButton, Menu, Segmented, type MenuEntry } from '../kit';
import { useText } from '../texts/Texts';
import { Dropping } from './Dropping';
import { FanTools } from './FanTools';
import { choices, choiceText, chosenOf, presetSays, saysOf } from './fanWords';
import { asks, useFanAsk } from './useFanAsk';

export interface FanLineProps {
  row: FanRow;
  view: FansPageView;
  /** Sets a fan's choice: this one's, or another's, as sharing this curve does. */
  onChoice: (fan: string, choice: FanChoice) => void;
  onPump: () => void;
  onCalibrate: () => void;
  /** Whether the OS's prompt for a calibration is open, which a row's button waits for. */
  busy?: boolean;
  /** The person's yes to thermi's first curve on an AMD card, which the row asks for before its choice goes. */
  onAgree?: () => void;
  /** Whether the row is brought into view as it shows, as "Fan speed…" on its value asks. */
  opened?: boolean;
}

/** A row's menu: the pump's mark and a new calibration, for a board's fan, a stalled one's too; none for a card's. */
function menuOf(row: FanRow, t: ReturnType<typeof useText>, { onPump, onCalibrate }: Pick<FanLineProps, 'onPump' | 'onCalibrate'>): MenuEntry[] {
  if (row.card || !(row.settable || row.stalled)) return [];
  return [
    ...(row.pump || !row.settable ? [] : [{ kind: 'action' as const, id: 'pump', text: t('FanText.PumpItem'), onRun: onPump }]),
    { kind: 'action', id: 'calibrate', text: t('FanText.CalibrateAgain'), onRun: onCalibrate },
  ];
}

interface FanHeadProps extends Pick<FanLineProps, 'row' | 'view' | 'onPump' | 'onCalibrate' | 'busy'> {
  chosen: string;
  onChoose: (value: string) => void;
}

/** A row's calibration, behind the prompt, waiting while a calibration, a fan program or a give-back runs. */
function CalibrateButton({ row, view, busy, onCalibrate }: { row: FanRow; view: FansPageView; busy: boolean; onCalibrate: () => void }) {
  const t = useText();
  const waits = busy || view.giveBack || (view.calibrating ?? null) !== null || (view.program ?? null) !== null;
  return (
    <Button shield disabled={waits} label={t('FanText.CalibrateFan', row.name)} onClick={onCalibrate}>
      {t('FanText.Calibrate')}
    </Button>
  );
}

/** A fan's name and what it runs now, its speed, its choice, and its menu. */
function FanHead({ row, view, chosen, onChoose, busy = false, ...props }: FanHeadProps) {
  const t = useText();
  const speed = row.speed ?? null;
  const entries = menuOf(row, t, props);
  const choosing = view.on && !row.lost && (view.blocked === undefined || view.blocked === null);
  return (
    <div className="fan-head">
      <div className="fan-name">
        <div className="fan-title">
          {row.name}
          {row.pump && <span className="fan-tag">{t('FanText.Pump')}</span>}
        </div>
        <div className="fan-says">{saysOf(row, view, t) ?? ''}</div>
      </div>
      <div className="fan-rpm">
        {speed !== null && (
          <>
            <b>{Math.round(speed).toLocaleString()}</b> <small>{t('FanText.Rpm')}</small>
          </>
        )}
      </div>
      {row.calibrate && <CalibrateButton row={row} view={view} busy={busy} onCalibrate={props.onCalibrate} />}
      {choosing && !row.calibrate && (
        <Segmented
          label={t('FanText.FanSpeed', row.name)}
          choices={choices.map((each) => ({ value: each, text: t(choiceText[each]) }))}
          value={chosen}
          disabled={!row.settable}
          onChange={onChoose}
        />
      )}
      {entries.length > 0 && <Menu trigger={<Button kind="subtle" icon={<Icon name="more" />} label={t('FanText.More', row.name)} />} entries={entries} />}
    </div>
  );
}

/**
 * A fan's row: its head, and under it a preset's line, or a custom curve's panel. Choosing another choice than a curve or a
 * fixed speed of its own asks first, as nothing undoes it.
 */
export function FanLine(props: FanLineProps) {
  const { row, view, opened = false } = props;
  const t = useText();
  const line = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (opened) line.current?.scrollIntoView({ block: 'nearest' });
  }, [opened]);
  const [dropping, setDropping] = useState<FanChoice | undefined>(undefined);
  const [ask, asking] = useFanAsk(() => props.onAgree?.());
  const send = (choice: FanChoice): void =>
    ask(asks(row) && choice.mode !== 'auto' ? [row] : [], () => props.onChoice(row.id, choice), () => undefined);
  // A curve starts from what the fan runs, following its temperature, else the first the page offers.
  const followed = row.sources.length > 0 ? [...row.sources] : view.temperatures.slice(0, 1).map((each) => each.id);
  const custom = (): FanChoice => ({ mode: 'curve', points: [...(row.curve ?? row.shape)], sources: followed });
  const chosen = chosenOf(row);
  const shared = row.same !== undefined && row.same !== null;
  const own = (chosen === 'custom' && !shared) || !(choices as readonly string[]).includes(chosen);
  const choose = (value: string): void => {
    if (value === chosen) return;
    const choice = value === 'custom' ? custom() : { mode: value as FanMode };
    if (own) setDropping(choice);
    else send(choice);
  };
  const preset = row.settable && !shared ? presetSays[chosen] : undefined;
  return (
    <div ref={line} className="fan-row">
      <FanHead row={row} view={view} chosen={chosen} onChoose={choose} onPump={props.onPump} onCalibrate={props.onCalibrate} busy={props.busy ?? false} />
      {row.stalled && <p className="fan-hint fan-body">{t('FanText.Stalled', row.name)}</p>}
      {preset !== undefined && (
        <p className="fan-hint fan-body">
          {t(preset)} <LinkButton onClick={() => send(custom())}>{t('FanText.Adjust')}</LinkButton>
        </p>
      )}
      {row.settable && chosen === 'custom' && !shared && (
        <div className="fan-body">
          <FanTools row={row} view={view} onChoice={send} onOther={props.onChoice} />
        </div>
      )}
      <Dropping name={row.name} open={dropping !== undefined} onDrop={() => dropping !== undefined && send(dropping)} onClose={() => setDropping(undefined)} />
      {asking}
    </div>
  );
}
