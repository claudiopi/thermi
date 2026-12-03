using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Thermi.Client;

/// <summary>
/// thermi's sensors as typed values, read by starting <c>thermi-cli</c>, found on <c>PATH</c> or where thermi installs it, with
/// the contract's schema 1. It installs nothing: without thermi a call fails with a <see cref="ThermiException"/> that says
/// so and how to install it; with its service not installed, <see cref="StatusAsync"/> lists that problem and a read fails why.
/// </summary>
public sealed class ThermiClient
{
#pragma warning disable S1075 // thermi's own releases, the one page a person who has no thermi yet installs it from.
    public const string InstallUrl = "https://github.com/claudiopi/thermi/releases";
#pragma warning restore S1075

    private static readonly string Cli = OperatingSystem.IsWindows() ? "thermi-cli.exe" : "thermi-cli";

    // Where Linux's packages put thermi-cli.
    internal const string LinuxInstall = "/usr/bin";

    /// <summary>Where Homebrew's cask links <c>thermi-cli</c> on a Mac with Apple silicon, which the SDK looks in.</summary>
    public const string HomebrewInstall = "/opt/homebrew/bin";

    /// <summary>Where thermi's settings window links <c>thermi-cli</c> on a Mac, for an app from the .dmg, which the SDK looks in.</summary>
    public const string LinkedInstall = "/usr/local/bin";

    private readonly Func<string?> _find;
    private readonly ICli _cli;

    /// <summary>A client of the <c>thermi-cli</c> on <c>PATH</c>, or else where an install for everyone or for one person puts it.</summary>
    public ThermiClient()
        : this(Locate, ProcessCli.Instance)
    {
    }

    public ThermiClient(string path)
        : this(() => File.Exists(path) ? path : null, ProcessCli.Instance)
    {
    }

    internal ThermiClient(Func<string?> find, ICli cli)
    {
        _find = find;
        _cli = cli;
    }

    /// <summary>Whether the sensors read, an overlay runs, and each problem with what a person does about it.</summary>
    public Task<ThermiStatus> StatusAsync(CancellationToken cancel = default) => RunAsync(["status"], ThermiJson.Default.ThermiStatus, cancel);

    /// <summary>
    /// Metrics as <c>cpu.temperature</c>, sensor ids and items as <c>item:&lt;id&gt;</c>, every metric and item but network
    /// addresses when none are given; with <paramref name="seconds"/> past 1, sampled once a second, with each value's minimum, maximum and average.
    /// </summary>
    public Task<ThermiReading> ReadAsync(IEnumerable<string>? ids = null, int seconds = 1, CancellationToken cancel = default) =>
        RunAsync(["read", .. ids ?? [], "--seconds", seconds.ToString(CultureInfo.InvariantCulture)], ThermiJson.Default.ThermiReading, cancel);

    /// <summary>Every sensor the service reads, by device, or those <paramref name="search"/> finds, of the types given.</summary>
    public Task<ThermiSensors> SensorsAsync(string? search = null, IEnumerable<string>? types = null, CancellationToken cancel = default) =>
        RunAsync(
            ["sensors", .. search is null ? Array.Empty<string>() : ["--search", search], .. (types ?? []).SelectMany(type => new[] { "--type", type })],
            ThermiJson.Default.ThermiSensors,
            cancel);

    /// <summary>A read once a second until <paramref name="cancel"/>, which ends the watch; one that stops otherwise throws why.</summary>
    public async IAsyncEnumerable<ThermiReading> WatchAsync(IEnumerable<string>? ids = null, [EnumeratorCancellation] CancellationToken cancel = default)
    {
        CliEnd? end = null;
        await foreach (var line in _cli.LinesAsync(Found(), Args(["watch", .. ids ?? []]), ended => end = ended, cancel).ConfigureAwait(false))
        {
            yield return Parse(line, ThermiJson.Default.ThermiReading);
        }

        if (end is { Exit: not 0 } failed && !cancel.IsCancellationRequested)
        {
            throw Failed(failed);
        }
    }

    internal static T Parse<T>(string json, JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type) ?? throw new ThermiException("thermi-cli answered nothing.", exitCode: 0);
        }
        catch (JsonException ex)
        {
            throw new ThermiException($"thermi-cli answered what is not its contract's JSON: {ex.Message}", exitCode: 0, ex);
        }
    }

    private async Task<T> RunAsync<T>(IReadOnlyList<string> args, JsonTypeInfo<T> type, CancellationToken cancel)
    {
        var end = await _cli.RunAsync(Found(), Args(args), cancel).ConfigureAwait(false);
        return end.Exit == 0 ? Parse(end.Out, type) : throw Failed(end);
    }

    private static string[] Args(IReadOnlyList<string> args) => [.. args, "--schema", "1"];

    private string Found() => _find() ?? throw new ThermiException(
        $"thermi is not installed: {Cli} is neither on PATH nor where thermi installs it. Install thermi from {InstallUrl}; its sensors alone are enough.",
        exitCode: -1);

    // thermi-cli says on stderr why it did not finish, and how a person fixes it when they must, as a service not installed.
    private static ThermiException Failed(CliEnd end) =>
        new(end.Error.Trim() is { Length: > 0 } said ? said : $"thermi-cli ended with {end.Exit}.", end.Exit);

    private static string? Locate() => OnPathOr(
        Environment.GetEnvironmentVariable("PATH"),
        InstallsOn(
            OperatingSystem.IsWindows() ? CliHost.Windows : OperatingSystem.IsMacOS() ? CliHost.MacOS : CliHost.Linux,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));

    /// <summary>
    /// Where thermi's installs put thermi-cli: on Windows, an install for everyone under <paramref name="programFiles"/>,
    /// then one for one person alone under <paramref name="localAppData"/>; on Linux, the packages' <c>/usr/bin</c>, which
    /// a login shell's PATH holds and a service's or an editor's may not; on a Mac, which a program started from the Dock or
    /// by launchd gives no PATH to, the app itself, in Applications or in the <paramref name="home"/>'s own, then the links
    /// Homebrew's cask and the window's fix make: Homebrew's folder is its installer's to write, who may be another
    /// account, so its thermi-cli comes only after the app's.
    /// </summary>
    internal static string[] InstallsOn(CliHost host, string programFiles, string localAppData, string home) => host switch
    {
        CliHost.Windows => [Path.Combine(programFiles, "thermi"), Path.Combine(localAppData, "Programs", "thermi")],
        CliHost.MacOS => [AppPrograms("/Applications"), AppPrograms(Path.Combine(home, "Applications")), HomebrewInstall, LinkedInstall],
        CliHost.Linux => [LinuxInstall],
        _ => throw new ArgumentOutOfRangeException(nameof(host), host, "Unknown OS."),
    };

    // thermi, thermi-cli and thermi-sensors sit side by side in the app.
    private static string AppPrograms(string applications) => Path.Combine(applications, "thermi.app", "Contents", "MacOS");

    /// <summary>thermi-cli on <paramref name="path"/>, else in the first of <paramref name="installs"/> that holds it.</summary>
    internal static string? OnPathOr(string? path, params string[] installs) =>
        (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(installs)
            .Select(folder => Path.Combine(folder, Cli))
            .FirstOrDefault(File.Exists);
}

/// <summary>The OS whose installs <see cref="ThermiClient"/> looks in for <c>thermi-cli</c>.</summary>
internal enum CliHost
{
    Windows,
    Linux,
    MacOS,
}

/// <summary>
/// Why a call did not answer, in <c>thermi-cli</c>'s words when it ran: <see cref="ExitCode"/> is its exit code, 2 for bad
/// arguments, 3 for a service unreachable, stopped, stale or not installed, or -1 when it could not be found or started.
/// </summary>
public sealed class ThermiException(string message, int exitCode, Exception? inner = null) : Exception(message, inner)
{
    public int ExitCode => exitCode;
}
