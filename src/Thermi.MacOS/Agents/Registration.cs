using Thermi.MacOS.Cli.Agents;

namespace Thermi.MacOS.Agents;

/// <summary>
/// <c>thermi register</c>, which the app's first start and the cask run, and <c>thermi unregister</c>: they write thermi's
/// two LaunchAgents (<see cref="LaunchAgents"/>) and load them into the person's launchd domains, or take them out, with
/// <c>launchctl</c>, which works over SSH too, where <c>SMAppService</c> does not (docs/adr/0021-macos.md). It runs before
/// AppKit starts, so it needs no window server.
/// </summary>
internal static class Registration
{
    // launchd takes an agent out once its process ended, after bootout answers, so loading it again right after may be
    // refused for a moment.
    private const int Tries = 20;

    // How launchctl print starts the line of the program an agent runs.
    private const string ProgramLine = "program = ";

    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// What <c>thermi register [--open-at-login on|off]</c> or <c>thermi unregister</c> does with <paramref name="args"/>, or
    /// null for any other command; arguments that make no sense say why and exit with 2.
    /// </summary>
    public static async Task<int?> RunAsync(IReadOnlyList<string> args, TextWriter error, TimeProvider time, CancellationToken cancel)
    {
        switch (args)
        {
            case ["register"]:
                return await RegisterAsync(KeptOpenAtLogin, error, time, cancel);
            case ["register", "--open-at-login", "on"]:
                return await RegisterAsync(openAtLogin: true, error, time, cancel);
            case ["register", "--open-at-login", "off"]:
                return await RegisterAsync(openAtLogin: false, error, time, cancel);
            case ["unregister"]:
                return await UnregisterAsync(error, time, cancel);
            case ["register" or "unregister", ..]:
                await error.WriteLineAsync("Usage: thermi register [--open-at-login on|off], or thermi unregister.");
                return 2;
            default:
                return null;
        }
    }

    /// <summary>Open at login as the person left it, even across an unregister, and on where it was never registered.</summary>
    public static bool KeptOpenAtLogin => LaunchAgents.Registered ? LaunchAgents.OpensAtLogin() : !LaunchAgents.KeptOff;

    /// <summary>
    /// Writes both agents where they are missing or differ, and loads each that launchd does not hold, holds from a plist
    /// this call rewrote, or holds running another program than its plist says, with 1 where launchd refused the
    /// service's. Agents already written and loaded it leaves alone: macOS's Background Task Management tells the person
    /// again that thermi runs in the background on each change. A Mac reached over SSH with no one at its screen has no
    /// graphical session to load the overlay's agent into, which then loads at the next login; launchd may refuse it
    /// otherwise too: it says what launchd said, and registers all the same.
    /// </summary>
    public static async Task<int> RegisterAsync(bool openAtLogin, TextWriter error, TimeProvider time, CancellationToken cancel)
    {
        var (serviceWritten, overlayWritten) = LaunchAgents.WriteBoth(openAtLogin);
        LaunchAgents.ForgetKeptOff();
        if (await LoadAsync(Launchctl.UserDomain, LaunchAgents.ServiceLabel, serviceWritten, time, cancel) is { } service)
        {
            await error.WriteLineAsync($"launchd did not load thermi's sensor service: {service}");
            return 1;
        }

        if (await LoadAsync(Launchctl.GuiDomain, LaunchAgents.OverlayLabel, overlayWritten, time, cancel) is { } overlay)
        {
            await error.WriteLineAsync($"launchd did not load thermi's overlay into a desktop now, so it starts at the next login: {overlay}");
        }

        return 0;
    }

    // Both agents out of launchd and their plists away, once their processes ended, and every other process of thermi's
    // ended too, a window opened from the Finder among them; the person's settings stay, and Open at login off with them.
    private static async Task<int> UnregisterAsync(TextWriter error, TimeProvider time, CancellationToken cancel)
    {
        LaunchAgents.KeepOff();
        foreach (var (domain, label) in new[] { (Launchctl.GuiDomain, LaunchAgents.OverlayLabel), (Launchctl.UserDomain, LaunchAgents.ServiceLabel) })
        {
            await Launchctl.RunAsync(["bootout", $"{domain}/{label}"], cancel);
            for (var tried = 0; tried < Tries && await Launchctl.HoldsAsync($"{domain}/{label}", cancel); tried++)
            {
                await Task.Delay(Retry, time, cancel);
            }

            File.Delete(LaunchAgents.PlistOf(label));
        }

        if (await Running.EndOthersAsync(time, cancel) is > 0 and var killed)
        {
            await error.WriteLineAsync($"thermi killed {killed} of its processes, still running {Running.Patience.TotalSeconds:0} s after it asked.");
        }

        return 0;
    }

    // What launchd said when it did not load the agent, or null when it did or already held it as its plist says; one
    // loaded from another plist, an earlier register's or one Open at login rewrote, goes first.
    private static async Task<string?> LoadAsync(string domain, string label, bool rewritten, TimeProvider time, CancellationToken cancel)
    {
        var (loaded, printed) = await Launchctl.RunAsync(["print", $"{domain}/{label}"], cancel);
        if (loaded == 0 && !rewritten && ProgramOf(printed) == LaunchAgents.ProgramOf(label))
        {
            return null;
        }

        if (loaded == 0)
        {
            await Launchctl.RunAsync(["bootout", $"{domain}/{label}"], cancel);
        }

        var said = "";
        for (var tried = 0; tried < Tries; tried++)
        {
            (var exit, said) = await Launchctl.RunAsync(["bootstrap", domain, LaunchAgents.PlistOf(label)], cancel);
            if (exit == 0)
            {
                return null;
            }

            if (loaded != 0)
            {
                break;
            }

            await Task.Delay(Retry, time, cancel);
        }

        return said.Trim();
    }

    // The program launchd runs for an agent, as launchctl print says it.
    private static string? ProgramOf(string printed) =>
        printed.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.StartsWith(ProgramLine, StringComparison.Ordinal))?[ProgramLine.Length..];
}
