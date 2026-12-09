using System.Globalization;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;

namespace Thermi.Sensors.Windows.Children;

/// <summary>What a host says of its children's lines in its log.</summary>
internal sealed partial class ChildHost
{
    // On the child's own thread, as a line too long for its kind's cap is dropped: once a child, as it counts as silence.
    private void Dropped(IChild process)
    {
        lock (_lock)
        {
            if (Of(process) is { SaidDropped: false } child)
            {
                child.SaidDropped = true;
                _logs.Warn(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {Name} process {process.Id} wrote a line longer than {_command.Kind.MaxLength / 1024} KB, which is not read; "
                        + $"until it writes a shorter one it counts as silent."));
            }
        }
    }

    // The GPUs' child says it once, as it opened its GPUs.
    private void Loop(HostedChild child, ChildLine line)
    {
        if (_command.Kind.Takes != DeviceKind.Gpu)
        {
            return;
        }

        NvidiaLoopStopped = line.NvidiaLoopStopped;
        if (!line.NvidiaLoopStopped)
        {
            _logs.Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"The {Name} process {child.Process.Id} could not stop the library's NVIDIA loop, which runs on beside it."));
        }
    }

    // A pinned read left at 15 is one a game's thread starves (docs/adr/0029-a-pinned-update-outranks-any-game.md).
    private void Refused(HostedChild child, ChildLine line)
    {
        if (line.Joined == MmcssJoin.Refused && !child.SaidRefused)
        {
            child.SaidRefused = true;
            _logs.Warn(string.Create(
                CultureInfo.InvariantCulture,
                $"The {Name} process {child.Process.Id} could not join MMCSS's \"Pro Audio\" class, so a game's thread may starve its reads."));
        }
    }

    // Only a device the host took, by the name its sensors go out under: the child names its own devices, so it is held to
    // a few entries a minute, each cut short.
    private void Say(HostedChild child, ChildLine line)
    {
        if (line.Slow.Count == 0)
        {
            return;
        }

        var kept = ChildLines.Take(line, _command.Kind, _own, _time.GetTimestamp(), _time).Select(sensor => sensor.Hardware).ToHashSet(StringComparer.Ordinal);
        foreach (var slow in line.Slow.Where(slow => kept.Contains(slow.Name)))
        {
            if (_time.GetElapsedTime(child.SaidSince) >= TimeSpan.FromMinutes(1))
            {
                (child.SaidSince, child.Said) = (_time.GetTimestamp(), 0);
            }

            if (child.Said++ < SaidPerMinute)
            {
                _logs.Slow(Cut(slow.Name), TimeSpan.FromSeconds(slow.Seconds), slow.Failed is { } failed ? Cut(failed) : null);
            }
        }
    }

    private static string Cut(string said) => said.Length > 200 ? said[..200] : said;
}
