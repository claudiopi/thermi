using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Thermi.Cli.Reports;

/// <summary>
/// thermi's entries among the journal's, as lines a person reads: each of thermi's units, the services' and the person's
/// overlay's, or of systemd about them, or of a process of thermi's, its time, unit, process, priority and message. What
/// names the PC in an entry's fields, its host, machine and boot, is left out.
/// </summary>
internal static class JournalLines
{
    /// <summary>The groups whose members read the system's journal, which holds the services' lines.</summary>
    public static IReadOnlyList<string> Groups { get; } = ["systemd-journal", "adm", "wheel"];

    /// <summary>thermi's units: the sensor service and its socket, and the person's overlay under either name it has had.</summary>
    public static IReadOnlyList<string> Units { get; } = ["thermi-sensors.service", "thermi-sensors.socket", "thermi.service", "thermi-overlay.service"];

    /// <summary>thermi's executables, as the kernel names their processes and coredumpctl their cores.</summary>
    public static IReadOnlyList<string> Programs { get; } = ["thermi", "thermi-sensors"];

    private static readonly string[] UnitFields = ["_SYSTEMD_UNIT", "_SYSTEMD_USER_UNIT", "UNIT", "USER_UNIT"];

    private static readonly string[] Priorities = ["emerg", "alert", "crit", "err", "warning", "notice", "info", "debug"];

    /// <summary>
    /// thermi's entries among <paramref name="lines"/>, as <c>journalctl -o json</c> writes them, from <paramref name="since"/>
    /// on, in time's order, as the system's journal and the person's are read one after the other.
    /// </summary>
    public static string Of(IEnumerable<string> lines, DateTimeOffset since)
    {
        var text = new StringBuilder();
        foreach (var entry in lines.Select(Entry).OfType<Line>().Where(entry => entry.At >= since).OrderBy(entry => entry.At))
        {
            text.Append(
                CultureInfo.InvariantCulture, $"{entry.At:yyyy-MM-ddTHH:mm:ss.ffffffZ} {entry.From}[{entry.Pid}] {entry.Priority}: {entry.Said}\n");
        }

        return text.ToString();
    }

    private sealed record Line(DateTimeOffset At, string From, string Pid, string Priority, string Said);

    // An entry of thermi's, or null for another's or a line that is no entry.
    private static Line? Entry(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var fields = json.RootElement;
            var unit = UnitFields.Select(field => Field(fields, field)).FirstOrDefault(value => value is not null && Units.Contains(value));
            var program = Field(fields, "_COMM");
            if ((unit is null && !Programs.Contains(program)) || !long.TryParse(Field(fields, "__REALTIME_TIMESTAMP"), out var micros))
            {
                return null;
            }

            var priority = int.TryParse(Field(fields, "PRIORITY"), out var level) && level is >= 0 and < 8 ? Priorities[level] : "info";
            var message = Message(fields).TrimEnd('\n').ReplaceLineEndings("\n    ");
            return new Line(DateTimeOffset.UnixEpoch.AddTicks(micros * 10), unit ?? program!, Field(fields, "_PID") ?? "?", priority, message);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Field(JsonElement fields, string name) =>
        fields.ValueKind == JsonValueKind.Object && fields.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // journalctl writes a message that is not valid UTF-8 as an array of its bytes.
    private static string Message(JsonElement fields)
    {
        if (!fields.TryGetProperty("MESSAGE", out var message))
        {
            return "";
        }

        return message.ValueKind == JsonValueKind.Array
            ? Encoding.UTF8.GetString([.. message.EnumerateArray()
                .Select(each => each.ValueKind == JsonValueKind.Number && each.TryGetByte(out var one) ? one : (byte)'?')])
            : Field(fields, "MESSAGE") ?? "";
    }
}
