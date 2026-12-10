import { useEffect, useState } from 'react';
import { InfoBar, Progress } from '../kit';
import { useText } from '../texts/Texts';

// Past this with no answer, a wait a person notices: the spinner alone would look stuck.
const stillAfter = 3000;

/**
 * What a page that waits on C# shows until its first answer: a spinner from the first frame, so the page never looks
 * frozen, that it is still working once a wait is long, and in its place, where the answer never came, why.
 */
export function PageLoading({ failed = false }: { failed?: boolean }) {
  const t = useText();
  const [still, setStill] = useState(false);
  useEffect(() => {
    const at = setTimeout(() => setStill(true), stillAfter);
    return () => clearTimeout(at);
  }, []);
  if (failed) return <InfoBar intent="error" message={t('UiText.NotLoaded')} />;
  return (
    <div>
      <Progress label={t('UiText.Loading')} />
      {still && (
        <p role="status" className="t-subtitle">
          {t('UiText.StillLoading')}
        </p>
      )}
    </div>
  );
}
