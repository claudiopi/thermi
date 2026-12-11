import type { OracleCall } from '../bridgeTypes';

// The fans' calls, as the fake gives them: what the fans show and each change of them are the service's and C#'s to
// decide, so the fake asks the oracle for each; they change no settings, look or undo step, so it keeps none of those.
// It runs in the page after the fake, so it may use nothing but types.
export function installFakeFans(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  // As the real bridge's wire, a missing argument goes as null; a call the oracle lacks rejects, as one C# fails.
  const oracle = async <T>(method: OracleCall['method'], ...args: unknown[]): Promise<T> => {
    const answer = await fake.answered(window.thermiOracle?.({ method, args: args.map((arg) => arg ?? null) }));
    if (answer === undefined || answer === null || 'missing' in answer) {
      throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
    }
    if (answer.error !== undefined) {
      throw new Error(answer.error);
    }
    return answer.result as T;
  };

  bridge.fans = async () => {
    fake.state.fansRead += 1;
    return oracle('fans');
  };
  bridge.setFan = async (fan, choice) => {
    fake.state.fansSet += 1;
    return oracle('setFan', fan, choice);
  };
  bridge.markPump = async (fan) => oracle('markPump', fan);
  bridge.agreeFan = async (fan) => oracle('agreeFan', fan);
  bridge.giveFansBack = async () => oracle('giveFansBack');
  bridge.switchFans = async (change) => oracle('switchFans', change);
}
