import type { MarkState, WindowCaption } from '../bridge/bridge.g';
import { bridge } from '../bridge/useWindow';
import { AppName } from '../app/AppName';
import { CaptionButtons, useCaptionRow } from '../app/Caption';
import { Creature } from '../app/Creature';
import { Button } from '../kit';
import { useText } from '../texts/Texts';
import './status.css';

/**
 * The window while GNOME's Shell has yet to read the extension a package put in place, which only the next sign-in reads:
 * that alone, with GNOME's own sign-out, as settings, readings or a welcome would look as if thermi worked before the
 * overlay can show. The welcome waits for the start after that sign-in.
 */
export function SignInFirst({ mark, caption }: { mark: MarkState; caption: WindowCaption | null }) {
  const t = useText();
  const row = useCaptionRow(caption);
  return (
    <div className="t-window t-wide t-broken-window">
      <header className="t-title" {...row}>
        <AppName mark={mark} />
        <span className="t-grow" />
        {caption !== null && <CaptionButtons caption={caption} />}
      </header>
      <main className="t-broken">
        <Creature state={mark} className="t-broken-mark" />
        <h2 tabIndex={-1}>{t('WindowText.ExtensionNextSignIn')}</h2>
        <div className="t-broken-actions">
          <Button kind="accent" onClick={() => void bridge()?.installExtension()}>
            {t('WindowText.SignOut')}
          </Button>
        </div>
      </main>
    </div>
  );
}
