import { useState } from 'react';
import type { GameRow, GamesView } from '../bridge/bridge.g';
import { Expander } from '../app/Expander';
import type { SpanShown } from '../chart/spans';
import { Card, CardRow } from '../kit';
import { useText } from '../texts/Texts';

export interface GameListProps {
  games: GamesView;
  /** What the item's chart shows, which a game chosen zooms to its span. */
  shown: SpanShown;
  onShow: (shown: SpanShown) => void;
}

const isShown = (game: GameRow, { span, zoom }: SpanShown): boolean => span === game.span && zoom?.from === game.from && zoom.to === game.to;

/**
 * The games an FPS item's options list, newest first, each as C# says it: one chosen zooms the item's chart to its span and
 * shows its other numbers under it, and chosen again, or once the chart is zoomed elsewhere, it is no longer. With none, the
 * card says why, and offers nothing to open.
 */
export function GameList({ games, shown, onShow }: GameListProps) {
  const t = useText();
  const [open, setOpen] = useState(false);
  const name = t('WindowText.GamesPlayed');
  if (games.empty !== null) {
    return (
      <Card>
        <CardRow label={name} description={games.empty} />
      </Card>
    );
  }
  return (
    <Expander label={name} open={open} onOpen={setOpen}>
      <ul className="t-games" aria-label={name}>
        {games.sessions.map((game) => {
          const chosen = isShown(game, shown);
          return (
            <li key={game.from} className="t-game">
              <button
                type="button"
                className="t-game-row"
                aria-pressed={chosen}
                onClick={() => onShow({ span: game.span, zoom: chosen ? null : { from: game.from, to: game.to } })}
              >
                <span className="t-game-name">{game.game}</span>
                <span className="t-game-line">{game.summary}</span>
              </button>
              {chosen && (
                <dl className="t-game-facts">
                  {game.facts.map((fact) => (
                    <div key={fact.name}>
                      <dt>{fact.name}</dt>
                      <dd>{fact.value}</dd>
                    </div>
                  ))}
                </dl>
              )}
            </li>
          );
        })}
      </ul>
    </Expander>
  );
}
