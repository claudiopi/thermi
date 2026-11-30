import { useEffect, useRef } from 'react';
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
 * that one step alone, with GNOME's own sign-out, as settings, readings or a welcome would look as if thermi worked before
 * the overlay can show. The welcome waits for the start after that sign-in. The sign-out holds the focus, so Enter takes
 * that step; Later only closes the window, and the next start asks again.
 */
export function SignInFirst({ mark, caption }: { mark: MarkState; caption: WindowCaption | null }) {
  const t = useText();
  const row = useCaptionRow(caption);
  const signOut = useRef<HTMLButtonElement>(null);
  useEffect(() => signOut.current?.focus(), []);
  return (
    <div className="t-window t-wide t-broken-window">
      <header className="t-title" {...row}>
        <AppName mark={mark} />
        <span className="t-grow" />
        {caption !== null && <CaptionButtons caption={caption} />}
      </header>
      <main className="t-broken t-sign-in-first">
        <Creature state={mark} className="t-sign-in-first-mark" />
        <h1 id="t-sign-in-first-title">{t('WindowText.ExtensionNextSignIn')}</h1>
        <p id="t-sign-in-first-why">{t('WindowText.ExtensionNextSignInWhy')}</p>
        <div className="t-sign-in-first-actions">
          {/* Focused at once, it reads the step and why first, which the reader would otherwise skip. */}
          <Button
            ref={signOut}
            kind="accent"
            className="t-sign-in-first-primary"
            describedBy="t-sign-in-first-title t-sign-in-first-why"
            onClick={() => void bridge()?.installExtension()}
          >
            {t('WindowText.SignOut')}
          </Button>
          <Button kind="subtle" onClick={() => void bridge()?.caption('close')}>
            {t('WindowText.SignOutLater')}
          </Button>
        </div>
      </main>
    </div>
  );
}
