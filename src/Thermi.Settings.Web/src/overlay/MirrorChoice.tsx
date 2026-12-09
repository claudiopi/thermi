import type { Mirror, Monitor, Value } from "../bridge/bridge.g";
import { useAsked } from "../bridge/useAsked";
import { SwitchLine } from "../app/SwitchLine";
import { Card, Checkbox } from "../kit";
import { useText } from "../texts/Texts";
import { displayName } from "./placeModel";

export interface MirrorChoiceProps {
    /** The displays, the main one first. */
    shown: readonly Monitor[];
    mirror: Mirror | null;
    /** The id of the overlay's own monitor, as C# names it, or null for a hidden overlay, which shows on none. */
    own: string | null;
    onSet: (value: Value) => Promise<string | null>;
}

const mirrorOf = (mirror: Mirror | null): Mirror | null => mirror;
// C# keeps a list of none as no mirror, and adds the copies' places, which no click asks for.
const listed = (mirror: Mirror | null): string | null =>
    mirror === null || mirror.monitors?.length === 0 ? null : JSON.stringify(mirror.monitors ?? []);
const sameMirror = (one: Mirror | null, other: Mirror | null): boolean => listed(one) === listed(other);
const mirroredOn = (mirror: Mirror | null, id: string): boolean =>
    mirror !== null && (mirror.monitors === undefined || mirror.monitors.includes(id));

/** The mirror's switch, and under it each other display to show the overlay on. */
export function MirrorChoice({ shown, mirror, own, onSet }: MirrorChoiceProps) {
    const t = useText();
    const others = own === null ? [] : shown.filter((each) => each.id !== own);
    // A click goes on from the last one, even one the page has not drawn yet, so a quick second click is never lost.
    const asked = useAsked(mirror, mirrorOf, sameMirror);
    const set = (value: Mirror | null): void =>
        asked.ask("mirror", value, () =>
            onSet(value === null ? null : value.monitors === undefined ? {} : { monitors: value.monitors }),
        );
    // A monitor listed while it is not connected stays listed, so its copy comes back with it; every one connected checked
    // is the switch's every monitor, which a monitor connected later joins.
    const choose = (id: string): void => {
        const last = asked.from("mirror");
        const listedNow = last?.monitors ?? others.map((each) => each.id);
        const chosen = new Set(
            mirroredOn(last, id) ? listedNow.filter((each) => each !== id) : [...listedNow, id],
        );
        set(others.every((each) => chosen.has(each.id)) ? {} : { monitors: [...chosen] });
    };
    return (
        <Card>
            <SwitchLine
                label={t("OverlayPageText.Mirror")}
                description={t("OverlayPageText.MirrorHint")}
                checked={mirror !== null}
                onChange={() => set(asked.from("mirror") === null ? {} : null)}
            />
            {mirror !== null && others.length > 0 && (
                <div
                    role="group"
                    aria-label={t("OverlayPageText.Mirror")}
                    className="t-mirror-on"
                >
                    {others.map((each) => (
                        <Checkbox
                            key={each.id}
                            label={displayName(each, shown.indexOf(each), t)}
                            checked={mirroredOn(mirror, each.id)}
                            onChange={() => choose(each.id)}
                        />
                    ))}
                </div>
            )}
        </Card>
    );
}
