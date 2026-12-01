import { useState } from 'react';
import type { Bridge } from '../bridge/bridge.g';
import { bridge, useBridgeRead, useEdit, type WindowData } from '../bridge/useWindow';
import { SwitchLine } from '../app/SwitchLine';
import { Button, Card, CardRow, Dialog } from '../kit';
import { useText } from '../texts/Texts';

const readSize = (from: Bridge): Promise<string> => from.historySize();

/**
 * The history: its switch, what it keeps, how much of the disk it takes, read again as the settings change and once it
 * is cleared, and "Clear history…" behind a dialog whose Cancel is the default. A clear another thermi held off, or one that
 * failed, says so.
 */
export function HistoryCard({ data }: { data: WindowData }) {
  const t = useText();
  const edit = useEdit();
  const [asking, setAsking] = useState(false);
  const [held, setHeld] = useState(false);
  const size = useBridgeRead(readSize, data.changes, data.changes);
  const clear = (): void => {
    setAsking(false);
    void bridge()
      ?.clearHistory()
      .then(
        (cleared) => setHeld(!cleared),
        () => setHeld(true),
      );
  };
  return (
    <Card>
      <SwitchLine
        label={t('WindowText.HistoryField')}
        description={t('WindowText.HistoryKeeps')}
        checked={data.settings.history !== 'off'}
        onChange={(on) => void edit({ kind: 'thermi', field: 'history', value: on ? 'on' : 'off' })}
      />
      <CardRow label={size ?? ''} description={held ? t('WindowText.HistoryNotCleared') : undefined}>
        <Button className="t-small-button" onClick={() => setAsking(true)}>
          {t('WindowText.ClearHistory')}
        </Button>
      </CardRow>
      <Dialog
        open={asking}
        title={t('WindowText.ClearHistoryTitle')}
        main={t('WindowText.ClearHistoryButton')}
        onMain={clear}
        cancel={t('UiText.Cancel')}
        onCancel={() => setAsking(false)}
        destroys
      >
        <p className="t-dialog-text">{t('WindowText.ClearHistoryBody')}</p>
      </Dialog>
    </Card>
  );
}
