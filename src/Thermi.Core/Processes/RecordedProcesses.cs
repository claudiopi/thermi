using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Thermi.Core.Bridge;

namespace Thermi.Core.Processes;

/// <summary>
/// Two listings of the processes, read <see cref="Between"/> apart on <see cref="Os"/>: the file <c>thermi-cli
/// record-processes</c> writes for the tests, in the one shape the tests read back, so what is recorded is what they read.
/// </summary>
public sealed partial record RecordedProcesses(ProcessListing Before, ProcessListing After, TimeSpan Between, HostOs Os)
{
    // The file is read by people too, in a diff: a path keeps its plus signs and accents as written.
    private static readonly JsonWriterOptions Written = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The listings <paramref name="json"/> holds, as <see cref="Write"/> wrote them; it throws on any other text.</summary>
    public static RecordedProcesses Read(string json)
    {
        var recorded = JsonNode.Parse(json) ?? throw new JsonException("A recording of the processes is a JSON object.");
        var processors = (int)recorded["processors"]!;
        ProcessListing Listing(string key)
        {
            return new([.. recorded[key]!.AsArray().Select(Listed)], processors);
        }

        var os = (string)recorded["os"]! switch
        {
            "windows" => HostOs.Windows,
            "linux" => HostOs.Linux,
            "macos" => HostOs.MacOS,
            var other => throw new JsonException($"A recording of the processes names no OS thermi runs on: {other}."),
        };
        return new RecordedProcesses(Listing("before"), Listing("after"), Seconds((double)recorded["seconds"]!), os);
    }

    // Seconds read back as a double a hair off their ticks, which FromSeconds cuts to the tick below: the nearest tick keeps a
    // recording read and written again the same.
    private static TimeSpan Seconds(double seconds) => TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));

    /// <summary>
    /// The listings as JSON, each user's home folder in a path made the system's own account's, so a recording that goes
    /// into the repo names no person; the rest is kept as listed.
    /// </summary>
    public string Write()
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, Written))
        {
            json.WriteStartObject();
            json.WriteString("os", Os switch
            {
                HostOs.Windows => "windows",
                HostOs.Linux => "linux",
                HostOs.MacOS => "macos",
                _ => throw new InvalidOperationException($"No recording is made on {Os}."),
            });
            json.WriteNumber("processors", Before.Processors);
            json.WriteNumber("seconds", Between.TotalSeconds);
            WriteListing(json, "before", Before);
            WriteListing(json, "after", After);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private void WriteListing(Utf8JsonWriter json, string key, ProcessListing listing)
    {
        json.WriteStartArray(key);
        foreach (var process in listing.Processes)
        {
            json.WriteStartObject();
            json.WriteNumber("id", process.Id);
            json.WriteNumber("parent", process.Parent);
            json.WriteNumber("started", process.Started);
            json.WriteString("name", process.Name);
            json.WriteString("path", process.Path is { } path ? Homeless(path) : null);
            if (process.Cpu is { } cpu)
            {
                json.WriteNumber("cpu", cpu.TotalSeconds);
            }
            else
            {
                json.WriteNull("cpu");
            }

            json.WriteNumber("memory", process.Memory);
            json.WriteBoolean("yours", process.Right == EndRight.Yours);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // Any user's home, not only the recorder's, as another user's process lists its path too; the system's own account's
    // home is one every PC of the OS has, which names no one.
    private string Homeless(string path) => Os switch
    {
        HostOs.Windows => WindowsHome().Replace(path, @"${drive}\Windows\System32\config\systemprofile"),
        HostOs.Linux => LinuxHome().Replace(path, "/root"),
        HostOs.MacOS => MacHome().Replace(path, "/var/root"),
        _ => path,
    };

    private static ListedProcess Listed(JsonNode? process) => new(
        (int)process!["id"]!,
        (int)process["parent"]!,
        (long)process["started"]!,
        (string)process["name"]!,
        (string?)process["path"],
        process["cpu"] is { } cpu ? Seconds((double)cpu) : null,
        (long)process["memory"]!,
        (bool)process["yours"]! ? EndRight.Yours : EndRight.NotYours);

    [GeneratedRegex(@"^(?<drive>[A-Z]:)\\Users\\(?!(?:Public|Default)(?:\\|$))[^\\]+", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex WindowsHome();

    [GeneratedRegex("^/home/[^/]+", RegexOptions.None, 1000)]
    private static partial Regex LinuxHome();

    [GeneratedRegex("^(?:/System/Volumes/Data)?/Users/(?!Shared(?:/|$))[^/]+", RegexOptions.None, 1000)]
    private static partial Regex MacHome();
}
