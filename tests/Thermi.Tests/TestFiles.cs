using System.Text.Json.Nodes;
using Thermi.Core.Bridge;
using Thermi.Core.Frames;
using Thermi.Core.Processes;
using Thermi.Core.Sensors;

namespace Thermi.Tests;

/// <summary>
/// The files committed beside the tests beyond the single snapshots of <see cref="TestRecordings"/>: series recorded on
/// real PCs, and settings files as each version wrote them.
/// </summary>
internal static class TestFiles
{
    /// <summary>A series: one snapshot a second, one line each, as <c>thermi-sensors --dump --seconds</c> records it.</summary>
    public static IReadOnlyList<Snapshot> Series(string name) =>
        [.. Lines(name).Select(line => SnapshotJson.Read(line) ?? throw new InvalidOperationException($"{name} has a line that is not a valid snapshot."))];

    /// <summary>Presents, one a line, as <c>thermi-sensors --frames</c> records them.</summary>
    public static IReadOnlyList<Present> Presents(string name) =>
        [.. Lines(name).Select(line => PresentJson.Read(line) ?? throw new InvalidOperationException($"{name} has a line that is not a present."))];

    /// <summary>
    /// Two listings of the processes a second apart, as .NET read them on <paramref name="os"/>, cut to the programs the
    /// tests name, with every folder of a user's made one of the system's.
    /// </summary>
    public static RecordedProcesses Processes(HostOs os)
    {
        var file = os.ToString().ToLowerInvariant();
        var recorded = JsonNode.Parse(File.ReadAllText(TestRecordings.Path(Path.Combine("Processes", $"{file}.json"))))!;
        var processors = (int)recorded["processors"]!;
        ProcessListing Listing(string key)
        {
            return new([.. recorded[key]!.AsArray().Select(Listed)], processors);
        }

        return new RecordedProcesses(Listing("before"), Listing("after"), TimeSpan.FromSeconds((double)recorded["seconds"]!), os);
    }

    /// <summary>The repo's root, the folder above the test output that holds <c>thermi.slnx</c>, for the files the tests read in place.</summary>
    public static string Root { get; } = FindRoot();

    public static string Config(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Configs", name));

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "thermi.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("thermi.slnx not found above the test output folder.");
    }

    private static ListedProcess Listed(JsonNode? process) => new(
        (int)process!["id"]!,
        (int)process["parent"]!,
        (long)process["started"]!,
        (string)process["name"]!,
        (string?)process["path"],
        process["cpu"] is { } cpu ? TimeSpan.FromSeconds((double)cpu) : null,
        (long)process["memory"]!,
        (bool)process["yours"]! ? EndRight.Yours : EndRight.NotYours);

    private static string[] Lines(string name) =>
        File.ReadAllText(TestRecordings.Path(name)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>Two listings of the processes, read <see cref="Between"/> apart on <see cref="Os"/>.</summary>
internal sealed record RecordedProcesses(ProcessListing Before, ProcessListing After, TimeSpan Between, HostOs Os);
