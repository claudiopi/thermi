using System.Globalization;
using System.Xml.Linq;
using Thermi.MacOS.Cli.Agents;

namespace Thermi.MacOS.Tests.Desktop;

/// <summary>
/// The person's launchd, as a session made for tests uses it: thermi's two agents by their labels, what launchd says of
/// each, and the service as an agent of the test's own, the one <c>thermi register</c> writes but reading a recording, in
/// the session's home, so the session takes it out of launchd when it ends.
/// </summary>
internal static class Launchd
{
    public const string ServiceLabel = LaunchAgents.ServiceLabel;

    public const string OverlayLabel = LaunchAgents.OverlayLabel;

    /// <summary>
    /// What <c>launchctl print</c> says of <paramref name="label"/> in <paramref name="domain"/>, or null when launchd has no
    /// such agent there.
    /// </summary>
    public static async Task<string?> PrintAsync(OwnSession session, string domain, string label, CancellationToken cancel)
    {
        var printed = await session.RunAsync("launchctl", ["print", $"{domain}/{label}"], cancel: cancel).ConfigureAwait(false);
        return printed.Exit == 0 ? printed.Out : null;
    }

    /// <summary>
    /// The pid of the process launchd runs for <paramref name="label"/> in the person's graphical session, once it is one
    /// other than <paramref name="other"/>, within a line's bound.
    /// </summary>
    public static async Task<int> PidAsync(OwnSession session, string label, int other, CancellationToken cancel)
    {
        var (gui, _) = await session.DomainsAsync(cancel).ConfigureAwait(false);
        // launchd tells no one when it starts an agent's process, so the shell looks every tenth of a second, for a line's bound.
        var look = $"p=$(launchctl print {gui}/{label} 2>/dev/null | sed -n 's/^[[:space:]]*pid = //p'); [ -n \"$p\" ] && [ \"$p\" != {other} ]";
        string[] wait = ["-c", $"for i in $(seq {Bound.LineSeconds}0); do {look} && echo $p && exit 0; sleep 0.1; done; exit 1"];
        var ran = await session.RunAsync("/bin/sh", wait, cancel: cancel).ConfigureAwait(false);
        return ran.Exit == 0
            ? int.Parse(ran.Out.Trim(), CultureInfo.InvariantCulture)
            : throw new TimeoutException($"launchd ran no {label} but {other} in {Bound.Line.TotalSeconds:0} s.");
    }

    /// <summary>
    /// Once launchd runs no process for <paramref name="label"/> in <paramref name="domain"/>, within a line's bound: it
    /// tells as soon as the process ended, where .NET may notice a process it did not start only some seconds later.
    /// </summary>
    public static async Task EndedAsync(OwnSession session, string domain, string label, CancellationToken cancel)
    {
        // launchd tells no one when an agent's process ends, so the shell looks every tenth of a second, for a line's bound.
        var runs = $"launchctl print {domain}/{label} 2>/dev/null | grep -q '^[[:space:]]*pid = '";
        string[] wait = ["-c", $"for i in $(seq {Bound.LineSeconds}0); do {runs} || exit 0; sleep 0.1; done; exit 1"];
        if ((await session.RunAsync("/bin/sh", wait, cancel: cancel).ConfigureAwait(false)).Exit != 0)
        {
            throw new TimeoutException($"launchd still ran {label} after {Bound.Line.TotalSeconds:0} s.");
        }
    }

    /// <summary>
    /// The service as an agent of the session's home, as <c>thermi register</c> writes it, of the background session and
    /// throttled as one, but replaying <paramref name="recording"/>, loaded where <c>thermi register</c> loads it.
    /// </summary>
    public static async Task LoadServiceAsync(OwnSession session, string recording, CancellationToken cancel)
    {
        var plist = Path.Combine(session.Home, "Library", "LaunchAgents", $"{ServiceLabel}.plist");
        Directory.CreateDirectory(Path.GetDirectoryName(plist)!);
        var agent = LaunchAgents.ServicePlist(Built.Program("thermi-sensors"), session.Socket);
        var entries = agent.Root!.Element("dict")!;
        ValueOf(entries, "ProgramArguments").Add(new XElement("string", "--replay"), new XElement("string", Built.Recording(recording)));
        // launchd starts an agent with none of the session's environment, and the build's programs need .NET, which a Mac
        // may hold where only DOTNET_ROOT says.
        if (session.Variables.TryGetValue("DOTNET_ROOT", out var dotnet))
        {
            entries.Add(new XElement("key", "EnvironmentVariables"), new XElement("dict", new XElement("key", "DOTNET_ROOT"), new XElement("string", dotnet)));
        }

        // What it says on stderr reaches no one but the folder kept for a person to see, where one is.
        if (Screen.KeptPath("thermi-sensors-stderr") is { } stderr)
        {
            entries.Add(new XElement("key", "StandardErrorPath"), new XElement("string", stderr));
        }

        await using (var file = File.Create(plist))
        {
            await agent.SaveAsync(file, SaveOptions.None, cancel).ConfigureAwait(false);
        }

        var (_, user) = await session.DomainsAsync(cancel).ConfigureAwait(false);
        var loaded = await session.RunAsync("launchctl", ["bootstrap", user, plist], cancel: cancel).ConfigureAwait(false);
        if (loaded.Exit != 0)
        {
            throw new InvalidOperationException($"launchd did not load the service: {loaded.Error}");
        }
    }

    /// <summary>
    /// The service taken out of launchd, as the person stops a LaunchAgent: a signal would end its process alone, which
    /// launchd starts again at its socket's next client.
    /// </summary>
    public static async Task StopServiceAsync(OwnSession session, CancellationToken cancel)
    {
        var (_, user) = await session.DomainsAsync(cancel).ConfigureAwait(false);
        var stopped = await session.RunAsync("launchctl", ["bootout", $"{user}/{ServiceLabel}"], cancel: cancel).ConfigureAwait(false);
        if (stopped.Exit != 0)
        {
            throw new InvalidOperationException($"launchd did not stop the service: {stopped.Error}");
        }
    }

    // A plist's value of a key of its dictionary, the element after the key's.
    private static XElement ValueOf(XElement dictionary, string key) =>
        dictionary.Elements("key").First(named => named.Value == key).ElementsAfterSelf().First();
}
