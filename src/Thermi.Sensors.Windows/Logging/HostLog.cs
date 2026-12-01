using Microsoft.Extensions.Logging;
using Thermi.App.Logging;

namespace Thermi.Sensors.Windows.Logging;

/// <summary>
/// One mode's log of <c>thermi-sensors</c>: what it always writes to, the event log or the terminal, and, where its folder
/// holds, a file of its own, opened unshared, as one process kind writes each
/// (docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md). The install modes open theirs only while they hold
/// the switch's lock, so two installs never write one file at once.
/// </summary>
internal sealed class HostLog(TimeProvider time, params ILogger[] always) : ILogger, IDisposable
{
    private readonly Lock _lock = new();
    private ILoggerFactory? _files;
    private ILogger? _file;
    private string? _held;

    /// <summary>Writes to the file at <paramref name="path"/> too, from now until this log is disposed.</summary>
    public void Open(string path)
    {
        lock (_lock)
        {
            _files?.Dispose();
            _files = ThermiLog.Create(path, time, trace: false, unshared: true);
            _file = _files.CreateLogger("thermi-sensors");
        }
    }

    /// <summary>Names the file <see cref="Held"/> opens; none where its folder does not hold.</summary>
    public void Hold(string path) => _held = path;

    /// <summary>Writes to the install modes' file too, until the answer is disposed; null where there is none.</summary>
    public IDisposable? Held()
    {
        if (_held is null)
        {
            return null;
        }

        Open(_held);
        return new Closing(this);
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        foreach (var each in always)
        {
            each.Log(logLevel, eventId, state, exception, formatter);
        }

        lock (_lock)
        {
            _file?.Log(logLevel, eventId, state, exception, formatter);
        }
    }

    public void Dispose() => Close();

    private void Close()
    {
        lock (_lock)
        {
            _files?.Dispose();
            (_files, _file) = (null, null);
        }
    }

    private sealed class Closing(HostLog log) : IDisposable
    {
        public void Dispose() => log.Close();
    }
}

/// <summary>A terminal's log: each line as it is said, as <c>--console</c>, <c>--dump</c> and <c>--frames</c> answer a person.</summary>
internal sealed class TerminalLog(TextWriter writer) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            writer.WriteLine(exception is null ? formatter(state, exception) : $"{formatter(state, exception)}{Environment.NewLine}{exception}");
        }
    }
}
