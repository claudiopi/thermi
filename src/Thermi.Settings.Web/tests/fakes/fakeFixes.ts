// The fixes the page offers that change the desktop, as the fake gives them: GNOME's extension, a Mac's two and the overlay's
// start, each answered as the test says C# answered. It runs in the page after the fake, so it may use nothing but types.
export function installFakeFixes(): void {
  const fake = window.thermiFake;
  const bridge = window.thermi;
  if (fake === undefined || bridge === undefined) {
    throw new Error('The fake bridge is not installed.');
  }
  const state = fake.state;
  const changed = (): void => fake.set({});

  // An extension of another version takes the Shell's update only at the next sign-in, so it stays as it was, as does one
  // the Shell has yet to read, whose fix asks GNOME to sign out.
  bridge.installExtension = async () => {
    if (state.extensionAnswer === 'refused') {
      return false;
    }
    state.signOuts += state.extension === 'next-sign-in' ? 1 : 0;
    state.extension = state.extension === 'other-version' || state.extension === 'next-sign-in' ? state.extension : 'enabled';
    changed();
    return true;
  };

  // A Mac's fixes: thermi-cli linked onto the PATH, and the notifications' switch opened, which only the person turns on.
  bridge.fix = async (fix) => {
    if (fix === 'add-cli-to-path' && state.cliAnswer !== 'done') {
      return state.cliAnswer;
    }
    state.cliOnPath ||= fix === 'add-cli-to-path';
    state.noticeSettings += fix === 'turn-notices-on' ? 1 : 0;
    changed();
    return 'done';
  };

  bridge.startOverlay = async () => {
    if (state.overlayAnswer === 'refused') {
      return false;
    }
    state.overlayRunning = true;
    changed();
    return true;
  };
}
