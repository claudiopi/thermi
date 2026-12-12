import { useEffect, useRef, useState } from 'react';
import type { FanChoice, FanRow, FanSwitchAsk, FansBlocked, FansCalibrating, FansPageView } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { Button, Card, CardRow, CardStack, InfoBar, LinkButton, Progress, Switch } from '../kit';
import { useText, type TextKey } from '../texts/Texts';
import { FanLine } from './FanLine';
import { PageLoading } from '../app/PageLoading';
import './fans.css';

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
  /** The fan whose row is brought into view as the page opens, by its control's or its speed's sensor id, as "Fan speed…" on its value asks. */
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
  onAsk: (what: FanSwitchAsk) => void;
}

/**
 * At most one block under the switch: the calibration under way or waiting for the PC to settle, what the prompt ended in, a
 * fan program, with its stop where it runs as a service, the program thermi stopped, with its give-back, a calibration that
 * stopped as the PC never settled, or the calibration still due.
 */
function Notice({ view, said, busy, onAsk }: NoticeProps) {
  const t = useText();
  const calibrating = view.calibrating ?? null;
  if (calibrating !== null) {
    return <Calibrating calibrating={calibrating} />;
  }
  const bar = programBar(view);
  // A prompt refused keeps the program's own action beside it, to ask again.
  const action = bar?.ask === undefined ? undefined : <ProgramAsk program={bar.program} ask={bar.ask} busy={busy} onAsk={onAsk} />;
  const notice =
    said !== null ? <InfoBar intent="warning" message={t(said)} actions={action} />
    : bar !== null ? <InfoBar intent="info" message={t(bar.message, bar.program)} actions={action} />
    : view.unsettled ? <Unsettled onCalibrate={() => onAsk('calibrate')} />
    : view.uncalibrated ? <InfoBar intent="info" title={t('FanText.CalibrateTitle')} message={t('FanText.Uncalibrated')} />
    : null;
  return notice === null ? null : <div role="status">{notice}</div>;
}

interface ProgramBar {
  program: string;
  message: TextKey;
  ask: 'take' | 'give-back' | undefined;
}

interface ProgramAskProps {
  program: string;
  ask: 'take' | 'give-back';
  busy: boolean;
  onAsk: (what: FanSwitchAsk) => void;
}

const programAsks = { take: 'FanText.TakeProgram', 'give-back': 'FanText.GiveBackProgram' } as const;

function ProgramAsk({ program, ask, busy, onAsk }: ProgramAskProps) {
  const t = useText();
  return (
    <Button shield disabled={busy} onClick={() => onAsk(ask)}>
      {t(programAsks[ask], program)}
    </Button>
  );
}

// A fan program that runs, which a service's stops for thermi, or the one thermi stopped, which it gives back.
function programBar(view: FansPageView): ProgramBar | null {
  if (view.program != null) {
    return { program: view.program, message: 'FanText.ProgramRunning', ask: view.stoppable ? 'take' : undefined };
  }
  return view.taken == null ? null : { program: view.taken, message: 'FanText.ProgramTaken', ask: 'give-back' };
}

function Calibrating({ calibrating }: { calibrating: FansCalibrating }) {
  const t = useText();
  const said = calibrating.waiting ? 'FanText.CalibratingWaits' : 'FanText.CalibratingText';
  return (
    <Card>
      <div role="status">
        <CardRow label={t('FanText.CalibratingFan', calibrating.name, calibrating.at, calibrating.of)} description={t(said)} />
      </div>
      <div className="fans-progress">
        <Progress label={t('FanText.Calibration')} value={(calibrating.at - 1) / calibrating.of} />
      </div>
    </Card>
  );
}

function Unsettled({ onCalibrate }: { onCalibrate: () => void }) {
  const t = useText();
  return (
    <InfoBar
      intent="warning"
      message={t('FanText.Unsettled')}
      actions={
        <Button shield onClick={onCalibrate}>
          {t('WindowText.TryAgain')}
        </Button>
      }
    />
  );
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

interface FoldedProps {
  rows: readonly FanRow[];
  /** Whether they show as the page opens, as one of them is the fan "Fan speed…" asked for. */
  shown: boolean;
}

/** The board's headers with no fan, folded under the line that counts them. */
function Folded({ rows, shown }: FoldedProps) {
  const t = useText();
  // Until the person shows or hides them, they show as the page opened them.
  const [chosen, setChosen] = useState<boolean | null>(null);
  const open = chosen ?? shown;
  if (rows.length === 0) return null;
  return (
    <>
      <p className="fan-hint fans-folded">
        {t('FanText.NoFanCount', rows.length)} <LinkButton onClick={() => setChosen(!open)}>{t(open ? 'FanText.HideThem' : 'FanText.ShowThem')}</LinkButton>
      </p>
      {open && (
        <Card>
          {rows.map((row) => (
            <div key={row.id} className="fan-row fan-head">
              <div className="fan-name">
                <div className="fan-title fan-muted">{row.name}</div>
              </div>
              <div className="fan-says">{t('FanText.NoFanLine')}</div>
            </div>
          ))}
        </Card>
      )}
    </>
  );
}

/**
 * The Fans page: the switch first, at most one notice under it, then, once fan control is on, a row for each fan, and the
 * headers with no fan folded. Every state, choice and curve it shows is C#'s answer, which the page draws as it comes.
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
  const choose = (fan: string, choice: FanChoice): void => answered(bridge()?.setFan(fan, choice));
  const asked = (row: FanRow): boolean => open !== null && (row.id === open || row.fan === open);
  const folded = view.fans.filter((row) => row.folded);
  const listed = view.fans.filter((row) => !row.folded);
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
          <Notice view={view} said={said} busy={busy} onAsk={(what) => void ask(what)} />
          {/* Listed while off too, each with its speed, so the person sees what turning it on lets them choose for. */}
          {listed.length > 0 && (
            <Card>
              {listed.map((row) => (
                <FanLine
                  key={row.id}
                  row={row}
                  view={view}
                  onChoice={choose}
                  onPump={() => answered(bridge()?.markPump(row.id))}
                  onAgree={() => answered(bridge()?.agreeFan(row.id))}
                  onCalibrate={() => void ask('calibrate')}
                  busy={busy}
                  opened={asked(row)}
                />
              ))}
            </Card>
          )}
          <Folded rows={folded} shown={folded.some(asked)} />
        </CardStack>
      )}
    </div>
  );
}
