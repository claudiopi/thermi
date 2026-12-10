import { useLayoutEffect, useRef } from 'react';
import type { Edit, ProgramSort } from '../bridge/bridge.g';
import type { WindowData } from '../bridge/useWindow';
import { FansPage } from '../fans/FansPage';
import { ItemPage } from '../item/ItemPage';
import { fansKey, processesKey, settingsKey } from './pages';
import { OverlayPage } from '../overlay/OverlayPage';
import { ProcessesPage } from '../processes/ProcessesPage';
import { SettingsPage } from '../settings/SettingsPage';
import { useAnchorKept, useFocusKept } from './paneFocus';

export interface PaneProps {
  data: WindowData;
  selected: string;
  /** Under the narrow list while it is open, which takes all input. */
  inert: boolean;
  /** Counts the asks to edit the selected item's pill label, from the list's menu. */
  labelAsked: number;
  /** An edit of the overlays themselves, as Hide or Delete this overlay. */
  onOverlayEdit: (edit: Edit) => void;
  /** The measure a pill's click asked the busiest by, and how many times one asked, which opens the page afresh. */
  processes: { sort: ProgramSort; asked: number };
  /** The fan "Fan speed…" asked to open the row of, by its sensor's id, and how many times one asked, which opens the page afresh. */
  fans: { fan: string | null; asked: number };
  /** How many times the window was asked to open on About, which opens the settings' page afresh, and whether About is open at first. */
  about: { asked: number; first: boolean };
}

/** The pane: the page of what the list selected. */
export function Pane({ data, selected, inert, labelAsked, onOverlayEdit, processes, fans, about }: PaneProps) {
  const main = useRef<HTMLElement>(null);
  useFocusKept(main, selected);
  // Each page opens at its top, its title in view, never where the last one was scrolled to.
  useLayoutEffect(() => {
    main.current?.scrollTo({ top: 0 });
  }, [selected]);
  useAnchorKept(main, selected);
  const [kind, overlay] = selected.split(':');
  const item = kind === 'i' ? selected.slice(2) : null;
  return (
    <main ref={main} className="t-pane" inert={inert}>
      <div className="t-pane-in">
        <div>
          {selected === settingsKey && <SettingsPage key={about.asked} data={data} aboutOpen={about.first} />}
          {selected === fansKey && <FansPage key={fans.asked} version={data.version} open={fans.fan} />}
          {selected === processesKey && <ProcessesPage key={processes.asked} sort={processes.sort} />}
          {item !== null && <ItemPage key={item} data={data} id={item} labelAsked={labelAsked} />}
          {(kind === 'o' || kind === 'p') && <OverlayPage key={overlay} data={data} overlay={Number(overlay)} onOverlayEdit={onOverlayEdit} />}
        </div>
      </div>
    </main>
  );
}
