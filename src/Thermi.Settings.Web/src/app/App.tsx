import { useEffect, useRef, useState, useSyncExternalStore, type DragEvent } from 'react';
import type { DesktopPick, Edit, ProgramSort, SelectHow } from '../bridge/bridge.g';
import { foldsUnder } from '../bridge/room.g';
import { bridge, inOrder, useEdit, useWindowData, type WindowData } from '../bridge/useWindow';
import { Catalog, type CatalogAsk } from '../catalog/Catalog';
import { useAccent, useContrast } from '../kit';
import { ItemList } from '../list/ItemList';
import { itemKey, overlayKey, overlayName, processesKey, settingsKey } from '../list/rows';
import { overlayOutcome } from '../overlay/overlayEdits';
import { Bars } from '../status/Bars';
import { BrokenPage } from '../status/BrokenPage';
import { SignInFirst } from '../status/SignInFirst';
import { NewsProvider, useWindowNews } from '../status/useNews';
import { TextsProvider, useText, type TextKey } from '../texts/Texts';
import { ErrorBoundary } from './ErrorBoundary';
import { FirstRun } from './FirstRun';
import { ShortcutSheet } from './Dialogs';
import { Pane } from './Pane';
import { focusPane, sizeRow, sizeSlider } from './paneFocus';
import { AppName } from './AppName';
import { TitleRow } from './TitleRow';
import { useDesktop } from './useDesktop';
import { useInputKind } from './useInputKind';
import { OnMac } from './onMac';
import { useShortcuts } from './useShortcuts';
import { OverlayPresets, useWelcomeDue } from './PresetDialog';
import './app.css';

// max-width holds its own width, so the query ends just under it: at the width the list stays, a fraction below it folds.
const narrowQuery = matchMedia(`(max-width: ${foldsUnder - 0.02}px)`);
const subscribeNarrow = (changed: () => void): (() => void) => {
  narrowQuery.addEventListener('change', changed);
  return () => narrowQuery.removeEventListener('change', changed);
};

const rowOf = (key: string): HTMLElement | null => document.querySelector<HTMLElement>(`[data-row="${CSS.escape(key)}"]`);

/** The selected row: what was chosen while it still exists, else the first item, else the first overlay. */
function useSelection(data: WindowData | null): [string, (key: string) => void] {
  const [chosen, setChosen] = useState<string | null>(null);
  if (data === null) {
    return [chosen ?? '', setChosen];
  }
  const { overlays } = data.settings;
  const exists = (key: string): boolean =>
    key === settingsKey ||
    key === processesKey ||
    overlays.some(
      (overlay, index) =>
        key === overlayKey(index) || overlay.items.some((item) => key === itemKey(item.id) || key === `p:${index}:${item.id}`),
    );
  const first = overlays[0]?.items[0];
  const fallback = first === undefined ? overlayKey(0) : itemKey(first.id);
  return [chosen !== null && exists(chosen) ? chosen : fallback, setChosen];
}

/** Where the window is, which the one that comes back after Restart to update opens on: About for the settings' page. */
function placeOf(data: WindowData, key: string, sort: ProgramSort): DesktopPick {
  if (key === settingsKey || key === processesKey) {
    return { overlay: 0, item: null, how: key === settingsKey ? 'about' : sort === 'memory' ? 'processes-by-memory' : 'processes-by-cpu' };
  }
  const item = key.startsWith(itemKey('')) ? key.slice(itemKey('').length) : null;
  return { overlay: overlayOfRow(data, key), item, how: 'double-click' };
}

/** The overlay of the selected row, which the catalog adds to unless its picker says otherwise. */
function overlayOfRow(data: WindowData, key: string): number {
  const own = /^[op]:(\d+)/.exec(key);
  if (own !== null) {
    return Number(own[1]);
  }
  return Math.max(0, data.settings.overlays.findIndex((overlay) => overlay.items.some((item) => key === itemKey(item.id))));
}

function Window({ data }: { data: WindowData }) {
  const t = useText();
  const edit = useEdit();
  const narrow = useSyncExternalStore(subscribeNarrow, () => narrowQuery.matches);
  const [selected, choose] = useSelection(data);
  // The window opened on About, which the settings' page opens with until another row is chosen.
  const [aboutFirst, setAboutFirst] = useState(false);
  const select = (key: string): void => {
    if (key !== settingsKey) {
      setAboutFirst(false);
    }
    choose(key);
  };
  const [folded, setFolded] = useState<ReadonlySet<string>>(new Set());
  const [listOpen, setListOpen] = useState(false);
  const [catalog, setCatalog] = useState<CatalogAsk | null>(null);
  const [sheet, setSheet] = useState(false);
  const [announced, announce] = useState('');
  const [labelAsked, askLabel] = useState(0);
  const [pointedRow, pointRow] = useState<string | null>(null);
  const [processes, askProcesses] = useState<{ sort: ProgramSort; asked: number }>({ sort: 'cpu', asked: 0 });
  const [aboutAsked, askAbout] = useState(0);
  const nav = useRef<HTMLButtonElement>(null);
  const folds = narrow && !listOpen;
  // Where the focus goes once React has drawn what an action changed: the pane, the list's button, or a row.
  const [focusAsk, askFocus] = useState<{ to: string; count: number } | null>(null);
  // The overlay "Start from a preset…" was chosen for, over the whole window as the welcome, and the row it goes back to.
  const [presetsOf, setPresetsOf] = useState<{ overlay: number; row: string } | null>(null);
  const focusTo = (to: string): void => askFocus((before) => ({ to, count: (before?.count ?? 0) + 1 }));
  const focusDone = useRef(0);
  // A row an edit makes shows only once the data comes back, so the ask waits for it across refreshes.
  useEffect(() => {
    if (focusAsk === null || focusDone.current === focusAsk.count) {
      return;
    }
    const target = focusAsk.to === 'pane' ? null : focusAsk.to === 'nav' ? nav.current : focusAsk.to === sizeRow ? sizeSlider() : rowOf(focusAsk.to);
    if (focusAsk.to === 'pane') {
      focusPane();
    } else if (target === null) {
      return;
    } else {
      // Scrolled only as far as it takes, so a narrow list opening on its first rows keeps their overlay's heading in view.
      target.focus({ preventScroll: true });
      target.scrollIntoView({ block: 'nearest' });
    }
    focusDone.current = focusAsk.count;
  }, [focusAsk, data.version]);

  // Widened while the list's button had the focus: the button goes, so the focus goes to the list's row.
  useEffect(() => {
    if (!narrow && document.activeElement === document.body) {
      rowOf(selected)?.focus();
    }
  }, [narrow, selected]);

  const closeList = (): void => {
    setListOpen(false);
  };
  const openList = (): void => {
    setListOpen(true);
    focusTo(selected);
  };
  const onSelect = (key: string, how: 'keys' | 'pointer'): void => {
    select(key);
    if (how === 'pointer' && narrow) {
      closeList();
      focusTo('nav');
    }
  };
  const onEnter = (key: string): void => {
    select(key);
    closeList();
    focusTo('pane');
  };
  // An overlay made, merged or deleted takes the selection, on its row, or on the page in a narrow window, and says so
  // in the toast, with Undo, as an item removed does.
  const runOverlayEdit = (one: Edit): void => {
    const outcome = overlayOutcome(one, data.settings.overlays, t);
    void edit(one).then((refusal) => {
      if (refusal !== null) {
        announce(t(refusal as TextKey));
      } else if (outcome.select === null) {
        announce(outcome.say);
      } else {
        news.api.show({ message: outcome.say, undo: true });
        select(overlayKey(outcome.select));
        focusTo(narrow ? 'pane' : overlayKey(outcome.select));
      }
    });
  };
  const toSettings = (): void => {
    select(settingsKey);
    focusTo(narrow ? 'pane' : settingsKey);
  };
  const openCatalog = (): void => setCatalog({ overlay: overlayOfRow(data, selected) });
  // The new item is the overlay's one the settings did not hold before; it is selected, shown and, once the catalog
  // closes, focused in the list.
  const addToOverlay = async (sensor: string, overlay: number, keep: boolean): Promise<void> => {
    const before = new Set(data.settings.overlays[overlay]?.items.map((item) => item.id));
    const after = await edit({ kind: 'addItem', overlay, sensor }).then(async (refused) => (refused === null ? bridge()?.settings() : undefined));
    const target = after?.overlays[overlay];
    const added = target?.items.find((item) => !before.has(item.id));
    if (target === undefined || added === undefined) {
      return;
    }
    const key = itemKey(added.id);
    setFolded((folds) => new Set([...folds].filter((one) => one !== overlayKey(overlay))));
    select(key);
    announce(t('CatalogText.Added', added.name ?? added.id, overlayName(target, overlay, t)));
    if (!keep) {
      // A narrow window folds the list away, so the new item's page takes the focus instead of its row.
      setCatalog(null);
      closeList();
      focusTo(narrow ? 'pane' : key);
    }
  };
  // The toast's Undo is the window's, which needs the toast in turn.
  const undoFromToast = useRef<() => void>(() => undefined);
  const news = useWindowNews(() => undoFromToast.current());
  // An undo or redo says what it changed back and shows it: its item, or its overlay.
  const stepBack = async (how: 'undo' | 'redo', fromToast = false): Promise<void> => {
    const undone = await inOrder(async () => (await bridge()?.[how]()) ?? null);
    if (undone === null || undone === undefined) {
      return;
    }
    news.api.show({ message: undone.said });
    const key = undone.item === null ? (undone.overlay === null ? null : overlayKey(undone.overlay)) : itemKey(undone.item);
    if (key !== null) {
      select(key);
    }
    // The toast's Undo goes with the toast, so the focus goes to what came back.
    if (fromToast) {
      focusTo(key ?? selected);
    }
  };
  useEffect(() => {
    undoFromToast.current = () => void stepBack('undo', true);
  });
  // A look file dropped on the window is worn by the selected overlay, as one pasted.
  const dragOver = (event: DragEvent): void => {
    if (event.dataTransfer.types.includes('Files')) {
      event.preventDefault();
    }
  };
  const drop = (event: DragEvent): void => {
    const file = event.dataTransfer.files[0];
    if (file !== undefined) {
      event.preventDefault();
      void file.text().then((text) => news.api.importLook(overlayOfRow(data, selected), text));
    }
  };
  // A value or an overlay's edge clicked on the desktop, or what the window opened on: its row unfolds and is selected.
  // "Custom…" of an overlay's Size menu goes on to its Size slider.
  // A click on the CPU's or the memory's pill, or "Processes…", goes to the busiest by that measure.
  const pickOnDesktop = (overlay: number, item: string | null, how: SelectHow): void => {
    if (how === 'processes-by-cpu' || how === 'processes-by-memory' || how === 'about') {
      const key = how === 'about' ? settingsKey : processesKey;
      if (how === 'about') {
        askAbout((before) => before + 1);
        setAboutFirst(true);
      } else {
        askProcesses((before) => ({ sort: how === 'processes-by-cpu' ? 'cpu' : 'memory', asked: before.asked + 1 }));
      }
      select(key);
      closeList();
      focusTo(narrow ? 'pane' : key);
      return;
    }
    const size = how === 'size';
    const key = item === null ? overlayKey(overlay) : itemKey(item);
    setFolded((folds) => new Set([...folds].filter((one) => one !== overlayKey(overlay) && !one.startsWith(`p:${overlay}:`))));
    select(key);
    closeList();
    focusTo(size ? sizeRow : narrow ? 'pane' : key);
  };
  // The title bar's Restart to update, and a menu's, which the overlay hands the open window.
  const restart = (): void => void bridge()?.restartToUpdate(placeOf(data, selected, processes.sort));
  const pointedValue = useDesktop(
    {
      overlay: selected === settingsKey || selected === processesKey ? null : overlayOfRow(data, selected),
      selected: selected.startsWith(itemKey('')) ? selected.slice(itemKey('').length) : null,
      pointed: pointedRow,
    },
    (pick) => {
      if (pick.how === 'restart') {
        restart();
      } else {
        pickOnDesktop(pick.overlay, pick.item, pick.how);
      }
    },
  );
  useInputKind();
  useShortcuts({
    undo: () => void stepBack('undo'),
    redo: () => void stepBack('redo'),
    paste: () => void news.api.pasteLook(overlayOfRow(data, selected)),
    add: openCatalog,
    find: () => (narrow && !listOpen ? openList() : rowOf(selected)?.focus()),
    settings: toSettings,
    sheet: () => setSheet(true),
    escape: () => {
      if (narrow && listOpen) {
        closeList();
        focusTo('nav');
      }
    },
  }, data.status.os === 'macos');

  const width = narrow ? 'narrow' : 'wide';
  return (
    <NewsProvider value={news.api}>
    <OnMac value={data.status.os === 'macos'}>
    <div className={`t-window t-${width}${listOpen && narrow ? ' t-list-open' : ''}`} onDragOver={dragOver} onDrop={drop}>
      <TitleRow
        mark={data.view.mark}
        caption={data.status.caption}
        narrow={narrow}
        listOpen={listOpen}
        onShowList={() => (listOpen ? closeList() : openList())}
        steps={data.steps}
        onUndo={() => void stepBack('undo')}
        onRedo={() => void stepBack('redo')}
        restart={data.status.restart}
        onRestart={restart}
        canAddOverlay={data.settings.overlays.length < 4}
        onNewOverlay={() => runOverlayEdit({ kind: 'newOverlay' })}
        onShortcuts={() => setSheet(true)}
        onExit={() => void bridge()?.exitThermi()}
        navRef={nav}
      />
      <Bars data={data} onDriverInstalled={() => focusTo(selected)} />
      <nav className="t-side" hidden={folds}>
        <ItemList
          data={data}
          selected={selected}
          onSelect={onSelect}
          onEnter={onEnter}
          folded={folded}
          onFold={(key, open) => setFolded((before) => new Set([...before].filter((one) => one !== key).concat(open ? [] : [key])))}
          onEditLabel={(item) => {
            select(itemKey(item));
            closeList();
            askLabel((count) => count + 1);
          }}
          onAddItem={openCatalog}
          announce={announce}
          onRemoved={(name) => news.api.show({ message: t('WindowText.Removed', name), undo: true })}
          onOverlayEdit={runOverlayEdit}
          onPresets={(row) => setPresetsOf({ overlay: row.overlay, row: row.key })}
          pointed={pointedValue}
          onPoint={pointRow}
        />
      </nav>
      {narrow && listOpen && (
        <div
          className="t-smoke"
          aria-hidden="true"
          onPointerDown={(event) => {
            event.preventDefault();
            closeList();
            focusTo('nav');
          }}
        />
      )}
      <Pane
        data={data}
        selected={selected}
        inert={narrow && listOpen}
        labelAsked={labelAsked}
        onOverlayEdit={runOverlayEdit}
        processes={processes}
        about={{ asked: aboutAsked, first: aboutFirst }}
      />
      <div className="t-announce" aria-live="polite">
        {announced}
      </div>
      <Catalog data={data} ask={catalog} onClose={() => setCatalog(null)} onAdd={addToOverlay} announce={announce} />
      <ShortcutSheet data={data} open={sheet} onClose={() => setSheet(false)} />
      {presetsOf !== null && (
        <OverlayPresets
          overlay={presetsOf.overlay}
          onDone={() => {
            setPresetsOf(null);
            focusTo(folds ? 'nav' : presetsOf.row);
          }}
        />
      )}
      {news.toast}
    </div>
    </OnMac>
    </NewsProvider>
  );
}

/**
 * The settings window's page: the title row's content, the list and the pane, once the bridge gave its data; the welcome
 * comes over them once C# says the window opened on it, so an answer of its that is late or lost never holds the window.
 * While C# says only a sign-in shows the overlay, the page says that alone.
 */
export function App() {
  const data = useWindowData();
  const welcome = useWelcomeDue();
  useAccent(data?.status.accent ?? null);
  useContrast(data?.status.contrast ?? false);
  let shown = <main />;
  if (data?.problem != null) {
    // A file that cannot be used shows only what is wrong and its fixes: no list, no undo, no shortcuts.
    shown = (
      <div className="t-window t-wide t-broken-window">
        <header className="t-title">
          <AppName mark={data.view.mark} />
        </header>
        <BrokenPage problem={data.problem} line={data.status.problem} />
      </div>
    );
  } else if (data?.status.extension === 'next-sign-in') {
    shown = <SignInFirst mark={data.view.mark} caption={data.status.caption} />;
  } else if (data !== null) {
    shown = (
      <FirstRun welcome={welcome} os={data.status.os}>
        <Window data={data} />
      </FirstRun>
    );
  }
  return (
    <TextsProvider texts={data?.texts ?? {}}>
      <ErrorBoundary>{shown}</ErrorBoundary>
    </TextsProvider>
  );
}
