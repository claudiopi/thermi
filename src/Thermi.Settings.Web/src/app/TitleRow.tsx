import { useRef, type Ref } from 'react';
import type { MarkState, UndoSteps, WindowCaption } from '../bridge/bridge.g';
import { Button, Icon, Menu, steady, Tooltip } from '../kit';
import { useText } from '../texts/Texts';
import { AppName } from './AppName';
import { CaptionButtons, useCaptionRow } from './Caption';
import { overlaysPage, settingsKey, type PageTab } from './pages';
import { PageTabs } from './PageTabs';
import { useRowFits } from './rowFits';

export interface TitleRowProps {
  /** thermi's mark as the tray shows it now. */
  mark: MarkState;
  /** The caption buttons the page draws where the OS draws none, or null where it draws its own. */
  caption: WindowCaption | null;
  /** Whether the list folds into its button, under `WindowRoom.FoldsUnder`. */
  narrow: boolean;
  /** The page that shows, whose tab, or the gear for Settings, is marked. */
  page: string;
  /** The tabs that show now. */
  tabs: readonly PageTab[];
  /** The tab that wears its "New" badge until it is first opened, or null. */
  fresh: string | null;
  onPage: (key: string, into?: boolean) => void;
  listOpen: boolean;
  onShowList: () => void;
  /** The steps Undo and Redo would take, which their tooltips name; a button without one is unavailable. */
  steps: UndoSteps;
  onUndo: () => void;
  onRedo: () => void;
  /** Whether About would offer Restart to update, which the row then offers too, as Chrome's toolbar does. */
  restart: boolean;
  onRestart: () => void;
  /** "New overlay" is off once there are four. */
  canAddOverlay: boolean;
  onNewOverlay: () => void;
  onShortcuts: () => void;
  onExit: () => void;
  navRef: Ref<HTMLButtonElement>;
}

/**
 * The title row's content. Windows draws the caption buttons at its end and takes the rest of the row as caption, so it
 * drags and snaps the window; where the OS draws none, the page draws them and the row asks the window to move, as it
 * does on a Mac, whose title bar draws its buttons over the row's start.
 */
function TitleRowDrawn(props: TitleRowProps) {
  const { mark, caption, narrow, tabs, fresh, page, onPage, listOpen, onShowList, steps, onUndo, onRedo, restart, onRestart } = props;
  const { canAddOverlay, onNewOverlay, onShortcuts, onExit, navRef } = props;
  const settings = page === settingsKey;
  const t = useText();
  const row = useCaptionRow(caption);
  const header = useRef<HTMLElement>(null);
  const fits = useRowFits(header, [t, page, restart, narrow, tabs.length, fresh]);
  const kind = `t-title${caption !== null && !caption.buttons ? ' t-lights' : ''}${fits ? '' : ' t-compact'}`;
  return (
    <header ref={header} className={kind} {...row}>
      {narrow && (
        <span className={page === overlaysPage ? 't-tool' : 't-tool t-away'}>
          <Tooltip text={t('UiText.ShowList')} names>
            <Button ref={navRef} kind="subtle" icon={<Icon name="list" />} keys="Control+F" aria-expanded={listOpen} onClick={onShowList} />
          </Tooltip>
        </span>
      )}
      <AppName mark={mark} />
      <PageTabs tabs={tabs} page={page} onPick={onPage} named={fits} fresh={fresh} />
      <span className="t-grow" />
      <span className="t-tool">
        <Tooltip text={steps.undo === null ? t('UiText.Undo') : t('WindowText.UndoStep', steps.undo)}>
          <Button kind="subtle" label={t('UiText.Undo')} icon={<Icon name="undo" />} keys="Control+Z" disabled={steps.undo === null} onClick={onUndo} />
        </Tooltip>
      </span>
      <span className="t-tool">
        <Tooltip text={steps.redo === null ? t('UiText.Redo') : t('WindowText.RedoStep', steps.redo)}>
          <Button kind="subtle" label={t('UiText.Redo')} icon={<Icon name="redo" />} keys="Control+Y" disabled={steps.redo === null} onClick={onRedo} />
        </Tooltip>
      </span>
      {restart && (
        <Button kind="accent" className="t-restart" onClick={onRestart}>
          {t('WindowText.RestartToUpdate')}
        </Button>
      )}
      <span className={settings ? 't-tool t-gear t-on' : 't-tool t-gear'}>
        <Tooltip text={t('UiText.SettingsPage')} names>
          <Button
            kind="subtle"
            icon={<Icon name="settings" />}
            keys="Control+Comma"
            aria-current={settings ? 'page' : undefined}
            onClick={() => onPage(settingsKey)}
          />
        </Tooltip>
      </span>
      <span className="t-tool">
        <Menu
          trigger={<Button kind="subtle" label={t('UiText.MoreActions')} icon={<Icon name="more" />} />}
          entries={[
            { kind: 'action', id: 'new', text: t('UiText.NewOverlay'), disabled: !canAddOverlay, onRun: onNewOverlay },
            { kind: 'action', id: 'keys', text: t('UiText.KeyboardShortcuts'), keys: 'F1', onRun: onShortcuts },
            { kind: 'divider', id: 'end' },
            { kind: 'action', id: 'exit', text: t('MenuEntry.Exit'), onRun: onExit },
          ]}
        />
      </span>
      {caption?.buttons === true && <CaptionButtons caption={caption} />}
    </header>
  );
}

export const TitleRow = steady(TitleRowDrawn);
