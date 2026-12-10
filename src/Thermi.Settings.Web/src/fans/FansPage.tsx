import { useEffect, useRef, useState } from 'react';
import type { FanChoice, FanRow, FanSwitchAsk, FansBlocked, FansPageView } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { Button, Card, CardRow, CardStack, InfoBar, Progress, Segmented, Switch } from '../kit';
import { useText, type TextKey } from '../texts/Texts';
import { FanLine } from './FanLine';
import { asks, useFanAsk } from './useFanAsk';
import { presets, presetText } from './fanWords';
import { PageLoading } from '../app/PageLoading';
import './fans.css';

interface AllFansProps {
  view: FansPageView;
  disabled: boolean;
  onChoose: (choice: FanChoice) => void;
  onAgree: (card: FanRow) => void;
}

/** All fans, which asks for each card ADLX tunes that follows it; kept, All goes to every other fan and those cards wait. */
function AllFans({ view, disabled, onChoose, onAgree }: AllFansProps) {
  const t = useText();
  const [ask, asking] = useFanAsk(onAgree);
  const chosen = (mode: string): void => {
    const go = (): void => onChoose({ mode: mode as FanChoice['mode'] });
    ask(mode === 'auto' ? [] : view.fans.filter((row) => asks(row) && !row.own), go, go);
  };
  return (
    <Card>
      <CardRow label={t('FanText.All')} description={t('FanText.AllHint')}>
        <Segmented
          label={t('FanText.All')}
          choices={presets.map((mode) => ({ value: mode, text: t(presetText[mode] ?? 'FanText.Auto') }))}
          value={view.all}
          disabled={disabled}
          onChange={chosen}
        />
      </CardRow>
      {asking}
    </Card>
  );
}

const blockedText: Record<FansBlocked, TextKey> = {
  'service-stopped': 'FanText.BlockedServiceStopped',
  'per-user-install': 'FanText.BlockedPerUser',
  'driver-missing': 'FanText.BlockedDriver',
  laptop: 'FanText.BlockedLaptop',
  mac: 'FanText.BlockedMac',
  'no-fan-offered': 'FanText.BlockedNoFan',
};

// The reasons a fix of thermi's own lifts, each with its button: the install for everyone brings the driver too.
const fixText: Partial<Record<FansBlocked, TextKey>> = {
  'per-user-install': 'WindowText.InstallForEveryone',
  'driver-missing': 'WindowText.InstallDriver',
};

export interface FansPageProps {
  /** Counts each refresh of the window, new readings included, on which the fans are read again. */
  version: number;
  /** The fan whose row opens as the page does, by its control's or its speed's sensor id, as "Fan speed…" on its value asks. */
  open?: string | null;
}

/** What the switch says under it, by where fan control stands. */
function switchKey(view: FansPageView): TextKey {
  if (view.giveBack) return 'FanText.SwitchCrash';
  if (view.program !== undefined && view.program !== null) return 'FanText.SwitchProgram';
  if (!view.on) return 'FanText.SwitchOff';
  return view.fans.some((fan) => fan.state === 'held' || fan.state === 'held-with-chip') ? 'FanText.SwitchOn' : 'FanText.SwitchOnAuto';
}

interface NoticeProps {
  view: FansPageView;
  said: TextKey | null;
  busy: boolean;
  onCalibrate: () => void;
}

/** At most one block between the switch and All fans: the calibration under way, what the prompt ended in, a fan program, or the calibration still due. */
function Notice({ view, said, busy, onCalibrate }: NoticeProps) {
  const t = useText();
  const calibrating = view.calibrating ?? null;
  if (calibrating !== null) {
    return (
      <Card>
        <div role="status">
          <CardRow label={t('FanText.CalibratingFan', calibrating.name, calibrating.at, calibrating.of)} description={t('FanText.CalibratingText')} />
        </div>
        <div className="fans-progress">
          <Progress label={t('FanText.Calibration')} value={(calibrating.at - 1) / calibrating.of} />
        </div>
      </Card>
    );
  }
  const program = view.program ?? null;
  const notice =
    said !== null ? <InfoBar intent="warning" message={t(said)} />
    : program !== null ? <InfoBar intent="info" message={t('FanText.ProgramRunning', program)} />
    : view.uncalibrated ? (
      <InfoBar
        intent="info"
        message={t('FanText.Uncalibrated')}
        actions={
          <Button shield disabled={busy} onClick={onCalibrate}>
            {t('FanText.Calibrate')}
          </Button>
        }
      />
    ) : null;
  return notice === null ? null : <div role="status">{notice}</div>;
}

/** Why fan control cannot be, with the fix of thermi's own where one lifts it; a Mac's fans listed under it, only shown. */
function Blocked({ view, blocked, onFix }: { view: FansPageView; blocked: FansBlocked; onFix: () => void }) {
  const t = useText();
  const fix = fixText[blocked];
  return (
    <CardStack>
      <div role="status">
        <InfoBar
          intent="info"
          message={t(blockedText[blocked])}
          actions={
            fix === undefined ? undefined : (
              <Button shield onClick={onFix}>
                {t(fix)}
              </Button>
            )
          }
        />
      </div>
      {view.fans.length > 0 && (
        <Card>
          {view.fans.map((row) => (
            <FanLine key={row.id} row={row} view={view} onChoice={() => undefined} onPump={() => undefined} onCalibrate={() => undefined} />
          ))}
        </Card>
      )}
    </CardStack>
  );
}

/**
 * The Fans page: the switch first, at most one notice under it, "All fans", then a row for each fan. Every state, choice
 * and curve it shows is C#'s answer, which the page draws as it comes.
 */
export function FansPage({ version, open = null }: FansPageProps) {
  const t = useText();
  const [view, setView] = useState<FansPageView | null>(null);
  const [said, setSaid] = useState<TextKey | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  // Each second's readings ask again, and an answer slower than a second is overtaken by the next ask: it still shows
  // unless a later ask's, a read's or a change's, came first, or the page would show nothing for as long as the service is
  // that slow. Each ask takes its turn as it is sent.
  const reads = useRef({ asked: 0, shown: 0, gone: false });
  const turn = (): number => ++reads.current.asked;
  const show = (mine: number, next: FansPageView): boolean => {
    if (reads.current.gone || mine <= reads.current.shown) return false;
    reads.current.shown = mine;
    setView(next);
    return true;
  };
  useEffect(() => {
    const all = reads.current;
    all.gone = false;
    return () => {
      all.gone = true;
    };
  }, []);
  useEffect(() => {
    const all = reads.current;
    const mine = ++all.asked;
    void bridge()
      ?.fans()
      .then((next) => {
        if (all.gone || mine <= all.shown) return;
        all.shown = mine;
        setView(next);
        setFailed(false);
      })
      .catch(() => setFailed(true));
  }, [version]);
  if (view === null) return <PageLoading failed={failed} />;
  // A change C# refused says so until the person's next change, as a prompt refused does: the fans read again each
  // second come back unrefused.
  const answered = (next: Promise<FansPageView> | undefined): void => {
    const mine = turn();
    void next?.then((answer) => {
      setSaid(answer.refused ? 'FanText.Refused' : null);
      show(mine, answer);
    });
  };
  // One prompt: turning control on where the fans wait for their calibration calibrates them too, as C# decides.
  const ask = async (what: FanSwitchAsk): Promise<void> => {
    const from = bridge();
    if (from === null) return;
    setBusy(true);
    try {
      const answer = await from.switchFans(what);
      setSaid(answer === 'refused' ? 'FanText.Refused' : answer === 'failed' ? 'FanText.Failed' : null);
      if (answer === 'done') {
        const mine = turn();
        show(mine, await from.fans());
      }
    } finally {
      setBusy(false);
    }
  };
  const fix = async (): Promise<void> => {
    const from = bridge();
    if (from === null) return;
    const ended = await from.installDriver().catch(() => 'not-installed' as const);
    setSaid(ended === 'refused' ? 'FanText.Refused' : ended === 'not-installed' ? 'FanText.Failed' : null);
    const mine = turn();
    show(mine, await from.fans());
  };
  const program = view.program ?? null;
  const calibrating = view.calibrating !== undefined && view.calibrating !== null;
  const choose = (fan: string | null, choice: FanChoice | null): void => answered(bridge()?.setFan(fan, choice));
  return (
    <div className="fans-page">
      <h2 className="fans-title">{t('FanText.FansTab')}</h2>
      {view.giveBack && (
        <div role="alert">
          <InfoBar
            intent="error"
            message={t('FanText.Crashed')}
            actions={
              <Button kind="accent" onClick={() => answered(bridge()?.giveFansBack())}>
                {t('FanText.GiveBack')}
              </Button>
            }
          />
        </div>
      )}
      {view.blocked !== undefined && view.blocked !== null ? (
        <Blocked view={view} blocked={view.blocked} onFix={() => void fix()} />
      ) : (
        <CardStack>
          <Card>
            <CardRow label={t('FanText.Switch')} description={program === null ? t(switchKey(view)) : t('FanText.SwitchProgram', program)}>
              <Switch
                label={t('FanText.Switch')}
                stateText={t(view.on ? 'FanText.On' : 'FanText.Off')}
                checked={view.on}
                // Turning it off while a calibration runs is how a person stops it, as it gives every fan back.
                disabled={busy || view.giveBack}
                onChange={(on) => void ask(on ? 'on' : 'off')}
              />
            </CardRow>
          </Card>
          <Notice view={view} said={said} busy={busy} onCalibrate={() => void ask('calibrate')} />
          {view.on && program === null && !view.giveBack && (
            <AllFans
              view={view}
              disabled={view.uncalibrated || calibrating}
              onChoose={(choice) => choose(null, choice)}
              onAgree={(card) => answered(bridge()?.agreeFan(card.id))}
            />
          )}
          <h3 className="fans-group">{t('FanText.Board')}</h3>
          <Card>
            {view.fans.map((row) => (
              <FanLine
                key={row.id}
                row={row}
                view={view}
                onChoice={(choice) => choose(row.id, choice)}
                onPump={() => answered(bridge()?.markPump(row.id))}
                onAgree={() => answered(bridge()?.agreeFan(row.id))}
                onCalibrate={() => void ask('calibrate')}
                opened={open !== null && (row.id === open || row.fan === open)}
              />
            ))}
          </Card>
        </CardStack>
      )}
    </div>
  );
}
