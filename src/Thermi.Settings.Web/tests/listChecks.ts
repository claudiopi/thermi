import type { Locator, Page } from '@playwright/test';

// The browser draws the same row a level or two apart from one frame to the next on a busy run, as it rasterizes the
// backdrop's gradient and the text again; no person sees that, while a focus ring is far past it.
export const unseen = 2;

/** Whether a menu spans its row: inset alike on both sides, by no more than its own frame. */
export async function insets(row: Locator, menu: Locator): Promise<[boolean, boolean]> {
  const [at, open] = [await row.boundingBox(), await menu.boundingBox()];
  if (at === null || open === null) return [false, false];
  const [left, right] = [open.x - at.x, at.x + at.width - (open.x + open.width)];
  return [Math.abs(left - right) <= 1, left >= 0 && left <= 8];
}

/** How far apart two shots of the same size are: the most any channel of any pixel differs, in levels of 255. */
export async function levelsApart(page: Page, one: string, other: string): Promise<number> {
  return page.evaluate(async (shots) => {
    const pixels = await Promise.all(
      shots.map(async (shot) => {
        const picture = new Image();
        picture.src = `data:image/png;base64,${shot}`;
        await picture.decode();
        const canvas = new OffscreenCanvas(picture.width, picture.height);
        const context = canvas.getContext('2d')!;
        context.drawImage(picture, 0, 0);
        return context.getImageData(0, 0, picture.width, picture.height).data;
      }),
    );
    const [first, second] = pixels as [Uint8ClampedArray, Uint8ClampedArray];
    if (first.length !== second.length) return 255;
    let most = 0;
    for (let at = 0; at < first.length; at++) most = Math.max(most, Math.abs(first[at]! - second[at]!));
    return most;
  }, [one, other]);
}
