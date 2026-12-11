import { useState } from 'react';
import type { Edit } from '../bridge/bridge.g';
import { PageTitle } from '../app/PageTitle';
import { useChart, useEdit, useGames, type WindowData } from '../bridge/useWindow';
import type { SpanShown } from '../chart/spans';
import { CardStack } from '../kit';
import { itemName, overlayName } from '../list/rows';
import { useText } from '../texts/Texts';
import { GameList } from './GameList';
import { ItemChart } from './ItemChart';
import { placeOf } from './itemModel';
import { ItemRows } from './ItemRows';
import { MoreOptions } from './MoreOptions';
import './item.css';

export interface ItemPageProps {
  data: WindowData;
  id: string;
  labelAsked: number;
}

/**
 * An item's page: its name, where it lives, its chart and its rows, in two columns on a wide pane; for an FPS item, the games
 * played first among its rows, beside the chart a game chosen zooms.
 */
export function ItemPage({ data, id, labelAsked }: ItemPageProps) {
  const t = useText();
  // Closed on each item's page, as it opens at its top: one item's open rows never carry to the next.
  const [moreOpen, setMoreOpen] = useState(false);
  const edit = useEdit();
  const chart = useChart(id, data.changes);
  const games = useGames(id, data.view.items[id]?.type, data.changes);
  const [shown, setShown] = useState<SpanShown>({ span: 'minutes', zoom: null });
  const placed = placeOf(data.settings, data.view, id);
  if (placed === null) {
    return null;
  }
  const { item, overlay } = placed;
  const where = data.settings.overlays[overlay];
  const name = itemName(item);
  const judged = data.view.items[id]?.judged === true;
  const run = (one: Edit): void => void edit(one);
  return (
    <div className={`t-item${chart === null ? ' t-no-chart' : ''}`}>
      <div className="t-page-head t-item-head">
        <div className="t-head-text">
          <PageTitle
            name={name}
            onRename={(next) => next.trim() !== '' && next !== name && run({ kind: 'item', item: id, field: 'name', value: next.trim() })}
          />
          <div className="t-subtitle">
            {t('UiText.OverlayPlace', where === undefined ? '' : overlayName(where, overlay, t), t('UiText.PillName', placed.pill))}
          </div>
        </div>
      </div>
      {chart !== null && <ItemChart id={id} name={name} chart={chart} judged={judged} changes={data.changes} shown={shown} onShow={setShown} />}
      <div className="t-item-rows">
        <CardStack>
          {games !== null && <GameList games={games} shown={shown} onShow={setShown} />}
          <ItemRows data={data} placed={placed} edit={run} labelAsked={labelAsked} />
          <MoreOptions data={data} placed={placed} edit={edit} open={moreOpen} onOpen={setMoreOpen} />
        </CardStack>
      </div>
    </div>
  );
}
