using Thermi.Cli.Agents;

namespace Thermi.MacOS.Cli.Agents;

/// <summary>
/// Open at login, as <c>start-with-windows</c> and the settings window set it: on while the overlay's agent opens at login
/// and launchd holds it. Only the person loads the overlay's agent again, in Login Items or with <c>thermi register</c>, and
/// nothing installs an agent where thermi was never registered: each refuses with why, and an off is kept.
/// </summary>
internal sealed class OpenAtLogin : IStartAtSignIn
{
    public async Task<bool> OnAsync(CancellationToken cancel) => LaunchAgents.OpensAtLogin() && !await LaunchAgents.UnloadedAsync(cancel);

    public async Task SetAsync(bool on, CancellationToken cancel)
    {
        if (!LaunchAgents.Registered)
        {
            if (on)
            {
                throw new IOException("thermi is not registered for this person: ask them to open thermi once, which registers it.");
            }

            return;
        }

        if (on && await LaunchAgents.UnloadedAsync(cancel))
        {
            throw new IOException(
                "launchd holds no agent of thermi's overlay in the session signed in at the screen: thermi is off under Allow in the "
                + "Background in System Settings, General, Login Items & Extensions, or its agent was not loaded since it was registered. "
                + "Ask the person to allow thermi there, or to run /Applications/thermi.app/Contents/MacOS/thermi register in a Terminal "
                + "on the Mac's screen.");
        }

        LaunchAgents.SetOpenAtLogin(on);
    }
}
