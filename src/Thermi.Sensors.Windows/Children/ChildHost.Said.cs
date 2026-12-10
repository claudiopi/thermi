using System.Globalization;
using Microsoft.Extensions.Logging;
using Thermi.Core.Sensors;
using Thermi.Core.Sensors.Children;
using Thermi.Sensors.Windows.Gpus.Adlx;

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

    // What the GPUs' child says of ADLX, which its line bounds: its states only as they change, and what its cards did.
    private void Adlx(ChildLine line)
    {
        if (_command.Kind.Takes != DeviceKind.Gpu || line.Adlx is null)
        {
            return;
        }

        foreach (var said in line.Adlx)
        {
            Log(_logs.Logger, said);
            _adlxTooOld |= said.Said == AdlxSaying.TooOld;
        }
    }

    private static void Log(ILogger log, AdlxSaid said)
    {
        var about = said.About ?? "";
        Action? write = said.Said switch
        {
            AdlxSaying.Absent => () => NoLibrary(log),
            AdlxSaying.TooOld => () => TooOld(log, about),
            AdlxSaying.NotStarted => () => NotStarted(log, said.Number, about),
            AdlxSaying.Started => () => Started(log, said.Number),
            AdlxSaying.Orphaned => () => Orphans(log),
            AdlxSaying.Reset => () => ResetToFactory(log, about),
            AdlxSaying.ResetNeeded => () => ResetNeeded(log, about),
            AdlxSaying.Taken => () => ReadBackDiffers(log, about),
            AdlxSaying.NotBack => () => NotBack(log, about, (AdlxResult)said.Number),
            AdlxSaying.BackAtLast => () => BackAtLast(log, about),
            AdlxSaying.Defaults => () => Defaults(log, about),
            _ => null,
        };
        write?.Invoke();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No AMD card is tuned through ADLX: AMD's driver put no amdadlx64.dll in System32.")]
    private static partial void NoLibrary(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AMD's driver has ADLX {Version}, older than 1.4: update AMD's driver for thermi to set its fans.")]
    private static partial void TooOld(ILogger logger, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "ADLX did not start ({Code} {Result}), as before anyone signs in at the PC: thermi tries again.")]
    private static partial void NotStarted(ILogger logger, int code, string result);

    [LoggerMessage(Level = LogLevel.Information, Message = "ADLX started, and tunes the fans of {Count} AMD cards.")]
    private static partial void Started(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ADLX orphaned its objects, as at a sign-out: thermi lets its cards go until it starts again.")]
    private static partial void Orphans(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "thermi reset {Control} to its factory tuning, AMD Software's automatic tuning with it, as the person agreed.")]
    private static partial void ResetToFactory(ILogger logger, string control);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Control} answered ADLX_RESET_NEEDED, as AMD Software's automatic tuning is on again: thermi let it go, writing nothing.")]
    private static partial void ResetNeeded(ILogger logger, string control);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Control}'s curve read back unlike thermi's: another program set it, so thermi let it go, writing nothing.")]
    private static partial void ReadBackDiffers(ILogger logger, string control);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Control} did not read back the tuning thermi gave back ({Result}): it stays held, tried again.")]
    private static partial void NotBack(ILogger logger, string control, AdlxResult result);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Control} read back the tuning thermi gave back, at last.")]
    private static partial void BackAtLast(ILogger logger, string control);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Control} got its card's default fan tuning, as no fans.json told what thermi found on it.")]
    private static partial void Defaults(ILogger logger, string control);
}
