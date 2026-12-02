import { useEffect, useRef, useState } from 'react';
import type { Bridge, Edit, RunningApp, Settings } from '../bridge/bridge.g';
import { useBridgeRead } from '../bridge/useWindow';
import { SwitchLine } from '../app/SwitchLine';
import { Button, CardRow, Dropdown, Icon, TextField } from '../kit';
import { useText, type TextKey } from '../texts/Texts';

// Apps C# could not list are none: the box still marks one by its typed name.
const readRunning = (from: Bridge): Promise<RunningApp[]> => from.runningApps().catch((): RunningApp[] => []);

export interface FpsAppsProps {
  settings: Settings;
  edit: (edit: Edit) => Promise<string | null>;
  /** Counts each change, so the running apps are read again as the window refreshes. */
  changes: number;
}

/** Only while playing and the marked apps, which the settings hold once for every FPS item; C# says what is no program's name. */
export function FpsApps({ settings, edit, changes }: FpsAppsProps) {
  const t = useText();
  const running = useBridgeRead(readRunning, '', changes, true) ?? [];
  const [typed, setTyped] = useState('');
  const [refused, setRefused] = useState<string | null>(null);
  const box = useRef<HTMLInputElement>(null);
  const marked = settings.fpsApps ?? [];
  // A change sends the whole list, so one made before C#'s answer to the last redraws builds on what that one sent.
  const latest = useRef(marked);
  useEffect(() => {
    latest.current = marked;
  }, [marked]);
  const mark = async (change: (names: string[]) => string[]): Promise<void> => {
    const names = change(latest.current);
    latest.current = names;
    const refusal = await edit({ kind: 'thermi', field: 'fpsApps', value: names });
    setRefused(refusal === null ? null : t(refusal as TextKey));
    if (refusal === null) {
      setTyped('');
    } else {
      latest.current = marked;
    }
  };
  return (
    <>
      <SwitchLine
        label={t('UiText.FpsOnlyWhilePlaying')}
        description={t('UiText.FpsOnlyWhilePlayingHint')}
        checked={settings.fpsAnyApp !== true}
        onChange={(on) => void edit({ kind: 'thermi', field: 'fpsAnyApp', value: !on })}
      />
      <CardRow label={t('UiText.FpsApps')} description={t('UiText.FpsAppsHint')}>
        <div className="t-fps-apps">
          {marked.map((name) => (
            <Button
              key={name}
              kind="subtle"
              label={t('UiText.FpsAppRemove', name)}
              icon={<Icon name="close" />}
              onClick={() => {
                // The button goes with its mark, so the focus goes on to the box that marks another.
                box.current?.focus();
                void mark((names) => names.filter((each) => each !== name));
              }}
            >
              {name}
            </Button>
          ))}
        </div>
      </CardRow>
      <CardRow label={t('UiText.FpsAppRunning')}>
        <Dropdown
          className="t-fps-running"
          label={t('UiText.FpsAppRunning')}
          choices={running.map((app) => ({ value: app.name, text: app.knownGame ? t('UiText.FpsAppGame', app.name) : app.name }))}
          value=""
          disabled={running.length === 0}
          onChange={(name) => void mark((names) => [...names, name])}
        />
      </CardRow>
      <CardRow label={t('UiText.FpsAppName')}>
        <TextField
          ref={box}
          commitsOnBlur={false}
          className="t-fps-app-box"
          label={t('UiText.FpsAppName')}
          labelShown={false}
          value={typed}
          onChange={setTyped}
          onCommit={(value) => {
            if (value.trim() !== '') {
              void mark((names) => [...names, value]);
            }
          }}
          onCancel={() => {
            setTyped('');
            setRefused(null);
          }}
          {...(refused === null ? {} : { error: refused })}
        />
      </CardRow>
    </>
  );
}
