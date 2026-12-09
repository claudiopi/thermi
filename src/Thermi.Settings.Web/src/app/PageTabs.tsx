import type { KeyboardEvent } from 'react';
import { Icon, Tooltip } from '../kit';
import { useText } from '../texts/Texts';
import type { PageTab } from './pages';

export interface PageTabsProps {
  /** The tabs that show now. */
  tabs: readonly PageTab[];
  /** The page that shows; Settings has no tab. */
  page: string;
  /** Opens a page, and with `into` puts the focus in it once it shows. */
  onPick: (key: string, into?: boolean) => void;
  /** Whether the row has room for the tabs' names; without, each shows its icon, its name in a tooltip. */
  named: boolean;
  /** The tab that wears its "New" badge, until it is first opened; none for null. */
  fresh?: string | null;
}

/** The window's pages as tabs in the title row, one Tab stop. While Settings shows, none is selected and the first holds the stop. */
export function PageTabs({ tabs: pageTabs, page, onPick, named, fresh = null }: PageTabsProps) {
  const t = useText();
  const stop = pageTabs.some((tab) => tab.key === page) ? page : pageTabs[0]?.key;
  const keyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number): void => {
    const last = pageTabs.length - 1;
    const to: Record<string, number> = {
      ArrowLeft: index === 0 ? last : index - 1,
      ArrowRight: index === last ? 0 : index + 1,
      Home: 0,
      End: last,
    };
    const next = pageTabs[to[event.key] ?? -1];
    if (event.key === 'Enter') {
      event.preventDefault();
      onPick(pageTabs[index]?.key ?? page, true);
    } else if (next !== undefined) {
      event.preventDefault();
      onPick(next.key);
      event.currentTarget.parentElement?.querySelector<HTMLElement>(`[data-page="${CSS.escape(next.key)}"]`)?.focus();
    }
  };
  return (
    <div className="t-tabs" role="tablist" aria-label={t('UiText.Pages')}>
      {pageTabs.map((tab, index) => {
        const name = t(tab.name);
        const button = (
          <button
            key={tab.key}
            type="button"
            role="tab"
            className="t-tab"
            data-page={tab.key}
            aria-selected={tab.key === page}
            tabIndex={tab.key === stop ? 0 : -1}
            onClick={(event) => {
              // A Mac's WebKit leaves a clicked button without the focus, which the list hidden by the click had.
              event.currentTarget.focus();
              onPick(tab.key);
            }}
            onKeyDown={(event) => keyDown(event, index)}
          >
            <Icon name={tab.icon} className="t-tab-icon" />
            <span className="t-tab-name" data-name={name}>
              {name}
            </span>
            {tab.key === fresh && <span className="t-tab-new">{t('FanText.New')}</span>}
          </button>
        );
        return named ? (
          button
        ) : (
          <Tooltip key={tab.key} text={name}>
            {button}
          </Tooltip>
        );
      })}
    </div>
  );
}
