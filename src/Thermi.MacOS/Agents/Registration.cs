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
                return await UnregisterAsync(time, cancel);
            case ["register" or "unregister", ..]:
                await error.WriteLineAsync("Usage: thermi register [--open-at-login on|off], or thermi unregister.");
                return 2;
            default:
                return null;
        }
    }

    /// <summary>Open at login as the person left it, and on where the overlay's agent was never registered.</summary>
    public static bool KeptOpenAtLogin => !LaunchAgents.Registered || LaunchAgents.OpensAtLogin();

    /// <summary>
    /// Writes both agents and loads them, with 1 where launchd refused the service's. A Mac reached over SSH with no one at
    /// its screen has no graphical session to load the overlay's agent into, which then loads at the next login; launchd may
    /// refuse it otherwise too: it says what launchd said, and registers all the same.
    /// </summary>
    public static async Task<int> RegisterAsync(bool openAtLogin, TextWriter error, TimeProvider time, CancellationToken cancel)
    {
        LaunchAgents.WriteBoth(openAtLogin);
        if (await LoadAsync(Launchctl.UserDomain, LaunchAgents.ServiceLabel, time, cancel) is { } service)
        {
            await error.WriteLineAsync($"launchd did not load thermi's sensor service: {service}");
            return 1;
        }

        if (await LoadAsync(Launchctl.GuiDomain, LaunchAgents.OverlayLabel, time, cancel) is { } overlay)
        {
            await error.WriteLineAsync($"launchd did not load thermi's overlay into a desktop now, so it starts at the next login: {overlay}");
        }

        return 0;
    }

    // Both agents out of launchd and their plists away, once their processes ended; the person's settings stay.
    private static async Task<int> UnregisterAsync(TimeProvider time, CancellationToken cancel)
    {
        foreach (var (domain, label) in new[] { (Launchctl.GuiDomain, LaunchAgents.OverlayLabel), (Launchctl.UserDomain, LaunchAgents.ServiceLabel) })
        {
            await Launchctl.RunAsync(["bootout", $"{domain}/{label}"], cancel);
            for (var tried = 0; tried < Tries && await Launchctl.HoldsAsync($"{domain}/{label}", cancel); tried++)
            {
                await Task.Delay(Retry, time, cancel);
            }

            File.Delete(LaunchAgents.PlistOf(label));
        }

        return 0;
    }

    // What launchd said when it did not load the agent, or null when it did; one an earlier register loaded goes first.
    private static async Task<string?> LoadAsync(string domain, string label, TimeProvider time, CancellationToken cancel)
    {
        var (loaded, _) = await Launchctl.RunAsync(["print", $"{domain}/{label}"], cancel);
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
}
