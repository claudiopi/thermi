import type { Locator, Page } from '@playwright/test';
import { axeViolations, expect, fakeOf, fakeState, openWindow, test, text, type FansScene } from './fakeBridge';

// Spec 019's page, against the fans the real bridge answers from the oracle's fake service: every state, choice and curve
// it shows is C#'s.

const fan1 = text('LikelyName.CpuFan');

async function openFans(page: Page, fans: FansScene): Promise<Locator> {
  await openWindow(page, fakeState({ fans }));
  await page.getByRole('tab', { name: text('FanText.FansTab') }).click();
  return page.getByRole('main');
}

async function openRow(main: Locator, name: string): Promise<Locator> {
  await main.getByRole('button', { name: text('FanText.Open', name) }).click();
  return main.getByRole('group', { name: text('FanText.Curve', name) });
}

// A point's speed as the page says it and the least it may be, both C#'s answer.
async function heldAt(point: Locator): Promise<[string | null, string | null]> {
  return [await point.getAttribute('aria-valuenow'), await point.getAttribute('aria-valuemin')];
}

// Rows: each is a state of the service's of its own, with its reason and one action, or a way to set a curve.
const shows: { name: string; fans: FansScene; then: (main: Locator, page: Page) => Promise<void> }[] = [
  {
    name: 'the switch off',
    fans: 'off',
    then: async (main) => {
      const control = main.getByRole('switch', { name: text('FanText.Switch') });
      await expect(main.getByRole('switch').first()).toHaveAccessibleName(text('FanText.Switch'));
      await expect(control).not.toBeChecked();
      await expect(main.getByRole('radiogroup', { name: text('FanText.All') })).toHaveCount(0);
      await expect(main.getByRole('combobox')).toHaveCount(0);
    },
  },
  {
    name: 'a known fan program running',
    fans: 'program',
    then: async (main) => {
      await expect(main.getByRole('switch', { name: text('FanText.Switch') })).toBeChecked();
      await expect(main.getByRole('status').filter({ hasText: 'FanControl' })).toBeVisible();
      await expect(main.getByRole('combobox')).toHaveCount(0);
    },
  },
  {
    name: 'a Gigabyte board after a crash, with a header it no longer shows',
    fans: 'crash',
    then: async (main) => {
      await expect(main.getByText(text('FanText.GoneLine'))).toBeVisible();
      const alert = main.getByRole('alert');
      await alert.getByRole('button', { name: text('FanText.GiveBack') }).click();
      await expect(alert).toHaveCount(0);
      await expect(main.getByRole('combobox', { name: text('FanText.FanSpeed', fan1) })).toBeEnabled();
    },
  },
  {
    name: 'a Mac, whose fans it only lists',
    fans: 'mac',
    then: async (main) => {
      await expect(main.getByRole('status').filter({ hasText: text('FanText.BlockedMac') })).toBeVisible();
      await expect(main.getByRole('switch')).toHaveCount(0);
      await expect(main.getByRole('combobox')).toHaveCount(0);
      await expect(main.getByText(fan1, { exact: true }).first()).toBeVisible();
    },
  },
  {
    name: "a Balanced fan, opened from its value's menu, whose curve is dragged under its floor",
    fans: 'balanced',
    then: async (main, page) => {
      // "Fan speed…" on the overlay's value of its speed opens its row.
      await page.evaluate(() => window.thermiFake?.pick({ overlay: 0, item: '/lpc/it8689e/0/fan/0', how: 'fans' }));
      const curve = main.getByRole('group', { name: text('FanText.Curve', fan1) });
      const point = curve.getByRole('slider').first();
      const box = await point.boundingBox();
      expect(box).not.toBeNull();
      await page.mouse.move(box!.x + box!.width / 2, box!.y + box!.height / 2);
      await page.mouse.down();
      await page.mouse.move(box!.x + box!.width / 2, box!.y + 400, { steps: 4 });
      await page.mouse.up();
      await expect(main.getByRole('combobox', { name: text('FanText.FanSpeed', fan1) })).toHaveValue(text('FanText.CustomCurve'));
      const [now, least] = await heldAt(point);
      expect(now).toBe(least);
      expect((await fakeOf(page)).fansSet).toBe(1);
    },
  },
  {
    name: "the curve's points moved with the keyboard, and a temperature typed past the next point's",
    fans: 'balanced',
    then: async (main, page) => {
      const curve = await openRow(main, fan1);
      const point = curve.getByRole('slider').nth(1);
      const before = Number(await point.getAttribute('aria-valuenow'));
      await point.focus();
      await point.press('Shift+ArrowUp');
      await expect(point).toHaveAttribute('aria-valuenow', String(before + 5));
      await expect(main.getByRole('combobox', { name: text('FanText.FanSpeed', fan1) })).toHaveValue(text('FanText.CustomCurve'));
      await main.getByRole('button', { name: text('FanText.Advanced'), expanded: false }).click();
      const speed = curve.getByRole('spinbutton', { name: text('FanText.PointSpeed', 2) });
      await expect(speed).toHaveAttribute('aria-valuenow', String(before + 5));
      expect(await axeViolations(page)).toEqual([]);

      // A temperature typed past the next point's stays a degree under it, as a drag does.
      const next = Number(await curve.getByRole('spinbutton', { name: text('FanText.PointTemperature', 2) }).getAttribute('aria-valuenow'));
      const first = curve.getByRole('spinbutton', { name: text('FanText.PointTemperature', 1) });
      await first.fill(String(next + 10));
      await first.press('Enter');
      await expect(first).toHaveAttribute('aria-valuenow', String(next - 1));
      expect((await fakeOf(page)).fansSet).toBe(2);

      // A change C# refuses, as a speed past 100 % would be, says so still once the fans are read again, which C#
      // answers unrefused.
      await page.evaluate(() => {
        const bridge = window.thermi!;
        const set = bridge.setFan;
        bridge.setFan = async (fan) => set(fan, { mode: 'fixed', duty: 101 });
      });
      await speed.fill('60');
      await speed.press('Enter');
      const refused = main.getByRole('status').filter({ hasText: text('FanText.Refused') });
      await expect(refused).toBeVisible();
      await page.evaluate(async () => {
        const bridge = window.thermi!;
        const read = bridge.fans;
        const again = new Promise<void>((done) => {
          bridge.fans = async () => {
            const view = await read();
            done();
            return view;
          };
        });
        window.thermiFake?.set({});
        await again;
      });
      await fakeOf(page);
      await expect(refused).toBeVisible();
    },
  },
  {
    name: "an AMD card's first curve, which asks the person, saying what AMD Software's tuning loses, before it goes",
    fans: 'amd',
    then: async (main, page) => {
      const card = main.getByRole('combobox', { name: text('FanText.FanSpeed', 'GPU Fan') });
      const pick = async (): Promise<void> => {
        await card.click();
        await page.getByRole('option', { name: text('FanText.Quiet') }).click();
      };
      await pick();
      const ask = page.getByRole('alertdialog', { name: text('FanText.AskTitle', 'GPU Fan') });
      await expect(ask).toContainText(text('FanText.AskFactory'));
      await ask.getByRole('button', { name: text('FanText.Keep') }).click();
      await expect(ask).toHaveCount(0);
      expect((await fakeOf(page)).fansSet).toBe(0);

      await main.getByRole('radio', { name: text('FanText.Balanced') }).click();
      await ask.getByRole('button', { name: text('FanText.Keep') }).click();
      await expect(main.getByText(text('FanText.AskLine'))).toBeVisible();
      expect((await fakeOf(page)).fansSet).toBe(1);

      await pick();
      await ask.getByRole('button', { name: text('FanText.AskYes') }).click();
      await expect(card).toHaveValue(text('FanText.Quiet'));
      await card.click();
      await page.getByRole('option', { name: text('FanText.Max') }).click();
      await expect(card).toHaveValue(text('FanText.Max'));
      await expect(ask).toHaveCount(0);
      expect((await fakeOf(page)).fansSet).toBe(3);
    },
  },
];

test.describe('TheFansPageSetsACurveWithinItsFloor', () => {
  for (const each of shows) {
    test(each.name, async ({ page }) => {
      const main = await openFans(page, each.fans);
      await each.then(main, page);
    });
  }
});

// The switch asks the OS: refused, it stays off and says so; accepted, the same prompt turns control on and calibrates the
// board's fans, whose progress it shows; and off again, every fan is the board's.
test('TurningFanControlOnAsksTheOs', async ({ page }) => {
  const main = await openFans(page, 'off');
  const control = main.getByRole('switch', { name: text('FanText.Switch') });
  await control.click();
  await expect(main.getByRole('status').filter({ hasText: text('FanText.Refused') })).toBeVisible();
  await expect(control).not.toBeChecked();

  await control.click();
  await expect(control).toBeChecked();
  await expect(main.getByRole('progressbar', { name: text('FanText.Calibration') })).toBeVisible();
  expect(await axeViolations(page)).toEqual([]);

  await control.click();
  await expect(control).not.toBeChecked();
  await expect(main.getByRole('combobox')).toHaveCount(0);
});
