import type { AutoUpdates, DesktopAnswer, HotkeyRole, WindowStatus } from '../bridgeTypes';

// The C# side's window status, About and the AI agents section, as the fake gives them. What Core decides of the desktop,
// the fixes it offers, its caption and the words it says them in, is Core's answer, which the fake asks the oracle for; the
// rest Core decides for real and tests, and the fake follows its rules in rough form, only so the page has something true
// to show. The hotkeys and undo are the real bridge's answers, which the fake replays. It runs in the page after the fake's
// other parts, so it may use nothing but types.
export function installFakeWindow(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const state = fake.state;
  const say = (key: string, ...blanks: string[]): string =>
    (state.texts[key] ?? key).replace(/\{(\d+)\}/g, (blank, index: string) => blanks[Number(index)] ?? blank);
  const roles: HotkeyRole[] = ['toggle', 'nextStyle', 'clickThrough', 'resetMinMax'];

  const showsMinOrMax = (): boolean => state.settings.overlays.some((overlay) => overlay.items.some((item) => item.stat === 'min' || item.stat === 'max'));
  const cpuReadsZero = (): boolean =>
    state.sensors.some(
      (sensor) => sensor.hardwareType === 'Cpu' && ['Temperature', 'Power', 'Clock'].includes(sensor.type) && sensor.value === 0,
    );
  const framesLate = async (): Promise<void> => {
    for (let frame = 0; frame < 10; frame += 1) {
      await new Promise((done) => requestAnimationFrame(done));
    }
  };
  const desktop = async (): Promise<DesktopAnswer> => {
    const said = { os: state.os, accent: state.accent, extension: state.extension, contrast: state.contrast, bar: state.bar, maximized: state.maximized };
    const ask = async (): Promise<{ result: unknown } | { missing: string } | undefined> =>
      window.thermiPure?.({ method: 'desktop', args: [said, state.texts] });
    const answer = await fake.answered(state.lateDesktop ? framesLate().then(ask) : ask());
    if (answer === undefined || 'missing' in answer) {
      throw new Error(`The oracle has no answer: ${answer?.missing ?? 'it is not installed'}.`);
    }
    return answer.result as DesktopAnswer;
  };
  const status = async (): Promise<WindowStatus> => {
    const { offersDriver, os, accent, extension, contrast, bar, caption } = await desktop();
    return {
      overlay: state.overlayRunning,
      driver: offersDriver && state.service !== 'stopped' && cpuReadsZero(),
      os,
      // The bridge leaves a null out of what it writes.
      accent: accent ?? null,
      contrast,
      caption: caption ?? null,
      bar,
      extension: extension ?? null,
      hotkeys: roles.filter(
        (role) =>
          state.settings.hotkeys?.[role] !== undefined ||
          (role === 'nextStyle' ? Object.keys(state.looks).length > 0 : role !== 'resetMinMax' || showsMinOrMax()),
      ),
      failed: [],
      hotkeysRefused: false,
      problem: state.problem === null ? null : say('ConfigProblemText.AtLine', '12', 'a comma is missing after "size": 1'),
      lightTaskbar: false,
      forEveryone: false,
      startElevates: os === 'windows',
      cliOnPath: state.cliOnPath,
      notices: state.notices,
      restart: state.updateReady,
    };
  };

  bridge.status = status;
  bridge.texts = async () => ({ ...state.texts, ...(await desktop()).words });
  bridge.about = async () => ({
    version: '0.6.0',
    languages: state.languages,
    windows: state.languages[0]?.name ?? '',
    updates: !state.autoUpdates.on
      ? say('WindowText.UpdatesOffAtInstall')
      : state.released !== null
        ? say('WindowText.UpdatesReleased', state.released)
        : 'Up to date',
    restart: state.updateReady,
    repository: state.repository,
    release: state.autoUpdates.on && state.released !== null,
    autoUpdates: structuredClone(state.autoUpdates),
  });
  // The switch begun, which closes the window, only while a version waits, as C# checks it again.
  bridge.restartToUpdate = async (at) => {
    if (state.updateReady) {
      state.restarts.push(at);
    }
  };
  // The OS's prompt answers as the test set it, and a change made is what the OS then holds, which C# reads back; whether
  // the switch may change, and the channel's row that follows from it, are Core's, which the test sets in the state. Off,
  // C# answers the channel locked by the switch; on again, the channel as it was before.
  let channelOn: AutoUpdates['channel'] = null;
  bridge.setAutoUpdates = async (on) => {
    state.updatesAsked.push({ call: 'setAutoUpdates', to: on });
    const { channel } = state.autoUpdates;
    if (state.updatesAnswer === 'done') {
      const turned = channel === null ? null : on ? (channelOn ?? channel) : { ...channel, lock: 'switch-off' as const };
      channelOn = on ? null : channel;
      state.autoUpdates = { ...state.autoUpdates, on, channel: turned };
    }
    return state.updatesAnswer;
  };
  bridge.setUpdateChannel = async (beta) => {
    state.updatesAsked.push({ call: 'setUpdateChannel', to: beta });
    if (state.updatesAnswer === 'done' && state.autoUpdates.channel !== null) {
      state.autoUpdates = { ...state.autoUpdates, channel: { ...state.autoUpdates.channel, beta } };
    }
    return state.updatesAnswer;
  };
  bridge.open = async (what) => {
    state.opened.push(what);
  };
  bridge.agents = async () => state.agents;
  // What a copy button copied is what Windows' clipboard then holds, unless another app holds it.
  bridge.copy = async (copied) => {
    if (state.clipboard === null) {
      return false;
    }
    state.clipboard = copied;
    return true;
  };
}
