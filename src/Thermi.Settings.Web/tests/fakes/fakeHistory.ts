import type { ChartView, GamesView, PureCall } from '../bridgeTypes';

// The history's calls, as the fake gives them: a span's chart, an item's games, the history's size and its clearing are
// C#'s to decide, from a history it recorded, so the fake asks the oracle for each, with the settings, sensors and language
// it holds and whether the page cleared the history, and keeps the last span asked and the last games with their answers
// for a test to read; a clear a test makes fail rejects, as one C# fails does. An export writes a file the page never
// reads, so the fake writes nothing, and answers what the test says C# answered. It runs in the page after the fake, so it
// may use nothing but types.
export function installFakeHistory(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const state = fake.state;
  const ask = async (method: PureCall['method'], args: unknown[]): Promise<unknown> => {
    const answer = await fake.answered(window.thermiPure?.({ method, args }));
    if (answer === undefined || 'missing' in answer) {
      throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
    }
    return answer.result;
  };

  bridge.spanChart = async (id, span) => {
    const chart = (await ask('spanChart', [id, span, state.settings, state.sensors, state.texts, state.historyCleared])) as ChartView | null;
    state.span = { ask: span, chart };
    return chart;
  };
  // The games' texts are C#'s, in the window's language; the sensors name none of them.
  bridge.games = async (id) => {
    const games = (await ask('games', [id, state.settings, state.texts, state.historyCleared])) as GamesView | null;
    state.games = games;
    return games;
  };
  bridge.historySize = async () => (await ask('historySize', [state.texts, state.historyCleared])) as string;
  // As C# tells the page once it cleared the history, so the card reads its size again.
  bridge.clearHistory = async () => {
    if (state.clearFails) {
      throw new Error('The history could not be cleared.');
    }
    const cleared = (await ask('clearHistory', [])) as boolean;
    fake.set({ historyCleared: state.historyCleared || cleared });
    return cleared;
  };
  bridge.exportSpan = async () => state.exportRefused;
}
