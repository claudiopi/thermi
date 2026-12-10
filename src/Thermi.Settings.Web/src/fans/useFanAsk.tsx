import { type ReactNode, useState } from 'react';
import type { FanChoice, FanRow } from '../bridge/bridge.g';
import { Dialog } from '../kit';
import { useText } from '../texts/Texts';

/** Whether the fan waits for the person's yes before thermi first holds it, as a card ADLX tunes does. */
export const asks = (row: FanRow): boolean => row.ask !== undefined && row.ask !== null;

/** Whether a choice, or with null "Same as all", holds the fan rather than give it to its own mode. */
export const holds = (choice: FanChoice | null, all: string): boolean => (choice === null ? all !== 'auto' : choice.mode !== 'auto');

interface Asked {
  cards: readonly FanRow[];
  go: () => void;
  keep: () => void;
}

/**
 * The ask before thermi's first curve on cards ADLX tunes, as C# holds none without the person's yes: the yes agrees for each
 * card, then the choice goes; Keep leaves the cards to AMD Software, as `keep` says. A reset to factory asks as a loss does.
 */
export function useFanAsk(agree: (card: FanRow) => void): [(cards: readonly FanRow[], go: () => void, keep: () => void) => void, ReactNode] {
  const t = useText();
  const [asked, setAsked] = useState<Asked | null>(null);
  const ask = (cards: readonly FanRow[], go: () => void, keep: () => void): void => {
    if (cards.length === 0) go();
    else setAsked({ cards, go, keep });
  };
  const cards = asked?.cards ?? [];
  const factory = cards.some((card) => card.ask === 'factory');
  const dialog = (
    <Dialog
      open={asked !== null}
      title={t('FanText.AskTitle', cards.map((card) => card.name).join(', '))}
      main={t('FanText.AskYes')}
      destroys={factory}
      onMain={() => {
        for (const card of cards) agree(card);
        asked?.go();
        setAsked(null);
      }}
      cancel={t('FanText.Keep')}
      onCancel={() => {
        asked?.keep();
        setAsked(null);
      }}
    >
      {t(factory ? 'FanText.AskFactory' : 'FanText.AskCustom')}
    </Dialog>
  );
  return [ask, dialog];
}
