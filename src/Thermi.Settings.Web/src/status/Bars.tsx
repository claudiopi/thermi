import { useEffect, useRef, useState } from 'react';
import type { ExtensionState, FixAnswer } from '../bridge/bridge.g';
import { bridge, type WindowData } from '../bridge/useWindow';
import { Button, Dialog, Icon, InfoBar, LinkButton, Progress } from '../kit';
import { type TextKey, useText } from '../texts/Texts';
import './status.css';

/**
 * Where the driver's install is: offered, asked of Windows, refused, done for a moment, or waiting for Windows to
 * restart, which stays, since nothing reads until then.
 */
type DriverStep = 'offered' | 'installing' | 'refused' | 'installed' | 'restart';

/** How long "Driver installed" stays before its bar goes. */
const installedFor = 8_000;

/** The driver's dialog: what it is, what installing it does, and the games that may mind it. */
function DriverDialog({ open, label, onInstall, onClose }: { open: boolean; label: string; onInstall: () => void; onClose: () => void }) {
  const t = useText();
  return (
    <Dialog
      open={open}
      title={t('WindowText.DriverTitle')}
      main={label}
      onMain={onInstall}
      cancel={t('UiText.Close')}
      onCancel={onClose}
      shield
    >
      <p className="t-dialog-text">{t('WindowText.DriverReads')}</p>
      <p className="t-dialog-text">
        <b>{t('WindowText.DriverInstallLead')}</b> {t('WindowText.DriverInstallText')}
      </p>
      <p className="t-dialog-text">
        <b>{t('WindowText.DriverAntiCheatLead')}</b> {t('WindowText.DriverAntiCheat')}
      </p>
    </Dialog>
  );
}

/** Try again takes the focus as it comes, from the bar that held it while Windows asked. */
const focusOnMount = (button: HTMLButtonElement | null): void => button?.focus();

/**
 * The driver's bar through its install: offered with its dialog, then installing, refused or installed. A per-user install
 * gets its driver with thermi installed for everyone, which the button says.
 */
function DriverBar({ needed, forEveryone, onInstalled }: { needed: boolean; forEveryone: boolean; onInstalled: () => void }) {
  const t = useText();
  const label = t(forEveryone ? 'WindowText.InstallForEveryone' : 'WindowText.InstallDriver');
  const [step, setStep] = useState<DriverStep>('offered');
  const [asking, setAsking] = useState(false);
  const bar = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (step !== 'installed') {
      return;
    }
    const done = setTimeout(() => setStep('offered'), installedFor);
    return () => clearTimeout(done);
  }, [step]);
  const install = async (): Promise<void> => {
    setAsking(false);
    setStep('installing');
    // The button goes while Windows asks, so the focus waits on the bar.
    bar.current?.focus();
    // A call that fails installed nothing either, so it is refused too, and Try again stays offered.
    const ended = (await bridge()?.installDriver().catch(() => undefined)) ?? 'not-installed';
    setStep(ended === 'installed' ? 'installed' : ended === 'restart-windows' ? 'restart' : 'refused');
    if (ended === 'installed') {
      onInstalled();
    }
  };
  if (step === 'offered' && !needed) {
    return null;
  }
  return (
    <div ref={bar} tabIndex={-1} className="t-bar">
      {step === 'offered' && (
        <InfoBar
          intent="warning"
          title={t('WindowText.DriverNeeded')}
          message={t('WindowText.DriverAsks')}
          actions={
            <>
              <Button shield onClick={() => void install()}>
                {label}
              </Button>
              <LinkButton onClick={() => setAsking(true)}>{t('WindowText.WhatIsThis')}</LinkButton>
            </>
          }
        />
      )}
      {step === 'installing' && (
        <InfoBar
          intent="info"
          title={t('WindowText.DriverInstalling')}
          actions={
            <span className="t-bar-progress">
              <Progress label={t('WindowText.DriverInstalling')} />
            </span>
          }
        />
      )}
      {step === 'restart' && (
        <InfoBar intent="warning" title={t('WindowText.DriverRestart')} message={t('WindowText.DriverRestartMore')} />
      )}
      {step === 'refused' && (
        <InfoBar
          intent="error"
          title={t('WindowText.DriverRefused')}
          message={t('WindowText.DriverRefusedMore')}
          actions={
            <>
              <Button ref={focusOnMount} shield onClick={() => void install()}>
                {t('WindowText.TryAgain')}
              </Button>
              <LinkButton onClick={() => setAsking(true)}>{t('WindowText.WhatIsThis')}</LinkButton>
            </>
          }
        />
      )}
      {step === 'installed' && (
        <InfoBar
          intent="success"
          title={t('WindowText.DriverInstalled')}
          message={t('WindowText.DriverReading')}
          actions={
            <Button
              kind="subtle"
              className="t-bar-dismiss"
              icon={<Icon name="close" />}
              label={t('CatalogText.Dismiss')}
              onClick={() => {
                setStep('offered');
                onInstalled();
              }}
            />
          }
        />
      )}
      <DriverDialog open={asking} label={label} onInstall={() => void install()} onClose={() => setAsking(false)} />
    </div>
  );
}

/**
 * The sensor service's bar: stopped, with Start it, and why when another program holds its pipe, or readings late,
 * which come back on their own.
 */
function ServiceBar({ data }: { data: WindowData }) {
  const t = useText();
  const service = data.sensors.service;
  if (service === 'stale') {
    return <InfoBar intent="warning" title={t('WindowText.ReadingsStale')} message={t('WindowText.ReadingsStaleMore')} />;
  }
  if (service !== 'stopped') {
    return null;
  }
  return (
    <InfoBar
      intent="error"
      title={t('WindowText.ServiceStopped')}
      message={t(data.sensors.taken ? 'WindowText.PipeTaken' : 'WindowText.ServiceStoppedMore')}
      actions={
        <Button shield={data.status.startElevates} onClick={() => void bridge()?.startService()}>
          {t('WindowText.StartIt')}
        </Button>
      }
    />
  );
}

/** What a fix bar says: offered, once its fix was refused, and once it failed, which the refusal's words say where none are given. */
interface FixWords {
  title: TextKey;
  message: TextKey;
  button: TextKey | null;
  refused: TextKey;
  refusedMore: TextKey;
  failedMore?: TextKey;
}

/**
 * A fix the desktop may ask the person about and they may refuse: one ask at a time, its button off while the desktop
 * asks; refused or failed, the bar says which and offers it again. With no button, the bar only says what the person
 * must do themselves. The button's id, where given, lets the tests press it.
 */
function FixBar({ words, take, id }: { words: FixWords; take: () => Promise<FixAnswer> | undefined; id?: string }) {
  const t = useText();
  const [step, setStep] = useState<'offered' | 'asking' | 'refused' | 'failed'>('offered');
  const ask = async (): Promise<void> => {
    setStep('asking');
    const answer = (await take()?.catch((): FixAnswer => 'failed')) ?? 'failed';
    setStep(answer === 'done' ? 'offered' : answer);
  };
  const refused = step === 'refused' || step === 'failed';
  const more = step === 'failed' ? (words.failedMore ?? words.refusedMore) : words.refusedMore;
  return (
    <InfoBar
      intent={refused ? 'error' : 'warning'}
      title={t(refused ? words.refused : words.title)}
      message={t(refused ? more : words.message)}
      actions={
        words.button === null ? undefined : (
          <Button id={id} ref={refused ? focusOnMount : null} disabled={step === 'asking'} onClick={() => void ask()}>
            {t(refused ? 'WindowText.TryAgain' : words.button)}
          </Button>
        )
      }
    />
  );
}

/**
 * The GNOME Shell extension's bar, while C# offers its fix: missing, to install behind GNOME's own prompt, or off, to
 * turn on, which for a copy the Shell has yet to read turns it on for the next sign-in; refused, it says so and offers it
 * again. Off with every extension of the person's, a switch only they turn back on in GNOME's Extensions app, it says so
 * with no button. Installed, on and not read by the Shell, the window shows nothing but that (SignInFirst). Once the
 * Shell has it on, C# offers no fix and the bar goes. Its button's id lets the Linux tests press it through AT-SPI.
 */
function ExtensionBar({ fix }: { fix: ExtensionState | null }) {
  if (fix === null || fix === 'enabled' || fix === 'next-sign-in') {
    return null;
  }
  const words = {
    missing: ['WindowText.ExtensionMissing', 'WindowText.ExtensionMissingMore', 'WindowText.InstallExtension'],
    disabled: ['WindowText.ExtensionDisabled', 'WindowText.ExtensionDisabledMore', 'WindowText.EnableExtension'],
    'all-off': ['WindowText.ExtensionAllOff', 'WindowText.ExtensionAllOffMore', null],
    'other-version': ['WindowText.ExtensionOtherVersion', 'WindowText.ExtensionOtherVersionMore', 'HostText.GnomeExtensionUpdate'],
  } as const;
  const [title, message, button] = words[fix];
  return (
    <FixBar
      id="t-extension-fix"
      words={{ title, message, button, refused: 'WindowText.ExtensionRefused', refusedMore: message }}
      take={() => bridge()?.installExtension().then((installed): FixAnswer => (installed ? 'done' : 'refused'))}
    />
  );
}

/** A Mac's thermi-cli on no PATH: linked into /usr/local/bin behind macOS's prompt for an administrator. */
const cliWords: FixWords = {
  title: 'WindowText.CliOffPath',
  message: 'WindowText.CliOffPathMore',
  button: 'WindowText.AddCliToPath',
  refused: 'WindowText.CliRefused',
  refusedMore: 'WindowText.CliRefusedMore',
  failedMore: 'WindowText.CliFailedMore',
};

/** thermi's notifications, declined on a Mac, which only the person turns on again, in System Settings. */
function NoticesBar() {
  const t = useText();
  return (
    <InfoBar
      intent="warning"
      title={t('WindowText.NoticesOff')}
      message={t('WindowText.NoticesOffMore')}
      actions={<Button onClick={() => void bridge()?.fix('turn-notices-on')}>{t('WindowText.TurnNoticesOn')}</Button>}
    />
  );
}

function OverlayBar() {
  const t = useText();
  const [failed, setFailed] = useState(false);
  const start = async (): Promise<void> => {
    setFailed(false);
    setFailed(!((await bridge()?.startOverlay().catch(() => false)) ?? false));
  };
  return (
    <InfoBar
      intent={failed ? 'error' : 'info'}
      title={t(failed ? 'WindowText.OverlayNotStarted' : 'UiText.OverlayNotRunning')}
      actions={
        <Button ref={failed ? focusOnMount : null} onClick={() => void start()}>
          {t(failed ? 'WindowText.TryAgain' : 'UiText.StartOverlay')}
        </Button>
      }
    />
  );
}

export interface BarsProps {
  data: WindowData;
  /** The driver installed: the focus goes back to the list's selected row. */
  onDriverInstalled: () => void;
}

/**
 * The bars under the title row, for what keeps the window from working fully, each with its fix: the overlay not
 * running, the sensor service stopped or late, the GNOME Shell extension missing or off, the CPU's driver, and on a Mac
 * thermi-cli off the PATH and thermi's notifications declined.
 */
export function Bars({ data, onDriverInstalled }: BarsProps) {
  return (
    <div className="t-bars" aria-live="polite">
      {!data.status.overlay && <OverlayBar />}
      <ServiceBar data={data} />
      <ExtensionBar fix={data.status.extension} />
      <DriverBar needed={data.status.driver} forEveryone={data.status.forEveryone} onInstalled={onDriverInstalled} />
      {!data.status.cliOnPath && <FixBar words={cliWords} take={() => bridge()?.fix('add-cli-to-path')} />}
      {data.status.notices === 'declined' && <NoticesBar />}
    </div>
  );
}
