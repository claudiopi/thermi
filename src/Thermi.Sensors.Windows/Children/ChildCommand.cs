using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Reading;

namespace Thermi.Sensors.Windows.Children;

/// <summary>How long the host waits on a child; shorter in tests.</summary>
internal sealed record ChildPeriods
{
    /// <summary>How long the first read after none waits for a new child's first line.</summary>
    public TimeSpan FirstWait { get; init; } = TimeSpan.FromSeconds(2);

    public required TimeSpan FirstLine { get; init; }

    public required TimeSpan Quiet { get; init; }

    public TimeSpan Rest { get; init; } = ChildRests.FirstRest;

    /// <summary>How long a child outlives the host's last read, so calls of <c>thermi-cli</c> in a row reuse it.</summary>
    public TimeSpan Linger { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often a new child looks for its devices again, as the host's rescan does for its own; null for one never
    /// replaced, whose asks for a successor go unheard too.
    /// </summary>
    public TimeSpan? Rescan { get; init; }

    /// <summary>How long a replaced child has to exit once its pipe closed, before it is ended.</summary>
    public TimeSpan Retire { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How often the host looks at its children: their lines, their exits and the next to start; under 5 s, or each tick
    /// reads as a sleep and a silent child is never ended.
    /// </summary>
    public TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long after it was ended a child that has not exited is said to be still there.</summary>
    public TimeSpan StillThere { get; init; } = TimeSpan.FromMinutes(1);

    public static ChildPeriods Of(ChildKind kind) => new()
    {
        FirstLine = kind.FirstLine,
        Quiet = kind.Quiet,
        Rescan = kind == ChildKind.Gpus ? LhmSensorSource.RescanEvery : null,
    };
}

/// <summary>A kind of child, what the host's log calls it, the command that starts it, and its periods.</summary>
internal sealed record ChildCommand(ChildKind Kind, string Name, string Exe, IReadOnlyList<string> Args)
{
    public ChildPeriods Periods { get; init; } = ChildPeriods.Of(Kind);

    /// <summary>The GPUs' child, this very executable from the host's own folder.</summary>
    public static ChildCommand Gpus => new(ChildKind.Gpus, "GPUs'", Environment.ProcessPath!, ["--gpus"]);

    /// <summary>The CPU's child, this very executable from the host's own folder.</summary>
    public static ChildCommand Cpu => new(ChildKind.Cpu, "CPU's", Environment.ProcessPath!, ["--cpu"]);
}

/// <summary>Where a host says a child's start, its trouble, and a slow read of a device it took from it.</summary>
internal sealed record ChildLogs(Action<string> Tell, Action<string> Warn, Action<string, TimeSpan, string?> Slow)
{
    /// <summary>Where the host logs what the GPUs' child says of AMD's ADLX and its cards.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;
}
