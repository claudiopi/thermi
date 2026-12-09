import { FluentProvider, Spinner, Text, makeStyles, tokens, webDarkTheme, webLightTheme } from '@fluentui/react-components';
import { useEffect, useState, useSyncExternalStore } from 'react';
import type { Summary } from '../worker/contract';
import { SourceCard } from './SourceCard';

const dark = window.matchMedia('(prefers-color-scheme: dark)');
const subscribe = (changed: () => void) => {
  dark.addEventListener('change', changed);
  return () => dark.removeEventListener('change', changed);
};

const useStyles = makeStyles({
  page: { minHeight: '100vh', padding: tokens.spacingHorizontalXL, boxSizing: 'border-box', backgroundColor: tokens.colorNeutralBackground2 },
  header: { display: 'flex', alignItems: 'baseline', gap: tokens.spacingHorizontalM, flexWrap: 'wrap', marginBottom: tokens.spacingVerticalL },
  grid: { display: 'grid', gap: tokens.spacingHorizontalL, gridTemplateColumns: 'repeat(auto-fill, minmax(min(100%, 380px), 1fr))', alignItems: 'start' },
});

type State = { summary: Summary } | { error: string } | null;

export function App() {
  const isDark = useSyncExternalStore(subscribe, () => dark.matches);
  const styles = useStyles();
  const [state, setState] = useState<State>(null);
  useEffect(() => {
    fetch('/api/summary')
      .then(async (answer) => {
        if (!answer.ok) {
          throw new Error(`The summary answered ${answer.status}.`);
        }
        setState({ summary: (await answer.json()) as Summary });
      })
      .catch((error: unknown) => setState({ error: error instanceof Error ? error.message : String(error) }));
  }, []);
  return (
    <FluentProvider theme={isDark ? webDarkTheme : webLightTheme}>
      <main className={styles.page}>
        <header className={styles.header}>
          <Text as="h1" size={600} weight="semibold">
            thermi
          </Text>
          {state !== null && 'summary' in state && <Text>{new Date(state.summary.now).toLocaleString()}</Text>}
        </header>
        {state === null && <Spinner />}
        {state !== null && 'error' in state && <Text role="alert">{state.error}</Text>}
        {state !== null && 'summary' in state && (
          <div className={styles.grid}>
            {state.summary.cards.map((card) => (
              <SourceCard key={card.id} card={card} />
            ))}
          </div>
        )}
      </main>
    </FluentProvider>
  );
}
