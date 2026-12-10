import { Spinner, makeStyles, tokens } from '@fluentui/react-components';
import { useEffect, useState } from 'react';
import { InfoBar } from '../kit';
import { useText } from '../texts/Texts';

// Past this with no answer, a wait a person notices: the spinner alone would look stuck.
const stillAfter = 3000;

const useStyles = makeStyles({
  waiting: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, paddingBlock: tokens.spacingVerticalM },
  still: { color: tokens.colorNeutralForeground2 },
});

/**
 * What a page that waits on C# shows until its first answer: a spinner from the first frame, so the page never looks
 * frozen, that it is still working once a wait is long, and in its place, where the answer never came, why.
 */
export function PageLoading({ failed = false }: { failed?: boolean }) {
  const t = useText();
  const styles = useStyles();
  const [still, setStill] = useState(false);
  useEffect(() => {
    const at = setTimeout(() => setStill(true), stillAfter);
    return () => clearTimeout(at);
  }, []);
  if (failed) return <InfoBar intent="error" message={t('UiText.NotLoaded')} />;
  return (
    <div className={styles.waiting}>
      <Spinner size="tiny" aria-label={t('UiText.Loading')} />
      {still && (
        <span role="status" className={styles.still}>
          {t('UiText.StillLoading')}
        </span>
      )}
    </div>
  );
}
