import { type CSSProperties, useEffect, useState } from 'react';
import type { Bridge, ProcessView, ProgramFace, ProgramSort, ProgramView, SystemMonitor, ThermiPart } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { Button, Card, Dialog, Icon, Tabs } from '../kit';
import { useNews } from '../status/useNews';
import { useText, type TextKey } from '../texts/Texts';
import { PageLoading } from '../app/PageLoading';
import './processes.css';

// Each program's face, asked once while the page shows: a program's file keeps its icon and title.
const faces = new Map<string, ProgramFace>();

// The list is read each second, as Task Manager's is, whether or not the sensors' readings come.
const second = 1000;

/**
 * The view by `sort`, read at once and each second while the page shows, none while the window is hidden: undefined until
 * C# answers, then its last answer until the next, so a sort draws no gap.
 */
function useProcesses(sort: ProgramSort): { view: ProcessView | null | undefined; failed: boolean } {
  const [view, setView] = useState<ProcessView | null | undefined>(undefined);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    const from: Bridge | null = bridge();
    if (from === null) return undefined;
    let live = true;
    const read = (): void => {
      if (document.hidden) return;
      void from
        .processes(sort)
        .then((next) => {
          if (!live || document.hidden) return;
          setView(next);
          setFailed(false);
        })
        .catch(() => live && setFailed(true));
    };
    // A hidden window lets go of what it read, as the page does as it closes, and reads again as it shows.
    const shown = (): void => {
      if (document.hidden) {
        faces.clear();
        setView(undefined);
        setFailed(false);
        void from.processes(null);
      } else read();
    };
    read();
    const each = setInterval(read, second);
    document.addEventListener('visibilitychange', shown);
    return () => {
      live = false;
      clearInterval(each);
      document.removeEventListener('visibilitychange', shown);
    };
  }, [sort]);
  return { view, failed };
}

const partKeys: Record<ThermiPart, TextKey> = {
  overlay: 'ThermiPart.Overlay',
  window: 'ThermiPart.Window',
  sensors: 'ThermiPart.Sensors',
  elevated: 'ThermiPart.Elevated',
  cli: 'ThermiPart.Cli',
};

const keptKeys: Record<NonNullable<ProgramView['kept']>, TextKey> = {
  'os-needs': 'KeptFromEnd.OsNeeds',
  thermi: 'KeptFromEnd.Thermi',
  'not-yours': 'KeptFromEnd.NotYours',
  'serves-an-app': 'KeptFromEnd.ServesAnApp',
  raised: 'KeptFromEnd.Raised',
};

// A program's own hue, the same each second and each time, so the eye finds it again as the rows move.
const hueOf = (name: string): number => [...name].reduce((hash, char) => (hash * 31 + (char.codePointAt(0) ?? 0)) % 360, 7);

// Past half the whole PC's CPU a program's bar warns, and past four fifths it is critical.
const levelOf = (cpu: number): string => (cpu >= 80 ? 'critical' : cpu >= 50 ? 'warning' : 'calm');

function Share({ share, text, level }: { share: number; text: string; level: string }) {
  return (
    <span className="t-proc-share">
      <span className={`t-proc-bar t-proc-${level}`} aria-hidden="true">
        <span style={{ width: `${Math.max(2, Math.min(100, share))}%` }} />
      </span>
      <span className="t-proc-share-text">{text}</span>
    </span>
  );
}

/** A program's face, once C# read it from the program's file, which takes a moment the first time. */
function useFace(name: string): ProgramFace | null {
  const [face, setFace] = useState<ProgramFace | null>(() => faces.get(name) ?? null);
  // A row keeps its program's name, so a face is asked once for each row.
  useEffect(() => {
    if (faces.has(name)) return;
    let live = true;
    void bridge()
      ?.programFace(name)
      .then((read) => {
        if (read !== null && !document.hidden) faces.set(name, read);
        if (live) setFace(read);
      })
      .catch(() => undefined);
    return () => {
      live = false;
    };
  }, [name]);
  return face;
}

/** A program's icon, or its initial on its own hue where it has none, and its title with its name beside, or its name. */
function ProgramName({ name }: { name: string }) {
  const face = useFace(name);
  return (
    <span className="t-proc-name-in">
      {face?.icon ? (
        <span className="t-proc-icon" aria-hidden="true" style={{ backgroundImage: `url(${face.icon})` }} />
      ) : (
        <span className="t-proc-mark" aria-hidden="true" style={{ '--t-proc-hue': hueOf(name) } as CSSProperties}>
          {[...name][0]?.toUpperCase()}
        </span>
      )}
      <span className="t-proc-name-text">
        {face?.title ?? name}
        {face?.title && <span className="t-proc-codename">{name}</span>}
      </span>
    </span>
  );
}

function ProgramRow(props: { program: ProgramView; onEnd: (program: ProgramView) => void; open?: boolean; onOpen?: () => void; inner?: boolean }) {
  const t = useText();
  const { program, onEnd, open, onOpen, inner } = props;
  const all = program.instances !== undefined;
  return (
    <tr className={inner ? 't-proc-inner' : undefined}>
      <th scope="row" className="t-proc-name" title={program.name}>
        <span className="t-proc-name-in">
          {onOpen ? (
            <button
              type="button"
              className="t-proc-open"
              aria-expanded={open}
              aria-label={t('ProcessText.ProcessesExpand', program.name)}
              onClick={onOpen}
            >
              <Icon name={open ? 'chevronDown' : 'chevronRight'} />
            </button>
          ) : (
            <span className="t-proc-open-room" />
          )}
          {program.part === undefined ? <ProgramName name={program.name} /> : <span className="t-proc-name-text">{t(partKeys[program.part])}</span>}
        </span>
      </th>
      <td className="t-proc-num">
        <Share share={program.cpu} text={program.cpuText} level={levelOf(program.cpu)} />
      </td>
      <td className="t-proc-num">
        <Share share={program.memory} text={program.memoryText} level="memory" />
      </td>
      <td className="t-proc-num t-proc-count">{program.processes}</td>
      <td className="t-proc-end">
        {program.part !== undefined ? (
          program.part === 'window' && <span className="t-proc-kept">{t('ProcessText.ThermiWindowCloses')}</span>
        ) : program.kept === undefined ? (
          <Button
            className="t-small-button"
            label={t(all ? 'ProcessText.EndAllLabel' : 'ProcessText.EndProgramLabel', program.name)}
            onClick={() => onEnd(program)}
          >
            {t(all ? 'ProcessText.EndAll' : 'ProcessText.EndProgram')}
          </Button>
        ) : (
          <span className="t-proc-kept">{t(keptKeys[program.kept])}</span>
        )}
      </td>
    </tr>
  );
}

/**
 * A program's row, and for a shell's many processes joined in it, each of them below while the person opens it; thermi's
 * opens at first to its parts, as its total alone reads as one program's.
 */
function ProgramRows({ program, onEnd }: { program: ProgramView; onEnd: (program: ProgramView) => void }) {
  const [open, setOpen] = useState(program.instances?.[0]?.part !== undefined);
  if (program.instances === undefined) return <ProgramRow program={program} onEnd={onEnd} />;
  return (
    <>
      <ProgramRow program={program} onEnd={onEnd} open={open} onOpen={() => setOpen(!open)} />
      {open && program.instances.map((each) => <ProgramRow key={each.part ?? each.name} program={each} onEnd={onEnd} inner />)}
    </>
  );
}

function ProgramTable(props: {
  label: string;
  programs: readonly ProgramView[];
  sort: ProgramSort;
  onSort: (sort: ProgramSort) => void;
  onEnd: (program: ProgramView) => void;
}) {
  const t = useText();
  const { label, programs, sort, onSort, onEnd } = props;
  // By name A to Z, by a measure the busiest first.
  const header = (by: ProgramSort, key: TextKey) => (
    <th
      scope="col"
      className={by === 'name' ? undefined : 't-proc-num'}
      aria-sort={sort !== by ? 'none' : by === 'name' ? 'ascending' : 'descending'}
    >
      <button type="button" className="t-proc-sort" aria-pressed={sort === by} onClick={() => onSort(by)}>
        {t(key)}
        <Icon name={by === 'name' ? 'arrowUp' : 'arrowDown'} className="t-proc-arrow" />
      </button>
    </th>
  );
  return (
    <Card>
      <div className="t-proc-fit">
        <table className="t-proc" aria-label={label}>
          <colgroup>
            <col />
            <col className="t-proc-col-share" />
            <col className="t-proc-col-share" />
            <col className="t-proc-col-count" />
            <col className="t-proc-col-end" />
          </colgroup>
          <thead>
            <tr>
              {header('name', 'ProcessText.ProcessName')}
              {header('cpu', 'ProcessText.ProcessCpu')}
              {header('memory', 'ProcessText.ProcessMemory')}
              <th scope="col" className="t-proc-num">
                {t('ProcessText.ProcessCount')}
              </th>
              <th scope="col" className="t-proc-end">
                <span className="t-proc-hidden">{t('ProcessText.EndProgram')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {programs.map((program) => (
              <ProgramRows key={program.name} program={program} onEnd={onEnd} />
            ))}
          </tbody>
        </table>
      </div>
    </Card>
  );
}

/**
 * The person's programs, and on a tab beside them those kept from an end, with why; one list without tabs where the other is
 * empty, as every program is kept while thermi runs raised.
 */
function ProgramTabs(props: { view: ProcessView; sort: ProgramSort; onSort: (sort: ProgramSort) => void; onEnd: (program: ProgramView) => void }) {
  const t = useText();
  const { view, sort, onSort, onEnd } = props;
  const [tab, setTab] = useState<'yours' | 'kept'>('yours');
  const both = view.programs.length > 0 && view.kept.length > 0;
  const kept = view.programs.length === 0 || (both && tab === 'kept');
  // Raised, every program is kept for that alone, which the raised line says, not the kept ones' why.
  const apart = kept && !view.raised;
  return (
    <>
      {both && (
        <div className="t-proc-tabs">
          <Tabs
            label={t('ProcessText.ProcessesPage')}
            choices={[
              { value: 'yours', text: t('ProcessText.ProcessesYours') },
              { value: 'kept', text: t('ProcessText.ProcessesKept') },
            ]}
            value={tab}
            onChange={(next) => setTab(next === 'kept' ? 'kept' : 'yours')}
          />
        </div>
      )}
      {apart && <p className="t-subtitle">{t('ProcessText.ProcessesKeptHint')}</p>}
      <ProgramTable
        label={t(apart ? 'ProcessText.ProcessesKept' : 'ProcessText.ProcessesPage')}
        programs={kept ? view.kept : view.programs}
        sort={sort}
        onSort={onSort}
        onEnd={onEnd}
      />
      {!kept && view.ownOnly && <p className="t-subtitle">{t('ProcessText.ProcessesOwnOnly')}</p>}
      {view.raised && <p className="t-subtitle">{t('ProcessText.ProcessesRaised')}</p>}
    </>
  );
}

// Each OS's own monitor, as its OS names it.
const monitorTexts: Record<SystemMonitor, TextKey> = {
  'task-manager': 'SystemMonitor.TaskManager',
  'activity-monitor': 'SystemMonitor.ActivityMonitor',
  'system-monitor': 'SystemMonitor.SystemMonitor',
};

/** The OS's own monitor, which the page offers beside its own list: none until C# answers, or where it finds none. */
function useSystemMonitor(): SystemMonitor | null {
  const [monitor, setMonitor] = useState<SystemMonitor | null>(null);
  useEffect(() => {
    let live = true;
    void bridge()
      ?.systemMonitor()
      .then((found) => live && setMonitor(found));
    return () => {
      live = false;
    };
  }, []);
  return monitor;
}

/**
 * Every program, read again each second while the page shows, by CPU, by memory or by name: the person's, each with its
 * End, which a dialog asks first, and on a tab of their own those kept from an end. Leaving the page lets go of what C# kept
 * to measure the next second from.
 */
export function ProcessesPage({ sort: asked }: { sort: ProgramSort }) {
  const t = useText();
  const news = useNews();
  // The measure the page opened on, until the person sorts by a column.
  const [picked, setSort] = useState<ProgramSort | null>(null);
  const sort = picked ?? asked;
  const [ending, setEnding] = useState<ProgramView | null>(null);
  const { view, failed } = useProcesses(sort);
  const monitor = useSystemMonitor();
  useEffect(
    () => () => {
      faces.clear();
      void bridge()?.processes(null);
    },
    [],
  );

  const end = (program: ProgramView): void => {
    setEnding(null);
    void bridge()
      ?.endProgram(program.name, program.shown ?? null)
      .then((left) =>
        news.show({
          message:
            left === null
              ? t('ProcessText.EndGone', program.name)
              : left > 0
                ? t('ProcessText.EndNotAll', left, program.name)
                : t('ProcessText.Ended', program.name),
        }),
      );
  };

  return (
    <div className="t-page">
      <div className="t-page-head">
        <div className="t-head-text">
          <h2 className="t-heading" tabIndex={-1}>
            {t('ProcessText.ProcessesPage')}
          </h2>
          <p className="t-subtitle">{t('ProcessText.ProcessesHint')}</p>
        </div>
        {monitor !== null && <Button id="t-system-monitor" onClick={() => void bridge()?.openSystemMonitor()}>{t(monitorTexts[monitor])}</Button>}
      </div>
      {view === undefined ? (
        <PageLoading failed={failed} />
      ) : view === null ? (
        <p className="t-subtitle">{t('ProcessText.ProcessesNone')}</p>
      ) : (
        <ProgramTabs view={view} sort={sort} onSort={setSort} onEnd={setEnding} />
      )}
      <Dialog
        open={ending !== null}
        title={t(ending?.instances ? 'ProcessText.EndAllTitle' : 'ProcessText.EndProgramTitle', ending?.name ?? '')}
        main={t(ending?.instances ? 'ProcessText.EndAll' : 'ProcessText.EndProgram')}
        onMain={() => ending !== null && end(ending)}
        cancel={t('UiText.Cancel')}
        onCancel={() => setEnding(null)}
        destroys
      >
        {ending?.instances ? t('ProcessText.EndAllText', ending.processes) : t('ProcessText.EndProgramText', ending?.name ?? '')}
      </Dialog>
    </div>
  );
}
