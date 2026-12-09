import { useEffect, useId, useRef, useState } from 'react';
import type { About, AutoUpdates, UpdatesChange, UpdatesLock } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { SwitchLine } from '../app/SwitchLine';
import { Card, CardRow, Dialog, Segmented } from '../kit';
import { useText, type TextKey } from '../texts/Texts';

type Control = 'switch' | 'channel';

type Missed = Exclude<UpdatesChange, 'done'>;

/** Why the switch or the channel cannot change, as its line says it. */
const lockLines: Record<UpdatesLock, TextKey> = {
  'not-built': 'WindowText.UpdatesNotUpdating',
  policy: 'WindowText.UpdatesLockPolicy',
  'not-owner': 'WindowText.UpdatesLockNotOwner',
  aur: 'WindowText.UpdatesLockAur',
  'no-repository': 'WindowText.UpdatesLockNoRepository',
  'switch-off': 'WindowText.UpdatesLockSwitchOff',
};

/** Why a change did not happen, which the line says until the next change. */
const changeLines: Record<Missed, TextKey> = {
  cancelled: 'WindowText.UpdatesChangeCancelled',
  refused: 'WindowText.UpdatesChangeRefused',
  failed: 'WindowText.UpdatesChangeFailed',
  'no-agent': 'WindowText.UpdatesChangeNoAgent',
};

/** A control's line: why its last change did not happen, else why it cannot change, else what it does. */
const lineOf = (missed: Missed | null, lock: UpdatesLock | null | undefined, otherwise: TextKey): TextKey =>
  missed !== null ? changeLines[missed] : lock != null ? lockLines[lock] : otherwise;

/**
 * A change on its way, shown at once while the OS's prompt asks; once made, until About is read again, whose answer then
 * decides, so the control never flicks back in between.
 */
interface Pending {
  to: boolean;
  /** About as it was when C# made the change, or null while it asks. */
  at: About | null;
}

/**
 * General's "Automatic updates" and "Update channel": turning updates off and choosing beta each ask first, behind a
 * dialog whose Cancel is the default; what C# answers decides the rest, read again from About after each change.
 */
export function UpdatesCard({ about, onChanged }: { about: About; onChanged: () => void }) {
  const t = useText();
  const channelLine = useId();
  const [asking, setAsking] = useState<Control | null>(null);
  const [pending, setPending] = useState<Record<Control, Pending | null>>({ switch: null, channel: null });
  const [missed, setMissed] = useState<Record<Control, Missed | null>>({ switch: null, channel: null });
  // About is read again each second while its card is open, so a change's answer waits on the latest read, not the click's.
  const latest = useRef(about);
  useEffect(() => {
    latest.current = about;
  }, [about]);
  // A host whose updates thermi cannot turn shows no row at all.
  const updates: AutoUpdates | null | undefined = about.autoUpdates;
  if (updates == null) {
    return null;
  }
  const { on, lock, noticeOnly, channel } = updates;

  const shown = (control: Control, value: boolean): boolean => {
    const waiting = pending[control];
    return waiting !== null && (waiting.at === null || waiting.at === about) ? waiting.to : value;
  };
  const change = async (control: Control, to: boolean): Promise<void> => {
    setAsking(null);
    setMissed((before) => ({ ...before, [control]: null }));
    setPending((before) => ({ ...before, [control]: { to, at: null } }));
    const from = bridge();
    const answer = (await (control === 'switch' ? from?.setAutoUpdates(to) : from?.setUpdateChannel(to))) ?? 'failed';
    setPending((before) => ({ ...before, [control]: answer === 'done' ? { to, at: latest.current } : null }));
    setMissed((before) => ({ ...before, [control]: answer === 'done' ? null : answer }));
    onChanged();
  };

  const beta = channel !== null && shown('channel', channel.beta);
  return (
    <Card>
      <SwitchLine
        label={t('WindowText.AutoUpdates')}
        description={t(lineOf(missed.switch, lock, noticeOnly ? 'WindowText.AutoUpdatesNotice' : 'WindowText.AutoUpdatesLine'))}
        checked={shown('switch', on)}
        disabled={lock !== null}
        onChange={(to) => (to ? void change('switch', true) : setAsking('switch'))}
      />
      {channel !== null && (
        <CardRow
          label={t('WindowText.UpdateChannel')}
          description={t(lineOf(missed.channel, channel.lock, 'WindowText.ChannelLine'))}
          descriptionId={channelLine}
        >
          <Segmented
            label={t('WindowText.UpdateChannel')}
            choices={[
              { value: 'stable', text: t('WindowText.ChannelStable') },
              { value: 'beta', text: t('WindowText.ChannelBeta') },
            ]}
            value={beta ? 'beta' : 'stable'}
            disabled={channel.lock != null}
            describedBy={channelLine}
            onChange={(value) => (value === 'beta' ? setAsking('channel') : void change('channel', false))}
          />
        </CardRow>
      )}
      <Dialog
        open={asking === 'switch'}
        title={t('WindowText.UpdatesOffTitle')}
        main={t('WindowText.UpdatesTurnOff')}
        onMain={() => void change('switch', false)}
        cancel={t('UiText.Cancel')}
        onCancel={() => setAsking(null)}
        destroys
      >
        {noticeOnly ? (
          <p className="t-dialog-text">{t('WindowText.UpdatesOffNotice')}</p>
        ) : (
          <>
            <p className="t-dialog-text">{t('WindowText.UpdatesOffLoses')}</p>
            <p className="t-dialog-text">{t('WindowText.UpdatesOffByHand')}</p>
          </>
        )}
      </Dialog>
      <Dialog
        open={asking === 'channel'}
        title={t('WindowText.BetaTitle')}
        main={t('WindowText.UseBeta')}
        onMain={() => void change('channel', true)}
        cancel={t('UiText.Cancel')}
        onCancel={() => setAsking(null)}
        destroys
      >
        <p className="t-dialog-text">{t('WindowText.BetaBody')}</p>
      </Dialog>
    </Card>
  );
}
