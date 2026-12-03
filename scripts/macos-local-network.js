// macOS asks once whether the CI runner's agent, whose processes the job's are, may reach the local network: a dialog in
// the middle of the screen that takes the keyboard and every click on it, which the macOS tests' keys and presses then
// miss. This answers Don't Allow as it shows, which macOS keeps for the agent, and says when; with no wait, it fails if
// the dialog is on the screen.
//
// osascript -l JavaScript scripts/macos-local-network.js <seconds to wait for the dialog>
function run(argv) {
  const wait = Number(argv[0] ?? 0);
  const events = Application('System Events');

  // The Don't Allow button of a window that asks about the local network, of any process, or null.
  const asking = () => {
    for (const process of events.processes()) {
      let windows = [];
      try { windows = process.windows(); } catch (e) { continue; }
      for (const window of windows) {
        try {
          if (!/local network/i.test(window.staticTexts.value().join(' '))) { continue; }
          const button = window.buttons().find(each => /^Don.t Allow$/.test(each.name()));
          if (button) { return button; }
        } catch (e) { }
      }
    }
    return null;
  };

  let answered = false;
  for (let second = 0; second < wait; second++) {
    const button = asking();
    if (button) {
      button.click();
      answered = true;
      console.log(`${new Date().toISOString()} answered Don't Allow to the local network's question.`);
    } else if (answered) {
      break;
    }
    delay(1);
  }

  if (asking()) {
    throw new Error('macOS asks whether the runner may reach the local network, in a dialog that takes the keys and clicks.');
  }

  return answered ? 'Answered Don\'t Allow to the local network\'s question.' : 'macOS asked nothing about the local network.';
}
