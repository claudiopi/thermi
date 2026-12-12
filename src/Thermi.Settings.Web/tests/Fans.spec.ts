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

// A fan's choice, among Auto, the presets and Custom, by its name.
const choiceOf = (main: Locator, name: string): Locator => main.getByRole('radiogroup', { name: text('FanText.FanSpeed', name) });

// Rows: each is a state of the service's of its own, with its reason and one action, or a way to set a curve.
const shows: { name: string; fans: FansScene; then: (main: Locator, page: Page) => Promise<void> }[] = [
  {
    name: 'a known fan program running',
    fans: 'program',
    then: async (main) => {
      await expect(main.getByRole('switch', { name: text('FanText.Switch') })).toBeChecked();
      const program = main.getByRole('status').filter({ hasText: 'FanControl' });
      await expect(program).toBeVisible();
      await expect(choiceOf(main, fan1).getByRole('radio').first()).toBeDisabled();

      // Its service stops for thermi behind the prompt, which the person refuses first, and starts again when given back.
      const take = main.getByRole('status').getByRole('button', { name: text('FanText.TakeProgram', 'FanControl') });
      await take.click();
      await expect(main.getByRole('status').filter({ hasText: text('FanText.Refused') })).toBeVisible();
      await take.click();
      await expect(main.getByRole('status').filter({ hasText: text('FanText.ProgramTaken', 'FanControl') })).toBeVisible();
      await expect(choiceOf(main, fan1).getByRole('radio').first()).toBeEnabled();
      await main.getByRole('button', { name: text('FanText.GiveBackProgram', 'FanControl') }).click();
      await expect(program).toBeVisible();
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
      await expect(choiceOf(main, fan1).getByRole('radio').first()).toBeEnabled();
    },
  },
  {
    name: 'fans not calibrated yet, each offering its calibration where its choice would be',
    fans: 'uncalibrated',
    then: async (main, page) => {
      // No choice shows that the board, not thermi, runs; the row's own button asks for the calibration, which runs.
      await expect(main.getByRole('radiogroup')).toHaveCount(0);
      const calibrate = main.getByRole('button', { name: text('FanText.CalibrateFan', fan1) });
      await calibrate.click();
      await expect(main.getByRole('status').filter({ hasText: text('FanText.Refused') })).toBeVisible();
      await calibrate.click();
      await expect(main.getByRole('progressbar', { name: text('FanText.Calibration') })).toBeVisible();

      // A calibration that stopped as the PC never settled offers itself again.
      const unsettled = await openFans(await page.context().newPage(), 'unsettled');
      await unsettled.getByRole('status').getByRole('button').click();
      await expect(unsettled.getByRole('progressbar', { name: text('FanText.Calibration') })).toBeVisible();
    },
  },
  {
    name: 'a Mac, whose fans it only lists',
    fans: 'mac',
    then: async (main) => {
      await expect(main.getByRole('status').filter({ hasText: text('FanText.BlockedMac') })).toBeVisible();
      await expect(main.getByRole('switch')).toHaveCount(0);
      await expect(main.getByRole('radiogroup')).toHaveCount(0);
      await expect(main.getByText(fan1, { exact: true }).first()).toBeVisible();
    },
  },
  {
    name: "a Balanced fan, from its value's menu, whose curve is adjusted, dragged under its floor, added to, pushed and cut",
    fans: 'balanced',
    then: async (main, page) => {
      // "Fan speed…" on the overlay's value of its speed opens the page again, which reads the fans again, with its row in
      // view, which says what Balanced does.
      const read = (await fakeOf(page)).fansRead;
      await page.evaluate(() => window.thermiFake?.pick({ overlay: 0, item: '/lpc/it8689e/0/fan/0', how: 'fans' }));
      await expect.poll(async () => (await fakeOf(page)).fansRead).toBe(read + 1);
      await expect(main.getByText(text('FanText.NoFanCount', 1))).toBeVisible();
      await main.getByRole('button', { name: text('FanText.Adjust') }).first().click();
      await expect(choiceOf(main, fan1).getByRole('radio', { name: text('FanText.Custom') })).toBeChecked();
      const curve = main.getByRole('group', { name: text('FanText.Curve', fan1) });
      const point = curve.getByRole('slider').first();
      await expect(point).toHaveAttribute('aria-valuetext', new RegExp(text('FanText.Rpm')));
      // Its CPU's safety ramp, from 15 °C under the 95 °C it may reach, is said under the chart.
      await expect(main.getByText(text('FanText.RampBand', 80)).first()).toBeVisible();
      const box = await point.boundingBox();
      expect(box).not.toBeNull();
      await page.mouse.move(box!.x + box!.width / 2, box!.y + box!.height / 2);
      await page.mouse.down();
      await page.mouse.move(box!.x + box!.width / 2, box!.y + 400, { steps: 4 });
      await page.mouse.up();
      // The page stops it at its floor, the least the slider says it may be.
      await expect(point).toHaveAttribute('aria-valuenow', (await point.getAttribute('aria-valuemin')) ?? '');
      expect((await fakeOf(page)).fansSet).toBe(2);

      // A double click on the chart between two points adds one there, and Delete takes it away again.
      const points = curve.getByRole('slider');
      const count = await points.count();
      const [low, high] = [await points.nth(0).boundingBox(), await points.nth(1).boundingBox()];
      await page.mouse.dblclick((low!.x + high!.x) / 2 + low!.width / 2, (low!.y + high!.y) / 2 - 30);
      await expect(points).toHaveCount(count + 1);
      await points.nth(1).focus();
      await points.nth(1).press('Delete');
      await expect(points).toHaveCount(count);

      // A point typed up to 100 % takes every point after it up with it, so the curve never falls as it warms.
      await main.getByRole('button', { name: text('FanText.TypeNumbers') }).click();
      const first = main.getByRole('spinbutton', { name: text('FanText.PointSpeed', 1) });
      await first.fill('100');
      await first.press('Enter');
      await expect(points.last()).toHaveAttribute('aria-valuenow', '100');
      expect((await fakeOf(page)).fansSet).toBe(5);
    },
  },
  {
    name: "a custom curve moved by keys, typed past the next point's, and shared with the board's other fan",
    fans: 'balanced',
    then: async (main, page) => {
      await choiceOf(main, fan1).getByRole('radio', { name: text('FanText.Custom') }).click();
      const curve = main.getByRole('group', { name: text('FanText.Curve', fan1) });
      const point = curve.getByRole('slider').nth(1);
      const before = Number(await point.getAttribute('aria-valuenow'));
      await point.focus();
      await point.press('Shift+ArrowUp');
      await expect(point).toHaveAttribute('aria-valuenow', String(before + 5));
      await main.getByRole('button', { name: text('FanText.TypeNumbers') }).click();
      const speed = main.getByRole('spinbutton', { name: text('FanText.PointSpeed', 2) });
      await expect(speed).toHaveAttribute('aria-valuenow', String(before + 5));
      expect(await axeViolations(page)).toEqual([]);

      // A temperature typed past the next point's stays a degree under it, as a drag does.
      const next = Number(await main.getByRole('spinbutton', { name: text('FanText.PointTemperature', 2) }).getAttribute('aria-valuenow'));
      const first = main.getByRole('spinbutton', { name: text('FanText.PointTemperature', 1) });
      await first.fill(String(next + 10));
      await first.press('Enter');
      await expect(first).toHaveAttribute('aria-valuenow', String(next - 1));

      // The board's other fan takes the same curve, and follows each change to it, which its row names.
      await main.getByRole('checkbox').click();
      const shared = main.getByText(text('FanText.SameCurve', fan1, ''));
      await expect(shared).toBeVisible();
      await point.press('ArrowUp');
      await expect(point).toHaveAttribute('aria-valuenow', String(before + 6));
      await expect(shared).toBeVisible();
      expect((await fakeOf(page)).fansSet).toBe(5);

      // A preset on the first fan, asked first as its curve goes, leaves the other fan the curve as its own, with its chart.
      await choiceOf(main, fan1).getByRole('radio', { name: text('FanText.Quiet') }).click();
      await page.getByRole('alertdialog').getByRole('button', { name: text('FanText.Drop') }).click();
      await expect(shared).toHaveCount(0);
      await expect(main.getByRole('slider')).not.toHaveCount(0);
      await main.getByRole('button', { name: text('FanText.TypeNumbers') }).click();
      expect((await fakeOf(page)).fansSet).toBe(6);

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
    name: "an AMD card's first curve, which asks the person, saying what AMD Software's tuning loses, before it goes, then a curve at 0 %",
    fans: 'amd',
    then: async (main, page) => {
      const card = choiceOf(main, 'GPU Fan');
      await expect(main.getByText(text('FanText.CardRuns'))).toBeVisible();
      await card.getByRole('radio', { name: text('FanText.Quiet') }).click();
      const ask = page.getByRole('alertdialog', { name: text('FanText.AskTitle', 'GPU Fan') });
      await expect(ask).toContainText(text('FanText.AskFactory'));
      await ask.getByRole('button', { name: text('FanText.Keep') }).click();
      await expect(ask).toHaveCount(0);
      expect((await fakeOf(page)).fansSet).toBe(0);

      await card.getByRole('radio', { name: text('FanText.Quiet') }).click();
      await ask.getByRole('button', { name: text('FanText.AskYes') }).click();
      await expect(card.getByRole('radio', { name: text('FanText.Quiet') })).toBeChecked();
      await card.getByRole('radio', { name: text('FanText.Max') }).click();
      await expect(card.getByRole('radio', { name: text('FanText.Max') })).toBeChecked();
      await expect(ask).toHaveCount(0);
      expect((await fakeOf(page)).fansSet).toBe(2);

      // A card's 0 % is its own mode, where its fan rests: the curve says 0 there, not the floor its other duties keep.
      await card.getByRole('radio', { name: text('FanText.Custom') }).click();
      await main.getByRole('button', { name: text('FanText.TypeNumbers') }).click();
      const first = main.getByRole('spinbutton', { name: text('FanText.PointSpeed', 1) });
      await first.fill('0');
      await first.press('Enter');
      const rest = main.getByRole('group', { name: text('FanText.Curve', 'GPU Fan') }).getByRole('slider').first();
      await expect(rest).toHaveAttribute('aria-valuenow', '0');
      // Keyed up from there it goes to its 20 % floor, and back down to 0, never in between.
      await rest.press('ArrowUp');
      await expect(rest).toHaveAttribute('aria-valuenow', '20');
      await rest.press('ArrowDown');
      await expect(rest).toHaveAttribute('aria-valuenow', '0');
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

// The switch, first, off, with the fans listed under it, each with its speed, though none is chosen for until it is on. It
// asks the OS: refused, it stays off and says so; accepted, the same prompt turns control on and calibrates the board's
// fans, whose progress it shows; and off again, every fan is the board's.
test('TurningFanControlOnAsksTheOs', async ({ page }) => {
  const main = await openFans(page, 'off');
  const control = main.getByRole('switch', { name: text('FanText.Switch') });
  await expect(main.getByRole('switch').first()).toHaveAccessibleName(text('FanText.Switch'));
  await expect(control).not.toBeChecked();
  await expect(main.getByText(fan1, { exact: true }).first()).toBeVisible();
  await expect(main.getByText(text('FanText.Rpm')).first()).toBeVisible();
  await expect(main.getByRole('radiogroup')).toHaveCount(0);
  await control.click();
  await expect(main.getByRole('status').filter({ hasText: text('FanText.Refused') })).toBeVisible();
  await expect(control).not.toBeChecked();

  await control.click();
  await expect(control).toBeChecked();
  await expect(main.getByRole('progressbar', { name: text('FanText.Calibration') })).toBeVisible();
  expect(await axeViolations(page)).toEqual([]);

  await control.click();
  await expect(control).not.toBeChecked();
  await expect(main.getByRole('radiogroup')).toHaveCount(0);
});
