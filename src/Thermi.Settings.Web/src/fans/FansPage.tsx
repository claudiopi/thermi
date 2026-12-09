import { useEffect, useState } from 'react';
import type { FanChoice, FanSwitchAsk, FansBlocked, FansPageView } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { Button, Card, CardRow, CardStack, InfoBar, Segmented, Switch } from '../kit';
import { useText, type TextKey } from '../texts/Texts';
import { FanLine, presets, presetText } from './FanLine';
import './fans.css';

const blockedText: Record<FansBlocked, TextKey> = {
  'service-stopped': 'FanText.BlockedServiceStopped',
  'per-user-install': 'FanText.BlockedPerUser',
  'driver-missing': 'FanText.BlockedDriver',
  laptop: 'FanText.BlockedLaptop',
  mac: 'FanText.BlockedMac',
  'no-fan-offered': 'FanText.BlockedNoFan',
};

export interface FansPageProps {
  /** Counts each refresh of the window, new readings included, on which the fans are read again. */
  version: number;
}

/** What the switch says under it, by where fan control stands. */
function switchKey(view: FansPageView): TextKey {
  if (view.giveBack) return 'FanText.SwitchCrash';
  if (view.program !== undefined && view.program !== null) return 'FanText.SwitchProgram';
  if (!view.on) return 'FanText.SwitchOff';
  return view.fans.some((fan) => fan.state === 'held' || fan.state === 'held-with-chip') ? 'FanText.SwitchOn' : 'FanText.SwitchOnAuto';
}

/**
 * The Fans page: the switch first, at most one notice under it, "All fans", then a row for each fan. Every state, choice
 * and curve it shows is C#'s answer, which the page draws as it comes.
 */
export function FansPage({ version }: FansPageProps) {
  const t = useText();
  const [view, setView] = useState<FansPageView | null>(null);
  const [said, setSaid] = useState<TextKey | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let live = true;
    void bridge()?.fans().then((next) => live && setView(next));
    return () => {
      live = false;
    };
  }, [version]);
  if (view === null) return null;
  const answered = (next: Promise<FansPageView> | undefined): void => void next?.then(setView);
  const ask = async (what: FanSwitchAsk): Promise<void> => {
    const from = bridge();
    if (from === null) return;
    setBusy(true);
    const answer = await from.switchFans(what);
    setSaid(answer === 'refused' ? 'FanText.Refused' : answer === 'failed' ? 'FanText.Failed' : null);
    if (answer === 'done') setView(await from.fans());
    setBusy(false);
  };
  const program = view.program ?? null;
  const notice =
    said !== null ? <InfoBar intent="warning" message={t(said)} />
    : program !== null ? <InfoBar intent="info" message={t('FanText.ProgramRunning', program)} />
    : view.uncalibrated ? (
      <InfoBar
        intent="info"
        message={t('FanText.Uncalibrated')}
        actions={
          <Button shield disabled={busy} onClick={() => void ask('calibrate')}>
            {t('FanText.Calibrate')}
          </Button>
        }
      />
    ) : null;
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
        <div role="status">
          <InfoBar intent="info" message={t(blockedText[view.blocked])} />
        </div>
      ) : (
        <CardStack>
          <Card>
            <CardRow label={t('FanText.Switch')} description={program === null ? t(switchKey(view)) : t('FanText.SwitchProgram', program)}>
              <Switch
                label={t('FanText.Switch')}
                stateText={t(view.on ? 'FanText.On' : 'FanText.Off')}
                checked={view.on}
                disabled={busy || view.giveBack}
                onChange={(on) => void ask(on ? 'on' : 'off')}
              />
            </CardRow>
          </Card>
          {notice !== null && <div role="status">{notice}</div>}
          {view.on && program === null && !view.giveBack && (
            <Card>
              <CardRow label={t('FanText.All')} description={t('FanText.AllHint')}>
                <Segmented
                  label={t('FanText.All')}
                  choices={presets.map((mode) => ({ value: mode, text: t(presetText[mode] ?? 'FanText.Auto') }))}
                  value={view.all}
                  disabled={view.uncalibrated}
                  onChange={(mode) => choose(null, { mode: mode as FanChoice['mode'] })}
                />
              </CardRow>
            </Card>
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
                onCalibrate={() => void ask('calibrate')}
              />
            ))}
          </Card>
        </CardStack>
      )}
    </div>
  );
}
