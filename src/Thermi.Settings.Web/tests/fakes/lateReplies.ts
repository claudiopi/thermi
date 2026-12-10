// Runs in the page after every other part of the fake. While the state holds replies late, each read is answered with
// what the C# side held when it was asked, as a busy bridge answers, and the answers wait for the test to let them go.
export function installLateReplies(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi as unknown as Record<string, (...args: unknown[]) => Promise<unknown>> | undefined;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const held: (() => void)[] = [];
  // A method's answer waits for the test to let it go when it was late as it was asked, or is late once it is answered.
  const hold = (method: string, late: { asked?: () => boolean; answered?: () => boolean; fails?: () => boolean }): void => {
    const answer = bridge[method];
    if (answer === undefined) {
      throw new Error(`The fake has no ${method}.`);
    }
    bridge[method] = async (...args: unknown[]) => {
      if (late.fails?.() ?? false) {
        throw new Error(`The C# side threw on ${method}.`);
      }
      const askedLate = late.asked?.() ?? false;
      const now = await answer(...args);
      return askedLate || (late.answered?.() ?? false) ? new Promise((resolve) => held.push(() => resolve(now))) : now;
    };
  };
  for (const method of ['settings', 'view', 'snapshot', 'texts', 'status', 'steps', 'problem', 'startWithWindows', 'chart', 'catalog', 'presets']) {
    hold(method, { answered: () => fake.state.lateReplies });
  }
  for (const method of ['fans', 'processes']) {
    hold(method, { answered: () => fake.state.lateTabs, fails: () => fake.state.tabsFail });
  }
  // Whether the page has heard of the last change: a chart it asks as it hears, with the change's own reads, comes, and one
  // asked after, as the change's render asks, is held while the state holds charts late. This listener is the first.
  let heard = false;
  window.thermi?.changed(() => {
    heard = false;
    queueMicrotask(() => {
      heard = true;
    });
  });
  for (const method of ['chart', 'spanChart']) {
    hold(method, { asked: () => fake.state.lateCharts && heard });
  }
  fake.release = (oldest = false) => {
    if (oldest) {
      held.shift()?.();
      return;
    }
    fake.state.lateReplies = false;
    fake.state.lateTabs = false;
    held.splice(0).reverse().forEach((answer) => answer());
  };
}
