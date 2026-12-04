import { useEffect, useState } from 'react';
import type { Bridge, ProcessView, ProgramSort, ProgramView } from '../bridge/bridge.g';
import { bridge, useBridgeRead } from '../bridge/useWindow';
import { Button, Card, Dialog, Segmented } from '../kit';
import { enumChoices } from '../overlay/lookModel';
import { useNews } from '../status/useNews';
import { useText, type TextKey } from '../texts/Texts';
import './processes.css';

const readProcesses = (from: Bridge, sort: ProgramSort): Promise<ProcessView | null> => from.processes(sort);

const keptKeys: Record<NonNullable<ProgramView['kept']>, TextKey> = {
  'os-needs': 'KeptFromEnd.OsNeeds',
  thermi: 'KeptFromEnd.Thermi',
  'not-yours': 'KeptFromEnd.NotYours',
  raised: 'KeptFromEnd.Raised',
};

/** One program: its name, its share of the CPU as a bar and in %, its memory, its processes, and its End or why not. */
function ProgramRow({ program, onEnd }: { program: ProgramView; onEnd: (program: ProgramView) => void }) {
  const t = useText();
  return (
    <tr>
      <th scope="row" className="t-proc-name" title={program.name}>
        {program.name}
      </th>
      <td className="t-proc-cpu">
        <span className="t-proc-cpu-in">
          <span className="t-proc-bar" aria-hidden="true">
            <span style={{ width: `${Math.min(100, program.cpu)}%` }} />
          </span>
          <span className="t-proc-cpu-text">{program.cpuText}</span>
        </span>
      </td>
      <td className="t-proc-num">{program.memoryText}</td>
      <td className="t-proc-num">{program.processes}</td>
      <td className="t-proc-end">
        {program.kept === undefined ? (
          <Button className="t-small-button" label={t('UiText.EndProgramLabel', program.name)} onClick={() => onEnd(program)}>
            {t('UiText.EndProgram')}
          </Button>
        ) : (
          <span className="t-proc-kept">{t(keptKeys[program.kept])}</span>
        )}
      </td>
    </tr>
  );
}

/**
 * The busiest programs, read again each second while the page shows, by CPU or by memory, each with its End, which a
 * dialog asks first. Leaving the page lets go of what C# kept to measure the next second from.
 */
export function ProcessesPage({ sort: asked }: { sort: ProgramSort }) {
  const t = useText();
  const news = useNews();
  const [sort, setSort] = useState<ProgramSort>(asked);
  const [ending, setEnding] = useState<ProgramView | null>(null);
  const view = useBridgeRead(readProcesses, sort, 0, true);
  useEffect(() => () => void bridge()?.processes(null), []);

  const end = (program: ProgramView): void => {
    setEnding(null);
    void bridge()
      ?.endProgram(program.name)
      .then((left) =>
        news.show({
          message: left === null ? t('UiText.EndGone', program.name) : left > 0 ? t('UiText.EndNotAll', left, program.name) : t('UiText.Ended', program.name),
        }),
      );
  };

  return (
    <div className="t-page">
      <div className="t-page-head">
        <div className="t-head-text">
          <h2 className="t-heading" tabIndex={-1}>
            {t('UiText.ProcessesPage')}
          </h2>
          <p className="t-subtitle">{t('UiText.ProcessesHint')}</p>
        </div>
        <Segmented
          label={t('UiText.ProcessesSort')}
          choices={enumChoices(t, 'ProgramSort', ['cpu', 'memory'])}
          value={sort}
          onChange={(value) => setSort(value as ProgramSort)}
        />
      </div>
      {view === null ? (
        <p className="t-subtitle">{t('UiText.ProcessesNone')}</p>
      ) : (
        <Card>
          <table className="t-proc" aria-label={t('UiText.ProcessesPage')}>
            <thead>
              <tr>
                <th scope="col">{t('UiText.ProcessName')}</th>
                <th scope="col" className="t-proc-cpu" aria-sort={sort === 'cpu' ? 'descending' : 'none'}>
                  {t('UiText.ProcessCpu')}
                </th>
                <th scope="col" className="t-proc-num" aria-sort={sort === 'memory' ? 'descending' : 'none'}>
                  {t('UiText.ProcessMemory')}
                </th>
                <th scope="col" className="t-proc-num">
                  {t('UiText.ProcessCount')}
                </th>
                <th scope="col" className="t-proc-end">
                  <span className="t-proc-hidden">{t('UiText.EndProgram')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {view.programs.map((program) => (
                <ProgramRow key={`${program.name}:${program.kept ?? ''}`} program={program} onEnd={setEnding} />
              ))}
            </tbody>
          </table>
        </Card>
      )}
      {view?.ownOnly === true && <p className="t-subtitle">{t('UiText.ProcessesOwnOnly')}</p>}
      {view?.raised === true && <p className="t-subtitle">{t('UiText.ProcessesRaised')}</p>}
      <Dialog
        open={ending !== null}
        title={t('UiText.EndProgramTitle', ending?.name ?? '')}
        main={t('UiText.EndProgram')}
        onMain={() => ending !== null && end(ending)}
        cancel={t('UiText.Cancel')}
        onCancel={() => setEnding(null)}
        destroys
      >
        {t('UiText.EndProgramText', ending?.name ?? '')}
      </Dialog>
    </div>
  );
}
