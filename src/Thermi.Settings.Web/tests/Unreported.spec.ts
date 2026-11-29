import { expect, list, openWindow, recording, setFake, test, text } from './fakeBridge';

// A4 of spec 009: on a laptop's snapshot, derived from the recorded desktop's without its board's chip and its GPUs, the
// fan's row and the GPUs' stay in the list, dimmed, and say what the bridge says of them; the CPU's read as usual. A3 of
// the .NET tests proves C# marks exactly the items the overlay leaves out, with the fans' text for a fan and the other
// for any other item.
test('AnItemThisPcDoesNotReportSaysSo', async ({ page }) => {
  await openWindow(page);
  const laptop = recording('admin').filter((sensor) => sensor.hardwareType !== 'SuperIO' && !sensor.hardwareType.startsWith('Gpu'));
  const fans = text('UiText.UnreportedFans');
  const other = text('UiText.Unreported');
  const row = (name: string) => list(page).getByRole('treeitem', { name: text(name), exact: true });
  const nameColor = async (name: string): Promise<string> =>
    row(name).evaluate((shown) => getComputedStyle(shown.querySelector('.t-name') ?? shown).color);

  await setFake(page, { sensors: laptop, unreported: { 'fan.cpu': fans, 'gpu.load': other, 'gpu.temperature': other } });

  await expect(row('MetricName.CpuFan')).toHaveAccessibleDescription(fans);
  await expect(row('MetricName.GpuLoad')).toHaveAccessibleDescription(other);
  await expect(row('MetricName.GpuTemperature')).toHaveAccessibleDescription(other);
  await expect(row('MetricName.CpuLoad')).toHaveAccessibleDescription(/\d/);
  expect(await nameColor('MetricName.CpuFan')).toBe(await nameColor('MetricName.GpuLoad'));
  expect(await nameColor('MetricName.CpuFan')).not.toBe(await nameColor('MetricName.CpuLoad'));
});
