import type { Mirror, Monitor, Value } from "../bridge/bridge.g";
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
    onSet: (value: Value) => void;
}

/** The mirror's switch, and under it each other display to show the overlay on. */
export function MirrorChoice({ shown, mirror, own, onSet }: MirrorChoiceProps) {
    const t = useText();
    const others = own === null ? [] : shown.filter((each) => each.id !== own);
    const mirrored = (id: string): boolean =>
        mirror !== null &&
        (mirror.monitors === undefined || mirror.monitors.includes(id));
    // A monitor listed while it is not connected stays listed, so its copy comes back with it; every one connected checked
    // is the switch's every monitor, which a monitor connected later joins.
    const choose = (id: string, on: boolean): void => {
        const listed = mirror?.monitors ?? others.map((each) => each.id);
        const chosen = new Set(
            on ? [...listed, id] : listed.filter((each) => each !== id),
        );
        onSet(
            others.every((each) => chosen.has(each.id))
                ? {}
                : { monitors: [...chosen] },
        );
    };
    return (
        <Card>
            <SwitchLine
                label={t("OverlayPageText.Mirror")}
                description={t("OverlayPageText.MirrorHint")}
                checked={mirror !== null}
                onChange={(value) => onSet(value ? {} : null)}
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
                            checked={mirrored(each.id)}
                            onChange={(on) => choose(each.id, on)}
                        />
                    ))}
                </div>
            )}
        </Card>
    );
}
