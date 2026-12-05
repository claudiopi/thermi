using Thermi.Core.Sensors;
using Thermi.Core.Settings;

namespace Thermi.Core.Agents;

/// <summary>
/// What <c>thermi-cli</c> answers, the contract other programs read (<c>docs/adr/0013-agents-cli-and-mcp.md</c>): each
/// answer says its schema, <see cref="Current"/> today, fields are only ever added to one, and a value reads in a fixed unit per type,
/// a temperature in °C whatever the overlay shows.
/// </summary>
public static class AgentSchema
{
    public const int Current = 1;
}

/// <summary>What an id read names: one of the overlay's metrics, a sensor of the service, or an item of the settings.</summary>
public enum ValueSource
{
    Metric,
    Sensor,
    Item,
}

/// <summary>
/// One value read: <see cref="Value"/> in <see cref="Unit"/>, the last of the samples, or null with <see cref="Why"/>; its
/// minimum, maximum and average over the <see cref="Samples"/> that read, when more than one was taken; for an item, its
/// text and level as the overlay shows them and the lines that judge it. An address reads as <see cref="Text"/> alone.
/// </summary>
public sealed record ValueAnswer(string Id, ValueSource Source, string Name, SensorKind Type, string Unit)
{
    /// <summary>The sensor it reads, for a metric or an item of one sensor.</summary>
    public string? Sensor { get; init; }

    public string? Device { get; init; }

    public double? Value { get; init; }

    /// <summary>A value that is no number, as an IPv4 address.</summary>
    public string? Text { get; init; }

    public NoValue? Why { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }

    public double? Average { get; init; }

    public int Samples { get; init; }

    /// <summary>The overlay an item is in, counted from 0 as the settings list them.</summary>
    public int? Overlay { get; init; }

    /// <summary>
    /// This moment's reading as the overlay writes it, in its unit and decimals and the invariant culture's numbers; an
    /// item that shows a minimum, maximum, average or smoothed value over its own history shows here the reading it is made of.
    /// </summary>
    public string? Shown { get; init; }

    public Level? Level { get; init; }

    public double? Warning { get; init; }

    public double? Critical { get; init; }
}

/// <summary>A read: each value asked for, in the order asked, and the ids that name nothing.</summary>
public sealed record ReadAnswer(IReadOnlyList<ValueAnswer> Values, IReadOnlyList<string> Unknown)
{
    public int Schema { get; init; } = AgentSchema.Current;

    /// <summary>When the last sample was read.</summary>
    public DateTimeOffset? At { get; init; }
}

/// <summary>
/// An overlay painted as it draws the readings of now: <see cref="Png"/> is the picture in base64, <see cref="Width"/> by
/// <see cref="Height"/> pixels, of the overlay counted from 0 as the settings list them, at <see cref="Scale"/> times its
/// size, the scale asked or the largest that keeps its longest side within <see cref="Longest"/>, which for an overlay of
/// many items may be under the smallest scale one may ask.
/// </summary>
public sealed record PreviewAnswer(int Overlay, float Scale, int Width, int Height, string Png)
{
    /// <summary>The longest side of a picture, in pixels: past it, an image is one an agent's model refuses or shrinks.</summary>
    public const int Longest = 2000;

    public int Schema { get; init; } = AgentSchema.Current;
}

/// <summary>A part a report could not take: what it is, where it was looked for, and why, in English.</summary>
public sealed record ReportGap(string Part, string Where, string Why);

/// <summary>
/// A report written: the zip at <see cref="Path"/>, <see cref="Bytes"/> long, the files it holds by their names in it, and
/// each part it could not take or left out. <see cref="CopyDumps"/> is, on Windows, the command an administrator's PowerShell
/// copies the service's dumps with, which no report holds; <see cref="DumpsHold"/>, on Linux with its cores, what they hold.
/// </summary>
public sealed record ReportAnswer(string Path, long Bytes, IReadOnlyList<string> Holds, IReadOnlyList<ReportGap> Missing)
{
    public int Schema { get; init; } = AgentSchema.Current;

    /// <summary>Whether the names of the PC, its person and its network were kept, as the person asked, or replaced.</summary>
    public bool NamesKept { get; init; }

    public string? CopyDumps { get; init; }

    public string? DumpsHold { get; init; }
}

/// <summary>
/// <c>history</c>'s answer: the span [<see cref="From"/>, <see cref="To"/>) it read, at periods of <see cref="StepSeconds"/>,
/// each series asked for and the ids that name nothing it keeps; whether the history is on now, the start of the last minute
/// it recorded and the folder it read, which say why a span holds nothing; with <c>--csv</c>, the file and its rows.
/// </summary>
public sealed record HistoryAnswer(DateTimeOffset From, DateTimeOffset To, long StepSeconds, IReadOnlyList<HistorySeries> Series, IReadOnlyList<string> Unknown)
{
    public int Schema { get; init; } = AgentSchema.Current;

    public bool On { get; init; }

    public DateTimeOffset? LastRecorded { get; init; }

    public string Folder { get; init; } = "";

    public string? Csv { get; init; }

    public int? Rows { get; init; }
}

/// <summary>
/// A series of the history over the span, in its type's fixed unit: its lowest, average and highest and when the lowest and
/// highest were, from <see cref="Readings"/> readings, none where the span holds none; whether the history ever recorded it;
/// and with a step, its <see cref="Points"/>. An item reads <see cref="Reads"/>, with its offset added. A sensor has no
/// <see cref="Name"/>: the service names it, and history reads only the files.
/// </summary>
public sealed record HistorySeries(string Id, ValueSource Source, SensorKind Type, string Unit)
{
    public string? Name { get; init; }

    public string? Reads { get; init; }

    public bool Recorded { get; init; }

    public double? Min { get; init; }

    public double? Average { get; init; }

    public double? Max { get; init; }

    public DateTimeOffset? LowestAt { get; init; }

    public DateTimeOffset? HighestAt { get; init; }

    public int Readings { get; init; }

    public IReadOnlyList<HistoryPoint>? Points { get; init; }
}

/// <summary>A period of a series from <see cref="At"/>, in UTC: its lowest, average and highest, and how many readings it summarizes.</summary>
public sealed record HistoryPoint(DateTimeOffset At, double Min, double Average, double Max, int Readings);

/// <summary>A report's own <c>report.json</c>: where it was made, thermi's version and the OS's, and what it could not take.</summary>
public sealed record ReportAbout(string Thermi, string Os, string Architecture, DateTimeOffset At, IReadOnlyList<ReportGap> Missing)
{
    public int Schema { get; init; } = AgentSchema.Current;

    public bool NamesKept { get; init; }
}
