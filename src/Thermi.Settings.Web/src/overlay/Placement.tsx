import type { Monitor, Overlay, OverlayPlace, SnapSpot, Value } from '../bridge/bridge.g';
import { useEdit, type WindowData } from '../bridge/useWindow';
import { Expander } from '../app/Expander';
import { SwitchLine } from '../app/SwitchLine';
import { Card, CardRow, Checkbox, Dropdown } from '../kit';
import { useNews } from '../status/useNews';
import { useText, type TextKey } from '../texts/Texts';
import { MonitorMap } from './MonitorMap';
import { displayName, placedOf, positionHint, snapAt } from './placeModel';

export interface PlacementProps {
  data: WindowData;
  overlay: number;
  /** The displays, the main one first. */
  shown: readonly Monitor[];
  /** Where each overlay shows, as C# works it out. */
  places: readonly (OverlayPlace | null)[];
  lockOpen: boolean;
  onLockOpen: (open: boolean) => void;
}

const visibilities = [
  ['always', 'Visibility.Always'],
  ['hide-in-fullscreen', 'Visibility.HideInFullscreen'],
  ['only-in-fullscreen', 'Visibility.OnlyInFullscreen'],
] as const;

/** What "Lock, click-through and OLED care" says closed: the ones on, the fade included, or All off. */
function lockSummary(one: Overlay, say: (key: TextKey, ...blanks: string[]) => string): string {
  const on = (
    [
      [one.locked, 'OverlayPageText.Locked'],
      [one.clickThrough, 'UiText.ClickThrough'],
      [one.oled, 'OverlayPageText.OledCare'],
      [one.fade, 'OverlayPageText.Fade'],
    ] as const
  ).flatMap(([set, key]) => (set === true ? [say(key)] : []));
  return on.length === 0 ? say('OverlayPageText.AllOff') : on.reduce((joined, next) => say('OverlayPageText.SummaryJoin', joined, next));
}

export function Placement({ data, overlay, shown, places, lockOpen, onLockOpen }: PlacementProps) {
  const t = useText();
  const edit = useEdit();
  const news = useNews();
  const one = data.settings.overlays[overlay];
  if (one === undefined) {
    return null;
  }
  const set = (field: string, value: Value): void => void edit({ kind: 'overlay', overlay, field, value });
  const snapTo = (spot: SnapSpot, display: Monitor): void =>
    void edit({ kind: 'overlay', overlay, field: 'snap', value: snapAt(spot, display) }).then((refusal) => {
      if (refusal !== null) {
        news.show({ message: t(refusal as TextKey) });
      }
    });
  const placed = placedOf(one, shown);
  const vertical = one.style?.orientation === 'vertical';
  const hidden = one.hidden === true;
  // A hidden overlay shows only here, so the map says it, dimmed where it sits.
  const hint = positionHint(placed, vertical, shown, places[overlay] ?? null);
  const said = [hidden ? t('UiText.OverlayHidden') : null, hint === null ? null : t(hint)].filter((part) => part !== null).join(' · ');
  const mirror = one.mirror ?? null;
  // A hidden overlay shows nowhere, so it offers only the switch, and its monitors when it shows again.
  const own = places[overlay]?.monitor ?? null;
  const others = own === null ? [] : shown.filter((each) => each.id !== own);
  // A snapped overlay shows as its spot; a free one with copies shows as its box, which they keep on its monitor.
  const copies = places.flatMap((each) => (each?.copyOf === overlay ? [each] : []));
  const free = placed === null && copies.length > 0 ? places[overlay] : undefined;
  const windows = free === undefined || free === null ? copies : [free, ...copies];
  const mirrored = (id: string): boolean => mirror !== null && (mirror.monitors === undefined || mirror.monitors.includes(id));
  // A monitor listed while it is not connected stays listed, so its copy comes back with it; every one connected checked
  // is the switch's every monitor, which a monitor connected later joins.
  const choose = (id: string, on: boolean): void => {
    const listed = mirror?.monitors ?? others.map((each) => each.id);
    const chosen = on ? [...listed, id] : listed.filter((each) => each !== id);
    set('mirror', others.every((each) => chosen.includes(each.id)) ? {} : { monitors: chosen });
  };
  return (
    <section className="t-col t-col-place" aria-label={t('OverlayPageText.PlacementSection')}>
      <h3 className="t-pane-h">{t('OverlayPageText.PlacementSection')}</h3>
      <div className="t-place-rows">
        <div className="t-card t-map-card">
          <CardRow label={t('UiText.MonitorMap')} {...(said === '' ? {} : { description: said })} />
          <MonitorMap
            shown={shown}
            placed={placed}
            place={places[overlay] ?? null}
            vertical={vertical}
            hidden={hidden}
            windows={windows}
            onSnap={snapTo}
          />
        </div>
        {(shown.length > 1 || mirror !== null) && (
          <Card>
            <SwitchLine
              label={t('OverlayPageText.Mirror')}
              description={t('OverlayPageText.MirrorHint')}
              checked={mirror !== null}
              onChange={(value) => set('mirror', value ? {} : null)}
            />
            {mirror !== null && others.length > 0 && (
              <div role="group" aria-label={t('OverlayPageText.Mirror')} className="t-mirror-on">
                {others.map((each) => (
                  <Checkbox
                    key={each.id}
                    label={displayName(each, shown.indexOf(each), t)}
                    checked={mirrored(each.id)}
                    onChange={(on) => choose(each.id, on)}
                  />
                ))}
              </div>
            )}
          </Card>
        )}
        <Card>
          <CardRow label={t('OverlayPageText.WhenToShowField')}>
            <Dropdown
              className="t-when-box"
              label={t('OverlayPageText.WhenToShowField')}
              choices={visibilities.map(([value, text]) => ({ value, text: t(text) }))}
              value={one.visibility ?? 'always'}
              onChange={(value) => set('visibility', value === 'always' ? null : value)}
            />
          </CardRow>
        </Card>
      </div>
      <Expander label={t('OverlayPageText.LockGroup')} hint={lockSummary(one, t)} hintWhenOpen open={lockOpen} onOpen={onLockOpen}>
        <SwitchLine label={t('UiText.LockPosition')} checked={one.locked === true} onChange={(value) => set('locked', value ? true : null)} />
        <SwitchLine
          label={t('UiText.ClickThrough')}
          description={t('OverlayPageText.ClickThroughHint')}
          checked={one.clickThrough === true}
          onChange={(value) => set('clickThrough', value ? true : null)}
        />
        <SwitchLine
          label={t('OverlayPageText.OledCare')}
          description={t('OverlayPageText.OledHint')}
          checked={one.oled === true}
          onChange={(value) => set('oled', value ? true : null)}
        />
        <SwitchLine
          label={t('OverlayPageText.Fade')}
          description={t('OverlayPageText.FadeHint')}
          checked={one.fade === true}
          onChange={(value) => set('fade', value ? true : null)}
        />
      </Expander>
    </section>
  );
}
