import type { Page } from '@playwright/test';
import { settled } from './pageChecks';

// What a person would see as broken on the page: its layout, the browser's own font, or the focus lost.

/** What a person would see as broken: the page scrolling sideways, a text cut, or two controls overlapping. */
export async function layoutFaults(page: Page): Promise<string[]> {
  // What the window shows once C# answered what the view asked, as a delete's: until then it still shows the page before.
  await page.evaluate(async () => window.thermiFake?.caughtUp());
  // After a resize, once the page measured its new size and drew again.
  await page.evaluate(settled);
  return page.evaluate(async () => {
    // And once what was opening has finished sliding in.
    const ending = document.getAnimations().filter((animation) => animation.effect?.getComputedTiming().endTime !== Infinity);
    await Promise.all(ending.map((animation) => animation.finished.catch(() => undefined)));
    const faults: string[] = [];
    const named = (element: Element): string => element.getAttribute('aria-label') ?? (element.textContent ?? '').trim().slice(0, 40);
    const root = document.scrollingElement;
    if (root !== null && root.scrollWidth > root.clientWidth) {
      faults.push('the page scrolls sideways');
    }
    // A control that shows only under the pointer or the focus, like a look's "…" in its tile's corner, is not seen, nor
    // a text clipped away for Narrator alone.
    const shown = [...document.querySelectorAll<HTMLElement>('body *')].filter(
      (element) =>
        element.checkVisibility({ opacityProperty: true, visibilityProperty: true }) &&
        element.getClientRects().length > 0 &&
        getComputedStyle(element).clipPath !== 'inset(50%)',
    );
    for (const element of shown) {
      const overflow = getComputedStyle(element).overflowX;
      const scrolls = overflow === 'auto' || overflow === 'scroll';
      // A chart's text has no box of its own that could cut it, as its drawing scales to fit: its widths read as nothing.
      const drawn = element instanceof SVGElement;
      if (!scrolls && !drawn && element.childElementCount === 0 && (element.textContent ?? '').trim() !== '' && element.scrollWidth > element.clientWidth + 1) {
        faults.push(`cut: ${named(element)}`);
      }
      // A box's text is its value, as a dropdown shows its choice.
      if (element instanceof HTMLInputElement && element.value !== '' && element.scrollWidth > element.clientWidth + 1) {
        faults.push(`cut: ${element.value}`);
      }
    }
    const controls = shown.filter((element) =>
      element.matches(
        'button, input, select, textarea, a[href], [role="button"], [role="switch"], [role="slider"], ' +
          '[role="combobox"], [role="radio"], [role="menuitem"], [role="treeitem"]',
      ),
    );
    // What shows of a control: its box, less what the boxes that scroll or clip around it hide.
    const seen = (element: HTMLElement): { left: number; top: number; right: number; bottom: number } => {
      const box = element.getBoundingClientRect();
      let seenBox = { left: box.left, top: box.top, right: box.right, bottom: box.bottom };
      for (let around = element.parentElement; around !== null; around = around.parentElement) {
        const style = getComputedStyle(around);
        if (style.overflowX !== 'visible' || style.overflowY !== 'visible') {
          const clip = around.getBoundingClientRect();
          seenBox = {
            left: Math.max(seenBox.left, clip.left),
            top: Math.max(seenBox.top, clip.top),
            right: Math.min(seenBox.right, clip.right),
            bottom: Math.min(seenBox.bottom, clip.bottom),
          };
        }
      }
      return seenBox;
    };
    // A control or a text that a box clips sideways is cut, as chips scrolled out of a row that shows no scrollbar.
    const texts = shown.filter((element) => element.childElementCount === 0 && (element.textContent ?? '').trim() !== '');
    for (const control of new Set([...controls, ...texts])) {
      const box = control.getBoundingClientRect();
      const part = seen(control);
      if (part.right - part.left < box.width - 1 && part.bottom > part.top) {
        faults.push(`cut sideways: ${named(control)}`);
      }
    }
    // A chart's text is drawn over its shapes: none drawn after it, as its line or the marker of now, crosses it.
    for (const label of shown.filter((element): element is SVGTextElement & HTMLElement => element instanceof SVGTextElement)) {
      const chart = label.ownerSVGElement;
      const box = label.getBBox();
      const from = label.getCTM();
      if (chart === null || from === null) continue;
      const after = [...chart.querySelectorAll<SVGGeometryElement>('polygon, polyline, path, circle, ellipse, rect, line')].filter(
        (shape) => label.compareDocumentPosition(shape) & Node.DOCUMENT_POSITION_FOLLOWING && shape.checkVisibility({ opacityProperty: true }),
      );
      const samples = [0.1, 0.5, 0.9].flatMap((across) => [0.25, 0.75].map((down) => new DOMPoint(box.x + box.width * across, box.y + box.height * down)));
      const crossed = after.find((shape) => {
        const to = shape.getCTM()?.inverse();
        const style = getComputedStyle(shape);
        return to !== undefined && samples.some((sample) => {
          const at = sample.matrixTransform(from).matrixTransform(to);
          return (style.fill !== 'none' && shape.isPointInFill(at)) || (style.stroke !== 'none' && shape.isPointInStroke(at));
        });
      });
      if (crossed !== undefined) faults.push(`under the chart's ${crossed.getAttribute('class') ?? crossed.tagName}: ${named(label)}`);
    }
    // The title row's end is the room Windows' caption buttons take, which nothing of the row's own may reach; a menu it
    // opens comes over them.
    for (const title of document.querySelectorAll<HTMLElement>('.t-title')) {
      const room = title.getBoundingClientRect().right - parseFloat(getComputedStyle(title).paddingRight);
      const own = controls.filter((one) => title.contains(one) && one.closest('.t-caption, [role="menu"], [role="dialog"]') === null);
      for (const control of own) {
        if (control.getBoundingClientRect().right > room + 0.5) {
          faults.push(`under the caption buttons: ${named(control)}`);
        }
      }
    }
    // The narrow list opens over the pane, as a layer of its own.
    const pane = document.querySelector('main')?.getBoundingClientRect();
    const overPane = [...document.querySelectorAll<HTMLElement>('nav')].filter((nav) => {
      const box = nav.getBoundingClientRect();
      return pane !== undefined && nav.checkVisibility() && box.right > pane.left + 1 && box.left < pane.right - 1 && box.bottom > pane.top + 1;
    });
    // A dialog, a panel, a menu, a tip or the open narrow list covers the page: nothing of the page shows above it or through it.
    const covers = [...document.querySelectorAll<HTMLElement>('[role="dialog"], [role="alertdialog"], [role="menu"], dialog[open]')]
      .filter((layer) => layer.checkVisibility())
      .concat(overPane);
    const alphaOf = (color: string): number => {
      const match = /^rgba?\(.*[,/]\s*([\d.]+)\)$/.exec(color);
      return match === null || !color.includes('a(') ? 1 : Number(match[1]);
    };
    // Where an element stacks in the window: the z-index of its outermost ancestor that sets one, as Edge paints it, where
    // a hit test can still find the layer above.
    const stackOf = (element: Element): number => {
      let z = 0;
      for (let at: Element | null = element; at !== null; at = at.parentElement) {
        const index = getComputedStyle(at).zIndex;
        z = index === 'auto' ? z : Number(index);
      }
      return z;
    };
    for (const layer of covers) {
      let back = layer;
      while (getComputedStyle(back).backgroundColor === 'rgba(0, 0, 0, 0)' && back.parentElement !== null) {
        back = back.parentElement;
      }
      if (alphaOf(getComputedStyle(back).backgroundColor) < 1 || getComputedStyle(layer).backdropFilter !== 'none') {
        faults.push(`see-through: ${named(layer)}`);
      }
      const over = layer.getBoundingClientRect();
      for (const control of controls.filter((one) => !covers.some((other) => other.contains(one)))) {
        const part = seen(control);
        const [left, right, top, bottom] = [
          Math.max(part.left, over.left),
          Math.min(part.right, over.right),
          Math.max(part.top, over.top),
          Math.min(part.bottom, over.bottom),
        ];
        const hit = right - left > 2 && bottom - top > 2 ? document.elementFromPoint((left + right) / 2, (top + bottom) / 2) : null;
        if (hit !== null && (control.contains(hit) || stackOf(control) > stackOf(layer))) {
          faults.push(`shows through: ${named(control)}`);
        }
      }
    }
    // A button says something of its own, never its row's name again.
    const wordsOf = (element: Element): string => (element.textContent ?? '').trim();
    for (const button of controls.filter((one) => one.matches('button'))) {
      const own = wordsOf(button);
      let row = button.parentElement;
      for (let up = 0; up < 3 && row !== null && own !== ''; up += 1, row = row.parentElement) {
        const around = row;
        if (texts.some((one) => !button.contains(one) && around.contains(one) && wordsOf(one) === own)) {
          faults.push(`said twice: ${own}`);
          break;
        }
      }
    }
    // A choice drawn without words, as a spot on the map, shows its name in words once chosen.
    const words = new Set(texts.map((element) => (element.textContent ?? '').trim()));
    for (const chosen of controls.filter((one) => one.matches('[role="radio"][aria-checked="true"]') && (one.textContent ?? '').trim() === '')) {
      if (!words.has(chosen.getAttribute('aria-label') ?? '')) {
        faults.push(`unnamed on screen: ${named(chosen)}`);
      }
    }
    // A wide pane leaves no empty strip at its end beyond what it leaves at its start, and the item's chart beside its
    // rows stays in view as they scroll.
    const main = document.querySelector('main');
    if (main !== null && main.clientWidth >= 864) {
      // A choice's radios draw only as their group, their own inputs unseen.
      const inMain = [...controls, ...shown.filter((element) => element.matches('[role="radiogroup"]'))]
        .filter((control) => main.contains(control))
        .map(seen);
      const pane = main.getBoundingClientRect();
      const [start, reach] = [Math.min(...inMain.map((box) => box.left)), Math.max(...inMain.map((box) => box.right))];
      if (pane.right - reach - (start - pane.left) > 120) {
        faults.push('a strip of the pane stays empty');
      }
      const plot = main.querySelector<SVGElement>('svg[role="img"]');
      const before = main.scrollTop;
      main.scrollTop = main.scrollHeight;
      await new Promise((drawn) => requestAnimationFrame(drawn));
      if (plot !== null && plot.getBoundingClientRect().top < main.getBoundingClientRect().top - 1) {
        faults.push('the chart scrolls away');
      }
      main.scrollTop = before;
    }
    // Passing news floats over the pane, but never over the control that has the focus, the one just edited.
    const toasts = [...document.querySelectorAll<HTMLElement>('[role="status"] > *')].filter((one) => one.closest('main') === null && one.checkVisibility());
    for (const toast of toasts) {
      const over = toast.getBoundingClientRect();
      const focused = controls.filter((one) => !toast.contains(one) && one.contains(document.activeElement));
      for (const control of focused) {
        const part = seen(control);
        if (Math.min(part.right, over.right) - Math.max(part.left, over.left) > 1 && Math.min(part.bottom, over.bottom) - Math.max(part.top, over.top) > 1) {
          faults.push(`under the toast: ${named(control)}`);
        }
      }
    }
    // A dialog, a panel, a menu, a tip or a list that opens covers what is under it on purpose: only controls of one layer clash.
    const layerOf = (element: HTMLElement): Element | null =>
      element.closest('[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"], [role="status"], dialog[open]') ??
      overPane.find((nav) => nav.contains(element)) ??
      null;
    controls.forEach((one, index) => {
      const a = seen(one);
      for (const other of controls.slice(index + 1)) {
        if (one.contains(other) || other.contains(one) || layerOf(one) !== layerOf(other)) {
          continue;
        }
        const b = seen(other);
        if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 1) {
          faults.push(`overlap: ${named(one)} and ${named(other)}`);
        }
      }
    });
    return faults;
  });
}

/**
 * The elements, even unseen, that take the browser's own font, or a font the page did not ask for as it started: Edge
 * waits seconds on the first box in a new font while its account manager holds its threads, a few seconds after the
 * window opens.
 */
export async function fontFaults(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    // A shadow tree that inherits nothing of the page shows the browser's own fonts.
    const host = document.documentElement.appendChild(document.createElement('div'));
    host.style.all = 'initial';
    const shadow = host.attachShadow({ mode: 'open' });
    shadow.innerHTML = '<span></span><input><button></button><select></select><textarea></textarea>';
    const browsers = new Set([...shadow.children].map((element) => getComputedStyle(element).fontFamily));
    host.remove();
    const asked = new Set([...document.querySelectorAll('.t-fonts > *')].map((element) => getComputedStyle(element).fontFamily));
    const faults = new Set<string>();
    for (const element of document.querySelectorAll('.fui-FluentProvider *')) {
      for (const part of [null, '::before', '::after']) {
        const style = getComputedStyle(element, part);
        const named = `${element.tagName.toLowerCase()}.${[...element.classList].join('.')}${part ?? ''}`;
        if (part !== null && style.content === 'none') {
          continue;
        }
        if (browsers.has(style.fontFamily)) {
          faults.add(`the browser's font: ${named}`);
        } else if (!asked.has(style.fontFamily)) {
          faults.add(`a font not asked for as the page started, ${style.fontFamily}: ${named}`);
        }
      }
    }
    return [...faults];
  });
}

/** Why the focus breaks R123 and R124 now, or null: it is on the page, out of view, or outside an open dialog. */
export async function focusFault(page: Page): Promise<string | null> {
  return page.evaluate(() => {
    const active = document.activeElement;
    if (active === null || active === document.body || active === document.documentElement) {
      return 'the focus is on the page';
    }
    const box = active.getBoundingClientRect();
    if (box.bottom <= 0 || box.right <= 0 || box.top >= innerHeight || box.left >= innerWidth) {
      return 'the focus is out of view';
    }
    const dialogs = [...document.querySelectorAll('[role="dialog"], [role="alertdialog"], dialog[open]')].filter((dialog) =>
      (dialog as HTMLElement).checkVisibility(),
    );
    const top = dialogs.at(-1);
    if (top !== undefined && !top.contains(active)) {
      return 'the focus left an open dialog';
    }
    return null;
  });
}
